using System;

using Opusdom.Desktop.Core.Dados;

namespace Opusdom.Desktop.Core.Configuracao;

/// <summary>
/// A URL base do servidor (o opusdom.app). Fica na tabela <c>configuracao</c> do banco local e é lida a cada chamada, então "Sair" (que apaga o banco)
/// devolve o padrão. Só <c>https://</c> é aceito, exceto <c>http://</c> para <c>localhost</c> e IP, que existem para desenvolvimento.
/// </summary>
public sealed class ConfiguracaoDoServidor
{
    /// <summary>O servidor de produção.</summary>
    public const string UrlPadrao = "https://opusdom.app";

    /// <summary>A chave da URL na tabela <c>configuracao</c>.</summary>
    public const string ChaveDaUrl = "servidor_url";

    private readonly BancoLocal _banco;

    /// <summary>Cria a configuração sobre o banco local (que já precisa estar aberto).</summary>
    /// <param name="banco">O banco local.</param>
    public ConfiguracaoDoServidor(BancoLocal banco)
    {
        ArgumentNullException.ThrowIfNull(banco);
        _banco = banco;
    }

    /// <summary>Disparado depois que a URL foi trocada.</summary>
    public event Action? Alterada;

    /// <summary>A URL base em uso, sem barra final (a gravada, ou <see cref="UrlPadrao"/>).</summary>
    public string UrlBase
    {
        get
        {
            var gravada = _banco.LerConfiguracao(ChaveDaUrl);

            return gravada is not null && TentarNormalizar(gravada, out var url, out _) ? url : UrlPadrao;
        }
    }

    /// <summary>Valida e normaliza uma URL digitada.</summary>
    /// <param name="texto">O que o usuário digitou.</param>
    /// <param name="url">A URL normalizada (sem barra final), se válida.</param>
    /// <param name="erro">A mensagem em português, se inválida.</param>
    /// <returns><c>true</c> se a URL é válida.</returns>
    public static bool TentarNormalizar(string? texto, out string url, out string erro)
    {
        url = string.Empty;
        erro = string.Empty;

        var limpo = texto?.Trim();
        if (string.IsNullOrEmpty(limpo))
        {
            erro = "Informe o endereço do servidor.";

            return false;
        }

        if (!Uri.TryCreate(limpo, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            erro = "Endereço inválido. Use um endereço começando com https://, por exemplo https://opusdom.app.";

            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            erro = "O endereço não pode ter usuário, parâmetros nem âncora.";

            return false;
        }

        if (uri.Scheme == Uri.UriSchemeHttp && !EhEnderecoDeDesenvolvimento(uri))
        {
            erro = "Endereço sem https só é aceito para localhost ou um IP da rede (desenvolvimento).";

            return false;
        }

        url = uri.GetLeftPart(UriPartial.Path).TrimEnd('/');

        return true;
    }

    /// <summary>Troca a URL do servidor e grava no banco.</summary>
    /// <param name="texto">A URL digitada.</param>
    /// <param name="erro">A mensagem em português se a URL é inválida.</param>
    /// <returns><c>true</c> se a URL foi aceita e gravada.</returns>
    public bool TentarAlterar(string? texto, out string erro)
    {
        if (!TentarNormalizar(texto, out var url, out erro))
        {
            return false;
        }

        _banco.GravarConfiguracao(ChaveDaUrl, url);
        Alterada?.Invoke();

        return true;
    }

    /// <inheritdoc />
    public override string ToString() => nameof(ConfiguracaoDoServidor);

    private static bool EhEnderecoDeDesenvolvimento(Uri uri) =>
        uri.IsLoopback
        || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
        || uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6;
}
