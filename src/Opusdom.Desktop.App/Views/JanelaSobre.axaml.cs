using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

using Opusdom.Desktop.App.Servicos;
using Opusdom.Desktop.App.ViewModels;

namespace Opusdom.Desktop.App.Views;

/// <summary>A janela "Sobre": nome, versão, "Um produto OpusDom" e, quando o app a liga, o estado da atualização com "Verificar atualizações". Sem slogan.</summary>
public partial class JanelaSobre : Window
{
    private readonly AtualizacaoViewModel? _atualizacao;

    /// <summary>Cria a janela.</summary>
    /// <param name="atualizacao">O view model da atualização; <c>null</c> esconde o bloco de atualização.</param>
    public JanelaSobre(AtualizacaoViewModel? atualizacao = null)
    {
        InitializeComponent();
        _atualizacao = atualizacao;
        NomeDoProduto.Text = InformacoesDoProduto.Nome;
        VersaoDoProduto.Text = InformacoesDoProduto.TextoDaVersao;
        EditoraDoProduto.Text = InformacoesDoProduto.TextoDaEditora;
        LicencaDaFonteDoProduto.Text = InformacoesDoProduto.TextoDaLicencaDaFonte;
        if (atualizacao is not null)
        {
            BlocoDeAtualizacao.DataContext = atualizacao;
            BlocoDeAtualizacao.IsVisible = true;
        }

        KeyDown += (_, argumentos) =>
        {
            if (argumentos.Key == Key.Escape)
            {
                Close();
            }
        };
    }

    private void AoFechar(object? origem, RoutedEventArgs argumentos) => Close();

    private void AoAtualizar(object? origem, RoutedEventArgs argumentos)
    {
        // O diálogo de atualização abre sobre a janela principal: o "Sobre" fecha antes.
        Close();
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _atualizacao?.AtualizarCommand.Execute(null));
    }
}
