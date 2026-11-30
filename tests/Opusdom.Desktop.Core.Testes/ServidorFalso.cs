using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>Um item no "banco" do servidor falso.</summary>
internal sealed class ItemDoServidor
{
    public long Id { get; init; }

    public DateTimeOffset AtualizadoEm { get; set; }

    public bool Ativo { get; set; } = true;

    /// <summary>Falso quando o usuário perdeu o acesso: o item deixa de aparecer em tudo (manifesto, delta, <c>ids</c>).</summary>
    public bool NoEscopo { get; set; } = true;

    /// <summary>Verdadeiro quando <c>?ids=</c> deve omitir o item (servidor inconsistente, para testar a divergência).</summary>
    public bool NaoServirPorIds { get; set; }

    public Dictionary<string, object?> Campos { get; } = new(StringComparer.Ordinal);
}

/// <summary>Uma pausa combinada numa página: o teste espera <see cref="Chegou"/> e depois chama <see cref="Liberar"/>.</summary>
internal sealed class PausaNaPagina
{
    private readonly TaskCompletionSource _chegou = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _liberada = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Chegou => _chegou.Task;

    public Task Aguardar()
    {
        _chegou.TrySetResult();

        return _liberada.Task;
    }

    public void Liberar() => _liberada.TrySetResult();
}

/// <summary>
/// O servidor de sincronização em memória (contrato da S2): manifesto, delta por cursor <c>(updated_at, id)</c> com <c>desde</c> inclusivo, <c>ids</c>,
/// <c>?ids=</c>, escopo por usuário e falhas injetáveis por página. Instala as rotas no <see cref="ManipuladorSimulado"/>.
/// </summary>
internal sealed class ServidorFalso
{
    private const string Raiz = "/api/mobile/v1/sincronizacao";

