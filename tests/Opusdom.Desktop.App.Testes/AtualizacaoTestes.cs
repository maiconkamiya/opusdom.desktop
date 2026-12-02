using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;

using CommunityToolkit.Mvvm.Input;

using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Atualizacao;
using Opusdom.Desktop.Core.Testes;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>
/// A atualização do app (A8) na interface: a faixa "Nova versão disponível", o diálogo (versões, tamanho, notas, "Baixar e instalar", progresso e falhas),
/// o bloqueio durante um envio de pedidos e a linha da janela "Sobre". A API, o servidor de arquivos e o executor do instalador são simulados.
/// </summary>
public sealed class AtualizacaoTestes
{
    private const string RotaDaVersao = "/api/mobile/v1/aplicativos/atual";
    private const string NotasDeDemonstracao = "Pedido em abas: cabeçalho, itens e observações.\\nCadastro de cliente direto na pesquisa do pedido.\\nAviso de versão nova e atualização pelo próprio aplicativo.";

    /// <summary>O tamanho que o servidor informa (68,2 MB) nos testes que não baixam o arquivo de verdade.</summary>
    internal const long TamanhoInformado = 71_500_000;

    internal static void Publicar(AmbienteDeApp ambiente, string versao = "0.9.0", long? tamanho = null, string? sha256 = null, string notas = NotasDeDemonstracao) =>
        ambiente.Nucleo.Manipulador.Responder("GET", RotaDaVersao, HttpStatusCode.OK, AmbienteDeAtualizacao.JsonDaVersao(versao, ambiente.ConteudoDoInstalador, notas, tamanho: tamanho, sha256: sha256));

    /// <summary>Abre a janela com a Ana em sessão, a versão publicada e a verificação já feita.</summary>
    internal static async Task<JanelaPrincipal> AbrirComVersaoNovaAsync(AmbienteDeApp ambiente, string versao = "0.9.0", long? tamanho = null, string? sha256 = null)
    {
        Publicar(ambiente, versao, tamanho, sha256);
        var (janela, _) = await CadastrosTestes.AbrirComDadosAsync(ambiente);
        janela.Width = 1100;
        janela.Height = 720;
        await ambiente.Atualizacao.VerificarAsync();

        // Um ciclo de envio (mesmo vazio) em andamento bloqueia a atualização por instantes: espera os ciclos de abertura terminarem.
        await ambiente.AguardarCiclosAsync();
        AuxiliarDeInterface.Assentar();

        return janela;
    }

    internal static JanelaDeAtualizacao AbrirDialogo(JanelaPrincipal janela)
    {
        var dialogo = new JanelaDeAtualizacao(janela.ViewModelDaJanela.Atualizacao);
        dialogo.Show();
        AuxiliarDeInterface.Assentar();

        return dialogo;
    }

    internal static void Clicar(Visual raiz, string nome) =>
        raiz.Achar<Button>(nome).Command!.Execute(null);

    internal static Task ClicarAsync(Visual raiz, string nome) =>
        ((IAsyncRelayCommand)raiz.Achar<Button>(nome).Command!).ExecuteAsync(null);

    [Fact]
    public async Task Sem_versao_nova_a_faixa_nao_aparece_nem_com_a_mesma_versao_publicada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await CadastrosTestes.AbrirComDadosAsync(ambiente);
            await ambiente.Atualizacao.VerificarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.False(janela.Achar<Border>("FaixaDeAtualizacao").IsEffectivelyVisible);

