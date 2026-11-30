namespace Opusdom.Desktop.Core.Seguranca;

/// <summary>
/// Onde ficam os segredos do app (hoje só o token da API). Nada de segredo vai para o banco, para arquivo comum, para log nem para mensagem de erro.
/// </summary>
public interface ICofreDeSegredos
{
    /// <summary>Guarda (ou troca) um segredo.</summary>
    /// <param name="chave">O nome do segredo (letras minúsculas, dígitos, <c>_</c> e <c>-</c>).</param>
    /// <param name="valor">O valor.</param>
    void Gravar(string chave, string valor);

    /// <summary>Lê um segredo.</summary>
    /// <param name="chave">O nome do segredo.</param>
    /// <returns>O valor, ou <c>null</c> se não existe ou não pode ser lido neste usuário do Windows.</returns>
    string? Ler(string chave);

    /// <summary>Apaga um segredo. Não falha se ele não existe.</summary>
    /// <param name="chave">O nome do segredo.</param>
    void Apagar(string chave);
}
