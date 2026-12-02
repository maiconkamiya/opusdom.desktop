using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.Core.Atualizacao;

/// <summary>Em que ponto está a atualização.</summary>
public enum FaseDaAtualizacao
{
    /// <summary>Não há versão nova (ou ainda não se sabe).</summary>
    Nenhuma,

    /// <summary>Há uma versão nova, esperando o usuário.</summary>
    Disponivel,

    /// <summary>Baixando o instalador.</summary>
    Baixando,

    /// <summary>Conferindo o tamanho e o SHA-256 do arquivo.</summary>
    Conferindo,

    /// <summary>O instalador foi aberto e o app vai fechar.</summary>
    Instalando,

    /// <summary>Falhou; a mensagem diz por quê e o usuário pode tentar de novo.</summary>
    Falhou,
}

/// <summary>O estado da atualização: a fase, o progresso do download (0 a 1) e, quando falhou, a mensagem para a tela.</summary>
/// <param name="Fase">A fase.</param>
/// <param name="Progresso">A fração baixada, de 0 a 1 (só em <see cref="FaseDaAtualizacao.Baixando"/>).</param>
/// <param name="Mensagem">A mensagem de falha em português (só em <see cref="FaseDaAtualizacao.Falhou"/>).</param>
public sealed record EstadoDaAtualizacao(FaseDaAtualizacao Fase, double Progresso = 0d, string? Mensagem = null)
{
    /// <summary>O progresso em porcentagem inteira, de 0 a 100.</summary>
    public int Percentual => (int)Math.Clamp(Math.Floor(Progresso * 100d), 0d, 100d);

    /// <summary>Está baixando, conferindo ou instalando: nada de nova consulta nem de novo clique.</summary>
    public bool EmAndamento => Fase is FaseDaAtualizacao.Baixando or FaseDaAtualizacao.Conferindo or FaseDaAtualizacao.Instalando;
}

/// <summary>O resultado de uma verificação pedida (<see cref="ServicoDeAtualizacao.VerificarAsync"/>).</summary>
public enum ResultadoDaVerificacao
{
    /// <summary>Não há versão mais nova.</summary>
    SemNovidade,

    /// <summary>Há uma versão mais nova (ou uma atualização já em andamento).</summary>
    Disponivel,

    /// <summary>Não foi possível saber agora.</summary>
    Indisponivel,

    /// <summary>Não há sessão em dia: nada foi consultado.</summary>
    SemSessao,
}

/// <summary>
/// A atualização do app por dentro: com a sessão em dia, consulta a versão publicada ao abrir e a cada 6 horas; havendo uma versão maior, avisa; ao
/// pedido do usuário baixa, confere e abre o instalador (<see cref="IExecutorDoInstalador"/>) e então pede para o app fechar
/// (<see cref="PedidoParaFechar"/>). Nunca atualiza com um envio de pedidos em andamento, nunca fecha o app se o instalador não abriu (UAC recusado, por
/// exemplo) e nunca mostra falha de consulta ao usuário: só os erros do download e da instalação, em texto fixo. Os avisos podem vir de qualquer thread.
/// </summary>
public sealed class ServicoDeAtualizacao : IDisposable
{
    /// <summary>De quanto em quanto tempo o app consulta a versão enquanto está aberto.</summary>
    public static readonly TimeSpan IntervaloDaVerificacao = TimeSpan.FromHours(6);

    private readonly ConsultaDeVersao _consulta;
    private readonly BaixadorDoInstalador _baixador;
    private readonly IExecutorDoInstalador _executor;
    private readonly ServicoDeSessao _sessao;
    private readonly IAgendador _agendador;
    private readonly Func<bool> _envioEmAndamento;
    private readonly string _versaoInstalada;
    private readonly object _trava = new();
    private EstadoDaAtualizacao _estado = new(FaseDaAtualizacao.Nenhuma);
    private InformacaoDaVersao? _informacao;
    private string? _versaoAdiada;
    private Task<ResultadoDaVerificacao>? _verificacao;
    private CancellationTokenSource? _download;
    private IDisposable? _repeticao;
    private bool _sessaoEmDia;
    private bool _pediuParaFechar;
    private bool _descartado;

