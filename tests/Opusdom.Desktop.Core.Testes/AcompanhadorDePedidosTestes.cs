using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Pedidos;
using Opusdom.Desktop.Core.Sessao;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class AcompanhadorDePedidosTestes
{
    private static AcaoDoServidor.Responder Erro(HttpStatusCode status, string json = "{}", params (string Nome, string Valor)[] cabecalhos) => new(status, json, cabecalhos);

    /// <summary>O estado da fila sem o dicionário de erros (comparado por referência no record).</summary>
    private static EstadoDoEnvio Foto(EstadoDoEnvio estado) => estado with { RecusaErros = SemErros };

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> SemErros = new Dictionary<string, IReadOnlyList<string>>();

    private static string TextoDoInstante(DateTimeOffset instante) => instante.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static async Task<List<PedidoLocal>> EnviarVariosAsync(AmbienteDeAcompanhamento ambiente, int quantidade)
    {
        var pedidos = new List<PedidoLocal>();
        for (var indice = 0; indice < quantidade; indice++)
        {
            pedidos.Add(ambiente.Envio.Fechar());
        }

        var resultado = await ambiente.Envio.Enviador.EnviarPendentesAsync();
        Assert.Equal(quantidade, resultado.Enviados);

        return pedidos;
    }

    [Fact]
    public async Task So_consulta_pedidos_enviados_com_id_no_servidor_e_ignora_rascunho_fila_e_recusado()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var enviado = await ambiente.EnviarAsync();
        var rascunho = ambiente.Envio.Pedidos.Repositorio.Salvar(ambiente.Envio.Pedidos.PedidoValido());
        var recusado = ambiente.Envio.Fechar();
        ambiente.Servidor.Enfileirar(Erro((HttpStatusCode)422, """{"message":"Cliente inativo.","codigo":"cliente_inativo"}"""));
        await ambiente.Envio.Enviador.EnviarPendentesAsync();
        Assert.Equal(SituacaoDoPedido.Recusado, ambiente.Envio.SituacaoDe(recusado.Id));
        // O envio automático mandaria um pedido recém fechado; por isso o "na fila" é plantado direto no banco (com um id de servidor
        // que não pode ser consultado enquanto o pedido não estiver Enviado).
        var naFila = ambiente.Envio.Fechar();
        await ambiente.AguardarAgendadoresAsync();
        ambiente.Servidor.Consultas.Clear();
        ambiente.ExecutarSql($"UPDATE pedidos_locais SET situacao = 'fechado', servidor_pedido_id = 9999 WHERE id = '{naFila.Id}'");
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.Envio.SituacaoDe(naFila.Id));

        var resultado = await ambiente.AtualizarAsync();

        Assert.Equal(DesfechoDoAcompanhamento.Concluido, resultado.Desfecho);
        Assert.Equal(new[] { ambiente.ServidorIdDe(enviado.Id) }, ambiente.Servidor.IdsConsultados.ToArray());
        Assert.Equal(SituacaoDoPedido.Rascunho, ambiente.Envio.SituacaoDe(rascunho.Id));
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.Envio.SituacaoDe(naFila.Id));
        Assert.Equal(SituacaoDoPedido.Recusado, ambiente.Envio.SituacaoDe(recusado.Id));
    }

    [Theory]
    [InlineData("concluido")]
    [InlineData("cancelado")]
    public async Task Pedido_com_status_terminal_nao_e_mais_consultado(string terminal)
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var andando = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite de crédito excedido");
        var fim = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite de crédito excedido");
        ambiente.Servidor.MudarStatus(fim.Id, terminal);

        await ambiente.AtualizarAsync();
        Assert.Equal(2, ambiente.Servidor.IdsConsultados.Count);
        Assert.Equal(terminal, ambiente.EstadoDe(fim.Id).ServidorStatus);

        ambiente.Servidor.Consultas.Clear();
        var segundo = await ambiente.AtualizarAsync();

        Assert.Equal(DesfechoDoAcompanhamento.Concluido, segundo.Desfecho);
        Assert.Equal([ambiente.ServidorIdDe(andando.Id)], ambiente.Servidor.IdsConsultados);
        Assert.DoesNotContain(ambiente.ServidorIdDe(fim.Id), ambiente.Servidor.IdsConsultados);
    }

    [Fact]
    public async Task Status_que_a_versao_nao_conhece_nao_e_terminal_e_continua_sendo_consultado()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var pedido = await ambiente.EnviarAsync();
        ambiente.Servidor.MudarStatus(pedido.Id, "em_separacao");

        await ambiente.AtualizarAsync();
        ambiente.Servidor.Consultas.Clear();
        await ambiente.AtualizarAsync();

        Assert.Equal("em_separacao", ambiente.EstadoDe(pedido.Id).ServidorStatus);
        Assert.Equal([ambiente.ServidorIdDe(pedido.Id)], ambiente.Servidor.IdsConsultados);
        Assert.False(StatusDoServidor.EhTerminal("em_separacao"));
        Assert.False(StatusDoServidor.EhTerminal(null));
        Assert.True(StatusDoServidor.EhTerminal(" Concluido "));
    }

    [Fact]
    public async Task So_acompanha_pedidos_enviados_nos_ultimos_60_dias()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var antigo = await ambiente.EnviarAsync();
        var naBorda = await ambiente.EnviarAsync();
        var recente = await ambiente.EnviarAsync();
        var agora = ambiente.Relogio.GetUtcNow();
        ambiente.ExecutarSql($"UPDATE pedidos_locais SET enviado_em = '{TextoDoInstante(agora - TimeSpan.FromDays(60) - TimeSpan.FromMinutes(1))}' WHERE id = '{antigo.Id}';");
        ambiente.ExecutarSql($"UPDATE pedidos_locais SET enviado_em = '{TextoDoInstante(agora - TimeSpan.FromDays(60))}' WHERE id = '{naBorda.Id}';");
        ambiente.ExecutarSql($"UPDATE pedidos_locais SET enviado_em = '{TextoDoInstante(agora - TimeSpan.FromDays(59))}' WHERE id = '{recente.Id}';");

        await ambiente.AtualizarAsync();

        Assert.DoesNotContain(ambiente.ServidorIdDe(antigo.Id), ambiente.Servidor.IdsConsultados);
        Assert.Contains(ambiente.ServidorIdDe(naBorda.Id), ambiente.Servidor.IdsConsultados);
        Assert.Contains(ambiente.ServidorIdDe(recente.Id), ambiente.Servidor.IdsConsultados);
    }

    [Fact]
    public async Task Consulta_do_mais_antigo_sem_atualizacao_para_o_mais_novo_e_no_maximo_100_por_ciclo()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var pedidos = await EnviarVariosAsync(ambiente, 120);
        var ids = pedidos.Select(pedido => ambiente.ServidorIdDe(pedido.Id)).ToList();

        var primeiro = await ambiente.AtualizarAsync();

        Assert.Equal(DesfechoDoAcompanhamento.Concluido, primeiro.Desfecho);
        Assert.Equal(AcompanhadorDePedidos.MaximoPorCiclo, primeiro.Consultados);
        Assert.Equal(ids.Take(100), ambiente.Servidor.IdsConsultados);

        ambiente.Servidor.Consultas.Clear();
        ambiente.Relogio.Avancar(TimeSpan.FromMinutes(10));
        var segundo = await ambiente.AtualizarAsync();

        Assert.Equal(100, segundo.Consultados);
        Assert.Equal(ids.Skip(100), ambiente.Servidor.IdsConsultados.Take(20));
        Assert.Equal(ids.Take(80), ambiente.Servidor.IdsConsultados.Skip(20));
    }

    [Fact]
    public async Task Pedido_nunca_atualizado_vem_antes_do_atualizado_ha_mais_tempo()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var pedidos = await EnviarVariosAsync(ambiente, 3);
        var agora = ambiente.Relogio.GetUtcNow();
        ambiente.ExecutarSql($"UPDATE pedidos_locais SET servidor_status_atualizado_em = '{TextoDoInstante(agora - TimeSpan.FromHours(1))}' WHERE id = '{pedidos[0].Id}';");
        ambiente.ExecutarSql($"UPDATE pedidos_locais SET servidor_status_atualizado_em = '{TextoDoInstante(agora - TimeSpan.FromHours(3))}' WHERE id = '{pedidos[1].Id}';");

        await ambiente.AtualizarAsync();

        Assert.Equal(new[] { pedidos[2], pedidos[1], pedidos[0] }.Select(pedido => ambiente.ServidorIdDe(pedido.Id)).ToList(), ambiente.Servidor.IdsConsultados.ToList());
    }

    [Fact]
    public async Task Mudanca_de_status_guarda_o_anterior_a_data_e_a_marca_de_nao_visto()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite de crédito excedido");
        Assert.True(ambiente.EstadoDe(pedido.Id).ServidorStatusVisto);
        Assert.Null(ambiente.EstadoDe(pedido.Id).ServidorStatusAnterior);
        ambiente.Servidor.MudarStatus(pedido.Id, StatusDoServidor.Montado);
        ambiente.Relogio.Avancar(TimeSpan.FromMinutes(5));

        var resultado = await ambiente.AtualizarAsync();

        var estado = ambiente.EstadoDe(pedido.Id);
        Assert.Equal(1, resultado.Mudaram);
        var linha = Assert.Single(resultado.Pedidos);
        Assert.Equal(SituacaoDoPedidoAcompanhado.Mudou, linha.Situacao);
        Assert.Equal(StatusDoServidor.Bloqueado, linha.StatusAnterior);
        Assert.Equal(StatusDoServidor.Montado, linha.StatusAtual);
        Assert.Equal(StatusDoServidor.Montado, estado.ServidorStatus);
        Assert.Equal(StatusDoServidor.Bloqueado, estado.ServidorStatusAnterior);
        Assert.Null(estado.ServidorMotivoBloqueio);
        Assert.Equal(ambiente.Relogio.GetUtcNow(), estado.ServidorStatusMudouEm);
        Assert.Equal(ambiente.Relogio.GetUtcNow(), estado.ServidorStatusAtualizadoEm);
        Assert.False(estado.ServidorStatusVisto);
        Assert.False(estado.ServidorNaoEncontrado);
        var naoVista = Assert.Single(ambiente.Repositorio.ListarMudancasNaoVistas());
        Assert.Equal(pedido.Id, naoVista.Id);
        Assert.Equal(pedido.NumeroLocal, naoVista.NumeroLocal);
        Assert.Equal(StatusDoServidor.Bloqueado, naoVista.StatusAnterior);
        Assert.Equal(StatusDoServidor.Montado, naoVista.StatusAtual);
    }

    [Fact]
    public async Task Resposta_igual_so_atualiza_a_data_da_consulta_e_nao_marca_mudanca()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite de crédito excedido");
        var antes = ambiente.EstadoDe(pedido.Id);
        ambiente.Relogio.Avancar(TimeSpan.FromMinutes(7));

        var resultado = await ambiente.AtualizarAsync();

        var depois = ambiente.EstadoDe(pedido.Id);
        Assert.Equal(0, resultado.Mudaram);
        Assert.Equal(SituacaoDoPedidoAcompanhado.Atualizado, Assert.Single(resultado.Pedidos).Situacao);
        Assert.Equal(StatusDoServidor.Bloqueado, depois.ServidorStatus);
        Assert.Equal("Limite de crédito excedido", depois.ServidorMotivoBloqueio);
        Assert.Null(depois.ServidorStatusAnterior);
        Assert.Null(depois.ServidorStatusMudouEm);
        Assert.True(depois.ServidorStatusVisto);
        Assert.Equal(ambiente.Relogio.GetUtcNow(), depois.ServidorStatusAtualizadoEm);
        Assert.Equal(antes.EnviadoEm, depois.EnviadoEm);
        Assert.Empty(ambiente.Repositorio.ListarMudancasNaoVistas());
    }

    [Fact]
    public async Task Uma_resposta_igual_nao_desmarca_a_mudanca_que_o_vendedor_ainda_nao_viu()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite de crédito excedido");
        ambiente.Servidor.MudarStatus(pedido.Id, StatusDoServidor.Pendente);
        await ambiente.AtualizarAsync();
        ambiente.Relogio.Avancar(TimeSpan.FromMinutes(10));

        await ambiente.AtualizarAsync();

        var estado = ambiente.EstadoDe(pedido.Id);
        Assert.False(estado.ServidorStatusVisto);
        Assert.Equal(StatusDoServidor.Bloqueado, estado.ServidorStatusAnterior);
        Assert.Equal(StatusDoServidor.Pendente, estado.ServidorStatus);

        Assert.True(ambiente.Repositorio.MarcarComoVisto(pedido.Id));
        Assert.True(ambiente.EstadoDe(pedido.Id).ServidorStatusVisto);
        Assert.False(ambiente.Repositorio.MarcarComoVisto(pedido.Id));
        Assert.Empty(ambiente.Repositorio.ListarMudancasNaoVistas());
        Assert.Equal(StatusDoServidor.Bloqueado, ambiente.EstadoDe(pedido.Id).ServidorStatusAnterior);
    }

    [Fact]
    public async Task Motivo_do_bloqueio_e_total_acompanham_o_servidor_sem_contar_como_mudanca_de_status()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite de crédito excedido");
        ambiente.Servidor.MudarStatus(pedido.Id, StatusDoServidor.Bloqueado, "Título vencido");
        ambiente.Servidor.PedidoDe(pedido.Id).GetType().GetProperty(nameof(PedidoNoServidor.Total))!.SetValue(ambiente.Servidor.PedidoDe(pedido.Id), "123.45");

        var resultado = await ambiente.AtualizarAsync();

        var estado = ambiente.EstadoDe(pedido.Id);
        Assert.Equal(0, resultado.Mudaram);
        Assert.Equal("Título vencido", estado.ServidorMotivoBloqueio);
        Assert.Equal(123.45m, estado.ServidorTotal);
        Assert.True(estado.ServidorStatusVisto);
    }

    [Fact]
    public async Task Status_chega_em_qualquer_caixa_e_e_guardado_normalizado()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Servidor.MudarStatus(pedido.Id, " Montado ");

        var resultado = await ambiente.AtualizarAsync();

        Assert.Equal(1, resultado.Mudaram);
        Assert.Equal(StatusDoServidor.Montado, ambiente.EstadoDe(pedido.Id).ServidorStatus);
    }

    [Fact]
    public async Task Resposta_403_vira_sem_permissao_sem_erro_e_nao_e_repetida_no_mesmo_login()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync(gatilhosAutomaticos: true);
        var primeiro = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        var segundo = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        await ambiente.AguardarAgendadoresAsync();
        ambiente.Servidor.Consultas.Clear();
        ambiente.Servidor.PadraoDoShow = Erro(HttpStatusCode.Forbidden, """{"message":"Você não tem permissão para acessar esta função."}""");
        var avisos = 0;
        ambiente.Acompanhador.SemPermissaoAlterada += () => avisos++;

        var resultado = await ambiente.AtualizarAsync();

        Assert.Equal(DesfechoDoAcompanhamento.SemPermissao, resultado.Desfecho);
        Assert.True(resultado.SemPermissao);
        Assert.Equal(TextosDoAcompanhamento.MensagemSemPermissaoParaConsultar, resultado.Mensagem);
        Assert.Single(ambiente.Servidor.Consultas);
        Assert.True(ambiente.Acompanhador.SemPermissaoParaConsultar);
        Assert.Equal(1, avisos);

        var repetido = await ambiente.AtualizarAsync();
        var automatico = await ambiente.Agendamento.AtualizarAgoraAsync();

        Assert.Equal(DesfechoDoAcompanhamento.SemPermissao, repetido.Desfecho);
        Assert.Equal(DesfechoDoAcompanhamento.SemPermissao, automatico.Desfecho);
        Assert.Single(ambiente.Servidor.Consultas);
        Assert.Equal(1, avisos);
        Assert.Equal(StatusDoServidor.Bloqueado, ambiente.EstadoDe(primeiro.Id).ServidorStatus);
        Assert.Equal(StatusDoServidor.Bloqueado, ambiente.EstadoDe(segundo.Id).ServidorStatus);
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.Envio.SituacaoDe(primeiro.Id));
        Assert.False(ambiente.Acompanhador.SemPermissaoParaConsultar && ambiente.Envio.Nucleo.Sessao.SessaoAtual!.Vencida);
    }

    [Fact]
    public async Task Depois_de_um_novo_login_a_falta_de_permissao_e_esquecida_e_o_app_tenta_de_novo()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Servidor.PadraoDoShow = Erro(HttpStatusCode.Forbidden, """{"message":"Sem permissão."}""");
        await ambiente.AtualizarAsync();
        Assert.True(ambiente.Acompanhador.SemPermissaoParaConsultar);

        // A sessão vence (401 no envio de outro pedido) e a pessoa entra de novo: a permissão pode ter mudado.
        ambiente.Servidor.Enfileirar(Erro(HttpStatusCode.Unauthorized, """{"message":"Unauthenticated."}"""));
        ambiente.Envio.Fechar();
        await ambiente.Envio.Enviador.EnviarPendentesAsync();
        Assert.True(ambiente.Envio.Nucleo.Sessao.SessaoAtual!.Vencida);
        Assert.True(ambiente.Acompanhador.SemPermissaoParaConsultar);

        ambiente.Servidor.PadraoDoShow = null;
        ambiente.Servidor.MudarStatus(pedido.Id, StatusDoServidor.Montado);
        ambiente.Envio.Nucleo.ConfigurarLoginNormal();
        await ambiente.Envio.Nucleo.EntrarComoAnaAsync();
        await ambiente.AguardarAgendadoresAsync();

        Assert.False(ambiente.Acompanhador.SemPermissaoParaConsultar);
        ambiente.Servidor.Consultas.Clear();
        var resultado = await ambiente.AtualizarAsync();

        // O login pode ter disparado um ciclo automático que já pegou a mudança; de um jeito ou de outro, o servidor voltou a ser consultado.
        Assert.Equal(DesfechoDoAcompanhamento.Concluido, resultado.Desfecho);
        Assert.NotEmpty(ambiente.Servidor.Consultas);
        Assert.Equal(StatusDoServidor.Montado, ambiente.EstadoDe(pedido.Id).ServidorStatus);
    }

    [Fact]
    public async Task Sair_da_conta_tambem_esquece_a_falta_de_permissao()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Servidor.PadraoDoShow = Erro(HttpStatusCode.Forbidden, """{"message":"Sem permissão."}""");
        await ambiente.AtualizarAsync();
        Assert.True(ambiente.Acompanhador.SemPermissaoParaConsultar);
        ambiente.Envio.Nucleo.Manipulador.Responder("POST", "/api/mobile/v1/logout", HttpStatusCode.NoContent, string.Empty);

        await ambiente.Envio.Nucleo.Sessao.SairAsync();

        Assert.False(ambiente.Acompanhador.SemPermissaoParaConsultar);
        var semSessao = await ambiente.AtualizarAsync();
        Assert.Equal(DesfechoDoAcompanhamento.SemSessao, semSessao.Desfecho);
    }

    [Fact]
    public async Task Resposta_404_marca_nao_encontrado_nao_apaga_nada_e_o_pedido_deixa_de_ser_consultado()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var sumiu = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        var fica = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        var estadoAntes = ambiente.EstadoDe(sumiu.Id);
        ambiente.Servidor.Remover(sumiu.Id);

        var resultado = await ambiente.AtualizarAsync();

        Assert.Equal(DesfechoDoAcompanhamento.Concluido, resultado.Desfecho);
        Assert.Equal(1, resultado.NaoEncontrados);
        var estado = ambiente.EstadoDe(sumiu.Id);
        Assert.True(estado.ServidorNaoEncontrado);
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.Envio.SituacaoDe(sumiu.Id));
        Assert.NotNull(ambiente.Envio.Repositorio.Obter(sumiu.Id));
        Assert.Single(ambiente.Envio.Repositorio.Obter(sumiu.Id)!.Itens);
        Assert.Equal(estadoAntes.ServidorPedidoId, estado.ServidorPedidoId);
        Assert.Equal(StatusDoServidor.Bloqueado, estado.ServidorStatus);
        Assert.Equal(estadoAntes.ServidorTotal, estado.ServidorTotal);
        Assert.Equal(estadoAntes.EnviadoEm, estado.EnviadoEm);
        Assert.False(ambiente.EstadoDe(fica.Id).ServidorNaoEncontrado);

        ambiente.Servidor.Consultas.Clear();
        await ambiente.AtualizarAsync();

        Assert.Equal([ambiente.ServidorIdDe(fica.Id)], ambiente.Servidor.IdsConsultados);
        Assert.Equal(1, ambiente.Repositorio.ContarAguardandoLiberacao());
    }

    [Fact]
    public async Task Resposta_401_vence_a_sessao_sem_apagar_nada_e_para_o_ciclo()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var primeiro = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        var segundo = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Servidor.MudarStatus(primeiro.Id, StatusDoServidor.Montado);
        ambiente.Servidor.EnfileirarConsultas(Erro(HttpStatusCode.Unauthorized, """{"message":"Unauthenticated."}"""));

        var resultado = await ambiente.AtualizarAsync();

        Assert.Equal(DesfechoDoAcompanhamento.SessaoVencida, resultado.Desfecho);
        Assert.True(ambiente.Envio.Nucleo.Sessao.SessaoAtual!.Vencida);
        Assert.Single(ambiente.Servidor.Consultas);
        Assert.Equal(StatusDoServidor.Bloqueado, ambiente.EstadoDe(primeiro.Id).ServidorStatus);
        Assert.Equal(StatusDoServidor.Bloqueado, ambiente.EstadoDe(segundo.Id).ServidorStatus);
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.Envio.SituacaoDe(primeiro.Id));
        Assert.False(ambiente.Acompanhador.SemPermissaoParaConsultar);

        var seguinte = await ambiente.AtualizarAsync();

        Assert.Equal(DesfechoDoAcompanhamento.SessaoVencida, seguinte.Desfecho);
        Assert.Single(ambiente.Servidor.Consultas);
    }

    public static IEnumerable<object[]> RespostasDeErro()
    {
        yield return new object[] { "queda de rede", new AcaoDoServidor.QuedaAntes(), DesfechoDoAcompanhamento.SemConexao };
        yield return new object[] { "tempo esgotado", new AcaoDoServidor.TempoEsgotado(), DesfechoDoAcompanhamento.SemConexao };
        yield return new object[] { "500", Erro(HttpStatusCode.InternalServerError, """{"message":"Server Error"}"""), DesfechoDoAcompanhamento.ServidorComProblema };
        yield return new object[] { "503", Erro(HttpStatusCode.ServiceUnavailable, """{"message":"Servidor em manutenção."}"""), DesfechoDoAcompanhamento.ServidorComProblema };
        yield return new object[] { "429", Erro((HttpStatusCode)429, """{"message":"Too Many Attempts."}""", ("Retry-After", "45")), DesfechoDoAcompanhamento.LimiteDeRequisicoes };
        yield return new object[] { "200 sem status", Erro(HttpStatusCode.OK, """{"data":{"id":0}}"""), DesfechoDoAcompanhamento.ServidorComProblema };
        yield return new object[] { "200 com corpo que nao e json", Erro(HttpStatusCode.OK, "<html>manutencao</html>"), DesfechoDoAcompanhamento.ServidorComProblema };
        yield return new object[] { "outro 4xx", Erro(HttpStatusCode.MethodNotAllowed, """{"message":"Método não permitido."}"""), DesfechoDoAcompanhamento.ServidorComProblema };
    }

    [Theory]
    [MemberData(nameof(RespostasDeErro))]
    public async Task Rede_timeout_5xx_429_e_resposta_estranha_terminam_o_ciclo_sem_alterar_nenhum_dado(string nome, AcaoDoServidor acao, DesfechoDoAcompanhamento esperado)
    {
        Assert.NotEmpty(nome);
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var primeiro = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite de crédito excedido");
        var segundo = await ambiente.EnviarAsync(StatusDoServidor.Pendente);
        ambiente.Servidor.MudarStatus(primeiro.Id, StatusDoServidor.Montado);
        ambiente.Servidor.EnfileirarConsultas(acao);
        var antes = new[] { primeiro, segundo }.Select(pedido => Foto(ambiente.EstadoDe(pedido.Id))).ToList();

        var resultado = await ambiente.AtualizarAsync();

        Assert.Equal(esperado, resultado.Desfecho);
        Assert.Empty(resultado.Pedidos);
        Assert.Single(ambiente.Servidor.Consultas);
        Assert.Equal(antes, new[] { primeiro, segundo }.Select(pedido => Foto(ambiente.EstadoDe(pedido.Id))).ToList());
        Assert.Equal(StatusDoServidor.Bloqueado, ambiente.EstadoDe(primeiro.Id).ServidorStatus);
        Assert.Equal("Limite de crédito excedido", ambiente.EstadoDe(primeiro.Id).ServidorMotivoBloqueio);
        Assert.Equal(StatusDoServidor.Pendente, ambiente.EstadoDe(segundo.Id).ServidorStatus);
        Assert.False(ambiente.Envio.Nucleo.Sessao.SessaoAtual!.Vencida);
        Assert.False(ambiente.Acompanhador.SemPermissaoParaConsultar);
        Assert.Empty(ambiente.Repositorio.ListarMudancasNaoVistas());
        Assert.Equal(2, ambiente.Repositorio.ContarAguardandoLiberacao());
    }

    [Fact]
    public async Task Erro_do_servidor_no_meio_do_ciclo_preserva_o_que_ja_foi_gravado_e_o_proximo_ciclo_continua()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var pedidos = new List<PedidoLocal>();
        for (var indice = 0; indice < 3; indice++)
        {
            pedidos.Add(await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite de crédito excedido"));
        }

        foreach (var pedido in pedidos)
        {
            ambiente.Servidor.MudarStatus(pedido.Id, StatusDoServidor.Montado);
        }

        ambiente.Servidor.EnfileirarConsultas(new AcaoDoServidor.Normal(), Erro(HttpStatusCode.InternalServerError));
        var primeiro = await ambiente.AtualizarAsync();

        Assert.Equal(DesfechoDoAcompanhamento.ServidorComProblema, primeiro.Desfecho);
        Assert.Equal(1, primeiro.Mudaram);
        Assert.Equal(StatusDoServidor.Montado, ambiente.EstadoDe(pedidos[0].Id).ServidorStatus);
        Assert.Equal(2, ambiente.Servidor.Consultas.Count);

        ambiente.Servidor.Consultas.Clear();
        var segundo = await ambiente.AtualizarAsync();

        Assert.Equal(DesfechoDoAcompanhamento.Concluido, segundo.Desfecho);
        // O que já foi atualizado vai para o fim da fila de consulta: os dois que faltavam vêm primeiro.
        Assert.Equal(new[] { pedidos[1], pedidos[2], pedidos[0] }.Select(pedido => ambiente.ServidorIdDe(pedido.Id)).ToList(), ambiente.Servidor.IdsConsultados.ToList());
    }

    [Fact]
    public async Task Resposta_429_pausa_o_acompanhamento_pelo_Retry_After_e_depois_volta()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Servidor.EnfileirarConsultas(Erro((HttpStatusCode)429, """{"message":"Too Many Attempts."}""", ("Retry-After", "45")));

        var primeiro = await ambiente.AtualizarAsync();

        Assert.Equal(DesfechoDoAcompanhamento.LimiteDeRequisicoes, primeiro.Desfecho);
        Assert.Equal(ambiente.Relogio.GetUtcNow() + TimeSpan.FromSeconds(45), ambiente.Acompanhador.PausadoAte);

        var durante = await ambiente.AtualizarAsync();
        Assert.Equal(DesfechoDoAcompanhamento.LimiteDeRequisicoes, durante.Desfecho);
        Assert.Single(ambiente.Servidor.Consultas);

        ambiente.Relogio.Avancar(TimeSpan.FromSeconds(46));
        ambiente.Servidor.MudarStatus(pedido.Id, StatusDoServidor.Montado);
        var depois = await ambiente.AtualizarAsync();

        Assert.Equal(DesfechoDoAcompanhamento.Concluido, depois.Desfecho);
        Assert.Equal(2, ambiente.Servidor.Consultas.Count);
        Assert.Equal(StatusDoServidor.Montado, ambiente.EstadoDe(pedido.Id).ServidorStatus);
    }

    [Fact]
    public async Task Resposta_de_outro_pedido_no_corpo_nao_e_gravada()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Servidor.EnfileirarConsultas(Erro(HttpStatusCode.OK, """{"data":{"id":999999,"status":"montado","motivo_bloqueio":null,"vtotal_nfe":"1.00"}}"""));

        var resultado = await ambiente.AtualizarAsync();

        Assert.Equal(DesfechoDoAcompanhamento.ServidorComProblema, resultado.Desfecho);
        Assert.Equal(StatusDoServidor.Bloqueado, ambiente.EstadoDe(pedido.Id).ServidorStatus);
    }

    [Fact]
    public async Task Conta_sem_a_permissao_de_gerenciar_pedidos_nao_acompanha_nem_chama_o_servidor()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Envio.Nucleo.Manipulador.Responder(
            "GET",
            "/api/mobile/v1/me",
            HttpStatusCode.OK,
            """{"usuario":{"id":7,"nome":"Ana Souza","email":"ana@demonstracao.test"},"tenant":{"id":"loja-demo","nome":"Loja Demonstração"},"permissoes":["tenant.pedidos-venda.ver"]}""");
        Assert.Equal(ResultadoDaAtualizacao.Atualizado, await ambiente.Envio.Nucleo.Sessao.AtualizarPerfilAsync());

        var resultado = await ambiente.AtualizarAsync();

        Assert.Equal(DesfechoDoAcompanhamento.SemPermissaoDaConta, resultado.Desfecho);
        Assert.Equal(TextosDoAcompanhamento.MensagemSemPermissaoDaConta, resultado.Mensagem);
        Assert.Empty(ambiente.Servidor.Consultas);
        Assert.False(ambiente.Acompanhador.SemPermissaoParaConsultar);
    }

    [Fact]
    public async Task Sem_sessao_ou_com_a_sessao_vencida_ou_sem_conexao_nada_e_consultado()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");

        ambiente.Envio.Monitor.RegistrarResultado(alcancou: false);
        var semConexao = await ambiente.AtualizarAsync();
        Assert.Equal(DesfechoDoAcompanhamento.SemConexao, semConexao.Desfecho);
        Assert.Empty(ambiente.Servidor.Consultas);

        ambiente.Envio.Monitor.RegistrarResultado(alcancou: true);
        ambiente.Servidor.EnfileirarConsultas(Erro(HttpStatusCode.Unauthorized, """{"message":"Unauthenticated."}"""));
        await ambiente.AtualizarAsync();
        Assert.True(ambiente.Envio.Nucleo.Sessao.SessaoAtual!.Vencida);
        ambiente.Servidor.Consultas.Clear();
        var vencida = await ambiente.AtualizarAsync();
        Assert.Equal(DesfechoDoAcompanhamento.SessaoVencida, vencida.Desfecho);
        Assert.Empty(ambiente.Servidor.Consultas);

        ambiente.Envio.Nucleo.Manipulador.Responder("POST", "/api/mobile/v1/logout", HttpStatusCode.NoContent, string.Empty);
        await ambiente.Envio.Nucleo.Sessao.SairAsync();
        var semSessao = await ambiente.AtualizarAsync();
        Assert.Equal(DesfechoDoAcompanhamento.SemSessao, semSessao.Desfecho);
        Assert.Empty(ambiente.Servidor.Consultas);
    }

    [Fact]
    public async Task So_um_ciclo_roda_por_vez_e_o_segundo_devolve_ja_em_andamento()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        var pausa = ambiente.Servidor.PausarProximaConsulta();

        var primeiro = ambiente.AtualizarAsync();
        await pausa.Chegou;
        var segundo = await ambiente.AtualizarAsync();

        Assert.Equal(DesfechoDoAcompanhamento.JaEmAndamento, segundo.Desfecho);
        Assert.Single(ambiente.Servidor.Consultas);

        pausa.Liberar();
        var concluido = await primeiro;

        Assert.Equal(DesfechoDoAcompanhamento.Concluido, concluido.Desfecho);
        Assert.Single(ambiente.Servidor.Consultas);
    }

    [Fact]
    public async Task Cancelar_o_ciclo_para_sem_alterar_o_pedido()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Servidor.MudarStatus(pedido.Id, StatusDoServidor.Montado);
        var pausa = ambiente.Servidor.PausarProximaConsulta();
        using var cancelamento = new System.Threading.CancellationTokenSource();

        var ciclo = ambiente.Acompanhador.AtualizarAsync(null, cancelamento.Token);
        await pausa.Chegou;
        await cancelamento.CancelAsync();
        var resultado = await ciclo;

        Assert.Equal(DesfechoDoAcompanhamento.Cancelado, resultado.Desfecho);
        Assert.Equal(StatusDoServidor.Bloqueado, ambiente.EstadoDe(pedido.Id).ServidorStatus);
        Assert.True(ambiente.EstadoDe(pedido.Id).ServidorStatusVisto);
    }

    [Fact]
    public async Task O_progresso_diz_qual_pedido_esta_sendo_consultado()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        await EnviarVariosAsync(ambiente, 3);
        var vistos = new List<ProgressoDoAcompanhamento>();

        await ambiente.Acompanhador.AtualizarAsync(new ProgressoParaTeste(vistos.Add));

        Assert.Equal([1, 2, 3], vistos.Select(progresso => progresso.Atual));
        Assert.All(vistos, progresso => Assert.Equal(3, progresso.Total));
        Assert.Equal("Atualizando status 2 de 3", vistos[1].Texto);
    }

    [Fact]
    public async Task A_consulta_so_le_e_nao_manda_nada_ao_servidor()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        var envios = ambiente.Envio.Envios;

        await ambiente.AtualizarAsync();

        Assert.Equal(envios, ambiente.Envio.Envios);
        var consulta = Assert.Single(ambiente.Servidor.Consultas);
        Assert.Equal("GET", consulta.Metodo);
        Assert.Equal($"/api/mobile/v1/pedidos-venda/{ambiente.ServidorIdDe(pedido.Id)}", consulta.Caminho);
        Assert.Equal(string.Empty, consulta.Corpo);
        Assert.False(consulta.Cabecalhos.ContainsKey("Idempotency-Key"));
        Assert.All(ambiente.Envio.Nucleo.Manipulador.Requisicoes.Where(r => r.Caminho.Contains("/pedidos-venda", StringComparison.Ordinal)), r => Assert.Contains(r.Metodo, new[] { "GET", "POST" }));
    }

    [Fact]
    public async Task O_token_e_os_dados_do_pedido_nao_vao_para_nenhum_texto_do_resultado()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        var textos = new List<string?>();
        foreach (var acao in new AcaoDoServidor[]
        {
            Erro(HttpStatusCode.InternalServerError, "{\"message\":\"token " + Ambiente.TokenDeTeste + " Mercearia Boa Vista\"}"),
            Erro(HttpStatusCode.OK, "{\"data\":{\"id\":1,\"status\":null,\"cliente\":\"Mercearia Boa Vista\"}}"),
        })
        {
            ambiente.Servidor.EnfileirarConsultas(acao);
            var resultado = await ambiente.AtualizarAsync();
            textos.Add(resultado.Mensagem);
            textos.Add(resultado.ToString());
        }

        Assert.All(textos, texto =>
        {
            Assert.DoesNotContain(Ambiente.TokenDeTeste, texto ?? string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain("Mercearia", texto ?? string.Empty, StringComparison.Ordinal);
        });
    }

    private sealed class ProgressoParaTeste(Action<ProgressoDoAcompanhamento> tratador) : IProgress<ProgressoDoAcompanhamento>
    {
        public void Report(ProgressoDoAcompanhamento value) => tratador(value);
    }
}
