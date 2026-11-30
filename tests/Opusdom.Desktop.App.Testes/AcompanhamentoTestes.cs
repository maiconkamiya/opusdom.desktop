using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Pedidos;
using Opusdom.Desktop.Core.Testes;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>Os quatro pedidos enviados do cenário do acompanhamento.</summary>
internal sealed record CenarioDoAcompanhamento(PedidoLocal BloqueadoUm, PedidoLocal Pendente, PedidoLocal Montado, PedidoLocal BloqueadoDois);

/// <summary>O acompanhamento dos pedidos enviados na interface: a lista, o ponto de mudança, a faixa, o filtro, o detalhe e o botão "Atualizar status".</summary>
public sealed class AcompanhamentoTestes
{
    private const string MotivoDoBloqueio = "Limite de crédito excedido";

    /// <summary>
    /// Abre a janela sem conexão, fecha quatro pedidos e volta a conexão: o envio automático os leva ao servidor falso (bloqueado, pendente, montado e
    /// bloqueado) e a primeira atualização de status confirma o que o servidor já tinha dito, sem nenhuma mudança.
    /// </summary>
    internal static async Task<(JanelaPrincipal Janela, InicialViewModel Inicial, CenarioDoAcompanhamento Cenario)> AbrirComEnviadosAsync(AmbienteDeApp ambiente)
    {
        var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
        janela.Width = 1100;
        janela.Height = 720;
        var primeiro = EnvioTestes.FecharNaFila(ambiente);
        var segundo = EnvioTestes.FecharNaFila(ambiente);
        var terceiro = EnvioTestes.FecharNaFila(ambiente);
        var quarto = EnvioTestes.FecharNaFila(ambiente);
        var servidor = ambiente.ServidorDePedidos;
        servidor.StatusDoProximoPedido(StatusDoServidor.Bloqueado, MotivoDoBloqueio);
        servidor.StatusDoProximoPedido(StatusDoServidor.Pendente);
        servidor.StatusDoProximoPedido(StatusDoServidor.Montado);
        servidor.StatusDoProximoPedido(StatusDoServidor.Bloqueado, MotivoDoBloqueio);

        ambiente.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.AguardarEnvioAsync();
        await ambiente.AguardarAcompanhamentoAsync();
        await EnvioTestes.AssentarAsync(inicial);

        return (janela, inicial, new CenarioDoAcompanhamento(primeiro, segundo, terceiro, quarto));
    }

    /// <summary>A retaguarda libera o primeiro pedido e o app o consulta.</summary>
    private static async Task LiberarOPrimeiroAsync(AmbienteDeApp ambiente, InicialViewModel inicial, CenarioDoAcompanhamento cenario)
    {
        ambiente.ServidorDePedidos.MudarStatus(cenario.BloqueadoUm.Id, StatusDoServidor.Montado);
        ambiente.Nucleo.Relogio.Avancar(TimeSpan.FromMinutes(10));
        var resultado = await ambiente.Acompanhamento.Agendamento.AtualizarAgoraAsync();
        Assert.Equal(DesfechoDoAcompanhamento.Concluido, resultado.Desfecho);
        await EnvioTestes.AssentarAsync(inicial);
    }

    private static string SituacaoNaLista(InicialViewModel inicial, PedidoLocal pedido) =>
        inicial.Pedidos.Resultados.Single(linha => linha.Id == pedido.Id).SituacaoTexto;

    private static int PontosVisiveis(JanelaPrincipal janela) =>
        janela.GetVisualDescendants().OfType<Ellipse>().Count(ponto => ponto.Name == "PontoDeMudancaNaoVista" && ponto.IsEffectivelyVisible);

    [Fact]
    public async Task A_lista_mostra_o_status_atualizado_o_ponto_de_mudanca_nao_vista_e_a_faixa_de_aviso()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComEnviadosAsync(ambiente);
            Assert.Equal("Enviado · Bloqueado: " + MotivoDoBloqueio, SituacaoNaLista(inicial, cenario.BloqueadoUm));
            Assert.Equal(0, PontosVisiveis(janela));
            Assert.False(janela.Achar<Border>("FaixaDeMudancaDeStatus").IsEffectivelyVisible);

