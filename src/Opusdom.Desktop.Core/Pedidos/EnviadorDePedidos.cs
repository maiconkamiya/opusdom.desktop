using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Api;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>A resposta de <c>POST /pedidos-venda</c>: <c>{"data": {...}}</c> com o resumo do pedido no servidor. Só o que o app guarda.</summary>
internal sealed class RespostaDoEnvio
{
    [JsonPropertyName("data")]
    public DadosDoPedidoEnviado? Data { get; set; }
}

/// <summary>Os campos do pedido aceito que o app guarda. O resto da resposta (itens, cliente, vendedor) é ignorado.</summary>
internal sealed class DadosDoPedidoEnviado
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("motivo_bloqueio")]
    public string? MotivoBloqueio { get; set; }

    [JsonPropertyName("vtotal_nfe")]
    public JsonElement TotalDoServidor { get; set; }

    [JsonPropertyName("repetido")]
    public bool Repetido { get; set; }
}

/// <summary>
/// Envia os pedidos fechados ao opusdom.app, um por vez, do mais antigo para o mais novo. A regra de ouro: um pedido só vira "enviado" com uma resposta
/// 2xx do servidor, e o commit de "enviando" acontece <b>antes</b> da chamada. Timeout, queda no meio da resposta e reinício do app não dizem se o
/// servidor criou o pedido, então a resposta é sempre reenviar com a <b>mesma</b> chave de idempotência (seguro: o servidor reconhece o pedido).
/// <list type="bullet">
/// <item>201 ou 200: aceito (inclusive o 200 <c>repetido</c>). Montado, pendente (sem saldo) e bloqueado (crédito) são sucesso de envio.</item>
/// <item>422 e 409 de negócio: recusado, sai da fila até o vendedor corrigir. O 409 <c>idempotency_in_progress</c> não é recusa: é o servidor ainda processando.</item>
/// <item>401: a sessão vence e nada é apagado nem recusado. 403: a fila fica como está. 429: respeita o <c>Retry-After</c> e pausa o ciclo.</item>
/// <item>Rede, timeout, 5xx e respostas inesperadas: o pedido volta à fila com espera crescente (30 s, 1, 2, 5 e 10 min). O ciclo para no primeiro erro de rede.</item>
/// </list>
/// Só um ciclo roda por vez; o ciclo nunca lança exceção para a interface. O token, o corpo do pedido e a resposta do servidor nunca vão para log nem para
/// mensagem de erro.
/// </summary>
public sealed class EnviadorDePedidos
{
    /// <summary>A permissão de que o servidor exige para criar pedidos de venda.</summary>
    public const string PermissaoNecessaria = SincronizadorDeCadastros.PermissaoNecessaria;

    /// <summary>Quantas falhas do servidor (5xx ou resposta inesperada) seguidas param o ciclo.</summary>
    public const int LimiteDeFalhasSeguidas = 3;

    /// <summary>Quanto esperar quando o servidor diz que ainda processa a chamada anterior (409 <c>idempotency_in_progress</c>).</summary>
    public static readonly TimeSpan EsperaDoServidorOcupado = TimeSpan.FromSeconds(5);

    /// <summary>A espera depois de cada tentativa que falhou: 30 s, 1, 2, 5 e 10 minutos (a partir da quinta, sempre 10).</summary>
    public static readonly IReadOnlyList<TimeSpan> Esperas =
    [
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(10),
    ];

    private const string MensagemDeFalhaLocal = "Não foi possível acessar os pedidos deste computador.";

    private readonly ClienteApi _api;
    private readonly ServicoDeSessao _sessao;
    private readonly RepositorioDePedidos _pedidos;
    private readonly FilaDeEnvio _fila;
    private readonly TimeProvider _relogio;
    private readonly SemaphoreSlim _umPorVez = new(1, 1);
    private readonly PausaDoServidor _pausa;

