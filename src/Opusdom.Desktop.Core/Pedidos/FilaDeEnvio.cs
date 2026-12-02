using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Dados;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>
/// A parte do banco local que é da fila de envio: quem está pronto para sair, a marca "enviando" (gravada <b>antes</b> da chamada), a volta para a fila
/// depois de uma falha transitória, o pedido aceito e o pedido recusado. Cada operação abre a sua própria conexão e muda uma linha só, com a situação
/// esperada na condição, então um pedido que o vendedor reabriu ou excluiu no meio do caminho nunca é atropelado. Datas em UTC, no mesmo formato do
/// repositório (comparáveis como texto); valores monetários em texto decimal.
/// </summary>
public sealed class FilaDeEnvio
{
    private readonly BancoLocal _banco;

    /// <summary>Cria a fila sobre o banco local.</summary>
    /// <param name="banco">O banco local (já aberto, com a migração 4).</param>
    public FilaDeEnvio(BancoLocal banco)
    {
        ArgumentNullException.ThrowIfNull(banco);

        _banco = banco;
    }

    /// <summary>Lê o que a fila guarda de um pedido.</summary>
    /// <param name="id">O UUID do pedido.</param>
    /// <returns>O estado, ou <c>null</c> se o pedido não existe neste computador.</returns>
    public EstadoDoEnvio? Obter(Guid id)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            """
            SELECT chave_idempotencia, tentativas, proxima_tentativa_em, ultimo_erro, enviado_em, servidor_pedido_id, servidor_status, servidor_motivo_bloqueio,
                   servidor_total, recusa_codigo, recusa_mensagem, recusa_erros_json, recusa_preco_minimo, recusa_preco_final,
                   servidor_status_anterior, servidor_status_mudou_em, servidor_status_atualizado_em, servidor_nao_encontrado, servidor_status_visto
            FROM pedidos_locais WHERE id = $id;
            """;
        comando.Parameters.AddWithValue("$id", TextoDoId(id));
        using var leitor = comando.ExecuteReader();
        if (!leitor.Read())
        {
            return null;
        }

