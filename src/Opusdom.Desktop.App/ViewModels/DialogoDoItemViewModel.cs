using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Pedidos;

namespace Opusdom.Desktop.App.ViewModels;

/// <summary>Como o diálogo do item abre.</summary>
public enum ModoDoDialogoDoItem
{
    /// <summary>Altera um item que já está no pedido (aba Itens).</summary>
    Editar,

    /// <summary>Inclui um produto escolhido na aba Produto.</summary>
    Incluir,

    /// <summary>Só mostra o item (pedido que não pode mais ser editado).</summary>
    Ver,
}

/// <summary>O que o diálogo do item confirmou.</summary>
/// <param name="Quantidade">A quantidade.</param>
/// <param name="PrecoUnitario">O valor unitário.</param>
public sealed record ResultadoDoDialogoDoItem(decimal Quantidade, decimal PrecoUnitario);

/// <summary>O que o diálogo do item mostra do produto e do item.</summary>
/// <param name="ProdutoId">O id do produto.</param>
/// <param name="Nome">O nome do produto.</param>
/// <param name="UnidadeDeMedida">A unidade de medida, se houver.</param>
/// <param name="Sku">O SKU, se houver.</param>
/// <param name="Ean">O código de barras, se houver.</param>
/// <param name="Tabela">O preço de tabela do produto para a empresa e a região do pedido, ou <c>null</c> se não há.</param>
/// <param name="TabelaConferida"><c>false</c> quando ainda faltam empresa ou região (não há o que conferir).</param>
/// <param name="QuantidadeTexto">A quantidade com que o diálogo abre.</param>
/// <param name="PrecoTexto">O valor unitário com que o diálogo abre (vazio quando o produto não tem preço de tabela).</param>
/// <param name="DescontoDoItem">O desconto em R$ que o item já traz da linha de entrada (o diálogo não o altera).</param>
public sealed record DadosDoItemNoDialogo(
    long ProdutoId,
    string Nome,
    string? UnidadeDeMedida,
    string? Sku,
    string? Ean,
    PrecoDoItem? Tabela,
    bool TabelaConferida,
    string QuantidadeTexto,
    string PrecoTexto,
    decimal DescontoDoItem);

/// <summary>
/// O diálogo do item: informações do produto, quantidade, valor unitário, desconto em % e sub-total (somente leitura). As regras são as do
/// opusdom.web (<c>regrasDoItem.ts</c>) e do servidor: o desconto em % é sobre o <b>preço de tabela</b> do produto; digitar o valor unitário recalcula o %
/// (2 casas) e digitar o % recalcula o valor unitário (4 casas), sem laço (o campo que a pessoa digita nunca é reescrito). O preço mínimo trava o
/// "Confirmar". Texto que não é número fica em erro e nunca é descartado em silêncio.
/// </summary>
public sealed partial class DialogoDoItemViewModel : ObservableObject
{
    private readonly decimal? _base;
    private readonly decimal? _minimo;
    private readonly decimal _descontoDoItem;
    private readonly long _produtoId;
    private readonly string _nome;
    private readonly string? _unidade;
    private readonly Func<Task>? _mostrarInformacoes;
    private bool _atualizando;

