using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Pedidos;

using Xunit;
using Xunit.Abstractions;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>Os textos do acompanhamento, a lista de pedidos (filtro "Aguardando liberação", mudança não vista) e o volume de um ciclo cheio.</summary>
public sealed class TextosEListaDoAcompanhamentoTestes(ITestOutputHelper saida)
{
    private static readonly TimeZoneInfo Fuso = TimeZoneInfo.CreateCustomTimeZone("teste", TimeSpan.FromHours(-4), "teste", "teste");

    [Theory]
    [InlineData("montado", "Montado")]
    [InlineData("pendente", "Pendente")]
    [InlineData("bloqueado", "Bloqueado")]
    [InlineData("orcamento", "Orçamento")]
    [InlineData("concluido", "Concluído")]
    [InlineData("cancelado", "Cancelado")]
    [InlineData(" Bloqueado ", "Bloqueado")]
    [InlineData("em_separacao", "Em_separacao")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Nome_do_status_conhecido_ou_desconhecido(string? status, string esperado) =>
        Assert.Equal(esperado, TextosDoAcompanhamento.NomeDoStatus(status));

    [Fact]
    public void Mudanca_mostra_de_para_e_a_data_no_fuso_do_computador()
    {
        var quando = new DateTimeOffset(2026, 11, 30, 18, 10, 0, TimeSpan.Zero);

        Assert.Equal("Mudou de Bloqueado para Montado em 30/11/2026 14:10", TextosDoAcompanhamento.Mudanca("bloqueado", "montado", quando, Fuso));
        Assert.Equal("Mudou de Bloqueado para Montado", TextosDoAcompanhamento.Mudanca("bloqueado", "montado", null, Fuso));
    }

    [Theory]
    [InlineData(4, "bloqueado", "montado", "O pedido 4 foi liberado e está Montado.")]
    [InlineData(4, "bloqueado", "pendente", "O pedido 4 foi liberado e está Pendente.")]
    [InlineData(7, "pendente", "montado", "O pedido 7 mudou de Pendente para Montado.")]
    [InlineData(7, "montado", "concluido", "O pedido 7 foi concluído.")]
    [InlineData(7, "bloqueado", "cancelado", "O pedido 7 foi cancelado.")]
    public void Aviso_da_mudanca(int numero, string anterior, string atual, string esperado) =>
        Assert.Equal(esperado, TextosDoAcompanhamento.AvisoDaMudanca(numero, anterior, atual));

    [Fact]
    public void Resumo_cabecalho_e_atualizacao()
    {
        var agora = new DateTimeOffset(2026, 11, 30, 18, 10, 0, TimeSpan.Zero);

        Assert.Equal("1 pedido mudou de status", TextosDoAcompanhamento.ResumoDasMudancas(1));
        Assert.Equal("3 pedidos mudaram de status", TextosDoAcompanhamento.ResumoDasMudancas(3));
        Assert.Equal("2 aguardando liberação", TextosDoAcompanhamento.AguardandoLiberacao(2));
        Assert.Equal("Ainda não atualizado", TextosDoAcompanhamento.Atualizacao(null, agora));
        Assert.Equal("Atualizado há 5 min", TextosDoAcompanhamento.Atualizacao(agora.AddMinutes(-5), agora));
    }

    [Fact]
    public void Nenhum_texto_fixo_usa_travessao_e_o_aviso_de_permissao_e_o_combinado()
    {
        var textos = new[]
        {
            TextosDoAcompanhamento.MensagemSemPermissaoParaConsultar, TextosDoAcompanhamento.MensagemSemPermissaoDaConta, TextosDoAcompanhamento.MensagemSessaoVencida,
            TextosDoAcompanhamento.MensagemSemConexao, TextosDoAcompanhamento.NaoEncontradoNoServidor, TextosDoAcompanhamento.ExplicacaoDoNaoEncontrado,
            TextosDoAcompanhamento.ExplicacaoDoPedidoTerminal, TextosDoAcompanhamento.ComoCancelar,
            TextosDoAcompanhamento.Mudanca("bloqueado", "montado", null, Fuso), TextosDoAcompanhamento.AvisoDaMudanca(1, "bloqueado", "montado"),
            TextosDoAcompanhamento.ResumoDasMudancas(2), TextosDoAcompanhamento.AguardandoLiberacao(2), TextosDoAcompanhamento.Atualizacao(null, DateTimeOffset.UtcNow),
        };

        Assert.All(textos, texto =>
        {
            Assert.DoesNotContain('—', texto);
            Assert.DoesNotContain('–', texto);
        });
        Assert.Equal("Sua conta não pode consultar o andamento dos pedidos. Peça a permissão de ver Pedidos de venda ao administrador.", TextosDoAcompanhamento.MensagemSemPermissaoParaConsultar);
        Assert.Equal("Para cancelar este pedido, use o OpusDom na web.", TextosDoAcompanhamento.ComoCancelar);
        Assert.Equal("Não encontrado no servidor", TextosDoAcompanhamento.NaoEncontradoNoServidor);
    }

    [Theory]
    [InlineData("concluido", true)]
    [InlineData("cancelado", true)]
    [InlineData(" CANCELADO ", true)]
    [InlineData("montado", false)]
    [InlineData("bloqueado", false)]
    [InlineData("pendente", false)]
    [InlineData("orcamento", false)]
    [InlineData("status_novo_do_servidor", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Terminal_so_para_concluido_e_cancelado_e_o_desconhecido_nunca_e_terminal(string? status, bool terminal) =>
        Assert.Equal(terminal, StatusDoServidor.EhTerminal(status));

    [Theory]
    [InlineData("bloqueado", true)]
    [InlineData("pendente", true)]
    [InlineData(" Pendente", true)]
    [InlineData("montado", false)]
    [InlineData("concluido", false)]
    [InlineData(null, false)]
    public void Aguarda_liberacao_so_para_bloqueado_e_pendente(string? status, bool aguarda) =>
        Assert.Equal(aguarda, StatusDoServidor.AguardaLiberacao(status));

    [Fact]
    public async Task Lista_traz_o_status_atualizado_a_mudanca_nao_vista_e_o_filtro_aguardando_liberacao()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var bloqueado = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite de crédito excedido");
        var pendente = await ambiente.EnviarAsync(StatusDoServidor.Pendente);
        var montado = await ambiente.EnviarAsync(StatusDoServidor.Montado);
        var liberado = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        var sumido = await ambiente.EnviarAsync(StatusDoServidor.Pendente);
        var rascunho = ambiente.Envio.Pedidos.Repositorio.Salvar(ambiente.Envio.Pedidos.PedidoValido());
        ambiente.Servidor.MudarStatus(liberado.Id, StatusDoServidor.Montado);
        ambiente.Servidor.ForcarConsulta(ambiente.ServidorIdDe(sumido.Id), Erro404());
        await ambiente.AtualizarAsync();
        var repositorio = ambiente.Envio.Repositorio;

        var todos = repositorio.Listar();
        var aguardando = repositorio.Listar(RepositorioDePedidos.FiltroAguardandoLiberacao);

        Assert.Equal(new[] { bloqueado.Id, pendente.Id }.Order(), aguardando.Select(resumo => resumo.Id).Order());
        Assert.Equal(2, repositorio.Contar(RepositorioDePedidos.FiltroAguardandoLiberacao));
        Assert.All(aguardando, resumo => Assert.Equal(SituacaoDoPedido.Enviado, resumo.Situacao));
        Assert.Equal(StatusDoServidor.Montado, todos.Single(resumo => resumo.Id == liberado.Id).ServidorStatus);
        Assert.False(todos.Single(resumo => resumo.Id == liberado.Id).ServidorStatusVisto);
        Assert.True(todos.Single(resumo => resumo.Id == bloqueado.Id).ServidorStatusVisto);
        Assert.True(todos.Single(resumo => resumo.Id == sumido.Id).ServidorNaoEncontrado);
        Assert.DoesNotContain(aguardando, resumo => resumo.Id == sumido.Id);
        Assert.DoesNotContain(aguardando, resumo => resumo.Id == rascunho.Id);
        Assert.Equal(2, ambiente.Acompanhamento.Pedidos.Acompanhamento.ContarAguardandoLiberacao());
        Assert.Contains(todos, resumo => resumo.Id == montado.Id);
    }

    [Fact]
    public async Task Marcar_como_visto_so_mexe_na_mudanca_nao_vista_e_a_lista_de_mudancas_acompanha()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var primeiro = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        var segundo = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Servidor.MudarStatus(primeiro.Id, StatusDoServidor.Montado);
        ambiente.Servidor.MudarStatus(segundo.Id, StatusDoServidor.Montado);
        await ambiente.AtualizarAsync();
        var acompanhamento = ambiente.Acompanhamento.Pedidos.Acompanhamento;

        var mudancas = acompanhamento.ListarMudancasNaoVistas();
        Assert.Equal(2, mudancas.Count);
        Assert.All(mudancas, mudanca =>
        {
            Assert.Equal(StatusDoServidor.Bloqueado, mudanca.StatusAnterior);
            Assert.Equal(StatusDoServidor.Montado, mudanca.StatusAtual);
            Assert.NotNull(mudanca.MudouEm);
        });

        Assert.True(acompanhamento.MarcarComoVisto(primeiro.Id));
        Assert.False(acompanhamento.MarcarComoVisto(primeiro.Id));
        Assert.Single(acompanhamento.ListarMudancasNaoVistas());
        Assert.Equal(segundo.Id, acompanhamento.ListarMudancasNaoVistas()[0].Id);
        Assert.True(ambiente.EstadoDe(primeiro.Id).ServidorStatusVisto);
        // Ver a mudança não apaga o "de onde veio": o detalhe continua mostrando "Mudou de Bloqueado para Montado".
        Assert.Equal(StatusDoServidor.Bloqueado, ambiente.EstadoDe(primeiro.Id).ServidorStatusAnterior);
    }

    [Fact]
    public async Task Volume_100_pedidos_por_ciclo_contra_o_servidor_falso()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var pedidos = new List<PedidoLocal>();
        for (var indice = 0; indice < 130; indice++)
        {
            pedidos.Add(await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite"));
        }

        foreach (var pedido in pedidos)
        {
            ambiente.Servidor.MudarStatus(pedido.Id, StatusDoServidor.Montado);
        }

        ambiente.Servidor.Consultas.Clear();
        var relogio = Stopwatch.StartNew();
        var primeiro = await ambiente.AtualizarAsync();
        var tempoDoPrimeiro = relogio.Elapsed;
        var segundo = await ambiente.AtualizarAsync();
        var tempoDoSegundo = relogio.Elapsed - tempoDoPrimeiro;

        saida.WriteLine($"Ciclo 1: {primeiro.Consultados} pedidos em {tempoDoPrimeiro.TotalMilliseconds:F0} ms; ciclo 2: {segundo.Consultados} pedidos em {tempoDoSegundo.TotalMilliseconds:F0} ms.");
        Assert.Equal(AcompanhadorDePedidos.MaximoPorCiclo, primeiro.Consultados);
        Assert.Equal(100, primeiro.Mudaram);
        Assert.Equal(DesfechoDoAcompanhamento.Concluido, primeiro.Desfecho);
        Assert.Equal(30, segundo.Mudaram);
        Assert.Equal(AcompanhadorDePedidos.MaximoPorCiclo, segundo.Consultados);
        Assert.Equal(130, ambiente.Servidor.IdsConsultados.Distinct().Count());
        Assert.Equal(200, ambiente.Servidor.Consultas.Count);
        Assert.All(pedidos, pedido => Assert.Equal(StatusDoServidor.Montado, ambiente.EstadoDe(pedido.Id).ServidorStatus));
    }

    private static AcaoDoServidor Erro404() => new AcaoDoServidor.Responder(System.Net.HttpStatusCode.NotFound, """{"message":"Pedido de venda não encontrado."}""");
}
