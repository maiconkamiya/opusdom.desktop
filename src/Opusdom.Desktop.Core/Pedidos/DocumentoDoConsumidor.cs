using System;
using System.Linq;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>
/// O CPF ou CNPJ do consumidor do pedido: normaliza (maiúsculas, só letras e dígitos, como o <c>Cnpj::normalizar</c> do servidor) e confere o formato e os
/// dígitos verificadores. O CNPJ aceita letras nas 12 primeiras posições (CNPJ alfanumérico, NT Conjunta 2025.001): cada caractere vale o código ASCII
/// menos 48 no módulo 11, e o CNPJ só de dígitos mantém o mesmo dígito verificador de sempre. O servidor confere o dígito do CNPJ; o do CPF o app confere
/// também, porque a nota com CPF inválido é rejeitada na Sefaz.
/// </summary>
public static class DocumentoDoConsumidor
{
    private static readonly int[] PesosDoCnpj = [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];

    /// <summary>Põe em maiúsculas e tira tudo o que não é letra ou dígito (pontos, barra, hífen, espaços).</summary>
    /// <param name="texto">O texto digitado, com ou sem máscara.</param>
    /// <returns>O documento normalizado; vazio se não há nada.</returns>
    public static string Normalizar(string? texto) =>
        texto is null ? string.Empty : new string([.. texto.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit)]);

    /// <summary>Confere um documento já normalizado.</summary>
    /// <param name="documento">O documento normalizado (<see cref="Normalizar"/>).</param>
    /// <returns><c>true</c> se é um CPF de 11 dígitos ou um CNPJ de 14 posições com os dígitos verificadores certos.</returns>
    public static bool EhValido(string documento)
    {
        ArgumentNullException.ThrowIfNull(documento);

        return documento.Length switch
        {
            11 => CpfValido(documento),
            14 => CnpjValido(documento),
            _ => false,
        };
    }

    private static bool CpfValido(string cpf)
    {
        if (!cpf.All(char.IsAsciiDigit) || cpf.All(letra => letra == cpf[0]))
        {
            return false;
        }

        return DigitoDoCpf(cpf, 9) == cpf[9] - '0' && DigitoDoCpf(cpf, 10) == cpf[10] - '0';
    }

    private static int DigitoDoCpf(string cpf, int quantidade)
    {
        var soma = 0;
        for (var indice = 0; indice < quantidade; indice++)
        {
            soma += (cpf[indice] - '0') * (quantidade + 1 - indice);
        }

        var resto = soma * 10 % 11;

        return resto == 10 ? 0 : resto;
    }

    private static bool CnpjValido(string cnpj)
    {
        for (var indice = 0; indice < 12; indice++)
        {
            if (!char.IsAsciiLetterUpper(cnpj[indice]) && !char.IsAsciiDigit(cnpj[indice]))
            {
                return false;
            }
        }

        if (!char.IsAsciiDigit(cnpj[12]) || !char.IsAsciiDigit(cnpj[13]) || cnpj.All(letra => letra == cnpj[0]))
        {
            return false;
        }

        var primeiro = DigitoDoCnpj(cnpj, 12, 1);
        var segundo = DigitoDoCnpj(cnpj, 13, 0);

        return primeiro == cnpj[12] - '0' && segundo == cnpj[13] - '0';
    }

    private static int DigitoDoCnpj(string cnpj, int quantidade, int deslocamento)
    {
        var soma = 0;
        for (var indice = 0; indice < quantidade; indice++)
        {
            soma += (cnpj[indice] - '0') * PesosDoCnpj[indice + deslocamento];
        }

        var resto = soma % 11;

        return resto < 2 ? 0 : 11 - resto;
    }
}
