using System;
using System.Globalization;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Opusdom.Desktop.Core.Atualizacao;
using Opusdom.Desktop.Core.Pedidos;

namespace Opusdom.Desktop.App.ViewModels;

/// <summary>
/// A atualização do app para a tela: a faixa "Nova versão X.Y.Z disponível" (Atualizar, Ver novidades, Depois), o diálogo de atualização (versão
/// instalada e nova, tamanho, data, notas, Baixar e instalar, progresso, falhas com Tentar de novo) e a linha da janela "Sobre" (estado e "Verificar
/// atualizações"). A lógica está no <see cref="ServicoDeAtualizacao"/>; aqui só o texto e o que a tela mostra em cada fase. Os avisos do serviço chegam de
/// qualquer thread e são levados à thread de interface.
/// </summary>
public sealed partial class AtualizacaoViewModel : ObservableObject, IDisposable
{
    private readonly ServicoDeAtualizacao _servico;
    private readonly EnvioDePedidos _envio;
    private readonly Func<AtualizacaoViewModel, Task> _abrirDialogo;
    private readonly Action<Action> _naInterface;
    private bool _descartado;

    /// <summary>Cria o view model e começa a ouvir o serviço e o envio de pedidos.</summary>
    /// <param name="servico">O serviço de atualização.</param>
    /// <param name="envio">O envio dos pedidos (o botão de atualizar fica bloqueado enquanto um envio roda).</param>
    /// <param name="abrirDialogo">Abre o diálogo de atualização sobre este view model.</param>
    /// <param name="naInterface">Leva um trecho à thread de interface; <c>null</c> roda direto.</param>
    public AtualizacaoViewModel(ServicoDeAtualizacao servico, EnvioDePedidos envio, Func<AtualizacaoViewModel, Task> abrirDialogo, Action<Action>? naInterface = null)
    {
        ArgumentNullException.ThrowIfNull(servico);
        ArgumentNullException.ThrowIfNull(envio);
        ArgumentNullException.ThrowIfNull(abrirDialogo);

        _servico = servico;
        _envio = envio;
        _abrirDialogo = abrirDialogo;
        _naInterface = naInterface ?? (acao => acao());
        _servico.Alterado += AoMudar;
        _servico.PedidoParaFechar += AoPedirParaFechar;
        _envio.Agendamento.Alterado += AoMudar;
    }

    /// <summary>Disparado (na thread de interface) quando o instalador já foi aberto e o app deve encerrar.</summary>
    public event Action? FecharAplicativo;

    /// <summary>A faixa "Nova versão disponível" deve aparecer.</summary>
    public bool MostrarFaixa => _servico.DeveAvisar;

    /// <summary>O texto da faixa: <c>Nova versão 0.9.0 disponível</c>.</summary>
    public string TextoDaFaixa => $"Nova versão {VersaoNova} disponível";

    /// <summary>A versão nova, ou vazio.</summary>
    public string VersaoNova => _servico.VersaoDisponivel?.Versao ?? string.Empty;

    /// <summary>A linha "Versão instalada: 0.8.0".</summary>
    public string TextoDaVersaoInstalada => $"Versão instalada: {_servico.VersaoInstalada}";

    /// <summary>A linha "Nova versão: 0.9.0".</summary>
    public string TextoDaVersaoNova => $"Nova versão: {VersaoNova}";

    /// <summary>A linha "Tamanho: 68,2 MB", ou vazio se o servidor não informou.</summary>
    public string TextoDoTamanho => _servico.VersaoDisponivel?.Tamanho is { } bytes ? "Tamanho: " + FormatarTamanho(bytes) : string.Empty;

    /// <summary>O tamanho é conhecido.</summary>
    public bool TemTamanho => TextoDoTamanho.Length > 0;

    /// <summary>A linha "Publicada em 02/12/2026", ou vazio se o servidor não informou.</summary>
    public string TextoDaData => _servico.VersaoDisponivel?.PublicadaEm is { } data ? "Publicada em " + data.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>A data de publicação é conhecida.</summary>
    public bool TemData => TextoDaData.Length > 0;

    /// <summary>As notas da versão, em texto puro.</summary>
    public string TextoDasNotas => _servico.VersaoDisponivel?.Notas is { Length: > 0 } notas ? notas : "Esta versão não traz notas.";

