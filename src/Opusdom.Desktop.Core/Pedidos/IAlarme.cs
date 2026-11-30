using System;
using System.Threading.Tasks;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>Dispara uma ação uma vez, daqui a um tempo. No app é um temporizador; nos testes, um alarme falso que dispara na hora que o teste quer.</summary>
public interface IAlarme
{
    /// <summary>Arma a ação para rodar uma vez, depois de <paramref name="espera"/>, a menos que o retorno seja descartado antes.</summary>
    /// <param name="espera">Quanto esperar.</param>
    /// <param name="acao">O que rodar.</param>
    /// <returns>Quem descarta cancela o alarme.</returns>
    IDisposable Armar(TimeSpan espera, Func<Task> acao);
}

/// <summary>O alarme real, sobre <see cref="System.Threading.Timer"/>.</summary>
public sealed class AlarmeComTemporizador : IAlarme
{
    /// <inheritdoc />
    public IDisposable Armar(TimeSpan espera, Func<Task> acao)
    {
        ArgumentNullException.ThrowIfNull(acao);

        return new Disparo(espera < TimeSpan.Zero ? TimeSpan.Zero : espera, acao);
    }

    private sealed class Disparo : IDisposable
    {
        private readonly System.Threading.Timer _temporizador;
        private int _descartado;

        public Disparo(TimeSpan espera, Func<Task> acao)
        {
            _temporizador = new System.Threading.Timer(
                async _ =>
                {
                    if (System.Threading.Volatile.Read(ref _descartado) != 0)
                    {
                        return;
                    }

                    try
                    {
                        await acao().ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        // A ação do agendador não lança; uma surpresa não pode derrubar o app a partir de um temporizador.
                    }
                },
                null,
                espera,
                System.Threading.Timeout.InfiniteTimeSpan);
        }

        public void Dispose()
        {
            System.Threading.Interlocked.Exchange(ref _descartado, 1);
            _temporizador.Dispose();
        }
    }
}
