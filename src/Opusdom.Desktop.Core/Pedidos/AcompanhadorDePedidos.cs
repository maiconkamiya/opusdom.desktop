using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Api;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>
/// Acompanha os pedidos já enviados: consulta no servidor (<c>GET /pedidos-venda/{id}</c>, só leitura), um pedido por vez, e grava o status mais novo,
/// para o vendedor ver um pedido Bloqueado ser liberado, um Pendente virar Montado e um pedido ser concluído ou cancelado pela retaguarda. Só um ciclo
/// roda por vez e ele nunca lança exceção para a interface.
/// <list type="bullet">
/// <item>Consulta os pedidos enviados que ainda andam (status não terminal, enviados nos últimos 60 dias), no máximo 100 por ciclo, do mais antigo sem atualização para o mais novo.</item>
/// <item>200: grava status, motivo do bloqueio e total. Status diferente do gravado guarda o anterior e a data e marca "mudança não vista".</item>
/// <item>403: a conta não pode consultar o andamento (a permissão de ver pedidos pode faltar a quem só gerencia). Situação normal, sem erro: o ciclo termina e o app não tenta de novo até o próximo login.</item>
/// <item>404: o servidor não mostra mais o pedido. Marca "não encontrado" e para de consultá-lo; nunca apaga nada local.</item>
/// <item>401: a sessão vence, nada é apagado. Rede, timeout, 5xx e 429 (respeita o <c>Retry-After</c>): o ciclo termina em silêncio e a resposta de erro nunca sobrescreve um status.</item>
/// </list>
/// O token e os dados do pedido nunca vão para log nem para mensagem de erro.
/// </summary>
public sealed class AcompanhadorDePedidos : IDisposable
{
    /// <summary>A permissão de que o app precisa para acompanhar (a mesma do envio).</summary>
    public const string PermissaoNecessaria = EnviadorDePedidos.PermissaoNecessaria;

    /// <summary>Quantos pedidos, no máximo, cada ciclo consulta.</summary>
    public const int MaximoPorCiclo = 100;

    /// <summary>Só pedidos enviados há menos que isto são acompanhados.</summary>
    public static readonly TimeSpan JanelaDeAcompanhamento = TimeSpan.FromDays(60);

    /// <summary>Quanto esperar, sem <c>Retry-After</c>, depois de um 429.</summary>
    public static readonly TimeSpan EsperaPadraoDoLimite = TimeSpan.FromSeconds(30);

    private const string MensagemDeFalhaLocal = "Não foi possível acessar os pedidos deste computador.";

    private readonly RepositorioDoAcompanhamento _repositorio;
    private readonly ClienteApi _api;
    private readonly ServicoDeSessao _sessao;
    private readonly MonitorDeConexao _monitor;
    private readonly TimeProvider _relogio;
    private readonly SemaphoreSlim _umPorVez = new(1, 1);
    private readonly object _trava = new();
    private DateTimeOffset? _pausadoAte;
    private bool _semPermissaoParaConsultar;
    private bool _sessaoEmDia;

    /// <summary>Cria o acompanhador.</summary>
    /// <param name="repositorio">O que o acompanhamento guarda no banco local.</param>
    /// <param name="api">O cliente da API.</param>
    /// <param name="sessao">A sessão (permissão e vencimento).</param>
    /// <param name="monitor">O monitor de conexão (sem conexão o ciclo nem começa).</param>
    /// <param name="relogio">O relógio (os testes injetam um).</param>
    public AcompanhadorDePedidos(
        RepositorioDoAcompanhamento repositorio,
        ClienteApi api,
        ServicoDeSessao sessao,
        MonitorDeConexao monitor,
        TimeProvider? relogio = null)
    {
        ArgumentNullException.ThrowIfNull(repositorio);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(sessao);
        ArgumentNullException.ThrowIfNull(monitor);

        _repositorio = repositorio;
        _api = api;
        _sessao = sessao;
        _monitor = monitor;
        _relogio = relogio ?? TimeProvider.System;
        _sessaoEmDia = EstaEmDia(sessao.SessaoAtual);
        _sessao.Alterada += AoMudarASessao;
    }

    /// <summary>Disparado quando a memória de "a conta não pode consultar" muda (apareceu um 403 ou um novo login a limpou). Pode vir de qualquer thread.</summary>
    public event Action? SemPermissaoAlterada;

    /// <summary>O servidor já respondeu 403 neste login: o app não consulta de novo até a pessoa entrar outra vez.</summary>
    public bool SemPermissaoParaConsultar
    {
        get
        {
            lock (_trava)
            {
                return _semPermissaoParaConsultar;
            }
        }
    }

