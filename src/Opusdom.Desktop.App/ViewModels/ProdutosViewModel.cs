using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Cadastros;

namespace Opusdom.Desktop.App.ViewModels;

/// <summary>Uma linha da lista de produtos: nome em cima; SKU, EAN e unidade embaixo.</summary>
/// <param name="Id">O id do produto.</param>
/// <param name="Titulo">O nome.</param>
/// <param name="Subtitulo">O SKU, o EAN e a unidade, separados por " · ".</param>
public sealed record ItemDeProduto(long Id, string Titulo, string Subtitulo)
{
    /// <summary>Monta a linha a partir do produto.</summary>
    /// <param name="produto">O produto.</param>
    /// <returns>A linha.</returns>
    public static ItemDeProduto De(ProdutoLocal produto)
    {
        var partes = new List<string>();
        if (!string.IsNullOrWhiteSpace(produto.Sku))
        {
            partes.Add("SKU " + produto.Sku.Trim());
        }

        if (!string.IsNullOrWhiteSpace(produto.Ean))
        {
            partes.Add("EAN " + produto.Ean.Trim());
        }

        if (!string.IsNullOrWhiteSpace(produto.UnidadeDeMedida))
        {
            partes.Add(produto.UnidadeDeMedida.Trim());
        }

        return new ItemDeProduto(produto.Id, produto.Nome, string.Join(" · ", partes));
    }
}

/// <summary>Uma opção dos seletores de empresa e de região ("Todas as empresas" tem <see cref="Id"/> nulo).</summary>
/// <param name="Id">O id, ou <c>null</c> para "todas".</param>
/// <param name="Nome">O texto mostrado.</param>
public sealed record OpcaoDeFiltro(long? Id, string Nome)
{
    /// <inheritdoc />
    public override string ToString() => Nome;
}

/// <summary>Uma linha da tabela de preços do produto, já formatada.</summary>
/// <param name="Empresa">O nome da empresa.</param>
/// <param name="Regiao">O nome da região.</param>
/// <param name="Final">O preço final (com o ajuste da região).</param>
/// <param name="Minimo">O preço mínimo, ou "Sem mínimo".</param>
/// <param name="DescontoMaximo">O desconto máximo, ou "Sem limite".</param>
public sealed record LinhaDaTabelaDePrecos(string Empresa, string Regiao, string Final, string Minimo, string DescontoMaximo)
{
    /// <summary>Formata a linha de preço do Core.</summary>
    /// <param name="linha">A linha de preço.</param>
    /// <returns>A linha formatada.</returns>
    public static LinhaDaTabelaDePrecos De(LinhaDePreco linha) => new(
        linha.EmpresaNome,
        linha.RegiaoNome,
        Formatacao.Moeda(linha.Preco.Final),
        linha.Preco.Minimo is { } minimo ? Formatacao.Moeda(minimo) : "Sem mínimo",
        linha.Preco.DescontoMaximoPercentual is { } desconto and > 0 ? Formatacao.Percentual(desconto) : "Sem limite");
}

/// <summary>O detalhe de um produto: campos e a tabela de preços por empresa e região.</summary>
public sealed class DetalheDoProdutoViewModel
{
    /// <summary>Monta o detalhe.</summary>
    /// <param name="produto">O produto.</param>
    /// <param name="linhas">As linhas de preço já filtradas.</param>
    public DetalheDoProdutoViewModel(ProdutoLocal produto, IReadOnlyList<LinhaDePreco> linhas)
    {
        ArgumentNullException.ThrowIfNull(produto);
        ArgumentNullException.ThrowIfNull(linhas);

        Nome = produto.Nome;
        Situacao = produto.Ativo ? "Ativo" : "Inativo";
        Campos =
        [
            new CampoDeDetalhe("SKU", string.IsNullOrWhiteSpace(produto.Sku) ? "Não informado" : produto.Sku.Trim()),
            new CampoDeDetalhe("EAN", string.IsNullOrWhiteSpace(produto.Ean) ? "Não informado" : produto.Ean.Trim()),
            new CampoDeDetalhe("Unidade", string.IsNullOrWhiteSpace(produto.UnidadeDeMedida) ? "Não informada" : produto.UnidadeDeMedida.Trim()),
        ];
        Precos = [.. linhas.Select(LinhaDaTabelaDePrecos.De)];
    }

    /// <summary>O nome do produto.</summary>
    public string Nome { get; }

    /// <summary>"Ativo" ou "Inativo".</summary>
    public string Situacao { get; }

