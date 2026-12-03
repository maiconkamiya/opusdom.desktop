using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Pedidos;
using Opusdom.Desktop.Core.Testes;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>
/// A linha de entrada de item da aba Itens (A10): ID do produto, quantidade, valor unitário, desconto e "Adicionar". Os view models rodam sem tela;
/// a interface roda no Avalonia headless (Enter, Tab e F2 no ID, Enter encadeado, foco).
/// </summary>
public sealed class LinhaDeEntradaDeItemTestes
{
    /// <summary>Um pedido válido sem itens (empresa 1, região 1, cliente 1), aberto no editor.</summary>
    private static async Task<(JanelaPrincipal Janela, EditorDoPedidoViewModel Editor, List<string> Focos)> AbrirSemItensAsync(AmbienteDeApp ambiente)
    {
        var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
        var pedido = PedidosTestes.GravarPedidoValido(ambiente, rascunho => rascunho with { Itens = [] });
        var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
        var focos = new List<string>();
        editor.FocoSolicitado += focos.Add;
        PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);

        return (janela, editor, focos);
    }

    private static async Task ConfirmarAsync(EditorDoPedidoViewModel editor, string id)
    {
        editor.IdDoProdutoTexto = id;
        await editor.ConfirmarProdutoDaEntradaCommand.ExecuteAsync(null);
        await editor.AguardarAsync();
    }

    private static async Task AdicionarAsync(EditorDoPedidoViewModel editor)
    {
        await editor.AdicionarItemDaEntradaCommand.ExecuteAsync(null);
        await editor.AguardarAsync();
        AuxiliarDeInterface.Assentar();
    }

    private static string? NomeDoFoco(JanelaPrincipal janela) => (TopLevel.GetTopLevel(janela)!.FocusManager!.GetFocusedElement() as Control)?.Name;

    // ---- o ID ----

    [Fact]
    public async Task ID_de_produto_ativo_mostra_nome_e_unidade_preenche_o_preco_da_tabela_poe_quantidade_1_e_leva_o_foco_a_quantidade()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, focos) = await AbrirSemItensAsync(ambiente);

            await ConfirmarAsync(editor, "2");

            Assert.Equal("Açúcar Cristal 1 kg · UN", editor.TextoDoProdutoDaEntrada);
            Assert.True(editor.TemProdutoDaEntrada);
            Assert.Equal("7,90", editor.PrecoDaEntradaTexto);
            Assert.Equal("1", editor.QuantidadeDaEntradaTexto);
            Assert.Equal(string.Empty, editor.MensagemDaEntrada);
            Assert.Equal(EditorDoPedidoViewModel.CampoDaQuantidadeDaEntrada, focos.Last());
            Assert.Empty(editor.Itens);
            Assert.Equal("Açúcar Cristal 1 kg · UN", janela.Achar<TextBlock>("TextoDoProdutoDaEntrada").Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task ID_que_nao_existe_mostra_a_mensagem_e_nao_adiciona_nada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, focos) = await AbrirSemItensAsync(ambiente);

            await ConfirmarAsync(editor, "99");

            Assert.Equal("Produto 99 não encontrado neste computador.", editor.MensagemDaEntrada);
            Assert.Equal(string.Empty, editor.TextoDoProdutoDaEntrada);
            Assert.Equal(EditorDoPedidoViewModel.CampoDoIdDaEntrada, focos.Last());
            Assert.Empty(editor.Itens);

            // Adicionar com esse ID também não lança nada.
            await AdicionarAsync(editor);
            Assert.Equal("Produto 99 não encontrado neste computador.", editor.MensagemDaEntrada);
            Assert.Empty(editor.Itens);
            Assert.Equal("Produto 99 não encontrado neste computador.", janela.Achar<TextBlock>("MensagemDaEntradaDeItem").Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task ID_de_produto_inativo_e_tratado_como_nao_encontrado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            ambiente.Servidor.Alterar(Entidades.Produtos, 4, Cenario.Base.AddHours(2), ativo: false);
            await ambiente.Cadastros.Agendamento.SincronizarAgoraAsync();
            var pedido = PedidosTestes.GravarPedidoValido(ambiente, rascunho => rascunho with { Itens = [] });
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);

            await ConfirmarAsync(editor, "4");
            Assert.Equal("Produto 4 não encontrado neste computador.", editor.MensagemDaEntrada);
            await AdicionarAsync(editor);
            Assert.Empty(editor.Itens);

            janela.Close();
        });
    }

    [Fact]
    public async Task Texto_com_letras_abre_a_pesquisa_com_o_texto_digitado_e_o_produto_escolhido_vira_o_ID_sem_adicionar_ainda()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, focos) = await AbrirSemItensAsync(ambiente);
            ambiente.Dialogos.EscolherProdutoDigitando();

            await ConfirmarAsync(editor, "acucar");

            var pesquisa = Assert.Single(ambiente.Dialogos.PesquisasDeProduto);
            Assert.Equal("acucar", pesquisa.Texto);
            Assert.Equal("2", editor.IdDoProdutoTexto);
            Assert.Equal("Açúcar Cristal 1 kg · UN", editor.TextoDoProdutoDaEntrada);
            Assert.Equal("7,90", editor.PrecoDaEntradaTexto);
            Assert.Equal("1", editor.QuantidadeDaEntradaTexto);
            Assert.Equal(EditorDoPedidoViewModel.CampoDaQuantidadeDaEntrada, focos.Last());
            Assert.Empty(editor.Itens);

            janela.Close();
        });
    }

    [Fact]
    public async Task Texto_com_letras_nunca_e_tratado_como_id_e_pesquisa_cancelada_deixa_tudo_como_estava()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, focos) = await AbrirSemItensAsync(ambiente);

            await ConfirmarAsync(editor, "CAF-500");

            Assert.Single(ambiente.Dialogos.PesquisasDeProduto);
            Assert.Equal("CAF-500", editor.IdDoProdutoTexto);
            Assert.Equal(string.Empty, editor.TextoDoProdutoDaEntrada);
            Assert.Equal(string.Empty, editor.MensagemDaEntrada);
            Assert.Equal(EditorDoPedidoViewModel.CampoDoIdDaEntrada, focos.Last());

            // "Adicionar" com texto também só abre a pesquisa (cancelada de novo) e não lança nada.
            await AdicionarAsync(editor);
            Assert.Equal(2, ambiente.Dialogos.PesquisasDeProduto.Count);
            Assert.Empty(editor.Itens);

            janela.Close();
        });
    }

    [Fact]
    public async Task A_lupa_e_o_F2_abrem_a_pesquisa_vazia_ou_com_o_texto_ja_digitado_e_o_ID_numerico_nao_vai_para_a_busca()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, _) = await AbrirSemItensAsync(ambiente);

            await editor.PesquisarProdutoCommand.ExecuteAsync(null);
            Assert.Equal(string.Empty, ambiente.Dialogos.PesquisasDeProduto[0].Texto);
            Assert.Equal(4, ambiente.Dialogos.PesquisasDeProduto[0].Resultados.Count);

            editor.IdDoProdutoTexto = "arroz";
            await editor.PesquisarProdutoCommand.ExecuteAsync(null);
            Assert.Equal("arroz", ambiente.Dialogos.PesquisasDeProduto[1].Texto);

            editor.IdDoProdutoTexto = "3";
            await editor.PesquisarProdutoCommand.ExecuteAsync(null);
            Assert.Equal(string.Empty, ambiente.Dialogos.PesquisasDeProduto[2].Texto);

            // A lupa escolhida fecha o ciclo: o produto vira o ID.
            ambiente.Dialogos.EscolherProdutoDigitando("feijao");
            await editor.PesquisarProdutoCommand.ExecuteAsync(null);
            Assert.Equal("4", editor.IdDoProdutoTexto);
            Assert.Equal("Feijão Carioca 1 kg · UN", editor.TextoDoProdutoDaEntrada);
            Assert.Equal("9,50", editor.PrecoDaEntradaTexto);

            janela.Close();
        });
    }

    [Fact]
    public async Task Mudar_o_ID_depois_de_achar_o_produto_esquece_o_produto_e_o_preco_que_o_app_preencheu_mas_guarda_o_preco_digitado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, _) = await AbrirSemItensAsync(ambiente);

            await ConfirmarAsync(editor, "2");
            Assert.Equal("7,90", editor.PrecoDaEntradaTexto);

            editor.IdDoProdutoTexto = "3";
            Assert.Equal(string.Empty, editor.TextoDoProdutoDaEntrada);
            Assert.Equal(string.Empty, editor.PrecoDaEntradaTexto);

            await ConfirmarAsync(editor, "3");
            Assert.Equal("29,90", editor.PrecoDaEntradaTexto);
            editor.PrecoDaEntradaTexto = "30";
            editor.IdDoProdutoTexto = "2";
            Assert.Equal("30", editor.PrecoDaEntradaTexto);
            await ConfirmarAsync(editor, "2");
            Assert.Equal("30", editor.PrecoDaEntradaTexto);

            janela.Close();
        });
    }

    // ---- quantidade, valor unitário e desconto ----

    [Theory]
    [InlineData("0", "10", "", "A quantidade deve ser maior que zero.", EditorDoPedidoViewModel.CampoDaQuantidadeDaEntrada)]
    [InlineData("", "10", "", "Informe a quantidade.", EditorDoPedidoViewModel.CampoDaQuantidadeDaEntrada)]
    [InlineData("abc", "10", "", "A quantidade não é um número válido.", EditorDoPedidoViewModel.CampoDaQuantidadeDaEntrada)]
    [InlineData("1", "abc", "", "O preço não é um número válido.", EditorDoPedidoViewModel.CampoDoPrecoDaEntrada)]
    [InlineData("1", "-5", "", "O preço não pode ser negativo.", EditorDoPedidoViewModel.CampoDoPrecoDaEntrada)]
    [InlineData("1", "10", "abc", "O desconto não é um número válido.", EditorDoPedidoViewModel.CampoDoDescontoDaEntrada)]
    [InlineData("1", "10", "-1", "O desconto não pode ser negativo.", EditorDoPedidoViewModel.CampoDoDescontoDaEntrada)]
    [InlineData("2", "10", "20,01", "O desconto não pode passar do valor do item.", EditorDoPedidoViewModel.CampoDoDescontoDaEntrada)]
    public async Task Quantidade_preco_ou_desconto_invalidos_mostram_a_mensagem_do_campo_e_nao_adicionam(string quantidade, string preco, string desconto, string mensagem, string campo)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, focos) = await AbrirSemItensAsync(ambiente);
            await ConfirmarAsync(editor, "2");
            editor.QuantidadeDaEntradaTexto = quantidade;
            editor.PrecoDaEntradaTexto = preco;
            editor.DescontoDaEntradaTexto = desconto;

            await AdicionarAsync(editor);

            Assert.Empty(editor.Itens);
            Assert.Equal(mensagem, editor.MensagemDaEntrada);
            Assert.Equal(mensagem, janela.Achar<TextBlock>("MensagemDaEntradaDeItem").Text);
            Assert.Equal(campo, focos.Last());

            // O que a pessoa digitou fica na linha para ela corrigir.
            Assert.Equal("2", editor.IdDoProdutoTexto);
            Assert.Equal(quantidade, editor.QuantidadeDaEntradaTexto);
            Assert.Equal(preco, editor.PrecoDaEntradaTexto);
            Assert.Equal(desconto, editor.DescontoDaEntradaTexto);

            janela.Close();
        });
    }

    [Fact]
    public async Task Valor_unitario_e_desconto_vazios_usam_o_preco_da_tabela_e_desconto_zero()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, _) = await AbrirSemItensAsync(ambiente);
            await ConfirmarAsync(editor, "2");
            editor.QuantidadeDaEntradaTexto = "3";
            editor.PrecoDaEntradaTexto = string.Empty;
            editor.DescontoDaEntradaTexto = string.Empty;

            await AdicionarAsync(editor);

            var linha = Assert.Single(editor.Itens);
            Assert.Equal((2L, 3m, 7.9m, 0m), (linha.ProdutoId, linha.Quantidade, linha.PrecoUnitario, linha.Desconto));
            Assert.Equal(string.Empty, editor.MensagemDaEntrada);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_valor_unitario_digitado_vira_o_preco_da_linha_e_virgula_ponto_e_milhar_sao_lidos_como_na_tabela()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, _) = await AbrirSemItensAsync(ambiente);

            await PedidosTestes.AdicionarProdutoPelaEntradaAsync(editor, 2, quantidade: "1.500,5", preco: "9,25", desconto: "10");

            var linha = Assert.Single(editor.Itens);
            Assert.Equal((1500.5m, 9.25m, 10m), (linha.Quantidade, linha.PrecoUnitario, linha.Desconto));
            Assert.Equal("9,25", linha.PrecoTexto);

            janela.Close();
        });
    }

    [Fact]
    public async Task Preco_abaixo_do_minimo_segue_a_regra_da_tabela_entra_na_linha_com_o_erro_e_bloqueia_o_fechamento()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, _) = await AbrirSemItensAsync(ambiente);

            await PedidosTestes.AdicionarProdutoPelaEntradaAsync(editor, 1, preco: "79,99");

            var linha = Assert.Single(editor.Itens);
            Assert.Equal(79.99m, linha.PrecoUnitario);
            Assert.Equal("Preço abaixo do mínimo de R$ 80,00.", linha.TextoDoErro);
            Assert.True(linha.PrecoComErro);
            Assert.Equal("Item 1: Preço abaixo do mínimo de R$ 80,00.", Assert.Single(editor.Problemas).Texto);

            janela.Close();
        });
    }

    [Fact]
    public async Task Produto_sem_preco_na_regiao_deixa_o_valor_em_branco_e_so_entra_com_o_valor_digitado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, focos) = await AbrirSemItensAsync(ambiente);
            editor.RegiaoSelecionada = editor.Regioes.First(opcao => opcao.Id == 2);
            await editor.AguardarAsync();

            await ConfirmarAsync(editor, "2");
            Assert.Equal("Açúcar Cristal 1 kg · UN", editor.TextoDoProdutoDaEntrada);
            Assert.Equal(string.Empty, editor.PrecoDaEntradaTexto);

            await AdicionarAsync(editor);
            Assert.Empty(editor.Itens);
            Assert.Equal("Sem preço cadastrado para esta empresa e região.", editor.MensagemDaEntrada);
            Assert.Equal(EditorDoPedidoViewModel.CampoDoPrecoDaEntrada, focos.Last());

            editor.PrecoDaEntradaTexto = "8";
            await AdicionarAsync(editor);
            Assert.Equal(8m, Assert.Single(editor.Itens).PrecoUnitario);

            janela.Close();
        });
    }

    // ---- adicionar ----

    [Fact]
    public async Task Adicionar_lanca_o_item_limpa_a_linha_e_devolve_o_foco_ao_ID_e_produto_repetido_entra_em_outra_linha()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, focos) = await AbrirSemItensAsync(ambiente);

            await PedidosTestes.AdicionarProdutoPelaEntradaAsync(editor, 2, quantidade: "2", desconto: "1");

            var linha = Assert.Single(editor.Itens);
            Assert.Equal((2L, 2m, 7.9m, 1m), (linha.ProdutoId, linha.Quantidade, linha.PrecoUnitario, linha.Desconto));
            Assert.Equal(string.Empty, editor.IdDoProdutoTexto);
            Assert.Equal(string.Empty, editor.QuantidadeDaEntradaTexto);
            Assert.Equal(string.Empty, editor.PrecoDaEntradaTexto);
            Assert.Equal(string.Empty, editor.DescontoDaEntradaTexto);
            Assert.Equal(string.Empty, editor.TextoDoProdutoDaEntrada);
            Assert.False(editor.TemMensagemDaEntrada);
            Assert.Equal(EditorDoPedidoViewModel.CampoDoIdDaEntrada, focos.Last());
            Assert.Equal("Itens (1)", janela.Achar<TabControl>("AbasDoPedido").Items.OfType<TabItem>().ElementAt(EditorDoPedidoViewModel.AbaItens).Header?.ToString());

            // O mesmo produto de novo entra em outra linha, e a linha de entrada recomeça limpa (sem herdar o preço digitado antes).
            await PedidosTestes.AdicionarProdutoPelaEntradaAsync(editor, 2);
            Assert.Equal(2, editor.Itens.Count);
            Assert.Equal([2L, 2L], editor.Itens.Select(item => item.ProdutoId).ToArray());
            Assert.Equal(1m, editor.Itens[1].Quantidade);
            Assert.Equal(7.9m, editor.Itens[1].PrecoUnitario);

            janela.Close();
        });
    }

    [Fact]
    public async Task Adicionar_sem_ID_pede_o_ID_e_com_ID_numerico_ainda_nao_conferido_confere_e_lanca_na_mesma_acao()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, focos) = await AbrirSemItensAsync(ambiente);

            await AdicionarAsync(editor);
            Assert.Equal("Informe o ID do produto.", editor.MensagemDaEntrada);
            Assert.Equal(EditorDoPedidoViewModel.CampoDoIdDaEntrada, focos.Last());
            Assert.Empty(editor.Itens);

            editor.IdDoProdutoTexto = "3";
            await AdicionarAsync(editor);

            var linha = Assert.Single(editor.Itens);
            Assert.Equal((3L, 1m, 29.9m), (linha.ProdutoId, linha.Quantidade, linha.PrecoUnitario));
            Assert.Equal(string.Empty, editor.IdDoProdutoTexto);

            janela.Close();
        });
    }

    [Fact]
    public async Task Com_o_pedido_fechado_a_linha_de_entrada_fica_desabilitada_e_nada_entra()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, _) = await AbrirSemItensAsync(ambiente);
            Assert.True(janela.Achar<Border>("LinhaDeEntradaDeItem").IsEffectivelyEnabled);

            // Fechar exige ao menos um item.
            await PedidosTestes.AdicionarProdutoPelaEntradaAsync(editor, 1, quantidade: "2");
            await editor.FecharPedidoCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();
            Assert.False(editor.Editavel);
            Assert.False(janela.Achar<Border>("LinhaDeEntradaDeItem").IsEffectivelyEnabled);

            await ConfirmarAsync(editor, "2");
            Assert.Equal(string.Empty, editor.TextoDoProdutoDaEntrada);
            await AdicionarAsync(editor);
            Assert.Single(editor.Itens);
            await editor.PesquisarProdutoCommand.ExecuteAsync(null);
            Assert.Empty(ambiente.Dialogos.PesquisasDeProduto);

            janela.Close();
        });
    }

    // ---- teclado e foco ----

    [Fact]
    public async Task Enter_e_Tab_no_ID_conferem_o_produto_e_levam_o_foco_a_quantidade_e_Enter_encadeia_ate_lancar_o_item()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, _) = await AbrirSemItensAsync(ambiente);

            // Enter no ID.
            janela.Achar<TextBox>("CampoIdDoProduto").Focus();
            janela.Achar<TextBox>("CampoIdDoProduto").Text = "2";
            janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Açúcar Cristal 1 kg · UN", editor.TextoDoProdutoDaEntrada);
            Assert.Equal("CampoQuantidadeDaEntrada", NomeDoFoco(janela));

            // Enter na quantidade vai ao valor unitário e dele ao desconto; Enter no desconto lança o item e o foco volta ao ID.
            janela.Achar<TextBox>("CampoQuantidadeDaEntrada").Text = "4";
            janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            AuxiliarDeInterface.Assentar();
            Assert.Equal("CampoPrecoDaEntrada", NomeDoFoco(janela));
            janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            AuxiliarDeInterface.Assentar();
            Assert.Equal("CampoDescontoDaEntrada", NomeDoFoco(janela));
            janela.Achar<TextBox>("CampoDescontoDaEntrada").Text = "2";
            janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();

            var linha = Assert.Single(editor.Itens);
            Assert.Equal((2L, 4m, 7.9m, 2m), (linha.ProdutoId, linha.Quantidade, linha.PrecoUnitario, linha.Desconto));
            Assert.Equal("CampoIdDoProduto", NomeDoFoco(janela));
            Assert.Equal(string.Empty, janela.Achar<TextBox>("CampoIdDoProduto").Text);

            // Tab no ID também confere o produto.
            janela.Achar<TextBox>("CampoIdDoProduto").Text = "3";
            janela.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Arroz Agulhinha 5 kg · PC", editor.TextoDoProdutoDaEntrada);
            Assert.Equal("CampoQuantidadeDaEntrada", NomeDoFoco(janela));

            janela.Close();
        });
    }

    [Fact]
    public async Task Enter_com_texto_no_ID_e_F2_abrem_a_pesquisa_de_produto_e_o_botao_Adicionar_lanca_o_item()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, _) = await AbrirSemItensAsync(ambiente);
            ambiente.Dialogos.EscolherProdutoDigitando();

            janela.Achar<TextBox>("CampoIdDoProduto").Focus();
            janela.Achar<TextBox>("CampoIdDoProduto").Text = "arroz";
            janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("arroz", Assert.Single(ambiente.Dialogos.PesquisasDeProduto).Texto);
            Assert.Equal("3", editor.IdDoProdutoTexto);
            Assert.Equal("CampoQuantidadeDaEntrada", NomeDoFoco(janela));

            // F2 em qualquer campo da linha abre a pesquisa (aqui, de dentro da quantidade), vazia porque o ID já é número.
            janela.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal(2, ambiente.Dialogos.PesquisasDeProduto.Count);
            Assert.Equal(string.Empty, ambiente.Dialogos.PesquisasDeProduto[1].Texto);

            // A lupa faz o mesmo.
            janela.Achar<Button>("BotaoPesquisarProduto").Command!.Execute(null);
            await editor.AguardarAsync();
            Assert.Equal(3, ambiente.Dialogos.PesquisasDeProduto.Count);

            // O diálogo da lupa abriu vazio e o "usuário" escolheu a primeira linha (Açúcar, por ordem de nome): o ID passou a ser 2.
            Assert.Equal("2", editor.IdDoProdutoTexto);

            // O botão "Adicionar" lança o item.
            janela.Achar<Button>("BotaoAdicionarItem").Command!.Execute(null);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal(2L, Assert.Single(editor.Itens).ProdutoId);
            Assert.Equal("CampoIdDoProduto", NomeDoFoco(janela));

            janela.Close();
        });
    }
}
