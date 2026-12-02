using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Atualizacao;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>O que o download recebeu: o endereço pedido e se levou <c>Authorization</c>.</summary>
internal sealed record RequisicaoDeDownload(Uri Endereco, bool LevouAuthorization);

/// <summary>O servidor de arquivos simulado do download (o Spaces): responde pelo endereço e registra cada requisição.</summary>
internal sealed class ManipuladorDeDownload : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _resposta;

    public ManipuladorDeDownload(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> resposta) => _resposta = resposta;

    public List<RequisicaoDeDownload> Requisicoes { get; } = [];

    /// <summary>Responde 200 com o conteúdo (e o <c>Content-Length</c>, se pedido).</summary>
    public static ManipuladorDeDownload ComArquivo(byte[] conteudo, bool comComprimento = true) =>
        new((_, _) => Task.FromResult(Arquivo(conteudo, comComprimento)));

    public static HttpResponseMessage Arquivo(byte[] conteudo, bool comComprimento = true)
    {
        var resposta = new HttpResponseMessage(HttpStatusCode.OK);
        if (comComprimento)
        {
            resposta.Content = new ByteArrayContent(conteudo);
        }
        else
        {
            // StreamContent sem comprimento conhecido.
            resposta.Content = new StreamContent(new FluxoSemComprimento(conteudo));
        }

        return resposta;
    }

    public static HttpResponseMessage Redirecionamento(string destino)
    {
        var resposta = new HttpResponseMessage(HttpStatusCode.Found);
        resposta.Headers.Location = new Uri(destino, UriKind.RelativeOrAbsolute);

        return resposta;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (Requisicoes)
        {
            Requisicoes.Add(new RequisicaoDeDownload(request.RequestUri!, request.Headers.Authorization is not null || request.Headers.Contains("Authorization")));
        }

        return await _resposta(request, cancellationToken);
    }

    /// <summary>Um fluxo que não sabe o próprio comprimento (a resposta não traz <c>Content-Length</c>).</summary>
    private sealed class FluxoSemComprimento(byte[] conteudo) : Stream
    {
        private readonly MemoryStream _interno = new(conteudo);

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

        public override int Read(byte[] buffer, int offset, int count) => _interno.Read(buffer, offset, count);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

/// <summary>Um fluxo que entrega alguns bytes (zeros, gerados na hora) e depois trava até o cancelamento (para testar "Cancelar" e o progresso no meio do download).</summary>
internal sealed class FluxoQueTrava(long bytesAEntregar, TaskCompletionSource travou) : Stream
{
    private long _entregues;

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

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_entregues < bytesAEntregar)
        {
            var quantos = (int)Math.Min(buffer.Length, bytesAEntregar - _entregues);
            buffer.Span[..quantos].Clear();
            _entregues += quantos;

            return quantos;
        }

        travou.TrySetResult();
        await Task.Delay(Timeout.Infinite, cancellationToken);

        return 0;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>O executor falso: registra o que foi aberto e pode lançar a exceção que o teste combinar.</summary>
internal sealed class ExecutorFalso : IExecutorDoInstalador
{
    public List<string> Abertos { get; } = [];

    /// <summary>O SHA-256 que o serviço passou em cada abertura, na mesma ordem de <see cref="Abertos"/>.</summary>
    public List<string> HashesRecebidos { get; } = [];

    public Exception? Lancar { get; set; }

    public void Executar(string caminhoDoInstalador, string sha256Esperado)
    {
        if (Lancar is not null)
        {
            throw Lancar;
        }

        Abertos.Add(caminhoDoInstalador);
        HashesRecebidos.Add(sha256Esperado);
    }
}

/// <summary>Um <see cref="IProgress{T}"/> síncrono (o <c>Progress&lt;T&gt;</c> do .NET posta no contexto e atrasa).</summary>
internal sealed class ProgressoSincronoDeTeste : IProgress<double>
{
    public List<double> Valores { get; } = [];

    public void Report(double value)
    {
        lock (Valores)
        {
            Valores.Add(value);
        }
    }
}

/// <summary>Tudo ligado como no app, com a API simulada, o servidor de arquivos simulado, o executor falso e o agendador falso.</summary>
internal sealed class AmbienteDeAtualizacao : IDisposable
{
    public const string VersaoInstalada = "0.8.0";
    public const string EnderecoDoInstalador = "https://downloads.demonstracao.test/opusdom-desktop/0.9.0/instalador.exe";

    private readonly PastaTemporaria _pasta = new();
    private readonly HttpClient _httpDoDownload;

    private AmbienteDeAtualizacao(string versaoInstalada)
    {
        Nucleo = new Ambiente();
        Conteudo = ConteudoFicticio(200_000);
        Download = new ManipuladorDeDownload((_, _) => Task.FromResult(ManipuladorDeDownload.Arquivo(Conteudo)));
        _httpDoDownload = new HttpClient(Download, disposeHandler: false);
        PastaDeAtualizacoes = Path.Combine(_pasta.Caminho, "atualizacoes");
        Baixador = new BaixadorDoInstalador(_httpDoDownload, PastaDeAtualizacoes);
        Consulta = new ConsultaDeVersao(Nucleo.Api);
        Servico = new ServicoDeAtualizacao(Consulta, Baixador, Executor, Nucleo.Sessao, Agendador, () => EnvioEmAndamento, versaoInstalada);
    }

    public Ambiente Nucleo { get; }

    public byte[] Conteudo { get; set; }

    public ManipuladorDeDownload Download { get; }

    public string PastaDeAtualizacoes { get; }

    public BaixadorDoInstalador Baixador { get; }

    public ConsultaDeVersao Consulta { get; }

    public ExecutorFalso Executor { get; } = new();

    public AgendadorFalso Agendador { get; } = new();

    public ServicoDeAtualizacao Servico { get; }

    public bool EnvioEmAndamento { get; set; }

    /// <summary>Cria o ambiente com a Ana Souza em sessão (ou sem sessão alguma).</summary>
    public static async Task<AmbienteDeAtualizacao> CriarAsync(string versaoInstalada = VersaoInstalada, bool comSessao = true)
    {
        var ambiente = new AmbienteDeAtualizacao(versaoInstalada);
        ambiente.Nucleo.ConfigurarLoginNormal();
        if (comSessao)
        {
            await ambiente.Nucleo.EntrarComoAnaAsync();
        }

        return ambiente;
    }

    /// <summary>Bytes fictícios e determinísticos (não é um instalador de verdade).</summary>
    public static byte[] ConteudoFicticio(int tamanho)
    {
        var bytes = new byte[tamanho];
        var valor = 12345u;
        for (var indice = 0; indice < bytes.Length; indice++)
        {
            valor = (valor * 1103515245u) + 12345u;
            bytes[indice] = (byte)(valor >> 16);
        }

        return bytes;
    }

    public static string Sha256(byte[] conteudo) => Convert.ToHexString(SHA256.HashData(conteudo)).ToLowerInvariant();

    /// <summary>O JSON de <c>GET /aplicativos/atual</c>.</summary>
    public static string JsonDaVersao(string versao, byte[] conteudo, string notas = "Pedido em abas e cadastro de cliente na pesquisa.", string? url = null, string? sha256 = null, long? tamanho = null) =>
        "{\"data\":{\"aplicativo\":\"opusdom-desktop\",\"plataforma\":\"windows\","
        + $"\"versao\":\"{versao}\",\"sha256\":\"{sha256 ?? Sha256(conteudo)}\",\"tamanho\":{tamanho ?? conteudo.Length},"
        + $"\"notas\":\"{notas}\",\"publicada_em\":\"2026-12-02T12:00:00+00:00\",\"url\":\"{url ?? EnderecoDoInstalador}\"}}}}";

    /// <summary>Faz o servidor publicar a versão (e o arquivo, o <see cref="Conteudo"/>).</summary>
    public void Publicar(string versao, string notas = "Pedido em abas e cadastro de cliente na pesquisa.") =>
        Nucleo.Manipulador.Responder("GET", "/api/mobile/v1/aplicativos/atual", HttpStatusCode.OK, JsonDaVersao(versao, Conteudo, notas));

    public InformacaoDaVersao Informacao(string versao = "0.9.0") =>
        new(versao, Sha256(Conteudo), Conteudo.Length, "Notas de teste.", new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero), EnderecoDoInstalador);

    public string[] ArquivosBaixados() => Directory.Exists(PastaDeAtualizacoes) ? Directory.GetFiles(PastaDeAtualizacoes) : [];

    public void Dispose()
    {
        Servico.Dispose();
        _httpDoDownload.Dispose();
        Nucleo.Dispose();
        _pasta.Dispose();
    }
}
