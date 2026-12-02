using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Atualizacao;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class ServicoDeAtualizacaoTestes
{
    private const string CaminhoDaVersao = "/api/mobile/v1/aplicativos/atual";

    private static int ConsultasFeitas(AmbienteDeAtualizacao ambiente) => ambiente.Nucleo.Manipulador.Quantidade("GET", CaminhoDaVersao);

    [Fact]
    public async Task Ao_iniciar_com_sessao_em_dia_e_versao_maior_avisa_e_arma_a_verificacao_de_6_horas()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");

        await ambiente.Servico.IniciarAsync();

        Assert.Equal(FaseDaAtualizacao.Disponivel, ambiente.Servico.Estado.Fase);
        Assert.Equal("0.9.0", ambiente.Servico.VersaoDisponivel!.Versao);
        Assert.True(ambiente.Servico.DeveAvisar);
        Assert.Equal(TimeSpan.FromHours(6), ambiente.Agendador.Intervalo);
        Assert.True(ambiente.Agendador.Ativo);
        Assert.Equal(1, ambiente.Agendador.Agendamentos);
    }

    [Fact]
    public async Task Sem_sessao_nao_consulta_e_depois_de_entrar_consulta()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync(comSessao: false);
        ambiente.Publicar("0.9.0");

        await ambiente.Servico.IniciarAsync();
        await ambiente.Agendador.Disparar();
        var manual = await ambiente.Servico.VerificarAsync();

        Assert.Equal(0, ConsultasFeitas(ambiente));
        Assert.Equal(ResultadoDaVerificacao.SemSessao, manual);
        Assert.Equal(FaseDaAtualizacao.Nenhuma, ambiente.Servico.Estado.Fase);

        await ambiente.Nucleo.EntrarComoAnaAsync();
        await AguardarAsync(() => ambiente.Servico.Estado.Fase == FaseDaAtualizacao.Disponivel);

        Assert.True(ConsultasFeitas(ambiente) >= 1);
        Assert.Equal("0.9.0", ambiente.Servico.VersaoDisponivel!.Versao);
    }

    [Fact]
    public async Task A_cada_6_horas_o_agendador_consulta_de_novo_e_uma_versao_maior_substitui_a_anterior()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");
        await ambiente.Servico.IniciarAsync();
        var antes = ConsultasFeitas(ambiente);

        ambiente.Publicar("0.10.0");
        await ambiente.Agendador.Disparar();

        Assert.Equal(antes + 1, ConsultasFeitas(ambiente));
        Assert.Equal("0.10.0", ambiente.Servico.VersaoDisponivel!.Versao);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Falha_da_consulta_nao_mostra_nada_nem_muda_o_estado(HttpStatusCode status)
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Nucleo.Manipulador.Responder("GET", CaminhoDaVersao, status, "{\"message\":\"x\"}");
        var avisos = 0;
        ambiente.Servico.Alterado += () => avisos++;

        await ambiente.Servico.IniciarAsync();
        var manual = await ambiente.Servico.VerificarAsync();

        Assert.Equal(ResultadoDaVerificacao.Indisponivel, manual);
        Assert.Equal(FaseDaAtualizacao.Nenhuma, ambiente.Servico.Estado.Fase);
        Assert.Null(ambiente.Servico.Estado.Mensagem);
        Assert.False(ambiente.Servico.DeveAvisar);
        Assert.Equal(0, avisos);
    }

    [Fact]
    public async Task Sem_rede_a_consulta_falha_em_silencio_e_a_proxima_tenta_de_novo()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");
        ambiente.Nucleo.Manipulador.SemRede = true;

        await ambiente.Servico.IniciarAsync();
        Assert.Equal(FaseDaAtualizacao.Nenhuma, ambiente.Servico.Estado.Fase);

        ambiente.Nucleo.Manipulador.SemRede = false;
        await ambiente.Agendador.Disparar();

        Assert.Equal(FaseDaAtualizacao.Disponivel, ambiente.Servico.Estado.Fase);
    }

    [Fact]
    public async Task Versao_igual_a_instalada_nao_avisa()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.8.0");

        var resultado = await ambiente.Servico.VerificarAsync();

        Assert.Equal(ResultadoDaVerificacao.SemNovidade, resultado);
        Assert.False(ambiente.Servico.DeveAvisar);
    }

    [Fact]
    public async Task Versao_0_10_0_avisa_para_quem_esta_na_0_9_0()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync(versaoInstalada: "0.9.0");
        ambiente.Publicar("0.10.0");

        var resultado = await ambiente.Servico.VerificarAsync();

        Assert.Equal(ResultadoDaVerificacao.Disponivel, resultado);
        Assert.True(ambiente.Servico.DeveAvisar);
    }

    [Fact]
    public async Task Depois_esconde_a_faixa_daquela_versao_mas_uma_versao_mais_nova_reaparece()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");
        await ambiente.Servico.VerificarAsync();
        Assert.True(ambiente.Servico.DeveAvisar);

        ambiente.Servico.Depois();

        Assert.False(ambiente.Servico.DeveAvisar);
        Assert.True(ambiente.Servico.Adiada);

        await ambiente.Servico.VerificarAsync();
        Assert.False(ambiente.Servico.DeveAvisar);

        ambiente.Publicar("0.9.1");
        await ambiente.Servico.VerificarAsync();

        Assert.True(ambiente.Servico.DeveAvisar);
        Assert.False(ambiente.Servico.Adiada);
        Assert.Equal("0.9.1", ambiente.Servico.VersaoDisponivel!.Versao);
    }

    [Fact]
    public async Task Baixar_e_instalar_percorre_as_fases_abre_o_instalador_e_pede_para_fechar_uma_vez()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");
        await ambiente.Servico.VerificarAsync();
        var fases = new System.Collections.Generic.List<FaseDaAtualizacao>();
        ambiente.Servico.Alterado += () =>
        {
            var fase = ambiente.Servico.Estado.Fase;
            if (fases.Count == 0 || fases[^1] != fase)
            {
                fases.Add(fase);
            }
        };
        var pedidosParaFechar = 0;
        var instaladorJaAbertoQuandoPediu = false;
        ambiente.Servico.PedidoParaFechar += () =>
        {
            pedidosParaFechar++;
            instaladorJaAbertoQuandoPediu = ambiente.Executor.Abertos.Count == 1;
        };

        await ambiente.Servico.BaixarEInstalarAsync();

        Assert.Equal([FaseDaAtualizacao.Baixando, FaseDaAtualizacao.Conferindo, FaseDaAtualizacao.Instalando], fases);
        Assert.Single(ambiente.Executor.Abertos);
        Assert.Equal("opusdom-desktop-0.9.0-instalador.exe", Path.GetFileName(ambiente.Executor.Abertos[0]));
        Assert.Equal([AmbienteDeAtualizacao.Sha256(ambiente.Conteudo)], ambiente.Executor.HashesRecebidos);
        Assert.Equal(1, pedidosParaFechar);
        Assert.True(instaladorJaAbertoQuandoPediu, "o app só fecha depois de o instalador já ter sido aberto");
        Assert.Equal(FaseDaAtualizacao.Instalando, ambiente.Servico.Estado.Fase);

        await ambiente.Servico.BaixarEInstalarAsync();
        Assert.Equal(1, pedidosParaFechar);
        Assert.Single(ambiente.Executor.Abertos);
    }

    [Fact]
    public async Task Hash_divergente_vira_Falhou_com_o_texto_certo_e_nao_fecha()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Nucleo.Manipulador.Responder("GET", CaminhoDaVersao, HttpStatusCode.OK,
            AmbienteDeAtualizacao.JsonDaVersao("0.9.0", ambiente.Conteudo, sha256: new string('c', 64)));
        await ambiente.Servico.VerificarAsync();
        var fechou = false;
        ambiente.Servico.PedidoParaFechar += () => fechou = true;

        await ambiente.Servico.BaixarEInstalarAsync();

        Assert.Equal(FaseDaAtualizacao.Falhou, ambiente.Servico.Estado.Fase);
        Assert.Equal("O arquivo baixado não confere com o publicado (SHA-256). Ele foi descartado.", ambiente.Servico.Estado.Mensagem);
        Assert.False(fechou);
        Assert.Empty(ambiente.Executor.Abertos);
        Assert.Empty(ambiente.ArquivosBaixados());
        Assert.True(ambiente.Servico.DeveAvisar, "depois de falhar, a faixa continua para tentar de novo");
    }

    [Fact]
    public async Task Arquivo_trocado_depois_do_download_recusado_pelo_executor_vira_Falhou_apaga_o_instalador_e_nao_fecha()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");
        await ambiente.Servico.VerificarAsync();
        ambiente.Executor.Lancar = new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.HashDivergente);
        var fechou = false;
        ambiente.Servico.PedidoParaFechar += () => fechou = true;

        await ambiente.Servico.BaixarEInstalarAsync();

        Assert.Equal(FaseDaAtualizacao.Falhou, ambiente.Servico.Estado.Fase);
        Assert.Equal("O arquivo baixado não confere com o publicado (SHA-256). Ele foi descartado.", ambiente.Servico.Estado.Mensagem);
        Assert.False(fechou);
        Assert.Empty(ambiente.Executor.Abertos);
        Assert.Empty(ambiente.ArquivosBaixados());
    }

    [Fact]
    public async Task Permissao_do_windows_recusada_vira_Falhou_com_o_texto_certo_e_o_app_nao_fecha()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");
        await ambiente.Servico.VerificarAsync();
        ambiente.Executor.Lancar = new Win32Exception(1223, "A operação foi cancelada pelo usuário em C:\\Users\\ana\\AppData\\Local\\OpusDomDesktop\\atualizacoes");
        var fechou = false;
        ambiente.Servico.PedidoParaFechar += () => fechou = true;

        await ambiente.Servico.BaixarEInstalarAsync();

        Assert.Equal(FaseDaAtualizacao.Falhou, ambiente.Servico.Estado.Fase);
        Assert.Equal("A permissão do Windows foi recusada. A atualização não foi feita.", ambiente.Servico.Estado.Mensagem);
        Assert.False(fechou, "recusar o UAC não pode fechar o app");
        Assert.Empty(ambiente.ArquivosBaixados());
    }

    [Fact]
    public async Task Outra_falha_ao_abrir_o_instalador_mostra_texto_fixo_sem_a_excecao_crua_e_o_app_nao_fecha()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");
        await ambiente.Servico.VerificarAsync();
        ambiente.Executor.Lancar = new Win32Exception(2, "O sistema não pode encontrar o arquivo C:\\Users\\ana\\AppData\\Local\\OpusDomDesktop\\atualizacoes\\x.exe");
        var fechou = false;
        ambiente.Servico.PedidoParaFechar += () => fechou = true;

        await ambiente.Servico.BaixarEInstalarAsync();

        Assert.Equal(FaseDaAtualizacao.Falhou, ambiente.Servico.Estado.Fase);
        Assert.Equal("Não foi possível abrir o instalador. A atualização não foi feita.", ambiente.Servico.Estado.Mensagem);
        Assert.DoesNotContain("Users", ambiente.Servico.Estado.Mensagem!, StringComparison.Ordinal);
        Assert.False(fechou);
    }

    [Fact]
    public async Task Tentar_de_novo_depois_de_falhar_baixa_de_novo_e_conclui()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");
        await ambiente.Servico.VerificarAsync();
        ambiente.Executor.Lancar = new Win32Exception(1223);
        await ambiente.Servico.BaixarEInstalarAsync();
        Assert.Equal(FaseDaAtualizacao.Falhou, ambiente.Servico.Estado.Fase);
        var fechou = 0;
        ambiente.Servico.PedidoParaFechar += () => fechou++;

        ambiente.Executor.Lancar = null;
        await ambiente.Servico.BaixarEInstalarAsync();

        Assert.Equal(FaseDaAtualizacao.Instalando, ambiente.Servico.Estado.Fase);
        Assert.Single(ambiente.Executor.Abertos);
        Assert.Equal(1, fechou);
        Assert.Equal(2, ambiente.Download.Requisicoes.Count);
    }

    [Fact]
    public async Task Com_envio_em_andamento_nao_instala_e_depois_de_liberado_instala()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");
        await ambiente.Servico.VerificarAsync();
        ambiente.EnvioEmAndamento = true;
        var fechou = false;
        ambiente.Servico.PedidoParaFechar += () => fechou = true;

        await ambiente.Servico.BaixarEInstalarAsync();

        Assert.Equal("Aguarde o envio dos pedidos terminar.", ambiente.Servico.MotivoDoBloqueio);
        Assert.True(ambiente.Servico.EnvioEmAndamento);
        Assert.Equal(FaseDaAtualizacao.Disponivel, ambiente.Servico.Estado.Fase);
        Assert.Empty(ambiente.Download.Requisicoes);
        Assert.Empty(ambiente.Executor.Abertos);
        Assert.False(fechou);

        ambiente.EnvioEmAndamento = false;
        Assert.Equal(string.Empty, ambiente.Servico.MotivoDoBloqueio);
        await ambiente.Servico.BaixarEInstalarAsync();

        Assert.Single(ambiente.Executor.Abertos);
        Assert.True(fechou);
    }

    [Fact]
    public async Task Envio_que_comeca_durante_o_download_impede_a_instalacao()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");
        await ambiente.Servico.VerificarAsync();
        ambiente.Servico.Alterado += () =>
        {
            if (ambiente.Servico.Estado.Fase == FaseDaAtualizacao.Conferindo)
            {
                ambiente.EnvioEmAndamento = true;
            }
        };
        var fechou = false;
        ambiente.Servico.PedidoParaFechar += () => fechou = true;

        await ambiente.Servico.BaixarEInstalarAsync();

        Assert.Equal(FaseDaAtualizacao.Falhou, ambiente.Servico.Estado.Fase);
        Assert.Equal("Aguarde o envio dos pedidos terminar.", ambiente.Servico.Estado.Mensagem);
        Assert.Empty(ambiente.Executor.Abertos);
        Assert.False(fechou);
    }

    [Fact]
    public async Task Cancelar_o_download_volta_a_Disponivel_sem_arquivo_nem_fechar()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");
        await ambiente.Servico.VerificarAsync();
        var travou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var servidorDeArquivos = new ManipuladorDeDownload((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new FluxoQueTrava(2048, travou)) }));
        using var http = new HttpClient(servidorDeArquivos, disposeHandler: false);
        using var servico = new ServicoDeAtualizacao(ambiente.Consulta, new BaixadorDoInstalador(http, ambiente.PastaDeAtualizacoes), ambiente.Executor, ambiente.Nucleo.Sessao, new AgendadorFalso(), () => false, "0.8.0");
        await servico.VerificarAsync();
        var fechou = false;
        servico.PedidoParaFechar += () => fechou = true;

        var tarefa = servico.BaixarEInstalarAsync();
        await travou.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(FaseDaAtualizacao.Baixando, servico.Estado.Fase);
        servico.Cancelar();
        await tarefa.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(FaseDaAtualizacao.Disponivel, servico.Estado.Fase);
        Assert.Null(servico.Estado.Mensagem);
        Assert.Empty(ambiente.ArquivosBaixados());
        Assert.Empty(ambiente.Executor.Abertos);
        Assert.False(fechou);
    }

    [Fact]
    public async Task Durante_o_download_a_verificacao_nao_mexe_no_estado()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");
        await ambiente.Servico.VerificarAsync();
        var travou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var servidorDeArquivos = new ManipuladorDeDownload((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new FluxoQueTrava(2048, travou)) }));
        using var http = new HttpClient(servidorDeArquivos, disposeHandler: false);
        using var servico = new ServicoDeAtualizacao(ambiente.Consulta, new BaixadorDoInstalador(http, ambiente.PastaDeAtualizacoes), ambiente.Executor, ambiente.Nucleo.Sessao, new AgendadorFalso(), () => false, "0.8.0");
        await servico.VerificarAsync();
        var consultasAntes = ConsultasFeitas(ambiente);

        var tarefa = servico.BaixarEInstalarAsync();
        await travou.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var resultado = await servico.VerificarAsync();
        servico.Depois();

        Assert.Equal(ResultadoDaVerificacao.Disponivel, resultado);
        Assert.Equal(consultasAntes, ConsultasFeitas(ambiente));
        Assert.Equal(FaseDaAtualizacao.Baixando, servico.Estado.Fase);

        servico.Cancelar();
        await tarefa.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task O_progresso_do_download_aparece_no_estado_e_o_percentual_e_inteiro()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Conteudo = AmbienteDeAtualizacao.ConteudoFicticio(1_000_000);
        ambiente.Publicar("0.9.0");
        await ambiente.Servico.VerificarAsync();
        var percentuais = new System.Collections.Generic.List<int>();
        ambiente.Servico.Alterado += () =>
        {
            if (ambiente.Servico.Estado.Fase == FaseDaAtualizacao.Baixando)
            {
                percentuais.Add(ambiente.Servico.Estado.Percentual);
            }
        };

        await ambiente.Servico.BaixarEInstalarAsync();

        Assert.NotEmpty(percentuais);
        Assert.Equal(percentuais.Order().ToList(), percentuais);
        Assert.Equal(100, percentuais[^1]);
        Assert.All(percentuais, p => Assert.InRange(p, 0, 100));
    }

    [Fact]
    public async Task Ao_iniciar_apaga_os_instaladores_de_downloads_antigos()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        Directory.CreateDirectory(ambiente.PastaDeAtualizacoes);
        File.WriteAllText(Path.Combine(ambiente.PastaDeAtualizacoes, "opusdom-desktop-0.7.0-instalador.exe"), "x");

        await ambiente.Servico.IniciarAsync();

        Assert.Empty(ambiente.ArquivosBaixados());
    }

    [Fact]
    public async Task Baixar_sem_versao_disponivel_ou_durante_a_instalacao_nao_faz_nada()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();

        await ambiente.Servico.BaixarEInstalarAsync();

        Assert.Empty(ambiente.Download.Requisicoes);
        Assert.Empty(ambiente.Executor.Abertos);
        Assert.Equal(FaseDaAtualizacao.Nenhuma, ambiente.Servico.Estado.Fase);
    }

    [Fact]
    public async Task O_estado_do_servico_nunca_mostra_a_url_do_download()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");
        await ambiente.Servico.VerificarAsync();

        Assert.DoesNotContain("downloads.demonstracao.test", ambiente.Servico.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("downloads.demonstracao.test", ambiente.Servico.VersaoDisponivel!.ToString(), StringComparison.Ordinal);
    }

    private static async Task AguardarAsync(Func<bool> condicao)
    {
        var limite = DateTime.UtcNow.AddSeconds(10);
        while (!condicao() && DateTime.UtcNow < limite)
        {
            await Task.Delay(20);
        }

        Assert.True(condicao(), "a condição não aconteceu a tempo");
    }
}
