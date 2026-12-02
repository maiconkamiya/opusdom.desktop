using System;
using System.Globalization;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>
/// Gera o corpo do <c>POST /api/mobile/v1/pedidos-venda</c> (contrato da fase S1) a partir de um pedido <b>fechado</b>. Os campos sem valor saem
/// omitidos, os valores decimais saem como texto com as casas do contrato (frete e desconto com 2, quantidade e preço com 4) e o instante em que o
/// vendedor fechou o pedido sai em UTC com <c>Z</c>. O app não manda total, imposto, crédito nem estoque: o servidor calcula. O envio em si
/// (cabeçalho <c>Idempotency-Key</c>, 201, 200, 409 e 422) é do <see cref="EnviadorDePedidos"/>.
/// </summary>
public static class MontadorDoCorpoDoPedido
{
    private static readonly JsonSerializerOptions OpcoesDoTexto = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    /// <summary>Monta o corpo como objeto JSON.</summary>
    /// <param name="pedido">O pedido fechado.</param>
    /// <returns>O objeto JSON do corpo.</returns>
    /// <exception cref="InvalidOperationException">O pedido não está fechado ou falta empresa, cliente, região ou itens.</exception>
    public static JsonObject Montar(PedidoLocal pedido)
    {
        ArgumentNullException.ThrowIfNull(pedido);

        if (!pedido.EstaFechado || pedido.FechadoEm is not { } fechadoEm)
        {
            throw new InvalidOperationException("Só um pedido fechado pode ser enviado.");
        }

        if (pedido.EmpresaId is not { } empresaId || pedido.ClienteId is not { } clienteId || pedido.RegiaoId is not { } regiaoId || pedido.Itens.Count == 0)
        {
            throw new InvalidOperationException("O pedido fechado está incompleto: faltam empresa, cliente, região ou itens.");
        }

        var corpo = new JsonObject
        {
            ["referencia_externa"] = pedido.Id.ToString("D", CultureInfo.InvariantCulture),
            ["empresa_id"] = empresaId,
            ["cliente_id"] = clienteId,
            ["regiao_id"] = regiaoId,
        };

        if (pedido.TipoCobrancaId is { } tipo)
        {
            corpo["tipo_cobranca_id"] = tipo;
        }

        if (pedido.PlanoPagamentoId is { } plano)
        {
            corpo["plano_pagamento_id"] = plano;
        }

        if (pedido.ClienteEnderecoId is { } endereco)
        {
            corpo["cliente_endereco_id"] = endereco;
        }

        if (pedido.TransportadoraId is { } transportadora)
        {
            corpo["transportadora_id"] = transportadora;
        }

        if (pedido.EnderecoRetiradaEmpresaId is { } retirada)
        {
            corpo["endereco_retirada_empresa_id"] = retirada;
        }

        if (pedido.FreteModalidade is { } modalidade)
        {
            corpo["frete_modalidade"] = modalidade;
        }

        if (pedido.IndicadorPresenca is { } presenca)
        {
            corpo["indicador_presenca"] = presenca;
        }

        if (!string.IsNullOrWhiteSpace(pedido.NaturezaOperacao))
        {
            corpo["natureza_operacao"] = pedido.NaturezaOperacao.Trim();
        }

        if (!string.IsNullOrWhiteSpace(pedido.Especie))
        {
            corpo["especie"] = pedido.Especie.Trim();
        }

        if (pedido.Volume is { } volume)
        {
            corpo["volume"] = volume;
        }

        if (pedido.PesoBruto is { } pesoBruto)
        {
            corpo["peso_bruto"] = Casas(pesoBruto, 3);
        }

        if (pedido.PesoLiquido is { } pesoLiquido)
        {
            corpo["peso_liquido"] = Casas(pesoLiquido, 3);
        }

        if (DocumentoDoConsumidor.Normalizar(pedido.CpfCnpjConsumidor) is { Length: > 0 } documento)
        {
            corpo["cpf_cnpj_consumidor"] = documento;
        }

        if (!string.IsNullOrWhiteSpace(pedido.InfoAdicionais))
        {
            corpo["info_adicionais"] = pedido.InfoAdicionais.Trim();
        }

        if (pedido.DataPrevista is { } data)
        {
            corpo["data_prevista"] = data.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(pedido.Observacao))
        {
            corpo["observacao"] = pedido.Observacao.Trim();
        }

        corpo["frete"] = Casas(pedido.Frete, 2);
        corpo["desconto"] = Casas(pedido.Desconto, 2);
        if (pedido.Orcamento)
        {
            corpo["rascunho"] = true;
        }

        corpo["criado_offline_em"] = fechadoEm.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        corpo["itens"] = new JsonArray(
            [
                .. pedido.Itens.Select(MontarItem),
            ]);

        return corpo;
    }

    /// <summary>Monta o corpo como texto JSON (uma linha, UTF-8, sem escapar os acentos).</summary>
    /// <param name="pedido">O pedido fechado.</param>
    /// <returns>O JSON do corpo.</returns>
    /// <exception cref="InvalidOperationException">O pedido não está fechado ou está incompleto.</exception>
    public static string MontarTexto(PedidoLocal pedido) => Montar(pedido).ToJsonString(OpcoesDoTexto);

    private static JsonNode MontarItem(ItemDoPedidoLocal item)
    {
        var json = new JsonObject
        {
            ["produto_id"] = item.ProdutoId,
            ["quantidade"] = Casas(item.Quantidade, 4),
            ["preco_unitario"] = Casas(item.PrecoUnitario, 4),
            ["desconto"] = Casas(item.Desconto, 2),
        };

        if (!string.IsNullOrWhiteSpace(item.DescricaoEditada))
        {
            json["descricao"] = item.DescricaoEditada.Trim();
        }

        return json;
    }

    private static string Casas(decimal valor, int casas) =>
        Math.Round(valor, casas, MidpointRounding.AwayFromZero).ToString("F" + casas.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}
