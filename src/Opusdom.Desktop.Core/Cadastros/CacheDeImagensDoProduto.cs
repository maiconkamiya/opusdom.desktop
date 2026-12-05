using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>
/// O cache das fotos dos produtos (A17): baixa o <c>imagem_url</c> do cadastro uma vez e guarda em <c>&lt;pasta de dados&gt;\imagens\{produtoId}-{hash da URL}.img</c>,
/// para a foto aparecer sem internet. O download usa um <see cref="HttpClient"/> próprio, <b>sem</b> cabeçalho de autorização (o token da sessão nunca vai ao
/// endereço das imagens), só <c>https</c>, só <c>image/*</c>, no máximo 2 MB, com tempo limite de 15 s e no máximo 4 em paralelo. Dois pedidos da mesma foto
/// ao mesmo tempo fazem um download só. Os pedidos que esperam vaga são atendidos do mais recente para o mais antigo (quem rolou a lista até aqui quer as fotos
/// que está vendo agora, não as das linhas que já saíram da tela) e quem desiste da espera (o cancelamento do chamador, quando a foto sai da tela) tira o
/// pedido da fila se mais ninguém o espera; o download que já começou termina e fica no disco. Falhou: não grava nada e só tenta de novo depois de 10 minutos (sem laço de tentativas). O endereço mudou: baixa de
/// novo e apaga o arquivo velho do produto. Nada aqui lança exceção para a interface: sem foto, devolve <c>null</c>.
/// </summary>
public sealed class CacheDeImagensDoProduto : IDisposable
{
    /// <summary>O nome da pasta das fotos, dentro da pasta de dados do app.</summary>
    public const string NomeDaPasta = "imagens";

    /// <summary>O maior tamanho aceito para uma foto, em bytes (2 MB).</summary>
    public const long TamanhoMaximo = 2L * 1024 * 1024;

    /// <summary>O tempo limite de cada download.</summary>
    public static readonly TimeSpan TempoLimite = TimeSpan.FromSeconds(15);

    /// <summary>Quanto esperar para tentar de novo uma foto que falhou.</summary>
    public static readonly TimeSpan EsperaAposFalha = TimeSpan.FromMinutes(10);

    /// <summary>Quantos downloads rodam ao mesmo tempo.</summary>
    public const int MaximoEmParalelo = 4;

    private const int MaximoDeRedirecionamentos = 3;
    private const string Extensao = ".img";

    private readonly HttpClient _http;
    private readonly bool _donoDoHttp;
    private readonly string _pasta;
    private readonly TimeProvider _relogio;
    private readonly object _trava = new();
    private readonly Dictionary<string, PedidoDeFoto> _emAndamento = new(StringComparer.Ordinal);
    private readonly List<PedidoDeFoto> _naFila = [];
    private readonly ConcurrentDictionary<string, DateTimeOffset> _falhas = new(StringComparer.Ordinal);
    private int _baixando;

    /// <summary>Cria o cache com o cliente HTTP padrão (sem autorização, sem redirecionamento automático).</summary>
    /// <param name="pasta">A pasta das fotos; <see cref="PastaDoBanco"/> dá a do app.</param>
    /// <param name="relogio">O relógio (os testes injetam um); <c>null</c> usa o do sistema.</param>
    public CacheDeImagensDoProduto(string pasta, TimeProvider? relogio = null)
        : this(CriarHttpClient(), donoDoHttp: true, pasta, relogio)
    {
    }

    /// <summary>Cria o cache sobre um manipulador HTTP próprio (os testes passam um falso).</summary>
    /// <param name="manipulador">O manipulador; nunca é descartado por este cache.</param>
    /// <param name="pasta">A pasta das fotos.</param>
    /// <param name="relogio">O relógio; <c>null</c> usa o do sistema.</param>
    public CacheDeImagensDoProduto(HttpMessageHandler manipulador, string pasta, TimeProvider? relogio = null)
        : this(CriarHttpClient(manipulador), donoDoHttp: true, pasta, relogio)
    {
    }

