using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>
/// A13.1: a tabela de itens nunca fica sem linha. Em cada tamanho de janela, cada estado do pedido, com e sem as faixas de versão nova e de sem conexão, com 3 e com
/// 40 itens, a área das linhas renderizada tem ao menos uma linha (56 px) e a primeira linha de item aparece, à vista ou ao alcance da rolagem do corpo do editor.
/// O que falta de altura vai para a rolagem do corpo do editor, nunca para dentro da tabela.
/// </summary>
public sealed class TabelaDeItensNaJanelaTestes
{
    private const double Tolerancia = 0.75;

    /// <summary>A altura de uma linha de item: menos que isto e a tabela está lá, mas nenhum item se lê.</summary>
    private const double UmaLinha = 56;

    public static TheoryData<EditorResponsivoTestes.Estado, bool, int> Casos
    {
        get
        {
            var dados = new TheoryData<EditorResponsivoTestes.Estado, bool, int>();
            foreach (var estado in new[] { EditorResponsivoTestes.Estado.Rascunho, EditorResponsivoTestes.Estado.NaFila, EditorResponsivoTestes.Estado.Enviado, EditorResponsivoTestes.Estado.Recusado })
            {
                foreach (var comFaixas in new[] { false, true })
                {
                    foreach (var itens in new[] { 3, 40 })
                    {
                        dados.Add(estado, comFaixas, itens);
                    }
                }
            }

            return dados;
        }
    }

    private static PedidoLocal ComItens(PedidoLocal pedido, int quantidade) =>
        pedido with
        {
            Itens = [.. Enumerable.Range(1, quantidade).Select(numero => new ItemDoPedidoLocal(1, $"Café Torrado 500 g (lote {numero.ToString(CultureInfo.InvariantCulture)})", "UN", 1m, 100m, 0m))],
        };

    [Theory]
    [MemberData(nameof(Casos))]
    public async Task A_tabela_de_itens_tem_ao_menos_uma_linha_em_cada_tamanho_e_estado(EditorResponsivoTestes.Estado estado, bool comFaixas, int itens)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await EditorResponsivoTestes.AbrirAsync(ambiente, estado, comFaixas, pedido => ComItens(pedido, itens));
            var problemas = new List<string>();

            foreach (var (largura, altura, _) in EditorResponsivoTestes.Tamanhos)
            {
                janela.Width = largura;
                janela.Height = altura;
                AuxiliarDeInterface.Assentar();
                AuxiliarDeInterface.Assentar();
                PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
                AuxiliarDeInterface.Assentar();
                problemas.AddRange(Conferir(janela, $"{estado}{(comFaixas ? " com faixas" : string.Empty)} {itens} itens {largura}x{altura}"));
            }