    /// <summary>Cria o enviador.</summary>
    /// <param name="pedidos">Os pedidos deste computador.</param>
    /// <param name="fila">A fila de envio no banco.</param>
    /// <param name="api">O cliente da API.</param>
    /// <param name="sessao">A sessão (permissão e vencimento).</param>
    /// <param name="relogio">O relógio (os testes injetam um).</param>
    /// <param name="pausa">A pausa do 429, compartilhada com o envio do cliente novo; <c>null</c> cria uma própria.</param>
    public EnviadorDePedidos(RepositorioDePedidos pedidos, FilaDeEnvio fila, ClienteApi api, ServicoDeSessao sessao, TimeProvider? relogio = null, PausaDoServidor? pausa = null)
    {
        ArgumentNullException.ThrowIfNull(pedidos);
        ArgumentNullException.ThrowIfNull(fila);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(sessao);

        _pedidos = pedidos;
        _fila = fila;
        _api = api;
        _sessao = sessao;
        _relogio = relogio ?? TimeProvider.System;
        _pausa = pausa ?? new PausaDoServidor();
    }

    /// <summary>Até quando o servidor pediu para esperar (429); <c>null</c> se não há pausa.</summary>
    public DateTimeOffset? PausadoAte => _pausa.PausadoAte;

    /// <summary>
    /// Volta para a fila os pedidos que ficaram em "enviando" (o app caiu no meio de uma chamada), com a mesma chave e sem consumir tentativa. O app
    /// chama isto ao abrir, mesmo sem conexão; cada ciclo também o faz antes de começar. Não faz nada enquanto um ciclo roda.
    /// </summary>
    /// <returns>Quantos pedidos voltaram para a fila.</returns>
    public int RecolocarPresosNaFila()
    {
        if (!_umPorVez.Wait(0, CancellationToken.None))
        {
            return 0;
        }

        try
        {
            return _fila.RecolocarPresosNaFila();
        }
        catch (Exception excecao) when (excecao is SqliteException or IOException)
        {
            return 0;
        }
        finally
        {
            _umPorVez.Release();
        }
    }

    /// <summary>Roda um ciclo: envia os pedidos fechados que já podem sair, um por vez, em ordem de fechamento.</summary>
    /// <param name="progresso">Recebe "pedido 2 de 3" antes de cada envio; pode ser <c>null</c>.</param>
    /// <param name="ignorarEspera"><c>true</c> ignora a espera de todos os pedidos da fila ("Enviar agora"); a pausa pedida pelo servidor (429) continua valendo.</param>
    /// <param name="cancelamento">Cancelamento.</param>
    /// <returns>O resultado do ciclo. Nunca lança.</returns>
    public async Task<ResultadoDoEnvio> EnviarPendentesAsync(IProgress<ProgressoDoEnvio>? progresso = null, bool ignorarEspera = false, CancellationToken cancelamento = default)
    {
        if (!_umPorVez.Wait(0, CancellationToken.None))
        {
            return ResultadoDoEnvio.Sem(DesfechoDoEnvio.JaEmAndamento);
        }

        try
        {
            return await ExecutarAsync(progresso, ignorarEspera, cancelamento).ConfigureAwait(false);
        }
        finally
        {
            _umPorVez.Release();
        }
    }

    /// <inheritdoc />
    public override string ToString() => nameof(EnviadorDePedidos);

    private static decimal? LerDecimal(IReadOnlyDictionary<string, string> campos, string nome) =>
        campos.TryGetValue(nome, out var texto) ? LerDecimal(texto) : null;

    private static decimal? LerDecimal(string? texto) =>
        decimal.TryParse(texto, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var valor) ? valor : null;

    private static decimal? LerTotal(JsonElement elemento) => elemento.ValueKind switch
    {
        JsonValueKind.String => LerDecimal(elemento.GetString()),
        JsonValueKind.Number => LerDecimal(elemento.GetRawText()),
        _ => null,
    };

    private static ResultadoDoEnvio Parcial(DesfechoDoEnvio desfecho, string? mensagem, List<ResultadoDoPedidoEnviado> resultados) => new(desfecho, mensagem, resultados);

