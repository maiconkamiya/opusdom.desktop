using System;
using System.Net.NetworkInformation;

namespace Opusdom.Desktop.Core.Conexao;

/// <summary>Avisa quando o sistema operacional diz que a rede ficou disponível ou indisponível.</summary>
public interface INotificadorDeRede
{
    /// <summary>Disparado quando a disponibilidade da rede muda; o argumento é <c>true</c> se há rede.</summary>
    event Action<bool>? DisponibilidadeAlterada;
}

/// <summary>O notificador real, sobre <see cref="NetworkChange.NetworkAvailabilityChanged"/>.</summary>
public sealed class NotificadorDeRedeDoSistema : INotificadorDeRede, IDisposable
{
    private readonly NetworkAvailabilityChangedEventHandler _manipulador;

    /// <summary>Começa a ouvir o sistema.</summary>
    public NotificadorDeRedeDoSistema()
    {
        _manipulador = (_, argumentos) => DisponibilidadeAlterada?.Invoke(argumentos.IsAvailable);
        NetworkChange.NetworkAvailabilityChanged += _manipulador;
    }

    /// <inheritdoc />
    public event Action<bool>? DisponibilidadeAlterada;

    /// <inheritdoc />
    public void Dispose() => NetworkChange.NetworkAvailabilityChanged -= _manipulador;
}
