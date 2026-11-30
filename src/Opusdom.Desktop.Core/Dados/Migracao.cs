namespace Opusdom.Desktop.Core.Dados;

/// <summary>Um passo numerado do esquema do banco local. Roda uma vez, dentro de uma transação, e fica registrado em <c>esquema_versao</c>.</summary>
/// <param name="Versao">O número do passo (1, 2, 3...), sem buracos.</param>
/// <param name="Descricao">Uma frase curta do que o passo faz.</param>
/// <param name="Sql">Os comandos SQL do passo (pode haver vários, separados por <c>;</c>).</param>
public sealed record Migracao(int Versao, string Descricao, string Sql);