    /// <summary>Cria o serviço e começa a ouvir a sessão.</summary>
    /// <param name="consulta">A consulta da versão publicada.</param>
    /// <param name="baixador">O baixador do instalador.</param>
    /// <param name="executor">Quem abre o instalador (nos testes, um falso).</param>
    /// <param name="sessao">A sessão: só consulta com ela em dia.</param>
    /// <param name="agendador">O agendador da verificação de 6 em 6 horas (nos testes, um falso).</param>
    /// <param name="envioEmAndamento">Diz se um envio de pedidos está em andamento (o app não pode fechar no meio dele).</param>
    /// <param name="versaoInstalada">A versão em uso; <c>null</c> usa <see cref="VersaoDoApp.Atual"/>.</param>
    public ServicoDeAtualizacao(
        ConsultaDeVersao consulta,
        BaixadorDoInstalador baixador,
        IExecutorDoInstalador executor,
        ServicoDeSessao sessao,
        IAgendador agendador,
        Func<bool> envioEmAndamento,
        string? versaoInstalada = null)
    {
        ArgumentNullException.ThrowIfNull(consulta);
        ArgumentNullException.ThrowIfNull(baixador);
        ArgumentNullException.ThrowIfNull(executor);
        ArgumentNullException.ThrowIfNull(sessao);
        ArgumentNullException.ThrowIfNull(agendador);
        ArgumentNullException.ThrowIfNull(envioEmAndamento);

        _consulta = consulta;
        _baixador = baixador;
        _executor = executor;
        _sessao = sessao;
        _agendador = agendador;
        _envioEmAndamento = envioEmAndamento;
        _versaoInstalada = versaoInstalada ?? VersaoDoApp.Atual;
        _sessaoEmDia = EstaEmDia(sessao.SessaoAtual);
        _sessao.Alterada += AoMudarASessao;
    }

    /// <summary>Disparado quando o estado, a versão disponível ou o aviso adiado mudam. Pode vir de qualquer thread.</summary>
    public event Action? Alterado;

    /// <summary>Disparado uma vez, depois de o instalador ter sido aberto com sucesso: o app deve encerrar. Pode vir de qualquer thread.</summary>
    public event Action? PedidoParaFechar;

    /// <summary>A versão em uso.</summary>
    public string VersaoInstalada => _versaoInstalada;

    /// <summary>O estado atual.</summary>
    public EstadoDaAtualizacao Estado
    {
        get
        {
            lock (_trava)
            {
                return _estado;
            }
        }
    }

    /// <summary>A versão nova conhecida, ou <c>null</c>.</summary>
    public InformacaoDaVersao? VersaoDisponivel
    {
        get
        {
            lock (_trava)
            {
                return _informacao;
            }
        }
    }

