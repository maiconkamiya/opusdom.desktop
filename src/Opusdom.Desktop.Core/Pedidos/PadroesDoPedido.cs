using System;
using System.Collections.Generic;
using System.Linq;

using Opusdom.Desktop.Core.Cadastros;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>
/// Os padrões que o cliente escolhido traz para o pedido: região, tipo de cobrança, plano de pagamento e endereço. Só entra o que vale: região ativa,
/// tipo ativo e permitido para a empresa, plano ativo e vinculado ao tipo. O que não vale fica em branco (o vendedor escolhe), nunca um valor que o
/// servidor vai recusar.
/// </summary>
public static class PadroesDoPedido
{
    /// <summary>Aplica ao pedido os padrões do cliente, trocando os que o cliente anterior deixou.</summary>
    /// <param name="pedido">O pedido.</param>
    /// <param name="cliente">O cliente escolhido.</param>
    /// <param name="regioes">As regiões do cadastro local (com as inativas).</param>
    /// <param name="tipos">Os tipos de cobrança do cadastro local (com os inativos).</param>
    /// <param name="planos">Os planos do cadastro local (com os inativos).</param>
    /// <returns>O pedido com o cliente e os padrões.</returns>
    public static PedidoLocal AplicarCliente(
        PedidoLocal pedido,
        ClienteLocal cliente,
        IReadOnlyList<RegiaoLocal> regioes,
        IReadOnlyList<TipoDeCobrancaLocal> tipos,
        IReadOnlyList<PlanoDePagamentoLocal> planos)
    {
        ArgumentNullException.ThrowIfNull(pedido);
        ArgumentNullException.ThrowIfNull(cliente);
        ArgumentNullException.ThrowIfNull(regioes);
        ArgumentNullException.ThrowIfNull(tipos);
        ArgumentNullException.ThrowIfNull(planos);

        long? regiaoId = cliente.RegiaoId is { } regiao && regioes.Any(candidata => candidata.Id == regiao && candidata.Ativo) ? regiao : null;

        long? tipoId = null;
        TipoDeCobrancaLocal? tipoEscolhido = null;
        if (cliente.TipoCobrancaId is { } tipo)
        {
            tipoEscolhido = tipos.FirstOrDefault(candidato => candidato.Id == tipo && candidato.Ativo && (pedido.EmpresaId is not { } empresa || candidato.PermiteEmpresa(empresa)));
            tipoId = tipoEscolhido?.Id;
        }

        long? planoId = null;
        if (tipoEscolhido is not null && cliente.PlanoPagamentoId is { } plano
            && tipoEscolhido.PlanoIds.Contains(plano) && planos.Any(candidato => candidato.Id == plano && candidato.Ativo))
        {
            planoId = plano;
        }

        return pedido with
        {
            ClienteId = cliente.Id,
            RegiaoId = regiaoId,
            TipoCobrancaId = tipoId,
            PlanoPagamentoId = planoId,
            ClienteEnderecoId = cliente.Enderecos.Count > 0 ? cliente.Enderecos[0].Id : null,
        };
    }
}
