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
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Cadastros;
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

    /// <summary>A altura de uma linha de item na densidade padrão e na ampla: menos que isto e a tabela está lá, mas nenhum item se lê. Na compacta a linha tem uns 46 px e a área mínima é essa.</summary>
    private const double UmaLinha = 56;

    /// <summary>A altura que a área das linhas da tabela garante na densidade compacta: a de uma linha daquela densidade (46 px) mais 2 de folga.</summary>
    private const double UmaLinhaCompacta = 46;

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

    /// <summary>
    /// A coluna do nome nunca fica menor que isto (era 125 px na 0.16.0, antes da foto e do botão Informações). Os 134 dão folga a "Arroz Agulhinha 5 kg" (129,8 px), que com
    /// 129 px de coluna ganhava reticências na janela real (AMD, 3ª verificação).
    /// </summary>
    private const double NomeMinimo = 134;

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
    /// A regra: a coluna do nome tem ao menos 134 px em qualquer tamanho, o nome de teste "Café Torrado 500 g" cabe inteiro e os números (também os grandes) não cortam.
    /// A escala do Windows (100, 125 e 150 %) não muda este layout, que é em pixels lógicos: 800 x 480 é o mesmo em qualquer uma.
    /// </summary>
    [Theory]
    [MemberData(nameof(TamanhosDoNome))]
    public async Task A_coluna_do_nome_tem_ao_menos_134_px_e_o_nome_curto_cabe_inteiro_com_numeros_grandes(int largura, int altura)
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
                if (nome.Bounds.Width < NomeMinimo)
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

    /// <summary>
    /// O orçamento de largura da tabela em 800 x 480 (A17, 2ª rodada no AMD). Com a barra de rolagem de 17 px do corpo do editor presente (simulada com a janela 17 px mais
    /// estreita quando a barra não aparece; mais 2 px de arredondamento da escala de 125 e 150 %): o nome tem 134 px ou mais ("Arroz Agulhinha 5 kg", de 129,8 px, cabe inteiro), o ID de 7 algarismos cabe, "Mínimo R$ 9.999,99"
    /// fica em UMA linha (a 2ª linha atravessa as colunas da quantidade e do preço) e nenhum outro texto da tabela corta.
    /// </summary>
    [Theory]
    [InlineData(EditorResponsivoTestes.Estado.Rascunho, 800)]
    [InlineData(EditorResponsivoTestes.Estado.Rascunho, 783)]
    [InlineData(EditorResponsivoTestes.Estado.Rascunho, 781)]
    [InlineData(EditorResponsivoTestes.Estado.NaFila, 800)]
    [InlineData(EditorResponsivoTestes.Estado.NaFila, 798)]
    [InlineData(EditorResponsivoTestes.Estado.Enviado, 800)]
    [InlineData(EditorResponsivoTestes.Estado.Enviado, 798)]
    [InlineData(EditorResponsivoTestes.Estado.Recusado, 800)]
    [InlineData(EditorResponsivoTestes.Estado.Recusado, 798)]
    public async Task Em_800x480_com_a_barra_de_rolagem_o_nome_tem_134_px_o_ID_de_7_algarismos_e_o_minimo_de_4_digitos_cabem(EditorResponsivoTestes.Estado estado, int largura)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await EditorResponsivoTestes.AbrirAsync(
                ambiente,
                estado,
                ajustar: pedido => pedido with
                {
                    Itens =
                    [
                        new ItemDoPedidoLocal(1, "Arroz Agulhinha 5 kg", "PC", 10m, 100m, 0m),
                        new ItemDoPedidoLocal(1, "Brinde Promocional sem Foto", "UN", 1m, estado == EditorResponsivoTestes.Estado.Rascunho ? 10m : 100m, 0m),
                        new ItemDoPedidoLocal(1, "Café Torrado 500 g", "UN", 12m, 100m, 0m),
                        new ItemDoPedidoLocal(1, "Café Torrado e Moído Especial Gourmet 500 g em Embalagem a Vácuo com Válvula", "UN", 1250m, 159.9m, 0m),
                    ],
                });
            janela.MinWidth = 0;
            janela.MinHeight = 0;
            janela.Width = largura;
            janela.Height = 480;
            AuxiliarDeInterface.Assentar();
            AuxiliarDeInterface.Assentar();
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            AuxiliarDeInterface.Assentar();

            // O pior texto da coluna do preço: o mínimo de 4 dígitos (e o de 3, que quebrava em 2 linhas na 0.17.0 antes da correção).
            editor.Itens[0].MostrarReferencia(new PrecoDoItem(10000m, 9999.99m, null), true);
            editor.Itens[1].MostrarReferencia(new PrecoDoItem(159.9m, 123.45m, null), true);
            editor.Itens[2].MostrarReferencia(null, true);
            AuxiliarDeInterface.Assentar();
            var rotulo = $"{estado} {largura}x480";
            var problemas = new List<string>();

            var tabela = janela.Achar<ListBox>("TabelaDeItensDoPedido");
            var algum = false;
            for (var indice = 0; indice < tabela.ItemCount; indice++)
            {
                if (tabela.ContainerFromIndex(indice) is not ListBoxItem linha)
                {
                    continue;
                }

                algum = true;
                TextBlock Texto(string nome) => linha.GetVisualDescendants().OfType<TextBlock>().First(texto => texto.Name == nome);
                var descricao = Texto("TextoDaDescricaoDoItem");
                var minimo = Texto("TextoDoMinimo");
                if (descricao.Bounds.Width < NomeMinimo)
                {
                    problemas.Add($"{rotulo} linha {indice + 1}: o nome tem {descricao.Bounds.Width:0.#} px (mínimo {NomeMinimo}).");
                }

                var nomeInteiro = new TextLayout(descricao.Text!, new Typeface(descricao.FontFamily, descricao.FontStyle, descricao.FontWeight), descricao.FontSize, Brushes.Black).Width;
                if (nomeInteiro <= NomeMinimo && nomeInteiro > descricao.Bounds.Width + Tolerancia)
                {
                    problemas.Add($"{rotulo} linha {indice + 1}: \"{descricao.Text}\" ({nomeInteiro:0.#} px) tem menos de 134 px e ainda assim não cabe ({descricao.Bounds.Width:0.#}).");
                }

                // "Arroz Agulhinha 5 kg" (129,8 px) cabe inteiro, sem reticências; "Brinde Promocional sem Foto" (185 px) continua com reticências e a dica com o nome inteiro.
                if (descricao.Text == "Arroz Agulhinha 5 kg" && nomeInteiro > descricao.Bounds.Width)
                {
                    problemas.Add($"{rotulo} linha {indice + 1}: \"{descricao.Text}\" ({nomeInteiro:0.#} px) não cabe na coluna do nome ({descricao.Bounds.Width:0.#} px) e ganha reticências.");
                }

                if (descricao.Text == "Brinde Promocional sem Foto" && (descricao.TextTrimming != TextTrimming.CharacterEllipsis || ToolTip.GetTip(descricao) as string != descricao.Text))
                {
                    problemas.Add($"{rotulo} linha {indice + 1}: o nome longo devia ter reticências e a dica com o texto inteiro.");
                }

                if (minimo.Bounds.Height > (minimo.FontSize * 1.6) + Tolerancia)
                {
                    problemas.Add($"{rotulo} linha {indice + 1}: \"{minimo.Text}\" quebra em mais de uma linha (altura {minimo.Bounds.Height:0.#} px).");
                }
            }

            Assert.True(algum, "nenhuma linha da tabela foi desenhada");

            // O ID de 7 algarismos cabe na coluna do ID: mede-se o texto de verdade, com a fonte da coluna.
            var idDaLinha = tabela.GetVisualDescendants().OfType<TextBlock>().First(texto => texto.Name == "TextoDoIdDoProdutoDoItem");
            var idLargo = new TextLayout("1234567", new Typeface(idDaLinha.FontFamily, idDaLinha.FontStyle, idDaLinha.FontWeight), idDaLinha.FontSize, Brushes.Black).Width;
            if (idLargo > idDaLinha.Bounds.Width)
            {
                problemas.Add($"{rotulo}: um ID de 7 algarismos mede {idLargo:0.#} px e a coluna do ID tem {idDaLinha.Bounds.Width:0.#}.");
            }

            // Nenhum texto da aba (números, cabeçalhos, "Mínimo ...") fica cortado.
            problemas.AddRange(TextoCortadoNoEditorTestes.Cortados(EditorResponsivoTestes.EditorDa(janela), rotulo));
            janela.Close();
            Assert.True(problemas.Count == 0, string.Join(Environment.NewLine, problemas));
        });
    }

    /// <summary>
    /// A fonte do Windows (100 e 150 %) soma até 7 px à altura da aba Itens, e a tabela de itens passava do corpo do editor em 2 a 7 px, abrindo a barra de rolagem de
    /// 17 px que tirava largura do nome. O headless não soma esses pixels, então se simula com a janela mais baixa: com 8 px a menos de altura o corpo do editor
    /// continua sem nada para rolar (antes bastavam 0 px a menos para estourar 2 px). Só o rascunho: nos demais estados (fila, enviado, recusado) o corpo tem os painéis
    /// próprios do estado e rola de verdade, com a barra sempre presente; a coluna do nome cobre isso no teste do orçamento de largura.
    /// </summary>
    [Theory]
    [InlineData(EditorResponsivoTestes.Estado.Rascunho, 480)]
    [InlineData(EditorResponsivoTestes.Estado.Rascunho, 472)]
    public async Task Em_800x480_o_corpo_do_editor_nao_estoura_nem_com_8_px_a_menos_de_altura_e_a_barra_nao_toma_largura(EditorResponsivoTestes.Estado estado, int altura)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();

            // O pedido do AMD: um item com preço abaixo do mínimo, que acende o painel "Falta 1 ponto para fechar o pedido" abaixo das abas.
            var (janela, _, editor) = await EditorResponsivoTestes.AbrirAsync(
                ambiente,
                estado,
                ajustar: pedido => pedido with
                {
                    Itens =
                    [
                        new ItemDoPedidoLocal(1, "Café Torrado 500 g", "UN", 12m, 100m, 0m),
                        new ItemDoPedidoLocal(1, "Brinde Promocional sem Foto", "UN", 1m, estado == EditorResponsivoTestes.Estado.Rascunho ? 10m : 100m, 0m),
                    ],
                });
            janela.MinWidth = 0;
            janela.MinHeight = 0;
            janela.Width = 800;
            janela.Height = altura;
            AuxiliarDeInterface.Assentar();
            AuxiliarDeInterface.Assentar();
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            AuxiliarDeInterface.Assentar();

            var corpo = janela.Achar<ScrollViewer>("RolagemDoEditor");
            Assert.True(corpo.Extent.Height <= corpo.Viewport.Height + 0.5, $"{estado} 800x{altura}: o corpo do editor passa {corpo.Extent.Height - corpo.Viewport.Height:0.#} px da área visível e abre a barra de rolagem");
            var descricao = janela.Achar<ListBox>("TabelaDeItensDoPedido").GetVisualDescendants().OfType<TextBlock>().First(texto => texto.Name == "TextoDaDescricaoDoItem");
            Assert.True(descricao.Bounds.Width >= NomeMinimo, $"{estado} 800x{altura}: o nome tem {descricao.Bounds.Width:0.#} px");
            janela.Close();
        });
    }

    /// <summary>
    /// A 4ª rodada no AMD: com 100 itens ou mais (3 algarismos no "#") na janela maximizada, a foto cobria ~2 px do último algarismo (a coluna do "#" tinha 22 px).
    /// Mede o texto do número de verdade, com a fonte da coluna, contra o começo da foto (a largura da coluna do "#"), em cada densidade.
    /// </summary>
    [Theory]
    [InlineData(1440, 900)]
    [InlineData(1280, 720)]
    [InlineData(800, 480)]
    public async Task Com_100_itens_ou_mais_o_numero_de_3_algarismos_nao_e_coberto_pela_foto(int largura, int altura)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await EditorResponsivoTestes.AbrirAsync(ambiente, EditorResponsivoTestes.Estado.Rascunho, ajustar: pedido => ComItens(pedido, 120));
            janela.MinWidth = 0;
            janela.MinHeight = 0;
            janela.Width = largura;
            janela.Height = altura;
            AuxiliarDeInterface.Assentar();
            AuxiliarDeInterface.Assentar();
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            AuxiliarDeInterface.Assentar();
            var rotulo = $"{largura}x{altura} ({EditorResponsivoTestes.EditorDa(janela).Densidade})";

            var tabela = janela.Achar<ListBox>("TabelaDeItensDoPedido");

            // A lista só desenha as linhas que cabem: leva a rolagem ao fim para os números de 3 algarismos (100 a 120) existirem na tela.
            tabela.ScrollIntoView(119);
            AuxiliarDeInterface.Assentar();
            AuxiliarDeInterface.Assentar();
            var verificadas = 0;
            for (var indice = 99; indice < tabela.ItemCount; indice++)
            {
                if (tabela.ContainerFromIndex(indice) is not ListBoxItem linha)
                {
                    continue;
                }

                var numero = linha.GetVisualDescendants().OfType<TextBlock>().First(texto => texto.Text == (indice + 1).ToString(CultureInfo.InvariantCulture));
                var foto = linha.GetVisualDescendants().OfType<FotoDoProdutoView>().First(candidata => candidata.Name == "FotoDoItem");
                var texto = new TextLayout(numero.Text!, new Typeface(numero.FontFamily, numero.FontStyle, numero.FontWeight), numero.FontSize, Brushes.Black).Width;
                var disponivel = foto.TranslatePoint(default, numero)!.Value.X;
                Assert.True(texto <= disponivel + Tolerancia, $"{rotulo}: o número {numero.Text} mede {texto:0.##} px e a foto começa a {disponivel:0.##} px do início da coluna do \"#\".");
                verificadas++;
            }

            Assert.True(verificadas > 0, $"{rotulo}: nenhuma linha com número de 3 algarismos foi desenhada.");
            janela.Close();
        });
    }

    private static List<string> Conferir(Window janela, string rotulo)
    {
        var problemas = new List<string>();
        var corpo = janela.Achar<ScrollViewer>("RolagemDoEditor");
        var tabela = janela.Achar<ScrollViewer>("RolagemDaTabelaDeItens");

        var minimoDaArea = EditorResponsivoTestes.EditorDa(janela).Densidade == DensidadeDoEditor.Compacta ? UmaLinhaCompacta : UmaLinha;
        if (!tabela.IsEffectivelyVisible || tabela.Bounds.Height < minimoDaArea - Tolerancia)
        {
            problemas.Add($"{rotulo}: a área das linhas da tabela tem {tabela.Bounds.Height:0.#} px (mínimo {minimoDaArea}).");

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
        if (visivel < Math.Min(primeira.Bounds.Height, minimoDaArea) - Tolerancia)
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
