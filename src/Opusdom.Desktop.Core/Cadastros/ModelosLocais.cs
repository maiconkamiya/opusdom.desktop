using System.Collections.Generic;
using System.Linq;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>Uma empresa do usuário, como está no banco local.</summary>
/// <param name="Id">O id no servidor.</param>
/// <param name="RazaoSocial">A razão social.</param>
/// <param name="NomeFantasia">O nome fantasia, se houver.</param>
/// <param name="Cnpj">O CNPJ, como o servidor mandou.</param>
/// <param name="Uf">A UF.</param>
/// <param name="Ativo">Se a empresa está ativa.</param>
public sealed record EmpresaLocal(long Id, string RazaoSocial, string? NomeFantasia, string? Cnpj, string? Uf, bool Ativo)
{
    /// <summary>O nome para mostrar: o fantasia, ou a razão social quando não há.</summary>
    public string Nome => string.IsNullOrWhiteSpace(NomeFantasia) ? RazaoSocial : NomeFantasia;
}

/// <summary>Uma região, com o ajuste percentual de preço.</summary>
/// <param name="Id">O id no servidor.</param>
/// <param name="Nome">O nome.</param>
/// <param name="AcrescimoOuDescontoPercentual">O percentual somado (positivo) ou subtraído (negativo) do preço.</param>
/// <param name="Ativo">Se a região está ativa.</param>
public sealed record RegiaoLocal(long Id, string Nome, decimal AcrescimoOuDescontoPercentual, bool Ativo);

/// <summary>Um plano de pagamento.</summary>
/// <param name="Id">O id no servidor.</param>
/// <param name="Nome">O nome.</param>
/// <param name="NumeroDeParcelas">O número de parcelas.</param>
/// <param name="PrimeiroVencimentoEmDias">Em quantos dias vence a primeira parcela.</param>
/// <param name="Ativo">Se o plano está ativo.</param>
/// <param name="IntervaloEmDias">Quantos dias separam uma parcela da seguinte; <c>null</c> em carga antiga, anterior a esse dado (a prévia mostra só o número de parcelas).</param>
public sealed record PlanoDePagamentoLocal(long Id, string Nome, int? NumeroDeParcelas, int? PrimeiroVencimentoEmDias, bool Ativo, int? IntervaloEmDias = null);

/// <summary>Um tipo de cobrança, com as empresas e os planos a que se aplica.</summary>
/// <param name="Id">O id no servidor.</param>
/// <param name="Nome">O nome.</param>
/// <param name="Ativo">Se o tipo está ativo.</param>
/// <param name="EmpresaIds">As empresas em que vale; <b>vazia significa todas</b>, como no servidor.</param>
/// <param name="PlanoIds">Os planos de pagamento vinculados.</param>
public sealed record TipoDeCobrancaLocal(long Id, string Nome, bool Ativo, IReadOnlyList<long> EmpresaIds, IReadOnlyList<long> PlanoIds)
{
    /// <summary>Diz se o tipo vale para a empresa (lista vazia vale para todas).</summary>
    /// <param name="empresaId">A empresa.</param>
    /// <returns><c>true</c> se vale.</returns>
    public bool PermiteEmpresa(long empresaId) => EmpresaIds.Count == 0 || EmpresaIds.Contains(empresaId);
}

/// <summary>Uma linha da lista de clientes.</summary>
/// <param name="Id">O id no servidor.</param>
/// <param name="Nome">O nome (ou razão social).</param>
/// <param name="NomeFantasia">O nome fantasia, se houver.</param>
/// <param name="Documento">O CPF ou CNPJ, como o servidor mandou.</param>
/// <param name="Cidade">A cidade do primeiro endereço, se houver.</param>
/// <param name="Ativo">Se o cliente está ativo.</param>
/// <param name="SituacaoDoCadastro">Só nos clientes cadastrados neste computador que o servidor ainda não aceitou (id negativo): "pendente", "enviando" ou "recusado". <c>null</c> nos demais.</param>
/// <param name="MotivoDaRecusa">O motivo, em português, quando o servidor recusou o cadastro (ou o último erro de envio).</param>
public sealed record ClienteResumo(long Id, string Nome, string? NomeFantasia, string? Documento, string? Cidade, bool Ativo, string? SituacaoDoCadastro = null, string? MotivoDaRecusa = null)
{
    /// <summary>O cliente foi cadastrado neste computador e o servidor ainda não o aceitou.</summary>
    public bool AindaNaoCadastrado => Id < 0;
}

