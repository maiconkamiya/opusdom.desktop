using System.Collections.Generic;
using System.Linq;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>Como terminou um ciclo de sincronização.</summary>
public enum DesfechoDaSincronizacao
{
    /// <summary>O ciclo percorreu todas as entidades (alguma pode ter ficado <see cref="SituacaoDaEntidade.Divergente"/>).</summary>
    Concluida,

    /// <summary>Já havia um ciclo em andamento; este pedido não fez nada.</summary>
    JaEmAndamento,

    /// <summary>Não há sessão aberta.</summary>
    SemSessao,

    /// <summary>A sessão venceu (ou o servidor respondeu 401 durante o ciclo): nada foi apagado.</summary>
    SessaoVencida,

    /// <summary>A conta não tem a permissão de montar pedidos de venda.</summary>
    SemPermissao,

    /// <summary>Não houve resposta do servidor; o que já foi gravado fica, a marca não avançou.</summary>
    SemConexao,

    /// <summary>O ciclo foi cancelado (saída da conta ou fim do app).</summary>
    Cancelada,

    /// <summary>O servidor respondeu com um erro, ou os dados não puderam ser gravados.</summary>
    Erro,
}

/// <summary>O que aconteceu com uma entidade num ciclo.</summary>
/// <param name="Entidade">O nome da entidade.</param>
/// <param name="Baixados">Quantos itens foram baixados e gravados (delta e reconciliação).</param>
/// <param name="Removidos">Quantos itens a reconciliação apagou do banco local.</param>
/// <param name="Situacao">A situação da entidade depois do ciclo.</param>
/// <param name="Erro">A mensagem, se a entidade parou por erro.</param>
public sealed record ResultadoDaEntidade(string Entidade, int Baixados, int Removidos, SituacaoDaEntidade Situacao, string? Erro = null);

/// <summary>O resultado de um ciclo de sincronização. Nunca lança exceção para a interface.</summary>
/// <param name="Desfecho">Como o ciclo terminou.</param>
/// <param name="Mensagem">Texto em português para a tela, quando o ciclo não concluiu.</param>
/// <param name="Entidades">O que aconteceu com cada entidade tratada.</param>
public sealed record ResultadoDaSincronizacao(DesfechoDaSincronizacao Desfecho, string? Mensagem, IReadOnlyList<ResultadoDaEntidade> Entidades)
{
    /// <summary>A mensagem quando a conta não pode montar pedidos de venda.</summary>
    public const string MensagemSemPermissao = "Sua conta não tem permissão para montar pedidos de venda.";

    /// <summary>A mensagem quando a sessão venceu.</summary>
    public const string MensagemSessaoVencida = "Sua sessão venceu. Entre de novo para sincronizar.";

    /// <summary>O ciclo concluiu.</summary>
    public bool Concluiu => Desfecho == DesfechoDaSincronizacao.Concluida;

    /// <summary>Alguma entidade ficou divergente.</summary>
    public bool HaDivergencia => Entidades.Any(e => e.Situacao == SituacaoDaEntidade.Divergente);

    /// <summary>Um resultado sem entidades.</summary>
    /// <param name="desfecho">O desfecho.</param>
    /// <param name="mensagem">A mensagem, se houver.</param>
    /// <returns>O resultado.</returns>
    public static ResultadoDaSincronizacao Sem(DesfechoDaSincronizacao desfecho, string? mensagem = null) => new(desfecho, mensagem, []);
}

/// <summary>Em que fase do ciclo está o progresso.</summary>
public enum FaseDaSincronizacao
{
    /// <summary>Lendo o manifesto de versões.</summary>
    Manifesto,

    /// <summary>Baixando o delta (ou a carga inicial) de uma entidade.</summary>
    Baixando,

    /// <summary>Conferindo uma entidade com a lista de ids do servidor.</summary>
    Reconciliando,
}

/// <summary>O andamento de um ciclo de sincronização.</summary>
/// <param name="Entidade">A entidade em curso (vazia na fase do manifesto).</param>
/// <param name="Fase">A fase.</param>
/// <param name="Baixados">Quantos itens da entidade já foram baixados neste ciclo.</param>
/// <param name="Total">O total esperado; só existe na carga inicial da entidade, quando o servidor informa quantos itens há.</param>
public sealed record ProgressoDaSincronizacao(string Entidade, FaseDaSincronizacao Fase, int Baixados, int? Total)
{
    /// <summary>O texto para a tela: "Sincronizando clientes 1.200 de 5.000".</summary>
    public string Texto => Fase switch
    {
        FaseDaSincronizacao.Manifesto => "Verificando atualizações",
        FaseDaSincronizacao.Reconciliando => $"Conferindo {Entidades.NomeAmigavel(Entidade)}",
        _ => Total is { } total
            ? $"Sincronizando {Entidades.NomeAmigavel(Entidade)} {Formatacao.Inteiro(Baixados)} de {Formatacao.Inteiro(total)}"
            : $"Atualizando {Entidades.NomeAmigavel(Entidade)}",
    };
}
