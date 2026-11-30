using System;
using System.IO;

namespace Opusdom.Desktop.Core;

/// <summary>Onde o app guarda os dados deste computador: <c>%LOCALAPPDATA%\OpusDomDesktop</c>.</summary>
public static class PastasDoApp
{
    /// <summary>O nome da pasta de dados, dentro de <c>%LOCALAPPDATA%</c>.</summary>
    public const string NomeDaPasta = "OpusDomDesktop";

    /// <summary>A pasta de dados do app (não é criada aqui).</summary>
    /// <returns>O caminho.</returns>
    public static string PastaDeDados() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), NomeDaPasta);
}
