using System;
using System.Threading;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>
/// Decide quando acompanhar os pedidos enviados. Gatilhos automáticos: logo depois de um envio com sucesso (para pegar a primeira atualização do
/// servidor), ao abrir o app com sessão em dia e conexão, quando o monitor volta a <see cref="EstadoDeConexao.Conectado"/> depois de uma queda, depois do
/// login e a cada 10 minutos enquanto conectado; mais o pedido do vendedor (<see cref="AtualizarAgoraAsync"/>, "Atualizar status"). Nenhum gatilho
/// automático roda com a sessão vencida ou sem conexão. Um gatilho automático que chega com um ciclo em curso não se perde: o ciclo roda mais uma vez
/// quando terminar. Também guarda o andamento do ciclo em curso e o resultado do último.
/// </summary>
public sealed class AgendadorDeAcompanhamento : IDisposable
{
    /// <summary>O intervalo do ciclo periódico.</summary>
    public static readonly TimeSpan IntervaloPadrao = TimeSpan.FromMinutes(10);

    private readonly AcompanhadorDePedidos _acompanhador;
    private readonly AgendadorDeEnvio _envio;
    private readonly ServicoDeSessao _sessao;
    private readonly MonitorDeConexao _monitor;
    private readonly IAgendador _agendador;
    private readonly TimeSpan _intervalo;
    private readonly object _trava = new();
    private Task _cicloAtual = Task.CompletedTask;
    private CancellationTokenSource? _cancelamentoAtual;
    private IDisposable? _repeticao;
    private bool _sessaoEmDia;
    private EstadoDeConexao _conexaoAnterior;
    private ResultadoDoEnvio? _ultimoEnvioVisto;
    private bool _descartado;
    private bool _emAndamento;
    private bool _repetir;
    private ProgressoDoAcompanhamento? _progresso;
    private ResultadoDoAcompanhamento? _ultimoResultado;

    /// <summary>Cria o agendador e começa a ouvir o envio, a sessão e o monitor.</summary>
    /// <param name="acompanhador">O acompanhador.</param>
    /// <param name="envio">O agendador do envio (avisa quando um pedido acaba de ser enviado).</param>
    /// <param name="sessao">A sessão.</param>
    /// <param name="monitor">O monitor de conexão.</param>
    /// <param name="agendador">O agendador do ciclo periódico (nos testes, um falso).</param>
    /// <param name="intervalo">O intervalo do ciclo periódico; <c>null</c> usa <see cref="IntervaloPadrao"/>.</param>
    public AgendadorDeAcompanhamento(
        AcompanhadorDePedidos acompanhador,
        AgendadorDeEnvio envio,
        ServicoDeSessao sessao,
        MonitorDeConexao monitor,
        IAgendador agendador,
        TimeSpan? intervalo = null)
    {
        ArgumentNullException.ThrowIfNull(acompanhador);
        ArgumentNullException.ThrowIfNull(envio);
        ArgumentNullException.ThrowIfNull(sessao);
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(agendador);

        _acompanhador = acompanhador;
        _envio = envio;
        _sessao = sessao;
        _monitor = monitor;
        _agendador = agendador;
        _intervalo = intervalo ?? IntervaloPadrao;
        _sessaoEmDia = EstaEmDia(sessao.SessaoAtual);
        _conexaoAnterior = monitor.Estado;
        _ultimoEnvioVisto = envio.UltimoResultado;
        _envio.Alterado += AoMudarOEnvio;
        _sessao.Alterada += AoMudarASessao;
        _monitor.Alterado += AoMudarAConexao;
        _acompanhador.SemPermissaoAlterada += AoMudarASemPermissao;
    }

    /// <summary>Disparado quando o andamento, o resultado ou o estado "em andamento" mudam. Pode vir de qualquer thread.</summary>
    public event Action? Alterado;

    /// <summary>Há um ciclo em andamento.</summary>
    public bool EmAndamento
    {
        get
        {
            lock (_trava)
            {
                return _emAndamento;
            }
        }
    }

    /// <summary>O andamento do ciclo em curso ("2 de 100").</summary>
    public ProgressoDoAcompanhamento? Progresso
    {
        get
        {
            lock (_trava)
            {
                return _progresso;
            }
        }
    }

