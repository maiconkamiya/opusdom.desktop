using System;
using System.Linq;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.Core.Cadastros;

namespace Opusdom.Desktop.App.Views;

/// <summary>
/// A janela "Cadastrar cliente". A lógica está em <see cref="CadastroDoClienteViewModel"/>; aqui moram o foco no campo do problema, o Esc (cancela) e o fechamento.
/// Enter não cadastra. Fecha com o <see cref="ResultadoDoFormularioDeCliente"/>.
/// </summary>
public partial class JanelaDeCadastroDeCliente : Window
{
    private readonly CadastroDoClienteViewModel? _modelo;

    /// <summary>Construtor do carregador de XAML (o designer).</summary>
    public JanelaDeCadastroDeCliente()
    {
        InitializeComponent();
    }

    /// <summary>Cria a janela.</summary>
    /// <param name="modelo">O view model do formulário.</param>
    public JanelaDeCadastroDeCliente(CadastroDoClienteViewModel modelo)
    {
        ArgumentNullException.ThrowIfNull(modelo);

        InitializeComponent();
        _modelo = modelo;
        DataContext = modelo;
        modelo.FecharSolicitado += AoPedirParaFechar;
        modelo.FocoSolicitado += AoPedirFoco;
        Closed += (_, _) =>
        {
            modelo.FecharSolicitado -= AoPedirParaFechar;
            modelo.FocoSolicitado -= AoPedirFoco;
            modelo.Dispose();
        };
        KeyDown += (_, argumentos) =>
        {
            if (argumentos.Key == Key.Escape)
            {
                argumentos.Handled = true;
                modelo.Cancelar();
            }
        };
    }

    private static string? NomeDoControle(string campo) => campo switch
    {
        CamposDoClienteNovo.Tipo => "OpcaoPessoaFisica",
        CamposDoClienteNovo.Documento => "CampoDocumentoDoCliente",
        CamposDoClienteNovo.Nome => "CampoNomeDoCliente",
        CamposDoClienteNovo.NomeFantasia => "CampoNomeFantasiaDoCliente",
        CamposDoClienteNovo.InscricaoEstadual => "CampoInscricaoEstadualDoCliente",
        CamposDoClienteNovo.Email => "CampoEmailDoCliente",
        CamposDoClienteNovo.Telefone => "CampoTelefoneDoCliente",
        CamposDoClienteNovo.TelefoneAlternativo => "CampoTelefoneAlternativoDoCliente",
        CamposDoClienteNovo.Cep => "CampoCepDoCliente",
        CamposDoClienteNovo.Logradouro => "CampoLogradouroDoCliente",
        CamposDoClienteNovo.Numero => "CampoNumeroDoCliente",
        CamposDoClienteNovo.Complemento => "CampoComplementoDoCliente",
        CamposDoClienteNovo.Bairro => "CampoBairroDoCliente",
        CamposDoClienteNovo.Cidade => "CampoCidadeDoCliente",
        CamposDoClienteNovo.Uf => "CampoUfDoCliente",
        CamposDoClienteNovo.Regiao => "SeletorDeRegiaoDoCliente",
        CamposDoClienteNovo.TipoCobranca => "SeletorDeTipoDoCliente",
        CamposDoClienteNovo.PlanoPagamento => "SeletorDePlanoDoCliente",
        CamposDoClienteNovo.Observacoes => "CampoObservacoesDoCliente",
        _ => null,
    };

    private void AoPedirParaFechar(ResultadoDoFormularioDeCliente resultado) => Close(resultado);

    private void AoPedirFoco(string campo)
    {
        // A aba do campo acabou de ser aberta: o conteúdo dela entra na árvore visual, então o foco vai logo depois.
        if (!TentarFocar(campo))
        {
            Dispatcher.UIThread.Post(() => TentarFocar(campo), DispatcherPriority.Loaded);
        }
    }

    private bool TentarFocar(string campo)
    {
        if (NomeDoControle(campo) is not { } nome)
        {
            return false;
        }

        var alvo = this.GetVisualDescendants().OfType<Control>().FirstOrDefault(controle => controle.Name == nome);
        if (alvo is null)
        {
            return false;
        }

        alvo.BringIntoView();
        alvo.Focus();

        return true;
    }

    private void AoClicarNoProblema(object? remetente, RoutedEventArgs argumentos)
    {
        if (remetente is Button { DataContext: ProblemaDoFormularioDeCliente problema })
        {
            _modelo?.IrParaProblemaCommand.Execute(problema.Campo);
        }
    }
}
