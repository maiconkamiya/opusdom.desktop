using Opusdom.Desktop.Core.Configuracao;
using Opusdom.Desktop.Core.Dados;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class ConfiguracaoDoServidorTestes
{
    [Theory]
    [InlineData("https://opusdom.app/", "https://opusdom.app")]
    [InlineData("https://opusdom.app", "https://opusdom.app")]
    [InlineData("  https://opusdom.app///  ", "https://opusdom.app")]
    [InlineData("HTTPS://Opusdom.App/", "https://opusdom.app")]
    [InlineData("http://192.168.0.10:8000", "http://192.168.0.10:8000")]
    [InlineData("http://192.168.0.10:8000/", "http://192.168.0.10:8000")]
    [InlineData("http://localhost:8000", "http://localhost:8000")]
    [InlineData("https://homolog.opusdom.app:8443/base/", "https://homolog.opusdom.app:8443/base")]
    public void Aceita_e_normaliza_sem_barra_final(string digitado, string esperado)
    {
        Assert.True(ConfiguracaoDoServidor.TentarNormalizar(digitado, out var url, out var erro), erro);
        Assert.Equal(esperado, url);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("ftp://opusdom.app")]
    [InlineData("opusdom.app")]
    [InlineData("http://opusdom.app")]
    [InlineData("https://usuario:senha@opusdom.app")]
    [InlineData("https://opusdom.app/?a=1")]
    [InlineData("file:///etc/passwd")]
    public void Recusa_endereco_invalido_com_mensagem_em_portugues(string? digitado)
    {
        Assert.False(ConfiguracaoDoServidor.TentarNormalizar(digitado, out var url, out var erro));
        Assert.Empty(url);
        Assert.False(string.IsNullOrWhiteSpace(erro));
    }

    [Fact]
    public void Sem_nada_gravado_vale_o_padrao()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();

        Assert.Equal("https://opusdom.app", new ConfiguracaoDoServidor(banco).UrlBase);
    }

    [Fact]
    public void Alterar_grava_no_banco_avisa_e_sobrevive_a_reabertura()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();
        var configuracao = new ConfiguracaoDoServidor(banco);
        var avisos = 0;
        configuracao.Alterada += () => avisos++;

        Assert.True(configuracao.TentarAlterar("http://192.168.0.10:8000/", out _));

        Assert.Equal(1, avisos);
        Assert.Equal("http://192.168.0.10:8000", configuracao.UrlBase);
        Assert.Equal("http://192.168.0.10:8000", new ConfiguracaoDoServidor(new BancoLocal(pasta.Caminho)).UrlBase);
    }

    [Fact]
    public void Alterar_com_endereco_invalido_nao_muda_nada()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();
        var configuracao = new ConfiguracaoDoServidor(banco);
        var avisos = 0;
        configuracao.Alterada += () => avisos++;

        Assert.False(configuracao.TentarAlterar("ftp://x", out var erro));

        Assert.NotEmpty(erro);
        Assert.Equal(0, avisos);
        Assert.Equal("https://opusdom.app", configuracao.UrlBase);
    }

    [Fact]
    public void Apagar_o_banco_devolve_o_servidor_padrao()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();
        var configuracao = new ConfiguracaoDoServidor(banco);
        configuracao.TentarAlterar("http://localhost:8000", out _);

        banco.Apagar();

        Assert.Equal("https://opusdom.app", configuracao.UrlBase);
    }
}
