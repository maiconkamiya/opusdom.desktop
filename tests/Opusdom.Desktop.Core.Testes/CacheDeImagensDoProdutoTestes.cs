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
