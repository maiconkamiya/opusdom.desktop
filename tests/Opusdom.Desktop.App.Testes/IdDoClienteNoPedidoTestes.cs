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
using Opusdom.Desktop.Core.Testes;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>
/// O campo "ID do cliente" do cabeçalho do pedido (A11), no mesmo desenho do "ID do produto": só dígitos (até 9) busca o cliente pelo id; CPF, CNPJ, razão
/// social ou qualquer outro texto abre o diálogo "Pesquisar cliente" já com o que foi digitado. Os view models rodam sem tela; a interface roda no
/// Avalonia headless (Enter, Tab e F2 no campo, foco depois da escolha).
/// </summary>
public sealed class IdDoClienteNoPedidoTestes
{
    private const string NenhumClienteEscolhido = "Nenhum cliente escolhido";

    /// <summary>Abre um pedido novo, sem cliente, com a Matriz escolhida (só ela aceita o Boleto do cliente 1).</summary>
    private static async Task<(JanelaPrincipal Janela, InicialViewModel Inicial, EditorDoPedidoViewModel Editor, List<string> Focos)> AbrirPedidoNovoAsync(AmbienteDeApp ambiente, bool comConexao = false, bool comPermissaoDeClientes = false, Func<Task>? preparar = null)
    {
        var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comConexao, comPermissaoDeClientes);
        if (preparar is not null)
        {
            await preparar();
        }

        janela.Achar<Button>("BotaoNovoPedido").Command!.Execute(null);
        AuxiliarDeInterface.Assentar();
        var editor = Assert.IsType<EditorDoPedidoViewModel>(inicial.Pedidos.Editor);
        await editor.AguardarAsync();
        editor.EmpresaSelecionada = editor.Empresas.First(opcao => opcao.Id == 1);
        var focos = new List<string>();
        editor.FocoSolicitado += focos.Add;

