using System;
using System.Collections.Generic;

using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Opusdom.Desktop.App.Views;

/// <summary>
/// Pergunta com várias opções, cada uma num botão. Fecha com o índice da opção escolhida, ou com -1 (cancelar ou Esc). O primeiro botão é o destacado.
/// </summary>
public partial class DialogoEscolha : Window
{
    /// <summary>Cria o diálogo.</summary>
    /// <param name="mensagem">A pergunta.</param>
    /// <param name="opcoes">Os textos dos botões.</param>
    /// <param name="textoDeCancelar">O texto do botão de cancelar.</param>
    public DialogoEscolha(string mensagem, IReadOnlyList<string> opcoes, string textoDeCancelar)
    {
        ArgumentNullException.ThrowIfNull(opcoes);

        InitializeComponent();
        TextoDaPergunta.Text = mensagem;
        BotaoCancelar.Content = textoDeCancelar;
        for (var indice = 0; indice < opcoes.Count; indice++)
        {
            var escolhida = indice;
            var botao = new Button
            {
                Name = "BotaoDaOpcao" + indice,
                Content = opcoes[indice],
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            };
            if (indice == 0)
            {
                botao.Classes.Add("principal");
            }

            botao.Click += (_, _) => Close(escolhida);
            PainelDasOpcoes.Children.Add(botao);
        }

        KeyDown += (_, argumentos) =>
        {
            if (argumentos.Key == Avalonia.Input.Key.Escape)
            {
                Close(-1);
            }
        };
    }

    private void AoCancelar(object? origem, RoutedEventArgs argumentos) => Close(-1);
}
