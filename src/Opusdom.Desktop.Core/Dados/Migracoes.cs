using System.Collections.Generic;

namespace Opusdom.Desktop.Core.Dados;

/// <summary>
/// Os passos do esquema do banco local, em ordem. As fases seguintes acrescentam passos no fim da lista; um passo já publicado nunca é editado.
/// </summary>
public static class Migracoes
{
    /// <summary>Todos os passos conhecidos por esta versão do app.</summary>
    public static IReadOnlyList<Migracao> Todas { get; } =
    [
        new(
            1,
            "configuracao e sessao",
            """
            CREATE TABLE configuracao (
                chave TEXT NOT NULL PRIMARY KEY,
                valor TEXT NOT NULL
            );
            CREATE TABLE sessao (
                id INTEGER NOT NULL PRIMARY KEY CHECK (id = 1),
                usuario_id INTEGER NOT NULL,
                usuario_nome TEXT NOT NULL,
                usuario_email TEXT NOT NULL,
                tenant_id TEXT NOT NULL,
                tenant_nome TEXT NOT NULL,
                permissoes TEXT NOT NULL,
                expira_em TEXT NULL,
                vencida INTEGER NOT NULL DEFAULT 0,
                perfil_atualizado_em TEXT NULL,
                tem_token INTEGER NOT NULL DEFAULT 0
            );
            """),
    ];
}
