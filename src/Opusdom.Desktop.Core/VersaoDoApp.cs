using System;
using System.Reflection;

namespace Opusdom.Desktop.Core;

/// <summary>A versão do OpusDom Desktop, lida da <c>AssemblyInformationalVersion</c> (que vem de <c>Version</c> no <c>Directory.Build.props</c>, a fonte única).</summary>
public static class VersaoDoApp
{
    /// <summary>A versão atual, por exemplo <c>0.1.0</c> (sem o sufixo <c>+commit</c>, se houver).</summary>
    public static string Atual { get; } = Ler();

    private static string Ler()
    {
        var informacional = typeof(VersaoDoApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(informacional))
        {
            return "0.0.0";
        }

        var corte = informacional.IndexOf('+', StringComparison.Ordinal);

        return corte >= 0 ? informacional[..corte] : informacional;
    }
}
