using System;
using System.Collections.Generic;
using System.Linq;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>Os campos do formulário "Cadastrar cliente" (os mesmos do cadastro web: Identificação, Contato e endereço, Configurações).</summary>
/// <param name="Tipo">"PF" (pessoa física) ou "PJ" (pessoa jurídica).</param>
/// <param name="Documento">O CPF (11 dígitos) ou CNPJ (14 posições; letras valem no CNPJ alfanumérico), com ou sem máscara.</param>
/// <param name="Nome">O nome completo (PF) ou a razão social (PJ).</param>
/// <param name="NomeFantasia">O nome fantasia.</param>
/// <param name="InscricaoEstadual">A inscrição estadual.</param>
/// <param name="Email">O e-mail.</param>
/// <param name="Telefone">O telefone (10 ou 11 dígitos com DDD).</param>
/// <param name="TelefoneAlternativo">O telefone alternativo (10 ou 11 dígitos com DDD).</param>
/// <param name="Cep">O CEP (8 dígitos).</param>
/// <param name="Logradouro">A rua.</param>
/// <param name="Numero">O número.</param>
/// <param name="Complemento">O complemento.</param>
/// <param name="Bairro">O bairro.</param>
/// <param name="Cidade">A cidade.</param>
/// <param name="Uf">A UF (2 letras).</param>
/// <param name="RegiaoId">O id da região (obrigatória).</param>
/// <param name="ConsumidorFinal">Se é consumidor final.</param>
/// <param name="Contribuinte">Se é contribuinte do ICMS.</param>
/// <param name="TipoCobrancaId">O id do tipo de cobrança padrão.</param>
/// <param name="PlanoPagamentoId">O id do plano de pagamento padrão (precisa estar vinculado ao tipo de cobrança).</param>
/// <param name="Observacoes">As observações.</param>
public sealed record ClienteNovo(
    string Tipo = ClienteNovo.TipoPessoaJuridica,
    string? Documento = null,
    string? Nome = null,
    string? NomeFantasia = null,
    string? InscricaoEstadual = null,
    string? Email = null,
    string? Telefone = null,
    string? TelefoneAlternativo = null,
    string? Cep = null,
    string? Logradouro = null,
    string? Numero = null,
    string? Complemento = null,
    string? Bairro = null,
    string? Cidade = null,
    string? Uf = null,
    long? RegiaoId = null,
    bool ConsumidorFinal = false,
    bool Contribuinte = false,
    long? TipoCobrancaId = null,
    long? PlanoPagamentoId = null,
    string? Observacoes = null)
{
    /// <summary>O valor de <see cref="Tipo"/> da pessoa física.</summary>
    public const string TipoPessoaFisica = "PF";

    /// <summary>O valor de <see cref="Tipo"/> da pessoa jurídica.</summary>
    public const string TipoPessoaJuridica = "PJ";

    /// <summary>Diz se é pessoa física.</summary>
    public bool EhPessoaFisica => string.Equals(Tipo, TipoPessoaFisica, StringComparison.Ordinal);

    /// <summary>O documento só com letras e dígitos, em maiúsculas.</summary>
    public string DocumentoNormalizado => NormalizadorDeBusca.Documento(Documento);

    /// <summary>Tem logradouro: o cliente ganha um endereço principal.</summary>
    public bool TemEndereco => !string.IsNullOrWhiteSpace(Logradouro);
}

/// <summary>Um problema do formulário de cliente novo: o campo, o texto em português e, se o documento já existe, o cadastro existente.</summary>
/// <param name="Campo">O nome do campo (ver <see cref="CamposDoClienteNovo"/>).</param>
/// <param name="Mensagem">O texto para o vendedor, sem travessão.</param>
/// <param name="ClienteExistenteId">O id do cadastro que já tem o documento, quando o problema é esse.</param>
/// <param name="ClienteExistenteNome">O nome desse cadastro.</param>
public sealed record ProblemaDoClienteNovo(string Campo, string Mensagem, long? ClienteExistenteId = null, string? ClienteExistenteNome = null)
{
    /// <summary>Diz se o documento já está cadastrado (o formulário oferece "Usar este cliente").</summary>
    public bool DocumentoJaCadastrado => ClienteExistenteId is not null;
}

/// <summary>Os nomes dos campos do formulário de cliente novo, usados nos problemas e para levar o vendedor à aba e ao campo certos.</summary>
public static class CamposDoClienteNovo
{
    /// <summary>O tipo de pessoa.</summary>
    public const string Tipo = "Tipo";

    /// <summary>O CPF ou CNPJ.</summary>
    public const string Documento = "Documento";

    /// <summary>O nome ou a razão social.</summary>
    public const string Nome = "Nome";

    /// <summary>O nome fantasia.</summary>
    public const string NomeFantasia = "NomeFantasia";

    /// <summary>A inscrição estadual.</summary>
    public const string InscricaoEstadual = "InscricaoEstadual";

