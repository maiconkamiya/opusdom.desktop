using System;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

using Opusdom.Desktop.App.ViewModels;

namespace Opusdom.Desktop.App.Views;

/// <summary>
/// O diálogo do item. A lógica está em <see cref="DialogoDoItemViewModel"/>; aqui moram o foco na quantidade (com o texto selecionado) ao abrir, o Esc (cancela)
/// e o Enter (confirma, se o item é válido).
/// </summary>
public partial class JanelaDoItem : Window
{
    private readonly DialogoDoItemViewModel? _modelo;

    /// <summary>Construtor do carregador de XAML (o designer).</summary>
    public JanelaDoItem()
    {
        InitializeComponent();
    }

    /// <summary>Cria a janela.</summary>
    /// <param name="modelo">O view model do diálogo.</param>
    public JanelaDoItem(DialogoDoItemViewModel modelo)
    {
        ArgumentNullException.ThrowIfNull(modelo);

        InitializeComponent();
        _modelo = modelo;
        DataContext = modelo;
        modelo.FecharSolicitado += AoPedirParaFechar;
        Closed += (_, _) => modelo.FecharSolicitado -= AoPedirParaFechar;
        Opened += (_, _) => Dispatcher.UIThread.Post(FocarOCampoInicial, DispatcherPriority.Loaded);
        KeyDown += AoApertarTecla;
    }

    private void AoPedirParaFechar() => Close();

    private void FocarOCampoInicial()
    {
        if (_modelo is { SomenteLeitura: true })
        {
            BotaoFecharItem.Focus();

            return;
        }

        CampoQuantidadeNoDialogo.Focus();
        CampoQuantidadeNoDialogo.SelectAll();
    }

    private void AoApertarTecla(object? remetente, KeyEventArgs argumentos)
    {
        if (_modelo is null)
        {
            return;
        }

        if (argumentos.Key == Key.Escape)
        {
            argumentos.Handled = true;
            _modelo.CancelarCommand.Execute(null);
        }
        else if (argumentos.Key == Key.F3 && _modelo.TemInformacoes)
        {
            argumentos.Handled = true;
            _ = _modelo.MostrarInformacoesCommand.ExecuteAsync(null);
        }
        else if (argumentos.Key == Key.Enter && argumentos.Source is not Button)
        {
            argumentos.Handled = true;
            if (_modelo.SomenteLeitura)
            {
                _modelo.CancelarCommand.Execute(null);
            }
            else if (_modelo.ConfirmarCommand.CanExecute(null))
            {
                _modelo.ConfirmarCommand.Execute(null);
            }
        }
    }
}
