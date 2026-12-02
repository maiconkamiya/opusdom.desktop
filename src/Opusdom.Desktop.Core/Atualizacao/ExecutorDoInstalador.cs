using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace Opusdom.Desktop.Core.Atualizacao;

/// <summary>Abre o instalador conferido. É uma interface para os testes usarem um falso (o real pede permissão de administrador ao Windows).</summary>
public interface IExecutorDoInstalador
{
    /// <summary>Abre o instalador. Volta assim que ele é aberto (não espera o fim).</summary>
    /// <param name="caminhoDoInstalador">O caminho do <c>.exe</c> baixado.</param>
    /// <param name="sha256Esperado">O SHA-256 publicado (64 caracteres hexadecimais): o executor confere o arquivo de novo imediatamente antes de abrir.</param>
    /// <exception cref="FalhaNaAtualizacaoException">O arquivo não confere mais com o SHA-256 esperado (foi trocado depois do download).</exception>
    /// <exception cref="System.ComponentModel.Win32Exception">O Windows não abriu o programa; com <c>NativeErrorCode</c> 1223 o usuário recusou o pedido de permissão (UAC).</exception>
    void Executar(string caminhoDoInstalador, string sha256Esperado);
}

/// <summary>
/// O executor real: <c>Process.Start</c> com <c>UseShellExecute</c> e o verbo <c>runas</c> (o instalador pede administrador), nos argumentos <c>/S</c>
/// (instalação silenciosa) e <c>/REABRIR</c> (o instalador abre o app de novo, sem privilégio de administrador, ao terminar).
/// </summary>
public sealed class ExecutorDoInstalador : IExecutorDoInstalador
{
    /// <summary>Os argumentos do instalador.</summary>
    public const string Argumentos = "/S /REABRIR";

    /// <summary>O código do Windows para "operação cancelada pelo usuário" (UAC recusado).</summary>
    public const int CodigoDePermissaoRecusada = 1223;

    /// <inheritdoc />
    /// <remarks>
    /// Fecha a janela entre a conferência do download e a execução (o instalador roda elevado e mora numa pasta gravável pelo usuário): abre o arquivo
    /// só para leitura, com <see cref="FileShare.Read"/> (ninguém mais consegue gravar nem apagar enquanto o handle vive), recalcula o SHA-256 por esse
    /// mesmo handle e só então chama <c>Process.Start</c>, com o handle ainda aberto. O handle fecha depois do início do processo.
    /// </remarks>
    public void Executar(string caminhoDoInstalador, string sha256Esperado)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caminhoDoInstalador);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256Esperado);

        using var arquivo = new FileStream(caminhoDoInstalador, FileMode.Open, FileAccess.Read, FileShare.Read);
        ConferirPeloHandle(arquivo, sha256Esperado);

        var inicio = new ProcessStartInfo(caminhoDoInstalador, Argumentos)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Path.GetDirectoryName(caminhoDoInstalador) ?? string.Empty,
        };

        using var processo = Process.Start(inicio);
    }

    /// <summary>Recalcula o SHA-256 do conteúdo inteiro do handle (do começo) e o compara, sem diferenciar maiúsculas, com o esperado.</summary>
    /// <param name="arquivo">O handle já aberto do instalador (o mesmo que ficará aberto durante o <c>Process.Start</c>).</param>
    /// <param name="sha256Esperado">O SHA-256 publicado.</param>
    /// <exception cref="FalhaNaAtualizacaoException"><see cref="MotivoDaFalhaNaAtualizacao.HashDivergente"/> se o conteúdo não confere.</exception>
    public static void ConferirPeloHandle(FileStream arquivo, string sha256Esperado)
    {
        ArgumentNullException.ThrowIfNull(arquivo);
        ArgumentNullException.ThrowIfNull(sha256Esperado);

        arquivo.Seek(0, SeekOrigin.Begin);
        var calculado = Convert.ToHexString(SHA256.HashData(arquivo));
        arquivo.Seek(0, SeekOrigin.Begin);
        if (!string.Equals(calculado, sha256Esperado, StringComparison.OrdinalIgnoreCase))
        {
            throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.HashDivergente);
        }
    }

    /// <inheritdoc />
    public override string ToString() => nameof(ExecutorDoInstalador);
}
