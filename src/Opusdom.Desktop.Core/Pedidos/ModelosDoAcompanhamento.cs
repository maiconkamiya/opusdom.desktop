using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>A resposta de <c>GET /pedidos-venda/{id}</c>: <c>{"data": {...}}</c>. Só o que o app guarda; itens, cliente e vendedor são ignorados.</summary>
internal sealed class RespostaDoShow
{
    [JsonPropertyName("data")]
    public DadosDoPedidoConsultado? Data { get; set; }
}

/// <summary>Os campos do pedido consultado que o app guarda.</summary>
internal sealed class DadosDoPedidoConsultado
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("motivo_bloqueio")]
    public string? MotivoBloqueio { get; set; }

    [JsonPropertyName("vtotal_nfe")]
    public JsonElement TotalDoServidor { get; set; }
}

/// <summary>O que uma consulta ao servidor trouxe de um pedido enviado e que o app grava.</summary>
/// <param name="Status">O status do servidor, já normalizado (minúsculas).</param>
/// <param name="MotivoBloqueio">O motivo do bloqueio de crédito; <c>null</c> quando o pedido não está bloqueado.</param>
/// <param name="Total">O total calculado pelo servidor (<c>vtotal_nfe</c>); <c>null</c> mantém o que estava gravado.</param>
public sealed record StatusConsultado(string Status, string? MotivoBloqueio, decimal? Total);

/// <summary>Um pedido enviado que o acompanhamento ainda consulta.</summary>
/// <param name="Id">O UUID do pedido neste computador.</param>
/// <param name="NumeroLocal">O número local ("Pedido 12").</param>
/// <param name="ServidorPedidoId">O id do pedido no servidor.</param>
/// <param name="Status">O último status conhecido.</param>
public sealed record PedidoParaAcompanhar(Guid Id, int NumeroLocal, long ServidorPedidoId, string? Status);

/// <summary>O que gravar uma consulta feita com sucesso produziu.</summary>
/// <param name="Gravou"><c>false</c> se o pedido deixou de estar "enviado" (ou foi apagado) no meio do caminho: nada foi gravado.</param>
/// <param name="Mudou"><c>true</c> se o status é outro que o gravado antes.</param>
/// <param name="StatusAnterior">O status de antes da consulta.</param>
/// <param name="StatusAtual">O status de depois da consulta.</param>
public sealed record RegistroDaConsulta(bool Gravou, bool Mudou, string? StatusAnterior, string? StatusAtual);

/// <summary>Uma mudança de status que o vendedor ainda não viu.</summary>
/// <param name="Id">O UUID do pedido.</param>
/// <param name="NumeroLocal">O número local.</param>
/// <param name="StatusAnterior">O status de antes da mudança.</param>
/// <param name="StatusAtual">O status de agora.</param>
/// <param name="MotivoBloqueio">O motivo do bloqueio, se o pedido ainda está bloqueado.</param>
/// <param name="MudouEm">Quando o app viu a mudança (UTC).</param>
public sealed record MudancaDeStatus(Guid Id, int NumeroLocal, string? StatusAnterior, string? StatusAtual, string? MotivoBloqueio, DateTimeOffset? MudouEm);

/// <summary>Como terminou a consulta de um pedido num ciclo.</summary>
public enum SituacaoDoPedidoAcompanhado
{
    /// <summary>O servidor respondeu e o status continua o mesmo.</summary>
    Atualizado,

    /// <summary>O servidor respondeu e o status mudou.</summary>
    Mudou,

    /// <summary>O servidor respondeu 404: o pedido deixou de ser acompanhado.</summary>
    NaoEncontrado,
}

/// <summary>O que aconteceu com um pedido num ciclo de acompanhamento.</summary>
/// <param name="Id">O UUID do pedido.</param>
/// <param name="NumeroLocal">O número local.</param>
/// <param name="Situacao">Como terminou.</param>
/// <param name="StatusAnterior">O status de antes (só quando mudou).</param>
/// <param name="StatusAtual">O status de depois (só quando mudou).</param>
public sealed record ResultadoDoPedidoAcompanhado(Guid Id, int NumeroLocal, SituacaoDoPedidoAcompanhado Situacao, string? StatusAnterior = null, string? StatusAtual = null);

