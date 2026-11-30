using System;
using System.Threading.Tasks;

namespace Opusdom.Desktop.Core.Conexao;

/// <summary>Repete uma ação a cada intervalo. No app é um temporizador; nos testes, um agendador falso que dispara na hora que o teste quer.</summary>
public interface IAgendador
{
    /// <summary>Agenda a ação para rodar a cada <paramref name="intervalo"/>, até o retorno ser descartado.</summary>
    /// <param name="intervalo">O intervalo.</param>
    /// <param name="acao">O que rodar.</param>
    /// <returns>Quem descarta para de agendar.</returns>
    IDisposable Repetir(TimeSpan intervalo, Func<Task> acao);
}

/// <summary>O agendador real, sobre <see cref="System.Threading.Timer"/>. Uma execução só começa depois de a anterior terminar.</summary>
public sealed class AgendadorComTemporizador : IAgendador
{
    /// <inheritdoc />
    public IDisposable Repetir(TimeSpan intervalo, Func<Task> acao)
    {
        ArgumentNullException.ThrowIfNull(acao);

        return new Repeticao(intervalo, acao);
    }

    private sealed class Repeticao : IDisposable
    {
        private readonly Func<Task> _acao;
        private readonly TimeSpan _intervalo;
        private readonly System.Threading.Timer _temporizador;
        private int _descartado;

        public Repeticao(TimeSpan intervalo, Func<Task> acao)
        {
            _intervalo = intervalo;
            _acao = acao;
            _temporizador = new System.Threading.Timer(Disparar, null, intervalo, System.Threading.Timeout.InfiniteTimeSpan);
        }

        public void Dispose()
        {
            System.Threading.Interlocked.Exchange(ref _descartado, 1);
            _temporizador.Dispose();
        }

        private async void Disparar(object? estado)
        {
            try
            {
                await _acao().ConfigureAwait(false);
            }
            catch (Exception)
            {
                // A ação do monitor não lança; qualquer surpresa não pode derrubar o app a partir de um temporizador.
            }
            finally
            {
                if (System.Threading.Volatile.Read(ref _descartado) == 0)
                {
                    try
                    {
                        _temporizador.Change(_intervalo, System.Threading.Timeout.InfiniteTimeSpan);
                    }
                    catch (ObjectDisposedException)
                    {
                        // Descartado entre a verificação e a troca: nada a fazer.
                    }
                }
            }
        }
    }
}
