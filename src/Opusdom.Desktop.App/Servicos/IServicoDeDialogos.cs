using System.Threading.Tasks;

using Opusdom.Desktop.Core.Configuracao;

namespace Opusdom.Desktop.App.Servicos;

/// <summary>Os diálogos que as telas abrem. Os testes trocam por um dublê.</summary>
public interface IServicoDeDialogos
{
    /// <summary>Pergunta sim ou não.</summary>
    /// <param name="mensagem">A pergunta.</param>
    /// <param name="textoDeConfirmar">O texto do botão de confirmar.</param>
    /// <param name="textoDeCancelar">O texto do botão de cancelar.</param>
    /// <returns><c>true</c> se o usuário confirmou.</returns>
    Task<bool> ConfirmarAsync(string mensagem, string textoDeConfirmar, string textoDeCancelar);

    /// <summary>Abre o diálogo "Servidor", que edita a URL base e grava na configuração se for válida.</summary>
    /// <param name="configuracao">A configuração do servidor.</param>
    /// <returns><c>true</c> se a URL foi trocada.</returns>
    Task<bool> EditarServidorAsync(ConfiguracaoDoServidor configuracao);

    /// <summary>Abre a janela "Sobre".</summary>
    /// <returns>Conclui quando a janela fecha.</returns>
    Task MostrarSobreAsync();
}
