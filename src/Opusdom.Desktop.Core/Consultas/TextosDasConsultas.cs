using System;
using System.Collections.Generic;

namespace Opusdom.Desktop.Core.Consultas;

/// <summary>Os textos que a tela mostra do resultado das consultas (situação na Receita e na SEFAZ, regime, linha da lista de ocorrências), sem travessão.</summary>
public static class TextosDasConsultas
{
    /// <summary>O aviso de que a SEFAZ pode negar NF-e para o destinatário não habilitado.</summary>
    public const string AvisoDeNaoHabilitado = "NF-e para este destinatário pode ser denegada";

    /// <summary>Diz se a situação do CNPJ é conhecida e diferente de ATIVA (o web só avisa, nunca bloqueia).</summary>
    /// <param name="situacao">A situação da Receita.</param>
    /// <returns><c>true</c> se é irregular.</returns>
    public static bool SituacaoIrregular(string? situacao)
    {
        var texto = (situacao ?? string.Empty).Trim();

        return texto.Length > 0 && !string.Equals(texto, "ATIVA", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>O nome do regime na Receita (<c>simples</c>, <c>mei</c>, <c>outros</c>); vazio se não veio.</summary>
    /// <param name="regime">O código do regime.</param>
    /// <returns>O texto, ou vazio.</returns>
    public static string RotuloDoRegime(string? regime) => (regime ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "simples" => "Simples Nacional",
        "mei" => "MEI",
        "outros" => "Fora do Simples Nacional",
        _ => string.Empty,
    };

    /// <summary>"Situação na Receita: ATIVA · Simples Nacional" (sem situação, não há o que mostrar).</summary>
    /// <param name="consulta">A consulta de CNPJ.</param>
    /// <returns>O texto, ou vazio.</returns>
    public static string SituacaoNaReceita(ConsultaDeCnpj consulta)
    {
        ArgumentNullException.ThrowIfNull(consulta);

        var situacao = consulta.Situacao.Trim().ToUpperInvariant();
        if (situacao.Length == 0)
        {
            return string.Empty;
        }

        var regime = RotuloDoRegime(consulta.RegimeRfb);

        return "Situação na Receita: " + situacao + (regime.Length > 0 ? " · " + regime : string.Empty);
    }

    /// <summary>O aviso do web para o destinatário com CNPJ irregular (rejeição 182); vazio se está ativo ou a situação é desconhecida.</summary>
    /// <param name="situacao">A situação da Receita.</param>
    /// <returns>O aviso, ou vazio.</returns>
    public static string AvisoDaSituacaoNaReceita(string? situacao) => SituacaoIrregular(situacao)
        ? $"O CNPJ está com situação {situacao!.Trim().ToUpperInvariant()} na Receita Federal. A SEFAZ rejeita NF-e e NFC-e para destinatário com CNPJ irregular (rejeição 182)."
        : string.Empty;

    /// <summary>"Situação na SEFAZ-AM: Habilitado · Normal".</summary>
    /// <param name="ocorrencia">A inscrição.</param>
    /// <param name="uf">A UF consultada (usada se a ocorrência não traz a dela).</param>
    /// <returns>O texto.</returns>
    public static string SituacaoNaSefaz(OcorrenciaDoCadastroSefaz ocorrencia, string? uf)
    {
        ArgumentNullException.ThrowIfNull(ocorrencia);

        var sigla = string.IsNullOrWhiteSpace(ocorrencia.Uf) ? (uf ?? string.Empty).Trim().ToUpperInvariant() : ocorrencia.Uf.Trim().ToUpperInvariant();
        var situacao = string.IsNullOrWhiteSpace(ocorrencia.Situacao) ? (ocorrencia.Habilitado ? "Habilitado" : "Não habilitado") : ocorrencia.Situacao.Trim();
        var regime = ocorrencia.RegimeApuracao.Trim();

        return "Situação na SEFAZ" + (sigla.Length > 0 ? "-" + sigla : string.Empty) + ": " + situacao + (regime.Length > 0 ? " · " + regime : string.Empty);
    }

    /// <summary>A linha de uma ocorrência na lista para escolher: "IE 041234567 · Habilitado · Manaus".</summary>
    /// <param name="ocorrencia">A inscrição.</param>
    /// <returns>O texto.</returns>
    public static string LinhaDaOcorrencia(OcorrenciaDoCadastroSefaz ocorrencia)
    {
        ArgumentNullException.ThrowIfNull(ocorrencia);

        var partes = new List<string>
        {
            ocorrencia.Ie.Trim().Length > 0 ? "IE " + ocorrencia.Ie.Trim() : "Sem inscrição estadual",
            string.IsNullOrWhiteSpace(ocorrencia.Situacao) ? (ocorrencia.Habilitado ? "Habilitado" : "Não habilitado") : ocorrencia.Situacao.Trim(),
        };
        if (!string.IsNullOrWhiteSpace(ocorrencia.Municipio))
        {
            partes.Add(ocorrencia.Municipio.Trim());
        }

        return string.Join(" · ", partes);
    }
}
