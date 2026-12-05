using Avalonia.Controls;

using Opusdom.Desktop.App.ViewModels;

namespace Opusdom.Desktop.App.Views;

/// <summary>
/// A foto de um produto (<see cref="FotoDoProdutoViewModel"/>). A carga começa quando o controle entra na tela (ou ganha outro produto, numa lista que reaproveita
/// linhas): produto fora da vista não baixa nem decodifica foto nenhuma.
/// </summary>
public partial class FotoDoProdutoView : UserControl
{
    /// <summary>Cria o controle.</summary>
    public FotoDoProdutoView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => IniciarACarga();
        AttachedToVisualTree += (_, _) => IniciarACarga();
    }

    private void IniciarACarga()
    {
        if (VisualRoot is not null && DataContext is FotoDoProdutoViewModel foto)
        {
            _ = foto.CarregarAsync();
        }
    }
}
