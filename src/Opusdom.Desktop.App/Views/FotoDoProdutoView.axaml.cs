using Avalonia.Controls;

using Opusdom.Desktop.App.ViewModels;

namespace Opusdom.Desktop.App.Views;

/// <summary>
/// A foto de um produto (<see cref="FotoDoProdutoViewModel"/>). A carga começa quando o controle entra na tela (ou ganha outro produto, numa lista que reaproveita
/// linhas): produto fora da vista não baixa nem decodifica foto nenhuma. Quando o controle sai da tela (ou a linha passa a mostrar outro produto), a carga que
/// ainda espera é cancelada, para que rolar depressa a lista não deixe uma fila de downloads de fotos que ninguém mais vê.
/// </summary>
public partial class FotoDoProdutoView : UserControl
{
    /// <summary>Cria o controle.</summary>
    public FotoDoProdutoView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => AoMudarOProduto();
        AttachedToVisualTree += (_, _) => IniciarACarga();
        DetachedFromVisualTree += (_, _) => _fotoDaCarga?.Cancelar();
    }

    private FotoDoProdutoViewModel? _fotoDaCarga;

    private void AoMudarOProduto()
    {
        if (!ReferenceEquals(_fotoDaCarga, DataContext))
        {
            _fotoDaCarga?.Cancelar();
            _fotoDaCarga = null;
        }

        IniciarACarga();
    }

    private void IniciarACarga()
    {
        if (VisualRoot is not null && DataContext is FotoDoProdutoViewModel foto)
        {
            _fotoDaCarga = foto;
            _ = foto.CarregarAsync();
        }
    }
}
