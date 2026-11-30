using System;
using System.Collections.Generic;
using System.Globalization;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Dados;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>
/// A parte do banco local que é do acompanhamento dos pedidos enviados: quais pedidos ainda se consulta, o status que o servidor devolveu, a mudança que
/// o vendedor ainda não viu e o pedido que o servidor deixou de mostrar. Cada operação abre a sua própria conexão e muda uma linha só, com a situação
/// "enviado" na condição. Nunca apaga um pedido. Datas em UTC, no mesmo formato do restante (comparáveis como texto); valores monetários em texto decimal.
/// </summary>
public sealed class RepositorioDoAcompanhamento
{
    private const string CondicaoDeTerminal = "lower(trim(COALESCE(servidor_status, ''))) IN ('concluido', 'cancelado')";

    private readonly BancoLocal _banco;

    /// <summary>Cria o repositório sobre o banco local.</summary>
    /// <param name="banco">O banco local (já aberto, com a migração 5).</param>
    public RepositorioDoAcompanhamento(BancoLocal banco)
    {
        ArgumentNullException.ThrowIfNull(banco);

        _banco = banco;
    }

    /// <summary>
    /// Os pedidos que o ciclo consulta: enviados, com o id do servidor, que o servidor ainda mostra (sem 404), com status não terminal (um valor que esta
    /// versão não conhece conta como não terminal) e enviados nos últimos 60 dias. Do que está há mais tempo sem atualização (nunca atualizado primeiro)
    /// para o mais recente, e no máximo <paramref name="limite"/>.
    /// </summary>
    /// <param name="agora">O instante de agora (UTC).</param>
    /// <param name="limite">Quantos pedidos, no máximo.</param>
    /// <returns>Os pedidos, na ordem de consulta.</returns>
    public IReadOnlyList<PedidoParaAcompanhar> ListarParaAcompanhar(DateTimeOffset agora, int limite)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            $"""
            SELECT id, numero_local, servidor_pedido_id, servidor_status
            FROM pedidos_locais
            WHERE situacao = 'enviado'
              AND servidor_pedido_id IS NOT NULL
              AND servidor_nao_encontrado = 0
              AND NOT ({CondicaoDeTerminal})
              AND enviado_em >= $desde
            ORDER BY servidor_status_atualizado_em IS NOT NULL, servidor_status_atualizado_em, enviado_em, numero_local
            LIMIT $limite;
            """;
        comando.Parameters.AddWithValue("$desde", TextoDoInstante(agora - AcompanhadorDePedidos.JanelaDeAcompanhamento));
        comando.Parameters.AddWithValue("$limite", Math.Max(0, limite));

        var pedidos = new List<PedidoParaAcompanhar>();
        using var leitor = comando.ExecuteReader();
        while (leitor.Read())
        {
            pedidos.Add(new PedidoParaAcompanhar(Guid.Parse(leitor.GetString(0)), leitor.GetInt32(1), leitor.GetInt64(2), leitor.IsDBNull(3) ? null : leitor.GetString(3)));
        }

