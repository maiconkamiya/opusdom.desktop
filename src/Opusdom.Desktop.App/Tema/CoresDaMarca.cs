using Avalonia.Media;

namespace Opusdom.Desktop.App.Tema;

/// <summary>
/// Os tokens da marca OpusDom em código. Os mesmos valores estão em <c>Tema/Marca.axaml</c>, e um teste confere que os dois não se afastam.
/// </summary>
public static class CoresDaMarca
{
    /// <summary>#142D4E, a cor primária.</summary>
    public static readonly Color Primaria = Color.Parse("#142D4E");

    /// <summary>#F5F7FA, a superfície.</summary>
    public static readonly Color Superficie = Color.Parse("#F5F7FA");

    /// <summary>#536174, o texto secundário.</summary>
    public static readonly Color TextoSecundario = Color.Parse("#536174");

    /// <summary>#D8E0EA, as bordas.</summary>
    public static readonly Color Borda = Color.Parse("#D8E0EA");

    /// <summary>#FFFFFF, o fundo dos cartões.</summary>
    public static readonly Color Branco = Color.Parse("#FFFFFF");
}