    private CacheDeImagensDoProduto(HttpClient http, bool donoDoHttp, string pasta, TimeProvider? relogio)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pasta);

        _http = http;
        _donoDoHttp = donoDoHttp;
        _pasta = pasta;
        _relogio = relogio ?? TimeProvider.System;
    }

    /// <summary>A pasta das fotos que fica dentro da pasta de dados do banco local.</summary>
    /// <param name="pastaDeDados">A pasta de dados do app.</param>
    /// <returns>O caminho da pasta das fotos.</returns>
    public static string PastaDoBanco(string pastaDeDados) => Path.Combine(pastaDeDados, NomeDaPasta);

    /// <summary>A pasta das fotos (pode não existir ainda).</summary>
    public string Pasta => _pasta;

    /// <summary>
    /// Devolve o caminho do arquivo da foto, baixando-a se ainda não está no disco. Sem endereço, com endereço que não é <c>https</c>, com falha recente ou
    /// com qualquer falha de rede, de tipo ou de tamanho, devolve <c>null</c> (a tela mostra o quadrado com a inicial).
    /// </summary>
    /// <param name="produtoId">O id do produto.</param>
    /// <param name="url">O endereço da foto (<c>imagem_url</c> do cadastro).</param>
    /// <param name="cancelamento">
    /// Cancela a <b>espera</b> do chamador: se o download ainda não começou e ninguém mais o espera, ele sai da fila e nunca acontece; se já começou, ou se outro
    /// chamador o espera, ele segue e a foto fica no disco. O chamador cancelado recebe <see cref="OperationCanceledException"/>.
    /// </param>
    /// <returns>O caminho do arquivo, ou <c>null</c>.</returns>
    public async Task<string?> ObterCaminhoOuBaixarAsync(long produtoId, string? url, CancellationToken cancelamento = default)
    {
        if (!TentarLerOEndereco(url, out var endereco))
        {
            return null;
        }

        var destino = CaminhoDoArquivo(produtoId, endereco);
        if (File.Exists(destino))
        {
            return destino;
        }

        if (_falhas.TryGetValue(destino, out var falhouEm) && _relogio.GetUtcNow() - falhouEm < EsperaAposFalha)
        {
            return null;
        }

        cancelamento.ThrowIfCancellationRequested();
        var pedido = EntrarNaFila(produtoId, endereco, destino);
        try
        {
            return await pedido.Resultado.Task.WaitAsync(cancelamento).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancelamento.IsCancellationRequested)
        {
            Desistir(pedido);

            throw;
        }
    }

    /// <summary>Devolve o caminho da foto só se ela já está no disco, sem baixar nada.</summary>
    /// <param name="produtoId">O id do produto.</param>
    /// <param name="url">O endereço da foto.</param>
    /// <returns>O caminho do arquivo, ou <c>null</c> se ainda não foi baixada.</returns>
    public string? ObterCaminhoSeBaixada(long produtoId, string? url) =>
        TentarLerOEndereco(url, out var endereco) && CaminhoDoArquivo(produtoId, endereco) is var caminho && File.Exists(caminho) ? caminho : null;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_donoDoHttp)
        {
            _http.Dispose();
        }
    }

    /// <summary>Cria o cliente do download: sem autorização, sem cookie, sem redirecionamento automático (o cache segue e confere cada salto).</summary>
    /// <returns>O cliente, que quem chama descarta.</returns>
    public static HttpClient CriarHttpClient() =>
        CriarHttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(10) });

    private static HttpClient CriarHttpClient(HttpMessageHandler manipulador) =>
        new(manipulador, disposeHandler: manipulador is SocketsHttpHandler) { Timeout = Timeout.InfiniteTimeSpan };

    private static bool TentarLerOEndereco(string? url, out Uri endereco)
    {
        endereco = null!;
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var lido) || lido.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        endereco = lido;

        return true;
    }

    private string CaminhoDoArquivo(long produtoId, Uri endereco)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(endereco.AbsoluteUri)))[..16].ToLowerInvariant();

        return Path.Combine(_pasta, $"{produtoId.ToString(CultureInfo.InvariantCulture)}-{hash}{Extensao}");
    }

    /// <summary>Põe o pedido na fila (ou junta-se ao que já existe para a mesma foto) e põe a fila para andar.</summary>
    private PedidoDeFoto EntrarNaFila(long produtoId, Uri endereco, string destino)
    {
        PedidoDeFoto pedido;
        lock (_trava)
        {
            if (_emAndamento.TryGetValue(destino, out var existente))
            {
                existente.Interessados++;

                return existente;
            }

            pedido = new PedidoDeFoto(produtoId, endereco, destino) { Interessados = 1 };
            _emAndamento[destino] = pedido;
            _naFila.Add(pedido);
        }

        Despachar();

        return pedido;
    }

    /// <summary>Inicia os downloads que cabem nas vagas, sempre pelo pedido mais recente da fila.</summary>
    private void Despachar()
    {
        while (true)
        {
            PedidoDeFoto proximo;
            lock (_trava)
            {
                if (_baixando >= MaximoEmParalelo || _naFila.Count == 0)
                {
                    return;
                }

                proximo = _naFila[^1];
                _naFila.RemoveAt(_naFila.Count - 1);
                proximo.Iniciado = true;
                _baixando++;
            }

            _ = Task.Run(() => ExecutarAsync(proximo));
        }
    }

    private async Task ExecutarAsync(PedidoDeFoto pedido)
    {
        string? caminho = null;
        try
        {
            caminho = await BaixarERegistrarAsync(pedido.ProdutoId, pedido.Endereco, pedido.Destino).ConfigureAwait(false);
        }
        finally
        {
            lock (_trava)
            {
                _baixando--;
                _emAndamento.Remove(pedido.Destino);
            }

            pedido.Resultado.TrySetResult(caminho);
            Despachar();
        }
    }

    /// <summary>Um dos chamadores desistiu de esperar: sem ninguém mais e antes de o download começar, o pedido sai da fila e termina sem foto.</summary>
    private void Desistir(PedidoDeFoto pedido)
    {
        lock (_trava)
        {
            if (pedido.Iniciado)
            {
                return;
            }

            pedido.Interessados--;
            if (pedido.Interessados > 0)
            {
                return;
            }

            _naFila.Remove(pedido);
            _emAndamento.Remove(pedido.Destino);
        }

        pedido.Resultado.TrySetResult(null);
    }

    private async Task<string?> BaixarERegistrarAsync(long produtoId, Uri endereco, string destino)
    {
        if (File.Exists(destino))
        {
            return destino;
        }

        var caminho = await BaixarAsync(produtoId, endereco, destino).ConfigureAwait(false);
        if (caminho is null)
        {
            _falhas[destino] = _relogio.GetUtcNow();
        }
        else
        {
            _falhas.TryRemove(destino, out _);
        }

        return caminho;
    }

    /// <summary>Um pedido de foto na fila ou em andamento; vários chamadores da mesma foto compartilham um só.</summary>
    private sealed class PedidoDeFoto(long produtoId, Uri endereco, string destino)
    {
        public long ProdutoId { get; } = produtoId;

        public Uri Endereco { get; } = endereco;

        public string Destino { get; } = destino;

        public int Interessados { get; set; }

        public bool Iniciado { get; set; }

        public TaskCompletionSource<string?> Resultado { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private async Task<string?> BaixarAsync(long produtoId, Uri endereco, string destino)
    {
        try
        {
            using var limite = new CancellationTokenSource(TempoLimite);
            var bytes = await LerAsync(endereco, limite.Token).ConfigureAwait(false);
            if (bytes is null)
            {
                return null;
            }

            Directory.CreateDirectory(_pasta);
            var temporario = destino + "." + Guid.NewGuid().ToString("N") + ".parcial";
            try
            {
                await File.WriteAllBytesAsync(temporario, bytes, CancellationToken.None).ConfigureAwait(false);
                File.Move(temporario, destino, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporario))
                {
                    File.Delete(temporario);
                }
            }

            ApagarAsFotosVelhas(produtoId, destino);

            return destino;
        }
        catch (Exception excecao) when (excecao is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Lê a foto seguindo os redirecionamentos um a um (só <c>https</c>); devolve <c>null</c> se algo não vale.</summary>
    private async Task<byte[]?> LerAsync(Uri inicial, CancellationToken limite)
    {
        var atual = inicial;
        for (var salto = 0; salto <= MaximoDeRedirecionamentos; salto++)
        {
            using var requisicao = new HttpRequestMessage(HttpMethod.Get, atual);
            requisicao.Headers.UserAgent.ParseAdd("OpusDomDesktop/" + VersaoDoApp.Atual);
            requisicao.Headers.Accept.ParseAdd("image/*");

            using var resposta = await _http.SendAsync(requisicao, HttpCompletionOption.ResponseHeadersRead, limite).ConfigureAwait(false);
            var status = (int)resposta.StatusCode;
            if (status is >= 300 and < 400)
            {
                var destino = resposta.Headers.Location;
                if (destino is null)
                {
                    return null;
                }

                var proximo = destino.IsAbsoluteUri ? destino : new Uri(atual, destino);
                if (proximo.Scheme != Uri.UriSchemeHttps)
                {
                    return null;
                }

                atual = proximo;

                continue;
            }

            if (!resposta.IsSuccessStatusCode)
            {
                return null;
            }

            var tipo = resposta.Content.Headers.ContentType?.MediaType;
            if (tipo is null || !tipo.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (resposta.Content.Headers.ContentLength is { } anunciado && anunciado > TamanhoMaximo)
            {
                return null;
            }

            return await LerLimitadoAsync(resposta, limite).ConfigureAwait(false);
        }

        return null;
    }

    private static async Task<byte[]?> LerLimitadoAsync(HttpResponseMessage resposta, CancellationToken limite)
    {
        await using var fluxo = await resposta.Content.ReadAsStreamAsync(limite).ConfigureAwait(false);
        using var memoria = new MemoryStream();
        var bloco = new byte[16 * 1024];
        int lidos;
        while ((lidos = await fluxo.ReadAsync(bloco, limite).ConfigureAwait(false)) > 0)
        {
            if (memoria.Length + lidos > TamanhoMaximo)
            {
                return null;
            }

            memoria.Write(bloco, 0, lidos);
        }

        return memoria.Length == 0 ? null : memoria.ToArray();
    }

    /// <summary>O endereço mudou: apaga as fotos antigas do mesmo produto (qualquer outro arquivo <c>{produtoId}-*.img</c>).</summary>
    private void ApagarAsFotosVelhas(long produtoId, string manter)
    {
        try
        {
            foreach (var arquivo in Directory.EnumerateFiles(_pasta, $"{produtoId.ToString(CultureInfo.InvariantCulture)}-*{Extensao}"))
            {
                if (!string.Equals(arquivo, manter, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(arquivo);
                }
            }
        }
        catch (Exception excecao) when (excecao is IOException or UnauthorizedAccessException)
        {
            // Foto velha em uso: sobra até o próximo download, sem efeito para o usuário.
        }
    }

    /// <inheritdoc />
    public override string ToString() => nameof(CacheDeImagensDoProduto);
}
