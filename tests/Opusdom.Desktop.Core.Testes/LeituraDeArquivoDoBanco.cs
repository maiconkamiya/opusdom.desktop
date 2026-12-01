using System.IO;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>
/// Lê um arquivo que o SQLite ainda pode estar mantendo aberto (o banco e o -wal).
/// No Windows, File.ReadAllBytes recusa esse arquivo com IOException, porque não compartilha a escrita.
/// </summary>
internal static class LeituraDeArquivoDoBanco
{
    public static byte[] LerBytes(string caminho)
    {
        using var fluxo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var memoria = new MemoryStream();
        fluxo.CopyTo(memoria);

        return memoria.ToArray();
    }
}
