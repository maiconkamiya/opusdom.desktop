using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Testes;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>As telas de Clientes e de Produtos e o estado dos dados no cabeçalho, com o servidor de sincronização simulado e a interface headless.</summary>
public sealed class CadastrosTestes
{
    /// <summary>Abre a janela com a sessão da Ana já gravada, o cenário padrão no servidor falso e o primeiro ciclo concluído.</summary>
    internal static async Task<(JanelaPrincipal Janela, InicialViewModel Inicial)> AbrirComDadosAsync(AmbienteDeApp ambiente, bool comPermissaoDeClientes = false)
    {
        Cenario.Padrao(ambiente.Servidor);
        ambiente.Nucleo.ConfigurarLoginNormal(comPermissaoDeClientes);
        await ambiente.Nucleo.EntrarComoAnaAsync();
        var janela = ambiente.Abrir();
        await janela.ViewModelDaJanela.IniciarAsync();
        await ambiente.AguardarCicloAsync();
        var inicial = Assert.IsType<InicialViewModel>(janela.ViewModelDaJanela.Tela);

        // A tela inicial abre em Pedidos (a A2); estes testes são das telas de cadastros, então começam em Clientes.
        inicial.IrParaClientes();
        await inicial.Clientes.AguardarBuscaAsync();
        await inicial.Produtos.AguardarBuscaAsync();
        AuxiliarDeInterface.Assentar();

        return (janela, inicial);
    }

    private static List<string> Textos(Visual raiz) =>
        [.. raiz.GetVisualDescendants().OfType<TextBlock>().Where(texto => texto.IsEffectivelyVisible && texto.Text is not null).Select(texto => texto.Text!)];

    [Fact]
    public async Task A_tela_de_clientes_lista_os_cadastros_baixados_e_a_busca_filtra_a_lista()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirComDadosAsync(ambiente);

            var lista = janela.Achar<ListBox>("ListaDeClientes");
            Assert.Equal(5, lista.ItemCount);
            Assert.Equal("5 clientes", janela.Achar<TextBlock>("TextoDoTotalDeClientes").Text);
            Assert.False(janela.Achar<StackPanel>("EstadoDaPrimeiraCargaDeClientes").IsEffectivelyVisible);

            // Sem acento e sem caixa: "SAO JORGE" acha "São Jorge".
            janela.Achar<TextBox>("CampoDeBuscaDeClientes").Text = "SAO JORGE";
            AuxiliarDeInterface.Assentar();
            await inicial.Clientes.AguardarBuscaAsync();
            AuxiliarDeInterface.Assentar();

            Assert.Equal(1, lista.ItemCount);
            Assert.Equal("Distribuidora São Jorge Ltda", inicial.Clientes.Resultados[0].Titulo);
            Assert.Equal("1 cliente", janela.Achar<TextBlock>("TextoDoTotalDeClientes").Text);

            // Documento parcial.
            janela.Achar<TextBox>("CampoDeBuscaDeClientes").Text = "114447770";
            AuxiliarDeInterface.Assentar();
            await inicial.Clientes.AguardarBuscaAsync();
            AuxiliarDeInterface.Assentar();

            Assert.Equal(1, lista.ItemCount);
            Assert.Equal("Mercearia Boa Vista Ltda", inicial.Clientes.Resultados[0].Titulo);
            Assert.Equal("Mercearia Boa Vista · 11.444.777/0001-61 · Manaus", inicial.Clientes.Resultados[0].Subtitulo);

            // Nada encontrado.
            janela.Achar<TextBox>("CampoDeBuscaDeClientes").Text = "zzz";
            AuxiliarDeInterface.Assentar();
            await inicial.Clientes.AguardarBuscaAsync();
            AuxiliarDeInterface.Assentar();

