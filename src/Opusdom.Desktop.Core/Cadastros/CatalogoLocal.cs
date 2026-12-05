using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Dados;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>
/// A consulta dos cadastros no banco local, sem internet: clientes e produtos com busca (sem acento e sem caixa, por documento, SKU e EAN, em
/// páginas) e as listas de apoio (empresas, regiões, tipos de cobrança e planos). Sem consulta, só itens ativos; o item inativo continua no banco
/// porque um pedido antigo pode apontar para ele.
/// </summary>
public sealed class CatalogoLocal
{
    private readonly BancoLocal _banco;

    /// <summary>Cria o catálogo sobre o banco local.</summary>
    /// <param name="banco">O banco local (já aberto).</param>
    public CatalogoLocal(BancoLocal banco)
    {
        ArgumentNullException.ThrowIfNull(banco);

        _banco = banco;
    }

    /// <summary>
    /// Busca clientes por nome, fantasia, documento (só dígitos ou parcial, com ou sem máscara) e id. Várias palavras valem todas (E).
    /// </summary>
    /// <param name="texto">O texto digitado; vazio devolve todos, em ordem alfabética.</param>
    /// <param name="empresaId">Reservado: o contrato do servidor não traz empresa no cliente, então hoje o filtro não tem efeito.</param>
    /// <param name="limite">Quantos itens devolver.</param>
    /// <param name="deslocamento">Quantos itens pular (paginação).</param>
    /// <param name="incluirInativos"><c>true</c> inclui os clientes inativos.</param>
    /// <param name="apenasTransportadoras"><c>true</c> traz só os cadastros com a flag de transportadora.</param>
    /// <param name="apenasPendentes"><c>true</c> traz só os clientes cadastrados neste computador que o servidor ainda não aceitou (pendentes e recusados).</param>
    /// <param name="apenasFornecedores"><c>true</c> traz só os cadastros com a flag de fornecedor (combina com <paramref name="apenasTransportadoras"/>: vale as duas).</param>
    /// <returns>A página de resultados: primeiro os clientes ainda não cadastrados no servidor, depois os demais em ordem alfabética sem acento.</returns>
    public IReadOnlyList<ClienteResumo> BuscarClientes(string? texto, long? empresaId = null, int limite = 50, int deslocamento = 0, bool incluirInativos = false, bool apenasTransportadoras = false, bool apenasPendentes = false, bool apenasFornecedores = false)
    {
        _ = empresaId;
        var (condicao, parametros) = CondicaoDeClientes(texto, incluirInativos, apenasTransportadoras, apenasPendentes, apenasFornecedores);

        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            $"""
            SELECT c.id, c.nome, c.nome_fantasia, c.cpf_cnpj,
                   (SELECT e.cidade FROM cliente_enderecos e WHERE e.cliente_id = c.id ORDER BY e.id LIMIT 1),
                   c.ativo, p.situacao, p.ultimo_erro
            FROM clientes c
            LEFT JOIN clientes_pendentes p ON p.id_local = c.id AND c.id < 0
            {condicao}
            ORDER BY CASE WHEN c.id < 0 THEN 0 ELSE 1 END, c.busca, c.id
            LIMIT $limite OFFSET $deslocamento;
            """;
        Aplicar(comando, parametros);
        comando.Parameters.AddWithValue("$limite", Math.Max(0, limite));
        comando.Parameters.AddWithValue("$deslocamento", Math.Max(0, deslocamento));

        var lista = new List<ClienteResumo>();
        using var leitor = comando.ExecuteReader();
        while (leitor.Read())
        {
            lista.Add(new ClienteResumo(
                leitor.GetInt64(0),
                leitor.GetString(1),
                TextoOuNulo(leitor, 2),
                TextoOuNulo(leitor, 3),
                TextoOuNulo(leitor, 4),
                leitor.GetInt64(5) != 0,
                TextoOuNulo(leitor, 6),
                TextoOuNulo(leitor, 7)));
        }

        return lista;
    }

    /// <summary>Quantos clientes a busca encontra (sem paginação).</summary>
    /// <param name="texto">O texto digitado.</param>
    /// <param name="incluirInativos"><c>true</c> inclui os clientes inativos.</param>
    /// <param name="apenasPendentes"><c>true</c> conta só os clientes ainda não cadastrados no servidor.</param>
    /// <returns>A contagem.</returns>
    public int ContarClientes(string? texto, bool incluirInativos = false, bool apenasPendentes = false)
    {
        var (condicao, parametros) = CondicaoDeClientes(texto, incluirInativos, apenasPendentes: apenasPendentes);

        return Contar($"SELECT COUNT(*) FROM clientes c {condicao};", parametros);
    }

