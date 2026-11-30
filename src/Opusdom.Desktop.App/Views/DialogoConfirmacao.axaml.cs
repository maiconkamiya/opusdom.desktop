using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Opusdom.Desktop.App.Views;

/// <summary>Pergunta de sim ou não. Fecha com <c>true</c> (confirmar) ou <c>false</c> (cancelar ou Esc).</summary>
public partial class DialogoConfirmacao : Window
{
    /// <summary>Cria o diálogo.</summary>
    /// <param name="mensagem">A pergunta.</param>
    /// <param name="textoDeConfirmar">O texto do botão de confirmar.</param>
    /// <param name="textoDeCancelar">O texto do botão de cancelar.</param>
    public DialogoConfirmacao(string mensagem, string textoDeConfirmar, string textoDeCancelar)
    {
        InitializeComponent();
        TextoDaPergunta.Text = mensagem;
        BotaoConfirmar.Content = textoDeConfirmar;
        BotaoCancelar.Content = textoDeCancelar;
        KeyDown += (_, argumentos) =>
        {
            if (argumentos.Key == Avalonia.Input.Key.Escape)
            {
                Close(false);
            }
        };
    }

    private void AoConfirmar(object? origem, RoutedEventArgs argumentos) => Close(true);

    private void AoCancelar(object? origem, RoutedEventArgs argumentos) => Close(false);
}
