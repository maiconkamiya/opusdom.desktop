using System;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Opusdom.Desktop.App.Servicos;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.App.ViewModels;

/// <summary>
/// A tela inicial (com sessão): empresa, usuário, estado da conexão e dos dados, "Sincronizar agora", "Sair" e a navegação lateral entre Clientes e
/// Produtos (só o que existe; os pedidos chegam nas próximas versões). Funciona sem internet: tudo vem da sessão gravada e do banco local.
/// </summary>
public sealed partial class InicialViewModel : ObservableObject, IDisposable
{
    private readonly ServicoDeSessao _sessao;
    private readonly MonitorDeConexao _monitor;
    private readonly CadastrosLocais _cadastros;
    private readonly IServicoDeDialogos _dialogos;
    private readonly Action _aoEntrarDeNovo;
    private readonly Action<Action> _naInterface;

    /// <summary>Cria a tela.</summary>
    /// <param name="sessao">O serviço de sessão.</param>
    /// <param name="monitor">O monitor de conexão.</param>
    /// <param name="cadastros">Os cadastros locais e a sincronização.</param>
    /// <param name="dialogos">Os diálogos.</param>
    /// <param name="aoEntrarDeNovo">O que fazer ao tocar em "Entrar" na faixa de sessão vencida (reabre o login sem apagar nada).</param>
    /// <param name="naInterface">Leva um trecho à thread de interface; <c>null</c> roda direto.</param>
    public InicialViewModel(
        ServicoDeSessao sessao,
        MonitorDeConexao monitor,
        CadastrosLocais cadastros,
        IServicoDeDialogos dialogos,
        Action aoEntrarDeNovo,
        Action<Action>? naInterface = null)
    {
        ArgumentNullException.ThrowIfNull(sessao);
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(cadastros);
        ArgumentNullException.ThrowIfNull(dialogos);
        ArgumentNullException.ThrowIfNull(aoEntrarDeNovo);

        _sessao = sessao;
        _monitor = monitor;
        _cadastros = cadastros;
        _dialogos = dialogos;
        _aoEntrarDeNovo = aoEntrarDeNovo;
        _naInterface = naInterface ?? (acao => acao());
        Sincronizacao = new SincronizacaoViewModel(cadastros, sessao, monitor, _naInterface);
        Clientes = new ClientesViewModel(cadastros.Catalogo, Sincronizacao);
        Produtos = new ProdutosViewModel(cadastros.Catalogo, cadastros.Precos, Sincronizacao);
        Secao = Clientes;
        _sessao.Alterada += AoMudar;
        _monitor.Alterado += AoMudar;
    }

    /// <summary>O estado dos dados e o botão "Sincronizar agora".</summary>
    public SincronizacaoViewModel Sincronizacao { get; }

    /// <summary>A tela de Clientes.</summary>
    public ClientesViewModel Clientes { get; }

    /// <summary>A tela de Produtos.</summary>
    public ProdutosViewModel Produtos { get; }

    /// <summary>A seção em exibição: <see cref="Clientes"/> ou <see cref="Produtos"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NaSecaoClientes), nameof(NaSecaoProdutos))]
    public partial object Secao { get; set; }

    /// <summary>A seção Clientes está aberta.</summary>
    public bool NaSecaoClientes => ReferenceEquals(Secao, Clientes);

    /// <summary>A seção Produtos está aberta.</summary>
    public bool NaSecaoProdutos => ReferenceEquals(Secao, Produtos);

    /// <summary>O nome da empresa.</summary>
    public string EmpresaNome => _sessao.SessaoAtual?.TenantNome ?? string.Empty;

    /// <summary>O nome do usuário.</summary>
    public string UsuarioNome => _sessao.SessaoAtual?.UsuarioNome ?? string.Empty;

    /// <summary>O estado da conexão.</summary>
    public EstadoDeConexao Conexao => _monitor.Estado;

    /// <summary>O texto do indicador: "Conectado", "Sem conexão" ou, antes da primeira tentativa, "Verificando conexão".</summary>
    public string TextoDaConexao => Conexao switch
    {
        EstadoDeConexao.Conectado => "Conectado",
        EstadoDeConexao.SemConexao => "Sem conexão",
        _ => "Verificando conexão",
    };

    /// <summary>O servidor respondeu na última tentativa.</summary>
    public bool EstaConectado => Conexao == EstadoDeConexao.Conectado;

    /// <summary>O servidor não respondeu na última tentativa.</summary>
    public bool EstaSemConexao => Conexao == EstadoDeConexao.SemConexao;

    /// <summary>Mostra a faixa "Trabalhando sem conexão".</summary>
    public bool MostrarFaixaSemConexao => EstaSemConexao;

    /// <summary>O texto da faixa de falta de conexão.</summary>
    public string TextoDaFaixaSemConexao => "Trabalhando sem conexão";

    /// <summary>Mostra a faixa de sessão vencida (com o botão "Entrar").</summary>
    public bool MostrarFaixaDeSessaoVencida => _sessao.SessaoAtual?.Vencida == true;

    /// <summary>O texto da faixa de sessão vencida.</summary>
    public string TextoDaFaixaDeSessaoVencida => "Sua sessão venceu. Entre de novo para sincronizar.";

    /// <summary>O texto do rodapé: <c>OpusDom Desktop v0.1.0</c>.</summary>
    public string TextoDoRodape => InformacoesDoProduto.TextoDoRodape;

    /// <summary>Pede confirmação e sai: apaga o banco e o cofre e volta ao login.</summary>
    /// <returns>Conclui quando saiu ou quando o usuário desistiu.</returns>
    [RelayCommand]
    public async Task SairAsync()
    {
        var confirmou = await _dialogos.ConfirmarAsync("Sair apaga os dados deste computador. Continuar?", "Sair", "Cancelar");
        if (!confirmou)
        {
            return;
        }

        // Para os ciclos antes de apagar o banco: nada grava num arquivo que está sendo removido.
        await _cadastros.Agendamento.PararAsync();
        await _sessao.SairAsync();
    }

    /// <summary>Abre a lista de clientes.</summary>
    [RelayCommand]
    public void IrParaClientes() => Secao = Clientes;

    /// <summary>Abre a lista de produtos.</summary>
    [RelayCommand]
    public void IrParaProdutos() => Secao = Produtos;

    /// <summary>Reabre o login a partir da faixa de sessão vencida, sem apagar dados locais.</summary>
    [RelayCommand]
    public void EntrarDeNovo() => _aoEntrarDeNovo();

    /// <summary>Para de ouvir a sessão e o monitor (a janela troca de tela).</summary>
    public void Dispose()
    {
        Clientes.Dispose();
        Produtos.Dispose();
        Sincronizacao.Dispose();
        _sessao.Alterada -= AoMudar;
        _monitor.Alterado -= AoMudar;
    }

    private void AoMudar() => _naInterface(() =>
    {
        OnPropertyChanged(nameof(EmpresaNome));
        OnPropertyChanged(nameof(UsuarioNome));
        OnPropertyChanged(nameof(Conexao));
        OnPropertyChanged(nameof(TextoDaConexao));
        OnPropertyChanged(nameof(EstaConectado));
        OnPropertyChanged(nameof(EstaSemConexao));
        OnPropertyChanged(nameof(MostrarFaixaSemConexao));
        OnPropertyChanged(nameof(MostrarFaixaDeSessaoVencida));
    });
}
