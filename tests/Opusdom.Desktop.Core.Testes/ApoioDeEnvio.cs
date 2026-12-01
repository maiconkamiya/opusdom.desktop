using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Pedidos;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>O alarme falso: guarda a espera e a ação e só roda quando o teste manda.</summary>
internal sealed class AlarmeFalso : IAlarme
{
    public Func<Task>? Acao { get; private set; }

    public TimeSpan? Espera { get; private set; }

    public int Armacoes { get; private set; }

    public bool Armado { get; private set; }

    public IDisposable Armar(TimeSpan espera, Func<Task> acao)
    {
        Acao = acao;
        Espera = espera;
        Armacoes++;
        Armado = true;

        return new Descarte(this);
    }

    /// <summary>Dispara o alarme (um alarme dispara uma vez só: depois de disparado não está mais armado).</summary>
    public Task Disparar()
    {
        Armado = false;

        return Acao!();
    }

    private sealed class Descarte(AlarmeFalso dono) : IDisposable
    {
        public void Dispose() => dono.Armado = false;
    }
}

/// <summary>Um pedido guardado no "banco" do servidor falso.</summary>
internal sealed class PedidoNoServidor
{
    public long Id { get; init; }

    public string ReferenciaExterna { get; init; } = string.Empty;

    public JsonObject Corpo { get; init; } = [];

    public string Status { get; set; } = "montado";

    public string? MotivoBloqueio { get; set; }

    public string Total { get; init; } = "0.00";
}

/// <summary>O que o servidor falso faz com a próxima requisição de envio.</summary>
public abstract record AcaoDoServidor
{
    /// <summary>O servidor faz o que faria normalmente (cria o pedido ou reconhece o que já criou); serve para "pular" uma vez no roteiro.</summary>
    public sealed record Normal : AcaoDoServidor;

    /// <summary>Sem rede: a requisição não chega ao servidor.</summary>
    public sealed record QuedaAntes : AcaoDoServidor;

    /// <summary>O servidor cria o pedido e a resposta se perde no caminho (rede cai depois).</summary>
    public sealed record QuedaDepoisDeCriar : AcaoDoServidor;

    /// <summary>O tempo limite se esgota antes da resposta (o servidor não criou nada).</summary>
    public sealed record TempoEsgotado : AcaoDoServidor;

    /// <summary>O servidor responde isto, sem criar nada.</summary>
    public sealed record Responder(HttpStatusCode Status, string Json, (string Nome, string Valor)[]? Cabecalhos = null) : AcaoDoServidor;
}

/// <summary>
/// O servidor de pedidos em memória (contrato da S1, <c>POST /api/mobile/v1/pedidos-venda</c>): idempotência por <c>Idempotency-Key</c> (devolve a mesma
/// resposta) e por <c>referencia_externa</c> (200 <c>repetido</c> com o mesmo conteúdo, 409 <c>referencia_externa_em_uso</c> com outro) e respostas
/// injetáveis (401, 403, 409, 422, 429, 5xx) e queda de conexão antes ou depois de criar. Instala a rota no <see cref="ManipuladorSimulado"/>.
/// </summary>
internal sealed class ServidorDePedidosFalso
{
    private const string Rota = "/api/mobile/v1/pedidos-venda";

    private readonly object _trava = new();
    private readonly Queue<AcaoDoServidor> _roteiro = new();
    private readonly Queue<(string Status, string? Motivo)> _statusDosProximos = new();
    private readonly Dictionary<string, (int Status, string Json)> _porChave = new(StringComparer.Ordinal);
    private readonly Queue<AcaoDoServidor> _roteiroDoShow = new();
    private readonly Dictionary<long, AcaoDoServidor> _showForcado = [];
    private readonly Queue<PausaNaPagina> _pausasDoShow = new();
    private long _proximoId = 1000;

    /// <summary>Os pedidos que o servidor criou.</summary>
    public List<PedidoNoServidor> Pedidos { get; } = [];

    /// <summary>Todas as requisições de envio recebidas, na ordem.</summary>
    public List<RequisicaoRegistrada> Recebidas { get; } = [];

