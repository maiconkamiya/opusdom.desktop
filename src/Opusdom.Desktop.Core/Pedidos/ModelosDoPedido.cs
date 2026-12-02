using System;
using System.Collections.Generic;
using System.Linq;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>
/// As situações de um pedido neste computador. A coluna é texto livre no banco: o código nunca quebra com um valor que não conhece (as fases
/// seguintes acrescentam situações), e o pedido de situação desconhecida é tratado como somente leitura.
/// </summary>
public static class SituacaoDoPedido
{
    /// <summary>Em montagem: editável e salvo sozinho.</summary>
    public const string Rascunho = "rascunho";

    /// <summary>Na fila de envio: somente leitura, mas pode ser reaberto enquanto não foi enviado.</summary>
    public const string Fechado = "fechado";

    /// <summary>Uma chamada ao servidor está em curso (ou o app caiu no meio dela): somente leitura, sem reabrir nem excluir.</summary>
    public const string Enviando = "enviando";

    /// <summary>O servidor respondeu com sucesso: somente leitura, para sempre.</summary>
    public const string Enviado = "enviado";

    /// <summary>O servidor recusou o pedido: sai da fila e só volta se o vendedor corrigir (reabrir).</summary>
    public const string Recusado = "recusado";

    /// <summary>O texto da situação para o usuário.</summary>
    /// <param name="situacao">O valor gravado no banco.</param>
    /// <returns>"Rascunho", "Na fila", "Enviando", "Enviado", "Recusado" ou, para um valor desconhecido, o próprio valor com a primeira letra maiúscula.</returns>
    public static string Texto(string situacao) => situacao switch
    {
        Rascunho => "Rascunho",
        Fechado => "Na fila",
        Enviando => "Enviando",
        Enviado => "Enviado",
        Recusado => "Recusado",
        { Length: > 0 } outra => char.ToUpperInvariant(outra[0]) + outra[1..],
        _ => string.Empty,
    };
}

/// <summary>Um item do pedido: o produto, com o nome e a unidade do momento, a quantidade, o preço unitário e o desconto do item.</summary>
/// <param name="ProdutoId">O id do produto no servidor.</param>
/// <param name="Descricao">O nome do produto quando o item foi incluído (o pedido continua legível se o cadastro mudar).</param>
/// <param name="UnidadeDeMedida">A unidade de medida (UN, KG...).</param>
/// <param name="Quantidade">A quantidade, até 4 casas.</param>
/// <param name="PrecoUnitario">O preço unitário, até 4 casas.</param>
/// <param name="Desconto">O desconto do item em reais, até 2 casas.</param>
/// <param name="DescricaoEditada">A descrição que o vendedor escreveu no lugar do nome do produto (até 120 caracteres); <c>null</c> enquanto ele não mudou o texto (o servidor usa o nome do produto).</param>
public sealed record ItemDoPedidoLocal(long ProdutoId, string Descricao, string? UnidadeDeMedida, decimal Quantidade, decimal PrecoUnitario, decimal Desconto = 0m, string? DescricaoEditada = null);

