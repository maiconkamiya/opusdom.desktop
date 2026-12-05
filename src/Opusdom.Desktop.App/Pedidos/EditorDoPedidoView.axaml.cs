using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Opusdom.Desktop.Core.Cadastros;

namespace Opusdom.Desktop.App.Pedidos;

/// <summary>O editor de um pedido. A lógica está em <see cref="EditorDoPedidoViewModel"/>; aqui só mora o foco nos campos da lista de problemas.</summary>
public partial class EditorDoPedidoView : UserControl
{
    /// <summary>A classe de estilo da densidade compacta (menos margens, rótulos menores, barra só com ícones).</summary>
    public const string ClasseCompacta = "compacta";

    /// <summary>A classe de estilo da densidade ampla (mais espaço entre os blocos).</summary>
    public const string ClasseAmpla = "ampla";

    /// <summary>A altura que as abas mantêm quando o corpo do editor rola de último recurso (cabeçalho das abas, sub-abas e ao menos parte do cartão).</summary>
    public const double AlturaMinimaDasAbas = 200;

    private EditorDoPedidoViewModel? _observado;
    private DensidadeDoEditor _densidade = DensidadeDoEditor.Padrao;

    /// <summary>Cria a tela.</summary>
    public EditorDoPedidoView()
    {
        InitializeComponent();
        SizeChanged += (_, argumentos) => AplicarDensidade(argumentos.NewSize.Width, argumentos.NewSize.Height);
        DataContextChanged += (_, _) => Observar(DataContext as EditorDoPedidoViewModel);
        DetachedFromVisualTree += (_, _) => Observar(null);
        AddHandler(KeyDownEvent, AoApertarTeclaNasListas, RoutingStrategies.Tunnel);
    }

    /// <summary>A densidade aplicada agora (a classe <c>compacta</c> ou <c>ampla</c> no controle; nenhuma é a padrão).</summary>
    public DensidadeDoEditor Densidade => _densidade;

    private void AplicarDensidade(double largura, double altura)
    {
        var nova = DensidadesDoEditor.Para(largura, altura, _densidade);
        if (nova == _densidade)
        {
            return;
        }

        _densidade = nova;
        Classes.Set(ClasseCompacta, nova == DensidadeDoEditor.Compacta);
        Classes.Set(ClasseAmpla, nova == DensidadeDoEditor.Ampla);
    }

    private static string? NomeDoControleDoCabecalho(string campo) => campo switch
    {
        "Cabecalho.Cliente" or EditorDoPedidoViewModel.CampoDoIdDoCliente => "CampoIdDoCliente",
        "Cabecalho.Empresa" => "SeletorDeEmpresaDoPedido",
        "Cabecalho.Regiao" => "SeletorDeRegiaoDoPedido",
        "Cabecalho.TipoCobranca" => "SeletorDeTipoDoPedido",
        "Cabecalho.PlanoPagamento" => "SeletorDePlanoDoPedido",
        "Cabecalho.Endereco" => "OpcaoRetiradaEmEmpresa",
        "Cabecalho.EnderecoRetirada" => "SeletorDeRetiradaDoPedido",
        "Cabecalho.Transportadora" => "BotaoEscolherTransportadora",
        "Cabecalho.FreteModalidade" => "SeletorDeModalidadeDoFrete",
        "Cabecalho.IndicadorPresenca" => "SeletorDePresencaDoComprador",
        "Cabecalho.Natureza" => "CampoNaturezaDaOperacao",
        "Cabecalho.CpfCnpjConsumidor" => "CampoCpfCnpjDoConsumidor",
        "Cabecalho.Especie" => "CampoEspecieDosVolumes",
        "Cabecalho.Volume" => "CampoVolumeDoPedido",
        "Cabecalho.PesoBruto" => "CampoPesoBrutoDoPedido",
        "Cabecalho.PesoLiquido" => "CampoPesoLiquidoDoPedido",
        "Cabecalho.InfoAdicionais" => "CampoInfoAdicionais",
        "Cabecalho.DataPrevista" => "CampoDataPrevista",
        "Cabecalho.Observacao" => "CampoObservacao",
        "Cabecalho.Frete" => "CampoFrete",
        "Cabecalho.Desconto" => "CampoDescontoDoPedido",
        "Itens" or EditorDoPedidoViewModel.CampoDoIdDaEntrada => "CampoIdDoProduto",
        EditorDoPedidoViewModel.CampoDaBuscaDaAbaProduto => "CampoDeBuscaDaAbaProduto",
        EditorDoPedidoViewModel.CampoDaQuantidadeDaEntrada => "CampoQuantidadeDaEntrada",
        EditorDoPedidoViewModel.CampoDoPrecoDaEntrada => "CampoPrecoDaEntrada",
        EditorDoPedidoViewModel.CampoDoDescontoDaEntrada => "CampoDescontoDaEntrada",
        _ => null,
    };