    private async Task<ResultadoDoEnvio> ExecutarAsync(IProgress<ProgressoDoEnvio>? progresso, bool ignorarEspera, CancellationToken cancelamento)
    {
        var sessao = _sessao.SessaoAtual;
        if (sessao is null)
        {
            return ResultadoDoEnvio.Sem(DesfechoDoEnvio.SemSessao, "Entre na sua conta para enviar os pedidos.");
        }

        if (sessao.Vencida)
        {
            return ResultadoDoEnvio.Sem(DesfechoDoEnvio.SessaoVencida, ResultadoDoEnvio.MensagemSessaoVencida);
        }

        if (!sessao.Permissoes.Contains(PermissaoNecessaria, StringComparer.Ordinal))
        {
            return ResultadoDoEnvio.Sem(DesfechoDoEnvio.SemPermissao, ResultadoDoEnvio.MensagemSemPermissao);
        }

        if (_pausa.Vale(_relogio.GetUtcNow()))
        {
            return ResultadoDoEnvio.Sem(DesfechoDoEnvio.LimiteDeRequisicoes, "O servidor pediu para esperar um pouco. O envio recomeça sozinho.");
        }

        var resultados = new List<ResultadoDoPedidoEnviado>();
        try
        {
            _fila.RecolocarPresosNaFila();

            var tratados = new HashSet<Guid>();
            var falhasSeguidas = 0;
            var total = 0;
            var atual = 0;
            while (true)
            {
                cancelamento.ThrowIfCancellationRequested();
                var prontos = _fila.ListarProntos(_relogio.GetUtcNow(), ignorarEspera).Where(id => !tratados.Contains(id)).ToList();
                if (prontos.Count == 0)
                {
                    break;
                }

                total += prontos.Count;
                foreach (var id in prontos)
                {
                    tratados.Add(id);
                    atual++;
                    var passo = await EnviarUmAsync(id, atual, total, progresso, resultados, cancelamento).ConfigureAwait(false);
                    falhasSeguidas = passo.FalhaDoServidor ? falhasSeguidas + 1 : passo.Continuou ? 0 : falhasSeguidas;
                    if (passo.Parar is { } desfecho)
                    {
                        return Parcial(desfecho, passo.Mensagem, resultados);
                    }

                    if (falhasSeguidas >= LimiteDeFalhasSeguidas)
                    {
                        return Parcial(DesfechoDoEnvio.ServidorComProblema, "O servidor não conseguiu atender agora. O envio tenta de novo mais tarde.", resultados);
                    }
                }
            }

            return Parcial(DesfechoDoEnvio.Concluido, null, resultados);
        }
        catch (OperationCanceledException)
        {
            return Parcial(DesfechoDoEnvio.Cancelado, null, resultados);
        }
        catch (Exception excecao) when (excecao is SqliteException or IOException)
        {
            return Parcial(DesfechoDoEnvio.Erro, MensagemDeFalhaLocal, resultados);
        }
        catch (Exception)
        {
            // Fronteira com a interface: qualquer surpresa vira um ciclo com erro. Um pedido que ficou "enviando" volta à fila no começo do próximo ciclo.
            return Parcial(DesfechoDoEnvio.Erro, "Não foi possível enviar os pedidos agora.", resultados);
        }
    }

