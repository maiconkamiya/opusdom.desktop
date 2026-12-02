using System;
using System.Collections.Generic;
using System.Linq;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>Os status que o servidor dá a um pedido aceito (<c>status</c> da resposta do envio), em minúsculas como ele devolve.</summary>
public static class StatusDoServidor
{
    /// <summary>Pedido montado: crédito e estoque em dia.</summary>
    public const string Montado = "montado";

    /// <summary>Aceito, mas sem saldo em estoque para todos os itens.</summary>
    public const string Pendente = "pendente";

    /// <summary>Aceito, mas o crédito do cliente precisa ser liberado.</summary>
    public const string Bloqueado = "bloqueado";

    /// <summary>Registrado como orçamento (não reserva estoque nem passa pelo crédito).</summary>
    public const string Orcamento = "orcamento";

    /// <summary>Concluído pela retaguarda (status terminal: o app deixa de consultá-lo).</summary>
    public const string Concluido = "concluido";

    /// <summary>Cancelado pela retaguarda (status terminal: o app deixa de consultá-lo).</summary>
    public const string Cancelado = "cancelado";

    /// <summary>O status em minúsculas e sem espaços nas pontas, como o app compara e guarda; vazio se não há.</summary>
    /// <param name="status">O status como veio do servidor.</param>
    /// <returns>O status normalizado.</returns>
    public static string Normalizar(string? status) => (status ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>
    /// O status já não muda mais (<see cref="Concluido"/> e <see cref="Cancelado"/>). Qualquer valor que esta versão não conhece <b>não</b> é terminal: o
    /// app continua consultando, porque um status novo do servidor não pode esconder um pedido que ainda anda.
    /// </summary>
    /// <param name="status">O status do servidor.</param>
    /// <returns><c>true</c> se o pedido terminou.</returns>
    public static bool EhTerminal(string? status) => Normalizar(status) is Concluido or Cancelado;

    /// <summary>O pedido está esperando alguém liberá-lo ou ter saldo (<see cref="Bloqueado"/> ou <see cref="Pendente"/>).</summary>
    /// <param name="status">O status do servidor.</param>
    /// <returns><c>true</c> se aguarda liberação.</returns>
    public static bool AguardaLiberacao(string? status) => Normalizar(status) is Bloqueado or Pendente;
}

/// <summary>O que o servidor respondeu ao aceitar um pedido (201 ou 200).</summary>
/// <param name="PedidoId">O id do pedido no servidor.</param>
/// <param name="Status">O status no servidor (<see cref="StatusDoServidor"/>); pode ser um valor que esta versão não conhece.</param>
/// <param name="MotivoBloqueio">O motivo do bloqueio de crédito, se houver.</param>
/// <param name="Total">O total calculado pelo servidor (<c>vtotal_nfe</c>), se veio.</param>
/// <param name="Repetido"><c>true</c> se o servidor já tinha este pedido (reenvio do mesmo conteúdo, 200).</param>
public sealed record RespostaDoServidor(long PedidoId, string? Status, string? MotivoBloqueio, decimal? Total, bool Repetido);

/// <summary>A recusa de negócio do servidor (422 ou 409).</summary>
/// <param name="Codigo">O <c>codigo</c> da recusa (<c>preco_abaixo_minimo</c>, <c>cliente_inativo</c>...), se veio.</param>
/// <param name="Mensagem">A mensagem do servidor, em português.</param>
/// <param name="Erros">Os erros por campo (<c>itens.0.preco_unitario</c>...).</param>
/// <param name="PrecoMinimo">O preço mínimo do item, na recusa de preço abaixo do mínimo.</param>
/// <param name="PrecoFinal">O preço de tabela do item (com o acréscimo da região), na recusa de preço abaixo do mínimo.</param>
public sealed record RecusaDoServidor(
    string? Codigo,
    string Mensagem,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Erros,
    decimal? PrecoMinimo = null,
    decimal? PrecoFinal = null);

/// <summary>
/// O que a fila de envio guarda de um pedido: a chave de idempotência do fechamento atual, as tentativas e a espera, a resposta do servidor (pedido
/// enviado) ou a recusa. Nunca guarda o token nem o corpo enviado.
/// </summary>
/// <param name="ChaveDeIdempotencia">O <c>Idempotency-Key</c> do fechamento atual (gerado de novo a cada fechamento, igual em todas as tentativas dele).</param>
/// <param name="Tentativas">Quantas tentativas falharam por erro transitório neste fechamento.</param>
/// <param name="ProximaTentativaEm">Antes disto o envio automático não tenta de novo (UTC); <c>null</c> se pode tentar já.</param>
/// <param name="UltimoErro">O motivo da última falha transitória, em português simples.</param>
/// <param name="EnviadoEm">Quando o servidor aceitou o pedido (UTC).</param>
/// <param name="ServidorPedidoId">O id do pedido no servidor.</param>
/// <param name="ServidorStatus">O status do pedido no servidor.</param>
/// <param name="ServidorMotivoBloqueio">O motivo do bloqueio de crédito.</param>
/// <param name="ServidorTotal">O total calculado pelo servidor.</param>
/// <param name="RecusaCodigo">O código da recusa.</param>
/// <param name="RecusaMensagem">A mensagem da recusa (fica visível no editor até o pedido ser fechado de novo).</param>
/// <param name="RecusaErros">Os erros por campo da recusa; vazio se não houve.</param>
/// <param name="RecusaPrecoMinimo">O preço mínimo informado na recusa de preço.</param>
/// <param name="RecusaPrecoFinal">O preço de tabela informado na recusa de preço.</param>
/// <param name="ServidorStatusAnterior">O status que o pedido tinha antes da última mudança que o acompanhamento viu; <c>null</c> se nunca mudou.</param>
/// <param name="ServidorStatusMudouEm">Quando o acompanhamento viu o status mudar (UTC).</param>
/// <param name="ServidorStatusAtualizadoEm">Quando o servidor foi consultado pela última vez com sucesso (UTC); <c>null</c> se nunca foi.</param>
/// <param name="ServidorNaoEncontrado">O servidor respondeu 404 para este pedido: ele não é mais consultado.</param>
/// <param name="ServidorStatusVisto"><c>false</c> enquanto o vendedor não viu a última mudança de status.</param>
public sealed record EstadoDoEnvio(
    string? ChaveDeIdempotencia,
    int Tentativas,
    DateTimeOffset? ProximaTentativaEm,
    string? UltimoErro,
    DateTimeOffset? EnviadoEm,
    long? ServidorPedidoId,
    string? ServidorStatus,
    string? ServidorMotivoBloqueio,
    decimal? ServidorTotal,
    string? RecusaCodigo,
    string? RecusaMensagem,
    IReadOnlyDictionary<string, IReadOnlyList<string>> RecusaErros,
    decimal? RecusaPrecoMinimo,
    decimal? RecusaPrecoFinal,
    string? ServidorStatusAnterior = null,
    DateTimeOffset? ServidorStatusMudouEm = null,
    DateTimeOffset? ServidorStatusAtualizadoEm = null,
    bool ServidorNaoEncontrado = false,
    bool ServidorStatusVisto = true)
{
    /// <summary>O índice (começando em 0) do primeiro item citado nos erros da recusa, se algum.</summary>
    public int? IndiceDoItemRecusado => RecusaErros.Keys
        .Select(chave => TextosDoEnvio.IndiceDoItem(chave))
        .FirstOrDefault(indice => indice is not null);
}

/// <summary>Como terminou o envio de um pedido num ciclo.</summary>
public enum SituacaoDoEnvioDoPedido
{
    /// <summary>O servidor aceitou o pedido.</summary>
    Enviado,