/// <summary>Um pedido de venda montado neste computador. Imutável: quem edita cria uma cópia com <c>with</c>.</summary>
/// <param name="Id">O UUID gerado neste computador. Nasce na criação, nunca muda e será a <c>referencia_externa</c> do envio.</param>
/// <param name="NumeroLocal">O número mostrado na lista ("Pedido 12"); 0 enquanto o pedido ainda não foi gravado.</param>
/// <param name="Situacao">A situação (<see cref="SituacaoDoPedido"/>).</param>
/// <param name="Orcamento"><c>true</c> para orçamento (vai ao servidor com <c>rascunho: true</c>).</param>
/// <param name="EmpresaId">A empresa.</param>
/// <param name="ClienteId">O cliente.</param>
/// <param name="RegiaoId">A região.</param>
/// <param name="TipoCobrancaId">O tipo de cobrança; <c>null</c> deixa o servidor usar o do cliente.</param>
/// <param name="PlanoPagamentoId">O plano de pagamento; <c>null</c> deixa o servidor usar o do cliente.</param>
/// <param name="ClienteEnderecoId">O endereço de entrega (um dos do cliente).</param>
/// <param name="DataPrevista">A data prevista, se houver.</param>
/// <param name="Observacao">A observação, se houver.</param>
/// <param name="Frete">O frete em reais.</param>
/// <param name="Desconto">O desconto do pedido em reais.</param>
/// <param name="CriadoEm">Quando o pedido foi criado (UTC).</param>
/// <param name="AtualizadoEm">Quando foi salvo pela última vez (UTC).</param>
/// <param name="FechadoEm">Quando o vendedor fechou o pedido (UTC); <c>null</c> em rascunho. Vira o <c>criado_offline_em</c> do envio.</param>
/// <param name="Itens">Os itens, na ordem em que aparecem.</param>
/// <param name="EnderecoRetiradaEmpresaId">A empresa onde o cliente retira o pedido (excludente com <paramref name="ClienteEnderecoId"/>); <c>null</c> se não é retirada.</param>
/// <param name="TransportadoraId">A transportadora (um cliente com a flag de transportadora); <c>null</c> se não há.</param>
/// <param name="FreteModalidade">A modalidade do frete (0, 1, 2, 3, 4 ou 9); <c>null</c> em pedido antigo, que segue ao servidor sem o campo.</param>
/// <param name="IndicadorPresenca">A presença do comprador (1, 2, 3, 4, 5 ou 9); <c>null</c> em pedido antigo, que segue ao servidor sem o campo.</param>
/// <param name="NaturezaOperacao">A natureza da operação (até 255); <c>null</c> deixa o servidor usar a do CFOP predominante.</param>
/// <param name="Especie">A espécie dos volumes (até 60).</param>
/// <param name="CpfCnpjConsumidor">O CPF ou CNPJ do consumidor (só dígitos e letras maiúsculas), válido só para o cliente consumidor final.</param>
/// <param name="Volume">A quantidade de volumes (inteiro, zero ou mais).</param>
/// <param name="PesoBruto">O peso bruto em kg, até 3 casas.</param>
/// <param name="PesoLiquido">O peso líquido em kg, até 3 casas.</param>
/// <param name="InfoAdicionais">As informações complementares da NF-e (até 2000).</param>
public sealed record PedidoLocal(
    Guid Id,
    int NumeroLocal,
    string Situacao,
    bool Orcamento,
    long? EmpresaId,
    long? ClienteId,
    long? RegiaoId,
    long? TipoCobrancaId,
    long? PlanoPagamentoId,
    long? ClienteEnderecoId,
    DateOnly? DataPrevista,
    string? Observacao,
    decimal Frete,
    decimal Desconto,
    DateTimeOffset CriadoEm,
    DateTimeOffset AtualizadoEm,
    DateTimeOffset? FechadoEm,
    IReadOnlyList<ItemDoPedidoLocal> Itens,
    long? EnderecoRetiradaEmpresaId = null,
    long? TransportadoraId = null,
    int? FreteModalidade = null,
    int? IndicadorPresenca = null,
    string? NaturezaOperacao = null,
    string? Especie = null,
    string? CpfCnpjConsumidor = null,
    int? Volume = null,
    decimal? PesoBruto = null,
    decimal? PesoLiquido = null,
    string? InfoAdicionais = null)
{
    /// <summary>A modalidade do frete de um pedido novo: sem transporte.</summary>
    public const int FreteModalidadePadrao = 9;

    /// <summary>A presença do comprador de um pedido novo: presencial.</summary>
    public const int IndicadorPresencaPadrao = 1;

    /// <summary>Dois pedidos são iguais quando todos os campos são iguais e os itens são iguais, na mesma ordem (a lista não é comparada por referência).</summary>
    /// <param name="other">O outro pedido.</param>
    /// <returns><c>true</c> se são iguais.</returns>
    public bool Equals(PedidoLocal? other) =>
        other is not null
        && Id == other.Id
        && NumeroLocal == other.NumeroLocal
        && Situacao == other.Situacao
        && Orcamento == other.Orcamento
        && EmpresaId == other.EmpresaId
        && ClienteId == other.ClienteId
        && RegiaoId == other.RegiaoId
        && TipoCobrancaId == other.TipoCobrancaId
        && PlanoPagamentoId == other.PlanoPagamentoId
        && ClienteEnderecoId == other.ClienteEnderecoId
        && DataPrevista == other.DataPrevista
        && Observacao == other.Observacao
        && Frete == other.Frete
        && Desconto == other.Desconto
        && CriadoEm == other.CriadoEm
        && AtualizadoEm == other.AtualizadoEm
        && FechadoEm == other.FechadoEm
        && EnderecoRetiradaEmpresaId == other.EnderecoRetiradaEmpresaId
        && TransportadoraId == other.TransportadoraId
        && FreteModalidade == other.FreteModalidade
        && IndicadorPresenca == other.IndicadorPresenca
        && NaturezaOperacao == other.NaturezaOperacao
        && Especie == other.Especie
        && CpfCnpjConsumidor == other.CpfCnpjConsumidor
        && Volume == other.Volume
        && PesoBruto == other.PesoBruto
        && PesoLiquido == other.PesoLiquido
        && InfoAdicionais == other.InfoAdicionais
        && Itens.SequenceEqual(other.Itens);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var codigo = new HashCode();
        codigo.Add(Id);
        codigo.Add(NumeroLocal);
        codigo.Add(Situacao);
        codigo.Add(ClienteId);
        codigo.Add(AtualizadoEm);
        codigo.Add(Itens.Count);

        return codigo.ToHashCode();
    }

    /// <summary>O pedido está em rascunho (a única situação editável).</summary>
    public bool EstaEmRascunho => Situacao == SituacaoDoPedido.Rascunho;

    /// <summary>O pedido está fechado, na fila de envio.</summary>
    public bool EstaFechado => Situacao == SituacaoDoPedido.Fechado;

    /// <summary>O pedido está sendo enviado.</summary>
    public bool EstaEnviando => Situacao == SituacaoDoPedido.Enviando;

    /// <summary>O servidor aceitou o pedido.</summary>
    public bool EstaEnviado => Situacao == SituacaoDoPedido.Enviado;

    /// <summary>O servidor recusou o pedido.</summary>
    public bool EstaRecusado => Situacao == SituacaoDoPedido.Recusado;

    /// <summary>
    /// Nada foi preenchido além de um padrão (a empresa única e a região do cliente não contam): um rascunho assim não vale a pena guardar.
    /// </summary>
    public bool EstaVazio =>
        ClienteId is null
        && Itens.Count == 0
        && string.IsNullOrWhiteSpace(Observacao)
        && DataPrevista is null
        && Frete == 0m
        && Desconto == 0m
        && !Orcamento
        && EnderecoRetiradaEmpresaId is null
        && TransportadoraId is null
        && FreteModalidade is null or FreteModalidadePadrao
        && IndicadorPresenca is null or IndicadorPresencaPadrao
        && string.IsNullOrWhiteSpace(NaturezaOperacao)
        && string.IsNullOrWhiteSpace(Especie)
        && string.IsNullOrWhiteSpace(CpfCnpjConsumidor)
        && Volume is null
        && PesoBruto is null
        && PesoLiquido is null
        && string.IsNullOrWhiteSpace(InfoAdicionais);
}

