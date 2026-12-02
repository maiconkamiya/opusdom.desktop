using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Opusdom.Desktop.Core.Consultas;

/// <summary>
/// Lê um campo de texto do servidor sem quebrar quando ele vier como número, booleano ou nulo (a ReceitaWS e o ViaCEP nem sempre mandam texto): vira o texto
/// do valor, ou vazio.
/// </summary>
internal sealed class TextoTolerante : JsonConverter<string>
{
    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <inheritdoc />
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.String => reader.GetString() ?? string.Empty,
        JsonTokenType.Number => System.Text.Encoding.UTF8.GetString(reader.ValueSpan),
        JsonTokenType.True => "true",
        JsonTokenType.False => "false",
        JsonTokenType.Null => string.Empty,
        _ => SkipEDevolverVazio(ref reader),
    };

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);

    private static string SkipEDevolverVazio(ref Utf8JsonReader reader)
    {
        reader.Skip();

        return string.Empty;
    }
}

/// <summary>O envelope <c>{"data": ...}</c> das respostas de consulta.</summary>
/// <typeparam name="T">O tipo do conteúdo.</typeparam>
internal sealed class EnvelopeDeConsulta<T>
{
    /// <summary>O conteúdo.</summary>
    [JsonPropertyName("data")]
    public T? Data { get; set; }
}

