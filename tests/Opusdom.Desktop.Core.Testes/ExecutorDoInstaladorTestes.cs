using System;
using System.IO;

using Opusdom.Desktop.Core.Atualizacao;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>
/// A reconferência do SHA-256 pelo handle aberto, logo antes de executar o instalador (fecha a janela entre conferir o download e executar).
/// No Linux o <c>FileShare</c> não bloqueia escrita, então estes testes cobrem só a reconferência, não o bloqueio em si (só o Windows o impõe).
/// </summary>
public sealed class ExecutorDoInstaladorTestes : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "opusdom-executor-" + Guid.NewGuid().ToString("N"));

    public ExecutorDoInstaladorTestes() => Directory.CreateDirectory(_pasta);

    public void Dispose() => Directory.Delete(_pasta, recursive: true);

    private string Gravar(byte[] conteudo)
    {
        var caminho = Path.Combine(_pasta, "instalador.exe");
        File.WriteAllBytes(caminho, conteudo);

        return caminho;
    }

    [Fact]
    public void Arquivo_integro_passa_mesmo_com_o_hash_em_maiusculas_ou_minusculas()
    {
        var conteudo = AmbienteDeAtualizacao.ConteudoFicticio(50_000);
        var hash = AmbienteDeAtualizacao.Sha256(conteudo);
        using var arquivo = new FileStream(Gravar(conteudo), FileMode.Open, FileAccess.Read, FileShare.Read);

        ExecutorDoInstalador.ConferirPeloHandle(arquivo, hash);
        ExecutorDoInstalador.ConferirPeloHandle(arquivo, hash.ToUpperInvariant());
    }

    [Fact]
    public void Arquivo_trocado_depois_do_download_com_o_mesmo_tamanho_e_recusado_com_o_texto_do_sha256()
    {
        var original = AmbienteDeAtualizacao.ConteudoFicticio(50_000);
        var hashPublicado = AmbienteDeAtualizacao.Sha256(original);
        var trocado = (byte[])original.Clone();
        trocado[^1] ^= 0xFF;
        var caminho = Gravar(trocado);

        using var arquivo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read);
        var falha = Assert.Throws<FalhaNaAtualizacaoException>(() => ExecutorDoInstalador.ConferirPeloHandle(arquivo, hashPublicado));

        Assert.Equal(MotivoDaFalhaNaAtualizacao.HashDivergente, falha.Motivo);
        Assert.Equal("O arquivo baixado não confere com o publicado (SHA-256). Ele foi descartado.", falha.Message);
        Assert.Equal(original.Length, trocado.Length);
    }

    [Fact]
    public void O_executor_real_recusa_o_arquivo_trocado_antes_de_iniciar_qualquer_processo()
    {
        var original = AmbienteDeAtualizacao.ConteudoFicticio(50_000);
        var trocado = (byte[])original.Clone();
        trocado[0] ^= 0xFF;
        var caminho = Gravar(trocado);

        // Se a conferência não vier antes do Process.Start, o executor tentaria abrir o arquivo (que nem é um executável) e a exceção seria outra.
        var falha = Assert.Throws<FalhaNaAtualizacaoException>(() => new ExecutorDoInstalador().Executar(caminho, AmbienteDeAtualizacao.Sha256(original)));

        Assert.Equal(MotivoDaFalhaNaAtualizacao.HashDivergente, falha.Motivo);
    }
}
