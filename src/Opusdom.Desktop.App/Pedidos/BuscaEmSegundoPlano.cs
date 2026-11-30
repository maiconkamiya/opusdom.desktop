using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Data.Sqlite;

namespace Opusdom.Desktop.App.Pedidos;

/// <summary>
/// Uma busca no banco local que roda em segundo plano, com atraso entre a última tecla e a consulta (debounce) e cancelamento da busca anterior: o
/// resultado só chega à tela se nenhuma busca mais nova tomou o lugar dele. O resultado é entregue na thread de onde a busca foi pedida (a de
/// interface), então a janela nunca trava esperando o banco.
/// </summary>
/// <typeparam name="TEntrada">O que a busca recebe (texto, filtros, página).</typeparam>
/// <typeparam name="TResultado">O que a busca devolve.</typeparam>
public sealed class BuscaEmSegundoPlano<TEntrada, TResultado> : IDisposable
{
    private readonly Func<TEntrada, TResultado> _buscar;
    private readonly Action<TResultado, TEntrada> _aoChegar;
    private readonly Action? _aoFalhar;
    private readonly TimeSpan _atraso;
    private CancellationTokenSource? _cancelamento;
    private bool _descartada;

    /// <summary>Cria a busca.</summary>
    /// <param name="buscar">A consulta (roda fora da thread de interface).</param>
    /// <param name="aoChegar">Recebe o resultado, na thread de interface, junto com a entrada que o gerou.</param>
    /// <param name="atraso">O atraso do debounce em <see cref="Agendar"/>.</param>
    /// <param name="aoFalhar">O que fazer se a leitura do banco local falhar.</param>
    public BuscaEmSegundoPlano(Func<TEntrada, TResultado> buscar, Action<TResultado, TEntrada> aoChegar, TimeSpan atraso, Action? aoFalhar = null)
    {
        ArgumentNullException.ThrowIfNull(buscar);
        ArgumentNullException.ThrowIfNull(aoChegar);

        _buscar = buscar;
        _aoChegar = aoChegar;
        _atraso = atraso;
        _aoFalhar = aoFalhar;
        Ultima = Task.CompletedTask;
    }

    /// <summary>A última busca disparada (os testes esperam por ela).</summary>
    public Task Ultima { get; private set; }

    /// <summary>Pede uma busca depois do atraso; um novo pedido cancela o anterior.</summary>
    /// <param name="entrada">O que buscar.</param>
    public void Agendar(TEntrada entrada)
    {
        var cancelamento = Renovar();
        Ultima = EsperarEBuscarAsync(entrada, cancelamento.Token);
    }

    /// <summary>Busca já, sem esperar o atraso.</summary>
    /// <param name="entrada">O que buscar.</param>
    /// <returns>Conclui quando o resultado chegou (ou a busca foi substituída).</returns>
    public Task BuscarAgora(TEntrada entrada)
    {
        var cancelamento = Renovar();
        Ultima = ExecutarAsync(entrada, cancelamento.Token);

        return Ultima;
    }

    /// <summary>Cancela a busca em curso e passa a ignorar resultados.</summary>
    public void Dispose()
    {
        _descartada = true;
        _cancelamento?.Cancel();
    }

    private CancellationTokenSource Renovar()
    {
        var anterior = _cancelamento;
        var novo = new CancellationTokenSource();
        _cancelamento = novo;
        anterior?.Cancel();

        return novo;
    }

    private async Task EsperarEBuscarAsync(TEntrada entrada, CancellationToken cancelamento)
    {
        try
        {
            if (_atraso > TimeSpan.Zero)
            {
                await Task.Delay(_atraso, cancelamento);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await ExecutarAsync(entrada, cancelamento);
    }

    private async Task ExecutarAsync(TEntrada entrada, CancellationToken cancelamento)
    {
        try
        {
            var resultado = await Task.Run(() => _buscar(entrada), cancelamento);
            if (cancelamento.IsCancellationRequested || _descartada)
            {
                return;
            }

            _aoChegar(resultado, entrada);
        }
        catch (OperationCanceledException)
        {
            // Uma busca mais nova tomou o lugar desta.
        }
        catch (SqliteException)
        {
            if (!_descartada)
            {
                _aoFalhar?.Invoke();
            }
        }
    }
}
