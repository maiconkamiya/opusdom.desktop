using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Opusdom.Desktop.App.Pedidos;

namespace Opusdom.Desktop.App.ViewModels;

/// <summary>
/// A base dos diálogos de pesquisa (de pessoa e de produto): uma caixa de busca, a lista de resultados e os botões "Selecionar" e "Cancelar". A busca
/// roda em segundo plano, com o atraso e o cancelamento de <see cref="BuscaEmSegundoPlano{TEntrada, TResultado}"/>: a janela nunca trava esperando o banco.
/// Só o que muda entre os diálogos (o que buscar, os textos e a linha da lista) mora nas classes derivadas.
/// </summary>
public abstract partial class PesquisaEmDialogoViewModel : ObservableObject, IDisposable
{
    /// <summary>Quantos resultados a lista mostra.</summary>
    public const int LimiteDeResultados = 30;

    private readonly BuscaEmSegundoPlano<string, IReadOnlyList<object>> _busca;
    private readonly bool _iniciado;
    private string? _textoDosResultados;
    private object? _resultado;

    /// <summary>Cria o diálogo e dispara a primeira busca, com o texto inicial.</summary>
    /// <param name="titulo">O título da janela ("Pesquisar cliente").</param>
    /// <param name="textoDoCampo">O texto de apoio da caixa de busca.</param>
    /// <param name="textoInicial">O que já vem digitado na caixa de busca.</param>
    /// <param name="atraso">O atraso entre a última tecla e a busca; <c>null</c> usa 250 ms.</param>
    protected PesquisaEmDialogoViewModel(string titulo, string textoDoCampo, string? textoInicial, TimeSpan? atraso)
    {
        Titulo = titulo;
        TextoDoCampo = textoDoCampo;
        _busca = new BuscaEmSegundoPlano<string, IReadOnlyList<object>>(
            Buscar,
            AoChegarOResultado,
            atraso ?? EditorDoPedidoViewModel.AtrasoPadraoDaBusca,
            () => MensagemDeErro = "Não foi possível ler os cadastros deste computador.");
        Texto = textoInicial ?? string.Empty;
        _iniciado = true;
    }

    /// <summary>Avisado quando o diálogo deve fechar (escolheu ou cancelou).</summary>
    public event Action? FecharSolicitado;

    /// <summary>O título da janela.</summary>
    public string Titulo { get; }

    /// <summary>O texto de apoio da caixa de busca.</summary>
    public string TextoDoCampo { get; }

    /// <summary>O que o diálogo escolheu (<c>null</c> se foi cancelado).</summary>
    protected object? ResultadoBruto => _resultado;

    /// <summary>O texto digitado na caixa de busca.</summary>
    [ObservableProperty]
    public partial string Texto { get; set; } = string.Empty;

    /// <summary>Os resultados da busca.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<object> Resultados { get; set; } = [];

    /// <summary>A linha marcada na lista.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SelecionarCommand))]
    public partial object? Selecionado { get; set; }

    /// <summary>Por que a leitura dos cadastros falhou (vazio se não falhou).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemMensagemDeErro))]
    public partial string MensagemDeErro { get; set; } = string.Empty;

    /// <summary>Existe mensagem de erro para mostrar.</summary>
    public bool TemMensagemDeErro => MensagemDeErro.Length > 0;

    /// <summary>A busca já respondeu ao texto que está na caixa e não achou ninguém (mostra o estado vazio).</summary>
    public bool MostrarNenhum => Resultados.Count == 0 && string.Equals(_textoDosResultados, Texto, StringComparison.Ordinal);

    /// <summary>O texto do estado vazio.</summary>
    public string TextoDeNenhum
    {
        get
        {
            var texto = Texto.Trim();

            return texto.Length == 0 ? NenhumSemTexto : $"{NenhumSemTexto.TrimEnd('.')} para \"{texto}\".";
        }
    }

    /// <summary>A frase do estado vazio quando a caixa está em branco ("Nenhum cadastro encontrado.").</summary>
    protected abstract string NenhumSemTexto { get; }

    /// <summary>O diálogo oferece o botão "Cadastrar cliente".</summary>
    public virtual bool PodeCadastrar => false;

    /// <summary>Espera a última busca disparada terminar (os testes usam).</summary>
    /// <returns>Conclui quando o resultado chegou à lista.</returns>
    public Task AguardarBuscaAsync() => _busca.Ultima;

    /// <summary>Solta a busca em segundo plano.</summary>
    public void Dispose() => _busca.Dispose();

    /// <summary>Busca já, sem esperar o atraso (a primeira busca, ao abrir).</summary>
    /// <returns>Conclui quando o resultado chegou.</returns>
    protected Task BuscarAgora() => _busca.BuscarAgora(Texto);

    /// <summary>Faz a consulta (roda fora da thread de interface).</summary>
    /// <param name="texto">O texto digitado.</param>
    /// <returns>As linhas da lista, no máximo <see cref="LimiteDeResultados"/>.</returns>
    protected abstract IReadOnlyList<object> Buscar(string texto);

    /// <summary>Guarda o escolhido e pede para fechar.</summary>
    /// <param name="escolhido">O que o usuário escolheu.</param>
    protected void Concluir(object escolhido)
    {
        _resultado = escolhido;
        FecharSolicitado?.Invoke();
    }

    /// <summary>Confirma a linha marcada: duplo clique, Enter na lista ou o botão "Selecionar".</summary>
    [RelayCommand(CanExecute = nameof(PodeSelecionar))]
    public void Selecionar()
    {
        if (Selecionado is { } escolhido)
        {
            Concluir(escolhido);
        }
    }

    /// <summary>Fecha sem escolher (botão "Cancelar" ou Esc).</summary>
    [RelayCommand]
    public void Cancelar()
    {
        _resultado = null;
        FecharSolicitado?.Invoke();
    }

    /// <summary>Abre o cadastro de cliente (só o diálogo de cliente oferece).</summary>
    /// <returns>Conclui quando o formulário fechou.</returns>
    [RelayCommand]
    public virtual Task CadastrarAsync() => Task.CompletedTask;

    partial void OnTextoChanged(string value)
    {
        if (!_iniciado)
        {
            return;
        }

        _busca.Agendar(value);
        OnPropertyChanged(nameof(MostrarNenhum));
        OnPropertyChanged(nameof(TextoDeNenhum));
    }

    partial void OnResultadosChanged(IReadOnlyList<object> value) => OnPropertyChanged(nameof(MostrarNenhum));

    private bool PodeSelecionar() => Selecionado is not null;

    private void AoChegarOResultado(IReadOnlyList<object> resultado, string texto)
    {
        _textoDosResultados = texto;
        Selecionado = null;
        Resultados = resultado;
        OnPropertyChanged(nameof(MostrarNenhum));
        OnPropertyChanged(nameof(TextoDeNenhum));
    }
}
