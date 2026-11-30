using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

using Opusdom.Desktop.App.ViewModels;

namespace Opusdom.Desktop.App.Views;

/// <summary>O diálogo "Servidor". Fecha com <c>true</c> quando o endereço foi salvo.</summary>
public partial class DialogoServidor : Window
{
    private readonly ServidorViewModel _viewModel;

    /// <summary>Cria o diálogo.</summary>
    /// <param name="viewModel">O view model.</param>
    public DialogoServidor(ServidorViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        KeyDown += (_, argumentos) =>
        {
            if (argumentos.Key == Key.Escape)
            {
                Close(false);
            }
            else if (argumentos.Key == Key.Enter)
            {
                AoSalvar(this, argumentos);
            }
        };
    }

    private void AoSalvar(object? origem, RoutedEventArgs argumentos)
    {
        if (_viewModel.Salvar())
        {
            Close(true);
        }
    }

    private void AoCancelar(object? origem, RoutedEventArgs argumentos) => Close(false);
}
