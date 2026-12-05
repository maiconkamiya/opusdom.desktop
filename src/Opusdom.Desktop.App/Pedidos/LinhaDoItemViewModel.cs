using System;
using System.Collections.Generic;
using System.Linq;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Pedidos;

namespace Opusdom.Desktop.App.Pedidos;

/// <summary>
/// Uma linha da tabela de itens do editor: produto, quantidade, preço unitário e desconto como texto (no jeito brasileiro), o total do item,
/// o preço mínimo de tabela e os erros em linha. A tabela só mostra a linha; quem altera quantidade e preço é o diálogo do item (via
/// <see cref="Aplicar"/>). O texto que não é número vira erro da linha e <b>nunca</b> é descartado em silêncio: ele impede fechar o pedido.
/// </summary>
public sealed partial class LinhaDoItemViewModel : ObservableObject
{
    private readonly Action _aoAlterar;
    private readonly Action<LinhaDoItemViewModel> _aoRemover;
    private readonly Action<LinhaDoItemViewModel>? _aoMostrarInformacoes;
    private bool _iniciando;
    private string? _leituraDaQuantidade;
    private string? _leituraDoPreco;
    private string? _leituraDoDesconto;
    private IReadOnlyDictionary<string, string> _errosDaValidacao = new Dictionary<string, string>();

    /// <summary>Cria a linha a partir de um item do pedido.</summary>
    /// <param name="item">O item.</param>
    /// <param name="aoAlterar">Avisado a cada mudança de texto (o editor recalcula e salva).</param>
    /// <param name="aoRemover">Avisado quando o usuário remove a linha.</param>
    /// <param name="aoMostrarInformacoes">Avisado quando o usuário aciona "Informações" na linha; <c>null</c> deixa o botão sem efeito.</param>
    /// <param name="servicosDoProduto">O cache das fotos e o cadastro; <c>null</c> deixa só o quadrado com a inicial.</param>
    public LinhaDoItemViewModel(ItemDoPedidoLocal item, Action aoAlterar, Action<LinhaDoItemViewModel> aoRemover, Action<LinhaDoItemViewModel>? aoMostrarInformacoes = null, ServicosDoProduto? servicosDoProduto = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(aoAlterar);
        ArgumentNullException.ThrowIfNull(aoRemover);

        _aoAlterar = aoAlterar;
        _aoRemover = aoRemover;
        _aoMostrarInformacoes = aoMostrarInformacoes;
        _iniciando = true;
        ProdutoId = item.ProdutoId;
        Descricao = item.Descricao;
        Foto = new FotoDoProdutoViewModel(item.ProdutoId, item.Descricao, servicosDoProduto);
        UnidadeDeMedida = item.UnidadeDeMedida;
        QuantidadeTexto = LeitorDeNumero.Quantidade(item.Quantidade);
        PrecoTexto = Formatacao.Moeda(item.PrecoUnitario);
        DescontoTexto = Formatacao.Moeda(item.Desconto);
        _iniciando = false;
        Reler();
    }

    /// <summary>O id do produto no servidor.</summary>
    public long ProdutoId { get; }

    /// <summary>A foto do produto da linha (40 px na tabela; o quadrado com a inicial enquanto não há foto).</summary>
    public FotoDoProdutoViewModel Foto { get; }

    /// <summary>O ID do produto para mostrar na tabela.</summary>
    public string IdDoProdutoTexto => ProdutoId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>O nome do produto como o cadastro o tem quando o item foi incluído.</summary>
    public string Descricao { get; }

    /// <summary>
    /// A descrição do item: sempre o nome do produto do cadastro, só para mostrar. Ninguém a edita no pedido e o item nunca a leva ao servidor (o
    /// servidor usa o nome do produto); um rascunho antigo com texto editado carrega com o nome do cadastro.
    /// </summary>
    public string DescricaoTexto => Descricao;

    /// <summary>A unidade de medida, se houver.</summary>
    public string? UnidadeDeMedida { get; }

    /// <summary>A unidade para mostrar ("UN"), ou vazio.</summary>
    public string UnidadeTexto => UnidadeDeMedida ?? string.Empty;

    /// <summary>A posição da linha na tabela, a partir de 0 (o editor atualiza quando uma linha sai).</summary>
    public int Indice { get; set; }

    /// <summary>O número da linha para mostrar (a posição mais um).</summary>
    public int Numero => Indice + 1;

    /// <summary>A quantidade lida (zero se o texto não vale).</summary>
    public decimal Quantidade { get; private set; }

    /// <summary>O preço unitário lido (zero se o texto não vale).</summary>
    public decimal PrecoUnitario { get; private set; }

    /// <summary>O desconto do item lido (zero se o texto não vale).</summary>
    public decimal Desconto { get; private set; }

