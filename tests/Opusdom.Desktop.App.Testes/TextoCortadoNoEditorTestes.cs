using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.Pedidos;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>
/// A13.1: nenhum texto visível do editor aparece cortado sem querer. Compara o texto inteiro, medido com a mesma fonte, com o espaço que o <see cref="TextBlock"/> recebeu:
/// uma linha que não cabe na largura, ou mais linhas que o <see cref="TextBlock.MaxLines"/>, é texto cortado (com ou sem reticências). Só passam os textos que cortam de
/// propósito, nomeados em <see cref="CortesDePropósito"/>.
/// </summary>
public sealed class TextoCortadoNoEditorTestes
{
    /// <summary>1 px de arredondamento do layout; o título de aba cortado em 2 px (o ")" de "Itens (3)") já conta.</summary>
    private const double Tolerancia = 1.0;

    /// <summary>Os textos que a tela corta de propósito (nome de produto longo na linha de entrada e na lista de itens, a mensagem da entrada), sempre com o texto inteiro na dica.</summary>
    private static readonly string[] CortesDePropósito = ["TextoDoProdutoDaEntrada", "MensagemDaEntradaDeItem", "TextoDaDescricaoDoItem"];

    private static readonly (int Largura, int Altura)[] Tamanhos = [(1100, 720), (1093, 614), (1093, 535), (911, 512), (900, 680), (800, 480)];

    public static TheoryData<EditorResponsivoTestes.Estado> Estados => new()
    {
        EditorResponsivoTestes.Estado.Rascunho,
        EditorResponsivoTestes.Estado.NaFila,
        EditorResponsivoTestes.Estado.Enviado,
        EditorResponsivoTestes.Estado.Recusado,
        EditorResponsivoTestes.Estado.RecusadoComAvisos,
    };

    /// <summary>Os textos visíveis de <paramref name="raiz"/> que não cabem no espaço recebido.</summary>
    internal static List<string> Cortados(Visual raiz, string rotulo)
    {
        var problemas = new List<string>();
        foreach (var bloco in raiz.GetVisualDescendants().OfType<TextBlock>())
        {
            if (!bloco.IsEffectivelyVisible || bloco.Bounds.Width <= 0 || string.IsNullOrEmpty(bloco.Text) || bloco.Inlines is { Count: > 0 } || (bloco.Name is { } nome && CortesDePropósito.Contains(nome)))
            {
                continue;
            }

            // O texto de apoio de uma caixa de texto (a dica de preenchimento) é só um exemplo e some quando a pessoa digita; não conta como texto da tela.
            if (bloco.GetVisualAncestors().Any(ancestral => ancestral is TextBox))
            {
                continue;
            }

            var disponivel = bloco.Bounds.Width - bloco.Padding.Left - bloco.Padding.Right;
            var tipografia = new Typeface(bloco.FontFamily, bloco.FontStyle, bloco.FontWeight);
            if (bloco.TextWrapping == TextWrapping.NoWrap)
            {
                var inteiro = new TextLayout(bloco.Text, tipografia, bloco.FontSize, Brushes.Black);
                if (inteiro.Width > disponivel + Tolerancia)
                {
                    problemas.Add($"{rotulo}: TextBlock '{bloco.Name ?? "sem nome"}' corta \"{Resumo(bloco.Text)}\" (texto de {inteiro.Width:0.#} px em {disponivel:0.#}).");
                }

                continue;
            }

            if (bloco.MaxLines > 0)
            {
                var quebrado = new TextLayout(bloco.Text, tipografia, bloco.FontSize, Brushes.Black, TextAlignment.Left, bloco.TextWrapping, TextTrimming.None, null, FlowDirection.LeftToRight, disponivel, double.PositiveInfinity);
                if (quebrado.TextLines.Count > bloco.MaxLines)
                {
                    problemas.Add($"{rotulo}: TextBlock '{bloco.Name ?? "sem nome"}' corta \"{Resumo(bloco.Text)}\" ({quebrado.TextLines.Count} linhas de texto para o máximo de {bloco.MaxLines}).");
                }
            }
        }

        return problemas;
    }

    /// <summary>
    /// As dicas de preenchimento (placeholder) das caixas de texto vazias e visíveis de <paramref name="raiz"/> que não cabem na largura útil da caixa (largura menos o
    /// recuo e a borda), medidas com a mesma fonte da caixa. A dica some quando a pessoa digita, mas enquanto está lá não pode sair truncada.
    /// </summary>
    internal static List<string> DicasCortadas(Visual raiz, string rotulo)
    {
        var problemas = new List<string>();
        foreach (var caixa in raiz.GetVisualDescendants().OfType<TextBox>())
        {
            if (!caixa.IsEffectivelyVisible || caixa.Bounds.Width <= 0 || !string.IsNullOrEmpty(caixa.Text) || string.IsNullOrEmpty(caixa.PlaceholderText))
            {
                continue;
            }

            var util = caixa.Bounds.Width - caixa.Padding.Left - caixa.Padding.Right - caixa.BorderThickness.Left - caixa.BorderThickness.Right;
            var tipografia = new Typeface(caixa.FontFamily, caixa.FontStyle, caixa.FontWeight);
            var dica = new TextLayout(caixa.PlaceholderText, tipografia, caixa.FontSize, Brushes.Black);
            if (dica.Width > util + Tolerancia)
            {
                problemas.Add($"{rotulo}: a dica \"{caixa.PlaceholderText}\" da caixa '{caixa.Name ?? "sem nome"}' mede {dica.Width:0.#} px e a caixa só dá {util:0.#}.");
            }
        }

        return problemas;
    }

