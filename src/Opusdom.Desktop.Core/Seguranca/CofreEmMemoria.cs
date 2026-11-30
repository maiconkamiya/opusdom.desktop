using System;
using System.Collections.Generic;

namespace Opusdom.Desktop.Core.Seguranca;

/// <summary>Cofre que só guarda na memória do processo. Usado nos testes e onde o DPAPI não existe.</summary>
public sealed class CofreEmMemoria : ICofreDeSegredos
{
    private readonly Dictionary<string, string> _valores = new(StringComparer.Ordinal);
    private readonly object _trava = new();

    /// <summary>Quantos segredos há guardados.</summary>
    public int Quantidade
    {
        get
        {
            lock (_trava)
            {
                return _valores.Count;
            }
        }
    }

    /// <inheritdoc />
    public void Gravar(string chave, string valor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(chave);
        ArgumentNullException.ThrowIfNull(valor);

        lock (_trava)
        {
            _valores[chave] = valor;
        }
    }

    /// <inheritdoc />
    public string? Ler(string chave)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(chave);

        lock (_trava)
        {
            return _valores.GetValueOrDefault(chave);
        }
    }

    /// <inheritdoc />
    public void Apagar(string chave)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(chave);

        lock (_trava)
        {
            _valores.Remove(chave);
        }
    }

    /// <inheritdoc />
    public override string ToString() => nameof(CofreEmMemoria);
}