    /// <summary>O que responder a toda requisição quando o roteiro está vazio (por padrão, o comportamento normal do servidor).</summary>
    public AcaoDoServidor? Padrao { get; set; }

    /// <summary>O status que os pedidos novos recebem (quando não há um específico enfileirado).</summary>
    public string StatusPadrao { get; set; } = "montado";

    /// <summary>O que o app mandou, na ordem, sem o cabeçalho.</summary>
    public IReadOnlyList<string> Referencias
    {
        get
        {
            lock (_trava)
            {
                return [.. Recebidas.Select(requisicao => JsonNode.Parse(requisicao.Corpo)!["referencia_externa"]!.GetValue<string>())];
            }
        }
    }

    /// <summary>As chaves de idempotência recebidas, na ordem.</summary>
    public IReadOnlyList<string> Chaves
    {
        get
        {
            lock (_trava)
            {
                return [.. Recebidas.Select(requisicao => requisicao.Cabecalhos.GetValueOrDefault("Idempotency-Key") ?? string.Empty)];
            }
        }
    }

    /// <summary>Enfileira o que fazer com a próxima requisição (uma ação por requisição, na ordem).</summary>
    public void Enfileirar(params AcaoDoServidor[] acoes)
    {
        lock (_trava)
        {
            foreach (var acao in acoes)
            {
                _roteiro.Enqueue(acao);
            }
        }
    }

    /// <summary>O próximo pedido criado recebe este status (e motivo de bloqueio).</summary>
    public void StatusDoProximoPedido(string status, string? motivo = null)
    {
        lock (_trava)
        {
            _statusDosProximos.Enqueue((status, motivo));
        }
    }

    /// <summary>Todas as consultas <c>GET /pedidos-venda/{id}</c> recebidas, na ordem.</summary>
    public List<RequisicaoRegistrada> Consultas { get; } = [];

    /// <summary>Os ids do servidor que o app consultou, na ordem.</summary>
    public IReadOnlyList<long> IdsConsultados
    {
        get
        {
            lock (_trava)
            {
                return [.. Consultas.Select(consulta => long.Parse(consulta.Caminho[(Rota.Length + 1)..], CultureInfo.InvariantCulture))];
            }
        }
    }

    /// <summary>O que responder a toda consulta quando o roteiro e o pedido forçado não decidem (por padrão, o comportamento normal: o pedido ou 404).</summary>
    public AcaoDoServidor? PadraoDoShow { get; set; }

    /// <summary>Enfileira o que fazer com a próxima consulta (uma ação por consulta, na ordem).</summary>
    public void EnfileirarConsultas(params AcaoDoServidor[] acoes)
    {
        lock (_trava)
        {
            foreach (var acao in acoes)
            {
                _roteiroDoShow.Enqueue(acao);
            }
        }
    }

    /// <summary>Toda consulta a este pedido do servidor recebe esta ação (até <see cref="DesforcarConsulta"/>).</summary>
    public void ForcarConsulta(long servidorId, AcaoDoServidor acao)
    {
        lock (_trava)
        {
            _showForcado[servidorId] = acao;
        }
    }

    /// <summary>Segura a próxima consulta (depois de registrá-la) até o teste liberar: o ciclo fica "em andamento" enquanto isso.</summary>
    public PausaNaPagina PausarProximaConsulta()
    {
        var pausa = new PausaNaPagina();
        lock (_trava)
        {
            _pausasDoShow.Enqueue(pausa);
        }

        return pausa;
    }

    /// <summary>Desfaz <see cref="ForcarConsulta"/>.</summary>
    public void DesforcarConsulta(long servidorId)
    {
        lock (_trava)
        {
            _showForcado.Remove(servidorId);
        }
    }

    /// <summary>O pedido do servidor que nasceu do pedido local de UUID <paramref name="idLocal"/>.</summary>
    public PedidoNoServidor PedidoDe(Guid idLocal) => Pedidos.Single(pedido => pedido.ReferenciaExterna == idLocal.ToString("D", CultureInfo.InvariantCulture));