    /// <summary>O resultado do último ciclo que terminou (qualquer desfecho, menos <see cref="DesfechoDoAcompanhamento.JaEmAndamento"/>).</summary>
    public ResultadoDoAcompanhamento? UltimoResultado
    {
        get
        {
            lock (_trava)
            {
                return _ultimoResultado;
            }
        }
    }

    /// <summary>O servidor já respondeu 403 neste login: a conta não pode consultar o andamento dos pedidos.</summary>
    public bool SemPermissaoParaConsultar => _acompanhador.SemPermissaoParaConsultar;

    /// <summary>Liga o ciclo periódico e, se a sessão está em dia e há conexão, dispara um ciclo. O app chama isto ao abrir, depois de renovar o perfil.</summary>
    /// <returns>O ciclo disparado, ou uma tarefa concluída se nada foi disparado.</returns>
    public Task AoAbrirOAppAsync()
    {
        lock (_trava)
        {
            if (_descartado)
            {
                return Task.CompletedTask;
            }

            _repeticao ??= _agendador.Repetir(_intervalo, DispararSeAutomatico);
        }

        return DispararSeAutomatico();
    }

    /// <summary>
    /// Atualiza agora, a pedido do vendedor ("Atualizar status"). Segue as regras do acompanhador: sem sessão em dia, sem permissão ou sem conexão não
    /// consulta. Se já há um ciclo, devolve <see cref="DesfechoDoAcompanhamento.JaEmAndamento"/>.
    /// </summary>
    /// <returns>O resultado do ciclo.</returns>
    public Task<ResultadoDoAcompanhamento> AtualizarAgoraAsync() => Disparar(automatico: false);

    /// <summary>Espera o ciclo em curso (se houver) terminar.</summary>
    /// <returns>Conclui quando não há ciclo em curso.</returns>
    public Task AguardarCicloAsync()
    {
        lock (_trava)
        {
            return _cicloAtual;
        }
    }

    /// <summary>Cancela o ciclo em curso e espera ele terminar. Quem vai apagar o banco (sair da conta) chama isto antes.</summary>
    /// <returns>Conclui quando o ciclo parou.</returns>
    public Task PararAsync()
    {
        Task ciclo;
        lock (_trava)
        {
            _cancelamentoAtual?.Cancel();
            ciclo = _cicloAtual;
        }

        return ciclo;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Task ciclo;
        lock (_trava)
        {
            if (_descartado)
            {
                return;
            }

            _descartado = true;
            _repeticao?.Dispose();
            _repeticao = null;
            _cancelamentoAtual?.Cancel();
            ciclo = _cicloAtual;
        }

        _envio.Alterado -= AoMudarOEnvio;
        _sessao.Alterada -= AoMudarASessao;
        _monitor.Alterado -= AoMudarAConexao;
        _acompanhador.SemPermissaoAlterada -= AoMudarASemPermissao;
        try
        {
            ciclo.Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
            // O ciclo nunca lança; qualquer surpresa ao encerrar o app não pode impedir o fechamento.
        }
    }

    /// <inheritdoc />
    public override string ToString() => nameof(AgendadorDeAcompanhamento);

    private static bool EstaEmDia(Sessao.Sessao? sessao) => sessao is { Vencida: false };

    private bool PodeAutomatico() => EstaEmDia(_sessao.SessaoAtual) && _monitor.Estado == EstadoDeConexao.Conectado;

    private Task DispararSeAutomatico()
    {
        if (!PodeAutomatico())
        {
            return Task.CompletedTask;
        }

        return Disparar(automatico: true);
    }

    /// <summary>Um envio terminou: se ele levou pedidos ao servidor, o primeiro status deles vem logo, sem esperar os 10 minutos.</summary>
    private void AoMudarOEnvio()
    {
        var resultado = _envio.EmAndamento ? null : _envio.UltimoResultado;
        bool novoEnvio;
        lock (_trava)
        {
            novoEnvio = resultado is not null && !ReferenceEquals(resultado, _ultimoEnvioVisto);
            if (resultado is not null)
            {
                _ultimoEnvioVisto = resultado;
            }
        }

        if (novoEnvio && resultado!.Enviados > 0)
        {
            _ = DispararSeAutomatico();
        }
    }