    private void Observar(EditorDoPedidoViewModel? novo)
    {
        if (ReferenceEquals(_observado, novo))
        {
            return;
        }

        if (_observado is not null)
        {
            _observado.FocoSolicitado -= AoPedirFoco;
        }

        _observado = novo;
        if (_observado is not null)
        {
            _observado.FocoSolicitado += AoPedirFoco;
        }
    }

    private void AoClicarNoProblema(object? remetente, RoutedEventArgs argumentos)
    {
        if (remetente is Button { DataContext: ItemDeProblema problema } && DataContext is EditorDoPedidoViewModel editor)
        {
            editor.IrParaProblemaCommand.Execute(problema);
        }
    }

    private void AoPedirFoco(string campo)
    {
        // Depois de fechar o diálogo do item o Avalonia devolve o foco ao que o tinha antes dele: o pedido vai de novo, depois que ele assentar.
        if (campo.StartsWith(EditorDoPedidoViewModel.PrefixoDaLinhaDoItem, StringComparison.Ordinal) || campo == EditorDoPedidoViewModel.CampoDaBuscaDaAbaProduto)
        {
            TentarFocar(campo);
            Dispatcher.UIThread.Post(() => TentarFocar(campo), DispatcherPriority.Background);

            return;
        }

        // A aba e a sub-aba do campo acabaram de ser abertas: o conteúdo delas entra na árvore visual, então o foco vai logo depois (em até duas tentativas).
        if (!TentarFocar(campo))
        {
            Dispatcher.UIThread.Post(
                () =>
                {
                    if (!TentarFocar(campo))
                    {
                        Dispatcher.UIThread.Post(() => TentarFocar(campo), DispatcherPriority.Background);
                    }
                },
                DispatcherPriority.Loaded);
        }
    }

    /// <summary>Duplo clique numa linha da lista da aba Produto abre o diálogo do item (modo incluir) para o produto escolhido.</summary>
    private void AoDarDuploCliqueNoProduto(object? remetente, TappedEventArgs argumentos)
    {
        if (DataContext is EditorDoPedidoViewModel editor && editor.ProdutoDaAbaSelecionado is { } produto && !EstaEmUmBotao(argumentos.Source))
        {
            _ = editor.AdicionarProdutoDaAbaCommand.ExecuteAsync(produto);
        }
    }

    /// <summary>Duplo clique numa linha da tabela de itens abre o diálogo do item (editar, ou só ver quando o pedido não é mais editável).</summary>
    private void AoDarDuploCliqueNoItem(object? remetente, TappedEventArgs argumentos)
    {
        if (DataContext is EditorDoPedidoViewModel editor && remetente is ListBox { SelectedItem: LinhaDoItemViewModel linha } && !EstaEmUmBotao(argumentos.Source))
        {
            _ = editor.EditarItemCommand.ExecuteAsync(linha);
        }
    }

    /// <summary>Botão "Informações" de uma linha da lista da aba Produto: abre a janela de informações desse produto.</summary>
    private void AoClicarEmInformacoesDoProdutoDaAba(object? remetente, RoutedEventArgs argumentos)
    {
        if (DataContext is EditorDoPedidoViewModel editor && remetente is Button { DataContext: LinhaDoProdutoDaAba produto })
        {
            _ = editor.MostrarInformacoesDoProdutoDaAbaCommand.ExecuteAsync(produto);
        }
    }

    private static bool EstaEmUmBotao(object? origem) => origem is Visual visual && (visual is Button || visual.GetVisualAncestors().OfType<Button>().Any());

