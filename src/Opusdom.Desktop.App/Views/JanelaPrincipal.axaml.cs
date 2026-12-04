using System;

using Avalonia.Controls;

using Opusdom.Desktop.App.ViewModels;

namespace Opusdom.Desktop.App.Views;

/// <summary>A janela única do OpusDom Desktop. A lógica está em <see cref="JanelaPrincipalViewModel"/>.</summary>
public partial class JanelaPrincipal : Window
{
    /// <summary>A largura com que a janela abre quando a tela comporta.</summary>
    public const double LarguraInicial = 1100;

    /// <summary>A altura com que a janela abre quando a tela comporta.</summary>
    public const double AlturaInicial = 720;

    /// <summary>A largura mínima da janela (cabe num notebook 1366 x 768 com o Windows em 150 %).</summary>
    public const double LarguraMinima = 800;

    /// <summary>A altura mínima da janela.</summary>
    public const double AlturaMinima = 480;

    /// <summary>Cria a janela.</summary>
    /// <param name="viewModel">O view model da janela.</param>
    public JanelaPrincipal(JanelaPrincipalViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        ViewModelDaJanela = viewModel;
        AjustarAoTamanhoDaTela();
    }

    /// <summary>
    /// O tamanho com que a janela abre: 1100 x 720, mas nunca maior que a área útil da tela (sem a barra de tarefas), em pixels lógicos, e nunca menor que o mínimo.
    /// </summary>
    /// <param name="larguraUtil">A largura útil da tela, em pixels lógicos.</param>
    /// <param name="alturaUtil">A altura útil da tela, em pixels lógicos.</param>
    /// <returns>A largura e a altura iniciais.</returns>
    public static (double Largura, double Altura) TamanhoInicialNaTela(double larguraUtil, double alturaUtil) =>
        (Math.Max(LarguraMinima, Math.Min(LarguraInicial, larguraUtil)), Math.Max(AlturaMinima, Math.Min(AlturaInicial, alturaUtil)));

    private void AjustarAoTamanhoDaTela()
    {
        if (Screens.Primary is not { } tela || tela.Scaling <= 0)
        {
            return;
        }

        var (largura, altura) = TamanhoInicialNaTela(tela.WorkingArea.Width / tela.Scaling, tela.WorkingArea.Height / tela.Scaling);
        Width = largura;
        Height = altura;
    }

    /// <summary>O view model desta janela.</summary>
    public JanelaPrincipalViewModel ViewModelDaJanela { get; }
}