    /// <summary>A retaguarda muda o status do pedido (liberou, concluiu, cancelou).</summary>
    public void MudarStatus(Guid idLocal, string status, string? motivoBloqueio = null)
    {
        lock (_trava)
        {
            var pedido = PedidoDe(idLocal);
            pedido.Status = status;
            pedido.MotivoBloqueio = motivoBloqueio;
        }
    }

    /// <summary>O pedido some do servidor (fora do escopo do usuário ou removido): a consulta passa a responder 404.</summary>
    public void Remover(Guid idLocal)
    {
        lock (_trava)
        {
            Pedidos.Remove(PedidoDe(idLocal));
        }
    }

    /// <summary>Instala a rota de envio e a de consulta (<c>GET /pedidos-venda/{id}</c>) no manipulador simulado.</summary>
    public void Instalar(ManipuladorSimulado manipulador)
    {
        manipulador.Responder("POST", Rota, (requisicao, _) => Task.FromResult(Tratar(requisicao)));
        manipulador.ResponderPorPrefixo("GET", Rota + "/", async (requisicao, cancelamento) => await TratarConsultaAsync(requisicao, cancelamento));
    }

    private static HttpResponseMessage Resposta(HttpStatusCode status, string json, params (string Nome, string Valor)[] cabecalhos) => ManipuladorSimulado.Resposta(status, json, cabecalhos);

    private async Task<HttpResponseMessage> TratarConsultaAsync(RequisicaoRegistrada requisicao, System.Threading.CancellationToken cancelamento)
    {
        PausaNaPagina? pausa;
        lock (_trava)
        {
            Consultas.Add(requisicao);
            pausa = _pausasDoShow.Count > 0 ? _pausasDoShow.Dequeue() : null;
        }

        if (pausa is not null)
        {
            await pausa.Aguardar().WaitAsync(cancelamento);
        }

        return ResponderConsulta(requisicao);
    }

    private HttpResponseMessage ResponderConsulta(RequisicaoRegistrada requisicao)
    {
        lock (_trava)
        {
            var id = long.Parse(requisicao.Caminho[(Rota.Length + 1)..], CultureInfo.InvariantCulture);
            var acao = _roteiroDoShow.Count > 0 ? _roteiroDoShow.Dequeue() : _showForcado.GetValueOrDefault(id) ?? PadraoDoShow;
            switch (acao)
            {
                case AcaoDoServidor.QuedaAntes:
                    throw new HttpRequestException("Rede simulada fora do ar.");
                case AcaoDoServidor.TempoEsgotado:
                    throw new TaskCanceledException("Tempo esgotado simulado.");
                case AcaoDoServidor.Responder forcada:
                    return Resposta(forcada.Status, forcada.Json, forcada.Cabecalhos ?? []);
            }

            var pedido = Pedidos.FirstOrDefault(criado => criado.Id == id);

            return pedido is null
                ? Resposta(HttpStatusCode.NotFound, """{"message":"Pedido de venda não encontrado."}""")
                : Resposta(HttpStatusCode.OK, SerializarDetalhe(pedido));
        }
    }

    /// <summary>O detalhe como o <c>show</c> do servidor devolve (a parte que o app lê mais os blocos que ele ignora).</summary>
    private static string SerializarDetalhe(PedidoNoServidor pedido) =>
        JsonSerializer.Serialize(new
        {
            data = new
            {
                id = pedido.Id,
                status = pedido.Status,
                tipo = "saida_normal",
                empresa_id = 1,
                data_emissao = "2026-11-30",
                vtotal_nfe = pedido.Total,
                cliente = new { id = 1, nome = "Mercearia Boa Vista Ltda", nome_fantasia = "Mercearia Boa Vista" },
                vendedor = new { id = 7, nome = "Ana Souza" },
                nota_saida = (object?)null,
                motivo_bloqueio = pedido.MotivoBloqueio,
                cancelado_motivo = (string?)null,
                itens = pedido.Corpo["itens"]!.AsArray().Select((_, indice) => new { id = indice + 1, numero_item = indice + 1 }).ToList(),
            },
        });

