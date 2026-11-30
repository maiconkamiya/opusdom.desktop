using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Pedidos;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>
/// O ambiente de envio ("Loja Demonstração", Ana Souza) com o acompanhamento ligado: acompanhador, agendador e um agendador falso do ciclo de 10 minutos.
/// O relógio é o dos testes (só anda quando o teste manda). Por padrão os gatilhos automáticos do acompanhamento ficam desligados (o agendador é
/// descartado logo ao criar), para cada teste decidir quando o acompanhador roda; os testes do agendador pedem <c>gatilhosAutomaticos: true</c>.
/// </summary>
internal sealed class AmbienteDeAcompanhamento : IDisposable
{
    private AmbienteDeAcompanhamento(AmbienteDeEnvio envio, bool gatilhosAutomaticos)
    {
        Envio = envio;
        Acompanhamento = new AcompanhamentoDePedidos(envio.Pedidos.Pedidos, envio.Nucleo.Api, envio.Nucleo.Sessao, envio.Monitor, envio.Envio, AgendadorDoCiclo);
        if (!gatilhosAutomaticos)
        {
            Acompanhamento.Agendamento.Dispose();
        }
    }

    public AmbienteDeEnvio Envio { get; }

    public AgendadorFalso AgendadorDoCiclo { get; } = new();

    public AcompanhamentoDePedidos Acompanhamento { get; }

    public AcompanhadorDePedidos Acompanhador => Acompanhamento.Acompanhador;

    public AgendadorDeAcompanhamento Agendamento => Acompanhamento.Agendamento;

    public ServidorDePedidosFalso Servidor => Envio.Servidor;

    public RelogioFalso Relogio => Envio.Relogio;

    public RepositorioDoAcompanhamento Repositorio => Envio.Pedidos.Pedidos.Acompanhamento;

    public static async Task<AmbienteDeAcompanhamento> CriarAsync(bool gatilhosAutomaticos = false) => new(await AmbienteDeEnvio.CriarAsync(), gatilhosAutomaticos);

    /// <summary>Fecha e envia um pedido (o servidor falso o cria com o status indicado) e devolve o pedido já "enviado".</summary>
    public async Task<PedidoLocal> EnviarAsync(string status = StatusDoServidor.Montado, string? motivo = null, int minutosDepoisDoAnterior = 1)
    {
        Servidor.StatusDoProximoPedido(status, motivo);
        var pedido = Envio.Fechar(minutosDepoisDoAnterior: minutosDepoisDoAnterior);

        // Com a conexão já conhecida, o agendador do envio manda o pedido recém fechado sozinho; o teste espera esse ciclo em vez de disputar com ele.
        await Envio.Agendamento.AguardarCicloAsync();
        if (Envio.SituacaoDe(pedido.Id) != SituacaoDoPedido.Enviado)
        {
            var resultado = await Envio.Enviador.EnviarPendentesAsync();
            if (resultado.Enviados != 1)
            {
                throw new InvalidOperationException("O pedido de teste não foi enviado: " + resultado.Desfecho);
            }
        }

        return pedido;
    }

    /// <summary>O que a fila guarda do pedido.</summary>
    public EstadoDoEnvio EstadoDe(Guid id) => Envio.EstadoDe(id);

    /// <summary>O id do pedido no servidor.</summary>
    public long ServidorIdDe(Guid id) => EstadoDe(id).ServidorPedidoId!.Value;

    /// <summary>Espera os ciclos que os gatilhos automáticos (envio, login) tenham disparado, para o teste chamar o acompanhador sem corrida.</summary>
    public async Task AguardarAgendadoresAsync()
    {
        await Envio.Agendamento.AguardarCicloAsync();
        await Agendamento.AguardarCicloAsync();
    }

    /// <summary>Um ciclo de acompanhamento direto no acompanhador.</summary>
    public Task<ResultadoDoAcompanhamento> AtualizarAsync() => Acompanhador.AtualizarAsync();

    /// <summary>Executa um SQL de teste no banco local.</summary>
    public void ExecutarSql(string sql) => Envio.Pedidos.ExecutarSql(sql);

    public void Dispose()
    {
        Acompanhamento.Dispose();
        Envio.Dispose();
    }
}
