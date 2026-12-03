using System;
using System.Linq;

using Opusdom.Desktop.Core.Cadastros;

namespace Opusdom.Desktop.Core.Consultas;

/// <summary>
/// Aplica o resultado de uma consulta aos campos do formulário de cliente novo, em funções puras. A regra, mais segura que a do web: só sobrescreve o campo
/// com valor <b>não vazio</b> vindo da consulta (o campo que a consulta não trouxe fica como o vendedor digitou). Região, tipo de cobrança, plano de pagamento,
/// consumidor final, observações, tipo de pessoa e documento nunca mudam; a SEFAZ também define "Contribuinte do ICMS".
/// </summary>
public static class AplicadorDeConsultas
{
    /// <summary>Aplica o que a Receita Federal disse do CNPJ: razão social, fantasia, e-mail, telefone e endereço.</summary>
    /// <param name="cliente">Os campos do formulário.</param>
    /// <param name="consulta">A consulta de CNPJ.</param>
    /// <returns>Os campos com o que a consulta trouxe.</returns>
    public static ClienteNovo AplicarConsultaDeCnpj(ClienteNovo cliente, ConsultaDeCnpj consulta)
    {
        ArgumentNullException.ThrowIfNull(cliente);
        ArgumentNullException.ThrowIfNull(consulta);

        return cliente with
        {
            Nome = Preencher(cliente.Nome, consulta.RazaoSocial),
            NomeFantasia = Preencher(cliente.NomeFantasia, consulta.NomeFantasia),
            Email = Preencher(cliente.Email, consulta.Email),
            Telefone = Preencher(cliente.Telefone, PrimeiroTelefone(consulta.Telefone)),
            Cep = Preencher(cliente.Cep, FormatarCep(consulta.Cep)),
            Logradouro = Preencher(cliente.Logradouro, consulta.Logradouro),
            Numero = Preencher(cliente.Numero, consulta.Numero),
            Complemento = Preencher(cliente.Complemento, consulta.Complemento),
            Bairro = Preencher(cliente.Bairro, consulta.Bairro),
            Cidade = Preencher(cliente.Cidade, consulta.Municipio),
            Uf = Preencher(cliente.Uf, UfValida(consulta.Uf)),
        };
    }

    /// <summary>Aplica o endereço do CEP: logradouro, complemento (se vier), bairro, cidade e UF. O CEP digitado fica como está.</summary>
    /// <param name="cliente">Os campos do formulário.</param>
    /// <param name="consulta">A consulta de CEP.</param>
    /// <returns>Os campos com o que a consulta trouxe.</returns>
    public static ClienteNovo AplicarConsultaDeCep(ClienteNovo cliente, ConsultaDeCep consulta)
    {
        ArgumentNullException.ThrowIfNull(cliente);
        ArgumentNullException.ThrowIfNull(consulta);

        return cliente with
        {
            Logradouro = Preencher(cliente.Logradouro, consulta.Logradouro),
            Complemento = Preencher(cliente.Complemento, consulta.Complemento),
            Bairro = Preencher(cliente.Bairro, consulta.Bairro),
            Cidade = Preencher(cliente.Cidade, consulta.Municipio),
            Uf = Preencher(cliente.Uf, UfValida(consulta.Uf)),
        };
    }

    /// <summary>
    /// Aplica a inscrição estadual que a SEFAZ devolveu: IE, "Contribuinte do ICMS" (habilitado e com IE), nome e endereço. Quem chama só aplica quando há
    /// <b>uma</b> ocorrência; com várias, o vendedor escolhe a que vale.
    /// </summary>
    /// <param name="cliente">Os campos do formulário.</param>
    /// <param name="ocorrencia">A inscrição escolhida.</param>
    /// <returns>Os campos com o que a SEFAZ trouxe.</returns>
    public static ClienteNovo AplicarOcorrenciaDaSefaz(ClienteNovo cliente, OcorrenciaDoCadastroSefaz ocorrencia)
    {
        ArgumentNullException.ThrowIfNull(cliente);
        ArgumentNullException.ThrowIfNull(ocorrencia);

        var ie = ocorrencia.Ie.Trim();

        return cliente with
        {
            InscricaoEstadual = Preencher(cliente.InscricaoEstadual, ie),
            Contribuinte = ocorrencia.Habilitado && ie.Length > 0,
            Nome = Preencher(cliente.Nome, ocorrencia.RazaoSocial),
            Cep = Preencher(cliente.Cep, FormatarCep(ocorrencia.Cep)),
            Logradouro = Preencher(cliente.Logradouro, ocorrencia.Logradouro),
            Numero = Preencher(cliente.Numero, ocorrencia.Numero),
            Complemento = Preencher(cliente.Complemento, ocorrencia.Complemento),
            Bairro = Preencher(cliente.Bairro, ocorrencia.Bairro),
            Cidade = Preencher(cliente.Cidade, ocorrencia.Municipio),
            Uf = Preencher(cliente.Uf, UfValida(ocorrencia.Uf)),
        };
    }

    /// <summary>O CEP no formato <c>00000-000</c>; o que não tem 8 dígitos volta vazio (não vale como valor da consulta).</summary>
    /// <param name="cep">O CEP, com ou sem máscara.</param>
    /// <returns>O CEP com máscara, ou vazio.</returns>
    public static string FormatarCep(string? cep)
    {
        var digitos = ServicoDeConsultas.NormalizarCep(cep);

        return digitos.Length == 8 ? digitos[..5] + "-" + digitos[5..] : string.Empty;
    }

    /// <summary>
    /// O primeiro telefone da lista que a Receita manda (separados por barra, vírgula ou ponto e vírgula), só se tem 10 ou 11 dígitos com DDD; senão vazio,
    /// porque um telefone que o formulário não aceitaria só atrapalharia.
    /// </summary>
    /// <param name="telefones">O texto da Receita.</param>
    /// <returns>O primeiro telefone válido, ou vazio.</returns>
    public static string PrimeiroTelefone(string? telefones)
    {
        if (string.IsNullOrWhiteSpace(telefones))
        {
            return string.Empty;
        }

        var primeiro = telefones.Split(['/', ',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        var digitos = primeiro.Count(char.IsAsciiDigit);

        return digitos is 10 or 11 ? primeiro : string.Empty;
    }

    private static string UfValida(string? uf)
    {
        var texto = (uf ?? string.Empty).Trim().ToUpperInvariant();

        return texto.Length == 2 && texto.All(char.IsAsciiLetterUpper) ? texto : string.Empty;
    }

    private static string? Preencher(string? atual, string? daConsulta) => string.IsNullOrWhiteSpace(daConsulta) ? atual : daConsulta.Trim();
}
