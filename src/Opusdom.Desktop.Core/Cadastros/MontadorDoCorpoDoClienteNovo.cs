using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

using Opusdom.Desktop.Core.Pedidos;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>
/// O corpo do <c>POST /api/mobile/v1/clientes</c> do cliente novo: a normalização que o servidor faz (documento sem máscara, telefone e CEP só dígitos, UF
/// em maiúsculas, texto vazio vira ausente) e o JSON com só os campos preenchidos. O mesmo JSON fica gravado em <c>clientes_pendentes.corpo</c>, e é dele
/// que o formulário reabre. Os campos são os de <c>ClienteDoAppValidador::CAMPOS</c> do servidor que o formulário preenche.
/// </summary>
public static class MontadorDoCorpoDoClienteNovo
{
    /// <summary>Normaliza os campos como o servidor: sem espaços nas pontas, vazio vira <c>null</c>, documento, telefones e CEP sem máscara, UF em maiúsculas.</summary>
    /// <param name="cliente">Os campos como foram digitados.</param>
    /// <returns>Os campos normalizados.</returns>
    public static ClienteNovo Normalizar(ClienteNovo cliente)
    {
        ArgumentNullException.ThrowIfNull(cliente);

        var tipo = string.Equals(cliente.Tipo?.Trim(), ClienteNovo.TipoPessoaFisica, StringComparison.OrdinalIgnoreCase)
            ? ClienteNovo.TipoPessoaFisica
            : string.Equals(cliente.Tipo?.Trim(), ClienteNovo.TipoPessoaJuridica, StringComparison.OrdinalIgnoreCase) ? ClienteNovo.TipoPessoaJuridica : (cliente.Tipo ?? string.Empty).Trim();
        var documento = Vazio(cliente.Documento) is null ? null : DocumentoDoConsumidor.Normalizar(cliente.Documento);

        return cliente with
        {
            Tipo = tipo,
            Documento = string.IsNullOrEmpty(documento) ? Vazio(cliente.Documento) : documento,
            Nome = Vazio(cliente.Nome),
            NomeFantasia = Vazio(cliente.NomeFantasia),
            InscricaoEstadual = Vazio(cliente.InscricaoEstadual),
            Email = Vazio(cliente.Email),
            Telefone = SoDigitos(cliente.Telefone),
            TelefoneAlternativo = SoDigitos(cliente.TelefoneAlternativo),
            Cep = SoDigitos(cliente.Cep),
            Logradouro = Vazio(cliente.Logradouro),
            Numero = Vazio(cliente.Numero),
            Complemento = Vazio(cliente.Complemento),
            Bairro = Vazio(cliente.Bairro),
            Cidade = Vazio(cliente.Cidade),
            Uf = Vazio(cliente.Uf)?.ToUpperInvariant(),
            Observacoes = Vazio(cliente.Observacoes),
        };
    }

    /// <summary>Monta o corpo do <c>POST</c> (campos nulos e vazios omitidos; <c>consumidor_final</c> e <c>contribuinte</c> sempre vão).</summary>
    /// <param name="cliente">Os campos (normalizados ou não: a normalização roda aqui também).</param>
    /// <returns>O objeto JSON.</returns>
    public static JsonObject Montar(ClienteNovo cliente)
    {
        var limpo = Normalizar(cliente);
        var corpo = new JsonObject { ["tipo"] = limpo.Tipo };
        Texto(corpo, "cpf_cnpj", limpo.Documento);
        Texto(corpo, "nome", limpo.Nome);
        Texto(corpo, "nome_fantasia", limpo.NomeFantasia);
        Texto(corpo, "ie", limpo.InscricaoEstadual);
        Texto(corpo, "email", limpo.Email);
        Texto(corpo, "telefone", limpo.Telefone);
        Texto(corpo, "telefone_alternativo", limpo.TelefoneAlternativo);
        Texto(corpo, "cep", limpo.Cep);
        Texto(corpo, "logradouro", limpo.Logradouro);
        Texto(corpo, "numero", limpo.Numero);
        Texto(corpo, "complemento", limpo.Complemento);
        Texto(corpo, "bairro", limpo.Bairro);
        Texto(corpo, "cidade", limpo.Cidade);
        Texto(corpo, "uf", limpo.Uf);
        if (limpo.RegiaoId is { } regiao)
        {
            corpo["regiao_id"] = regiao;
        }

        if (limpo.TipoCobrancaId is { } tipoDeCobranca)
        {
            corpo["tipo_cobranca_id"] = tipoDeCobranca;
        }

        if (limpo.PlanoPagamentoId is { } plano)
        {
            corpo["plano_pagamento_id"] = plano;
        }

        corpo["consumidor_final"] = limpo.ConsumidorFinal;
        corpo["contribuinte"] = limpo.Contribuinte;
        Texto(corpo, "observacoes", limpo.Observacoes);

        return corpo;
    }

    /// <summary>Reabre os campos a partir do JSON gravado em <c>clientes_pendentes.corpo</c>.</summary>
    /// <param name="json">O JSON do corpo.</param>
    /// <returns>Os campos.</returns>
    /// <exception cref="JsonException">O texto não é um corpo válido.</exception>
    public static ClienteNovo Ler(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        var corpo = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("O corpo do cliente pendente não é um objeto.");

        return new ClienteNovo(
            LerTexto(corpo, "tipo") ?? ClienteNovo.TipoPessoaJuridica,
            LerTexto(corpo, "cpf_cnpj"),
            LerTexto(corpo, "nome"),
            LerTexto(corpo, "nome_fantasia"),
            LerTexto(corpo, "ie"),
            LerTexto(corpo, "email"),
            LerTexto(corpo, "telefone"),
            LerTexto(corpo, "telefone_alternativo"),
            LerTexto(corpo, "cep"),
            LerTexto(corpo, "logradouro"),
            LerTexto(corpo, "numero"),
            LerTexto(corpo, "complemento"),
            LerTexto(corpo, "bairro"),
            LerTexto(corpo, "cidade"),
            LerTexto(corpo, "uf"),
            LerNumero(corpo, "regiao_id"),
            LerBooleano(corpo, "consumidor_final"),
            LerBooleano(corpo, "contribuinte"),
            LerNumero(corpo, "tipo_cobranca_id"),
            LerNumero(corpo, "plano_pagamento_id"),
            LerTexto(corpo, "observacoes"));
    }

    private static string? Vazio(string? texto) => string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();

    /// <summary>Só os dígitos; sem nenhum dígito, devolve o texto como veio (a validação o recusa em vez de o campo sumir).</summary>
    private static string? SoDigitos(string? texto)
    {
        var limpo = Vazio(texto);
        if (limpo is null)
        {
            return null;
        }

        var digitos = new string([.. limpo.Where(char.IsAsciiDigit)]);

        return digitos.Length > 0 ? digitos : limpo;
    }

    private static void Texto(JsonObject corpo, string nome, string? valor)
    {
        if (!string.IsNullOrEmpty(valor))
        {
            corpo[nome] = valor;
        }
    }

    private static string? LerTexto(JsonObject corpo, string nome) => corpo[nome] is JsonValue valor && valor.TryGetValue<string>(out var texto) ? texto : null;

    private static long? LerNumero(JsonObject corpo, string nome) => corpo[nome] is JsonValue valor && valor.TryGetValue<long>(out var numero) ? numero : null;

    private static bool LerBooleano(JsonObject corpo, string nome) => corpo[nome] is JsonValue valor && valor.TryGetValue<bool>(out var verdadeiro) && verdadeiro;
}