    private async Task<PassoDoEnvio> EnviarUmAsync(
        Guid id,
        int atual,
        int total,
        IProgress<ProgressoDoEnvio>? progresso,
        List<ResultadoDoPedidoEnviado> resultados,
        CancellationToken cancelamento)
    {
        var pedido = _pedidos.Obter(id);
        if (pedido is null || !pedido.EstaFechado)
        {
            // O vendedor reabriu ou excluiu o pedido depois de a lista ser lida: não é mais da fila.
            return PassoDoEnvio.Seguir;
        }

        if (pedido.ClienteId < 0 || pedido.ClienteEnderecoId < 0)
        {
            // O cliente (ou o endereço dele) só existe neste computador: o servidor não o conhece e o pedido nunca vai com id local. Espera o cadastro do
            // cliente concluir, sem gastar tentativa e sem recusar o pedido.
            _fila.AguardarCadastroDoCliente(id, TextosDoEnvio.AguardandoOCadastroDoCliente);

            return PassoDoEnvio.Parado;
        }

        JsonObject corpo;
        try
        {
            corpo = MontadorDoCorpoDoPedido.Montar(pedido);
        }
        catch (InvalidOperationException)
        {
            const string mensagem = "O pedido está incompleto e não pode ser enviado. Corrija e feche de novo.";
            if (_fila.GravarRecusado(id, new RecusaDoServidor("pedido_incompleto", mensagem, new Dictionary<string, IReadOnlyList<string>>())))
            {
                resultados.Add(new ResultadoDoPedidoEnviado(id, pedido.NumeroLocal, SituacaoDoEnvioDoPedido.Recusado, mensagem));
            }

            return PassoDoEnvio.Seguir;
        }

        var chave = _fila.Obter(id)?.ChaveDeIdempotencia ?? Guid.NewGuid().ToString("D", CultureInfo.InvariantCulture);
        progresso?.Report(new ProgressoDoEnvio(atual, total, pedido.NumeroLocal));

        // O commit de "enviando" vem ANTES da chamada: se o app cair daqui em diante, o pedido não fica "fechado" como se nada tivesse acontecido.
        if (!_fila.MarcarEnviando(id, chave))
        {
            return PassoDoEnvio.Seguir;
        }

        ResultadoApi<RespostaDoEnvio> resposta;
        try
        {
            resposta = await _api.PostarAsync<RespostaDoEnvio>("/pedidos-venda", corpo, new OpcoesDaChamada { ChaveDeIdempotencia = chave }, cancelamento).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _fila.DevolverAFila(id, consumirTentativa: false, ultimoErro: null, proximaTentativaEm: null);

            throw;
        }

        return Tratar(id, pedido.NumeroLocal, resposta, resultados);
    }

    private PassoDoEnvio Tratar(Guid id, int numeroLocal, ResultadoApi<RespostaDoEnvio> resposta, List<ResultadoDoPedidoEnviado> resultados)
    {
        var agora = _relogio.GetUtcNow();

        if (resposta.Sucesso)
        {
            var dados = resposta.Valor.Data;
            if (dados is null || dados.Id <= 0)
            {
                return Adiar(id, numeroLocal, "Resposta inesperada do servidor (código 200).", resultados);
            }

            var aceito = new RespostaDoServidor(dados.Id, dados.Status, dados.MotivoBloqueio, LerTotal(dados.TotalDoServidor), dados.Repetido);
            if (_fila.GravarEnviado(id, aceito, agora))
            {
                resultados.Add(new ResultadoDoPedidoEnviado(id, numeroLocal, SituacaoDoEnvioDoPedido.Enviado, null, dados.Repetido));
            }

            return PassoDoEnvio.Seguir;
        }

        if (resposta.FalhaDeConexao)
        {
            const string mensagem = "Sem conexão com o servidor.";
            Adiar(id, numeroLocal, mensagem, resultados);

            return PassoDoEnvio.ParadaPor(DesfechoDoEnvio.SemConexao, mensagem);
        }

        var erro = resposta.Erro!;
        switch (erro.Status)
        {
            case 401:
                _fila.DevolverAFila(id, consumirTentativa: false, ultimoErro: null, proximaTentativaEm: null);

                return PassoDoEnvio.ParadaPor(DesfechoDoEnvio.SessaoVencida, ResultadoDoEnvio.MensagemSessaoVencida);
            case 403:
                _fila.DevolverAFila(id, consumirTentativa: false, ultimoErro: null, proximaTentativaEm: null);

                return PassoDoEnvio.ParadaPor(DesfechoDoEnvio.SemPermissao, ResultadoDoEnvio.MensagemSemPermissao);
            case 429:
            {
                var ate = agora + (erro.EsperarPor is { } espera && espera > TimeSpan.Zero ? espera : Esperas[0]);
                _fila.DevolverAFila(id, consumirTentativa: false, ultimoErro: "O servidor pediu para esperar um pouco.", proximaTentativaEm: ate);
                _pausa.Pausar(ate);

                resultados.Add(new ResultadoDoPedidoEnviado(id, numeroLocal, SituacaoDoEnvioDoPedido.Adiado, "O servidor pediu para esperar um pouco."));

                return PassoDoEnvio.ParadaPor(DesfechoDoEnvio.LimiteDeRequisicoes, "O servidor pediu para esperar um pouco. O envio recomeça sozinho.");
            }

            case 409 when string.Equals(erro.Codigo, "idempotency_in_progress", StringComparison.Ordinal):
            {
                // O servidor ainda processa a chamada anterior com esta chave: não é recusa nem falha do pedido, só esperar e repetir.
                var espera = erro.EsperarPor is { } sugerida && sugerida > EsperaDoServidorOcupado ? sugerida : EsperaDoServidorOcupado;
                _fila.DevolverAFila(id, consumirTentativa: false, ultimoErro: "O servidor ainda está processando este pedido.", proximaTentativaEm: agora + espera);
                resultados.Add(new ResultadoDoPedidoEnviado(id, numeroLocal, SituacaoDoEnvioDoPedido.Adiado, "O servidor ainda está processando este pedido."));

                return PassoDoEnvio.Seguir;
            }

            case 409:
            case 422:
            {
                var recusa = new RecusaDoServidor(erro.Codigo, erro.Mensagem, erro.ErrosPorCampo, LerDecimal(erro.CamposExtras, "preco_minimo"), LerDecimal(erro.CamposExtras, "preco_final"));
                if (_fila.GravarRecusado(id, recusa))
                {
                    resultados.Add(new ResultadoDoPedidoEnviado(id, numeroLocal, SituacaoDoEnvioDoPedido.Recusado, erro.Mensagem));
                }

                return PassoDoEnvio.Seguir;
            }

            case >= 500:
                return Adiar(id, numeroLocal, "O servidor não conseguiu atender agora.", resultados);
            default:
                return Adiar(id, numeroLocal, $"Resposta inesperada do servidor (código {erro.Status.ToString(CultureInfo.InvariantCulture)}).", resultados);
        }
    }

