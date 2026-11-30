using System;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Opusdom.Desktop.App.Servicos;
using Opusdom.Desktop.Core.Configuracao;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.App.ViewModels;

/// <summary>
/// A tela de login: empresa, e-mail e senha; se a conta tem verificação em duas etapas, a segunda etapa pede o código. Quem navega para a tela inicial
/// é a janela principal, ao ouvir a mudança da sessão. A senha e o código só vivem aqui, em memória, e são apagados ao entrar.
/// </summary>
public sealed partial class LoginViewModel : ObservableObject
{
    private readonly ServicoDeSessao _sessao;
    private readonly ConfiguracaoDoServidor _servidor;
    private readonly IServicoDeDialogos _dialogos;
    private readonly Action<Action> _naInterface;
    private readonly Action? _aoCancelar;
    private string? _desafio;

    /// <summary>Cria a tela.</summary>
    /// <param name="sessao">O serviço de sessão.</param>
    /// <param name="servidor">A configuração do servidor.</param>
    /// <param name="dialogos">Os diálogos.</param>
    /// <param name="aoCancelar">O que fazer ao tocar em "Voltar" (só quando há sessão vencida a que voltar); <c>null</c> esconde o botão.</param>
    /// <param name="empresaInicial">O código da empresa já preenchido.</param>
    /// <param name="emailInicial">O e-mail já preenchido.</param>
    /// <param name="naInterface">Leva um trecho à thread de interface; <c>null</c> roda direto.</param>
    public LoginViewModel(
        ServicoDeSessao sessao,
        ConfiguracaoDoServidor servidor,
        IServicoDeDialogos dialogos,
        Action? aoCancelar = null,
        string? empresaInicial = null,
        string? emailInicial = null,
        Action<Action>? naInterface = null)
    {
        ArgumentNullException.ThrowIfNull(sessao);
        ArgumentNullException.ThrowIfNull(servidor);
        ArgumentNullException.ThrowIfNull(dialogos);

        _sessao = sessao;
        _servidor = servidor;
        _dialogos = dialogos;
        _aoCancelar = aoCancelar;
        _naInterface = naInterface ?? (acao => acao());
        Empresa = empresaInicial ?? string.Empty;
        Email = emailInicial ?? string.Empty;
        _servidor.Alterada += AoAlterarOServidor;
    }

    /// <summary>O código da empresa.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EnviarCommand))]
    public partial string Empresa { get; set; }

    /// <summary>O e-mail.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EnviarCommand))]
    public partial string Email { get; set; }

    /// <summary>A senha (só em memória).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EnviarCommand))]
    public partial string Senha { get; set; } = string.Empty;

    /// <summary>O código de verificação da segunda etapa (só em memória).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EnviarCommand))]
    public partial string Codigo { get; set; } = string.Empty;

    /// <summary>A mensagem de erro abaixo do formulário, ou vazio.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemMensagemDeErro))]
    public partial string MensagemDeErro { get; set; } = string.Empty;

    /// <summary>Há uma chamada em andamento: o botão fica desabilitado.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EnviarCommand))]
    [NotifyPropertyChangedFor(nameof(TextoDoBotao))]
    public partial bool Enviando { get; set; }

    /// <summary>Está na segunda etapa (pedindo o código de verificação).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EnviarCommand))]
    [NotifyPropertyChangedFor(nameof(PrimeiraEtapa), nameof(TextoDoBotao), nameof(Instrucao))]
    public partial bool SegundaEtapa { get; set; }

    /// <summary>Está na primeira etapa (empresa, e-mail e senha).</summary>
    public bool PrimeiraEtapa => !SegundaEtapa;

    /// <summary>Há mensagem de erro para mostrar.</summary>
    public bool TemMensagemDeErro => !string.IsNullOrEmpty(MensagemDeErro);

    /// <summary>O botão "Voltar" de quem veio de uma sessão vencida existe.</summary>
    public bool PodeCancelar => _aoCancelar is not null;

    /// <summary>O título da tela.</summary>
    public string Titulo => "Entrar no OpusDom";

    /// <summary>A frase abaixo do título.</summary>
    public string Instrucao => SegundaEtapa
        ? "Digite o código do seu aplicativo de verificação ou um código de recuperação."
        : "Informe os dados da sua conta.";

    /// <summary>O texto do botão principal.</summary>
    public string TextoDoBotao => (SegundaEtapa, Enviando) switch
    {
        (false, false) => "Entrar",
        (false, true) => "Entrando",
        (true, false) => "Confirmar",
        (true, true) => "Confirmando",
    };

    /// <summary>O endereço do servidor em uso, para o usuário conferir.</summary>
    public string ServidorAtual => $"Servidor: {_servidor.UrlBase}";

    /// <summary>Entra (primeira etapa) ou confirma o código (segunda etapa). É o comando do botão e da tecla Enter.</summary>
    /// <returns>Conclui quando a resposta chegou e a tela foi atualizada.</returns>
    [RelayCommand(CanExecute = nameof(PodeEnviar))]
    public async Task EnviarAsync()
    {
        MensagemDeErro = string.Empty;
        Enviando = true;
        ResultadoDoLogin resultado;
        try
        {
            resultado = SegundaEtapa
                ? await _sessao.ConcluirSegundoFatorAsync(_desafio ?? string.Empty, Codigo)
                : await _sessao.EntrarAsync(Empresa, Email, Senha);
        }
        finally
        {
            Enviando = false;
        }

        switch (resultado)
        {
            case ResultadoDoLogin.Requer2Fa pedido:
                _desafio = pedido.Desafio;
                Senha = string.Empty;
                Codigo = string.Empty;
                SegundaEtapa = true;
                break;
            case ResultadoDoLogin.Erro erro:
                MensagemDeErro = erro.Mensagem;
                break;
            case ResultadoDoLogin.Concluido:
                Senha = string.Empty;
                Codigo = string.Empty;
                _desafio = null;
                SegundaEtapa = false;
                break;
        }
    }

    /// <summary>Volta da segunda etapa para a primeira.</summary>
    [RelayCommand]
    public void VoltarParaCredenciais()
    {
        _desafio = null;
        Codigo = string.Empty;
        MensagemDeErro = string.Empty;
        SegundaEtapa = false;
    }

    /// <summary>Abre o diálogo "Servidor".</summary>
    /// <returns>Conclui quando o diálogo fecha.</returns>
    [RelayCommand]
    public async Task EditarServidorAsync() => await _dialogos.EditarServidorAsync(_servidor);

    /// <summary>Volta para a tela inicial sem entrar (só quando há sessão vencida).</summary>
    [RelayCommand]
    public void Cancelar() => _aoCancelar?.Invoke();

    /// <summary>Para de ouvir a configuração do servidor (a janela troca de tela).</summary>
    public void Encerrar() => _servidor.Alterada -= AoAlterarOServidor;

    private bool PodeEnviar() =>
        !Enviando
        && (SegundaEtapa
            ? !string.IsNullOrWhiteSpace(Codigo)
            : !string.IsNullOrWhiteSpace(Empresa) && !string.IsNullOrWhiteSpace(Email) && !string.IsNullOrEmpty(Senha));

    private void AoAlterarOServidor() => _naInterface(() => OnPropertyChanged(nameof(ServidorAtual)));
}
