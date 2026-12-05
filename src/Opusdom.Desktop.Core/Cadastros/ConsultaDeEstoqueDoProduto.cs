using System;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Api;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>Quem sabe dizer quanto há de um produto em estoque numa empresa. Só existe com internet; sem ela devolve <c>null</c>.</summary>
public interface IConsultaDeEstoque
{
    /// <summary>Consulta o estoque disponível (gerencial menos reservado) do produto na empresa.</summary>
    /// <param name="produtoId">O id do produto.</param>
    /// <param name="empresaId">A empresa do pedido.</param>
    /// <param name="cancelamento">Cancelamento.</param>
    /// <returns>A quantidade disponível, ou <c>null</c> quando não dá para saber (offline, sem permissão, produto ou empresa que o servidor não conhece, erro, resposta sem estoque).</returns>
    Task<decimal?> ConsultarAsync(long produtoId, long empresaId, CancellationToken cancelamento = default);
}

/// <summary>
/// O estoque do produto pela API do app (<c>GET /api/mobile/v1/produtos/{id}?empresa_id=</c>). O estoque não existe offline: qualquer falha (sem rede, 401, 403,
/// 404, 5xx, corpo que não entendemos) vira <c>null</c>, e a tela mostra "Disponível apenas online". Nunca lança exceção para a interface.
/// </summary>
public sealed class ConsultaDeEstoqueDoProduto : IConsultaDeEstoque
{
    /// <summary>O tempo limite da consulta: a janela de informações não deve ficar esperando uma rede ruim.</summary>
    public static readonly TimeSpan TempoLimite = TimeSpan.FromSeconds(8);

    private readonly ClienteApi _api;

    /// <summary>Cria a consulta.</summary>
    /// <param name="api">O cliente da API (leva o token da sessão).</param>
    public ConsultaDeEstoqueDoProduto(ClienteApi api)
    {
        ArgumentNullException.ThrowIfNull(api);

        _api = api;
    }

    /// <inheritdoc />
    public async Task<decimal?> ConsultarAsync(long produtoId, long empresaId, CancellationToken cancelamento = default)
    {
        var caminho = $"/produtos/{produtoId.ToString(CultureInfo.InvariantCulture)}?empresa_id={empresaId.ToString(CultureInfo.InvariantCulture)}";
        try
        {
            var resultado = await _api.ObterAsync<RespostaDoProdutoNoServidor>(caminho, new OpcoesDaChamada { TempoLimite = TempoLimite }, cancelamento).ConfigureAwait(false);

            return resultado.Sucesso ? resultado.Valor.Dados?.Estoque?.Disponivel : null;
        }
        catch (Exception excecao) when (excecao is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public override string ToString() => nameof(ConsultaDeEstoqueDoProduto);

    private sealed record RespostaDoProdutoNoServidor([property: JsonPropertyName("data")] DadosDoProdutoNoServidor? Dados);

    private sealed record DadosDoProdutoNoServidor([property: JsonPropertyName("estoque")] EstoqueDoProdutoNoServidor? Estoque);

    private sealed record EstoqueDoProdutoNoServidor([property: JsonPropertyName("disponivel")] decimal? Disponivel);
}
