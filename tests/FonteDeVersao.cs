using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Opusdom.Desktop.Testes;

/// <summary>
/// A versão que o <c>Directory.Build.props</c> declara (a fonte única), lida do arquivo, para os testes de versão não repetirem o número.
/// Compilada em cada projeto de teste (<c>tests/Directory.Build.props</c>).
/// </summary>
internal static partial class FonteDeVersao
{
    /// <summary>A <c>Version</c> do <c>Directory.Build.props</c> da solução.</summary>
    /// <returns>Por exemplo, <c>0.1.0</c>.</returns>
    public static string Declarada()
    {
        var diretorio = new DirectoryInfo(AppContext.BaseDirectory);

        while (diretorio is not null)
        {
            var arquivo = Path.Combine(diretorio.FullName, "Directory.Build.props");

            if (File.Exists(arquivo))
            {
                var semComentarios = Comentarios().Replace(File.ReadAllText(arquivo), string.Empty);
                var tag = TagVersion().Match(semComentarios);

                if (tag.Success)
                {
                    return tag.Groups[1].Value.Trim();
                }
            }

            diretorio = diretorio.Parent;
        }

        throw new InvalidOperationException("Nenhum Directory.Build.props acima de " + AppContext.BaseDirectory + " declara <Version>.");
    }

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Comentarios();

    [GeneratedRegex(@"<Version>([^<]+)</Version>")]
    private static partial Regex TagVersion();
}