    /// <summary>A fase atual.</summary>
    public FaseDaAtualizacao Fase => _servico.Estado.Fase;

    /// <summary>O usuário pode decidir: há versão nova esperando ou uma falha para tentar de novo.</summary>
    public bool MostrarEscolha => Fase is FaseDaAtualizacao.Disponivel or FaseDaAtualizacao.Falhou;

    /// <summary>A última tentativa falhou (aparece "Tentar de novo").</summary>
    public bool EstaFalhou => Fase == FaseDaAtualizacao.Falhou;

    /// <summary>Ainda não houve falha (aparece "Baixar e instalar").</summary>
    public bool EstaDisponivel => Fase == FaseDaAtualizacao.Disponivel;

    /// <summary>Está baixando.</summary>
    public bool EstaBaixando => Fase == FaseDaAtualizacao.Baixando;

    /// <summary>Está baixando, conferindo ou instalando: a barra de progresso aparece.</summary>
    public bool EmAndamento => _servico.Estado.EmAndamento;

    /// <summary>A barra não sabe quanto falta (conferindo o arquivo ou abrindo o instalador).</summary>
    public bool ProgressoIndeterminado => EmAndamento && !EstaBaixando;

    /// <summary>O valor da barra, de 0 a 100.</summary>
    public double ValorDoProgresso => EstaBaixando ? _servico.Estado.Percentual : 0d;

    /// <summary>O que está acontecendo: "Baixando… 42%", "Conferindo o arquivo…" ou "Abrindo o instalador…".</summary>
    public string TextoDoAndamento => Fase switch
    {
        FaseDaAtualizacao.Baixando => $"Baixando… {_servico.Estado.Percentual}%",
        FaseDaAtualizacao.Conferindo => "Conferindo o arquivo…",
        FaseDaAtualizacao.Instalando => "Abrindo o instalador… o OpusDom Desktop vai fechar e abrir de novo",
        _ => string.Empty,
    };

    /// <summary>A mensagem da última falha, ou vazio.</summary>
    public string MensagemDeFalha => EstaFalhou ? _servico.Estado.Mensagem ?? string.Empty : string.Empty;

    /// <summary>Um envio de pedidos em andamento bloqueia a atualização.</summary>
    public bool EstaBloqueada => EnvioEmAndamento;

    /// <summary>O motivo do bloqueio: "Aguarde o envio dos pedidos terminar."</summary>
    public string MotivoDoBloqueio => _servico.MotivoDoBloqueio;

    /// <summary>"Atualizar" e "Baixar e instalar" podem ser acionados agora.</summary>
    public bool PodeAtualizar => MostrarEscolha && !EnvioEmAndamento;

    /// <summary>A linha de estado da janela "Sobre": "Você está na versão 0.8.0" ou "Nova versão 0.9.0 disponível".</summary>
    public string TextoDoEstadoNoSobre => _servico.VersaoDisponivel is not null && (MostrarEscolha || EmAndamento)
        ? $"Nova versão {VersaoNova} disponível"
        : $"Você está na versão {_servico.VersaoInstalada}";

    /// <summary>Há uma versão nova para oferecer na janela "Sobre" (aparece o botão "Atualizar").</summary>
    public bool HaVersaoNova => _servico.VersaoDisponivel is not null && MostrarEscolha;

    /// <summary>O resultado da última verificação pedida no "Sobre" ("Você está usando a versão mais recente."), ou vazio.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemResultadoDaVerificacao))]
    public partial string TextoDoResultadoDaVerificacao { get; set; } = string.Empty;

    /// <summary>Há um resultado de verificação para mostrar.</summary>
    public bool TemResultadoDaVerificacao => TextoDoResultadoDaVerificacao.Length > 0;

    /// <summary>Uma verificação pedida no "Sobre" está em curso.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoDoBotaoVerificar))]
    public partial bool Verificando { get; set; }

    /// <summary>O texto do botão do "Sobre".</summary>
    public string TextoDoBotaoVerificar => Verificando ? "Verificando…" : "Verificar atualizações";

    private bool EnvioEmAndamento => _servico.EnvioEmAndamento;