    /// <summary>Os campos do cadastro.</summary>
    public IReadOnlyList<CampoDeDetalhe> Campos { get; }

    /// <summary>A tabela de preços (já ajustada pela região).</summary>
    public IReadOnlyList<LinhaDaTabelaDePrecos> Precos { get; }

    /// <summary>Há preço para mostrar.</summary>
    public bool TemPrecos => Precos.Count > 0;

    /// <summary>Não há preço para os filtros escolhidos.</summary>
    public bool SemPrecos => Precos.Count == 0;
}

/// <summary>
/// A tela de Produtos: busca com debounce (em segundo plano), lista em páginas de 200 e o detalhe com a tabela de preços por empresa e região, com
/// seletores de empresa e de região. Só lê o banco local, então funciona sem internet.
/// </summary>
public sealed partial class ProdutosViewModel : ObservableObject, IDisposable
{
    /// <summary>Quantos produtos cada página da lista traz.</summary>
    public const int TamanhoDaPagina = 200;

    private static readonly OpcaoDeFiltro TodasAsEmpresas = new(null, "Todas as empresas");
    private static readonly OpcaoDeFiltro TodasAsRegioes = new(null, "Todas as regiões");

    private readonly CatalogoLocal _catalogo;
    private readonly PrecoLocal _precos;
    private readonly SincronizacaoViewModel _sincronizacao;
    private readonly TimeSpan _atraso;
    private CancellationTokenSource? _cancelamentoDaBusca;
    private Task _ultimaBusca = Task.CompletedTask;
    private bool _descartado;

    /// <summary>Cria a tela e faz a primeira busca.</summary>
    /// <param name="catalogo">A consulta local.</param>
    /// <param name="precos">O preço local.</param>
    /// <param name="sincronizacao">O estado da sincronização.</param>
    /// <param name="atrasoDaBusca">O atraso entre a última tecla e a busca; <c>null</c> usa 250 ms.</param>
    public ProdutosViewModel(CatalogoLocal catalogo, PrecoLocal precos, SincronizacaoViewModel sincronizacao, TimeSpan? atrasoDaBusca = null)
    {
        ArgumentNullException.ThrowIfNull(catalogo);
        ArgumentNullException.ThrowIfNull(precos);
        ArgumentNullException.ThrowIfNull(sincronizacao);

        _catalogo = catalogo;
        _precos = precos;
        _sincronizacao = sincronizacao;
        _atraso = atrasoDaBusca ?? ClientesViewModel.AtrasoPadraoDaBusca;
        _sincronizacao.DadosAtualizados += AoAtualizarOsDados;
        _sincronizacao.EstadoAlterado += AoMudarOEstado;
        Resultados = [];
        Empresas = [TodasAsEmpresas];
        Regioes = [TodasAsRegioes];
        EmpresaEscolhida = TodasAsEmpresas;
        RegiaoEscolhida = TodasAsRegioes;
        RecarregarOpcoes();
        _ultimaBusca = BuscarAgoraAsync();
    }

    /// <summary>O texto da busca.</summary>
    [ObservableProperty]
    public partial string TextoDaBusca { get; set; } = string.Empty;

    /// <summary>A lista (até a página atual).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ItemDeProduto> Resultados { get; set; }

    /// <summary>O produto selecionado.</summary>
    [ObservableProperty]
    public partial ItemDeProduto? Selecionado { get; set; }

    /// <summary>O detalhe do produto selecionado.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemDetalhe), nameof(SemDetalhe))]
    public partial DetalheDoProdutoViewModel? Detalhe { get; set; }

    /// <summary>Quantos produtos a busca encontra, no total.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoDoTotal), nameof(PodeMostrarMais), nameof(NenhumResultado))]
    public partial int TotalEncontrado { get; set; }

    /// <summary>As empresas do seletor.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<OpcaoDeFiltro> Empresas { get; set; }

    /// <summary>As regiões do seletor.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<OpcaoDeFiltro> Regioes { get; set; }

    /// <summary>A empresa escolhida.</summary>
    [ObservableProperty]
    public partial OpcaoDeFiltro? EmpresaEscolhida { get; set; }

    /// <summary>A região escolhida.</summary>
    [ObservableProperty]
    public partial OpcaoDeFiltro? RegiaoEscolhida { get; set; }

    /// <summary>A mensagem se a leitura do banco local falhar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemMensagemDeErro))]
    public partial string MensagemDeErro { get; set; } = string.Empty;

