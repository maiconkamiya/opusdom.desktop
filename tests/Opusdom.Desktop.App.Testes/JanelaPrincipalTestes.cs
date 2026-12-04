using System;
using System.Net;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Headless;

using CommunityToolkit.Mvvm.Input;

using Opusdom.Desktop.App.Servicos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Testes;
using Opusdom.Desktop.Testes;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

public sealed class JanelaPrincipalTestes
{
    private static async Task PreencherEEnviarAsync(JanelaPrincipal janela, string empresa = "loja-demo", string email = "ana@demonstracao.test", string senha = "senha-da-ana-123")
    {
        janela.Achar<TextBox>("CampoEmpresa").Text = empresa;
        janela.Achar<TextBox>("CampoEmail").Text = email;
        janela.Achar<TextBox>("CampoSenha").Text = senha;
        AuxiliarDeInterface.Assentar();

        var login = Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);
        await ((IAsyncRelayCommand)login.EnviarCommand).ExecuteAsync(null);
        AuxiliarDeInterface.Assentar();
    }

    private static async Task EntrarComoAnaAsync(AmbienteDeApp ambiente, JanelaPrincipal janela)
    {
        ambiente.Nucleo.ConfigurarLoginNormal();
        await PreencherEEnviarAsync(janela);
    }

    /// <summary>A13: a janela pode ficar pequena (800 x 480) e abre em 1100 x 720 só quando a área útil da tela comporta.</summary>
    [Fact]
    public async Task A_janela_tem_o_minimo_de_800_por_480_e_abre_em_1100_por_720()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = ambiente.Abrir();

            Assert.Equal(800, janela.MinWidth);
            Assert.Equal(480, janela.MinHeight);
            Assert.Equal((1100d, 720d), (janela.Width, janela.Height));
            janela.Close();
        });
    }

    [Theory]
    [InlineData(1920, 1040, 1100, 720)]
    [InlineData(1100, 720, 1100, 720)]
    [InlineData(1093, 566, 1093, 566)]
    [InlineData(911, 485, 911, 485)]
    [InlineData(700, 400, 800, 480)]
    public void A_janela_abre_limitada_a_area_util_da_tela_sem_passar_do_minimo(double larguraUtil, double alturaUtil, double largura, double altura)
    {
        Assert.Equal((largura, altura), JanelaPrincipal.TamanhoInicialNaTela(larguraUtil, alturaUtil));
    }

    [Fact]
    public async Task Sem_sessao_a_janela_abre_no_login_com_o_botao_desabilitado_ate_preencher()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            using var ambiente = new AmbienteDeApp();

            var janela = ambiente.Abrir();

            Assert.Equal("OpusDom Desktop", janela.Title);
            Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.Equal("Entrar no OpusDom", janela.Achar<TextBlock>("TituloDoLogin").Text);
            Assert.False(janela.Achar<Button>("BotaoEnviar").IsEffectivelyEnabled);
            Assert.False(janela.Achar<TextBox>("CampoCodigo").IsEffectivelyVisible);
            Assert.False(janela.Achar<TextBlock>("MensagemDeErroDoLogin").IsEffectivelyVisible);
            Assert.Equal("Servidor: https://opusdom.app", janela.Achar<TextBlock>("TextoDoServidor").Text);
            Assert.Equal($"OpusDom Desktop v{FonteDeVersao.Declarada()}", janela.Achar<TextBlock>("TextoDoRodape").Text);

            janela.Achar<TextBox>("CampoEmpresa").Text = "loja-demo";
            janela.Achar<TextBox>("CampoEmail").Text = "ana@demonstracao.test";
            Assert.False(janela.Achar<Button>("BotaoEnviar").IsEffectivelyEnabled);
            janela.Achar<TextBox>("CampoSenha").Text = "x";
            Assert.True(janela.Achar<Button>("BotaoEnviar").IsEffectivelyEnabled);

            janela.Close();
        });
    }

    [Fact]
    public async Task Login_valido_leva_a_tela_inicial_com_empresa_usuario_conectado_e_a_navegacao_so_com_o_que_existe()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = ambiente.Abrir();

            await EntrarComoAnaAsync(ambiente, janela);

            Assert.IsType<InicialViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.Equal("Loja Demonstração", janela.Achar<TextBlock>("NomeDaEmpresa").Text);
            Assert.Equal("Ana Souza", janela.Achar<TextBlock>("NomeDoUsuario").Text);
            Assert.Equal("Conectado", janela.Achar<TextBlock>("TextoDaConexao").Text);
            Assert.True(janela.Achar<Button>("BotaoNavegacaoPedidos").IsEffectivelyVisible);
            Assert.True(janela.Achar<Button>("BotaoNavegacaoClientes").IsEffectivelyVisible);
            Assert.True(janela.Achar<Button>("BotaoNavegacaoProdutos").IsEffectivelyVisible);
            Assert.True(janela.Achar<Button>("BotaoSincronizarAgora").IsEffectivelyVisible);
            Assert.True(Assert.IsType<InicialViewModel>(janela.ViewModelDaJanela.Tela).NaSecaoPedidos);
            Assert.True(janela.Achar<Button>("BotaoSair").IsEffectivelyVisible);
            Assert.False(janela.Achar<Border>("FaixaSemConexao").IsEffectivelyVisible);
            Assert.False(janela.Achar<Border>("FaixaDeSessaoVencida").IsEffectivelyVisible);
            Assert.Equal($"OpusDom Desktop v{FonteDeVersao.Declarada()}", janela.Achar<TextBlock>("TextoDoRodape").Text);
            Assert.Equal(Ambiente.TokenDeTeste, ambiente.Nucleo.Cofre.Ler("token"));

            janela.Close();
        });
    }

    [Fact]
    public async Task Com_verificacao_em_duas_etapas_aparece_o_campo_do_codigo_e_confirmar_leva_a_tela_inicial()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var servidor = ambiente.Nucleo.Manipulador;
            servidor.Responder("POST", "/api/mobile/v1/login", HttpStatusCode.OK, "{\"requer_2fa\":true,\"desafio\":\"desafio-abc\"}");
            servidor.Responder("POST", "/api/mobile/v1/login/2fa", HttpStatusCode.OK, ambiente.Nucleo.RespostaDeLoginSemDoisFatores());
            servidor.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.OK, Ambiente.RespostaDoPerfil);
            var janela = ambiente.Abrir();

            await PreencherEEnviarAsync(janela);

            var login = Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.True(login.SegundaEtapa);
            Assert.True(janela.Achar<TextBox>("CampoCodigo").IsEffectivelyVisible);
            Assert.False(janela.Achar<TextBox>("CampoSenha").IsEffectivelyVisible);
            Assert.Equal("Confirmar", janela.Achar<Button>("BotaoEnviar").Content);
            Assert.False(janela.Achar<Button>("BotaoEnviar").IsEffectivelyEnabled);
            Assert.Equal(string.Empty, login.Senha);

            janela.Achar<TextBox>("CampoCodigo").Text = "123456";
            AuxiliarDeInterface.Assentar();
            Assert.True(janela.Achar<Button>("BotaoEnviar").IsEffectivelyEnabled);
            await ((IAsyncRelayCommand)login.EnviarCommand).ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.IsType<InicialViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.Equal("Ana Souza", janela.Achar<TextBlock>("NomeDoUsuario").Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task Voltar_da_segunda_etapa_reabre_a_primeira_sem_o_codigo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Nucleo.Manipulador.Responder("POST", "/api/mobile/v1/login", HttpStatusCode.OK, "{\"requer_2fa\":true,\"desafio\":\"d\"}");
            var janela = ambiente.Abrir();
            await PreencherEEnviarAsync(janela);
            var login = Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);
            login.Codigo = "123";

            login.VoltarParaCredenciaisCommand.Execute(null);
            AuxiliarDeInterface.Assentar();

            Assert.False(login.SegundaEtapa);
            Assert.Equal(string.Empty, login.Codigo);
            Assert.True(janela.Achar<TextBox>("CampoSenha").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task Erro_do_servidor_aparece_abaixo_do_formulario_e_a_tela_continua_no_login()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Nucleo.Manipulador.Responder("POST", "/api/mobile/v1/login", HttpStatusCode.UnprocessableEntity,
                "{\"message\":\"As credenciais informadas não conferem.\"}");
            var janela = ambiente.Abrir();

            await PreencherEEnviarAsync(janela, senha: "errada");

            Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);
            var mensagem = janela.Achar<TextBlock>("MensagemDeErroDoLogin");
            Assert.True(mensagem.IsEffectivelyVisible);
            Assert.Equal("As credenciais informadas não conferem.", mensagem.Text);
            Assert.True(janela.Achar<Button>("BotaoEnviar").IsEffectivelyEnabled);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sem_conexao_ao_entrar_mostra_a_mensagem_de_primeira_entrada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Nucleo.Manipulador.SemRede = true;
            var janela = ambiente.Abrir();

            await PreencherEEnviarAsync(janela);

            Assert.Equal(
                "Sem conexão com o servidor. Conecte-se à internet para entrar pela primeira vez.",
                janela.Achar<TextBlock>("MensagemDeErroDoLogin").Text);
            Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_botao_fica_desabilitado_enquanto_envia_e_o_texto_muda()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var liberar = new TaskCompletionSource();
            ambiente.Nucleo.Manipulador.Responder("POST", "/api/mobile/v1/login", async (_, _) =>
            {
                await liberar.Task;

                return ManipuladorSimulado.Resposta(HttpStatusCode.UnprocessableEntity, "{\"message\":\"Falhou.\"}");
            });
            var janela = ambiente.Abrir();
            janela.Achar<TextBox>("CampoEmpresa").Text = "loja-demo";
            janela.Achar<TextBox>("CampoEmail").Text = "ana@demonstracao.test";
            janela.Achar<TextBox>("CampoSenha").Text = "x";
            var login = Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);

            var envio = ((IAsyncRelayCommand)login.EnviarCommand).ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.True(login.Enviando);
            Assert.False(janela.Achar<Button>("BotaoEnviar").IsEffectivelyEnabled);
            Assert.Equal("Entrando", janela.Achar<Button>("BotaoEnviar").Content);
            Assert.False(login.EnviarCommand.CanExecute(null));

            liberar.SetResult();
            await envio;
            AuxiliarDeInterface.Assentar();

            Assert.False(login.Enviando);
            Assert.True(janela.Achar<Button>("BotaoEnviar").IsEffectivelyEnabled);
            Assert.Equal("Entrar", janela.Achar<Button>("BotaoEnviar").Content);

            janela.Close();
        });
    }

    [Fact]
    public async Task Enter_no_campo_da_senha_envia_o_formulario()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Nucleo.ConfigurarLoginNormal();
            var janela = ambiente.Abrir();
            janela.Achar<TextBox>("CampoEmpresa").Text = "loja-demo";
            janela.Achar<TextBox>("CampoEmail").Text = "ana@demonstracao.test";
            var senha = janela.Achar<TextBox>("CampoSenha");
            senha.Text = "senha-da-ana-123";
            senha.Focus();
            AuxiliarDeInterface.Assentar();

            janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            for (var tentativa = 0; tentativa < 200 && janela.ViewModelDaJanela.Tela is LoginViewModel; tentativa++)
            {
                await Task.Delay(10);
                AuxiliarDeInterface.Assentar();
            }

            Assert.IsType<InicialViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.Equal(1, ambiente.Nucleo.Manipulador.Quantidade("POST", "/api/mobile/v1/login"));

            janela.Close();
        });
    }

    [Fact]
    public async Task Abrir_com_sessao_gravada_e_sem_rede_vai_direto_a_tela_inicial_com_a_faixa_offline()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Nucleo.ConfigurarLoginNormal();
            await ambiente.Nucleo.EntrarComoAnaAsync();
            ambiente.Nucleo.Manipulador.SemRede = true;
            ambiente.Nucleo.Manipulador.Requisicoes.Clear();

            var janela = ambiente.Abrir();

            Assert.IsType<InicialViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.Equal("Loja Demonstração", janela.Achar<TextBlock>("NomeDaEmpresa").Text);
            Assert.Equal("Verificando conexão", janela.Achar<TextBlock>("TextoDaConexao").Text);

            await janela.ViewModelDaJanela.IniciarAsync();
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Sem conexão", janela.Achar<TextBlock>("TextoDaConexao").Text);
            var faixa = janela.Achar<Border>("FaixaSemConexao");
            Assert.True(faixa.IsEffectivelyVisible);
            Assert.Equal("Trabalhando sem conexão", janela.Achar<TextBlock>("TextoDaFaixaSemConexao").Text);
            Assert.False(janela.Achar<Border>("FaixaDeSessaoVencida").IsEffectivelyVisible);
            Assert.Equal("Ana Souza", janela.Achar<TextBlock>("NomeDoUsuario").Text);
            Assert.Equal(EstadoDeConexao.SemConexao, ambiente.Monitor.Estado);
            Assert.True(ambiente.Agendador.Ativo);

            janela.Close();
        });
    }

    [Fact]
    public async Task Ao_abrir_com_internet_o_perfil_e_renovado_e_o_indicador_vira_conectado_e_a_faixa_some()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Nucleo.ConfigurarLoginNormal();
            await ambiente.Nucleo.EntrarComoAnaAsync();
            ambiente.Nucleo.Manipulador.SemRede = true;
            var janela = ambiente.Abrir();
            await janela.ViewModelDaJanela.IniciarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.True(janela.Achar<Border>("FaixaSemConexao").IsEffectivelyVisible);

            ambiente.Nucleo.Manipulador.SemRede = false;
            ambiente.Nucleo.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, "{}");
            await ambiente.Agendador.Disparar();
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Conectado", janela.Achar<TextBlock>("TextoDaConexao").Text);
            Assert.False(janela.Achar<Border>("FaixaSemConexao").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sessao_vencida_mostra_a_faixa_com_entrar_que_reabre_o_login_sem_apagar_dados()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Nucleo.ConfigurarLoginNormal();
            await ambiente.Nucleo.EntrarComoAnaAsync();
            ambiente.Nucleo.Banco.GravarConfiguracao("dado_local", "pedido-offline-pendente");
            ambiente.Nucleo.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, "{\"message\":\"Unauthenticated.\"}");
            var janela = ambiente.Abrir();

            await janela.ViewModelDaJanela.IniciarAsync();
            AuxiliarDeInterface.Assentar();

            Assert.IsType<InicialViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.True(janela.Achar<Border>("FaixaDeSessaoVencida").IsEffectivelyVisible);
            Assert.Equal("Entrar", janela.Achar<Button>("BotaoEntrarDeNovo").Content);
            Assert.Equal("Ana Souza", janela.Achar<TextBlock>("NomeDoUsuario").Text);
            Assert.Equal("pedido-offline-pendente", ambiente.Nucleo.Banco.LerConfiguracao("dado_local"));
            Assert.Equal(Ambiente.TokenDeTeste, ambiente.Nucleo.Cofre.Ler("token"));

            var inicial = (InicialViewModel)janela.ViewModelDaJanela.Tela;
            Assert.Equal("Sua sessão venceu. Entre de novo para sincronizar.", janela.Achar<TextBlock>("TextoDaFaixaDeSessaoVencida").Text);
            inicial.EntrarDeNovoCommand.Execute(null);
            AuxiliarDeInterface.Assentar();

            var login = Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.Equal("loja-demo", login.Empresa);
            Assert.Equal("ana@demonstracao.test", login.Email);
            Assert.True(janela.Achar<Button>("BotaoCancelarLogin").IsEffectivelyVisible);
            Assert.Equal("pedido-offline-pendente", ambiente.Nucleo.Banco.LerConfiguracao("dado_local"));

            login.CancelarCommand.Execute(null);
            AuxiliarDeInterface.Assentar();
            Assert.IsType<InicialViewModel>(janela.ViewModelDaJanela.Tela);

            janela.Close();
        });
    }

    [Fact]
    public async Task Entrar_de_novo_com_a_sessao_vencida_volta_para_a_tela_inicial_em_dia()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Nucleo.ConfigurarLoginNormal();
            await ambiente.Nucleo.EntrarComoAnaAsync();
            ambiente.Nucleo.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, "{}");
            var janela = ambiente.Abrir();
            await janela.ViewModelDaJanela.IniciarAsync();
            ((InicialViewModel)janela.ViewModelDaJanela.Tela).EntrarDeNovoCommand.Execute(null);
            AuxiliarDeInterface.Assentar();
            ambiente.Nucleo.ConfigurarLoginNormal();

            await PreencherEEnviarAsync(janela);

            Assert.IsType<InicialViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.False(janela.Achar<Border>("FaixaDeSessaoVencida").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task Login_de_outra_conta_pela_faixa_de_sessao_vencida_mostra_o_erro_e_o_caminho_e_sair()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Nucleo.ConfigurarLoginNormal();
            await ambiente.Nucleo.EntrarComoAnaAsync();
            ambiente.Nucleo.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, "{}");
            var janela = ambiente.Abrir();
            await janela.ViewModelDaJanela.IniciarAsync();
            ((InicialViewModel)janela.ViewModelDaJanela.Tela).EntrarDeNovoCommand.Execute(null);
            AuxiliarDeInterface.Assentar();
            ambiente.Nucleo.Manipulador.Responder("POST", "/api/mobile/v1/login", HttpStatusCode.OK,
                Ambiente.RespostaDeLoginDe("tok_OUTRA_CONTA_1", 8, "Bruno Lima", "loja-demo", "Loja Demonstração"));

            await PreencherEEnviarAsync(janela, email: "bruno@demonstracao.test");

            Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.Equal(
                "Este computador está com a conta de Ana Souza (Loja Demonstração). Use \"Sair\" antes de entrar com outra conta.",
                janela.Achar<TextBlock>("MensagemDeErroDoLogin").Text);
            Assert.Equal(Ambiente.TokenDeTeste, ambiente.Nucleo.Cofre.Ler("token"));

            // O caminho para trocar de conta: "Cancelar" volta à tela inicial, onde o "Sair" apaga tudo e libera o login de outra conta.
            ((LoginViewModel)janela.ViewModelDaJanela.Tela).CancelarCommand.Execute(null);
            AuxiliarDeInterface.Assentar();
            ambiente.Dialogos.RespostaDaConfirmacao = true;
            await ((IAsyncRelayCommand)((InicialViewModel)janela.ViewModelDaJanela.Tela).SairCommand).ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();
            Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);
            ambiente.Nucleo.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.OK,
                "{\"usuario\":{\"id\":8,\"nome\":\"Bruno Lima\",\"email\":\"bruno@demonstracao.test\"},\"tenant\":{\"id\":\"loja-demo\",\"nome\":\"Loja Demonstração\"},\"permissoes\":[]}");

            await PreencherEEnviarAsync(janela, email: "bruno@demonstracao.test");

            var inicial = Assert.IsType<InicialViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.Equal("Bruno Lima", inicial.UsuarioNome);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sair_pede_confirmacao_e_se_o_usuario_desiste_nada_e_apagado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Nucleo.ConfigurarLoginNormal();
            await ambiente.Nucleo.EntrarComoAnaAsync();
            var janela = ambiente.Abrir();
            ambiente.Dialogos.RespostaDaConfirmacao = false;

            await ((IAsyncRelayCommand)((InicialViewModel)janela.ViewModelDaJanela.Tela).SairCommand).ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            var pergunta = Assert.Single(ambiente.Dialogos.Confirmacoes);
            Assert.Equal("Sair apaga os dados deste computador. Continuar?", pergunta.Mensagem);
            Assert.IsType<InicialViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.Equal(Ambiente.TokenDeTeste, ambiente.Nucleo.Cofre.Ler("token"));
            Assert.NotNull(ambiente.Nucleo.Sessao.SessaoAtual);
            Assert.Equal(0, ambiente.Nucleo.Manipulador.Quantidade("POST", "/api/mobile/v1/logout"));

            janela.Close();
        });
    }

    [Fact]
    public async Task Sair_confirmado_apaga_banco_e_cofre_e_volta_ao_login()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Nucleo.ConfigurarLoginNormal();
            await ambiente.Nucleo.EntrarComoAnaAsync();
            ambiente.Nucleo.Banco.GravarConfiguracao("dado_local", "x");
            var janela = ambiente.Abrir();
            ambiente.Dialogos.RespostaDaConfirmacao = true;

            await ((IAsyncRelayCommand)((InicialViewModel)janela.ViewModelDaJanela.Tela).SairCommand).ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            var login = Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.Equal(string.Empty, login.Empresa);
            Assert.Null(ambiente.Nucleo.Cofre.Ler("token"));
            Assert.Null(ambiente.Nucleo.Banco.LerConfiguracao("dado_local"));
            Assert.Null(ambiente.Nucleo.Sessao.SessaoAtual);
            Assert.Equal(1, ambiente.Nucleo.Manipulador.Quantidade("POST", "/api/mobile/v1/logout"));
            Assert.True(janela.Achar<TextBox>("CampoEmpresa").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sair_confirmado_sem_internet_tambem_apaga_tudo_e_volta_ao_login()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Nucleo.ConfigurarLoginNormal();
            await ambiente.Nucleo.EntrarComoAnaAsync();
            ambiente.Nucleo.Banco.GravarConfiguracao("dado_local", "x");
            var janela = ambiente.Abrir();
            ambiente.Dialogos.RespostaDaConfirmacao = true;
            ambiente.Nucleo.Manipulador.SemRede = true;

            await ((IAsyncRelayCommand)((InicialViewModel)janela.ViewModelDaJanela.Tela).SairCommand).ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.Null(ambiente.Nucleo.Cofre.Ler("token"));
            Assert.Null(ambiente.Nucleo.Banco.LerConfiguracao("dado_local"));
            Assert.Null(ambiente.Nucleo.Sessao.SessaoAtual);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sobre_abre_pelo_rodape_sem_slogan()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = ambiente.Abrir();

            await ((IAsyncRelayCommand)janela.ViewModelDaJanela.MostrarSobreCommand).ExecuteAsync(null);

            Assert.Equal(1, ambiente.Dialogos.AberturasDoSobre);
            Assert.Equal("Sobre", janela.Achar<Button>("BotaoSobre").Content);
            Assert.Equal("Um produto OpusDom", InformacoesDoProduto.TextoDaEditora);
            Assert.Equal($"Versão {FonteDeVersao.Declarada()}", InformacoesDoProduto.TextoDaVersao);
            Assert.DoesNotContain("Clareza", InformacoesDoProduto.Nome + InformacoesDoProduto.TextoDaEditora + InformacoesDoProduto.TextoDaVersao, StringComparison.Ordinal);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_link_Servidor_abre_o_dialogo_e_a_tela_mostra_o_novo_endereco()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Dialogos.NovaUrlDoServidor = "http://192.168.0.10:8000/";
            var janela = ambiente.Abrir();
            var login = Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);

            await ((IAsyncRelayCommand)login.EditarServidorCommand).ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal(1, ambiente.Dialogos.AberturasDoServidor);
            Assert.Equal("Servidor: http://192.168.0.10:8000", janela.Achar<TextBlock>("TextoDoServidor").Text);

            janela.Close();
        });
    }
}
