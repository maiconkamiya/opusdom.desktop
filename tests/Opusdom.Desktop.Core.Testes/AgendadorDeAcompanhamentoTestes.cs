using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>Os gatilhos do acompanhamento: depois do envio, ao abrir, ao reconectar, a cada 10 minutos, sob demanda. Nunca offline nem com sessão vencida.</summary>
public sealed class AgendadorDeAcompanhamentoTestes
{
    private static AcaoDoServidor.Responder Erro(HttpStatusCode status, string json = "{}") => new(status, json);

    /// <summary>Vence a sessão com um 401 no envio de outro pedido (o jeito real de a sessão vencer).</summary>
    private static async Task VencerASessaoAsync(AmbienteDeAcompanhamento ambiente)
    {
        ambiente.Servidor.Enfileirar(Erro(HttpStatusCode.Unauthorized, """{"message":"Unauthenticated."}"""));
        ambiente.Envio.Fechar();

        // Com a conexão conhecida, fechar o pedido já dispara o ciclo automático de envio, e o enviador só roda um ciclo por vez: se ele estiver com a
        // vez, o envio direto abaixo volta na hora (JaEmAndamento) sem ter levado o 401. Esperar o ciclo é o sinal de que o 401 já foi tratado; o
        // envio direto cobre o caso de o fechamento não ter disparado ciclo nenhum.
        await ambiente.Envio.Agendamento.AguardarCicloAsync();
        await ambiente.Envio.Enviador.EnviarPendentesAsync();
        Assert.True(ambiente.Envio.Nucleo.Sessao.SessaoAtual!.Vencida);
    }

