using System;
using System.Linq;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Pedidos;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.App.Pedidos;

/// <summary>
/// O estado do envio dos pedidos para a tela: "N pedidos na fila", "Enviando pedido 2 de 3", o botão "Enviar agora" (que some sem fila e fica desabilitado
/// sem conexão, com a sessão vencida ou sem permissão, sempre com a explicação) e o aviso do último ciclo (pedidos recusados, servidor com problema). Os
/// ciclos vêm do <see cref="AgendadorDeEnvio"/>, também os automáticos; os avisos chegam de qualquer thread e são levados à thread de interface.
/// </summary>
public sealed partial class EnvioViewModel : ObservableObject, IDisposable
{
    private readonly EnvioDePedidos _envio;
    private readonly ServicoDeSessao _sessao;
    private readonly MonitorDeConexao _monitor;
    private readonly Action<Action> _naInterface;
    private bool _descartado;

    /// <summary>Cria o estado do envio e lê a fila.</summary>
    /// <param name="envio">O envio dos pedidos (enviador e agendador).</param>
    /// <param name="sessao">A sessão.</param>
    /// <param name="monitor">O monitor de conexão.</param>
    /// <param name="naInterface">Leva um trecho à thread de interface; <c>null</c> roda direto.</param>
    public EnvioViewModel(EnvioDePedidos envio, ServicoDeSessao sessao, MonitorDeConexao monitor, Action<Action>? naInterface = null)
    {
        ArgumentNullException.ThrowIfNull(envio);
        ArgumentNullException.ThrowIfNull(sessao);
        ArgumentNullException.ThrowIfNull(monitor);

        _envio = envio;
        _sessao = sessao;
        _monitor = monitor;
        _naInterface = naInterface ?? (acao => acao());
        NaFila = LerAFila();
        ClientesNaFila = LerClientesNaFila();
        _envio.Agendamento.Alterado += AoMudar;
        if (_envio.ClientesPendentes is { } clientes)
        {
            clientes.Alterado += AoMudar;
        }

        _envio.Pedidos.Repositorio.FilaAlterada += AoMudar;
        _sessao.Alterada += AoMudar;
        _monitor.Alterado += AoMudar;
    }

    /// <summary>Disparado (na thread de interface) quando algo do envio muda: a lista e o editor relêem o banco local.</summary>
    public event Action? Alterado;

    /// <summary>Quantos pedidos esperam para sair (na fila e em envio).</summary>
    [ObservableProperty]
    public partial int NaFila { get; set; }

    /// <summary>Quantos clientes cadastrados neste computador esperam para sair (pendentes e em envio; os recusados esperam a correção).</summary>
    [ObservableProperty]
    public partial int ClientesNaFila { get; set; }

    /// <summary>Há um ciclo de envio em andamento.</summary>
    public bool EmAndamento => _envio.Agendamento.EmAndamento;

    /// <summary>"Enviando pedido 2 de 3" durante o ciclo; fora dele, "N pedidos na fila".</summary>
    public string TextoDoCabecalho =>
        EmAndamento
            ? _envio.Agendamento.Progresso?.Texto ?? "Enviando pedidos"
            : TextoDaFila(NaFila, ClientesNaFila);

    /// <summary>O cabeçalho mostra o estado do envio: há fila (de pedidos ou de clientes) ou um ciclo em curso.</summary>
    public bool MostrarFila => NaFila > 0 || ClientesNaFila > 0 || EmAndamento;

    /// <summary>Por que o botão "Enviar agora" está desabilitado; vazio quando pode enviar (ou quando não há fila).</summary>
    public string MotivoDeNaoEnviar
    {
        get
        {
            if (EmAndamento)
            {
                return string.Empty;
            }

            var sessao = _sessao.SessaoAtual;
            if (sessao is { Vencida: true })
            {
                return ResultadoDoEnvio.MensagemSessaoVencida;
            }

            var semPermissaoDePedido = sessao is not null && !sessao.Permissoes.Contains(EnviadorDePedidos.PermissaoNecessaria, StringComparer.Ordinal);
            var semPermissaoDeCliente = ClientesNaFila > 0 && sessao is not null && !sessao.Permissoes.Contains(EnviadorDeClientes.PermissaoNecessaria, StringComparer.Ordinal);
            if (semPermissaoDeCliente && !(semPermissaoDePedido && NaFila > 0))
            {
                return ResultadoDoEnvioDeClientes.MensagemSemPermissao;
            }

            if (semPermissaoDePedido)
            {
                return ResultadoDoEnvio.MensagemSemPermissao;
            }

            return _monitor.Estado == EstadoDeConexao.SemConexao ? "Sem conexão. O envio recomeça sozinho quando a conexão voltar." : string.Empty;
        }
    }

