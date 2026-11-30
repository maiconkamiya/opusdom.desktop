namespace Opusdom.Desktop.Core.Conexao;

/// <summary>O que o app sabe sobre a conexão com o servidor.</summary>
public enum EstadoDeConexao
{
    /// <summary>Ainda não houve nenhuma tentativa.</summary>
    Desconhecido,

    /// <summary>A última tentativa alcançou o servidor.</summary>
    Conectado,

    /// <summary>A última tentativa não alcançou o servidor.</summary>
    SemConexao,
}
