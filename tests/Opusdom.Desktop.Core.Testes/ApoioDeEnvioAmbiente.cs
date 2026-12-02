using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Pedidos;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>
/// O ambiente de pedidos ("Loja Demonstração", cadastros baixados, Ana Souza com sessão em dia) com o servidor de pedidos falso, um monitor de conexão
/// próprio (agendador e rede falsos) e o envio ligado: enviador, agendador e alarme falso. O relógio é o dos testes (só anda quando o teste manda).
/// </summary>
internal sealed class AmbienteDeEnvio : IDisposable
{
    private AmbienteDeEnvio(AmbienteDePedidos pedidos, bool comClientes)
    {
        Pedidos = pedidos;
        Servidor.Instalar(Nucleo.Manipulador);
        Monitor = new MonitorDeConexao(Nucleo.Api, AgendadorDoMonitor, Rede, Nucleo.Relogio);
        if (comClientes)
        {
            Cadastros = new CadastrosLocais(Nucleo.Banco, Nucleo.Api, Nucleo.Sessao, Monitor, new AgendadorFalso(), Nucleo.Relogio);
        }

        Envio = new EnvioDePedidos(pedidos.Pedidos, Nucleo.Api, Nucleo.Sessao, Monitor, Alarme, Cadastros);
    }

    /// <summary>Os cadastros ligados ao envio (só quando o ambiente nasce <c>comClientes</c>).</summary>
    public CadastrosLocais? Cadastros { get; }

    /// <summary>Os clientes cadastrados offline (só quando o ambiente nasce <c>comClientes</c>).</summary>
    public RepositorioDeClientesPendentes ClientesPendentes => Cadastros!.ClientesPendentes;

    /// <summary>O servidor de clientes falso.</summary>
    public ServidorDeClientesFalso Clientes => Pedidos.Cadastros.Clientes;

    /// <summary>O enviador dos clientes (só quando o ambiente nasce <c>comClientes</c>).</summary>
    public EnviadorDeClientes EnviadorDeClientes => Envio.EnviadorDeClientes!;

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

    public static async Task<AmbienteDeEnvio> CriarAsync(bool comClientes = false)
    {
        var pedidos = await AmbienteDePedidos.CriarAsync(comPermissaoDeClientes: comClientes);
        pedidos.Cadastros.Nucleo.Manipulador.Requisicoes.Clear();

        return new AmbienteDeEnvio(pedidos, comClientes);
    }

    /// <summary>Cadastra um cliente válido neste computador (id local negativo) e devolve o id local, o UUID e o id do endereço local.</summary>
    public (long IdLocal, Guid Uuid, long EnderecoLocal) CadastrarCliente(ClienteNovo? cliente = null, int minutosDepoisDoAnterior = 1)
    {
        Relogio.Avancar(TimeSpan.FromMinutes(minutosDepoisDoAnterior));
        var resultado = ClientesPendentes.Criar(cliente ?? ClientesDeTeste.Valido());
        if (!resultado.Gravou)
        {
            throw new InvalidOperationException("O cliente de teste não gravou: " + string.Join(" ", resultado.Problemas.Select(problema => problema.Mensagem)));
        }

        return (resultado.IdLocal, resultado.Uuid, Pedidos.Escalar($"SELECT MIN(id) FROM cliente_enderecos WHERE cliente_id = {resultado.IdLocal};"));
    }

    /// <summary>Fecha um pedido válido do cliente (que pode ser local, com id negativo).</summary>
    public PedidoLocal FecharPara(long clienteId, long enderecoId, int minutosDepoisDoAnterior = 1) =>
        Fechar(pedido => pedido with { ClienteId = clienteId, ClienteEnderecoId = enderecoId }, minutosDepoisDoAnterior);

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
        Cadastros?.Dispose();
        Monitor.Dispose();
        Pedidos.Dispose();
    }
}
