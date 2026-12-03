using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Testes;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>
/// Os diálogos de pesquisa (A10): "Pesquisar cliente", "Pesquisar transportadora", "Pesquisar fornecedor" e "Pesquisar produto". Os view models rodam
/// sem tela, contra os cadastros baixados do servidor simulado; a janela roda no Avalonia headless.
/// </summary>
public sealed class PesquisaEmDialogoTestes
{
    private static PesquisaDePessoaViewModel Pessoa(AmbienteDeApp ambiente, ModoDePesquisaDePessoa modo, string? texto = null, Func<string, Task<long?>>? cadastrar = null, Func<bool>? podeCadastrar = null) =>
        new(ambiente.Cadastros.Catalogo, modo, texto, TimeSpan.Zero, cadastrar, podeCadastrar);

    private static PesquisaDeProdutoViewModel Produto(AmbienteDeApp ambiente, string? texto = null, long empresaId = 1, long regiaoId = 1) =>
        new(busca => BuscaDeProdutosComPreco.Buscar(ambiente.Pedidos, busca, empresaId, regiaoId, PesquisaEmDialogoViewModel.LimiteDeResultados), texto, TimeSpan.Zero);

    private static long[] Ids(PesquisaDePessoaViewModel modelo) => [.. modelo.Resultados.OfType<ItemDeCliente>().Select(item => item.Id).Order()];

    private static long[] Ids(PesquisaDeProdutoViewModel modelo) => [.. modelo.Resultados.OfType<LinhaDoProdutoDaAba>().Select(item => item.Id).Order()];

    // ---- pessoa: modos ----

    [Theory]
    [InlineData(ModoDePesquisaDePessoa.Cliente, "Pesquisar cliente", "Buscar cliente por nome, documento ou código")]
    [InlineData(ModoDePesquisaDePessoa.Transportadora, "Pesquisar transportadora", "Buscar transportadora por nome, documento ou código")]
    [InlineData(ModoDePesquisaDePessoa.Fornecedor, "Pesquisar fornecedor", "Buscar fornecedor por nome, documento ou código")]
    public async Task Cada_modo_tem_o_titulo_e_o_texto_de_apoio_dele(ModoDePesquisaDePessoa modo, string titulo, string apoio)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            using var modelo = Pessoa(ambiente, modo);

            Assert.Equal(titulo, modelo.Titulo);
            Assert.Equal(apoio, modelo.TextoDoCampo);

            var pesquisa = new JanelaDePesquisa(modelo);
            pesquisa.Show();
            AuxiliarDeInterface.Assentar();
            Assert.Equal(titulo, pesquisa.Title);
            Assert.Equal(titulo, pesquisa.Achar<TextBlock>("TituloDaPesquisa").Text);
            Assert.Equal(apoio, pesquisa.Achar<TextBox>("CampoDePesquisa").PlaceholderText);

