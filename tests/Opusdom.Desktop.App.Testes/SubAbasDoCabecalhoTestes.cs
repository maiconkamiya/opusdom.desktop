using System;
using System.Linq;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>
/// A12: a aba Cabeçalho do pedido em sub-abas (Cliente, Condições, Entrega, Transporte, Fiscal, Frete e desconto): a sub-aba padrão, a sub-aba lembrada, o
/// ponto " •" em cada sub-aba com problema e a navegação (clique no ponto pendente, atalhos dos campos de ID) que abre a aba e a sub-aba antes de focar.
/// </summary>
public sealed class SubAbasDoCabecalhoTestes
{
    private static string? NomeDoFoco(JanelaPrincipal janela) => (TopLevel.GetTopLevel(janela)!.FocusManager!.GetFocusedElement() as Control)?.Name;

    private static async Task<(JanelaPrincipal Janela, InicialViewModel Inicial, EditorDoPedidoViewModel Editor)> AbrirAsync(
        AmbienteDeApp ambiente,
        Func<Opusdom.Desktop.Core.Pedidos.PedidoLocal, Opusdom.Desktop.Core.Pedidos.PedidoLocal>? ajustar = null)
    {
        var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
        var pedido = PedidosTestes.GravarPedidoValido(ambiente, ajustar ?? (original => original with { Itens = [] }));
        var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);