    /// <summary>O texto da quantidade.</summary>
    [ObservableProperty]
    public partial string QuantidadeTexto { get; set; } = string.Empty;

    /// <summary>O texto do preço unitário.</summary>
    [ObservableProperty]
    public partial string PrecoTexto { get; set; } = string.Empty;

    /// <summary>O texto do desconto do item.</summary>
    [ObservableProperty]
    public partial string DescontoTexto { get; set; } = string.Empty;

    /// <summary>O desconto do item em R$ para a coluna da tabela: vazio quando o item não tem desconto.</summary>
    public string DescontoNaTabelaTexto => Desconto > 0m ? Formatacao.Moeda(Desconto) : string.Empty;

    /// <summary>O total do item (quantidade × preço menos o desconto), com 2 casas.</summary>
    [ObservableProperty]
    public partial string TotalTexto { get; set; } = string.Empty;

    /// <summary>O preço mínimo da tabela ao lado do preço: "Mínimo R$ 88,00", "Sem mínimo" ou "Sem preço cadastrado".</summary>
    [ObservableProperty]
    public partial string MinimoTexto { get; set; } = string.Empty;

    /// <summary>Os erros da linha (texto inválido e regras do pedido), numa frase.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemErro))]
    public partial string TextoDoErro { get; set; } = string.Empty;

    /// <summary>A quantidade tem erro.</summary>
    [ObservableProperty]
    public partial bool QuantidadeComErro { get; set; }

    /// <summary>O preço tem erro.</summary>
    [ObservableProperty]
    public partial bool PrecoComErro { get; set; }

    /// <summary>O desconto tem erro.</summary>
    [ObservableProperty]
    public partial bool DescontoComErro { get; set; }

    /// <summary>A linha tem algum erro.</summary>
    public bool TemErro => TextoDoErro.Length > 0;

    /// <summary>O item como o pedido o guarda.</summary>
    /// <returns>O item.</returns>
    public ItemDoPedidoLocal ParaItem() =>
        new(ProdutoId, Descricao, UnidadeDeMedida, Quantidade, PrecoUnitario, Desconto, DescricaoEditada: null);

    /// <summary>Os problemas de leitura do texto (número inválido), com o campo no formato do validador.</summary>
    /// <returns>Um problema por campo ilegível.</returns>
    public IReadOnlyList<ProblemaDoPedido> ProblemasDeLeitura()
    {
        var problemas = new List<ProblemaDoPedido>();
        if (_leituraDaQuantidade is not null)
        {
            problemas.Add(new ProblemaDoPedido($"Itens[{Indice}].Quantidade", _leituraDaQuantidade));
        }

        if (_leituraDoPreco is not null)
        {
            problemas.Add(new ProblemaDoPedido($"Itens[{Indice}].PrecoUnitario", _leituraDoPreco));
        }

        if (_leituraDoDesconto is not null)
        {
            problemas.Add(new ProblemaDoPedido($"Itens[{Indice}].Desconto", _leituraDoDesconto));
        }

        return problemas;
    }

    /// <summary>Mostra o preço mínimo de tabela ao lado do preço.</summary>
    /// <param name="preco">O preço de tabela do produto para a empresa e a região, ou <c>null</c> se não há.</param>
    /// <param name="conferido"><c>false</c> quando ainda faltam empresa ou região (nada a mostrar).</param>
    public void MostrarReferencia(PrecoDoItem? preco, bool conferido) => MinimoTexto = TextoDoMinimo(preco, conferido);

    /// <summary>O texto do preço mínimo de tabela, o mesmo da tabela e do diálogo do item.</summary>
    /// <param name="preco">O preço de tabela do produto para a empresa e a região, ou <c>null</c> se não há.</param>
    /// <param name="conferido"><c>false</c> quando ainda faltam empresa ou região (nada a mostrar).</param>
    /// <returns>"Mínimo R$ 80,00", "Sem mínimo", "Sem preço cadastrado" ou vazio.</returns>
    public static string TextoDoMinimo(PrecoDoItem? preco, bool conferido) =>
        !conferido
            ? string.Empty
            : preco is null
                ? "Sem preço cadastrado"
                : preco.Minimo is { } minimo ? $"Mínimo R$ {Formatacao.Moeda(minimo)}" : "Sem mínimo";

    /// <summary>
    /// Aplica o que o diálogo do item confirmou (quantidade e preço unitário) pela rota de alteração normal: recalcula o total, valida e salva
    /// uma vez só. O desconto em R$ do item não muda.
    /// </summary>
    /// <param name="quantidade">A quantidade.</param>
    /// <param name="precoUnitario">O preço unitário.</param>
    public void Aplicar(decimal quantidade, decimal precoUnitario)
    {
        _iniciando = true;
        try
        {
            QuantidadeTexto = LeitorDeNumero.Quantidade(quantidade);
            PrecoTexto = Formatacao.Moeda(precoUnitario);
        }
        finally
        {
            _iniciando = false;
        }

        Reler();
        _aoAlterar();
    }