    /// <summary>Existe um detalhe para mostrar.</summary>
    public bool TemDetalhe => Detalhe is not null;

    /// <summary>Nenhum produto selecionado.</summary>
    public bool SemDetalhe => Detalhe is null;

    /// <summary>Existe mensagem de erro.</summary>
    public bool TemMensagemDeErro => !string.IsNullOrEmpty(MensagemDeErro);

    /// <summary>"Mostrando 200 de 5.000" (ou "5 produtos").</summary>
    public string TextoDoTotal => TotalEncontrado <= Resultados.Count
        ? (TotalEncontrado == 1 ? "1 produto" : $"{Formatacao.Inteiro(TotalEncontrado)} produtos")
        : $"Mostrando {Formatacao.Inteiro(Resultados.Count)} de {Formatacao.Inteiro(TotalEncontrado)}";

    /// <summary>Há mais produtos do que os mostrados.</summary>
    public bool PodeMostrarMais => Resultados.Count < TotalEncontrado;

    /// <summary>A busca não encontrou nada (e a primeira carga já aconteceu).</summary>
    public bool NenhumResultado => TotalEncontrado == 0 && !MostrarEstadoDaPrimeiraCarga;

    /// <summary>O texto de "nenhum resultado".</summary>
    public string TextoDeNenhumResultado => string.IsNullOrWhiteSpace(TextoDaBusca) ? "Nenhum produto cadastrado." : "Nenhum produto encontrado para essa busca.";

    /// <summary>Mostra o estado vazio da primeira carga no lugar da lista.</summary>
    public bool MostrarEstadoDaPrimeiraCarga => _sincronizacao.PrimeiraCargaPendente(Entidades.Produtos);

    /// <summary>O texto do estado vazio da primeira carga.</summary>
    public string TextoDaPrimeiraCarga => _sincronizacao.TextoDaPrimeiraCarga;

    /// <summary>A barra de progresso do estado vazio.</summary>
    public bool PrimeiraCargaComProgresso => _sincronizacao.PrimeiraCargaComProgresso;

    /// <summary>A barra do estado vazio não sabe quanto falta.</summary>
    public bool ProgressoIndeterminado => _sincronizacao.ProgressoIndeterminado;

    /// <summary>O valor da barra do estado vazio.</summary>
    public double ValorDoProgresso => _sincronizacao.ValorDoProgresso;

    /// <summary>Espera a última busca disparada terminar (os testes usam).</summary>
    /// <returns>Conclui quando a busca terminou.</returns>
    public Task AguardarBuscaAsync() => _ultimaBusca;

    /// <summary>Busca agora, sem esperar o atraso, e substitui a lista.</summary>
    /// <returns>Conclui quando a lista foi atualizada.</returns>
    public Task BuscarAgoraAsync()
    {
        var cancelamento = RenovarCancelamento();
        _ultimaBusca = ExecutarBuscaAsync(TextoDaBusca, 0, anexar: false, cancelamento.Token);

        return _ultimaBusca;
    }

    /// <summary>Traz a próxima página de resultados e a junta à lista.</summary>
    /// <returns>Conclui quando a página chegou.</returns>
    [RelayCommand(CanExecute = nameof(PodeMostrarMais))]
    public Task MostrarMaisAsync()
    {
        var cancelamento = RenovarCancelamento();
        _ultimaBusca = ExecutarBuscaAsync(TextoDaBusca, Resultados.Count, anexar: true, cancelamento.Token);

        return _ultimaBusca;
    }

    /// <summary>Para de ouvir a sincronização e cancela a busca em curso.</summary>
    public void Dispose()
    {
        _descartado = true;
        _sincronizacao.DadosAtualizados -= AoAtualizarOsDados;
        _sincronizacao.EstadoAlterado -= AoMudarOEstado;
        _cancelamentoDaBusca?.Cancel();
    }

    partial void OnTextoDaBuscaChanged(string value)
    {
        OnPropertyChanged(nameof(TextoDeNenhumResultado));
        var cancelamento = RenovarCancelamento();
        _ultimaBusca = BuscarComAtrasoAsync(value, cancelamento.Token);
    }

    partial void OnSelecionadoChanged(ItemDeProduto? value) => AtualizarDetalhe();

    partial void OnEmpresaEscolhidaChanged(OpcaoDeFiltro? value) => AtualizarDetalhe();

    partial void OnRegiaoEscolhidaChanged(OpcaoDeFiltro? value) => AtualizarDetalhe();