/// <summary>Como terminou um ciclo de acompanhamento.</summary>
public enum DesfechoDoAcompanhamento
{
    /// <summary>O ciclo percorreu todos os pedidos que devia consultar.</summary>
    Concluido,

    /// <summary>Já havia um ciclo em andamento; este não fez nada.</summary>
    JaEmAndamento,

    /// <summary>Não há sessão aberta.</summary>
    SemSessao,

    /// <summary>A sessão venceu (ou o servidor respondeu 401): nada foi apagado e o acompanhamento pausa.</summary>
    SessaoVencida,

    /// <summary>A conta não tem a permissão de pedidos de venda que o app exige: o acompanhamento nem começa.</summary>
    SemPermissaoDaConta,

    /// <summary>O servidor respondeu 403: a conta não pode consultar o andamento. Vale até o próximo login e não é tentado de novo.</summary>
    SemPermissao,

    /// <summary>O monitor sabe que não há conexão, ou o servidor não respondeu: o ciclo para sem alterar nada.</summary>
    SemConexao,

    /// <summary>O servidor pediu para esperar (429): o ciclo parou e respeita o <c>Retry-After</c>.</summary>
    LimiteDeRequisicoes,

    /// <summary>O servidor falhou (5xx ou resposta inesperada): o ciclo parou e tenta de novo no próximo gatilho.</summary>
    ServidorComProblema,

    /// <summary>O ciclo foi cancelado (saída da conta ou fim do app).</summary>
    Cancelado,

    /// <summary>Os pedidos não puderam ser lidos ou gravados neste computador.</summary>
    Erro,
}

/// <summary>O resultado de um ciclo de acompanhamento. Nunca lança exceção para a interface.</summary>
/// <param name="Desfecho">Como o ciclo terminou.</param>
/// <param name="Mensagem">Texto em português para a tela, quando o ciclo não concluiu limpo.</param>
/// <param name="Pedidos">O que aconteceu com cada pedido consultado.</param>
public sealed record ResultadoDoAcompanhamento(DesfechoDoAcompanhamento Desfecho, string? Mensagem, IReadOnlyList<ResultadoDoPedidoAcompanhado> Pedidos)
{
    /// <summary>O ciclo concluiu.</summary>
    public bool Concluiu => Desfecho == DesfechoDoAcompanhamento.Concluido;

    /// <summary>O servidor respondeu 403: a conta não pode consultar o andamento dos pedidos.</summary>
    public bool SemPermissao => Desfecho == DesfechoDoAcompanhamento.SemPermissao;

    /// <summary>Quantos pedidos o ciclo consultou com resposta do servidor.</summary>
    public int Consultados => Pedidos.Count;

    /// <summary>Quantos pedidos mudaram de status neste ciclo.</summary>
    public int Mudaram => Pedidos.Count(pedido => pedido.Situacao == SituacaoDoPedidoAcompanhado.Mudou);

    /// <summary>Quantos pedidos o servidor deixou de mostrar neste ciclo.</summary>
    public int NaoEncontrados => Pedidos.Count(pedido => pedido.Situacao == SituacaoDoPedidoAcompanhado.NaoEncontrado);

    /// <summary>Um resultado sem pedidos.</summary>
    /// <param name="desfecho">O desfecho.</param>
    /// <param name="mensagem">A mensagem, se houver.</param>
    /// <returns>O resultado.</returns>
    public static ResultadoDoAcompanhamento Sem(DesfechoDoAcompanhamento desfecho, string? mensagem = null) => new(desfecho, mensagem, []);
}

/// <summary>O andamento de um ciclo de acompanhamento.</summary>
/// <param name="Atual">O número do pedido em consulta (1, 2, 3...).</param>
/// <param name="Total">Quantos pedidos o ciclo vai consultar.</param>
public sealed record ProgressoDoAcompanhamento(int Atual, int Total)
{
    /// <summary>O texto: <c>Atualizando status 2 de 100</c>.</summary>
    public string Texto => $"Atualizando status {Atual} de {Total}";
}