            janela.Close();
            Assert.True(problemas.Count == 0, string.Join(Environment.NewLine, problemas));
        });
    }

    /// <summary>A coluna do nome nunca fica menor que isto (era 125 px na 0.16.0, antes da foto e do botão Informações).</summary>
    private const double NomeMinimo = 125;

    public static TheoryData<int, int> TamanhosDoNome => new()
    {
        { 800, 480 },
        { 911, 512 },
        { 1093, 535 },
        { 1093, 614 },
        { 900, 680 },
        { 1100, 720 },
        { 1440, 900 },
    };

    /// <summary>
    /// A foto e o botão Informações tomaram largura da tabela de itens e a coluna do nome caiu de 125 px para 76 a 94 px em 800 x 480 (todo nome ganhava reticências).
    /// A regra: a coluna do nome tem ao menos 125 px em qualquer tamanho, o nome de teste "Café Torrado 500 g" cabe inteiro e os números (também os grandes) não cortam.
    /// A escala do Windows (100, 125 e 150 %) não muda este layout, que é em pixels lógicos: 800 x 480 é o mesmo em qualquer uma.
    /// </summary>
    [Theory]
    [MemberData(nameof(TamanhosDoNome))]
    public async Task A_coluna_do_nome_tem_ao_menos_125_px_e_o_nome_curto_cabe_inteiro_com_numeros_grandes(int largura, int altura)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await EditorResponsivoTestes.AbrirAsync(
                ambiente,
                EditorResponsivoTestes.Estado.Rascunho,
                ajustar: pedido => pedido with
                {
                    Itens =
                    [
                        new ItemDoPedidoLocal(1, "Café Torrado 500 g", "UN", 1350m, 159m, 1334.56m),
                        new ItemDoPedidoLocal(1, "Café Torrado 500 g", "UN", 12m, 100m, 0m),
                        new ItemDoPedidoLocal(1, "Café Torrado e Moído Especial Gourmet 500 g em Embalagem a Vácuo com Válvula", "UN", 1m, 100m, 0m),
                    ],
                });
            janela.Width = largura;
            janela.Height = altura;
            AuxiliarDeInterface.Assentar();
            AuxiliarDeInterface.Assentar();
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            AuxiliarDeInterface.Assentar();
            var rotulo = $"{largura}x{altura}";
            var problemas = new List<string>();

            var tabela = janela.Achar<ListBox>("TabelaDeItensDoPedido");
            foreach (var indice in new[] { 0, 1 })
            {
                var linha = (ListBoxItem)tabela.ContainerFromIndex(indice)!;
                var nome = linha.GetVisualDescendants().OfType<TextBlock>().First(texto => texto.Name == "TextoDaDescricaoDoItem");
                var inteiro = new TextLayout(nome.Text!, new Typeface(nome.FontFamily, nome.FontStyle, nome.FontWeight), nome.FontSize, Brushes.Black);
                if (nome.Bounds.Width < NomeMinimo - Tolerancia)
                {
                    problemas.Add($"{rotulo}: a coluna do nome tem {nome.Bounds.Width:0.#} px (mínimo {NomeMinimo}).");
                }

                if (inteiro.Width > nome.Bounds.Width + Tolerancia)
                {
                    problemas.Add($"{rotulo}: o nome \"{nome.Text}\" ({inteiro.Width:0.#} px) não cabe na coluna ({nome.Bounds.Width:0.#} px).");
                }
            }

            // O nome muito longo continua com reticências e a dica com o texto inteiro (nada some sem ter como ler). A 3ª linha pode estar fora da vista (a lista só desenha as que cabem).
            if (tabela.ContainerFromIndex(2) is ListBoxItem terceira)
            {
                var longa = terceira.GetVisualDescendants().OfType<TextBlock>().First(texto => texto.Name == "TextoDaDescricaoDoItem");
                Assert.Equal(TextTrimming.CharacterEllipsis, longa.TextTrimming);
                Assert.Equal(longa.Text, ToolTip.GetTip(longa));
            }

            // E nenhum outro texto da aba (cabeçalhos das colunas, números, "Mínimo ...") fica cortado.
            problemas.AddRange(TextoCortadoNoEditorTestes.Cortados(EditorResponsivoTestes.EditorDa(janela), rotulo));
            janela.Close();
            Assert.True(problemas.Count == 0, string.Join(Environment.NewLine, problemas));
        });
    }

    private static List<string> Conferir(Window janela, string rotulo)
    {
        var problemas = new List<string>();
        var corpo = janela.Achar<ScrollViewer>("RolagemDoEditor");
        var tabela = janela.Achar<ScrollViewer>("RolagemDaTabelaDeItens");

        if (!tabela.IsEffectivelyVisible || tabela.Bounds.Height < UmaLinha - Tolerancia)
        {
            problemas.Add($"{rotulo}: a área das linhas da tabela tem {tabela.Bounds.Height:0.#} px (mínimo {UmaLinha}).");

            return problemas;
        }

        var primeira = janela.Achar<ItemsControl>("TabelaDeItensDoPedido").GetVisualDescendants().OfType<Border>().FirstOrDefault(borda => borda.Classes.Contains("linha-de-tabela"));
        if (primeira is null || !primeira.IsEffectivelyVisible)
        {
            problemas.Add($"{rotulo}: a primeira linha de item não foi desenhada.");

            return problemas;
        }

        var topo = primeira.TranslatePoint(default, tabela)!.Value.Y;
        var visivel = Math.Min(topo + primeira.Bounds.Height, tabela.Viewport.Height) - Math.Max(topo, 0);
        if (visivel < Math.Min(primeira.Bounds.Height, UmaLinha) - Tolerancia)
        {
            problemas.Add($"{rotulo}: da primeira linha só {visivel:0.#} px aparecem na tabela (linha de {primeira.Bounds.Height:0.#}, área de {tabela.Viewport.Height:0.#}).");
        }

        // Ao alcance da rolagem do corpo: com o corpo rolado até onde der, a tabela cabe inteira na área visível do corpo.
        var alturaDaTabela = tabela.Bounds.Height;
        if (alturaDaTabela > corpo.Viewport.Height + Tolerancia)
        {
            problemas.Add($"{rotulo}: a tabela ({alturaDaTabela:0.#} px) não cabe na área visível do corpo do editor ({corpo.Viewport.Height:0.#} px).");
        }

        return problemas;
    }
}
