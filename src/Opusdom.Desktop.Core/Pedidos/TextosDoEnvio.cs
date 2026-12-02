using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Opusdom.Desktop.Core.Cadastros;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>
/// Os textos em português do envio: o resultado que o servidor deu ao pedido aceito, a recusa traduzida (<c>itens.1.preco_unitario</c> vira "Item 2,
/// preço") e o tempo de espera da próxima tentativa. Sem travessão e sem dado do pedido além do que o servidor devolveu.
/// </summary>
public static class TextosDoEnvio
{
    /// <summary>O motivo do pedido na fila cujo cliente ainda não foi cadastrado no servidor.</summary>
    public const string AguardandoOCadastroDoCliente = "Aguardando o cadastro do cliente";

    private static readonly Dictionary<string, string> CamposDoCabecalho = new(StringComparer.Ordinal)
    {
        ["cliente_id"] = "Cliente",
        ["empresa_id"] = "Empresa",
        ["regiao_id"] = "Região",
        ["tipo_cobranca_id"] = "Tipo de cobrança",
        ["plano_pagamento_id"] = "Plano de pagamento",
        ["cliente_endereco_id"] = "Endereço de entrega",
        ["data_prevista"] = "Data prevista",
        ["observacao"] = "Observação",
        ["frete"] = "Frete",
        ["desconto"] = "Desconto do pedido",
        ["itens"] = "Itens",
        ["rascunho"] = "Tipo do pedido",
        ["referencia_externa"] = "Identificação do pedido",
        ["criado_offline_em"] = "Data do fechamento",
    };

    private static readonly Dictionary<string, string> CamposDoItem = new(StringComparer.Ordinal)
    {
        ["produto_id"] = "produto",
        ["sku"] = "produto",
        ["quantidade"] = "quantidade",
        ["preco_unitario"] = "preço",
        ["desconto"] = "desconto",
    };

    /// <summary>O índice (começando em 0) do item a que a chave de erro se refere (<c>itens.1.preco_unitario</c> devolve 1).</summary>
    /// <param name="chave">A chave do erro.</param>
    /// <returns>O índice, ou <c>null</c> se o erro não é de item.</returns>
    public static int? IndiceDoItem(string chave)
    {
        var partes = chave.Split('.');

        return partes.Length >= 2 && partes[0] == "itens" && int.TryParse(partes[1], NumberStyles.None, CultureInfo.InvariantCulture, out var indice) ? indice : null;
    }

    /// <summary>O nome do campo em português: "Cliente", "Item 2, preço".</summary>
    /// <param name="chave">A chave do erro do servidor.</param>
    /// <returns>O nome para o vendedor.</returns>
    public static string NomeDoCampo(string chave)
    {
        if (IndiceDoItem(chave) is { } indice)
        {
            var partes = chave.Split('.');
            var campo = partes.Length >= 3 && CamposDoItem.TryGetValue(partes[2], out var nome) ? nome : null;

            return campo is null ? $"Item {indice + 1}" : $"Item {indice + 1}, {campo}";
        }

        return CamposDoCabecalho.TryGetValue(chave, out var cabecalho) ? cabecalho : "Pedido";
    }

    /// <summary>A lista de erros da recusa, uma linha por mensagem: "Item 2, preço: ...".</summary>
    /// <param name="erros">Os erros por campo.</param>
    /// <returns>As linhas.</returns>
    public static IReadOnlyList<string> LinhasDosErros(IReadOnlyDictionary<string, IReadOnlyList<string>> erros)
    {
        var linhas = new List<string>();
        foreach (var (chave, mensagens) in erros)
        {
            var nome = NomeDoCampo(chave);
            foreach (var mensagem in mensagens)
            {
                linhas.Add($"{nome}: {mensagem.Trim()}");
            }
        }

        return linhas;
    }

