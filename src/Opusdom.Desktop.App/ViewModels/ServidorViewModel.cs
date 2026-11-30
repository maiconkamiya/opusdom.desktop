using System;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Opusdom.Desktop.Core.Configuracao;

namespace Opusdom.Desktop.App.ViewModels;

/// <summary>O diálogo "Servidor": edita a URL base do opusdom.app. Só grava se a URL for válida; a mensagem de erro vem em português.</summary>
public sealed partial class ServidorViewModel : ObservableObject
{
    private readonly ConfiguracaoDoServidor _configuracao;

    /// <summary>Cria o diálogo com a URL atual.</summary>
    /// <param name="configuracao">A configuração do servidor.</param>
    public ServidorViewModel(ConfiguracaoDoServidor configuracao)
    {
        ArgumentNullException.ThrowIfNull(configuracao);
        _configuracao = configuracao;
        Url = configuracao.UrlBase;
    }

    /// <summary>O endereço digitado.</summary>
    [ObservableProperty]
    public partial string Url { get; set; }

    /// <summary>A mensagem de validação, ou vazio.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemMensagemDeErro))]
    public partial string MensagemDeErro { get; set; } = string.Empty;

    /// <summary>Há mensagem de erro para mostrar.</summary>
    public bool TemMensagemDeErro => !string.IsNullOrEmpty(MensagemDeErro);

    /// <summary>O endereço padrão, mostrado como dica.</summary>
    public string DicaDoPadrao => $"O endereço padrão é {ConfiguracaoDoServidor.UrlPadrao}.";

    /// <summary>Valida e grava.</summary>
    /// <returns><c>true</c> se o endereço foi aceito (o diálogo pode fechar).</returns>
    public bool Salvar()
    {
        if (_configuracao.TentarAlterar(Url, out var erro))
        {
            MensagemDeErro = string.Empty;

            return true;
        }

        MensagemDeErro = erro;

        return false;
    }

    /// <summary>Volta o campo ao endereço padrão (ainda não grava).</summary>
    [RelayCommand]
    public void UsarPadrao()
    {
        Url = ConfiguracaoDoServidor.UrlPadrao;
        MensagemDeErro = string.Empty;
    }
}