/// <summary>
/// O que a Receita Federal (ReceitaWS) diz de um CNPJ, como o servidor devolve em <c>GET /consultas/cnpj/{cnpj}</c>. Só os campos que o app usa; campo novo
/// do servidor é ignorado. Texto ausente vira vazio.
/// </summary>
public sealed class ConsultaDeCnpj
{
    /// <summary>O CNPJ consultado.</summary>
    [JsonPropertyName("cnpj")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Cnpj { get; set; } = string.Empty;

    /// <summary>A razão social.</summary>
    [JsonPropertyName("razao_social")]
    [JsonConverter(typeof(TextoTolerante))]
    public string RazaoSocial { get; set; } = string.Empty;

    /// <summary>O nome fantasia.</summary>
    [JsonPropertyName("nome_fantasia")]
    [JsonConverter(typeof(TextoTolerante))]
    public string NomeFantasia { get; set; } = string.Empty;

    /// <summary>A situação cadastral (por exemplo, <c>ATIVA</c>, <c>BAIXADA</c>).</summary>
    [JsonPropertyName("situacao")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Situacao { get; set; } = string.Empty;

    /// <summary>O regime na Receita: <c>simples</c>, <c>mei</c> ou <c>outros</c>; vazio se a consulta não trouxe.</summary>
    [JsonPropertyName("regime_rfb")]
    [JsonConverter(typeof(TextoTolerante))]
    public string RegimeRfb { get; set; } = string.Empty;

    /// <summary>A rua.</summary>
    [JsonPropertyName("logradouro")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Logradouro { get; set; } = string.Empty;

    /// <summary>O número.</summary>
    [JsonPropertyName("numero")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Numero { get; set; } = string.Empty;

    /// <summary>O complemento.</summary>
    [JsonPropertyName("complemento")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Complemento { get; set; } = string.Empty;

    /// <summary>O bairro.</summary>
    [JsonPropertyName("bairro")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Bairro { get; set; } = string.Empty;

    /// <summary>O município.</summary>
    [JsonPropertyName("municipio")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Municipio { get; set; } = string.Empty;

    /// <summary>A UF.</summary>
    [JsonPropertyName("uf")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Uf { get; set; } = string.Empty;

    /// <summary>O CEP.</summary>
    [JsonPropertyName("cep")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Cep { get; set; } = string.Empty;

    /// <summary>O e-mail.</summary>
    [JsonPropertyName("email")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Email { get; set; } = string.Empty;

    /// <summary>O telefone (a Receita pode mandar mais de um, separados por barra).</summary>
    [JsonPropertyName("telefone")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Telefone { get; set; } = string.Empty;

    /// <inheritdoc />
    public override string ToString() => nameof(ConsultaDeCnpj);
}

/// <summary>O endereço de um CEP, como o servidor devolve em <c>GET /consultas/cep/{cep}</c>.</summary>
public sealed class ConsultaDeCep
{
    /// <summary>O CEP consultado.</summary>
    [JsonPropertyName("cep")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Cep { get; set; } = string.Empty;

    /// <summary>A rua.</summary>
    [JsonPropertyName("logradouro")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Logradouro { get; set; } = string.Empty;

    /// <summary>O complemento.</summary>
    [JsonPropertyName("complemento")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Complemento { get; set; } = string.Empty;

    /// <summary>O bairro.</summary>
    [JsonPropertyName("bairro")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Bairro { get; set; } = string.Empty;

    /// <summary>O município.</summary>
    [JsonPropertyName("municipio")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Municipio { get; set; } = string.Empty;

    /// <summary>A UF.</summary>
    [JsonPropertyName("uf")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Uf { get; set; } = string.Empty;

    /// <inheritdoc />
    public override string ToString() => nameof(ConsultaDeCep);
}

/// <summary>Uma inscrição estadual que a SEFAZ devolveu para o documento (<c>GET /consultas/cadastro-sefaz</c>).</summary>
public sealed class OcorrenciaDoCadastroSefaz
{
    /// <summary>A inscrição estadual.</summary>
    [JsonPropertyName("ie")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Ie { get; set; } = string.Empty;

    /// <summary>O CPF ou CNPJ.</summary>
    [JsonPropertyName("documento")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Documento { get; set; } = string.Empty;

    /// <summary>A UF da inscrição.</summary>
    [JsonPropertyName("uf")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Uf { get; set; } = string.Empty;

    /// <summary>A inscrição está habilitada (a SEFAZ aceita NF-e para este destinatário).</summary>
    [JsonPropertyName("habilitado")]
    public bool Habilitado { get; set; }

    /// <summary>A situação por extenso (por exemplo, <c>Habilitado</c>).</summary>
    [JsonPropertyName("situacao")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Situacao { get; set; } = string.Empty;

    /// <summary>A razão social.</summary>
    [JsonPropertyName("razao_social")]
    [JsonConverter(typeof(TextoTolerante))]
    public string RazaoSocial { get; set; } = string.Empty;

    /// <summary>O nome fantasia.</summary>
    [JsonPropertyName("nome_fantasia")]
    [JsonConverter(typeof(TextoTolerante))]
    public string NomeFantasia { get; set; } = string.Empty;

    /// <summary>O regime de apuração do ICMS.</summary>
    [JsonPropertyName("regime_apuracao")]
    [JsonConverter(typeof(TextoTolerante))]
    public string RegimeApuracao { get; set; } = string.Empty;

    /// <summary>A rua.</summary>
    [JsonPropertyName("logradouro")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Logradouro { get; set; } = string.Empty;

    /// <summary>O número.</summary>
    [JsonPropertyName("numero")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Numero { get; set; } = string.Empty;

    /// <summary>O complemento.</summary>
    [JsonPropertyName("complemento")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Complemento { get; set; } = string.Empty;

    /// <summary>O bairro.</summary>
    [JsonPropertyName("bairro")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Bairro { get; set; } = string.Empty;

    /// <summary>O município.</summary>
    [JsonPropertyName("municipio")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Municipio { get; set; } = string.Empty;

    /// <summary>O CEP.</summary>
    [JsonPropertyName("cep")]
    [JsonConverter(typeof(TextoTolerante))]
    public string Cep { get; set; } = string.Empty;

    /// <inheritdoc />
    public override string ToString() => nameof(OcorrenciaDoCadastroSefaz);
}

/// <summary>A resposta da consulta de cadastro na SEFAZ: zero, uma ou várias ocorrências.</summary>
public sealed class ResultadoDoCadastroSefaz
{
    /// <summary>As inscrições encontradas.</summary>
    [JsonPropertyName("ocorrencias")]
    public List<OcorrenciaDoCadastroSefaz> Ocorrencias { get; set; } = [];

    /// <inheritdoc />
    public override string ToString() => nameof(ResultadoDoCadastroSefaz);
}
