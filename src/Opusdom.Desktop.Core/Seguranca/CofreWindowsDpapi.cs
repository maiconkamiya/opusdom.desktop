using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Opusdom.Desktop.Core.Seguranca;

/// <summary>
/// O cofre do Windows: cada segredo é cifrado com o DPAPI (<see cref="ProtectedData"/>, escopo do usuário atual, mais uma entropia fixa do app) e gravado
/// em <c>cofre\{chave}.bin</c>. Só o mesmo usuário do Windows, neste computador, consegue ler. Fora do Windows o DPAPI não existe e as chamadas lançam
/// <see cref="PlatformNotSupportedException"/>.
/// </summary>
public sealed partial class CofreWindowsDpapi : ICofreDeSegredos
{
    private static readonly byte[] EntropiaDoApp = Encoding.UTF8.GetBytes("OpusDomDesktop.cofre.v1");

    private const string MensagemSemWindows = "O cofre do Windows (DPAPI) só funciona no Windows.";

    private readonly string _pasta;

    /// <summary>Cria o cofre numa pasta (criada se não existir).</summary>
    /// <param name="pasta">A pasta dos arquivos do cofre. No app: <c>%LOCALAPPDATA%\OpusDomDesktop\cofre</c>.</param>
    public CofreWindowsDpapi(string pasta)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pasta);
        _pasta = pasta;
    }

    /// <summary>A pasta padrão do cofre: <c>%LOCALAPPDATA%\OpusDomDesktop\cofre</c>.</summary>
    /// <returns>O caminho.</returns>
    public static string PastaPadrao() => Path.Combine(PastasDoApp.PastaDeDados(), "cofre");

    /// <inheritdoc />
    public void Gravar(string chave, string valor)
    {
        ArgumentNullException.ThrowIfNull(valor);
        var arquivo = CaminhoDoArquivo(chave);
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(MensagemSemWindows);
        }

        Directory.CreateDirectory(_pasta);

        var cifrado = ProtectedData.Protect(Encoding.UTF8.GetBytes(valor), EntropiaDoApp, DataProtectionScope.CurrentUser);
        var temporario = arquivo + ".tmp";
        File.WriteAllBytes(temporario, cifrado);
        File.Move(temporario, arquivo, overwrite: true);
    }

    /// <inheritdoc />
    public string? Ler(string chave)
    {
        var arquivo = CaminhoDoArquivo(chave);
        if (!File.Exists(arquivo))
        {
            return null;
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(MensagemSemWindows);
        }

        try
        {
            var aberto = ProtectedData.Unprotect(File.ReadAllBytes(arquivo), EntropiaDoApp, DataProtectionScope.CurrentUser);

            return Encoding.UTF8.GetString(aberto);
        }
        catch (CryptographicException)
        {
            // Arquivo de outro usuário do Windows, de outro computador ou corrompido: para o app é como se não houvesse segredo.
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public void Apagar(string chave)
    {
        var arquivo = CaminhoDoArquivo(chave);
        if (File.Exists(arquivo))
        {
            File.Delete(arquivo);
        }
    }

    /// <inheritdoc />
    public override string ToString() => nameof(CofreWindowsDpapi);

    private string CaminhoDoArquivo(string chave)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(chave);
        if (!ChaveValida().IsMatch(chave))
        {
            throw new ArgumentException("A chave do cofre só aceita letras minúsculas, dígitos, '_' e '-'.", nameof(chave));
        }

        return Path.Combine(_pasta, chave + ".bin");
    }

    [GeneratedRegex("^[a-z0-9_-]{1,64}$")]
    private static partial Regex ChaveValida();
}
