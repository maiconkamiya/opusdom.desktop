using System;

using Opusdom.Desktop.Core.Api;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>O envio dos pedidos ligado entre si: o enviador e o agendador que decide quando ele roda. Fica na pasta do módulo Pedido de venda.</summary>
public sealed class EnvioDePedidos : IDisposable
{
    /// <summary>Liga o envio aos pedidos, à API, à sessão e ao monitor de conexão.</summary>
    /// <param name="pedidos">O módulo Pedido de venda (repositório, fila e relógio).</param>
    /// <param name="api">O cliente da API.</param>
    /// <param name="sessao">A sessão.</param>
    /// <param name="monitor">O monitor de conexão.</param>
    /// <param name="alarme">O alarme da próxima tentativa (nos testes, um falso).</param>
    public EnvioDePedidos(PedidosLocais pedidos, ClienteApi api, ServicoDeSessao sessao, MonitorDeConexao monitor, IAlarme alarme)
    {
        ArgumentNullException.ThrowIfNull(pedidos);

        Pedidos = pedidos;
        Enviador = new EnviadorDePedidos(pedidos.Repositorio, pedidos.Fila, api, sessao, pedidos.Relogio);
        Agendamento = new AgendadorDeEnvio(Enviador, pedidos.Repositorio, pedidos.Fila, sessao, monitor, alarme, pedidos.Relogio);
    }

    /// <summary>O módulo Pedido de venda sobre o qual o envio roda.</summary>
    public PedidosLocais Pedidos { get; }

    /// <summary>O enviador (um ciclo por vez).</summary>
    public EnviadorDePedidos Enviador { get; }

    /// <summary>O agendador dos ciclos.</summary>
    public AgendadorDeEnvio Agendamento { get; }

    /// <inheritdoc />
    public void Dispose() => Agendamento.Dispose();
}