    /// <summary>"Enviar agora" pode ser usado: há fila, nenhum ciclo em curso, conexão, sessão em dia e permissão.</summary>
    public bool PodeEnviarAgora => (NaFila > 0 || ClientesNaFila > 0) && !EmAndamento && MotivoDeNaoEnviar.Length == 0;

    /// <summary>Mostra a explicação do botão desabilitado.</summary>
    public bool MostrarMotivo => (NaFila > 0 || ClientesNaFila > 0) && MotivoDeNaoEnviar.Length > 0;

    /// <summary>O aviso do último ciclo que não terminou limpo (pedido recusado, servidor com problema); vazio se não há.</summary>
    public string MensagemDoEnvio { get; private set; } = string.Empty;

    /// <summary>Mostra o aviso do último ciclo.</summary>
    public bool TemMensagemDoEnvio => MensagemDoEnvio.Length > 0;

    /// <summary>A pessoa está logada e a sessão está em dia (o envio automático pode rodar).</summary>
    public bool SessaoEmDia => _sessao.SessaoAtual is { Vencida: false };

    /// <summary>A sessão vencida, a falta de conexão e a espera da próxima tentativa explicam por que um pedido da fila ainda não saiu.</summary>
    /// <returns>O contexto atual, para os textos da lista.</returns>
    public ContextoDaFila Contexto() => new(_envio.Pedidos.Relogio.GetUtcNow(), _monitor.Estado == EstadoDeConexao.SemConexao, _sessao.SessaoAtual is { Vencida: true });

    /// <summary>"1 pedido na fila" ou "N pedidos na fila".</summary>
    /// <param name="quantidade">Quantos pedidos.</param>
    /// <returns>O texto.</returns>
    public static string TextoDaFila(int quantidade) => quantidade == 1 ? "1 pedido na fila" : $"{Formatacao.Inteiro(quantidade)} pedidos na fila";

    /// <summary>"1 cliente e 2 pedidos na fila", "2 clientes na fila" ou, sem cliente, o texto de só pedidos.</summary>
    /// <param name="pedidos">Quantos pedidos.</param>
    /// <param name="clientes">Quantos clientes novos.</param>
    /// <returns>O texto.</returns>
    public static string TextoDaFila(int pedidos, int clientes)
    {
        if (clientes <= 0)
        {
            return TextoDaFila(pedidos);
        }

        var quantidadeDeClientes = clientes == 1 ? "1 cliente" : $"{Formatacao.Inteiro(clientes)} clientes";
        if (pedidos <= 0)
        {
            return quantidadeDeClientes + " na fila";
        }

        return quantidadeDeClientes + " e " + (pedidos == 1 ? "1 pedido" : $"{Formatacao.Inteiro(pedidos)} pedidos") + " na fila";
    }

    /// <summary>Quantos clientes novos esperam para sair, lido agora do banco local.</summary>
    /// <returns>A contagem; 0 se o banco não pôde ser lido ou o envio não cuida de clientes.</returns>
    public int LerClientesNaFila()
    {
        try
        {
            return _envio.ClientesPendentes?.ContarNaFila() ?? 0;
        }
        catch (Exception excecao) when (excecao is SqliteException or System.IO.IOException)
        {
            return 0;
        }
    }

    /// <summary>Quantos pedidos esperam para sair, lido agora do banco local.</summary>
    /// <returns>A contagem; 0 se o banco não pôde ser lido.</returns>
    public int LerAFila()
    {
        try
        {
            return _envio.Pedidos.Fila.ContarNaFila();
        }
        catch (Exception excecao) when (excecao is SqliteException or System.IO.IOException)
        {
            return 0;
        }
    }

    /// <summary>O botão "Enviar agora".</summary>
    /// <returns>Conclui quando o ciclo terminou.</returns>
    [RelayCommand(CanExecute = nameof(PodeEnviarAgora))]
    public async Task EnviarAgoraAsync() => await EnviarAgoraEEsperarAsync();

    /// <summary>
    /// Envia agora, ignorando a espera dos pedidos da fila. Se já há um ciclo (automático) em curso, espera ele terminar e devolve o resultado dele.
    /// </summary>
    /// <returns>O resultado do ciclo.</returns>
    public async Task<ResultadoDoEnvio> EnviarAgoraEEsperarAsync()
    {
        var resultado = await _envio.Agendamento.EnviarAgoraAsync();
        if (resultado.Desfecho == DesfechoDoEnvio.JaEmAndamento)
        {
            await _envio.Agendamento.AguardarCicloAsync();
            resultado = _envio.Agendamento.UltimoResultado ?? resultado;
        }

        Atualizar();

        return resultado;
    }