/// <summary>Uma linha da lista de pedidos.</summary>
/// <param name="Id">O UUID do pedido.</param>
/// <param name="NumeroLocal">O número local ("Pedido 12").</param>
/// <param name="Situacao">A situação (<see cref="SituacaoDoPedido"/>).</param>
/// <param name="Orcamento"><c>true</c> para orçamento.</param>
/// <param name="ClienteNome">O nome do cliente, ou <c>null</c> se ainda não foi escolhido (ou se saiu dos cadastros).</param>
/// <param name="EmpresaNome">O nome da empresa, ou <c>null</c>.</param>
/// <param name="QuantidadeDeItens">Quantos itens o pedido tem.</param>
/// <param name="TotalEstimado">O total estimado (sem imposto).</param>
/// <param name="AtualizadoEm">Quando foi salvo pela última vez (UTC).</param>
/// <param name="FechadoEm">Quando foi fechado (UTC), se foi.</param>
/// <param name="ProximaTentativaEm">Quando o envio tenta de novo (UTC), se o pedido está na fila esperando.</param>
/// <param name="ServidorStatus">O status que o servidor deu ao pedido enviado (<c>montado</c>, <c>pendente</c>, <c>bloqueado</c>, <c>orcamento</c>...).</param>
/// <param name="ServidorMotivoBloqueio">O motivo do bloqueio de crédito, se o pedido foi aceito bloqueado.</param>
/// <param name="ServidorStatusVisto"><c>false</c> enquanto o vendedor não viu a última mudança de status do pedido enviado.</param>
/// <param name="ServidorNaoEncontrado">O servidor respondeu 404 para o pedido enviado: ele deixou de ser acompanhado.</param>
/// <param name="AguardaCadastroDoCliente"><c>true</c> se o cliente (ou o endereço dele) foi cadastrado só neste computador e o servidor ainda não o aceitou: o pedido espera.</param>
public sealed record ResumoDoPedido(
    Guid Id,
    int NumeroLocal,
    string Situacao,
    bool Orcamento,
    string? ClienteNome,
    string? EmpresaNome,
    int QuantidadeDeItens,
    decimal TotalEstimado,
    DateTimeOffset AtualizadoEm,
    DateTimeOffset? FechadoEm,
    DateTimeOffset? ProximaTentativaEm = null,
    string? ServidorStatus = null,
    string? ServidorMotivoBloqueio = null,
    bool ServidorStatusVisto = true,
    bool ServidorNaoEncontrado = false,
    bool AguardaCadastroDoCliente = false);

