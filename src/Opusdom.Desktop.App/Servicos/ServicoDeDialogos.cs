using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Avalonia.Controls;

using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Configuracao;

namespace Opusdom.Desktop.App.Servicos;

/// <summary>Os diálogos reais: janelas modais sobre a janela principal.</summary>
public sealed class ServicoDeDialogos : IServicoDeDialogos
{
    private readonly Func<Window?> _dona;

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

        return _dona() is { } dona && await dialogo.ShowDialog<bool>(dona);
    }

    /// <inheritdoc />
    public async Task<int> EscolherAsync(string mensagem, IReadOnlyList<string> opcoes, string textoDeCancelar)
    {
        var dialogo = new DialogoEscolha(mensagem, opcoes, textoDeCancelar);

        return _dona() is { } dona ? await dialogo.ShowDialog<int?>(dona) ?? -1 : -1;
    }

    /// <inheritdoc />
    public async Task<bool> EditarServidorAsync(ConfiguracaoDoServidor configuracao)
    {
        var dialogo = new DialogoServidor(new ServidorViewModel(configuracao));

        return _dona() is { } dona && await dialogo.ShowDialog<bool>(dona);
    }

    /// <inheritdoc />
    public async Task MostrarSobreAsync(AtualizacaoViewModel atualizacao)
    {
        ArgumentNullException.ThrowIfNull(atualizacao);

        if (_dona() is { } dona)
        {
            await new JanelaSobre(atualizacao).ShowDialog(dona);
        }
    }

    /// <inheritdoc />
    public async Task MostrarAtualizacaoAsync(AtualizacaoViewModel atualizacao)
    {
        ArgumentNullException.ThrowIfNull(atualizacao);

        if (_dona() is { } dona)
        {
            await new JanelaDeAtualizacao(atualizacao).ShowDialog(dona);
        }
    }

    /// <inheritdoc />
    public async Task<ResultadoDoFormularioDeCliente> CadastrarClienteAsync(CadastroDoClienteViewModel modelo)
    {
        ArgumentNullException.ThrowIfNull(modelo);

        if (_dona() is not { } dona)
        {
            return ResultadoDoFormularioDeCliente.Cancelado;
        }

        var janela = new JanelaDeCadastroDeCliente(modelo);

        return await janela.ShowDialog<ResultadoDoFormularioDeCliente?>(dona) ?? ResultadoDoFormularioDeCliente.Cancelado;
    }
}