    /// <summary>O servidor recusou o pedido (negócio): ele saiu da fila.</summary>
    Recusado,

    /// <summary>Não foi possível enviar agora (rede, servidor, limite): o pedido volta à fila.</summary>
    Adiado,
}

/// <summary>O que aconteceu com um pedido num ciclo de envio.</summary>
/// <param name="Id">O UUID do pedido.</param>
/// <param name="NumeroLocal">O número local ("Pedido 12").</param>
/// <param name="Situacao">Como terminou.</param>
/// <param name="Mensagem">A recusa ou o motivo do adiamento, em português.</param>
/// <param name="Repetido"><c>true</c> se o servidor já tinha o pedido (resposta 200, <c>repetido</c>).</param>
public sealed record ResultadoDoPedidoEnviado(Guid Id, int NumeroLocal, SituacaoDoEnvioDoPedido Situacao, string? Mensagem = null, bool Repetido = false);

/// <summary>Como terminou um ciclo de envio.</summary>
public enum DesfechoDoEnvio
{
    /// <summary>O ciclo percorreu a fila até o fim (alguns pedidos podem ter sido adiados ou recusados).</summary>
    Concluido,

    /// <summary>Já havia um ciclo em andamento; este pedido não fez nada.</summary>
    JaEmAndamento,