            Publicar(ambiente, "0.8.0");
            await ambiente.Atualizacao.VerificarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.False(janela.Achar<Border>("FaixaDeAtualizacao").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task Com_versao_maior_a_faixa_aparece_com_o_texto_e_os_tres_botoes_e_nao_cobre_o_conteudo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = await AbrirComVersaoNovaAsync(ambiente);

            var faixa = janela.Achar<Border>("FaixaDeAtualizacao");
            Assert.True(faixa.IsEffectivelyVisible);
            Assert.Equal("Nova versão 0.9.0 disponível", janela.Achar<TextBlock>("TextoDaFaixaDeAtualizacao").Text);
            Assert.Equal("Atualizar", janela.Achar<Button>("BotaoAtualizar").Content);
            Assert.Equal("Ver novidades", janela.Achar<Button>("BotaoVerNovidades").Content);
            Assert.Equal("Depois", janela.Achar<Button>("BotaoDepois").Content);
            Assert.True(janela.Achar<Button>("BotaoAtualizar").IsEffectivelyEnabled);
            Assert.False(janela.Achar<TextBlock>("TextoDoBloqueioNaFaixa").IsEffectivelyVisible);

            // Empurra o conteúdo para baixo: nada fica coberto.
            Assert.True(faixa.Bounds.Bottom <= janela.Achar<ContentControl>("AreaDaTela").Bounds.Top + 0.5);
            Assert.True(faixa.Bounds.Height > 0);

            janela.Close();
        });
    }

    [Fact]
    public async Task Depois_esconde_a_faixa_daquela_versao_e_uma_versao_mais_nova_reaparece()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = await AbrirComVersaoNovaAsync(ambiente);

            Clicar(janela, "BotaoDepois");
            AuxiliarDeInterface.Assentar();
            Assert.False(janela.Achar<Border>("FaixaDeAtualizacao").IsEffectivelyVisible);

            await ambiente.Atualizacao.VerificarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.False(janela.Achar<Border>("FaixaDeAtualizacao").IsEffectivelyVisible);

            Publicar(ambiente, "0.9.1");
            await ambiente.Atualizacao.VerificarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.True(janela.Achar<Border>("FaixaDeAtualizacao").IsEffectivelyVisible);
            Assert.Equal("Nova versão 0.9.1 disponível", janela.Achar<TextBlock>("TextoDaFaixaDeAtualizacao").Text);

            janela.Close();
        });
    }

    [Fact]
    public async Task Atualizar_e_Ver_novidades_abrem_o_mesmo_dialogo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = await AbrirComVersaoNovaAsync(ambiente);

            await ClicarAsync(janela, "BotaoAtualizar");
            await ClicarAsync(janela, "BotaoVerNovidades");

            Assert.Equal(2, ambiente.Dialogos.AberturasDaAtualizacao);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_dialogo_mostra_versoes_tamanho_data_e_notas_com_o_foco_em_Baixar_e_instalar()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = await AbrirComVersaoNovaAsync(ambiente, tamanho: TamanhoInformado);

            var dialogo = AbrirDialogo(janela);

            Assert.Equal("Nova versão 0.9.0 disponível", dialogo.Achar<TextBlock>("TituloDaAtualizacao").Text);
            Assert.Equal("Versão instalada: 0.8.0", dialogo.Achar<TextBlock>("TextoDaVersaoInstalada").Text);
            Assert.Equal("Nova versão: 0.9.0", dialogo.Achar<TextBlock>("TextoDaVersaoNova").Text);
            Assert.Equal("Tamanho: 68,2 MB", dialogo.Achar<TextBlock>("TextoDoTamanho").Text);
            Assert.Equal("Publicada em " + new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero).ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), dialogo.Achar<TextBlock>("TextoDaData").Text);
            Assert.Equal(NotasDeDemonstracao.Replace("\\n", "\n", StringComparison.Ordinal), dialogo.Achar<TextBlock>("TextoDasNotas").Text);
            Assert.True(dialogo.Achar<Button>("BotaoBaixarEInstalar").IsEffectivelyVisible);
            Assert.True(dialogo.Achar<Button>("BotaoAgoraNao").IsEffectivelyVisible);
            Assert.False(dialogo.Achar<Button>("BotaoTentarDeNovo").IsEffectivelyVisible);
            Assert.False(dialogo.Achar<Button>("BotaoCancelarDownload").IsEffectivelyVisible);
            Assert.False(dialogo.Achar<StackPanel>("BlocoDoAndamento").IsEffectivelyVisible);
            Assert.False(dialogo.Achar<TextBlock>("MensagemDeFalhaDaAtualizacao").IsEffectivelyVisible);
            Assert.Equal("BotaoBaixarEInstalar", (TopLevelDe(dialogo).FocusManager!.GetFocusedElement() as Control)?.Name);

            dialogo.Close();
            janela.Close();
        });
    }

    private static TopLevel TopLevelDe(Visual visual) => TopLevel.GetTopLevel(visual)!;

    [Fact]
    public async Task Esc_e_Agora_nao_fecham_o_dialogo_sem_baixar_nada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = await AbrirComVersaoNovaAsync(ambiente);

            var porEsc = AbrirDialogo(janela);
            porEsc.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            AuxiliarDeInterface.Assentar();
            Assert.False(porEsc.IsVisible);

            var porBotao = AbrirDialogo(janela);
            porBotao.Achar<Button>("BotaoAgoraNao").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AuxiliarDeInterface.Assentar();
            Assert.False(porBotao.IsVisible);

            Assert.Empty(ambiente.Download.Requisicoes);
            Assert.Empty(ambiente.ExecutorDoInstalador.Abertos);
            Assert.Equal(FaseDaAtualizacao.Disponivel, ambiente.Atualizacao.Estado.Fase);

            janela.Close();
        });
    }

    [Fact]
    public async Task Baixar_e_instalar_baixa_confere_abre_o_instalador_e_pede_para_o_app_fechar_depois()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = await AbrirComVersaoNovaAsync(ambiente);
            var dialogo = AbrirDialogo(janela);
            var fechou = 0;
            var instaladorJaAberto = false;
            janela.ViewModelDaJanela.Atualizacao.FecharAplicativo += () =>
            {
                fechou++;
                instaladorJaAberto = ambiente.ExecutorDoInstalador.Abertos.Count == 1;
            };

            await ClicarAsync(dialogo, "BotaoBaixarEInstalar");
            AuxiliarDeInterface.Assentar();

            Assert.Single(ambiente.ExecutorDoInstalador.Abertos);
            Assert.Equal("opusdom-desktop-0.9.0-instalador.exe", Path.GetFileName(ambiente.ExecutorDoInstalador.Abertos[0]));
            Assert.Equal(ambiente.ConteudoDoInstalador, await File.ReadAllBytesAsync(ambiente.ExecutorDoInstalador.Abertos[0]));
            Assert.Equal(1, fechou);
            Assert.True(instaladorJaAberto, "o app só fecha depois de o instalador já ter sido aberto");
            Assert.Equal("Abrindo o instalador… o OpusDom Desktop vai fechar e abrir de novo", dialogo.Achar<TextBlock>("TextoDoAndamento").Text);
            Assert.True(dialogo.Achar<ProgressBar>("BarraDoDownload").IsIndeterminate);
            Assert.False(dialogo.Achar<Button>("BotaoBaixarEInstalar").IsEffectivelyVisible);
            Assert.False(dialogo.Achar<Button>("BotaoAgoraNao").IsEffectivelyVisible);

            dialogo.Close();
            janela.Close();
        });
    }

    /// <summary>Um servidor de arquivos que entrega parte do arquivo, avisa que travou e fica esperando o cancelamento (para ver o download no meio).</summary>
    internal static TaskCompletionSource DownloadQueTrava(AmbienteDeApp ambiente, long bytesEntregues)
    {
        var travou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ambiente.RespostaDoDownload = (_, _) =>
        {
            var conteudo = new StreamContent(new FluxoQueTrava(bytesEntregues, travou));
            conteudo.Headers.ContentLength = TamanhoInformado;

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = conteudo });
        };

        return travou;
    }

    [Fact]
    public async Task Durante_o_download_o_dialogo_mostra_a_porcentagem_a_barra_e_Cancelar_e_cancelar_volta_ao_inicio()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var travou = DownloadQueTrava(ambiente, bytesEntregues: 30_030_000);
            var janela = await AbrirComVersaoNovaAsync(ambiente, tamanho: TamanhoInformado);
            var dialogo = AbrirDialogo(janela);
            var fechou = false;
            janela.ViewModelDaJanela.Atualizacao.FecharAplicativo += () => fechou = true;

            var tarefa = ClicarAsync(dialogo, "BotaoBaixarEInstalar");
            await travou.Task.WaitAsync(TimeSpan.FromSeconds(10));
            AuxiliarDeInterface.Assentar();

            var texto = dialogo.Achar<TextBlock>("TextoDoAndamento").Text!;
            Assert.Matches(@"^Baixando… (39|40|41|42)%$", texto);
            var percentual = double.Parse(texto.Replace("Baixando… ", string.Empty, StringComparison.Ordinal).Replace("%", string.Empty, StringComparison.Ordinal), CultureInfo.InvariantCulture);
            var barra = dialogo.Achar<ProgressBar>("BarraDoDownload");
            Assert.Equal(percentual, barra.Value);
            Assert.False(barra.IsIndeterminate);
            Assert.True(dialogo.Achar<Button>("BotaoCancelarDownload").IsEffectivelyVisible);
            Assert.False(dialogo.Achar<Button>("BotaoBaixarEInstalar").IsEffectivelyVisible);
            Assert.False(dialogo.Achar<Button>("BotaoAgoraNao").IsEffectivelyVisible);

            Clicar(dialogo, "BotaoCancelarDownload");
            await tarefa.WaitAsync(TimeSpan.FromSeconds(10));
            AuxiliarDeInterface.Assentar();

            Assert.Equal(FaseDaAtualizacao.Disponivel, ambiente.Atualizacao.Estado.Fase);
            Assert.True(dialogo.Achar<Button>("BotaoBaixarEInstalar").IsEffectivelyVisible);
            Assert.False(dialogo.Achar<StackPanel>("BlocoDoAndamento").IsEffectivelyVisible);
            Assert.False(Directory.Exists(ambiente.PastaDasAtualizacoes) && Directory.GetFiles(ambiente.PastaDasAtualizacoes).Length > 0);
            Assert.False(fechou);
            Assert.Empty(ambiente.ExecutorDoInstalador.Abertos);

            dialogo.Close();
            janela.Close();
        });
    }

    [Fact]
    public async Task Fechar_o_dialogo_no_meio_do_download_cancela_o_download()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var travou = DownloadQueTrava(ambiente, bytesEntregues: 1_000_000);
            var janela = await AbrirComVersaoNovaAsync(ambiente, tamanho: TamanhoInformado);
            var dialogo = AbrirDialogo(janela);

            var tarefa = ClicarAsync(dialogo, "BotaoBaixarEInstalar");
            await travou.Task.WaitAsync(TimeSpan.FromSeconds(10));
            dialogo.Close();
            await tarefa.WaitAsync(TimeSpan.FromSeconds(10));
            AuxiliarDeInterface.Assentar();

            Assert.Equal(FaseDaAtualizacao.Disponivel, ambiente.Atualizacao.Estado.Fase);
            Assert.False(Directory.Exists(ambiente.PastaDasAtualizacoes) && Directory.GetFiles(ambiente.PastaDasAtualizacoes).Length > 0);

            janela.Close();
        });
    }

    [Fact]
    public async Task Hash_divergente_mostra_a_falha_com_Tentar_de_novo_e_tentar_de_novo_conclui()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = await AbrirComVersaoNovaAsync(ambiente, sha256: new string('d', 64));
            var dialogo = AbrirDialogo(janela);

            await ClicarAsync(dialogo, "BotaoBaixarEInstalar");
            AuxiliarDeInterface.Assentar();

            var mensagem = dialogo.Achar<TextBlock>("MensagemDeFalhaDaAtualizacao");
            Assert.True(mensagem.IsEffectivelyVisible);
            Assert.Equal("O arquivo baixado não confere com o publicado (SHA-256). Ele foi descartado.", mensagem.Text);
            Assert.True(dialogo.Achar<Button>("BotaoTentarDeNovo").IsEffectivelyVisible);
            Assert.False(dialogo.Achar<Button>("BotaoBaixarEInstalar").IsEffectivelyVisible);
            Assert.True(dialogo.Achar<Button>("BotaoAgoraNao").IsEffectivelyVisible);
            Assert.Empty(ambiente.ExecutorDoInstalador.Abertos);
            Assert.True(janela.Achar<Border>("FaixaDeAtualizacao").IsEffectivelyVisible, "a faixa continua para tentar de novo");
            Assert.False(dialogo.Achar<StackPanel>("BlocoDoAndamento").IsEffectivelyVisible);
            Assert.Equal("BotaoTentarDeNovo", (TopLevelDe(dialogo).FocusManager!.GetFocusedElement() as Control)?.Name);

            // O servidor corrige o hash; "Tentar de novo" baixa de novo e abre o instalador.
            Publicar(ambiente);
            await ambiente.Atualizacao.VerificarAsync();
            await ClicarAsync(dialogo, "BotaoTentarDeNovo");
            AuxiliarDeInterface.Assentar();

            Assert.Single(ambiente.ExecutorDoInstalador.Abertos);
            Assert.False(mensagem.IsEffectivelyVisible);

            dialogo.Close();
            janela.Close();
        });
    }

    [Fact]
    public async Task Permissao_do_windows_recusada_mostra_o_texto_certo_e_o_app_nao_fecha()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = await AbrirComVersaoNovaAsync(ambiente);
            var dialogo = AbrirDialogo(janela);
            ambiente.ExecutorDoInstalador.Lancar = new Win32Exception(1223);
            var fechou = false;
            janela.ViewModelDaJanela.Atualizacao.FecharAplicativo += () => fechou = true;

            await ClicarAsync(dialogo, "BotaoBaixarEInstalar");
            AuxiliarDeInterface.Assentar();

            Assert.Equal("A permissão do Windows foi recusada. A atualização não foi feita.", dialogo.Achar<TextBlock>("MensagemDeFalhaDaAtualizacao").Text);
            Assert.True(dialogo.Achar<Button>("BotaoTentarDeNovo").IsEffectivelyVisible);
            Assert.False(fechou);

            dialogo.Close();
            janela.Close();
        });
    }

    [Fact]
    public async Task Durante_um_envio_de_pedidos_a_atualizacao_fica_bloqueada_na_faixa_e_no_dialogo_e_libera_depois()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            Publicar(ambiente);
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            await ambiente.Atualizacao.VerificarAsync();
            EnvioTestes.FecharNaFila(ambiente);
            var dentro = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var liberar = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ambiente.Nucleo.Manipulador.Responder("POST", "/api/mobile/v1/pedidos-venda", async (_, _) =>
            {
                dentro.TrySetResult();
                await liberar.Task;

                return ManipuladorSimulado.Resposta(HttpStatusCode.Created, "{\"data\":{\"id\":501,\"status\":\"montado\",\"vtotal_nfe\":\"200.00\"}}");
            });
            ambiente.Monitor.RegistrarResultado(alcancou: true);
            await dentro.Task.WaitAsync(TimeSpan.FromSeconds(10));
            AuxiliarDeInterface.Assentar();

            Assert.True(inicial.Envio.EmAndamento);
            Assert.False(janela.Achar<Button>("BotaoAtualizar").IsEffectivelyEnabled);
            Assert.True(janela.Achar<TextBlock>("TextoDoBloqueioNaFaixa").IsEffectivelyVisible);
            Assert.Equal("Aguarde o envio dos pedidos terminar.", janela.Achar<TextBlock>("TextoDoBloqueioNaFaixa").Text);
            var dialogo = AbrirDialogo(janela);
            Assert.False(dialogo.Achar<Button>("BotaoBaixarEInstalar").IsEffectivelyEnabled);
            Assert.Equal("Aguarde o envio dos pedidos terminar.", dialogo.Achar<TextBlock>("MotivoDoBloqueioNoDialogo").Text);
            await ambiente.Atualizacao.BaixarEInstalarAsync();
            Assert.Empty(ambiente.ExecutorDoInstalador.Abertos);

            liberar.SetResult();
            await ambiente.AguardarCiclosAsync();
            AuxiliarDeInterface.Assentar();

            Assert.True(janela.Achar<Button>("BotaoAtualizar").IsEffectivelyEnabled);
            Assert.True(dialogo.Achar<Button>("BotaoBaixarEInstalar").IsEffectivelyEnabled);
            Assert.False(janela.Achar<TextBlock>("TextoDoBloqueioNaFaixa").IsEffectivelyVisible);

            dialogo.Close();
            janela.Close();
        });
    }

    [Fact]
    public async Task O_sobre_mostra_o_estado_e_Verificar_atualizacoes_diz_o_resultado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await CadastrosTestes.AbrirComDadosAsync(ambiente);
            var sobre = new JanelaSobre(janela.ViewModelDaJanela.Atualizacao);
            sobre.Show();
            AuxiliarDeInterface.Assentar();

            Assert.True(sobre.Achar<Border>("BlocoDeAtualizacao").IsEffectivelyVisible);
            Assert.Equal("Você está na versão 0.8.0", sobre.Achar<TextBlock>("TextoDoEstadoDaAtualizacao").Text);
            Assert.False(sobre.Achar<TextBlock>("TextoDoResultadoDaVerificacao").IsEffectivelyVisible);
            Assert.False(sobre.Achar<Button>("BotaoAtualizarNoSobre").IsEffectivelyVisible);

            // O servidor ainda não tem o endpoint (404): nada de erro cru, só o aviso de que não deu.
            await ClicarAsync(sobre, "BotaoVerificarAtualizacoes");
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Não foi possível verificar agora. Tente de novo mais tarde.", sobre.Achar<TextBlock>("TextoDoResultadoDaVerificacao").Text);

            Publicar(ambiente, "0.8.0");
            await ClicarAsync(sobre, "BotaoVerificarAtualizacoes");
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Você está usando a versão mais recente.", sobre.Achar<TextBlock>("TextoDoResultadoDaVerificacao").Text);
            Assert.Equal("Você está na versão 0.8.0", sobre.Achar<TextBlock>("TextoDoEstadoDaAtualizacao").Text);

            Publicar(ambiente, "0.9.0");
            await ClicarAsync(sobre, "BotaoVerificarAtualizacoes");
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Nova versão 0.9.0 disponível", sobre.Achar<TextBlock>("TextoDoEstadoDaAtualizacao").Text);
            Assert.Equal("Nova versão 0.9.0 disponível.", sobre.Achar<TextBlock>("TextoDoResultadoDaVerificacao").Text);
            Assert.True(sobre.Achar<Button>("BotaoAtualizarNoSobre").IsEffectivelyVisible);
            Assert.True(janela.Achar<Border>("FaixaDeAtualizacao").IsEffectivelyVisible);

            sobre.Close();
            janela.Close();
        });
    }

    [Fact]
    public async Task O_sobre_sem_sessao_pede_para_entrar_e_nao_consulta()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            Publicar(ambiente);
            var janela = ambiente.Abrir();
            var sobre = new JanelaSobre(janela.ViewModelDaJanela.Atualizacao);
            sobre.Show();
            AuxiliarDeInterface.Assentar();

            await ClicarAsync(sobre, "BotaoVerificarAtualizacoes");
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Entre na sua conta para verificar se há versão nova.", sobre.Achar<TextBlock>("TextoDoResultadoDaVerificacao").Text);
            Assert.Equal(0, ambiente.Nucleo.Manipulador.Quantidade("GET", RotaDaVersao));

            sobre.Close();
            janela.Close();
        });
    }

    [Fact]
    public async Task O_sobre_sem_o_servico_de_atualizacao_esconde_o_bloco()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            var sobre = new JanelaSobre();
            sobre.Show();
            AuxiliarDeInterface.Assentar();

            Assert.False(sobre.Achar<Border>("BlocoDeAtualizacao").IsEffectivelyVisible);

            sobre.Close();
        });
    }

    [Fact]
    public async Task O_botao_Sobre_do_rodape_entrega_o_view_model_da_atualizacao()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = ambiente.Abrir();

            await ((IAsyncRelayCommand)janela.ViewModelDaJanela.MostrarSobreCommand).ExecuteAsync(null);

            Assert.Equal(1, ambiente.Dialogos.AberturasDoSobre);
            Assert.NotNull(janela.ViewModelDaJanela.Atualizacao);

            janela.Close();
        });
    }

    [Fact]
    public async Task Ao_abrir_o_app_com_sessao_o_servico_e_iniciado_e_a_verificacao_de_6_horas_fica_armada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            Publicar(ambiente);
            var (janela, _) = await CadastrosTestes.AbrirComDadosAsync(ambiente);
            await ambiente.Atualizacao.VerificarAsync();
            AuxiliarDeInterface.Assentar();

            Assert.Equal(TimeSpan.FromHours(6), ambiente.AgendadorDaAtualizacao.Intervalo);
            Assert.True(ambiente.AgendadorDaAtualizacao.Ativo);
            Assert.Equal("0.9.0", ambiente.Atualizacao.VersaoDisponivel!.Versao);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sem_sessao_ao_abrir_o_app_nao_consulta_e_depois_do_login_a_faixa_aparece()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            Publicar(ambiente);
            ambiente.Nucleo.ConfigurarLoginNormal();
            var janela = ambiente.Abrir();
            await janela.ViewModelDaJanela.IniciarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal(0, ambiente.Nucleo.Manipulador.Quantidade("GET", RotaDaVersao));
            Assert.False(janela.Achar<Border>("FaixaDeAtualizacao").IsEffectivelyVisible);

            await ambiente.Nucleo.EntrarComoAnaAsync();
            var limite = DateTime.UtcNow.AddSeconds(10);
            while (!ambiente.Atualizacao.DeveAvisar && DateTime.UtcNow < limite)
            {
                await Task.Delay(20);
                AuxiliarDeInterface.Assentar();
            }

            Assert.True(janela.Achar<Border>("FaixaDeAtualizacao").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public void O_tamanho_e_formatado_em_portugues()
    {
        Assert.Equal("512 bytes", AtualizacaoViewModel.FormatarTamanho(512));
        Assert.Equal("391 KB", AtualizacaoViewModel.FormatarTamanho(400_000));
        Assert.Equal("68,2 MB", AtualizacaoViewModel.FormatarTamanho(TamanhoInformado));
        Assert.Equal("1,5 GB", AtualizacaoViewModel.FormatarTamanho(1_610_612_736));
    }

    [Fact]
    public void Nenhum_texto_da_atualizacao_tem_travessao()
    {
        var textos = Enum.GetValues<MotivoDaFalhaNaAtualizacao>().Select(TextosDaAtualizacao.Para)
            .Append(TextosDaAtualizacao.VersaoMaisRecente).Append(TextosDaAtualizacao.NaoFoiPossivelVerificar).Append(TextosDaAtualizacao.EntreParaVerificar);
        foreach (var texto in textos)
        {
            Assert.False(texto.Contains('—', StringComparison.Ordinal));
            Assert.False(texto.Contains('–', StringComparison.Ordinal));
        }
    }
}
