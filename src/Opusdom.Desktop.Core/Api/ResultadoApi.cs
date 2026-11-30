using System;

namespace Opusdom.Desktop.Core.Api;

/// <summary>Como terminou uma chamada à API.</summary>
public enum DesfechoDaApi
{
    /// <summary>O servidor respondeu com sucesso (2xx).</summary>
    Sucesso,

    /// <summary>O servidor respondeu com erro (4xx ou 5xx).</summary>
    Erro,

    /// <summary>Não houve resposta: sem rede, servidor fora do ar ou tempo esgotado.</summary>
    FalhaDeConexao,
}

/// <summary>
/// O resultado de uma chamada à API. Sucesso traz o valor, erro do servidor traz o <see cref="ErroDaApi"/> e a falta de resposta é
/// <see cref="FalhaDeConexao"/>: a camada de rede nunca lança exceção para a interface.
/// </summary>
/// <typeparam name="T">O tipo do corpo da resposta de sucesso.</typeparam>
public sealed class ResultadoApi<T>
{
    private readonly T? _valor;

    private ResultadoApi(DesfechoDaApi desfecho, T? valor, ErroDaApi? erro)
    {
        Desfecho = desfecho;
        _valor = valor;
        Erro = erro;
    }

    /// <summary>Como a chamada terminou.</summary>
    public DesfechoDaApi Desfecho { get; }

    /// <summary>O servidor respondeu com sucesso.</summary>
    public bool Sucesso => Desfecho == DesfechoDaApi.Sucesso;

    /// <summary>Não houve resposta do servidor.</summary>
    public bool FalhaDeConexao => Desfecho == DesfechoDaApi.FalhaDeConexao;

    /// <summary>O erro do servidor, só quando <see cref="Desfecho"/> é <see cref="DesfechoDaApi.Erro"/>.</summary>
    public ErroDaApi? Erro { get; }

    /// <summary>O valor da resposta de sucesso.</summary>
    /// <exception cref="InvalidOperationException">A chamada não foi um sucesso.</exception>
    public T Valor => Sucesso && _valor is not null
        ? _valor
        : throw new InvalidOperationException("A chamada não teve sucesso: não há valor.");

    /// <summary>Um sucesso.</summary>
    /// <param name="valor">O corpo da resposta.</param>
    /// <returns>O resultado.</returns>
    public static ResultadoApi<T> DeSucesso(T valor) => new(DesfechoDaApi.Sucesso, valor, null);

    /// <summary>Um erro do servidor.</summary>
    /// <param name="erro">O erro.</param>
    /// <returns>O resultado.</returns>
    public static ResultadoApi<T> DeErro(ErroDaApi erro) => new(DesfechoDaApi.Erro, default, erro);

    /// <summary>Uma falha de conexão.</summary>
    /// <returns>O resultado.</returns>
    public static ResultadoApi<T> DeFalhaDeConexao() => new(DesfechoDaApi.FalhaDeConexao, default, null);

    /// <summary>O desfecho, sem o conteúdo (que pode ter o token).</summary>
    /// <returns>Por exemplo, <c>Sucesso</c> ou <c>Erro 422: ...</c>.</returns>
    public override string ToString() => Desfecho switch
    {
        DesfechoDaApi.Sucesso => "Sucesso",
        DesfechoDaApi.Erro => $"Erro {Erro}",
        _ => "FalhaDeConexao",
    };
}

/// <summary>O corpo de uma resposta sem conteúdo (204).</summary>
public readonly record struct Vazio;