    /// <summary>"Mínimo R$ 80,00, preço de tabela R$ 100,00 e preço informado R$ 79,99" (o que existir).</summary>
    /// <param name="minimo">O preço mínimo do servidor.</param>
    /// <param name="tabela">O preço de tabela do servidor.</param>
    /// <param name="informado">O preço que o vendedor informou no item, lido do pedido.</param>
    /// <returns>O texto, ou vazio se não há preço nenhum.</returns>
    public static string TextoDoPreco(decimal? minimo, decimal? tabela, decimal? informado)
    {
        var partes = new List<string>();
        if (minimo is { } valorMinimo)
        {
            partes.Add("Mínimo R$ " + Formatacao.Moeda(valorMinimo));
        }

        if (tabela is { } valorTabela)
        {
            partes.Add("preço de tabela R$ " + Formatacao.Moeda(valorTabela));
        }

        if (informado is { } valorInformado)
        {
            partes.Add("preço informado R$ " + Formatacao.Moeda(valorInformado));
        }

        return partes.Count == 0 ? string.Empty : string.Join(", ", partes) + ".";
    }

    /// <summary>O status do servidor para a lista: "Montado", "Pendente por falta de saldo", "Bloqueado: motivo", "Orçamento".</summary>
    /// <param name="status">O status do servidor.</param>
    /// <param name="motivoDoBloqueio">O motivo do bloqueio, se houver.</param>
    /// <returns>O texto curto.</returns>
    public static string StatusNaLista(string? status, string? motivoDoBloqueio)
    {
        var motivo = Limpar(motivoDoBloqueio);

        return Normalizar(status) switch
        {
            StatusDoServidor.Montado => "Montado",
            StatusDoServidor.Pendente => "Pendente por falta de saldo",
            StatusDoServidor.Bloqueado => string.IsNullOrEmpty(motivo) ? "Bloqueado" : $"Bloqueado: {motivo}",
            StatusDoServidor.Orcamento => "Orçamento",
            StatusDoServidor.Concluido => "Concluído",
            StatusDoServidor.Cancelado => "Cancelado",
            { Length: > 0 } outro => char.ToUpperInvariant(outro[0]) + outro[1..],
            _ => string.Empty,
        };
    }

    /// <summary>O resultado do envio em texto claro, para o detalhe do pedido enviado.</summary>
    /// <param name="status">O status do servidor.</param>
    /// <param name="motivoDoBloqueio">O motivo do bloqueio, se houver.</param>
    /// <returns>A frase.</returns>
    public static string ResultadoDoServidor(string? status, string? motivoDoBloqueio)
    {
        var motivo = Limpar(motivoDoBloqueio);

        return Normalizar(status) switch
        {
            StatusDoServidor.Montado => "Pedido aceito.",
            StatusDoServidor.Pendente => "Aceito, aguardando estoque.",
            StatusDoServidor.Bloqueado => string.IsNullOrEmpty(motivo)
                ? "Aceito, mas bloqueado. A área de crédito precisa liberar."
                : $"Aceito, mas bloqueado: {motivo}. A área de crédito precisa liberar.",
            StatusDoServidor.Orcamento => "Registrado como orçamento.",
            StatusDoServidor.Concluido => "Pedido concluído.",
            StatusDoServidor.Cancelado => "Pedido cancelado no servidor.",
            _ => "Pedido aceito pelo servidor.",
        };
    }

    /// <summary>A espera até a próxima tentativa: "30 s", "2 min", "1 h".</summary>
    /// <param name="espera">O tempo que falta.</param>
    /// <returns>O texto curto, arredondado para cima.</returns>
    public static string Espera(TimeSpan espera)
    {
        if (espera <= TimeSpan.Zero)
        {
            return "0 s";
        }

        if (espera < TimeSpan.FromMinutes(1))
        {
            return $"{Math.Ceiling(espera.TotalSeconds).ToString("0", CultureInfo.InvariantCulture)} s";
        }

        return espera < TimeSpan.FromHours(1)
            ? $"{Math.Ceiling(espera.TotalMinutes).ToString("0", CultureInfo.InvariantCulture)} min"
            : $"{Math.Ceiling(espera.TotalHours).ToString("0", CultureInfo.InvariantCulture)} h";
    }

    private static string Normalizar(string? status) => StatusDoServidor.Normalizar(status);

    private static string Limpar(string? motivo) => (motivo ?? string.Empty).Trim().TrimEnd('.').Trim();
}