    /// <summary>
    /// Teclas nas duas listas do editor, com o foco numa linha: Enter abre o diálogo do item (editar na tabela de itens, incluir na lista da aba Produto) e a seta
    /// para cima na primeira linha da lista da aba Produto volta à caixa de busca. Chega antes da lista (túnel), que moveria a seleção.
    /// </summary>
    private void AoApertarTeclaNasListas(object? remetente, KeyEventArgs argumentos)
    {
        if (DataContext is not EditorDoPedidoViewModel editor || argumentos.Source is not Control origem)
        {
            return;
        }

        if (origem is not (ListBoxItem or ListBox))
        {
            AbrirInformacoesPeloF3DoBotaoDaLinha(editor, origem, argumentos);

            return;
        }

        var lista = origem as ListBox ?? origem.GetVisualAncestors().OfType<ListBox>().FirstOrDefault();
        if (argumentos.Key == Key.Enter && lista is { Name: "ListaDeProdutosDaAba", SelectedItem: LinhaDoProdutoDaAba produto })
        {
            argumentos.Handled = true;
            _ = editor.AdicionarProdutoDaAbaCommand.ExecuteAsync(produto);
        }
        else if (argumentos.Key == Key.Enter && lista is { Name: "TabelaDeItensDoPedido", SelectedItem: LinhaDoItemViewModel linha })
        {
            argumentos.Handled = true;
            _ = editor.EditarItemCommand.ExecuteAsync(linha);
        }
        else if (argumentos.Key == Key.F3 && argumentos.KeyModifiers == KeyModifiers.None && lista is { Name: "ListaDeProdutosDaAba", SelectedItem: LinhaDoProdutoDaAba doProduto })
        {
            argumentos.Handled = true;
            _ = editor.MostrarInformacoesDoProdutoDaAbaCommand.ExecuteAsync(doProduto);
        }
        else if (argumentos.Key == Key.F3 && argumentos.KeyModifiers == KeyModifiers.None && lista is { Name: "TabelaDeItensDoPedido", SelectedItem: LinhaDoItemViewModel doItem })
        {
            argumentos.Handled = true;
            _ = editor.MostrarInformacoesDoItemCommand.ExecuteAsync(doItem);
        }
        else if (argumentos.Key == Key.Up && argumentos.KeyModifiers == KeyModifiers.None && lista is { Name: "ListaDeProdutosDaAba", SelectedIndex: <= 0 })
        {
            argumentos.Handled = true;
            FocarABuscaDoProduto(selecionarTudo: false);
        }
    }

