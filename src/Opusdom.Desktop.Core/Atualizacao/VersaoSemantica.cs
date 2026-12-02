using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Opusdom.Desktop.Core.Atualizacao;

/// <summary>
/// Uma versão SemVer (<c>major.minor.patch</c>, com pré-lançamento opcional, por exemplo <c>0.9.0-rc.1</c>) e a comparação entre versões. Comparar como
/// texto erra (<c>"0.10.0"</c> viria antes de <c>"0.9.0"</c>), então tudo passa por aqui. O sufixo de build (<c>+commit</c>) é aceito e ignorado.
/// </summary>
public sealed partial class VersaoSemantica : IComparable<VersaoSemantica>, IEquatable<VersaoSemantica>
{
    private readonly string[] _preLancamento;

    private VersaoSemantica(int maior, int menor, int correcao, string[] preLancamento)
    {
        Maior = maior;
        Menor = menor;
        Correcao = correcao;
        _preLancamento = preLancamento;
    }

    /// <summary>O número maior (major).</summary>
    public int Maior { get; }

    /// <summary>O número do meio (minor).</summary>
    public int Menor { get; }

    /// <summary>O último número (patch).</summary>
    public int Correcao { get; }

    /// <summary>A versão tem pré-lançamento (<c>-rc.1</c>): ela é menor que a mesma versão sem ele.</summary>
    public bool EhPreLancamento => _preLancamento.Length > 0;

