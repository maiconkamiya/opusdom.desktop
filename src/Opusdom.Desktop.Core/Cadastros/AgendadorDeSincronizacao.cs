using System;
using System.Threading;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>
/// Decide quando sincronizar. Gatilhos automáticos: logo depois do login, ao abrir o app com sessão em dia e conexão, quando o monitor volta a
/// <see cref="EstadoDeConexao.Conectado"/> depois de uma queda e a cada 10 minutos enquanto conectado; mais o pedido do usuário
/// (<see cref="SincronizarAgoraAsync"/>). Nenhum gatilho automático roda com a sessão vencida ou sem conexão. Também guarda o andamento do ciclo
/// em curso, para a tela mostrar "Sincronizando clientes 1.200 de 5.000" mesmo quando o ciclo foi automático.
/// </summary>
public sealed class AgendadorDeSincronizacao : IDisposable
{
    /// <summary>O intervalo do ciclo periódico.</summary>
    public static readonly TimeSpan IntervaloPadrao = TimeSpan.FromMinutes(10);

    private readonly SincronizadorDeCadastros _sincronizador;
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
    private bool _descartado;
    private bool _emAndamento;
    private ProgressoDaSincronizacao? _progresso;
    private ResultadoDaSincronizacao? _ultimoResultado;

    /// <summary>Cria o agendador e começa a ouvir a sessão e o monitor.</summary>
    /// <param name="sincronizador">O sincronizador.</param>
    /// <param name="sessao">A sessão.</param>
    /// <param name="monitor">O monitor de conexão.</param>
    /// <param name="agendador">O agendador do ciclo periódico (nos testes, um falso).</param>
    /// <param name="intervalo">O intervalo do ciclo periódico; <c>null</c> usa <see cref="IntervaloPadrao"/>.</param>
    public AgendadorDeSincronizacao(
        SincronizadorDeCadastros sincronizador,
        ServicoDeSessao sessao,
        MonitorDeConexao monitor,
        IAgendador agendador,
        TimeSpan? intervalo = null)
    {
        ArgumentNullException.ThrowIfNull(sincronizador);
        ArgumentNullException.ThrowIfNull(sessao);
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(agendador);

        _sincronizador = sincronizador;
        _sessao = sessao;
        _monitor = monitor;
        _agendador = agendador;
        _intervalo = intervalo ?? IntervaloPadrao;
        _sessaoEmDia = EstaEmDia(sessao.SessaoAtual);
        _conexaoAnterior = monitor.Estado;
        _sessao.Alterada += AoMudarASessao;
        _monitor.Alterado += AoMudarAConexao;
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

    /// <summary>O último andamento reportado pelo ciclo em curso.</summary>
    public ProgressoDaSincronizacao? Progresso
    {
        get
        {
            lock (_trava)
            {
                return _progresso;
            }
        }
    }

    /// <summary>O resultado do último ciclo que terminou (qualquer desfecho, menos <see cref="DesfechoDaSincronizacao.JaEmAndamento"/>).</summary>
    public ResultadoDaSincronizacao? UltimoResultado
    {
        get
        {
            lock (_trava)
            {
                return _ultimoResultado;
            }
        }
    }

    /// <summary>
    /// Liga o ciclo periódico e, se a sessão está em dia e há conexão, dispara um ciclo. O app chama isto ao abrir, depois de renovar o perfil.
    /// </summary>
    /// <returns>O ciclo disparado, ou uma tarefa concluída se nada foi disparado.</returns>
    public Task AoAbrirOAppAsync()
    {
        lock (_trava)
        {
            if (_descartado)
            {
                return Task.CompletedTask;
            }

            _repeticao ??= _agendador.Repetir(_intervalo, AoPassarOIntervalo);
        }

        return DispararSeAutomatico();
    }

    /// <summary>
    /// Sincroniza agora, a pedido do usuário. Não exige conexão conhecida (a própria chamada descobre), mas segue as regras do sincronizador: sem
    /// sessão em dia ou sem permissão não faz nada. Se já há um ciclo, devolve <see cref="DesfechoDaSincronizacao.JaEmAndamento"/>.
    /// </summary>
    /// <returns>O resultado do ciclo.</returns>
    public Task<ResultadoDaSincronizacao> SincronizarAgoraAsync() => Disparar();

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

        _sessao.Alterada -= AoMudarASessao;
        _monitor.Alterado -= AoMudarAConexao;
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
    public override string ToString() => nameof(AgendadorDeSincronizacao);

    private static bool EstaEmDia(Sessao.Sessao? sessao) => sessao is { Vencida: false };

    private bool PodeAutomatico() => EstaEmDia(_sessao.SessaoAtual) && _monitor.Estado == EstadoDeConexao.Conectado;

    private Task AoPassarOIntervalo() => DispararSeAutomatico();

    private Task DispararSeAutomatico()
    {
        if (!PodeAutomatico())
        {
            return Task.CompletedTask;
        }

        return Disparar();
    }

    private void AoMudarASessao()
    {
        var atual = _sessao.SessaoAtual;
        var emDia = EstaEmDia(atual);
        bool entrouEmDia;
        lock (_trava)
        {
            entrouEmDia = !_sessaoEmDia && emDia;
            _sessaoEmDia = emDia;
            if (atual is null)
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

    /// <summary>Inicia um ciclo em segundo plano. Se já há um em curso, devolve o resultado "já em andamento" sem criar outro.</summary>
    private Task<ResultadoDaSincronizacao> Disparar()
    {
        CancellationTokenSource cancelamento;
        Task<ResultadoDaSincronizacao> ciclo;
        lock (_trava)
        {
            if (_descartado)
            {
                return Task.FromResult(ResultadoDaSincronizacao.Sem(DesfechoDaSincronizacao.Cancelada));
            }

            if (_emAndamento)
            {
                return Task.FromResult(ResultadoDaSincronizacao.Sem(DesfechoDaSincronizacao.JaEmAndamento));
            }

            _emAndamento = true;
            _progresso = null;
            cancelamento = new CancellationTokenSource();
            _cancelamentoAtual = cancelamento;
            ciclo = Task.Run(() => ExecutarCicloAsync(cancelamento));
            _cicloAtual = ciclo;
        }

        Alterado?.Invoke();

        return ciclo;
    }

    private async Task<ResultadoDaSincronizacao> ExecutarCicloAsync(CancellationTokenSource cancelamento)
    {
        ResultadoDaSincronizacao resultado;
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
            resultado = await _sincronizador.SincronizarAsync(progresso, cancelamento.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Fronteira com a interface: o sincronizador não lança, mas um ciclo em segundo plano que falhasse por surpresa deixaria o estado "em
            // andamento" preso para sempre. O resultado vira um erro genérico e o próximo ciclo tenta de novo.
            resultado = ResultadoDaSincronizacao.Sem(DesfechoDaSincronizacao.Erro, "Não foi possível atualizar os cadastros agora.");
        }
        finally
        {
            // Quem cancela o faz sob a trava e só enquanto o campo aponta para ele; tirado daqui, ninguém mais o alcança e ele pode ser descartado.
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
            _progresso = null;
            _ultimoResultado = resultado;
        }

        Alterado?.Invoke();

        return resultado;
    }

    /// <summary>Um <see cref="IProgress{T}"/> que roda o tratador na hora, na thread de quem reporta (o <see cref="Progress{T}"/> do .NET posta e perde a ordem em testes).</summary>
    private sealed class ProgressoSincrono(Action<ProgressoDaSincronizacao> tratador) : IProgress<ProgressoDaSincronizacao>
    {
        public void Report(ProgressoDaSincronizacao value) => tratador(value);
    }
}
