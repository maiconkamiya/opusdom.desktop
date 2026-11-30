using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Pedidos;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>
/// O ambiente de pedidos ("Loja Demonstração", cadastros baixados, Ana Souza com sessão em dia) com o servidor de pedidos falso, um monitor de conexão
/// próprio (agendador e rede falsos) e o envio ligado: enviador, agendador e alarme falso. O relógio é o dos testes (só anda quando o teste manda).
/// </summary>
internal sealed class AmbienteDeEnvio : IDisposable
{
    private AmbienteDeEnvio(AmbienteDePedidos pedidos)
    {
        Pedidos = pedidos;
        Servidor.Instalar(Nucleo.Manipulador);
        Monitor = new MonitorDeConexao(Nucleo.Api, AgendadorDoMonitor, Rede, Nucleo.Relogio);
        Envio = new EnvioDePedidos(pedidos.Pedidos, Nucleo.Api, Nucleo.Sessao, Monitor, Alarme);
    }

    public AmbienteDePedidos Pedidos { get; }

    public Ambiente Nucleo => Pedidos.Cadastros.Nucleo;

    public RepositorioDePedidos Repositorio => Pedidos.Repositorio;

    public FilaDeEnvio Fila => Pedidos.Pedidos.Fila;

    public RelogioFalso Relogio => Nucleo.Relogio;

    public ServidorDePedidosFalso Servidor { get; } = new();

    public AgendadorFalso AgendadorDoMonitor { get; } = new();

    public NotificadorDeRedeFalso Rede { get; } = new();

    public AlarmeFalso Alarme { get; } = new();

    public MonitorDeConexao Monitor { get; }

    public EnvioDePedidos Envio { get; }

    public EnviadorDePedidos Enviador => Envio.Enviador;

    public AgendadorDeEnvio Agendamento => Envio.Agendamento;

    public static async Task<AmbienteDeEnvio> CriarAsync()
    {
        var pedidos = await AmbienteDePedidos.CriarAsync();
        pedidos.Cadastros.Nucleo.Manipulador.Requisicoes.Clear();

        return new AmbienteDeEnvio(pedidos);
    }

    /// <summary>Grava um pedido válido (cliente 1, empresa 1...) e o fecha, avançando o relógio um minuto antes para a ordem de fechamento ser clara.</summary>
    public PedidoLocal Fechar(Func<PedidoLocal, PedidoLocal>? ajustar = null, int minutosDepoisDoAnterior = 1)
    {
        Relogio.Avancar(TimeSpan.FromMinutes(minutosDepoisDoAnterior));
        var pedido = Pedidos.PedidoValido();
        var gravado = Repositorio.Salvar(ajustar is null ? pedido : ajustar(pedido));
        var resultado = Repositorio.Fechar(gravado.Id);
        if (!resultado.Fechado)
        {
            throw new InvalidOperationException("O pedido de teste não fechou: " + resultado.TextoDosProblemas);
        }

        return resultado.Pedido!;
    }

    /// <summary>A situação gravada do pedido.</summary>
    public string SituacaoDe(Guid id) => Repositorio.Obter(id)!.Situacao;

    /// <summary>O que a fila guarda do pedido.</summary>
    public EstadoDoEnvio EstadoDe(Guid id) => Fila.Obter(id)!;

    /// <summary>Quantas requisições de envio o servidor recebeu.</summary>
    public int Envios => Servidor.Recebidas.Count;

    public void Dispose()
    {
        Envio.Dispose();
        Monitor.Dispose();
        Pedidos.Dispose();
    }
}