    private void AoMudarASessao()
    {
        var emDia = EstaEmDia(_sessao.SessaoAtual);
        bool entrouEmDia;
        lock (_trava)
        {
            entrouEmDia = !_sessaoEmDia && emDia;
            _sessaoEmDia = emDia;
            if (_sessao.SessaoAtual is null)
            {
                _cancelamentoAtual?.Cancel();
                _ultimoResultado = null;
            }
        }

        if (entrouEmDia)
        {
            _ = DispararSeAutomatico();
        }
    }

    private void AoMudarAConexao()
    {
        var estado = _monitor.Estado;
        bool voltou;
        lock (_trava)
        {
            voltou = estado == EstadoDeConexao.Conectado && _conexaoAnterior == EstadoDeConexao.SemConexao;
            _conexaoAnterior = estado;
        }

        if (voltou)
        {
            _ = DispararSeAutomatico();
        }
    }

    private void AoMudarASemPermissao() => Alterado?.Invoke();

    /// <summary>Inicia um ciclo em segundo plano. Se já há um em curso, o gatilho automático fica anotado e o ciclo roda de novo quando terminar.</summary>
    private Task<ResultadoDoAcompanhamento> Disparar(bool automatico)
    {
        CancellationTokenSource cancelamento;
        Task<ResultadoDoAcompanhamento> ciclo;
        lock (_trava)
        {
            if (_descartado)
            {
                return Task.FromResult(ResultadoDoAcompanhamento.Sem(DesfechoDoAcompanhamento.Cancelado));
            }

            if (_emAndamento)
            {
                if (automatico)
                {
                    _repetir = true;
                }

                return Task.FromResult(ResultadoDoAcompanhamento.Sem(DesfechoDoAcompanhamento.JaEmAndamento));
            }

            _emAndamento = true;
            _repetir = false;
            _progresso = null;
            cancelamento = new CancellationTokenSource();
            _cancelamentoAtual = cancelamento;
            ciclo = Task.Run(() => ExecutarCicloAsync(cancelamento));
            _cicloAtual = ciclo;
        }

        Alterado?.Invoke();

        return ciclo;
    }

    private async Task<ResultadoDoAcompanhamento> ExecutarCicloAsync(CancellationTokenSource cancelamento)
    {
        ResultadoDoAcompanhamento resultado;
        try
        {
            var progresso = new ProgressoSincrono(ao =>
            {
                lock (_trava)
                {
                    _progresso = ao;
                }

                Alterado?.Invoke();
            });
            resultado = await _acompanhador.AtualizarAsync(progresso, cancelamento.Token).ConfigureAwait(false);

            // Um gatilho automático que chegou durante o ciclo (por exemplo, um envio que terminou agora) roda mais uma vez, se o ciclo terminou limpo.
            while (true)
            {
                bool repetir;
                lock (_trava)
                {
                    repetir = _repetir;
                    _repetir = false;
                }

                if (!repetir || resultado.Desfecho != DesfechoDoAcompanhamento.Concluido || cancelamento.IsCancellationRequested || !PodeAutomatico())
                {
                    break;
                }

                var seguinte = await _acompanhador.AtualizarAsync(progresso, cancelamento.Token).ConfigureAwait(false);
                resultado = seguinte with { Pedidos = [.. resultado.Pedidos, .. seguinte.Pedidos] };
            }
        }
        catch (Exception)
        {
            // Fronteira com a interface: o acompanhador não lança, mas um ciclo em segundo plano que falhasse por surpresa deixaria o estado "em
            // andamento" preso para sempre. O resultado vira um erro genérico e o próximo gatilho tenta de novo.
            resultado = ResultadoDoAcompanhamento.Sem(DesfechoDoAcompanhamento.Erro, "Não foi possível atualizar o status dos pedidos agora.");
        }
        finally
        {
            lock (_trava)
            {
                if (ReferenceEquals(_cancelamentoAtual, cancelamento))
                {
                    _cancelamentoAtual = null;
                }
            }

            cancelamento.Dispose();
        }

        lock (_trava)
        {
            _emAndamento = false;
            _repetir = false;
            _progresso = null;
            _ultimoResultado = resultado;
        }

        Alterado?.Invoke();

        return resultado;
    }

    /// <summary>Um <see cref="IProgress{T}"/> que roda o tratador na hora, na thread de quem reporta.</summary>
    private sealed class ProgressoSincrono(Action<ProgressoDoAcompanhamento> tratador) : IProgress<ProgressoDoAcompanhamento>
    {
        public void Report(ProgressoDoAcompanhamento value) => tratador(value);
    }
}
