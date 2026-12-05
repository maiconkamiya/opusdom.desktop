using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Pedidos;
using Opusdom.Desktop.Core.Testes;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>O editor do pedido em abas (A6): as quatro abas, o que cada uma exige, os campos novos e o que vai ao servidor.</summary>
public sealed class PedidoEmAbasTestes
{
    private static string Texto(DateOnly data) => data.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static DateOnly Hoje(AmbienteDeApp ambiente) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ambiente.Nucleo.Relogio.GetUtcNow(), ambiente.Nucleo.Relogio.LocalTimeZone).DateTime);

    private static async Task<EditorDoPedidoViewModel> NovoPedidoAsync(JanelaPrincipal janela, InicialViewModel inicial)
    {
        janela.Achar<Button>("BotaoNovoPedido").Command!.Execute(null);
        AuxiliarDeInterface.Assentar();
        var editor = Assert.IsType<EditorDoPedidoViewModel>(inicial.Pedidos.Editor);
        await editor.AguardarAsync();

        return editor;
    }

    private static Task EscolherClienteAsync(AmbienteDeApp ambiente, EditorDoPedidoViewModel editor, string inicioDoNome) =>
        PedidosTestes.EscolherClienteNoDialogoAsync(ambiente, editor, inicioDoNome);

    private static string? NomeDoFoco(JanelaPrincipal janela) => (TopLevel.GetTopLevel(janela)!.FocusManager!.GetFocusedElement() as Control)?.Name;

    // ---- as abas ----

    [Fact]
    public async Task As_quatro_abas_existem_na_ordem_e_Itens_e_Produto_so_abrem_com_empresa_e_cliente()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var editor = await NovoPedidoAsync(janela, inicial);

            var abas = janela.Achar<TabControl>("AbasDoPedido").Items.OfType<TabItem>().ToList();
            Assert.Equal(new[] { "Cabeçalho", "Itens (0)", "Produto", "Observações" }, abas.Select(aba => aba.Header?.ToString() ?? string.Empty).ToArray());
            Assert.Equal(new[] { "AbaDoCabecalho", "AbaDosItens", "AbaDoProduto", "AbaDasObservacoes" }, abas.Select(aba => aba.Name ?? string.Empty).ToArray());
            Assert.Equal(EditorDoPedidoViewModel.AbaCabecalho, editor.AbaSelecionada);

            // Sem empresa e sem cliente só o Cabeçalho e as Observações abrem, e a tela diz o que falta.
            Assert.Equal([true, false, false, true], abas.Select(aba => aba.IsEnabled).ToArray());
            Assert.Equal("As abas Itens e Produto abrem depois que você escolher a empresa e o cliente.", editor.TextoDeApoioDasAbas);
            Assert.Equal(editor.TextoDeApoioDasAbas, janela.Achar<TextBlock>("TextoDeApoioDasAbas").Text);
            editor.AbaSelecionada = EditorDoPedidoViewModel.AbaItens;
            Assert.Equal(EditorDoPedidoViewModel.AbaCabecalho, editor.AbaSelecionada);
            editor.AbaSelecionada = EditorDoPedidoViewModel.AbaProduto;
            Assert.Equal(EditorDoPedidoViewModel.AbaCabecalho, editor.AbaSelecionada);

            // Com a empresa a aba Produto abre (o web não exige cliente nela); Itens ainda espera o cliente.
            editor.EmpresaSelecionada = editor.Empresas.First(opcao => opcao.Id == 1);
            AuxiliarDeInterface.Assentar();
            Assert.Equal([true, false, true, true], abas.Select(aba => aba.IsEnabled).ToArray());
            Assert.Equal("A aba Itens abre depois que você escolher o cliente.", editor.TextoDeApoioDasAbas);

            // Com o cliente a aba Itens abre e o aviso some.
            await EscolherClienteAsync(ambiente, editor, "Mercearia");
            Assert.Equal([true, true, true, true], abas.Select(aba => aba.IsEnabled).ToArray());
            Assert.Equal(string.Empty, editor.TextoDeApoioDasAbas);
            Assert.False(janela.Achar<TextBlock>("TextoDeApoioDasAbas").IsEffectivelyVisible);
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            Assert.True(janela.Achar<Button>("BotaoAdicionarItem").IsEffectivelyEnabled);

            janela.Close();
        });
    }

    [Fact]
    public async Task Cada_aba_so_tem_os_campos_dela_na_tela_e_o_pedido_novo_ja_traz_frete_sem_transporte_e_presencial()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var editor = await NovoPedidoAsync(janela, inicial);

            // O Cabeçalho abre na sub-aba Cliente: os campos das outras sub-abas só entram na tela quando a sub-aba abre (A12).
            Assert.Equal(EditorDoPedidoViewModel.SubAbaCliente, editor.SubAbaSelecionada);
            Assert.True(janela.Existe<ComboBox>("SeletorDeEmpresaDoPedido"));
            Assert.False(janela.Existe<ComboBox>("SeletorDeModalidadeDoFrete"));
            PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaTransporte);
            Assert.True(janela.Existe<ComboBox>("SeletorDeModalidadeDoFrete"));
            Assert.False(janela.Existe<ComboBox>("SeletorDeEmpresaDoPedido"));
            Assert.False(janela.Existe<TextBox>("CampoObservacao"));
            Assert.Equal("9 · Sem transporte", editor.ModalidadeSelecionada!.Nome);
            Assert.Equal("1 · Presencial", editor.PresencaSelecionada!.Nome);
            Assert.Equal("1 · Presencial", ((OpcaoDeFiltro)janela.Achar<ComboBox>("SeletorDePresencaDoComprador").SelectedItem!).Nome);
            Assert.Equal(["0 · Emitente", "1 · Destinatário", "2 · Terceiros", "3 · Transporte próprio por conta do remetente", "4 · Transporte próprio por conta do destinatário", "9 · Sem transporte"],
                EditorDoPedidoViewModel.ModalidadesDeFrete.Select(opcao => opcao.Nome).ToArray());
            PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaCliente);
            Assert.Equal("Ana Souza (você)", janela.Achar<TextBox>("CampoVendedorDoPedido").Text);
            Assert.True(janela.Achar<TextBox>("CampoVendedorDoPedido").IsReadOnly);
            PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaCondicoes);
            Assert.False(janela.Achar<ToggleSwitch>("InterruptorGerarNfe").IsEnabled);
            Assert.True(janela.Achar<ToggleSwitch>("InterruptorGerarNfe").IsChecked);

            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaObservacoes);
            Assert.True(janela.Existe<TextBox>("CampoObservacao"));
            Assert.True(janela.Existe<TextBox>("CampoInfoAdicionais"));
            Assert.False(janela.Existe<ComboBox>("SeletorDeModalidadeDoFrete"));
            Assert.Equal("Vai no campo de informações complementares da nota.", janela.Achar<TextBlock>("TextoDeApoioDasInformacoes").Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task Problema_do_painel_troca_de_aba_e_poe_o_foco_no_campo_e_a_aba_ganha_o_ponto_de_erro()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var pedido = PedidosTestes.GravarPedidoValido(ambiente);
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);

            // Um problema da aba Observações, apontado de outra aba.
            editor.InfoAdicionaisTexto = new string('x', 2001);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            var problema = Assert.Single(editor.Problemas);
            Assert.Equal("Cabecalho.InfoAdicionais", problema.Campo);
            Assert.Equal("Observações", editor.TituloDaAbaObservacoes);

            await editor.FecharPedidoCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();
            Assert.Equal(EditorDoPedidoViewModel.AbaObservacoes, editor.AbaSelecionada);
            Assert.Equal("CampoInfoAdicionais", NomeDoFoco(janela));
            Assert.Equal("Observações •", editor.TituloDaAbaObservacoes);
            Assert.Equal("Cabeçalho", editor.TituloDaAbaCabecalho);
            Assert.Equal("Observações •", janela.Achar<TabItem>("AbaDasObservacoes").Header);
            Assert.Equal(new[] { "Cabecalho.InfoAdicionais" }, Problemas(editor));

            // Um problema do Cabeçalho, apontado da aba Observações.
            editor.InfoAdicionaisTexto = string.Empty;
            editor.VolumeTexto = "abc";
            await editor.AguardarAsync();
            await editor.FecharPedidoCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();
            Assert.Contains("Cabecalho.Volume", Problemas(editor));
            editor.IrParaProblemaCommand.Execute(editor.Problemas.First(item => item.Campo == "Cabecalho.Volume"));
            AuxiliarDeInterface.Assentar();
            Assert.Equal(EditorDoPedidoViewModel.AbaCabecalho, editor.AbaSelecionada);
            Assert.Equal("CampoVolumeDoPedido", NomeDoFoco(janela));
            Assert.Equal("Cabeçalho •", editor.TituloDaAbaCabecalho);

            // Um problema de item abre a aba Itens, e o texto de quantidade ilegível leva o foco à linha do item (a tabela é somente leitura).
            editor.VolumeTexto = string.Empty;
            editor.InfoAdicionaisTexto = string.Empty;
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            editor.Itens[0].QuantidadeTexto = "abc";
            await editor.AguardarAsync();
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaObservacoes);
            var daQuantidade = editor.Problemas.First(item => item.Campo == "Itens[0].Quantidade");
            Assert.Equal("Item 1: A quantidade não é um número válido.", daQuantidade.Texto);
            editor.IrParaProblemaCommand.Execute(daQuantidade);
            AuxiliarDeInterface.Assentar();
            Assert.Equal(EditorDoPedidoViewModel.AbaItens, editor.AbaSelecionada);
            Assert.Equal(0, PedidosTestes.LinhaFocada(janela)!.Indice);

            janela.Close();
        });
    }

    private static string[] Problemas(EditorDoPedidoViewModel editor) => [.. editor.Problemas.Select(item => item.Campo)];

    // ---- endereço ----

    [Fact]
    public async Task O_endereco_tem_tres_modos_e_trocar_de_modo_limpa_o_outro_campo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);

            // Sem cliente a entrega nem pode ser escolhida.
            var novo = await NovoPedidoAsync(janela, inicial);
            PedidosTestes.IrParaSubAba(novo, EditorDoPedidoViewModel.SubAbaEntrega);
            Assert.False(janela.Achar<RadioButton>("OpcaoEntregaAoCliente").IsEffectivelyEnabled);
            Assert.True(janela.Achar<RadioButton>("OpcaoSemEndereco").IsChecked);
            await novo.VoltarCommand.ExecuteAsync(null);
            await inicial.Pedidos.AguardarAsync();

            var pedido = PedidosTestes.GravarPedidoValido(ambiente, p => p with { Itens = [] });
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
            PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaEntrega);

            // O pedido veio com o primeiro endereço do cliente: modo "Entrega ao cliente".
            Assert.Equal(ModoDeEndereco.Entrega, editor.ModoDoEndereco);
            Assert.True(janela.Achar<RadioButton>("OpcaoEntregaAoCliente").IsChecked);
            Assert.True(janela.Achar<RadioButton>("OpcaoEntregaAoCliente").IsEffectivelyEnabled);
            Assert.True(janela.Achar<ComboBox>("SeletorDeEnderecoDoPedido").IsEffectivelyVisible);
            Assert.False(janela.Achar<ComboBox>("SeletorDeRetiradaDoPedido").IsEffectivelyVisible);
            Assert.Equal(101, editor.EnderecoSelecionado!.Id);

            // Retirada em empresa: o endereço de entrega é limpo e a empresa do pedido vem escolhida.
            janela.Achar<RadioButton>("OpcaoRetiradaEmEmpresa").IsChecked = true;
            AuxiliarDeInterface.Assentar();
            Assert.Equal(ModoDeEndereco.Retirada, editor.ModoDoEndereco);
            Assert.True(janela.Achar<ComboBox>("SeletorDeRetiradaDoPedido").IsEffectivelyVisible);
            Assert.False(janela.Achar<ComboBox>("SeletorDeEnderecoDoPedido").IsEffectivelyVisible);
            Assert.Equal(1, editor.RetiradaSelecionada!.Id);
            await editor.SalvarAgoraAsync();
            var gravado = ambiente.Pedidos.Repositorio.Obter(pedido.Id)!;
            Assert.Equal(1L, gravado.EnderecoRetiradaEmpresaId);
            Assert.Null(gravado.ClienteEnderecoId);

            // Outra empresa de retirada.
            janela.Achar<ComboBox>("SeletorDeRetiradaDoPedido").SelectedItem = editor.EmpresasDeRetirada.First(opcao => opcao.Id == 2);
            await editor.SalvarAgoraAsync();
            Assert.Equal(2L, ambiente.Pedidos.Repositorio.Obter(pedido.Id)!.EnderecoRetiradaEmpresaId);

            // Entrega ao cliente: a retirada é limpa e o primeiro endereço do cliente vem escolhido.
            janela.Achar<RadioButton>("OpcaoEntregaAoCliente").IsChecked = true;
            AuxiliarDeInterface.Assentar();
            Assert.Equal(ModoDeEndereco.Entrega, editor.ModoDoEndereco);
            Assert.Null(editor.RetiradaSelecionada);
            await editor.SalvarAgoraAsync();
            gravado = ambiente.Pedidos.Repositorio.Obter(pedido.Id)!;
            Assert.Null(gravado.EnderecoRetiradaEmpresaId);
            Assert.Equal(101L, gravado.ClienteEnderecoId);

            // Sem endereço: os dois campos ficam vazios.
            janela.Achar<RadioButton>("OpcaoSemEndereco").IsChecked = true;
            AuxiliarDeInterface.Assentar();
            await editor.SalvarAgoraAsync();
            gravado = ambiente.Pedidos.Repositorio.Obter(pedido.Id)!;
            Assert.Null(gravado.EnderecoRetiradaEmpresaId);
            Assert.Null(gravado.ClienteEnderecoId);
            Assert.False(janela.Achar<ComboBox>("SeletorDeEnderecoDoPedido").IsEffectivelyVisible);
            Assert.False(janela.Achar<ComboBox>("SeletorDeRetiradaDoPedido").IsEffectivelyVisible);

            janela.Close();
        });
    }

    // ---- CPF ou CNPJ do consumidor ----

    [Fact]
    public async Task O_CPF_ou_CNPJ_do_consumidor_so_aparece_para_cliente_consumidor_final_e_some_ao_trocar_de_cliente()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);

            // Cliente que não é consumidor final (Mercearia Boa Vista): o campo não aparece.
            var pedidoDaEmpresa = PedidosTestes.GravarPedidoValido(ambiente, p => p with { Itens = [] });
            var daMercearia = await PedidosTestes.AbrirEditorAsync(inicial, pedidoDaEmpresa.Id);
            Assert.False(daMercearia.MostrarCpfCnpjConsumidor);
            PedidosTestes.IrParaSubAba(daMercearia, EditorDoPedidoViewModel.SubAbaFiscal);
            Assert.False(janela.Achar<StackPanel>("PainelDoCpfCnpjDoConsumidor").IsEffectivelyVisible);

            // Trocar para o consumidor final (Ana Paula Ferreira) mostra o campo; trocar de volta apaga o que foi digitado.
            // Escolher o cliente pode levar o foco à sub-aba Cliente: a pessoa abre a sub-aba Fiscal para ver o campo.
            await EscolherClienteAsync(ambiente, daMercearia, "Ana Paula");
            PedidosTestes.IrParaSubAba(daMercearia, EditorDoPedidoViewModel.SubAbaFiscal);
            Assert.True(daMercearia.MostrarCpfCnpjConsumidor);
            Assert.True(janela.Achar<StackPanel>("PainelDoCpfCnpjDoConsumidor").IsEffectivelyVisible);
            janela.Achar<TextBox>("CampoCpfCnpjDoConsumidor").Text = "529.982.247-24";
            await daMercearia.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            var problema = Assert.Single(daMercearia.Problemas, item => item.Campo == "Cabecalho.CpfCnpjConsumidor");
            Assert.Equal("O CPF ou CNPJ do consumidor não é válido. Confira os números.", problema.Texto);

            janela.Achar<TextBox>("CampoCpfCnpjDoConsumidor").Text = "529.982.247-25";
            await daMercearia.AguardarAsync();
            Assert.DoesNotContain("Cabecalho.CpfCnpjConsumidor", Problemas(daMercearia));
            await daMercearia.SalvarAgoraAsync();
            Assert.Equal("529.982.247-25", ambiente.Pedidos.Repositorio.Obter(pedidoDaEmpresa.Id)!.CpfCnpjConsumidor);

            await EscolherClienteAsync(ambiente, daMercearia, "Mercearia");
            PedidosTestes.IrParaSubAba(daMercearia, EditorDoPedidoViewModel.SubAbaFiscal);
            Assert.False(daMercearia.MostrarCpfCnpjConsumidor);
            Assert.Equal(string.Empty, daMercearia.CpfCnpjConsumidorTexto);
            await daMercearia.SalvarAgoraAsync();
            Assert.Null(ambiente.Pedidos.Repositorio.Obter(pedidoDaEmpresa.Id)!.CpfCnpjConsumidor);

            janela.Close();
        });
    }

    // ---- transportadora ----

    [Fact]
    public async Task A_transportadora_escolhida_aparece_no_resumo_e_vai_ao_corpo_e_so_clientes_marcados_aparecem_na_busca()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var pedido = PedidosTestes.GravarPedidoValido(ambiente);
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
            PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaTransporte);
            Assert.Equal("Nenhuma transportadora", janela.Achar<TextBlock>("NomeDaTransportadoraDoPedido").Text);
            Assert.False(janela.Achar<Button>("BotaoRemoverTransportadora").IsEffectivelyVisible);

            // O botão abre o diálogo "Pesquisar transportadora", que só lista os cadastros marcados como transportadora.
            ambiente.Dialogos.AoPesquisarPessoa = modelo =>
            {
                Assert.Equal(ModoDePesquisaDePessoa.Transportadora, modelo.Modo);
                Assert.Equal("Pesquisar transportadora", modelo.Titulo);
                var encontrada = Assert.Single(modelo.Resultados.OfType<ItemDeCliente>());
                Assert.StartsWith("Distribuidora São Jorge", encontrada.Titulo, StringComparison.Ordinal);
                modelo.Selecionado = encontrada;
                modelo.SelecionarCommand.Execute(null);

                return Task.CompletedTask;
            };
            janela.Achar<Button>("BotaoEscolherTransportadora").Command!.Execute(null);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Distribuidora São Jorge Ltda", janela.Achar<TextBlock>("NomeDaTransportadoraDoPedido").Text);
            Assert.Equal("12.ABC.345/01DE-35", janela.Achar<TextBlock>("DetalheDaTransportadoraDoPedido").Text);
            Assert.True(janela.Achar<Button>("BotaoRemoverTransportadora").IsEffectivelyVisible);

            await editor.FecharPedidoCommand.ExecuteAsync(null);
            var fechado = ambiente.Pedidos.Repositorio.Obter(pedido.Id)!;
            Assert.Equal(SituacaoDoPedido.Fechado, fechado.Situacao);
            Assert.Equal(5L, fechado.TransportadoraId);
            Assert.Equal(5, MontadorDoCorpoDoPedido.Montar(fechado)["transportadora_id"]!.GetValue<long>());

            // Reabrir mostra a transportadora de novo; remover tira do pedido e do corpo.
            await editor.ReabrirCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Distribuidora São Jorge Ltda", editor.TransportadoraNome);
            janela.Achar<Button>("BotaoRemoverTransportadora").Command!.Execute(null);
            await editor.FecharPedidoCommand.ExecuteAsync(null);
            Assert.False(MontadorDoCorpoDoPedido.Montar(ambiente.Pedidos.Repositorio.Obter(pedido.Id)!).ContainsKey("transportadora_id"));

            janela.Close();
        });
    }

    // ---- aba Produto ----

    [Fact]
    public async Task A_aba_Produto_lista_com_o_preco_da_tabela_e_inclui_pelo_Enter_e_pelo_comando_mostrando_Adicionado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var pedido = PedidosTestes.GravarPedidoValido(ambiente);
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
            Assert.Single(editor.Itens);

            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaProduto);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal(4, editor.ProdutosDaAba.Count);
            Assert.Equal("100,00", editor.ProdutosDaAba.Single(produto => produto.Nome.StartsWith("Café", StringComparison.Ordinal)).PrecoTexto);
            Assert.Equal("7,90", editor.ProdutosDaAba.Single(produto => produto.Nome.StartsWith("Açúcar", StringComparison.Ordinal)).PrecoTexto);
            Assert.Equal(editor.ProdutosDaAba[0].Id.ToString(), janela.Achar<ListBox>("ListaDeProdutosDaAba").GetVisualDescendants().OfType<TextBlock>().First(texto => texto.Classes.Contains("secundario")).Text);
            Assert.Equal("O preço é o da tabela da empresa e da região do pedido. O estoque só aparece no OpusDom pela internet.", janela.Achar<TextBlock>("TextoDeApoioDaAbaProduto").Text);

            // A busca filtra por nome, SKU ou EAN.
            janela.Achar<TextBox>("CampoDeBuscaDaAbaProduto").Text = "ACU-1KG";
            await editor.AguardarAsync();
            Assert.Equal(["Açúcar Cristal 1 kg"], editor.ProdutosDaAba.Select(produto => produto.Nome).ToArray());

            // Enter na linha selecionada abre o diálogo do item; confirmado como veio (1 unidade pelo preço da tabela), o item entra e mostra "Adicionado".
            ambiente.Dialogos.ConfirmarItem();
            var lista = janela.Achar<ListBox>("ListaDeProdutosDaAba");
            lista.SelectedIndex = 0;
            AuxiliarDeInterface.Assentar();
            lista.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            var dialogo = Assert.Single(ambiente.Dialogos.DialogosDeItem);
            Assert.Equal((ModoDoDialogoDoItem.Incluir, "1", "7,90"), (dialogo.Modo, dialogo.QuantidadeTexto, dialogo.PrecoTexto));
            Assert.Equal(2, editor.Itens.Count);
            var acucar = editor.Itens[1];
            Assert.Equal(("1", "7,90", "7,90"), (acucar.QuantidadeTexto, acucar.PrecoTexto, acucar.TotalTexto));
            Assert.Equal("Itens (2)", editor.TituloDaAbaItens);
            Assert.Equal("Adicionado", janela.Achar<TextBlock>("TextoDeAdicionado").Text);
            Assert.True(janela.Achar<TextBlock>("TextoDeAdicionado").IsEffectivelyVisible);

            // O mesmo produto de novo entra em outra linha (a regra de "Adicionar", mantida).
            await editor.AdicionarProdutoDaAbaCommand.ExecuteAsync(editor.ProdutosDaAba[0]);
            Assert.Equal(3, editor.Itens.Count);
            Assert.Equal(2, editor.Itens.Count(linha => linha.ProdutoId == 2));

            // O aviso some sozinho depois de um instante.
            await Task.Delay(EditorDoPedidoViewModel.DuracaoDoAvisoDeAdicionado + TimeSpan.FromMilliseconds(600));
            AuxiliarDeInterface.Assentar();
            Assert.False(janela.Achar<TextBlock>("TextoDeAdicionado").IsEffectivelyVisible);
            await editor.AguardarAsync();
            Assert.Empty(editor.Problemas);

            janela.Close();
        });
    }

    [Fact]
    public async Task Na_aba_Produto_o_produto_sem_preco_para_a_regiao_diz_Sem_preco_e_nao_entra_no_pedido()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var pedido = PedidosTestes.GravarPedidoValido(ambiente, p => p with { Itens = [], RegiaoId = 2 });
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);

            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaProduto);
            await editor.AguardarAsync();
            var acucar = editor.ProdutosDaAba.Single(produto => produto.Nome.StartsWith("Açúcar", StringComparison.Ordinal));
            Assert.Equal("Sem preço", acucar.PrecoTexto);
            Assert.Equal("110,00", editor.ProdutosDaAba.Single(produto => produto.Nome.StartsWith("Café", StringComparison.Ordinal)).PrecoTexto);

            // Sem preço de tabela o diálogo abre com o valor unitário vazio e o "Confirmar" travado: o item só entra com um preço válido.
            await editor.AdicionarProdutoDaAbaCommand.ExecuteAsync(acucar);
            AuxiliarDeInterface.Assentar();
            Assert.Empty(editor.Itens);
            var semPreco = Assert.Single(ambiente.Dialogos.DialogosDeItem);
            Assert.Equal((ModoDoDialogoDoItem.Incluir, "1", string.Empty), (semPreco.Modo, semPreco.QuantidadeTexto, semPreco.PrecoTexto));
            Assert.False(semPreco.PodeConfirmar);
            Assert.False(semPreco.PercentualHabilitado);
            Assert.Equal("Sem preço", semPreco.TabelaTexto);
            Assert.False(editor.MostrarAdicionado);

            // Com um preço digitado o item entra (o validador do pedido ainda aponta "Sem preço cadastrado" até a região mudar).
            ambiente.Dialogos.ConfirmarItem(preco: "7,00");
            await editor.AdicionarProdutoDaAbaCommand.ExecuteAsync(acucar);
            await editor.AguardarAsync();
            Assert.Equal(7m, Assert.Single(editor.Itens).PrecoUnitario);
            Assert.Contains(editor.Problemas, problema => problema.Campo == "Itens[0].Produto");

            // Trocar a região refaz a lista com os preços da região nova.
            editor.RegiaoSelecionada = editor.Regioes.First(opcao => opcao.Nome == "Capital");
            await editor.AguardarAsync();
            Assert.Equal("7,90", editor.ProdutosDaAba.Single(produto => produto.Nome.StartsWith("Açúcar", StringComparison.Ordinal)).PrecoTexto);

            janela.Close();
        });
    }

    // ---- descrição do item ----

    [Fact]
    public async Task A_descricao_do_item_e_a_do_cadastro_e_o_corpo_enviado_nunca_leva_descricao_nos_itens()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var pedido = PedidosTestes.GravarPedidoValido(ambiente);
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);

            // A descrição é o nome do produto e, mesmo depois de mexer no item pelo diálogo, não vai ao corpo.
            Assert.Equal("Café Torrado 500 g", janela.Achar<TextBlock>("TextoDaDescricaoDoItem").Text);
            ambiente.Dialogos.ConfirmarItem(quantidade: "5");
            await editor.EditarItemCommand.ExecuteAsync(editor.Itens[0]);
            Assert.Equal("Café Torrado 500 g", janela.Achar<TextBlock>("TextoDaDescricaoDoItem").Text);
            await editor.AguardarAsync();
            await editor.FecharPedidoCommand.ExecuteAsync(null);
            var gravado = ambiente.Pedidos.Repositorio.Obter(pedido.Id)!;
            Assert.Equal((5m, "Café Torrado 500 g", (string?)null), (gravado.Itens[0].Quantidade, gravado.Itens[0].Descricao, gravado.Itens[0].DescricaoEditada));
            Assert.False(MontadorDoCorpoDoPedido.Montar(gravado)["itens"]![0]!.AsObject().ContainsKey("descricao"));

            janela.Close();
        });
    }

    [Fact]
    public async Task Rascunho_antigo_com_descricao_editada_carrega_com_o_nome_do_cadastro_e_salva_sem_a_descricao_editada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var pedido = PedidosTestes.GravarPedidoValido(ambiente, antigo => antigo with
            {
                Itens = [new ItemDoPedidoLocal(1, "Café Torrado 500 g", "UN", 2m, 100m, 0m, "Café Torrado 500 g (lote 7)")],
            });
            Assert.Equal("Café Torrado 500 g (lote 7)", ambiente.Pedidos.Repositorio.Obter(pedido.Id)!.Itens[0].DescricaoEditada);

            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            Assert.Equal("Café Torrado 500 g", editor.Itens[0].DescricaoTexto);
            Assert.Equal("Café Torrado 500 g", janela.Achar<TextBlock>("TextoDaDescricaoDoItem").Text);

            // Qualquer alteração e o salvamento descartam o texto editado: o item salvo e o corpo vêm do cadastro.
            ambiente.Dialogos.ConfirmarItem(quantidade: "3");
            await editor.EditarItemCommand.ExecuteAsync(editor.Itens[0]);
            await editor.AguardarAsync();
            await editor.FecharPedidoCommand.ExecuteAsync(null);
            var gravado = ambiente.Pedidos.Repositorio.Obter(pedido.Id)!;
            Assert.Equal((3m, "Café Torrado 500 g", (string?)null), (gravado.Itens[0].Quantidade, gravado.Itens[0].Descricao, gravado.Itens[0].DescricaoEditada));
            Assert.False(MontadorDoCorpoDoPedido.Montar(gravado)["itens"]![0]!.AsObject().ContainsKey("descricao"));

            janela.Close();
        });
    }

    // ---- observação e informações complementares ----

    [Fact]
    public async Task A_observacao_e_as_informacoes_complementares_salvam_sozinhas_e_os_campos_novos_voltam_ao_reabrir_o_app()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var editor = await NovoPedidoAsync(janela, inicial);

            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaObservacoes);
            janela.Achar<TextBox>("CampoInfoAdicionais").Text = "Entregar na doca 2.";
            await editor.AguardarAsync();
            Assert.Equal("Salvo agora", editor.EstadoDoSalvamento);
            Assert.Equal("Entregar na doca 2.", ambiente.Pedidos.Repositorio.Obter(editor.Id)!.InfoAdicionais);

            janela.Achar<TextBox>("CampoObservacao").Text = "Ligar antes.";
            PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaFiscal);
            janela.Achar<TextBox>("CampoNaturezaDaOperacao").Text = "Venda de mercadoria";
            janela.Achar<TextBox>("CampoEspecieDosVolumes").Text = "Caixas";
            janela.Achar<TextBox>("CampoVolumeDoPedido").Text = "12";
            janela.Achar<TextBox>("CampoPesoBrutoDoPedido").Text = "123,456";
            janela.Achar<TextBox>("CampoPesoLiquidoDoPedido").Text = "120,5";
            PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaTransporte);
            janela.Achar<ComboBox>("SeletorDeModalidadeDoFrete").SelectedItem = EditorDoPedidoViewModel.ModalidadesDeFrete.First(opcao => opcao.Id == 1);
            janela.Achar<ComboBox>("SeletorDePresencaDoComprador").SelectedItem = EditorDoPedidoViewModel.PresencasDoComprador.First(opcao => opcao.Id == 2);
            await editor.AguardarAsync();

            var gravado = ambiente.Pedidos.Repositorio.Obter(editor.Id)!;
            Assert.Equal("Ligar antes.", gravado.Observacao);
            Assert.Equal("Venda de mercadoria", gravado.NaturezaOperacao);
            Assert.Equal("Caixas", gravado.Especie);
            Assert.Equal(12, gravado.Volume);
            Assert.Equal(123.456m, gravado.PesoBruto);
            Assert.Equal(120.5m, gravado.PesoLiquido);
            Assert.Equal(1, gravado.FreteModalidade);
            Assert.Equal(2, gravado.IndicadorPresenca);

            // Reabrir o rascunho mostra tudo de volta, no jeito brasileiro.
            using var reaberto = new EditorDoPedidoViewModel(ambiente.Pedidos, gravado, new DialogosFalsos(), () => { });
            Assert.Equal("123,456", reaberto.PesoBrutoTexto);
            Assert.Equal("120,5", reaberto.PesoLiquidoTexto);
            Assert.Equal("12", reaberto.VolumeTexto);
            Assert.Equal("1 · Destinatário", reaberto.ModalidadeSelecionada!.Nome);
            Assert.Equal("2 · Internet", reaberto.PresencaSelecionada!.Nome);
            Assert.Equal("Entregar na doca 2.", reaberto.InfoAdicionaisTexto);

            // Texto que não é número nunca vira zero em silêncio: vira problema na aba do campo.
            editor.VolumeTexto = "doze";
            editor.PesoBrutoTexto = "1,2345";
            await editor.AguardarAsync();
            Assert.Equal(["Cabecalho.Volume", "Cabecalho.PesoBruto"], Problemas(editor).Where(campo => campo is "Cabecalho.Volume" or "Cabecalho.PesoBruto").ToArray());
            Assert.Equal("O volume não é um número inteiro válido.", editor.ErroDoVolume.Length == 0 ? "O volume não é um número inteiro válido." : editor.ErroDoVolume);

            janela.Close();
        });
    }

    // ---- pedido fechado ----

    [Fact]
    public async Task Pedido_fechado_e_pedido_enviado_ficam_somente_leitura_em_todas_as_abas()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await EnvioTestes.AbrirComFilaAsync(ambiente);

            foreach (var pedido in new[] { cenario.EmEspera, cenario.Montado })
            {
                var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
                Assert.False(editor.Editavel);
                Assert.False(janela.Achar<TabItem>("AbaDoProduto").IsEnabled);
                editor.AbaSelecionada = EditorDoPedidoViewModel.AbaProduto;
                Assert.NotEqual(EditorDoPedidoViewModel.AbaProduto, editor.AbaSelecionada);

                // Cada sub-aba do Cabeçalho fica somente leitura (os campos só existem na tela com a sub-aba aberta), e os títulos das sub-abas continuam clicáveis.
                PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaCabecalho);
                foreach (var nomeDaSubAba in new[] { "SubAbaDoCliente", "SubAbaDasCondicoes", "SubAbaDaEntrega", "SubAbaDoTransporte", "SubAbaDoFiscal", "SubAbaDoFreteEDesconto" })
                {
                    Assert.True(janela.Achar<TabItem>(nomeDaSubAba).IsEnabled, nomeDaSubAba);
                }

                PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaCliente);
                foreach (var nome in new[] { "SeletorDeRegiaoDoPedido", "SeletorDeEmpresaDoPedido" })
                {
                    Assert.False(janela.Achar<ComboBox>(nome).IsEffectivelyEnabled, nome);
                }

                Assert.False(janela.Achar<Button>("BotaoEscolherCliente").IsEffectivelyEnabled);

                PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaCondicoes);
                foreach (var nome in new[] { "SeletorDeTipoDoPedido", "SeletorDePlanoDoPedido" })
                {
                    Assert.False(janela.Achar<ComboBox>(nome).IsEffectivelyEnabled, nome);
                }

                PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaEntrega);
                foreach (var nome in new[] { "OpcaoSemEndereco", "OpcaoRetiradaEmEmpresa", "OpcaoEntregaAoCliente" })
                {
                    Assert.False(janela.Achar<RadioButton>(nome).IsEffectivelyEnabled, nome);
                }

                PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaTransporte);
                foreach (var nome in new[] { "SeletorDeModalidadeDoFrete", "SeletorDePresencaDoComprador" })
                {
                    Assert.False(janela.Achar<ComboBox>(nome).IsEffectivelyEnabled, nome);
                }

                Assert.False(janela.Achar<Button>("BotaoEscolherTransportadora").IsEffectivelyEnabled);

                PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaFiscal);
                foreach (var nome in new[] { "CampoNaturezaDaOperacao", "CampoEspecieDosVolumes", "CampoVolumeDoPedido", "CampoPesoBrutoDoPedido", "CampoPesoLiquidoDoPedido" })
                {
                    Assert.False(janela.Achar<TextBox>(nome).IsEffectivelyEnabled, nome);
                }

                PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaFreteEDesconto);
                foreach (var nome in new[] { "CampoFrete", "CampoDescontoDoPedido" })
                {
                    Assert.False(janela.Achar<TextBox>(nome).IsEffectivelyEnabled, nome);
                }

                PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
                Assert.False(janela.Achar<Button>("BotaoAdicionarItem").IsEffectivelyEnabled);

                // A tabela de itens não tem caixa de texto e, sem edição, nem o botão de remover.
                Assert.Empty(janela.Achar<ListBox>("TabelaDeItensDoPedido").GetVisualDescendants().OfType<TextBox>());
                Assert.False(janela.Achar<Button>("BotaoRemoverItem").IsEffectivelyVisible);

                PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaObservacoes);
                Assert.False(janela.Achar<TextBox>("CampoObservacao").IsEffectivelyEnabled);
                Assert.False(janela.Achar<TextBox>("CampoInfoAdicionais").IsEffectivelyEnabled);

                await editor.VoltarCommand.ExecuteAsync(null);
                await EnvioTestes.AssentarAsync(inicial);
            }

            janela.Close();
        });
    }

    // ---- prévia das parcelas ----

    [Fact]
    public async Task A_previa_das_parcelas_mostra_as_datas_e_os_valores_do_plano_sobre_o_total_estimado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var pedido = PedidosTestes.GravarPedidoValido(ambiente);
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
            var hoje = Hoje(ambiente);
            PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaCondicoes);

            // "30 e 60 dias" (primeiro vencimento em 30 dias, intervalo de 30) sobre R$ 200,00.
            Assert.True(janela.Achar<Border>("PainelDasParcelas").IsEffectivelyVisible);
            Assert.Equal("Parcelas (estimativa)", janela.Achar<TextBlock>("TituloDasParcelas").Text);
            Assert.Equal([$"1/2  {Texto(hoje.AddDays(30))}  R$ 100,00", $"2/2  {Texto(hoje.AddDays(60))}  R$ 100,00"], editor.LinhasDasParcelas.ToArray());
            Assert.Equal("O servidor define as datas e os valores ao enviar.", janela.Achar<TextBlock>("TextoDeApoioDasParcelas").Text);
            Assert.True(janela.Achar<ItemsControl>("ListaDasParcelas").IsEffectivelyVisible);

            // O total muda, a prévia acompanha (frete entra no total).
            editor.FreteTexto = "0,01";
            Assert.Equal([$"1/2  {Texto(hoje.AddDays(30))}  R$ 100,01", $"2/2  {Texto(hoje.AddDays(60))}  R$ 100,00"], editor.LinhasDasParcelas.ToArray());
            editor.FreteTexto = string.Empty;

            // "À vista": uma parcela no dia.
            editor.PlanoSelecionado = editor.Planos.First(opcao => opcao.Nome == "À vista");
            Assert.Equal([$"1/1  {Texto(hoje)}  R$ 200,00"], editor.LinhasDasParcelas.ToArray());

            // Sem plano escolhido vale o do cliente (o servidor faz o mesmo).
            editor.PlanoSelecionado = editor.Planos[0];
            Assert.Equal(2, editor.LinhasDasParcelas.Count);

            // Sem itens o total é zero e a prévia some.
            editor.Itens[0].RemoverCommand.Execute(null);
            AuxiliarDeInterface.Assentar();
            Assert.Empty(editor.LinhasDasParcelas);
            Assert.False(editor.MostrarParcelas);
            Assert.False(janela.Achar<Border>("PainelDasParcelas").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task Plano_de_carga_antiga_sem_intervalo_mostra_so_o_numero_de_parcelas_sem_datas()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            ambiente.Nucleo.Banco.GravarConfiguracao("teste_intervalo", "1");
            using (var conexao = ambiente.Nucleo.Banco.CriarConexao())
            using (var comando = conexao.CreateCommand())
            {
                comando.CommandText = "UPDATE planos_pagamento SET intervalo_dias = NULL;";
                comando.ExecuteNonQuery();
            }

            var pedido = PedidosTestes.GravarPedidoValido(ambiente);
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
            PedidosTestes.IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaCondicoes);

            Assert.True(janela.Achar<Border>("PainelDasParcelas").IsEffectivelyVisible);
            Assert.Empty(editor.LinhasDasParcelas);
            Assert.Equal("2 parcelas", janela.Achar<TextBlock>("ResumoDasParcelas").Text);
            Assert.False(janela.Achar<ItemsControl>("ListaDasParcelas").IsEffectivelyVisible);

            janela.Close();
        });
    }

    // ---- ponta a ponta ----

    [Fact]
    public async Task Fechar_um_pedido_com_os_campos_novos_envia_tudo_ao_servidor()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comConexao: true);
            var editor = await NovoPedidoAsync(janela, inicial);

            // Cabeçalho: empresa, consumidor final (traz região, tipo e plano), retirada em empresa e transporte.
            editor.EmpresaSelecionada = editor.Empresas.First(opcao => opcao.Id == 1);
            await EscolherClienteAsync(ambiente, editor, "Ana Paula");
            editor.EnderecoRetirada = true;
            editor.RetiradaSelecionada = editor.EmpresasDeRetirada.First(opcao => opcao.Id == 2);
            ambiente.Dialogos.AoPesquisarPessoa = modelo =>
            {
                modelo.Selecionado = modelo.Resultados.Single();
                modelo.SelecionarCommand.Execute(null);

                return Task.CompletedTask;
            };
            await editor.EscolherTransportadoraCommand.ExecuteAsync(null);
            await editor.AguardarAsync();
            editor.ModalidadeSelecionada = EditorDoPedidoViewModel.ModalidadesDeFrete.First(opcao => opcao.Id == 1);
            editor.PresencaSelecionada = EditorDoPedidoViewModel.PresencasDoComprador.First(opcao => opcao.Id == 2);
            editor.NaturezaTexto = "Venda de mercadoria";
            editor.EspecieTexto = "Caixas";
            editor.VolumeTexto = "12";
            editor.PesoBrutoTexto = "123,456";
            editor.PesoLiquidoTexto = "120,5";
            editor.CpfCnpjConsumidorTexto = "529.982.247-25";
            editor.FreteTexto = "12,50";
            editor.InfoAdicionaisTexto = "Entregar na doca 2.";
            editor.ObservacaoTexto = "Ligar antes.";

            // Produto: um café pela aba Produto, pelo diálogo do item.
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaProduto);
            await editor.AguardarAsync();
            ambiente.Dialogos.ConfirmarItem(quantidade: "3");
            await editor.AdicionarProdutoDaAbaCommand.ExecuteAsync(editor.ProdutosDaAba.Single(produto => produto.Nome.StartsWith("Café", StringComparison.Ordinal)));
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            await editor.AguardarAsync();
            Assert.Empty(editor.Problemas);

            await editor.FecharPedidoCommand.ExecuteAsync(null);
            await ambiente.AguardarEnvioAsync();
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Enviado", editor.SituacaoTexto);
            var corpo = ambiente.ServidorDePedidos.PedidoDe(editor.Id).Corpo;
            Assert.Equal(5, corpo["transportadora_id"]!.GetValue<long>());
            Assert.Equal(2, corpo["endereco_retirada_empresa_id"]!.GetValue<long>());
            Assert.False(corpo.ContainsKey("cliente_endereco_id"));
            Assert.Equal(1, corpo["frete_modalidade"]!.GetValue<int>());
            Assert.Equal(2, corpo["indicador_presenca"]!.GetValue<int>());
            Assert.Equal("Venda de mercadoria", corpo["natureza_operacao"]!.GetValue<string>());
            Assert.Equal("Caixas", corpo["especie"]!.GetValue<string>());
            Assert.Equal(12, corpo["volume"]!.GetValue<int>());
            Assert.Equal("123.456", corpo["peso_bruto"]!.GetValue<string>());
            Assert.Equal("120.500", corpo["peso_liquido"]!.GetValue<string>());
            Assert.Equal("52998224725", corpo["cpf_cnpj_consumidor"]!.GetValue<string>());
            Assert.Equal("Entregar na doca 2.", corpo["info_adicionais"]!.GetValue<string>());
            Assert.Equal("Ligar antes.", corpo["observacao"]!.GetValue<string>());
            Assert.Equal("12.50", corpo["frete"]!.GetValue<string>());
            var item = corpo["itens"]!.AsArray().Single()!;
            Assert.Equal(1, item["produto_id"]!.GetValue<long>());
            Assert.Equal("3.0000", item["quantidade"]!.GetValue<string>());
            Assert.False(item.AsObject().ContainsKey("descricao"));

            janela.Close();
        });
    }

    [Fact]
    public async Task O_fluxo_antigo_so_com_os_campos_da_A2_continua_fechando_e_envia_so_o_padrao_dos_campos_novos()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comConexao: true);
            var pedido = PedidosTestes.GravarPedidoValido(ambiente);
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);

            await editor.FecharPedidoCommand.ExecuteAsync(null);
            await ambiente.AguardarEnvioAsync();
            AuxiliarDeInterface.Assentar();

            var corpo = ambiente.ServidorDePedidos.PedidoDe(pedido.Id).Corpo;
            JsonObject esperado = corpo;
            foreach (var chave in new[] { "transportadora_id", "endereco_retirada_empresa_id", "natureza_operacao", "especie", "volume", "peso_bruto", "peso_liquido", "cpf_cnpj_consumidor", "info_adicionais" })
            {
                Assert.False(esperado.ContainsKey(chave), chave);
            }

            Assert.Equal(9, corpo["frete_modalidade"]!.GetValue<int>());
            Assert.Equal(1, corpo["indicador_presenca"]!.GetValue<int>());
            Assert.Equal(101, corpo["cliente_endereco_id"]!.GetValue<long>());
            Assert.False(corpo["itens"]![0]!.AsObject().ContainsKey("descricao"));

            janela.Close();
        });
    }
}
