using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Avalonia.Controls;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Configuracao;

namespace Opusdom.Desktop.App.Servicos;

/// <summary>Os diálogos reais: janelas modais sobre a janela principal.</summary>
public sealed class ServicoDeDialogos : IServicoDeDialogos
{
    private readonly Func<Window?> _dona;
    private readonly Stack<Window> _janelasDePesquisa = new();

    /// <summary>Cria o serviço.</summary>
    /// <param name="dona">Devolve a janela que será a dona dos diálogos.</param>
    public ServicoDeDialogos(Func<Window?> dona)
    {
        ArgumentNullException.ThrowIfNull(dona);
        _dona = dona;
    }

    /// <inheritdoc />
    public async Task<bool> ConfirmarAsync(string mensagem, string textoDeConfirmar, string textoDeCancelar)
    {
        var dialogo = new DialogoConfirmacao(mensagem, textoDeConfirmar, textoDeCancelar);

        return DonaAtual() is { } dona && await dialogo.ShowDialog<bool>(dona);
    }

    /// <inheritdoc />
    public async Task<int> EscolherAsync(string mensagem, IReadOnlyList<string> opcoes, string textoDeCancelar)
    {
        var dialogo = new DialogoEscolha(mensagem, opcoes, textoDeCancelar);

        return DonaAtual() is { } dona ? await dialogo.ShowDialog<int?>(dona) ?? -1 : -1;
    }

    /// <inheritdoc />
    public async Task<bool> EditarServidorAsync(ConfiguracaoDoServidor configuracao)
    {
        var dialogo = new DialogoServidor(new ServidorViewModel(configuracao));

        return DonaAtual() is { } dona && await dialogo.ShowDialog<bool>(dona);
    }

    /// <inheritdoc />
    public async Task MostrarSobreAsync(AtualizacaoViewModel atualizacao)
    {
        ArgumentNullException.ThrowIfNull(atualizacao);

        if (DonaAtual() is { } dona)
        {
            await new JanelaSobre(atualizacao).ShowDialog(dona);
        }
    }

    /// <inheritdoc />
    public async Task MostrarAtualizacaoAsync(AtualizacaoViewModel atualizacao)
    {
        ArgumentNullException.ThrowIfNull(atualizacao);

        if (DonaAtual() is { } dona)
        {
            await new JanelaDeAtualizacao(atualizacao).ShowDialog(dona);
        }
    }

    /// <inheritdoc />
    public async Task<ResultadoDoFormularioDeCliente> CadastrarClienteAsync(CadastroDoClienteViewModel modelo)
    {
        ArgumentNullException.ThrowIfNull(modelo);

        if (DonaAtual() is not { } dona)
        {
            return ResultadoDoFormularioDeCliente.Cancelado;
        }

        var janela = new JanelaDeCadastroDeCliente(modelo);

        return await janela.ShowDialog<ResultadoDoFormularioDeCliente?>(dona) ?? ResultadoDoFormularioDeCliente.Cancelado;
    }

    /// <inheritdoc />
    public async Task<ItemDeCliente?> PesquisarPessoaAsync(PesquisaDePessoaViewModel modelo)
    {
        ArgumentNullException.ThrowIfNull(modelo);

        await PesquisarAsync(modelo);

        return modelo.Escolhido;
    }

    /// <inheritdoc />
    public async Task<LinhaDoProdutoDaAba?> PesquisarProdutoAsync(PesquisaDeProdutoViewModel modelo)
    {
        ArgumentNullException.ThrowIfNull(modelo);

        await PesquisarAsync(modelo);

        return modelo.Escolhido;
    }

    /// <inheritdoc />
    public async Task<ResultadoDoDialogoDoItem?> EditarItemAsync(DialogoDoItemViewModel modelo)
    {
        ArgumentNullException.ThrowIfNull(modelo);

        if (DonaAtual() is not { } dona)
        {
            return null;
        }

        var janela = new JanelaDoItem(modelo);
        _janelasDePesquisa.Push(janela);
        try
        {
            await janela.ShowDialog(dona);
        }
        finally
        {
            _janelasDePesquisa.Pop();
        }

        return modelo.Resultado;
    }

    /// <inheritdoc />
    public async Task MostrarInformacoesDoProdutoAsync(InformacoesDoProdutoViewModel modelo)
    {
        ArgumentNullException.ThrowIfNull(modelo);

        if (DonaAtual() is not { } dona)
        {
            modelo.Dispose();

            return;
        }

        var janela = new JanelaDeInformacoesDoProduto(modelo, JanelaDeInformacoesDoProduto.AlturaUtilDoMonitorDe(dona));
        _janelasDePesquisa.Push(janela);
        try
        {
            await janela.ShowDialog(dona);
        }
        finally
        {
            _janelasDePesquisa.Pop();
        }
    }

    /// <summary>A janela que será a dona do próximo diálogo: a pesquisa ou o diálogo do item aberto (o formulário "Cadastrar cliente" e as informações do produto abrem sobre ele) ou a principal.</summary>
    private Window? DonaAtual() => _janelasDePesquisa.Count > 0 ? _janelasDePesquisa.Peek() : _dona();

    private async Task PesquisarAsync(PesquisaEmDialogoViewModel modelo)
    {
        if (DonaAtual() is not { } dona)
        {
            modelo.Dispose();

            return;
        }

        var janela = new JanelaDePesquisa(modelo);
        _janelasDePesquisa.Push(janela);
        try
        {
            await janela.ShowDialog(dona);
        }
        finally
        {
            _janelasDePesquisa.Pop();
        }
    }
}
