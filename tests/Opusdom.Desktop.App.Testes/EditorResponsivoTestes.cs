using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>
/// A13: o editor do pedido se adapta ao tamanho da janela (e ao zoom do Windows, que só diminui a área lógica). Mede, com a Open Sans embarcada, cada aba e sub-aba
/// em sete tamanhos e cinco estados do pedido: nada passa da borda direita da área das abas, nada passa da borda de baixo fora de uma rolagem de último recurso que
/// de fato rola, em altura de 614 para cima a barra de rolagem da aba nunca aparece, e o que fica atrás da barra se alcança rolando.
/// </summary>
public sealed class EditorResponsivoTestes
{
    private const double Tolerancia = 0.75;

    /// <summary>A altura da janela a partir da qual nenhuma barra de rolagem de aba pode aparecer (1366 x 768 com o Windows em 125 %).</summary>
    private const int AlturaSemBarraDeRolagem = 614;

    /// <summary>
    /// Para o pior caso, o pedido recusado com a faixa de versão nova e a de sem conexão ao mesmo tempo (três blocos de aviso empilhados), o motivo e o preço informado
    /// ganham duas linhas na compacta (A13.1) e a barra do corpo do editor aparece abaixo de 720 de altura, em vez de cortar o texto.
    /// </summary>
    private const int AlturaSemBarraDeRolagemComTodosOsAvisos = 720;

    public enum Estado
    {
        Rascunho,
        NaFila,
        Enviado,
        Recusado,
        RecusadoComAvisos,
    }

    /// <summary>Do maior para o menor: a histerese da densidade depende do sentido, e este é o mesmo em todos os estados.</summary>
    internal static readonly (int Largura, int Altura, DensidadeDoEditor DensidadeSemAvisos)[] Tamanhos =
    [
        (1440, 900, DensidadeDoEditor.Ampla),
        (1280, 720, DensidadeDoEditor.Padrao),
        (1100, 720, DensidadeDoEditor.Padrao),
        (1093, 614, DensidadeDoEditor.Compacta),
        (1093, 535, DensidadeDoEditor.Compacta),
        (911, 512, DensidadeDoEditor.Compacta),
        (900, 680, DensidadeDoEditor.Compacta),
        (800, 480, DensidadeDoEditor.Compacta),
    ];

    internal static readonly (int Posicao, string Nome)[] SubAbas =
    [
        (EditorDoPedidoViewModel.SubAbaCliente, "Cliente"),
        (EditorDoPedidoViewModel.SubAbaCondicoes, "Condições"),
        (EditorDoPedidoViewModel.SubAbaEntrega, "Entrega"),
        (EditorDoPedidoViewModel.SubAbaTransporte, "Transporte"),
        (EditorDoPedidoViewModel.SubAbaFiscal, "Fiscal"),
        (EditorDoPedidoViewModel.SubAbaFreteEDesconto, "Frete e desconto"),
    ];

    public static TheoryData<Estado> Estados => new() { Estado.Rascunho, Estado.NaFila, Estado.Enviado, Estado.Recusado, Estado.RecusadoComAvisos };

    private static bool EhRolagemDeUltimoRecurso(ScrollViewer rolagem) => rolagem.Name?.StartsWith("RolagemDaAba", StringComparison.Ordinal) == true || rolagem.Name == "RolagemDoEditor";

    private static bool EhRolagemDeListagem(ScrollViewer rolagem) =>
        rolagem.Name is "RolagemDaTabelaDeItens" or "RolagemDosProblemasDoPedido" or "RolagemDasParcelas" or "RolagemDasLinhasDaRecusa";

    private static bool DentroDeListagemOuCaixa(Visual visual) =>
        visual.GetVisualAncestors().Any(ancestral => ancestral is TextBox || ancestral is ListBox { Name: "ListaDeProdutosDaAba" or "TabelaDeItensDoPedido" } || (ancestral is ScrollViewer rolagem && EhRolagemDeListagem(rolagem)));

    private static ScrollViewer? RolagemDeUltimoRecursoDe(Visual visual) =>
        visual.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault(EhRolagemDeUltimoRecurso);

