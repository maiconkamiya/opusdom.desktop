using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>
/// A12: o editor do pedido não rola como página. As sub-abas do Cabeçalho, a aba Itens (linha de entrada e totais fixos, só a tabela rola), a aba Produto
/// e a aba Observações cabem na janela nos dois tamanhos (1100 x 720 e o mínimo, 900 x 680). Só rolam as listagens de dados e as caixas de texto.
/// </summary>
public sealed class SubAbasSemRolagemTestes
{
    private const double Tolerancia = 0.75;

    /// <summary>As listagens de dados que podem ter barra de rolagem (pelo nome do <see cref="ScrollViewer"/>), além do que mora dentro de uma caixa de texto ou da lista da aba Produto.</summary>
    private static readonly string[] RolagensPermitidas =
    [
        "RolagemDaTabelaDeItens",
        "RolagemDosProblemasDoPedido",
        "RolagemDasParcelas",
        "RolagemDasLinhasDaRecusa",
        // A13: as rolagens de último recurso de cada aba (só aparece barra se o conteúdo não couber, em janela muito pequena).
        "RolagemDaAbaCliente",
        "RolagemDaAbaCondicoes",
        "RolagemDaAbaEntrega",
        "RolagemDaAbaTransporte",
        "RolagemDaAbaFiscal",
        "RolagemDaAbaFreteEDesconto",
        "RolagemDaAbaProduto",
        "RolagemDaAbaObservacoes",
        // A13: a rolagem do corpo do editor, que só rola quando a janela é tão baixa que as abas ficariam menores que o mínimo.
        "RolagemDoEditor",
    ];

    public static TheoryData<int, int> Tamanhos => new() { { 1100, 720 }, { 900, 680 } };

    private static bool EhRolagemPermitida(ScrollViewer rolagem) =>
        (rolagem.Name is { } nome && RolagensPermitidas.Contains(nome)) || DentroDeCaixaOuListaPermitida(rolagem);

    private static bool DentroDeCaixaOuListaPermitida(Visual visual) =>
        visual.GetVisualAncestors().Any(ancestral => ancestral is TextBox || ancestral is ListBox { Name: "ListaDeProdutosDaAba" or "TabelaDeItensDoPedido" });

    /// <summary>A rolagem de último recurso não esconde nada neste teste: o que mora dentro dela continua medido contra a borda da área das abas (A13).</summary>
    private static bool EhRolagemDeUltimoRecurso(ScrollViewer rolagem) => rolagem.Name?.StartsWith("RolagemDaAba", StringComparison.Ordinal) == true || rolagem.Name == "RolagemDoEditor";

    private static bool DentroDeRolagemPermitida(Visual visual) =>
        visual.GetVisualAncestors().OfType<ScrollViewer>().Any(rolagem => EhRolagemPermitida(rolagem) && !EhRolagemDeUltimoRecurso(rolagem)) || DentroDeCaixaOuListaPermitida(visual);

    /// <summary>
    /// Mede o editor aberto e devolve o que está errado: barra de rolagem fora das listagens de dados, rolagem que estoura, e qualquer controle fora das listagens
    /// que passa da borda de baixo ou da direita da área das abas (o que ficaria cortado ou sobreposto).
    /// </summary>
    private static List<string> Estouros(Window janela, string rotulo)
    {
        var estouros = new List<string>();
        AuxiliarDeInterface.Assentar();
        var editor = janela.GetVisualDescendants().OfType<EditorDoPedidoView>().Single();

        foreach (var rolagem in editor.GetVisualDescendants().OfType<ScrollViewer>())
        {
            if (!EhRolagemPermitida(rolagem))
            {
                estouros.Add($"{rotulo}: ScrollViewer '{rolagem.Name ?? "sem nome"}' fora das exceções (Extent {rolagem.Extent.Height:0.#} x Viewport {rolagem.Viewport.Height:0.#}).");
            }
        }

        var abas = editor.GetVisualDescendants().OfType<TabControl>().First(controle => controle.Name == "AbasDoPedido");
        // Só o controle de fora de cada estouro entra na lista (os de dentro passam junto com ele).
        var passaramDaArea = new Dictionary<Control, (double Base, double Direita)>();
        foreach (var controle in abas.GetVisualDescendants().OfType<Control>())
        {
            if (!controle.IsEffectivelyVisible || controle.Bounds.Width <= 0 || controle.Bounds.Height <= 0 || DentroDeRolagemPermitida(controle))
            {
                continue;
            }

            var cantoInferior = controle.TranslatePoint(new Point(controle.Bounds.Width, controle.Bounds.Height), abas);
            if (cantoInferior is { } canto && (canto.Y > abas.Bounds.Height + Tolerancia || canto.X > abas.Bounds.Width + Tolerancia))
            {
                passaramDaArea[controle] = (canto.Y, canto.X);
            }
        }

        foreach (var (controle, canto) in passaramDaArea)
        {
            if (controle.GetVisualAncestors().OfType<Control>().Any(passaramDaArea.ContainsKey))
            {
                continue;
            }

            estouros.Add($"{rotulo}: {controle.GetType().Name} '{controle.Name ?? "sem nome"}' passa da área das abas (base {canto.Base:0.#} de {abas.Bounds.Height:0.#}, direita {canto.Direita:0.#} de {abas.Bounds.Width:0.#}).");
        }

        var baseDoEditor = editor.TranslatePoint(new Point(0, editor.Bounds.Height), janela);
        if (baseDoEditor is { } baseJanela && baseJanela.Y > janela.ClientSize.Height + Tolerancia)
        {
            estouros.Add($"{rotulo}: o editor passa da janela (base {baseJanela.Y:0.#} de {janela.ClientSize.Height:0.#}).");
        }

        return estouros;
    }

