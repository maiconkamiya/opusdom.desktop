using Opusdom.Desktop.Core.Atualizacao;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class VersaoSemanticaTestes
{
    [Theory]
    [InlineData("0.10.0", "0.9.0", true)]
    [InlineData("0.9.0", "0.10.0", false)]
    [InlineData("0.9.0", "0.9.0-rc.1", true)]
    [InlineData("0.9.0-rc.1", "0.9.0", false)]
    [InlineData("0.9.0-rc.2", "0.9.0-rc.1", true)]
    [InlineData("0.9.0-rc.10", "0.9.0-rc.9", true)]
    [InlineData("0.9.0-rc.1", "0.9.0-1", true)]
    [InlineData("0.9.0-rc.1.1", "0.9.0-rc.1", true)]
    [InlineData("0.9.0", "0.9.0", false)]
    [InlineData("0.9.0+abc1234", "0.9.0", false)]
    [InlineData("0.9.1", "0.9.0", true)]
    [InlineData("1.0.0", "0.99.99", true)]
    [InlineData("0.9.0", "0.8.0", true)]
    [InlineData("0.8.0", "0.9.0", false)]
    public void Compara_as_versoes_pela_regra_do_SemVer(string candidata, string atual, bool esperado)
    {
        Assert.Equal(esperado, VersaoSemantica.EhMaior(candidata, atual));
    }

    [Fact]
    public void Comparar_como_texto_erraria_e_por_isso_nada_compara_como_texto()
    {
        Assert.True(string.CompareOrdinal("0.10.0", "0.9.0") < 0);
        Assert.True(VersaoSemantica.EhMaior("0.10.0", "0.9.0"));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("01.2.3")]
    [InlineData("1.2.3-")]
    [InlineData("v1.2.3")]
    [InlineData(" 1.2.3")]
    [InlineData("1.2.3\n")]
    [InlineData("1.2.x")]
    [InlineData("99999999999.0.0")]
    [InlineData("../../0.9.0")]
    public void Formato_invalido_nao_e_lido_e_nunca_e_maior(string? texto)
    {
        Assert.False(VersaoSemantica.TentarLer(texto, out _));
        Assert.False(VersaoSemantica.EhMaior(texto, "0.1.0"));
        Assert.False(VersaoSemantica.EhMaior("9.9.9", texto));
    }

    [Fact]
    public void O_sufixo_de_build_e_aceito_e_ignorado_no_texto()
    {
        Assert.True(VersaoSemantica.TentarLer("0.9.0-rc.1+abc1234", out var versao));
        Assert.Equal("0.9.0-rc.1", versao.ToString());
        Assert.True(versao.EhPreLancamento);
        Assert.True(VersaoSemantica.TentarLer("0.9.0", out var estavel));
        Assert.False(estavel.EhPreLancamento);
        Assert.True(estavel > versao);
        Assert.True(versao < estavel);
        Assert.Equal(new[] { 0, 9, 0 }, new[] { estavel.Maior, estavel.Menor, estavel.Correcao });
    }

    [Fact]
    public void Versoes_iguais_sao_iguais_mesmo_com_sufixo_de_build_diferente()
    {
        Assert.True(VersaoSemantica.TentarLer("1.2.3+a", out var a));
        Assert.True(VersaoSemantica.TentarLer("1.2.3+b", out var b));
        Assert.True(a == b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.True(a >= b);
        Assert.True(a <= b);
    }
}