    /// <summary>Lê um cliente completo, com os endereços e os nomes da região, do tipo de cobrança e do plano padrão.</summary>
    /// <param name="id">O id no servidor.</param>
    /// <returns>O cliente, ou <c>null</c> se não está no banco local.</returns>
    public ClienteLocal? ObterCliente(long id)
    {
        using var conexao = _banco.CriarConexao();
        ClienteLocal? cliente = null;
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText =
                """
                SELECT c.id, c.tipo, c.cpf_cnpj, c.nome, c.nome_fantasia, c.ativo, c.consumidor_final,
                       c.regiao_id, r.nome, c.tipo_cobranca_id, t.nome, c.plano_pagamento_id, p.nome, c.transportadora, c.fornecedor
                FROM clientes c
                LEFT JOIN regioes r ON r.id = c.regiao_id
                LEFT JOIN tipos_cobranca t ON t.id = c.tipo_cobranca_id
                LEFT JOIN planos_pagamento p ON p.id = c.plano_pagamento_id
                WHERE c.id = $id;
                """;
            comando.Parameters.AddWithValue("$id", id);
            using var leitor = comando.ExecuteReader();
            if (leitor.Read())
            {
                cliente = new ClienteLocal(
                    leitor.GetInt64(0),
                    TextoOuNulo(leitor, 1),
                    TextoOuNulo(leitor, 2),
                    leitor.GetString(3),
                    TextoOuNulo(leitor, 4),
                    leitor.GetInt64(5) != 0,
                    leitor.GetInt64(6) != 0,
                    NumeroOuNulo(leitor, 7),
                    TextoOuNulo(leitor, 8),
                    NumeroOuNulo(leitor, 9),
                    TextoOuNulo(leitor, 10),
                    NumeroOuNulo(leitor, 11),
                    TextoOuNulo(leitor, 12),
                    [],
                    leitor.GetInt64(13) != 0,
                    leitor.GetInt64(14) != 0);
            }
        }

        if (cliente is null)
        {
            return null;
        }

