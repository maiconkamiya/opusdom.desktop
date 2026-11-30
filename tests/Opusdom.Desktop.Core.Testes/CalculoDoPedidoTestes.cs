using System.Linq;

using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class CalculoDoPedidoTestes
{
    [Theory]
    [InlineData("2", "100", "0", "200.00")]
    [InlineData("1.5", "10", "0", "15.00")]
    [InlineData("1.2345", "10.5", "0", "12.96")]
    [InlineData("0.0001", "9999999", "0", "1000.00")]
    [InlineData("3", "9.9999", "0", "30.00")]
    [InlineData("10", "7.9", "5", "74.00")]
    [InlineData("10", "7.9", "79", "0.00")]
    [InlineData("10", "7.9", "80", "0.00")]
    [InlineData("1", "0.005", "0", "0.01")]
    [InlineData("1", "0.015", "0", "0.02")]
    [InlineData("1", "0.025", "0", "0.03")]
    [InlineData("1", "0.0049", "0", "0.00")]
    [InlineData("1", "2.675", "0", "2.68")]
    [InlineData("3", "1.115", "0", "3.35")]
    [InlineData("99999999", "99999999", "0", "9999999800000001.00")]
    public void Total_do_item_e_quantidade_vezes_preco_menos_desconto_com_meio_para_longe_do_zero(string quantidade, string preco, string desconto, string esperado)
    {
        var total = CalculoDoPedido.TotalDoItem(decimal.Parse(quantidade, System.Globalization.CultureInfo.InvariantCulture), decimal.Parse(preco, System.Globalization.CultureInfo.InvariantCulture), decimal.Parse(desconto, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(decimal.Parse(esperado, System.Globalization.CultureInfo.InvariantCulture), total);
    }

    [Fact]
    public void Quantidade_com_quatro_casas_e_preco_com_quatro_casas_sao_multiplicados_sem_perder_precisao()
    {
        // 0,3333 x 3,3333 = 1,11098889 -> 1,11.
        Assert.Equal(1.11m, CalculoDoPedido.TotalDoItem(0.3333m, 3.3333m, 0m));

        // 12345,6789 x 0,0001 = 1,23456789 -> 1,23.
        Assert.Equal(1.23m, CalculoDoPedido.TotalDoItem(12345.6789m, 0.0001m, 0m));
    }

    [Fact]
    public void O_desconto_do_item_e_descontado_do_valor_bruto()
    {
        Assert.Equal(185m, CalculoDoPedido.TotalDoItem(2m, 100m, 15m));
    }

    [Fact]
    public void O_total_do_item_nunca_fica_abaixo_de_zero()
    {
        Assert.Equal(0m, CalculoDoPedido.TotalDoItem(1m, 10m, 25m));
    }

    [Fact]
    public void O_subtotal_e_a_soma_dos_totais_dos_itens_arredondados_um_a_um()
    {
        ItemDoPedidoLocal[] itens =
        [
            new(1, "A", "UN", 1m, 0.005m),
            new(2, "B", "UN", 1m, 0.005m),
            new(3, "C", "UN", 2m, 10.1m, 0.2m),
        ];

        // 0,01 + 0,01 + 20,00: cada item arredonda antes de somar (a soma crua de 0,005 + 0,005 seria 0,01).
        Assert.Equal(20.02m, CalculoDoPedido.Subtotal(itens));
    }

    [Fact]
    public void O_total_e_subtotal_mais_frete_menos_desconto_do_pedido()
    {
        ItemDoPedidoLocal[] itens = [new(1, "A", "UN", 2m, 100m), new(2, "B", "UN", 1m, 49.9m, 4.9m)];

        var totais = CalculoDoPedido.Totais(itens, 12.5m, 7m);

        Assert.Equal(245m, totais.Subtotal);
        Assert.Equal(12.5m, totais.Frete);
        Assert.Equal(7m, totais.Desconto);
        Assert.Equal(250.5m, totais.Total);
    }

    [Fact]
    public void Pedido_sem_itens_tem_total_igual_ao_frete_menos_o_desconto()
    {
        var totais = CalculoDoPedido.Totais(Enumerable.Empty<ItemDoPedidoLocal>(), 10m, 3m);

        Assert.Equal(0m, totais.Subtotal);
        Assert.Equal(7m, totais.Total);
    }

    [Fact]
    public void Valores_grandes_somam_sem_estourar_nem_perder_centavos()
    {
        ItemDoPedidoLocal[] itens = [.. Enumerable.Range(1, 100).Select(indice => new ItemDoPedidoLocal(indice, "Item", "UN", 99_999_999m, 99_999_999m))];

        var totais = CalculoDoPedido.Totais(itens, 9_999_999_999m, 0m);

        Assert.Equal(999_999_980_000_000_100m, totais.Subtotal);
        Assert.Equal(999_999_980_000_000_100m + 9_999_999_999m, totais.Total);
    }

    [Fact]
    public void Arredondar_e_meio_para_longe_do_zero_tambem_nos_negativos()
    {
        Assert.Equal(-0.01m, CalculoDoPedido.Arredondar(-0.005m));
        Assert.Equal(0.01m, CalculoDoPedido.Arredondar(0.005m));
        Assert.Equal(1.00m, CalculoDoPedido.Arredondar(0.995m));
    }
}