        return (janela, inicial, editor, focos);
    }

    private static async Task ConfirmarAsync(EditorDoPedidoViewModel editor, string texto)
    {
        editor.IdDoClienteTexto = texto;
        await editor.ConfirmarClienteDoCampoCommand.ExecuteAsync(null);
        await editor.AguardarAsync();
        AuxiliarDeInterface.Assentar();
    }

    private static string? NomeDoFoco(JanelaPrincipal janela) => (TopLevel.GetTopLevel(janela)!.FocusManager!.GetFocusedElement() as Control)?.Name;

    private static long[] Ids(PesquisaDePessoaViewModel modelo) => [.. modelo.Resultados.OfType<ItemDeCliente>().Select(item => item.Id)];

    // ---- o ID ----

    [Theory]
    [InlineData("1")]
    [InlineData("000000001")]
    [InlineData("  1  ")]
    public async Task ID_de_cliente_ativo_faz_dele_o_cliente_do_pedido_com_os_padroes_mostra_nome_e_documento_e_leva_o_foco_ao_proximo_campo(string digitado)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor, focos) = await AbrirPedidoNovoAsync(ambiente);

            await ConfirmarAsync(editor, digitado);

            Assert.Equal("Mercearia Boa Vista Ltda", editor.ClienteNome);
            Assert.StartsWith("11.444.777/0001-61", editor.ClienteDetalhe, StringComparison.Ordinal);
            Assert.Equal("Capital", editor.RegiaoSelecionada!.Nome);
            Assert.Equal("Boleto", editor.TipoSelecionado!.Nome);
            Assert.Equal("30 e 60 dias", editor.PlanoSelecionado!.Nome);
            Assert.StartsWith("Entrega", editor.EnderecoSelecionado!.Nome, StringComparison.Ordinal);
            Assert.Equal("1", editor.IdDoClienteTexto);
            Assert.Equal(string.Empty, editor.MensagemDoCliente);
            Assert.Equal("Cabecalho.Empresa", focos.Last());
            Assert.Empty(ambiente.Dialogos.PesquisasDePessoa);
            Assert.Equal("Mercearia Boa Vista Ltda", janela.Achar<TextBlock>("NomeDoClienteDoPedido").Text);
            Assert.Equal("1", janela.Achar<TextBox>("CampoIdDoCliente").Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task ID_que_nao_existe_mostra_a_mensagem_mantem_o_cliente_atual_e_digitar_de_novo_apaga_a_mensagem()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor, focos) = await AbrirPedidoNovoAsync(ambiente);

            await ConfirmarAsync(editor, "99");

            Assert.Equal("Cliente 99 não encontrado neste computador.", editor.MensagemDoCliente);
            Assert.True(editor.TemMensagemDoCliente);
            Assert.Equal(NenhumClienteEscolhido, editor.ClienteNome);
            Assert.Equal("99", editor.IdDoClienteTexto);
            Assert.Equal(EditorDoPedidoViewModel.CampoDoIdDoCliente, focos.Last());
            Assert.Empty(ambiente.Dialogos.PesquisasDePessoa);
            Assert.Equal("Cliente 99 não encontrado neste computador.", janela.Achar<TextBlock>("MensagemDoClienteDoPedido").Text);
            Assert.True(janela.Achar<TextBlock>("MensagemDoClienteDoPedido").IsEffectivelyVisible);

            // Um cliente já escolhido continua o do pedido quando o ID seguinte não existe.
            await ConfirmarAsync(editor, "2");
            Assert.Equal("Ana Paula Ferreira", editor.ClienteNome);
            await ConfirmarAsync(editor, "98");
            Assert.Equal("Cliente 98 não encontrado neste computador.", editor.MensagemDoCliente);
            Assert.Equal("Ana Paula Ferreira", editor.ClienteNome);

            editor.IdDoClienteTexto = "9";
            Assert.False(editor.TemMensagemDoCliente);
            Assert.False(janela.Achar<TextBlock>("MensagemDoClienteDoPedido").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task ID_de_cliente_inativo_e_tratado_como_nao_encontrado_e_o_cliente_atual_nao_muda()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor, _) = await AbrirPedidoNovoAsync(ambiente, preparar: async () =>
            {
                ambiente.Servidor.Alterar(Entidades.Clientes, 3, Cenario.Base.AddHours(2), ativo: false);
                await ambiente.Cadastros.Agendamento.SincronizarAgoraAsync();
            });
            Assert.NotNull(ambiente.Cadastros.Catalogo.ObterCliente(3));

            await ConfirmarAsync(editor, "1");
            await ConfirmarAsync(editor, "3");

            Assert.Equal("Cliente 3 não encontrado neste computador.", editor.MensagemDoCliente);
            Assert.Equal("Mercearia Boa Vista Ltda", editor.ClienteNome);

            janela.Close();
        });
    }

    // ---- CPF, CNPJ e texto: um só cadastro é escolhido sozinho; nenhum ou vários abrem o diálogo com o texto (A15) ----

    [Theory]
    [InlineData("52998224725", 2, "Ana Paula Ferreira")]
    [InlineData("529.982.247-25", 2, "Ana Paula Ferreira")]
    [InlineData("11444777000161", 1, "Mercearia Boa Vista Ltda")]
    [InlineData("11.444.777/0001-61", 1, "Mercearia Boa Vista Ltda")]
    [InlineData("11.444.777/", 1, "Mercearia Boa Vista Ltda")]
    [InlineData("12.ABC.345/01DE-35", 5, "Distribuidora São Jorge Ltda")]
    [InlineData("mercearia", 1, "Mercearia Boa Vista Ltda")]
    [InlineData("São Jorge", 5, "Distribuidora São Jorge Ltda")]
    [InlineData("  padaria estrela  ", 4, "Padaria Estrela do Sul Ltda")]
    public async Task CPF_CNPJ_ou_parte_do_nome_que_acha_um_so_cadastro_ativo_e_escolhido_sozinho_sem_abrir_o_dialogo(string digitado, long idEsperado, string nomeEsperado)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor, focos) = await AbrirPedidoNovoAsync(ambiente);

            await ConfirmarAsync(editor, digitado);

            Assert.Empty(ambiente.Dialogos.PesquisasDePessoa);
            Assert.Equal(nomeEsperado, editor.ClienteNome);
            Assert.Equal(idEsperado.ToString(System.Globalization.CultureInfo.InvariantCulture), editor.IdDoClienteTexto);
            Assert.Equal(idEsperado.ToString(System.Globalization.CultureInfo.InvariantCulture), janela.Achar<TextBox>("CampoIdDoCliente").Text);
            Assert.Equal(string.Empty, editor.MensagemDoCliente);
            Assert.Equal("Cabecalho.Empresa", focos.Last());

            janela.Close();
        });
    }

    [Fact]
    public async Task O_cliente_achado_sozinho_passa_pelo_mesmo_caminho_do_ID_com_endereco_padroes_e_trava()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor, _) = await AbrirPedidoNovoAsync(ambiente);

            await ConfirmarAsync(editor, "11.444.777/0001-61");

            Assert.StartsWith("11.444.777/0001-61", editor.ClienteDetalhe, StringComparison.Ordinal);
            Assert.Equal("Capital", editor.RegiaoSelecionada!.Nome);
            Assert.Equal("Boleto", editor.TipoSelecionado!.Nome);
            Assert.Equal("30 e 60 dias", editor.PlanoSelecionado!.Nome);
            Assert.StartsWith("Entrega", editor.EnderecoSelecionado!.Nome, StringComparison.Ordinal);
            Assert.Empty(ambiente.Dialogos.PesquisasDePessoa);

            janela.Close();
        });
    }

    [Theory]
    [InlineData("ltda", "1,4,5")]
    [InlineData("1234567890", "")]
    [InlineData("1234567890123", "")]
    [InlineData("123456789012345", "")]
    [InlineData("zzzz", "")]
    public async Task Mais_de_um_cadastro_ou_nenhum_abre_o_dialogo_ja_com_o_texto_e_a_busca_feita(string digitado, string idsEsperados)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor, focos) = await AbrirPedidoNovoAsync(ambiente);

            await ConfirmarAsync(editor, digitado);

            var pesquisa = Assert.Single(ambiente.Dialogos.PesquisasDePessoa);
            Assert.Equal("Pesquisar cliente", pesquisa.Titulo);
            Assert.Equal(ModoDePesquisaDePessoa.Cliente, pesquisa.Modo);
            Assert.Equal(digitado, pesquisa.Texto);
            Assert.Equal(idsEsperados.Length == 0 ? [] : idsEsperados.Split(',').Select(long.Parse).ToArray(), Ids(pesquisa).Order().ToArray());

            // Cancelado: o cliente do pedido e o texto digitado ficam como estavam, e o foco volta ao campo.
            Assert.Equal(NenhumClienteEscolhido, editor.ClienteNome);
            Assert.Equal(digitado, editor.IdDoClienteTexto);
            Assert.Equal(string.Empty, editor.MensagemDoCliente);
            Assert.Equal(EditorDoPedidoViewModel.CampoDoIdDoCliente, focos.Last());

            janela.Close();
        });
    }

    [Fact]
    public async Task Cliente_inativo_nao_e_escolhido_sozinho_e_o_texto_sem_resultado_ativo_abre_o_dialogo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor, _) = await AbrirPedidoNovoAsync(ambiente, preparar: async () =>
            {
                ambiente.Servidor.Alterar(Entidades.Clientes, 3, Cenario.Base.AddHours(2), ativo: false);
                await ambiente.Cadastros.Agendamento.SincronizarAgoraAsync();
            });

            await ConfirmarAsync(editor, "390.533.447-05");

            var pesquisa = Assert.Single(ambiente.Dialogos.PesquisasDePessoa);
            Assert.Equal("390.533.447-05", pesquisa.Texto);
            Assert.Empty(pesquisa.Resultados);
            Assert.Equal(NenhumClienteEscolhido, editor.ClienteNome);

            janela.Close();
        });
    }

    [Fact]
    public async Task Com_a_trava_ativa_o_texto_do_campo_nao_escolhe_nada_nem_abre_o_dialogo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var pedido = PedidosTestes.GravarPedidoValido(ambiente);
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);

            Assert.False(editor.PodeTrocarEmpresaECliente);
            await ConfirmarAsync(editor, "529.982.247-25");

            Assert.Equal("Mercearia Boa Vista Ltda", editor.ClienteNome);
            Assert.Empty(ambiente.Dialogos.PesquisasDePessoa);

            janela.Close();
        });
    }

    [Theory]
    [InlineData("529.982.247-25")]
    [InlineData("ltda")]
    [InlineData("zzzz")]
    [InlineData("1234567890")]
    [InlineData("mercearia")]
    [InlineData("11.444.777/")]
    [InlineData("  padaria estrela  ")]
    public async Task A_busca_do_campo_e_a_do_dialogo_dao_o_mesmo_conjunto_de_cadastros(string texto)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var catalogo = ambiente.Cadastros.Catalogo;
            using var dialogo = new PesquisaDePessoaViewModel(catalogo, ModoDePesquisaDePessoa.Cliente, texto.Trim(), TimeSpan.Zero);
            await dialogo.AguardarBuscaAsync();

            var doCampo = PesquisaDePessoaViewModel.Consultar(catalogo, ModoDePesquisaDePessoa.Cliente, texto.Trim());

            Assert.Equal(dialogo.Resultados.OfType<ItemDeCliente>().Select(item => item.Id).ToArray(), doCampo.Select(item => item.Id).ToArray());
            janela.Close();
        });
    }

    [Fact]
    public async Task Com_mais_de_um_cadastro_alem_do_limite_do_dialogo_o_campo_abre_o_dialogo_e_nunca_escolhe_pelo_corte()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor, _) = await AbrirPedidoNovoAsync(ambiente, preparar: async () =>
            {
                Cenario.Clientes(ambiente.Servidor, 100, 100 + PesquisaEmDialogoViewModel.LimiteDeResultados + 4, "Lote");
                await ambiente.Cadastros.Agendamento.SincronizarAgoraAsync();
            });

            await ConfirmarAsync(editor, "Lote");

            var pesquisa = Assert.Single(ambiente.Dialogos.PesquisasDePessoa);
            Assert.Equal(PesquisaEmDialogoViewModel.LimiteDeResultados, pesquisa.Resultados.Count);
            Assert.Equal(NenhumClienteEscolhido, editor.ClienteNome);

            // O mesmo conjunto cortado que o diálogo mostra: um texto que só acha o primeiro da lista escolhe sozinho.
            await ConfirmarAsync(editor, "Lote 0100");
            Assert.Single(ambiente.Dialogos.PesquisasDePessoa);
            Assert.Equal("Lote 0100", editor.ClienteNome);

            janela.Close();
        });
    }

    [Fact]
    public async Task Pela_lupa_pelo_F2_e_pelo_botao_Escolher_cliente_o_dialogo_abre_mesmo_com_um_so_resultado_e_o_usuario_precisa_selecionar()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor, _) = await AbrirPedidoNovoAsync(ambiente);

            // Lupa: o texto vai para a busca, que acha um só cadastro, e ele não é escolhido sozinho.
            editor.IdDoClienteTexto = "529.982.247-25";
            await editor.PesquisarClienteDoCampoCommand.ExecuteAsync(null);
            var pelaLupa = ambiente.Dialogos.PesquisasDePessoa[0];
            Assert.Equal("529.982.247-25", pelaLupa.Texto);
            Assert.Equal([2L], Ids(pelaLupa));
            Assert.Null(pelaLupa.Selecionado);
            Assert.Null(pelaLupa.Escolhido);
            Assert.Equal(NenhumClienteEscolhido, editor.ClienteNome);

            // F2 na janela real.
            AuxiliarDeInterface.Assentar();
            janela.Achar<TextBox>("CampoIdDoCliente").Focus();
            janela.Achar<TextBox>("CampoIdDoCliente").Text = "529.982.247-25";
            janela.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            var peloF2 = ambiente.Dialogos.PesquisasDePessoa[1];
            Assert.Equal([2L], Ids(peloF2));
            Assert.Null(peloF2.Escolhido);
            Assert.Equal(NenhumClienteEscolhido, editor.ClienteNome);

            // Botão "Escolher cliente": abre vazio e o usuário seleciona.
            await editor.EscolherClienteCommand.ExecuteAsync(null);
            Assert.Equal(string.Empty, ambiente.Dialogos.PesquisasDePessoa[2].Texto);
            Assert.Equal(NenhumClienteEscolhido, editor.ClienteNome);

            // O usuário seleciona no diálogo da lupa: só então o cliente entra no pedido.
            ambiente.Dialogos.AoPesquisarPessoa = modelo =>
            {
                modelo.Selecionado = modelo.Resultados.Single();
                modelo.SelecionarCommand.Execute(null);

                return Task.CompletedTask;
            };
            editor.IdDoClienteTexto = "529.982.247-25";
            await editor.PesquisarClienteDoCampoCommand.ExecuteAsync(null);
            Assert.Equal("Ana Paula Ferreira", editor.ClienteNome);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_cliente_escolhido_no_dialogo_aberto_pelo_campo_passa_pelo_mesmo_caminho_do_ID_e_o_campo_passa_a_mostrar_o_id()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor, focos) = await AbrirPedidoNovoAsync(ambiente);
            ambiente.Dialogos.AoPesquisarPessoa = modelo =>
            {
                modelo.Selecionado = modelo.Resultados.OfType<ItemDeCliente>().Single(item => item.Id == 1);
                modelo.SelecionarCommand.Execute(null);

                return Task.CompletedTask;
            };

            await ConfirmarAsync(editor, "ltda");

            Assert.Equal("ltda", Assert.Single(ambiente.Dialogos.PesquisasDePessoa).Texto);
            Assert.Equal("Mercearia Boa Vista Ltda", editor.ClienteNome);
            Assert.Equal("Boleto", editor.TipoSelecionado!.Nome);
            Assert.Equal("1", editor.IdDoClienteTexto);
            Assert.Equal("1", janela.Achar<TextBox>("CampoIdDoCliente").Text);
            Assert.Equal("Cabecalho.Empresa", focos.Last());

            janela.Close();
        });
    }

    [Fact]
    public async Task Cancelar_o_dialogo_mantem_o_cliente_atual_e_deixa_o_texto_digitado_no_campo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor, focos) = await AbrirPedidoNovoAsync(ambiente);
            await ConfirmarAsync(editor, "1");

            await ConfirmarAsync(editor, "ltda");

            Assert.Equal("ltda", Assert.Single(ambiente.Dialogos.PesquisasDePessoa).Texto);
            Assert.Equal("Mercearia Boa Vista Ltda", editor.ClienteNome);
            Assert.Equal("ltda", editor.IdDoClienteTexto);
            Assert.Equal(EditorDoPedidoViewModel.CampoDoIdDoCliente, focos.Last());

            janela.Close();
        });
    }

    [Fact]
    public async Task A_lupa_e_o_F2_abrem_a_pesquisa_vazia_ou_com_o_texto_e_o_ID_numerico_ou_o_id_mostrado_nao_vao_para_a_busca_e_o_botao_Escolher_continua_vazio()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor, _) = await AbrirPedidoNovoAsync(ambiente);

            await editor.PesquisarClienteDoCampoCommand.ExecuteAsync(null);
            Assert.Equal(string.Empty, ambiente.Dialogos.PesquisasDePessoa[0].Texto);

            editor.IdDoClienteTexto = "padaria";
            await editor.PesquisarClienteDoCampoCommand.ExecuteAsync(null);
            Assert.Equal("padaria", ambiente.Dialogos.PesquisasDePessoa[1].Texto);

            editor.IdDoClienteTexto = "52998224725";
            await editor.PesquisarClienteDoCampoCommand.ExecuteAsync(null);
            Assert.Equal("52998224725", ambiente.Dialogos.PesquisasDePessoa[2].Texto);

            editor.IdDoClienteTexto = "3";
            await editor.PesquisarClienteDoCampoCommand.ExecuteAsync(null);
            Assert.Equal(string.Empty, ambiente.Dialogos.PesquisasDePessoa[3].Texto);

            // O botão "Escolher cliente" abre sempre vazio, mesmo com texto no campo.
            editor.IdDoClienteTexto = "padaria";
            await editor.EscolherClienteCommand.ExecuteAsync(null);
            Assert.Equal(string.Empty, ambiente.Dialogos.PesquisasDePessoa[4].Texto);

            // Com um cliente do pedido, o campo mostra o id dele e a lupa não manda esse número para a busca.
            await ConfirmarAsync(editor, "1");
            await editor.PesquisarClienteDoCampoCommand.ExecuteAsync(null);
            Assert.Equal(string.Empty, ambiente.Dialogos.PesquisasDePessoa[5].Texto);

            janela.Close();
        });
    }

    [Fact]
    public async Task Campo_vazio_nao_faz_nada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor, focos) = await AbrirPedidoNovoAsync(ambiente);
            var antes = focos.Count;

            await ConfirmarAsync(editor, "   ");

            Assert.Empty(ambiente.Dialogos.PesquisasDePessoa);
            Assert.Equal(string.Empty, editor.MensagemDoCliente);
            Assert.Equal(antes, focos.Count);
            Assert.Equal(NenhumClienteEscolhido, editor.ClienteNome);

            janela.Close();
        });
    }

    // ---- o que o campo mostra e a trava ----

    [Fact]
    public async Task Com_um_cliente_ja_escolhido_o_campo_mostra_o_id_dele_e_Enter_nele_so_leva_o_foco_ao_proximo_campo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var pedido = PedidosTestes.GravarPedidoValido(ambiente, rascunho => rascunho with { Itens = [] });
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
            var focos = new List<string>();
            editor.FocoSolicitado += focos.Add;

            Assert.Equal("1", editor.IdDoClienteTexto);
            Assert.Equal("1", janela.Achar<TextBox>("CampoIdDoCliente").Text);

            await editor.ConfirmarClienteDoCampoCommand.ExecuteAsync(null);
            await editor.AguardarAsync();

            Assert.Equal("Cabecalho.Empresa", focos.Last());
            Assert.Empty(ambiente.Dialogos.PesquisasDePessoa);
            Assert.Equal(string.Empty, editor.MensagemDoCliente);
            Assert.Equal("Mercearia Boa Vista Ltda", editor.ClienteNome);

            janela.Close();
        });
    }

    [Fact]
    public async Task Com_itens_no_pedido_o_campo_e_a_lupa_ficam_desabilitados_com_o_texto_da_trava_e_nada_muda()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var pedido = PedidosTestes.GravarPedidoValido(ambiente);
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);

            Assert.False(editor.PodeTrocarEmpresaECliente);
            Assert.False(janela.Achar<TextBox>("CampoIdDoCliente").IsEffectivelyEnabled);
            Assert.False(janela.Achar<Button>("BotaoPesquisarCliente").IsEffectivelyEnabled);
            Assert.False(janela.Achar<Button>("BotaoEscolherCliente").IsEffectivelyEnabled);
            Assert.True(janela.Achar<TextBlock>("TextoDaTravaDeEmpresaECliente").IsEffectivelyVisible);
            Assert.Equal("Remova os itens para alterar a empresa e o cliente.", janela.Achar<TextBlock>("TextoDaTravaDeEmpresaECliente").Text);
            Assert.Equal("1", janela.Achar<TextBox>("CampoIdDoCliente").Text);

            // Mesmo chamando os comandos por código, o cliente não troca e nenhum diálogo abre.
            await ConfirmarAsync(editor, "2");
            await ConfirmarAsync(editor, "ana");
            await editor.PesquisarClienteDoCampoCommand.ExecuteAsync(null);
            Assert.Equal("Mercearia Boa Vista Ltda", editor.ClienteNome);
            Assert.Empty(ambiente.Dialogos.PesquisasDePessoa);

            // Sem os itens, o campo volta a valer.
            editor.Itens[0].RemoverCommand.Execute(null);
            AuxiliarDeInterface.Assentar();
            Assert.True(janela.Achar<TextBox>("CampoIdDoCliente").IsEffectivelyEnabled);
            await ConfirmarAsync(editor, "2");
            Assert.Equal("Ana Paula Ferreira", editor.ClienteNome);

            janela.Close();
        });
    }

    [Fact]
    public async Task Pedido_fechado_deixa_o_campo_somente_leitura()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var pedido = PedidosTestes.GravarPedidoValido(ambiente);
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
            await editor.FecharPedidoCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.False(editor.Editavel);
            Assert.False(janela.Achar<TextBox>("CampoIdDoCliente").IsEffectivelyEnabled);
            await ConfirmarAsync(editor, "2");
            Assert.Equal("Mercearia Boa Vista Ltda", editor.ClienteNome);

            janela.Close();
        });
    }

    // ---- "Cadastrar cliente" dentro do diálogo aberto pelo campo ----

    private static void CadastrarMaria(CadastroDoClienteViewModel formulario)
    {
        formulario.Documento = ClientesDeTeste.CpfNovo;
        formulario.Nome = "Maria das Dores Lima";
        formulario.Telefone = "(92) 99999-0000";
        formulario.Cep = "69010-000";
        formulario.Logradouro = "Rua das Palmeiras";
        formulario.Numero = "10";
        formulario.Bairro = "Centro";
        formulario.Cidade = "Manaus";
        formulario.Uf = "AM";
        formulario.Cadastrar();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cadastrar_cliente_no_dialogo_aberto_pelo_campo_devolve_o_cliente_ja_escolhido_com_o_texto_digitado_de_partida_e_o_campo_passa_ao_id_do_servidor(bool comConexao)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Clientes.Padroes = (1, 1, 1);
            var (janela, inicial, editor, _) = await AbrirPedidoNovoAsync(ambiente, comConexao: comConexao, comPermissaoDeClientes: true);
            ambiente.Dialogos.AoAbrirFormularioDeCliente = CadastrarMaria;
            ambiente.Dialogos.AoPesquisarPessoa = async modelo =>
            {
                Assert.True(modelo.PodeCadastrar);
                await modelo.CadastrarCommand.ExecuteAsync(null);
            };

            await ConfirmarAsync(editor, "Maria das Dores");

            // O texto digitado no campo foi para o diálogo e dele para o formulário; o cliente novo já saiu escolhido.
            Assert.Equal("Maria das Dores", Assert.Single(ambiente.Dialogos.PesquisasDePessoa).Texto);
            Assert.Equal(1, ambiente.Dialogos.AberturasDoFormularioDeCliente);
            Assert.Equal("Maria das Dores Lima", editor.ClienteNome);

            if (!comConexao)
            {
                // Sem conexão o cliente só existe aqui: o campo mostra "Novo", e Enter nele não abre pesquisa (é o cliente do pedido).
                Assert.Equal("Novo", editor.IdDoClienteTexto);
                Assert.Equal("Novo", janela.Achar<TextBox>("CampoIdDoCliente").Text);
                Assert.Equal("Cliente novo. Será cadastrado no servidor antes do envio do pedido.", editor.AvisoDoClienteNovo);
                await editor.ConfirmarClienteDoCampoCommand.ExecuteAsync(null);
                await editor.AguardarAsync();
                Assert.Single(ambiente.Dialogos.PesquisasDePessoa);

                // A conexão volta e o servidor aceita o cadastro.
                await editor.SalvarAgoraAsync(forcar: true);
                ambiente.Monitor.RegistrarResultado(alcancou: true);
            }

            await ambiente.AguardarCiclosAsync();
            await EnvioTestes.AssentarAsync(inicial);
            await editor.AguardarAsync();

            // Com o servidor tendo aceitado o cadastro, o campo passa a mostrar o id que ele deu.
            var idReal = ambiente.Clientes.Clientes.Single(cliente => cliente.Corpo is not null).Id;
            Assert.Equal("Cadastrado no servidor.", editor.AvisoDoClienteNovo);
            Assert.Equal(idReal.ToString(System.Globalization.CultureInfo.InvariantCulture), editor.IdDoClienteTexto);
            Assert.Equal("Maria das Dores Lima", editor.ClienteNome);

            janela.Close();
        });
    }

    // ---- interface ----

    [Fact]
    public async Task Enter_e_Tab_no_campo_conferem_o_ID_ou_o_CPF_unico_e_o_foco_vai_a_empresa_e_o_F2_abre_o_dialogo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor, _) = await AbrirPedidoNovoAsync(ambiente);
            AuxiliarDeInterface.Assentar();

            // Enter com um ID.
            janela.Achar<TextBox>("CampoIdDoCliente").Focus();
            janela.Achar<TextBox>("CampoIdDoCliente").Text = "1";
            janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Mercearia Boa Vista Ltda", janela.Achar<TextBlock>("NomeDoClienteDoPedido").Text);
            Assert.Equal("SeletorDeEmpresaDoPedido", NomeDoFoco(janela));

            // Tab com outro ID.
            janela.Achar<TextBox>("CampoIdDoCliente").Focus();
            janela.Achar<TextBox>("CampoIdDoCliente").Text = "2";
            janela.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Ana Paula Ferreira", janela.Achar<TextBlock>("NomeDoClienteDoPedido").Text);
            Assert.Equal("SeletorDeEmpresaDoPedido", NomeDoFoco(janela));

            // Enter com um CPF que acha um só cadastro troca o cliente e leva o foco adiante, sem diálogo.
            janela.Achar<TextBox>("CampoIdDoCliente").Focus();
            janela.Achar<TextBox>("CampoIdDoCliente").Text = "390.533.447-05";
            janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Empty(ambiente.Dialogos.PesquisasDePessoa);
            Assert.Equal("João da Silva Souza", janela.Achar<TextBlock>("NomeDoClienteDoPedido").Text);
            Assert.Equal("SeletorDeEmpresaDoPedido", NomeDoFoco(janela));

            // Tab com um CNPJ que acha um só cadastro também.
            janela.Achar<TextBox>("CampoIdDoCliente").Focus();
            janela.Achar<TextBox>("CampoIdDoCliente").Text = "11.444.777/0001-61";
            janela.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Empty(ambiente.Dialogos.PesquisasDePessoa);
            Assert.Equal("Mercearia Boa Vista Ltda", janela.Achar<TextBlock>("NomeDoClienteDoPedido").Text);
            Assert.Equal("SeletorDeEmpresaDoPedido", NomeDoFoco(janela));

            // F2 com o mesmo CPF abre o diálogo e o usuário precisa selecionar.
            janela.Achar<TextBox>("CampoIdDoCliente").Focus();
            janela.Achar<TextBox>("CampoIdDoCliente").Text = "390.533.447-05";
            janela.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            var pesquisa = Assert.Single(ambiente.Dialogos.PesquisasDePessoa);
            Assert.Equal("390.533.447-05", pesquisa.Texto);
            Assert.Equal([3L], Ids(pesquisa));
            Assert.Null(pesquisa.Escolhido);
            Assert.Equal("Mercearia Boa Vista Ltda", janela.Achar<TextBlock>("NomeDoClienteDoPedido").Text);
            Assert.Equal("CampoIdDoCliente", NomeDoFoco(janela));

            // ID inexistente: a mensagem aparece abaixo e o foco fica no campo.
            janela.Achar<TextBox>("CampoIdDoCliente").Text = "77";
            janela.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Cliente 77 não encontrado neste computador.", janela.Achar<TextBlock>("MensagemDoClienteDoPedido").Text);
            Assert.Equal("CampoIdDoCliente", NomeDoFoco(janela));

            janela.Close();
        });
    }

    [Fact]
    public async Task F2_no_campo_e_a_lupa_abrem_a_pesquisa_e_o_Tab_com_o_campo_vazio_segue_seu_caminho()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor, _) = await AbrirPedidoNovoAsync(ambiente);
            AuxiliarDeInterface.Assentar();

            janela.Achar<TextBox>("CampoIdDoCliente").Focus();
            janela.Achar<TextBox>("CampoIdDoCliente").Text = "padaria";
            janela.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("padaria", Assert.Single(ambiente.Dialogos.PesquisasDePessoa).Texto);

            janela.Achar<Button>("BotaoPesquisarCliente").Command!.Execute(null);
            await editor.AguardarAsync();
            Assert.Equal(2, ambiente.Dialogos.PesquisasDePessoa.Count);
            Assert.Equal("padaria", ambiente.Dialogos.PesquisasDePessoa[1].Texto);

            // Vazio: Tab não confere nada nem abre diálogo.
            janela.Achar<TextBox>("CampoIdDoCliente").Focus();
            janela.Achar<TextBox>("CampoIdDoCliente").Text = string.Empty;
            janela.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal(2, ambiente.Dialogos.PesquisasDePessoa.Count);
            Assert.False(editor.TemMensagemDoCliente);

            janela.Close();
        });
    }
}
