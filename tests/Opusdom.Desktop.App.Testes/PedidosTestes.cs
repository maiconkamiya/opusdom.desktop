using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Pedidos;
using Opusdom.Desktop.Core.Testes;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>A seção Pedidos (lista e editor) com os cadastros do cenário padrão baixados e a interface headless.</summary>
public sealed class PedidosTestes
{
    /// <summary>
    /// Abre a janela com os cadastros baixados e a seção Pedidos à mostra (é a seção inicial). Por padrão o monitor fica sem conexão: um pedido fechado
    /// espera na fila em vez de seguir sozinho para o servidor falso, e os testes da edição ficam determinísticos. Os testes do envio passam
    /// <paramref name="comConexao"/>.
    /// </summary>
    internal static async Task<(JanelaPrincipal Janela, InicialViewModel Inicial)> AbrirEmPedidosAsync(AmbienteDeApp ambiente, bool comConexao = false, bool comPermissaoDeClientes = false)
    {
        var (janela, inicial) = await CadastrosTestes.AbrirComDadosAsync(ambiente, comPermissaoDeClientes);

        // Nenhum ciclo em segundo plano pode terminar depois de a conexão ser "derrubada" aqui e a religar.
        await ambiente.AguardarCicloAsync();
        await ambiente.AguardarEnvioAsync();
        if (!comConexao)
        {
            ambiente.Monitor.RegistrarResultado(alcancou: false);
        }

        inicial.IrParaPedidos();
        await inicial.Pedidos.AguardarAsync();
        AuxiliarDeInterface.Assentar();

        return (janela, inicial);
    }

    /// <summary>Um rascunho que passa em todas as regras (cliente 1, empresa 1, região 1, Boleto, "30 e 60 dias", dois cafés a 100), já gravado.</summary>
    internal static PedidoLocal GravarPedidoValido(AmbienteDeApp ambiente, Func<PedidoLocal, PedidoLocal>? ajustar = null)
    {
        var repositorio = ambiente.Pedidos.Repositorio;
        var pedido = repositorio.Criar() with
        {
            EmpresaId = 1,
            ClienteId = 1,
            RegiaoId = 1,
            TipoCobrancaId = 2,
            PlanoPagamentoId = 2,
            ClienteEnderecoId = 101,
            Itens = [new ItemDoPedidoLocal(1, "Café Torrado 500 g", "UN", 2m, 100m, 0m)],
        };

        return repositorio.Salvar(ajustar is null ? pedido : ajustar(pedido));
    }

    /// <summary>Escolhe o cliente pelo diálogo "Pesquisar cliente" como a pessoa faria: abre pelo botão do editor, marca o cadastro cujo nome começa com o texto e seleciona.</summary>
    internal static async Task EscolherClienteNoDialogoAsync(AmbienteDeApp ambiente, EditorDoPedidoViewModel editor, string inicioDoNome)
    {
        ambiente.Dialogos.AoPesquisarPessoa = modelo =>
        {
            modelo.Selecionado = modelo.Resultados.OfType<ItemDeCliente>().First(item => item.Titulo.StartsWith(inicioDoNome, StringComparison.Ordinal));
            modelo.SelecionarCommand.Execute(null);

            return Task.CompletedTask;
        };
        await editor.EscolherClienteCommand.ExecuteAsync(null);
        await editor.AguardarAsync();
        AuxiliarDeInterface.Assentar();
    }

    /// <summary>Lança um item pela linha de entrada da aba Itens: ID, Enter no ID, quantidade, valor unitário e desconto (os que vierem nulos ficam como o app preencheu) e "Adicionar".</summary>
    internal static async Task AdicionarProdutoPelaEntradaAsync(EditorDoPedidoViewModel editor, long produtoId, string? quantidade = null, string? preco = null, string? desconto = null)
    {
        editor.IdDoProdutoTexto = produtoId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await editor.ConfirmarProdutoDaEntradaCommand.ExecuteAsync(null);
        if (quantidade is not null)
        {
            editor.QuantidadeDaEntradaTexto = quantidade;
        }

        if (preco is not null)
        {
            editor.PrecoDaEntradaTexto = preco;
        }

        if (desconto is not null)
        {
            editor.DescontoDaEntradaTexto = desconto;
        }

        await editor.AdicionarItemDaEntradaCommand.ExecuteAsync(null);
        await editor.AguardarAsync();
        AuxiliarDeInterface.Assentar();
    }

    /// <summary>A linha da tabela de itens que tem o foco do teclado (a linha é o item da lista), ou <c>null</c> se o foco está em outro lugar.</summary>
    internal static LinhaDoItemViewModel? LinhaFocada(JanelaPrincipal janela) =>
        (TopLevel.GetTopLevel(janela)!.FocusManager!.GetFocusedElement() as ListBoxItem)?.DataContext as LinhaDoItemViewModel;

    /// <summary>Abre uma aba do editor (só a aba aberta tem os campos na árvore visual) e espera a tela assentar.</summary>
    internal static void IrParaAba(EditorDoPedidoViewModel editor, int aba)
    {
        editor.AbaSelecionada = aba;
        AuxiliarDeInterface.Assentar();
        Assert.Equal(aba, editor.AbaSelecionada);
    }

    /// <summary>Abre a aba Cabeçalho e uma das sub-abas dela (só a sub-aba aberta tem os campos na árvore visual) e espera a tela assentar.</summary>
    internal static void IrParaSubAba(EditorDoPedidoViewModel editor, int subAba)
    {
        IrParaAba(editor, EditorDoPedidoViewModel.AbaCabecalho);
        editor.SubAbaSelecionada = subAba;
        AuxiliarDeInterface.Assentar();
        Assert.Equal(subAba, editor.SubAbaSelecionada);
    }