        return new EstadoDoEnvio(
            TextoOuNulo(leitor, 0),
            leitor.GetInt32(1),
            InstanteOuNulo(leitor, 2),
            TextoOuNulo(leitor, 3),
            InstanteOuNulo(leitor, 4),
            leitor.IsDBNull(5) ? null : leitor.GetInt64(5),
            TextoOuNulo(leitor, 6),
            TextoOuNulo(leitor, 7),
            DecimalOuNulo(leitor, 8),
            TextoOuNulo(leitor, 9),
            TextoOuNulo(leitor, 10),
            LerErros(TextoOuNulo(leitor, 11)),
            DecimalOuNulo(leitor, 12),
            DecimalOuNulo(leitor, 13),
            TextoOuNulo(leitor, 14),
            InstanteOuNulo(leitor, 15),
            InstanteOuNulo(leitor, 16),
            leitor.GetInt64(17) != 0,
            leitor.GetInt64(18) != 0);
    }

    /// <summary>Quantos pedidos estão na fila: os fechados (esperando a vez) e os que estão sendo enviados.</summary>
    /// <returns>A contagem.</returns>
    public int ContarNaFila()
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT COUNT(*) FROM pedidos_locais WHERE situacao IN ('fechado', 'enviando');";

        return Convert.ToInt32(comando.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Os pedidos fechados prontos para sair, do mais antigo para o mais novo (<c>fechado_em</c>, depois o número local).</summary>
    /// <param name="agora">O instante de agora (UTC).</param>
    /// <param name="ignorarEspera"><c>true</c> traz todos os fechados, mesmo os que ainda esperam a próxima tentativa ("Enviar agora").</param>
    /// <returns>Os UUIDs na ordem de envio.</returns>
    public IReadOnlyList<Guid> ListarProntos(DateTimeOffset agora, bool ignorarEspera)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            $"""
            SELECT id FROM pedidos_locais
            WHERE situacao = 'fechado' {(ignorarEspera ? string.Empty : "AND (proxima_tentativa_em IS NULL OR proxima_tentativa_em <= $agora)")}
            ORDER BY fechado_em, numero_local;
            """;
        if (!ignorarEspera)
        {
            comando.Parameters.AddWithValue("$agora", TextoDoInstante(agora));
        }

        var ids = new List<Guid>();
        using var leitor = comando.ExecuteReader();
        while (leitor.Read())
        {
            ids.Add(Guid.Parse(leitor.GetString(0)));
        }

        return ids;
    }

    /// <summary>A hora da próxima tentativa agendada: a menor <c>proxima_tentativa_em</c> dos fechados que ainda é futura.</summary>
    /// <param name="agora">O instante de agora (UTC).</param>
    /// <returns>A hora, ou <c>null</c> se nenhum pedido espera uma tentativa futura.</returns>
    public DateTimeOffset? ProximaTentativaDepoisDe(DateTimeOffset agora)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT MIN(proxima_tentativa_em) FROM pedidos_locais WHERE situacao = 'fechado' AND proxima_tentativa_em > $agora;";
        comando.Parameters.AddWithValue("$agora", TextoDoInstante(agora));

        return comando.ExecuteScalar() is string texto ? LerInstante(texto) : null;
    }

    /// <summary>
    /// Volta para a fila os pedidos que ficaram em "enviando" (o app caiu no meio de uma chamada), <b>com a mesma chave</b> de idempotência e sem
    /// consumir tentativa: reenviar com a mesma chave é seguro, o servidor reconhece o pedido.
    /// </summary>
    /// <returns>Quantos pedidos voltaram.</returns>
    public int RecolocarPresosNaFila()
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "UPDATE pedidos_locais SET situacao = 'fechado' WHERE situacao = 'enviando';";

        return comando.ExecuteNonQuery();
    }

    /// <summary>
    /// Marca o pedido fechado como "enviando" (commit antes da chamada ao servidor). Se o pedido ainda não tem chave de idempotência, grava a
    /// <paramref name="chaveNova"/>.
    /// </summary>
    /// <param name="id">O UUID do pedido.</param>
    /// <param name="chaveNova">A chave a usar se o pedido não tem uma.</param>
    /// <returns><c>false</c> se o pedido deixou de estar fechado (reaberto ou excluído no meio do caminho): não deve ser enviado.</returns>
    public bool MarcarEnviando(Guid id, string chaveNova)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            "UPDATE pedidos_locais SET situacao = 'enviando', chave_idempotencia = COALESCE(chave_idempotencia, $chave) WHERE id = $id AND situacao = 'fechado';";
        comando.Parameters.AddWithValue("$id", TextoDoId(id));
        comando.Parameters.AddWithValue("$chave", chaveNova);

        return comando.ExecuteNonQuery() > 0;
    }

    /// <summary>Devolve o pedido "enviando" à fila depois de uma resposta que não decide nada (rede, 5xx, 429, 401, 403, cancelamento).</summary>
    /// <param name="id">O UUID do pedido.</param>
    /// <param name="consumirTentativa"><c>true</c> soma uma tentativa falha.</param>
    /// <param name="ultimoErro">O motivo, em português simples; <c>null</c> mantém o que havia.</param>
    /// <param name="proximaTentativaEm">Antes disto o envio automático não tenta de novo; <c>null</c> libera já.</param>
    public void DevolverAFila(Guid id, bool consumirTentativa, string? ultimoErro, DateTimeOffset? proximaTentativaEm)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            """
            UPDATE pedidos_locais
            SET situacao = 'fechado', tentativas = tentativas + $soma, ultimo_erro = COALESCE($erro, ultimo_erro), proxima_tentativa_em = $proxima
            WHERE id = $id AND situacao = 'enviando';
            """;
        comando.Parameters.AddWithValue("$id", TextoDoId(id));
        comando.Parameters.AddWithValue("$soma", consumirTentativa ? 1 : 0);
        comando.Parameters.AddWithValue("$erro", (object?)ultimoErro ?? DBNull.Value);
        comando.Parameters.AddWithValue("$proxima", proximaTentativaEm is { } proxima ? TextoDoInstante(proxima) : DBNull.Value);
        comando.ExecuteNonQuery();
    }

    /// <summary>
    /// Anota no pedido fechado que ele espera o cadastro do cliente novo no servidor (o cliente ainda tem id local). Não consome tentativa, não marca
    /// "enviando" e não agenda espera: assim que o cliente é cadastrado, o pedido sai no mesmo ciclo.
    /// </summary>
    /// <param name="id">O UUID do pedido.</param>
    /// <param name="texto">O motivo, em português.</param>
    public void AguardarCadastroDoCliente(Guid id, string texto)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "UPDATE pedidos_locais SET ultimo_erro = $erro, proxima_tentativa_em = NULL WHERE id = $id AND situacao = 'fechado';";
        comando.Parameters.AddWithValue("$id", TextoDoId(id));
        comando.Parameters.AddWithValue("$erro", texto);
        comando.ExecuteNonQuery();
    }

    /// <summary>Quantas tentativas falhas o pedido já tem (para calcular a espera).</summary>
    /// <param name="id">O UUID do pedido.</param>
    /// <returns>As tentativas.</returns>
    public int Tentativas(Guid id)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT tentativas FROM pedidos_locais WHERE id = $id;";
        comando.Parameters.AddWithValue("$id", TextoDoId(id));

        return comando.ExecuteScalar() is { } valor ? Convert.ToInt32(valor, CultureInfo.InvariantCulture) : 0;
    }

    /// <summary>Grava o pedido aceito pelo servidor (só se ele está "enviando"). Só aqui um pedido vira "enviado".</summary>
    /// <param name="id">O UUID do pedido.</param>
    /// <param name="resposta">O que o servidor respondeu.</param>
    /// <param name="enviadoEm">Quando o servidor aceitou.</param>
    /// <returns><c>true</c> se gravou.</returns>
    public bool GravarEnviado(Guid id, RespostaDoServidor resposta, DateTimeOffset enviadoEm)
    {
        ArgumentNullException.ThrowIfNull(resposta);

        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            """
            UPDATE pedidos_locais
            SET situacao = 'enviado', enviado_em = $enviado, servidor_pedido_id = $servidor, servidor_status = $status, servidor_motivo_bloqueio = $motivo,
                servidor_total = $total, ultimo_erro = NULL, proxima_tentativa_em = NULL, recusa_codigo = NULL, recusa_mensagem = NULL,
                recusa_erros_json = NULL, recusa_preco_minimo = NULL, recusa_preco_final = NULL
            WHERE id = $id AND situacao = 'enviando';
            """;
        comando.Parameters.AddWithValue("$id", TextoDoId(id));
        comando.Parameters.AddWithValue("$enviado", TextoDoInstante(enviadoEm));
        comando.Parameters.AddWithValue("$servidor", resposta.PedidoId);
        comando.Parameters.AddWithValue("$status", (object?)resposta.Status ?? DBNull.Value);
        comando.Parameters.AddWithValue("$motivo", (object?)resposta.MotivoBloqueio ?? DBNull.Value);
        comando.Parameters.AddWithValue("$total", resposta.Total is { } total ? total.ToString(CultureInfo.InvariantCulture) : DBNull.Value);

        return comando.ExecuteNonQuery() > 0;
    }

    /// <summary>Grava a recusa do servidor: o pedido sai da fila (só se estava "enviando" ou "fechado").</summary>
    /// <param name="id">O UUID do pedido.</param>
    /// <param name="recusa">A recusa.</param>
    /// <returns><c>true</c> se gravou.</returns>
    public bool GravarRecusado(Guid id, RecusaDoServidor recusa)
    {
        ArgumentNullException.ThrowIfNull(recusa);

        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            """
            UPDATE pedidos_locais
            SET situacao = 'recusado', recusa_codigo = $codigo, recusa_mensagem = $mensagem, recusa_erros_json = $erros, recusa_preco_minimo = $minimo,
                recusa_preco_final = $final, ultimo_erro = NULL, proxima_tentativa_em = NULL
            WHERE id = $id AND situacao IN ('enviando', 'fechado');
            """;
        comando.Parameters.AddWithValue("$id", TextoDoId(id));
        comando.Parameters.AddWithValue("$codigo", (object?)recusa.Codigo ?? DBNull.Value);
        comando.Parameters.AddWithValue("$mensagem", recusa.Mensagem);
        comando.Parameters.AddWithValue("$erros", recusa.Erros.Count == 0 ? DBNull.Value : JsonSerializer.Serialize(recusa.Erros));
        comando.Parameters.AddWithValue("$minimo", recusa.PrecoMinimo is { } minimo ? minimo.ToString(CultureInfo.InvariantCulture) : DBNull.Value);
        comando.Parameters.AddWithValue("$final", recusa.PrecoFinal is { } final ? final.ToString(CultureInfo.InvariantCulture) : DBNull.Value);

        return comando.ExecuteNonQuery() > 0;
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> LerErros(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, IReadOnlyList<string>>();
        }

        try
        {
            var lidos = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(json) ?? [];

            return lidos.ToDictionary(par => par.Key, par => (IReadOnlyList<string>)par.Value, StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return new Dictionary<string, IReadOnlyList<string>>();
        }
    }

    private static string? TextoOuNulo(SqliteDataReader leitor, int coluna) => leitor.IsDBNull(coluna) ? null : leitor.GetString(coluna);

    private static DateTimeOffset? InstanteOuNulo(SqliteDataReader leitor, int coluna) => leitor.IsDBNull(coluna) ? null : LerInstante(leitor.GetString(coluna));

    private static decimal? DecimalOuNulo(SqliteDataReader leitor, int coluna) =>
        leitor.IsDBNull(coluna) ? null : decimal.Parse(leitor.GetString(coluna), NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    private static string TextoDoId(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    private static string TextoDoInstante(DateTimeOffset instante) => instante.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset LerInstante(string texto) =>
        DateTimeOffset.Parse(texto, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal);
}
