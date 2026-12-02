using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Opusdom.Desktop.Core.Atualizacao;

/// <summary>
/// Baixa o instalador da versão nova para <c>&lt;pasta de dados&gt;\atualizacoes\opusdom-desktop-&lt;versão&gt;-instalador.exe.parcial</c>, confere o tamanho
/// e o SHA-256 e só então o renomeia para <c>.exe</c>. Regras de segurança: só <c>https</c> (inclusive nos redirecionamentos, seguidos aqui, um a um); o
/// token da sessão <b>nunca</b> vai a esta requisição (o <see cref="HttpClient"/> é outro e não pode ter <c>Authorization</c>); o nome do arquivo sai
/// <b>só</b> da versão validada como SemVer, nunca de texto do servidor; erro, hash ou tamanho divergente, ou cancelamento apagam o <c>.parcial</c> e o
/// <c>.exe</c>; e há um teto de tamanho mesmo que o servidor declare mais. Falha vira <see cref="FalhaNaAtualizacaoException"/> com texto fixo.
/// </summary>
public sealed class BaixadorDoInstalador
{
    /// <summary>O tamanho máximo aceito para o instalador (500 MB).</summary>
    public const long TetoDeBytes = 500L * 1024 * 1024;

    /// <summary>Quantos redirecionamentos seguidos são aceitos.</summary>
    public const int MaximoDeRedirecionamentos = 5;

    /// <summary>O nome da pasta, dentro da pasta de dados do app.</summary>
    public const string NomeDaPasta = "atualizacoes";

    /// <summary>O tempo máximo de um download inteiro.</summary>
    public static readonly TimeSpan TempoLimiteDoDownload = TimeSpan.FromMinutes(30);

    private const string PrefixoDoArquivo = "opusdom-desktop-";
    private const string SufixoDoArquivo = "-instalador.exe";
    private const string SufixoDoParcial = ".parcial";
    private const int TamanhoDoBloco = 81920;

    private readonly HttpClient _http;
    private readonly string _pasta;
    private readonly long _teto;

    /// <summary>Cria o baixador.</summary>
    /// <param name="http">O cliente HTTP do download (nos testes, com um manipulador falso). Não pode ter <c>Authorization</c> padrão.</param>
    /// <param name="pastaDeAtualizacoes">A pasta onde o instalador é gravado (criada se não existir).</param>
    /// <param name="tetoDeBytes">O tamanho máximo aceito (os testes usam um menor).</param>
    public BaixadorDoInstalador(HttpClient http, string pastaDeAtualizacoes, long tetoDeBytes = TetoDeBytes)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentException.ThrowIfNullOrWhiteSpace(pastaDeAtualizacoes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tetoDeBytes);

        if (http.DefaultRequestHeaders.Authorization is not null)
        {
            throw new ArgumentException("O cliente do download não pode carregar o token da sessão.", nameof(http));
        }

