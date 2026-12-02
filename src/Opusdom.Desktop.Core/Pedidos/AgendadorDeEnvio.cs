using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>
/// Decide quando enviar. Gatilhos automáticos: ao fechar um pedido, ao abrir o app com sessão em dia e conexão, quando o monitor volta a
/// <see cref="EstadoDeConexao.Conectado"/> depois de uma queda, depois do login e na hora da próxima tentativa agendada (um alarme armado para a menor
/// espera da fila, com no mínimo 5 s); mais o pedido do vendedor (<see cref="EnviarAgoraAsync"/>, que ignora a espera de todos os pedidos). Nenhum
/// gatilho automático roda com a sessão vencida ou sem conexão. Um gatilho que chega com um ciclo em curso não se perde: o ciclo roda mais uma vez
/// quando terminar. O envio <b>não</b> espera a sincronização dos cadastros nem depende dela. Também guarda o andamento do ciclo em curso, para o cabeçalho
/// mostrar "Enviando pedido 2 de 3".
/// </summary>
public sealed class AgendadorDeEnvio : IDisposable
{
    /// <summary>A menor espera do alarme da próxima tentativa.</summary>
    public static readonly TimeSpan EsperaMinimaDoAlarme = TimeSpan.FromSeconds(5);

    private readonly EnviadorDePedidos _enviador;
    private readonly EnviadorDeClientes? _clientes;
    private readonly RepositorioDeClientesPendentes? _repositorioDeClientes;
    private readonly RepositorioDePedidos _pedidos;
    private readonly FilaDeEnvio _fila;
    private readonly ServicoDeSessao _sessao;
    private readonly MonitorDeConexao _monitor;
    private readonly IAlarme _alarme;
    private readonly TimeProvider _relogio;
    private readonly object _trava = new();
    private Task _cicloAtual = Task.CompletedTask;
    private CancellationTokenSource? _cancelamentoAtual;
    private IDisposable? _alarmeArmado;
    private bool _sessaoEmDia;
    private EstadoDeConexao _conexaoAnterior;
    private bool _descartado;
    private bool _emAndamento;
    private bool _repetir;
    private ProgressoDoEnvio? _progresso;
    private ResultadoDoEnvio? _ultimoResultado;

    /// <summary>Cria o agendador e começa a ouvir os pedidos, a sessão e o monitor.</summary>
    /// <param name="enviador">O enviador.</param>
    /// <param name="pedidos">Os pedidos (avisam quando um é fechado).</param>
    /// <param name="fila">A fila de envio no banco (diz quando é a próxima tentativa).</param>
    /// <param name="sessao">A sessão.</param>
    /// <param name="monitor">O monitor de conexão.</param>
    /// <param name="alarme">O alarme da próxima tentativa (nos testes, um falso).</param>
    /// <param name="relogio">O relógio (os testes injetam um).</param>
    /// <param name="clientes">O enviador dos clientes cadastrados offline, que roda antes dos pedidos em cada ciclo; <c>null</c> se não há cadastro de cliente.</param>
    /// <param name="repositorioDeClientes">Os clientes pendentes (avisam quando um é criado e dizem a próxima tentativa); vai junto com <paramref name="clientes"/>.</param>
    public AgendadorDeEnvio(
        EnviadorDePedidos enviador,
        RepositorioDePedidos pedidos,
        FilaDeEnvio fila,
        ServicoDeSessao sessao,
        MonitorDeConexao monitor,
        IAlarme alarme,
        TimeProvider? relogio = null,
        EnviadorDeClientes? clientes = null,
        RepositorioDeClientesPendentes? repositorioDeClientes = null)
    {
        ArgumentNullException.ThrowIfNull(enviador);
        ArgumentNullException.ThrowIfNull(pedidos);
        ArgumentNullException.ThrowIfNull(fila);
        ArgumentNullException.ThrowIfNull(sessao);
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(alarme);

        _enviador = enviador;
        _clientes = clientes;
        _repositorioDeClientes = repositorioDeClientes;
        _pedidos = pedidos;
        _fila = fila;
        _sessao = sessao;
        _monitor = monitor;
        _alarme = alarme;
        _relogio = relogio ?? TimeProvider.System;
        _sessaoEmDia = EstaEmDia(sessao.SessaoAtual);
        _conexaoAnterior = monitor.Estado;
        _pedidos.PedidoFechado += AoFecharUmPedido;
        if (_repositorioDeClientes is not null)
        {
            _repositorioDeClientes.ClienteCriado += AoCriarUmCliente;
        }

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

    /// <summary>O andamento do ciclo em curso ("pedido 2 de 3").</summary>
    public ProgressoDoEnvio? Progresso
    {
        get
        {
            lock (_trava)
            {
                return _progresso;
            }
        }
    }

    /// <summary>O resultado do último ciclo que terminou (qualquer desfecho, menos <see cref="DesfechoDoEnvio.JaEmAndamento"/>).</summary>
    public ResultadoDoEnvio? UltimoResultado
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
    /// O que o app faz ao abrir: volta para a fila o pedido que ficou "enviando" (mesmo sem conexão), arma o alarme da próxima tentativa e, se a sessão
    /// está em dia e há conexão, dispara um ciclo.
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
        }