        return (janela, inicial, editor);
    }

    [Fact]
    public async Task O_Cabecalho_abre_na_sub_aba_Cliente_e_as_seis_sub_abas_existem_na_ordem()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await AbrirAsync(ambiente);

            Assert.Equal(EditorDoPedidoViewModel.SubAbaCliente, editor.SubAbaSelecionada);
            var subAbas = janela.Achar<TabControl>("SubAbasDoCabecalho").Items.OfType<TabItem>().ToList();
            Assert.Equal(new[] { "Cliente", "Condições", "Entrega", "Transporte", "Fiscal", "Frete e desconto" }, subAbas.Select(aba => aba.Header?.ToString() ?? string.Empty).ToArray());
            Assert.Equal(
                new[] { "SubAbaDoCliente", "SubAbaDasCondicoes", "SubAbaDaEntrega", "SubAbaDoTransporte", "SubAbaDoFiscal", "SubAbaDoFreteEDesconto" },
                subAbas.Select(aba => aba.Name ?? string.Empty).ToArray());
            Assert.All(subAbas, aba => Assert.True(aba.IsEnabled));

            // Só os campos da sub-aba aberta estão na tela.
            Assert.True(janela.Existe<TextBox>("CampoIdDoCliente"));
            Assert.False(janela.Existe<TextBox>("CampoFrete"));

            janela.Close();
        });
    }

    [Fact]
    public async Task Trocar_de_sub_aba_pela_tela_atualiza_o_view_model_e_a_sub_aba_fica_lembrada_ao_trocar_de_aba()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await AbrirAsync(ambiente);
            var seletor = janela.Achar<TabControl>("SubAbasDoCabecalho");

            seletor.SelectedIndex = EditorDoPedidoViewModel.SubAbaFiscal;
            AuxiliarDeInterface.Assentar();
            Assert.Equal(EditorDoPedidoViewModel.SubAbaFiscal, editor.SubAbaSelecionada);
            Assert.True(janela.Existe<TextBox>("CampoNaturezaDaOperacao"));

            // Sai da aba Cabeçalho e volta na mesma edição: a sub-aba é a mesma.
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaObservacoes);
            Assert.False(janela.Existe<TextBox>("CampoNaturezaDaOperacao"));
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaCabecalho);
            Assert.Equal(EditorDoPedidoViewModel.SubAbaFiscal, editor.SubAbaSelecionada);
            Assert.True(janela.Existe<TextBox>("CampoNaturezaDaOperacao"));

            // Uma sub-aba que não existe volta à primeira.
            editor.SubAbaSelecionada = 42;
            Assert.Equal(EditorDoPedidoViewModel.SubAbaCliente, editor.SubAbaSelecionada);
            editor.SubAbaSelecionada = -1;
            Assert.Equal(EditorDoPedidoViewModel.SubAbaCliente, editor.SubAbaSelecionada);

            janela.Close();
        });
    }

    // O campo, a sub-aba esperada e o controle que recebe o foco (vazio quando o controle some ou não aceita foco nesse pedido).
    [Theory]
    [InlineData("Cabecalho.Cliente", EditorDoPedidoViewModel.SubAbaCliente, "CampoIdDoCliente")]
    [InlineData("Cabecalho.IdDoCliente", EditorDoPedidoViewModel.SubAbaCliente, "CampoIdDoCliente")]
    [InlineData("Cabecalho.Empresa", EditorDoPedidoViewModel.SubAbaCliente, "SeletorDeEmpresaDoPedido")]
    [InlineData("Cabecalho.Regiao", EditorDoPedidoViewModel.SubAbaCliente, "SeletorDeRegiaoDoPedido")]
    [InlineData("Cabecalho.TipoCobranca", EditorDoPedidoViewModel.SubAbaCondicoes, "SeletorDeTipoDoPedido")]
    [InlineData("Cabecalho.PlanoPagamento", EditorDoPedidoViewModel.SubAbaCondicoes, "SeletorDePlanoDoPedido")]
    [InlineData("Cabecalho.DataPrevista", EditorDoPedidoViewModel.SubAbaCondicoes, "")]
    [InlineData("Cabecalho.Endereco", EditorDoPedidoViewModel.SubAbaEntrega, "OpcaoRetiradaEmEmpresa")]
    [InlineData("Cabecalho.EnderecoRetirada", EditorDoPedidoViewModel.SubAbaEntrega, "")]
    [InlineData("Cabecalho.Transportadora", EditorDoPedidoViewModel.SubAbaTransporte, "BotaoEscolherTransportadora")]
    [InlineData("Cabecalho.FreteModalidade", EditorDoPedidoViewModel.SubAbaTransporte, "SeletorDeModalidadeDoFrete")]
    [InlineData("Cabecalho.IndicadorPresenca", EditorDoPedidoViewModel.SubAbaTransporte, "SeletorDePresencaDoComprador")]
    [InlineData("Cabecalho.Natureza", EditorDoPedidoViewModel.SubAbaFiscal, "CampoNaturezaDaOperacao")]
    [InlineData("Cabecalho.CpfCnpjConsumidor", EditorDoPedidoViewModel.SubAbaFiscal, "")]
    [InlineData("Cabecalho.Especie", EditorDoPedidoViewModel.SubAbaFiscal, "CampoEspecieDosVolumes")]
    [InlineData("Cabecalho.Volume", EditorDoPedidoViewModel.SubAbaFiscal, "CampoVolumeDoPedido")]
    [InlineData("Cabecalho.PesoBruto", EditorDoPedidoViewModel.SubAbaFiscal, "CampoPesoBrutoDoPedido")]
    [InlineData("Cabecalho.PesoLiquido", EditorDoPedidoViewModel.SubAbaFiscal, "CampoPesoLiquidoDoPedido")]
    [InlineData("Cabecalho.Frete", EditorDoPedidoViewModel.SubAbaFreteEDesconto, "CampoFrete")]
    [InlineData("Cabecalho.Desconto", EditorDoPedidoViewModel.SubAbaFreteEDesconto, "CampoDescontoDoPedido")]
    public async Task O_foco_de_cada_campo_do_cabecalho_abre_a_aba_e_a_sub_aba_dele(string campo, int subAbaEsperada, string controleEsperado)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await AbrirAsync(ambiente);

            // Parte de outra aba e de outra sub-aba, para provar que o foco as troca.
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaObservacoes);
            editor.SubAbaSelecionada = subAbaEsperada == EditorDoPedidoViewModel.SubAbaCliente ? EditorDoPedidoViewModel.SubAbaFreteEDesconto : EditorDoPedidoViewModel.SubAbaCliente;

            editor.IrParaProblemaCommand.Execute(new ItemDeProblema(campo, "Ponto de teste."));
            AuxiliarDeInterface.Assentar();

            Assert.Equal(EditorDoPedidoViewModel.AbaCabecalho, editor.AbaSelecionada);
            Assert.Equal(subAbaEsperada, editor.SubAbaSelecionada);
            if (controleEsperado.Length > 0)
            {
                Assert.Equal(controleEsperado, NomeDoFoco(janela));
            }

            janela.Close();
        });
    }

    [Fact]
    public async Task Observacoes_e_informacoes_complementares_abrem_a_aba_Observacoes_sem_mexer_na_sub_aba()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await AbrirAsync(ambiente);
            editor.SubAbaSelecionada = EditorDoPedidoViewModel.SubAbaTransporte;

            foreach (var (campo, controle) in new[] { ("Cabecalho.Observacao", "CampoObservacao"), ("Cabecalho.InfoAdicionais", "CampoInfoAdicionais") })
            {
                PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaCabecalho);
                editor.IrParaProblemaCommand.Execute(new ItemDeProblema(campo, "Ponto de teste."));
                AuxiliarDeInterface.Assentar();
                Assert.Equal(EditorDoPedidoViewModel.AbaObservacoes, editor.AbaSelecionada);
                Assert.Equal(controle, NomeDoFoco(janela));
                Assert.Equal(EditorDoPedidoViewModel.SubAbaTransporte, editor.SubAbaSelecionada);
            }

            janela.Close();
        });
    }

    [Fact]
    public async Task Cada_sub_aba_com_problema_ganha_o_ponto_e_as_outras_ficam_limpas()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await AbrirAsync(ambiente, original => original with { NaturezaOperacao = new string('z', 300), Frete = -1m });

            // Antes de tentar fechar o pedido nenhuma aba mostra o ponto (os problemas só aparecem no painel).
            Assert.Equal(["Cliente", "Condições", "Entrega", "Transporte", "Fiscal", "Frete e desconto"], Titulos(editor));
            Assert.Equal("Cabeçalho", editor.TituloDaAbaCabecalho);

            await editor.FecharPedidoCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Contains("Cabecalho.Natureza", editor.Problemas.Select(problema => problema.Campo));
            Assert.Contains("Cabecalho.Frete", editor.Problemas.Select(problema => problema.Campo));
            Assert.Equal(["Cliente", "Condições", "Entrega", "Transporte", "Fiscal •", "Frete e desconto •"], Titulos(editor));
            Assert.Equal("Cabeçalho •", editor.TituloDaAbaCabecalho);

            // A tela mostra os mesmos títulos nos cabeçalhos das sub-abas.
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaCabecalho);
            Assert.Equal("Fiscal •", janela.Achar<TabItem>("SubAbaDoFiscal").Header);
            Assert.Equal("Frete e desconto •", janela.Achar<TabItem>("SubAbaDoFreteEDesconto").Header);
            Assert.Equal("Cliente", janela.Achar<TabItem>("SubAbaDoCliente").Header);

            // Corrigido o campo, o ponto da sub-aba some.
            editor.FreteTexto = "0";
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal(["Cliente", "Condições", "Entrega", "Transporte", "Fiscal •", "Frete e desconto"], Titulos(editor));
            editor.NaturezaTexto = "Venda de mercadoria";
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal(["Cliente", "Condições", "Entrega", "Transporte", "Fiscal", "Frete e desconto"], Titulos(editor));
            Assert.Equal("Cabeçalho", editor.TituloDaAbaCabecalho);

            janela.Close();
        });
    }

    private static string[] Titulos(EditorDoPedidoViewModel editor) =>
        [editor.TituloDaSubAbaCliente, editor.TituloDaSubAbaCondicoes, editor.TituloDaSubAbaEntrega, editor.TituloDaSubAbaTransporte, editor.TituloDaSubAbaFiscal, editor.TituloDaSubAbaFreteEDesconto];

    [Fact]
    public async Task Clicar_no_ponto_pendente_abre_a_aba_e_a_sub_aba_e_poe_o_foco_no_campo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await AbrirAsync(ambiente, original => original with { Frete = -1m });
            await editor.FecharPedidoCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            // O fechamento já levou ao primeiro ponto; a pessoa vai para outra aba e outra sub-aba e clica no ponto do painel.
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaObservacoes);
            editor.SubAbaSelecionada = EditorDoPedidoViewModel.SubAbaEntrega;
            AuxiliarDeInterface.Assentar();

            var botao = janela.Achar<ItemsControl>("ListaDeProblemasDoPedido").GetVisualDescendants().OfType<Button>()
                .First(candidato => candidato.DataContext is ItemDeProblema { Campo: "Cabecalho.Frete" });
            botao.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AuxiliarDeInterface.Assentar();

            Assert.Equal(EditorDoPedidoViewModel.AbaCabecalho, editor.AbaSelecionada);
            Assert.Equal(EditorDoPedidoViewModel.SubAbaFreteEDesconto, editor.SubAbaSelecionada);
            Assert.Equal("CampoFrete", NomeDoFoco(janela));

            janela.Close();
        });
    }

    [Fact]
    public async Task Os_atalhos_dos_campos_de_ID_abrem_a_aba_certa_antes_de_focar()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await AbrirAsync(ambiente);

            // ID de cliente que não existe: o erro leva o foco de volta ao campo, na sub-aba Cliente.
            editor.SubAbaSelecionada = EditorDoPedidoViewModel.SubAbaFiscal;
            editor.IdDoClienteTexto = "99";
            await editor.ConfirmarClienteDoCampoCommand.ExecuteAsync(null);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal(EditorDoPedidoViewModel.AbaCabecalho, editor.AbaSelecionada);
            Assert.Equal(EditorDoPedidoViewModel.SubAbaCliente, editor.SubAbaSelecionada);
            Assert.Equal("CampoIdDoCliente", NomeDoFoco(janela));

            // ID de produto que não existe, conferido de outra aba: o erro abre a aba Itens e foca o campo do ID.
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaObservacoes);
            editor.IdDoProdutoTexto = "99";
            await editor.ConfirmarProdutoDaEntradaCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();
            Assert.Equal(EditorDoPedidoViewModel.AbaItens, editor.AbaSelecionada);
            Assert.Equal("CampoIdDoProduto", NomeDoFoco(janela));

            janela.Close();
        });
    }

    [Fact]
    public async Task Ponto_pendente_da_aba_Itens_sem_cliente_leva_ao_Cabecalho_na_sub_aba_Cliente()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            janela.Achar<Button>("BotaoNovoPedido").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();
            var editor = Assert.IsType<EditorDoPedidoViewModel>(inicial.Pedidos.Editor);
            await editor.AguardarAsync();
            Assert.False(editor.ItensHabilitada);

            editor.SubAbaSelecionada = EditorDoPedidoViewModel.SubAbaFiscal;
            editor.IrParaProblemaCommand.Execute(new ItemDeProblema("Itens", "Inclua pelo menos um item."));
            AuxiliarDeInterface.Assentar();
            Assert.Equal(EditorDoPedidoViewModel.AbaCabecalho, editor.AbaSelecionada);
            Assert.Equal(EditorDoPedidoViewModel.SubAbaCliente, editor.SubAbaSelecionada);

            janela.Close();
        });
    }
}
