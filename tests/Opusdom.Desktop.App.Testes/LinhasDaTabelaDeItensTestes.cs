using System;
using System.Collections.Generic;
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
/// A14.1: as linhas da tabela de itens (agora somente leitura, com a coluna "ID do produto") se leem em cada tamanho de janela e estado do pedido, com 3 e com 40 itens
/// de nome longo, ID de seis dígitos, valores grandes, desconto e erro de linha: toda célula tem altura, nenhuma invade a vizinha, nenhum texto sai cortado sem querer
/// (o nome corta com reticências e leva o texto inteiro na dica) e a tabela não tem caixa de texto.
/// </summary>
public sealed class LinhasDaTabelaDeItensTestes
{
    private const double Tolerancia = 1.0;

    private const string NomeLongo = "Café Torrado e Moído Tradicional Extra Forte 500 g Embalagem a Vácuo com Válvula (lote especial de safra)";

    private static readonly string[] CelulasEmOrdem =
        ["TextoDoIdDoProdutoDoItem", "TextoDaDescricaoDoItem", "TextoDaQuantidadeDoItem", "TextoDoPrecoDoItem", "TextoDoDescontoDoItem", "TextoDoTotalDoItem", "BotaoRemoverItem"];

    public static TheoryData<EditorResponsivoTestes.Estado, int> Casos
    {
        get
        {
            var dados = new TheoryData<EditorResponsivoTestes.Estado, int>();
            foreach (var estado in new[] { EditorResponsivoTestes.Estado.Rascunho, EditorResponsivoTestes.Estado.NaFila, EditorResponsivoTestes.Estado.Enviado, EditorResponsivoTestes.Estado.Recusado })
            {
                foreach (var itens in new[] { 3, 40 })
                {
                    dados.Add(estado, itens);
                }
            }

            return dados;
        }
    }

    private static PedidoLocal ComItens(PedidoLocal pedido, int quantidade, bool valoresGrandes) =>
        pedido with
        {
            Itens =
            [
                .. Enumerable.Range(1, quantidade).Select(numero => new ItemDoPedidoLocal(
                    valoresGrandes ? 123456 + numero : 1,
                    $"{NomeLongo} {numero}",
                    "UN",
                    valoresGrandes && numero % 2 == 0 ? 12345.6789m : 2m,
                    valoresGrandes && numero % 2 == 0 ? 9876.5432m : 100m,
                    valoresGrandes && numero % 3 == 0 ? 1234.56m : 0m)),
            ],
        };

    [Theory]
    [MemberData(nameof(Casos))]
    public async Task As_linhas_da_tabela_se_leem_sem_celula_sobreposta_ou_texto_cortado(EditorResponsivoTestes.Estado estado, int itens)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await EditorResponsivoTestes.AbrirAsync(ambiente, estado, false, pedido => ComItens(pedido, itens, estado == EditorResponsivoTestes.Estado.Rascunho));
            var problemas = new List<string>();

            foreach (var (largura, altura, _) in EditorResponsivoTestes.Tamanhos)
            {
                janela.Width = largura;
                janela.Height = altura;
                AuxiliarDeInterface.Assentar();
                AuxiliarDeInterface.Assentar();
                PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
                AuxiliarDeInterface.Assentar();

                var rotulo = $"{estado} {itens} itens {largura}x{altura}";
                var tabela = janela.Achar<ListBox>("TabelaDeItensDoPedido");
                if (tabela.GetVisualDescendants().OfType<TextBox>().Any())
                {
                    problemas.Add($"{rotulo}: a tabela tem uma caixa de texto.");
                }

                var linhas = tabela.GetVisualDescendants().OfType<ListBoxItem>().Where(linha => linha.IsEffectivelyVisible && linha.Bounds.Height > 0).ToList();
                if (linhas.Count == 0)
                {
                    problemas.Add($"{rotulo}: nenhuma linha desenhada.");
                    continue;
                }

                foreach (var linha in linhas.Take(8))
                {
                    problemas.AddRange(ConferirLinha(janela, linha, rotulo));
                }

                problemas.AddRange(TextoCortadoNoEditorTestes.Cortados(tabela, rotulo));
            }

            janela.Close();
            Assert.True(problemas.Count == 0, string.Join(Environment.NewLine, problemas.Distinct()));
        });
    }

    private static IEnumerable<string> ConferirLinha(Window janela, ListBoxItem linha, string rotulo)
    {
        var anterior = double.NegativeInfinity;
        foreach (var nome in CelulasEmOrdem)
        {
            var celula = linha.GetVisualDescendants().OfType<Control>().FirstOrDefault(controle => controle.Name == nome);
            if (celula is null)
            {
                yield return $"{rotulo}: a linha não tem a célula '{nome}'.";
                continue;
            }

            // O desconto em R$ só aparece no item que tem desconto (vazio, a célula não ocupa nada) e o botão de remover some no pedido que não se edita.
            if (celula is TextBlock { Text: null or "" } || !celula.IsEffectivelyVisible)
            {
                continue;
            }

            if (celula.Bounds.Width <= 0 || celula.Bounds.Height <= 0)
            {
                yield return $"{rotulo}: a célula '{nome}' mede {celula.Bounds.Width:0.#} x {celula.Bounds.Height:0.#}.";
                continue;
            }

            var inicio = celula.TranslatePoint(default, janela)!.Value.X;
            var fim = inicio + celula.Bounds.Width;
            if (inicio < anterior - Tolerancia)
            {
                yield return $"{rotulo}: a célula '{nome}' começa em {inicio:0.#}, antes do fim da anterior ({anterior:0.#}).";
            }

            anterior = Math.Max(anterior, fim);
            if (fim > janela.Bounds.Width + Tolerancia)
            {
                yield return $"{rotulo}: a célula '{nome}' termina em {fim:0.#}, fora da janela de {janela.Bounds.Width:0.#}.";
            }
        }

        var descricao = linha.GetVisualDescendants().OfType<TextBlock>().First(texto => texto.Name == "TextoDaDescricaoDoItem");
        if (Avalonia.Controls.ToolTip.GetTip(descricao) is not string dica || dica != descricao.Text)
        {
            yield return $"{rotulo}: o nome do item não leva o texto inteiro na dica.";
        }
    }
}
