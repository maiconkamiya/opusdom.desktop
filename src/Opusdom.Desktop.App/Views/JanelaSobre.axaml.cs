using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

using Opusdom.Desktop.App.Servicos;

namespace Opusdom.Desktop.App.Views;

/// <summary>A janela "Sobre": nome, versão e "Um produto OpusDom". Sem slogan.</summary>
public partial class JanelaSobre : Window
{
    /// <summary>Cria a janela.</summary>
    public JanelaSobre()
    {
        InitializeComponent();
        NomeDoProduto.Text = InformacoesDoProduto.Nome;
        VersaoDoProduto.Text = InformacoesDoProduto.TextoDaVersao;
        EditoraDoProduto.Text = InformacoesDoProduto.TextoDaEditora;
        KeyDown += (_, argumentos) =>
        {
            if (argumentos.Key == Key.Escape)
            {
                Close();
            }
        };
    }

    private void AoFechar(object? origem, RoutedEventArgs argumentos) => Close();
}