    private readonly object _trava = new();
    private readonly Dictionary<string, List<ItemDoServidor>> _itens = Entidades.Todas.ToDictionary(e => e, _ => new List<ItemDoServidor>(), StringComparer.Ordinal);
    private readonly Dictionary<string, int> _paginasServidas = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Entidade, int Pagina), bool> _falhasNaPagina = [];
    private readonly Dictionary<(string Entidade, int Pagina), PausaNaPagina> _pausas = [];
    private readonly Dictionary<string, (HttpStatusCode Status, string Json)> _respostasForcadas = new(StringComparer.Ordinal);

    /// <summary>Faz o manifesto informar este <c>total</c> no lugar do real (um manifesto lido antes de o servidor mudar).</summary>
    public Dictionary<string, int> TotalForcadoNoManifesto { get; } = new(StringComparer.Ordinal);

    /// <summary>O maior tamanho de página que o servidor aceita (o pedido do app pode ser maior; o servidor corta).</summary>
    public int LimiteMaximoDaPagina { get; set; } = 500;

    /// <summary>Cria um item e o devolve (para o teste ajustar). <paramref name="campos"/> é um objeto anônimo com os campos da entidade.</summary>
    public ItemDoServidor Adicionar(string entidade, long id, DateTimeOffset atualizadoEm, object campos, bool ativo = true)
    {
        var item = new ItemDoServidor { Id = id, AtualizadoEm = atualizadoEm, Ativo = ativo };
        DefinirCampos(item, campos);
        lock (_trava)
        {
            _itens[entidade].Add(item);
        }

        return item;
    }

    /// <summary>Troca os campos do item (os não citados se mantêm) e a data de atualização.</summary>
    public void Alterar(string entidade, long id, DateTimeOffset atualizadoEm, object? campos = null, bool? ativo = null)
    {
        lock (_trava)
        {
            var item = _itens[entidade].Single(i => i.Id == id);
            item.AtualizadoEm = atualizadoEm;
            if (ativo is { } novoAtivo)
            {
                item.Ativo = novoAtivo;
            }

            if (campos is not null)
            {
                DefinirCampos(item, campos);
            }
        }
    }

    /// <summary>Exclusão física no servidor: o item some sem deixar rastro.</summary>
    public void Remover(string entidade, long id)
    {
        lock (_trava)
        {
            _itens[entidade].RemoveAll(i => i.Id == id);
        }
    }

    /// <summary>O usuário perdeu o acesso ao item.</summary>
    public void TirarDoEscopo(string entidade, long id) => Item(entidade, id).NoEscopo = false;

    /// <summary>O item de uma entidade.</summary>
    public ItemDoServidor Item(string entidade, long id)
    {
        lock (_trava)
        {
            return _itens[entidade].Single(i => i.Id == id);
        }
    }

    /// <summary>Quantos itens a entidade tem no servidor (qualquer situação).</summary>
    public int Quantidade(string entidade)
    {
        lock (_trava)
        {
            return _itens[entidade].Count;
        }
    }

    /// <summary>A <c>ultima_versao</c> que o manifesto informa para a entidade (maior <c>updated_at</c> no escopo).</summary>
    public DateTimeOffset? UltimaVersao(string entidade)
    {
        lock (_trava)
        {
            var noEscopo = _itens[entidade].Where(i => i.NoEscopo).ToList();

            return noEscopo.Count == 0 ? null : noEscopo.Max(i => i.AtualizadoEm);
        }
    }

    /// <summary>A requisição de delta de número <paramref name="pagina"/> (cumulativo) da entidade falha como se a rede caísse. Dispara uma vez.</summary>
    public void FalharNaPagina(string entidade, int pagina) => _falhasNaPagina[(entidade, pagina)] = true;

    /// <summary>Segura a requisição de delta de número <paramref name="pagina"/> (cumulativo) da entidade até o teste liberar.</summary>
    public PausaNaPagina PausarNaPagina(string entidade, int pagina)
    {
        var pausa = new PausaNaPagina();
        _pausas[(entidade, pagina)] = pausa;

        return pausa;
    }

    /// <summary>Faz o manifesto (<c>"manifesto"</c>) ou o delta da entidade responder sempre com este status.</summary>
    public void ForcarResposta(string alvo, HttpStatusCode status, string json = "{\"message\":\"Falha forçada.\"}") => _respostasForcadas[alvo] = (status, json);

    /// <summary>Desfaz <see cref="ForcarResposta"/>.</summary>
    public void DesforcarResposta(string alvo) => _respostasForcadas.Remove(alvo);

    /// <summary>Instala as rotas de sincronização no manipulador simulado.</summary>
    public void Instalar(ManipuladorSimulado manipulador)
    {
        manipulador.Responder("GET", Raiz + "/manifesto", (_, _) => Task.FromResult(TratarManifesto()));
        foreach (var entidade in Entidades.Todas)
        {
            var nome = entidade;
            manipulador.Responder("GET", $"{Raiz}/{nome}", (requisicao, cancelamento) => TratarDelta(nome, requisicao, cancelamento));
            manipulador.Responder("GET", $"{Raiz}/{nome}/ids", (_, _) => Task.FromResult(TratarIds(nome)));
        }
    }

    private static void DefinirCampos(ItemDoServidor item, object campos)
    {
        foreach (var propriedade in JsonSerializer.SerializeToElement(campos).EnumerateObject())
        {
            item.Campos[propriedade.Name] = propriedade.Value.Clone();
        }
    }

    private static string FormatarVersao(DateTimeOffset data) => data.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    private static string CodificarCursor(ItemDoServidor item) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{item.AtualizadoEm.UtcTicks}|{item.Id}"));

    private static (long Ticks, long Id) DecodificarCursor(string cursor)
    {
        var partes = Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split('|');

        return (long.Parse(partes[0], CultureInfo.InvariantCulture), long.Parse(partes[1], CultureInfo.InvariantCulture));
    }

    private static Dictionary<string, object?> Serializar(ItemDoServidor item)
    {
        var dados = new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = item.Id, ["ativo"] = item.Ativo };
        foreach (var (chave, valor) in item.Campos)
        {
            dados[chave] = valor;
        }

        return dados;
    }

    private static HttpResponseMessage Json(object corpo) => ManipuladorSimulado.Resposta(HttpStatusCode.OK, JsonSerializer.Serialize(corpo));

    private HttpResponseMessage? RespostaForcada(string alvo) =>
        _respostasForcadas.TryGetValue(alvo, out var forcada) ? ManipuladorSimulado.Resposta(forcada.Status, forcada.Json) : null;

    private HttpResponseMessage TratarManifesto()
    {
        if (RespostaForcada("manifesto") is { } forcada)
        {
            return forcada;
        }

        lock (_trava)
        {
            var linhas = Entidades.Todas.Select(entidade =>
            {
                var noEscopo = _itens[entidade].Where(i => i.NoEscopo).ToList();

                return new
                {
                    entidade,
                    ultima_versao = noEscopo.Count == 0 ? null : FormatarVersao(noEscopo.Max(i => i.AtualizadoEm)),
                    total = TotalForcadoNoManifesto.TryGetValue(entidade, out var forcado) ? forcado : noEscopo.Count(i => i.Ativo),
                };
            });

            return Json(new { data = linhas, meta = new { gerado_em = FormatarVersao(DateTimeOffset.UtcNow) } });
        }
    }

    private HttpResponseMessage TratarIds(string entidade)
    {
        if (RespostaForcada(entidade + "/ids") is { } forcada)
        {
            return forcada;
        }

        lock (_trava)
        {
            return Json(new { data = _itens[entidade].Where(i => i.NoEscopo && i.Ativo).Select(i => i.Id).Order().ToList() });
        }
    }

    private async Task<HttpResponseMessage> TratarDelta(string entidade, RequisicaoRegistrada requisicao, CancellationToken cancelamento)
    {
        var consulta = System.Web.HttpUtility.ParseQueryString(requisicao.Consulta);
        var porIds = consulta["ids"];
        if (porIds is not null)
        {
            lock (_trava)
            {
                var pedidos = porIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToHashSet();
                if (pedidos.Count > 200)
                {
                    return ManipuladorSimulado.Resposta(HttpStatusCode.UnprocessableEntity, "{\"message\":\"Mais de 200 ids.\"}");
                }

                return Json(new { data = _itens[entidade].Where(i => i.NoEscopo && !i.NaoServirPorIds && pedidos.Contains(i.Id)).OrderBy(i => i.Id).Select(Serializar).ToList(), meta = new { proximo_cursor = (string?)null } });
            }
        }

        int numeroDaPagina;
        PausaNaPagina? pausa;
        bool falhar;
        lock (_trava)
        {
            _paginasServidas[entidade] = numeroDaPagina = _paginasServidas.GetValueOrDefault(entidade) + 1;
            falhar = _falhasNaPagina.Remove((entidade, numeroDaPagina));
            pausa = _pausas.GetValueOrDefault((entidade, numeroDaPagina));
        }

        if (falhar)
        {
            throw new HttpRequestException("Rede simulada caiu no meio do delta.");
        }

        if (pausa is not null)
        {
            await pausa.Aguardar().WaitAsync(cancelamento);
        }

        if (RespostaForcada(entidade) is { } forcada)
        {
            return forcada;
        }

        var limite = Math.Min(int.Parse(consulta["limite"] ?? "200", CultureInfo.InvariantCulture), LimiteMaximoDaPagina);
        DateTimeOffset? desde = consulta["desde"] is { } texto ? DateTimeOffset.Parse(texto, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal) : null;
        (long Ticks, long Id)? cursor = consulta["cursor"] is { } textoDoCursor ? DecodificarCursor(textoDoCursor) : null;

        lock (_trava)
        {
            var candidatos = _itens[entidade]
                .Where(i => i.NoEscopo && (desde is null || i.AtualizadoEm >= desde))
                .OrderBy(i => i.AtualizadoEm.UtcTicks)
                .ThenBy(i => i.Id)
                .Where(i => cursor is null || i.AtualizadoEm.UtcTicks > cursor.Value.Ticks || (i.AtualizadoEm.UtcTicks == cursor.Value.Ticks && i.Id > cursor.Value.Id))
                .Take(limite + 1)
                .ToList();
            var pagina = candidatos.Take(limite).ToList();
            var proximo = candidatos.Count > limite ? CodificarCursor(pagina[^1]) : null;

            return Json(new { data = pagina.Select(Serializar).ToList(), meta = new { proximo_cursor = proximo } });
        }
    }
}
