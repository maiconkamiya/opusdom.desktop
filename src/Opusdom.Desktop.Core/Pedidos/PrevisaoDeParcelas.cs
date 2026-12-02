using System;
using System.Collections.Generic;
using System.Globalization;

using Opusdom.Desktop.Core.Cadastros;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>Uma parcela prevista: o número, o vencimento e o valor.</summary>
/// <param name="Numero">O número da parcela, a partir de 1.</param>
/// <param name="Vencimento">A data de vencimento.</param>
/// <param name="Valor">O valor, com 2 casas.</param>
public sealed record ParcelaPrevista(int Numero, DateOnly Vencimento, decimal Valor);

/// <summary>
/// A prévia das parcelas do plano de pagamento sobre o total estimado do pedido, sem rede e em <see cref="decimal"/>: a mesma conta do
/// <c>PlanoPagamentoService::gerarParcelas</c> do servidor (vencimento = data base + <c>primeiro_vencimento_dias</c> + (n - 1) × <c>intervalo_dias</c>;
/// todas as parcelas valem o total dividido pelo número delas, arredondado a 2 casas, e a última leva a sobra do centavo). É só uma estimativa: o
/// servidor define as datas e os valores ao enviar, e o corpo do pedido não leva nada daqui.
/// </summary>
public static class PrevisaoDeParcelas
{
    /// <summary>Gera as parcelas previstas.</summary>
    /// <param name="plano">O plano de pagamento.</param>
    /// <param name="dataBase">A data base (hoje).</param>
    /// <param name="total">O total estimado do pedido.</param>
    /// <returns>
    /// As parcelas, ou uma lista vazia quando não dá para prever: o plano não diz quantas parcelas tem, o total é zero (ou negativo) ou o plano é de carga
    /// antiga, sem o intervalo entre as parcelas (<see cref="PlanoDePagamentoLocal.IntervaloEmDias"/> nulo).
    /// </returns>
    public static IReadOnlyList<ParcelaPrevista> Gerar(PlanoDePagamentoLocal plano, DateOnly dataBase, decimal total)
    {
        ArgumentNullException.ThrowIfNull(plano);

        if (plano.NumeroDeParcelas is not { } quantidade || quantidade <= 0 || plano.IntervaloEmDias is not { } intervalo || total <= 0m)
        {
            return [];
        }

        var valorDaParcela = Math.Round(total / quantidade, 2, MidpointRounding.AwayFromZero);
        var primeiro = plano.PrimeiroVencimentoEmDias ?? 0;
        var parcelas = new List<ParcelaPrevista>(quantidade);
        var soma = 0m;
        for (var numero = 1; numero <= quantidade; numero++)
        {
            var valor = numero == quantidade ? Math.Round(total - soma, 2, MidpointRounding.AwayFromZero) : valorDaParcela;
            soma += valor;
            parcelas.Add(new ParcelaPrevista(numero, dataBase.AddDays(primeiro + ((numero - 1) * intervalo)), valor));
        }

        return parcelas;
    }

    /// <summary>
    /// O texto de uma linha da prévia: "1/3  10/01/2027  R$ 333,33". Sem datas (plano de carga antiga) o editor mostra só <see cref="TextoDoNumeroDeParcelas"/>.
    /// </summary>
    /// <param name="parcela">A parcela.</param>
    /// <param name="quantidade">Quantas parcelas o plano tem.</param>
    /// <returns>O texto.</returns>
    public static string Texto(ParcelaPrevista parcela, int quantidade)
    {
        ArgumentNullException.ThrowIfNull(parcela);

        return $"{parcela.Numero}/{quantidade}  {parcela.Vencimento.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}  R$ {Formatacao.Moeda(parcela.Valor)}";
    }

    /// <summary>"1 parcela" ou "3 parcelas": o que se mostra quando o plano não traz o intervalo entre as parcelas.</summary>
    /// <param name="plano">O plano.</param>
    /// <returns>O texto, ou vazio se o plano não diz quantas parcelas tem.</returns>
    public static string TextoDoNumeroDeParcelas(PlanoDePagamentoLocal plano)
    {
        ArgumentNullException.ThrowIfNull(plano);

        return plano.NumeroDeParcelas switch
        {
            null or <= 0 => string.Empty,
            1 => "1 parcela",
            { } quantidade => $"{quantidade} parcelas",
        };
    }
}
