using System;
using System.Linq;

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
        EditorDoPedidoViewModel.CampoDaQuantidadeDaEntrada => "CampoQuantidadeDaEntrada",
        EditorDoPedidoViewModel.CampoDoPrecoDaEntrada => "CampoPrecoDaEntrada",
        EditorDoPedidoViewModel.CampoDoDescontoDaEntrada => "CampoDescontoDaEntrada",
        _ => null,
    };

    private static string? NomeDoControleDoItem(string propriedade) => propriedade switch
    {
        "Quantidade" or "Produto" => "CampoQuantidade",
        "Descricao" => "CampoDescricaoDoItem",
        "PrecoUnitario" => "CampoPreco",
        "Desconto" => "CampoDescontoDoItem",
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

    private void AoDarDuploCliqueNoProduto(object? remetente, TappedEventArgs argumentos)
    {
        if (DataContext is EditorDoPedidoViewModel editor && editor.ProdutoDaAbaSelecionado is { } produto)
        {
            _ = editor.AdicionarProdutoDaAbaCommand.ExecuteAsync(produto);
        }
    }

    private void AoApertarTeclaNaListaDeProdutos(object? remetente, KeyEventArgs argumentos)
    {
        if (argumentos.Key == Key.Enter && DataContext is EditorDoPedidoViewModel editor && editor.ProdutoDaAbaSelecionado is { } produto)
        {
            argumentos.Handled = true;
            _ = editor.AdicionarProdutoDaAbaCommand.ExecuteAsync(produto);
        }
    }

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
        if (campo.StartsWith("Itens[", StringComparison.Ordinal))
        {
            var problema = new Opusdom.Desktop.Core.Pedidos.ProblemaDoPedido(campo, string.Empty);
            if (problema.IndiceDoItem is { } indice && NomeDoControleDoItem(problema.Propriedade) is { } nome)
            {
                alvo = this.GetVisualDescendants().OfType<TextBox>()
                    .FirstOrDefault(caixa => caixa.Name == nome && caixa.DataContext is LinhaDoItemViewModel { } linha && linha.Indice == indice);
            }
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

        return true;
    }
}
