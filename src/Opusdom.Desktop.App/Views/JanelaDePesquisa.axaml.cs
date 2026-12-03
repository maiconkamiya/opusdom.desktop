using System;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

using Opusdom.Desktop.App.ViewModels;

namespace Opusdom.Desktop.App.Views;

/// <summary>
/// A janela de pesquisa em diálogo (cliente, transportadora, fornecedor e produto). A lógica está em <see cref="PesquisaEmDialogoViewModel"/>; aqui moram o
/// foco na caixa de busca ao abrir, o Esc (cancela), o duplo clique e o Enter na lista (selecionam) e o Enter na caixa (leva à lista).
/// </summary>
public partial class JanelaDePesquisa : Window
{
    private readonly PesquisaEmDialogoViewModel? _modelo;

    /// <summary>Construtor do carregador de XAML (o designer).</summary>
    public JanelaDePesquisa()
    {
        InitializeComponent();
    }

    /// <summary>Cria a janela.</summary>
    /// <param name="modelo">O view model da pesquisa.</param>
    public JanelaDePesquisa(PesquisaEmDialogoViewModel modelo)
    {
        ArgumentNullException.ThrowIfNull(modelo);

        InitializeComponent();
        _modelo = modelo;
        DataContext = modelo;
        modelo.FecharSolicitado += AoPedirParaFechar;
        Opened += (_, _) => Dispatcher.UIThread.Post(() => CampoDePesquisa.Focus(), DispatcherPriority.Loaded);
        Closed += (_, _) =>
        {
            modelo.FecharSolicitado -= AoPedirParaFechar;
            modelo.Dispose();
        };
        KeyDown += (_, argumentos) =>
        {
            if (argumentos.Key == Key.Escape)
            {
                argumentos.Handled = true;
                modelo.CancelarCommand.Execute(null);
            }
        };
        CampoDePesquisa.KeyDown += AoApertarTeclaNaCaixa;
        ListaDaPesquisa.AddHandler(KeyDownEvent, AoApertarTeclaNaLista, RoutingStrategies.Tunnel);
    }

    private void AoPedirParaFechar() => Close();

    private void AoDarDuploClique(object? remetente, TappedEventArgs argumentos)
    {
        if (_modelo?.SelecionarCommand.CanExecute(null) == true)
        {
            _modelo.SelecionarCommand.Execute(null);
        }
    }

    private void AoApertarTeclaNaLista(object? remetente, KeyEventArgs argumentos)
    {
        if (argumentos.Key == Key.Enter && _modelo?.SelecionarCommand.CanExecute(null) == true)
        {
            argumentos.Handled = true;
            _modelo.SelecionarCommand.Execute(null);
        }
    }

    /// <summary>Enter na caixa de busca marca o primeiro resultado (se nenhum está marcado) e passa o foco à lista; a seta para baixo faz o mesmo.</summary>
    private void AoApertarTeclaNaCaixa(object? remetente, KeyEventArgs argumentos)
    {
        if (argumentos.Key is not (Key.Enter or Key.Down) || _modelo is null || _modelo.Resultados.Count == 0)
        {
            return;
        }

        argumentos.Handled = true;
        _modelo.Selecionado ??= _modelo.Resultados[0];
        Dispatcher.UIThread.Post(FocarALista, DispatcherPriority.Input);
    }

    private void FocarALista()
    {
        var linha = _modelo?.Selecionado is { } marcada ? ListaDaPesquisa.ContainerFromItem(marcada) : null;
        if (linha is null || !linha.Focus())
        {
            ListaDaPesquisa.Focus();
        }
    }
}