    /// <summary>Cria o diálogo.</summary>
    /// <param name="modo">Como o diálogo abre.</param>
    /// <param name="dados">O produto e o item.</param>
    /// <param name="foto">A foto do produto (64 px no cabeçalho); <c>null</c> mostra o quadrado com a inicial.</param>
    /// <param name="mostrarInformacoes">Abre a janela "Informações do produto"; <c>null</c> esconde o botão "Informações".</param>
    public DialogoDoItemViewModel(ModoDoDialogoDoItem modo, DadosDoItemNoDialogo dados, FotoDoProdutoViewModel? foto = null, Func<Task>? mostrarInformacoes = null)
    {
        ArgumentNullException.ThrowIfNull(dados);

        Modo = modo;
        Foto = foto ?? new FotoDoProdutoViewModel(dados.ProdutoId, dados.Nome, null, FotoDoProdutoViewModel.LarguraDoDialogo);
        _mostrarInformacoes = mostrarInformacoes;
        _produtoId = dados.ProdutoId;
        _nome = dados.Nome;
        _unidade = dados.UnidadeDeMedida;
        _base = dados.Tabela is { Final: > 0m } tabela ? tabela.Final : null;
        _minimo = dados.TabelaConferida ? dados.Tabela?.Minimo : null;
        _descontoDoItem = dados.DescontoDoItem;

        IdTexto = dados.ProdutoId.ToString(CultureInfo.InvariantCulture);
        Nome = dados.Nome;
        UnidadeTexto = string.IsNullOrWhiteSpace(dados.UnidadeDeMedida) ? string.Empty : dados.UnidadeDeMedida.Trim();
        CodigosTexto = MontarCodigos(dados.Sku, dados.Ean);
        TabelaTexto = dados.Tabela is null ? "Sem preço" : $"Tabela R$ {Formatacao.Moeda(dados.Tabela.Final)}";
        MinimoTexto = LinhaDoItemViewModel.TextoDoMinimo(dados.Tabela, dados.TabelaConferida);
        TemDescontoDoItem = dados.DescontoDoItem > 0m;
        DescontoDoItemTexto = $"Desconto do item: R$ {Formatacao.Moeda(dados.DescontoDoItem)}";

        _atualizando = true;
        QuantidadeTexto = dados.QuantidadeTexto;
        PrecoTexto = dados.PrecoTexto;
        PercentualTexto = _base is { } tabelaBase && LeitorDeNumero.TentarLer(dados.PrecoTexto, out var preco)
            ? LeitorDeNumero.Percentual(PercentualDoDesconto(tabelaBase, preco))
            : string.Empty;
        _atualizando = false;
        Recalcular();
    }

    /// <summary>Avisado quando o diálogo pede para a janela fechar.</summary>
    public event Action? FecharSolicitado;

    /// <summary>Como o diálogo abriu.</summary>
    public ModoDoDialogoDoItem Modo { get; }

    /// <summary>O título da janela.</summary>
    public string Titulo => Modo switch
    {
        ModoDoDialogoDoItem.Incluir => "Incluir item",
        ModoDoDialogoDoItem.Editar => "Editar item",
        _ => "Item do pedido",
    };

    /// <summary>O diálogo só mostra (pedido que não pode mais ser editado): campos somente leitura e só o botão "Fechar".</summary>
    public bool SomenteLeitura => Modo == ModoDoDialogoDoItem.Ver;

    /// <summary>Os campos e o botão "Confirmar" valem (o oposto de <see cref="SomenteLeitura"/>).</summary>
    public bool Editavel => !SomenteLeitura;

    /// <summary>A foto do produto (64 px no cabeçalho do diálogo).</summary>
    public FotoDoProdutoViewModel Foto { get; }

    /// <summary>O botão "Informações" existe (o diálogo foi aberto por um editor que sabe abrir a janela de informações).</summary>
    public bool TemInformacoes => _mostrarInformacoes is not null;

    /// <summary>Abre a janela "Informações do produto" por cima do diálogo.</summary>
    /// <returns>Conclui quando a janela de informações fecha.</returns>
    [RelayCommand]
    public Task MostrarInformacoesAsync() => _mostrarInformacoes?.Invoke() ?? Task.CompletedTask;

    /// <summary>O ID do produto.</summary>
    public string IdTexto { get; }

    /// <summary>O nome do produto.</summary>
    public string Nome { get; }

    /// <summary>A unidade de medida, ou vazio.</summary>
    public string UnidadeTexto { get; }

    /// <summary>O ID e a unidade numa linha ("ID 3 · UN").</summary>
    public string IdEUnidadeTexto => UnidadeTexto.Length == 0 ? $"ID {IdTexto}" : $"ID {IdTexto} · {UnidadeTexto}";

    /// <summary>O SKU e o código de barras, ou vazio se o produto não tem nenhum.</summary>
    public string CodigosTexto { get; }

    /// <summary>O preço de tabela ("Tabela R$ 100,00") ou "Sem preço".</summary>
    public string TabelaTexto { get; }

    /// <summary>O preço mínimo: "Mínimo R$ 80,00", "Sem mínimo" ou "Sem preço cadastrado" (vazio se a empresa e a região ainda não estão escolhidas).</summary>
    public string MinimoTexto { get; }

    /// <summary>O produto tem preço de tabela: só então o campo "Desconto (%)" vale e o valor unitário tem a base do desconto.</summary>
    public bool TemTabela => _base is not null;

