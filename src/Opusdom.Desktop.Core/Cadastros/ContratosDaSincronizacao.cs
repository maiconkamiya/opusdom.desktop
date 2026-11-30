using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>Uma entidade no manifesto: <c>{entidade, ultima_versao, total}</c>.</summary>
internal sealed class ItemDoManifesto
{
    [JsonPropertyName("entidade")]
    public string Entidade { get; set; } = string.Empty;

    [JsonPropertyName("ultima_versao")]
    public string? UltimaVersao { get; set; }

    [JsonPropertyName("total")]
    public int Total { get; set; }
}

/// <summary>A resposta de <c>/sincronizacao/manifesto</c>.</summary>
internal sealed class RespostaDoManifesto
{
    [JsonPropertyName("data")]
    public List<ItemDoManifesto>? Data { get; set; }
}

/// <summary>O <c>meta</c> de uma página do delta.</summary>
internal sealed class MetaDaPagina
{
    [JsonPropertyName("proximo_cursor")]
    public string? ProximoCursor { get; set; }
}

/// <summary>Uma página do delta (ou de <c>?ids=</c>): os itens ficam como JSON e são lidos por entidade.</summary>
internal sealed class PaginaDoDelta
{
    [JsonPropertyName("data")]
    public List<JsonElement>? Data { get; set; }

    [JsonPropertyName("meta")]
    public MetaDaPagina? Meta { get; set; }
}

/// <summary>A resposta de <c>/sincronizacao/{entidade}/ids</c>.</summary>
internal sealed class RespostaDeIds
{
    [JsonPropertyName("data")]
    public List<long>? Data { get; set; }
}

/// <summary>O servidor mandou um item que o aplicativo não consegue ler (sem id, por exemplo).</summary>
internal sealed class RespostaInvalidaException : Exception
{
    public RespostaInvalidaException(string mensagem)
        : base(mensagem)
    {
    }
}

/// <summary>Leitura tolerante dos itens do servidor: números e textos numéricos valem como ids; decimais viram texto canônico (nunca <c>double</c>).</summary>
internal static class ItemJson
{
    public static long Id(JsonElement item, string nome = "id") =>
        IdOuNulo(item, nome) ?? throw new RespostaInvalidaException($"O item não traz o campo '{nome}'.");

    public static long? IdOuNulo(JsonElement item, string nome)
    {
        if (!item.TryGetProperty(nome, out var valor))
        {
            return null;
        }

        return valor.ValueKind switch
        {
            JsonValueKind.Number when valor.TryGetInt64(out var numero) => numero,
            JsonValueKind.String when long.TryParse(valor.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var numero) => numero,
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => throw new RespostaInvalidaException($"O campo '{nome}' não é um número."),
        };
    }

    public static string? Texto(JsonElement item, string nome)
    {
        if (!item.TryGetProperty(nome, out var valor))
        {
            return null;
        }

        return valor.ValueKind switch
        {
            JsonValueKind.String => valor.GetString(),
            JsonValueKind.Number => valor.GetRawText(),
            _ => null,
        };
    }

    public static string TextoObrigatorio(JsonElement item, string nome) => Texto(item, nome) ?? string.Empty;

    public static bool Booleano(JsonElement item, string nome, bool padrao)
    {
        if (!item.TryGetProperty(nome, out var valor))
        {
            return padrao;
        }

        return valor.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => valor.TryGetInt64(out var numero) && numero != 0,
            JsonValueKind.String => valor.GetString() is "1" or "true" or "True",
            _ => padrao,
        };
    }

    public static int? Inteiro(JsonElement item, string nome) => IdOuNulo(item, nome) is { } valor ? checked((int)valor) : null;

    /// <summary>Lê um decimal (texto "110.0000" ou número) e o devolve como texto canônico invariante; <c>null</c> se não há valor.</summary>
    public static string? Decimal(JsonElement item, string nome)
    {
        var texto = Texto(item, nome);
        if (string.IsNullOrWhiteSpace(texto))
        {
            return null;
        }

        if (!decimal.TryParse(texto, NumberStyles.Number, CultureInfo.InvariantCulture, out var valor))
        {
            throw new RespostaInvalidaException($"O campo '{nome}' não é um valor numérico.");
        }

        return valor.ToString(CultureInfo.InvariantCulture);
    }

    public static IReadOnlyList<long> ListaDeIds(JsonElement item, string nome)
    {
        var ids = new List<long>();
        if (item.TryGetProperty(nome, out var lista) && lista.ValueKind == JsonValueKind.Array)
        {
            foreach (var elemento in lista.EnumerateArray())
            {
                switch (elemento.ValueKind)
                {
                    case JsonValueKind.Number when elemento.TryGetInt64(out var numero):
                        ids.Add(numero);
                        break;
                    case JsonValueKind.String when long.TryParse(elemento.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var numero):
                        ids.Add(numero);
                        break;
                    default:
                        throw new RespostaInvalidaException($"A lista '{nome}' tem um valor que não é um número.");
                }
            }
        }

        return ids;
    }
}
