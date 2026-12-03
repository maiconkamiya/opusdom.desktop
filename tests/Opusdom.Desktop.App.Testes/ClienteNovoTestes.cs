using System;
using System.Linq;
using System.Net;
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
/// Cadastrar cliente na pesquisa do pedido (A7): o botão e o estado vazio, o formulário em três abas, o cliente novo escolhido no pedido, a tela Clientes
/// com o selo Pendente, corrigir e excluir, o "Sair" com cliente pendente e o fluxo offline até o servidor.
/// </summary>
public sealed class ClienteNovoTestes
{
    private static AcaoDoServidor.Responder Responder(HttpStatusCode status, string json) => new(status, json);

    private static async Task<EditorDoPedidoViewModel> NovoPedidoAsync(JanelaPrincipal janela, InicialViewModel inicial)
    {
        janela.Achar<Button>("BotaoNovoPedido").Command!.Execute(null);
        AuxiliarDeInterface.Assentar();
        var editor = Assert.IsType<EditorDoPedidoViewModel>(inicial.Pedidos.Editor);
        await editor.AguardarAsync();

        return editor;
    }

    /// <summary>
    /// Abre o diálogo "Pesquisar cliente" pelo editor, mostra-o numa janela de verdade, digita o texto e roda <paramref name="aoDigitar"/> (que confere a janela e,
    /// se quiser, aciona "Cadastrar cliente"); depois fecha a janela. Sem escolher ninguém, o diálogo termina cancelado.
    /// </summary>
    private static async Task NaPesquisaDeClienteAsync(AmbienteDeApp ambiente, EditorDoPedidoViewModel editor, string digitado, Func<JanelaDePesquisa, PesquisaDePessoaViewModel, Task> aoDigitar)
    {
        ambiente.Dialogos.AoPesquisarPessoa = async modelo =>
        {
            var janelaDePesquisa = new JanelaDePesquisa(modelo);
            janelaDePesquisa.Show();
            modelo.Texto = digitado;
            await modelo.AguardarBuscaAsync();
            AuxiliarDeInterface.Assentar();
            await aoDigitar(janelaDePesquisa, modelo);
            janelaDePesquisa.Close();
        };
        await editor.EscolherClienteCommand.ExecuteAsync(null);
        await editor.AguardarAsync();
        AuxiliarDeInterface.Assentar();
    }

    /// <summary>A pessoa abre "Pesquisar cliente", digita o texto e aciona "Cadastrar cliente" (o formulário responde como <c>AoAbrirFormularioDeCliente</c> mandar).</summary>
    private static Task CadastrarPelaPesquisaAsync(AmbienteDeApp ambiente, EditorDoPedidoViewModel editor, string digitado) =>
        NaPesquisaDeClienteAsync(ambiente, editor, digitado, async (_, modelo) => await modelo.CadastrarCommand.ExecuteAsync(null));

    /// <summary>Preenche o formulário como o vendedor faria (os padrões já vêm escolhidos) e cadastra.</summary>
    private static void Cadastrar(CadastroDoClienteViewModel formulario, string documento = ClientesDeTeste.CpfNovo, string nome = "Maria das Dores Lima")
    {
        formulario.Documento = documento;
        formulario.Nome = nome;
        formulario.Telefone = "(92) 99999-0000";
        formulario.Cep = "69010-000";
        formulario.Logradouro = "Rua das Palmeiras";
        formulario.Numero = "10";
        formulario.Bairro = "Centro";
        formulario.Cidade = "Manaus";
        formulario.Uf = "AM";
        formulario.Cadastrar();
    }

    // ---- a pesquisa do pedido ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task O_botao_cadastrar_cliente_so_aparece_com_a_permissao_de_gerenciar_clientes(bool comPermissao)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: comPermissao);
            var editor = await NovoPedidoAsync(janela, inicial);

            await NaPesquisaDeClienteAsync(ambiente, editor, string.Empty, (pesquisa, _) =>
            {
                Assert.Equal(comPermissao, pesquisa.Achar<Button>("BotaoCadastrarClienteNaPesquisa").IsEffectivelyVisible);

                return Task.CompletedTask;
            });

