using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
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