    /// <summary>A frase do aviso para um ciclo que não terminou limpo; vazia se terminou.</summary>
    /// <param name="resultado">O resultado do ciclo.</param>
    /// <returns>O texto para o vendedor.</returns>
    public static string TextoDoAviso(ResultadoDoEnvio resultado)
    {
        ArgumentNullException.ThrowIfNull(resultado);

        if (resultado.Recusados > 0)
        {
            return resultado.Recusados == 1
                ? "O servidor recusou 1 pedido. Abra o pedido e use Corrigir."
                : $"O servidor recusou {Formatacao.Inteiro(resultado.Recusados)} pedidos. Abra cada pedido e use Corrigir.";
        }

        var clientesRecusados = resultado.Clientes.Count(cliente => cliente.Situacao == SituacaoDoEnvioDoCliente.Recusado);
        if (clientesRecusados > 0)
        {
            return clientesRecusados == 1
                ? "O servidor recusou o cadastro de 1 cliente. Abra Clientes e corrija o cadastro."
                : $"O servidor recusou o cadastro de {Formatacao.Inteiro(clientesRecusados)} clientes. Abra Clientes e corrija cada cadastro.";
        }

        return resultado.Desfecho switch
        {
            DesfechoDoEnvio.SemPermissao => resultado.Mensagem ?? ResultadoDoEnvio.MensagemSemPermissao,
            DesfechoDoEnvio.ServidorComProblema => "O servidor não conseguiu atender agora. O envio tenta de novo mais tarde.",
            DesfechoDoEnvio.LimiteDeRequisicoes => "O servidor pediu para esperar um pouco. O envio recomeça sozinho.",
            DesfechoDoEnvio.Erro => resultado.Mensagem ?? "Não foi possível enviar os pedidos agora.",
            _ => string.Empty,
        };
    }

    /// <summary>Para de ouvir o envio, a sessão e o monitor (a janela troca de tela).</summary>
    public void Dispose()
    {
        _descartado = true;
        _envio.Agendamento.Alterado -= AoMudar;
        _envio.Pedidos.Repositorio.FilaAlterada -= AoMudar;
        if (_envio.ClientesPendentes is { } clientes)
        {
            clientes.Alterado -= AoMudar;
        }

        _sessao.Alterada -= AoMudar;
        _monitor.Alterado -= AoMudar;
    }

    private void AoMudar() => _naInterface(Atualizar);

    private void Atualizar()
    {
        if (_descartado)
        {
            return;
        }

        if (_envio.Agendamento.UltimoResultado is { } ultimo && !_envio.Agendamento.EmAndamento)
        {
            MensagemDoEnvio = TextoDoAviso(ultimo);
        }
        else if (_envio.Agendamento.UltimoResultado is null)
        {
            MensagemDoEnvio = string.Empty;
        }

        NaFila = LerAFila();
        ClientesNaFila = LerClientesNaFila();
        OnPropertyChanged(nameof(EmAndamento));
        OnPropertyChanged(nameof(TextoDoCabecalho));
        OnPropertyChanged(nameof(MostrarFila));
        OnPropertyChanged(nameof(MotivoDeNaoEnviar));
        OnPropertyChanged(nameof(PodeEnviarAgora));
        OnPropertyChanged(nameof(MostrarMotivo));
        OnPropertyChanged(nameof(MensagemDoEnvio));
        OnPropertyChanged(nameof(TemMensagemDoEnvio));
        OnPropertyChanged(nameof(SessaoEmDia));
        EnviarAgoraCommand.NotifyCanExecuteChanged();
        Alterado?.Invoke();
    }

    partial void OnClientesNaFilaChanged(int value) => OnNaFilaChanged(NaFila);

    partial void OnNaFilaChanged(int value)
    {
        OnPropertyChanged(nameof(TextoDoCabecalho));
        OnPropertyChanged(nameof(MostrarFila));
        OnPropertyChanged(nameof(PodeEnviarAgora));
        OnPropertyChanged(nameof(MostrarMotivo));
    }
}

/// <summary>O que explica, na lista, por que um pedido da fila ainda não saiu.</summary>
/// <param name="Agora">O instante de agora (UTC).</param>
/// <param name="SemConexao">O monitor sabe que não há conexão.</param>
/// <param name="SessaoVencida">A sessão venceu.</param>
public sealed record ContextoDaFila(DateTimeOffset Agora, bool SemConexao, bool SessaoVencida)
{
    /// <summary>Sem nada que atrapalhe, no instante dado.</summary>
    /// <param name="agora">O instante de agora.</param>
    /// <returns>O contexto.</returns>
    public static ContextoDaFila Livre(DateTimeOffset agora) => new(agora, false, false);
}
