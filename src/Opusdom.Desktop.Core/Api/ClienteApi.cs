using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Opusdom.Desktop.Core.Api;

/// <summary>
/// O cliente da API do app mobile do opusdom.app (<c>/api/mobile/v1</c>). Traduz cada resposta em <see cref="ResultadoApi{T}"/>: erro do servidor vira
/// <see cref="ErroDaApi"/> com mensagem em português e falta de rede ou tempo esgotado vira falha de conexão, sem exceção. Token, senha e código de
/// verificação nunca entram em mensagem, exceção ou texto de objeto, e o app não escreve log com eles.
/// </summary>
public sealed class ClienteApi : IDisposable
{
    /// <summary>O prefixo de todas as rotas.</summary>
    public const string PrefixoDaApi = "/api/mobile/v1";

    /// <summary>O tempo limite de cada chamada.</summary>
    public static readonly TimeSpan TempoLimitePadrao = TimeSpan.FromSeconds(20);

    private static readonly JsonSerializerOptions OpcoesDeJson = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _http;
    private readonly Func<string> _urlBase;
    private readonly Func<string?> _token;

    /// <summary>Cria o cliente.</summary>
    /// <param name="manipulador">O manipulador HTTP (nos testes, um simulado). <c>null</c> usa o do .NET.</param>
    /// <param name="urlBase">Devolve a URL base do servidor, lida a cada chamada (o usuário pode trocá-la).</param>
    /// <param name="token">Devolve o token da sessão atual, ou <c>null</c> se não há sessão.</param>
    public ClienteApi(HttpMessageHandler? manipulador, Func<string> urlBase, Func<string?> token)
    {
        ArgumentNullException.ThrowIfNull(urlBase);
        ArgumentNullException.ThrowIfNull(token);

        _http = manipulador is null ? new HttpClient() : new HttpClient(manipulador, disposeHandler: false);
        _http.Timeout = Timeout.InfiniteTimeSpan;
        _urlBase = urlBase;
        _token = token;
    }

    /// <summary>Disparado a cada resposta ou falha de rede: <c>true</c> se o servidor respondeu (qualquer status), <c>false</c> se não houve resposta.</summary>
    public event Action<bool>? ServidorRespondeu;

    /// <summary>Disparado quando uma chamada autenticada recebe 401: o token não vale mais.</summary>
    public event Action? SessaoVencida;

    /// <summary>Chama <c>GET</c>.</summary>
    /// <typeparam name="T">O tipo do corpo de sucesso.</typeparam>
    /// <param name="caminho">O caminho depois de <see cref="PrefixoDaApi"/>, por exemplo <c>/me</c>.</param>
    /// <param name="opcoes">Opções da chamada.</param>
    /// <param name="cancelamento">Cancelamento do chamador.</param>
    /// <returns>O resultado.</returns>
    public Task<ResultadoApi<T>> ObterAsync<T>(string caminho, OpcoesDaChamada? opcoes = null, CancellationToken cancelamento = default) =>
        EnviarAsync<T>(HttpMethod.Get, caminho, null, opcoes ?? new OpcoesDaChamada(), cancelamento);

    /// <summary>Chama <c>POST</c> com corpo JSON.</summary>
    /// <typeparam name="T">O tipo do corpo de sucesso.</typeparam>
    /// <param name="caminho">O caminho depois de <see cref="PrefixoDaApi"/>, por exemplo <c>/login</c>.</param>
    /// <param name="corpo">O objeto a enviar como JSON (ou <c>null</c>).</param>
    /// <param name="opcoes">Opções da chamada.</param>
    /// <param name="cancelamento">Cancelamento do chamador.</param>
    /// <returns>O resultado.</returns>
    public Task<ResultadoApi<T>> PostarAsync<T>(string caminho, object? corpo, OpcoesDaChamada? opcoes = null, CancellationToken cancelamento = default) =>
        EnviarAsync<T>(HttpMethod.Post, caminho, corpo, opcoes ?? new OpcoesDaChamada(), cancelamento);

    /// <summary>
    /// Testa se o servidor responde: um <c>GET /me</c> sem token. Qualquer resposta HTTP, mesmo 401, prova que o servidor está no ar.
    /// </summary>
    /// <param name="tempoLimite">Quanto esperar pela resposta.</param>
    /// <param name="cancelamento">Cancelamento do chamador.</param>
    /// <returns><c>true</c> se o servidor respondeu.</returns>
    public async Task<bool> TestarAlcanceAsync(TimeSpan? tempoLimite = null, CancellationToken cancelamento = default)
    {
        var resultado = await ObterAsync<Vazio>("/me", new OpcoesDaChamada { Autenticada = false, TempoLimite = tempoLimite ?? TimeSpan.FromSeconds(8) }, cancelamento)
            .ConfigureAwait(false);

        return !resultado.FalhaDeConexao;
    }