    /// <summary>
    /// Abre o editor do estado pedido e devolve a janela, a tela inicial e o editor. <paramref name="comFaixas"/> liga a faixa de versão nova e a de "sem conexão"
    /// (o estado RecusadoComAvisos já as liga); <paramref name="ajustar"/> muda os pedidos gravados (por exemplo, o número de itens).
    /// </summary>
    internal static async Task<(JanelaPrincipal Janela, InicialViewModel Inicial, EditorDoPedidoViewModel Editor)> AbrirAsync(AmbienteDeApp ambiente, Estado estado, bool comFaixas = false, Func<PedidoLocal, PedidoLocal>? ajustar = null)
    {
        comFaixas |= estado == Estado.RecusadoComAvisos;
        if (comFaixas)
        {
            AtualizacaoTestes.Publicar(ambiente);
        }

        if (estado == Estado.Rascunho)
        {
            var (janelaDoRascunho, inicialDoRascunho) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var rascunho = PedidosTestes.GravarPedidoValido(ambiente, ajustar);
            if (comFaixas)
            {
                await LigarFaixasAsync(ambiente, janelaDoRascunho, inicialDoRascunho);
            }

            var editorDoRascunho = await PedidosTestes.AbrirEditorAsync(inicialDoRascunho, rascunho.Id);

            return (janelaDoRascunho, inicialDoRascunho, editorDoRascunho);
        }

        var (janela, inicial, cenario) = await EnvioTestes.AbrirComFilaAsync(ambiente, ajustar);
        if (comFaixas)
        {
            await LigarFaixasAsync(ambiente, janela, inicial);
        }

        var pedido = estado switch
        {
            Estado.NaFila => cenario.EmEspera,
            Estado.Enviado => cenario.Montado,
            _ => cenario.Recusado,
        };
        var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
        Assert.True(estado switch { Estado.NaFila => editor.NaFila, Estado.Enviado => editor.EstaEnviado, _ => editor.EstaRecusado }, $"o pedido do estado {estado} não abriu como esperado");

        return (janela, inicial, editor);
    }