            Assert.Equal(0, lista.ItemCount);
            Assert.True(janela.Achar<TextBlock>("TextoDeNenhumClienteEncontrado").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task Escolher_um_cliente_mostra_o_detalhe_com_enderecos_e_nomes_de_regiao_cobranca_e_plano()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirComDadosAsync(ambiente);
            Assert.False(janela.Achar<ScrollViewer>("DetalheDoCliente").IsEffectivelyVisible);
            Assert.True(janela.Achar<TextBlock>("TextoSemClienteSelecionado").IsEffectivelyVisible);

            janela.Achar<TextBox>("CampoDeBuscaDeClientes").Text = "mercearia";
            AuxiliarDeInterface.Assentar();
            await inicial.Clientes.AguardarBuscaAsync();
            AuxiliarDeInterface.Assentar();
            janela.Achar<ListBox>("ListaDeClientes").SelectedIndex = 0;
            AuxiliarDeInterface.Assentar();

            Assert.True(janela.Achar<ScrollViewer>("DetalheDoCliente").IsEffectivelyVisible);
            Assert.Equal("Mercearia Boa Vista Ltda", janela.Achar<TextBlock>("NomeDoClienteSelecionado").Text);
            var textos = Textos(janela.Achar<ScrollViewer>("DetalheDoCliente"));
            Assert.Contains("Capital", textos);
            Assert.Contains("Boleto", textos);
            Assert.Contains("30 e 60 dias", textos);
            Assert.Contains("Pessoa jurídica", textos);
            Assert.Contains("Entrega", textos);
            Assert.Contains("Cobrança", textos);
            Assert.Contains("Rua das Flores, 120", textos);
            Assert.Contains("CEP 69010-000", textos);
            Assert.False(janela.Achar<TextBlock>("TextoSemEnderecos").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_cliente_inativo_no_servidor_some_da_lista_depois_do_proximo_ciclo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirComDadosAsync(ambiente);
            Assert.Equal(5, janela.Achar<ListBox>("ListaDeClientes").ItemCount);

            ambiente.Servidor.Alterar(Entidades.Clientes, 3, Cenario.Base.AddHours(2), ativo: false);
            await ambiente.Cadastros.Agendamento.SincronizarAgoraAsync();
            await ambiente.AguardarCicloAsync();
            await inicial.Clientes.AguardarBuscaAsync();
            AuxiliarDeInterface.Assentar();

            Assert.Equal(4, janela.Achar<ListBox>("ListaDeClientes").ItemCount);
            Assert.DoesNotContain(inicial.Clientes.Resultados, item => item.Titulo.StartsWith("João", StringComparison.Ordinal));

            janela.Close();
        });
    }

    [Fact]
    public async Task O_produto_mostra_o_preco_por_empresa_e_regiao_e_os_seletores_filtram_a_tabela()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirComDadosAsync(ambiente);

            janela.Achar<Button>("BotaoNavegacaoProdutos").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();
            Assert.True(janela.Achar<ListBox>("ListaDeProdutos").IsEffectivelyVisible);
            Assert.False(janela.Existe<ListBox>("ListaDeClientes"));
            Assert.Equal(4, janela.Achar<ListBox>("ListaDeProdutos").ItemCount);

            janela.Achar<TextBox>("CampoDeBuscaDeProdutos").Text = "cafe";
            AuxiliarDeInterface.Assentar();
            await inicial.Produtos.AguardarBuscaAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal(1, janela.Achar<ListBox>("ListaDeProdutos").ItemCount);
            Assert.Equal("SKU CAF-500 · EAN 7891000100103 · UN", inicial.Produtos.Resultados[0].Subtitulo);

            janela.Achar<ListBox>("ListaDeProdutos").SelectedIndex = 0;
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Café Torrado 500 g", janela.Achar<TextBlock>("NomeDoProdutoSelecionado").Text);
            var detalhe = inicial.Produtos.Detalhe!;
            Assert.Equal(4, detalhe.Precos.Count);

            // Região Interior (+10%): 100,00 vira 110,00 e o mínimo 80,00 vira 88,00; o desconto máximo não é ajustado.
            inicial.Produtos.EmpresaEscolhida = inicial.Produtos.Empresas.First(opcao => opcao.Nome == "Loja Demonstração Matriz");
            inicial.Produtos.RegiaoEscolhida = inicial.Produtos.Regioes.First(opcao => opcao.Nome == "Interior");
            AuxiliarDeInterface.Assentar();

            var linha = Assert.Single(inicial.Produtos.Detalhe!.Precos);
            Assert.Equal("110,00", linha.Final);
            Assert.Equal("88,00", linha.Minimo);
            Assert.Equal("Sem limite", linha.DescontoMaximo);
            var textos = Textos(janela.Achar<StackPanel>("TabelaDePrecos"));
            Assert.Contains("110,00", textos);
            Assert.Contains("88,00", textos);
            Assert.Contains("Interior", textos);

            // Região Litoral (-5%): 95,00 e mínimo 76,00.
            inicial.Produtos.RegiaoEscolhida = inicial.Produtos.Regioes.First(opcao => opcao.Nome == "Litoral");
            AuxiliarDeInterface.Assentar();
            var litoral = Assert.Single(inicial.Produtos.Detalhe!.Precos);
            Assert.Equal("95,00", litoral.Final);
            Assert.Equal("76,00", litoral.Minimo);

            // A filial não tem preço para o Interior.
            inicial.Produtos.EmpresaEscolhida = inicial.Produtos.Empresas.First(opcao => opcao.Nome == "Loja Demonstração Filial");
            inicial.Produtos.RegiaoEscolhida = inicial.Produtos.Regioes.First(opcao => opcao.Nome == "Interior");
            AuxiliarDeInterface.Assentar();
            Assert.True(janela.Achar<TextBlock>("TextoSemPrecos").IsEffectivelyVisible);
            Assert.False(janela.Achar<StackPanel>("TabelaDePrecos").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sem_conexao_e_sem_primeira_carga_a_tela_explica_o_que_fazer()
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
            Assert.IsType<InicialViewModel>(janela.ViewModelDaJanela.Tela).IrParaClientes();
            AuxiliarDeInterface.Assentar();
            Assert.True(janela.Achar<StackPanel>("EstadoDaPrimeiraCargaDeClientes").IsEffectivelyVisible);
            Assert.Equal("Conecte-se à internet para baixar os cadastros pela primeira vez.", janela.Achar<TextBlock>("TextoDaPrimeiraCargaDeClientes").Text);
            Assert.False(janela.Achar<ProgressBar>("BarraDaPrimeiraCargaDeClientes").IsEffectivelyVisible);
            Assert.False(janela.Achar<Grid>("ConteudoDeClientes").IsEffectivelyVisible);
            Assert.Equal("Sem conexão", janela.Achar<TextBlock>("TextoDoStatusDosDados").Text);
            Assert.Empty(ambiente.Nucleo.Manipulador.Requisicoes.FindAll(r => r.Caminho.Contains("/sincronizacao/", StringComparison.Ordinal)));

            janela.Close();
        });
    }

    [Fact]
    public async Task Sem_conexao_depois_de_sincronizar_o_cabecalho_diz_de_que_hora_sao_os_dados()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await AbrirComDadosAsync(ambiente);
            Assert.Equal("Dados atualizados agora", janela.Achar<TextBlock>("TextoDoStatusDosDados").Text);

            ambiente.Nucleo.Manipulador.SemRede = true;
            await ambiente.Monitor.TestarAgoraAsync();
            AuxiliarDeInterface.Assentar();

            var texto = janela.Achar<TextBlock>("TextoDoStatusDosDados").Text!;
            Assert.StartsWith("Sem conexão, dados de ", texto, StringComparison.Ordinal);
            Assert.DoesNotContain("—", texto, StringComparison.Ordinal);
            Assert.Equal(5, janela.Achar<ListBox>("ListaDeClientes").ItemCount);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_texto_do_status_envelhece_com_o_relogio_sem_nova_sincronizacao()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirComDadosAsync(ambiente);
            Assert.Equal("Dados atualizados agora", janela.Achar<TextBlock>("TextoDoStatusDosDados").Text);

            ambiente.Nucleo.Relogio.Avancar(TimeSpan.FromMinutes(5));
            inicial.Sincronizacao.AtualizarTexto();
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Dados atualizados há 5 min", janela.Achar<TextBlock>("TextoDoStatusDosDados").Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task Durante_o_ciclo_o_cabecalho_mostra_o_progresso_e_a_barra_e_depois_volta_ao_normal()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            Cenario.Padrao(ambiente.Servidor);
            Cenario.Clientes(ambiente.Servidor, 100, 1_300);
            ambiente.Nucleo.ConfigurarLoginNormal();
            await ambiente.Nucleo.EntrarComoAnaAsync();
            var pausa = ambiente.Servidor.PausarNaPagina(Entidades.Clientes, 2);
            var janela = ambiente.Abrir();

            var iniciou = janela.ViewModelDaJanela.IniciarAsync();
            await pausa.Chegou;
            AuxiliarDeInterface.Assentar();

            var inicial = Assert.IsType<InicialViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.True(inicial.Sincronizacao.Sincronizando);
            var texto = janela.Achar<TextBlock>("TextoDoStatusDosDados").Text!;
            Assert.StartsWith("Sincronizando clientes ", texto, StringComparison.Ordinal);
            Assert.EndsWith(" de 1.206", texto, StringComparison.Ordinal);
            var barra = janela.Achar<ProgressBar>("BarraDeProgressoDaSincronizacao");
            Assert.True(barra.IsEffectivelyVisible);
            Assert.False(barra.IsIndeterminate);
            Assert.InRange(barra.Value, 1, 99);
            Assert.False(janela.Achar<Button>("BotaoSincronizarAgora").IsEffectivelyEnabled);

            pausa.Liberar();
            await iniciou;
            await ambiente.AguardarCicloAsync();
            await inicial.Clientes.AguardarBuscaAsync();
            AuxiliarDeInterface.Assentar();

            Assert.False(inicial.Sincronizacao.Sincronizando);
            Assert.False(janela.Achar<ProgressBar>("BarraDeProgressoDaSincronizacao").IsEffectivelyVisible);
            Assert.Equal("Dados atualizados agora", janela.Achar<TextBlock>("TextoDoStatusDosDados").Text);
            Assert.True(janela.Achar<Button>("BotaoSincronizarAgora").IsEffectivelyEnabled);
            inicial.IrParaClientes();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Mostrando 200 de 1.206", janela.Achar<TextBlock>("TextoDoTotalDeClientes").Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_botao_sincronizar_agora_dispara_um_ciclo_e_traz_o_que_mudou_no_servidor()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirComDadosAsync(ambiente);
            var manifestosAntes = ambiente.Nucleo.Manipulador.Requisicoes.Count(r => r.Caminho.EndsWith("/sincronizacao/manifesto", StringComparison.Ordinal));
            Assert.Equal(5, janela.Achar<ListBox>("ListaDeClientes").ItemCount);

            ambiente.Servidor.Adicionar(
                Entidades.Clientes,
                6,
                Cenario.Base.AddHours(2),
                new
                {
                    tipo = "F",
                    cpf_cnpj = "11144477735",
                    nome = "Beatriz Lima Cardoso",
                    nome_fantasia = (string?)null,
                    regiao_id = 1,
                    tipo_cobranca_id = 1,
                    plano_pagamento_id = 1,
                    consumidor_final = true,
                    enderecos = Array.Empty<object>(),
                });

            var botao = janela.Achar<Button>("BotaoSincronizarAgora");
            Assert.True(botao.IsEffectivelyEnabled);
            botao.Command!.Execute(null);
            await ambiente.AguardarCicloAsync();
            await inicial.Clientes.AguardarBuscaAsync();
            AuxiliarDeInterface.Assentar();

            var manifestosDepois = ambiente.Nucleo.Manipulador.Requisicoes.Count(r => r.Caminho.EndsWith("/sincronizacao/manifesto", StringComparison.Ordinal));
            Assert.Equal(manifestosAntes + 1, manifestosDepois);
            Assert.Equal(6, janela.Achar<ListBox>("ListaDeClientes").ItemCount);
            Assert.Contains(inicial.Clientes.Resultados, item => item.Titulo == "Beatriz Lima Cardoso");

            janela.Close();
        });
    }

    [Fact]
    public async Task Entidade_divergente_mostra_o_aviso_na_tela_inicial()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirComDadosAsync(ambiente);
            Assert.False(janela.Achar<Border>("FaixaDeDivergencia").IsEffectivelyVisible);

            // Um cliente antigo que o delta não traz e que o servidor não entrega nem por id: a conta não fecha, nada é apagado.
            var novo = ambiente.Servidor.Adicionar(Entidades.Clientes, 8, Cenario.Base.AddDays(-2), new { tipo = "F", cpf_cnpj = "55566677788", nome = "Elisa Inconsistente", regiao_id = 1, enderecos = Array.Empty<object>() });
            novo.NaoServirPorIds = true;
            await ambiente.Cadastros.Agendamento.SincronizarAgoraAsync();
            await ambiente.AguardarCicloAsync();
            AuxiliarDeInterface.Assentar();

            Assert.True(janela.Achar<Border>("FaixaDeDivergencia").IsEffectivelyVisible);
            Assert.Contains("clientes", janela.Achar<TextBlock>("TextoDaFaixaDeDivergencia").Text!, StringComparison.Ordinal);
            Assert.Equal(5, janela.Achar<ListBox>("ListaDeClientes").ItemCount);
            Assert.NotNull(inicial);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sessao_vencida_mantem_a_faixa_e_desabilita_o_sincronizar_agora()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirComDadosAsync(ambiente);
            ambiente.Nucleo.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, "{\"message\":\"Unauthenticated.\"}");
            await ambiente.Nucleo.Sessao.AtualizarPerfilAsync();
            AuxiliarDeInterface.Assentar();

            Assert.True(janela.Achar<Border>("FaixaDeSessaoVencida").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoSincronizarAgora").IsEffectivelyEnabled);
            Assert.Equal(5, janela.Achar<ListBox>("ListaDeClientes").ItemCount);
            Assert.False(inicial.Sincronizacao.PodeSincronizar);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sair_da_conta_apaga_os_cadastros_e_volta_ao_login()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirComDadosAsync(ambiente);
            ambiente.Dialogos.RespostaDaConfirmacao = true;

            await inicial.SairAsync();
            AuxiliarDeInterface.Assentar();

            Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.Equal(0, ambiente.Cadastros.Catalogo.ContarClientes(null, incluirInativos: true));
            Assert.Equal(0, ambiente.Cadastros.Catalogo.ContarProdutos(null, incluirInativos: true));
            Assert.Empty(ambiente.Cadastros.Catalogo.ListarEmpresas(incluirInativas: true));
            Assert.True(ambiente.Cadastros.Status.Resumo().NuncaSincronizou);
            Assert.Null(ambiente.Nucleo.Sessao.SessaoAtual);

            janela.Close();
        });
    }
}
