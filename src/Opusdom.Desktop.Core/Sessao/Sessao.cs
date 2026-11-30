using System;
using System.Collections.Generic;

namespace Opusdom.Desktop.Core.Sessao;

/// <summary>
/// O retrato da sessão deste computador: quem entrou, em qual empresa e com quais permissões. O token **não** está aqui (vive só no cofre).
/// </summary>
/// <param name="UsuarioId">O id do usuário no servidor.</param>
/// <param name="UsuarioNome">O nome do usuário.</param>
/// <param name="UsuarioEmail">O e-mail do usuário.</param>
/// <param name="TenantId">O id da empresa no servidor.</param>
/// <param name="TenantNome">O nome da empresa.</param>
/// <param name="Permissoes">As permissões do usuário no último <c>/me</c>.</param>
/// <param name="ExpiraEm">Quando o token vence, se o servidor informou.</param>
/// <param name="Vencida"><c>true</c> depois de um 401: o token não vale mais e é preciso entrar de novo (os dados locais ficam).</param>
/// <param name="PerfilAtualizadoEm">Quando o <c>/me</c> foi lido com sucesso pela última vez.</param>
public sealed record Sessao(
    long UsuarioId,
    string UsuarioNome,
    string UsuarioEmail,
    string TenantId,
    string TenantNome,
    IReadOnlyList<string> Permissoes,
    DateTimeOffset? ExpiraEm,
    bool Vencida,
    DateTimeOffset? PerfilAtualizadoEm)
{
    /// <summary>O texto curto da sessão (quem e onde), sem permissões nem datas.</summary>
    /// <returns>Por exemplo, <c>Sessao: Ana Souza em Loja Demonstração</c>.</returns>
    public override string ToString() => $"Sessao: {UsuarioNome} em {TenantNome}";
}
