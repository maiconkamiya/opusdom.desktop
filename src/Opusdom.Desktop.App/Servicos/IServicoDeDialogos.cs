using System.Collections.Generic;
using System.Threading.Tasks;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.ViewModels;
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

    /// <summary>Pergunta qual de várias opções o usuário quer (por exemplo, "Enviar agora e sair" ou "Sair mesmo assim").</summary>
    /// <param name="mensagem">A pergunta.</param>
    /// <param name="opcoes">Os textos dos botões, na ordem; o primeiro é o destacado.</param>
    /// <param name="textoDeCancelar">O texto do botão de cancelar.</param>
    /// <returns>O índice da opção escolhida, ou -1 se o usuário cancelou (botão, Esc ou fechar a janela).</returns>
    Task<int> EscolherAsync(string mensagem, IReadOnlyList<string> opcoes, string textoDeCancelar);

    /// <summary>Abre o diálogo "Servidor", que edita a URL base e grava na configuração se for válida.</summary>
    /// <param name="configuracao">A configuração do servidor.</param>
    /// <returns><c>true</c> se a URL foi trocada.</returns>
    Task<bool> EditarServidorAsync(ConfiguracaoDoServidor configuracao);

    /// <summary>Abre a janela "Sobre", com a linha de atualização e o botão "Verificar atualizações".</summary>
    /// <param name="atualizacao">O view model da atualização do app.</param>
    /// <returns>Conclui quando a janela fecha.</returns>
    Task MostrarSobreAsync(AtualizacaoViewModel atualizacao);

    /// <summary>Abre o diálogo de atualização: versão instalada e nova, notas, "Baixar e instalar", progresso e falhas.</summary>
    /// <param name="atualizacao">O view model da atualização do app.</param>
    /// <returns>Conclui quando o diálogo fecha.</returns>
    Task MostrarAtualizacaoAsync(AtualizacaoViewModel atualizacao);

    /// <summary>Abre o formulário "Cadastrar cliente" (ou "Corrigir cadastro do cliente") sobre o view model dado.</summary>
    /// <param name="modelo">O view model do formulário, já com o texto digitado ou o cliente em correção.</param>
    /// <returns>O desfecho; fechar a janela por qualquer outro meio conta como cancelado.</returns>
    Task<ResultadoDoFormularioDeCliente> CadastrarClienteAsync(CadastroDoClienteViewModel modelo);

    /// <summary>Abre o diálogo de pesquisa de cliente, transportadora ou fornecedor (o modo está no view model).</summary>
    /// <param name="modelo">O view model da pesquisa, já com a primeira busca disparada.</param>
    /// <returns>O cadastro escolhido, ou <c>null</c> se o usuário cancelou (botão, Esc ou fechar a janela).</returns>
    Task<ItemDeCliente?> PesquisarPessoaAsync(PesquisaDePessoaViewModel modelo);

    /// <summary>Abre o diálogo de pesquisa de produto.</summary>
    /// <param name="modelo">O view model da pesquisa, já com a primeira busca disparada.</param>
    /// <returns>O produto escolhido (com o preço de tabela), ou <c>null</c> se o usuário cancelou.</returns>
    Task<LinhaDoProdutoDaAba?> PesquisarProdutoAsync(PesquisaDeProdutoViewModel modelo);

    /// <summary>Abre o diálogo do item (editar, incluir ou só ver): informações do produto, quantidade, valor unitário, desconto em % e sub-total.</summary>
    /// <param name="modelo">O view model do diálogo, já com o item e o modo.</param>
    /// <returns>O que o usuário confirmou, ou <c>null</c> se cancelou (botão, Esc ou fechar a janela) ou se o diálogo só mostrava o item.</returns>
    Task<ResultadoDoDialogoDoItem?> EditarItemAsync(DialogoDoItemViewModel modelo);

    /// <summary>Abre a janela "Informações do produto": foto grande, dados do cadastro, descrição, preço de tabela e estoque (só online).</summary>
    /// <param name="modelo">O view model das informações.</param>
    /// <returns>Conclui quando a janela fecha.</returns>
    Task MostrarInformacoesDoProdutoAsync(InformacoesDoProdutoViewModel modelo);
}