    /// <summary>O campo "Desconto (%)" aceita digitação.</summary>
    public bool PercentualHabilitado => TemTabela && Editavel;

    /// <summary>O item traz desconto em R$ da linha de entrada.</summary>
    public bool TemDescontoDoItem { get; }

    /// <summary>"Desconto do item: R$ 5,00" (só somente leitura: o diálogo preserva o valor).</summary>
    public string DescontoDoItemTexto { get; }

    /// <summary>O texto da quantidade.</summary>
    [ObservableProperty]
    public partial string QuantidadeTexto { get; set; } = string.Empty;

    /// <summary>O texto do valor unitário.</summary>
    [ObservableProperty]
    public partial string PrecoTexto { get; set; } = string.Empty;

    /// <summary>O texto do desconto em %.</summary>
    [ObservableProperty]
    public partial string PercentualTexto { get; set; } = string.Empty;

    /// <summary>O sub-total (quantidade × valor unitário menos o desconto do item), somente leitura.</summary>
    [ObservableProperty]
    public partial string SubtotalTexto { get; private set; } = string.Empty;

    /// <summary>Os erros dos campos, numa frase.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemMensagemDeErro))]
    public partial string MensagemDeErro { get; set; } = string.Empty;

    /// <summary>Tem erro para mostrar.</summary>
    public bool TemMensagemDeErro => MensagemDeErro.Length > 0;

    /// <summary>A quantidade tem erro.</summary>
    [ObservableProperty]
    public partial bool QuantidadeComErro { get; set; }

    /// <summary>O valor unitário tem erro (inclusive abaixo do mínimo).</summary>
    [ObservableProperty]
    public partial bool PrecoComErro { get; set; }

    /// <summary>O desconto em % tem erro.</summary>
    [ObservableProperty]
    public partial bool PercentualComErro { get; set; }

    /// <summary>O valor unitário está abaixo do preço mínimo da tabela.</summary>
    [ObservableProperty]
    public partial bool AbaixoDoMinimo { get; set; }

    /// <summary>"Confirmar" vale: nenhum campo tem erro.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmarCommand))]
    public partial bool PodeConfirmar { get; set; }

    /// <summary>O que o diálogo confirmou; <c>null</c> enquanto não confirmou (ou se cancelou).</summary>
    public ResultadoDoDialogoDoItem? Resultado { get; private set; }

    /// <summary>Confirma o item com o que está nos campos (só vale sem erro e fora do modo "ver").</summary>
    [RelayCommand(CanExecute = nameof(PodeConfirmar))]
    public void Confirmar()
    {
        if (!PodeConfirmar || SomenteLeitura || Ler() is not { } lido)
        {
            return;
        }

        Resultado = lido;
        FecharSolicitado?.Invoke();
    }

    /// <summary>Fecha sem alterar nada.</summary>
    [RelayCommand]
    public void Cancelar()
    {
        Resultado = null;
        FecharSolicitado?.Invoke();
    }

    /// <summary>O desconto concedido sobre o preço de tabela, em %: <c>(tabela − unitário) / tabela × 100</c>, em 2 casas e de 0 a 100 (a regra do opusdom.web).</summary>
    /// <param name="precoDeTabela">O preço de tabela, maior que zero.</param>
    /// <param name="valorUnitario">O valor unitário.</param>
    /// <returns>O percentual; unitário igual ou acima da tabela dá 0.</returns>
    public static decimal PercentualDoDesconto(decimal precoDeTabela, decimal valorUnitario)
    {
        var percentual = Math.Round((precoDeTabela - valorUnitario) / precoDeTabela * 10000m, 0, MidpointRounding.AwayFromZero) / 100m;

        return Math.Min(100m, Math.Max(0m, percentual));
    }

    /// <summary>O valor unitário com o desconto em % sobre o preço de tabela, em 4 casas; o percentual vale de 0 a 100 (a regra do opusdom.web).</summary>
    /// <param name="precoDeTabela">O preço de tabela, maior que zero.</param>
    /// <param name="percentual">O desconto em %; fora de 0 a 100 é cortado.</param>
    /// <returns>O valor unitário.</returns>
    public static decimal UnitarioComDesconto(decimal precoDeTabela, decimal percentual)
    {
        var limitado = Math.Min(100m, Math.Max(0m, percentual));

        return Math.Round(precoDeTabela * (1m - (limitado / 100m)), 4, MidpointRounding.AwayFromZero);
    }

