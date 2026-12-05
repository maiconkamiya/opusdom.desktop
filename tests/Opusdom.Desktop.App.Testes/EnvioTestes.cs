using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Pedidos;
using Opusdom.Desktop.Core.Testes;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>Os pedidos de um cenário da fila: um de cada situação que a lista mostra.</summary>
internal sealed record CenarioDaFila(PedidoLocal Rascunho, PedidoLocal Montado, PedidoLocal Pendente, PedidoLocal Bloqueado, PedidoLocal Orcamento, PedidoLocal Recusado, PedidoLocal EmEspera);

/// <summary>A fila de envio na interface: a lista, o cabeçalho, o detalhe do pedido enviado e do recusado, Corrigir, Excluir e o "Sair" com envio.</summary>
public sealed class EnvioTestes
{
    private const string RotaDePedidos = "/api/mobile/v1/pedidos-venda";

    private const string RecusaDePrecoMinimo =
        """{"message":"O preço do item está abaixo do mínimo permitido.","codigo":"preco_abaixo_minimo","errors":{"itens.0.preco_unitario":["O preço unitário está abaixo do mínimo."]},"preco_minimo":"120.0000","preco_final":"150.0000"}""";

    private static AcaoDoServidor.Responder Responder(HttpStatusCode status, string json) => new(status, json);

    /// <summary>Grava um pedido válido (um minuto depois do anterior, para a ordem de fechamento ser clara) e o fecha: ele entra na fila.</summary>
    internal static PedidoLocal FecharNaFila(AmbienteDeApp ambiente, Func<PedidoLocal, PedidoLocal>? ajustar = null)
    {
        ambiente.Nucleo.Relogio.Avancar(TimeSpan.FromMinutes(1));
        var pedido = PedidosTestes.GravarPedidoValido(ambiente, ajustar);
        var resultado = ambiente.Pedidos.Repositorio.Fechar(pedido.Id);
        Assert.True(resultado.Fechado);

        return resultado.Pedido!;
    }

