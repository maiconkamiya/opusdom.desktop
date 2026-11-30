using System;
using System.Globalization;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>Formatação em português do Brasil que não depende da cultura do computador (separador de milhar ".", decimal ",").</summary>
public static class Formatacao
{
    /// <summary>Um inteiro com ponto de milhar: <c>1200</c> vira <c>1.200</c>.</summary>
    /// <param name="valor">O valor.</param>
    /// <returns>O texto.</returns>
    public static string Inteiro(long valor) =>
        valor.ToString("N0", CultureInfo.InvariantCulture).Replace(',', '.');

    /// <summary>Um valor em reais com no mínimo 2 e no máximo 4 casas: <c>1100</c> vira <c>1.100,00</c> e <c>11.0055</c> vira <c>11,0055</c>.</summary>
    /// <param name="valor">O valor.</param>
    /// <returns>O texto, sem o símbolo da moeda.</returns>
    public static string Moeda(decimal valor) =>
        TrocarSeparadores(valor.ToString("#,##0.00##", CultureInfo.InvariantCulture));

    /// <summary>Um percentual com até 2 casas: <c>5.50</c> vira <c>5,5%</c>.</summary>
    /// <param name="valor">O valor.</param>
    /// <returns>O texto.</returns>
    public static string Percentual(decimal valor) =>
        TrocarSeparadores(valor.ToString("0.##", CultureInfo.InvariantCulture)) + "%";

    /// <summary>Põe a máscara do CPF (11 dígitos) ou do CNPJ (14 caracteres); outro tamanho volta como veio.</summary>
    /// <param name="documento">O documento, com ou sem máscara.</param>
    /// <returns>O documento mascarado, ou vazio se não há documento.</returns>
    public static string Documento(string? documento)
    {
        var limpo = NormalizadorDeBusca.Documento(documento);

        return limpo.Length switch
        {
            11 => $"{limpo[..3]}.{limpo[3..6]}.{limpo[6..9]}-{limpo[9..]}",
            14 => $"{limpo[..2]}.{limpo[2..5]}.{limpo[5..8]}/{limpo[8..12]}-{limpo[12..]}",
            _ => documento?.Trim() ?? string.Empty,
        };
    }

    private static string TrocarSeparadores(string texto) =>
        texto.Replace(',', '\u0001').Replace('.', ',').Replace('\u0001', '.');
}