/// <summary>Um endereço de cliente.</summary>
/// <param name="Id">O id no servidor.</param>
/// <param name="Apelido">O apelido ou a descrição do endereço (Entrega, Cobrança...).</param>
/// <param name="Logradouro">A rua.</param>
/// <param name="Numero">O número.</param>
/// <param name="Complemento">O complemento.</param>
/// <param name="Bairro">O bairro.</param>
/// <param name="Cidade">A cidade.</param>
/// <param name="Uf">A UF.</param>
/// <param name="Cep">O CEP.</param>
public sealed record EnderecoDoCliente(long Id, string? Apelido, string? Logradouro, string? Numero, string? Complemento, string? Bairro, string? Cidade, string? Uf, string? Cep);

/// <summary>Um cliente completo, com os endereços e os nomes (não os ids) da região, do tipo de cobrança e do plano padrão.</summary>
/// <param name="Id">O id no servidor.</param>
/// <param name="Tipo">O tipo (pessoa física ou jurídica), como o servidor mandou.</param>
/// <param name="Documento">O CPF ou CNPJ, como o servidor mandou.</param>
/// <param name="Nome">O nome (ou razão social).</param>
/// <param name="NomeFantasia">O nome fantasia.</param>
/// <param name="Ativo">Se o cliente está ativo.</param>
/// <param name="ConsumidorFinal">Se é consumidor final.</param>
/// <param name="RegiaoId">O id da região.</param>
/// <param name="RegiaoNome">O nome da região.</param>
/// <param name="TipoCobrancaId">O id do tipo de cobrança padrão.</param>
/// <param name="TipoCobrancaNome">O nome do tipo de cobrança padrão.</param>
/// <param name="PlanoPagamentoId">O id do plano de pagamento padrão.</param>
/// <param name="PlanoPagamentoNome">O nome do plano de pagamento padrão.</param>
/// <param name="Enderecos">Os endereços, na ordem do servidor.</param>
/// <param name="Transportadora">Se o cadastro tem a flag de transportadora (pode ser escolhido como transportadora do pedido).</param>
/// <param name="Fornecedor">Se o cadastro tem a flag de fornecedor.</param>
public sealed record ClienteLocal(
    long Id,
    string? Tipo,
    string? Documento,
    string Nome,
    string? NomeFantasia,
    bool Ativo,
    bool ConsumidorFinal,
    long? RegiaoId,
    string? RegiaoNome,
    long? TipoCobrancaId,
    string? TipoCobrancaNome,
    long? PlanoPagamentoId,
    string? PlanoPagamentoNome,
    IReadOnlyList<EnderecoDoCliente> Enderecos,
    bool Transportadora = false,
    bool Fornecedor = false);

/// <summary>Um produto.</summary>
/// <param name="Id">O id no servidor.</param>
/// <param name="Sku">O SKU.</param>
/// <param name="Nome">O nome.</param>
/// <param name="Ean">O código de barras.</param>
/// <param name="UnidadeDeMedida">A unidade de medida (UN, KG...).</param>
/// <param name="Ativo">Se o produto está ativo.</param>
/// <param name="Descricao">A descrição completa do cadastro, ou <c>null</c> (servidor antigo ou produto sem descrição).</param>
/// <param name="ImagemUrl">O endereço <c>https</c> da foto, ou <c>null</c> (sem foto ou servidor antigo).</param>
/// <param name="SecaoNome">O nome da seção do produto, ou <c>null</c>.</param>
public sealed record ProdutoLocal(long Id, string? Sku, string Nome, string? Ean, string? UnidadeDeMedida, bool Ativo, string? Descricao = null, string? ImagemUrl = null, string? SecaoNome = null);

/// <summary>O preço de um produto para uma empresa e uma região, já com o ajuste da região (fórmula do servidor).</summary>
/// <param name="Final">O preço de venda ajustado, com 4 casas.</param>
/// <param name="Minimo">O preço mínimo ajustado, com 4 casas; <c>null</c> quando nada define mínimo.</param>
/// <param name="DescontoMaximoPercentual">O desconto máximo em percentual; <c>null</c> quando não há (zero também é "sem desconto máximo").</param>
public sealed record PrecoDoItem(decimal Final, decimal? Minimo, decimal? DescontoMaximoPercentual);

/// <summary>Uma linha da tabela de preços de um produto, para a tela.</summary>
/// <param name="EmpresaId">O id da empresa.</param>
/// <param name="EmpresaNome">O nome da empresa.</param>
/// <param name="RegiaoId">O id da região.</param>
/// <param name="RegiaoNome">O nome da região.</param>
/// <param name="Preco">O preço já ajustado.</param>
public sealed record LinhaDePreco(long EmpresaId, string EmpresaNome, long? RegiaoId, string RegiaoNome, PrecoDoItem Preco);