    /// <summary>Formata bytes em português: <c>71500000</c> vira <c>68,2 MB</c>.</summary>
    /// <param name="bytes">O tamanho em bytes.</param>
    /// <returns>O texto.</returns>
    public static string FormatarTamanho(long bytes)
    {
        const double Kb = 1024d;
        const double Mb = Kb * 1024d;
        const double Gb = Mb * 1024d;

        string texto;
        if (bytes >= Gb)
        {
            texto = (bytes / Gb).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
        }
        else if (bytes >= Mb)
        {
            texto = (bytes / Mb).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }
        else if (bytes >= Kb)
        {
            texto = (bytes / Kb).ToString("0", CultureInfo.InvariantCulture) + " KB";
        }
        else
        {
            texto = bytes.ToString(CultureInfo.InvariantCulture) + " bytes";
        }

        return texto.Replace('.', ',');
    }

    /// <summary>Abre o diálogo de atualização (o botão "Atualizar" da faixa); bloqueado durante um envio de pedidos.</summary>
    /// <returns>Conclui quando o diálogo fecha.</returns>
    [RelayCommand(CanExecute = nameof(PodeAtualizar))]
    public async Task AtualizarAsync() => await _abrirDialogo(this);

    /// <summary>Abre o diálogo de atualização para ler as novidades.</summary>
    /// <returns>Conclui quando o diálogo fecha.</returns>
    [RelayCommand]
    public async Task VerNovidadesAsync() => await _abrirDialogo(this);

    /// <summary>"Depois": esconde a faixa desta versão até o app abrir de novo.</summary>
    [RelayCommand]
    public void Depois() => _servico.Depois();

    /// <summary>"Baixar e instalar" (e "Tentar de novo"): baixa, confere, abre o instalador e fecha o app.</summary>
    /// <returns>Conclui quando o instalador abriu, falhou ou foi cancelado.</returns>
    [RelayCommand(CanExecute = nameof(PodeAtualizar))]
    public async Task BaixarEInstalarAsync() => await _servico.BaixarEInstalarAsync();

    /// <summary>"Cancelar" durante o download.</summary>
    [RelayCommand]
    public void Cancelar() => _servico.Cancelar();

    /// <summary>"Verificar atualizações" da janela "Sobre": consulta na hora e diz o resultado.</summary>
    /// <returns>Conclui com a resposta já escrita em <see cref="TextoDoResultadoDaVerificacao"/>.</returns>
    [RelayCommand(CanExecute = nameof(PodeVerificar))]
    public async Task VerificarAgoraAsync()
    {
        Verificando = true;
        TextoDoResultadoDaVerificacao = string.Empty;
        try
        {
            var resultado = await _servico.VerificarAsync();
            TextoDoResultadoDaVerificacao = resultado switch
            {
                ResultadoDaVerificacao.SemNovidade => TextosDaAtualizacao.VersaoMaisRecente,
                ResultadoDaVerificacao.Disponivel => $"Nova versão {VersaoNova} disponível.",
                ResultadoDaVerificacao.SemSessao => TextosDaAtualizacao.EntreParaVerificar,
                _ => TextosDaAtualizacao.NaoFoiPossivelVerificar,
            };
        }
        finally
        {
            Verificando = false;
            AoMudar();
        }
    }

    /// <summary>Para de ouvir o serviço e o envio.</summary>
    public void Dispose()
    {
        _descartado = true;
        _servico.Alterado -= AoMudar;
        _servico.PedidoParaFechar -= AoPedirParaFechar;
        _envio.Agendamento.Alterado -= AoMudar;
    }

    partial void OnVerificandoChanged(bool value) => VerificarAgoraCommand.NotifyCanExecuteChanged();

    private bool PodeVerificar() => !Verificando && !EmAndamento;

    private void AoPedirParaFechar() => _naInterface(() =>
    {
        if (!_descartado)
        {
            FecharAplicativo?.Invoke();
        }
    });

    private void AoMudar() => _naInterface(() =>
    {
        if (_descartado)
        {
            return;
        }

        OnPropertyChanged(string.Empty);
        AtualizarCommand.NotifyCanExecuteChanged();
        BaixarEInstalarCommand.NotifyCanExecuteChanged();
        VerificarAgoraCommand.NotifyCanExecuteChanged();
    });
}
