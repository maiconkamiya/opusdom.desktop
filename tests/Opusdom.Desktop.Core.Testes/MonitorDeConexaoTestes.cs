using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Api;
using Opusdom.Desktop.Core.Conexao;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class MonitorDeConexaoTestes
{
    private sealed class Cenario : System.IDisposable
    {
        public Cenario()
        {
            Ambiente = new Ambiente();
            Monitor = new MonitorDeConexao(Ambiente.Api, Agendador, Rede, Ambiente.Relogio);
        }

        public Ambiente Ambiente { get; }

        public AgendadorFalso Agendador { get; } = new();

        public NotificadorDeRedeFalso Rede { get; } = new();

        public MonitorDeConexao Monitor { get; }

        public int Mudancas { get; private set; }

        public void ContarMudancas() => Monitor.Alterado += () => Mudancas++;

        public void Dispose()
        {
            Monitor.Dispose();
            Ambiente.Dispose();
        }
    }

    [Fact]
    public void Comeca_desconhecido_e_sem_agendar_nada()
    {
        using var cenario = new Cenario();

        Assert.Equal(EstadoDeConexao.Desconhecido, cenario.Monitor.Estado);
        Assert.Null(cenario.Monitor.Desde);
        Assert.Equal(0, cenario.Agendador.Agendamentos);
    }

    [Fact]
    public async Task Chamada_com_sucesso_vira_conectado_e_chamada_sem_resposta_vira_sem_conexao()
    {
        using var cenario = new Cenario();
        cenario.ContarMudancas();
        cenario.Ambiente.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.OK, Ambiente.RespostaDoPerfil);

        await cenario.Ambiente.Api.ObterAsync<Vazio>("/me");
        Assert.Equal(EstadoDeConexao.Conectado, cenario.Monitor.Estado);
        Assert.NotNull(cenario.Monitor.Desde);

        cenario.Ambiente.Manipulador.SemRede = true;
        await cenario.Ambiente.Api.ObterAsync<Vazio>("/me");

        Assert.Equal(EstadoDeConexao.SemConexao, cenario.Monitor.Estado);
        Assert.Equal(2, cenario.Mudancas);
    }

    [Fact]
    public async Task Resposta_de_erro_do_servidor_tambem_prova_que_ha_conexao()
    {
        using var cenario = new Cenario();
        cenario.Ambiente.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, "{\"message\":\"Unauthenticated.\"}");

        await cenario.Ambiente.Api.ObterAsync<Vazio>("/me");

        Assert.Equal(EstadoDeConexao.Conectado, cenario.Monitor.Estado);
    }

    [Fact]
    public void Repetir_resultado_nao_dispara_o_evento_de_novo()
    {
        using var cenario = new Cenario();
        cenario.ContarMudancas();

        cenario.Monitor.RegistrarResultado(true);
        cenario.Monitor.RegistrarResultado(true);
        cenario.Monitor.RegistrarResultado(false);
        cenario.Monitor.RegistrarResultado(false);

        Assert.Equal(2, cenario.Mudancas);
    }

    [Fact]
    public void Sem_conexao_agenda_o_teste_a_cada_30_segundos_uma_vez_so()
    {
        using var cenario = new Cenario();

        cenario.Monitor.RegistrarResultado(false);
        cenario.Monitor.RegistrarResultado(false);

        Assert.Equal(1, cenario.Agendador.Agendamentos);
        Assert.True(cenario.Agendador.Ativo);
        Assert.Equal(System.TimeSpan.FromSeconds(30), cenario.Agendador.Intervalo);
    }

    [Fact]
    public async Task O_ciclo_de_30_segundos_testa_o_alcance_sem_token_e_reconecta_quando_o_servidor_responde()
    {
        using var cenario = new Cenario();
        var manipulador = cenario.Ambiente.Manipulador;
        cenario.Ambiente.Cofre.Gravar("token", "tok_QUE_NAO_PODE_IR_NO_TESTE");
        manipulador.SemRede = true;
        cenario.Monitor.RegistrarResultado(false);

        await cenario.Agendador.Disparar();
        Assert.Equal(EstadoDeConexao.SemConexao, cenario.Monitor.Estado);
        Assert.True(cenario.Agendador.Ativo);

        manipulador.SemRede = false;
        manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, "{\"message\":\"Unauthenticated.\"}");
        await cenario.Agendador.Disparar();

        Assert.Equal(EstadoDeConexao.Conectado, cenario.Monitor.Estado);
        Assert.False(cenario.Agendador.Ativo);
        var teste = manipulador.Requisicoes[^1];
        Assert.Equal("GET", teste.Metodo);
        Assert.Equal("/api/mobile/v1/me", teste.Caminho);
        Assert.False(teste.Cabecalhos.ContainsKey("Authorization"));
    }

    [Fact]
    public async Task Rede_que_volta_dispara_novo_teste_e_reconecta()
    {
        using var cenario = new Cenario();
        var manipulador = cenario.Ambiente.Manipulador;
        manipulador.SemRede = true;
        cenario.Monitor.RegistrarResultado(false);
        manipulador.SemRede = false;
        manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, "{}");

        var antes = manipulador.Requisicoes.Count;
        cenario.Rede.Disparar(true);
        for (var tentativa = 0; tentativa < 100 && cenario.Monitor.Estado != EstadoDeConexao.Conectado; tentativa++)
        {
            await Task.Delay(20);
        }

        Assert.Equal(EstadoDeConexao.Conectado, cenario.Monitor.Estado);
        Assert.Equal(antes + 1, manipulador.Requisicoes.Count);
    }

    [Fact]
    public void Rede_que_cai_marca_sem_conexao_na_hora()
    {
        using var cenario = new Cenario();
        cenario.Monitor.RegistrarResultado(true);

        cenario.Rede.Disparar(false);

        Assert.Equal(EstadoDeConexao.SemConexao, cenario.Monitor.Estado);
        Assert.True(cenario.Agendador.Ativo);
    }

    [Fact]
    public void Depois_de_descartado_ignora_tudo()
    {
        using var cenario = new Cenario();
        cenario.Monitor.RegistrarResultado(false);

        cenario.Monitor.Dispose();
        cenario.Monitor.RegistrarResultado(true);
        cenario.Rede.Disparar(false);

        Assert.Equal(EstadoDeConexao.SemConexao, cenario.Monitor.Estado);
        Assert.False(cenario.Agendador.Ativo);
    }
}