    /// <summary>O e-mail.</summary>
    public const string Email = "Email";

    /// <summary>O telefone.</summary>
    public const string Telefone = "Telefone";

    /// <summary>O telefone alternativo.</summary>
    public const string TelefoneAlternativo = "TelefoneAlternativo";

    /// <summary>O CEP.</summary>
    public const string Cep = "Cep";

    /// <summary>O logradouro.</summary>
    public const string Logradouro = "Logradouro";

    /// <summary>O número.</summary>
    public const string Numero = "Numero";

    /// <summary>O complemento.</summary>
    public const string Complemento = "Complemento";

    /// <summary>O bairro.</summary>
    public const string Bairro = "Bairro";

    /// <summary>A cidade.</summary>
    public const string Cidade = "Cidade";

    /// <summary>A UF.</summary>
    public const string Uf = "Uf";

    /// <summary>A região.</summary>
    public const string Regiao = "Regiao";

    /// <summary>O tipo de cobrança.</summary>
    public const string TipoCobranca = "TipoCobranca";

    /// <summary>O plano de pagamento.</summary>
    public const string PlanoPagamento = "PlanoPagamento";

    /// <summary>As observações.</summary>
    public const string Observacoes = "Observacoes";

    /// <summary>A aba "Identificação".</summary>
    public const int AbaIdentificacao = 0;

    /// <summary>A aba "Contato e endereço".</summary>
    public const int AbaContatoEEndereco = 1;

    /// <summary>A aba "Configurações".</summary>
    public const int AbaConfiguracoes = 2;

    /// <summary>A aba (0, 1 ou 2) em que o campo mora.</summary>
    /// <param name="campo">O nome do campo.</param>
    /// <returns>O índice da aba.</returns>
    public static int AbaDo(string campo) => campo switch
    {
        Tipo or Documento or Nome or NomeFantasia or InscricaoEstadual => AbaIdentificacao,
        Email or Telefone or TelefoneAlternativo or Cep or Logradouro or Numero or Complemento or Bairro or Cidade or Uf => AbaContatoEEndereco,
        _ => AbaConfiguracoes,
    };

    /// <summary>O nome do campo do servidor (<c>errors</c> do 422) traduzido para o do formulário; <c>null</c> se não é um campo conhecido.</summary>
    /// <param name="campoDoServidor">Por exemplo, <c>cpf_cnpj</c>.</param>
    /// <returns>O campo do formulário.</returns>
    public static string? DoServidor(string campoDoServidor) => campoDoServidor switch
    {
        "tipo" => Tipo,
        "cpf_cnpj" => Documento,
        "nome" => Nome,
        "nome_fantasia" => NomeFantasia,
        "ie" => InscricaoEstadual,
        "email" => Email,
        "telefone" => Telefone,
        "telefone_alternativo" => TelefoneAlternativo,
        "cep" => Cep,
        "logradouro" => Logradouro,
        "numero" => Numero,
        "complemento" => Complemento,
        "bairro" => Bairro,
        "cidade" => Cidade,
        "uf" => Uf,
        "regiao_id" => Regiao,
        "tipo_cobranca_id" => TipoCobranca,
        "plano_pagamento_id" => PlanoPagamento,
        "observacoes" => Observacoes,
        _ => null,
    };

    /// <summary>O rótulo do campo na tela, para a mensagem de recusa do servidor ("CPF/CNPJ: ...").</summary>
    /// <param name="campo">O nome do campo.</param>
    /// <returns>O rótulo.</returns>
    public static string Rotulo(string campo) => campo switch
    {
        Tipo => "Tipo de pessoa",
        Documento => "CPF/CNPJ",
        Nome => "Nome",
        NomeFantasia => "Nome fantasia",
        InscricaoEstadual => "Inscrição estadual",
        Email => "E-mail",
        Telefone => "Telefone",
        TelefoneAlternativo => "Telefone alternativo",
        Cep => "CEP",
        Logradouro => "Logradouro",
        Numero => "Número",
        Complemento => "Complemento",
        Bairro => "Bairro",
        Cidade => "Cidade",
        Uf => "UF",
        Regiao => "Região",
        TipoCobranca => "Tipo de cobrança",
        PlanoPagamento => "Plano de pagamento",
        Observacoes => "Observações",
        _ => "Cliente",
    };

    /// <summary>Todos os campos conhecidos, na ordem das abas.</summary>
    public static IReadOnlyList<string> Todos { get; } =
    [
        Tipo, Documento, Nome, NomeFantasia, InscricaoEstadual, Email, Telefone, TelefoneAlternativo, Cep, Logradouro, Numero, Complemento, Bairro, Cidade, Uf,
        Regiao, TipoCobranca, PlanoPagamento, Observacoes,
    ];

    /// <summary>Diz se o nome é de um campo conhecido.</summary>
    /// <param name="campo">O nome.</param>
    /// <returns><c>true</c> se é conhecido.</returns>
    public static bool Existe(string campo) => Todos.Contains(campo);
}