    /// <summary>Não há sessão aberta.</summary>
    SemSessao,

    /// <summary>A sessão venceu (ou o servidor respondeu 401): nada foi apagado nem recusado.</summary>
    SessaoVencida,

    /// <summary>A conta não tem a permissão de enviar pedidos de venda (ou o servidor respondeu 403): a fila fica como está.</summary>
    SemPermissao,

    /// <summary>Não houve resposta do servidor: o ciclo parou no primeiro pedido.</summary>
    SemConexao,

    /// <summary>O servidor pediu para esperar (429): o ciclo parou e respeita o <c>Retry-After</c>.</summary>
    LimiteDeRequisicoes,

    /// <summary>O servidor falhou em vários pedidos seguidos: o ciclo parou e tenta de novo mais tarde.</summary>
    ServidorComProblema,

    /// <summary>O ciclo foi cancelado (saída da conta ou fim do app).</summary>
    Cancelado,

    /// <summary>Os pedidos não puderam ser lidos ou gravados neste computador.</summary>
    Erro,
}

/// <summary>O resultado de um ciclo de envio. Nunca lança exceção para a interface.</summary>
/// <param name="Desfecho">Como o ciclo terminou.</param>
/// <param name="Mensagem">Texto em português para a tela, quando o ciclo não concluiu limpo.</param>
/// <param name="Pedidos">O que aconteceu com cada pedido tratado.</param>
public sealed record ResultadoDoEnvio(DesfechoDoEnvio Desfecho, string? Mensagem, IReadOnlyList<ResultadoDoPedidoEnviado> Pedidos)
{
    /// <summary>A mensagem quando a conta não pode enviar pedidos de venda.</summary>
    public const string MensagemSemPermissao = "Sua conta não tem permissão para enviar pedidos de venda.";

    /// <summary>A mensagem quando a sessão venceu.</summary>
    public const string MensagemSessaoVencida = "Sua sessão venceu. Entre de novo para enviar os pedidos.";

    /// <summary>O que aconteceu com cada cliente cadastrado offline que o ciclo tratou antes dos pedidos (vazio se não havia cliente na fila).</summary>
    public IReadOnlyList<Opusdom.Desktop.Core.Cadastros.ResultadoDoClienteEnviado> Clientes { get; init; } = [];

    /// <summary>O ciclo concluiu.</summary>
    public bool Concluiu => Desfecho == DesfechoDoEnvio.Concluido;

    /// <summary>Quantos pedidos o servidor aceitou neste ciclo.</summary>
    public int Enviados => Pedidos.Count(pedido => pedido.Situacao == SituacaoDoEnvioDoPedido.Enviado);

    /// <summary>Quantos pedidos o servidor recusou neste ciclo.</summary>
    public int Recusados => Pedidos.Count(pedido => pedido.Situacao == SituacaoDoEnvioDoPedido.Recusado);

    /// <summary>Quantos pedidos foram adiados neste ciclo.</summary>
    public int Adiados => Pedidos.Count(pedido => pedido.Situacao == SituacaoDoEnvioDoPedido.Adiado);

    /// <summary>Um resultado sem pedidos.</summary>
    /// <param name="desfecho">O desfecho.</param>
    /// <param name="mensagem">A mensagem, se houver.</param>
    /// <returns>O resultado.</returns>
    public static ResultadoDoEnvio Sem(DesfechoDoEnvio desfecho, string? mensagem = null) => new(desfecho, mensagem, []);
}

/// <summary>O andamento de um ciclo de envio.</summary>
/// <param name="Atual">O número do pedido em envio (1, 2, 3...).</param>
/// <param name="Total">Quantos pedidos o ciclo vai tratar.</param>
/// <param name="NumeroLocal">O número local do pedido em envio.</param>
public sealed record ProgressoDoEnvio(int Atual, int Total, int NumeroLocal)
{
    /// <summary>O texto do cabeçalho: <c>Enviando pedido 2 de 3</c>.</summary>
    public string Texto => $"Enviando pedido {Atual} de {Total}";
}