/// <summary>Um problema que impede fechar o pedido: o campo (<c>Cabecalho.Cliente</c>, <c>Itens[2].PrecoUnitario</c>) e o texto em português.</summary>
/// <param name="Campo">O campo, no formato <c>Cabecalho.X</c>, <c>Itens</c> ou <c>Itens[i].X</c> (o índice começa em 0).</param>
/// <param name="Mensagem">O que está errado e o que fazer.</param>
public sealed record ProblemaDoPedido(string Campo, string Mensagem)
{
    /// <summary>O índice do item a que o problema se refere, ou <c>null</c> se é do cabeçalho ou do pedido todo.</summary>
    public int? IndiceDoItem
    {
        get
        {
            if (!Campo.StartsWith("Itens[", StringComparison.Ordinal))
            {
                return null;
            }

            var fim = Campo.IndexOf(']', StringComparison.Ordinal);

            return fim > 6 && int.TryParse(Campo.AsSpan(6, fim - 6), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var indice) ? indice : null;
        }
    }

    /// <summary>O texto da lista de problemas: a mensagem, com "Item 3:" na frente quando o problema é de um item.</summary>
    public string Descricao => IndiceDoItem is { } indice ? $"Item {indice + 1}: {Mensagem}" : Mensagem;

    /// <summary>A parte do campo depois do índice (<c>PrecoUnitario</c>), ou o campo todo se não é de item.</summary>
    public string Propriedade => Campo.Contains("].", StringComparison.Ordinal) ? Campo[(Campo.IndexOf("].", StringComparison.Ordinal) + 2)..] : Campo;
}

/// <summary>O resultado de tentar fechar um pedido.</summary>
/// <param name="Fechado"><c>true</c> se o pedido foi fechado.</param>
/// <param name="Problemas">O que impediu o fechamento (vazio quando fechou).</param>
/// <param name="Pedido">O pedido como ficou depois da tentativa; <c>null</c> se ele não existe mais.</param>
public sealed record ResultadoDoFechamento(bool Fechado, IReadOnlyList<ProblemaDoPedido> Problemas, PedidoLocal? Pedido)
{
    /// <summary>Os problemas reunidos num texto, um por linha (para mensagens e testes).</summary>
    public string TextoDosProblemas => string.Join(Environment.NewLine, Problemas.Select(problema => problema.Descricao));
}

/// <summary>Os totais estimados de um pedido (sem imposto: o valor final é calculado pelo servidor ao enviar).</summary>
/// <param name="Subtotal">A soma dos totais dos itens.</param>
/// <param name="Frete">O frete.</param>
/// <param name="Desconto">O desconto do pedido.</param>
/// <param name="Total">O total estimado: subtotal mais frete menos desconto.</param>
public sealed record TotaisDoPedido(decimal Subtotal, decimal Frete, decimal Desconto, decimal Total);