            janela.Close();
        });
    }

    [Fact]
    public async Task Sem_resultado_a_pesquisa_oferece_cadastrar_o_cliente_com_o_texto_digitado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);
            var editor = await NovoPedidoAsync(janela, inicial);

            await NaPesquisaDeClienteAsync(ambiente, editor, "Zélia Inexistente", async (pesquisa, modelo) =>
            {
                Assert.True(pesquisa.Achar<TextBlock>("TextoDeNenhumNaPesquisa").IsEffectivelyVisible);
                Assert.Equal("Nenhum cadastro encontrado para \"Zélia Inexistente\".", pesquisa.Achar<TextBlock>("TextoDeNenhumNaPesquisa").Text);
                Assert.True(pesquisa.Achar<Button>("BotaoCadastrarClienteNaPesquisa").IsEffectivelyVisible);

                // Com resultado, o estado vazio some.
                modelo.Texto = "Mercearia";
                await modelo.AguardarBuscaAsync();
                AuxiliarDeInterface.Assentar();
                Assert.False(pesquisa.Achar<TextBlock>("TextoDeNenhumNaPesquisa").IsEffectivelyVisible);
            });

            janela.Close();
        });
    }

    [Fact]
    public async Task Sem_a_permissao_o_estado_vazio_nao_oferece_cadastrar()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var editor = await NovoPedidoAsync(janela, inicial);

            await NaPesquisaDeClienteAsync(ambiente, editor, "Zélia Inexistente", async (pesquisa, modelo) =>
            {
                Assert.Equal("Nenhum cadastro encontrado para \"Zélia Inexistente\".", pesquisa.Achar<TextBlock>("TextoDeNenhumNaPesquisa").Text);
                Assert.False(pesquisa.Achar<Button>("BotaoCadastrarClienteNaPesquisa").IsEffectivelyVisible);
                Assert.False(modelo.PodeCadastrar);

                await modelo.CadastrarCommand.ExecuteAsync(null);
            });

            Assert.Equal(0, ambiente.Dialogos.AberturasDoFormularioDeCliente);

            janela.Close();
        });
    }

    [Theory]
    [InlineData("529.982.247-25", true, "52998224725", "")]
    [InlineData("11.222.333/0001-81", false, "11222333000181", "")]
    [InlineData("12.ABC.345/01DE-35", false, "12ABC34501DE35", "")]
    [InlineData("Maria Souza", true, "", "Maria Souza")]
    [InlineData("12345", true, "", "12345")]
    public async Task O_texto_digitado_vira_o_documento_e_o_tipo_ou_o_nome(string digitado, bool pessoaFisica, string documento, string nome)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);
            var editor = await NovoPedidoAsync(janela, inicial);
            await CadastrarPelaPesquisaAsync(ambiente, editor, digitado);

            var formulario = ambiente.Dialogos.UltimoFormularioDeCliente!;
            Assert.Equal(pessoaFisica, formulario.PessoaFisica);
            Assert.Equal(documento, formulario.Documento);
            Assert.Equal(nome, formulario.Nome);
            Assert.Empty(ambiente.Cadastros.ClientesPendentes.Listar());

            janela.Close();
        });
    }

    // ---- o formulário ----

    [Fact]
    public async Task O_formulario_tem_tres_abas_traz_os_padroes_e_o_tipo_filtra_o_plano()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Clientes.Padroes = (1, 2, 2);
            await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);

            var formulario = new CadastroDoClienteViewModel(ambiente.Cadastros.ClientesPendentes, ambiente.Cadastros.Catalogo);
            var janela = new JanelaDeCadastroDeCliente(formulario);
            janela.Show();
            AuxiliarDeInterface.Assentar();

            var abas = janela.Achar<TabControl>("AbasDoCadastroDeCliente").Items.OfType<TabItem>().Select(aba => aba.Header?.ToString() ?? string.Empty).ToArray();
            Assert.Equal(["Identificação", "Contato e endereço", "Configurações"], abas);
            Assert.Equal("Cadastrar cliente", janela.Achar<TextBlock>("TituloDoCadastroDeCliente").Text);
            Assert.Equal("Cadastrar", janela.Achar<Button>("BotaoCadastrarCliente").Content);
            Assert.Equal("Cancelar", janela.Achar<Button>("BotaoCancelarCadastroDeCliente").Content);

            // Os padrões do servidor já vêm escolhidos.
            Assert.Equal(1, formulario.RegiaoSelecionada?.Id);
            Assert.Equal(2, formulario.TipoSelecionado?.Id);
            Assert.Equal(2, formulario.PlanoSelecionado?.Id);
            formulario.AbaSelecionada = 2;
            AuxiliarDeInterface.Assentar();
            Assert.Equal(2, ((OpcaoDeFiltro)janela.Achar<ComboBox>("SeletorDePlanoDoCliente").SelectedItem!).Id);

            // Trocar o tipo por um que não aceita o plano limpa o plano.
            formulario.TipoSelecionado = formulario.TiposDeCobranca.First(opcao => opcao.Id == 1);
            AuxiliarDeInterface.Assentar();
            Assert.Null(formulario.PlanoSelecionado?.Id);
            Assert.DoesNotContain(formulario.Planos, plano => plano.Id == 2);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sem_padroes_os_campos_da_configuracao_abrem_vazios()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);

            var formulario = new CadastroDoClienteViewModel(ambiente.Cadastros.ClientesPendentes, ambiente.Cadastros.Catalogo);

            Assert.Null(formulario.RegiaoSelecionada);
            Assert.Null(formulario.TipoSelecionado?.Id);
            Assert.Null(formulario.PlanoSelecionado?.Id);
        });
    }

    [Fact]
    public async Task O_erro_aparece_no_campo_e_no_resumo_e_leva_a_aba_e_ao_campo_do_problema()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Clientes.Padroes = (1, 1, 1);
            await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);
            var formulario = new CadastroDoClienteViewModel(ambiente.Cadastros.ClientesPendentes, ambiente.Cadastros.Catalogo);
            var janela = new JanelaDeCadastroDeCliente(formulario);
            janela.Show();
            AuxiliarDeInterface.Assentar();
            var focos = new System.Collections.Generic.List<string>();
            formulario.FocoSolicitado += focos.Add;

            // Documento inválido: a aba Identificação, o campo do documento.
            formulario.AbaSelecionada = 1;
            formulario.Nome = "Maria das Dores Lima";
            formulario.Documento = "123";
            formulario.Telefone = "123";
            janela.Achar<Button>("BotaoCadastrarCliente").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal(0, formulario.AbaSelecionada);
            Assert.True(formulario.TemProblemas);
            Assert.NotEqual(string.Empty, formulario.ErroDocumento);
            Assert.Equal(CamposDoClienteNovo.Documento, focos[^1]);
            Assert.True(janela.Achar<Border>("ResumoDeProblemasDoCliente").IsEffectivelyVisible);
            Assert.Equal(formulario.TextoDoResumoDeProblemas, janela.Achar<TextBlock>("TextoDoResumoDeProblemasDoCliente").Text);
            Assert.Equal(formulario.ErroDocumento, janela.Achar<TextBlock>("ErroDocumentoDoCliente").Text);
            Assert.Empty(ambiente.Cadastros.ClientesPendentes.Listar());

            // Corrigido o documento, sobra o telefone: a aba Contato e endereço.
            formulario.Documento = ClientesDeTeste.CpfNovo;
            formulario.Cadastrar();
            AuxiliarDeInterface.Assentar();

            Assert.Equal(1, formulario.AbaSelecionada);
            Assert.Equal(CamposDoClienteNovo.Telefone, focos[^1]);
            Assert.NotEqual(string.Empty, formulario.ErroTelefone);

            // Clicar no problema da lista também leva ao campo.
            formulario.AbaSelecionada = 0;
            formulario.IrParaProblemaCommand.Execute(CamposDoClienteNovo.Telefone);
            Assert.Equal(1, formulario.AbaSelecionada);

            janela.Close();
        });
    }

    [Fact]
    public async Task Esc_cancela_o_formulario_e_Enter_nao_cadastra()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);
            var formulario = new CadastroDoClienteViewModel(ambiente.Cadastros.ClientesPendentes, ambiente.Cadastros.Catalogo);
            var janela = new JanelaDeCadastroDeCliente(formulario);
            janela.Show();
            AuxiliarDeInterface.Assentar();
            formulario.Documento = ClientesDeTeste.CpfNovo;
            formulario.Nome = "Maria das Dores Lima";

            janela.Achar<TextBox>("CampoNomeDoCliente").Focus();
            janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            AuxiliarDeInterface.Assentar();

            Assert.Null(formulario.Resultado);
            Assert.Empty(ambiente.Cadastros.ClientesPendentes.Listar());

            janela.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            AuxiliarDeInterface.Assentar();

            Assert.Equal(DesfechoDoFormularioDeCliente.Cancelado, formulario.Resultado!.Desfecho);
            Assert.Empty(ambiente.Cadastros.ClientesPendentes.Listar());

            janela.Close();
        });
    }

    [Fact]
    public async Task Documento_que_ja_existe_oferece_usar_este_cliente()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Clientes.Padroes = (1, 1, 1);
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);
            var editor = await NovoPedidoAsync(janela, inicial);
            var existente = ambiente.Cadastros.Catalogo.BuscarClientes("11444777000161", null, 5).Single();
            ambiente.Dialogos.AoAbrirFormularioDeCliente = formulario =>
            {
                formulario.PessoaFisica = false;
                Cadastrar(formulario, documento: "11444777000161", nome: "Outro Nome");
                Assert.True(formulario.TemClienteExistente);
                Assert.Contains(existente.Nome, formulario.TextoDoClienteExistente, StringComparison.Ordinal);
                Assert.Equal(0, formulario.AbaSelecionada);
                formulario.UsarClienteExistenteCommand.Execute(null);
            };
            await CadastrarPelaPesquisaAsync(ambiente, editor, "zzz sem resultado");

            // Nenhum cliente novo: o pedido ficou com o cadastro que já existia.
            Assert.Empty(ambiente.Cadastros.ClientesPendentes.Listar());
            Assert.Equal(existente.Nome, janela.Achar<TextBlock>("NomeDoClienteDoPedido").Text);
            Assert.Equal(string.Empty, editor.AvisoDoClienteNovo);

            janela.Close();
        });
    }

    // ---- o cliente novo no pedido ----

    [Fact]
    public async Task O_cliente_novo_fica_escolhido_no_pedido_com_a_faixa_e_os_padroes_dele()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Clientes.Padroes = (1, 1, 1);
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);
            var editor = await NovoPedidoAsync(janela, inicial);
            ambiente.Dialogos.AoAbrirFormularioDeCliente = formulario => Cadastrar(formulario, nome: "Maria das Dores Lima");
            await CadastrarPelaPesquisaAsync(ambiente, editor, "Maria das Dores");

            Assert.Equal(1, ambiente.Dialogos.AberturasDoFormularioDeCliente);
            Assert.Equal("Maria das Dores Lima", janela.Achar<TextBlock>("NomeDoClienteDoPedido").Text);
            Assert.Equal("Cliente novo. Será cadastrado no servidor antes do envio do pedido.", janela.Achar<TextBlock>("AvisoDoClienteNovoDoPedido").Text);
            Assert.True(janela.Achar<TextBlock>("AvisoDoClienteNovoDoPedido").IsEffectivelyVisible);
            Assert.Equal("Capital", editor.RegiaoSelecionada!.Nome);
            Assert.NotNull(editor.EnderecoSelecionado);

            var pendente = Assert.Single(ambiente.Cadastros.ClientesPendentes.Listar());
            await editor.SalvarAgoraAsync(forcar: true);
            Assert.Equal(pendente.IdLocal, ambiente.Pedidos.Repositorio.Obter(editor.Id)!.ClienteId);
            Assert.True(pendente.IdLocal < 0);

            janela.Close();
        });
    }

    [Fact]
    public async Task Cancelar_o_formulario_nao_cadastra_nem_escolhe_cliente()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);
            var editor = await NovoPedidoAsync(janela, inicial);
            var fechou = false;
            await NaPesquisaDeClienteAsync(ambiente, editor, "Maria", async (_, modelo) =>
            {
                modelo.FecharSolicitado += () => fechou = true;
                await modelo.CadastrarCommand.ExecuteAsync(null);

                // O formulário cancelado deixa a pesquisa aberta, sem cliente escolhido.
                Assert.False(fechou);
                Assert.Null(modelo.Escolhido);
            });

            Assert.Equal(1, ambiente.Dialogos.AberturasDoFormularioDeCliente);
            Assert.Equal("Nenhum cliente escolhido", janela.Achar<TextBlock>("NomeDoClienteDoPedido").Text);
            Assert.Empty(ambiente.Cadastros.ClientesPendentes.Listar());

            janela.Close();
        });
    }

    // ---- a tela Clientes ----

    private static async Task<(JanelaPrincipal Janela, InicialViewModel Inicial)> AbrirEmClientesAsync(AmbienteDeApp ambiente)
    {
        var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);
        inicial.IrParaClientes();
        await inicial.Clientes.AguardarBuscaAsync();
        AuxiliarDeInterface.Assentar();

        return (janela, inicial);
    }

    private static async Task AtualizarClientesAsync(InicialViewModel inicial)
    {
        AuxiliarDeInterface.Assentar();
        await inicial.Clientes.AguardarBuscaAsync();
        AuxiliarDeInterface.Assentar();
    }

    [Fact]
    public async Task A_tela_Clientes_mostra_o_cliente_pendente_no_topo_com_o_selo_e_o_filtro_Pendentes()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmClientesAsync(ambiente);
            var criado = ambiente.Cadastros.ClientesPendentes.Criar(ClientesDeTeste.Valido(nome: "Zuleica Nova"));
            Assert.True(criado.Gravou);
            await AtualizarClientesAsync(inicial);

            // Ordem alfabética colocaria "Zuleica" no fim: o pendente vem primeiro.
            Assert.Equal("Zuleica Nova", inicial.Clientes.Resultados[0].Titulo);
            Assert.Equal("Pendente", inicial.Clientes.Resultados[0].TextoDaSituacao);
            Assert.Equal(6, inicial.Clientes.Resultados.Count);
            Assert.True(janela.Achar<CheckBox>("FiltroDeClientesPendentes").IsEffectivelyVisible);

            inicial.Clientes.Selecionado = inicial.Clientes.Resultados[0];
            AuxiliarDeInterface.Assentar();
            Assert.True(janela.Achar<Border>("PainelDoClientePendente").IsEffectivelyVisible);
            Assert.Equal("Pendente", janela.Achar<TextBlock>("SituacaoDoClientePendente").Text);
            Assert.True(janela.Achar<Button>("BotaoCorrigirCliente").IsEffectivelyVisible);
            Assert.True(janela.Achar<Button>("BotaoExcluirCliente").IsEffectivelyVisible);

            // O filtro "Pendentes" deixa só ele.
            inicial.Clientes.ApenasPendentes = true;
            await AtualizarClientesAsync(inicial);
            Assert.Equal(["Zuleica Nova"], inicial.Clientes.Resultados.Select(item => item.Titulo).ToArray());
            Assert.Equal("1 cliente", janela.Achar<TextBlock>("TextoDoTotalDeClientes").Text);

            // Um cliente que veio do servidor não tem selo nem botões de correção.
            inicial.Clientes.ApenasPendentes = false;
            await AtualizarClientesAsync(inicial);
            inicial.Clientes.Selecionado = inicial.Clientes.Resultados.First(item => !item.TemSituacao);
            AuxiliarDeInterface.Assentar();
            Assert.False(janela.Achar<Border>("PainelDoClientePendente").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_cliente_recusado_mostra_o_motivo_e_pode_ser_aberto_e_corrigido()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmClientesAsync(ambiente);
            ambiente.Clientes.Padrao = Responder((HttpStatusCode)422, """{"message":"Dados inválidos.","errors":{"nome":["O nome informado não é aceito."]}}""");
            var criado = ambiente.Cadastros.ClientesPendentes.Criar(ClientesDeTeste.Valido(nome: "Zuleica Nova"));
            ambiente.Monitor.RegistrarResultado(alcancou: true);
            await ambiente.AguardarCiclosAsync();
            await AtualizarClientesAsync(inicial);

            var item = inicial.Clientes.Resultados[0];
            Assert.Equal("Recusado", item.TextoDaSituacao);
            inicial.Clientes.Selecionado = item;
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Recusado", janela.Achar<TextBlock>("SituacaoDoClientePendente").Text);
            Assert.True(janela.Achar<TextBlock>("MotivoDaRecusaDoCliente").IsEffectivelyVisible);
            Assert.Contains("O nome informado não é aceito.", janela.Achar<TextBlock>("MotivoDaRecusaDoCliente").Text, StringComparison.Ordinal);

            // Abrir para corrigir: o formulário vem com os dados e o motivo; salvar devolve o cliente à fila.
            ambiente.Clientes.Padrao = null;
            ambiente.Dialogos.AoAbrirFormularioDeCliente = formulario =>
            {
                Assert.Equal("Corrigir cadastro do cliente", formulario.Titulo);
                Assert.Equal("Zuleica Nova", formulario.Nome);
                Assert.True(formulario.TemMotivoDaRecusa);
                formulario.Nome = "Zuleica Nova Corrigida";
                formulario.Cadastrar();
            };
            await inicial.Clientes.CorrigirSelecionadoCommand.ExecuteAsync(null);
            await AtualizarClientesAsync(inicial);

            var depois = ambiente.Cadastros.ClientesPendentes.ObterPorIdLocal(criado.IdLocal)!;
            Assert.Equal("Zuleica Nova Corrigida", depois.Dados.Nome);
            Assert.Equal(SituacaoDoClientePendente.Pendente, depois.Situacao);

            janela.Close();
        });
    }

    [Fact]
    public async Task Excluir_o_cliente_pendente_so_funciona_sem_pedido_usando_o_cliente()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmClientesAsync(ambiente);
            var criado = ambiente.Cadastros.ClientesPendentes.Criar(ClientesDeTeste.Valido(nome: "Zuleica Nova"));
            var pedido = PedidosTestes.GravarPedidoValido(ambiente, aberto => aberto with { ClienteId = criado.IdLocal, ClienteEnderecoId = null });
            await AtualizarClientesAsync(inicial);
            inicial.Clientes.Selecionado = inicial.Clientes.Resultados[0];
            ambiente.Dialogos.RespostaDaConfirmacao = true;

            await inicial.Clientes.ExcluirSelecionadoCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Excluir o cadastro de Zuleica Nova? Ele ainda não foi enviado ao servidor.", ambiente.Dialogos.Confirmacoes[0].Mensagem);
            Assert.StartsWith("Este cliente está em 1 pedido deste computador.", inicial.Clientes.MensagemDaAcao, StringComparison.Ordinal);
            Assert.True(janela.Achar<TextBlock>("MensagemDaAcaoDoCliente").IsEffectivelyVisible);
            Assert.NotNull(ambiente.Cadastros.ClientesPendentes.ObterPorIdLocal(criado.IdLocal));

            // Sem o pedido, exclui.
            ambiente.Pedidos.Repositorio.Excluir(pedido.Id);
            await inicial.Clientes.ExcluirSelecionadoCommand.ExecuteAsync(null);
            await AtualizarClientesAsync(inicial);

            Assert.Null(ambiente.Cadastros.ClientesPendentes.ObterPorIdLocal(criado.IdLocal));
            Assert.DoesNotContain(inicial.Clientes.Resultados, item => item.Titulo == "Zuleica Nova");

            janela.Close();
        });
    }

    [Fact]
    public async Task Excluir_pede_confirmacao_e_cancelar_nao_exclui()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirEmClientesAsync(ambiente);
            var criado = ambiente.Cadastros.ClientesPendentes.Criar(ClientesDeTeste.Valido(nome: "Zuleica Nova"));
            await AtualizarClientesAsync(inicial);
            inicial.Clientes.Selecionado = inicial.Clientes.Resultados[0];
            ambiente.Dialogos.RespostaDaConfirmacao = false;

            await inicial.Clientes.ExcluirSelecionadoCommand.ExecuteAsync(null);

            Assert.Single(ambiente.Dialogos.Confirmacoes);
            Assert.NotNull(ambiente.Cadastros.ClientesPendentes.ObterPorIdLocal(criado.IdLocal));

            janela.Close();
        });
    }

    // ---- o "Sair" ----

    [Fact]
    public async Task Sair_sem_conexao_avisa_que_o_cliente_pendente_sera_apagado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);
            ambiente.Cadastros.ClientesPendentes.Criar(ClientesDeTeste.Valido());
            ambiente.Dialogos.RespostaDaConfirmacao = false;

            await inicial.SairCommand.ExecuteAsync(null);

            var confirmacao = Assert.Single(ambiente.Dialogos.Confirmacoes);
            Assert.Equal("Há 1 cliente que ainda não foi cadastrado no servidor. Sair apaga esse cliente deste computador. Continuar?", confirmacao.Mensagem);
            Assert.NotNull(ambiente.Nucleo.Sessao.SessaoAtual);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sair_com_conexao_e_cliente_na_fila_oferece_enviar_agora_e_sair()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comConexao: true, comPermissaoDeClientes: true);
            ambiente.Clientes.Padrao = Responder(HttpStatusCode.ServiceUnavailable, "{}");
            ambiente.Cadastros.ClientesPendentes.Criar(ClientesDeTeste.Valido());
            await ambiente.AguardarCiclosAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal(1, inicial.Envio.ClientesNaFila);
            Assert.Equal("1 cliente na fila", janela.Achar<TextBlock>("TextoDaFilaDeEnvio").Text);

            await inicial.SairCommand.ExecuteAsync(null);

            var escolha = Assert.Single(ambiente.Dialogos.Escolhas);
            Assert.Equal(
                "Há 1 cliente na fila de envio. \"Enviar agora e sair\" leva os clientes e os pedidos ao servidor antes de sair. Há 1 cliente que ainda não foi cadastrado no servidor. Sair apaga esse cliente deste computador.",
                escolha.Mensagem);
            Assert.NotNull(ambiente.Nucleo.Sessao.SessaoAtual);

            janela.Close();
        });
    }

    [Fact]
    public void O_texto_da_fila_conta_clientes_e_pedidos()
    {
        Assert.Equal("2 pedidos na fila", EnvioViewModel.TextoDaFila(2, 0));
        Assert.Equal("1 cliente na fila", EnvioViewModel.TextoDaFila(0, 1));
        Assert.Equal("1 cliente e 3 pedidos na fila", EnvioViewModel.TextoDaFila(3, 1));
        Assert.Equal("2 clientes e 1 pedido na fila", EnvioViewModel.TextoDaFila(1, 2));
    }

    // ---- ponta a ponta ----

    [Fact]
    public async Task Offline_cadastra_o_cliente_monta_e_fecha_o_pedido_e_ao_voltar_a_conexao_envia_cliente_e_pedido_com_o_id_real()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Clientes.Padroes = (1, 1, 1);
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comConexao: false, comPermissaoDeClientes: true);
            var editor = await NovoPedidoAsync(janela, inicial);
            editor.EmpresaSelecionada = editor.Empresas.First(opcao => opcao.Id == 1);

            // Cadastra o cliente pela pesquisa, sem internet.
            ambiente.Dialogos.AoAbrirFormularioDeCliente = formulario => Cadastrar(formulario, nome: "Maria das Dores Lima");
            await CadastrarPelaPesquisaAsync(ambiente, editor, "Maria das Dores");
            Assert.Equal("Cliente novo. Será cadastrado no servidor antes do envio do pedido.", editor.AvisoDoClienteNovo);

            // Monta o pedido com um item e fecha.
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            await PedidosTestes.AdicionarProdutoPelaEntradaAsync(editor, 1);
            await editor.FecharPedidoCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Na fila", editor.SituacaoTexto);
            Assert.Empty(ambiente.Clientes.Recebidas);
            Assert.Empty(ambiente.ServidorDePedidos.Recebidas);
            Assert.Equal("1 cliente e 1 pedido na fila", inicial.Envio.TextoDoCabecalho);

            // A conexão volta: primeiro o cliente, depois o pedido, já com o id que o servidor deu.
            ambiente.Monitor.RegistrarResultado(alcancou: true);
            await ambiente.AguardarCiclosAsync();
            await EnvioTestes.AssentarAsync(inicial);

            Assert.Equal(1, ambiente.Clientes.Criados);
            var clienteNoServidor = ambiente.Clientes.Clientes.Single(cliente => cliente.Corpo is not null);
            var pedidoNoServidor = Assert.Single(ambiente.ServidorDePedidos.Pedidos);
            Assert.Equal(clienteNoServidor.Id, pedidoNoServidor.Corpo["cliente_id"]!.GetValue<long>());
            Assert.Equal("Enviado", editor.SituacaoTexto);
            Assert.Equal("Cadastrado no servidor.", editor.AvisoDoClienteNovo);
            Assert.Equal("Maria das Dores Lima", editor.ClienteNome);
            Assert.Equal(0, inicial.Envio.ClientesNaFila);
            Assert.Equal(clienteNoServidor.Id, ambiente.Pedidos.Repositorio.Obter(editor.Id)!.ClienteId);

            janela.Close();
        });
    }

    [Fact]
    public async Task Com_o_rascunho_aberto_o_cliente_promovido_troca_o_id_e_o_salvamento_nao_devolve_o_id_local()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Clientes.Padroes = (1, 1, 1);
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comConexao: false, comPermissaoDeClientes: true);
            var editor = await NovoPedidoAsync(janela, inicial);
            ambiente.Dialogos.AoAbrirFormularioDeCliente = formulario => Cadastrar(formulario, nome: "Maria das Dores Lima");
            await CadastrarPelaPesquisaAsync(ambiente, editor, "Maria das Dores");
            await editor.SalvarAgoraAsync(forcar: true);
            var idLocal = ambiente.Pedidos.Repositorio.Obter(editor.Id)!.ClienteId!.Value;
            Assert.True(idLocal < 0);

            // O servidor aceita o cliente enquanto o rascunho continua aberto.
            ambiente.Monitor.RegistrarResultado(alcancou: true);
            await ambiente.AguardarCiclosAsync();
            await EnvioTestes.AssentarAsync(inicial);
            await editor.AguardarAsync();
            var idReal = ambiente.Clientes.Clientes.Single(cliente => cliente.Corpo is not null).Id;

            Assert.Equal("Cadastrado no servidor.", editor.AvisoDoClienteNovo);
            Assert.Equal(idReal, ambiente.Pedidos.Repositorio.Obter(editor.Id)!.ClienteId);

            // Salvar de novo, com o editor ainda no estado de antes da promoção, não pode devolver o id local ao pedido.
            editor.ObservacaoTexto = "Entregar de manhã";
            await editor.SalvarAgoraAsync(forcar: true);
            var salvo = ambiente.Pedidos.Repositorio.Obter(editor.Id)!;
            Assert.Equal(idReal, salvo.ClienteId);
            Assert.Equal("Entregar de manhã", salvo.Observacao);
            Assert.Equal("Maria das Dores Lima", editor.ClienteNome);

            janela.Close();
        });
    }

    [Fact]
    public async Task Cliente_recusado_deixa_o_pedido_na_fila_com_o_texto_aguardando_o_cadastro()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Clientes.Padroes = (1, 1, 1);
            ambiente.Clientes.Padrao = Responder((HttpStatusCode)422, """{"message":"Dados inválidos.","errors":{"nome":["O nome informado não é aceito."]}}""");
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comConexao: false, comPermissaoDeClientes: true);
            var criado = ambiente.Cadastros.ClientesPendentes.Criar(ClientesDeTeste.Valido());
            var pedido = PedidosTestes.GravarPedidoValido(ambiente, aberto => aberto with { ClienteId = criado.IdLocal, ClienteEnderecoId = null });
            ambiente.Pedidos.Repositorio.Fechar(pedido.Id);
            ambiente.Monitor.RegistrarResultado(alcancou: true);
            await ambiente.AguardarCiclosAsync();
            await EnvioTestes.AssentarAsync(inicial);

            Assert.Empty(ambiente.ServidorDePedidos.Recebidas);
            Assert.EndsWith("Aguardando o cadastro do cliente", inicial.Pedidos.Resultados.Single(linha => linha.Id == pedido.Id).SituacaoTexto, StringComparison.Ordinal);
            Assert.Equal("O servidor recusou o cadastro de 1 cliente. Abra Clientes e corrija o cadastro.", inicial.Envio.MensagemDoEnvio);

            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
            Assert.StartsWith("Aguardando o cadastro do cliente.", editor.TextoDoUltimoErroDoEnvio, StringComparison.Ordinal);

            janela.Close();
        });
    }
}
