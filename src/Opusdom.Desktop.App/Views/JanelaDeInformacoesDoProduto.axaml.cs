using System;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

using Opusdom.Desktop.App.ViewModels;

namespace Opusdom.Desktop.App.Views;

/// <summary>
/// A janela "Informações do produto". A lógica está em <see cref="InformacoesDoProdutoViewModel"/>; aqui moram o foco inicial (a foto, primeira parada do Tab),
/// o Esc (fecha) e o começo da consulta de estoque quando a janela abre.
/// </summary>
public partial class JanelaDeInformacoesDoProduto : Window
{
    private readonly InformacoesDoProdutoViewModel? _modelo;

    /// <summary>Construtor do carregador de XAML (o designer).</summary>
    public JanelaDeInformacoesDoProduto()
    {
        InitializeComponent();
    }

    /// <summary>Cria a janela.</summary>
    /// <param name="modelo">O view model das informações.</param>
    public JanelaDeInformacoesDoProduto(InformacoesDoProdutoViewModel modelo)
    {
        ArgumentNullException.ThrowIfNull(modelo);

        InitializeComponent();
        _modelo = modelo;
        DataContext = modelo;
        modelo.FecharSolicitado += AoPedirParaFechar;
        Closed += (_, _) =>
        {
            modelo.FecharSolicitado -= AoPedirParaFechar;
            modelo.Dispose();
        };
        Opened += (_, _) =>
        {
            Dispatcher.UIThread.Post(() => FotoDoProdutoNaJanela.Focus(), DispatcherPriority.Loaded);
            _ = modelo.CarregarEstoqueAsync();
        };
        KeyDown += (_, argumentos) =>
        {
            if (argumentos.Key == Key.Escape)
            {
                argumentos.Handled = true;
                modelo.FecharCommand.Execute(null);
            }
        };
    }

    private void AoPedirParaFechar() => Close();
}