    private static DateOnly Amanha(AmbienteDeApp ambiente) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ambiente.Nucleo.Relogio.GetUtcNow(), ambiente.Nucleo.Relogio.LocalTimeZone).DateTime).AddDays(1);

    internal static async Task AssentarAsync(InicialViewModel inicial)
    {
        AuxiliarDeInterface.Assentar();
        await inicial.Pedidos.AguardarAsync();
        AuxiliarDeInterface.Assentar();
        await inicial.Pedidos.AguardarAsync();
        AuxiliarDeInterface.Assentar();
    }

    /// <summary>
    /// Abre a janela sem conexão, fecha seis pedidos (e deixa um rascunho) e volta a conexão: o envio automático leva os quatro primeiros ao servidor falso
    /// (montado, pendente, bloqueado e orçamento), o quinto é recusado (preço abaixo do mínimo) e o sexto fica na fila com "Nova tentativa em 30 s".
    /// </summary>
    internal static async Task<(JanelaPrincipal Janela, InicialViewModel Inicial, CenarioDaFila Cenario)> AbrirComFilaAsync(AmbienteDeApp ambiente, Func<PedidoLocal, PedidoLocal>? ajustar = null)
    {
        var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
        var rascunho = PedidosTestes.GravarPedidoValido(ambiente, ajustar);
        var montado = FecharNaFila(ambiente, ajustar);
        var pendente = FecharNaFila(ambiente, ajustar);
        var bloqueado = FecharNaFila(ambiente, ajustar);
        var orcamento = FecharNaFila(ambiente, pedido => (ajustar is null ? pedido : ajustar(pedido)) with { Orcamento = true, DataPrevista = Amanha(ambiente) });
        var recusado = FecharNaFila(ambiente, ajustar);
        var emEspera = FecharNaFila(ambiente, ajustar);

        var servidor = ambiente.ServidorDePedidos;
        servidor.StatusDoProximoPedido(StatusDoServidor.Montado);
        servidor.StatusDoProximoPedido(StatusDoServidor.Pendente);
        servidor.StatusDoProximoPedido(StatusDoServidor.Bloqueado, "Limite de crédito excedido");
        servidor.StatusDoProximoPedido(StatusDoServidor.Orcamento);
        servidor.Enfileirar(
            new AcaoDoServidor.Normal(),
            new AcaoDoServidor.Normal(),
            new AcaoDoServidor.Normal(),
            new AcaoDoServidor.Normal(),
            Responder((HttpStatusCode)422, RecusaDePrecoMinimo),
            Responder(HttpStatusCode.ServiceUnavailable, """{"message":"Servidor em manutenção."}"""));

        ambiente.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.AguardarCiclosAsync();
        await AssentarAsync(inicial);

        return (janela, inicial, new CenarioDaFila(rascunho, montado, pendente, bloqueado, orcamento, recusado, emEspera));
    }

    private static string SituacaoNaLista(InicialViewModel inicial, PedidoLocal pedido) =>
        inicial.Pedidos.Resultados.Single(linha => linha.Id == pedido.Id).SituacaoTexto;

    [Fact]
    public async Task A_lista_mostra_cada_situacao_com_o_status_do_servidor_e_a_espera()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComFilaAsync(ambiente);

            Assert.Equal("Rascunho", SituacaoNaLista(inicial, cenario.Rascunho));
            Assert.Equal("Enviado · Montado", SituacaoNaLista(inicial, cenario.Montado));
            Assert.Equal("Enviado · Pendente por falta de saldo", SituacaoNaLista(inicial, cenario.Pendente));
            Assert.Equal("Enviado · Bloqueado: Limite de crédito excedido", SituacaoNaLista(inicial, cenario.Bloqueado));
            Assert.Equal("Enviado · Orçamento", SituacaoNaLista(inicial, cenario.Orcamento));
            Assert.Equal("Recusado", SituacaoNaLista(inicial, cenario.Recusado));
            Assert.Equal("Na fila · Nova tentativa em 30 s", SituacaoNaLista(inicial, cenario.EmEspera));
            Assert.Equal(7, inicial.Pedidos.Resultados.Count);
            Assert.True(inicial.Pedidos.Resultados.Single(linha => linha.Id == cenario.Recusado.Id).Recusado);
            Assert.True(inicial.Pedidos.Resultados.Single(linha => linha.Id == cenario.Montado.Id).Enviado);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sem_conexao_o_pedido_da_fila_diz_aguardando_conexao_e_com_a_sessao_vencida_diz_aguardando_sessao()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComFilaAsync(ambiente);

            ambiente.Monitor.RegistrarResultado(alcancou: false);
            await AssentarAsync(inicial);
            Assert.Equal("Na fila · Aguardando conexão", SituacaoNaLista(inicial, cenario.EmEspera));
            Assert.Equal("Recusado", SituacaoNaLista(inicial, cenario.Recusado));

            // A conexão volta; o ciclo automático respeita a espera de 30 s e não envia nada. "Enviar agora" ignora a espera, e o 401 vence a sessão.
            ambiente.Monitor.RegistrarResultado(alcancou: true);
            await ambiente.AguardarCiclosAsync();
            ambiente.ServidorDePedidos.Enfileirar(Responder(HttpStatusCode.Unauthorized, """{"message":"Unauthenticated."}"""));
            await inicial.Envio.EnviarAgoraEEsperarAsync();
            await AssentarAsync(inicial);

            Assert.True(ambiente.Nucleo.Sessao.SessaoAtual!.Vencida);
            Assert.Equal("Na fila · Aguardando sessão", SituacaoNaLista(inicial, cenario.EmEspera));

            janela.Close();
        });
    }

    [Fact]
    public async Task Sem_pedidos_na_fila_o_cabecalho_nao_mostra_o_envio()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comConexao: true);
            PedidosTestes.GravarPedidoValido(ambiente);
            AuxiliarDeInterface.Assentar();

            Assert.False(janela.Achar<Border>("BlocoDaFilaDeEnvio").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoEnviarAgora").IsEffectivelyVisible);
            Assert.Equal(0, inicial.Envio.NaFila);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sem_conexao_o_cabecalho_conta_os_pedidos_da_fila_e_o_botao_enviar_agora_fica_desabilitado_com_a_explicacao()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);

            FecharNaFila(ambiente);
            AuxiliarDeInterface.Assentar();
            Assert.True(janela.Achar<Border>("BlocoDaFilaDeEnvio").IsEffectivelyVisible);
            Assert.Equal("1 pedido na fila", janela.Achar<TextBlock>("TextoDaFilaDeEnvio").Text);

            FecharNaFila(ambiente);
            AuxiliarDeInterface.Assentar();
            Assert.Equal("2 pedidos na fila", janela.Achar<TextBlock>("TextoDaFilaDeEnvio").Text);
            Assert.True(janela.Achar<Button>("BotaoEnviarAgora").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoEnviarAgora").IsEffectivelyEnabled);
            Assert.True(janela.Achar<TextBlock>("TextoDoMotivoDoEnvio").IsEffectivelyVisible);
            Assert.Equal("Sem conexão. O envio recomeça sozinho quando a conexão voltar.", janela.Achar<TextBlock>("TextoDoMotivoDoEnvio").Text);
            Assert.Equal(0, ambiente.Nucleo.Manipulador.Quantidade("POST", RotaDePedidos));
            Assert.False(inicial.Envio.PodeEnviarAgora);

            janela.Close();
        });
    }

    [Fact]
    public async Task Com_a_sessao_vencida_o_botao_enviar_agora_fica_desabilitado_e_explica()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comConexao: true);
            ambiente.ServidorDePedidos.Enfileirar(Responder(HttpStatusCode.Unauthorized, """{"message":"Unauthenticated."}"""));

            FecharNaFila(ambiente);
            await ambiente.AguardarEnvioAsync();
            AuxiliarDeInterface.Assentar();

            Assert.True(ambiente.Nucleo.Sessao.SessaoAtual!.Vencida);
            Assert.Equal("1 pedido na fila", janela.Achar<TextBlock>("TextoDaFilaDeEnvio").Text);
            Assert.False(janela.Achar<Button>("BotaoEnviarAgora").IsEffectivelyEnabled);
            Assert.Equal("Sua sessão venceu. Entre de novo para enviar os pedidos.", janela.Achar<TextBlock>("TextoDoMotivoDoEnvio").Text);
            Assert.False(inicial.Envio.PodeEnviarAgora);

            janela.Close();
        });
    }

    [Fact]
    public async Task Enviar_agora_envia_a_fila_ignorando_a_espera_e_o_bloco_some_quando_a_fila_esvazia()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comConexao: true);
            ambiente.ServidorDePedidos.Padrao = Responder(HttpStatusCode.ServiceUnavailable, "{}");
            var primeiro = FecharNaFila(ambiente);
            var segundo = FecharNaFila(ambiente);
            await ambiente.AguardarEnvioAsync();
            await AssentarAsync(inicial);

            Assert.Equal("2 pedidos na fila", janela.Achar<TextBlock>("TextoDaFilaDeEnvio").Text);
            Assert.True(janela.Achar<Button>("BotaoEnviarAgora").IsEffectivelyEnabled);
            Assert.Equal("Na fila · Nova tentativa em 30 s", SituacaoNaLista(inicial, primeiro));

            ambiente.ServidorDePedidos.Padrao = null;
            janela.Achar<Button>("BotaoEnviarAgora").Command!.Execute(null);
            await ambiente.AguardarEnvioAsync();
            await AssentarAsync(inicial);

            Assert.Equal("Enviado · Montado", SituacaoNaLista(inicial, primeiro));
            Assert.Equal("Enviado · Montado", SituacaoNaLista(inicial, segundo));
            Assert.Equal(2, ambiente.ServidorDePedidos.Pedidos.Count);
            Assert.False(janela.Achar<Border>("BlocoDaFilaDeEnvio").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task Durante_o_envio_o_cabecalho_mostra_o_andamento_do_ciclo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            FecharNaFila(ambiente);
            FecharNaFila(ambiente);
            FecharNaFila(ambiente);
            var chamadas = 0;
            var dentro = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var liberar = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            // O envio dispara a primeira atualização de status; estes pedidos (ids 501 a 503) o servidor falso não criou, então ele os mostra como "montado".
            for (var id = 501; id <= 503; id++)
            {
                ambiente.ServidorDePedidos.ForcarConsulta(id, new AcaoDoServidor.Responder(HttpStatusCode.OK, "{\"data\":{\"id\":" + id + ",\"status\":\"montado\",\"vtotal_nfe\":\"200.00\"}}"));
            }

            ambiente.Nucleo.Manipulador.Responder("POST", RotaDePedidos, async (_, _) =>
            {
                if (++chamadas == 2)
                {
                    dentro.TrySetResult();
                    await liberar.Task;
                }

                return ManipuladorSimulado.Resposta(HttpStatusCode.Created, "{\"data\":{\"id\":" + (500 + chamadas) + ",\"status\":\"montado\",\"vtotal_nfe\":\"200.00\"}}");
            });

            ambiente.Monitor.RegistrarResultado(alcancou: true);
            await dentro.Task.WaitAsync(TimeSpan.FromSeconds(10));
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Enviando pedido 2 de 3", janela.Achar<TextBlock>("TextoDaFilaDeEnvio").Text);
            Assert.True(inicial.Envio.EmAndamento);
            Assert.False(janela.Achar<Button>("BotaoEnviarAgora").IsEffectivelyEnabled);

            liberar.SetResult();
            await ambiente.AguardarEnvioAsync();
            await AssentarAsync(inicial);

            Assert.False(janela.Achar<Border>("BlocoDaFilaDeEnvio").IsEffectivelyVisible);
            Assert.All(inicial.Pedidos.Resultados, linha => Assert.Equal("Enviado · Montado", linha.SituacaoTexto));

            janela.Close();
        });
    }

    [Fact]
    public async Task O_detalhe_do_pedido_enviado_e_somente_leitura_e_mostra_o_resultado_do_servidor_o_numero_e_a_data()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComFilaAsync(ambiente);
            var esperados = new (PedidoLocal Pedido, string Resultado, long Numero)[]
            {
                (cenario.Montado, "Pedido aceito.", 1001),
                (cenario.Pendente, "Aceito, aguardando estoque.", 1002),
                (cenario.Bloqueado, "Aceito, mas bloqueado: Limite de crédito excedido. A área de crédito precisa liberar.", 1003),
                (cenario.Orcamento, "Registrado como orçamento.", 1004),
            };

            foreach (var (pedido, resultado, numero) in esperados)
            {
                var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);

                Assert.Equal("Enviado", editor.SituacaoTexto);
                Assert.False(editor.Editavel);
                Assert.True(janela.Achar<Border>("PainelDoPedidoEnviado").IsEffectivelyVisible);
                Assert.Equal(resultado, janela.Achar<TextBlock>("TextoDoResultadoDoEnvio").Text);
                Assert.Equal($"Número do pedido no servidor: {numero}", janela.Achar<TextBlock>("TextoDoNumeroNoServidor").Text);
                var enviadoEm = ambiente.Pedidos.Fila.Obter(pedido.Id)!.EnviadoEm!.Value;
                Assert.Equal("Enviado em " + TimeZoneInfo.ConvertTime(enviadoEm, ambiente.Nucleo.Relogio.LocalTimeZone).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture), janela.Achar<TextBlock>("TextoDaDataDoEnvio").Text);
                Assert.True(janela.Achar<TextBlock>("TextoDoTotalDoServidor").IsEffectivelyVisible);
                Assert.False(janela.Achar<Border>("PainelDoPedidoRecusado").IsEffectivelyVisible);
                Assert.False(janela.Achar<Border>("AvisoDoPedidoFechado").IsEffectivelyVisible);
                Assert.False(janela.Achar<Border>("PedidoProntoParaFechar").IsEffectivelyVisible);

                // Nada a fazer com um pedido que o servidor já aceitou: sem Excluir, Reabrir, Corrigir nem Fechar.
                Assert.False(janela.Achar<Button>("BotaoExcluirPedido").IsEffectivelyVisible);
                Assert.False(janela.Achar<Button>("BotaoReabrirPedido").IsEffectivelyVisible);
                Assert.False(janela.Achar<Button>("BotaoCorrigirPedido").IsEffectivelyVisible);
                Assert.False(janela.Achar<Button>("BotaoFecharPedido").IsEffectivelyVisible);
                PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);

                // A tabela é somente leitura (A14.1): sem caixa de texto nas linhas e sem o botão de remover num pedido que já saiu.
                Assert.Empty(janela.Achar<ListBox>("TabelaDeItensDoPedido").GetVisualDescendants().OfType<TextBox>());
                Assert.False(janela.Achar<Button>("BotaoRemoverItem").IsEffectivelyVisible);

                await editor.ExcluirCommand.ExecuteAsync(null);
                await editor.ReabrirCommand.ExecuteAsync(null);
                Assert.NotNull(ambiente.Pedidos.Repositorio.Obter(pedido.Id));
                Assert.Equal(SituacaoDoPedido.Enviado, ambiente.Pedidos.Repositorio.Obter(pedido.Id)!.Situacao);

                await editor.VoltarCommand.ExecuteAsync(null);
                await AssentarAsync(inicial);
            }

            janela.Close();
        });
    }

    [Fact]
    public async Task O_detalhe_do_pedido_recusado_traduz_os_erros_mostra_o_minimo_e_o_preco_informado_e_oferece_corrigir_e_excluir()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComFilaAsync(ambiente);

            var editor = await PedidosTestes.AbrirEditorAsync(inicial, cenario.Recusado.Id);

            Assert.Equal("Recusado", editor.SituacaoTexto);
            Assert.False(editor.Editavel);
            Assert.True(janela.Achar<Border>("PainelDoPedidoRecusado").IsEffectivelyVisible);
            Assert.Equal("O preço do item está abaixo do mínimo permitido.", janela.Achar<TextBlock>("TextoDaRecusa").Text);
            Assert.Equal(["Item 1, preço: O preço unitário está abaixo do mínimo."], editor.LinhasDaRecusa);
            Assert.Equal("Mínimo R$ 120,00, preço de tabela R$ 150,00, preço informado R$ 100,00.", janela.Achar<TextBlock>("TextoDoPrecoDaRecusa").Text);
            Assert.True(janela.Achar<Button>("BotaoCorrigirPedido").IsEffectivelyVisible);
            Assert.True(janela.Achar<Button>("BotaoExcluirPedido").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoReabrirPedido").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoFecharPedido").IsEffectivelyVisible);
            Assert.False(janela.Achar<Border>("PainelDoPedidoEnviado").IsEffectivelyVisible);
            Assert.False(janela.Achar<Border>("PedidoProntoParaFechar").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task Corrigir_reabre_o_mesmo_pedido_com_o_motivo_a_vista_e_ao_fechar_de_novo_ele_segue_para_o_servidor()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComFilaAsync(ambiente);
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, cenario.Recusado.Id);
            var chaveAntiga = ambiente.Pedidos.Fila.Obter(cenario.Recusado.Id)!.ChaveDeIdempotencia;

            await editor.CorrigirCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal(cenario.Recusado.Id, editor.Id);
            Assert.Equal("Rascunho", editor.SituacaoTexto);
            Assert.True(editor.Editavel);
            Assert.True(janela.Achar<Border>("AvisoDaRecusaAnterior").IsEffectivelyVisible);
            Assert.Equal(
                "O servidor recusou este pedido: O preço do item está abaixo do mínimo permitido. Corrija e feche de novo.",
                janela.Achar<TextBlock>("TextoDaRecusaAnterior").Text);
            Assert.False(janela.Achar<Border>("PainelDoPedidoRecusado").IsEffectivelyVisible);
            Assert.True(janela.Achar<Button>("BotaoFecharPedido").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoCorrigirPedido").IsEffectivelyVisible);
            Assert.Equal(SituacaoDoPedido.Rascunho, ambiente.Pedidos.Repositorio.Obter(cenario.Recusado.Id)!.Situacao);

            // O vendedor ajusta o preço para cima do mínimo do servidor e fecha de novo: o mesmo pedido (mesmo UUID) é enviado com chave nova.
            PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
            ambiente.Dialogos.ConfirmarItem(preco: "130");
            await editor.EditarItemCommand.ExecuteAsync(editor.Itens[0]);
            await editor.AguardarAsync();
            ambiente.Nucleo.Relogio.Avancar(TimeSpan.FromMinutes(1));
            await editor.FecharPedidoCommand.ExecuteAsync(null);
            await ambiente.AguardarEnvioAsync();
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Enviado", editor.SituacaoTexto);
            Assert.True(janela.Achar<Border>("PainelDoPedidoEnviado").IsEffectivelyVisible);
            Assert.Equal("Pedido aceito.", janela.Achar<TextBlock>("TextoDoResultadoDoEnvio").Text);
            Assert.False(janela.Achar<Border>("AvisoDaRecusaAnterior").IsEffectivelyVisible);
            var estado = ambiente.Pedidos.Fila.Obter(cenario.Recusado.Id)!;
            Assert.NotEqual(chaveAntiga, estado.ChaveDeIdempotencia);
            Assert.Null(estado.RecusaMensagem);
            Assert.Equal(1, ambiente.ServidorDePedidos.Referencias.Count(referencia => referencia == cenario.Recusado.Id.ToString("D")) - 1);
            Assert.Equal(cenario.Recusado.Id.ToString("D"), ambiente.ServidorDePedidos.Referencias[^1]);

            janela.Close();
        });
    }

    [Fact]
    public async Task Excluir_o_pedido_recusado_pede_confirmacao_e_o_tira_da_lista()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComFilaAsync(ambiente);
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, cenario.Recusado.Id);

            ambiente.Dialogos.RespostaDaConfirmacao = false;
            await editor.ExcluirCommand.ExecuteAsync(null);
            Assert.NotNull(ambiente.Pedidos.Repositorio.Obter(cenario.Recusado.Id));
            Assert.Equal($"Excluir o pedido {cenario.Recusado.NumeroLocal}? Isso não pode ser desfeito.", ambiente.Dialogos.Confirmacoes[^1].Mensagem);

            ambiente.Dialogos.RespostaDaConfirmacao = true;
            await editor.ExcluirCommand.ExecuteAsync(null);
            await AssentarAsync(inicial);

            Assert.Null(inicial.Pedidos.Editor);
            Assert.Null(ambiente.Pedidos.Repositorio.Obter(cenario.Recusado.Id));
            Assert.DoesNotContain(inicial.Pedidos.Resultados, linha => linha.Id == cenario.Recusado.Id);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_detalhe_do_pedido_na_fila_mostra_o_motivo_da_ultima_tentativa_e_vira_enviado_sozinho_quando_o_ciclo_termina()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComFilaAsync(ambiente);
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, cenario.EmEspera.Id);

            Assert.Equal("Na fila", editor.SituacaoTexto);
            Assert.True(janela.Achar<Border>("AvisoDoPedidoFechado").IsEffectivelyVisible);
            Assert.True(janela.Achar<TextBlock>("TextoDoUltimoErroDoEnvio").IsEffectivelyVisible);
            Assert.Equal("A última tentativa não deu certo: O servidor não conseguiu atender agora. Nova tentativa em 30 s.", janela.Achar<TextBlock>("TextoDoUltimoErroDoEnvio").Text);
            Assert.True(janela.Achar<Button>("BotaoReabrirPedido").IsEffectivelyVisible);
            Assert.True(janela.Achar<Button>("BotaoExcluirPedido").IsEffectivelyVisible);

            // O servidor volta, o alarme dispara e o editor aberto passa a mostrar o pedido enviado, sem a pessoa fazer nada.
            ambiente.Nucleo.Relogio.Avancar(TimeSpan.FromSeconds(31));
            await ambiente.Alarme.Disparar();
            await ambiente.AguardarEnvioAsync();
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Enviado", editor.SituacaoTexto);
            Assert.True(janela.Achar<Border>("PainelDoPedidoEnviado").IsEffectivelyVisible);
            Assert.False(janela.Achar<Border>("AvisoDoPedidoFechado").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoReabrirPedido").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task A_faixa_avisa_quando_o_servidor_recusa_um_pedido()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, _) = await AbrirComFilaAsync(ambiente);

            Assert.True(janela.Achar<Border>("FaixaDeMensagemDoEnvio").IsEffectivelyVisible);
            Assert.Equal("O servidor recusou 1 pedido. Abra o pedido e use Corrigir.", janela.Achar<TextBlock>("TextoDaMensagemDoEnvio").Text);

            janela.Close();
        });
    }

    /// <summary>Dois pedidos na fila, o servidor fora do ar e a conexão em dia: o "Sair" tem as duas opções.</summary>
    private static async Task<(JanelaPrincipal Janela, InicialViewModel Inicial)> AbrirComFilaParaSairAsync(AmbienteDeApp ambiente)
    {
        var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comConexao: true);
        ambiente.ServidorDePedidos.Padrao = Responder(HttpStatusCode.ServiceUnavailable, "{}");
        FecharNaFila(ambiente);
        FecharNaFila(ambiente);
        await ambiente.AguardarEnvioAsync();
        await AssentarAsync(inicial);
        Assert.Equal(2, inicial.Envio.NaFila);

        return (janela, inicial);
    }

    [Fact]
    public async Task Sair_com_a_fila_e_conexao_oferece_enviar_agora_e_sair_envia_tudo_e_so_entao_sai()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirComFilaParaSairAsync(ambiente);
            ambiente.ServidorDePedidos.Padrao = null;
            ambiente.Dialogos.RespostasDaEscolha.Enqueue(0);

            await inicial.SairCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            var escolha = Assert.Single(ambiente.Dialogos.Escolhas);
            Assert.Equal(["Enviar agora e sair", "Sair mesmo assim"], escolha.Opcoes);
            Assert.Equal("Cancelar", escolha.Cancelar);
            Assert.Equal(
                "Há 2 pedidos na fila de envio. \"Enviar agora e sair\" leva os pedidos ao servidor antes de sair. \"Sair mesmo assim\" apaga os 2 pedidos que ainda não foram enviados deste computador, sem enviar.",
                escolha.Mensagem);
            Assert.Empty(ambiente.Dialogos.Confirmacoes);
            Assert.Equal(2, ambiente.ServidorDePedidos.Pedidos.Count);
            Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.Null(ambiente.Nucleo.Sessao.SessaoAtual);

            janela.Close();
        });
    }

    [Fact]
    public async Task Se_o_envio_antes_de_sair_falha_o_dialogo_volta_com_o_aviso_e_nada_e_apagado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirComFilaParaSairAsync(ambiente);
            ambiente.Dialogos.RespostasDaEscolha.Enqueue(0);
            ambiente.Dialogos.RespostasDaEscolha.Enqueue(-1);

            await inicial.SairCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal(2, ambiente.Dialogos.Escolhas.Count);
            Assert.StartsWith("2 pedidos continuam na fila. Há 2 pedidos na fila de envio.", ambiente.Dialogos.Escolhas[1].Mensagem, StringComparison.Ordinal);
            Assert.NotNull(ambiente.Nucleo.Sessao.SessaoAtual);
            Assert.IsType<InicialViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.Equal(2, ambiente.Pedidos.Repositorio.ContarNaoEnviados());
            Assert.Empty(ambiente.ServidorDePedidos.Pedidos);

            janela.Close();
        });
    }

    [Fact]
    public async Task Se_o_servidor_recusa_um_pedido_no_envio_antes_de_sair_a_confirmacao_avisa_e_so_sai_se_a_pessoa_confirmar()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirComFilaParaSairAsync(ambiente);
            ambiente.ServidorDePedidos.Padrao = null;
            ambiente.ServidorDePedidos.Enfileirar(Responder((HttpStatusCode)422, """{"message":"O cliente está inativo.","codigo":"cliente_inativo"}"""));
            ambiente.Dialogos.RespostasDaEscolha.Enqueue(0);
            ambiente.Dialogos.RespostaDaConfirmacao = false;

            await inicial.SairCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            // Um pedido foi aceito e o outro recusado: a fila esvaziou, mas o recusado seria apagado, então a pessoa precisa confirmar.
            var confirmacao = Assert.Single(ambiente.Dialogos.Confirmacoes);
            Assert.Equal(
                "O servidor recusou 1 pedido, e ele seria apagado ao sair. Há 1 pedido que ainda não foi enviado. Sair apaga esse pedido deste computador. Continuar?",
                confirmacao.Mensagem);
            Assert.NotNull(ambiente.Nucleo.Sessao.SessaoAtual);
            Assert.Single(ambiente.ServidorDePedidos.Pedidos);
            Assert.Equal(1, ambiente.Pedidos.Repositorio.ContarNaoEnviados());

            ambiente.Dialogos.RespostaDaConfirmacao = true;
            await inicial.SairCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Null(ambiente.Nucleo.Sessao.SessaoAtual);
            Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sair_mesmo_assim_apaga_tudo_sem_enviar()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirComFilaParaSairAsync(ambiente);
            var enviosAntes = ambiente.Nucleo.Manipulador.Quantidade("POST", RotaDePedidos);
            ambiente.ServidorDePedidos.Padrao = null;
            ambiente.Dialogos.RespostasDaEscolha.Enqueue(1);

            await inicial.SairCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal(enviosAntes, ambiente.Nucleo.Manipulador.Quantidade("POST", RotaDePedidos));
            Assert.Empty(ambiente.ServidorDePedidos.Pedidos);
            Assert.Null(ambiente.Nucleo.Sessao.SessaoAtual);
            Assert.Equal(0, ambiente.Pedidos.Repositorio.ContarNaoEnviados());
            Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);

            janela.Close();
        });
    }

    [Fact]
    public async Task Cancelar_o_dialogo_de_sair_com_a_fila_nao_faz_nada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await AbrirComFilaParaSairAsync(ambiente);

            await inicial.SairCommand.ExecuteAsync(null);

            Assert.Single(ambiente.Dialogos.Escolhas);
            Assert.NotNull(ambiente.Nucleo.Sessao.SessaoAtual);
            Assert.Equal(2, ambiente.Pedidos.Repositorio.ContarNaoEnviados());

            janela.Close();
        });
    }

    [Fact]
    public async Task Sem_conexao_o_dialogo_de_sair_nao_oferece_enviar_agora_e_sair()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            FecharNaFila(ambiente);
            FecharNaFila(ambiente);
            ambiente.Dialogos.RespostaDaConfirmacao = false;

            await inicial.SairCommand.ExecuteAsync(null);

            Assert.Empty(ambiente.Dialogos.Escolhas);
            Assert.Equal("Há 2 pedidos que ainda não foram enviados. Sair apaga esses pedidos deste computador. Continuar?", ambiente.Dialogos.Confirmacoes[^1].Mensagem);

            janela.Close();
        });
    }

    [Fact]
    public async Task Pedido_recusado_conta_como_nao_enviado_no_aviso_de_sair()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, _) = await AbrirComFilaAsync(ambiente);
            ambiente.Monitor.RegistrarResultado(alcancou: false);
            ambiente.Dialogos.RespostaDaConfirmacao = false;

            await inicial.SairCommand.ExecuteAsync(null);

            // Um rascunho, um recusado e um na fila (aguardando conexão): três pedidos que o servidor ainda não aceitou.
            Assert.Equal("Há 3 pedidos que ainda não foram enviados. Sair apaga esses pedidos deste computador. Continuar?", ambiente.Dialogos.Confirmacoes[^1].Mensagem);

            janela.Close();
        });
    }
}
