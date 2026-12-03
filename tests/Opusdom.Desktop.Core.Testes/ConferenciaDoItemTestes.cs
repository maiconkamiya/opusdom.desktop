using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>A conferência de quantidade, preço e desconto de um item: a mesma da validação do pedido inteiro, usada antes de incluir o item.</summary>
public sealed class ConferenciaDoItemTestes
{
    private static ItemDoPedidoLocal Item(decimal quantidade, decimal preco, decimal desconto) => new(1, "Café Torrado 500 g", "UN", quantidade, preco, desconto);

    [Fact]
    public void Item_certo_nao_tem_problema()
    {
        Assert.Empty(ValidadorDoPedido.ConferirQuantidadePrecoEDesconto(Item(2m, 100m, 10m)));
        Assert.Empty(ValidadorDoPedido.ConferirQuantidadePrecoEDesconto(Item(0.5m, 0m, 0m)));
    }

    [Theory]
    [InlineData(0, 10, 0, "Quantidade", "A quantidade deve ser maior que zero.")]
    [InlineData(-1, 10, 0, "Quantidade", "A quantidade deve ser maior que zero.")]
    [InlineData(1.00001, 10, 0, "Quantidade", "A quantidade aceita no máximo 4 casas decimais.")]
    [InlineData(1, -5, 0, "PrecoUnitario", "O preço não pode ser negativo.")]
    [InlineData(1, 10, -1, "Desconto", "O desconto não pode ser negativo.")]
    [InlineData(2, 10, 20.01, "Desconto", "O desconto não pode passar do valor do item.")]
    public void Item_errado_traz_o_campo_e_a_mensagem_do_validador(double quantidade, double preco, double desconto, string campo, string mensagem)
    {
        var problema = Assert.Single(ValidadorDoPedido.ConferirQuantidadePrecoEDesconto(Item((decimal)quantidade, (decimal)preco, (decimal)desconto)));

        Assert.Equal(campo, problema.Campo);
        Assert.Equal(mensagem, problema.Mensagem);
    }
}
