using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class AgendadorDeEnvioTestes
{
    private static AcaoDoServidor.Responder Erro(HttpStatusCode status, string json = "{}") => new(status, json);

    [Fact]
    public async Task Fechar_um_pedido_com_conexao_e_sessao_em_dia_envia_na_hora_sem_o_vendedor_fazer_nada()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: true);

        var pedido = ambiente.Fechar();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(pedido.Id));
        Assert.Equal(1, ambiente.Envios);
        Assert.Equal(DesfechoDoEnvio.Concluido, ambiente.Agendamento.UltimoResultado!.Desfecho);
        Assert.False(ambiente.Agendamento.EmAndamento);
    }

    [Fact]
    public async Task Sem_conexao_o_pedido_fechado_fica_na_fila_e_nada_e_chamado()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: false);

        var pedido = ambiente.Fechar();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
        Assert.Equal(0, ambiente.Envios);
        Assert.Null(ambiente.Agendamento.UltimoResultado);
    }

    [Fact]
    public async Task Conexao_ainda_desconhecida_nao_dispara_envio_automatico()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();

        var pedido = ambiente.Fechar();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
        Assert.Equal(0, ambiente.Envios);
    }

    [Fact]
    public async Task Quando_a_conexao_volta_envia_a_fila_acumulada_em_ordem()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: false);
        var primeiro = ambiente.Fechar();
        var segundo = ambiente.Fechar();
        var terceiro = ambiente.Fechar();
        Assert.Equal(0, ambiente.Envios);

        ambiente.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal([primeiro.Id.ToString("D"), segundo.Id.ToString("D"), terceiro.Id.ToString("D")], ambiente.Servidor.Referencias);
        Assert.Equal(3, ambiente.Agendamento.UltimoResultado!.Enviados);
        Assert.All(new[] { primeiro, segundo, terceiro }, pedido => Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(pedido.Id)));
    }

    [Fact]
    public async Task Ao_abrir_o_app_com_conexao_envia_o_que_ficou_na_fila_e_recupera_o_pedido_preso_em_enviando()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var preso = ambiente.Fechar();
        var chave = ambiente.EstadoDe(preso.Id).ChaveDeIdempotencia;
        Assert.True(ambiente.Fila.MarcarEnviando(preso.Id, "x"));
        var normal = ambiente.Fechar();
        ambiente.Monitor.RegistrarResultado(alcancou: true);

        await ambiente.Agendamento.AoAbrirOAppAsync();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(preso.Id));
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(normal.Id));
        Assert.Equal(chave, ambiente.Servidor.Chaves[0]);
        Assert.Equal(preso.Id.ToString("D"), ambiente.Servidor.Referencias[0]);
    }

    [Fact]
    public async Task Ao_abrir_o_app_sem_conexao_o_pedido_preso_em_enviando_volta_para_a_fila_com_a_mesma_chave()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var preso = ambiente.Fechar();
        var chave = ambiente.EstadoDe(preso.Id).ChaveDeIdempotencia;
        Assert.True(ambiente.Fila.MarcarEnviando(preso.Id, "x"));
        ambiente.Monitor.RegistrarResultado(alcancou: false);

        await ambiente.Agendamento.AoAbrirOAppAsync();

        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(preso.Id));
        Assert.Equal(chave, ambiente.EstadoDe(preso.Id).ChaveDeIdempotencia);
        Assert.Equal(0, ambiente.Envios);
        Assert.Equal(1, ambiente.Fila.ContarNaFila());
    }

    [Fact]
    public async Task Sessao_vencida_nao_dispara_envio_automatico()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Servidor.Enfileirar(new AcaoDoServidor.Responder(HttpStatusCode.Unauthorized, """{"message":"Unauthenticated."}"""));
        ambiente.Fechar();
        await ambiente.Enviador.EnviarPendentesAsync();
        Assert.True(ambiente.Nucleo.Sessao.SessaoAtual!.Vencida);
        Assert.Equal(1, ambiente.Envios);

        var pedido = ambiente.Fechar();
        await ambiente.Agendamento.AguardarCicloAsync();
        await ambiente.Agendamento.AoAbrirOAppAsync();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
        Assert.Equal(1, ambiente.Envios);
        Assert.Equal(2, ambiente.Fila.ContarNaFila());
    }

    [Fact]
    public async Task Depois_do_login_envia_a_fila_que_esperava_a_sessao_sem_perder_nada()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Servidor.Enfileirar(new AcaoDoServidor.Responder(HttpStatusCode.Unauthorized, """{"message":"Unauthenticated."}"""));
        var primeiro = ambiente.Fechar();
        await ambiente.Enviador.EnviarPendentesAsync();
        var segundo = ambiente.Fechar();
        await ambiente.Agendamento.AguardarCicloAsync();
        Assert.Equal(1, ambiente.Envios);

        await ambiente.Nucleo.EntrarComoAnaAsync();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(primeiro.Id));
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(segundo.Id));
        Assert.Equal(3, ambiente.Envios);
        Assert.Equal(0, ambiente.Fila.ContarNaFila());
    }

    [Fact]
    public async Task O_alarme_e_armado_para_a_hora_da_proxima_tentativa_com_no_minimo_5_segundos_e_dispara_o_envio()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: true);
        ambiente.Servidor.Enfileirar(Erro(HttpStatusCode.ServiceUnavailable));
        var pedido = ambiente.Fechar();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
        Assert.True(ambiente.Alarme.Armado);
        Assert.Equal(TimeSpan.FromSeconds(30), ambiente.Alarme.Espera);

        ambiente.Relogio.Avancar(TimeSpan.FromSeconds(30));
        await ambiente.Alarme.Disparar();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(pedido.Id));
        Assert.Equal(2, ambiente.Envios);
        Assert.False(ambiente.Alarme.Armado);
    }

    [Fact]
    public async Task O_alarme_nunca_espera_menos_de_5_segundos()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: true);
        ambiente.Servidor.Enfileirar(Erro(HttpStatusCode.ServiceUnavailable));
        var pedido = ambiente.Fechar();
        await ambiente.Agendamento.AguardarCicloAsync();
        ambiente.Relogio.Avancar(TimeSpan.FromSeconds(28));

        // Faltam 2 s para a hora: reabrir o app rearma o alarme, mas nunca com menos de 5 s.
        await ambiente.Agendamento.AoAbrirOAppAsync();

        Assert.Equal(AgendadorDeEnvio.EsperaMinimaDoAlarme, ambiente.Alarme.Espera);
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
    }

    [Fact]
    public async Task O_alarme_nao_envia_com_a_conexao_caida()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: true);
        ambiente.Servidor.Enfileirar(Erro(HttpStatusCode.ServiceUnavailable));
        var pedido = ambiente.Fechar();
        await ambiente.Agendamento.AguardarCicloAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: false);
        ambiente.Relogio.Avancar(TimeSpan.FromMinutes(1));

        await ambiente.Alarme.Disparar();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(1, ambiente.Envios);
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
    }

    [Fact]
    public async Task Enviar_agora_ignora_a_espera_da_fila()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: true);
        ambiente.Servidor.Enfileirar(Erro(HttpStatusCode.ServiceUnavailable));
        var pedido = ambiente.Fechar();
        await ambiente.Agendamento.AguardarCicloAsync();
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));

        var resultado = await ambiente.Agendamento.EnviarAgoraAsync();

        Assert.Equal(1, resultado.Enviados);
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(pedido.Id));
        Assert.Equal(2, ambiente.Envios);
    }

    [Fact]
    public async Task Pedido_fechado_durante_um_ciclo_e_enviado_no_mesmo_ciclo_estendido_sem_duplicar()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: true);
        var primeiro = ambiente.Fechar();
        await ambiente.Agendamento.AguardarCicloAsync();
        var dentro = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var liberar = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fechouOSegundo = false;
        ambiente.Nucleo.Manipulador.Responder("POST", "/api/mobile/v1/pedidos-venda", async (requisicao, _) =>
        {
            if (!fechouOSegundo)
            {
                dentro.TrySetResult();
                await liberar.Task;
            }

            return ManipuladorSimulado.Resposta(HttpStatusCode.Created, """{"data":{"id":55,"status":"montado","vtotal_nfe":"200.00"}}""");
        });

        var lento = ambiente.Fechar();
        await dentro.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(ambiente.Agendamento.EmAndamento);
        var durante = ambiente.Fechar();
        fechouOSegundo = true;
        liberar.SetResult();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(primeiro.Id));
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(lento.Id));
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(durante.Id));
        Assert.Equal(3, ambiente.Nucleo.Manipulador.Quantidade("POST", "/api/mobile/v1/pedidos-venda"));
        Assert.False(ambiente.Agendamento.EmAndamento);
    }

    [Fact]
    public async Task O_andamento_do_ciclo_e_avisado_e_zera_no_fim()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: false);
        ambiente.Fechar();
        ambiente.Fechar();
        var textos = new List<string?>();
        var avisos = 0;
        ambiente.Agendamento.Alterado += () =>
        {
            avisos++;
            lock (textos)
            {
                textos.Add(ambiente.Agendamento.Progresso?.Texto);
            }
        };

        ambiente.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.True(avisos >= 3);
        Assert.Contains("Enviando pedido 1 de 2", textos);
        Assert.Contains("Enviando pedido 2 de 2", textos);
        Assert.Null(ambiente.Agendamento.Progresso);
        Assert.False(ambiente.Agendamento.EmAndamento);
    }

    [Fact]
    public async Task Parar_cancela_o_ciclo_e_depois_disso_nenhum_gatilho_envia()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: true);
        var pedido = ambiente.Fechar();
        await ambiente.Agendamento.AguardarCicloAsync();

        await ambiente.Agendamento.PararAsync();

        Assert.False(ambiente.Alarme.Armado);
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(pedido.Id));
    }

    [Fact]
    public async Task Descartado_o_agendador_ignora_os_gatilhos()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: true);
        ambiente.Envio.Dispose();

        var pedido = ambiente.Fechar();
        var resultado = await ambiente.Agendamento.EnviarAgoraAsync();

        Assert.Equal(DesfechoDoEnvio.Cancelado, resultado.Desfecho);
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
        Assert.Equal(0, ambiente.Envios);
    }

    [Fact]
    public async Task O_envio_nao_depende_da_sincronizacao_dos_cadastros()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: true);
        ambiente.Nucleo.Manipulador.Requisicoes.Clear();

        var pedido = ambiente.Fechar();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(pedido.Id));
        var requisicao = Assert.Single(ambiente.Nucleo.Manipulador.Requisicoes);
        Assert.Equal("POST", requisicao.Metodo);
        Assert.Equal("/api/mobile/v1/pedidos-venda", requisicao.Caminho);
    }
}