    /// <summary>Duas faixas a mais: a de versão nova (no alto da janela) e a de "sem conexão" (no alto da tela inicial).</summary>
    private static async Task LigarFaixasAsync(AmbienteDeApp ambiente, JanelaPrincipal janela, InicialViewModel inicial)
    {
        await ambiente.Atualizacao.VerificarAsync();
        await ambiente.AguardarCiclosAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: false);
        await EnvioTestes.AssentarAsync(inicial);
        Assert.True(janela.Achar<Border>("FaixaDeAtualizacao").IsEffectivelyVisible, "a faixa de versão nova deveria estar à mostra");
        Assert.True(janela.Achar<Border>("FaixaSemConexao").IsEffectivelyVisible, "a faixa de sem conexão deveria estar à mostra");
    }

    internal static EditorDoPedidoView EditorDa(Window janela) => janela.GetVisualDescendants().OfType<EditorDoPedidoView>().Single();

    private static void Redimensionar(Window janela, int largura, int altura)
    {
        janela.Width = largura;
        janela.Height = altura;
        AuxiliarDeInterface.Assentar();
        AuxiliarDeInterface.Assentar();
    }

    /// <summary>
    /// O que está errado na aba aberta: o que passa da borda direita da área das abas, o que passa da borda de baixo sem estar numa listagem ou numa rolagem de
    /// último recurso que de fato rola, uma rolagem fora das permitidas e o que a barra de rolagem de uma aba esconde e não se alcança rolando.
    /// </summary>
    private static List<string> Problemas(Window janela, string rotulo)
    {
        var problemas = new List<string>();
        AuxiliarDeInterface.Assentar();
        AuxiliarDeInterface.Assentar();
        AuxiliarDeInterface.Assentar();
        var editor = EditorDa(janela);
        var abas = editor.Achar<TabControl>("AbasDoPedido");

        foreach (var controle in abas.GetVisualDescendants().OfType<Control>())
        {
            if (!controle.IsEffectivelyVisible || controle.Bounds.Width <= 0 || controle.Bounds.Height <= 0 || controle is ScrollViewer || DentroDeListagemOuCaixa(controle))
            {
                continue;
            }

            if (controle.TranslatePoint(new Point(controle.Bounds.Width, controle.Bounds.Height), abas) is not { } ponto)
            {
                continue;
            }

            if (ponto.X > abas.Bounds.Width + Tolerancia)
            {
                problemas.Add($"{rotulo}: {controle.GetType().Name} '{controle.Name ?? "sem nome"}' passa da borda direita ({ponto.X:0.#} de {abas.Bounds.Width:0.#}).");
            }

            // Largura fixa maior que o espaço do contêiner: no mínimo da janela o campo passaria da coluna onde mora, mesmo sem passar da borda das abas.
            if (controle.GetVisualParent() is Control { Bounds.Width: > 0 } pai && pai is not (Canvas or ScrollViewer or Viewbox) && controle.GetType().Name != "ViewboxContainer" && !controle.GetVisualAncestors().Any(ancestral => ancestral is Viewbox) && controle.Bounds.X + controle.Bounds.Width > pai.Bounds.Width + Tolerancia)
            {
                problemas.Add($"{rotulo}: {controle.GetType().Name} '{controle.Name ?? "sem nome"}' passa da largura do contêiner {pai.GetType().Name} '{pai.Name ?? "sem nome"}' ({controle.Bounds.X + controle.Bounds.Width:0.#} de {pai.Bounds.Width:0.#}).");
            }

            if (ponto.Y > abas.Bounds.Height + Tolerancia && !(RolagemDeUltimoRecursoDe(controle) is { } rolagem && rolagem.Extent.Height > rolagem.Viewport.Height + Tolerancia))
            {
                problemas.Add($"{rotulo}: {controle.GetType().Name} '{controle.Name ?? "sem nome"}' passa da borda de baixo sem rolagem que o alcance (base {ponto.Y:0.#} de {abas.Bounds.Height:0.#}).");
            }
        }

        // Nenhuma rolagem de página: só as listagens e a rolagem de último recurso de cada aba.
        foreach (var rolagem in editor.GetVisualDescendants().OfType<ScrollViewer>().Where(r => r.IsEffectivelyVisible && !DentroDeListagemOuCaixa(r)))
        {
            if (!EhRolagemDeListagem(rolagem) && !EhRolagemDeUltimoRecurso(rolagem))
            {
                problemas.Add($"{rotulo}: ScrollViewer '{rolagem.Name ?? "sem nome"}' fora das exceções.");
            }
        }

        problemas.AddRange(RolagensDeUltimoRecursoQueEscondem(editor, rotulo));

        // A13.1: só uma barra de rolagem de último recurso por vez (a do corpo do editor); a de uma aba dentro dela seria uma barra dupla.
        var barras = BarrasDeAbaQueAparecem(janela);
        if (barras.Count > 1)
        {
            problemas.Add($"{rotulo}: {barras.Count} barras de rolagem ao mesmo tempo [abas {abas.Bounds.Height:0.##}, sub {editor.Achar<TabControl>("SubAbasDoCabecalho").Bounds.Height:0.##}] ({string.Join(", ", barras.Select(barra => $"{barra.Name} extent {barra.Extent.Height:0.##} viewport {barra.Viewport.Height:0.##} larg {barra.Viewport.Width:0.##}"))}).");
        }

        return problemas;
    }

    /// <summary>Rola cada barra de último recurso até o fim: o último controle da aba tem de aparecer inteiro na área visível (nada fica inalcançável).</summary>
    private static List<string> RolagensDeUltimoRecursoQueEscondem(Visual editor, string rotulo)
    {
        var problemas = new List<string>();
        foreach (var rolagem in editor.GetVisualDescendants().OfType<ScrollViewer>().Where(r => r.IsEffectivelyVisible && EhRolagemDeUltimoRecurso(r) && r.Extent.Height > r.Viewport.Height + Tolerancia).ToList())
        {
            rolagem.Offset = new Vector(0, rolagem.Extent.Height - rolagem.Viewport.Height);
            AuxiliarDeInterface.Assentar();
            var visiveis = rolagem.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Bounds.Height > 0 && c is not ScrollViewer && !DentroDeListagemOuCaixa(c) && ReferenceEquals(RolagemDeUltimoRecursoDe(c), rolagem)).ToList();
            var maiorBase = visiveis.Select(c => c.TranslatePoint(new Point(0, c.Bounds.Height), rolagem)!.Value.Y).DefaultIfEmpty(0).Max();
            rolagem.Offset = default;
            AuxiliarDeInterface.Assentar();
            if (maiorBase > rolagem.Bounds.Height + Tolerancia)
            {
                problemas.Add($"{rotulo}: com a rolagem '{rolagem.Name}' no fim ainda há conteúdo abaixo da área visível ({maiorBase:0.#} de {rolagem.Bounds.Height:0.#}).");
            }
        }

        return problemas;
    }

    private static List<ScrollViewer> BarrasDeAbaQueAparecem(Window janela) =>
        [.. EditorDa(janela).GetVisualDescendants().OfType<ScrollViewer>().Where(r => r.IsEffectivelyVisible && EhRolagemDeUltimoRecurso(r) && r.Extent.Height > r.Viewport.Height + Tolerancia)];

    [Theory]
    [MemberData(nameof(Estados))]
    public async Task Cada_aba_e_sub_aba_cabe_em_cada_tamanho_e_so_ganha_barra_de_rolagem_abaixo_de_614_de_altura(Estado estado)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await AbrirAsync(ambiente, estado);
            var problemas = new List<string>();
            var anterior = DensidadeDoEditor.Padrao;
            var comProduto = estado == Estado.Rascunho;

            foreach (var (largura, altura, esperadaSemAvisos) in Tamanhos)
            {
                Redimensionar(janela, largura, altura);
                var cenario = $"{estado} {largura}x{altura}";
                var view = EditorDa(janela);

                // (c) a classe de densidade: a da tabela quando a tela só tem o editor; nos demais estados a da área medida (a fila e as faixas gastam altura).
                var area = view.Bounds.Size;
                var esperada = estado == Estado.Rascunho ? esperadaSemAvisos : DensidadesDoEditor.Para(area.Width, area.Height, anterior);
                anterior = view.Densidade;
                Assert.True(esperada == view.Densidade, $"{cenario}: densidade {view.Densidade}, esperava {esperada} (área {area.Width:0.#}x{area.Height:0.#}).");
                Assert.Equal(view.Densidade == DensidadeDoEditor.Compacta, view.Classes.Contains("compacta"));
                Assert.Equal(view.Densidade == DensidadeDoEditor.Ampla, view.Classes.Contains("ampla"));

                PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaCabecalho);
                foreach (var (posicao, nome) in SubAbas)
                {
                    PedidosTestes.IrParaSubAba(editor, posicao);
                    problemas.AddRange(Problemas(janela, $"{cenario} / Cabeçalho / {nome}"));
                }

                PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
                problemas.AddRange(Problemas(janela, $"{cenario} / Itens"));

                // (d) a linha de entrada e os totais ficam dentro da área das abas (à vista, ou ao alcance da rolagem do corpo do editor).
                var abas = janela.Achar<TabControl>("AbasDoPedido");
                foreach (var nome in new[] { "LinhaDeEntradaDeItem", "SubtotalDoPedido", "TotalEstimadoDoPedido" })
                {
                    var controle = janela.Achar<Control>(nome);
                    var canto = controle.TranslatePoint(new Point(controle.Bounds.Width, controle.Bounds.Height), abas)!.Value;
                    if (!controle.IsEffectivelyVisible || canto.Y > abas.Bounds.Height + Tolerancia || canto.X > abas.Bounds.Width + Tolerancia)
                    {
                        problemas.Add($"{cenario} / Itens: '{nome}' fora da área das abas (base {canto.Y:0.#} de {abas.Bounds.Height:0.#}, direita {canto.X:0.#} de {abas.Bounds.Width:0.#}).");
                    }
                }

                if (comProduto)
                {
                    PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaProduto);
                    problemas.AddRange(Problemas(janela, $"{cenario} / Produto"));
                }

                PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaObservacoes);
                problemas.AddRange(Problemas(janela, $"{cenario} / Observações"));

                // (b) com 614 de altura ou mais nenhuma barra de rolagem de aba aparece, em nenhuma aba nem sub-aba.
                if (altura >= (estado == Estado.RecusadoComAvisos ? AlturaSemBarraDeRolagemComTodosOsAvisos : AlturaSemBarraDeRolagem))
                {
                    foreach (var aba in new[] { EditorDoPedidoViewModel.AbaItens, EditorDoPedidoViewModel.AbaObservacoes }.Concat(comProduto ? [EditorDoPedidoViewModel.AbaProduto] : []))
                    {
                        PedidosTestes.IrParaAba(editor, aba);
                        problemas.AddRange(BarrasDeAbaQueAparecem(janela).Select(r => $"{cenario} / aba {aba}: a barra de '{r.Name}' apareceu (Extent {r.Extent.Height:0.#} > Viewport {r.Viewport.Height:0.#})."));
                    }

                    foreach (var (posicao, nome) in SubAbas)
                    {
                        PedidosTestes.IrParaSubAba(editor, posicao);
                        problemas.AddRange(BarrasDeAbaQueAparecem(janela).Select(r => $"{cenario} / {nome}: a barra de '{r.Name}' apareceu (Extent {r.Extent.Height:0.#} > Viewport {r.Viewport.Height:0.#})."));
                    }
                }
            }

            janela.Close();
            Assert.True(problemas.Count == 0, string.Join(Environment.NewLine, problemas));
        });
    }

    /// <summary>
    /// Pedido novo e vazio, fechado de uma vez: todo erro do Cabeçalho aparece (mensagem sob cada campo, painel de pontos pendentes). É o pior caso de altura de cada
    /// sub-aba, e o que não couber tem de estar atrás da rolagem de último recurso, com o último controle alcançável.
    /// </summary>
    [Theory]
    [InlineData(800, 480)]
    [InlineData(911, 512)]
    [InlineData(900, 680)]
    public async Task Com_todos_os_erros_a_mostra_cada_sub_aba_cabe_ou_se_alcanca_pela_rolagem_da_aba(int largura, int altura)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            janela.Achar<Button>("BotaoNovoPedido").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();
            var editor = Assert.IsType<EditorDoPedidoViewModel>(inicial.Pedidos.Editor);
            await editor.AguardarAsync();
            await editor.FecharPedidoCommand.ExecuteAsync(null);
            await editor.AguardarAsync();
            Redimensionar(janela, largura, altura);
            Assert.False(string.IsNullOrEmpty(editor.MensagemDeFechamento), "o fechamento do pedido vazio deveria mostrar os erros");

            var problemas = new List<string>();
            foreach (var (posicao, nome) in SubAbas)
            {
                PedidosTestes.IrParaSubAba(editor, posicao);
                problemas.AddRange(Problemas(janela, $"{largura}x{altura} com erros / {nome}"));
            }

            janela.Close();
            Assert.True(problemas.Count == 0, string.Join(Environment.NewLine, problemas));
        });
    }

    [Fact]
    public async Task No_minimo_de_800_por_480_a_tabela_de_itens_com_40_itens_rola_e_a_entrada_e_os_totais_continuam_a_vista()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var itens = Enumerable.Range(1, 40).Select(numero => new ItemDoPedidoLocal(1, $"Café Torrado 500 g (lote {numero.ToString(CultureInfo.InvariantCulture)})", "UN", 1m, 100m, 0m)).ToList();
            var pedido = PedidosTestes.GravarPedidoValido(ambiente, original => original with { Itens = itens });
            Redimensionar(janela, 800, 480);
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);

            var tabela = janela.Achar<ScrollViewer>("RolagemDaTabelaDeItens");
            Assert.True(tabela.Extent.Height > tabela.Viewport.Height, "a tabela de 40 itens deveria rolar");
            Assert.True(tabela.Viewport.Height >= 40, $"a tabela precisa mostrar ao menos parte de uma linha: {tabela.Viewport.Height:0.#}.");
            var problemas = Problemas(janela, "800x480 / 40 itens");
            tabela.Offset = new Vector(0, tabela.Extent.Height);
            AuxiliarDeInterface.Assentar();
            problemas.AddRange(Problemas(janela, "800x480 / 40 itens, tabela no fim"));
            janela.Close();
            Assert.True(problemas.Count == 0, string.Join(Environment.NewLine, problemas));
        });
    }

    [Fact]
    public void Os_limites_da_densidade_compacta_e_da_ampla()
    {
        Assert.Equal(DensidadeDoEditor.Compacta, DensidadesDoEditor.Para(909, 700, DensidadeDoEditor.Padrao));
        Assert.Equal(DensidadeDoEditor.Padrao, DensidadesDoEditor.Para(910, 600, DensidadeDoEditor.Padrao));
        Assert.Equal(DensidadeDoEditor.Compacta, DensidadesDoEditor.Para(1500, 514.9, DensidadeDoEditor.Padrao));
        Assert.Equal(DensidadeDoEditor.Padrao, DensidadesDoEditor.Para(1500, 515, DensidadeDoEditor.Padrao));
        Assert.Equal(DensidadeDoEditor.Padrao, DensidadesDoEditor.Para(1209, 900, DensidadeDoEditor.Padrao));
        Assert.Equal(DensidadeDoEditor.Padrao, DensidadesDoEditor.Para(1500, 674, DensidadeDoEditor.Padrao));
        Assert.Equal(DensidadeDoEditor.Ampla, DensidadesDoEditor.Para(1210, 675, DensidadeDoEditor.Padrao));

        // As áreas dos tamanhos de janela da spec (a área do editor tem 89 px a menos de largura e 126 a menos de altura).
        Assert.Equal(DensidadeDoEditor.Ampla, DensidadesDoEditor.Para(1440 - 89, 900 - 126, DensidadeDoEditor.Padrao));
        Assert.Equal(DensidadeDoEditor.Padrao, DensidadesDoEditor.Para(1280 - 89, 720 - 126, DensidadeDoEditor.Padrao));
        Assert.Equal(DensidadeDoEditor.Padrao, DensidadesDoEditor.Para(1100 - 89, 720 - 126, DensidadeDoEditor.Padrao));
        Assert.Equal(DensidadeDoEditor.Compacta, DensidadesDoEditor.Para(1093 - 89, 614 - 126, DensidadeDoEditor.Padrao));
        Assert.Equal(DensidadeDoEditor.Compacta, DensidadesDoEditor.Para(911 - 89, 512 - 126, DensidadeDoEditor.Padrao));
        Assert.Equal(DensidadeDoEditor.Compacta, DensidadesDoEditor.Para(900 - 89, 680 - 126, DensidadeDoEditor.Padrao));
        Assert.Equal(DensidadeDoEditor.Compacta, DensidadesDoEditor.Para(800 - 89, 480 - 126, DensidadeDoEditor.Padrao));
    }

    [Fact]
    public void A_histerese_de_16_px_segura_a_densidade_na_borda_nos_dois_sentidos()
    {
        // Compacta: entra abaixo de 515 e só sai a partir de 531.
        Assert.Equal(DensidadeDoEditor.Compacta, DensidadesDoEditor.Para(1000, 530, DensidadeDoEditor.Compacta));
        Assert.Equal(DensidadeDoEditor.Padrao, DensidadesDoEditor.Para(1000, 531, DensidadeDoEditor.Compacta));
        Assert.Equal(DensidadeDoEditor.Padrao, DensidadesDoEditor.Para(1000, 520, DensidadeDoEditor.Padrao));
        Assert.Equal(DensidadeDoEditor.Compacta, DensidadesDoEditor.Para(925, 700, DensidadeDoEditor.Compacta));
        Assert.Equal(DensidadeDoEditor.Padrao, DensidadesDoEditor.Para(926, 700, DensidadeDoEditor.Compacta));

        // Ampla: entra a partir de 675 x 1210 e só sai abaixo de 659 ou de 1194.
        Assert.Equal(DensidadeDoEditor.Ampla, DensidadesDoEditor.Para(1300, 660, DensidadeDoEditor.Ampla));
        Assert.Equal(DensidadeDoEditor.Padrao, DensidadesDoEditor.Para(1300, 658, DensidadeDoEditor.Ampla));
        Assert.Equal(DensidadeDoEditor.Padrao, DensidadesDoEditor.Para(1300, 660, DensidadeDoEditor.Padrao));
        Assert.Equal(DensidadeDoEditor.Ampla, DensidadesDoEditor.Para(1195, 800, DensidadeDoEditor.Ampla));
        Assert.Equal(DensidadeDoEditor.Padrao, DensidadesDoEditor.Para(1193, 800, DensidadeDoEditor.Ampla));

        // Da ampla direto para a compacta.
        Assert.Equal(DensidadeDoEditor.Compacta, DensidadesDoEditor.Para(1300, 400, DensidadeDoEditor.Ampla));
    }

    /// <summary>Redimensionar a janela atravessando os limites troca a classe sem piscar na borda e não mexe no que a pessoa digitou.</summary>
    [Fact]
    public async Task Redimensionar_a_janela_atravessando_os_limites_troca_a_classe_sem_piscar_e_sem_perder_o_texto_digitado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await AbrirAsync(ambiente, Estado.Rascunho);
            PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaFreteEDesconto);
            var frete = janela.Achar<TextBox>("CampoFrete");
            frete.Text = "12,34";
            AuxiliarDeInterface.Assentar();

            var view = EditorDa(janela);
            string Classe() => view.Densidade.ToString();

            // Descendo pela altura: a janela perde 126 px de cabeçalho e rodapé, então a área cai abaixo de 515 com a janela abaixo de 641.
            Redimensionar(janela, 1100, 700);
            Assert.Equal("Padrao", Classe());
            var trocas = new List<string> { Classe() };
            for (var altura = 700; altura >= 600; altura -= 4)
            {
                Redimensionar(janela, 1100, altura);
                if (Classe() != trocas[^1])
                {
                    trocas.Add(Classe());
                }
            }

            Assert.Equal(["Padrao", "Compacta"], trocas);
            Assert.Equal("12,34", frete.Text);
            Assert.Equal("12,34", editor.FreteTexto);
            var alturaDaTroca = view.Bounds.Height;

            // Voltando: a classe só muda 16 px depois do limite.
            for (var altura = 600; altura <= 700; altura += 2)
            {
                Redimensionar(janela, 1100, altura);
                if (Classe() != trocas[^1])
                {
                    trocas.Add(Classe());
                    Assert.True(view.Bounds.Height >= DensidadesDoEditor.AlturaDaCompacta + DensidadesDoEditor.Histerese, $"voltou para a padrão com a área em {view.Bounds.Height:0.#}.");
                }
            }

            Assert.Equal(["Padrao", "Compacta", "Padrao"], trocas);
            Assert.True(alturaDaTroca < DensidadesDoEditor.AlturaDaCompacta);

            // Oscilar de 8 px em torno do limite não faz piscar a classe.
            Redimensionar(janela, 1100, 636);
            var oscilacoes = 0;
            var antes = Classe();
            foreach (var altura in new[] { 644, 636, 644, 636, 644, 636 })
            {
                Redimensionar(janela, 1100, altura);
                oscilacoes += Classe() != antes ? 1 : 0;
                antes = Classe();
            }

            Assert.True(oscilacoes == 0, $"a classe piscou {oscilacoes} vezes na borda");

            // Pela largura e para a ampla.
            Redimensionar(janela, 1440, 900);
            Assert.Equal("Ampla", Classe());
            Assert.True(view.Classes.Contains("ampla") && !view.Classes.Contains("compacta"));
            Redimensionar(janela, 900, 900);
            Assert.Equal("Compacta", Classe());
            Assert.True(view.Classes.Contains("compacta") && !view.Classes.Contains("ampla"));
            Redimensionar(janela, 1100, 720);
            Assert.Equal("Padrao", Classe());
            Assert.True(!view.Classes.Contains("compacta") && !view.Classes.Contains("ampla"));

            Assert.Equal("12,34", janela.Achar<TextBox>("CampoFrete").Text);
            Assert.Equal("12,34", editor.FreteTexto);
            janela.Close();
        });
    }

    [Fact]
    public async Task Na_densidade_compacta_os_botoes_da_barra_ficam_so_com_o_icone_e_guardam_o_nome_para_a_dica_e_a_acessibilidade()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, _) = await AbrirAsync(ambiente, Estado.Rascunho);
            var nomes = new Dictionary<string, string>
            {
                ["BotaoVoltarParaLista"] = "Voltar para a lista de pedidos",
                ["BotaoExcluirPedido"] = "Excluir",
                ["BotaoFecharPedido"] = "Fechar pedido",
            };

            Redimensionar(janela, 1100, 720);
            foreach (var nome in nomes.Keys)
            {
                var botao = janela.Achar<Button>(nome);
                Assert.Contains(botao.GetVisualDescendants().OfType<TextBlock>(), texto => texto.Classes.Contains("texto-da-acao") && texto.IsEffectivelyVisible);
            }

            Redimensionar(janela, 800, 480);
            foreach (var (nome, rotulo) in nomes)
            {
                var botao = janela.Achar<Button>(nome);
                Assert.DoesNotContain(botao.GetVisualDescendants().OfType<TextBlock>(), texto => texto.Classes.Contains("texto-da-acao") && texto.IsEffectivelyVisible);
                Assert.Equal(rotulo, AutomationProperties.GetName(botao));
                Assert.Equal(rotulo, ToolTip.GetTip(botao));
            }

            janela.Close();
        });
    }

    [Fact]
    public async Task Na_densidade_compacta_a_linha_de_entrada_do_item_usa_duas_linhas_e_na_padrao_uma()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await AbrirAsync(ambiente, Estado.Rascunho);
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);

            double TopoDe(string nome) => janela.Achar<Control>(nome).TranslatePoint(default, janela.Achar<Border>("LinhaDeEntradaDeItem"))!.Value.Y;

            Redimensionar(janela, 1100, 720);
            Assert.Equal(TopoDe("CampoIdDoProduto"), TopoDe("CampoPrecoDaEntrada"), 1);
            Assert.Equal(TopoDe("CampoIdDoProduto"), TopoDe("CampoDescontoDaEntrada"), 1);

            Redimensionar(janela, 800, 480);
            Assert.True(TopoDe("CampoPrecoDaEntrada") > TopoDe("CampoIdDoProduto") + 20, "o valor unitário deveria estar na segunda linha");
            Assert.True(TopoDe("CampoDescontoDaEntrada") > TopoDe("CampoIdDoProduto") + 20, "o desconto deveria estar na segunda linha");
            Assert.True(TopoDe("BotaoAdicionarItem") > TopoDe("CampoIdDoProduto") + 20, "o botão Adicionar deveria estar na segunda linha");
            Assert.Equal(TopoDe("CampoIdDoProduto"), TopoDe("CampoQuantidadeDaEntrada"), 1);
            janela.Close();
        });
    }

    private static string? NomeDoFoco(Window janela) => (TopLevel.GetTopLevel(janela)!.FocusManager!.GetFocusedElement() as Control)?.Name;

    [Theory]
    [InlineData(800, 480, DensidadeDoEditor.Compacta)]
    [InlineData(1440, 900, DensidadeDoEditor.Ampla)]
    public async Task Enter_Tab_e_F2_do_ID_do_cliente_e_do_produto_seguem_funcionando_na_densidade(int largura, int altura, DensidadeDoEditor densidade)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            Redimensionar(janela, largura, altura);
            janela.Achar<Button>("BotaoNovoPedido").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();
            var editor = Assert.IsType<EditorDoPedidoViewModel>(inicial.Pedidos.Editor);
            await editor.AguardarAsync();
            editor.EmpresaSelecionada = editor.Empresas.First(opcao => opcao.Id == 1);
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaCabecalho);
            Assert.Equal(densidade, EditorDa(janela).Densidade);

            // ID do cliente: F2 abre a pesquisa com o texto; Enter confere o ID e leva o foco à empresa.
            janela.Achar<TextBox>("CampoIdDoCliente").Focus();
            janela.Achar<TextBox>("CampoIdDoCliente").Text = "padaria";
            janela.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("padaria", Assert.Single(ambiente.Dialogos.PesquisasDePessoa).Texto);
            janela.Achar<TextBox>("CampoIdDoCliente").Focus();
            janela.Achar<TextBox>("CampoIdDoCliente").Text = "1";
            janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Mercearia Boa Vista Ltda", janela.Achar<TextBlock>("NomeDoClienteDoPedido").Text);
            Assert.Equal("SeletorDeEmpresaDoPedido", NomeDoFoco(janela));

            // ID do produto: Tab confere, Enter encadeia quantidade, valor e desconto e o último lança o item.
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            janela.Achar<TextBox>("CampoIdDoProduto").Focus();
            janela.Achar<TextBox>("CampoIdDoProduto").Text = "2";
            janela.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Açúcar Cristal 1 kg · UN", editor.TextoDoProdutoDaEntrada);
            Assert.Equal("CampoQuantidadeDaEntrada", NomeDoFoco(janela));

            janela.Achar<TextBox>("CampoQuantidadeDaEntrada").Text = "4";
            janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            AuxiliarDeInterface.Assentar();
            Assert.Equal("CampoPrecoDaEntrada", NomeDoFoco(janela));
            janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            AuxiliarDeInterface.Assentar();
            Assert.Equal("CampoDescontoDaEntrada", NomeDoFoco(janela));
            janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Single(editor.Itens);
            Assert.Equal("CampoIdDoProduto", NomeDoFoco(janela));

            // F2 no ID do produto abre a pesquisa de produto.
            janela.Achar<TextBox>("CampoIdDoProduto").Focus();
            janela.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Single(ambiente.Dialogos.PesquisasDeProduto);

            // Volta ao Cabeçalho: a densidade continua a mesma e o campo do cliente segue à mostra.
            PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaCliente);
            Assert.Equal(densidade, EditorDa(janela).Densidade);
            Assert.True(janela.Achar<TextBox>("CampoIdDoCliente").IsEffectivelyVisible);

            janela.Close();
        });
    }
}