        return pedidos;
    }

    /// <summary>
    /// Grava o que o servidor devolveu de um pedido. Se o status mudou, guarda o anterior, o instante e marca a mudança como "não vista"; se não mudou,
    /// só atualiza a data da consulta (e o motivo do bloqueio e o total, que o servidor pode ter ajustado). Nunca desmarca uma mudança ainda não vista.
    /// </summary>
    /// <param name="id">O UUID do pedido.</param>
    /// <param name="consultado">O que o servidor devolveu.</param>
    /// <param name="agora">O instante da consulta (UTC).</param>
    /// <returns>O que foi gravado.</returns>
    public RegistroDaConsulta Registrar(Guid id, StatusConsultado consultado, DateTimeOffset agora)
    {
        ArgumentNullException.ThrowIfNull(consultado);

        using var conexao = _banco.CriarConexao();
        using var transacao = conexao.BeginTransaction();

        string? anterior;
        using (var leitura = conexao.CreateCommand())
        {
            leitura.Transaction = transacao;
            leitura.CommandText = "SELECT servidor_status FROM pedidos_locais WHERE id = $id AND situacao = 'enviado';";
            leitura.Parameters.AddWithValue("$id", TextoDoId(id));
            using var leitor = leitura.ExecuteReader();
            if (!leitor.Read())
            {
                return new RegistroDaConsulta(false, false, null, null);
            }

            anterior = leitor.IsDBNull(0) ? null : leitor.GetString(0);
        }

        var novo = StatusDoServidor.Normalizar(consultado.Status);
        var antigo = StatusDoServidor.Normalizar(anterior);
        var mudou = antigo.Length > 0 && !string.Equals(antigo, novo, StringComparison.Ordinal);

        using (var gravar = conexao.CreateCommand())
        {
            gravar.Transaction = transacao;
            gravar.CommandText =
                """
                UPDATE pedidos_locais
                SET servidor_status = $status,
                    servidor_motivo_bloqueio = $motivo,
                    servidor_total = COALESCE($total, servidor_total),
                    servidor_status_atualizado_em = $agora,
                    servidor_nao_encontrado = 0,
                    servidor_status_anterior = CASE WHEN $mudou = 1 THEN $anterior ELSE servidor_status_anterior END,
                    servidor_status_mudou_em = CASE WHEN $mudou = 1 THEN $agora ELSE servidor_status_mudou_em END,
                    servidor_status_visto = CASE WHEN $mudou = 1 THEN 0 ELSE servidor_status_visto END
                WHERE id = $id AND situacao = 'enviado';
                """;
            gravar.Parameters.AddWithValue("$id", TextoDoId(id));
            gravar.Parameters.AddWithValue("$status", novo);
            gravar.Parameters.AddWithValue("$motivo", (object?)consultado.MotivoBloqueio ?? DBNull.Value);
            gravar.Parameters.AddWithValue("$total", consultado.Total is { } total ? total.ToString(CultureInfo.InvariantCulture) : DBNull.Value);
            gravar.Parameters.AddWithValue("$agora", TextoDoInstante(agora));
            gravar.Parameters.AddWithValue("$mudou", mudou ? 1 : 0);
            gravar.Parameters.AddWithValue("$anterior", antigo);
            gravar.ExecuteNonQuery();
        }

        transacao.Commit();

        return new RegistroDaConsulta(true, mudou, antigo, novo);
    }

    /// <summary>Marca que o servidor não mostra mais o pedido (404): ele deixa de ser consultado. Não apaga nem altera mais nada do pedido.</summary>
    /// <param name="id">O UUID do pedido.</param>
    /// <param name="agora">O instante da consulta (UTC).</param>
    /// <returns><c>true</c> se marcou.</returns>
    public bool MarcarNaoEncontrado(Guid id, DateTimeOffset agora)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            "UPDATE pedidos_locais SET servidor_nao_encontrado = 1, servidor_status_atualizado_em = $agora WHERE id = $id AND situacao = 'enviado';";
        comando.Parameters.AddWithValue("$id", TextoDoId(id));
        comando.Parameters.AddWithValue("$agora", TextoDoInstante(agora));

        return comando.ExecuteNonQuery() > 0;
    }

    /// <summary>Marca a última mudança de status do pedido como vista pelo vendedor (abrir o detalhe faz isto).</summary>
    /// <param name="id">O UUID do pedido.</param>
    /// <returns><c>true</c> se havia uma mudança não vista.</returns>
    public bool MarcarComoVisto(Guid id)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "UPDATE pedidos_locais SET servidor_status_visto = 1 WHERE id = $id AND servidor_status_visto = 0;";
        comando.Parameters.AddWithValue("$id", TextoDoId(id));

        return comando.ExecuteNonQuery() > 0;
    }

    /// <summary>As mudanças de status que o vendedor ainda não viu, da mais recente para a mais antiga.</summary>
    /// <returns>As mudanças.</returns>
    public IReadOnlyList<MudancaDeStatus> ListarMudancasNaoVistas()
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            """
            SELECT id, numero_local, servidor_status_anterior, servidor_status, servidor_motivo_bloqueio, servidor_status_mudou_em
            FROM pedidos_locais
            WHERE situacao = 'enviado' AND servidor_status_visto = 0
            ORDER BY servidor_status_mudou_em DESC, numero_local DESC;
            """;

        var mudancas = new List<MudancaDeStatus>();
        using var leitor = comando.ExecuteReader();
        while (leitor.Read())
        {
            mudancas.Add(new MudancaDeStatus(
                Guid.Parse(leitor.GetString(0)),
                leitor.GetInt32(1),
                leitor.IsDBNull(2) ? null : leitor.GetString(2),
                leitor.IsDBNull(3) ? null : leitor.GetString(3),
                leitor.IsDBNull(4) ? null : leitor.GetString(4),
                leitor.IsDBNull(5) ? null : LerInstante(leitor.GetString(5))));
        }

        return mudancas;
    }

    /// <summary>Quantos pedidos enviados estão Bloqueados ou Pendentes no servidor e ainda são acompanhados.</summary>
    /// <returns>A contagem.</returns>
    public int ContarAguardandoLiberacao()
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            """
            SELECT COUNT(*) FROM pedidos_locais
            WHERE situacao = 'enviado' AND servidor_nao_encontrado = 0 AND lower(trim(COALESCE(servidor_status, ''))) IN ('bloqueado', 'pendente');
            """;

        return Convert.ToInt32(comando.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static string TextoDoId(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    private static string TextoDoInstante(DateTimeOffset instante) => instante.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset LerInstante(string texto) =>
        DateTimeOffset.Parse(texto, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal);
}
