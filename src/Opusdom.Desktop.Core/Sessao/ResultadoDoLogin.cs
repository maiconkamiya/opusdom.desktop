using System;

namespace Opusdom.Desktop.Core.Sessao;

/// <summary>O que aconteceu numa tentativa de entrar (primeira etapa ou verificação em duas etapas).</summary>
public abstract class ResultadoDoLogin
{
    private protected ResultadoDoLogin()
    {
    }

    /// <summary>Entrou: a sessão está gravada.</summary>
    /// <param name="sessao">A sessão.</param>
    /// <returns>O resultado.</returns>
    public static ResultadoDoLogin DeConcluido(Sessao sessao) => new Concluido(sessao);

    /// <summary>A conta exige o código de verificação.</summary>
    /// <param name="desafio">O desafio devolvido pelo servidor, para a segunda etapa.</param>
    /// <returns>O resultado.</returns>
    public static ResultadoDoLogin DeRequer2Fa(string desafio) => new Requer2Fa(desafio);

    /// <summary>Não entrou.</summary>
    /// <param name="mensagem">A mensagem em português para a tela.</param>
    /// <param name="semConexao"><c>true</c> se o motivo foi não alcançar o servidor.</param>
    /// <param name="esperarPor">Quanto esperar antes de tentar de novo (429 com <c>Retry-After</c>).</param>
    /// <returns>O resultado.</returns>
    public static ResultadoDoLogin DeErro(string mensagem, bool semConexao = false, TimeSpan? esperarPor = null) => new Erro(mensagem, semConexao, esperarPor);

    /// <summary>Entrou.</summary>
    public sealed class Concluido : ResultadoDoLogin
    {
        internal Concluido(Sessao sessao) => Sessao = sessao;

        /// <summary>A sessão aberta.</summary>
        public Sessao Sessao { get; }

        /// <inheritdoc />
        public override string ToString() => $"Concluido({Sessao})";
    }

    /// <summary>Falta o código de verificação.</summary>
    public sealed class Requer2Fa : ResultadoDoLogin
    {
        internal Requer2Fa(string desafio) => Desafio = desafio;

        /// <summary>O desafio do servidor, a devolver junto com o código.</summary>
        public string Desafio { get; }

        /// <inheritdoc />
        public override string ToString() => nameof(Requer2Fa);
    }

    /// <summary>Não entrou.</summary>
    public sealed class Erro : ResultadoDoLogin
    {
        internal Erro(string mensagem, bool semConexao, TimeSpan? esperarPor)
        {
            Mensagem = mensagem;
            SemConexao = semConexao;
            EsperarPor = esperarPor;
        }

        /// <summary>A mensagem em português para a tela.</summary>
        public string Mensagem { get; }

        /// <summary>O motivo foi não alcançar o servidor.</summary>
        public bool SemConexao { get; }

        /// <summary>Quanto esperar antes de tentar de novo, se o servidor pediu.</summary>
        public TimeSpan? EsperarPor { get; }

        /// <inheritdoc />
        public override string ToString() => $"Erro({Mensagem})";
    }
}
