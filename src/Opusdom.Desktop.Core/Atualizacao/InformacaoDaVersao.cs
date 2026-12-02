using System;

namespace Opusdom.Desktop.Core.Atualizacao;

/// <summary>
/// Uma versão publicada do app, como o servidor a descreve em <c>GET /aplicativos/atual</c>, já validada por <see cref="ConsultaDeVersao"/>. A URL é do
/// download e pode ser assinada, então nunca entra em log, mensagem de erro nem texto de objeto.
/// </summary>
/// <param name="Versao">A versão (SemVer válido).</param>
/// <param name="Sha256">O SHA-256 do instalador, em 64 caracteres hexadecimais minúsculos.</param>
/// <param name="Tamanho">O tamanho do instalador em bytes, se o servidor informou.</param>
/// <param name="Notas">As notas da versão, em texto puro (pode ser vazio).</param>
/// <param name="PublicadaEm">Quando a versão foi publicada, se o servidor informou.</param>
/// <param name="Url">O endereço <c>https</c> do download.</param>
public sealed record InformacaoDaVersao(string Versao, string Sha256, long? Tamanho, string Notas, DateTimeOffset? PublicadaEm, string Url)
{
    /// <summary>A versão e mais nada: sem a URL, que pode ser assinada.</summary>
    /// <returns>Por exemplo, <c>InformacaoDaVersao 0.9.0</c>.</returns>
    public override string ToString() => $"{nameof(InformacaoDaVersao)} {Versao}";
}
