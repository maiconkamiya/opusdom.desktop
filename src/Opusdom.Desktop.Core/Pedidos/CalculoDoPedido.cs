using System;
using System.Collections.Generic;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>
/// A conta do pedido, a mesma do servidor (<c>PedidoVendaIntegracaoService</c>), em <see cref="decimal"/> e com arredondamento "meio para longe do
/// zero" (o <c>round</c> do PHP): <c>bruto = quantidade × preço</c>; <c>total_item = round(max(0, bruto − desconto_item), 2)</c>;
/// <c>subtotal = round(Σ total_item, 2)</c>; <c>total = round(subtotal + frete − desconto_pedido, 2)</c>.
/// É uma <b>estimativa</b>: não há imposto aqui, e quem decide o valor final é o servidor, ao enviar.
/// </summary>
public static class CalculoDoPedido
{
    /// <summary>O valor bruto do item, sem arredondar: quantidade × preço unitário.</summary>
    /// <param name="quantidade">A quantidade.</param>
    /// <param name="precoUnitario">O preço unitário.</param>
    /// <returns>O bruto.</returns>
    public static decimal BrutoDoItem(decimal quantidade, decimal precoUnitario) => quantidade * precoUnitario;

    /// <summary>O total do item: bruto menos o desconto do item (nunca abaixo de zero), com 2 casas.</summary>
    /// <param name="quantidade">A quantidade.</param>
    /// <param name="precoUnitario">O preço unitário.</param>
    /// <param name="desconto">O desconto do item.</param>
    /// <returns>O total do item.</returns>
    public static decimal TotalDoItem(decimal quantidade, decimal precoUnitario, decimal desconto) =>
        Arredondar(Math.Max(0m, BrutoDoItem(quantidade, precoUnitario) - desconto));

    /// <summary>O total de um item do pedido.</summary>
    /// <param name="item">O item.</param>
    /// <returns>O total do item.</returns>
    public static decimal TotalDoItem(ItemDoPedidoLocal item)
    {
        ArgumentNullException.ThrowIfNull(item);

        return TotalDoItem(item.Quantidade, item.PrecoUnitario, item.Desconto);
    }

    /// <summary>O subtotal: a soma dos totais dos itens, com 2 casas.</summary>
    /// <param name="itens">Os itens.</param>
    /// <returns>O subtotal.</returns>
    public static decimal Subtotal(IEnumerable<ItemDoPedidoLocal> itens)
    {
        ArgumentNullException.ThrowIfNull(itens);

        var soma = 0m;
        foreach (var item in itens)
        {
            soma += TotalDoItem(item);
        }

        return Arredondar(soma);
    }

    /// <summary>O total estimado: subtotal mais frete menos o desconto do pedido, com 2 casas.</summary>
    /// <param name="subtotal">O subtotal.</param>
    /// <param name="frete">O frete.</param>
    /// <param name="desconto">O desconto do pedido.</param>
    /// <returns>O total estimado.</returns>
    public static decimal Total(decimal subtotal, decimal frete, decimal desconto) => Arredondar(subtotal + frete - desconto);

    /// <summary>Os totais de um pedido.</summary>
    /// <param name="pedido">O pedido.</param>
    /// <returns>Subtotal, frete, desconto e total estimado.</returns>
    public static TotaisDoPedido Totais(PedidoLocal pedido)
    {
        ArgumentNullException.ThrowIfNull(pedido);

        return Totais(pedido.Itens, pedido.Frete, pedido.Desconto);
    }

    /// <summary>Os totais de uma lista de itens com frete e desconto.</summary>
    /// <param name="itens">Os itens.</param>
    /// <param name="frete">O frete.</param>
    /// <param name="desconto">O desconto do pedido.</param>
    /// <returns>Subtotal, frete, desconto e total estimado.</returns>
    public static TotaisDoPedido Totais(IEnumerable<ItemDoPedidoLocal> itens, decimal frete, decimal desconto)
    {
        var subtotal = Subtotal(itens);

        return new TotaisDoPedido(subtotal, frete, desconto, Total(subtotal, frete, desconto));
    }

    /// <summary>Arredonda para 2 casas, "meio para longe do zero".</summary>
    /// <param name="valor">O valor.</param>
    /// <returns>O valor arredondado.</returns>
    public static decimal Arredondar(decimal valor) => Math.Round(valor, 2, MidpointRounding.AwayFromZero);
}
