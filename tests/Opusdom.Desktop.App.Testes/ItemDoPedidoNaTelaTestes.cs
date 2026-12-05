using System;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>
/// A14.1 na tela: a tabela de itens é somente leitura (com o ID do produto) e Enter ou duplo clique na linha abrem o diálogo do item; na aba Produto o primeiro
/// resultado fica marcado, Enter ou seta para baixo na busca levam o foco à lista e Enter ou duplo clique abrem o mesmo diálogo, em modo "incluir".
/// </summary>
public sealed class ItemDoPedidoNaTelaTestes
{
    private static async Task<(JanelaPrincipal Janela, EditorDoPedidoViewModel Editor, ListBox Tabela)> AbrirItensAsync(AmbienteDeApp ambiente)
    {
        var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
        var pedido = PedidosTestes.GravarPedidoValido(
            ambiente,
            p => p with { Itens = [new ItemDoPedidoLocal(1, "Café Torrado 500 g", "UN", 2m, 100m, 0m), new ItemDoPedidoLocal(2, "Açúcar Cristal 1 kg", "UN", 1m, 7.9m, 0m)] });
        var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
        PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);

        return (janela, editor, janela.Achar<ListBox>("TabelaDeItensDoPedido"));
    }

    private static async Task<(JanelaPrincipal Janela, EditorDoPedidoViewModel Editor, ListBox Lista, TextBox Busca)> AbrirProdutoAsync(AmbienteDeApp ambiente)
    {
        var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
        var pedido = PedidosTestes.GravarPedidoValido(ambiente);
        var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
        PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaProduto);
        await editor.AguardarAsync();
        await editor.AguardarBuscaDaAbaProdutoAsync();
        AuxiliarDeInterface.Assentar();

        return (janela, editor, janela.Achar<ListBox>("ListaDeProdutosDaAba"), janela.Achar<TextBox>("CampoDeBuscaDaAbaProduto"));
    }

    private static ListBoxItem Linha(ListBox lista, int indice) =>
        (ListBoxItem)(lista.ContainerFromIndex(indice) ?? throw new InvalidOperationException($"A linha {indice} não foi desenhada."));

    private static string[] Textos(Control raiz, string nome) =>
        [.. raiz.GetVisualDescendants().OfType<TextBlock>().Where(texto => texto.Name == nome).Select(texto => texto.Text ?? string.Empty)];

    private static void DuploClique(Window janela, Control alvo)
    {
        var ponto = alvo.TranslatePoint(new Point(alvo.Bounds.Width / 2, alvo.Bounds.Height / 2), janela)!.Value;
        janela.MouseDown(ponto, MouseButton.Left);
        janela.MouseUp(ponto, MouseButton.Left);
        janela.MouseDown(ponto, MouseButton.Left);
        janela.MouseUp(ponto, MouseButton.Left);
    }

    private static void Tecla(Window janela, PhysicalKey tecla)
    {
        janela.KeyPressQwerty(tecla, RawInputModifiers.None);
        AuxiliarDeInterface.Assentar();
    }

    private static IInputElement? Focado(Window janela) => TopLevel.GetTopLevel(janela)!.FocusManager!.GetFocusedElement();

    // ---- tabela somente leitura ----

    [Fact]
    public async Task A_tabela_de_itens_mostra_o_ID_do_produto_e_nao_tem_nenhuma_caixa_de_texto()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, tabela) = await AbrirItensAsync(ambiente);

            Assert.Empty(tabela.GetVisualDescendants().OfType<TextBox>());
            Assert.Equal(["1", "2"], Textos(tabela, "TextoDoIdDoProdutoDoItem"));
            Assert.Equal(["Café Torrado 500 g", "Açúcar Cristal 1 kg"], Textos(tabela, "TextoDaDescricaoDoItem"));
            Assert.Equal(["2", "1"], Textos(tabela, "TextoDaQuantidadeDoItem"));
            Assert.Equal(["100,00", "7,90"], Textos(tabela, "TextoDoPrecoDoItem"));
            Assert.Equal(["200,00", "7,90"], Textos(tabela, "TextoDoTotalDoItem"));
            Assert.All(tabela.GetVisualDescendants().OfType<TextBlock>().Where(texto => texto.Name == "TextoDoDescontoDoItem"), texto => Assert.Equal(string.Empty, texto.Text));
            Assert.Equal(2, tabela.GetVisualDescendants().OfType<Button>().Count(botao => botao.Name == "BotaoRemoverItem" && botao.IsEffectivelyVisible));

            // O texto inteiro do nome fica na dica, para quando as reticências cortarem.
            var nome = tabela.GetVisualDescendants().OfType<TextBlock>().First(texto => texto.Name == "TextoDaDescricaoDoItem");
            Assert.Equal("Café Torrado 500 g", ToolTip.GetTip(nome));
            Assert.Equal(TextTrimming.CharacterEllipsis, nome.TextTrimming);
            Assert.Equal("1", editor.Itens[0].IdDoProdutoTexto);

            janela.Close();
        });
    }

    [Fact]
    public async Task Remover_continua_funcionando_na_tabela_somente_leitura()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, tabela) = await AbrirItensAsync(ambiente);

            tabela.GetVisualDescendants().OfType<Button>().First(botao => botao.Name == "BotaoRemoverItem").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal(2L, Assert.Single(editor.Itens).ProdutoId);
            Assert.Single(Textos(tabela, "TextoDoIdDoProdutoDoItem"));
            janela.Close();
        });
    }

    // ---- diálogo do item a partir da tabela ----

    [Fact]
    public async Task Duplo_clique_abre_o_dialogo_do_item_certo_e_Cancelar_nao_muda_nada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, tabela) = await AbrirItensAsync(ambiente);
            var totalAntes = janela.Achar<TextBlock>("TotalEstimadoDoPedido").Text;

            DuploClique(janela, Linha(tabela, 1));
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();

            var dialogo = Assert.Single(ambiente.Dialogos.DialogosDeItem);
            Assert.Equal(ModoDoDialogoDoItem.Editar, dialogo.Modo);
            Assert.Equal((2L.ToString(), "Açúcar Cristal 1 kg", "1", "7,90", "0"), (dialogo.IdTexto, dialogo.Nome, dialogo.QuantidadeTexto, dialogo.PrecoTexto, dialogo.PercentualTexto));
            Assert.Equal(("Tabela R$ 7,90", "Mínimo R$ 7,00", "R$ 7,90"), (dialogo.TabelaTexto, dialogo.MinimoTexto, dialogo.SubtotalTexto));
            Assert.Same(editor.Itens[1], tabela.SelectedItem);

            Assert.Equal(("1", "7,90"), (editor.Itens[1].QuantidadeTexto, editor.Itens[1].PrecoTexto));
            Assert.Equal(totalAntes, janela.Achar<TextBlock>("TotalEstimadoDoPedido").Text);
            Assert.Equal(2, editor.Itens.Count);

            janela.Close();
        });
    }

    [Fact]
    public async Task Confirmar_o_dialogo_atualiza_a_linha_o_total_do_pedido_e_salva()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, tabela) = await AbrirItensAsync(ambiente);
            ambiente.Dialogos.ConfirmarItem(quantidade: "3", percentual: "10", descricao: "Açúcar Cristal 1 kg (fardo)");

            DuploClique(janela, Linha(tabela, 1));
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();

            // 10% sobre a tabela de 7,90 é 7,11; três unidades dão 21,33.
            var linha = editor.Itens[1];
            Assert.Equal(("3", "7,11", "21,33", "Açúcar Cristal 1 kg (fardo)"), (linha.QuantidadeTexto, linha.PrecoTexto, linha.TotalTexto, linha.DescricaoTexto));
            var textos = tabela.GetVisualDescendants().OfType<TextBlock>().ToList();
            Assert.Equal("21,33", textos.Where(texto => texto.Name == "TextoDoTotalDoItem").Last().Text);
            Assert.Equal("Açúcar Cristal 1 kg (fardo)", textos.Where(texto => texto.Name == "TextoDaDescricaoDoItem").Last().Text);
            Assert.Equal("R$ 221,33", janela.Achar<TextBlock>("TotalEstimadoDoPedido").Text);
            Assert.Equal("Mínimo R$ 7,00", textos.Where(texto => texto.Name == "TextoDoMinimo").Last().Text);

            await editor.SalvarAgoraAsync(forcar: true);
            var gravado = ambiente.Pedidos.Repositorio.Obter(editor.Id)!.Itens[1];
            Assert.Equal((3m, 7.11m, "Açúcar Cristal 1 kg (fardo)"), (gravado.Quantidade, gravado.PrecoUnitario, gravado.DescricaoEditada));
            Assert.Equal("Açúcar Cristal 1 kg", gravado.Descricao);

            // O foco volta à linha que foi editada.
            AuxiliarDeInterface.Assentar();
            Assert.Same(linha, PedidosTestes.LinhaFocada(janela));

            janela.Close();
        });
    }

    [Fact]
    public async Task Enter_na_linha_abre_o_dialogo_as_setas_movem_a_selecao_e_o_foco_volta_a_linha_depois_de_fechar()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, tabela) = await AbrirItensAsync(ambiente);

            // Sem nada marcado, a seta leva a primeira e a segunda linhas, uma a uma.
            Assert.True(Linha(tabela, 0).Focus());
            AuxiliarDeInterface.Assentar();
            Tecla(janela, PhysicalKey.ArrowDown);
            Assert.Same(editor.Itens[1], PedidosTestes.LinhaFocada(janela));
            Assert.Same(editor.Itens[1], tabela.SelectedItem);
            Tecla(janela, PhysicalKey.ArrowUp);
            Assert.Same(editor.Itens[0], PedidosTestes.LinhaFocada(janela));

            // Enter abre o diálogo do item da linha que tem o foco.
            Tecla(janela, PhysicalKey.Enter);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            var dialogo = Assert.Single(ambiente.Dialogos.DialogosDeItem);
            Assert.Equal((ModoDoDialogoDoItem.Editar, "1", "2"), (dialogo.Modo, dialogo.IdTexto, dialogo.QuantidadeTexto));
            Assert.Same(editor.Itens[0], PedidosTestes.LinhaFocada(janela));

            janela.Close();
        });
    }

    [Fact]
    public async Task Item_com_erro_continua_abrindo_o_dialogo_e_ele_mostra_o_problema()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, tabela) = await AbrirItensAsync(ambiente);
            editor.Itens[0].PrecoTexto = "50";
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.True(editor.Itens[0].TemErro);

            DuploClique(janela, Linha(tabela, 0));
            await editor.AguardarAsync();

            var dialogo = Assert.Single(ambiente.Dialogos.DialogosDeItem);
            Assert.Equal("50", dialogo.PrecoTexto);
            Assert.False(dialogo.PodeConfirmar);
            Assert.Equal("O preço está abaixo do mínimo permitido (mínimo R$ 80,00).", dialogo.MensagemDeErro);

            janela.Close();
        });
    }

    [Fact]
    public async Task Pedido_que_nao_e_editavel_abre_o_dialogo_em_modo_ver_e_nada_muda()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, tabela) = await AbrirItensAsync(ambiente);
            await editor.FecharPedidoCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();
            Assert.False(editor.Editavel);
            ambiente.Dialogos.ConfirmarItem(quantidade: "9");

            DuploClique(janela, Linha(tabela, 0));
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();

            var dialogo = Assert.Single(ambiente.Dialogos.DialogosDeItem);
            Assert.Equal(ModoDoDialogoDoItem.Ver, dialogo.Modo);
            Assert.True(dialogo.SomenteLeitura);
            Assert.Equal("2", editor.Itens[0].QuantidadeTexto);
            Assert.Null(dialogo.Resultado);

            // Também com Enter, mesmo com o botão de remover escondido.
            Assert.True(Linha(tabela, 1).Focus());
            Tecla(janela, PhysicalKey.Enter);
            await editor.AguardarAsync();
            Assert.Equal(2, ambiente.Dialogos.DialogosDeItem.Count);
            Assert.Equal(ModoDoDialogoDoItem.Ver, ambiente.Dialogos.DialogosDeItem[1].Modo);

            janela.Close();
        });
    }

    // ---- aba Produto ----

    [Fact]
    public async Task Depois_da_busca_o_primeiro_item_fica_marcado_e_a_selecao_anterior_some()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, lista, busca) = await AbrirProdutoAsync(ambiente);

            Assert.Equal(4, editor.ProdutosDaAba.Count);
            Assert.Same(editor.ProdutosDaAba[0], editor.ProdutoDaAbaSelecionado);
            Assert.Equal(0, lista.SelectedIndex);

            // Marcar outro item e buscar de novo: o primeiro do resultado novo passa a ser o marcado.
            lista.SelectedIndex = 2;
            AuxiliarDeInterface.Assentar();
            Assert.Same(editor.ProdutosDaAba[2], editor.ProdutoDaAbaSelecionado);
            busca.Text = "a";
            await editor.AguardarBuscaDaAbaProdutoAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Same(editor.ProdutosDaAba[0], editor.ProdutoDaAbaSelecionado);
            Assert.Equal(0, lista.SelectedIndex);

            // Sem resultado, nada fica marcado.
            busca.Text = "zzzzzz";
            await editor.AguardarBuscaDaAbaProdutoAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Empty(editor.ProdutosDaAba);
            Assert.Null(editor.ProdutoDaAbaSelecionado);

            janela.Close();
        });
    }

    [Fact]
    public async Task A_busca_nao_toma_o_foco_enquanto_a_pessoa_digita_e_Enter_leva_o_foco_ao_primeiro_item()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, lista, busca) = await AbrirProdutoAsync(ambiente);

            Assert.True(busca.Focus());
            busca.Text = "café";
            await editor.AguardarBuscaDaAbaProdutoAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Same(busca, Focado(janela));
            Assert.Equal("Café Torrado 500 g", Assert.Single(editor.ProdutosDaAba).Nome);

            Tecla(janela, PhysicalKey.Enter);
            Assert.Same(Linha(lista, 0), Focado(janela));
            Assert.Empty(ambiente.Dialogos.DialogosDeItem);

            janela.Close();
        });
    }

    [Fact]
    public async Task Seta_para_baixo_na_busca_leva_o_foco_a_lista_as_setas_movem_e_a_seta_para_cima_no_primeiro_volta_a_busca()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, lista, busca) = await AbrirProdutoAsync(ambiente);

            Assert.True(busca.Focus());
            Tecla(janela, PhysicalKey.ArrowDown);
            Assert.Same(Linha(lista, 0), Focado(janela));
            Tecla(janela, PhysicalKey.ArrowDown);
            Assert.Same(Linha(lista, 1), Focado(janela));
            Assert.Same(editor.ProdutosDaAba[1], editor.ProdutoDaAbaSelecionado);
            Tecla(janela, PhysicalKey.ArrowUp);
            Assert.Same(Linha(lista, 0), Focado(janela));
            Tecla(janela, PhysicalKey.ArrowUp);
            Assert.Same(busca, Focado(janela));
            Assert.Empty(ambiente.Dialogos.DialogosDeItem);

            janela.Close();
        });
    }

    [Fact]
    public async Task Com_a_lista_vazia_Enter_na_busca_nao_faz_nada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, _, busca) = await AbrirProdutoAsync(ambiente);

            Assert.True(busca.Focus());
            busca.Text = "zzzzzz";
            await editor.AguardarBuscaDaAbaProdutoAsync();
            AuxiliarDeInterface.Assentar();
            Tecla(janela, PhysicalKey.Enter);
            Tecla(janela, PhysicalKey.ArrowDown);

            Assert.Same(busca, Focado(janela));
            Assert.Empty(ambiente.Dialogos.DialogosDeItem);

            janela.Close();
        });
    }

    [Fact]
    public async Task Enter_na_lista_abre_o_dialogo_em_modo_incluir_com_quantidade_1_e_preco_de_tabela_e_Confirmar_inclui_e_devolve_o_foco_a_busca()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, lista, busca) = await AbrirProdutoAsync(ambiente);
            ambiente.Dialogos.ConfirmarItem(quantidade: "4");
            Assert.Single(editor.Itens);

            Assert.True(busca.Focus());
            busca.Text = "café";
            await editor.AguardarBuscaDaAbaProdutoAsync();
            AuxiliarDeInterface.Assentar();
            Tecla(janela, PhysicalKey.ArrowDown);
            Tecla(janela, PhysicalKey.Enter);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();

            var dialogo = Assert.Single(ambiente.Dialogos.DialogosDeItem);
            Assert.Equal(ModoDoDialogoDoItem.Incluir, dialogo.Modo);
            Assert.Equal(editor.ProdutosDaAba[0].Id.ToString(), dialogo.IdTexto);
            Assert.Equal("100,00", dialogo.PrecoTexto);
            Assert.Equal("0", dialogo.PercentualTexto);

            // Confirmado com 4 unidades: o item entra, o aviso aparece e o foco volta à busca com o texto selecionado.
            Assert.Equal(2, editor.Itens.Count);
            Assert.Equal(("4", "100,00", "400,00"), (editor.Itens[1].QuantidadeTexto, editor.Itens[1].PrecoTexto, editor.Itens[1].TotalTexto));
            Assert.Equal("Adicionado", janela.Achar<TextBlock>("TextoDeAdicionado").Text);
            Assert.Same(busca, Focado(janela));
            Assert.Equal((0, "café".Length), (Math.Min(busca.SelectionStart, busca.SelectionEnd), Math.Max(busca.SelectionStart, busca.SelectionEnd)));
            Assert.Same(lista, janela.Achar<ListBox>("ListaDeProdutosDaAba"));

            janela.Close();
        });
    }

    [Fact]
    public async Task Duplo_clique_na_lista_abre_o_mesmo_dialogo_e_Cancelar_nao_inclui_nada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, lista, busca) = await AbrirProdutoAsync(ambiente);
            Assert.Single(editor.Itens);

            DuploClique(janela, Linha(lista, 1));
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();

            var dialogo = Assert.Single(ambiente.Dialogos.DialogosDeItem);
            Assert.Equal(ModoDoDialogoDoItem.Incluir, dialogo.Modo);
            Assert.Equal(editor.ProdutosDaAba[1].Id.ToString(), dialogo.IdTexto);
            Assert.Equal("1", dialogo.QuantidadeTexto);
            Assert.Single(editor.Itens);
            Assert.False(editor.MostrarAdicionado);
            Assert.Same(busca, Focado(janela));

            janela.Close();
        });
    }

    [Fact]
    public async Task Na_lista_da_aba_Produto_nome_e_SKU_longos_levam_o_texto_inteiro_na_dica_e_nao_encostam_na_coluna_vizinha_em_todos_os_tamanhos()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, lista, _) = await AbrirProdutoAsync(ambiente);
            const string nome = "Café Torrado e Moído Tradicional Extra Forte 500 g Embalagem a Vácuo com Válvula";
            const string sku = "CAF-TORRADO-MOIDO-EXTRA-FORTE-500G-VACUO-LOTE-2026";
            editor.ProdutosDaAba = [.. Enumerable.Range(1, 3).Select(numero => new LinhaDoProdutoDaAba(100000 + numero, $"{nome} {numero}", $"{sku}-{numero}", "UN", "1.234,50"))];
            var problemas = new System.Collections.Generic.List<string>();

            foreach (var (largura, altura, _) in EditorResponsivoTestes.Tamanhos)
            {
                janela.Width = largura;
                janela.Height = altura;
                AuxiliarDeInterface.Assentar();
                AuxiliarDeInterface.Assentar();

                foreach (var linha in lista.GetVisualDescendants().OfType<ListBoxItem>().Where(linha => linha.IsEffectivelyVisible))
                {
                    var celulas = linha.GetVisualDescendants().OfType<TextBlock>().ToList();
                    var textoDoNome = celulas.First(texto => texto.Name == "NomeDoProdutoNaLista");
                    var textoDoSku = celulas.First(texto => texto.Name == "SkuDoProdutoNaLista");
                    var unidade = celulas.First(texto => texto.Text == "UN");
                    var rotulo = $"{largura}x{altura}";
                    if (ToolTip.GetTip(textoDoNome) as string != textoDoNome.Text || ToolTip.GetTip(textoDoSku) as string != textoDoSku.Text)
                    {
                        problemas.Add($"{rotulo}: o nome ou o SKU da lista não leva o texto inteiro na dica.");
                    }

                    double Esquerda(Control controle) => controle.TranslatePoint(default, janela)!.Value.X;
                    if (Esquerda(textoDoNome) + textoDoNome.Bounds.Width + 8 > Esquerda(textoDoSku) + 0.75)
                    {
                        problemas.Add($"{rotulo}: o nome encosta na coluna do SKU.");
                    }

                    if (Esquerda(textoDoSku) + textoDoSku.Bounds.Width + 8 > Esquerda(unidade) + 0.75)
                    {
                        problemas.Add($"{rotulo}: o SKU ({Esquerda(textoDoSku) + textoDoSku.Bounds.Width:0.#}) encosta na coluna UN ({Esquerda(unidade):0.#}).");
                    }
                }
            }

            janela.Close();
            Assert.True(problemas.Count == 0, string.Join(System.Environment.NewLine, problemas.Distinct()));
        });
    }
}