    private static PedidoLocal CriarPedido(AmbienteDeApp ambiente, Func<PedidoLocal, PedidoLocal>? ajustar = null) => PedidosTestes.GravarPedidoValido(ambiente, ajustar);

    private static List<ItemDoPedidoLocal> MuitosItens(int quantidade) =>
        [.. Enumerable.Range(1, quantidade).Select(numero => new ItemDoPedidoLocal(1, $"Café Torrado 500 g (lote {numero.ToString(CultureInfo.InvariantCulture)})", "UN", 1m, 100m, 0m))];

    private static async Task<(Window Janela, EditorDoPedidoViewModel Editor)> AbrirAsync(AmbienteDeApp ambiente, int largura, int altura, Func<PedidoLocal, PedidoLocal>? ajustar = null)
    {
        var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
        var pedido = CriarPedido(ambiente, ajustar);
        janela.Width = largura;
        janela.Height = altura;
        var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
        AuxiliarDeInterface.Assentar();

        return (janela, editor);
    }

    private static readonly (int Posicao, string Nome)[] SubAbas =
    [
        (EditorDoPedidoViewModel.SubAbaCliente, "Cliente"),
        (EditorDoPedidoViewModel.SubAbaCondicoes, "Condições"),
        (EditorDoPedidoViewModel.SubAbaEntrega, "Entrega"),
        (EditorDoPedidoViewModel.SubAbaTransporte, "Transporte"),
        (EditorDoPedidoViewModel.SubAbaFiscal, "Fiscal"),
        (EditorDoPedidoViewModel.SubAbaFreteEDesconto, "Frete e desconto"),
    ];

    private static void MedirTodasAsAbas(Window janela, EditorDoPedidoViewModel editor, string cenario, List<string> estouros, bool comProduto = true)
    {
        PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaCabecalho);
        foreach (var (posicao, nome) in SubAbas)
        {
            PedidosTestes.IrParaSubAba(editor, posicao);
            estouros.AddRange(Estouros(janela, $"{cenario} / Cabeçalho / {nome}"));
        }

        PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
        estouros.AddRange(Estouros(janela, $"{cenario} / Itens"));
        if (comProduto)
        {
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaProduto);
            estouros.AddRange(Estouros(janela, $"{cenario} / Produto"));
        }

        PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaObservacoes);
        estouros.AddRange(Estouros(janela, $"{cenario} / Observações"));
    }

    [Theory]
    [MemberData(nameof(Tamanhos))]
    public async Task Nenhuma_aba_do_pedido_rola_como_pagina_nem_estoura_com_poucos_itens(int largura, int altura)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirAsync(ambiente, largura, altura);
            var estouros = new List<string>();
            Assert.Empty(editor.Problemas);
            MedirTodasAsAbas(janela, editor, $"{largura}x{altura} sem pendência", estouros);
            janela.Close();

            Assert.True(estouros.Count == 0, string.Join(Environment.NewLine, estouros));
        });
    }

    [Theory]
    [MemberData(nameof(Tamanhos))]
    public async Task Nenhuma_aba_do_pedido_estoura_com_o_painel_de_pontos_pendentes_cheio_e_muitas_parcelas(int largura, int altura)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();

            // Vários pontos pendentes de uma vez (o painel chega ao limite de altura e rola sozinho) e um plano com parcelas.
            var (janela, editor) = await AbrirAsync(
                ambiente,
                largura,
                altura,
                original => original with
                {
                    Itens = [],
                    Observacao = new string('x', 1001),
                    InfoAdicionais = new string('y', 2001),
                    NaturezaOperacao = new string('z', 300),
                    Frete = -1m,
                });
            Assert.True(editor.Problemas.Count > 3, $"Esperava mais de 3 pontos pendentes, vieram {editor.Problemas.Count}.");

            var estouros = new List<string>();
            MedirTodasAsAbas(janela, editor, $"{largura}x{altura} com {editor.Problemas.Count} pendências", estouros);

            var painel = janela.Achar<Border>("PainelDeProblemasDoPedido");
            Assert.True(painel.IsEffectivelyVisible);
            var rolagem = janela.Achar<ScrollViewer>("RolagemDosProblemasDoPedido");
            Assert.True(rolagem.Bounds.Height <= 78 + Tolerancia, $"O painel de pontos pendentes passou do limite de altura: {rolagem.Bounds.Height}.");
            Assert.True(rolagem.Extent.Height > rolagem.Viewport.Height, "Com mais de 3 pontos a lista de pendências deveria rolar sozinha.");
            janela.Close();

            Assert.True(estouros.Count == 0, string.Join(Environment.NewLine, estouros));
        });
    }

    [Theory]
    [MemberData(nameof(Tamanhos))]
    public async Task Com_40_itens_so_a_tabela_rola_e_a_linha_de_entrada_e_os_totais_continuam_a_vista(int largura, int altura)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirAsync(ambiente, largura, altura, original => original with { Itens = MuitosItens(40) });
            Assert.Equal(40, editor.Itens.Count);
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);

            var estouros = Estouros(janela, $"{largura}x{altura} / 40 itens");
            var tabela = janela.Achar<ScrollViewer>("RolagemDaTabelaDeItens");
            Assert.True(tabela.Extent.Height > tabela.Viewport.Height, $"A tabela de 40 itens deveria rolar (Extent {tabela.Extent.Height:0.#}, Viewport {tabela.Viewport.Height:0.#}).");
            Assert.True(tabela.Viewport.Height >= 60, $"A tabela de itens precisa mostrar ao menos uma linha: {tabela.Viewport.Height:0.#}.");

            // A linha de entrada e os totais ficam dentro da janela, e a rolagem da tabela não os leva embora.
            var entrada = janela.Achar<Border>("LinhaDeEntradaDeItem");
            var totais = janela.Achar<TextBlock>("TotalEstimadoDoPedido");
            Assert.True(entrada.IsEffectivelyVisible);
            Assert.True(totais.IsEffectivelyVisible);
            var baseDaEntrada = entrada.TranslatePoint(new Point(0, entrada.Bounds.Height), janela)!.Value.Y;
            var baseDosTotais = totais.TranslatePoint(new Point(0, totais.Bounds.Height), janela)!.Value.Y;
            Assert.True(baseDaEntrada <= janela.ClientSize.Height, $"A linha de entrada passou da janela: {baseDaEntrada:0.#}.");
            Assert.True(baseDosTotais <= janela.ClientSize.Height, $"Os totais passaram da janela: {baseDosTotais:0.#}.");

            tabela.Offset = new Vector(0, tabela.Extent.Height);
            AuxiliarDeInterface.Assentar();
            var baseDosTotaisDepois = totais.TranslatePoint(new Point(0, totais.Bounds.Height), janela)!.Value.Y;
            Assert.Equal(baseDosTotais, baseDosTotaisDepois, 0.5);
            Assert.Equal(baseDaEntrada, entrada.TranslatePoint(new Point(0, entrada.Bounds.Height), janela)!.Value.Y, 0.5);
            janela.Close();

            Assert.True(estouros.Count == 0, string.Join(Environment.NewLine, estouros));
        });
    }

    [Theory]
    [MemberData(nameof(Tamanhos))]
    public async Task Pedido_enviado_recusado_e_na_fila_tem_avisos_compactos_e_as_abas_continuam_sem_estourar(int largura, int altura)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await EnvioTestes.AbrirComFilaAsync(ambiente);
            janela.Width = largura;
            janela.Height = altura;
            var estouros = new List<string>();

            var estados = new[] { (cenario.Recusado, "recusado", "PainelDoPedidoRecusado"), (cenario.Montado, "enviado", "PainelDoPedidoEnviado"), (cenario.EmEspera, "na fila", "AvisoDoPedidoFechado") };
            foreach (var (pedido, nome, painel) in estados)
            {
                var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
                AuxiliarDeInterface.Assentar();
                Assert.True(janela.Achar<Border>(painel).IsEffectivelyVisible, painel);
                MedirTodasAsAbas(janela, editor, $"{largura}x{altura} {nome}", estouros, comProduto: false);

                // O aviso não empurra as abas para fora: sobra altura de verdade para o conteúdo.
                PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaCabecalho);
                var abas = janela.Achar<TabControl>("AbasDoPedido");
                Assert.True(abas.Bounds.Height >= 150, $"{nome}: as abas ficaram com só {abas.Bounds.Height:0.#} de altura.");

                await editor.VoltarCommand.ExecuteAsync(null);
                await EnvioTestes.AssentarAsync(inicial);
            }

            janela.Close();
            Assert.True(estouros.Count == 0, string.Join(Environment.NewLine, estouros));
        });
    }

    [Fact]
    public async Task O_editor_nao_tem_ScrollViewer_de_pagina()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirAsync(ambiente, 1100, 720);
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaCabecalho);

            var editorView = janela.GetVisualDescendants().OfType<EditorDoPedidoView>().Single();
            var abas = editorView.Achar<TabControl>("AbasDoPedido");
            Assert.DoesNotContain(editorView.GetVisualDescendants().OfType<ScrollViewer>(), rolagem => !EhRolagemPermitida(rolagem));
            Assert.DoesNotContain(abas.GetVisualAncestors().TakeWhile(ancestral => ancestral != editorView), ancestral => ancestral is ScrollViewer { Name: not "RolagemDoEditor" });
            janela.Close();
        });
    }
}