    /// <inheritdoc />
    public void Dispose() => _http.Dispose();

    /// <inheritdoc />
    public override string ToString() => nameof(ClienteApi);

    private async Task<ResultadoApi<T>> EnviarAsync<T>(HttpMethod metodo, string caminho, object? corpo, OpcoesDaChamada opcoes, CancellationToken cancelamento)
    {
        using var requisicao = new HttpRequestMessage(metodo, new Uri(_urlBase().TrimEnd('/') + PrefixoDaApi + caminho, UriKind.Absolute));
        requisicao.Headers.UserAgent.ParseAdd("OpusDomDesktop/" + VersaoDoApp.Atual);
        requisicao.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        string? tokenEnviado = null;
        if (opcoes.Autenticada)
        {
            tokenEnviado = opcoes.TokenExplicito ?? _token();
            if (!string.IsNullOrEmpty(tokenEnviado))
            {
                requisicao.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenEnviado);
            }
        }

        if (!string.IsNullOrEmpty(opcoes.ChaveDeIdempotencia))
        {
            requisicao.Headers.TryAddWithoutValidation("Idempotency-Key", opcoes.ChaveDeIdempotencia);
        }

        if (corpo is not null)
        {
            requisicao.Content = new StringContent(JsonSerializer.Serialize(corpo, OpcoesDeJson), Encoding.UTF8, "application/json");
        }

