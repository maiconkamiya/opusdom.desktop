using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Pedidos;
using Opusdom.Desktop.Core.Sessao;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class EnviadorDePedidosTestes
{
    private const string Rota = "/api/mobile/v1/pedidos-venda";

    private static AcaoDoServidor.Responder Erro(HttpStatusCode status, string json, params (string Nome, string Valor)[] cabecalhos) => new(status, json, cabecalhos);

    private static AcaoDoServidor.Responder Recusa422(string mensagem, string codigo, string erros = "{}", string extras = "") =>
        Erro((HttpStatusCode)422, $$"""{"message":"{{mensagem}}","codigo":"{{codigo}}","errors":{{erros}}{{extras}}}""");

    [Fact]
    public async Task Envia_o_pedido_fechado_com_a_chave_e_o_corpo_do_montador_e_guarda_a_resposta_do_servidor()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        var corpoEsperado = MontadorDoCorpoDoPedido.Montar(pedido);
        var chaveDoFechamento = ambiente.EstadoDe(pedido.Id).ChaveDeIdempotencia;

        var resultado = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.Concluido, resultado.Desfecho);
        Assert.Equal(1, resultado.Enviados);
        Assert.Equal(0, resultado.Recusados);
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(pedido.Id));
        Assert.Single(ambiente.Servidor.Pedidos);
        Assert.Equal(pedido.Id.ToString("D"), ambiente.Servidor.Referencias[0]);
        Assert.False(string.IsNullOrWhiteSpace(chaveDoFechamento));
        Assert.Equal(chaveDoFechamento, ambiente.Servidor.Chaves[0]);
        Assert.True(JsonNode.DeepEquals(corpoEsperado, JsonNode.Parse(ambiente.Servidor.Recebidas[0].Corpo)));
        Assert.Equal("Bearer " + Ambiente.TokenDeTeste, ambiente.Servidor.Recebidas[0].Cabecalhos["Authorization"]);

        var estado = ambiente.EstadoDe(pedido.Id);
        Assert.Equal(1001, estado.ServidorPedidoId);
        Assert.Equal(StatusDoServidor.Montado, estado.ServidorStatus);
        Assert.Equal(ambiente.Relogio.GetUtcNow(), estado.EnviadoEm);
        Assert.Equal(200m, estado.ServidorTotal);
        Assert.Null(estado.UltimoErro);
        Assert.Null(estado.ProximaTentativaEm);
        Assert.Equal(0, ambiente.Fila.ContarNaFila());
    }

    [Theory]
    [InlineData(StatusDoServidor.Montado, null)]
    [InlineData(StatusDoServidor.Pendente, null)]
    [InlineData(StatusDoServidor.Bloqueado, "Limite de crédito excedido")]
    [InlineData(StatusDoServidor.Orcamento, null)]
    public async Task Pendente_bloqueado_e_orcamento_tambem_sao_pedidos_enviados(string status, string? motivo)
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        ambiente.Servidor.StatusDoProximoPedido(status, motivo);

        var resultado = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(1, resultado.Enviados);
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(pedido.Id));
        var estado = ambiente.EstadoDe(pedido.Id);
        Assert.Equal(status, estado.ServidorStatus);
        Assert.Equal(motivo, estado.ServidorMotivoBloqueio);
        Assert.Null(estado.RecusaMensagem);
    }

    [Fact]
    public async Task Um_pedido_enviado_nao_e_enviado_de_novo_no_ciclo_seguinte()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Fechar();

        await ambiente.Enviador.EnviarPendentesAsync();
        var segundo = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.Concluido, segundo.Desfecho);
        Assert.Empty(segundo.Pedidos);
        Assert.Equal(1, ambiente.Envios);
        Assert.Single(ambiente.Servidor.Pedidos);
    }

    [Fact]
    public async Task Resposta_200_repetido_do_servidor_vira_enviado_sem_duplicar_o_pedido()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        ambiente.Servidor.Enfileirar(new AcaoDoServidor.QuedaDepoisDeCriar());
        await ambiente.Enviador.EnviarPendentesAsync();
        Assert.Single(ambiente.Servidor.Pedidos);

        // Perde-se também a chave de idempotência (backup antigo, por exemplo): sobra a camada da referencia_externa, que devolve 200 "repetido".
        ambiente.Pedidos.ExecutarSql($"UPDATE pedidos_locais SET chave_idempotencia = '{Guid.NewGuid()}' WHERE id = '{pedido.Id}';");
        var resultado = await ambiente.Enviador.EnviarPendentesAsync(ignorarEspera: true);

        Assert.Equal(1, resultado.Enviados);
        Assert.True(resultado.Pedidos[0].Repetido);
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(pedido.Id));
        Assert.Single(ambiente.Servidor.Pedidos);
        Assert.Equal(1001, ambiente.EstadoDe(pedido.Id).ServidorPedidoId);
        Assert.Equal(2, ambiente.Envios);
    }

    [Fact]
    public async Task Resposta_perdida_depois_de_o_servidor_criar_o_pedido_e_resolvida_com_a_mesma_chave_e_um_pedido_so()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        var chave = ambiente.EstadoDe(pedido.Id).ChaveDeIdempotencia;
        ambiente.Servidor.Enfileirar(new AcaoDoServidor.QuedaDepoisDeCriar());

        var primeiro = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.SemConexao, primeiro.Desfecho);
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
        Assert.Single(ambiente.Servidor.Pedidos);
        Assert.Equal(1, ambiente.EstadoDe(pedido.Id).Tentativas);

        ambiente.Relogio.Avancar(TimeSpan.FromSeconds(31));
        var segundo = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(1, segundo.Enviados);
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(pedido.Id));
        Assert.Single(ambiente.Servidor.Pedidos);
        Assert.Equal(2, ambiente.Envios);
        Assert.Equal(chave, ambiente.Servidor.Chaves[0]);
        Assert.Equal(chave, ambiente.Servidor.Chaves[1]);
        Assert.Equal(1001, ambiente.EstadoDe(pedido.Id).ServidorPedidoId);
    }

    [Fact]
    public async Task Pedido_que_ficou_enviando_volta_para_a_fila_com_a_mesma_chave_sem_consumir_tentativa()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        var chave = ambiente.EstadoDe(pedido.Id).ChaveDeIdempotencia;
        Assert.True(ambiente.Fila.MarcarEnviando(pedido.Id, "outra-chave-que-nao-vale"));
        Assert.Equal(SituacaoDoPedido.Enviando, ambiente.SituacaoDe(pedido.Id));

        Assert.Equal(1, ambiente.Enviador.RecolocarPresosNaFila());

        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
        var estado = ambiente.EstadoDe(pedido.Id);
        Assert.Equal(chave, estado.ChaveDeIdempotencia);
        Assert.Equal(0, estado.Tentativas);
        Assert.Equal(0, ambiente.Envios);
    }

    [Fact]
    public async Task O_ciclo_tambem_recupera_o_pedido_que_ficou_enviando_antes_de_comecar()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        var chave = ambiente.EstadoDe(pedido.Id).ChaveDeIdempotencia;
        Assert.True(ambiente.Fila.MarcarEnviando(pedido.Id, "x"));

        var resultado = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(1, resultado.Enviados);
        Assert.Equal(chave, ambiente.Servidor.Chaves[0]);
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(pedido.Id));
    }

    [Fact]
    public async Task O_pedido_so_vira_enviando_antes_da_chamada_e_so_vira_enviado_depois_da_resposta()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        string? situacaoDuranteAChamada = null;
        ambiente.Nucleo.Manipulador.Responder("POST", Rota, (_, _) =>
        {
            situacaoDuranteAChamada = ambiente.SituacaoDe(pedido.Id);

            return Task.FromResult(ManipuladorSimulado.Resposta(HttpStatusCode.InternalServerError, "{}"));
        });

        await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(SituacaoDoPedido.Enviando, situacaoDuranteAChamada);
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
    }

    [Fact]
    public async Task Envia_do_mais_antigo_para_o_mais_novo_pelo_fechamento_e_nao_pela_criacao()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var primeiroCriado = ambiente.Repositorio.Salvar(ambiente.Pedidos.PedidoValido());
        var segundoCriado = ambiente.Repositorio.Salvar(ambiente.Pedidos.PedidoValido());
        var terceiroCriado = ambiente.Repositorio.Salvar(ambiente.Pedidos.PedidoValido());
        ambiente.Relogio.Avancar(TimeSpan.FromMinutes(1));
        Assert.True(ambiente.Repositorio.Fechar(segundoCriado.Id).Fechado);
        ambiente.Relogio.Avancar(TimeSpan.FromMinutes(1));
        Assert.True(ambiente.Repositorio.Fechar(terceiroCriado.Id).Fechado);
        ambiente.Relogio.Avancar(TimeSpan.FromMinutes(1));
        Assert.True(ambiente.Repositorio.Fechar(primeiroCriado.Id).Fechado);

        var progresso = new List<ProgressoDoEnvio>();
        var resultado = await ambiente.Enviador.EnviarPendentesAsync(new ProgressoSimples(progresso.Add));

        Assert.Equal(3, resultado.Enviados);
        Assert.Equal(
            [segundoCriado.Id.ToString("D"), terceiroCriado.Id.ToString("D"), primeiroCriado.Id.ToString("D")],
            ambiente.Servidor.Referencias);
        Assert.Equal(["Enviando pedido 1 de 3", "Enviando pedido 2 de 3", "Enviando pedido 3 de 3"], progresso.Select(item => item.Texto));
    }

    [Fact]
    public async Task So_um_ciclo_roda_por_vez_e_o_segundo_responde_ja_em_andamento()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        var dentro = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var liberar = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ambiente.Nucleo.Manipulador.Responder("POST", Rota, async (_, _) =>
        {
            dentro.TrySetResult();
            await liberar.Task;

            return ManipuladorSimulado.Resposta(HttpStatusCode.Created, """{"data":{"id":77,"status":"montado","vtotal_nfe":"200.00"}}""");
        });

        var primeiro = ambiente.Enviador.EnviarPendentesAsync();
        await dentro.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var segundo = await ambiente.Enviador.EnviarPendentesAsync();
        liberar.SetResult();
        var resultadoDoPrimeiro = await primeiro;

        Assert.Equal(DesfechoDoEnvio.JaEmAndamento, segundo.Desfecho);
        Assert.Equal(DesfechoDoEnvio.Concluido, resultadoDoPrimeiro.Desfecho);
        Assert.Equal(1, resultadoDoPrimeiro.Enviados);
        Assert.Equal(1, ambiente.Nucleo.Manipulador.Quantidade("POST", Rota));
        Assert.Equal(77, ambiente.EstadoDe(pedido.Id).ServidorPedidoId);
    }

    [Fact]
    public async Task A_espera_cresce_30_segundos_1_2_5_10_e_depois_sempre_10_minutos()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        ambiente.Servidor.Padrao = Erro(HttpStatusCode.ServiceUnavailable, """{"message":"Servidor em manutenção."}""");
        TimeSpan[] esperadas = [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(10)];

        for (var indice = 0; indice < esperadas.Length; indice++)
        {
            var resultado = await ambiente.Enviador.EnviarPendentesAsync();

            Assert.Equal(1, resultado.Adiados);
            var estado = ambiente.EstadoDe(pedido.Id);
            Assert.Equal(indice + 1, estado.Tentativas);
            Assert.Equal(ambiente.Relogio.GetUtcNow() + esperadas[indice], estado.ProximaTentativaEm);
            Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));

            // Antes da hora, o ciclo nem chama o servidor.
            var enviosAntes = ambiente.Envios;
            ambiente.Relogio.Avancar(esperadas[indice] - TimeSpan.FromSeconds(1));
            var cedo = await ambiente.Enviador.EnviarPendentesAsync();
            Assert.Empty(cedo.Pedidos);
            Assert.Equal(enviosAntes, ambiente.Envios);
            ambiente.Relogio.Avancar(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(esperadas.Length, ambiente.Envios);
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
    }

    [Fact]
    public async Task Enviar_agora_ignora_a_espera_mas_nao_a_chave()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        ambiente.Servidor.Enfileirar(Erro(HttpStatusCode.BadGateway, "{}"));
        await ambiente.Enviador.EnviarPendentesAsync();
        Assert.NotNull(ambiente.EstadoDe(pedido.Id).ProximaTentativaEm);

        var automatico = await ambiente.Enviador.EnviarPendentesAsync();
        Assert.Empty(automatico.Pedidos);
        Assert.Equal(1, ambiente.Envios);

        var agora = await ambiente.Enviador.EnviarPendentesAsync(ignorarEspera: true);

        Assert.Equal(1, agora.Enviados);
        Assert.Equal(2, ambiente.Envios);
        Assert.Equal(ambiente.Servidor.Chaves[0], ambiente.Servidor.Chaves[1]);
    }

    [Fact]
    public async Task Erro_5xx_nao_recusa_o_pedido_e_ele_fica_na_fila_com_o_motivo_em_portugues()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        ambiente.Servidor.Enfileirar(Erro(HttpStatusCode.InternalServerError, """{"message":"Server Error"}"""));

        var resultado = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.Concluido, resultado.Desfecho);
        Assert.Equal(1, resultado.Adiados);
        Assert.Equal(0, resultado.Recusados);
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
        var estado = ambiente.EstadoDe(pedido.Id);
        Assert.Equal("O servidor não conseguiu atender agora.", estado.UltimoErro);
        Assert.Null(estado.RecusaMensagem);
        Assert.Equal(1, ambiente.Fila.ContarNaFila());
    }

    [Fact]
    public async Task Tempo_esgotado_nao_recusa_o_pedido_e_o_ciclo_para_no_primeiro_erro_de_rede()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var primeiro = ambiente.Fechar();
        var segundo = ambiente.Fechar();
        ambiente.Servidor.Enfileirar(new AcaoDoServidor.TempoEsgotado());

        var resultado = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.SemConexao, resultado.Desfecho);
        Assert.Equal(1, ambiente.Envios);
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(primeiro.Id));
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(segundo.Id));
        Assert.Equal(1, ambiente.EstadoDe(primeiro.Id).Tentativas);
        Assert.Equal(0, ambiente.EstadoDe(segundo.Id).Tentativas);
    }

    [Fact]
    public async Task Tres_falhas_seguidas_do_servidor_param_o_ciclo_e_o_resto_da_fila_espera()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedidos = Enumerable.Range(0, 4).Select(_ => ambiente.Fechar()).ToList();
        ambiente.Servidor.Padrao = Erro(HttpStatusCode.InternalServerError, "{}");

        var resultado = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.ServidorComProblema, resultado.Desfecho);
        Assert.Equal(3, ambiente.Envios);
        Assert.Equal(0, ambiente.EstadoDe(pedidos[3].Id).Tentativas);
        Assert.All(pedidos, pedido => Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id)));
    }

    [Fact]
    public async Task Preco_abaixo_do_minimo_recusa_o_pedido_guarda_o_minimo_e_o_preco_informado_e_tira_da_fila()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        ambiente.Servidor.Enfileirar(Recusa422(
            "O preço do item está abaixo do mínimo permitido.",
            "preco_abaixo_minimo",
            """{"itens.0.preco_unitario":["O preço unitário está abaixo do mínimo."]}""",
            ""","preco_minimo":"80.0000","preco_final":"100.0000" """));

        var resultado = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.Concluido, resultado.Desfecho);
        Assert.Equal(1, resultado.Recusados);
        Assert.Equal(SituacaoDoPedido.Recusado, ambiente.SituacaoDe(pedido.Id));
        var estado = ambiente.EstadoDe(pedido.Id);
        Assert.Equal("preco_abaixo_minimo", estado.RecusaCodigo);
        Assert.Equal("O preço do item está abaixo do mínimo permitido.", estado.RecusaMensagem);
        Assert.Equal(80m, estado.RecusaPrecoMinimo);
        Assert.Equal(100m, estado.RecusaPrecoFinal);
        Assert.Equal(["O preço unitário está abaixo do mínimo."], estado.RecusaErros["itens.0.preco_unitario"]);
        Assert.Equal(0, estado.IndiceDoItemRecusado);
        Assert.Null(estado.UltimoErro);
        Assert.Null(estado.ProximaTentativaEm);
        Assert.Equal(0, ambiente.Fila.ContarNaFila());
        Assert.Empty(ambiente.Fila.ListarProntos(ambiente.Relogio.GetUtcNow(), ignorarEspera: true));
    }

    [Theory]
    [InlineData(422, "cliente_inativo", "O cliente está inativo.")]
    [InlineData(422, "sem_estoque", "Produto sem cadastro de estoque.")]
    [InlineData(409, "referencia_externa_em_uso", "Esta referência já foi usada em outro pedido.")]
    public async Task Recusas_de_negocio_422_e_409_saem_da_fila_e_o_ciclo_segue_para_o_proximo_pedido(int status, string codigo, string mensagem)
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var recusado = ambiente.Fechar();
        var aceito = ambiente.Fechar();
        ambiente.Servidor.Enfileirar(Erro((HttpStatusCode)status, $$"""{"message":"{{mensagem}}","codigo":"{{codigo}}"}"""));

        var resultado = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.Concluido, resultado.Desfecho);
        Assert.Equal(1, resultado.Recusados);
        Assert.Equal(1, resultado.Enviados);
        Assert.Equal(SituacaoDoPedido.Recusado, ambiente.SituacaoDe(recusado.Id));
        Assert.Equal(codigo, ambiente.EstadoDe(recusado.Id).RecusaCodigo);
        Assert.Equal(mensagem, ambiente.EstadoDe(recusado.Id).RecusaMensagem);
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(aceito.Id));
        Assert.Equal(0, ambiente.Fila.ContarNaFila());
    }

    [Fact]
    public async Task Servidor_ainda_processando_409_idempotency_in_progress_nao_recusa_e_nao_consome_tentativa()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        ambiente.Servidor.Enfileirar(Erro(HttpStatusCode.Conflict, """{"message":"Esta requisição ainda está sendo processada.","codigo":"idempotency_in_progress"}"""));

        var resultado = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(0, resultado.Recusados);
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
        var estado = ambiente.EstadoDe(pedido.Id);
        Assert.Equal(0, estado.Tentativas);
        Assert.Equal(ambiente.Relogio.GetUtcNow() + EnviadorDePedidos.EsperaDoServidorOcupado, estado.ProximaTentativaEm);

        ambiente.Relogio.Avancar(EnviadorDePedidos.EsperaDoServidorOcupado);
        var seguinte = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(1, seguinte.Enviados);
        Assert.Equal(ambiente.Servidor.Chaves[0], ambiente.Servidor.Chaves[1]);
    }

    [Fact]
    public async Task Corrigir_reabre_com_o_mesmo_uuid_guarda_o_texto_da_recusa_e_fecha_de_novo_com_chave_nova()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        var primeiraChave = ambiente.EstadoDe(pedido.Id).ChaveDeIdempotencia;
        ambiente.Servidor.Enfileirar(Recusa422("O preço do item está abaixo do mínimo permitido.", "preco_abaixo_minimo", """{"itens.0.preco_unitario":["Abaixo do mínimo."]}""", ""","preco_minimo":"80.0000","preco_final":"100.0000" """));
        await ambiente.Enviador.EnviarPendentesAsync();
        Assert.Equal(SituacaoDoPedido.Recusado, ambiente.SituacaoDe(pedido.Id));

        var reaberto = ambiente.Repositorio.Reabrir(pedido.Id);

        Assert.NotNull(reaberto);
        Assert.Equal(pedido.Id, reaberto.Id);
        Assert.Equal(pedido.NumeroLocal, reaberto.NumeroLocal);
        Assert.True(reaberto.EstaEmRascunho);
        var depoisDeReabrir = ambiente.EstadoDe(pedido.Id);
        Assert.Equal("O preço do item está abaixo do mínimo permitido.", depoisDeReabrir.RecusaMensagem);
        Assert.Null(depoisDeReabrir.RecusaCodigo);
        Assert.Empty(depoisDeReabrir.RecusaErros);
        Assert.Null(depoisDeReabrir.RecusaPrecoMinimo);
        Assert.Null(depoisDeReabrir.RecusaPrecoFinal);

        ambiente.Relogio.Avancar(TimeSpan.FromMinutes(1));
        Assert.True(ambiente.Repositorio.Fechar(pedido.Id).Fechado);
        await ambiente.Agendamento.AguardarCicloAsync();

        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(pedido.Id));
        Assert.Equal(2, ambiente.Envios);
        Assert.NotEqual(primeiraChave, ambiente.Servidor.Chaves[1]);
        Assert.Equal(pedido.Id.ToString("D"), ambiente.Servidor.Referencias[1]);
        Assert.Single(ambiente.Servidor.Pedidos);
        Assert.Null(ambiente.EstadoDe(pedido.Id).RecusaMensagem);
    }

    [Fact]
    public async Task Pedido_recusado_pode_ser_excluido_e_some_da_lista_sem_novo_envio()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        ambiente.Servidor.Enfileirar(Recusa422("O cliente está inativo.", "cliente_inativo"));
        await ambiente.Enviador.EnviarPendentesAsync();

        Assert.True(ambiente.Repositorio.Excluir(pedido.Id));

        Assert.Null(ambiente.Repositorio.Obter(pedido.Id));
        var resultado = await ambiente.Enviador.EnviarPendentesAsync(ignorarEspera: true);
        Assert.Empty(resultado.Pedidos);
        Assert.Equal(1, ambiente.Envios);
    }

    [Fact]
    public async Task Sessao_vencida_401_para_o_ciclo_sem_apagar_nem_recusar_nada()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var primeiro = ambiente.Fechar();
        var segundo = ambiente.Fechar();
        ambiente.Servidor.Enfileirar(Erro(HttpStatusCode.Unauthorized, """{"message":"Unauthenticated."}"""));

        var resultado = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.SessaoVencida, resultado.Desfecho);
        Assert.Equal(ResultadoDoEnvio.MensagemSessaoVencida, resultado.Mensagem);
        Assert.True(ambiente.Nucleo.Sessao.SessaoAtual!.Vencida);
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(primeiro.Id));
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(segundo.Id));
        Assert.Equal(0, ambiente.EstadoDe(primeiro.Id).Tentativas);
        Assert.Null(ambiente.EstadoDe(primeiro.Id).ProximaTentativaEm);
        Assert.Equal(2, ambiente.Fila.ContarNaFila());
        Assert.Equal(1, ambiente.Envios);

        var depois = await ambiente.Enviador.EnviarPendentesAsync();
        Assert.Equal(DesfechoDoEnvio.SessaoVencida, depois.Desfecho);
        Assert.Equal(1, ambiente.Envios);
    }

    [Fact]
    public async Task Sem_permissao_403_deixa_a_fila_como_esta()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        ambiente.Servidor.Enfileirar(Erro(HttpStatusCode.Forbidden, """{"message":"This action is unauthorized."}"""));

        var resultado = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.SemPermissao, resultado.Desfecho);
        Assert.Equal(ResultadoDoEnvio.MensagemSemPermissao, resultado.Mensagem);
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
        var estado = ambiente.EstadoDe(pedido.Id);
        Assert.Equal(0, estado.Tentativas);
        Assert.Null(estado.ProximaTentativaEm);
        Assert.Null(estado.UltimoErro);
        Assert.Null(estado.RecusaMensagem);
    }

    [Fact]
    public async Task Conta_sem_a_permissao_de_pedidos_nem_chama_o_servidor()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        ambiente.Nucleo.Manipulador.Responder(
            "GET",
            "/api/mobile/v1/me",
            HttpStatusCode.OK,
            """{"usuario":{"id":7,"nome":"Ana Souza","email":"ana@demonstracao.test"},"tenant":{"id":"loja-demo","nome":"Loja Demonstração"},"permissoes":["tenant.pedidos-venda.ver"]}""");
        Assert.Equal(ResultadoDaAtualizacao.Atualizado, await ambiente.Nucleo.Sessao.AtualizarPerfilAsync());

        var resultado = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.SemPermissao, resultado.Desfecho);
        Assert.Equal(0, ambiente.Envios);
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
    }

    [Fact]
    public async Task Limite_de_requisicoes_429_pausa_o_ciclo_pelo_retry_after_sem_consumir_tentativa()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var primeiro = ambiente.Fechar();
        ambiente.Fechar();
        ambiente.Servidor.Enfileirar(Erro((HttpStatusCode)429, """{"message":"Too Many Attempts."}""", ("Retry-After", "120")));

        var resultado = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.LimiteDeRequisicoes, resultado.Desfecho);
        Assert.Equal(1, ambiente.Envios);
        var estado = ambiente.EstadoDe(primeiro.Id);
        Assert.Equal(0, estado.Tentativas);
        Assert.Equal(ambiente.Relogio.GetUtcNow() + TimeSpan.FromSeconds(120), estado.ProximaTentativaEm);
        Assert.Equal(ambiente.Relogio.GetUtcNow() + TimeSpan.FromSeconds(120), ambiente.Enviador.PausadoAte);

        // A pausa vale até para o "Enviar agora".
        var durante = await ambiente.Enviador.EnviarPendentesAsync(ignorarEspera: true);
        Assert.Equal(DesfechoDoEnvio.LimiteDeRequisicoes, durante.Desfecho);
        Assert.Equal(1, ambiente.Envios);

        ambiente.Relogio.Avancar(TimeSpan.FromSeconds(121));
        var depois = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.Concluido, depois.Desfecho);
        Assert.Equal(2, depois.Enviados);
    }

    [Fact]
    public async Task Cancelar_o_ciclo_devolve_o_pedido_a_fila_sem_consumir_tentativa()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        var dentro = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ambiente.Nucleo.Manipulador.Responder("POST", Rota, async (_, cancelamento) =>
        {
            dentro.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancelamento);

            throw new InvalidOperationException("inalcançável");
        });
        using var origem = new CancellationTokenSource();

        var ciclo = ambiente.Enviador.EnviarPendentesAsync(cancelamento: origem.Token);
        await dentro.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await origem.CancelAsync();
        var resultado = await ciclo;

        Assert.Equal(DesfechoDoEnvio.Cancelado, resultado.Desfecho);
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
        Assert.Equal(0, ambiente.EstadoDe(pedido.Id).Tentativas);
    }

    [Fact]
    public async Task Pedido_enviado_ou_enviando_nao_reabre_nem_exclui()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var enviado = ambiente.Fechar();
        await ambiente.Enviador.EnviarPendentesAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: false);
        var enviando = ambiente.Fechar();
        Assert.True(ambiente.Fila.MarcarEnviando(enviando.Id, "x"));

        foreach (var id in new[] { enviado.Id, enviando.Id })
        {
            Assert.Null(ambiente.Repositorio.Reabrir(id));
            Assert.False(ambiente.Repositorio.Excluir(id));
            Assert.NotNull(ambiente.Repositorio.Obter(id));
        }

        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(enviado.Id));
        Assert.Equal(SituacaoDoPedido.Enviando, ambiente.SituacaoDe(enviando.Id));
        Assert.Equal(1, ambiente.Repositorio.ContarNaoEnviados());
    }

    [Fact]
    public async Task Pedido_reaberto_antes_da_vez_nao_e_enviado()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        Assert.NotNull(ambiente.Repositorio.Reabrir(pedido.Id));

        var resultado = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Empty(resultado.Pedidos);
        Assert.Equal(0, ambiente.Envios);
        Assert.Equal(SituacaoDoPedido.Rascunho, ambiente.SituacaoDe(pedido.Id));
    }

    [Fact]
    public async Task O_token_o_corpo_e_a_resposta_do_servidor_nunca_vao_para_o_ultimo_erro()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var pedido = ambiente.Fechar();
        var vazamento = $"{{\"message\":\"Falha {Ambiente.TokenDeTeste} Mercearia Boa Vista Ltda\",\"trace\":\"Bearer {Ambiente.TokenDeTeste}\"}}";
        ambiente.Servidor.Padrao = Erro(HttpStatusCode.InternalServerError, vazamento);

        await ambiente.Enviador.EnviarPendentesAsync();
        ambiente.Servidor.Padrao = Erro((HttpStatusCode)418, vazamento);
        await ambiente.Enviador.EnviarPendentesAsync(ignorarEspera: true);

        var estado = ambiente.EstadoDe(pedido.Id);
        Assert.Equal(2, estado.Tentativas);
        Assert.Equal("Resposta inesperada do servidor (código 418).", estado.UltimoErro);
        Assert.DoesNotContain(Ambiente.TokenDeTeste, estado.UltimoErro, StringComparison.Ordinal);
        Assert.DoesNotContain("Mercearia", estado.UltimoErro, StringComparison.Ordinal);
        Assert.DoesNotContain("referencia_externa", estado.UltimoErro, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Fila_vazia_conclui_sem_chamar_o_servidor()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Repositorio.Salvar(ambiente.Pedidos.PedidoValido());

        var resultado = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.Concluido, resultado.Desfecho);
        Assert.Empty(resultado.Pedidos);
        Assert.Equal(0, ambiente.Envios);
    }

    /// <summary>Um <see cref="IProgress{T}"/> que roda na hora (o <see cref="Progress{T}"/> do .NET posta e perde a ordem em testes).</summary>
    private sealed class ProgressoSimples(Action<ProgressoDoEnvio> tratador) : IProgress<ProgressoDoEnvio>
    {
        public void Report(ProgressoDoEnvio value) => tratador(value);
    }
}
