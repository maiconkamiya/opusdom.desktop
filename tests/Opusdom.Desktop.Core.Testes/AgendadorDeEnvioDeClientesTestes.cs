using System;
using System.Linq;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>O agendador do envio com a etapa dos clientes: quando o cliente cadastrado dispara o ciclo, a ordem das etapas e o alarme.</summary>
public sealed class AgendadorDeEnvioDeClientesTestes
{
    [Fact]
    public async Task Cadastrar_um_cliente_com_conexao_dispara_o_ciclo_e_cadastra_no_servidor_sem_o_vendedor_fazer_nada()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        ambiente.Monitor.RegistrarResultado(alcancou: true);

        var (idLocal, uuid, _) = ambiente.CadastrarCliente();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(SituacaoDoClientePendente.Cadastrado, ambiente.ClientesPendentes.Obter(uuid)!.Situacao);
        Assert.Equal(1, ambiente.Clientes.Criados);
        Assert.Null(ambiente.Cadastros!.Catalogo.ObterCliente(idLocal));
        Assert.Single(ambiente.Agendamento.UltimoResultado!.Clientes);
    }

    [Fact]
    public async Task Sem_conexao_o_cliente_fica_na_fila_e_o_servidor_nao_e_chamado()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        ambiente.Monitor.RegistrarResultado(alcancou: false);

        var (_, uuid, _) = ambiente.CadastrarCliente();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(SituacaoDoClientePendente.Pendente, ambiente.ClientesPendentes.Obter(uuid)!.Situacao);
        Assert.Empty(ambiente.Clientes.Recebidas);
    }

    [Fact]
    public async Task Quando_a_conexao_volta_o_cliente_e_cadastrado_antes_do_pedido_que_o_usa()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        ambiente.Monitor.RegistrarResultado(alcancou: false);
        var (idLocal, uuid, enderecoLocal) = ambiente.CadastrarCliente();
        var pedido = ambiente.FecharPara(idLocal, enderecoLocal);

        ambiente.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(SituacaoDoClientePendente.Cadastrado, ambiente.ClientesPendentes.Obter(uuid)!.Situacao);
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(pedido.Id));
        Assert.Equal(1, ambiente.Clientes.Criados);
        Assert.Equal(1, ambiente.Envios);
    }

    [Fact]
    public async Task O_alarme_considera_a_proxima_tentativa_do_cliente_mesmo_sem_pedido_na_fila()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        ambiente.Monitor.RegistrarResultado(alcancou: true);
        ambiente.Clientes.Enfileirar(new AcaoDoServidor.Responder(System.Net.HttpStatusCode.ServiceUnavailable, "{}"));

        ambiente.CadastrarCliente();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.True(ambiente.Alarme.Armado);
        Assert.Equal(TimeSpan.FromSeconds(30), ambiente.Alarme.Espera);

        ambiente.Relogio.Avancar(TimeSpan.FromSeconds(31));
        await ambiente.Alarme.Disparar();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(2, ambiente.Clientes.Recebidas.Count);
        Assert.Equal(1, ambiente.Clientes.Criados);
        Assert.False(ambiente.Alarme.Armado);
    }

    [Fact]
    public async Task Ao_abrir_o_app_o_cliente_que_ficou_enviando_volta_a_fila_e_e_enviado_com_a_mesma_chave()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (_, uuid, _) = ambiente.CadastrarCliente();
        Assert.True(ambiente.ClientesPendentes.MarcarEnviando(uuid));
        ambiente.Monitor.RegistrarResultado(alcancou: true);

        await ambiente.Agendamento.AoAbrirOAppAsync();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(SituacaoDoClientePendente.Cadastrado, ambiente.ClientesPendentes.Obter(uuid)!.Situacao);
        Assert.Equal([uuid.ToString("D")], ambiente.Clientes.Chaves);
    }

    [Fact]
    public async Task O_resultado_do_ciclo_carrega_os_clientes_e_os_pedidos_e_o_desfecho_do_problema_dos_clientes()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        ambiente.CadastrarCliente();
        var normal = ambiente.Fechar();
        ambiente.Clientes.Enfileirar(new AcaoDoServidor.QuedaAntes());

        var resultado = await ambiente.Agendamento.EnviarAgoraAsync();

        // O pedido de um cliente real sai mesmo com o cadastro do cliente novo fora do ar, e o ciclo diz o que travou.
        Assert.Equal(1, resultado.Enviados);
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(normal.Id));
        Assert.Equal(DesfechoDoEnvio.SemConexao, resultado.Desfecho);
        Assert.Equal("Sem conexão com o servidor.", resultado.Mensagem);
        Assert.Equal(SituacaoDoEnvioDoCliente.Adiado, Assert.Single(resultado.Clientes).Situacao);
    }

    [Fact]
    public async Task Sem_cadastros_ligados_o_envio_so_trata_pedidos_como_antes()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Fechar();

        var resultado = await ambiente.Agendamento.EnviarAgoraAsync();

        Assert.Equal(DesfechoDoEnvio.Concluido, resultado.Desfecho);
        Assert.Empty(resultado.Clientes);
        Assert.Equal(1, resultado.Enviados);
        Assert.Null(ambiente.Envio.EnviadorDeClientes);
    }

    [Fact]
    public async Task O_cliente_cadastrado_conta_nos_pendentes_ate_o_servidor_aceitar()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        ambiente.CadastrarCliente();
        ambiente.CadastrarCliente(ClientesDeTeste.ValidoPj());

        Assert.Equal(2, ambiente.ClientesPendentes.ContarNaoEnviados());
        Assert.Equal(2, ambiente.ClientesPendentes.ListarNaoCadastrados().Count);

        await ambiente.Agendamento.EnviarAgoraAsync();

        Assert.Equal(0, ambiente.ClientesPendentes.ContarNaoEnviados());
        Assert.Empty(ambiente.ClientesPendentes.ListarNaoCadastrados());
        Assert.Equal(2, ambiente.ClientesPendentes.Listar().Count(cliente => cliente.Situacao == SituacaoDoClientePendente.Cadastrado));
    }
}
