using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Atualizacao;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class BaixadorDoInstaladorTestes : IDisposable
{
    private readonly PastaTemporaria _pasta = new();

    private string Atualizacoes => Path.Combine(_pasta.Caminho, "atualizacoes");

    private BaixadorDoInstalador Criar(ManipuladorDeDownload manipulador, long teto = BaixadorDoInstalador.TetoDeBytes) =>
        new(new HttpClient(manipulador, disposeHandler: false), Atualizacoes, teto);

    private static InformacaoDaVersao Informacao(byte[] conteudo, string versao = "0.9.0", string? url = null, long? tamanho = -1, string? sha256 = null) =>
        new(versao, sha256 ?? AmbienteDeAtualizacao.Sha256(conteudo), tamanho == -1 ? conteudo.Length : tamanho, string.Empty, null, url ?? AmbienteDeAtualizacao.EnderecoDoInstalador);

    private string[] Arquivos() => Directory.Exists(Atualizacoes) ? Directory.GetFiles(Atualizacoes).Select(arquivo => Path.GetFileName(arquivo)!).Order().ToArray() : [];

    [Fact]
    public async Task Arquivo_integro_vira_o_exe_com_o_nome_montado_so_da_versao_e_o_progresso_chega_a_um()
    {
        var conteudo = AmbienteDeAtualizacao.ConteudoFicticio(300_000);
        var baixador = Criar(ManipuladorDeDownload.ComArquivo(conteudo));
        var progresso = new ProgressoSincronoDeTeste();
        var conferiu = 0;

        var caminho = await baixador.BaixarAsync(Informacao(conteudo), progresso, () => conferiu++);

        Assert.Equal(Path.Combine(Path.GetFullPath(Atualizacoes), "opusdom-desktop-0.9.0-instalador.exe"), caminho);
        Assert.Equal(conteudo, await File.ReadAllBytesAsync(caminho));
        Assert.Equal(["opusdom-desktop-0.9.0-instalador.exe"], Arquivos());
        Assert.Equal(1, conferiu);
        Assert.Equal(0d, progresso.Valores[0]);
        Assert.Equal(1d, progresso.Valores[^1]);
        Assert.Equal(progresso.Valores.Order(), progresso.Valores);
        Assert.All(progresso.Valores, valor => Assert.InRange(valor, 0d, 1d));
    }

    [Fact]
    public async Task Hash_divergente_apaga_tudo_e_falha_com_o_texto_do_sha256()
    {
        var conteudo = AmbienteDeAtualizacao.ConteudoFicticio(50_000);
        var baixador = Criar(ManipuladorDeDownload.ComArquivo(conteudo));
        var outroHash = new string('a', 64);

        var falha = await Assert.ThrowsAsync<FalhaNaAtualizacaoException>(() => baixador.BaixarAsync(Informacao(conteudo, sha256: outroHash)));

        Assert.Equal(MotivoDaFalhaNaAtualizacao.HashDivergente, falha.Motivo);
        Assert.Equal("O arquivo baixado não confere com o publicado (SHA-256). Ele foi descartado.", falha.Message);
        Assert.Empty(Arquivos());
    }

    [Fact]
    public async Task Conteudo_adulterado_com_o_mesmo_tamanho_falha_pelo_hash()
    {
        var publicado = AmbienteDeAtualizacao.ConteudoFicticio(50_000);
        var adulterado = (byte[])publicado.Clone();
        adulterado[1234] ^= 0xFF;
        var baixador = Criar(ManipuladorDeDownload.ComArquivo(adulterado));

        var falha = await Assert.ThrowsAsync<FalhaNaAtualizacaoException>(() => baixador.BaixarAsync(Informacao(publicado)));

        Assert.Equal(MotivoDaFalhaNaAtualizacao.HashDivergente, falha.Motivo);
        Assert.Empty(Arquivos());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Tamanho_divergente_falha_e_apaga_tudo(bool servidorInformaComprimento)
    {
        var conteudo = AmbienteDeAtualizacao.ConteudoFicticio(50_000);
        var baixador = Criar(ManipuladorDeDownload.ComArquivo(conteudo, servidorInformaComprimento));

        var falha = await Assert.ThrowsAsync<FalhaNaAtualizacaoException>(() => baixador.BaixarAsync(Informacao(conteudo, tamanho: conteudo.Length + 10)));

        Assert.Equal(MotivoDaFalhaNaAtualizacao.TamanhoDivergente, falha.Motivo);
        Assert.Empty(Arquivos());
    }

    [Fact]
    public async Task Mais_bytes_que_o_declarado_aborta_sem_esperar_o_fim()
    {
        var conteudo = AmbienteDeAtualizacao.ConteudoFicticio(50_000);
        var baixador = Criar(ManipuladorDeDownload.ComArquivo(conteudo, comComprimento: false));

        var falha = await Assert.ThrowsAsync<FalhaNaAtualizacaoException>(() => baixador.BaixarAsync(Informacao(conteudo, tamanho: 1_000)));

        Assert.Equal(MotivoDaFalhaNaAtualizacao.TamanhoDivergente, falha.Motivo);
        Assert.Empty(Arquivos());
    }

    [Fact]
    public async Task Endereco_http_e_recusado_sem_nem_pedir()
    {
        var conteudo = AmbienteDeAtualizacao.ConteudoFicticio(1_000);
        var manipulador = ManipuladorDeDownload.ComArquivo(conteudo);
        var baixador = Criar(manipulador);

        var falha = await Assert.ThrowsAsync<FalhaNaAtualizacaoException>(() => baixador.BaixarAsync(Informacao(conteudo, url: "http://downloads.demonstracao.test/i.exe")));

        Assert.Equal(MotivoDaFalhaNaAtualizacao.DownloadInseguro, falha.Motivo);
        Assert.Empty(manipulador.Requisicoes);
        Assert.Empty(Arquivos());
    }

    [Fact]
    public async Task Redirecionamento_para_http_e_recusado_e_nada_fica_no_disco()
    {
        var conteudo = AmbienteDeAtualizacao.ConteudoFicticio(1_000);
        var manipulador = new ManipuladorDeDownload((requisicao, _) => Task.FromResult(
            requisicao.RequestUri!.Scheme == Uri.UriSchemeHttps
                ? ManipuladorDeDownload.Redirecionamento("http://inseguro.demonstracao.test/i.exe")
                : ManipuladorDeDownload.Arquivo(conteudo)));
        var baixador = Criar(manipulador);

        var falha = await Assert.ThrowsAsync<FalhaNaAtualizacaoException>(() => baixador.BaixarAsync(Informacao(conteudo)));

        Assert.Equal(MotivoDaFalhaNaAtualizacao.DownloadInseguro, falha.Motivo);
        Assert.Single(manipulador.Requisicoes);
        Assert.Empty(Arquivos());
    }

    [Fact]
    public async Task Redirecionamento_para_outro_endereco_https_e_seguido_sem_authorization()
    {
        var conteudo = AmbienteDeAtualizacao.ConteudoFicticio(20_000);
        var manipulador = new ManipuladorDeDownload((requisicao, _) => Task.FromResult(
            requisicao.RequestUri!.Host == "downloads.demonstracao.test"
                ? ManipuladorDeDownload.Redirecionamento("https://cdn.demonstracao.test/assinado/i.exe?assinatura=SEGREDO")
                : ManipuladorDeDownload.Arquivo(conteudo)));
        var baixador = Criar(manipulador);

        var caminho = await baixador.BaixarAsync(Informacao(conteudo));

        Assert.Equal(2, manipulador.Requisicoes.Count);
        Assert.Equal("cdn.demonstracao.test", manipulador.Requisicoes[1].Endereco.Host);
        Assert.All(manipulador.Requisicoes, requisicao => Assert.False(requisicao.LevouAuthorization));
        Assert.Equal(conteudo, await File.ReadAllBytesAsync(caminho));
    }

    [Fact]
    public async Task Redirecionamentos_em_excesso_sao_recusados()
    {
        var conteudo = AmbienteDeAtualizacao.ConteudoFicticio(1_000);
        var manipulador = new ManipuladorDeDownload((_, _) => Task.FromResult(ManipuladorDeDownload.Redirecionamento("https://downloads.demonstracao.test/outra")));
        var baixador = Criar(manipulador);

        var falha = await Assert.ThrowsAsync<FalhaNaAtualizacaoException>(() => baixador.BaixarAsync(Informacao(conteudo)));

        Assert.Equal(MotivoDaFalhaNaAtualizacao.RespostaRecusada, falha.Motivo);
        Assert.Equal(BaixadorDoInstalador.MaximoDeRedirecionamentos + 1, manipulador.Requisicoes.Count);
    }

    [Fact]
    public async Task A_requisicao_de_download_nao_leva_authorization_nem_o_token_da_sessao()
    {
        using var ambiente = await AmbienteDeAtualizacao.CriarAsync();
        ambiente.Publicar("0.9.0");
        var consultado = await ambiente.Consulta.ConsultarAsync("0.8.0");
        Assert.Equal("Bearer " + Ambiente.TokenDeTeste, ambiente.Nucleo.Manipulador.Requisicoes.Last().Cabecalhos["Authorization"]);

        await ambiente.Baixador.BaixarAsync(consultado.Informacao!);

        Assert.NotEmpty(ambiente.Download.Requisicoes);
        Assert.All(ambiente.Download.Requisicoes, requisicao => Assert.False(requisicao.LevouAuthorization));
    }

    [Fact]
    public void Um_cliente_http_com_authorization_padrao_e_recusado()
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "x");

        Assert.Throws<ArgumentException>(() => new BaixadorDoInstalador(http, Atualizacoes));
    }

    [Fact]
    public async Task O_nome_do_arquivo_ignora_lixo_do_servidor()
    {
        var conteudo = AmbienteDeAtualizacao.ConteudoFicticio(10_000);
        var manipulador = new ManipuladorDeDownload((_, _) =>
        {
            var resposta = ManipuladorDeDownload.Arquivo(conteudo);
            resposta.Content.Headers.ContentDisposition = new System.Net.Http.Headers.ContentDispositionHeaderValue("attachment") { FileName = "..\\..\\evil.exe" };

            return Task.FromResult(resposta);
        });
        var baixador = Criar(manipulador);

        var caminho = await baixador.BaixarAsync(Informacao(conteudo, url: "https://downloads.demonstracao.test/..%2F..%2Fevil.exe?nome=..\\..\\evil.exe"));

        Assert.Equal("opusdom-desktop-0.9.0-instalador.exe", Path.GetFileName(caminho));
        Assert.Equal(["opusdom-desktop-0.9.0-instalador.exe"], Arquivos());
        Assert.False(File.Exists(Path.Combine(_pasta.Caminho, "evil.exe")));
    }

    [Theory]
    [InlineData("../../evil")]
    [InlineData("0.9.0/../../x")]
    [InlineData("..\\0.9.0")]
    [InlineData("0.9")]
    [InlineData("")]
    public async Task Versao_fora_do_SemVer_nem_toca_no_disco(string versao)
    {
        var conteudo = AmbienteDeAtualizacao.ConteudoFicticio(1_000);
        var manipulador = ManipuladorDeDownload.ComArquivo(conteudo);
        var baixador = Criar(manipulador);

        var falha = await Assert.ThrowsAsync<FalhaNaAtualizacaoException>(() => baixador.BaixarAsync(Informacao(conteudo, versao: versao)));

        Assert.Equal(MotivoDaFalhaNaAtualizacao.DownloadInseguro, falha.Motivo);
        Assert.Empty(manipulador.Requisicoes);
        Assert.False(Directory.Exists(Atualizacoes));
    }

    [Fact]
    public async Task Cancelar_no_meio_apaga_o_parcial_e_lanca_cancelamento()
    {
        var travou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var manipulador = new ManipuladorDeDownload((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new FluxoQueTrava(new byte[4096], travou)),
        }));
        var baixador = Criar(manipulador);
        using var cancelamento = new CancellationTokenSource();
        var informacao = new InformacaoDaVersao("0.9.0", new string('b', 64), null, string.Empty, null, AmbienteDeAtualizacao.EnderecoDoInstalador);

        var tarefa = baixador.BaixarAsync(informacao, cancelamento: cancelamento.Token);
        await travou.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains("opusdom-desktop-0.9.0-instalador.exe.parcial", Arquivos());
        await cancelamento.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tarefa);
        Assert.Empty(Arquivos());
    }

    [Fact]
    public async Task Teto_de_tamanho_vale_mesmo_que_o_servidor_declare_mais()
    {
        var conteudo = AmbienteDeAtualizacao.ConteudoFicticio(10_000);
        var baixador = Criar(ManipuladorDeDownload.ComArquivo(conteudo), teto: 5_000);

        var declaraMais = await Assert.ThrowsAsync<FalhaNaAtualizacaoException>(() => baixador.BaixarAsync(Informacao(conteudo)));
        Assert.Equal(MotivoDaFalhaNaAtualizacao.ArquivoGrandeDemais, declaraMais.Motivo);

        // Sem tamanho declarado e sem Content-Length: o teto corta no meio do fluxo.
        var semDeclarar = Criar(ManipuladorDeDownload.ComArquivo(conteudo, comComprimento: false), teto: 5_000);
        var cortado = await Assert.ThrowsAsync<FalhaNaAtualizacaoException>(() => semDeclarar.BaixarAsync(Informacao(conteudo, tamanho: null)));
        Assert.Equal(MotivoDaFalhaNaAtualizacao.ArquivoGrandeDemais, cortado.Motivo);

        Assert.Empty(Arquivos());
    }

    [Fact]
    public async Task Servidor_que_recusa_ou_cai_vira_falha_com_texto_fixo_sem_url_nem_pasta()
    {
        var conteudo = AmbienteDeAtualizacao.ConteudoFicticio(1_000);
        var recusa = Criar(new ManipuladorDeDownload((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden))));
        var semRede = Criar(new ManipuladorDeDownload((_, _) => throw new HttpRequestException("falhou em https://downloads.demonstracao.test/x?assinatura=SEGREDO " + _pasta.Caminho)));

        var recusada = await Assert.ThrowsAsync<FalhaNaAtualizacaoException>(() => recusa.BaixarAsync(Informacao(conteudo)));
        var caiu = await Assert.ThrowsAsync<FalhaNaAtualizacaoException>(() => semRede.BaixarAsync(Informacao(conteudo)));

        Assert.Equal(MotivoDaFalhaNaAtualizacao.RespostaRecusada, recusada.Motivo);
        Assert.Equal(MotivoDaFalhaNaAtualizacao.SemRede, caiu.Motivo);
        foreach (var falha in new[] { recusada, caiu })
        {
            Assert.DoesNotContain("SEGREDO", falha.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("demonstracao.test", falha.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain(_pasta.Caminho, falha.ToString(), StringComparison.Ordinal);
            Assert.Null(falha.InnerException);
        }

        Assert.Empty(Arquivos());
    }

    [Fact]
    public async Task Download_interrompido_no_meio_vira_falha_de_rede_e_nao_deixa_arquivo()
    {
        var parcial = AmbienteDeAtualizacao.ConteudoFicticio(8_000);
        var manipulador = new ManipuladorDeDownload((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new FluxoQueCai(parcial)),
        }));
        var baixador = Criar(manipulador);

        var falha = await Assert.ThrowsAsync<FalhaNaAtualizacaoException>(() => baixador.BaixarAsync(Informacao(parcial, tamanho: 100_000)));

        Assert.Equal(MotivoDaFalhaNaAtualizacao.SemRede, falha.Motivo);
        Assert.Empty(Arquivos());
    }

    [Fact]
    public void LimparAntigos_apaga_so_os_instaladores_e_parciais_de_downloads_anteriores()
    {
        Directory.CreateDirectory(Atualizacoes);
        foreach (var nome in new[] { "opusdom-desktop-0.7.0-instalador.exe", "opusdom-desktop-0.8.0-instalador.exe.parcial", "outra-coisa.txt" })
        {
            File.WriteAllText(Path.Combine(Atualizacoes, nome), "x");
        }

        Criar(ManipuladorDeDownload.ComArquivo([])).LimparAntigos();

        Assert.Equal(["outra-coisa.txt"], Arquivos());
    }

    [Fact]
    public void LimparAntigos_sem_a_pasta_nao_falha()
    {
        Criar(ManipuladorDeDownload.ComArquivo([])).LimparAntigos();

        Assert.False(Directory.Exists(Atualizacoes));
    }

    [Fact]
    public async Task Descartar_so_apaga_arquivo_da_pasta_de_atualizacoes()
    {
        var conteudo = AmbienteDeAtualizacao.ConteudoFicticio(1_000);
        var baixador = Criar(ManipuladorDeDownload.ComArquivo(conteudo));
        var caminho = await baixador.BaixarAsync(Informacao(conteudo));
        var deForaDaPasta = Path.Combine(_pasta.Caminho, "importante.txt");
        File.WriteAllText(deForaDaPasta, "x");

        baixador.Descartar(deForaDaPasta);
        Assert.True(File.Exists(deForaDaPasta));

        baixador.Descartar(caminho);
        Assert.False(File.Exists(caminho));
    }

    public void Dispose() => _pasta.Dispose();

    /// <summary>Um fluxo que entrega alguns bytes e depois quebra como uma conexão derrubada.</summary>
    private sealed class FluxoQueCai(byte[] inicio) : Stream
    {
        private int _entregues;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_entregues >= inicio.Length)
            {
                throw new IOException("A conexão foi encerrada em https://downloads.demonstracao.test/x");
            }

            var quantos = Math.Min(buffer.Length, inicio.Length - _entregues);
            inicio.AsMemory(_entregues, quantos).CopyTo(buffer);
            _entregues += quantos;

            return ValueTask.FromResult(quantos);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
