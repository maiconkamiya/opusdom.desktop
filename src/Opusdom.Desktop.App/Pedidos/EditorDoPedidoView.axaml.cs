using System;
using System.Linq;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Opusdom.Desktop.App.Pedidos;

/// <summary>O editor de um pedido. A lógica está em <see cref="EditorDoPedidoViewModel"/>; aqui só mora o foco nos campos da lista de problemas.</summary>
public partial class EditorDoPedidoView : UserControl
{
    private EditorDoPedidoViewModel? _observado;

    /// <summary>Cria a tela.</summary>
    public EditorDoPedidoView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Observar(DataContext as EditorDoPedidoViewModel);
        DetachedFromVisualTree += (_, _) => Observar(null);
    }

    private static string? NomeDoControleDoCabecalho(string campo) => campo switch
    {
        "Cabecalho.Cliente" => "BotaoEscolherCliente",
        "Cabecalho.Empresa" => "SeletorDeEmpresaDoPedido",
        "Cabecalho.Regiao" => "SeletorDeRegiaoDoPedido",
        "Cabecalho.TipoCobranca" => "SeletorDeTipoDoPedido",
        "Cabecalho.PlanoPagamento" => "SeletorDePlanoDoPedido",
        "Cabecalho.Endereco" => "SeletorDeEnderecoDoPedido",
        "Cabecalho.DataPrevista" => "CampoDataPrevista",
        "Cabecalho.Observacao" => "CampoObservacao",
        "Cabecalho.Frete" => "CampoFrete",
        "Cabecalho.Desconto" => "CampoDescontoDoPedido",
        "Itens" => "BotaoAdicionarItem",
        _ => null,
    };

    private static string? NomeDoControleDoItem(string propriedade) => propriedade switch
    {
        "Quantidade" or "Produto" => "CampoQuantidade",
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

        if (alvo is not null)
        {
            alvo.BringIntoView();
            alvo.Focus();
        }
    }
}