    partial void OnQuantidadeTextoChanged(string value) => AoDigitar();

    partial void OnPrecoTextoChanged(string value)
    {
        if (_atualizando)
        {
            return;
        }

        if (_base is { } tabela && LeitorDeNumero.TentarLer(value, out var preco))
        {
            Sem(() => PercentualTexto = LeitorDeNumero.Percentual(PercentualDoDesconto(tabela, preco)));
        }

        Recalcular();
    }

    partial void OnPercentualTextoChanged(string value)
    {
        if (_atualizando)
        {
            return;
        }

        if (_base is { } tabela && LeitorDeNumero.TentarLerOuZero(value, out var percentual))
        {
            Sem(() => PrecoTexto = Formatacao.Moeda(UnitarioComDesconto(tabela, percentual)));
        }

        Recalcular();
    }

    private static string MontarCodigos(string? sku, string? ean)
    {
        var partes = new List<string>();
        if (!string.IsNullOrWhiteSpace(sku))
        {
            partes.Add($"SKU {sku.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(ean))
        {
            partes.Add($"Cód. barras {ean.Trim()}");
        }

        return string.Join(" · ", partes);
    }

    private void AoDigitar()
    {
        if (!_atualizando)
        {
            Recalcular();
        }
    }

    private void Sem(Action alterar)
    {
        var estava = _atualizando;
        _atualizando = true;
        try
        {
            alterar();
        }
        finally
        {
            _atualizando = estava;
        }
    }

    private ResultadoDoDialogoDoItem? Ler()
    {
        if (!LeitorDeNumero.TentarLer(QuantidadeTexto, out var quantidade) || !LeitorDeNumero.TentarLer(PrecoTexto, out var preco))
        {
            return null;
        }

        return new ResultadoDoDialogoDoItem(quantidade, preco);
    }

    /// <summary>Relê os campos: erros, preço mínimo, sub-total e se "Confirmar" vale. Roda a cada digitação, com o texto lido até ali.</summary>
    private void Recalcular()
    {
        var erroDaQuantidade = LinhaDoItemViewModel.LerQuantidade(QuantidadeTexto, out var quantidade);
        var erroDoPreco = LinhaDoItemViewModel.LerPreco(PrecoTexto, out var preco);
        var erroDoPercentual = LeitorDeNumero.TentarLerOuZero(PercentualTexto, out _) ? null : "O desconto não é um número válido.";
        string? erroDoDesconto = null;
        var abaixoDoMinimo = false;

        if (erroDaQuantidade is null && erroDoPreco is null)
        {
            var problemas = ValidadorDoPedido.ConferirQuantidadePrecoEDesconto(new ItemDoPedidoLocal(_produtoId, _nome, _unidade, quantidade, preco, _descontoDoItem));
            erroDaQuantidade = problemas.FirstOrDefault(problema => problema.Campo == "Quantidade")?.Mensagem;
            erroDoPreco = problemas.FirstOrDefault(problema => problema.Campo == "PrecoUnitario")?.Mensagem;
            erroDoDesconto = problemas.FirstOrDefault(problema => problema.Campo == "Desconto")?.Mensagem;
            if (erroDoPreco is null && _minimo is { } minimo && preco < minimo)
            {
                abaixoDoMinimo = true;
                erroDoPreco = $"O preço está abaixo do mínimo permitido (mínimo R$ {Formatacao.Moeda(minimo)}).";
            }
        }

        SubtotalTexto = "R$ " + Formatacao.Moeda(CalculoDoPedido.TotalDoItem(quantidade, preco, _descontoDoItem));
        QuantidadeComErro = erroDaQuantidade is not null;
        PrecoComErro = erroDoPreco is not null;
        PercentualComErro = erroDoPercentual is not null;
        AbaixoDoMinimo = abaixoDoMinimo;
        var erros = new[] { erroDaQuantidade, erroDoPreco, erroDoPercentual, erroDoDesconto }.Where(texto => !string.IsNullOrEmpty(texto)).ToList();
        MensagemDeErro = string.Join(" ", erros);
        PodeConfirmar = Editavel && erros.Count == 0;
    }
}
