using System;
using System.IO;

using Opusdom.Desktop.Core.Seguranca;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class CofreTestes
{
    [Fact]
    public void Cofre_em_memoria_grava_le_troca_e_apaga()
    {
        var cofre = new CofreEmMemoria();

        Assert.Null(cofre.Ler("token"));
        cofre.Gravar("token", "um");
        Assert.Equal("um", cofre.Ler("token"));
        cofre.Gravar("token", "dois");
        Assert.Equal("dois", cofre.Ler("token"));
        Assert.Equal(1, cofre.Quantidade);

        cofre.Apagar("token");
        cofre.Apagar("token");

        Assert.Null(cofre.Ler("token"));
        Assert.Equal(0, cofre.Quantidade);
    }

    [Fact]
    public void Cofre_em_memoria_nao_mostra_o_valor_no_texto_do_objeto()
    {
        var cofre = new CofreEmMemoria();
        cofre.Gravar("token", "SEGREDO-123");

        Assert.DoesNotContain("SEGREDO-123", cofre.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("../fora")]
    [InlineData("Token")]
    [InlineData("a b")]
    public void Cofre_dpapi_recusa_chave_que_poderia_escapar_da_pasta(string chave)
    {
        using var pasta = new PastaTemporaria();
        var cofre = new CofreWindowsDpapi(Path.Combine(pasta.Caminho, "cofre"));

        Assert.ThrowsAny<ArgumentException>(() => cofre.Gravar(chave, "x"));
        Assert.ThrowsAny<ArgumentException>(() => cofre.Ler(chave));
    }

    [Fact]
    public void Cofre_dpapi_grava_cifrado_le_troca_e_apaga()
    {
        if (!OperatingSystem.IsWindows())
        {
            // DPAPI só existe no Windows: este teste so roda la (declarado como "pulado" em "Sem prova").
            return;
        }

        using var pasta = new PastaTemporaria();
        var cofre = new CofreWindowsDpapi(Path.Combine(pasta.Caminho, "cofre"));

        cofre.Gravar("token", "SEGREDO-ABC-123");

        Assert.Equal("SEGREDO-ABC-123", cofre.Ler("token"));
        var bytes = File.ReadAllBytes(Path.Combine(pasta.Caminho, "cofre", "token.bin"));
        Assert.DoesNotContain("SEGREDO-ABC-123", System.Text.Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);

        cofre.Gravar("token", "OUTRO");
        Assert.Equal("OUTRO", cofre.Ler("token"));

        cofre.Apagar("token");
        Assert.Null(cofre.Ler("token"));
    }

    [Fact]
    public void Cofre_dpapi_devolve_nulo_para_arquivo_corrompido_ou_ausente()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var pasta = new PastaTemporaria();
        var caminho = Path.Combine(pasta.Caminho, "cofre");
        var cofre = new CofreWindowsDpapi(caminho);
        Assert.Null(cofre.Ler("token"));

        Directory.CreateDirectory(caminho);
        File.WriteAllBytes(Path.Combine(caminho, "token.bin"), [1, 2, 3, 4]);

        Assert.Null(cofre.Ler("token"));
    }

    [Fact]
    public void Cofre_dpapi_apagar_nao_falha_se_nao_existe()
    {
        using var pasta = new PastaTemporaria();
        var cofre = new CofreWindowsDpapi(Path.Combine(pasta.Caminho, "cofre"));

        cofre.Apagar("token");

        Assert.Null(cofre.Ler("token"));
    }
}