        using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancelamento);
        limite.CancelAfter(opcoes.TempoLimite ?? TempoLimitePadrao);

        HttpResponseMessage resposta;
        string texto;
        try
        {
            resposta = await _http.SendAsync(requisicao, HttpCompletionOption.ResponseContentRead, limite.Token).ConfigureAwait(false);
            texto = await resposta.Content.ReadAsStringAsync(limite.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancelamento.IsCancellationRequested)
        {
            ServidorRespondeu?.Invoke(false);

            return ResultadoApi<T>.DeFalhaDeConexao();
        }
        catch (Exception excecao) when (excecao is HttpRequestException or IOException or InvalidOperationException or UriFormatException)
        {
            ServidorRespondeu?.Invoke(false);

            return ResultadoApi<T>.DeFalhaDeConexao();
        }

        using (resposta)
        {
            ServidorRespondeu?.Invoke(true);

            if (resposta.IsSuccessStatusCode)
            {
                return LerSucesso<T>(resposta.StatusCode, texto);
            }

            var status = (int)resposta.StatusCode;
            if (status == (int)HttpStatusCode.Unauthorized && !string.IsNullOrEmpty(tokenEnviado) && opcoes.TokenExplicito is null)
            {
                SessaoVencida?.Invoke();
            }

            return ResultadoApi<T>.DeErro(LerErro(status, texto, resposta.Headers.RetryAfter));
        }
    }

    private static ResultadoApi<T> LerSucesso<T>(HttpStatusCode status, string texto)
    {
        if (typeof(T) == typeof(Vazio))
        {
            return ResultadoApi<T>.DeSucesso((T)(object)default(Vazio));
        }

        try
        {
            var valor = string.IsNullOrWhiteSpace(texto) ? default : JsonSerializer.Deserialize<T>(texto, OpcoesDeJson);
            if (valor is not null)
            {
                return ResultadoApi<T>.DeSucesso(valor);
            }
        }
        catch (JsonException)
        {
            // Cai no erro de resposta inesperada logo abaixo; o texto da resposta (que pode ter token) não vai para a mensagem.
        }

        return ResultadoApi<T>.DeErro(new ErroDaApi((int)status, "O servidor devolveu uma resposta que o aplicativo não entendeu."));
    }

    private static ErroDaApi LerErro(int status, string texto, RetryConditionHeaderValue? retryAfter)
    {
        string? mensagemDoServidor = null;
        string? codigo = null;
        Dictionary<string, IReadOnlyList<string>>? erros = null;
        Dictionary<string, string>? extras = null;

        try
        {
            using var documento = JsonDocument.Parse(texto);
            if (documento.RootElement.ValueKind == JsonValueKind.Object)
            {
                var raiz = documento.RootElement;
                if (raiz.TryGetProperty("message", out var mensagem) && mensagem.ValueKind == JsonValueKind.String)
                {
                    mensagemDoServidor = mensagem.GetString();
                }

                if (raiz.TryGetProperty("codigo", out var elementoCodigo) && elementoCodigo.ValueKind == JsonValueKind.String)
                {
                    codigo = elementoCodigo.GetString();
                }

                if (raiz.TryGetProperty("errors", out var elementoErros) && elementoErros.ValueKind == JsonValueKind.Object)
                {
                    erros = [];
                    foreach (var campo in elementoErros.EnumerateObject())
                    {
                        var lista = new List<string>();
                        if (campo.Value.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in campo.Value.EnumerateArray())
                            {
                                if (item.ValueKind == JsonValueKind.String && item.GetString() is { } frase)
                                {
                                    lista.Add(frase);
                                }
                            }
                        }

                        erros[campo.Name] = lista;
                    }
                }

                foreach (var campo in raiz.EnumerateObject())
                {
                    if (campo.Name is "message" or "codigo" or "errors")
                    {
                        continue;
                    }

                    if (campo.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                    {
                        extras ??= [];
                        extras[campo.Name] = campo.Value.ValueKind == JsonValueKind.String ? campo.Value.GetString() ?? string.Empty : campo.Value.GetRawText();
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Corpo que não é JSON (página de erro de proxy, por exemplo): vale a mensagem padrão do status.
        }

        var espera = LerEspera(retryAfter);
        if (string.IsNullOrWhiteSpace(mensagemDoServidor) && erros is not null)
        {
            foreach (var lista in erros.Values)
            {
                if (lista.Count > 0)
                {
                    mensagemDoServidor = lista[0];
                    break;
                }
            }
        }

        return new ErroDaApi(status, MensagemDoErro(status, mensagemDoServidor, espera), codigo, erros, espera, extras, string.IsNullOrWhiteSpace(mensagemDoServidor) ? null : mensagemDoServidor.Trim());
    }

    /// <summary>
    /// Em 401, 404, 429 e 5xx o Laravel responde em inglês ("Unauthenticated.", "Too Many Attempts."), então o app usa o texto dele; nos demais erros
    /// a mensagem do servidor (já em português) tem prioridade.
    /// </summary>
    private static string MensagemDoErro(int status, string? doServidor, TimeSpan? espera)
    {
        switch (status)
        {
            case 401:
                return "Sua sessão venceu. Entre de novo.";
            case 404:
                return "O servidor não encontrou o que o aplicativo pediu.";
            case 429:
                return espera is { } tempo && tempo > TimeSpan.Zero
                    ? $"Muitas tentativas, tente em {Math.Ceiling(tempo.TotalSeconds).ToString("0", CultureInfo.InvariantCulture)} segundos."
                    : "Muitas tentativas, tente em instantes.";
            case >= 500:
                return "O servidor não conseguiu atender agora. Tente novamente em instantes.";
        }

        if (!string.IsNullOrWhiteSpace(doServidor))
        {
            return doServidor.Trim();
        }

        return status switch
        {
            403 => "Você não tem permissão para fazer isto.",
            422 => "Os dados informados não são válidos.",
            _ => "O servidor recusou o pedido.",
        };
    }

    private static TimeSpan? LerEspera(RetryConditionHeaderValue? retryAfter)
    {
        if (retryAfter?.Delta is { } delta)
        {
            return delta;
        }

        if (retryAfter?.Date is { } data)
        {
            var restante = data - DateTimeOffset.UtcNow;

            return restante > TimeSpan.Zero ? restante : null;
        }

        return null;
    }
}

/// <summary>Opções de uma chamada à API.</summary>
public sealed class OpcoesDaChamada
{
    /// <summary>Envia o <c>Authorization: Bearer</c> da sessão (padrão: sim).</summary>
    public bool Autenticada { get; init; } = true;

    /// <summary>
    /// Um token a usar no lugar do da sessão (o app só o usa para revogar um token que acabou de ser recusado). Um 401 com ele não marca a sessão
    /// como vencida. Nunca é exibido nem registrado.
    /// </summary>
    public string? TokenExplicito { get; init; }

    /// <summary>O <c>Idempotency-Key</c> da chamada, se houver.</summary>
    public string? ChaveDeIdempotencia { get; init; }

    /// <summary>O tempo limite desta chamada (padrão: <see cref="ClienteApi.TempoLimitePadrao"/>).</summary>
    public TimeSpan? TempoLimite { get; init; }

    /// <inheritdoc />
    public override string ToString() => nameof(OpcoesDaChamada);
}