    [Fact]
    public async Task Logo_depois_de_um_envio_com_sucesso_consulta_o_primeiro_status()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync(gatilhosAutomaticos: true);
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: true);
        ambiente.Servidor.StatusDoProximoPedido(StatusDoServidor.Bloqueado, "Limite de crédito excedido");

        var pedido = ambiente.Envio.Fechar();
        await ambiente.AguardarAgendadoresAsync();

        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.Envio.SituacaoDe(pedido.Id));
        Assert.Equal(new[] { ambiente.ServidorIdDe(pedido.Id) }, ambiente.Servidor.IdsConsultados.ToArray());
        Assert.NotNull(ambiente.EstadoDe(pedido.Id).ServidorStatusAtualizadoEm);
        Assert.Equal(DesfechoDoAcompanhamento.Concluido, ambiente.Agendamento.UltimoResultado!.Desfecho);
        Assert.False(ambiente.Agendamento.EmAndamento);
    }

    [Fact]
    public async Task Envio_que_nao_levou_nenhum_pedido_ao_servidor_nao_dispara_acompanhamento()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync(gatilhosAutomaticos: true);
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: true);
        ambiente.Servidor.Enfileirar(Erro((HttpStatusCode)422, """{"message":"Cliente inativo.","codigo":"cliente_inativo"}"""));

        ambiente.Envio.Fechar();
        await ambiente.AguardarAgendadoresAsync();

        Assert.Empty(ambiente.Servidor.Consultas);
        Assert.Null(ambiente.Agendamento.UltimoResultado);
    }

    [Fact]
    public async Task Ao_abrir_o_app_com_sessao_em_dia_e_conexao_atualiza_e_arma_o_ciclo_de_10_minutos_uma_vez_so()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync(gatilhosAutomaticos: true);
        await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.AguardarAgendadoresAsync();
        ambiente.Servidor.Consultas.Clear();

        await ambiente.Agendamento.AoAbrirOAppAsync();
        await ambiente.Agendamento.AguardarCicloAsync();
        await ambiente.Agendamento.AoAbrirOAppAsync();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(2, ambiente.Servidor.Consultas.Count);
        Assert.Equal(1, ambiente.AgendadorDoCiclo.Agendamentos);
        Assert.True(ambiente.AgendadorDoCiclo.Ativo);
        Assert.Equal(TimeSpan.FromMinutes(10), ambiente.AgendadorDoCiclo.Intervalo);
        Assert.Equal(AgendadorDeAcompanhamento.IntervaloPadrao, ambiente.AgendadorDoCiclo.Intervalo);
    }

    [Fact]
    public async Task Ao_abrir_o_app_sem_conexao_nao_consulta_mas_deixa_o_ciclo_armado()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync(gatilhosAutomaticos: true);
        await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: false);

        await ambiente.Agendamento.AoAbrirOAppAsync();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Empty(ambiente.Servidor.Consultas);
        Assert.True(ambiente.AgendadorDoCiclo.Ativo);
        Assert.Null(ambiente.Agendamento.UltimoResultado);
    }

    [Fact]
    public async Task Quando_a_conexao_volta_atualiza_os_pedidos_enviados()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync(gatilhosAutomaticos: true);
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: false);
        ambiente.Servidor.MudarStatus(pedido.Id, StatusDoServidor.Montado);
        Assert.Empty(ambiente.Servidor.Consultas);

        ambiente.Envio.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.AguardarAgendadoresAsync();

        Assert.Single(ambiente.Servidor.Consultas);
        Assert.Equal(StatusDoServidor.Montado, ambiente.EstadoDe(pedido.Id).ServidorStatus);
        Assert.Equal(StatusDoServidor.Bloqueado, ambiente.EstadoDe(pedido.Id).ServidorStatusAnterior);
        Assert.False(ambiente.EstadoDe(pedido.Id).ServidorStatusVisto);
    }

    [Fact]
    public async Task A_cada_10_minutos_enquanto_conectado_consulta_de_novo_e_offline_nao()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync(gatilhosAutomaticos: true);
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.AguardarAgendadoresAsync();
        await ambiente.Agendamento.AoAbrirOAppAsync();
        await ambiente.Agendamento.AguardarCicloAsync();
        ambiente.Servidor.Consultas.Clear();
        ambiente.Servidor.MudarStatus(pedido.Id, StatusDoServidor.Montado);

        await ambiente.AgendadorDoCiclo.Disparar();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Single(ambiente.Servidor.Consultas);
        Assert.Equal(StatusDoServidor.Montado, ambiente.EstadoDe(pedido.Id).ServidorStatus);

        ambiente.Envio.Monitor.RegistrarResultado(alcancou: false);
        ambiente.Servidor.Consultas.Clear();
        await ambiente.AgendadorDoCiclo.Disparar();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Empty(ambiente.Servidor.Consultas);
    }

    [Fact]
    public async Task Sob_demanda_atualiza_na_hora_e_explica_quando_nao_pode()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync(gatilhosAutomaticos: true);
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.AguardarAgendadoresAsync();
        ambiente.Servidor.MudarStatus(pedido.Id, StatusDoServidor.Montado);

        var resultado = await ambiente.Agendamento.AtualizarAgoraAsync();

        Assert.Equal(DesfechoDoAcompanhamento.Concluido, resultado.Desfecho);
        Assert.Equal(1, resultado.Mudaram);
        Assert.Equal(resultado, ambiente.Agendamento.UltimoResultado);

        ambiente.Envio.Monitor.RegistrarResultado(alcancou: false);
        var offline = await ambiente.Agendamento.AtualizarAgoraAsync();

        Assert.Equal(DesfechoDoAcompanhamento.SemConexao, offline.Desfecho);
        Assert.Equal(TextosDoAcompanhamento.MensagemSemConexao, offline.Mensagem);
    }

    [Fact]
    public async Task Com_sessao_vencida_nenhum_gatilho_consulta_o_servidor()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync(gatilhosAutomaticos: true);
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.AguardarAgendadoresAsync();
        await VencerASessaoAsync(ambiente);
        ambiente.Servidor.Consultas.Clear();
        ambiente.Servidor.MudarStatus(pedido.Id, StatusDoServidor.Montado);

        await ambiente.Agendamento.AoAbrirOAppAsync();
        await ambiente.AgendadorDoCiclo.Disparar();
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: false);
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.AguardarAgendadoresAsync();
        var sobDemanda = await ambiente.Agendamento.AtualizarAgoraAsync();

        Assert.Empty(ambiente.Servidor.Consultas);
        Assert.Equal(DesfechoDoAcompanhamento.SessaoVencida, sobDemanda.Desfecho);
        Assert.Equal(StatusDoServidor.Bloqueado, ambiente.EstadoDe(pedido.Id).ServidorStatus);
    }

    [Fact]
    public async Task Quando_o_vendedor_entra_de_novo_depois_da_sessao_vencida_o_acompanhamento_recomeca()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync(gatilhosAutomaticos: true);
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.AguardarAgendadoresAsync();
        await VencerASessaoAsync(ambiente);
        ambiente.Servidor.Consultas.Clear();
        ambiente.Servidor.MudarStatus(pedido.Id, StatusDoServidor.Montado);
        ambiente.Envio.Nucleo.ConfigurarLoginNormal();

        await ambiente.Envio.Nucleo.EntrarComoAnaAsync();
        await ambiente.AguardarAgendadoresAsync();

        Assert.NotEmpty(ambiente.Servidor.Consultas);
        Assert.Equal(StatusDoServidor.Montado, ambiente.EstadoDe(pedido.Id).ServidorStatus);
    }

    [Fact]
    public async Task Gatilho_que_chega_durante_um_ciclo_roda_mais_uma_vez_quando_ele_termina()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync(gatilhosAutomaticos: true);
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.AguardarAgendadoresAsync();
        ambiente.Servidor.Consultas.Clear();
        await ambiente.Agendamento.AoAbrirOAppAsync();
        await ambiente.Agendamento.AguardarCicloAsync();
        ambiente.Servidor.Consultas.Clear();
        var pausa = ambiente.Servidor.PausarProximaConsulta();

        var primeiro = ambiente.Agendamento.AtualizarAgoraAsync();
        await pausa.Chegou;
        Assert.True(ambiente.Agendamento.EmAndamento);
        await ambiente.AgendadorDoCiclo.Disparar();
        var repetido = await ambiente.Agendamento.AtualizarAgoraAsync();
        Assert.Equal(DesfechoDoAcompanhamento.JaEmAndamento, repetido.Desfecho);
        ambiente.Servidor.MudarStatus(pedido.Id, StatusDoServidor.Montado);
        pausa.Liberar();
        await primeiro;
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(2, ambiente.Servidor.Consultas.Count);
        Assert.Equal(StatusDoServidor.Montado, ambiente.EstadoDe(pedido.Id).ServidorStatus);
        Assert.False(ambiente.Agendamento.EmAndamento);
    }

    [Fact]
    public async Task Resposta_de_erro_no_ciclo_automatico_nunca_sobrescreve_o_status()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync(gatilhosAutomaticos: true);
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite de crédito excedido");
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.AguardarAgendadoresAsync();
        await ambiente.Agendamento.AoAbrirOAppAsync();
        await ambiente.Agendamento.AguardarCicloAsync();
        ambiente.Servidor.Consultas.Clear();
        ambiente.Servidor.EnfileirarConsultas(Erro(HttpStatusCode.InternalServerError, """{"message":"Server Error"}"""));

        await ambiente.AgendadorDoCiclo.Disparar();
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(DesfechoDoAcompanhamento.ServidorComProblema, ambiente.Agendamento.UltimoResultado!.Desfecho);
        Assert.Equal(StatusDoServidor.Bloqueado, ambiente.EstadoDe(pedido.Id).ServidorStatus);
        Assert.Equal("Limite de crédito excedido", ambiente.EstadoDe(pedido.Id).ServidorMotivoBloqueio);
        Assert.False(ambiente.Agendamento.EmAndamento);
    }

    [Fact]
    public async Task Falta_de_permissao_avisa_a_interface_e_os_ciclos_seguintes_nao_consultam()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync(gatilhosAutomaticos: true);
        await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.AguardarAgendadoresAsync();
        ambiente.Servidor.Consultas.Clear();
        await ambiente.Agendamento.AoAbrirOAppAsync();
        await ambiente.Agendamento.AguardarCicloAsync();
        ambiente.Servidor.Consultas.Clear();
        ambiente.Servidor.PadraoDoShow = Erro(HttpStatusCode.Forbidden, """{"message":"Sem permissão."}""");
        var avisos = 0;
        ambiente.Agendamento.Alterado += () =>
        {
            if (ambiente.Agendamento.SemPermissaoParaConsultar)
            {
                avisos++;
            }
        };

        await ambiente.AgendadorDoCiclo.Disparar();
        await ambiente.Agendamento.AguardarCicloAsync();
        await ambiente.AgendadorDoCiclo.Disparar();
        await ambiente.Agendamento.AguardarCicloAsync();
        await ambiente.Agendamento.AtualizarAgoraAsync();

        Assert.True(ambiente.Agendamento.SemPermissaoParaConsultar);
        Assert.Single(ambiente.Servidor.Consultas);
        Assert.True(avisos > 0);
    }

    [Fact]
    public async Task Parar_cancela_o_ciclo_em_curso_sem_gravar_nada_e_espera_ele_terminar()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync(gatilhosAutomaticos: true);
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.AguardarAgendadoresAsync();
        ambiente.Servidor.MudarStatus(pedido.Id, StatusDoServidor.Montado);
        var pausa = ambiente.Servidor.PausarProximaConsulta();

        var ciclo = ambiente.Agendamento.AtualizarAgoraAsync();
        await pausa.Chegou;
        await ambiente.Agendamento.PararAsync();
        var resultado = await ciclo;

        Assert.Equal(DesfechoDoAcompanhamento.Cancelado, resultado.Desfecho);
        Assert.False(ambiente.Agendamento.EmAndamento);
        Assert.Equal(StatusDoServidor.Bloqueado, ambiente.EstadoDe(pedido.Id).ServidorStatus);
    }

    [Fact]
    public async Task Depois_de_descartado_o_agendador_desliga_o_ciclo_e_ignora_os_gatilhos()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync(gatilhosAutomaticos: true);
        await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.AguardarAgendadoresAsync();
        await ambiente.Agendamento.AoAbrirOAppAsync();
        await ambiente.Agendamento.AguardarCicloAsync();
        ambiente.Servidor.Consultas.Clear();

        ambiente.Agendamento.Dispose();
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: false);
        ambiente.Envio.Monitor.RegistrarResultado(alcancou: true);
        var sobDemanda = await ambiente.Agendamento.AtualizarAgoraAsync();

        Assert.False(ambiente.AgendadorDoCiclo.Ativo);
        Assert.Empty(ambiente.Servidor.Consultas);
        Assert.Equal(DesfechoDoAcompanhamento.Cancelado, sobDemanda.Desfecho);
    }
}
