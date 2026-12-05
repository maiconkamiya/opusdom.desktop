using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Dados;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>O estado de sincronização de uma entidade, como está em <c>sincronizacao_entidade</c>.</summary>
/// <param name="Entidade">O nome da entidade.</param>
/// <param name="MarcaLocal">A <c>ultima_versao</c> do manifesto lida antes do último delta que terminou sem erro.</param>
/// <param name="UltimaSincronizacaoEm">Quando a entidade foi conferida com o servidor pela última vez.</param>
/// <param name="TotalServidor">O <c>total</c> do manifesto nessa conferência.</param>
/// <param name="Situacao">A situação.</param>
internal sealed record EstadoDaEntidade(string Entidade, string? MarcaLocal, DateTimeOffset? UltimaSincronizacaoEm, int? TotalServidor, SituacaoDaEntidade Situacao);

/// <summary>Grava e lê os cadastros no banco local. Cada página do servidor entra numa transação; só nomes de entidade conhecidos viram SQL.</summary>
internal sealed class RepositorioDeCadastros
{
    private readonly BancoLocal _banco;

    public RepositorioDeCadastros(BancoLocal banco) => _banco = banco;

    public EstadoDaEntidade LerEstado(string entidade)
    {
        Validar(entidade);

        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT entidade, marca_local, ultima_sincronizacao_em, total_servidor, situacao FROM sincronizacao_entidade WHERE entidade = $entidade;";
        comando.Parameters.AddWithValue("$entidade", entidade);
        using var leitor = comando.ExecuteReader();

        return leitor.Read() ? LerLinhaDeEstado(leitor) : new EstadoDaEntidade(entidade, null, null, null, SituacaoDaEntidade.Nunca);
    }

    public IReadOnlyList<EstadoDaEntidade> LerEstados()
    {
        var porNome = new Dictionary<string, EstadoDaEntidade>(StringComparer.Ordinal);
        using (var conexao = _banco.CriarConexao())
        {
            using var comando = conexao.CreateCommand();
            comando.CommandText = "SELECT entidade, marca_local, ultima_sincronizacao_em, total_servidor, situacao FROM sincronizacao_entidade;";
            using var leitor = comando.ExecuteReader();
            while (leitor.Read())
            {
                var estado = LerLinhaDeEstado(leitor);
                porNome[estado.Entidade] = estado;
            }
        }

        var estados = new List<EstadoDaEntidade>();
        foreach (var entidade in Entidades.Todas)
        {
            estados.Add(porNome.TryGetValue(entidade, out var gravado) ? gravado : new EstadoDaEntidade(entidade, null, null, null, SituacaoDaEntidade.Nunca));
        }

        return estados;
    }

    public void GravarEstado(EstadoDaEntidade estado)
    {
        Validar(estado.Entidade);

        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            """
            INSERT INTO sincronizacao_entidade (entidade, marca_local, ultima_sincronizacao_em, total_servidor, situacao)
            VALUES ($entidade, $marca, $em, $total, $situacao)
            ON CONFLICT(entidade) DO UPDATE SET
                marca_local = excluded.marca_local,
                ultima_sincronizacao_em = excluded.ultima_sincronizacao_em,
                total_servidor = excluded.total_servidor,
                situacao = excluded.situacao;
            """;
        comando.Parameters.AddWithValue("$entidade", estado.Entidade);
        comando.Parameters.AddWithValue("$marca", (object?)estado.MarcaLocal ?? DBNull.Value);
        comando.Parameters.AddWithValue("$em", estado.UltimaSincronizacaoEm is { } em ? (object)em.ToString("O", CultureInfo.InvariantCulture) : DBNull.Value);
        comando.Parameters.AddWithValue("$total", estado.TotalServidor is { } total ? (object)total : DBNull.Value);
        comando.Parameters.AddWithValue("$situacao", SituacaoDaEntidadeTexto.Para(estado.Situacao));
        comando.ExecuteNonQuery();
    }