    /// <summary>Lê uma versão.</summary>
    /// <param name="texto">O texto, por exemplo <c>0.9.0</c>.</param>
    /// <param name="versao">A versão lida, quando o formato é válido.</param>
    /// <returns><c>true</c> se o texto é uma versão SemVer válida.</returns>
    public static bool TentarLer(string? texto, out VersaoSemantica versao)
    {
        versao = null!;
        if (string.IsNullOrEmpty(texto) || texto.Length > 64)
        {
            return false;
        }

        var correspondencia = Formato().Match(texto);
        if (!correspondencia.Success)
        {
            return false;
        }

        if (!int.TryParse(correspondencia.Groups["maior"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var maior)
            || !int.TryParse(correspondencia.Groups["menor"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var menor)
            || !int.TryParse(correspondencia.Groups["correcao"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var correcao))
        {
            return false;
        }

        var pre = correspondencia.Groups["pre"].Success ? correspondencia.Groups["pre"].Value.Split('.') : [];
        versao = new VersaoSemantica(maior, menor, correcao, pre);

        return true;
    }

    /// <summary>Diz se <paramref name="candidata"/> é maior que <paramref name="atual"/>.</summary>
    /// <param name="candidata">A versão em teste (por exemplo, a do servidor).</param>
    /// <param name="atual">A versão de referência (por exemplo, a instalada).</param>
    /// <returns><c>true</c> se as duas são válidas e a candidata é estritamente maior; texto inválido nunca é maior.</returns>
    public static bool EhMaior(string? candidata, string? atual) =>
        TentarLer(candidata, out var maior) && TentarLer(atual, out var menor) && maior.CompareTo(menor) > 0;

    /// <inheritdoc />
    public int CompareTo(VersaoSemantica? outra)
    {
        if (outra is null)
        {
            return 1;
        }

        var resultado = Maior.CompareTo(outra.Maior);
        if (resultado != 0)
        {
            return resultado;
        }

        resultado = Menor.CompareTo(outra.Menor);
        if (resultado != 0)
        {
            return resultado;
        }

        resultado = Correcao.CompareTo(outra.Correcao);
        if (resultado != 0)
        {
            return resultado;
        }

        // Sem pré-lançamento é MAIOR que com pré-lançamento.
        if (_preLancamento.Length == 0 || outra._preLancamento.Length == 0)
        {
            return outra._preLancamento.Length.CompareTo(_preLancamento.Length);
        }

        var comuns = Math.Min(_preLancamento.Length, outra._preLancamento.Length);
        for (var indice = 0; indice < comuns; indice++)
        {
            resultado = CompararIdentificador(_preLancamento[indice], outra._preLancamento[indice]);
            if (resultado != 0)
            {
                return resultado;
            }
        }

        return _preLancamento.Length.CompareTo(outra._preLancamento.Length);
    }

    /// <inheritdoc />
    public bool Equals(VersaoSemantica? outra) => outra is not null && CompareTo(outra) == 0;

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as VersaoSemantica);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Maior, Menor, Correcao, string.Join('.', _preLancamento));

    /// <summary>A versão sem o sufixo de build: <c>0.9.0</c> ou <c>0.9.0-rc.1</c>. Só letras, dígitos, ponto e hífen, então serve para nome de arquivo.</summary>
    /// <returns>O texto.</returns>
    public override string ToString()
    {
        var basico = string.Create(CultureInfo.InvariantCulture, $"{Maior}.{Menor}.{Correcao}");

        return _preLancamento.Length == 0 ? basico : basico + "-" + string.Join('.', _preLancamento);
    }

    /// <summary>Operador de igualdade, na regra do SemVer.</summary>
    /// <param name="a">Uma versão.</param>
    /// <param name="b">A outra.</param>
    /// <returns><c>true</c> se são a mesma versão.</returns>
    public static bool operator ==(VersaoSemantica? a, VersaoSemantica? b) => a is null ? b is null : a.Equals(b);

    /// <summary>Operador de diferença.</summary>
    /// <param name="a">Uma versão.</param>
    /// <param name="b">A outra.</param>
    /// <returns><c>true</c> se são versões diferentes.</returns>
    public static bool operator !=(VersaoSemantica? a, VersaoSemantica? b) => !(a == b);

    /// <summary>Operador maior que.</summary>
    /// <param name="a">Uma versão.</param>
    /// <param name="b">A outra.</param>
    /// <returns><c>true</c> se <paramref name="a"/> é maior.</returns>
    public static bool operator >(VersaoSemantica a, VersaoSemantica b) => a is not null && a.CompareTo(b) > 0;

    /// <summary>Operador menor que.</summary>
    /// <param name="a">Uma versão.</param>
    /// <param name="b">A outra.</param>
    /// <returns><c>true</c> se <paramref name="a"/> é menor.</returns>
    public static bool operator <(VersaoSemantica a, VersaoSemantica b) => b > a;

    /// <summary>Operador maior ou igual.</summary>
    /// <param name="a">Uma versão.</param>
    /// <param name="b">A outra.</param>
    /// <returns><c>true</c> se <paramref name="a"/> não é menor.</returns>
    public static bool operator >=(VersaoSemantica a, VersaoSemantica b) => !(a < b);

    /// <summary>Operador menor ou igual.</summary>
    /// <param name="a">Uma versão.</param>
    /// <param name="b">A outra.</param>
    /// <returns><c>true</c> se <paramref name="a"/> não é maior.</returns>
    public static bool operator <=(VersaoSemantica a, VersaoSemantica b) => !(a > b);

    private static int CompararIdentificador(string a, string b)
    {
        var aNumerico = a.Length > 0 && a.AsSpan().IndexOfAnyExceptInRange('0', '9') < 0;
        var bNumerico = b.Length > 0 && b.AsSpan().IndexOfAnyExceptInRange('0', '9') < 0;

        if (aNumerico && bNumerico)
        {
            // Numéricos: pelo valor (sem estourar com números enormes: mais dígitos é maior, depois ordem de texto).
            var semZerosA = a.TrimStart('0');
            var semZerosB = b.TrimStart('0');

            return semZerosA.Length != semZerosB.Length
                ? semZerosA.Length.CompareTo(semZerosB.Length)
                : string.CompareOrdinal(semZerosA, semZerosB);
        }

        if (aNumerico != bNumerico)
        {
            // Identificador numérico é menor que o alfanumérico.
            return aNumerico ? -1 : 1;
        }

        return string.CompareOrdinal(a, b);
    }

    [GeneratedRegex(@"^(?<maior>0|[1-9][0-9]*)\.(?<menor>0|[1-9][0-9]*)\.(?<correcao>0|[1-9][0-9]*)(?:-(?<pre>[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z.-]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Formato();
}