    /// <summary>
    /// F3 (sem modificadores) com o foco num botão dentro de uma linha da tabela de itens ("Informações" ou "Remover") ou da lista da aba Produto abre as informações do
    /// produto dessa linha, a do botão. Só o F3: Enter e Espaço continuam acionando o botão, e as demais teclas seguem o caminho de sempre.
    /// </summary>
    private void AbrirInformacoesPeloF3DoBotaoDaLinha(EditorDoPedidoViewModel editor, Control origem, KeyEventArgs argumentos)
    {
        if (argumentos.Key != Key.F3 || argumentos.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        var botao = origem as Button ?? origem.GetVisualAncestors().OfType<Button>().FirstOrDefault();
        var lista = botao?.GetVisualAncestors().OfType<ListBox>().FirstOrDefault();
        if (botao is null || lista is null)
        {
            return;
        }

        if (lista.Name == "ListaDeProdutosDaAba" && botao.DataContext is LinhaDoProdutoDaAba doProduto)
        {
            argumentos.Handled = true;
            _ = editor.MostrarInformacoesDoProdutoDaAbaCommand.ExecuteAsync(doProduto);
        }
        else if (lista.Name == "TabelaDeItensDoPedido" && botao.DataContext is LinhaDoItemViewModel doItem)
        {
            argumentos.Handled = true;
            _ = editor.MostrarInformacoesDoItemCommand.ExecuteAsync(doItem);
        }
    }

    /// <summary>
    /// Enter ou seta para baixo na caixa de busca da aba Produto leva o foco ao primeiro item da lista (a busca nunca toma o foco sozinha enquanto a pessoa
    /// digita). Com a lista vazia, não faz nada. Espera a busca em curso, para o item ser o do texto que está na caixa.
    /// </summary>
    private void AoApertarTeclaNaBuscaDoProduto(object? remetente, KeyEventArgs argumentos)
    {
        if (argumentos.Key is not (Key.Enter or Key.Down) || argumentos.KeyModifiers != KeyModifiers.None || DataContext is not EditorDoPedidoViewModel editor)
        {
            return;
        }

        argumentos.Handled = true;
        _ = IrParaAListaDeProdutosAsync(editor);
    }

    private async Task IrParaAListaDeProdutosAsync(EditorDoPedidoViewModel editor)
    {
        await editor.AguardarBuscaDaAbaProdutoAsync();
        if (editor.ProdutosDaAba.Count == 0)
        {
            return;
        }

        editor.ProdutoDaAbaSelecionado ??= editor.ProdutosDaAba[0];
        Dispatcher.UIThread.Post(FocarAListaDeProdutos, DispatcherPriority.Input);
    }

    private void FocarAListaDeProdutos()
    {
        if (Achar<ListBox>("ListaDeProdutosDaAba") is not { } lista)
        {
            return;
        }

        var linha = lista.SelectedItem is { } marcada ? lista.ContainerFromItem(marcada) : null;
        if (linha is null || !linha.Focus())
        {
            lista.Focus();
        }
    }

    private void FocarABuscaDoProduto(bool selecionarTudo)
    {
        if (Achar<TextBox>("CampoDeBuscaDaAbaProduto") is { } caixa)
        {
            caixa.Focus();
            if (selecionarTudo)
            {
                caixa.SelectAll();
            }
            else
            {
                caixa.CaretIndex = caixa.Text?.Length ?? 0;
            }
        }
    }

    private T? Achar<T>(string nome)
        where T : Control =>
        this.GetVisualDescendants().OfType<T>().FirstOrDefault(controle => controle.Name == nome);

    /// <summary>F2 em qualquer campo da linha de entrada de item abre a pesquisa de produto.</summary>
    private void AoApertarTeclaNaEntrada(object? remetente, KeyEventArgs argumentos)
    {
        if (argumentos.Key == Key.F2 && DataContext is EditorDoPedidoViewModel editor)
        {
            argumentos.Handled = true;
            _ = editor.PesquisarProdutoCommand.ExecuteAsync(null);
        }
    }

    /// <summary>Enter ou Tab no ID do produto confere o produto (texto com letras abre a pesquisa); com o campo vazio, o Tab segue seu caminho.</summary>
    private void AoApertarTeclaNoIdDoProduto(object? remetente, KeyEventArgs argumentos)
    {
        var confirma = argumentos.Key == Key.Enter || (argumentos.Key == Key.Tab && argumentos.KeyModifiers == KeyModifiers.None);
        if (confirma && DataContext is EditorDoPedidoViewModel editor && !string.IsNullOrWhiteSpace(editor.IdDoProdutoTexto))
        {
            argumentos.Handled = true;
            _ = editor.ConfirmarProdutoDaEntradaCommand.ExecuteAsync(null);
        }
    }

    /// <summary>Enter ou Tab no ID do cliente confere o texto (ID busca o cadastro; CPF, CNPJ ou nome abre a pesquisa); F2 abre a pesquisa; com o campo vazio, o Tab segue seu caminho.</summary>
    private void AoApertarTeclaNoIdDoCliente(object? remetente, KeyEventArgs argumentos)
    {
        if (DataContext is not EditorDoPedidoViewModel editor)
        {
            return;
        }

        if (argumentos.Key == Key.F2)
        {
            argumentos.Handled = true;
            _ = editor.PesquisarClienteDoCampoCommand.ExecuteAsync(null);

            return;
        }

        var confirma = argumentos.Key == Key.Enter || (argumentos.Key == Key.Tab && argumentos.KeyModifiers == KeyModifiers.None);
        if (confirma && !string.IsNullOrWhiteSpace(editor.IdDoClienteTexto))
        {
            argumentos.Handled = true;
            _ = editor.ConfirmarClienteDoCampoCommand.ExecuteAsync(null);
        }
    }

    private void AoApertarTeclaNaQuantidadeDaEntrada(object? remetente, KeyEventArgs argumentos) => IrParaOProximoCampoSeEnter(argumentos, "CampoPrecoDaEntrada");

    private void AoApertarTeclaNoPrecoDaEntrada(object? remetente, KeyEventArgs argumentos) => IrParaOProximoCampoSeEnter(argumentos, "CampoDescontoDaEntrada");

    /// <summary>Enter no último campo da linha de entrada lança o item.</summary>
    private void AoApertarTeclaNoDescontoDaEntrada(object? remetente, KeyEventArgs argumentos)
    {
        if (argumentos.Key == Key.Enter && DataContext is EditorDoPedidoViewModel editor)
        {
            argumentos.Handled = true;
            _ = editor.AdicionarItemDaEntradaCommand.ExecuteAsync(null);
        }
    }

    private void IrParaOProximoCampoSeEnter(KeyEventArgs argumentos, string nomeDoProximo)
    {
        if (argumentos.Key != Key.Enter)
        {
            return;
        }

        argumentos.Handled = true;
        if (this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(caixa => caixa.Name == nomeDoProximo) is { } proximo)
        {
            proximo.Focus();
            proximo.SelectAll();
        }
    }

    /// <summary>Põe a máscara no CPF ou CNPJ do consumidor quando a pessoa sai do campo.</summary>
    private void AoPerderOFocoDoDocumento(object? remetente, RoutedEventArgs argumentos)
    {
        if (remetente is TextBox caixa && DataContext is EditorDoPedidoViewModel editor && !string.IsNullOrWhiteSpace(editor.CpfCnpjConsumidorTexto))
        {
            var mascarado = Formatacao.Documento(editor.CpfCnpjConsumidorTexto);
            if (!string.Equals(mascarado, editor.CpfCnpjConsumidorTexto, StringComparison.Ordinal))
            {
                editor.CpfCnpjConsumidorTexto = mascarado;
                caixa.Text = mascarado;
            }
        }
    }

    private bool TentarFocar(string campo)
    {
        Control? alvo = null;
        if (IndiceDaLinhaDoCampo(campo) is { } indice)
        {
            alvo = FocarALinhaDoItem(indice);
        }
        else if (NomeDoControleDoCabecalho(campo) is { } nome)
        {
            alvo = this.GetVisualDescendants().OfType<Control>().FirstOrDefault(controle => controle.Name == nome);
        }

        if (alvo is null)
        {
            return false;
        }

        alvo.BringIntoView();
        alvo.Focus();
        if (campo == EditorDoPedidoViewModel.CampoDaBuscaDaAbaProduto && alvo is TextBox busca)
        {
            busca.SelectAll();
        }

        return true;
    }

    /// <summary>A linha da tabela de itens que o campo aponta: a do problema do validador (<c>Itens[2].Preco</c>) ou a que fechou o diálogo do item (<c>Itens.Linha[2]</c>).</summary>
    private static int? IndiceDaLinhaDoCampo(string campo)
    {
        if (campo.StartsWith("Itens[", StringComparison.Ordinal))
        {
            return new Opusdom.Desktop.Core.Pedidos.ProblemaDoPedido(campo, string.Empty).IndiceDoItem;
        }

        var prefixo = EditorDoPedidoViewModel.PrefixoDaLinhaDoItem + "[";
        if (campo.StartsWith(prefixo, StringComparison.Ordinal) && campo.EndsWith(']')
            && int.TryParse(campo.AsSpan(prefixo.Length, campo.Length - prefixo.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var indice))
        {
            return indice;
        }

        return null;
    }

    /// <summary>Marca a linha da tabela de itens e devolve o contêiner dela (a linha recebe o foco); <c>null</c> se a tabela ainda não foi desenhada.</summary>
    private Control? FocarALinhaDoItem(int indice)
    {
        if (DataContext is not EditorDoPedidoViewModel editor || Achar<ListBox>("TabelaDeItensDoPedido") is not { } lista || editor.Itens.FirstOrDefault(linha => linha.Indice == indice) is not { } item)
        {
            return null;
        }

        lista.SelectedItem = item;

        return lista.ContainerFromItem(item);
    }
}
