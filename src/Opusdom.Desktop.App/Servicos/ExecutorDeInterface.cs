using System;

using Avalonia.Threading;

namespace Opusdom.Desktop.App.Servicos;

/// <summary>Leva um trecho para a thread de interface do Avalonia (os avisos do monitor de conexão chegam de outras threads).</summary>
public static class ExecutorDeInterface
{
    /// <summary>Roda agora se já está na thread de interface, senão agenda nela.</summary>
    /// <param name="acao">O que rodar.</param>
    public static void Executar(Action acao)
    {
        ArgumentNullException.ThrowIfNull(acao);

        if (Dispatcher.UIThread.CheckAccess())
        {
            acao();
        }
        else
        {
            Dispatcher.UIThread.Post(acao);
        }
    }
}
