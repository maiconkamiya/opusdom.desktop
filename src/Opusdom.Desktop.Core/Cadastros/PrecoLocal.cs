using System;
using System.Collections.Generic;
using System.Globalization;

using Opusdom.Desktop.Core.Dados;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>
/// O preço de um produto no banco local, pela mesma fórmula do servidor (<c>TabelaPrecoService::precoFinal</c>): com <c>acres</c> igual ao
/// <c>acres_desc</c> da região da linha de preço, <c>final = round(preco_venda × (1 + acres/100), 4)</c> e
/// <c>minimo = round(preco_minimo × (1 + acres/100), 4)</c>. O arredondamento é "meio para longe do zero" (o <c>round</c> do PHP) e toda a conta é em
/// <see cref="decimal"/>. O dado local serve à experiência; o servidor revalida tudo no envio do pedido.
/// </summary>
public sealed class PrecoLocal
{
    private const string ConsultaBase =
        """
        SELECT p.empresa_id, COALESCE(NULLIF(e.nome_fantasia, ''), e.razao_social, '') AS nome_da_empresa, p.regiao_id, COALESCE(r.nome, '') AS nome_da_regiao,
               p.preco_venda, p.preco_minimo, p.desconto_max_percentual, COALESCE(r.acres_desc, '0')
        FROM precos p
        LEFT JOIN empresas e ON e.id = p.empresa_id
        LEFT JOIN regioes r ON r.id = p.regiao_id
        WHERE p.produto_id = $produto AND p.ativo = 1
        """;

    private readonly BancoLocal _banco;

    /// <summary>Cria o cálculo de preço sobre o banco local.</summary>
    /// <param name="banco">O banco local (já aberto).</param>
    public PrecoLocal(BancoLocal banco)
    {
        ArgumentNullException.ThrowIfNull(banco);

        _banco = banco;
    }

    /// <summary>Calcula o preço do produto para a empresa e a região.</summary>
    /// <param name="empresaId">A empresa.</param>
    /// <param name="regiaoId">A região; <c>null</c> aceita a primeira linha de preço ativa da empresa, como o servidor.</param>
    /// <param name="produtoId">O produto.</param>
    /// <returns>O preço, ou <c>null</c> se não há linha de preço ativa.</returns>
    public PrecoDoItem? Calcular(long empresaId, long? regiaoId, long produtoId)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = ConsultaBase + " AND p.empresa_id = $empresa" + (regiaoId is null ? string.Empty : " AND p.regiao_id = $regiao") + " ORDER BY p.id LIMIT 1;";
        comando.Parameters.AddWithValue("$produto", produtoId);
        comando.Parameters.AddWithValue("$empresa", empresaId);
        if (regiaoId is { } regiao)
        {
            comando.Parameters.AddWithValue("$regiao", regiao);
        }

        using var leitor = comando.ExecuteReader();

        return leitor.Read() ? Montar(leitor.GetString(4), leitor.IsDBNull(5) ? null : leitor.GetString(5), leitor.IsDBNull(6) ? null : leitor.GetString(6), leitor.GetString(7)) : null;
    }

    /// <summary>Lista as linhas de preço ativas do produto, já com o ajuste da região, para a tela.</summary>
    /// <param name="produtoId">O produto.</param>
    /// <param name="empresaId">Só desta empresa, ou <c>null</c> para todas.</param>
    /// <param name="regiaoId">Só desta região, ou <c>null</c> para todas.</param>
    /// <returns>As linhas, em ordem de empresa e de região.</returns>
    public IReadOnlyList<LinhaDePreco> ListarDoProduto(long produtoId, long? empresaId = null, long? regiaoId = null)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            ConsultaBase
            + (empresaId is null ? string.Empty : " AND p.empresa_id = $empresa")
            + (regiaoId is null ? string.Empty : " AND p.regiao_id = $regiao")
            + " ORDER BY nome_da_empresa COLLATE NOCASE, p.empresa_id, nome_da_regiao COLLATE NOCASE, p.id;";
        comando.Parameters.AddWithValue("$produto", produtoId);
        if (empresaId is { } empresa)
        {
            comando.Parameters.AddWithValue("$empresa", empresa);
        }

        if (regiaoId is { } regiao)
        {
            comando.Parameters.AddWithValue("$regiao", regiao);
        }

        var linhas = new List<LinhaDePreco>();
        using var leitor = comando.ExecuteReader();
        while (leitor.Read())
        {
            linhas.Add(new LinhaDePreco(
                leitor.GetInt64(0),
                leitor.GetString(1),
                leitor.IsDBNull(2) ? null : leitor.GetInt64(2),
                leitor.GetString(3),
                Montar(leitor.GetString(4), leitor.IsDBNull(5) ? null : leitor.GetString(5), leitor.IsDBNull(6) ? null : leitor.GetString(6), leitor.GetString(7))));
        }

        return linhas;
    }

    /// <summary>A fórmula do servidor, sobre números: o ajuste da região vale para o preço de venda e para o mínimo.</summary>
    /// <param name="precoVenda">O preço de venda base.</param>
    /// <param name="precoMinimoBase">O preço mínimo base, sem o ajuste da região; <c>null</c> se nada define mínimo.</param>
    /// <param name="descontoMaximoPercentual">O desconto máximo; <c>null</c> ou zero é "sem desconto máximo".</param>
    /// <param name="acrescimoOuDescontoDaRegiao">O <c>acres_desc</c> da região, em percentual.</param>
    /// <returns>O preço do item.</returns>
    public static PrecoDoItem Aplicar(decimal precoVenda, decimal? precoMinimoBase, decimal? descontoMaximoPercentual, decimal acrescimoOuDescontoDaRegiao)
    {
        var fator = 1m + (acrescimoOuDescontoDaRegiao / 100m);

        return new PrecoDoItem(
            Math.Round(precoVenda * fator, 4, MidpointRounding.AwayFromZero),
            precoMinimoBase is { } minimo ? Math.Round(minimo * fator, 4, MidpointRounding.AwayFromZero) : null,
            descontoMaximoPercentual is { } desconto && desconto != 0m ? desconto : null);
    }

    private static PrecoDoItem Montar(string precoVenda, string? precoMinimo, string? descontoMaximo, string acres) =>
        Aplicar(Ler(precoVenda), precoMinimo is null ? null : Ler(precoMinimo), descontoMaximo is null ? null : Ler(descontoMaximo), Ler(acres));

    private static decimal Ler(string texto) => decimal.Parse(texto, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
}
