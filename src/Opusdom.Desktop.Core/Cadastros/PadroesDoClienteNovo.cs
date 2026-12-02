namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>
/// A região, o tipo de cobrança e o plano de pagamento que o formulário de cliente novo já traz escolhidos (Parâmetros Gerais do servidor, <c>GET /clientes/padroes</c>).
/// Cada um é opcional: sem padrão, o campo abre vazio.
/// </summary>
/// <param name="RegiaoId">O id da região padrão.</param>
/// <param name="TipoCobrancaId">O id do tipo de cobrança padrão.</param>
/// <param name="PlanoPagamentoId">O id do plano de pagamento padrão.</param>
public sealed record PadroesDoClienteNovo(long? RegiaoId = null, long? TipoCobrancaId = null, long? PlanoPagamentoId = null)
{
    /// <summary>Nenhum padrão.</summary>
    public static PadroesDoClienteNovo Nenhum { get; } = new();
}
