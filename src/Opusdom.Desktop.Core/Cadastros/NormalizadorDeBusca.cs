using System;
using System.Globalization;
using System.Text;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>
/// A normalização dos textos de busca, igual na gravação (colunas <c>busca</c>) e na consulta: minúsculas, sem acento e com espaços colapsados.
/// Documento (CPF/CNPJ) vira só dígitos; o CNPJ alfanumérico mantém as letras, em maiúsculas.
/// </summary>
public static class NormalizadorDeBusca
{
    /// <summary>Normaliza um texto de busca.</summary>
    /// <param name="texto">O texto (pode ser <c>null</c>).</param>
    /// <returns>O texto em minúsculas, sem acentos, sem espaços repetidos nem nas pontas.</returns>
    public static string Texto(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
        {
            return string.Empty;
        }

        var decomposto = texto.Normalize(NormalizationForm.FormD);
        var resultado = new StringBuilder(decomposto.Length);
        var espacoPendente = false;

        foreach (var caractere in decomposto)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(caractere) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsWhiteSpace(caractere))
            {
                espacoPendente = resultado.Length > 0;

                continue;
            }

            if (espacoPendente)
            {
                resultado.Append(' ');
                espacoPendente = false;
            }

            resultado.Append(char.ToLowerInvariant(caractere));
        }

        return resultado.ToString();
    }

    /// <summary>Reduz um documento aos dígitos (e às letras, em maiúsculas, do CNPJ alfanumérico).</summary>
    /// <param name="texto">O documento, com ou sem máscara.</param>
    /// <returns>Só letras ASCII maiúsculas e dígitos.</returns>
    public static string Documento(string? texto)
    {
        if (string.IsNullOrEmpty(texto))
        {
            return string.Empty;
        }

        var resultado = new StringBuilder(texto.Length);
        foreach (var caractere in texto)
        {
            if (char.IsAsciiLetterOrDigit(caractere))
            {
                resultado.Append(char.ToUpperInvariant(caractere));
            }
        }

        return resultado.ToString();
    }
}
