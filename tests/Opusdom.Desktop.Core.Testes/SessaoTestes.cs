using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Api;
using Opusdom.Desktop.Core.Sessao;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class SessaoTestes
{
    private const string UrlDeLogin = "/api/mobile/v1/login";

    private static bool ArquivosDaPastaContem(string pasta, string texto)
    {
        var alvo = Encoding.UTF8.GetBytes(texto);

        return Directory.EnumerateFiles(pasta, "*", SearchOption.AllDirectories)
            .Select(arquivo =>
            {
                try
                {
                    using var fluxo = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var memoria = new MemoryStream();
                    fluxo.CopyTo(memoria);

                    return memoria.ToArray();
                }
                catch (FileNotFoundException)
                {
                    // Os arquivos -wal e -shm do SQLite somem quando a última conexão fecha, entre listar e abrir.
                    return [];
                }
            })
            .Any(bytes => bytes.AsSpan().IndexOf(alvo) >= 0);
    }

    [Fact]
    public async Task Login_sem_2fa_grava_a_sessao_e_guarda_o_token_so_no_cofre()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();
        var avisos = 0;
        ambiente.Sessao.Alterada += () => avisos++;

        var resultado = await ambiente.EntrarComoAnaAsync();

        var concluido = Assert.IsType<ResultadoDoLogin.Concluido>(resultado);
        Assert.Equal("Ana Souza", concluido.Sessao.UsuarioNome);
        Assert.Equal("Loja Demonstração", concluido.Sessao.TenantNome);
        Assert.Equal("loja-demo", concluido.Sessao.TenantId);
        Assert.Equal(7, concluido.Sessao.UsuarioId);
        Assert.Equal(["tenant.pedidos-venda.ver", "tenant.pedidos-venda.gerenciar"], concluido.Sessao.Permissoes);
        Assert.False(concluido.Sessao.Vencida);
        Assert.Equal(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero), concluido.Sessao.ExpiraEm);
        Assert.Equal(ambiente.Relogio.GetUtcNow(), concluido.Sessao.PerfilAtualizadoEm);
        Assert.Equal(Ambiente.TokenDeTeste, ambiente.Cofre.Ler("token"));
        Assert.Same(concluido.Sessao, ambiente.Sessao.SessaoAtual);
        Assert.True(avisos >= 1);
    }

    [Fact]
    public async Task Login_envia_empresa_email_senha_e_o_nome_do_dispositivo_e_depois_chama_me_com_o_token()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();

        await ambiente.EntrarComoAnaAsync();

        var login = ambiente.Manipulador.Requisicoes[0];
        Assert.Equal("POST", login.Metodo);
        Assert.Equal(UrlDeLogin, login.Caminho);
        Assert.False(login.Cabecalhos.ContainsKey("Authorization"));
        Assert.Contains("\"tenant\":\"loja-demo\"", login.Corpo, StringComparison.Ordinal);
        Assert.Contains("\"email\":\"ana@demonstracao.test\"", login.Corpo, StringComparison.Ordinal);
        Assert.Contains("\"password\":\"senha-da-ana-123\"", login.Corpo, StringComparison.Ordinal);
        Assert.Contains("\"device_name\":\"OpusDom Desktop (MAQUINA-01)\"", login.Corpo, StringComparison.Ordinal);

        var me = ambiente.Manipulador.Requisicoes[1];
        Assert.Equal("/api/mobile/v1/me", me.Caminho);
        Assert.Equal("Bearer " + Ambiente.TokenDeTeste, me.Cabecalhos["Authorization"]);
    }

    [Fact]
    public async Task Login_com_2fa_pede_o_codigo_e_a_segunda_etapa_conclui()
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.Responder("POST", UrlDeLogin, HttpStatusCode.OK, "{\"requer_2fa\":true,\"desafio\":\"desafio-abc\"}");
        ambiente.Manipulador.Responder("POST", UrlDeLogin + "/2fa", HttpStatusCode.OK, ambiente.RespostaDeLoginSemDoisFatores());
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.OK, Ambiente.RespostaDoPerfil);

        var primeira = await ambiente.EntrarComoAnaAsync();

        var pedido = Assert.IsType<ResultadoDoLogin.Requer2Fa>(primeira);
        Assert.Equal("desafio-abc", pedido.Desafio);
        Assert.Null(ambiente.Sessao.SessaoAtual);
        Assert.Null(ambiente.Cofre.Ler("token"));

        var segunda = await ambiente.Sessao.ConcluirSegundoFatorAsync(pedido.Desafio, " 123456 ");

        Assert.IsType<ResultadoDoLogin.Concluido>(segunda);
        Assert.Equal(Ambiente.TokenDeTeste, ambiente.Cofre.Ler("token"));
        var corpo = ambiente.Manipulador.Requisicoes.First(r => r.Caminho == UrlDeLogin + "/2fa").Corpo;
        Assert.Contains("\"desafio\":\"desafio-abc\"", corpo, StringComparison.Ordinal);
        Assert.Contains("\"codigo\":\"123456\"", corpo, StringComparison.Ordinal);
        Assert.Contains("\"device_name\":\"OpusDom Desktop (MAQUINA-01)\"", corpo, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Senha_errada_422_vira_erro_com_a_mensagem_do_servidor_e_nao_grava_nada()
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.Responder("POST", UrlDeLogin, HttpStatusCode.UnprocessableEntity,
            "{\"message\":\"As credenciais informadas não conferem.\",\"errors\":{\"email\":[\"As credenciais informadas não conferem.\"]}}");

        var resultado = await ambiente.EntrarComoAnaAsync();

        var erro = Assert.IsType<ResultadoDoLogin.Erro>(resultado);
        Assert.Equal("As credenciais informadas não conferem.", erro.Mensagem);
        Assert.False(erro.SemConexao);
        Assert.Null(ambiente.Sessao.SessaoAtual);
        Assert.Null(ambiente.Cofre.Ler("token"));
    }

    [Fact]
    public async Task Codigo_2fa_errado_422_vira_erro_com_a_mensagem_do_servidor()
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.Responder("POST", UrlDeLogin + "/2fa", HttpStatusCode.UnprocessableEntity, "{\"message\":\"Código de verificação inválido.\"}");

        var resultado = await ambiente.Sessao.ConcluirSegundoFatorAsync("d", "000000");

        Assert.Equal("Código de verificação inválido.", Assert.IsType<ResultadoDoLogin.Erro>(resultado).Mensagem);
    }

    [Fact]
    public async Task Muitas_tentativas_429_vira_erro_em_portugues_respeitando_o_retry_after()
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.Responder("POST", UrlDeLogin, HttpStatusCode.TooManyRequests, "{\"message\":\"Too Many Attempts.\"}");

        var semEspera = Assert.IsType<ResultadoDoLogin.Erro>(await ambiente.EntrarComoAnaAsync());
        Assert.Equal("Muitas tentativas, tente em instantes.", semEspera.Mensagem);

        ambiente.Manipulador.Responder("POST", UrlDeLogin, HttpStatusCode.TooManyRequests, "{}", ("Retry-After", "30"));
        var comEspera = Assert.IsType<ResultadoDoLogin.Erro>(await ambiente.EntrarComoAnaAsync());
        Assert.Equal("Muitas tentativas, tente em 30 segundos.", comEspera.Mensagem);
        Assert.Equal(TimeSpan.FromSeconds(30), comEspera.EsperarPor);
    }

    [Fact]
    public async Task Sem_rede_o_login_vira_erro_de_sem_conexao_e_nao_lanca()
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.SemRede = true;

        var resultado = await ambiente.EntrarComoAnaAsync();

        var erro = Assert.IsType<ResultadoDoLogin.Erro>(resultado);
        Assert.True(erro.SemConexao);
        Assert.Equal("Sem conexão com o servidor. Conecte-se à internet para entrar pela primeira vez.", erro.Mensagem);
    }

    [Fact]
    public async Task Resposta_de_login_sem_token_nem_2fa_vira_erro()
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.Responder("POST", UrlDeLogin, HttpStatusCode.OK, "{\"usuario\":{\"id\":1,\"nome\":\"x\",\"email\":\"x@y.z\"}}");

        var resultado = await ambiente.EntrarComoAnaAsync();

        Assert.IsType<ResultadoDoLogin.Erro>(resultado);
        Assert.Null(ambiente.Sessao.SessaoAtual);
    }

    [Fact]
    public async Task O_token_nunca_aparece_no_banco_nem_em_texto_de_objeto_nem_em_mensagem_de_erro()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();

        var resultado = await ambiente.EntrarComoAnaAsync();
        await ambiente.Sessao.AtualizarPerfilAsync();
        await ambiente.Sessao.SairAsync();
        ambiente.Manipulador.Responder("POST", UrlDeLogin, HttpStatusCode.UnprocessableEntity, "{\"message\":\"Falhou.\"}");
        var erro = await ambiente.EntrarComoAnaAsync();

        // Entra de novo para o banco ter de novo a sessão e o arquivo ser lido com ela dentro.
        ambiente.ConfigurarLoginNormal();
        var concluido = Assert.IsType<ResultadoDoLogin.Concluido>(await ambiente.EntrarComoAnaAsync());
        await ambiente.Sessao.AtualizarPerfilAsync();

        Assert.Equal(Ambiente.TokenDeTeste, ambiente.Cofre.Ler("token"));
        Assert.False(ArquivosDaPastaContem(ambiente.Pasta, Ambiente.TokenDeTeste), "O token apareceu em algum arquivo do banco local.");
        Assert.True(ArquivosDaPastaContem(ambiente.Pasta, "Ana Souza"), "Controle do teste: o banco devia ter a sessão.");
        foreach (var texto in new[] { resultado.ToString()!, erro.ToString()!, concluido.ToString()!, concluido.Sessao.ToString(), ambiente.Sessao.ToString(), ambiente.Api.ToString() })
        {
            Assert.DoesNotContain(Ambiente.TokenDeTeste, texto, StringComparison.Ordinal);
            Assert.DoesNotContain("senha-da-ana-123", texto, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_senha_e_o_codigo_2fa_nao_ficam_no_banco()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();
        await ambiente.EntrarComoAnaAsync();
        await ambiente.Sessao.ConcluirSegundoFatorAsync("d", "654321");

        Assert.False(ArquivosDaPastaContem(ambiente.Pasta, "senha-da-ana-123"));
        Assert.False(ArquivosDaPastaContem(ambiente.Pasta, "654321"));
    }

    [Fact]
    public async Task Atualizar_perfil_renova_permissoes_e_nomes_e_a_data()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();
        await ambiente.EntrarComoAnaAsync();
        ambiente.Relogio.Avancar(TimeSpan.FromHours(2));
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.OK,
            "{\"usuario\":{\"id\":7,\"nome\":\"Ana S. Souza\",\"email\":\"ana@demonstracao.test\"},\"tenant\":{\"id\":\"loja-demo\",\"nome\":\"Loja Demonstração Matriz\"},\"permissoes\":[\"tenant.pedidos-venda.ver\"]}");

        var resultado = await ambiente.Sessao.AtualizarPerfilAsync();

        Assert.Equal(ResultadoDaAtualizacao.Atualizado, resultado);
        var sessao = ambiente.Sessao.SessaoAtual!;
        Assert.Equal("Ana S. Souza", sessao.UsuarioNome);
        Assert.Equal("Loja Demonstração Matriz", sessao.TenantNome);
        Assert.Equal(["tenant.pedidos-venda.ver"], sessao.Permissoes);
        Assert.Equal(ambiente.Relogio.GetUtcNow(), sessao.PerfilAtualizadoEm);
    }

    [Fact]
    public async Task Atualizar_perfil_sem_rede_mantem_a_sessao_como_estava()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();
        await ambiente.EntrarComoAnaAsync();
        var antes = ambiente.Sessao.SessaoAtual;
        ambiente.Manipulador.SemRede = true;

        var resultado = await ambiente.Sessao.AtualizarPerfilAsync();

        Assert.Equal(ResultadoDaAtualizacao.SemConexao, resultado);
        Assert.Same(antes, ambiente.Sessao.SessaoAtual);
        Assert.False(ambiente.Sessao.SessaoAtual!.Vencida);
    }

    [Fact]
    public async Task Atualizar_perfil_sem_sessao_nao_chama_o_servidor()
    {
        using var ambiente = new Ambiente();

        Assert.Equal(ResultadoDaAtualizacao.SemSessao, await ambiente.Sessao.AtualizarPerfilAsync());
        Assert.Empty(ambiente.Manipulador.Requisicoes);
    }

    [Fact]
    public async Task Um_401_marca_a_sessao_como_vencida_sem_apagar_banco_nem_cofre()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();
        await ambiente.EntrarComoAnaAsync();
        ambiente.Banco.GravarConfiguracao("dado_local", "pedido-offline-pendente");
        var avisos = 0;
        ambiente.Sessao.Alterada += () => avisos++;
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, "{\"message\":\"Unauthenticated.\"}");

        var resultado = await ambiente.Sessao.AtualizarPerfilAsync();

        Assert.Equal(ResultadoDaAtualizacao.SessaoVencida, resultado);
        Assert.True(ambiente.Sessao.SessaoAtual!.Vencida);
        Assert.Equal("Ana Souza", ambiente.Sessao.SessaoAtual.UsuarioNome);
        Assert.Equal(1, avisos);
        Assert.Equal(Ambiente.TokenDeTeste, ambiente.Cofre.Ler("token"));
        Assert.Equal("pedido-offline-pendente", ambiente.Banco.LerConfiguracao("dado_local"));

        // Reabrir o app: a sessão volta vencida, com os dados locais de pé.
        var outro = new ServicoDeSessao(ambiente.Api, ambiente.Banco, ambiente.Cofre, "OpusDom Desktop (MAQUINA-01)", ambiente.Relogio);
        outro.Restaurar();
        Assert.True(outro.SessaoAtual!.Vencida);
        Assert.Equal("Ana Souza", outro.SessaoAtual.UsuarioNome);
    }

    [Fact]
    public async Task Restaurar_devolve_a_sessao_gravada_sem_internet()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();
        await ambiente.EntrarComoAnaAsync();

        var reaberto = new ServicoDeSessao(ambiente.Api, ambiente.Banco, ambiente.Cofre, "OpusDom Desktop (MAQUINA-01)", ambiente.Relogio);
        ambiente.Manipulador.SemRede = true;
        reaberto.Restaurar();

        var sessao = reaberto.SessaoAtual!;
        Assert.Equal("Ana Souza", sessao.UsuarioNome);
        Assert.Equal("Loja Demonstração", sessao.TenantNome);
        Assert.False(sessao.Vencida);
        Assert.Equal(["tenant.pedidos-venda.ver", "tenant.pedidos-venda.gerenciar"], sessao.Permissoes);
        Assert.Equal(ambiente.Relogio.GetUtcNow(), sessao.PerfilAtualizadoEm);
    }

    [Fact]
    public async Task Restaurar_com_o_token_ausente_do_cofre_volta_vencida_sem_apagar_o_banco()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();
        await ambiente.EntrarComoAnaAsync();
        ambiente.Cofre.Apagar("token");

        var reaberto = new ServicoDeSessao(ambiente.Api, ambiente.Banco, ambiente.Cofre, "OpusDom Desktop (MAQUINA-01)", ambiente.Relogio);
        reaberto.Restaurar();

        Assert.True(reaberto.SessaoAtual!.Vencida);
    }

    [Fact]
    public void Restaurar_sem_nada_gravado_nao_tem_sessao()
    {
        using var ambiente = new Ambiente();

        ambiente.Sessao.Restaurar();

        Assert.Null(ambiente.Sessao.SessaoAtual);
    }

    [Fact]
    public async Task Sair_revoga_o_token_e_apaga_banco_e_cofre()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();
        await ambiente.EntrarComoAnaAsync();
        ambiente.Banco.GravarConfiguracao("dado_local", "x");
        var avisos = 0;
        ambiente.Sessao.Alterada += () => avisos++;

        await ambiente.Sessao.SairAsync();

        var logout = ambiente.Manipulador.Requisicoes.Last();
        Assert.Equal("POST", logout.Metodo);
        Assert.Equal("/api/mobile/v1/logout", logout.Caminho);
        Assert.Equal("Bearer " + Ambiente.TokenDeTeste, logout.Cabecalhos["Authorization"]);
        Assert.Null(ambiente.Sessao.SessaoAtual);
        Assert.Null(ambiente.Cofre.Ler("token"));
        Assert.Null(ambiente.Banco.LerConfiguracao("dado_local"));
        Assert.Equal(1, avisos);
        var reaberto = new ServicoDeSessao(ambiente.Api, ambiente.Banco, ambiente.Cofre, "OpusDom Desktop (MAQUINA-01)", ambiente.Relogio);
        reaberto.Restaurar();
        Assert.Null(reaberto.SessaoAtual);
    }

    [Fact]
    public async Task Sair_apaga_banco_e_cofre_mesmo_se_a_revogacao_falhar_por_rede()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();
        await ambiente.EntrarComoAnaAsync();
        ambiente.Banco.GravarConfiguracao("dado_local", "x");
        ambiente.Manipulador.SemRede = true;

        await ambiente.Sessao.SairAsync();

        Assert.Equal(1, ambiente.Manipulador.Quantidade("POST", "/api/mobile/v1/logout"));
        Assert.Null(ambiente.Sessao.SessaoAtual);
        Assert.Null(ambiente.Cofre.Ler("token"));
        Assert.Null(ambiente.Banco.LerConfiguracao("dado_local"));
        Assert.False(ArquivosDaPastaContem(ambiente.Pasta, "Ana Souza"));
    }

    [Fact]
    public async Task Sair_apaga_tudo_tambem_se_o_servidor_responder_erro_ou_401()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();
        await ambiente.EntrarComoAnaAsync();
        ambiente.Manipulador.Responder("POST", "/api/mobile/v1/logout", HttpStatusCode.Unauthorized, "{}");

        await ambiente.Sessao.SairAsync();

        Assert.Null(ambiente.Sessao.SessaoAtual);
        Assert.Null(ambiente.Cofre.Ler("token"));
    }

    [Fact]
    public async Task Sair_sem_sessao_nao_chama_o_servidor_e_nao_falha()
    {
        using var ambiente = new Ambiente();

        await ambiente.Sessao.SairAsync();

        Assert.Empty(ambiente.Manipulador.Requisicoes);
        Assert.Null(ambiente.Sessao.SessaoAtual);
    }

    [Fact]
    public async Task Entrar_de_novo_com_sessao_vencida_troca_a_sessao_sem_apagar_o_resto()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();
        await ambiente.EntrarComoAnaAsync();
        ambiente.Banco.GravarConfiguracao("dado_local", "pedido-offline-pendente");
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, "{}");
        await ambiente.Sessao.AtualizarPerfilAsync();
        Assert.True(ambiente.Sessao.SessaoAtual!.Vencida);

        ambiente.ConfigurarLoginNormal();
        var resultado = await ambiente.EntrarComoAnaAsync();

        Assert.IsType<ResultadoDoLogin.Concluido>(resultado);
        Assert.False(ambiente.Sessao.SessaoAtual!.Vencida);
        Assert.Equal("pedido-offline-pendente", ambiente.Banco.LerConfiguracao("dado_local"));
    }

    private const string TokenDaContaRecusada = "tok_CONTA_RECUSADA_77aa";
    private const string MensagemDeOutraConta = "Este computador está com a conta de Ana Souza (Loja Demonstração). Use \"Sair\" antes de entrar com outra conta.";

    [Theory]
    [InlineData(8L, "loja-demo", "Bruno Lima", "Loja Demonstração")]
    [InlineData(7L, "outra-loja", "Ana Souza", "Outra Loja")]
    public async Task Login_de_outra_conta_com_sessao_gravada_e_recusado_e_nada_muda(long usuarioId, string tenantId, string usuarioNome, string tenantNome)
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();
        await ambiente.EntrarComoAnaAsync();
        ambiente.Banco.GravarConfiguracao("dado_local", "pedido-offline-pendente");
        var antes = ambiente.Sessao.SessaoAtual;
        ambiente.Manipulador.Responder("POST", UrlDeLogin, HttpStatusCode.OK, Ambiente.RespostaDeLoginDe(TokenDaContaRecusada, usuarioId, usuarioNome, tenantId, tenantNome));
        var avisos = 0;
        ambiente.Sessao.Alterada += () => avisos++;

        var resultado = await ambiente.Sessao.EntrarAsync(tenantId, "outra@demonstracao.test", "senha-outra-456");

        Assert.Equal(MensagemDeOutraConta, Assert.IsType<ResultadoDoLogin.Erro>(resultado).Mensagem);
        Assert.Equal(Ambiente.TokenDeTeste, ambiente.Cofre.Ler("token"));
        Assert.Equal(1, ambiente.Cofre.Quantidade);
        Assert.Same(antes, ambiente.Sessao.SessaoAtual);
        Assert.Equal("pedido-offline-pendente", ambiente.Banco.LerConfiguracao("dado_local"));
        Assert.Equal(0, avisos);
        Assert.False(ArquivosDaPastaContem(ambiente.Pasta, TokenDaContaRecusada), "O token da conta recusada apareceu no banco local.");
        Assert.False(ArquivosDaPastaContem(ambiente.Pasta, "Bruno Lima"));

        var reaberto = new ServicoDeSessao(ambiente.Api, ambiente.Banco, ambiente.Cofre, "OpusDom Desktop (MAQUINA-01)", ambiente.Relogio);
        reaberto.Restaurar();
        Assert.Equal("Ana Souza", reaberto.SessaoAtual!.UsuarioNome);
        Assert.Equal("loja-demo", reaberto.SessaoAtual.TenantId);
    }

    [Fact]
    public async Task O_token_da_conta_recusada_e_revogado_com_ele_mesmo_e_falha_na_revogacao_nao_muda_a_recusa()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();
        await ambiente.EntrarComoAnaAsync();
        ambiente.Manipulador.Responder("POST", UrlDeLogin, HttpStatusCode.OK, Ambiente.RespostaDeLoginDe(TokenDaContaRecusada, 8, "Bruno Lima", "loja-demo", "Loja Demonstração"));
        ambiente.Manipulador.Responder("POST", "/api/mobile/v1/logout", HttpStatusCode.Unauthorized, "{}");

        var resultado = await ambiente.EntrarComoAnaAsync();

        Assert.IsType<ResultadoDoLogin.Erro>(resultado);
        var logout = ambiente.Manipulador.Requisicoes.Last(r => r.Caminho == "/api/mobile/v1/logout");
        Assert.Equal("Bearer " + TokenDaContaRecusada, logout.Cabecalhos["Authorization"]);
        // Um 401 na revogação do token recusado não pode vencer a sessão da conta que continua no computador.
        Assert.False(ambiente.Sessao.SessaoAtual!.Vencida);

        ambiente.Manipulador.SemRede = true;
        Assert.IsType<ResultadoDoLogin.Erro>(await ambiente.EntrarComoAnaAsync());
    }

    [Fact]
    public async Task Login_de_outra_conta_na_segunda_etapa_tambem_e_recusado()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();
        await ambiente.EntrarComoAnaAsync();
        ambiente.Manipulador.Responder("POST", UrlDeLogin + "/2fa", HttpStatusCode.OK, Ambiente.RespostaDeLoginDe(TokenDaContaRecusada, 8, "Bruno Lima", "loja-demo", "Loja Demonstração"));

        var resultado = await ambiente.Sessao.ConcluirSegundoFatorAsync("d", "123456");

        Assert.Equal(MensagemDeOutraConta, Assert.IsType<ResultadoDoLogin.Erro>(resultado).Mensagem);
        Assert.Equal(Ambiente.TokenDeTeste, ambiente.Cofre.Ler("token"));
    }

    [Fact]
    public async Task Mesma_conta_com_sessao_vencida_entra_e_troca_o_token_sem_apagar_nada()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();
        await ambiente.EntrarComoAnaAsync();
        ambiente.Banco.GravarConfiguracao("dado_local", "pedido-offline-pendente");
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, "{}");
        await ambiente.Sessao.AtualizarPerfilAsync();
        Assert.True(ambiente.Sessao.SessaoAtual!.Vencida);
        ambiente.Manipulador.Responder("POST", UrlDeLogin, HttpStatusCode.OK, Ambiente.RespostaDeLoginDe("tok_NOVO_DA_ANA_55", 7, "Ana Souza", "loja-demo", "Loja Demonstração"));
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.OK, Ambiente.RespostaDoPerfil);

        var resultado = await ambiente.EntrarComoAnaAsync();

        Assert.IsType<ResultadoDoLogin.Concluido>(resultado);
        Assert.Equal("tok_NOVO_DA_ANA_55", ambiente.Cofre.Ler("token"));
        Assert.False(ambiente.Sessao.SessaoAtual!.Vencida);
        Assert.Equal("pedido-offline-pendente", ambiente.Banco.LerConfiguracao("dado_local"));
    }

    [Fact]
    public async Task Sem_sessao_gravada_qualquer_conta_entra_e_depois_de_sair_outra_conta_tambem()
    {
        using var ambiente = new Ambiente();
        ambiente.ConfigurarLoginNormal();
        await ambiente.EntrarComoAnaAsync();
        await ambiente.Sessao.SairAsync();
        ambiente.Manipulador.Responder("POST", UrlDeLogin, HttpStatusCode.OK, Ambiente.RespostaDeLoginDe("tok_BRUNO_99", 8, "Bruno Lima", "outra-loja", "Outra Loja"));
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.OK,
            "{\"usuario\":{\"id\":8,\"nome\":\"Bruno Lima\",\"email\":\"outra@demonstracao.test\"},\"tenant\":{\"id\":\"outra-loja\",\"nome\":\"Outra Loja\"},\"permissoes\":[]}");

        var resultado = await ambiente.Sessao.EntrarAsync("outra-loja", "outra@demonstracao.test", "senha-outra-456");

        var concluido = Assert.IsType<ResultadoDoLogin.Concluido>(resultado);
        Assert.Equal("Bruno Lima", concluido.Sessao.UsuarioNome);
        Assert.Equal("tok_BRUNO_99", ambiente.Cofre.Ler("token"));
    }
}