    partial void OnResultadosChanged(IReadOnlyList<ItemDeProduto> value)
    {
        OnPropertyChanged(nameof(TextoDoTotal));
        OnPropertyChanged(nameof(PodeMostrarMais));
        MostrarMaisCommand.NotifyCanExecuteChanged();
    }

    partial void OnTotalEncontradoChanged(int value) => MostrarMaisCommand.NotifyCanExecuteChanged();

    private void AtualizarDetalhe()
    {
        if (Selecionado is not { } selecionado || _catalogo.ObterProduto(selecionado.Id) is not { } produto)
        {
            Detalhe = null;

            return;
        }

        try
        {
            var linhas = _precos.ListarDoProduto(produto.Id, EmpresaEscolhida?.Id, RegiaoEscolhida?.Id);
            Detalhe = new DetalheDoProdutoViewModel(produto, linhas);
        }
        catch (SqliteException)
        {
            MensagemDeErro = "Não foi possível ler os cadastros deste computador.";
        }
    }

    private void RecarregarOpcoes()
    {
        var empresaId = EmpresaEscolhida?.Id;
        var regiaoId = RegiaoEscolhida?.Id;
        var empresas = new List<OpcaoDeFiltro> { TodasAsEmpresas };
        empresas.AddRange(_catalogo.ListarEmpresas().Select(empresa => new OpcaoDeFiltro(empresa.Id, empresa.Nome)));
        var regioes = new List<OpcaoDeFiltro> { TodasAsRegioes };
        regioes.AddRange(_catalogo.ListarRegioes().Select(regiao => new OpcaoDeFiltro(regiao.Id, regiao.Nome)));
        Empresas = empresas;
        Regioes = regioes;
        EmpresaEscolhida = empresas.FirstOrDefault(opcao => opcao.Id == empresaId) ?? TodasAsEmpresas;
        RegiaoEscolhida = regioes.FirstOrDefault(opcao => opcao.Id == regiaoId) ?? TodasAsRegioes;
    }

    private CancellationTokenSource RenovarCancelamento()
    {
        var anterior = _cancelamentoDaBusca;
        var novo = new CancellationTokenSource();
        _cancelamentoDaBusca = novo;
        anterior?.Cancel();

        return novo;
    }

    private async Task BuscarComAtrasoAsync(string texto, CancellationToken cancelamento)
    {
        try
        {
            if (_atraso > TimeSpan.Zero)
            {
                await Task.Delay(_atraso, cancelamento);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await ExecutarBuscaAsync(texto, 0, anexar: false, cancelamento);
    }

    private async Task ExecutarBuscaAsync(string texto, int deslocamento, bool anexar, CancellationToken cancelamento)
    {
        try
        {
            var (itens, total) = await Task.Run(
                () => (_catalogo.BuscarProdutos(texto, TamanhoDaPagina, deslocamento), _catalogo.ContarProdutos(texto)),
                cancelamento);
            if (cancelamento.IsCancellationRequested || _descartado)
            {
                return;
            }

            var linhas = itens.Select(ItemDeProduto.De);
            var selecionadoId = Selecionado?.Id;
            Resultados = anexar ? [.. Resultados, .. linhas] : [.. linhas];
            TotalEncontrado = total;
            MensagemDeErro = string.Empty;
            if (selecionadoId is { } id && Resultados.FirstOrDefault(item => item.Id == id) is { } igual)
            {
                Selecionado = igual;
            }

            OnPropertyChanged(nameof(NenhumResultado));
        }
        catch (OperationCanceledException)
        {
            // Uma busca mais nova tomou o lugar desta.
        }
        catch (SqliteException)
        {
            MensagemDeErro = "Não foi possível ler os cadastros deste computador.";
        }
    }

    private void AoAtualizarOsDados()
    {
        if (_descartado)
        {
            return;
        }

        try
        {
            RecarregarOpcoes();
        }
        catch (SqliteException)
        {
            MensagemDeErro = "Não foi possível ler os cadastros deste computador.";
        }

        _ = BuscarAgoraAsync();
        AtualizarDetalhe();
    }

    private void AoMudarOEstado()
    {
        OnPropertyChanged(nameof(MostrarEstadoDaPrimeiraCarga));
        OnPropertyChanged(nameof(TextoDaPrimeiraCarga));
        OnPropertyChanged(nameof(PrimeiraCargaComProgresso));
        OnPropertyChanged(nameof(ProgressoIndeterminado));
        OnPropertyChanged(nameof(ValorDoProgresso));
        OnPropertyChanged(nameof(NenhumResultado));
    }
}
