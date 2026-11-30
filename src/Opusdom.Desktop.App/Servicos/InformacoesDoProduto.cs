using Opusdom.Desktop.Core;

namespace Opusdom.Desktop.App.Servicos;

/// <summary>O que a janela "Sobre" e o rodapé mostram: nome, versão e editora. Não usa o slogan da marca.</summary>
public static class InformacoesDoProduto
{
    /// <summary>O nome do produto.</summary>
    public const string Nome = "OpusDom Desktop";

    /// <summary>A linha da editora.</summary>
    public const string TextoDaEditora = "Um produto OpusDom";

    /// <summary>A versão em uso, por exemplo <c>0.1.0</c>.</summary>
    public static string Versao => VersaoDoApp.Atual;

    /// <summary>O texto do rodapé: <c>OpusDom Desktop v0.1.0</c>.</summary>
    public static string TextoDoRodape => $"{Nome} v{Versao}";

    /// <summary>A linha da versão da janela "Sobre": <c>Versão 0.1.0</c>.</summary>
    public static string TextoDaVersao => $"Versão {Versao}";
}
