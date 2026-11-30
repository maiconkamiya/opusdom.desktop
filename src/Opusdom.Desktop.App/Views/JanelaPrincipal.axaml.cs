using Avalonia.Controls;

using Opusdom.Desktop.App.ViewModels;

namespace Opusdom.Desktop.App.Views;

/// <summary>A janela única do OpusDom Desktop. A lógica está em <see cref="JanelaPrincipalViewModel"/>.</summary>
public partial class JanelaPrincipal : Window
{
    /// <summary>Cria a janela.</summary>
    /// <param name="viewModel">O view model da janela.</param>
    public JanelaPrincipal(JanelaPrincipalViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        ViewModelDaJanela = viewModel;
    }

    /// <summary>O view model desta janela.</summary>
    public JanelaPrincipalViewModel ViewModelDaJanela { get; }
}
