using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Opusdom.Desktop.Core.Sessao;

/// <summary>O usuário, como o servidor o descreve em <c>/login</c> e <c>/me</c>.</summary>
internal sealed class UsuarioDaApi
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("nome")]
    public string Nome { get; set; } = string.Empty;

    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;
}

/// <summary>A empresa, como o servidor a descreve em <c>/login</c> e <c>/me</c>. O <c>id</c> é texto.</summary>
internal sealed class TenantDaApi
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("nome")]
    public string Nome { get; set; } = string.Empty;
}

/// <summary>A resposta de <c>/login</c> e de <c>/login/2fa</c>: ou o token, ou o pedido do código de verificação. Nunca imprime o token.</summary>
internal sealed class RespostaDoLogin
{
    [JsonPropertyName("requer_2fa")]
    public bool Requer2Fa { get; set; }

    [JsonPropertyName("desafio")]
    public string? Desafio { get; set; }

    [JsonPropertyName("token")]
    public string? Token { get; set; }

    [JsonPropertyName("expires_at")]
    public DateTimeOffset? ExpiraEm { get; set; }

    [JsonPropertyName("usuario")]
    public UsuarioDaApi? Usuario { get; set; }

    [JsonPropertyName("tenant")]
    public TenantDaApi? Tenant { get; set; }

    public override string ToString() => nameof(RespostaDoLogin);
}

/// <summary>A resposta de <c>/me</c>.</summary>
internal sealed class RespostaDoPerfil
{
    [JsonPropertyName("usuario")]
    public UsuarioDaApi? Usuario { get; set; }

    [JsonPropertyName("tenant")]
    public TenantDaApi? Tenant { get; set; }

    [JsonPropertyName("permissoes")]
    public List<string>? Permissoes { get; set; }
}

/// <summary>O corpo de <c>/login</c>. Tem a senha: nunca imprime nada.</summary>
internal sealed class PedidoDeLogin
{
    [JsonPropertyName("tenant")]
    public string Empresa { get; set; } = string.Empty;

    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("password")]
    public string Senha { get; set; } = string.Empty;

    [JsonPropertyName("device_name")]
    public string NomeDoDispositivo { get; set; } = string.Empty;

    public override string ToString() => nameof(PedidoDeLogin);
}

/// <summary>O corpo de <c>/login/2fa</c>. Tem o código de verificação: nunca imprime nada.</summary>
internal sealed class PedidoDeSegundoFator
{
    [JsonPropertyName("desafio")]
    public string Desafio { get; set; } = string.Empty;

    [JsonPropertyName("codigo")]
    public string Codigo { get; set; } = string.Empty;

    [JsonPropertyName("device_name")]
    public string NomeDoDispositivo { get; set; } = string.Empty;

    public override string ToString() => nameof(PedidoDeSegundoFator);
}
