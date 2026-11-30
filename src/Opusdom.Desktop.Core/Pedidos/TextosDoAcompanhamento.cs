using System;
using System.Globalization;

using Opusdom.Desktop.Core.Cadastros;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>
/// Os textos em português do acompanhamento dos pedidos enviados: o nome curto de cada status, "Mudou de Bloqueado para Montado em 30/11/2026 14:10", o
/// aviso de uma mudança e o "Atualizado há 5 min". Sem travessão e sem dado do pedido além do que o servidor devolveu.
/// </summary>
public static class TextosDoAcompanhamento
{
    /// <summary>A mensagem quando a conta não pode consultar o andamento dos pedidos (o servidor respondeu 403).</summary>
    public const string MensagemSemPermissaoParaConsultar =
        "Sua conta não pode consultar o andamento dos pedidos. Peça a permissão de ver Pedidos de venda ao administrador.";

    /// <summary>A mensagem quando a conta não tem a permissão de pedidos de venda e por isso o app não acompanha nada.</summary>
    public const string MensagemSemPermissaoDaConta = "Sua conta não tem permissão para acompanhar pedidos de venda.";

    /// <summary>A mensagem quando a sessão venceu (o acompanhamento pausa).</summary>
    public const string MensagemSessaoVencida = "Sua sessão venceu. Entre de novo para atualizar o status dos pedidos.";

    /// <summary>A mensagem quando não há conexão.</summary>
    public const string MensagemSemConexao = "Sem conexão. O status dos pedidos é atualizado sozinho quando a conexão voltar.";

    /// <summary>O texto da situação de um pedido que o servidor não mostra mais.</summary>
    public const string NaoEncontradoNoServidor = "Não encontrado no servidor";

    /// <summary>A explicação do pedido que deixou de ser acompanhado por não ser encontrado.</summary>
    public const string ExplicacaoDoNaoEncontrado = "O servidor não mostra mais este pedido. Ele deixou de ser acompanhado.";

    /// <summary>A explicação do pedido que já terminou (concluído ou cancelado).</summary>
    public const string ExplicacaoDoPedidoTerminal = "Este pedido já terminou no servidor e o status não muda mais.";

    /// <summary>Onde cancelar um pedido enviado: o app não cancela.</summary>
    public const string ComoCancelar = "Para cancelar este pedido, use o OpusDom na web.";

    /// <summary>O nome curto do status para frases: "Montado", "Pendente", "Bloqueado", "Orçamento", "Concluído" ou "Cancelado".</summary>
    /// <param name="status">O status do servidor.</param>
    /// <returns>O nome; para um status que esta versão não conhece, o próprio valor com a primeira letra maiúscula; vazio se não há.</returns>
    public static string NomeDoStatus(string? status) => StatusDoServidor.Normalizar(status) switch
    {
        StatusDoServidor.Montado => "Montado",
        StatusDoServidor.Pendente => "Pendente",
        StatusDoServidor.Bloqueado => "Bloqueado",
        StatusDoServidor.Orcamento => "Orçamento",
        StatusDoServidor.Concluido => "Concluído",
        StatusDoServidor.Cancelado => "Cancelado",
        { Length: > 0 } outro => char.ToUpperInvariant(outro[0]) + outro[1..],
        _ => string.Empty,
    };

    /// <summary>"Mudou de Bloqueado para Montado em 30/11/2026 14:10" (sem a data, se ela não é conhecida).</summary>
    /// <param name="anterior">O status de antes.</param>
    /// <param name="atual">O status de agora.</param>
    /// <param name="mudouEm">Quando o app viu a mudança (UTC).</param>
    /// <param name="fusoHorario">O fuso do computador, para mostrar a hora.</param>
    /// <returns>A frase.</returns>
    public static string Mudanca(string? anterior, string? atual, DateTimeOffset? mudouEm, TimeZoneInfo fusoHorario)
    {
        ArgumentNullException.ThrowIfNull(fusoHorario);

        var frase = $"Mudou de {NomeDoStatus(anterior)} para {NomeDoStatus(atual)}";

        return mudouEm is { } quando
            ? frase + " em " + TimeZoneInfo.ConvertTime(quando, fusoHorario).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
            : frase;
    }

    /// <summary>O aviso de uma mudança: "O pedido 4 foi liberado e está Montado.", "O pedido 4 foi concluído." ou "O pedido 4 mudou de Pendente para Montado."</summary>
    /// <param name="numeroLocal">O número do pedido neste computador.</param>
    /// <param name="anterior">O status de antes.</param>
    /// <param name="atual">O status de agora.</param>
    /// <returns>A frase.</returns>
    public static string AvisoDaMudanca(int numeroLocal, string? anterior, string? atual)
    {
        var pedido = $"O pedido {numeroLocal.ToString(CultureInfo.InvariantCulture)}";
        var novo = StatusDoServidor.Normalizar(atual);

        if (novo == StatusDoServidor.Concluido)
        {
            return $"{pedido} foi concluído.";
        }

        if (novo == StatusDoServidor.Cancelado)
        {
            return $"{pedido} foi cancelado.";
        }

        if (StatusDoServidor.Normalizar(anterior) == StatusDoServidor.Bloqueado && novo != StatusDoServidor.Bloqueado)
        {
            return $"{pedido} foi liberado e está {NomeDoStatus(atual)}.";
        }

        return $"{pedido} mudou de {NomeDoStatus(anterior)} para {NomeDoStatus(atual)}.";
    }

    /// <summary>"3 pedidos mudaram de status".</summary>
    /// <param name="quantidade">Quantos pedidos mudaram.</param>
    /// <returns>A frase.</returns>
    public static string ResumoDasMudancas(int quantidade) =>
        quantidade == 1 ? "1 pedido mudou de status" : $"{Formatacao.Inteiro(quantidade)} pedidos mudaram de status";

    /// <summary>"N aguardando liberação" do cabeçalho.</summary>
    /// <param name="quantidade">Quantos pedidos enviados estão bloqueados ou pendentes.</param>
    /// <returns>O texto.</returns>
    public static string AguardandoLiberacao(int quantidade) => $"{Formatacao.Inteiro(quantidade)} aguardando liberação";

    /// <summary>"Atualizado agora", "Atualizado há 5 min"... ou "Ainda não atualizado" se o status nunca foi lido.</summary>
    /// <param name="atualizadoEm">Quando o status foi lido do servidor pela última vez (UTC).</param>
    /// <param name="agora">O instante de agora (UTC).</param>
    /// <returns>O texto.</returns>
    public static string Atualizacao(DateTimeOffset? atualizadoEm, DateTimeOffset agora) =>
        atualizadoEm is null ? "Ainda não atualizado" : StatusDosDados.TextoDeAtualizacao(atualizadoEm, agora);
}