    private HttpResponseMessage Tratar(RequisicaoRegistrada requisicao)
    {
        lock (_trava)
        {
            Recebidas.Add(requisicao);
            var acao = _roteiro.Count > 0 ? _roteiro.Dequeue() : Padrao;
            switch (acao)
            {
                case AcaoDoServidor.QuedaAntes:
                    throw new HttpRequestException("Rede simulada fora do ar.");
                case AcaoDoServidor.TempoEsgotado:
                    throw new TaskCanceledException("Tempo esgotado simulado.");
                case AcaoDoServidor.Responder forcada:
                    return Resposta(forcada.Status, forcada.Json, forcada.Cabecalhos ?? []);
                case AcaoDoServidor.Normal:
                    break;
                case AcaoDoServidor.QuedaDepoisDeCriar:
                    Processar(requisicao);

                    throw new HttpRequestException("A rede caiu antes de a resposta chegar.");
            }

            return Processar(requisicao);
        }
    }

    private HttpResponseMessage Processar(RequisicaoRegistrada requisicao)
    {
        var chave = requisicao.Cabecalhos.GetValueOrDefault("Idempotency-Key");
        if (!string.IsNullOrEmpty(chave) && _porChave.TryGetValue(chave, out var guardada))
        {
            return Resposta((HttpStatusCode)guardada.Status, guardada.Json, ("Idempotent-Replayed", "true"));
        }

        var corpo = JsonNode.Parse(requisicao.Corpo)!.AsObject();
        var referencia = corpo["referencia_externa"]!.GetValue<string>();
        var existente = Pedidos.FirstOrDefault(pedido => pedido.ReferenciaExterna == referencia);
        (int Status, string Json) resultado;
        if (existente is not null)
        {
            resultado = JsonNode.DeepEquals(existente.Corpo, corpo)
                ? (200, Serializar(existente, repetido: true))
                : (409, """{"message":"Esta referência já foi usada em outro pedido.","codigo":"referencia_externa_em_uso"}""");
        }
        else
        {
            var (status, motivo) = _statusDosProximos.Count > 0 ? _statusDosProximos.Dequeue() : (StatusPadrao, null);
            var criado = new PedidoNoServidor
            {
                Id = ++_proximoId,
                ReferenciaExterna = referencia,
                Corpo = (JsonObject)corpo.DeepClone(),
                Status = status,
                MotivoBloqueio = motivo,
                Total = Total(corpo),
            };
            Pedidos.Add(criado);
            resultado = (201, Serializar(criado, repetido: false));
        }

        if (resultado.Status is 200 or 201 && !string.IsNullOrEmpty(chave))
        {
            _porChave[chave] = resultado;
        }

        return Resposta((HttpStatusCode)resultado.Status, resultado.Json);
    }

    private static string Total(JsonObject corpo)
    {
        var soma = 0m;
        foreach (var item in corpo["itens"]!.AsArray())
        {
            soma += Decimal(item!["quantidade"]) * Decimal(item["preco_unitario"]) - Decimal(item["desconto"]);
        }

        soma += Decimal(corpo["frete"]) - Decimal(corpo["desconto"]);

        return soma.ToString("0.00", CultureInfo.InvariantCulture);
    }

    private static decimal Decimal(JsonNode? no) => no is null ? 0m : decimal.Parse(no.GetValue<string>(), CultureInfo.InvariantCulture);

    private static string Serializar(PedidoNoServidor pedido, bool repetido) =>
        JsonSerializer.Serialize(new
        {
            data = new
            {
                id = pedido.Id,
                status = pedido.Status,
                tipo = "saida_normal",
                vtotal_nfe = pedido.Total,
                motivo_bloqueio = pedido.MotivoBloqueio,
                referencia_externa = pedido.ReferenciaExterna,
                criado_offline_em = pedido.Corpo["criado_offline_em"]?.GetValue<string>(),
                repetido,
                itens = pedido.Corpo["itens"]!.AsArray().Count,
            },
        });
}
