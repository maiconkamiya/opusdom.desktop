using System;
using System.ComponentModel;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.Core.Atualizacao;

namespace Opusdom.Desktop.App.Views;

/// <summary>
/// O diálogo de atualização. A lógica está em <see cref="AtualizacaoViewModel"/>; aqui moram o foco inicial em "Baixar e instalar", o Esc (igual a "Agora
/// não", exceto durante o download) e o cancelamento do download se a janela for fechada no meio dele.
/// </summary>
public partial class JanelaDeAtualizacao : Window
{
    private readonly AtualizacaoViewModel _viewModel;

    /// <summary>Cria o diálogo.</summary>
    /// <param name="viewModel">O view model da atualização.</param>
    public JanelaDeAtualizacao(AtualizacaoViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Opened += (_, _) => FocarNoBotaoPrincipal();
        viewModel.PropertyChanged += AoMudarOViewModel;
        KeyDown += (_, argumentos) =>
        {
            if (argumentos.Key == Key.Escape && !_viewModel.EmAndamento)
            {
                Close();
            }
        };
        Closing += (_, _) =>
        {
            viewModel.PropertyChanged -= AoMudarOViewModel;
            if (_viewModel.EstaBaixando)
            {
                _viewModel.CancelarCommand.Execute(null);
            }
        };
    }

    private void AoFechar(object? origem, RoutedEventArgs argumentos) => Close();

    private void AoMudarOViewModel(object? origem, PropertyChangedEventArgs argumentos)
    {
        // Depois de uma falha o foco vai para "Tentar de novo".
        if (string.IsNullOrEmpty(argumentos.PropertyName) && _viewModel.Fase == FaseDaAtualizacao.Falhou)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(FocarNoBotaoPrincipal);
        }
    }

    private void FocarNoBotaoPrincipal()
    {
        var botao = _viewModel.EstaFalhou ? BotaoTentarDeNovo : BotaoBaixarEInstalar;
        if (botao.IsEffectivelyVisible && botao.IsEffectivelyEnabled)
        {
            botao.Focus();
        }
    }
}