    /// <summary>
    /// Quantos itens ativos o servidor entregou. Id não positivo é cadastro feito só neste computador (cliente novo ainda não cadastrado no servidor) e
    /// fica fora da conta: a contagem é comparada com o <c>total</c> do manifesto e a reconciliação nunca trata esse item como "sobrou".
    /// </summary>
    public int ContarAtivos(string entidade)
    {
        Validar(entidade);

        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = $"SELECT COUNT(*) FROM {entidade} WHERE ativo = 1 AND id > 0;";

        return Convert.ToInt32(comando.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Os ids ativos que vieram do servidor (positivos). Ver <see cref="ContarAtivos"/>.</summary>
    public HashSet<long> IdsAtivos(string entidade)
    {
        Validar(entidade);

        var ids = new HashSet<long>();
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = $"SELECT id FROM {entidade} WHERE ativo = 1 AND id > 0;";
        using var leitor = comando.ExecuteReader();
        while (leitor.Read())
        {
            ids.Add(leitor.GetInt64(0));
        }

        return ids;
    }

    /// <summary>Grava (upsert por id) uma página de itens numa transação só. Uma falha desfaz a página inteira.</summary>
    public void GravarPagina(string entidade, IReadOnlyList<JsonElement> itens)
    {
        Validar(entidade);
        if (itens.Count == 0)
        {
            return;
        }

        using var conexao = _banco.CriarConexao();
        using var transacao = conexao.BeginTransaction();
        try
        {
            switch (entidade)
            {
                case Entidades.Empresas:
                    GravarEmpresas(conexao, transacao, itens);
                    break;
                case Entidades.Regioes:
                    GravarRegioes(conexao, transacao, itens);
                    break;
                case Entidades.TiposCobranca:
                    GravarTiposDeCobranca(conexao, transacao, itens);
                    break;
                case Entidades.PlanosPagamento:
                    GravarPlanos(conexao, transacao, itens);
                    break;
                case Entidades.Clientes:
                    GravarClientes(conexao, transacao, itens);
                    break;
                case Entidades.Produtos:
                    GravarProdutos(conexao, transacao, itens);
                    break;
                case Entidades.Precos:
                    GravarPrecos(conexao, transacao, itens);
                    break;
            }

            transacao.Commit();
        }
        catch
        {
            transacao.Rollback();
            throw;
        }
    }

    /// <summary>Grava os padrões do cliente novo (região, tipo de cobrança e plano que o formulário já traz escolhidos), numa linha só.</summary>
    public void GravarPadroes(PadroesDoClienteNovo padroes, DateTimeOffset agora)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            """
            INSERT INTO padroes_cliente_novo (id, regiao_id, tipo_cobranca_id, plano_pagamento_id, atualizado_em)
            VALUES (1, $regiao, $tipo, $plano, $em)
            ON CONFLICT(id) DO UPDATE SET regiao_id = excluded.regiao_id, tipo_cobranca_id = excluded.tipo_cobranca_id,
                plano_pagamento_id = excluded.plano_pagamento_id, atualizado_em = excluded.atualizado_em;
            """;
        comando.Parameters.AddWithValue("$regiao", padroes.RegiaoId is { } regiao ? regiao : DBNull.Value);
        comando.Parameters.AddWithValue("$tipo", padroes.TipoCobrancaId is { } tipo ? tipo : DBNull.Value);
        comando.Parameters.AddWithValue("$plano", padroes.PlanoPagamentoId is { } plano ? plano : DBNull.Value);
        comando.Parameters.AddWithValue("$em", agora.ToString("O", CultureInfo.InvariantCulture));
        comando.ExecuteNonQuery();
    }

    /// <summary>Apaga os itens (e, em cascata, os endereços e as ligações deles). Devolve quantos foram apagados.</summary>
    public int Remover(string entidade, IReadOnlyCollection<long> ids)
    {
        Validar(entidade);
        if (ids.Count == 0)
        {
            return 0;
        }

        using var conexao = _banco.CriarConexao();
        using var transacao = conexao.BeginTransaction();
        var apagados = 0;
        try
        {
            using var comando = new ComandoPreparado(conexao, transacao, $"DELETE FROM {entidade} WHERE id = $id;");
            foreach (var id in ids)
            {
                apagados += comando.Executar(("$id", id));
            }

            transacao.Commit();
        }
        catch
        {
            transacao.Rollback();
            throw;
        }

        return apagados;
    }

    private static EstadoDaEntidade LerLinhaDeEstado(SqliteDataReader leitor) =>
        new(
            leitor.GetString(0),
            leitor.IsDBNull(1) ? null : leitor.GetString(1),
            leitor.IsDBNull(2) ? null : DateTimeOffset.Parse(leitor.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            leitor.IsDBNull(3) ? null : leitor.GetInt32(3),
            SituacaoDaEntidadeTexto.De(leitor.GetString(4)));

    private static void Validar(string entidade)
    {
        if (!Entidades.Existe(entidade))
        {
            throw new ArgumentException("Entidade desconhecida.", nameof(entidade));
        }
    }

    private static void GravarEmpresas(SqliteConnection conexao, SqliteTransaction transacao, IReadOnlyList<JsonElement> itens)
    {
        using var comando = new ComandoPreparado(
            conexao,
            transacao,
            """
            INSERT INTO empresas (id, razao_social, nome_fantasia, cnpj, uf, ativo)
            VALUES ($id, $razao, $fantasia, $cnpj, $uf, $ativo)
            ON CONFLICT(id) DO UPDATE SET razao_social = excluded.razao_social, nome_fantasia = excluded.nome_fantasia,
                cnpj = excluded.cnpj, uf = excluded.uf, ativo = excluded.ativo;
            """);
        foreach (var item in itens)
        {
            comando.Executar(
                ("$id", ItemJson.Id(item)),
                ("$razao", ItemJson.TextoObrigatorio(item, "razao_social")),
                ("$fantasia", ItemJson.Texto(item, "nome_fantasia")),
                ("$cnpj", ItemJson.Texto(item, "cnpj")),
                ("$uf", ItemJson.Texto(item, "uf")),
                ("$ativo", Ativo(item)));
        }
    }

    private static void GravarRegioes(SqliteConnection conexao, SqliteTransaction transacao, IReadOnlyList<JsonElement> itens)
    {
        using var comando = new ComandoPreparado(
            conexao,
            transacao,
            """
            INSERT INTO regioes (id, nome, acres_desc, ativo) VALUES ($id, $nome, $acres, $ativo)
            ON CONFLICT(id) DO UPDATE SET nome = excluded.nome, acres_desc = excluded.acres_desc, ativo = excluded.ativo;
            """);
        foreach (var item in itens)
        {
            comando.Executar(
                ("$id", ItemJson.Id(item)),
                ("$nome", ItemJson.TextoObrigatorio(item, "nome")),
                ("$acres", ItemJson.Decimal(item, "acres_desc") ?? "0"),
                ("$ativo", Ativo(item)));
        }
    }

    private static void GravarPlanos(SqliteConnection conexao, SqliteTransaction transacao, IReadOnlyList<JsonElement> itens)
    {
        using var comando = new ComandoPreparado(
            conexao,
            transacao,
            """
            INSERT INTO planos_pagamento (id, nome, num_parcelas, primeiro_vencimento_dias, ativo, intervalo_dias)
            VALUES ($id, $nome, $parcelas, $dias, $ativo, $intervalo)
            ON CONFLICT(id) DO UPDATE SET nome = excluded.nome, num_parcelas = excluded.num_parcelas,
                primeiro_vencimento_dias = excluded.primeiro_vencimento_dias, ativo = excluded.ativo, intervalo_dias = excluded.intervalo_dias;
            """);
        foreach (var item in itens)
        {
            comando.Executar(
                ("$id", ItemJson.Id(item)),
                ("$nome", ItemJson.TextoObrigatorio(item, "nome")),
                ("$parcelas", ItemJson.Inteiro(item, "num_parcelas")),
                ("$dias", ItemJson.Inteiro(item, "primeiro_vencimento_dias")),
                ("$ativo", Ativo(item)),
                ("$intervalo", ItemJson.Inteiro(item, "intervalo_dias")));
        }
    }

    private static void GravarTiposDeCobranca(SqliteConnection conexao, SqliteTransaction transacao, IReadOnlyList<JsonElement> itens)
    {
        using var tipo = new ComandoPreparado(
            conexao,
            transacao,
            """
            INSERT INTO tipos_cobranca (id, nome, ativo) VALUES ($id, $nome, $ativo)
            ON CONFLICT(id) DO UPDATE SET nome = excluded.nome, ativo = excluded.ativo;
            """);
        using var apagarEmpresas = new ComandoPreparado(conexao, transacao, "DELETE FROM tipo_cobranca_empresas WHERE tipo_cobranca_id = $id;");
        using var apagarPlanos = new ComandoPreparado(conexao, transacao, "DELETE FROM tipo_cobranca_planos WHERE tipo_cobranca_id = $id;");
        using var inserirEmpresa = new ComandoPreparado(conexao, transacao, "INSERT OR IGNORE INTO tipo_cobranca_empresas (tipo_cobranca_id, empresa_id) VALUES ($id, $empresa);");
        using var inserirPlano = new ComandoPreparado(conexao, transacao, "INSERT OR IGNORE INTO tipo_cobranca_planos (tipo_cobranca_id, plano_pagamento_id) VALUES ($id, $plano);");

        foreach (var item in itens)
        {
            var id = ItemJson.Id(item);
            tipo.Executar(("$id", id), ("$nome", ItemJson.TextoObrigatorio(item, "nome")), ("$ativo", Ativo(item)));

            // As ligações são refeitas a cada delta: o servidor manda a lista inteira.
            apagarEmpresas.Executar(("$id", id));
            apagarPlanos.Executar(("$id", id));
            foreach (var empresa in ItemJson.ListaDeIds(item, "empresa_ids"))
            {
                inserirEmpresa.Executar(("$id", id), ("$empresa", empresa));
            }

            foreach (var plano in ItemJson.ListaDeIds(item, "plano_ids"))
            {
                inserirPlano.Executar(("$id", id), ("$plano", plano));
            }
        }
    }

    private static void GravarClientes(SqliteConnection conexao, SqliteTransaction transacao, IReadOnlyList<JsonElement> itens)
    {
        using var cliente = new ComandoPreparado(
            conexao,
            transacao,
            """
            INSERT INTO clientes (id, tipo, cpf_cnpj, documento_busca, nome, nome_fantasia, busca, regiao_id, tipo_cobranca_id, plano_pagamento_id, consumidor_final, ativo,
                                  transportadora, fornecedor)
            VALUES ($id, $tipo, $documento, $documento_busca, $nome, $fantasia, $busca, $regiao, $tipo_cobranca, $plano, $consumidor_final, $ativo,
                    $transportadora, $fornecedor)
            ON CONFLICT(id) DO UPDATE SET tipo = excluded.tipo, cpf_cnpj = excluded.cpf_cnpj, documento_busca = excluded.documento_busca,
                nome = excluded.nome, nome_fantasia = excluded.nome_fantasia, busca = excluded.busca, regiao_id = excluded.regiao_id,
                tipo_cobranca_id = excluded.tipo_cobranca_id, plano_pagamento_id = excluded.plano_pagamento_id,
                consumidor_final = excluded.consumidor_final, ativo = excluded.ativo,
                transportadora = excluded.transportadora, fornecedor = excluded.fornecedor;
            """);
        using var apagarEnderecos = new ComandoPreparado(conexao, transacao, "DELETE FROM cliente_enderecos WHERE cliente_id = $id;");
        using var endereco = new ComandoPreparado(
            conexao,
            transacao,
            """
            INSERT OR REPLACE INTO cliente_enderecos (id, cliente_id, apelido, logradouro, numero, complemento, bairro, cidade, uf, cep)
            VALUES ($id, $cliente, $apelido, $logradouro, $numero, $complemento, $bairro, $cidade, $uf, $cep);
            """);

        foreach (var item in itens)
        {
            var id = ItemJson.Id(item);
            var nome = ItemJson.TextoObrigatorio(item, "nome");
            var fantasia = ItemJson.Texto(item, "nome_fantasia");
            var documento = ItemJson.Texto(item, "cpf_cnpj");
            cliente.Executar(
                ("$id", id),
                ("$tipo", ItemJson.Texto(item, "tipo")),
                ("$documento", documento),
                ("$documento_busca", NormalizadorDeBusca.Documento(documento)),
                ("$nome", nome),
                ("$fantasia", fantasia),
                ("$busca", NormalizadorDeBusca.Texto(nome + " " + fantasia)),
                ("$regiao", ItemJson.IdOuNulo(item, "regiao_id")),
                ("$tipo_cobranca", ItemJson.IdOuNulo(item, "tipo_cobranca_id")),
                ("$plano", ItemJson.IdOuNulo(item, "plano_pagamento_id")),
                ("$consumidor_final", ItemJson.Booleano(item, "consumidor_final", false) ? 1L : 0L),
                ("$ativo", Ativo(item)),
                ("$transportadora", ItemJson.Booleano(item, "transportadora", false) ? 1L : 0L),
                ("$fornecedor", ItemJson.Booleano(item, "fornecedor", false) ? 1L : 0L));

            apagarEnderecos.Executar(("$id", id));
            if (item.TryGetProperty("enderecos", out var enderecos) && enderecos.ValueKind == JsonValueKind.Array)
            {
                foreach (var linha in enderecos.EnumerateArray())
                {
                    endereco.Executar(
                        ("$id", ItemJson.Id(linha)),
                        ("$cliente", id),
                        ("$apelido", ItemJson.Texto(linha, "apelido") ?? ItemJson.Texto(linha, "descricao")),
                        ("$logradouro", ItemJson.Texto(linha, "logradouro")),
                        ("$numero", ItemJson.Texto(linha, "numero")),
                        ("$complemento", ItemJson.Texto(linha, "complemento")),
                        ("$bairro", ItemJson.Texto(linha, "bairro")),
                        ("$cidade", ItemJson.Texto(linha, "cidade")),
                        ("$uf", ItemJson.Texto(linha, "uf")),
                        ("$cep", ItemJson.Texto(linha, "cep")));
                }
            }
        }
    }

    private static void GravarProdutos(SqliteConnection conexao, SqliteTransaction transacao, IReadOnlyList<JsonElement> itens)
    {
        using var comando = new ComandoPreparado(
            conexao,
            transacao,
            """
            INSERT INTO produtos (id, sku, nome, ean, unidade_medida, busca, ativo, descricao, imagem_url, secao_nome)
            VALUES ($id, $sku, $nome, $ean, $unidade, $busca, $ativo, $descricao, $imagem, $secao)
            ON CONFLICT(id) DO UPDATE SET sku = excluded.sku, nome = excluded.nome, ean = excluded.ean,
                unidade_medida = excluded.unidade_medida, busca = excluded.busca, ativo = excluded.ativo,
                descricao = excluded.descricao, imagem_url = excluded.imagem_url, secao_nome = excluded.secao_nome;
            """);
        foreach (var item in itens)
        {
            var sku = ItemJson.Texto(item, "sku");
            var nome = ItemJson.TextoObrigatorio(item, "nome");
            var ean = ItemJson.Texto(item, "ean");
            comando.Executar(
                ("$id", ItemJson.Id(item)),
                ("$sku", sku),
                ("$nome", nome),
                ("$ean", ean),
                ("$unidade", ItemJson.Texto(item, "unidade_medida")),
                ("$busca", NormalizadorDeBusca.Texto($"{nome} {sku} {ean}")),
                ("$ativo", Ativo(item)),
                ("$descricao", ItemJson.Texto(item, "descricao")),
                ("$imagem", ItemJson.Texto(item, "imagem_url")),
                ("$secao", ItemJson.Texto(item, "secao_nome")));
        }
    }

    private static void GravarPrecos(SqliteConnection conexao, SqliteTransaction transacao, IReadOnlyList<JsonElement> itens)
    {
        using var comando = new ComandoPreparado(
            conexao,
            transacao,
            """
            INSERT INTO precos (id, empresa_id, regiao_id, produto_id, preco_venda, preco_minimo, desconto_max_percentual, ativo)
            VALUES ($id, $empresa, $regiao, $produto, $venda, $minimo, $desconto, $ativo)
            ON CONFLICT(id) DO UPDATE SET empresa_id = excluded.empresa_id, regiao_id = excluded.regiao_id, produto_id = excluded.produto_id,
                preco_venda = excluded.preco_venda, preco_minimo = excluded.preco_minimo,
                desconto_max_percentual = excluded.desconto_max_percentual, ativo = excluded.ativo;
            """);
        foreach (var item in itens)
        {
            comando.Executar(
                ("$id", ItemJson.Id(item)),
                ("$empresa", ItemJson.Id(item, "empresa_id")),
                ("$regiao", ItemJson.IdOuNulo(item, "regiao_id")),
                ("$produto", ItemJson.Id(item, "produto_id")),
                ("$venda", ItemJson.Decimal(item, "preco_venda") ?? "0"),
                ("$minimo", ItemJson.Decimal(item, "preco_minimo")),
                ("$desconto", ItemJson.Decimal(item, "desconto_max_percentual")),
                ("$ativo", Ativo(item)));
        }
    }

    private static long Ativo(JsonElement item) => ItemJson.Booleano(item, "ativo", true) ? 1L : 0L;

    /// <summary>Um comando SQL com parâmetros nomeados, reaproveitado para cada item da página.</summary>
    private sealed class ComandoPreparado : IDisposable
    {
        private readonly SqliteCommand _comando;

        public ComandoPreparado(SqliteConnection conexao, SqliteTransaction transacao, string sql)
        {
            _comando = conexao.CreateCommand();
            _comando.Transaction = transacao;
            _comando.CommandText = sql;
        }

        public int Executar(params (string Nome, object? Valor)[] parametros)
        {
            foreach (var (nome, valor) in parametros)
            {
                if (_comando.Parameters.Contains(nome))
                {
                    _comando.Parameters[nome].Value = valor ?? DBNull.Value;
                }
                else
                {
                    _comando.Parameters.AddWithValue(nome, valor ?? DBNull.Value);
                }
            }

            return _comando.ExecuteNonQuery();
        }

        public void Dispose() => _comando.Dispose();
    }
}
