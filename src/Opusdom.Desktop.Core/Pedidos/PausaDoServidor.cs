using System;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>
/// A pausa que o servidor pediu com o 429 (<c>Retry-After</c>): até quando o envio espera. Os envios de cliente novo e de pedido compartilham a mesma, porque
/// o limite de requisições é do usuário no servidor, não de uma rota.
/// </summary>
public sealed class PausaDoServidor
{
    private readonly object _trava = new();
    private DateTimeOffset? _ate;

    /// <summary>Até quando o servidor pediu para esperar; <c>null</c> se não há pausa.</summary>
    public DateTimeOffset? PausadoAte
    {
        get
        {
            lock (_trava)
            {
                return _ate;
            }
        }
    }

    /// <summary>Diz se a pausa ainda vale.</summary>
    /// <param name="agora">O instante de agora.</param>
    /// <returns><c>true</c> se o envio deve esperar.</returns>
    public bool Vale(DateTimeOffset agora) => PausadoAte is { } ate && ate > agora;

    /// <summary>Registra a pausa.</summary>
    /// <param name="ate">Até quando esperar.</param>
    public void Pausar(DateTimeOffset ate)
    {
        lock (_trava)
        {
            _ate = ate;
        }
    }

    /// <inheritdoc />
    public override string ToString() => nameof(PausaDoServidor);
}
