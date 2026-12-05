using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>O cache das fotos dos produtos (A17): download sem o token, só https e image/*, até 2 MB, uma vez por endereço, e a regra dos 10 minutos.</summary>
public sealed class CacheDeImagensDoProdutoTestes
{
    private const string Url = "https://cdn.demonstracao.test/fotos/cafe-500.jpg";

    private static readonly byte[] Foto = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6, 7, 8];

    private static HttpResponseMessage Imagem(byte[] bytes, string tipo = "image/png")
    {
        var resposta = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        resposta.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(tipo);

        return resposta;
    }

    private sealed class Cenario : IDisposable
    {
        private readonly PastaTemporaria _pasta = new();

        public Cenario(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? resposta = null)
        {
            Cdn = new ManipuladorDeDownload(resposta ?? ((_, _) => Task.FromResult(Imagem(Foto))));
            Relogio = new RelogioFalso(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
            Cache = new CacheDeImagensDoProduto(Cdn, PastaDasFotos, Relogio);
        }

        public string PastaDasFotos => Path.Combine(_pasta.Caminho, CacheDeImagensDoProduto.NomeDaPasta);

        public ManipuladorDeDownload Cdn { get; }

        public RelogioFalso Relogio { get; }

        public CacheDeImagensDoProduto Cache { get; }

        public string[] Arquivos() => Directory.Exists(PastaDasFotos) ? Directory.GetFiles(PastaDasFotos).Order(StringComparer.Ordinal).ToArray() : [];

        public void Dispose()
        {
            Cache.Dispose();
            _pasta.Dispose();
        }
    }

    [Fact]
    public async Task Baixa_a_foto_uma_vez_guarda_no_disco_e_reaproveita_nas_chamadas_seguintes()
    {
        using var cenario = new Cenario();

        var primeira = await cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url);
        var segunda = await cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url);

        Assert.NotNull(primeira);
        Assert.Equal(primeira, segunda);
        Assert.Equal(Foto, await File.ReadAllBytesAsync(primeira));
        Assert.StartsWith("1-", Path.GetFileName(primeira), StringComparison.Ordinal);
        Assert.EndsWith(".img", primeira, StringComparison.Ordinal);
        Assert.Single(cenario.Cdn.Requisicoes);
        Assert.Equal(primeira, cenario.Cache.ObterCaminhoSeBaixada(1, Url));
    }

    [Fact]
    public async Task O_download_nunca_leva_o_cabecalho_Authorization()
    {
        using var cenario = new Cenario();

        await cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url);

        Assert.NotEmpty(cenario.Cdn.Requisicoes);
        Assert.All(cenario.Cdn.Requisicoes, requisicao => Assert.False(requisicao.LevouAuthorization));
    }

    [Theory]
    [InlineData("http://cdn.demonstracao.test/fotos/cafe-500.jpg")]
    [InlineData("ftp://cdn.demonstracao.test/fotos/cafe-500.jpg")]
    [InlineData("file:///etc/passwd")]
    [InlineData("/fotos/cafe-500.jpg")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Endereco_que_nao_e_https_e_recusado_sem_nem_abrir_a_conexao(string? url)
    {
        using var cenario = new Cenario();

        var caminho = await cenario.Cache.ObterCaminhoOuBaixarAsync(1, url);

        Assert.Null(caminho);
        Assert.Empty(cenario.Cdn.Requisicoes);
        Assert.Empty(cenario.Arquivos());
    }

    [Fact]
    public async Task Redirecionamento_para_http_e_recusado()
    {
        using var cenario = new Cenario((_, _) => Task.FromResult(ManipuladorDeDownload.Redirecionamento("http://cdn.demonstracao.test/outra.jpg")));

        var caminho = await cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url);

        Assert.Null(caminho);
        Assert.Single(cenario.Cdn.Requisicoes);
        Assert.Empty(cenario.Arquivos());
    }

    [Fact]
    public async Task Redirecionamento_para_https_e_seguido_sem_levar_o_token()
    {
        using var cenario = new Cenario((requisicao, _) => Task.FromResult(
            requisicao.RequestUri!.AbsolutePath.EndsWith("cafe-500.jpg", StringComparison.Ordinal)
                ? ManipuladorDeDownload.Redirecionamento("https://outro.demonstracao.test/cafe.jpg")
                : Imagem(Foto)));

        var caminho = await cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url);

        Assert.NotNull(caminho);
        Assert.Equal(2, cenario.Cdn.Requisicoes.Count);
        Assert.All(cenario.Cdn.Requisicoes, requisicao => Assert.False(requisicao.LevouAuthorization));
    }

    [Theory]
    [InlineData("text/html")]
    [InlineData("application/octet-stream")]
    [InlineData("application/json")]
    public async Task Resposta_que_nao_e_image_e_recusada_e_nao_grava_nada(string tipo)
    {
        using var cenario = new Cenario((_, _) => Task.FromResult(Imagem(Foto, tipo)));

        var caminho = await cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url);

        Assert.Null(caminho);
        Assert.Empty(cenario.Arquivos());
    }

    [Fact]
    public async Task Foto_acima_de_2_MB_e_recusada_mesmo_sem_Content_Length()
    {
        var grande = new byte[(int)CacheDeImagensDoProduto.TamanhoMaximo + 1];
        using var cenario = new Cenario((_, _) =>
        {
            var resposta = ManipuladorDeDownload.Arquivo(grande, comComprimento: false);
            resposta.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");

            return Task.FromResult(resposta);
        });

        var caminho = await cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url);

        Assert.Null(caminho);
        Assert.Empty(cenario.Arquivos());
    }

    [Fact]
    public async Task Foto_acima_de_2_MB_anunciada_no_Content_Length_e_recusada()
    {
        var grande = new byte[(int)CacheDeImagensDoProduto.TamanhoMaximo + 1];
        using var cenario = new Cenario((_, _) => Task.FromResult(Imagem(grande)));

        var caminho = await cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url);

        Assert.Null(caminho);
        Assert.Empty(cenario.Arquivos());
    }

    [Fact]
    public async Task Foto_de_exatamente_2_MB_e_aceita()
    {
        var limite = new byte[(int)CacheDeImagensDoProduto.TamanhoMaximo];
        limite[0] = 1;
        using var cenario = new Cenario((_, _) => Task.FromResult(Imagem(limite)));

        var caminho = await cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url);

        Assert.NotNull(caminho);
        Assert.Equal(limite.Length, new FileInfo(caminho).Length);
    }

    [Fact]
    public async Task Endereco_novo_baixa_de_novo_e_apaga_o_arquivo_velho_do_mesmo_produto()
    {
        using var cenario = new Cenario();
        var velho = await cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url);
        var outroProduto = await cenario.Cache.ObterCaminhoOuBaixarAsync(11, Url);

        var novo = await cenario.Cache.ObterCaminhoOuBaixarAsync(1, "https://cdn.demonstracao.test/fotos/cafe-500-v2.jpg");

        Assert.NotNull(velho);
        Assert.NotNull(novo);
        Assert.NotEqual(velho, novo);
        Assert.False(File.Exists(velho));
        Assert.True(File.Exists(novo));
        Assert.True(File.Exists(outroProduto));
        Assert.Equal(2, cenario.Arquivos().Length);
    }

    [Fact]
    public async Task Falha_so_e_tentada_de_novo_depois_de_10_minutos()
    {
        var chamadas = 0;
        var funciona = false;
        using var cenario = new Cenario((_, _) =>
        {
            Interlocked.Increment(ref chamadas);

            return funciona ? Task.FromResult(Imagem(Foto)) : throw new HttpRequestException("Sem internet.");
        });

        Assert.Null(await cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url));
        Assert.Equal(1, chamadas);

        funciona = true;
        cenario.Relogio.Avancar(TimeSpan.FromMinutes(9));
        Assert.Null(await cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url));
        Assert.Equal(1, chamadas);

        cenario.Relogio.Avancar(TimeSpan.FromMinutes(2));
        var caminho = await cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url);

        Assert.NotNull(caminho);
        Assert.Equal(2, chamadas);
    }

    [Fact]
    public async Task Resposta_de_erro_do_servidor_tambem_vira_falha_sem_foto()
    {
        using var cenario = new Cenario((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));

        Assert.Null(await cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url));
        Assert.Null(await cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url));

        Assert.Single(cenario.Cdn.Requisicoes);
    }

    [Fact]
    public async Task Dois_pedidos_ao_mesmo_tempo_da_mesma_foto_fazem_um_download_so()
    {
        var liberar = new TaskCompletionSource();
        using var cenario = new Cenario(async (_, _) =>
        {
            await liberar.Task;

            return Imagem(Foto);
        });

        var primeira = cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url);
        var segunda = cenario.Cache.ObterCaminhoOuBaixarAsync(1, Url);
        liberar.SetResult();
        var caminhos = await Task.WhenAll(primeira, segunda);

        Assert.NotNull(caminhos[0]);
        Assert.Equal(caminhos[0], caminhos[1]);
        Assert.Single(cenario.Cdn.Requisicoes);
    }

    [Fact]
    public async Task No_maximo_4_downloads_rodam_ao_mesmo_tempo()
    {
        var emCurso = 0;
        var maximo = 0;
        var liberar = new TaskCompletionSource();
        var trava = new object();
        using var cenario = new Cenario(async (_, _) =>
        {
            var agora = Interlocked.Increment(ref emCurso);
            lock (trava)
            {
                maximo = Math.Max(maximo, agora);
            }

            await liberar.Task;
            Interlocked.Decrement(ref emCurso);

            return Imagem(Foto);
        });

        var tarefas = Enumerable.Range(1, 10)
            .Select(id => cenario.Cache.ObterCaminhoOuBaixarAsync(id, $"https://cdn.demonstracao.test/fotos/{id}.jpg"))
            .ToArray();
        await Task.Delay(300);
        Assert.Equal(CacheDeImagensDoProduto.MaximoEmParalelo, Volatile.Read(ref emCurso));
        liberar.SetResult();
        var caminhos = await Task.WhenAll(tarefas);

        Assert.All(caminhos, Assert.NotNull);
        Assert.Equal(CacheDeImagensDoProduto.MaximoEmParalelo, maximo);
        Assert.Equal(10, cenario.Cdn.Requisicoes.Count);
    }

    // ---- a fila: quem sai da tela cancela, o mais recente passa na frente ----

    private static string UrlDaFoto(int id) => $"https://cdn.demonstracao.test/fotos/{id.ToString(System.Globalization.CultureInfo.InvariantCulture)}.jpg";

    private static int IdDaRequisicao(RequisicaoDeDownload requisicao) =>
        int.Parse(Path.GetFileNameWithoutExtension(requisicao.Endereco.AbsolutePath), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Um CDN lento: cada requisição fica parada até o teste liberar a foto dela (ou todas).</summary>
    private sealed class CdnParado
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<int, TaskCompletionSource> _portoes = new();

        private TaskCompletionSource Portao(int id) => _portoes.GetOrAdd(id, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

        public async Task<HttpResponseMessage> ResponderAsync(HttpRequestMessage requisicao, CancellationToken cancelamento)
        {
            await Portao(int.Parse(Path.GetFileNameWithoutExtension(requisicao.RequestUri!.AbsolutePath), System.Globalization.CultureInfo.InvariantCulture)).Task.WaitAsync(cancelamento);

            return Imagem(Foto);
        }

        public void Liberar(int id) => Portao(id).TrySetResult();

        public void LiberarTudo()
        {
            foreach (var id in Enumerable.Range(1, 60))
            {
                Liberar(id);
            }
        }
    }

    private static async Task AguardarAsync(Func<bool> condicao)
    {
        var limite = DateTime.UtcNow.AddSeconds(10);
        while (!condicao())
        {
            Assert.True(DateTime.UtcNow < limite, "a condição esperada não aconteceu em 10 s");
            await Task.Delay(10);
        }
    }

    private static int Requisitadas(Cenario cenario)
    {
        lock (cenario.Cdn.Requisicoes)
        {
            return cenario.Cdn.Requisicoes.Count;
        }
    }

    private static int[] Ordem(Cenario cenario)
    {
        lock (cenario.Cdn.Requisicoes)
        {
            return [.. cenario.Cdn.Requisicoes.Select(IdDaRequisicao)];
        }
    }

    [Fact]
    public async Task Quem_sai_da_tela_cancela_o_pedido_pendente_e_so_baixam_os_em_andamento_e_os_que_ficaram()
    {
        var cdn = new CdnParado();
        using var cenario = new Cenario(cdn.ResponderAsync);
        var cancelamentos = Enumerable.Range(1, 20).Select(_ => new CancellationTokenSource()).ToArray();

        var tarefas = Enumerable.Range(1, 20)
            .Select(id => cenario.Cache.ObterCaminhoOuBaixarAsync(id, UrlDaFoto(id), cancelamentos[id - 1].Token))
            .ToArray();
        await AguardarAsync(() => Requisitadas(cenario) == CacheDeImagensDoProduto.MaximoEmParalelo);

        // Os 4 primeiros estão baixando; 16 esperam vaga. 15 deles saem da tela e cancelam; o 20 fica.
        for (var id = 5; id <= 19; id++)
        {
            cancelamentos[id - 1].Cancel();
        }

        for (var id = 5; id <= 19; id++)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tarefas[id - 1]);
        }

        cdn.LiberarTudo();
        foreach (var id in new[] { 1, 2, 3, 4, 20 })
        {
            Assert.NotNull(await tarefas[id - 1]);
        }

        Assert.Equal([1, 2, 3, 4, 20], Ordem(cenario).Order().ToArray());
        Assert.Equal(5, Requisitadas(cenario));
        Assert.Equal(5, cenario.Arquivos().Length);
    }

    [Fact]
    public async Task O_pedido_mais_recente_e_atendido_antes_dos_antigos_quando_uma_vaga_abre()
    {
        var cdn = new CdnParado();
        using var cenario = new Cenario(cdn.ResponderAsync);

        var tarefas = Enumerable.Range(1, 10).Select(id => cenario.Cache.ObterCaminhoOuBaixarAsync(id, UrlDaFoto(id))).ToArray();
        await AguardarAsync(() => Requisitadas(cenario) == CacheDeImagensDoProduto.MaximoEmParalelo);

        // Cada foto que termina abre uma vaga, e a vaga vai para o pedido mais recente da fila: depois dos 4 primeiros (cuja ordem de chegada ao CDN é livre),
        // vêm o 10, o 9, o 8, o 7, o 6 e por último o 5, nunca o 5 antes do 10.
        var esperado = 4;
        foreach (var liberada in new[] { 1, 2, 3, 4, 10, 9 })
        {
            cdn.Liberar(liberada);
            esperado++;
            await AguardarAsync(() => Requisitadas(cenario) == esperado);
        }

        Assert.Equal([1, 2, 3, 4], Ordem(cenario)[..4].Order().ToArray());
        Assert.Equal([10, 9, 8, 7, 6, 5], Ordem(cenario)[4..]);

        cdn.LiberarTudo();
        Assert.All(await Task.WhenAll(tarefas), Assert.NotNull);
    }

    [Fact]
    public async Task Cancelar_o_pedido_ja_em_andamento_nao_interrompe_o_download_e_a_foto_fica_no_disco()
    {
        var cdn = new CdnParado();
        using var cenario = new Cenario(cdn.ResponderAsync);
        using var cancelamento = new CancellationTokenSource();

        var tarefa = cenario.Cache.ObterCaminhoOuBaixarAsync(1, UrlDaFoto(1), cancelamento.Token);
        await AguardarAsync(() => Requisitadas(cenario) == 1);
        cancelamento.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tarefa);

        cdn.Liberar(1);
        await AguardarAsync(() => cenario.Cache.ObterCaminhoSeBaixada(1, UrlDaFoto(1)) is not null);

        Assert.Single(cenario.Arquivos());
        Assert.Equal(1, Requisitadas(cenario));
    }

    [Fact]
    public async Task Com_dois_interessados_na_mesma_foto_cancelar_um_nao_tira_o_pedido_da_fila_e_cancelar_os_dois_tira()
    {
        var cdn = new CdnParado();
        using var cenario = new Cenario(cdn.ResponderAsync);
        var ocupadas = Enumerable.Range(1, CacheDeImagensDoProduto.MaximoEmParalelo).Select(id => cenario.Cache.ObterCaminhoOuBaixarAsync(id, UrlDaFoto(id))).ToArray();
        await AguardarAsync(() => Requisitadas(cenario) == CacheDeImagensDoProduto.MaximoEmParalelo);

        using var primeiroInteressado = new CancellationTokenSource();
        using var segundoInteressado = new CancellationTokenSource();
        var umaFoto = cenario.Cache.ObterCaminhoOuBaixarAsync(5, UrlDaFoto(5), primeiroInteressado.Token);
        var amesma = cenario.Cache.ObterCaminhoOuBaixarAsync(5, UrlDaFoto(5), segundoInteressado.Token);
        var outraFoto = cenario.Cache.ObterCaminhoOuBaixarAsync(6, UrlDaFoto(6), primeiroInteressado.Token);
        var amesmaDaOutra = cenario.Cache.ObterCaminhoOuBaixarAsync(6, UrlDaFoto(6), segundoInteressado.Token);

        primeiroInteressado.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => umaFoto);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => outraFoto);
        segundoInteressado.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => amesma);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => amesmaDaOutra);

        cdn.LiberarTudo();
        Assert.All(await Task.WhenAll(ocupadas), Assert.NotNull);

        // Os dois cancelaram as duas fotos: nenhuma delas foi baixada.
        Assert.Equal(CacheDeImagensDoProduto.MaximoEmParalelo, Requisitadas(cenario));
        Assert.DoesNotContain(5, Ordem(cenario));
        Assert.DoesNotContain(6, Ordem(cenario));

        // E um novo pedido da mesma foto volta a funcionar (o pedido cancelado não ficou preso na fila).
        Assert.NotNull(await cenario.Cache.ObterCaminhoOuBaixarAsync(5, UrlDaFoto(5)));
    }

    [Fact]
    public async Task Cancelar_so_um_dos_dois_interessados_mantem_o_download_para_o_outro()
    {
        var cdn = new CdnParado();
        using var cenario = new Cenario(cdn.ResponderAsync);
        var ocupadas = Enumerable.Range(1, CacheDeImagensDoProduto.MaximoEmParalelo).Select(id => cenario.Cache.ObterCaminhoOuBaixarAsync(id, UrlDaFoto(id))).ToArray();
        await AguardarAsync(() => Requisitadas(cenario) == CacheDeImagensDoProduto.MaximoEmParalelo);

        using var desistente = new CancellationTokenSource();
        var quemDesiste = cenario.Cache.ObterCaminhoOuBaixarAsync(5, UrlDaFoto(5), desistente.Token);
        var quemFica = cenario.Cache.ObterCaminhoOuBaixarAsync(5, UrlDaFoto(5));
        desistente.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => quemDesiste);

        cdn.LiberarTudo();
        await Task.WhenAll(ocupadas);

        Assert.NotNull(await quemFica);
        Assert.Single(Ordem(cenario), 5);
    }

    [Fact]
    public async Task Sair_da_conta_apaga_a_pasta_das_fotos_junto_com_o_banco()
    {
        using var ambiente = new Ambiente();
        var pastaDasFotos = CacheDeImagensDoProduto.PastaDoBanco(ambiente.Banco.PastaDeDados);
        using var cache = new CacheDeImagensDoProduto(new ManipuladorDeDownload((_, _) => Task.FromResult(Imagem(Foto))), pastaDasFotos);
        var caminho = await cache.ObterCaminhoOuBaixarAsync(1, Url);
        Assert.True(File.Exists(caminho));

        ambiente.Banco.Apagar();

        Assert.False(Directory.Exists(pastaDasFotos));
    }
}