            await LiberarOPrimeiroAsync(ambiente, inicial, cenario);

            Assert.Equal("Enviado · Montado", SituacaoNaLista(inicial, cenario.BloqueadoUm));
            Assert.True(inicial.Pedidos.Resultados.Single(linha => linha.Id == cenario.BloqueadoUm.Id).MudancaNaoVista);
            Assert.False(inicial.Pedidos.Resultados.Single(linha => linha.Id == cenario.Montado.Id).MudancaNaoVista);
            Assert.Equal(1, PontosVisiveis(janela));
            Assert.True(janela.Achar<Border>("FaixaDeMudancaDeStatus").IsEffectivelyVisible);
            Assert.Equal($"O pedido {cenario.BloqueadoUm.NumeroLocal} foi liberado e está Montado.", janela.Achar<TextBlock>("TextoDaFaixaDeMudancaDeStatus").Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task Varias_mudancas_viram_uma_unica_faixa_que_resume_e_ela_pode_ser_fechada_sem_tirar_o_ponto()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComEnviadosAsync(ambiente);
            ambiente.ServidorDePedidos.MudarStatus(cenario.BloqueadoUm.Id, StatusDoServidor.Montado);
            ambiente.ServidorDePedidos.MudarStatus(cenario.Pendente.Id, StatusDoServidor.Montado);
            ambiente.ServidorDePedidos.MudarStatus(cenario.BloqueadoDois.Id, StatusDoServidor.Cancelado);
            await ambiente.Acompanhamento.Agendamento.AtualizarAgoraAsync();
            await EnvioTestes.AssentarAsync(inicial);

            Assert.Equal("3 pedidos mudaram de status", janela.Achar<TextBlock>("TextoDaFaixaDeMudancaDeStatus").Text);
            Assert.Equal(3, PontosVisiveis(janela));

            janela.Achar<Button>("BotaoFecharFaixaDeMudanca").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();

            Assert.False(janela.Achar<Border>("FaixaDeMudancaDeStatus").IsEffectivelyVisible);
            Assert.Equal(3, PontosVisiveis(janela));

            // Uma mudança nova depois de fechar traz a faixa de volta, só com o que é novo.
            ambiente.ServidorDePedidos.MudarStatus(cenario.Montado.Id, StatusDoServidor.Concluido);
            await ambiente.Acompanhamento.Agendamento.AtualizarAgoraAsync();
            await EnvioTestes.AssentarAsync(inicial);

            Assert.True(janela.Achar<Border>("FaixaDeMudancaDeStatus").IsEffectivelyVisible);
            Assert.Equal($"O pedido {cenario.Montado.NumeroLocal} foi concluído.", janela.Achar<TextBlock>("TextoDaFaixaDeMudancaDeStatus").Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_filtro_aguardando_liberacao_traz_so_os_enviados_bloqueados_ou_pendentes_e_o_cabecalho_conta_eles()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComEnviadosAsync(ambiente);

            Assert.Contains(inicial.Pedidos.Filtros, opcao => opcao.Nome == "Aguardando liberação");
            Assert.True(janela.Achar<StackPanel>("BlocoDoAguardandoLiberacao").IsEffectivelyVisible);
            Assert.Equal("3 aguardando liberação", janela.Achar<TextBlock>("TextoDoAguardandoLiberacao").Text);

            inicial.Pedidos.FiltroSelecionado = inicial.Pedidos.Filtros.Single(opcao => opcao.Nome == "Aguardando liberação");
            await EnvioTestes.AssentarAsync(inicial);

            Assert.Equal(new[] { cenario.BloqueadoUm.Id, cenario.Pendente.Id, cenario.BloqueadoDois.Id }.Order(), inicial.Pedidos.Resultados.Select(linha => linha.Id).Order());
            Assert.Equal("3 pedidos", janela.Achar<TextBlock>("TextoDoTotalDePedidos").Text);

            // Liberado o primeiro, ele sai do filtro e do contador.
            await LiberarOPrimeiroAsync(ambiente, inicial, cenario);

            Assert.DoesNotContain(inicial.Pedidos.Resultados, linha => linha.Id == cenario.BloqueadoUm.Id);
            Assert.Equal("2 aguardando liberação", janela.Achar<TextBlock>("TextoDoAguardandoLiberacao").Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_cabecalho_so_mostra_aguardando_liberacao_quando_ha_algum_e_a_fila_continua_a_mesma()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComEnviadosAsync(ambiente);

            // Fila: um pedido novo fechado sem conexão aparece em "1 pedido na fila", junto do contador novo.
            ambiente.Monitor.RegistrarResultado(alcancou: false);
            EnvioTestes.FecharNaFila(ambiente);
            await EnvioTestes.AssentarAsync(inicial);
            Assert.Equal("1 pedido na fila", janela.Achar<TextBlock>("TextoDaFilaDeEnvio").Text);
            Assert.True(janela.Achar<StackPanel>("BlocoDoAguardandoLiberacao").IsEffectivelyVisible);

            // Os três liberados: o contador some do cabeçalho.
            ambiente.Monitor.RegistrarResultado(alcancou: true);
            await ambiente.AguardarEnvioAsync();
            await ambiente.AguardarAcompanhamentoAsync();
            ambiente.ServidorDePedidos.MudarStatus(cenario.BloqueadoUm.Id, StatusDoServidor.Montado);
            ambiente.ServidorDePedidos.MudarStatus(cenario.Pendente.Id, StatusDoServidor.Montado);
            ambiente.ServidorDePedidos.MudarStatus(cenario.BloqueadoDois.Id, StatusDoServidor.Montado);
            await ambiente.Acompanhamento.Agendamento.AtualizarAgoraAsync();
            await EnvioTestes.AssentarAsync(inicial);

            Assert.Equal(0, inicial.Acompanhamento.AguardandoLiberacao);
            Assert.False(janela.Achar<StackPanel>("BlocoDoAguardandoLiberacao").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_detalhe_mostra_de_qual_status_para_qual_quando_o_relogio_vivo_e_marca_a_mudanca_como_vista()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComEnviadosAsync(ambiente);
            await LiberarOPrimeiroAsync(ambiente, inicial, cenario);
            var mudouEm = ambiente.Pedidos.Fila.Obter(cenario.BloqueadoUm.Id)!.ServidorStatusMudouEm!.Value;
            Assert.Equal(1, PontosVisiveis(janela));

            var editor = await PedidosTestes.AbrirEditorAsync(inicial, cenario.BloqueadoUm.Id);

            var esperado = "Mudou de Bloqueado para Montado em " + TimeZoneInfo.ConvertTime(mudouEm, ambiente.Nucleo.Relogio.LocalTimeZone).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
            Assert.Equal(esperado, janela.Achar<TextBlock>("TextoDaMudancaDeStatus").Text);
            Assert.True(janela.Achar<TextBlock>("TextoDaMudancaDeStatus").IsEffectivelyVisible);
            Assert.Equal("Pedido aceito.", janela.Achar<TextBlock>("TextoDoResultadoDoEnvio").Text);
            Assert.Equal("Atualizado agora", janela.Achar<TextBlock>("TextoDaAtualizacaoDoStatus").Text);

            // O relógio vivo: cinco minutos depois o texto envelhece sem nenhuma nova consulta.
            ambiente.Nucleo.Relogio.Avancar(TimeSpan.FromMinutes(5));
            inicial.Pedidos.AtualizarTextosDeEspera();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Atualizado há 5 min", janela.Achar<TextBlock>("TextoDaAtualizacaoDoStatus").Text);

            // Abrir o detalhe marcou como visto: voltar à lista não tem mais o ponto nem a faixa.
            Assert.True(ambiente.Pedidos.Fila.Obter(cenario.BloqueadoUm.Id)!.ServidorStatusVisto);
            await editor.VoltarCommand.ExecuteAsync(null);
            await EnvioTestes.AssentarAsync(inicial);
            Assert.Equal(0, PontosVisiveis(janela));
            Assert.False(janela.Achar<Border>("FaixaDeMudancaDeStatus").IsEffectivelyVisible);
            Assert.False(inicial.Pedidos.Resultados.Single(linha => linha.Id == cenario.BloqueadoUm.Id).MudancaNaoVista);

            // O "de onde veio" continua no detalhe, mesmo visto.
            await PedidosTestes.AbrirEditorAsync(inicial, cenario.BloqueadoUm.Id);
            Assert.Equal(esperado, janela.Achar<TextBlock>("TextoDaMudancaDeStatus").Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_detalhe_de_um_pedido_sem_mudanca_nao_mostra_de_para_e_sempre_diz_como_cancelar()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComEnviadosAsync(ambiente);

            await PedidosTestes.AbrirEditorAsync(inicial, cenario.Montado.Id);

            Assert.False(janela.Achar<TextBlock>("TextoDaMudancaDeStatus").IsEffectivelyVisible);
            Assert.Equal("Para cancelar este pedido, use o OpusDom na web.", janela.Achar<TextBlock>("TextoDeComoCancelar").Text);
            Assert.True(janela.Achar<TextBlock>("TextoDeComoCancelar").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task Atualizar_status_consulta_o_servidor_agora_e_o_detalhe_mostra_o_resultado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComEnviadosAsync(ambiente);
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, cenario.BloqueadoUm.Id);
            var botao = janela.Achar<Button>("BotaoAtualizarStatus");
            Assert.True(botao.IsEffectivelyVisible);
            Assert.True(botao.IsEffectivelyEnabled);
            Assert.False(janela.Achar<TextBlock>("TextoDoMotivoDeNaoAtualizarStatus").IsEffectivelyVisible);
            Assert.Equal("Aceito, mas bloqueado: " + MotivoDoBloqueio + ". A área de crédito precisa liberar.", janela.Achar<TextBlock>("TextoDoResultadoDoEnvio").Text);

            ambiente.ServidorDePedidos.MudarStatus(cenario.BloqueadoUm.Id, StatusDoServidor.Montado);
            await editor.AtualizarStatusCommand.ExecuteAsync(null);
            await EnvioTestes.AssentarAsync(inicial);

            Assert.Equal("Pedido aceito.", janela.Achar<TextBlock>("TextoDoResultadoDoEnvio").Text);
            Assert.StartsWith("Mudou de Bloqueado para Montado em ", janela.Achar<TextBlock>("TextoDaMudancaDeStatus").Text, StringComparison.Ordinal);

            janela.Close();
        });
    }

    [Fact]
    public async Task Atualizar_status_fica_desabilitado_sem_conexao_com_a_sessao_vencida_e_sem_permissao_sempre_com_a_explicacao()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComEnviadosAsync(ambiente);
            await PedidosTestes.AbrirEditorAsync(inicial, cenario.Montado.Id);
            var botao = janela.Achar<Button>("BotaoAtualizarStatus");
            var motivo = janela.Achar<TextBlock>("TextoDoMotivoDeNaoAtualizarStatus");
            Assert.True(botao.IsEffectivelyEnabled);

            // Sem conexão.
            ambiente.Monitor.RegistrarResultado(alcancou: false);
            await EnvioTestes.AssentarAsync(inicial);
            Assert.False(botao.IsEffectivelyEnabled);
            Assert.True(motivo.IsEffectivelyVisible);
            Assert.Equal("Sem conexão. O status dos pedidos é atualizado sozinho quando a conexão voltar.", motivo.Text);
            var antes = ambiente.ServidorDePedidos.Consultas.Count;
            var offline = await ambiente.Acompanhamento.Agendamento.AtualizarAgoraAsync();
            Assert.Equal(DesfechoDoAcompanhamento.SemConexao, offline.Desfecho);
            Assert.Equal(antes, ambiente.ServidorDePedidos.Consultas.Count);

            // De volta: habilita e some a explicação.
            ambiente.Monitor.RegistrarResultado(alcancou: true);
            await ambiente.AguardarAcompanhamentoAsync();
            await EnvioTestes.AssentarAsync(inicial);
            Assert.True(botao.IsEffectivelyEnabled);
            Assert.False(motivo.IsEffectivelyVisible);

            // Sem a permissão de gerenciar na conta (o perfil renovado a tirou).
            ambiente.Nucleo.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.OK, Ambiente.RespostaDoPerfil.Replace(",\"tenant.pedidos-venda.gerenciar\"", string.Empty, StringComparison.Ordinal));
            await ambiente.Nucleo.Sessao.AtualizarPerfilAsync();
            await EnvioTestes.AssentarAsync(inicial);
            Assert.False(botao.IsEffectivelyEnabled);
            Assert.Equal("Sua conta não tem permissão para acompanhar pedidos de venda.", motivo.Text);

            // Sessão vencida: a faixa da A0 continua e o acompanhamento pausa.
            ambiente.Nucleo.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, """{"message":"Unauthenticated."}""");
            await ambiente.Nucleo.Sessao.AtualizarPerfilAsync();
            await EnvioTestes.AssentarAsync(inicial);
            Assert.True(ambiente.Nucleo.Sessao.SessaoAtual!.Vencida);
            Assert.True(janela.Achar<Border>("FaixaDeSessaoVencida").IsEffectivelyVisible);
            Assert.False(botao.IsEffectivelyEnabled);
            Assert.Equal("Sua sessão venceu. Entre de novo para atualizar o status dos pedidos.", motivo.Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sem_permissao_de_ver_o_aviso_aparece_uma_vez_sem_erro_vermelho_e_o_ultimo_status_continua_na_tela()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComEnviadosAsync(ambiente);
            ambiente.ServidorDePedidos.PadraoDoShow = new AcaoDoServidor.Responder(HttpStatusCode.Forbidden, """{"message":"Você não tem permissão para acessar esta função."}""");
            ambiente.ServidorDePedidos.Consultas.Clear();
            Assert.False(janela.Achar<Border>("FaixaSemPermissaoParaAcompanhar").IsEffectivelyVisible);

            var resultado = await ambiente.Acompanhamento.Agendamento.AtualizarAgoraAsync();
            await EnvioTestes.AssentarAsync(inicial);

            Assert.Equal(DesfechoDoAcompanhamento.SemPermissao, resultado.Desfecho);
            var faixa = janela.Achar<Border>("FaixaSemPermissaoParaAcompanhar");
            Assert.True(faixa.IsEffectivelyVisible);
            Assert.Equal(
                "Sua conta não pode consultar o andamento dos pedidos. Peça a permissão de ver Pedidos de venda ao administrador.",
                janela.Achar<TextBlock>("TextoDaFaixaSemPermissaoParaAcompanhar").Text);
            Assert.DoesNotContain("erro", janela.Achar<TextBlock>("TextoDaFaixaSemPermissaoParaAcompanhar").Classes);
            Assert.Equal("Enviado · Bloqueado: " + MotivoDoBloqueio, SituacaoNaLista(inicial, cenario.BloqueadoUm));
            Assert.False(janela.Achar<Border>("FaixaDeMensagemDoEnvio").IsEffectivelyVisible);

            // Nenhuma tentativa nova a cada ciclo: o app guarda a falta de permissão até o próximo login.
            await ambiente.AgendadorDoAcompanhamento.Disparar();
            await ambiente.Acompanhamento.Agendamento.AtualizarAgoraAsync();
            Assert.Single(ambiente.ServidorDePedidos.Consultas);

            // Fechado, o aviso não volta nesta sessão, mesmo com novos ciclos.
            janela.Achar<Button>("BotaoFecharAvisoSemPermissao").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();
            Assert.False(faixa.IsEffectivelyVisible);
            await ambiente.Acompanhamento.Agendamento.AtualizarAgoraAsync();
            await EnvioTestes.AssentarAsync(inicial);
            Assert.False(faixa.IsEffectivelyVisible);

            // O detalhe explica por que o botão está desabilitado.
            await PedidosTestes.AbrirEditorAsync(inicial, cenario.BloqueadoUm.Id);
            Assert.False(janela.Achar<Button>("BotaoAtualizarStatus").IsEffectivelyEnabled);
            Assert.Equal(TextosDoAcompanhamento.MensagemSemPermissaoParaConsultar, janela.Achar<TextBlock>("TextoDoMotivoDeNaoAtualizarStatus").Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task Pedido_que_o_servidor_nao_mostra_mais_aparece_como_nao_encontrado_e_nada_e_apagado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComEnviadosAsync(ambiente);
            var servidorId = ambiente.Pedidos.Fila.Obter(cenario.Pendente.Id)!.ServidorPedidoId!.Value;
            ambiente.ServidorDePedidos.ForcarConsulta(servidorId, new AcaoDoServidor.Responder(HttpStatusCode.NotFound, """{"message":"Pedido de venda não encontrado."}"""));

            await ambiente.Acompanhamento.Agendamento.AtualizarAgoraAsync();
            await EnvioTestes.AssentarAsync(inicial);

            Assert.Equal("Enviado · Não encontrado no servidor", SituacaoNaLista(inicial, cenario.Pendente));
            Assert.NotNull(ambiente.Pedidos.Repositorio.Obter(cenario.Pendente.Id));
            Assert.Equal(4, inicial.Pedidos.Resultados.Count);

            await PedidosTestes.AbrirEditorAsync(inicial, cenario.Pendente.Id);
            Assert.Equal("Não encontrado no servidor", janela.Achar<TextBlock>("TextoDoNaoEncontrado").Text);
            Assert.True(janela.Achar<TextBlock>("TextoDoNaoEncontrado").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoAtualizarStatus").IsEffectivelyEnabled);
            Assert.Equal(TextosDoAcompanhamento.ExplicacaoDoNaoEncontrado, janela.Achar<TextBlock>("TextoDoMotivoDeNaoAtualizarStatus").Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task Pedidos_concluidos_e_cancelados_ganham_rotulo_proprio_e_deixam_de_ser_consultados()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComEnviadosAsync(ambiente);
            ambiente.ServidorDePedidos.MudarStatus(cenario.Montado.Id, StatusDoServidor.Concluido);
            ambiente.ServidorDePedidos.MudarStatus(cenario.Pendente.Id, StatusDoServidor.Cancelado);

            await ambiente.Acompanhamento.Agendamento.AtualizarAgoraAsync();
            await EnvioTestes.AssentarAsync(inicial);

            Assert.Equal("Enviado · Concluído", SituacaoNaLista(inicial, cenario.Montado));
            Assert.Equal("Enviado · Cancelado", SituacaoNaLista(inicial, cenario.Pendente));

            ambiente.ServidorDePedidos.Consultas.Clear();
            await ambiente.Acompanhamento.Agendamento.AtualizarAgoraAsync();
            Assert.DoesNotContain(ambiente.ServidorDePedidos.IdsConsultados, id => id == ambiente.Pedidos.Fila.Obter(cenario.Montado.Id)!.ServidorPedidoId);
            Assert.DoesNotContain(ambiente.ServidorDePedidos.IdsConsultados, id => id == ambiente.Pedidos.Fila.Obter(cenario.Pendente.Id)!.ServidorPedidoId);

            await PedidosTestes.AbrirEditorAsync(inicial, cenario.Pendente.Id);
            Assert.True(janela.Achar<TextBlock>("TextoDoPedidoTerminal").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoAtualizarStatus").IsEffectivelyEnabled);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sair_da_conta_para_o_acompanhamento_e_apaga_o_andamento_junto_com_os_pedidos()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComEnviadosAsync(ambiente);
            await LiberarOPrimeiroAsync(ambiente, inicial, cenario);
            ambiente.Dialogos.RespostaDaConfirmacao = true;

            await inicial.SairCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Null(ambiente.Nucleo.Sessao.SessaoAtual);
            Assert.IsType<LoginViewModel>(janela.ViewModelDaJanela.Tela);
            Assert.False(ambiente.Acompanhamento.Agendamento.EmAndamento);
            Assert.Empty(ambiente.Pedidos.Acompanhamento.ListarMudancasNaoVistas());

            janela.Close();
        });
    }
}