            pesquisa.Close();
            janela.Close();
        });
    }

    [Fact]
    public async Task O_modo_Cliente_lista_todos_os_cadastros_ativos_e_deixa_os_inativos_de_fora()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            using var todos = Pessoa(ambiente, ModoDePesquisaDePessoa.Cliente);
            await todos.AguardarBuscaAsync();
            Assert.Equal([1L, 2L, 3L, 4L, 5L], Ids(todos));

            ambiente.Servidor.Alterar(Entidades.Clientes, 3, Cenario.Base.AddHours(2), ativo: false);
            await ambiente.Cadastros.Agendamento.SincronizarAgoraAsync();
            using var semInativo = Pessoa(ambiente, ModoDePesquisaDePessoa.Cliente);
            await semInativo.AguardarBuscaAsync();

            Assert.Equal([1L, 2L, 4L, 5L], Ids(semInativo));
            janela.Close();
        });
    }

    [Fact]
    public async Task O_modo_Transportadora_so_traz_transportadoras_e_o_modo_Fornecedor_so_fornecedores_ativos()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            ambiente.Servidor.Adicionar(Entidades.Clientes, 6, Cenario.Base.AddHours(2), new { tipo = "J", cpf_cnpj = "04252011000110", nome = "Fornecedora Desativada Ltda", regiao_id = 1, consumidor_final = false, fornecedor = true, enderecos = Array.Empty<object>() }, ativo: false);
            ambiente.Servidor.Adicionar(Entidades.Clientes, 7, Cenario.Base.AddHours(2), new { tipo = "J", cpf_cnpj = "07526557000100", nome = "Transporte e Fornecimento Rio Ltda", regiao_id = 1, consumidor_final = false, transportadora = true, fornecedor = true, enderecos = Array.Empty<object>() });
            await ambiente.Cadastros.Agendamento.SincronizarAgoraAsync();

            using var transportadoras = Pessoa(ambiente, ModoDePesquisaDePessoa.Transportadora);
            using var fornecedores = Pessoa(ambiente, ModoDePesquisaDePessoa.Fornecedor);
            await transportadoras.AguardarBuscaAsync();
            await fornecedores.AguardarBuscaAsync();

            Assert.Equal([5L, 7L], Ids(transportadoras));
            Assert.Equal([4L, 7L], Ids(fornecedores));
            janela.Close();
        });
    }

    [Theory]
    [InlineData("MERCEARIA boa", 1L)]
    [InlineData("529.982.247-25", 2L)]
    [InlineData("39053344705", 3L)]
    [InlineData("estrela do sul", 4L)]
    [InlineData("12.ABC.345/01DE-35", 5L)]
    public async Task A_busca_acha_por_nome_documento_e_codigo_sem_caixa_e_sem_acento(string texto, long esperado)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            using var modelo = Pessoa(ambiente, ModoDePesquisaDePessoa.Cliente);
            await modelo.AguardarBuscaAsync();

            modelo.Texto = texto;
            await modelo.AguardarBuscaAsync();

            Assert.Contains(esperado, Ids(modelo));
            Assert.False(modelo.MostrarNenhum);
            janela.Close();
        });
    }

    [Fact]
    public async Task O_texto_inicial_ja_vem_buscado_e_o_codigo_digitado_acha_o_cadastro()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            using var comTexto = Pessoa(ambiente, ModoDePesquisaDePessoa.Cliente, "sao jorge");
            await comTexto.AguardarBuscaAsync();
            Assert.Equal("sao jorge", comTexto.Texto);
            Assert.Equal([5L], Ids(comTexto));

            using var porCodigo = Pessoa(ambiente, ModoDePesquisaDePessoa.Cliente, "4");
            await porCodigo.AguardarBuscaAsync();
            Assert.Contains(4L, Ids(porCodigo));
            janela.Close();
        });
    }

    [Fact]
    public async Task Sem_resultado_mostra_nenhum_cadastro_encontrado_e_a_lista_volta_quando_o_texto_muda()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            using var modelo = Pessoa(ambiente, ModoDePesquisaDePessoa.Cliente);
            await modelo.AguardarBuscaAsync();
            Assert.False(modelo.MostrarNenhum);

            modelo.Texto = "zzz sem cadastro";
            await modelo.AguardarBuscaAsync();
            Assert.True(modelo.MostrarNenhum);
            Assert.Equal("Nenhum cadastro encontrado para \"zzz sem cadastro\".", modelo.TextoDeNenhum);
            Assert.Empty(modelo.Resultados);

            modelo.Texto = string.Empty;
            await modelo.AguardarBuscaAsync();
            Assert.False(modelo.MostrarNenhum);
            Assert.Equal("Nenhum cadastro encontrado.", modelo.TextoDeNenhum);
            Assert.Equal(5, modelo.Resultados.Count);
            janela.Close();
        });
    }

    // ---- escolher e cancelar ----

    [Fact]
    public async Task Selecionar_so_vale_com_uma_linha_marcada_devolve_o_cadastro_e_pede_para_fechar()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            using var modelo = Pessoa(ambiente, ModoDePesquisaDePessoa.Cliente);
            await modelo.AguardarBuscaAsync();
            var fechou = 0;
            modelo.FecharSolicitado += () => fechou++;

            Assert.False(modelo.SelecionarCommand.CanExecute(null));
            Assert.Null(modelo.Escolhido);

            modelo.Selecionado = modelo.Resultados.OfType<ItemDeCliente>().First(item => item.Id == 2);
            Assert.True(modelo.SelecionarCommand.CanExecute(null));
            modelo.SelecionarCommand.Execute(null);

            Assert.Equal(2L, modelo.Escolhido!.Id);
            Assert.Equal(1, fechou);
            janela.Close();
        });
    }

    [Fact]
    public async Task Cancelar_fecha_sem_escolher_ninguem()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            using var modelo = Pessoa(ambiente, ModoDePesquisaDePessoa.Cliente);
            await modelo.AguardarBuscaAsync();
            var fechou = 0;
            modelo.FecharSolicitado += () => fechou++;
            modelo.Selecionado = modelo.Resultados.First();

            modelo.CancelarCommand.Execute(null);

            Assert.Null(modelo.Escolhido);
            Assert.Equal(1, fechou);
            janela.Close();
        });
    }

    [Fact]
    public async Task O_botao_Cadastrar_cliente_so_existe_no_modo_Cliente_com_o_cadastro_ligado_e_a_permissao()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var permissao = false;
            Task<long?> Cadastra(string texto) => Task.FromResult<long?>(null);

            using var semPermissao = Pessoa(ambiente, ModoDePesquisaDePessoa.Cliente, null, Cadastra, () => permissao);
            using var transportadora = Pessoa(ambiente, ModoDePesquisaDePessoa.Transportadora, null, Cadastra, () => true);
            using var fornecedor = Pessoa(ambiente, ModoDePesquisaDePessoa.Fornecedor, null, Cadastra, () => true);
            using var semCadastro = Pessoa(ambiente, ModoDePesquisaDePessoa.Cliente);
            Assert.False(semPermissao.PodeCadastrar);
            Assert.False(transportadora.PodeCadastrar);
            Assert.False(fornecedor.PodeCadastrar);
            Assert.False(semCadastro.PodeCadastrar);

            // A permissão é lida na hora (muda com o /me).
            permissao = true;
            Assert.True(semPermissao.PodeCadastrar);
            janela.Close();
        });
    }

    [Fact]
    public async Task Cadastrar_devolve_o_cliente_criado_ja_escolhido_e_cancelar_o_formulario_deixa_a_pesquisa_aberta()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            string? textoRecebido = null;
            long? idDoFormulario = null;
            using var modelo = Pessoa(ambiente, ModoDePesquisaDePessoa.Cliente, null, texto =>
            {
                textoRecebido = texto;

                return Task.FromResult(idDoFormulario);
            });
            await modelo.AguardarBuscaAsync();
            var fechou = 0;
            modelo.FecharSolicitado += () => fechou++;
            modelo.Texto = "  Maria das Dores ";
            await modelo.AguardarBuscaAsync();

            // O formulário cancelado (sem id): nada é escolhido e a pesquisa continua aberta.
            await modelo.CadastrarCommand.ExecuteAsync(null);
            Assert.Equal("Maria das Dores", textoRecebido);
            Assert.Null(modelo.Escolhido);
            Assert.Equal(0, fechou);

            // Cadastrado: o cliente volta já escolhido e o diálogo fecha.
            idDoFormulario = 4;
            await modelo.CadastrarCommand.ExecuteAsync(null);
            Assert.Equal(4L, modelo.Escolhido!.Id);
            Assert.Equal("Padaria Estrela do Sul Ltda", modelo.Escolhido.Titulo);
            Assert.Equal(1, fechou);
            janela.Close();
        });
    }

    // ---- a janela ----

    private static async Task<(JanelaDePesquisa Pesquisa, PesquisaDePessoaViewModel Modelo, int Fechamentos)> AbrirPesquisaAsync(AmbienteDeApp ambiente, ModoDePesquisaDePessoa modo = ModoDePesquisaDePessoa.Cliente)
    {
        var modelo = Pessoa(ambiente, modo);
        var pesquisa = new JanelaDePesquisa(modelo);
        pesquisa.Show();
        await modelo.AguardarBuscaAsync();
        AuxiliarDeInterface.Assentar();

        return (pesquisa, modelo, 0);
    }

    [Fact]
    public async Task A_janela_abre_com_o_foco_na_caixa_de_busca_e_mostra_nome_documento_e_cidade_de_cada_cadastro()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var (pesquisa, modelo, _) = await AbrirPesquisaAsync(ambiente);
            AuxiliarDeInterface.Assentar();

            Assert.Equal("CampoDePesquisa", (TopLevel.GetTopLevel(pesquisa)!.FocusManager!.GetFocusedElement() as Control)?.Name);
            var lista = pesquisa.Achar<ListBox>("ListaDaPesquisa");
            Assert.Equal(5, lista.ItemCount);
            var item = modelo.Resultados.OfType<ItemDeCliente>().First(cliente => cliente.Id == 1);
            Assert.Equal("Mercearia Boa Vista Ltda", item.Titulo);
            Assert.Contains("11.444.777/0001-61", item.Subtitulo, StringComparison.Ordinal);
            Assert.Contains("Manaus", item.Subtitulo, StringComparison.Ordinal);
            Assert.True(pesquisa.Achar<Button>("BotaoCancelarPesquisa").IsEffectivelyVisible);
            Assert.False(pesquisa.Achar<Button>("BotaoSelecionarNaPesquisa").Command!.CanExecute(null));

            pesquisa.Close();
            janela.Close();
        });
    }

    [Fact]
    public async Task Esc_cancela_a_pesquisa_e_fecha_a_janela()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var (pesquisa, modelo, _) = await AbrirPesquisaAsync(ambiente);
            modelo.Selecionado = modelo.Resultados.First();

            pesquisa.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            AuxiliarDeInterface.Assentar();

            Assert.False(pesquisa.IsVisible);
            Assert.Null(modelo.Escolhido);
            janela.Close();
        });
    }

    [Fact]
    public async Task O_botao_Selecionar_escolhe_a_linha_marcada_e_fecha()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var (pesquisa, modelo, _) = await AbrirPesquisaAsync(ambiente);

            pesquisa.Achar<ListBox>("ListaDaPesquisa").SelectedItem = modelo.Resultados.OfType<ItemDeCliente>().First(cliente => cliente.Id == 2);
            AuxiliarDeInterface.Assentar();
            Assert.True(pesquisa.Achar<Button>("BotaoSelecionarNaPesquisa").Command!.CanExecute(null));
            pesquisa.Achar<Button>("BotaoSelecionarNaPesquisa").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal(2L, modelo.Escolhido!.Id);
            Assert.False(pesquisa.IsVisible);
            janela.Close();
        });
    }

    [Fact]
    public async Task Enter_na_lista_e_duplo_clique_selecionam_e_Enter_na_caixa_leva_o_foco_a_lista_com_a_primeira_linha_marcada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);

            // Enter na caixa de busca marca a primeira linha e leva o foco à lista; outro Enter na lista seleciona.
            var (porEnter, modeloDoEnter, _) = await AbrirPesquisaAsync(ambiente);
            porEnter.Achar<TextBox>("CampoDePesquisa").Focus();
            modeloDoEnter.Texto = "sao jorge";
            await modeloDoEnter.AguardarBuscaAsync();
            AuxiliarDeInterface.Assentar();
            porEnter.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            AuxiliarDeInterface.Assentar();
            Assert.Equal(5L, ((ItemDeCliente)modeloDoEnter.Selecionado!).Id);
            Assert.Null(modeloDoEnter.Escolhido);
            porEnter.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            AuxiliarDeInterface.Assentar();
            Assert.Equal(5L, modeloDoEnter.Escolhido!.Id);
            Assert.False(porEnter.IsVisible);

            // Duplo clique na linha seleciona.
            var (porClique, modeloDoClique, _) = await AbrirPesquisaAsync(ambiente);
            var lista = porClique.Achar<ListBox>("ListaDaPesquisa");
            lista.SelectedItem = modeloDoClique.Resultados.OfType<ItemDeCliente>().First(cliente => cliente.Id == 3);
            AuxiliarDeInterface.Assentar();
            var linha = lista.GetVisualDescendantsOfType<ListBoxItem>().First(item => ReferenceEquals(item.DataContext, lista.SelectedItem));
            var ponto = linha.TranslatePoint(new Point(linha.Bounds.Width / 2, linha.Bounds.Height / 2), porClique)!.Value;
            porClique.MouseDown(ponto, MouseButton.Left);
            porClique.MouseUp(ponto, MouseButton.Left);
            porClique.MouseDown(ponto, MouseButton.Left);
            // O segundo toque já dispara o duplo clique e a janela fecha (não há segundo MouseUp).
            AuxiliarDeInterface.Assentar();
            Assert.Equal(3L, modeloDoClique.Escolhido!.Id);
            Assert.False(porClique.IsVisible);
            janela.Close();
        });
    }

    // ---- produto ----

    [Fact]
    public async Task A_pesquisa_de_produto_mostra_id_nome_sku_unidade_e_preco_da_tabela_e_deixa_os_inativos_de_fora()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            using var todos = Produto(ambiente);
            await todos.AguardarBuscaAsync();
            Assert.Equal("Pesquisar produto", todos.Titulo);
            Assert.Equal([1L, 2L, 3L, 4L], Ids(todos));

            var cafe = todos.Resultados.OfType<LinhaDoProdutoDaAba>().Single(linha => linha.Id == 1);
            Assert.Equal(("Café Torrado 500 g", "CAF-500", "UN", "100,00"), (cafe.Nome, cafe.Sku, cafe.Unidade, cafe.PrecoTexto));

            // Sem preço na região Interior (só o café e o arroz têm), e um produto desativado sai da lista.
            using var interior = Produto(ambiente, regiaoId: 2);
            await interior.AguardarBuscaAsync();
            Assert.Equal("Sem preço", interior.Resultados.OfType<LinhaDoProdutoDaAba>().Single(linha => linha.Id == 2).PrecoTexto);
            ambiente.Servidor.Alterar(Entidades.Produtos, 4, Cenario.Base.AddHours(2), ativo: false);
            await ambiente.Cadastros.Agendamento.SincronizarAgoraAsync();
            using var semInativo = Produto(ambiente);
            await semInativo.AguardarBuscaAsync();
            Assert.Equal([1L, 2L, 3L], Ids(semInativo));
            janela.Close();
        });
    }

    [Theory]
    [InlineData("acucar", 2L)]
    [InlineData("ARR-5KG", 3L)]
    [InlineData("7891000100103", 1L)]
    public async Task A_pesquisa_de_produto_acha_por_nome_sku_ou_codigo_de_barras_e_o_texto_inicial_ja_vem_buscado(string texto, long esperado)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            using var modelo = Produto(ambiente, texto);
            await modelo.AguardarBuscaAsync();

            Assert.Equal(texto, modelo.Texto);
            Assert.Equal([esperado], Ids(modelo));
            janela.Close();
        });
    }

    [Fact]
    public async Task A_pesquisa_de_produto_sem_resultado_diz_nenhum_produto_e_selecionar_devolve_a_linha_com_o_preco()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            using var modelo = Produto(ambiente, "zzz");
            await modelo.AguardarBuscaAsync();
            Assert.True(modelo.MostrarNenhum);
            Assert.Equal("Nenhum produto encontrado para \"zzz\".", modelo.TextoDeNenhum);
            Assert.False(modelo.PodeCadastrar);

            modelo.Texto = "feijao";
            await modelo.AguardarBuscaAsync();
            modelo.Selecionado = modelo.Resultados.Single();
            modelo.SelecionarCommand.Execute(null);

            Assert.Equal(("Feijão Carioca 1 kg", "9,50"), (modelo.Escolhido!.Nome, modelo.Escolhido.PrecoTexto));
            janela.Close();
        });
    }

    [Fact]
    public async Task A_janela_de_produto_usa_o_mesmo_componente_com_a_linha_do_produto_e_Esc_cancela()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var modelo = Produto(ambiente);
            var pesquisa = new JanelaDePesquisa(modelo);
            pesquisa.Show();
            await modelo.AguardarBuscaAsync();
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Pesquisar produto", pesquisa.Title);
            Assert.Equal(4, pesquisa.Achar<ListBox>("ListaDaPesquisa").ItemCount);
            Assert.False(pesquisa.Achar<Button>("BotaoCadastrarClienteNaPesquisa").IsEffectivelyVisible);
            var textos = pesquisa.Achar<ListBox>("ListaDaPesquisa").GetVisualDescendantsOfType<TextBlock>().Select(texto => texto.Text).ToList();
            Assert.Contains("Café Torrado 500 g", textos);
            Assert.Contains("CAF-500", textos);
            Assert.Contains("100,00", textos);

            pesquisa.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            AuxiliarDeInterface.Assentar();
            Assert.False(pesquisa.IsVisible);
            Assert.Null(modelo.Escolhido);
            janela.Close();
        });
    }
}

/// <summary>Atalho para achar os descendentes visuais de um tipo.</summary>
internal static class DescendentesVisuais
{
    public static IEnumerable<T> GetVisualDescendantsOfType<T>(this Avalonia.Visual raiz)
        where T : class =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(raiz).OfType<T>();
}