    /// <summary>Mostra os erros que a validação do pedido achou nesta linha.</summary>
    /// <param name="problemas">Os problemas desta linha.</param>
    public void MostrarProblemas(IEnumerable<ProblemaDoPedido> problemas)
    {
        _errosDaValidacao = problemas.GroupBy(problema => problema.Propriedade).ToDictionary(grupo => grupo.Key, grupo => grupo.First().Mensagem);
        AtualizarErros();
    }

    /// <summary>Atualiza a posição da linha.</summary>
    /// <param name="indice">A nova posição, a partir de 0.</param>
    public void Reindexar(int indice)
    {
        Indice = indice;
        OnPropertyChanged(nameof(Numero));
    }

    /// <summary>Remove a linha do pedido.</summary>
    [RelayCommand]
    public void Remover() => _aoRemover(this);

    /// <summary>Abre a janela "Informações do produto" desta linha (botão "Informações" da tabela de itens).</summary>
    [RelayCommand]
    public void MostrarInformacoes() => _aoMostrarInformacoes?.Invoke(this);

    partial void OnQuantidadeTextoChanged(string value) => AoDigitar();

    partial void OnPrecoTextoChanged(string value) => AoDigitar();

    partial void OnDescontoTextoChanged(string value) => AoDigitar();

    private void AoDigitar()
    {
        if (_iniciando)
        {
            return;
        }

        Reler();
        _aoAlterar();
    }

    /// <summary>Lê o texto da quantidade (a tabela e a linha de entrada de item usam a mesma leitura e as mesmas mensagens).</summary>
    /// <param name="texto">O texto digitado.</param>
    /// <param name="valor">A quantidade lida (zero se o texto não vale).</param>
    /// <returns>A mensagem de erro, ou <c>null</c> se o texto é um número.</returns>
    internal static string? LerQuantidade(string? texto, out decimal valor) =>
        LeitorDeNumero.TentarLer(texto, out valor) ? null : (string.IsNullOrWhiteSpace(texto) ? "Informe a quantidade." : "A quantidade não é um número válido.");

    /// <summary>Lê o texto do preço unitário.</summary>
    /// <param name="texto">O texto digitado.</param>
    /// <param name="valor">O preço lido (zero se o texto não vale).</param>
    /// <returns>A mensagem de erro, ou <c>null</c> se o texto é um número.</returns>
    internal static string? LerPreco(string? texto, out decimal valor) =>
        LeitorDeNumero.TentarLer(texto, out valor) ? null : (string.IsNullOrWhiteSpace(texto) ? "Informe o preço." : "O preço não é um número válido.");

    /// <summary>Lê o texto do desconto (vazio é zero).</summary>
    /// <param name="texto">O texto digitado.</param>
    /// <param name="valor">O desconto lido (zero se vazio ou inválido).</param>
    /// <returns>A mensagem de erro, ou <c>null</c> se o texto está vazio ou é um número.</returns>
    internal static string? LerDesconto(string? texto, out decimal valor) =>
        LeitorDeNumero.TentarLerOuZero(texto, out valor) ? null : "O desconto não é um número válido.";

    private void Reler()
    {
        var quantidade = 0m;
        var preco = 0m;
        var desconto = 0m;
        _leituraDaQuantidade = LerQuantidade(QuantidadeTexto, out quantidade);
        _leituraDoPreco = LerPreco(PrecoTexto, out preco);
        _leituraDoDesconto = LerDesconto(DescontoTexto, out desconto);
        Quantidade = quantidade;
        PrecoUnitario = preco;
        Desconto = desconto;
        TotalTexto = Formatacao.Moeda(CalculoDoPedido.TotalDoItem(Quantidade, PrecoUnitario, Desconto));
        OnPropertyChanged(nameof(DescontoNaTabelaTexto));
        AtualizarErros();
    }

    private void AtualizarErros()
    {
        string? Escolher(string? leitura, string propriedade) => leitura ?? (_errosDaValidacao.TryGetValue(propriedade, out var mensagem) ? mensagem : null);

        var quantidade = Escolher(_leituraDaQuantidade, "Quantidade");
        var preco = Escolher(_leituraDoPreco, "PrecoUnitario");
        var desconto = Escolher(_leituraDoDesconto, "Desconto");
        var produto = _errosDaValidacao.TryGetValue("Produto", out var erroDoProduto) ? erroDoProduto : null;
        QuantidadeComErro = quantidade is not null;
        PrecoComErro = preco is not null;
        DescontoComErro = desconto is not null;
        TextoDoErro = string.Join(" ", new[] { produto, quantidade, preco, desconto }.Where(texto => !string.IsNullOrEmpty(texto)));
    }
}
