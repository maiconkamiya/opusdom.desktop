using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Dados;

namespace Opusdom.Desktop.Core.Sessao;

/// <summary>A tabela <c>sessao</c> (uma linha): os dados da <see cref="Sessao"/> sem o token, mais o marcador de que há token no cofre.</summary>
internal sealed class RepositorioDeSessao
{
    private readonly BancoLocal _banco;

    public RepositorioDeSessao(BancoLocal banco) => _banco = banco;

    public Sessao? Ler()
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            "SELECT usuario_id, usuario_nome, usuario_email, tenant_id, tenant_nome, permissoes, expira_em, vencida, perfil_atualizado_em FROM sessao WHERE id = 1;";
        using var leitor = comando.ExecuteReader();
        if (!leitor.Read())
        {
            return null;
        }

        return new Sessao(
            leitor.GetInt64(0),
            leitor.GetString(1),
            leitor.GetString(2),
            leitor.GetString(3),
            leitor.GetString(4),
            JsonSerializer.Deserialize<List<string>>(leitor.GetString(5)) ?? [],
            LerData(leitor, 6),
            leitor.GetInt64(7) != 0,
            LerData(leitor, 8));
    }

    public void Gravar(Sessao sessao)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            """
            INSERT INTO sessao (id, usuario_id, usuario_nome, usuario_email, tenant_id, tenant_nome, permissoes, expira_em, vencida, perfil_atualizado_em, tem_token)
            VALUES (1, $usuario_id, $usuario_nome, $usuario_email, $tenant_id, $tenant_nome, $permissoes, $expira_em, $vencida, $perfil_atualizado_em, 1)
            ON CONFLICT(id) DO UPDATE SET
                usuario_id = excluded.usuario_id,
                usuario_nome = excluded.usuario_nome,
                usuario_email = excluded.usuario_email,
                tenant_id = excluded.tenant_id,
                tenant_nome = excluded.tenant_nome,
                permissoes = excluded.permissoes,
                expira_em = excluded.expira_em,
                vencida = excluded.vencida,
                perfil_atualizado_em = excluded.perfil_atualizado_em,
                tem_token = excluded.tem_token;
            """;
        comando.Parameters.AddWithValue("$usuario_id", sessao.UsuarioId);
        comando.Parameters.AddWithValue("$usuario_nome", sessao.UsuarioNome);
        comando.Parameters.AddWithValue("$usuario_email", sessao.UsuarioEmail);
        comando.Parameters.AddWithValue("$tenant_id", sessao.TenantId);
        comando.Parameters.AddWithValue("$tenant_nome", sessao.TenantNome);
        comando.Parameters.AddWithValue("$permissoes", JsonSerializer.Serialize(sessao.Permissoes));
        comando.Parameters.AddWithValue("$expira_em", Texto(sessao.ExpiraEm));
        comando.Parameters.AddWithValue("$vencida", sessao.Vencida ? 1 : 0);
        comando.Parameters.AddWithValue("$perfil_atualizado_em", Texto(sessao.PerfilAtualizadoEm));
        comando.ExecuteNonQuery();
    }

    public void MarcarVencida()
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "UPDATE sessao SET vencida = 1 WHERE id = 1;";
        comando.ExecuteNonQuery();
    }

    private static object Texto(DateTimeOffset? data) =>
        data is { } valor ? valor.ToString("O", CultureInfo.InvariantCulture) : DBNull.Value;

    private static DateTimeOffset? LerData(SqliteDataReader leitor, int coluna) =>
        leitor.IsDBNull(coluna) ? null : DateTimeOffset.Parse(leitor.GetString(coluna), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
