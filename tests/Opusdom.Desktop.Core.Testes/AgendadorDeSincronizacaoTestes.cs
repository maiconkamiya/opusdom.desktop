using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Conexao;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class AgendadorDeSincronizacaoTestes
{
    private static int Manifestos(AmbienteDeCadastros ambiente) => ambiente.Chamadas().Count(c => c.Caminho.EndsWith("/manifesto", StringComparison.Ordinal));

    private static async Task<AmbienteDeCadastros> AmbienteAbertoAsync()
    {
        // A sessão já existe (login feito antes de ligar o monitor e o agendador, como ao abrir o app) e o monitor ainda não sabe nada.
        return await AmbienteDeCadastros.CriarAsync(entrar: true, comAgendamento: true);
    }

    [Fact]
    public async Task Logo_depois_do_login_dispara_um_ciclo_quando_ha_conexao()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync(entrar: false, comAgendamento: true);
        var agendamento = ambiente.Cadastros!.Agendamento;

        await ambiente.Nucleo.EntrarComoAnaAsync();
        await agendamento.AguardarCicloAsync();

        Assert.Equal(1, Manifestos(ambiente));
        Assert.Equal(DesfechoDaSincronizacao.Concluida, agendamento.UltimoResultado!.Desfecho);
        Assert.Equal(5, ambiente.Catalogo.ContarClientes(null));
        Assert.False(agendamento.EmAndamento);
    }

    [Fact]
    public async Task Ao_abrir_o_app_com_sessao_em_dia_e_conexao_dispara_um_ciclo_e_liga_o_ciclo_periodico()
    {
        using var ambiente = await AmbienteAbertoAsync();
        ambiente.Monitor!.RegistrarResultado(alcancou: true);
        var agendamento = ambiente.Cadastros!.Agendamento;

        await agendamento.AoAbrirOAppAsync();

        Assert.Equal(1, Manifestos(ambiente));
        Assert.Equal(DesfechoDaSincronizacao.Concluida, agendamento.UltimoResultado!.Desfecho);
        Assert.Equal(TimeSpan.FromMinutes(10), ambiente.AgendadorDoCiclo.Intervalo);
        Assert.Equal(AgendadorDeSincronizacao.IntervaloPadrao, ambiente.AgendadorDoCiclo.Intervalo);
        Assert.True(ambiente.AgendadorDoCiclo.Ativo);
    }

    [Fact]
    public async Task Ao_abrir_o_app_sem_conexao_nao_chama_o_servidor_mas_liga_o_ciclo_periodico()
    {
        using var ambiente = await AmbienteAbertoAsync();
        ambiente.Monitor!.RegistrarResultado(alcancou: false);

        await ambiente.Cadastros!.Agendamento.AoAbrirOAppAsync();

        Assert.Empty(ambiente.Chamadas());
        Assert.True(ambiente.AgendadorDoCiclo.Ativo);
        Assert.Null(ambiente.Cadastros.Agendamento.UltimoResultado);
    }

    [Fact]
    public async Task Ao_abrir_o_app_com_conexao_ainda_desconhecida_nao_dispara()
    {
        using var ambiente = await AmbienteAbertoAsync();

        await ambiente.Cadastros!.Agendamento.AoAbrirOAppAsync();

        Assert.Empty(ambiente.Chamadas());
    }

    [Fact]
    public async Task Quando_o_monitor_volta_a_conectado_depois_de_uma_queda_dispara_um_ciclo()
    {
        using var ambiente = await AmbienteAbertoAsync();
        ambiente.Monitor!.RegistrarResultado(alcancou: false);
        Assert.Empty(ambiente.Chamadas());

        ambiente.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.Cadastros!.Agendamento.AguardarCicloAsync();

        Assert.Equal(1, Manifestos(ambiente));
        Assert.Equal(DesfechoDaSincronizacao.Concluida, ambiente.Cadastros.Agendamento.UltimoResultado!.Desfecho);
    }

    [Fact]
    public async Task A_primeira_conexao_conhecida_nao_conta_como_volta_porque_o_gatilho_de_abertura_cuida_dela()
    {
        using var ambiente = await AmbienteAbertoAsync();

        ambiente.Monitor!.RegistrarResultado(alcancou: true);
        await ambiente.Cadastros!.Agendamento.AguardarCicloAsync();

        Assert.Empty(ambiente.Chamadas());
    }

    [Fact]
    public async Task A_cada_10_minutos_so_sincroniza_enquanto_conectado()
    {
        using var ambiente = await AmbienteAbertoAsync();
        ambiente.Monitor!.RegistrarResultado(alcancou: true);
        await ambiente.Cadastros!.Agendamento.AoAbrirOAppAsync();
        Assert.Equal(1, Manifestos(ambiente));

        await ambiente.AgendadorDoCiclo.Disparar();
        Assert.Equal(2, Manifestos(ambiente));

        ambiente.Monitor.RegistrarResultado(alcancou: false);
        await ambiente.AgendadorDoCiclo.Disparar();
        Assert.Equal(2, Manifestos(ambiente));

        ambiente.Monitor.RegistrarResultado(alcancou: true);
        await ambiente.Cadastros.Agendamento.AguardarCicloAsync();
        Assert.Equal(3, Manifestos(ambiente));
    }

    [Fact]
    public async Task Nunca_dispara_sozinho_com_a_sessao_vencida()
    {
        using var ambiente = await AmbienteAbertoAsync();
        ambiente.Monitor!.RegistrarResultado(alcancou: true);
        ambiente.Nucleo.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, "{}");
        await ambiente.Nucleo.Sessao.AtualizarPerfilAsync();
        Assert.True(ambiente.Nucleo.Sessao.SessaoAtual!.Vencida);
        ambiente.Nucleo.Manipulador.Requisicoes.Clear();
        var agendamento = ambiente.Cadastros!.Agendamento;

        await agendamento.AoAbrirOAppAsync();
        await ambiente.AgendadorDoCiclo.Disparar();
        ambiente.Monitor.RegistrarResultado(alcancou: false);
        ambiente.Monitor.RegistrarResultado(alcancou: true);
        await agendamento.AguardarCicloAsync();

        Assert.Empty(ambiente.Chamadas());
    }

    [Fact]
    public async Task Entrar_de_novo_depois_da_sessao_vencida_dispara_um_ciclo()
    {
        using var ambiente = await AmbienteAbertoAsync();
        ambiente.Monitor!.RegistrarResultado(alcancou: true);
        ambiente.Nucleo.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, "{}");
        await ambiente.Nucleo.Sessao.AtualizarPerfilAsync();
        ambiente.Nucleo.ConfigurarLoginNormal();
        ambiente.Nucleo.Manipulador.Requisicoes.Clear();

        await ambiente.Nucleo.EntrarComoAnaAsync();
        await ambiente.Cadastros!.Agendamento.AguardarCicloAsync();

        Assert.Equal(1, Manifestos(ambiente));
        Assert.Equal(5, ambiente.Catalogo.ContarClientes(null));
    }

    [Fact]
    public async Task Sincronizar_agora_roda_um_ciclo_e_um_segundo_pedido_durante_o_ciclo_devolve_ja_em_andamento()
    {
        using var ambiente = await AmbienteAbertoAsync();
        var agendamento = ambiente.Cadastros!.Agendamento;
        var pausa = ambiente.Servidor.PausarNaPagina(Entidades.Clientes, 1);

        var primeiro = agendamento.SincronizarAgoraAsync();
        await pausa.Chegou.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(agendamento.EmAndamento);
        Assert.Equal("Sincronizando planos de pagamento 2 de 2", agendamento.Progresso!.Texto);

        var segundo = await agendamento.SincronizarAgoraAsync();
        Assert.Equal(DesfechoDaSincronizacao.JaEmAndamento, segundo.Desfecho);

        pausa.Liberar();
        var resultado = await primeiro.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(DesfechoDaSincronizacao.Concluida, resultado.Desfecho);
        Assert.False(agendamento.EmAndamento);
        Assert.Equal(1, Manifestos(ambiente));
        Assert.Equal(DesfechoDaSincronizacao.Concluida, agendamento.UltimoResultado!.Desfecho);
    }

    [Fact]
    public async Task Sincronizar_agora_funciona_mesmo_sem_o_monitor_saber_da_conexao_e_o_resultado_chega_pelo_evento()
    {
        using var ambiente = await AmbienteAbertoAsync();
        var agendamento = ambiente.Cadastros!.Agendamento;
        var avisos = 0;
        agendamento.Alterado += () => avisos++;

        var resultado = await agendamento.SincronizarAgoraAsync();

        Assert.Equal(DesfechoDaSincronizacao.Concluida, resultado.Desfecho);
        Assert.True(avisos >= 3);
        Assert.Equal(EstadoDeConexao.Conectado, ambiente.Monitor!.Estado);
    }

    [Fact]
    public async Task Parar_cancela_o_ciclo_em_curso_e_espera_ele_terminar_antes_de_sair_da_conta()
    {
        using var ambiente = await AmbienteAbertoAsync();
        var agendamento = ambiente.Cadastros!.Agendamento;
        var pausa = ambiente.Servidor.PausarNaPagina(Entidades.Clientes, 1);
        var ciclo = agendamento.SincronizarAgoraAsync();
        await pausa.Chegou.WaitAsync(TimeSpan.FromSeconds(10));

        var parando = agendamento.PararAsync();
        var resultado = await ciclo.WaitAsync(TimeSpan.FromSeconds(10));
        await parando.WaitAsync(TimeSpan.FromSeconds(10));
        await ambiente.Nucleo.Sessao.SairAsync();

        Assert.Equal(DesfechoDaSincronizacao.Cancelada, resultado.Desfecho);
        Assert.False(agendamento.EmAndamento);
        Assert.Equal(0, ambiente.Catalogo.ContarClientes(null));
    }

    [Fact]
    public async Task Sair_da_conta_durante_o_ciclo_cancela_o_ciclo_sem_exception_e_sem_gravar_depois()
    {
        using var ambiente = await AmbienteAbertoAsync();
        var agendamento = ambiente.Cadastros!.Agendamento;
        var pausa = ambiente.Servidor.PausarNaPagina(Entidades.Clientes, 1);
        var ciclo = agendamento.SincronizarAgoraAsync();
        await pausa.Chegou.WaitAsync(TimeSpan.FromSeconds(10));

        await ambiente.Nucleo.Sessao.SairAsync();
        pausa.Liberar();
        var resultado = await ciclo.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(DesfechoDaSincronizacao.Cancelada, resultado.Desfecho);
        Assert.Equal(0, ambiente.Catalogo.ContarClientes(null));
        Assert.Null(agendamento.UltimoResultado is { Desfecho: DesfechoDaSincronizacao.Concluida } ? agendamento.UltimoResultado : null);
    }

    [Fact]
    public async Task Depois_de_descartar_nao_dispara_mais_nada()
    {
        using var ambiente = await AmbienteAbertoAsync();
        ambiente.Monitor!.RegistrarResultado(alcancou: true);
        var agendamento = ambiente.Cadastros!.Agendamento;
        agendamento.Dispose();

        var resultado = await agendamento.SincronizarAgoraAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: false);
        ambiente.Monitor.RegistrarResultado(alcancou: true);

        Assert.Equal(DesfechoDaSincronizacao.Cancelada, resultado.Desfecho);
        Assert.Empty(ambiente.Chamadas());
    }
}
