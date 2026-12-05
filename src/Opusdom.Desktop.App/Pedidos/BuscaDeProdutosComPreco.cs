using System.Collections.Generic;
using System.Linq;

using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Pedidos;

namespace Opusdom.Desktop.App.Pedidos;

/// <summary>A busca de produtos com o preço de tabela da empresa e da região do pedido: a lista da aba Produto e o diálogo de pesquisa de produto usam a mesma.</summary>
public static class BuscaDeProdutosComPreco
{
    /// <summary>Busca os produtos ativos e calcula o preço de tabela de cada um.</summary>
    /// <param name="modulo">O módulo Pedido de venda (catálogo e preços).</param>
    /// <param name="texto">O texto digitado (nome, SKU ou código de barras).</param>
    /// <param name="empresaId">A empresa do pedido (sem ela, ninguém tem preço).</param>
    /// <param name="regiaoId">A região do pedido (sem ela, ninguém tem preço).</param>
    /// <param name="limite">Quantos produtos devolver.</param>
    /// <param name="servicosDoProduto">O cache das fotos e o cadastro, para a foto de cada linha; <c>null</c> deixa só o quadrado com a inicial.</param>
    /// <returns>As linhas: o preço de tabela ("100,00") ou "Sem preço".</returns>
    public static IReadOnlyList<LinhaDoProdutoDaAba> Buscar(PedidosLocais modulo, string? texto, long? empresaId, long? regiaoId, int limite, ServicosDoProduto? servicosDoProduto = null)
    {
        var produtos = modulo.Catalogo.BuscarProdutos(texto, limite);

        return
        [
            .. produtos.Select(produto =>
            {
                var preco = empresaId is { } empresa && regiaoId is { } regiao ? modulo.Precos.Calcular(empresa, regiao, produto.Id) : null;

                return new LinhaDoProdutoDaAba(
                    produto.Id,
                    produto.Nome,
                    produto.Sku?.Trim() ?? string.Empty,
                    produto.UnidadeDeMedida?.Trim() ?? string.Empty,
                    preco is null ? "Sem preço" : Formatacao.Moeda(preco.Final),
                    produto.ImagemUrl)
                {
                    Foto = new FotoDoProdutoViewModel(produto.Id, produto.Nome, servicosDoProduto, FotoDoProdutoViewModel.LarguraDaLista, produto.ImagemUrl, urlConhecida: true),
                };
            }),
        ];
    }
}