        var enderecos = new List<EnderecoDoCliente>();
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText =
                "SELECT id, apelido, logradouro, numero, complemento, bairro, cidade, uf, cep FROM cliente_enderecos WHERE cliente_id = $id ORDER BY id;";
            comando.Parameters.AddWithValue("$id", id);
            using var leitor = comando.ExecuteReader();
            while (leitor.Read())
            {
                enderecos.Add(new EnderecoDoCliente(
                    leitor.GetInt64(0),
                    TextoOuNulo(leitor, 1),
                    TextoOuNulo(leitor, 2),
                    TextoOuNulo(leitor, 3),
                    TextoOuNulo(leitor, 4),
                    TextoOuNulo(leitor, 5),
                    TextoOuNulo(leitor, 6),
                    TextoOuNulo(leitor, 7),
                    TextoOuNulo(leitor, 8)));
            }
        }

        return cliente with { Enderecos = enderecos };
    }

    /// <summary>
    /// Os padrões do formulário de cliente novo (gravados no fim da última sincronização), conferidos contra os cadastros locais: região, tipo de
    /// cobrança ou plano que sumiu ou ficou inativo vale como sem padrão, e o plano só vale com um tipo ao qual ele está vinculado.
    /// </summary>
    /// <returns>Os padrões que ainda valem; <see cref="PadroesDoClienteNovo.Nenhum"/> se nada foi gravado.</returns>
    public PadroesDoClienteNovo ObterPadroesDoClienteNovo()
    {
        PadroesDoClienteNovo gravados;
        using (var conexao = _banco.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText = "SELECT regiao_id, tipo_cobranca_id, plano_pagamento_id FROM padroes_cliente_novo WHERE id = 1;";
            using var leitor = comando.ExecuteReader();
            gravados = leitor.Read()
                ? new PadroesDoClienteNovo(NumeroOuNulo(leitor, 0), NumeroOuNulo(leitor, 1), NumeroOuNulo(leitor, 2))
                : PadroesDoClienteNovo.Nenhum;
        }

        var regiao = gravados.RegiaoId is { } regiaoId && ListarRegioes().Any(item => item.Id == regiaoId) ? gravados.RegiaoId : null;
        var tipo = gravados.TipoCobrancaId is { } tipoId ? ListarTiposDeCobranca().FirstOrDefault(item => item.Id == tipoId) : null;
        var plano = gravados.PlanoPagamentoId is { } planoId && tipo is not null && tipo.PlanoIds.Contains(planoId) && ListarPlanos().Any(item => item.Id == planoId)
            ? gravados.PlanoPagamentoId
            : null;

        return new PadroesDoClienteNovo(regiao, tipo?.Id, plano);
    }

    /// <summary>Acha o cliente (ativo ou não, real ou pendente de cadastro) que tem o documento. Os reais vêm primeiro.</summary>
    /// <param name="documento">O CPF ou CNPJ, com ou sem máscara.</param>
    /// <param name="exceto">Um id de cliente a ignorar (o próprio cliente pendente que está sendo corrigido); <c>null</c> não ignora ninguém.</param>
    /// <returns>O cliente, ou <c>null</c> se ninguém tem o documento (ou o documento está vazio).</returns>
    public ClienteResumo? ObterClientePorDocumento(string? documento, long? exceto = null)
    {
        var normalizado = NormalizadorDeBusca.Documento(documento);
        if (normalizado.Length == 0)
        {
            return null;
        }

        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            """
            SELECT c.id, c.nome, c.nome_fantasia, c.cpf_cnpj,
                   (SELECT e.cidade FROM cliente_enderecos e WHERE e.cliente_id = c.id ORDER BY e.id LIMIT 1),
                   c.ativo
            FROM clientes c
            WHERE c.documento_busca = $documento AND ($exceto IS NULL OR c.id <> $exceto)
            ORDER BY c.id DESC
            LIMIT 1;
            """;
        comando.Parameters.AddWithValue("$documento", normalizado);
        comando.Parameters.AddWithValue("$exceto", exceto is { } ignorado ? ignorado : DBNull.Value);
        using var leitor = comando.ExecuteReader();

        return leitor.Read()
            ? new ClienteResumo(leitor.GetInt64(0), leitor.GetString(1), TextoOuNulo(leitor, 2), TextoOuNulo(leitor, 3), TextoOuNulo(leitor, 4), leitor.GetInt64(5) != 0)
            : null;
    }

    /// <summary>Busca produtos por nome, SKU e EAN. Várias palavras valem todas (E).</summary>
    /// <param name="texto">O texto digitado; vazio devolve todos, em ordem alfabética.</param>
    /// <param name="limite">Quantos itens devolver.</param>
    /// <param name="deslocamento">Quantos itens pular (paginação).</param>
    /// <param name="incluirInativos"><c>true</c> inclui os produtos inativos.</param>
    /// <returns>A página de resultados, em ordem alfabética sem acento.</returns>
    public IReadOnlyList<ProdutoLocal> BuscarProdutos(string? texto, int limite = 50, int deslocamento = 0, bool incluirInativos = false)
    {
        var (condicao, parametros) = CondicaoDeProdutos(texto, incluirInativos);

        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            $"""
            SELECT p.id, p.sku, p.nome, p.ean, p.unidade_medida, p.ativo, p.descricao, p.imagem_url, p.secao_nome
            FROM produtos p
            {condicao}
            ORDER BY p.busca, p.id
            LIMIT $limite OFFSET $deslocamento;
            """;
        Aplicar(comando, parametros);
        comando.Parameters.AddWithValue("$limite", Math.Max(0, limite));
        comando.Parameters.AddWithValue("$deslocamento", Math.Max(0, deslocamento));

        var lista = new List<ProdutoLocal>();
        using var leitor = comando.ExecuteReader();
        while (leitor.Read())
        {
            lista.Add(LerProduto(leitor));
        }

        return lista;
    }

    /// <summary>Quantos produtos a busca encontra (sem paginação).</summary>
    /// <param name="texto">O texto digitado.</param>
    /// <param name="incluirInativos"><c>true</c> inclui os produtos inativos.</param>
    /// <returns>A contagem.</returns>
    public int ContarProdutos(string? texto, bool incluirInativos = false)
    {
        var (condicao, parametros) = CondicaoDeProdutos(texto, incluirInativos);

        return Contar($"SELECT COUNT(*) FROM produtos p {condicao};", parametros);
    }

    /// <summary>Lê um produto.</summary>
    /// <param name="id">O id no servidor.</param>
    /// <returns>O produto, ou <c>null</c> se não está no banco local.</returns>
    public ProdutoLocal? ObterProduto(long id)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT id, sku, nome, ean, unidade_medida, ativo, descricao, imagem_url, secao_nome FROM produtos WHERE id = $id;";
        comando.Parameters.AddWithValue("$id", id);
        using var leitor = comando.ExecuteReader();

        return leitor.Read() ? LerProduto(leitor) : null;
    }

    /// <summary>As empresas, em ordem alfabética.</summary>
    /// <param name="incluirInativas"><c>true</c> inclui as inativas.</param>
    /// <returns>A lista.</returns>
    public IReadOnlyList<EmpresaLocal> ListarEmpresas(bool incluirInativas = false)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            $"SELECT id, razao_social, nome_fantasia, cnpj, uf, ativo FROM empresas {(incluirInativas ? string.Empty : "WHERE ativo = 1")} ORDER BY COALESCE(NULLIF(nome_fantasia, ''), razao_social) COLLATE NOCASE, id;";
        using var leitor = comando.ExecuteReader();
        var lista = new List<EmpresaLocal>();
        while (leitor.Read())
        {
            lista.Add(new EmpresaLocal(leitor.GetInt64(0), leitor.GetString(1), TextoOuNulo(leitor, 2), TextoOuNulo(leitor, 3), TextoOuNulo(leitor, 4), leitor.GetInt64(5) != 0));
        }

        return lista;
    }

    /// <summary>As regiões, em ordem alfabética.</summary>
    /// <param name="incluirInativas"><c>true</c> inclui as inativas.</param>
    /// <returns>A lista.</returns>
    public IReadOnlyList<RegiaoLocal> ListarRegioes(bool incluirInativas = false)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = $"SELECT id, nome, acres_desc, ativo FROM regioes {(incluirInativas ? string.Empty : "WHERE ativo = 1")} ORDER BY nome COLLATE NOCASE, id;";
        using var leitor = comando.ExecuteReader();
        var lista = new List<RegiaoLocal>();
        while (leitor.Read())
        {
            lista.Add(new RegiaoLocal(leitor.GetInt64(0), leitor.GetString(1), LerDecimal(leitor.GetString(2)), leitor.GetInt64(3) != 0));
        }

        return lista;
    }

    /// <summary>Os planos de pagamento, em ordem alfabética.</summary>
    /// <param name="incluirInativos"><c>true</c> inclui os inativos.</param>
    /// <returns>A lista.</returns>
    public IReadOnlyList<PlanoDePagamentoLocal> ListarPlanos(bool incluirInativos = false)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            $"SELECT id, nome, num_parcelas, primeiro_vencimento_dias, ativo, intervalo_dias FROM planos_pagamento {(incluirInativos ? string.Empty : "WHERE ativo = 1")} ORDER BY nome COLLATE NOCASE, id;";
        using var leitor = comando.ExecuteReader();
        var lista = new List<PlanoDePagamentoLocal>();
        while (leitor.Read())
        {
            lista.Add(new PlanoDePagamentoLocal(
                leitor.GetInt64(0),
                leitor.GetString(1),
                leitor.IsDBNull(2) ? null : leitor.GetInt32(2),
                leitor.IsDBNull(3) ? null : leitor.GetInt32(3),
                leitor.GetInt64(4) != 0,
                leitor.IsDBNull(5) ? null : leitor.GetInt32(5)));
        }

        return lista;
    }

    /// <summary>Os tipos de cobrança com as empresas e os planos a que se aplicam, em ordem alfabética.</summary>
    /// <param name="incluirInativos"><c>true</c> inclui os inativos.</param>
    /// <returns>A lista.</returns>
    public IReadOnlyList<TipoDeCobrancaLocal> ListarTiposDeCobranca(bool incluirInativos = false)
    {
        using var conexao = _banco.CriarConexao();
        var empresas = LerLigacoes(conexao, "SELECT tipo_cobranca_id, empresa_id FROM tipo_cobranca_empresas ORDER BY empresa_id;");
        var planos = LerLigacoes(conexao, "SELECT tipo_cobranca_id, plano_pagamento_id FROM tipo_cobranca_planos ORDER BY plano_pagamento_id;");

        using var comando = conexao.CreateCommand();
        comando.CommandText = $"SELECT id, nome, ativo FROM tipos_cobranca {(incluirInativos ? string.Empty : "WHERE ativo = 1")} ORDER BY nome COLLATE NOCASE, id;";
        using var leitor = comando.ExecuteReader();
        var lista = new List<TipoDeCobrancaLocal>();
        while (leitor.Read())
        {
            var id = leitor.GetInt64(0);
            lista.Add(new TipoDeCobrancaLocal(
                id,
                leitor.GetString(1),
                leitor.GetInt64(2) != 0,
                empresas.TryGetValue(id, out var deEmpresas) ? deEmpresas : [],
                planos.TryGetValue(id, out var dePlanos) ? dePlanos : []));
        }

        return lista;
    }

    private static Dictionary<long, IReadOnlyList<long>> LerLigacoes(SqliteConnection conexao, string sql)
    {
        var porTipo = new Dictionary<long, List<long>>();
        using var comando = conexao.CreateCommand();
        comando.CommandText = sql;
        using var leitor = comando.ExecuteReader();
        while (leitor.Read())
        {
            var tipo = leitor.GetInt64(0);
            if (!porTipo.TryGetValue(tipo, out var lista))
            {
                lista = [];
                porTipo[tipo] = lista;
            }

            lista.Add(leitor.GetInt64(1));
        }

        return porTipo.ToDictionary(par => par.Key, par => (IReadOnlyList<long>)par.Value);
    }

    private static ProdutoLocal LerProduto(SqliteDataReader leitor) =>
        new(
            leitor.GetInt64(0),
            TextoOuNulo(leitor, 1),
            leitor.GetString(2),
            TextoOuNulo(leitor, 3),
            TextoOuNulo(leitor, 4),
            leitor.GetInt64(5) != 0,
            TextoOuNulo(leitor, 6),
            TextoOuNulo(leitor, 7),
            TextoOuNulo(leitor, 8));

    private static string? TextoOuNulo(SqliteDataReader leitor, int coluna) => leitor.IsDBNull(coluna) ? null : leitor.GetString(coluna);

    private static long? NumeroOuNulo(SqliteDataReader leitor, int coluna) => leitor.IsDBNull(coluna) ? null : leitor.GetInt64(coluna);

    private static decimal LerDecimal(string texto) => decimal.Parse(texto, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    private static void Aplicar(SqliteCommand comando, IReadOnlyList<(string Nome, object Valor)> parametros)
    {
        foreach (var (nome, valor) in parametros)
        {
            comando.Parameters.AddWithValue(nome, valor);
        }
    }

    private int Contar(string sql, IReadOnlyList<(string Nome, object Valor)> parametros)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = sql;
        Aplicar(comando, parametros);

        return Convert.ToInt32(comando.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Escapa os curingas do LIKE (a consulta usa <c>ESCAPE '\'</c>).</summary>
    private static string Escapar(string texto) =>
        texto.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private static (string Condicao, List<(string Nome, object Valor)> Parametros) CondicaoDeClientes(string? texto, bool incluirInativos, bool apenasTransportadoras = false, bool apenasPendentes = false, bool apenasFornecedores = false)
    {
        var condicoes = new List<string>();
        var parametros = new List<(string, object)>();
        if (!incluirInativos)
        {
            condicoes.Add("c.ativo = 1");
        }

        if (apenasPendentes)
        {
            condicoes.Add("c.id < 0");
        }

        if (apenasTransportadoras)
        {
            condicoes.Add("c.transportadora = 1");
        }

        if (apenasFornecedores)
        {
            condicoes.Add("c.fornecedor = 1");
        }

        var indice = 0;
        foreach (var palavra in NormalizadorDeBusca.Texto(texto).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var alternativas = new StringBuilder($"c.busca LIKE $b{indice} ESCAPE '\\'");
            parametros.Add(($"$b{indice}", "%" + Escapar(palavra) + "%"));

            var documento = NormalizadorDeBusca.Documento(palavra);
            if (documento.Any(char.IsAsciiDigit))
            {
                alternativas.Append($" OR c.documento_busca LIKE $d{indice} ESCAPE '\\'");
                parametros.Add(($"$d{indice}", "%" + documento + "%"));
            }

            if (palavra.Length <= 18 && palavra.All(char.IsAsciiDigit))
            {
                alternativas.Append($" OR c.id = $i{indice}");
                parametros.Add(($"$i{indice}", long.Parse(palavra, CultureInfo.InvariantCulture)));
            }

            condicoes.Add($"({alternativas})");
            indice++;
        }

        return (condicoes.Count == 0 ? string.Empty : "WHERE " + string.Join(" AND ", condicoes), parametros);
    }

    private static (string Condicao, List<(string Nome, object Valor)> Parametros) CondicaoDeProdutos(string? texto, bool incluirInativos)
    {
        var condicoes = new List<string>();
        var parametros = new List<(string, object)>();
        if (!incluirInativos)
        {
            condicoes.Add("p.ativo = 1");
        }

        var indice = 0;
        foreach (var palavra in NormalizadorDeBusca.Texto(texto).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            condicoes.Add($"p.busca LIKE $b{indice} ESCAPE '\\'");
            parametros.Add(($"$b{indice}", "%" + Escapar(palavra) + "%"));
            indice++;
        }

        return (condicoes.Count == 0 ? string.Empty : "WHERE " + string.Join(" AND ", condicoes), parametros);
    }
}