    /// <summary>Devolve o pedido à fila consumindo uma tentativa, com a espera crescente.</summary>
    private PassoDoEnvio Adiar(Guid id, int numeroLocal, string motivo, List<ResultadoDoPedidoEnviado> resultados)
    {
        var tentativas = _fila.Tentativas(id) + 1;
        var espera = Esperas[Math.Min(tentativas, Esperas.Count) - 1];
        _fila.DevolverAFila(id, consumirTentativa: true, ultimoErro: motivo, proximaTentativaEm: _relogio.GetUtcNow() + espera);
        resultados.Add(new ResultadoDoPedidoEnviado(id, numeroLocal, SituacaoDoEnvioDoPedido.Adiado, motivo));

        return PassoDoEnvio.Falha;
    }

    /// <summary>O que o ciclo faz depois de tratar um pedido.</summary>
    /// <param name="Parar">O desfecho que encerra o ciclo, ou <c>null</c> para seguir para o próximo pedido.</param>
    /// <param name="Mensagem">A mensagem do desfecho que encerra o ciclo.</param>
    /// <param name="FalhaDoServidor"><c>true</c> se o servidor falhou (5xx ou resposta inesperada): conta para o limite de falhas seguidas.</param>
    /// <param name="Continuou"><c>true</c> se o pedido foi decidido (aceito ou recusado): zera a contagem de falhas seguidas.</param>
    private readonly record struct PassoDoEnvio(DesfechoDoEnvio? Parar, string? Mensagem, bool FalhaDoServidor, bool Continuou)
    {
        public static PassoDoEnvio Seguir => new(null, null, false, true);

        public static PassoDoEnvio Falha => new(null, null, true, false);

        /// <summary>O pedido ficou onde estava (aguardando o cadastro do cliente): não conta como decidido nem como falha.</summary>
        public static PassoDoEnvio Parado => new(null, null, false, false);

        public static PassoDoEnvio ParadaPor(DesfechoDoEnvio desfecho, string mensagem) => new(desfecho, mensagem, false, false);
    }
}
