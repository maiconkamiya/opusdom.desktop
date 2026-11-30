using System.Collections.Generic;
using System.Linq;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>
/// As entidades que o servidor sincroniza (manifesto, delta, <c>ids</c>), na ordem do manifesto. O nome da entidade é também o nome da tabela local.
/// </summary>
public static class Entidades
{
    /// <summary>As empresas liberadas ao usuário.</summary>
    public const string Empresas = "empresas";

    /// <summary>As regiões (com o ajuste percentual de preço).</summary>
    public const string Regioes = "regioes";

    /// <summary>Os tipos de cobrança, com as empresas e os planos a que se aplicam.</summary>
    public const string TiposCobranca = "tipos_cobranca";

    /// <summary>Os planos de pagamento.</summary>
    public const string PlanosPagamento = "planos_pagamento";

    /// <summary>Os clientes, com os endereços.</summary>
    public const string Clientes = "clientes";

    /// <summary>Os produtos.</summary>
    public const string Produtos = "produtos";

    /// <summary>As linhas da tabela de preços.</summary>
    public const string Precos = "precos";

    /// <summary>Todas as entidades, na ordem em que são baixadas.</summary>
    public static IReadOnlyList<string> Todas { get; } =
        [Empresas, Regioes, TiposCobranca, PlanosPagamento, Clientes, Produtos, Precos];

    /// <summary>Diz se o nome é de uma entidade conhecida. Só nomes conhecidos entram em comandos SQL.</summary>
    /// <param name="entidade">O nome.</param>
    /// <returns><c>true</c> se é conhecida.</returns>
    public static bool Existe(string entidade) => Todas.Contains(entidade);

    /// <summary>O nome da entidade para o usuário, no plural e em minúsculas ("clientes", "tipos de cobrança").</summary>
    /// <param name="entidade">O nome da entidade.</param>
    /// <returns>O texto.</returns>
    public static string NomeAmigavel(string entidade) => entidade switch
    {
        Empresas => "empresas",
        Regioes => "regiões",
        TiposCobranca => "tipos de cobrança",
        PlanosPagamento => "planos de pagamento",
        Clientes => "clientes",
        Produtos => "produtos",
        Precos => "preços",
        _ => entidade,
    };
}

/// <summary>Em que pé está uma entidade local em relação ao servidor.</summary>
public enum SituacaoDaEntidade
{
    /// <summary>Nunca foi sincronizada por completo.</summary>
    Nunca,

    /// <summary>A contagem local confere com a do servidor.</summary>
    Ok,

    /// <summary>Mesmo depois da reconciliação a contagem local difere da do servidor; nada foi apagado e o próximo ciclo tenta de novo.</summary>
    Divergente,
}

/// <summary>Conversão da situação de e para o texto gravado no banco.</summary>
internal static class SituacaoDaEntidadeTexto
{
    public static string Para(SituacaoDaEntidade situacao) => situacao switch
    {
        SituacaoDaEntidade.Ok => "ok",
        SituacaoDaEntidade.Divergente => "divergente",
        _ => "nunca",
    };

    public static SituacaoDaEntidade De(string? texto) => texto switch
    {
        "ok" => SituacaoDaEntidade.Ok,
        "divergente" => SituacaoDaEntidade.Divergente,
        _ => SituacaoDaEntidade.Nunca,
    };
}
