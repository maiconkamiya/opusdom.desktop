using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Pedidos;

using Xunit;
using Xunit.Abstractions;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>
/// O teste de volume da fila de envio: 500 pedidos fechados de 10 itens enviados em ordem a um servidor falso (saída do teste:
/// <c>dotnet test --logger "console;verbosity=detailed"</c>). Mede o tempo do ciclo inteiro, o tempo de montar a lista de prontos e a memória retida.
/// Os limites são folgados para não falhar em máquina carregada; os números reais ficam na saída.
/// </summary>
public sealed class VolumeDaFilaTestes(ITestOutputHelper saida)
{
    private const int QuantidadeDePedidos = 500;
    private const int ItensPorPedido = 10;

    [Fact]
    public async Task Quinhentos_pedidos_de_10_itens_saem_em_ordem_sem_duplicar_e_sem_estourar_memoria()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var ids = new Guid[QuantidadeDePedidos];
        for (var indice = 0; indice < QuantidadeDePedidos; indice++)
        {
            var pedido = ambiente.Fechar(rascunho => rascunho with { Itens = [.. Enumerable.Range(0, ItensPorPedido).Select(_ => AmbienteDePedidos.Cafe())] }, minutosDepoisDoAnterior: 1);
            ids[indice] = pedido.Id;
        }

        Assert.Equal(QuantidadeDePedidos, ambiente.Fila.ContarNaFila());

        var cronometroDaLista = Stopwatch.StartNew();
        var prontos = ambiente.Fila.ListarProntos(ambiente.Relogio.GetUtcNow(), ignorarEspera: false);
        cronometroDaLista.Stop();
        Assert.Equal(ids, prontos);

        GC.Collect();
        var memoriaAntes = GC.GetTotalMemory(forceFullCollection: true);
        var cronometro = Stopwatch.StartNew();
        var resultado = await ambiente.Enviador.EnviarPendentesAsync();
        cronometro.Stop();
        GC.Collect();
        var memoriaDepois = GC.GetTotalMemory(forceFullCollection: true);

        saida.WriteLine($"Lista de prontos (500 pedidos): {cronometroDaLista.Elapsed.TotalMilliseconds:0.0} ms");
        saida.WriteLine($"Ciclo de envio (500 pedidos x 10 itens, servidor falso): {cronometro.Elapsed.TotalMilliseconds:0} ms, {cronometro.Elapsed.TotalMilliseconds / QuantidadeDePedidos:0.0} ms por pedido");
        saida.WriteLine($"Memória retida depois do ciclo: {(memoriaDepois - memoriaAntes) / 1024.0 / 1024.0:0.0} MB (total {memoriaDepois / 1024.0 / 1024.0:0.0} MB)");

        Assert.Equal(DesfechoDoEnvio.Concluido, resultado.Desfecho);
        Assert.Equal(QuantidadeDePedidos, resultado.Enviados);
        Assert.Equal(QuantidadeDePedidos, ambiente.Servidor.Pedidos.Count);
        Assert.Equal(ids.Select(id => id.ToString("D")), ambiente.Servidor.Referencias);
        Assert.Equal(QuantidadeDePedidos, ambiente.Servidor.Chaves.Distinct().Count());
        Assert.Equal(0, ambiente.Fila.ContarNaFila());
        Assert.All(ids, id => Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(id)));
        Assert.True(cronometroDaLista.ElapsedMilliseconds < 500, $"Listar os prontos levou {cronometroDaLista.ElapsedMilliseconds} ms (limite 500 ms).");
        Assert.True(cronometro.Elapsed < TimeSpan.FromSeconds(60), $"O ciclo levou {cronometro.Elapsed.TotalSeconds:0.0} s (limite 60 s).");
        Assert.True(memoriaDepois - memoriaAntes < 100L * 1024 * 1024, "O ciclo reteve mais de 100 MB.");
    }
}
