using System;

namespace Opusdom.Desktop.Core.Dados;

/// <summary>O banco local foi criado por uma versão mais nova do app. Abrir assim poderia corromper os dados, então o app se recusa.</summary>
public sealed class EsquemaMaisNovoException : Exception
{
    /// <summary>Cria a exceção.</summary>
    /// <param name="versaoDoBanco">A versão do esquema encontrada no arquivo.</param>
    /// <param name="versaoConhecida">A maior versão que este app entende.</param>
    public EsquemaMaisNovoException(int versaoDoBanco, int versaoConhecida)
        : base("Os dados deste computador foram criados por uma versão mais nova do OpusDom Desktop. Atualize o aplicativo para continuar.")
    {
        VersaoDoBanco = versaoDoBanco;
        VersaoConhecida = versaoConhecida;
    }

    /// <summary>A versão do esquema encontrada no arquivo.</summary>
    public int VersaoDoBanco { get; }

    /// <summary>A maior versão que este app entende.</summary>
    public int VersaoConhecida { get; }
}
