using System;
using System.Threading;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.Core.Cadastros;

namespace Opusdom.Desktop.App.ViewModels;

/// <summary>
/// A janela "Informações do produto" (A17), para tirar a dúvida do cliente e do vendedor sem sair do pedido: foto grande, nome, ID, SKU, código de barras,
/// unidade, seção, a descrição completa (que rola) e o preço de tabela da empresa e da região do pedido. O estoque disponível só existe com internet: sem ela,
/// ou com qualquer erro do servidor (403, 404...), a janela diz "Disponível apenas online", nunca um erro. <b>O preço mínimo não aparece aqui</b>: um parâmetro
/// do servidor decidirá a exibição dele em todas as plataformas.
/// </summary>
public sealed partial class InformacoesDoProdutoViewModel : ObservableObject, IDisposable
{
    /// <summary>O texto do estoque quando não dá para consultá-lo (sem internet, sem permissão, produto que o servidor não conhece ou erro).</summary>
    public const string EstoqueSoOnline = "Disponível apenas online";

    /// <summary>O texto do estoque enquanto a consulta está em andamento.</summary>
    public const string EstoqueConsultando = "Consultando...";

    /// <summary>O texto da descrição quando o cadastro não tem nenhuma.</summary>
    public const string SemDescricao = "Sem descrição cadastrada";

    private readonly string? _unidade;
    private readonly Func<CancellationToken, Task<decimal?>>? _consultarEstoque;
    private readonly CancellationTokenSource _cancelamento = new();
    private Task? _consulta;
    private int _descartado;

    /// <summary>Cria as informações de um produto.</summary>
    /// <param name="produto">O produto, como o cadastro local o tem.</param>
    /// <param name="tabela">O preço de tabela do produto para a empresa e a região do pedido, ou <c>null</c> se não há.</param>
    /// <param name="foto">A foto grande (decodificada na largura da janela).</param>
    /// <param name="consultarEstoque">Consulta o estoque online; <c>null</c> (sem empresa no pedido) deixa "Disponível apenas online".</param>
    public InformacoesDoProdutoViewModel(ProdutoLocal produto, PrecoDoItem? tabela, FotoDoProdutoViewModel foto, Func<CancellationToken, Task<decimal?>>? consultarEstoque = null)
    {
        ArgumentNullException.ThrowIfNull(produto);
        ArgumentNullException.ThrowIfNull(foto);

        Foto = foto;
        _unidade = string.IsNullOrWhiteSpace(produto.UnidadeDeMedida) ? null : produto.UnidadeDeMedida.Trim();
        _consultarEstoque = consultarEstoque;
        ProdutoId = produto.Id;
        Nome = produto.Nome;
        IdTexto = produto.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        SkuTexto = Ou(produto.Sku, "Não informado");
        EanTexto = Ou(produto.Ean, "Não informado");
        UnidadeTexto = _unidade ?? "Não informada";
        SecaoTexto = Ou(produto.SecaoNome, "Não informada");
        DescricaoTexto = Ou(produto.Descricao, SemDescricao);
        TemDescricao = !string.IsNullOrWhiteSpace(produto.Descricao);
        TabelaTexto = tabela is null ? "Sem preço" : "R$ " + Formatacao.Moeda(tabela.Final);
        EstoqueTexto = consultarEstoque is null ? EstoqueSoOnline : EstoqueConsultando;
    }

    /// <summary>Avisado quando o diálogo pede para a janela fechar.</summary>
    public event Action? FecharSolicitado;

    /// <summary>O título da janela.</summary>
    public string Titulo => "Informações do produto";

    /// <summary>A foto grande.</summary>
    public FotoDoProdutoViewModel Foto { get; }

    /// <summary>O id do produto.</summary>
    public long ProdutoId { get; }

    /// <summary>O nome.</summary>
    public string Nome { get; }

    /// <summary>O ID.</summary>
    public string IdTexto { get; }

    /// <summary>O SKU, ou "Não informado".</summary>
    public string SkuTexto { get; }

    /// <summary>O código de barras, ou "Não informado".</summary>
    public string EanTexto { get; }

    /// <summary>A unidade de medida, ou "Não informada".</summary>
    public string UnidadeTexto { get; }

    /// <summary>O nome da seção, ou "Não informada".</summary>
    public string SecaoTexto { get; }

    /// <summary>A descrição completa do cadastro, ou "Sem descrição cadastrada".</summary>
    public string DescricaoTexto { get; }

    /// <summary>O cadastro tem descrição.</summary>
    public bool TemDescricao { get; }

    /// <summary>O preço de tabela ("R$ 100,00") ou "Sem preço".</summary>
    public string TabelaTexto { get; }

    /// <summary>O estoque disponível ("12,5 UN"), "Consultando..." enquanto espera ou "Disponível apenas online".</summary>
    [ObservableProperty]
    public partial string EstoqueTexto { get; set; } = EstoqueSoOnline;

    /// <summary>
    /// Consulta o estoque online (uma vez) e atualiza <see cref="EstoqueTexto"/>. Qualquer falha deixa "Disponível apenas online". A janela chama ao abrir.
    /// </summary>
    /// <returns>Conclui quando o texto do estoque está definitivo.</returns>
    public Task CarregarEstoqueAsync() => _consulta ??= ConsultarAsync();

    /// <summary>Fecha a janela.</summary>
    [RelayCommand]
    public void Fechar() => FecharSolicitado?.Invoke();

    /// <summary>Cancela a consulta do estoque que ainda esteja esperando.</summary>
    public void Dispose()
    {
        // A janela (ao fechar) e o dono dela (depois que o diálogo volta) descartam: a segunda vez não faz nada.
        if (Interlocked.Exchange(ref _descartado, 1) != 0)
        {
            return;
        }

        _cancelamento.Cancel();
        _cancelamento.Dispose();
    }

    private static string Ou(string? texto, string padrao) => string.IsNullOrWhiteSpace(texto) ? padrao : texto.Trim();

    private async Task ConsultarAsync()
    {
        if (_consultarEstoque is null)
        {
            return;
        }

        if (Volatile.Read(ref _descartado) != 0)
        {
            return;
        }

        decimal? disponivel;
        try
        {
            disponivel = await _consultarEstoque(_cancelamento.Token);
        }
        catch (ObjectDisposedException)
        {
            return;
        }
        catch (Exception excecao) when (excecao is not OperationCanceledException)
        {
            disponivel = null;
        }
        catch (OperationCanceledException)
        {
            return;
        }

        EstoqueTexto = disponivel is { } quantidade
            ? LeitorDeNumero.Quantidade(quantidade) + (_unidade is null ? string.Empty : " " + _unidade)
            : EstoqueSoOnline;
    }
}
