using System.Globalization;
using System.Text.RegularExpressions;

namespace Opusdom.Desktop.App.Pedidos;

/// <summary>
/// Lê e escreve os números digitados nos campos do pedido, no jeito brasileiro: vírgula nos decimais e ponto nos milhares (<c>1.234,56</c>). Também
/// aceita o ponto como decimal quando não há vírgula (<c>10.5</c>); <c>1.234</c> é lido como mil duzentos e trinta e quatro, como se escreve no Brasil.
/// </summary>
public static partial class LeitorDeNumero
{
    /// <summary>O maior valor aceito no campo (o do frete e do desconto no servidor); acima disso o texto é recusado, para a conta nunca estourar.</summary>
    public const decimal Maximo = 9_999_999_999m;

    /// <summary>Tenta ler o texto como número.</summary>
    /// <param name="texto">O texto digitado.</param>
    /// <param name="valor">O número lido (zero se o texto não vale).</param>
    /// <returns><c>true</c> se o texto é um número com no máximo 10 dígitos inteiros.</returns>
    public static bool TentarLer(string? texto, out decimal valor)
    {
        valor = 0m;
        if (string.IsNullOrWhiteSpace(texto))
        {
            return false;
        }

        var limpo = texto.Replace("R$", string.Empty, System.StringComparison.OrdinalIgnoreCase).Replace(" ", string.Empty, System.StringComparison.Ordinal).Replace(" ", string.Empty, System.StringComparison.Ordinal);
        if (limpo.Contains(',', System.StringComparison.Ordinal))
        {
            limpo = limpo.Replace(".", string.Empty, System.StringComparison.Ordinal).Replace(',', '.');
        }
        else if (MilharesSemDecimais().IsMatch(limpo))
        {
            limpo = limpo.Replace(".", string.Empty, System.StringComparison.Ordinal);
        }

        if (!decimal.TryParse(limpo, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var lido) || System.Math.Abs(lido) > Maximo)
        {
            return false;
        }

        valor = lido;

        return true;
    }

    /// <summary>Lê o texto como número, tratando o campo vazio como zero (frete, desconto).</summary>
    /// <param name="texto">O texto digitado.</param>
    /// <param name="valor">O número lido (zero se vazio ou inválido).</param>
    /// <returns><c>true</c> se o texto está vazio ou é um número válido.</returns>
    public static bool TentarLerOuZero(string? texto, out decimal valor)
    {
        if (string.IsNullOrWhiteSpace(texto))
        {
            valor = 0m;

            return true;
        }

        return TentarLer(texto, out valor);
    }

    /// <summary>Escreve a quantidade com até 4 casas, sem zeros à direita: <c>1,5</c>, <c>1.200</c>, <c>0,0001</c>.</summary>
    /// <param name="quantidade">A quantidade.</param>
    /// <returns>O texto.</returns>
    public static string Quantidade(decimal quantidade) =>
        quantidade.ToString("#,##0.####", CultureInfo.InvariantCulture).Replace(',', '\u0001').Replace('.', ',').Replace('\u0001', '.');

    /// <summary>Escreve um percentual com até 2 casas, sem zeros à direita e sem o símbolo: <c>12,5</c>, <c>33,33</c>, <c>0</c>, <c>100</c>.</summary>
    /// <param name="percentual">O percentual.</param>
    /// <returns>O texto.</returns>
    public static string Percentual(decimal percentual) =>
        percentual.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');

    [GeneratedRegex(@"^-?\d{1,3}(\.\d{3})+$")]
    private static partial Regex MilharesSemDecimais();
}