    /// <summary>O usuário escolheu "Depois" para a versão disponível: a faixa fica escondida até uma versão mais nova ou até o app abrir de novo.</summary>
    public bool Adiada
    {
        get
        {
            lock (_trava)
            {
                return _informacao is not null && _versaoAdiada is not null && string.Equals(_informacao.Versao, _versaoAdiada, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>A faixa "Nova versão disponível" deve aparecer: há versão nova esperando (ou falha para tentar de novo) e o usuário não a adiou.</summary>
    public bool DeveAvisar
    {
        get
        {
            lock (_trava)
            {
                return _informacao is not null && _estado.Fase is FaseDaAtualizacao.Disponivel or FaseDaAtualizacao.Falhou && !Adiada;
            }
        }
    }

    /// <summary>Há um envio de pedidos em andamento (o botão "Atualizar" fica bloqueado).</summary>
    public bool EnvioEmAndamento => _envioEmAndamento();

    /// <summary>O motivo de a atualização estar bloqueada agora, ou vazio se pode atualizar.</summary>
    public string MotivoDoBloqueio => EnvioEmAndamento ? TextosDaAtualizacao.Para(MotivoDaFalhaNaAtualizacao.EnvioEmAndamento) : string.Empty;

    /// <summary>
    /// O que o app faz ao abrir: apaga instaladores de downloads antigos, arma a verificação a cada 6 horas e, com a sessão em dia, verifica agora.
    /// Sem sessão não consulta; quando a pessoa entrar, a sessão dispara a verificação.
    /// </summary>
    /// <returns>Conclui quando a primeira verificação terminou (ou na hora, sem sessão).</returns>
    public Task IniciarAsync()
    {
        lock (_trava)
        {
            if (_descartado)
            {
                return Task.CompletedTask;
            }

            _repeticao ??= _agendador.Repetir(IntervaloDaVerificacao, async () => await VerificarAsync().ConfigureAwait(false));
        }

        _baixador.LimparAntigos();

        return EstaEmDia(_sessao.SessaoAtual) ? VerificarAsync() : Task.CompletedTask;
    }

    /// <summary>
    /// Consulta o servidor agora. Sem sessão em dia não consulta. Durante um download ou instalação não mexe no estado. Falha de rede, 401, 404 e 422 dão
    /// <see cref="ResultadoDaVerificacao.Indisponivel"/> sem alterar nada.
    /// </summary>
    /// <param name="cancelamento">Cancelamento.</param>
    /// <returns>O resultado.</returns>
    public async Task<ResultadoDaVerificacao> VerificarAsync(CancellationToken cancelamento = default)
    {
        if (!EstaEmDia(_sessao.SessaoAtual))
        {
            return ResultadoDaVerificacao.SemSessao;
        }

        TaskCompletionSource<ResultadoDaVerificacao> minha;
        Task<ResultadoDaVerificacao>? emCurso;
        lock (_trava)
        {
            if (_descartado)
            {
                return ResultadoDaVerificacao.Indisponivel;
            }

            if (_estado.EmAndamento)
            {
                return ResultadoDaVerificacao.Disponivel;
            }

            emCurso = _verificacao is { IsCompleted: false } ? _verificacao : null;
            minha = new TaskCompletionSource<ResultadoDaVerificacao>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (emCurso is null)
            {
                _verificacao = minha.Task;
            }
        }

        if (emCurso is not null)
        {
            return await emCurso.ConfigureAwait(false);
        }

        try
        {
            var resultado = await ConsultarEAplicarAsync(cancelamento).ConfigureAwait(false);
            minha.SetResult(resultado);

            return resultado;
        }
        catch (Exception excecao)
        {
            minha.SetException(excecao);

            throw;
        }
    }

    /// <summary>"Depois": esconde a faixa desta versão até o app abrir de novo. Uma versão ainda mais nova reaparece.</summary>
    public void Depois()
    {
        lock (_trava)
        {
            if (_informacao is null || _estado.EmAndamento)
            {
                return;
            }

            _versaoAdiada = _informacao.Versao;
        }

        Alterado?.Invoke();
    }

    /// <summary>Cancela o download em curso (volta a <see cref="FaseDaAtualizacao.Disponivel"/>, sem deixar arquivo).</summary>
    public void Cancelar()
    {
        lock (_trava)
        {
            _download?.Cancel();
        }
    }

    /// <summary>
    /// Baixa, confere e abre o instalador; depois dispara <see cref="PedidoParaFechar"/>. Recusa com um envio de pedidos em andamento (nada muda). Se o
    /// instalador não abrir (permissão do Windows recusada, por exemplo) o estado vira <see cref="FaseDaAtualizacao.Falhou"/> e o app <b>não</b> fecha.
    /// </summary>
    /// <returns>Conclui quando o instalador foi aberto, a tentativa falhou ou foi cancelada.</returns>
    public async Task BaixarEInstalarAsync()
    {
        InformacaoDaVersao informacao;
        CancellationTokenSource cancelamento;
        lock (_trava)
        {
            if (_descartado || _informacao is null || _estado.Fase is not (FaseDaAtualizacao.Disponivel or FaseDaAtualizacao.Falhou))
            {
                return;
            }

            if (_envioEmAndamento())
            {
                return;
            }

            informacao = _informacao;
            cancelamento = new CancellationTokenSource();
            _download = cancelamento;
            _estado = new EstadoDaAtualizacao(FaseDaAtualizacao.Baixando);
        }

        Alterado?.Invoke();

        string? instalador = null;
        var abriu = false;
        try
        {
            instalador = await _baixador.BaixarAsync(informacao, new ProgressoDoDownload(this), () => DefinirEstado(new EstadoDaAtualizacao(FaseDaAtualizacao.Conferindo)), cancelamento.Token).ConfigureAwait(false);

            // O envio pode ter começado durante o download: o app não fecha no meio dele.
            if (_envioEmAndamento())
            {
                throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.EnvioEmAndamento);
            }

            DefinirEstado(new EstadoDaAtualizacao(FaseDaAtualizacao.Instalando));
            _executor.Executar(instalador, informacao.Sha256);
            abriu = true;
        }
        catch (OperationCanceledException)
        {
            DefinirEstado(new EstadoDaAtualizacao(FaseDaAtualizacao.Disponivel));
        }
        catch (FalhaNaAtualizacaoException falha)
        {
            DescartarSePreciso(instalador);
            DefinirEstado(new EstadoDaAtualizacao(FaseDaAtualizacao.Falhou, Mensagem: falha.Message));
        }
        catch (Win32Exception excecao) when (excecao.NativeErrorCode == ExecutorDoInstalador.CodigoDePermissaoRecusada)
        {
            DescartarSePreciso(instalador);
            DefinirEstado(new EstadoDaAtualizacao(FaseDaAtualizacao.Falhou, Mensagem: TextosDaAtualizacao.Para(MotivoDaFalhaNaAtualizacao.PermissaoRecusada)));
        }
        catch (Exception)
        {
            // Qualquer outra surpresa ao abrir o instalador: texto fixo, sem a exceção crua (pode ter caminho de pasta do usuário).
            DescartarSePreciso(instalador);
            DefinirEstado(new EstadoDaAtualizacao(FaseDaAtualizacao.Falhou, Mensagem: TextosDaAtualizacao.Para(MotivoDaFalhaNaAtualizacao.NaoAbriu)));
        }
        finally
        {
            lock (_trava)
            {
                if (ReferenceEquals(_download, cancelamento))
                {
                    _download = null;
                }
            }

            cancelamento.Dispose();
        }

        if (abriu)
        {
            PedirParaFechar();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_trava)
        {
            if (_descartado)
            {
                return;
            }

            _descartado = true;
            _download?.Cancel();
            _repeticao?.Dispose();
            _repeticao = null;
        }

        _sessao.Alterada -= AoMudarASessao;
    }

    /// <inheritdoc />
    public override string ToString() => $"{nameof(ServicoDeAtualizacao)}({Estado.Fase})";

    private static bool EstaEmDia(Sessao.Sessao? sessao) => sessao is { Vencida: false };

    private async Task<ResultadoDaVerificacao> ConsultarEAplicarAsync(CancellationToken cancelamento)
    {
        var resultado = await _consulta.ConsultarAsync(_versaoInstalada, cancelamento).ConfigureAwait(false);
        switch (resultado.Desfecho)
        {
            case DesfechoDaConsulta.Disponivel:
                AplicarVersaoNova(resultado.Informacao!);

                return ResultadoDaVerificacao.Disponivel;
            case DesfechoDaConsulta.SemNovidade:
                lock (_trava)
                {
                    if (!_estado.EmAndamento)
                    {
                        _informacao = null;
                        _estado = new EstadoDaAtualizacao(FaseDaAtualizacao.Nenhuma);
                    }
                }

                Alterado?.Invoke();

                return ResultadoDaVerificacao.SemNovidade;
            default:
                return ResultadoDaVerificacao.Indisponivel;
        }
    }

    private void AplicarVersaoNova(InformacaoDaVersao informacao)
    {
        lock (_trava)
        {
            if (_estado.EmAndamento)
            {
                return;
            }

            var mesmaVersao = _informacao is not null && string.Equals(_informacao.Versao, informacao.Versao, StringComparison.Ordinal);
            _informacao = informacao;
            if (!(_estado.Fase == FaseDaAtualizacao.Falhou && mesmaVersao))
            {
                _estado = new EstadoDaAtualizacao(FaseDaAtualizacao.Disponivel);
            }
        }

        Alterado?.Invoke();
    }

    private void DefinirEstado(EstadoDaAtualizacao novo)
    {
        lock (_trava)
        {
            _estado = novo;
        }

        Alterado?.Invoke();
    }

    private void DescartarSePreciso(string? instalador)
    {
        if (instalador is not null)
        {
            _baixador.Descartar(instalador);
        }
    }

    private void PedirParaFechar()
    {
        lock (_trava)
        {
            if (_pediuParaFechar)
            {
                return;
            }

            _pediuParaFechar = true;
        }

        PedidoParaFechar?.Invoke();
    }

    private void AoMudarASessao()
    {
        var emDia = EstaEmDia(_sessao.SessaoAtual);
        bool entrouEmDia;
        lock (_trava)
        {
            entrouEmDia = !_sessaoEmDia && emDia && !_descartado;
            _sessaoEmDia = emDia;
        }

        if (entrouEmDia)
        {
            _ = VerificarAsync();
        }
    }

    private sealed class ProgressoDoDownload(ServicoDeAtualizacao dono) : IProgress<double>
    {
        public void Report(double value)
        {
            lock (dono._trava)
            {
                if (dono._estado.Fase != FaseDaAtualizacao.Baixando)
                {
                    return;
                }

                dono._estado = new EstadoDaAtualizacao(FaseDaAtualizacao.Baixando, Math.Clamp(value, 0d, 1d));
            }

            dono.Alterado?.Invoke();
        }
    }
}
