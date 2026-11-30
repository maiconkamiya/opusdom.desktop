using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Api;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class ClienteApiTestes
{
    [Fact]
    public async Task Envia_user_agent_accept_e_o_token_da_sessao_no_bearer()
    {
        using var ambiente = new Ambiente();
        ambiente.Cofre.Gravar("token", "tok_ABC");
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.OK, Ambiente.RespostaDoPerfil);

        var resultado = await ambiente.Api.ObterAsync<Vazio>("/me");

        Assert.True(resultado.Sucesso);
        var requisicao = Assert.Single(ambiente.Manipulador.Requisicoes);
        Assert.Equal("Bearer tok_ABC", requisicao.Cabecalhos["Authorization"]);
        Assert.Equal("OpusDomDesktop/" + VersaoDoApp.Atual, requisicao.Cabecalhos["User-Agent"]);
        Assert.Contains("application/json", requisicao.Cabecalhos["Accept"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sem_sessao_nao_manda_authorization_e_o_idempotency_key_vai_quando_pedido()
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.Responder("POST", "/api/mobile/v1/pedidos", HttpStatusCode.OK, "{}");

        await ambiente.Api.PostarAsync<Vazio>("/pedidos", new { a = 1 }, new OpcoesDaChamada { ChaveDeIdempotencia = "chave-1" });

        var requisicao = Assert.Single(ambiente.Manipulador.Requisicoes);
        Assert.False(requisicao.Cabecalhos.ContainsKey("Authorization"));
        Assert.Equal("chave-1", requisicao.Cabecalhos["Idempotency-Key"]);
        Assert.Contains("\"a\":1", requisicao.Corpo, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Usa_a_url_base_da_configuracao_a_cada_chamada()
    {
        using var ambiente = new Ambiente();
        ambiente.Servidor.TentarAlterar("http://192.168.0.10:8000/", out _);
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.OK, "{}");

        await ambiente.Api.ObterAsync<Vazio>("/me");

        Assert.Equal("/api/mobile/v1/me", ambiente.Manipulador.Requisicoes[0].Caminho);
    }

    [Fact]
    public async Task Erro_422_traz_a_mensagem_do_servidor_o_codigo_e_os_erros_por_campo()
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.Responder("POST", "/api/mobile/v1/x", HttpStatusCode.UnprocessableEntity,
            "{\"message\":\"Os dados são inválidos.\",\"codigo\":\"dados_invalidos\",\"errors\":{\"email\":[\"E-mail inválido.\"]}}");

        var resultado = await ambiente.Api.PostarAsync<Vazio>("/x", new { });

        Assert.Equal(DesfechoDaApi.Erro, resultado.Desfecho);
        var erro = resultado.Erro!;
        Assert.Equal(422, erro.Status);
        Assert.Equal("Os dados são inválidos.", erro.Mensagem);
        Assert.Equal("dados_invalidos", erro.Codigo);
        Assert.Equal(["E-mail inválido."], erro.ErrosPorCampo["email"]);
    }

    [Fact]
    public async Task Sem_mensagem_usa_o_primeiro_erro_de_campo()
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.Responder("POST", "/api/mobile/v1/x", HttpStatusCode.UnprocessableEntity, "{\"errors\":{\"codigo\":[\"Código incorreto.\"]}}");

        var resultado = await ambiente.Api.PostarAsync<Vazio>("/x", new { });

        Assert.Equal("Código incorreto.", resultado.Erro!.Mensagem);
    }

    [Theory]
    [InlineData(401, "{\"message\":\"Unauthenticated.\"}", "Sua sessão venceu. Entre de novo.")]
    [InlineData(404, "{\"message\":\"No query results for model.\"}", "O servidor não encontrou o que o aplicativo pediu.")]
    [InlineData(429, "{\"message\":\"Too Many Attempts.\"}", "Muitas tentativas, tente em instantes.")]
    [InlineData(500, "<html>Bad gateway</html>", "O servidor não conseguiu atender agora. Tente novamente em instantes.")]
    [InlineData(503, "{\"message\":\"Server Error\"}", "O servidor não conseguiu atender agora. Tente novamente em instantes.")]
    [InlineData(403, "", "Você não tem permissão para fazer isto.")]
    public async Task Mensagens_em_ingles_do_laravel_viram_portugues(int status, string corpo, string esperada)
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/x", (HttpStatusCode)status, corpo);

        var resultado = await ambiente.Api.ObterAsync<Vazio>("/x");

        Assert.Equal(esperada, resultado.Erro!.Mensagem);
    }

    [Fact]
    public async Task Retry_after_em_segundos_vira_espera_e_aparece_na_mensagem_do_429()
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/x", HttpStatusCode.TooManyRequests, "{}", ("Retry-After", "42"));

        var resultado = await ambiente.Api.ObterAsync<Vazio>("/x");

        Assert.Equal(TimeSpan.FromSeconds(42), resultado.Erro!.EsperarPor);
        Assert.Equal("Muitas tentativas, tente em 42 segundos.", resultado.Erro.Mensagem);
    }

    [Fact]
    public async Task Sem_rede_vira_falha_de_conexao_e_nao_lanca()
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.SemRede = true;

        var resultado = await ambiente.Api.ObterAsync<Vazio>("/me");

        Assert.True(resultado.FalhaDeConexao);
        Assert.False(resultado.Sucesso);
        Assert.Null(resultado.Erro);
        Assert.Throws<InvalidOperationException>(() => resultado.Valor);
    }

    [Fact]
    public async Task Tempo_esgotado_vira_falha_de_conexao()
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/lento", async (_, cancelamento) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancelamento);

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var resultado = await ambiente.Api.ObterAsync<Vazio>("/lento", new OpcoesDaChamada { TempoLimite = TimeSpan.FromMilliseconds(100) });

        Assert.True(resultado.FalhaDeConexao);
    }

    [Fact]
    public async Task Cancelamento_do_chamador_continua_sendo_cancelamento()
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/lento", async (_, cancelamento) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancelamento);

            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var origem = new System.Threading.CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ambiente.Api.ObterAsync<Vazio>("/lento", cancelamento: origem.Token));
    }

    [Fact]
    public async Task Resposta_de_sucesso_que_nao_e_json_vira_erro_sem_vazar_o_corpo()
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/x", HttpStatusCode.OK, "isto nao e json tok_SEGREDO");

        var resultado = await ambiente.Api.ObterAsync<Dictionary<string, string>>("/x");

        Assert.Equal(DesfechoDaApi.Erro, resultado.Desfecho);
        Assert.DoesNotContain("tok_SEGREDO", resultado.Erro!.Mensagem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Resposta_401_com_token_avisa_sessao_vencida_e_sem_token_nao_avisa()
    {
        using var ambiente = new Ambiente();
        var avisos = 0;
        ambiente.Api.SessaoVencida += () => avisos++;
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, "{}");

        await ambiente.Api.ObterAsync<Vazio>("/me");
        Assert.Equal(0, avisos);

        ambiente.Cofre.Gravar("token", "tok_X");
        await ambiente.Api.ObterAsync<Vazio>("/me");
        Assert.Equal(1, avisos);
    }

    [Fact]
    public async Task Testar_alcance_com_401_prova_que_o_servidor_responde_sem_marcar_sessao_vencida()
    {
        using var ambiente = new Ambiente();
        ambiente.Cofre.Gravar("token", "tok_X");
        var avisos = 0;
        ambiente.Api.SessaoVencida += () => avisos++;
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, "{}");

        Assert.True(await ambiente.Api.TestarAlcanceAsync());

        Assert.Equal(0, avisos);
        Assert.False(ambiente.Manipulador.Requisicoes[0].Cabecalhos.ContainsKey("Authorization"));

        ambiente.Manipulador.SemRede = true;
        Assert.False(await ambiente.Api.TestarAlcanceAsync());
    }

    [Fact]
    public void Textos_dos_objetos_da_api_nao_mostram_conteudo()
    {
        var erro = new ErroDaApi(422, "As credenciais não conferem.", "x");

        Assert.Equal("422: As credenciais não conferem.", erro.ToString());
        Assert.Equal("FalhaDeConexao", ResultadoApi<Vazio>.DeFalhaDeConexao().ToString());
        Assert.DoesNotContain("tok", ResultadoApi<string>.DeSucesso("tok_SEGREDO").ToString(), StringComparison.Ordinal);
    }
}