    /// <summary>Até quando o servidor pediu para esperar (429); <c>null</c> se não há pausa.</summary>
    public DateTimeOffset? PausadoAte
    {
        get
        {
            lock (_trava)
            {
                return _pausadoAte;
            }
        }
    }

    /// <summary>Roda um ciclo: consulta no servidor os pedidos enviados que ainda andam, um por vez.</summary>
    /// <param name="progresso">Recebe "2 de 100" antes de cada consulta; pode ser <c>null</c>.</param>
    /// <param name="cancelamento">Cancelamento.</param>
    /// <returns>O resultado do ciclo. Nunca lança.</returns>
    public async Task<ResultadoDoAcompanhamento> AtualizarAsync(IProgress<ProgressoDoAcompanhamento>? progresso = null, CancellationToken cancelamento = default)
    {
        if (!_umPorVez.Wait(0, CancellationToken.None))
        {
            return ResultadoDoAcompanhamento.Sem(DesfechoDoAcompanhamento.JaEmAndamento);
        }

        try
        {
            return await ExecutarAsync(progresso, cancelamento).ConfigureAwait(false);
        }
        finally
        {
            _umPorVez.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _sessao.Alterada -= AoMudarASessao;

    /// <inheritdoc />
    public override string ToString() => nameof(AcompanhadorDePedidos);

    private static bool EstaEmDia(Sessao.Sessao? sessao) => sessao is { Vencida: false };

    private static decimal? LerTotal(JsonElement elemento) => elemento.ValueKind switch
    {
        JsonValueKind.String => LerDecimal(elemento.GetString()),
        JsonValueKind.Number => LerDecimal(elemento.GetRawText()),
        _ => null,
    };

    private static decimal? LerDecimal(string? texto) =>
        decimal.TryParse(texto, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var valor) ? valor : null;

    /// <summary>
    /// Um novo login (a sessão volta a estar em dia depois de vencida, ou a conta sai e entra) esquece o 403: a permissão pode ter mudado. As
    /// atualizações de perfil com a sessão em dia não esquecem, para o app não bater no servidor a cada ciclo.
    /// </summary>
    private void AoMudarASessao()
    {
        var atual = _sessao.SessaoAtual;
        var emDia = EstaEmDia(atual);
        bool limpou;
        lock (_trava)
        {
            var novoLogin = atual is null || (!_sessaoEmDia && emDia);
            _sessaoEmDia = emDia;
            limpou = novoLogin && _semPermissaoParaConsultar;
            if (novoLogin)
            {
                _semPermissaoParaConsultar = false;
                _pausadoAte = null;
            }
        }

        if (limpou)
        {
            SemPermissaoAlterada?.Invoke();
        }
    }

    private async Task<ResultadoDoAcompanhamento> ExecutarAsync(IProgress<ProgressoDoAcompanhamento>? progresso, CancellationToken cancelamento)
    {
        var sessao = _sessao.SessaoAtual;
        if (sessao is null)
        {
            return ResultadoDoAcompanhamento.Sem(DesfechoDoAcompanhamento.SemSessao);
        }

        if (sessao.Vencida)
        {
            return ResultadoDoAcompanhamento.Sem(DesfechoDoAcompanhamento.SessaoVencida, TextosDoAcompanhamento.MensagemSessaoVencida);
        }

        if (!sessao.Permissoes.Contains(PermissaoNecessaria, StringComparer.Ordinal))
        {
            return ResultadoDoAcompanhamento.Sem(DesfechoDoAcompanhamento.SemPermissaoDaConta, TextosDoAcompanhamento.MensagemSemPermissaoDaConta);
        }

        if (SemPermissaoParaConsultar)
        {
            return ResultadoDoAcompanhamento.Sem(DesfechoDoAcompanhamento.SemPermissao, TextosDoAcompanhamento.MensagemSemPermissaoParaConsultar);
        }

        if (_monitor.Estado == EstadoDeConexao.SemConexao)
        {
            return ResultadoDoAcompanhamento.Sem(DesfechoDoAcompanhamento.SemConexao, TextosDoAcompanhamento.MensagemSemConexao);
        }

        if (PausadoAte is { } pausa && pausa > _relogio.GetUtcNow())
        {
            return ResultadoDoAcompanhamento.Sem(DesfechoDoAcompanhamento.LimiteDeRequisicoes, "O servidor pediu para esperar um pouco. A atualização recomeça sozinha.");
        }

        var resultados = new List<ResultadoDoPedidoAcompanhado>();
        try
        {
            var pedidos = _repositorio.ListarParaAcompanhar(_relogio.GetUtcNow(), MaximoPorCiclo);
            for (var indice = 0; indice < pedidos.Count; indice++)
            {
                cancelamento.ThrowIfCancellationRequested();
                progresso?.Report(new ProgressoDoAcompanhamento(indice + 1, pedidos.Count));
                if (await ConsultarUmAsync(pedidos[indice], resultados, cancelamento).ConfigureAwait(false) is { } parada)
                {
                    return new ResultadoDoAcompanhamento(parada.Desfecho, parada.Mensagem, resultados);
                }
            }

            return new ResultadoDoAcompanhamento(DesfechoDoAcompanhamento.Concluido, null, resultados);
        }
        catch (OperationCanceledException)
        {
            return new ResultadoDoAcompanhamento(DesfechoDoAcompanhamento.Cancelado, null, resultados);
        }
        catch (Exception excecao) when (excecao is SqliteException or IOException)
        {
            return new ResultadoDoAcompanhamento(DesfechoDoAcompanhamento.Erro, MensagemDeFalhaLocal, resultados);
        }
        catch (Exception)
        {
            // Fronteira com a interface: qualquer surpresa vira um ciclo com erro; o próximo gatilho tenta de novo.
            return new ResultadoDoAcompanhamento(DesfechoDoAcompanhamento.Erro, "Não foi possível atualizar o status dos pedidos agora.", resultados);
        }
    }

    /// <summary>Consulta um pedido e grava o que o servidor respondeu. Devolve a parada do ciclo, ou <c>null</c> para seguir para o próximo.</summary>
    private async Task<Parada?> ConsultarUmAsync(PedidoParaAcompanhar pedido, List<ResultadoDoPedidoAcompanhado> resultados, CancellationToken cancelamento)
    {
        var resposta = await _api
            .ObterAsync<RespostaDoShow>("/pedidos-venda/" + pedido.ServidorPedidoId.ToString(CultureInfo.InvariantCulture), cancelamento: cancelamento)
            .ConfigureAwait(false);
        var agora = _relogio.GetUtcNow();

        if (resposta.Sucesso)
        {
            var dados = resposta.Valor.Data;
            var status = StatusDoServidor.Normalizar(dados?.Status);
            if (dados is null || dados.Id != pedido.ServidorPedidoId || status.Length == 0)
            {
                // Resposta que o app não entende não pode apagar o status que ele já tem.
                return new Parada(DesfechoDoAcompanhamento.ServidorComProblema, "Resposta inesperada do servidor ao atualizar o status dos pedidos.");
            }

            var motivo = string.IsNullOrWhiteSpace(dados.MotivoBloqueio) ? null : dados.MotivoBloqueio.Trim();
            var registro = _repositorio.Registrar(pedido.Id, new StatusConsultado(status, motivo, LerTotal(dados.TotalDoServidor)), agora);
            if (registro.Gravou)
            {
                resultados.Add(registro.Mudou
                    ? new ResultadoDoPedidoAcompanhado(pedido.Id, pedido.NumeroLocal, SituacaoDoPedidoAcompanhado.Mudou, registro.StatusAnterior, registro.StatusAtual)
                    : new ResultadoDoPedidoAcompanhado(pedido.Id, pedido.NumeroLocal, SituacaoDoPedidoAcompanhado.Atualizado));
            }

            return null;
        }

        if (resposta.FalhaDeConexao)
        {
            return new Parada(DesfechoDoAcompanhamento.SemConexao, TextosDoAcompanhamento.MensagemSemConexao);
        }

        var erro = resposta.Erro!;
        switch (erro.Status)
        {
            case 401:
                return new Parada(DesfechoDoAcompanhamento.SessaoVencida, TextosDoAcompanhamento.MensagemSessaoVencida);
            case 403:
                lock (_trava)
                {
                    _semPermissaoParaConsultar = true;
                }

                SemPermissaoAlterada?.Invoke();

                return new Parada(DesfechoDoAcompanhamento.SemPermissao, TextosDoAcompanhamento.MensagemSemPermissaoParaConsultar);
            case 404:
                if (_repositorio.MarcarNaoEncontrado(pedido.Id, agora))
                {
                    resultados.Add(new ResultadoDoPedidoAcompanhado(pedido.Id, pedido.NumeroLocal, SituacaoDoPedidoAcompanhado.NaoEncontrado));
                }

                return null;
            case 429:
            {
                var ate = agora + (erro.EsperarPor is { } espera && espera > TimeSpan.Zero ? espera : EsperaPadraoDoLimite);
                lock (_trava)
                {
                    _pausadoAte = ate;
                }

                return new Parada(DesfechoDoAcompanhamento.LimiteDeRequisicoes, "O servidor pediu para esperar um pouco. A atualização recomeça sozinha.");
            }

            default:
                return new Parada(DesfechoDoAcompanhamento.ServidorComProblema, "O servidor não conseguiu atender agora. A atualização tenta de novo mais tarde.");
        }
    }

    private readonly record struct Parada(DesfechoDoAcompanhamento Desfecho, string Mensagem);
}
