using System.Linq;
using System.Net;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Atualizacao;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class ConsultaDeVersaoTestes
{
    private const string Caminho = "/api/mobile/v1/aplicativos/atual";

    private static void Responder(AmbienteDeAtualizacao ambiente, HttpStatusCode status, string json) =>
        ambiente.Nucleo.Manipulador.Responder("GET", Caminho, status, json);

    [Fact]
    public async Task Versao_maior_vira_Disponivel_com_todos_os_campos_validados()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0", "  Pedido em abas.  ");

        var resultado = await ambiente.Consulta.ConsultarAsync("0.8.0");

        Assert.Equal(DesfechoDaConsulta.Disponivel, resultado.Desfecho);
        var informacao = resultado.Informacao!;
        Assert.Equal("0.9.0", informacao.Versao);
        Assert.Equal(AmbienteDeAtualizacao.Sha256(ambiente.Conteudo), informacao.Sha256);
        Assert.Equal(ambiente.Conteudo.Length, informacao.Tamanho);
        Assert.Equal("Pedido em abas.", informacao.Notas);
        Assert.Equal(AmbienteDeAtualizacao.EnderecoDoInstalador, informacao.Url);
        Assert.Equal(2026, informacao.PublicadaEm!.Value.Year);
    }

    [Fact]
    public async Task A_consulta_leva_o_token_do_usuario_e_pede_o_aplicativo_e_a_plataforma_certos()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");

        await ambiente.Consulta.ConsultarAsync("0.8.0");

        var requisicao = ambiente.Nucleo.Manipulador.Requisicoes.Last(r => r.Caminho == Caminho);
        Assert.Equal("GET", requisicao.Metodo);
        Assert.Equal("?aplicativo=opusdom-desktop&plataforma=windows", requisicao.Consulta);
        Assert.Equal("Bearer " + Ambiente.TokenDeTeste, requisicao.Cabecalhos["Authorization"]);
    }

    [Theory]
    [InlineData("0.8.0")]
    [InlineData("0.9.0")]
    [InlineData("0.10.0")]
    public async Task Versao_igual_ou_menor_que_a_instalada_vira_SemNovidade(string instalada)
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.8.0");

        var resultado = await ambiente.Consulta.ConsultarAsync(instalada);

        Assert.Equal(DesfechoDaConsulta.SemNovidade, resultado.Desfecho);
        Assert.Null(resultado.Informacao);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "{\"message\":\"Nenhuma versão publicada.\"}")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "{\"message\":\"Parâmetro inválido.\"}")]
    [InlineData(HttpStatusCode.Unauthorized, "{\"message\":\"Unauthenticated.\"}")]
    [InlineData(HttpStatusCode.InternalServerError, "<html>erro</html>")]
    [InlineData(HttpStatusCode.OK, "{ isto não é json")]
    [InlineData(HttpStatusCode.OK, "{}")]
    [InlineData(HttpStatusCode.OK, "{\"data\":null}")]
    [InlineData(HttpStatusCode.OK, "{\"data\":{\"versao\":\"0.9.0\"}}")]
    [InlineData(HttpStatusCode.OK, "{\"data\":{\"versao\":0.9,\"sha256\":1}}")]
    public async Task Falha_de_status_ou_de_conteudo_vira_Indisponivel_sem_excecao(HttpStatusCode status, string json)
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        Responder(ambiente, status, json);

        var resultado = await ambiente.Consulta.ConsultarAsync("0.8.0");

        Assert.Equal(DesfechoDaConsulta.Indisponivel, resultado.Desfecho);
    }

    [Fact]
    public async Task Sem_rede_vira_Indisponivel_sem_excecao()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");
        ambiente.Nucleo.Manipulador.SemRede = true;

        var resultado = await ambiente.Consulta.ConsultarAsync("0.8.0");

        Assert.Equal(DesfechoDaConsulta.Indisponivel, resultado.Desfecho);
    }

    [Theory]
    [InlineData("0.9.0", "http://downloads.demonstracao.test/instalador.exe", null)]
    [InlineData("0.9.0", "/instalador.exe", null)]
    [InlineData("0.9.0", "file:///C:/instalador.exe", null)]
    [InlineData("0.9.0", "ftp://downloads.demonstracao.test/instalador.exe", null)]
    [InlineData("0.9.0", "", null)]
    [InlineData("0.9.0", AmbienteDeAtualizacao.EnderecoDoInstalador, "abc123")]
    [InlineData("0.9.0", AmbienteDeAtualizacao.EnderecoDoInstalador, "gggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggg")]
    [InlineData("0.9.0", AmbienteDeAtualizacao.EnderecoDoInstalador, "")]
    [InlineData("9.x", AmbienteDeAtualizacao.EnderecoDoInstalador, null)]
    [InlineData("../../0.9.0", AmbienteDeAtualizacao.EnderecoDoInstalador, null)]
    [InlineData("1.2", AmbienteDeAtualizacao.EnderecoDoInstalador, null)]
    public async Task Resposta_que_nao_passa_na_validacao_e_ignorada(string versao, string url, string? sha256)
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        Responder(ambiente, HttpStatusCode.OK, AmbienteDeAtualizacao.JsonDaVersao(versao, ambiente.Conteudo, url: url, sha256: sha256));

        var resultado = await ambiente.Consulta.ConsultarAsync("0.1.0");

        Assert.Equal(DesfechoDaConsulta.Indisponivel, resultado.Desfecho);
    }

    [Fact]
    public async Task Tamanho_negativo_e_ignorado()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        Responder(ambiente, HttpStatusCode.OK, AmbienteDeAtualizacao.JsonDaVersao("0.9.0", ambiente.Conteudo, tamanho: -5));

        Assert.Equal(DesfechoDaConsulta.Indisponivel, (await ambiente.Consulta.ConsultarAsync("0.8.0")).Desfecho);
    }

    [Fact]
    public async Task O_sha256_em_maiusculas_e_normalizado_e_o_sufixo_de_build_da_versao_some()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        var maiusculo = AmbienteDeAtualizacao.Sha256(ambiente.Conteudo).ToUpperInvariant();
        Responder(ambiente, HttpStatusCode.OK, AmbienteDeAtualizacao.JsonDaVersao("0.9.0+abc1234", ambiente.Conteudo, sha256: maiusculo));

        var resultado = await ambiente.Consulta.ConsultarAsync("0.8.0");

        Assert.Equal(AmbienteDeAtualizacao.Sha256(ambiente.Conteudo), resultado.Informacao!.Sha256);
        Assert.Equal("0.9.0", resultado.Informacao.Versao);
    }

    [Fact]
    public async Task Notas_enormes_sao_cortadas()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        Responder(ambiente, HttpStatusCode.OK, AmbienteDeAtualizacao.JsonDaVersao("0.9.0", ambiente.Conteudo, notas: new string('x', 10_000)));

        var resultado = await ambiente.Consulta.ConsultarAsync("0.8.0");

        Assert.Equal(ConsultaDeVersao.LimiteDasNotas, resultado.Informacao!.Notas.Length);
    }

    [Fact]
    public async Task Versao_instalada_com_formato_invalido_nem_consulta()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");
        ambiente.Nucleo.Manipulador.Requisicoes.Clear();

        var resultado = await ambiente.Consulta.ConsultarAsync("sem-versao");

        Assert.Equal(DesfechoDaConsulta.Indisponivel, resultado.Desfecho);
        Assert.Empty(ambiente.Nucleo.Manipulador.Requisicoes);
    }

    [Fact]
    public async Task O_texto_da_informacao_nao_mostra_a_url_nem_o_hash()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        var informacao = ambiente.Informacao();

        Assert.DoesNotContain("downloads.demonstracao.test", informacao.ToString());
        Assert.DoesNotContain(informacao.Sha256, informacao.ToString());
    }
}