    private static string Resumo(string texto) => texto.Length <= 40 ? texto : texto[..40] + "...";

    [Theory]
    [MemberData(nameof(Estados))]
    public async Task Nenhum_texto_do_editor_fica_cortado_em_nenhum_tamanho_aba_ou_sub_aba(EditorResponsivoTestes.Estado estado)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await EditorResponsivoTestes.AbrirAsync(ambiente, estado, ajustar: pedido => pedido with { Itens = [.. Enumerable.Range(1, 3).Select(numero => new Opusdom.Desktop.Core.Pedidos.ItemDoPedidoLocal(1, $"Café Torrado 500 g {numero}", "UN", 1m, 100m, 0m))] });
            var problemas = new HashSet<string>();

            foreach (var (largura, altura) in Tamanhos)
            {
                janela.Width = largura;
                janela.Height = altura;
                AuxiliarDeInterface.Assentar();
                AuxiliarDeInterface.Assentar();

                foreach (var (posicao, nome) in EditorResponsivoTestes.SubAbas)
                {
                    PedidosTestes.IrParaSubAba(editor, posicao);
                    problemas.UnionWith(Cortados(EditorResponsivoTestes.EditorDa(janela), $"{estado} {largura}x{altura} / {nome}"));
                }

                PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
                problemas.UnionWith(Cortados(EditorResponsivoTestes.EditorDa(janela), $"{estado} {largura}x{altura} / Itens"));
                PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaObservacoes);
                problemas.UnionWith(Cortados(EditorResponsivoTestes.EditorDa(janela), $"{estado} {largura}x{altura} / Observações"));
            }

            janela.Close();
            Assert.True(problemas.Count == 0, string.Join(Environment.NewLine, problemas));
        });
    }

    [Theory]
    [InlineData(1093, 535)]
    [InlineData(911, 512)]
    [InlineData(800, 480)]
    public async Task Nenhuma_dica_de_campo_vazio_do_editor_sai_truncada_na_densidade_compacta(int largura, int altura)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await EditorResponsivoTestes.AbrirAsync(ambiente, EditorResponsivoTestes.Estado.Rascunho);
            var problemas = new HashSet<string>();
            janela.Width = largura;
            janela.Height = altura;
            AuxiliarDeInterface.Assentar();
            AuxiliarDeInterface.Assentar();

            foreach (var (posicao, nome) in EditorResponsivoTestes.SubAbas)
            {
                PedidosTestes.IrParaSubAba(editor, posicao);
                problemas.UnionWith(DicasCortadas(EditorResponsivoTestes.EditorDa(janela), $"{largura}x{altura} / {nome}"));
            }

            foreach (var (aba, nome) in new[] { (EditorDoPedidoViewModel.AbaItens, "Itens"), (EditorDoPedidoViewModel.AbaProduto, "Produto"), (EditorDoPedidoViewModel.AbaObservacoes, "Observações") })
            {
                PedidosTestes.IrParaAba(editor, aba);
                problemas.UnionWith(DicasCortadas(EditorResponsivoTestes.EditorDa(janela), $"{largura}x{altura} / {nome}"));
            }

            // Os campos da linha de entrada ficam alinhados ao próprio rótulo (um campo de largura fixa num painel mais largo ficava centralizado, à direita do rótulo).
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            foreach (var campo in new[] { "CampoQuantidadeDaEntrada", "CampoPrecoDaEntrada", "CampoDescontoDaEntrada" })
            {
                var caixa = janela.Achar<TextBox>(campo);
                var rotulo = ((Panel)caixa.Parent!).Children.OfType<TextBlock>().First();
                var desvio = caixa.TranslatePoint(default, janela)!.Value.X - rotulo.TranslatePoint(default, janela)!.Value.X;
                if (Math.Abs(desvio) > Tolerancia)
                {
                    problemas.Add($"{largura}x{altura} / Itens: '{campo}' começa {desvio:0.#} px à direita do rótulo \"{rotulo.Text}\".");
                }
            }

            janela.Close();
            Assert.True(problemas.Count == 0, string.Join(Environment.NewLine, problemas));
        });
    }
}
