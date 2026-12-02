using System;

namespace Opusdom.Desktop.Core.Atualizacao;

/// <summary>Por que a atualização falhou. Cada motivo tem um texto fixo em português (<see cref="TextosDaAtualizacao"/>), sem caminho, URL nem exceção crua.</summary>
public enum MotivoDaFalhaNaAtualizacao
{
    /// <summary>Sem rede ou download interrompido.</summary>
    SemRede,

    /// <summary>O SHA-256 do arquivo baixado não confere com o publicado.</summary>
    HashDivergente,

    /// <summary>O tamanho do arquivo baixado não é o informado pelo servidor.</summary>
    TamanhoDivergente,

    /// <summary>O arquivo é maior que o teto aceito.</summary>
    ArquivoGrandeDemais,

    /// <summary>O disco ficou sem espaço.</summary>
    DiscoCheio,

    /// <summary>Endereço ou redirecionamento fora de <c>https</c>, versão com formato inválido ou outra coisa que impede o download seguro.</summary>
    DownloadInseguro,

    /// <summary>O servidor de arquivos recusou o download.</summary>
    RespostaRecusada,

    /// <summary>O usuário recusou o pedido de permissão de administrador do Windows.</summary>
    PermissaoRecusada,

    /// <summary>O instalador não abriu.</summary>
    NaoAbriu,

    /// <summary>Há um envio de pedidos em andamento.</summary>
    EnvioEmAndamento,
}

/// <summary>Uma falha da atualização, com a mensagem pronta para a tela. Nunca carrega exceção interna, caminho de pasta do usuário nem a URL do download.</summary>
public sealed class FalhaNaAtualizacaoException : Exception
{
    /// <summary>Cria a falha com o texto do motivo.</summary>
    /// <param name="motivo">O motivo.</param>
    public FalhaNaAtualizacaoException(MotivoDaFalhaNaAtualizacao motivo)
        : base(TextosDaAtualizacao.Para(motivo))
    {
        Motivo = motivo;
    }

    /// <summary>O motivo.</summary>
    public MotivoDaFalhaNaAtualizacao Motivo { get; }
}

/// <summary>Os textos da atualização, em português, para a tela. Nada de travessão.</summary>
public static class TextosDaAtualizacao
{
    /// <summary>A resposta da consulta manual quando não há versão mais nova.</summary>
    public const string VersaoMaisRecente = "Você está usando a versão mais recente.";

    /// <summary>A resposta da consulta manual quando não foi possível saber.</summary>
    public const string NaoFoiPossivelVerificar = "Não foi possível verificar agora. Tente de novo mais tarde.";

    /// <summary>A resposta da consulta manual quando não há sessão em dia.</summary>
    public const string EntreParaVerificar = "Entre na sua conta para verificar se há versão nova.";

    /// <summary>O texto de cada motivo de falha.</summary>
    /// <param name="motivo">O motivo.</param>
    /// <returns>A frase para o usuário.</returns>
    public static string Para(MotivoDaFalhaNaAtualizacao motivo) => motivo switch
    {
        MotivoDaFalhaNaAtualizacao.SemRede => "Não foi possível baixar a atualização. Confira a conexão com a internet e tente de novo.",
        MotivoDaFalhaNaAtualizacao.HashDivergente => "O arquivo baixado não confere com o publicado (SHA-256). Ele foi descartado.",
        MotivoDaFalhaNaAtualizacao.TamanhoDivergente => "O arquivo baixado não tem o tamanho informado. Ele foi descartado.",
        MotivoDaFalhaNaAtualizacao.ArquivoGrandeDemais => "O arquivo da atualização é maior do que o permitido. Ele foi descartado.",
        MotivoDaFalhaNaAtualizacao.DiscoCheio => "Não há espaço livre no disco para baixar a atualização. Libere espaço e tente de novo.",
        MotivoDaFalhaNaAtualizacao.RespostaRecusada => "O servidor não entregou o arquivo da atualização. Tente de novo mais tarde.",
        MotivoDaFalhaNaAtualizacao.PermissaoRecusada => "A permissão do Windows foi recusada. A atualização não foi feita.",
        MotivoDaFalhaNaAtualizacao.NaoAbriu => "Não foi possível abrir o instalador. A atualização não foi feita.",
        MotivoDaFalhaNaAtualizacao.EnvioEmAndamento => "Aguarde o envio dos pedidos terminar.",
        _ => "Não foi possível baixar a atualização com segurança. Tente de novo mais tarde.",
    };
}
