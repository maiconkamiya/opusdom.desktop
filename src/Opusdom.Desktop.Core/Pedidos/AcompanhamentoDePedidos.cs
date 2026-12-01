using System;

using Opusdom.Desktop.Core.Api;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>O acompanhamento dos pedidos enviados ligado entre si: o acompanhador e o agendador que decide quando ele roda. Fica na pasta do módulo Pedido de venda.</summary>
public sealed class AcompanhamentoDePedidos : IDisposable
{
    /// <summary>Liga o acompanhamento aos pedidos, à API, à sessão, ao monitor de conexão e ao envio.</summary>
    /// <param name="pedidos">O módulo Pedido de venda (repositório do acompanhamento e relógio).</param>
    /// <param name="api">O cliente da API.</param>
    /// <param name="sessao">A sessão.</param>
    /// <param name="monitor">O monitor de conexão.</param>
    /// <param name="envio">O envio dos pedidos (um envio com sucesso dispara a primeira atualização).</param>
    /// <param name="agendador">O agendador do ciclo periódico de 10 minutos (nos testes, um falso).</param>
    public AcompanhamentoDePedidos(PedidosLocais pedidos, ClienteApi api, ServicoDeSessao sessao, MonitorDeConexao monitor, EnvioDePedidos envio, IAgendador agendador)
    {
        ArgumentNullException.ThrowIfNull(pedidos);
        ArgumentNullException.ThrowIfNull(envio);

        Pedidos = pedidos;
        Acompanhador = new AcompanhadorDePedidos(pedidos.Acompanhamento, api, sessao, monitor, pedidos.Relogio);
        Agendamento = new AgendadorDeAcompanhamento(Acompanhador, envio.Agendamento, sessao, monitor, agendador);
    }

    /// <summary>O módulo Pedido de venda sobre o qual o acompanhamento roda.</summary>
    public PedidosLocais Pedidos { get; }

    /// <summary>O acompanhador (um ciclo por vez).</summary>
    public AcompanhadorDePedidos Acompanhador { get; }

    /// <summary>O agendador dos ciclos.</summary>
    public AgendadorDeAcompanhamento Agendamento { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        Agendamento.Dispose();
        Acompanhador.Dispose();
    }
}
