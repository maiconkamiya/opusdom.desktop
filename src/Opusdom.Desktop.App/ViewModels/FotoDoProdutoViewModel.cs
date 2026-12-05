using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Media.Imaging;

using CommunityToolkit.Mvvm.ComponentModel;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.Servicos;

namespace Opusdom.Desktop.App.ViewModels;

/// <summary>
/// A foto de um produto para a tela (A17): o quadrado com a inicial do produto (cores da marca) enquanto não há foto, e a foto assim que ela chega. A foto
/// vem do cache em disco (baixada uma vez, sem o token) e é decodificada em segundo plano já na largura em que aparece; nada disso trava a digitação do
/// pedido. Sem foto cadastrada, sem internet para baixá-la ou com arquivo que não decodifica, o quadrado com a inicial fica. A foto que sai da tela
/// (<see cref="Cancelar"/>) desiste do pedido que ainda não começou a baixar: rolar a lista depressa não deixa fila de fotos que ninguém mais vê.
/// </summary>
public sealed partial class FotoDoProdutoViewModel : ObservableObject
{
    /// <summary>A medida do maior lado da foto decodificada nas listas (tabela de itens, lista da aba Produto e pesquisa).</summary>
    public const int LarguraDaLista = 96;

    /// <summary>A medida do maior lado da foto decodificada no diálogo do item.</summary>
    public const int LarguraDoDialogo = 128;

    /// <summary>A medida do maior lado da foto decodificada na janela de informações.</summary>
    public const int LarguraDaJanela = 480;

    private readonly long _produtoId;
    private readonly string _nome;
    private readonly ServicosDoProduto? _servicos;
    private readonly int _largura;
    private string? _imagemUrl;
    private bool _urlConhecida;
    private Task? _carga;
    private CancellationTokenSource? _cancelamento;

    /// <summary>Cria a foto de um produto.</summary>
    /// <param name="produtoId">O id do produto.</param>
    /// <param name="nome">O nome do produto (a inicial e a descrição para leitores de tela).</param>
    /// <param name="servicos">O cache e o cadastro; <c>null</c> deixa só o quadrado com a inicial.</param>
    /// <param name="largura">A largura em que a foto é decodificada (<see cref="LarguraDaLista"/>, <see cref="LarguraDoDialogo"/> ou <see cref="LarguraDaJanela"/>).</param>
    /// <param name="imagemUrl">O endereço da foto, quando quem cria já o tem; <c>null</c> faz a foto buscá-lo no cadastro local (a não ser que <paramref name="urlConhecida"/>).</param>
    /// <param name="urlConhecida"><c>true</c> quando quem cria já leu o cadastro e o produto não tem foto: não há o que buscar.</param>
    public FotoDoProdutoViewModel(long produtoId, string nome, ServicosDoProduto? servicos = null, int largura = LarguraDaLista, string? imagemUrl = null, bool urlConhecida = false)
    {
        _produtoId = produtoId;
        _nome = nome ?? string.Empty;
        _servicos = servicos;
        _largura = largura;
        _imagemUrl = imagemUrl;
        _urlConhecida = urlConhecida || imagemUrl is not null;
    }

    /// <summary>A foto, quando já chegou e decodificou.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemImagem), nameof(SemImagem), nameof(NomeAcessivel))]
    public partial Bitmap? Imagem { get; set; }

    /// <summary>A foto está pronta para aparecer.</summary>
    public bool TemImagem => Imagem is not null;

    /// <summary>Mostra o quadrado com a inicial no lugar da foto.</summary>
    public bool SemImagem => Imagem is null;

    /// <summary>A primeira letra do nome do produto, em maiúscula; <c>?</c> se o nome não tem letra nem número.</summary>
    public string Inicial
    {
        get
        {
            foreach (var caractere in _nome.AsSpan())
            {
                if (char.IsLetterOrDigit(caractere))
                {
                    return char.ToUpper(caractere, CultureInfo.CurrentCulture).ToString();
                }
            }

            return "?";
        }
    }

    /// <summary>O nome para leitores de tela: "Foto de Café Torrado" com foto, "Sem foto" sem ela.</summary>
    public string NomeAcessivel => TemImagem ? $"Foto de {_nome}" : "Sem foto";

    /// <summary>
    /// Começa a carga da foto, uma única vez (chamar de novo devolve a mesma tarefa), a não ser que a anterior tenha sido cancelada por <see cref="Cancelar"/>: aí
    /// começa outra. Roda o banco, o download e a decodificação fora da thread de interface e só a atribuição do <see cref="Imagem"/> volta para ela. Nunca lança.
    /// </summary>
    /// <returns>Conclui quando a foto apareceu ou ficou claro que não vai aparecer.</returns>
    public Task CarregarAsync()
    {
        if (_carga is not null)
        {
            return _carga;
        }

        _cancelamento = new CancellationTokenSource();

        return _carga = CarregarDeVerdadeAsync(_cancelamento.Token);
    }

    /// <summary>
    /// A foto saiu da tela: desiste da carga que ainda não terminou. O pedido que ainda espera vaga de download sai da fila; o download que já começou termina e
    /// a foto fica no disco. Voltar à tela (<see cref="CarregarAsync"/>) recomeça a carga.
    /// </summary>
    public void Cancelar()
    {
        if (_carga is { IsCompleted: false } && _cancelamento is { } cancelamento)
        {
            _carga = null;
            _cancelamento = null;
            cancelamento.Cancel();
            cancelamento.Dispose();
        }
    }

    private async Task CarregarDeVerdadeAsync(CancellationToken cancelamento)
    {
        if (_servicos is null)
        {
            return;
        }

        try
        {
            var bitmap = await Task.Run(async () =>
            {
                if (!_urlConhecida)
                {
                    _imagemUrl = _servicos.Catalogo.ObterProduto(_produtoId)?.ImagemUrl;
                    _urlConhecida = true;
                }

                var caminho = await _servicos.Imagens.ObterCaminhoOuBaixarAsync(_produtoId, _imagemUrl, cancelamento).ConfigureAwait(false);
                cancelamento.ThrowIfCancellationRequested();

                return caminho is null ? null : CacheDeBitmapsDasFotos.Obter(caminho, _largura);
            }, cancelamento);
            if (bitmap is not null)
            {
                Imagem = bitmap;
            }
        }
        catch (Exception excecao) when (excecao is Microsoft.Data.Sqlite.SqliteException or OperationCanceledException or ObjectDisposedException)
        {
            // Sem foto: o quadrado com a inicial fica. O cadastro e o cache nunca devem derrubar a tela.
        }
    }
}