    /// <summary>Abre o editor de um pedido gravado e espera a primeira conferência.</summary>
    internal static async Task<EditorDoPedidoViewModel> AbrirEditorAsync(InicialViewModel inicial, Guid id)
    {
        await inicial.Pedidos.AbrirPedidoAsync(id);
        var editor = inicial.Pedidos.Editor ?? throw new InvalidOperationException("O editor não abriu.");
        await editor.AguardarAsync();
        AuxiliarDeInterface.Assentar();

        return editor;
    }

    [Fact]
    public async Task Sem_pedidos_a_lista_mostra_o_estado_vazio_e_o_botao_novo_pedido_esta_habilitado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);

            Assert.True(inicial.NaSecaoPedidos);
            Assert.True(janela.Achar<TextBlock>("TextoDeNenhumPedido").IsEffectivelyVisible);
            Assert.Equal("Nenhum pedido ainda. Clique em Novo pedido para começar.", janela.Achar<TextBlock>("TextoDeNenhumPedido").Text);
            Assert.Equal("0 pedidos", janela.Achar<TextBlock>("TextoDoTotalDePedidos").Text);
            Assert.True(janela.Achar<Button>("BotaoNovoPedido").IsEffectivelyEnabled);
            Assert.False(janela.Achar<TextBlock>("AvisoDePedidosSemCadastros").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sem_cadastros_baixados_o_botao_novo_pedido_fica_desabilitado_e_a_tela_explica()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Nucleo.ConfigurarLoginNormal();
            await ambiente.Nucleo.EntrarComoAnaAsync();
            ambiente.Nucleo.Manipulador.SemRede = true;
            var janela = ambiente.Abrir();
            await janela.ViewModelDaJanela.IniciarAsync();
            await ambiente.AguardarCicloAsync();
            AuxiliarDeInterface.Assentar();

            Assert.Equal(EstadoDeConexao.SemConexao, ambiente.Monitor.Estado);
            Assert.False(janela.Achar<Button>("BotaoNovoPedido").IsEffectivelyEnabled);
            Assert.True(janela.Achar<TextBlock>("AvisoDePedidosSemCadastros").IsEffectivelyVisible);
            Assert.StartsWith("Para criar pedidos, o app precisa baixar os cadastros", janela.Achar<TextBlock>("AvisoDePedidosSemCadastros").Text, StringComparison.Ordinal);
            Assert.Null(janela.ViewModelDaJanela.Tela is InicialViewModel inicial ? inicial.Pedidos.Editor : throw new InvalidOperationException("Sem tela inicial."));

            janela.Close();
        });
    }

    [Fact]
    public async Task Montar_um_pedido_pela_tela_do_cliente_ao_fechamento()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);

            janela.Achar<Button>("BotaoNovoPedido").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();
            var editor = Assert.IsType<EditorDoPedidoViewModel>(inicial.Pedidos.Editor);
            Assert.Equal("Novo pedido", janela.Achar<TextBlock>("TituloDoPedido").Text);
            Assert.False(janela.Achar<Grid>("ListaDePedidos").IsEffectivelyVisible);

            // Duas empresas: a pessoa escolhe a Matriz (só ela aceita o Boleto, que é o tipo de cobrança do cliente).
            janela.Achar<ComboBox>("SeletorDeEmpresaDoPedido").SelectedItem = editor.Empresas.First(opcao => opcao.Nome.EndsWith("Matriz", StringComparison.Ordinal));
            AuxiliarDeInterface.Assentar();

            // O botão "Escolher cliente" abre o diálogo "Pesquisar cliente" (não há mais painel de busca dentro do formulário).
            ambiente.Dialogos.AoPesquisarPessoa = modelo =>
            {
                Assert.Equal("Pesquisar cliente", modelo.Titulo);
                modelo.Selecionado = modelo.Resultados.OfType<ItemDeCliente>().First(item => item.Titulo.StartsWith("Mercearia", StringComparison.Ordinal));
                modelo.SelecionarCommand.Execute(null);

                return Task.CompletedTask;
            };
            janela.Achar<Button>("BotaoEscolherCliente").Command!.Execute(null);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Single(ambiente.Dialogos.PesquisasDePessoa);

            // O cliente trouxe região, tipo de cobrança, plano e o primeiro endereço.
            Assert.Equal("Mercearia Boa Vista Ltda", janela.Achar<TextBlock>("NomeDoClienteDoPedido").Text);
            Assert.Equal("Capital", editor.RegiaoSelecionada!.Nome);
            Assert.Equal("Boleto", editor.TipoSelecionado!.Nome);
            Assert.Equal("30 e 60 dias", editor.PlanoSelecionado!.Nome);
            Assert.StartsWith("Entrega", editor.EnderecoSelecionado!.Nome, StringComparison.Ordinal);
            Assert.Equal("Capital", ((OpcaoDeFiltro)janela.Achar<ComboBox>("SeletorDeRegiaoDoPedido").SelectedItem!).Nome);
            IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaCondicoes);
            Assert.Equal("Boleto", ((OpcaoDeFiltro)janela.Achar<ComboBox>("SeletorDeTipoDoPedido").SelectedItem!).Nome);
            Assert.Equal("30 e 60 dias", ((OpcaoDeFiltro)janela.Achar<ComboBox>("SeletorDePlanoDoPedido").SelectedItem!).Nome);

            // Adicionar o café pela linha de entrada: o ID 1 traz o nome e o preço da tabela (100,00); "Adicionar" lança 1 unidade e mostra o mínimo ao lado.
            IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            janela.Achar<TextBox>("CampoIdDoProduto").Text = "1";
            janela.Achar<Button>("BotaoAdicionarItem").Command!.Execute(null);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();

            var linha = Assert.Single(editor.Itens);
            Assert.Equal("1", linha.QuantidadeTexto);
            Assert.Equal("100,00", linha.PrecoTexto);
            Assert.Equal("100,00", linha.TotalTexto);
            Assert.Equal("Mínimo R$ 80,00", janela.Achar<TextBlock>("TextoDoMinimo").Text);
            Assert.Equal("1 item", janela.Achar<TextBlock>("QuantidadeDeItensDoPedido").Text);

            // Mudar a quantidade no diálogo do item e o frete e o desconto nos campos atualiza tudo na hora.
            ambiente.Dialogos.ConfirmarItem(quantidade: "3");
            await editor.EditarItemCommand.ExecuteAsync(editor.Itens[0]);
            AuxiliarDeInterface.Assentar();
            Assert.Equal("300,00", janela.Achar<TextBlock>("TextoDoTotalDoItem").Text);
            Assert.Equal("R$ 300,00", janela.Achar<TextBlock>("TotalEstimadoDoPedido").Text);
            IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaFreteEDesconto);
            janela.Achar<TextBox>("CampoFrete").Text = "20,50";
            janela.Achar<TextBox>("CampoDescontoDoPedido").Text = "10";
            AuxiliarDeInterface.Assentar();
            IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            Assert.Equal("R$ 300,00", janela.Achar<TextBlock>("SubtotalDoPedido").Text);
            Assert.Equal("R$ 310,50", janela.Achar<TextBlock>("TotalEstimadoDoPedido").Text);
            Assert.Equal("O valor final é calculado pelo servidor ao enviar.", janela.Achar<TextBlock>("TextoDeApoioDoTotal").Text);

            // Fechar: salva, confere e deixa pronto para enviar.
            await editor.AguardarAsync();
            await editor.FecharPedidoCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Na fila", editor.SituacaoTexto);
            Assert.False(editor.Editavel);
            Assert.True(janela.Achar<Border>("AvisoDoPedidoFechado").IsEffectivelyVisible);
            Assert.Equal("Na fila de envio. O pedido sai sozinho quando houver conexão.", janela.Achar<TextBlock>("TextoDoPedidoFechado").Text);
            Assert.True(janela.Achar<Button>("BotaoReabrirPedido").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoFecharPedido").IsEffectivelyVisible);
            Assert.Empty(janela.Achar<ListBox>("TabelaDeItensDoPedido").GetVisualDescendants().OfType<TextBox>());
            Assert.False(janela.Achar<Button>("BotaoRemoverItem").IsEffectivelyVisible);
            IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaCliente);
            Assert.False(janela.Achar<ComboBox>("SeletorDeRegiaoDoPedido").IsEffectivelyEnabled);

            var gravado = ambiente.Pedidos.Repositorio.Obter(editor.Id)!;
            Assert.Equal(SituacaoDoPedido.Fechado, gravado.Situacao);
            Assert.NotNull(gravado.FechadoEm);
            Assert.Equal(1, gravado.ClienteId);
            Assert.Equal(1, gravado.EmpresaId);
            Assert.Equal(20.5m, gravado.Frete);
            Assert.Equal(10m, gravado.Desconto);
            var item = Assert.Single(gravado.Itens);
            Assert.Equal((1L, 3m, 100m), (item.ProdutoId, item.Quantidade, item.PrecoUnitario));

            // Voltar à lista: o pedido aparece como "Pedido 1", fechado, com o total estimado.
            await editor.VoltarCommand.ExecuteAsync(null);
            await inicial.Pedidos.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Null(inicial.Pedidos.Editor);
            var linhaDaLista = Assert.Single(inicial.Pedidos.Resultados);
            Assert.Equal("Pedido 1", linhaDaLista.Titulo);
            Assert.Equal("Na fila · Aguardando conexão", linhaDaLista.SituacaoTexto);
            Assert.Equal("R$ 310,50", linhaDaLista.TotalTexto);
            Assert.StartsWith("Mercearia Boa Vista Ltda · Loja Demonstração Matriz · 1 item", linhaDaLista.Subtitulo, StringComparison.Ordinal);
            Assert.True(janela.Achar<Grid>("ListaDePedidos").IsEffectivelyVisible);
            Assert.Equal("1 pedido", janela.Achar<TextBlock>("TextoDoTotalDePedidos").Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task Preco_abaixo_do_minimo_mostra_o_erro_na_linha_e_bloqueia_o_fechamento()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);
            var pedido = GravarPedidoValido(ambiente);
            var editor = await AbrirEditorAsync(inicial, pedido.Id);
            var focos = new List<string>();
            editor.FocoSolicitado += focos.Add;
            Assert.Empty(editor.Problemas);
            IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);

            // O diálogo do item não deixa confirmar abaixo do mínimo; o erro da linha existe para o preço que ficou abaixo depois (tabela nova sincronizada).
            editor.Itens[0].PrecoTexto = "79,99";
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Preço abaixo do mínimo de R$ 80,00.", editor.Itens[0].TextoDoErro);
            Assert.True(janela.Achar<TextBlock>("TextoDoErroDoItem").IsEffectivelyVisible);
            Assert.True(editor.Itens[0].PrecoComErro);
            Assert.Equal("79,99", janela.Achar<TextBlock>("TextoDoPrecoDoItem").Text);
            Assert.Equal("Item 1: Preço abaixo do mínimo de R$ 80,00.", Assert.Single(editor.Problemas).Texto);
            Assert.True(janela.Achar<Border>("PainelDeProblemasDoPedido").IsEffectivelyVisible);

            await editor.FecharPedidoCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.True(editor.Editavel);
            Assert.Equal(SituacaoDoPedido.Rascunho, ambiente.Pedidos.Repositorio.Obter(pedido.Id)!.Situacao);
            Assert.Null(ambiente.Pedidos.Repositorio.Obter(pedido.Id)!.FechadoEm);
            Assert.Equal("O pedido não pode ser fechado ainda. Corrija o ponto da lista.", janela.Achar<TextBlock>("MensagemDoFechamentoDoPedido").Text);
            Assert.Equal(["Itens[0].PrecoUnitario"], focos);

            // Voltar o preço ao mínimo, pelo diálogo do item, libera o fechamento.
            ambiente.Dialogos.ConfirmarItem(preco: "80");
            await editor.EditarItemCommand.ExecuteAsync(editor.Itens[0]);
            await editor.AguardarAsync();
            Assert.Empty(editor.Problemas);
            await editor.FecharPedidoCommand.ExecuteAsync(null);
            Assert.Equal(SituacaoDoPedido.Fechado, ambiente.Pedidos.Repositorio.Obter(pedido.Id)!.Situacao);

            janela.Close();
        });
    }

    [Fact]
    public async Task Clicar_no_problema_da_lista_leva_o_foco_ao_campo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);
            var pedido = GravarPedidoValido(ambiente);
            var editor = await AbrirEditorAsync(inicial, pedido.Id);
            IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            editor.Itens[0].PrecoTexto = "50";
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();

            // O painel de problemas fica abaixo das abas: de outra aba, clicar no problema abre a aba do item e põe o foco na linha dele (a tabela é somente leitura).
            IrParaAba(editor, EditorDoPedidoViewModel.AbaObservacoes);
            Assert.False(janela.Existe<ListBox>("TabelaDeItensDoPedido"));
            var botao = janela.Achar<ItemsControl>("ListaDeProblemasDoPedido").GetVisualDescendants().OfType<Button>().First();
            botao.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            AuxiliarDeInterface.Assentar();

            Assert.Equal(EditorDoPedidoViewModel.AbaItens, editor.AbaSelecionada);
            Assert.Equal(0, LinhaFocada(janela)!.Indice);

            janela.Close();
        });
    }

    [Fact]
    public async Task Texto_que_nao_e_numero_nunca_vira_zero_em_silencio_e_impede_o_fechamento()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);
            var pedido = GravarPedidoValido(ambiente);
            var editor = await AbrirEditorAsync(inicial, pedido.Id);

            IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            editor.Itens[0].QuantidadeTexto = "abc";
            IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaFreteEDesconto);
            janela.Achar<TextBox>("CampoFrete").Text = "12x";
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();

            Assert.True(editor.Itens[0].QuantidadeComErro);
            Assert.Equal("A quantidade não é um número válido.", editor.Itens[0].TextoDoErro);
            Assert.Contains(editor.Problemas, problema => problema.Campo == "Itens[0].Quantidade" && problema.Texto == "Item 1: A quantidade não é um número válido.");
            Assert.Contains(editor.Problemas, problema => problema.Campo == "Cabecalho.Frete" && problema.Texto == "O frete não é um número válido.");

            await editor.FecharPedidoCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal(SituacaoDoPedido.Rascunho, ambiente.Pedidos.Repositorio.Obter(pedido.Id)!.Situacao);
            Assert.Equal("Corrija os campos destacados antes de fechar o pedido.", editor.MensagemDeFechamento);
            Assert.Equal("O frete não é um número válido.", editor.ErroDoFrete);

            // Corrigir os textos libera o pedido (o fechamento que falhou levou o foco ao primeiro problema, na aba Itens).
            Assert.Equal(EditorDoPedidoViewModel.AbaItens, editor.AbaSelecionada);
            ambiente.Dialogos.ConfirmarItem(quantidade: "1.250,5");
            await editor.EditarItemCommand.ExecuteAsync(editor.Itens[0]);
            IrParaAba(editor, EditorDoPedidoViewModel.AbaCabecalho);
            janela.Achar<TextBox>("CampoFrete").Text = string.Empty;
            await editor.AguardarAsync();
            Assert.Empty(editor.Problemas);
            Assert.Equal(1250.5m, editor.Itens[0].Quantidade);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_rascunho_e_salvo_sozinho_ao_digitar_e_ao_sair_da_tela_e_continua_la_com_o_app_reaberto()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);

            janela.Achar<Button>("BotaoNovoPedido").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();
            var editor = Assert.IsType<EditorDoPedidoViewModel>(inicial.Pedidos.Editor);
            Assert.Null(ambiente.Pedidos.Repositorio.Obter(editor.Id));

            // Um pedido que ainda não saiu do vazio não vai para o banco.
            await editor.AguardarAsync();
            Assert.Null(ambiente.Pedidos.Repositorio.Obter(editor.Id));

            // Salvar automático: a observação digitada chega ao banco sozinha, depois do atraso.
            IrParaAba(editor, EditorDoPedidoViewModel.AbaObservacoes);
            janela.Achar<TextBox>("CampoObservacao").Text = "Entregar pela manhã";
            AuxiliarDeInterface.Assentar();
            await editor.AguardarAsync();
            Assert.Equal("Salvo agora", editor.EstadoDoSalvamento);
            Assert.Equal("Salvo agora", janela.Achar<TextBlock>("EstadoDoSalvamentoDoPedido").Text);
            var gravado = ambiente.Pedidos.Repositorio.Obter(editor.Id)!;
            Assert.Equal("Entregar pela manhã", gravado.Observacao);
            Assert.Equal(1, gravado.NumeroLocal);
            Assert.Equal("Pedido 1", editor.Titulo);

            // Trocar de seção grava o que falta sem esperar o atraso, e o editor continua aberto quando a pessoa volta.
            editor.ObservacaoTexto = "Entregar pela manhã, portão 2";
            inicial.IrParaClientes();
            await editor.AguardarAsync();
            await inicial.Pedidos.GravarPendenteAsync();
            Assert.Equal("Entregar pela manhã, portão 2", ambiente.Pedidos.Repositorio.Obter(editor.Id)!.Observacao);
            inicial.IrParaPedidos();
            Assert.Same(editor, inicial.Pedidos.Editor);

            // Fechar o app (a janela) no meio da digitação: o que falta é gravado ao soltar as telas.
            editor.ObservacaoTexto = "Entregar pela manhã, portão 2, tocar a campainha";
            janela.Close();
            inicial.Dispose();

            // O app reaberto lê o mesmo banco: o rascunho está lá, com tudo.
            var reaberto = new PedidosLocais(ambiente.Nucleo.Banco, ambiente.Cadastros.Catalogo, ambiente.Cadastros.Precos, ambiente.Nucleo.Relogio);
            var linha = Assert.Single(reaberto.Repositorio.Listar());
            Assert.Equal(SituacaoDoPedido.Rascunho, linha.Situacao);
            Assert.Equal("Entregar pela manhã, portão 2, tocar a campainha", reaberto.Repositorio.Obter(linha.Id)!.Observacao);
            using var novoEditor = new EditorDoPedidoViewModel(reaberto, reaberto.Repositorio.Obter(linha.Id)!, new DialogosFalsos(), () => { });
            Assert.Equal("Entregar pela manhã, portão 2, tocar a campainha", novoEditor.ObservacaoTexto);
            Assert.Equal("Pedido 1", novoEditor.Titulo);
        });
    }

    [Fact]
    public async Task Voltar_com_o_pedido_ainda_vazio_nao_deixa_rascunho_na_lista()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);

            janela.Achar<Button>("BotaoNovoPedido").Command!.Execute(null);
            var editor = Assert.IsType<EditorDoPedidoViewModel>(inicial.Pedidos.Editor);
            await editor.VoltarCommand.ExecuteAsync(null);
            await inicial.Pedidos.AguardarAsync();

            Assert.Null(inicial.Pedidos.Editor);
            Assert.Empty(inicial.Pedidos.Resultados);
            Assert.Equal(0, ambiente.Pedidos.Repositorio.ContarNaoEnviados());

            // Um rascunho que já foi gravado e foi esvaziado também não fica.
            janela.Achar<Button>("BotaoNovoPedido").Command!.Execute(null);
            editor = Assert.IsType<EditorDoPedidoViewModel>(inicial.Pedidos.Editor);
            editor.ObservacaoTexto = "teste";
            await editor.SalvarAgoraAsync();
            Assert.Equal(1, ambiente.Pedidos.Repositorio.ContarNaoEnviados());
            editor.ObservacaoTexto = string.Empty;
            await editor.VoltarCommand.ExecuteAsync(null);
            Assert.Equal(0, ambiente.Pedidos.Repositorio.ContarNaoEnviados());

            janela.Close();
        });
    }

    [Fact]
    public async Task Reabrir_um_pedido_fechado_libera_a_edicao_e_fechar_de_novo_grava_outra_data()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);
            var pedido = GravarPedidoValido(ambiente);
            Assert.True(ambiente.Pedidos.Repositorio.Fechar(pedido.Id).Fechado);
            var primeiroFechamento = ambiente.Pedidos.Repositorio.Obter(pedido.Id)!.FechadoEm;
            await inicial.Pedidos.BuscarAgoraAsync();
            AuxiliarDeInterface.Assentar();

            // Clicar na linha da lista abre o editor do pedido, somente leitura.
            janela.Achar<ListBox>("ListaDeLinhasDePedidos").SelectedIndex = 0;
            await inicial.Pedidos.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            var editor = Assert.IsType<EditorDoPedidoViewModel>(inicial.Pedidos.Editor);
            Assert.Equal(pedido.Id, editor.Id);
            Assert.False(editor.Editavel);
            IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            Assert.False(janela.Achar<Button>("BotaoAdicionarItem").IsEffectivelyEnabled);
            IrParaAba(editor, EditorDoPedidoViewModel.AbaObservacoes);
            Assert.False(janela.Achar<TextBox>("CampoObservacao").IsEffectivelyEnabled);
            Assert.True(janela.Achar<Button>("BotaoReabrirPedido").IsEffectivelyVisible);

            ambiente.Nucleo.Relogio.Avancar(TimeSpan.FromMinutes(5));
            await editor.ReabrirCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.True(editor.Editavel);
            Assert.Equal("Rascunho", janela.Achar<TextBlock>("SituacaoDoPedidoNoEditor").Text);
            Assert.True(janela.Achar<TextBox>("CampoObservacao").IsEffectivelyEnabled);
            Assert.True(janela.Achar<Button>("BotaoFecharPedido").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoReabrirPedido").IsEffectivelyVisible);
            var reaberto = ambiente.Pedidos.Repositorio.Obter(pedido.Id)!;
            Assert.Equal(SituacaoDoPedido.Rascunho, reaberto.Situacao);
            Assert.Null(reaberto.FechadoEm);

            // Editar de novo e fechar: o UUID é o mesmo e a data de fechamento é a nova.
            IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            ambiente.Dialogos.ConfirmarItem(quantidade: "5");
            await editor.EditarItemCommand.ExecuteAsync(editor.Itens[0]);
            await editor.AguardarAsync();
            await editor.FecharPedidoCommand.ExecuteAsync(null);
            var fechadoDeNovo = ambiente.Pedidos.Repositorio.Obter(pedido.Id)!;
            Assert.Equal(SituacaoDoPedido.Fechado, fechadoDeNovo.Situacao);
            Assert.Equal(5m, fechadoDeNovo.Itens[0].Quantidade);
            Assert.True(fechadoDeNovo.FechadoEm > primeiroFechamento);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_dialogo_de_sair_avisa_dos_pedidos_nao_enviados_e_nao_avisa_quando_nao_ha()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);
            ambiente.Dialogos.RespostaDaConfirmacao = false;

            await inicial.SairCommand.ExecuteAsync(null);
            Assert.Equal("Sair apaga os dados deste computador. Continuar?", ambiente.Dialogos.Confirmacoes[^1].Mensagem);

            GravarPedidoValido(ambiente);
            await inicial.SairCommand.ExecuteAsync(null);
            Assert.Equal("Há 1 pedido que ainda não foi enviado. Sair apaga esse pedido deste computador. Continuar?", ambiente.Dialogos.Confirmacoes[^1].Mensagem);

            var fechado = GravarPedidoValido(ambiente);
            Assert.True(ambiente.Pedidos.Repositorio.Fechar(fechado.Id).Fechado);
            await inicial.SairCommand.ExecuteAsync(null);
            Assert.Equal("Há 2 pedidos que ainda não foram enviados. Sair apaga esses pedidos deste computador. Continuar?", ambiente.Dialogos.Confirmacoes[^1].Mensagem);

            // Quem desistiu continua com a sessão e com os pedidos.
            Assert.NotNull(ambiente.Nucleo.Sessao.SessaoAtual);
            Assert.Equal(2, ambiente.Pedidos.Repositorio.ContarNaoEnviados());

            janela.Close();
        });
    }

    [Fact]
    public async Task O_dialogo_de_sair_conta_tambem_o_que_o_editor_ainda_nao_gravou()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);
            ambiente.Dialogos.RespostaDaConfirmacao = false;

            janela.Achar<Button>("BotaoNovoPedido").Command!.Execute(null);
            var editor = Assert.IsType<EditorDoPedidoViewModel>(inicial.Pedidos.Editor);
            editor.ObservacaoTexto = "ainda não gravado";
            await inicial.SairCommand.ExecuteAsync(null);

            Assert.Equal("Há 1 pedido que ainda não foi enviado. Sair apaga esse pedido deste computador. Continuar?", ambiente.Dialogos.Confirmacoes[^1].Mensagem);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sair_confirmado_apaga_os_pedidos_e_volta_ao_login()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);
            var pedido = GravarPedidoValido(ambiente);
            var editor = await AbrirEditorAsync(inicial, pedido.Id);
            editor.ObservacaoTexto = "mudança ainda não gravada";
            ambiente.Dialogos.RespostaDaConfirmacao = true;

            await inicial.SairCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.Null(ambiente.Nucleo.Sessao.SessaoAtual);

            // O banco volta vazio (com o esquema): nem o pedido gravado nem o que o editor aberto tinha por gravar sobrevivem.
            Assert.Null(ambiente.Pedidos.Repositorio.Obter(pedido.Id));
            Assert.Equal(0, ambiente.Pedidos.Repositorio.ContarNaoEnviados());

            janela.Close();
        });
    }

    [Fact]
    public async Task Excluir_pede_confirmacao_e_remove_o_pedido()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);
            var pedido = GravarPedidoValido(ambiente);
            var editor = await AbrirEditorAsync(inicial, pedido.Id);

            ambiente.Dialogos.RespostaDaConfirmacao = false;
            await editor.ExcluirCommand.ExecuteAsync(null);
            Assert.NotNull(ambiente.Pedidos.Repositorio.Obter(pedido.Id));
            Assert.Same(editor, inicial.Pedidos.Editor);
            Assert.Equal("Excluir o pedido 1? Isso não pode ser desfeito.", ambiente.Dialogos.Confirmacoes[^1].Mensagem);

            ambiente.Dialogos.RespostaDaConfirmacao = true;
            await editor.ExcluirCommand.ExecuteAsync(null);
            await inicial.Pedidos.AguardarAsync();
            AuxiliarDeInterface.Assentar();

            Assert.Null(ambiente.Pedidos.Repositorio.Obter(pedido.Id));
            Assert.Null(inicial.Pedidos.Editor);
            Assert.Empty(inicial.Pedidos.Resultados);

            janela.Close();
        });
    }

    [Fact]
    public async Task Item_sem_preco_para_a_empresa_e_a_regiao_nao_entra_e_sem_empresa_o_editor_pede_a_escolha()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);
            janela.Achar<Button>("BotaoNovoPedido").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();
            var editor = Assert.IsType<EditorDoPedidoViewModel>(inicial.Pedidos.Editor);

            // Sem empresa e região não há como achar o preço (e as abas Itens e Produto nem abrem: o comando do editor responde igual).
            Assert.False(editor.ItensHabilitada);
            await AdicionarProdutoPelaEntradaAsync(editor, 2);
            Assert.Empty(editor.Itens);
            Assert.Equal("Escolha a empresa e a região antes de incluir itens.", editor.MensagemDosItens);

            // Matriz e Interior: o açúcar só tem preço na Capital. Sem preço na tabela e sem valor digitado, o item não entra.
            editor.EmpresaSelecionada = editor.Empresas.First(opcao => opcao.Id == 1);
            editor.RegiaoSelecionada = editor.Regioes.First(opcao => opcao.Nome == "Interior");
            await editor.AdicionarItemDaEntradaCommand.ExecuteAsync(null);
            await editor.AguardarAsync();
            Assert.Empty(editor.Itens);
            Assert.Equal("Sem preço cadastrado para esta empresa e região.", editor.MensagemDaEntrada);

            // Na Capital o açúcar entra pelo preço da tabela, e a linha de entrada é limpa.
            editor.RegiaoSelecionada = editor.Regioes.First(opcao => opcao.Nome == "Capital");
            await editor.AdicionarItemDaEntradaCommand.ExecuteAsync(null);
            await editor.AguardarAsync();
            Assert.Equal("7,90", Assert.Single(editor.Itens).PrecoTexto);
            Assert.Equal(string.Empty, editor.MensagemDosItens);
            Assert.Equal(string.Empty, editor.MensagemDaEntrada);
            Assert.Equal(string.Empty, editor.IdDoProdutoTexto);

            janela.Close();
        });
    }

    [Fact]
    public async Task Trocar_a_empresa_so_sem_itens_e_revalida_mostrando_o_que_ficou_fora_da_regra_sem_apagar_nada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);
            var pedido = GravarPedidoValido(ambiente);
            var editor = await AbrirEditorAsync(inicial, pedido.Id);
            Assert.Empty(editor.Problemas);
            Assert.Contains(editor.TiposDeCobranca, opcao => opcao.Nome == "Boleto");

            // Com itens a empresa fica travada: a tela avisa e a escolha de outra empresa não vale.
            Assert.False(editor.PodeTrocarEmpresaECliente);
            Assert.Equal("Remova os itens para alterar a empresa e o cliente.", editor.TextoDaTravaDeEmpresaECliente);
            Assert.False(janela.Achar<ComboBox>("SeletorDeEmpresaDoPedido").IsEffectivelyEnabled);
            Assert.False(janela.Achar<Button>("BotaoEscolherCliente").IsEffectivelyEnabled);
            editor.EmpresaSelecionada = editor.Empresas.First(opcao => opcao.Id == 2);
            await editor.EscolherClienteCommand.ExecuteAsync(null);
            Assert.Equal(1, editor.EmpresaSelecionada!.Id);
            Assert.Empty(ambiente.Dialogos.PesquisasDePessoa);
            Assert.Empty(editor.Problemas);

            // Sem os itens a empresa muda. A Filial não aceita Boleto: o tipo continua escolhido (nada é apagado), mas vira problema.
            editor.Itens[0].RemoverCommand.Execute(null);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.True(editor.PodeTrocarEmpresaECliente);
            Assert.True(janela.Achar<ComboBox>("SeletorDeEmpresaDoPedido").IsEffectivelyEnabled);
            janela.Achar<ComboBox>("SeletorDeEmpresaDoPedido").SelectedItem = editor.Empresas.First(opcao => opcao.Id == 2);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();

            Assert.Equal(2, editor.EmpresaSelecionada!.Id);
            Assert.Equal("Boleto", editor.TipoSelecionado!.Nome);
            Assert.Equal("30 e 60 dias", editor.PlanoSelecionado!.Nome);
            Assert.Contains(editor.Problemas, problema => problema.Campo == "Cabecalho.TipoCobranca");

            // Voltar à Matriz resolve o tipo (só falta incluir os itens de novo).
            editor.EmpresaSelecionada = editor.Empresas.First(opcao => opcao.Id == 1);
            await editor.AguardarAsync();
            Assert.Equal(["Itens"], editor.Problemas.Select(problema => problema.Campo).ToArray());

            janela.Close();
        });
    }

    [Fact]
    public async Task A_lista_pagina_busca_por_cliente_e_filtra_por_situacao()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);
            for (var numero = 0; numero < 120; numero++)
            {
                GravarPedidoValido(ambiente, pedido => numero % 2 == 0 ? pedido : pedido with { ClienteId = 3, ClienteEnderecoId = null, TipoCobrancaId = 1, PlanoPagamentoId = 1 });
            }

            Assert.True(ambiente.Pedidos.Repositorio.Fechar(ambiente.Pedidos.Repositorio.Listar(SituacaoDoPedido.Rascunho, null, 1)[0].Id).Fechado);

            await inicial.Pedidos.BuscarAgoraAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal(100, inicial.Pedidos.Resultados.Count);
            Assert.Equal("Mostrando 100 de 120", janela.Achar<TextBlock>("TextoDoTotalDePedidos").Text);
            Assert.True(janela.Achar<Button>("BotaoMostrarMaisPedidos").IsEffectivelyVisible);

            await inicial.Pedidos.MostrarMaisCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();
            Assert.Equal(120, inicial.Pedidos.Resultados.Count);
            Assert.False(janela.Achar<Button>("BotaoMostrarMaisPedidos").IsEffectivelyVisible);

            janela.Achar<TextBox>("CampoDeBuscaDePedidos").Text = "JOAO DA SILVA";
            await inicial.Pedidos.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal(60, inicial.Pedidos.TotalEncontrado);
            Assert.All(inicial.Pedidos.Resultados, linha => Assert.StartsWith("João da Silva Souza", linha.Subtitulo, StringComparison.Ordinal));

            janela.Achar<TextBox>("CampoDeBuscaDePedidos").Text = string.Empty;
            await inicial.Pedidos.AguardarAsync();
            janela.Achar<ComboBox>("FiltroDeSituacaoDePedidos").SelectedItem = inicial.Pedidos.Filtros.First(filtro => filtro.Valor == SituacaoDoPedido.Fechado);
            await inicial.Pedidos.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal(1, inicial.Pedidos.TotalEncontrado);
            Assert.Equal("Na fila · Aguardando conexão", inicial.Pedidos.Resultados[0].SituacaoTexto);

            janela.Achar<TextBox>("CampoDeBuscaDePedidos").Text = "zzz";
            await inicial.Pedidos.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Nenhum pedido encontrado para essa busca.", janela.Achar<TextBlock>("TextoDeNenhumPedido").Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task Orcamento_aparece_na_lista_e_o_pedido_so_se_fecha_com_data_prevista_de_hoje_em_diante()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);
            var pedido = GravarPedidoValido(ambiente, original => original with { Orcamento = true, DataPrevista = new DateOnly(2020, 1, 2) });
            var editor = await AbrirEditorAsync(inicial, pedido.Id);

            Assert.True(editor.Orcamento);
            IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaCondicoes);
            Assert.True(janela.Achar<ToggleSwitch>("InterruptorDeOrcamento").IsChecked);
            Assert.Contains(editor.Problemas, problema => problema.Campo == "Cabecalho.DataPrevista");

            editor.DataPrevista = new DateTime(2027, 1, 2);
            await editor.AguardarAsync();
            Assert.Empty(editor.Problemas);
            await editor.VoltarCommand.ExecuteAsync(null);
            await inicial.Pedidos.AguardarAsync();
            Assert.Equal("Orçamento · Rascunho", Assert.Single(inicial.Pedidos.Resultados).SituacaoTexto);
            Assert.Equal(new DateOnly(2027, 1, 2), ambiente.Pedidos.Repositorio.Obter(pedido.Id)!.DataPrevista);

            janela.Close();
        });
    }

    [Fact]
    public async Task Situacao_desconhecida_abre_somente_leitura_sem_quebrar()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);
            var pedido = GravarPedidoValido(ambiente);
            using (var conexao = ambiente.Nucleo.Banco.CriarConexao())
            using (var comando = conexao.CreateCommand())
            {
                comando.CommandText = "UPDATE pedidos_locais SET situacao = 'em_analise';";
                comando.ExecuteNonQuery();
            }

            await inicial.Pedidos.BuscarAgoraAsync();
            Assert.Equal("Em_analise", Assert.Single(inicial.Pedidos.Resultados).SituacaoTexto);
            var editor = await AbrirEditorAsync(inicial, pedido.Id);

            Assert.False(editor.Editavel);
            Assert.False(editor.PodeReabrir);
            Assert.True(janela.Achar<Border>("AvisoDeOutraSituacao").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoFecharPedido").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoReabrirPedido").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoCorrigirPedido").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoExcluirPedido").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_desconto_do_item_reduz_o_total_do_item_e_o_total_estimado_na_tela()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);
            var pedido = GravarPedidoValido(ambiente);
            var editor = await AbrirEditorAsync(inicial, pedido.Id);
            IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            Assert.Equal("R$ 200,00", janela.Achar<TextBlock>("TotalEstimadoDoPedido").Text);
            Assert.Equal(string.Empty, janela.Achar<TextBlock>("TextoDoDescontoDoItem").Text);

            // O desconto em R$ do item vem da linha de entrada de item (a tabela não o edita): a coluna passa a mostrá-lo e o total do item cai.
            editor.Itens[0].DescontoTexto = "30,50";
            AuxiliarDeInterface.Assentar();

            Assert.Equal("30,50", janela.Achar<TextBlock>("TextoDoDescontoDoItem").Text);
            Assert.Equal("169,50", janela.Achar<TextBlock>("TextoDoTotalDoItem").Text);
            Assert.Equal("R$ 169,50", janela.Achar<TextBlock>("SubtotalDoPedido").Text);
            Assert.Equal("R$ 169,50", janela.Achar<TextBlock>("TotalEstimadoDoPedido").Text);

            // Um desconto maior que o valor do item zera o total dele (nunca fica negativo) e é apontado como problema.
            editor.Itens[0].DescontoTexto = "250";
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("0,00", janela.Achar<TextBlock>("TextoDoTotalDoItem").Text);
            Assert.Contains(editor.Problemas, problema => problema.Campo == "Itens[0].Desconto");

            janela.Close();
        });
    }

    [Fact]
    public async Task Os_planos_oferecidos_sao_os_do_tipo_de_cobranca_e_um_plano_fora_do_tipo_e_apontado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmPedidosAsync(ambiente);
            var pedido = GravarPedidoValido(ambiente);
            var editor = await AbrirEditorAsync(inicial, pedido.Id);
            Assert.Equivalent(new[] { "Padrão do cliente", "30 e 60 dias", "À vista" }, editor.Planos.Select(opcao => opcao.Nome).ToArray());

            // "Dinheiro" só aceita "À vista": o plano "30 e 60 dias" continua escolhido (nada é apagado), mas vira problema até a pessoa escolher outro.
            IrParaSubAba(editor, EditorDoPedidoViewModel.SubAbaCondicoes);
            janela.Achar<ComboBox>("SeletorDeTipoDoPedido").SelectedItem = editor.TiposDeCobranca.First(opcao => opcao.Nome == "Dinheiro");
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();

            Assert.Equal("30 e 60 dias", editor.PlanoSelecionado!.Nome);
            Assert.Contains(editor.Problemas, problema => problema.Campo == "Cabecalho.PlanoPagamento");
            editor.PlanoSelecionado = editor.Planos.First(opcao => opcao.Nome == "À vista");
            await editor.AguardarAsync();
            Assert.Empty(editor.Problemas);

            janela.Close();
        });
    }
}
