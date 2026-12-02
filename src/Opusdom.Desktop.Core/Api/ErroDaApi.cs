using System;
using System.Collections.Generic;

namespace Opusdom.Desktop.Core.Api;

/// <summary>
/// Um erro que o servidor devolveu (resposta HTTP que não é de sucesso). A mensagem já vem em português, pronta para a tela. Nunca guarda token,
/// senha nem código de verificação.
/// </summary>
/// <param name="Status">O código HTTP (401, 422, 429, 500...).</param>
/// <param name="Mensagem">A mensagem em português para o usuário.</param>
/// <param name="Codigo">O campo <c>codigo</c> da resposta (identifica o erro para o app), se houver.</param>
/// <param name="Erros">Os erros por campo (<c>errors</c> do Laravel); vazio se não houver.</param>
/// <param name="EsperarPor">O <c>Retry-After</c> da resposta, se houver.</param>
/// <param name="Extras">Os demais campos de texto ou número da resposta (por exemplo, <c>preco_minimo</c> e <c>preco_final</c> do preço abaixo do mínimo), em texto.</param>
/// <param name="MensagemDoServidor">O campo <c>message</c> como o servidor mandou, sem a troca por texto padrão que <paramref name="Mensagem"/> faz em 401, 404, 429 e 5xx; <c>null</c> se a resposta não trouxe.</param>
public sealed record ErroDaApi(
    int Status,
    string Mensagem,
    string? Codigo = null,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? Erros = null,
    TimeSpan? EsperarPor = null,
    IReadOnlyDictionary<string, string>? Extras = null,
    string? MensagemDoServidor = null)
{
    /// <summary>Os erros por campo, nunca nulo.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> ErrosPorCampo { get; } = Erros ?? new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>Os campos extras da resposta, nunca nulo.</summary>
    public IReadOnlyDictionary<string, string> CamposExtras { get; } = Extras ?? new Dictionary<string, string>();

    /// <summary>O texto curto do erro, sem dado nenhum além do código e da mensagem.</summary>
    /// <returns>Por exemplo, <c>422: As credenciais não conferem.</c></returns>
    public override string ToString() => $"{Status}: {Mensagem}";
}
