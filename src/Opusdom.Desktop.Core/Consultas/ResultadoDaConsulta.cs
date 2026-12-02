using System;

namespace Opusdom.Desktop.Core.Consultas;

/// <summary>Por que uma consulta não deu resultado.</summary>
public enum FalhaDaConsulta
{
    /// <summary>Não falhou.</summary>
    Nenhuma,

    /// <summary>O documento, o CEP ou a UF não passou na conferência (o servidor nem foi chamado) ou o servidor recusou o dado (<c>invalido</c>).</summary>
    Invalido,

    /// <summary>O servidor não achou (<c>nao_encontrado</c>).</summary>
    NaoEncontrado,

    /// <summary>O limite de consultas foi atingido (<c>limite_atingido</c>).</summary>
    LimiteAtingido,

    /// <summary>A empresa não tem certificado ou permissão para a consulta na SEFAZ (<c>empresa_invalida</c>).</summary>
    EmpresaInvalida,

    /// <summary>O serviço externo (ReceitaWS, ViaCEP, SEFAZ) falhou (<c>erro_servico</c>).</summary>
    ErroNoServico,

    /// <summary>O servidor não tem a consulta (servidor antigo: 404 ou 405 sem <c>codigo</c>).</summary>
    NaoDisponivel,

    /// <summary>A conta não tem permissão (403).</summary>
    SemPermissao,

    /// <summary>A sessão venceu (401).</summary>
    SessaoVencida,

    /// <summary>Não houve resposta do servidor.</summary>
    SemConexao,

    /// <summary>A consulta foi cancelada pelo chamador.</summary>
    Cancelada,

    /// <summary>Outro erro do servidor.</summary>
    Outra,
}

/// <summary>O resultado de uma consulta: o valor, ou o motivo da falha com o texto em português para a tela. Nunca lança exceção para a interface.</summary>
/// <typeparam name="T">O tipo do resultado.</typeparam>
public sealed class ResultadoDaConsulta<T>
{
    private readonly T? _valor;

    private ResultadoDaConsulta(T? valor, FalhaDaConsulta falha, string mensagem)
    {
        _valor = valor;
        Falha = falha;
        Mensagem = mensagem;
    }

    /// <summary>A consulta deu resultado.</summary>
    public bool Sucesso => Falha == FalhaDaConsulta.Nenhuma;

    /// <summary>O motivo da falha, ou <see cref="FalhaDaConsulta.Nenhuma"/>.</summary>
    public FalhaDaConsulta Falha { get; }

    /// <summary>O texto em português para o usuário; vazio em caso de sucesso ou cancelamento.</summary>
    public string Mensagem { get; }

    /// <summary>O resultado.</summary>
    /// <exception cref="InvalidOperationException">A consulta falhou.</exception>
    public T Valor => Sucesso && _valor is not null ? _valor : throw new InvalidOperationException("A consulta não teve resultado.");

    /// <summary>Um sucesso.</summary>
    /// <param name="valor">O resultado.</param>
    /// <returns>O resultado da consulta.</returns>
    public static ResultadoDaConsulta<T> DeSucesso(T valor) => new(valor, FalhaDaConsulta.Nenhuma, string.Empty);

    /// <summary>Uma falha.</summary>
    /// <param name="falha">O motivo.</param>
    /// <param name="mensagem">O texto para o usuário.</param>
    /// <returns>O resultado da consulta.</returns>
    public static ResultadoDaConsulta<T> DeFalha(FalhaDaConsulta falha, string mensagem) => new(default, falha, mensagem);

    /// <inheritdoc />
    public override string ToString() => Sucesso ? "Sucesso" : $"Falha {Falha}";
}
