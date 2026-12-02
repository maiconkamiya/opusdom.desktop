using System;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Api;

namespace Opusdom.Desktop.Core.Atualizacao;

/// <summary>Como terminou a consulta da versão publicada.</summary>
public enum DesfechoDaConsulta
{
    /// <summary>Não há versão mais nova que a instalada.</summary>
    SemNovidade,

    /// <summary>Há uma versão mais nova (<see cref="ResultadoDaConsulta.Informacao"/>).</summary>
    Disponivel,

    /// <summary>Não foi possível saber (sem rede, sem sessão, 401, 404, 422, resposta que não passa na validação). Nunca é um erro para o usuário.</summary>
    Indisponivel,
}

/// <summary>O resultado de <see cref="ConsultaDeVersao.ConsultarAsync"/>.</summary>
public sealed class ResultadoDaConsulta
{
    private ResultadoDaConsulta(DesfechoDaConsulta desfecho, InformacaoDaVersao? informacao)
    {
        Desfecho = desfecho;
        Informacao = informacao;
    }

    /// <summary>Como terminou.</summary>
    public DesfechoDaConsulta Desfecho { get; }

    /// <summary>A versão nova, só quando <see cref="Desfecho"/> é <see cref="DesfechoDaConsulta.Disponivel"/>.</summary>
    public InformacaoDaVersao? Informacao { get; }

    /// <summary>Não há nada mais novo.</summary>
    public static ResultadoDaConsulta SemNovidade { get; } = new(DesfechoDaConsulta.SemNovidade, null);

    /// <summary>Não foi possível saber.</summary>
    public static ResultadoDaConsulta Indisponivel { get; } = new(DesfechoDaConsulta.Indisponivel, null);

    /// <summary>Há uma versão mais nova.</summary>
    /// <param name="informacao">A versão.</param>
    /// <returns>O resultado.</returns>
    public static ResultadoDaConsulta DeDisponivel(InformacaoDaVersao informacao)
    {
        ArgumentNullException.ThrowIfNull(informacao);

        return new ResultadoDaConsulta(DesfechoDaConsulta.Disponivel, informacao);
    }

    /// <inheritdoc />
    public override string ToString() => Desfecho.ToString();
}

/// <summary>
/// Pergunta ao servidor qual é a versão atual do app (<c>GET /api/mobile/v1/aplicativos/atual</c>, com o token do usuário logado: a credencial de
/// publicação <c>opr_...</c> nunca está num app instalado). Valida a resposta inteira (versão SemVer, SHA-256 de 64 hexadecimais, URL <c>https</c>);
/// qualquer coisa fora disso, e qualquer falha de rede ou de status, vira <see cref="DesfechoDaConsulta.Indisponivel"/>, sem exceção para o chamador.
/// </summary>
public sealed class ConsultaDeVersao
{
    /// <summary>O identificador do aplicativo no servidor.</summary>
    public const string Aplicativo = "opusdom-desktop";

    /// <summary>A plataforma deste app.</summary>
    public const string Plataforma = "windows";

    /// <summary>O tamanho máximo aceito para as notas (o resto é cortado).</summary>
    public const int LimiteDasNotas = 4000;

    private readonly ClienteApi _api;

    /// <summary>Cria a consulta.</summary>
    /// <param name="api">O cliente da API (leva o token da sessão).</param>
    public ConsultaDeVersao(ClienteApi api)
    {
        ArgumentNullException.ThrowIfNull(api);

        _api = api;
    }

    /// <summary>Consulta e compara com a versão instalada.</summary>
    /// <param name="versaoInstalada">A versão em uso (SemVer).</param>
    /// <param name="cancelamento">Cancelamento.</param>
    /// <returns>O resultado; nunca lança por falha de rede, de status ou de conteúdo.</returns>
    public async Task<ResultadoDaConsulta> ConsultarAsync(string versaoInstalada, CancellationToken cancelamento = default)
    {
        if (!VersaoSemantica.TentarLer(versaoInstalada, out var instalada))
        {
            return ResultadoDaConsulta.Indisponivel;
        }

        ResultadoApi<RespostaDaVersaoAtual> resultado;
        try
        {
            resultado = await _api.ObterAsync<RespostaDaVersaoAtual>($"/aplicativos/atual?aplicativo={Aplicativo}&plataforma={Plataforma}", cancelamento: cancelamento).ConfigureAwait(false);
        }
        catch (Exception excecao) when (excecao is not OperationCanceledException)
        {
            return ResultadoDaConsulta.Indisponivel;
        }

        if (!resultado.Sucesso)
        {
            return ResultadoDaConsulta.Indisponivel;
        }

        var informacao = Validar(resultado.Valor.Dados);
        if (informacao is null)
        {
            return ResultadoDaConsulta.Indisponivel;
        }

        // A validação já provou que a versão é SemVer.
        _ = VersaoSemantica.TentarLer(informacao.Versao, out var publicada);

        return publicada > instalada ? ResultadoDaConsulta.DeDisponivel(informacao) : ResultadoDaConsulta.SemNovidade;
    }

    /// <inheritdoc />
    public override string ToString() => nameof(ConsultaDeVersao);

    private static InformacaoDaVersao? Validar(DadosDaVersao? dados)
    {
        if (dados is null || !VersaoSemantica.TentarLer(dados.Versao, out var versao))
        {
            return null;
        }

        var sha256 = dados.Sha256?.Trim();
        if (sha256 is null || sha256.Length != 64 || !EhHexadecimal(sha256))
        {
            return null;
        }

        if (dados.Tamanho is < 0)
        {
            return null;
        }

        if (!Uri.TryCreate(dados.Url, UriKind.Absolute, out var endereco) || endereco.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(endereco.Host))
        {
            return null;
        }

        var notas = (dados.Notas ?? string.Empty).Trim();
        if (notas.Length > LimiteDasNotas)
        {
            notas = notas[..LimiteDasNotas];
        }

        return new InformacaoDaVersao(versao.ToString(), sha256.ToLower(CultureInfo.InvariantCulture), dados.Tamanho, notas, dados.PublicadaEm, endereco.AbsoluteUri);
    }

    private static bool EhHexadecimal(string texto)
    {
        foreach (var caractere in texto)
        {
            if (!char.IsAsciiHexDigit(caractere))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>O envelope de <c>GET /aplicativos/atual</c>: <c>{"data": {...}}</c>.</summary>
internal sealed class RespostaDaVersaoAtual
{
    [JsonPropertyName("data")]
    public DadosDaVersao? Dados { get; set; }

    public override string ToString() => nameof(RespostaDaVersaoAtual);
}

/// <summary>Os campos da versão publicada. A URL pode ser assinada: nunca aparece em texto.</summary>
internal sealed class DadosDaVersao
{
    [JsonPropertyName("versao")]
    public string? Versao { get; set; }

    [JsonPropertyName("sha256")]
    public string? Sha256 { get; set; }

    [JsonPropertyName("tamanho")]
    public long? Tamanho { get; set; }

    [JsonPropertyName("notas")]
    public string? Notas { get; set; }

    [JsonPropertyName("publicada_em")]
    public DateTimeOffset? PublicadaEm { get; set; }

    [JsonPropertyName("url")]
    public string? Url { get; set; }

    public override string ToString() => nameof(DadosDaVersao);
}