        _http = http;
        _pasta = Path.GetFullPath(pastaDeAtualizacoes);
        _teto = tetoDeBytes;
    }

    /// <summary>A pasta padrão: <c>%LOCALAPPDATA%\OpusDomDesktop\atualizacoes</c>.</summary>
    /// <returns>O caminho.</returns>
    public static string PastaPadrao() => Path.Combine(PastasDoApp.PastaDeDados(), NomeDaPasta);

    /// <summary>Cria o <see cref="HttpClient"/> do download: sem redirecionamento automático (o baixador segue e confere cada salto) e sem tempo limite próprio.</summary>
    /// <returns>O cliente, que quem chama descarta.</returns>
    public static HttpClient CriarHttpClient() =>
        new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(30) }, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

    /// <summary>A pasta onde o instalador é gravado.</summary>
    public string Pasta => _pasta;

    /// <summary>Apaga os instaladores (e <c>.parcial</c>) de downloads anteriores. O que está em uso (o instalador ainda rodando) fica e sai na próxima.</summary>
    public void LimparAntigos()
    {
        if (!Directory.Exists(_pasta))
        {
            return;
        }

        foreach (var padrao in new[] { PrefixoDoArquivo + "*" + SufixoDoArquivo, PrefixoDoArquivo + "*" + SufixoDoArquivo + SufixoDoParcial })
        {
            string[] arquivos;
            try
            {
                arquivos = Directory.GetFiles(_pasta, padrao);
            }
            catch (Exception excecao) when (excecao is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var arquivo in arquivos)
            {
                ApagarSemFalhar(arquivo);
            }
        }
    }

    /// <summary>Baixa, confere e deixa o instalador pronto para executar.</summary>
    /// <param name="informacao">A versão publicada (a consulta já validou, mas aqui se confere de novo).</param>
    /// <param name="progresso">Recebe a fração baixada, de 0 a 1 (chega a 1 no fim do download).</param>
    /// <param name="aoConferir">Chamado quando o download terminou e a conferência (tamanho e SHA-256) vai começar.</param>
    /// <param name="cancelamento">Cancelamento do usuário: apaga o que foi baixado e lança <see cref="OperationCanceledException"/>.</param>
    /// <returns>O caminho do <c>.exe</c> conferido.</returns>
    /// <exception cref="FalhaNaAtualizacaoException">O download falhou ou o arquivo não passou na conferência.</exception>
    public async Task<string> BaixarAsync(InformacaoDaVersao informacao, IProgress<double>? progresso = null, Action? aoConferir = null, CancellationToken cancelamento = default)
    {
        ArgumentNullException.ThrowIfNull(informacao);

        // O nome do arquivo vem só da versão que passou pelo SemVer (letras, dígitos, ponto e hífen); nada do servidor entra no caminho.
        if (!VersaoSemantica.TentarLer(informacao.Versao, out var versao))
        {
            throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.DownloadInseguro);
        }

        if (!Uri.TryCreate(informacao.Url, UriKind.Absolute, out var endereco) || endereco.Scheme != Uri.UriSchemeHttps)
        {
            throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.DownloadInseguro);
        }

        if (informacao.Tamanho is { } declarado && (declarado <= 0 || declarado > _teto))
        {
            throw new FalhaNaAtualizacaoException(declarado > _teto ? MotivoDaFalhaNaAtualizacao.ArquivoGrandeDemais : MotivoDaFalhaNaAtualizacao.TamanhoDivergente);
        }

        var nomeFinal = PrefixoDoArquivo + versao + SufixoDoArquivo;
        var caminhoFinal = Path.GetFullPath(Path.Combine(_pasta, nomeFinal));
        var caminhoParcial = caminhoFinal + SufixoDoParcial;
        if (!string.Equals(Path.GetDirectoryName(caminhoFinal), _pasta.TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal))
        {
            throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.DownloadInseguro);
        }

        try
        {
            Directory.CreateDirectory(_pasta);
            ApagarSemFalhar(caminhoParcial);
            ApagarSemFalhar(caminhoFinal);
        }
        catch (Exception excecao) when (excecao is IOException or UnauthorizedAccessException)
        {
            throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.NaoAbriu);
        }

        try
        {
            using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancelamento);
            limite.CancelAfter(TempoLimiteDoDownload);

            await BaixarParaOParcialAsync(informacao, endereco, caminhoParcial, progresso, aoConferir, limite.Token, cancelamento).ConfigureAwait(false);
            File.Move(caminhoParcial, caminhoFinal, overwrite: true);

            return caminhoFinal;
        }
        catch (Exception) when (cancelamento.IsCancellationRequested)
        {
            // O usuário cancelou: qualquer falha que a rede lance ao ser interrompida conta como cancelamento.
            ApagarSemFalhar(caminhoParcial);
            ApagarSemFalhar(caminhoFinal);
            cancelamento.ThrowIfCancellationRequested();

            throw;
        }
        catch (FalhaNaAtualizacaoException)
        {
            ApagarSemFalhar(caminhoParcial);
            ApagarSemFalhar(caminhoFinal);

            throw;
        }
        catch (Exception excecao)
        {
            ApagarSemFalhar(caminhoParcial);
            ApagarSemFalhar(caminhoFinal);

            // Nenhuma exceção crua sobe: o texto dela pode ter caminho de pasta do usuário ou a URL.
            throw new FalhaNaAtualizacaoException(Classificar(excecao));
        }
    }

    /// <summary>Apaga um instalador já baixado (por exemplo, depois de o usuário recusar a permissão). Só mexe em arquivo desta pasta.</summary>
    /// <param name="caminho">O caminho devolvido por <see cref="BaixarAsync"/>.</param>
    public void Descartar(string caminho)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caminho);

        var completo = Path.GetFullPath(caminho);
        if (string.Equals(Path.GetDirectoryName(completo), _pasta.TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal))
        {
            ApagarSemFalhar(completo);
        }
    }

    /// <inheritdoc />
    public override string ToString() => nameof(BaixadorDoInstalador);

    private async Task BaixarParaOParcialAsync(
        InformacaoDaVersao informacao,
        Uri endereco,
        string caminhoParcial,
        IProgress<double>? progresso,
        Action? aoConferir,
        CancellationToken limite,
        CancellationToken cancelamentoDoUsuario)
    {
        using var resposta = await AbrirAsync(endereco, limite).ConfigureAwait(false);
        if (!resposta.IsSuccessStatusCode)
        {
            throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.RespostaRecusada);
        }

        var esperado = informacao.Tamanho;
        var anunciado = resposta.Content.Headers.ContentLength;
        if (anunciado is { } comprimento)
        {
            if (comprimento > _teto)
            {
                throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.ArquivoGrandeDemais);
            }

            if (esperado is { } igual && comprimento != igual)
            {
                throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.TamanhoDivergente);
            }
        }

        var total = esperado ?? anunciado;
        var maximo = esperado ?? _teto;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long baixados = 0;
        var ultimoRelatado = -1d;

        progresso?.Report(0d);
        await using (var origem = await LerFluxoAsync(resposta, limite).ConfigureAwait(false))
        await using (var destino = AbrirDestino(caminhoParcial))
        {
            var bloco = new byte[TamanhoDoBloco];
            while (true)
            {
                int lidos;
                try
                {
                    lidos = await origem.ReadAsync(bloco, limite).ConfigureAwait(false);
                }
                catch (Exception excecao) when (excecao is HttpRequestException or IOException)
                {
                    throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.SemRede);
                }

                if (lidos == 0)
                {
                    break;
                }

                baixados += lidos;
                if (baixados > maximo)
                {
                    throw new FalhaNaAtualizacaoException(esperado is null ? MotivoDaFalhaNaAtualizacao.ArquivoGrandeDemais : MotivoDaFalhaNaAtualizacao.TamanhoDivergente);
                }

                hash.AppendData(bloco, 0, lidos);
                try
                {
                    await destino.WriteAsync(bloco.AsMemory(0, lidos), limite).ConfigureAwait(false);
                }
                catch (IOException excecao)
                {
                    throw new FalhaNaAtualizacaoException(EhDiscoCheio(excecao) ? MotivoDaFalhaNaAtualizacao.DiscoCheio : MotivoDaFalhaNaAtualizacao.NaoAbriu);
                }

                if (total is { } denominador && denominador > 0)
                {
                    var fracao = Math.Min(1d, (double)baixados / denominador);
                    if (fracao - ultimoRelatado >= 0.005d)
                    {
                        ultimoRelatado = fracao;
                        progresso?.Report(fracao);
                    }
                }
            }

            try
            {
                await destino.FlushAsync(limite).ConfigureAwait(false);
            }
            catch (IOException excecao)
            {
                throw new FalhaNaAtualizacaoException(EhDiscoCheio(excecao) ? MotivoDaFalhaNaAtualizacao.DiscoCheio : MotivoDaFalhaNaAtualizacao.NaoAbriu);
            }
        }

        limite.ThrowIfCancellationRequested();
        cancelamentoDoUsuario.ThrowIfCancellationRequested();
        progresso?.Report(1d);
        aoConferir?.Invoke();

        if (esperado is { } tamanhoEsperado && baixados != tamanhoEsperado)
        {
            throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.TamanhoDivergente);
        }

        var calculado = Convert.ToHexString(hash.GetHashAndReset());
        if (!string.Equals(calculado, informacao.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.HashDivergente);
        }
    }

    /// <summary>Faz a requisição e segue os redirecionamentos um a um, recusando qualquer salto fora de <c>https</c>. Nunca leva <c>Authorization</c>.</summary>
    private async Task<HttpResponseMessage> AbrirAsync(Uri inicial, CancellationToken limite)
    {
        var atual = inicial;
        for (var salto = 0; salto <= MaximoDeRedirecionamentos; salto++)
        {
            using var requisicao = new HttpRequestMessage(HttpMethod.Get, atual);
            requisicao.Headers.UserAgent.ParseAdd("OpusDomDesktop/" + VersaoDoApp.Atual);

            HttpResponseMessage resposta;
            try
            {
                resposta = await _http.SendAsync(requisicao, HttpCompletionOption.ResponseHeadersRead, limite).ConfigureAwait(false);
            }
            catch (Exception excecao) when (excecao is HttpRequestException or IOException)
            {
                throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.SemRede);
            }

            if (!EhRedirecionamento(resposta.StatusCode))
            {
                return resposta;
            }

            var destino = resposta.Headers.Location;
            resposta.Dispose();
            if (destino is null)
            {
                throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.RespostaRecusada);
            }

            var proximo = destino.IsAbsoluteUri ? destino : new Uri(atual, destino);
            if (proximo.Scheme != Uri.UriSchemeHttps)
            {
                throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.DownloadInseguro);
            }

            atual = proximo;
        }

        throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.RespostaRecusada);
    }

    private static async Task<Stream> LerFluxoAsync(HttpResponseMessage resposta, CancellationToken limite)
    {
        try
        {
            return await resposta.Content.ReadAsStreamAsync(limite).ConfigureAwait(false);
        }
        catch (Exception excecao) when (excecao is HttpRequestException or IOException)
        {
            throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.SemRede);
        }
    }

    private static FileStream AbrirDestino(string caminho)
    {
        try
        {
            return new FileStream(caminho, FileMode.Create, FileAccess.Write, FileShare.None, TamanhoDoBloco, useAsync: true);
        }
        catch (IOException excecao)
        {
            throw new FalhaNaAtualizacaoException(EhDiscoCheio(excecao) ? MotivoDaFalhaNaAtualizacao.DiscoCheio : MotivoDaFalhaNaAtualizacao.NaoAbriu);
        }
        catch (UnauthorizedAccessException)
        {
            throw new FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao.NaoAbriu);
        }
    }

    private static bool EhRedirecionamento(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    /// <summary>ERROR_DISK_FULL (112) e ERROR_HANDLE_DISK_FULL (39), no código baixo do HResult do Windows.</summary>
    private static bool EhDiscoCheio(IOException excecao) => (excecao.HResult & 0xFFFF) is 112 or 39;

    private static MotivoDaFalhaNaAtualizacao Classificar(Exception excecao) => excecao switch
    {
        OperationCanceledException => MotivoDaFalhaNaAtualizacao.SemRede,
        HttpRequestException => MotivoDaFalhaNaAtualizacao.SemRede,
        IOException io when EhDiscoCheio(io) => MotivoDaFalhaNaAtualizacao.DiscoCheio,
        IOException => MotivoDaFalhaNaAtualizacao.SemRede,
        _ => MotivoDaFalhaNaAtualizacao.DownloadInseguro,
    };

    private static void ApagarSemFalhar(string caminho)
    {
        try
        {
            File.Delete(caminho);
        }
        catch (Exception excecao) when (excecao is IOException or UnauthorizedAccessException)
        {
            // Em uso (o instalador ainda rodando) ou sem permissão: fica para a próxima limpeza.
        }
    }
}