        _enviador.RecolocarPresosNaFila();
        _clientes?.RecolocarPresosNaFila();
        Rearmar();

        return DispararSeAutomatico();
    }

    /// <summary>
    /// Envia agora, a pedido do vendedor, ignorando a espera de todos os pedidos da fila. Não exige conexão conhecida (a própria chamada descobre), mas
    /// segue as regras do enviador: sem sessão em dia ou sem permissão não faz nada. Se já há um ciclo, devolve <see cref="DesfechoDoEnvio.JaEmAndamento"/>.
    /// </summary>
    /// <returns>O resultado do ciclo.</returns>
    public Task<ResultadoDoEnvio> EnviarAgoraAsync() => Disparar(automatico: false, ignorarEspera: true);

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
            _alarmeArmado?.Dispose();
            _alarmeArmado = null;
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
            _alarmeArmado?.Dispose();
            _alarmeArmado = null;
            _cancelamentoAtual?.Cancel();
            ciclo = _cicloAtual;
        }

        _pedidos.PedidoFechado -= AoFecharUmPedido;
        if (_repositorioDeClientes is not null)
        {
            _repositorioDeClientes.ClienteCriado -= AoCriarUmCliente;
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
    public override string ToString() => nameof(AgendadorDeEnvio);

    private static bool EstaEmDia(Sessao.Sessao? sessao) => sessao is { Vencida: false };

    private bool PodeAutomatico() => EstaEmDia(_sessao.SessaoAtual) && _monitor.Estado == EstadoDeConexao.Conectado;

    private Task DispararSeAutomatico()
    {
        if (!PodeAutomatico())
        {
            return Task.CompletedTask;
        }

        return Disparar(automatico: true, ignorarEspera: false);
    }

    private void AoFecharUmPedido(Guid id) => _ = DispararSeAutomatico();

    private void AoCriarUmCliente(long idLocal) => _ = DispararSeAutomatico();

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

    /// <summary>Inicia um ciclo em segundo plano. Se já há um em curso, o gatilho automático fica anotado e o ciclo roda de novo quando terminar.</summary>
    private Task<ResultadoDoEnvio> Disparar(bool automatico, bool ignorarEspera)
    {
        CancellationTokenSource cancelamento;
        Task<ResultadoDoEnvio> ciclo;
        lock (_trava)
        {
            if (_descartado)
            {
                return Task.FromResult(ResultadoDoEnvio.Sem(DesfechoDoEnvio.Cancelado));
            }

            if (_emAndamento)
            {
                if (automatico)
                {
                    _repetir = true;
                }

                return Task.FromResult(ResultadoDoEnvio.Sem(DesfechoDoEnvio.JaEmAndamento));
            }

            _emAndamento = true;
            _repetir = false;
            _progresso = null;
            cancelamento = new CancellationTokenSource();
            _cancelamentoAtual = cancelamento;
            ciclo = Task.Run(() => ExecutarCicloAsync(cancelamento, ignorarEspera));
            _cicloAtual = ciclo;
        }

        Alterado?.Invoke();

        return ciclo;
    }

    private async Task<ResultadoDoEnvio> ExecutarCicloAsync(CancellationTokenSource cancelamento, bool ignorarEspera)
    {
        ResultadoDoEnvio resultado;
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
            resultado = await EnviarEtapasAsync(progresso, ignorarEspera, cancelamento.Token).ConfigureAwait(false);

            // Um gatilho automático que chegou durante o ciclo (por exemplo, um pedido fechado agora) roda mais uma vez, se o ciclo terminou limpo.
            while (true)
            {
                bool repetir;
                lock (_trava)
                {
                    repetir = _repetir;
                    _repetir = false;
                }

                if (!repetir || resultado.Desfecho != DesfechoDoEnvio.Concluido || cancelamento.IsCancellationRequested || !PodeAutomatico())
                {
                    break;
                }

                var seguinte = await EnviarEtapasAsync(progresso, ignorarEspera: false, cancelamento.Token).ConfigureAwait(false);
                resultado = seguinte with { Pedidos = [.. resultado.Pedidos, .. seguinte.Pedidos], Clientes = [.. resultado.Clientes, .. seguinte.Clientes] };
            }
        }
        catch (Exception)
        {
            // Fronteira com a interface: o enviador não lança, mas um ciclo em segundo plano que falhasse por surpresa deixaria o estado "em andamento"
            // preso para sempre. O resultado vira um erro genérico e o próximo gatilho tenta de novo.
            resultado = ResultadoDoEnvio.Sem(DesfechoDoEnvio.Erro, "Não foi possível enviar os pedidos agora.");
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

        Rearmar();
        Alterado?.Invoke();

        return resultado;
    }

    /// <summary>
    /// As duas etapas de um ciclo. Primeiro os clientes cadastrados offline (cada um promovido já vale para os pedidos que o usam, que saem logo em seguida
    /// no mesmo ciclo); depois os pedidos. Sessão vencida ou ciclo cancelado na etapa dos clientes encerram o ciclo; qualquer outro problema dos clientes
    /// (sem permissão, sem conexão, 429, servidor) não impede os pedidos de clientes já cadastrados, e só vira o desfecho do ciclo se os pedidos concluíram.
    /// </summary>
    private async Task<ResultadoDoEnvio> EnviarEtapasAsync(IProgress<ProgressoDoEnvio> progresso, bool ignorarEspera, CancellationToken cancelamento)
    {
        ResultadoDoEnvioDeClientes? deClientes = null;
        if (_clientes is not null)
        {
            deClientes = await _clientes.EnviarPendentesAsync(ignorarEspera, cancelamento).ConfigureAwait(false);
            if (deClientes.Desfecho is DesfechoDoEnvio.Cancelado or DesfechoDoEnvio.SessaoVencida or DesfechoDoEnvio.SemSessao)
            {
                return ResultadoDoEnvio.Sem(deClientes.Desfecho, deClientes.Mensagem) with { Clientes = deClientes.Clientes };
            }
        }

        var dePedidos = await _enviador.EnviarPendentesAsync(progresso, ignorarEspera, cancelamento).ConfigureAwait(false);
        if (deClientes is null)
        {
            return dePedidos;
        }

        var comClientes = dePedidos with { Clientes = deClientes.Clientes };
        if (dePedidos.Desfecho == DesfechoDoEnvio.Concluido && deClientes.Desfecho is not (DesfechoDoEnvio.Concluido or DesfechoDoEnvio.JaEmAndamento))
        {
            comClientes = comClientes with { Desfecho = deClientes.Desfecho, Mensagem = deClientes.Mensagem };
        }

        return comClientes;
    }

    /// <summary>Arma o alarme para a menor espera futura da fila (no mínimo 5 s) e desarma o anterior.</summary>
    private void Rearmar()
    {
        DateTimeOffset? proxima;
        var agora = _relogio.GetUtcNow();
        try
        {
            proxima = _fila.ProximaTentativaDepoisDe(agora);
            if (_repositorioDeClientes?.ProximaTentativaDepoisDe(agora) is { } doCliente && (proxima is not { } dosPedidos || doCliente < dosPedidos))
            {
                proxima = doCliente;
            }
        }
        catch (Exception excecao) when (excecao is SqliteException or System.IO.IOException)
        {
            // O banco pode estar sendo recriado (sair da conta): sem alarme até o próximo gatilho.
            proxima = null;
        }

        lock (_trava)
        {
            _alarmeArmado?.Dispose();
            _alarmeArmado = null;
            if (_descartado || proxima is not { } quando)
            {
                return;
            }

            var espera = quando - agora;
            _alarmeArmado = _alarme.Armar(espera < EsperaMinimaDoAlarme ? EsperaMinimaDoAlarme : espera, AoDispararOAlarme);
        }
    }

    private Task AoDispararOAlarme()
    {
        lock (_trava)
        {
            _alarmeArmado = null;
        }

        return DispararSeAutomatico();
    }

    /// <summary>Um <see cref="IProgress{T}"/> que roda o tratador na hora, na thread de quem reporta (o <see cref="Progress{T}"/> do .NET posta e perde a ordem em testes).</summary>
    private sealed class ProgressoSincrono(Action<ProgressoDoEnvio> tratador) : IProgress<ProgressoDoEnvio>
    {
        public void Report(ProgressoDoEnvio value) => tratador(value);
    }
}
