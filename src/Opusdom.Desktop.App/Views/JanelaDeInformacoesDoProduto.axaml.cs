using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

using Opusdom.Desktop.App.ViewModels;

namespace Opusdom.Desktop.App.Views;

/// <summary>
/// A janela "Informações do produto". A lógica está em <see cref="InformacoesDoProdutoViewModel"/>; aqui moram o foco inicial (a foto, primeira parada do Tab),
/// o Esc (fecha) e o começo da consulta de estoque quando a janela abre.
/// </summary>
public partial class JanelaDeInformacoesDoProduto : Window
{
    /// <summary>Abaixo desta altura da janela o layout é o compacto (foto de 120 px, nome em 2 linhas, campos dois por linha), para o cabeçalho deixar espaço à descrição, que é a única que rola.</summary>
    public const double AlturaDaFotoReduzida = 500;

    /// <summary>Abaixo desta largura da janela o layout também é o compacto: a coluna dos campos fica estreita, o nome de um produto de nome longo passa de 5 linhas e o cabeçalho, mesmo com a altura padrão, cobre a descrição.</summary>
    public const double LarguraDoLayoutAlto = 560;

    /// <summary>A altura com que a janela abre quando o monitor é grande (a do XAML).</summary>
    public const double AlturaInicialPadrao = 520;

    /// <summary>A altura mínima da janela (a do XAML); em monitor muito baixo ela cai junto com a altura inicial.</summary>
    public const double AlturaMinimaPadrao = 360;

    /// <summary>A fração da área útil do monitor que a janela pode ocupar ao abrir: sobra espaço para a barra de título e a barra de tarefas, e o botão Fechar nunca fica fora da tela.</summary>
    public const double FracaoMaximaDaAreaUtil = 0.9;

    private const double LarguraDoRotuloNaJanelaAlta = 104;

    /// <summary>O corpo da letra dos campos em janela baixa (um pouco menor, para o cabeçalho deixar altura à descrição).</summary>
    private const double FonteDosCamposNaJanelaBaixa = 12;

    private readonly InformacoesDoProdutoViewModel? _modelo;

    /// <summary>Construtor do carregador de XAML (o designer).</summary>
    public JanelaDeInformacoesDoProduto()
    {
        InitializeComponent();
        SizeChanged += (_, argumentos) => AjustarAoTamanho(argumentos.NewSize.Width, argumentos.NewSize.Height);
    }

    /// <summary>Cria a janela.</summary>
    /// <param name="modelo">O view model das informações.</param>
    /// <param name="alturaUtilDoMonitor">A altura útil (sem a barra de tarefas) do monitor da janela dona, em pixels lógicos; sem ela a janela abre com a altura padrão.</param>
    public JanelaDeInformacoesDoProduto(InformacoesDoProdutoViewModel modelo, double? alturaUtilDoMonitor = null)
    {
        ArgumentNullException.ThrowIfNull(modelo);

        InitializeComponent();
        var (alturaInicial, alturaMinima) = AlturasPara(alturaUtilDoMonitor);
        MinHeight = alturaMinima;
        Height = alturaInicial;
        SizeChanged += (_, argumentos) => AjustarAoTamanho(argumentos.NewSize.Width, argumentos.NewSize.Height);
        _modelo = modelo;
        DataContext = modelo;
        modelo.FecharSolicitado += AoPedirParaFechar;
        Closed += (_, _) =>
        {
            modelo.FecharSolicitado -= AoPedirParaFechar;
            modelo.Dispose();
        };
        Opened += (_, _) =>
        {
            Dispatcher.UIThread.Post(() => FotoDoProdutoNaJanela.Focus(), DispatcherPriority.Loaded);
            _ = modelo.CarregarEstoqueAsync();
        };
        KeyDown += (_, argumentos) =>
        {
            if (argumentos.Key == Key.Escape)
            {
                argumentos.Handled = true;
                modelo.FecharCommand.Execute(null);
            }
        };
    }

    private void AoPedirParaFechar() => Close();

    /// <summary>
    /// A altura inicial e a mínima da janela para um monitor cuja área útil tem <paramref name="alturaUtilDoMonitor"/> pixels lógicos: a inicial nunca passa de 90 % da área
    /// útil (em 1366 x 768 a 150 % são uns 512 px lógicos; 520 deixava o botão Fechar fora da tela) e a mínima cai junto se o monitor for muito baixo.
    /// </summary>
    /// <param name="alturaUtilDoMonitor">A altura útil, ou <see langword="null"/> quando não se sabe (altura padrão).</param>
    public static (double Inicial, double Minima) AlturasPara(double? alturaUtilDoMonitor)
    {
        if (alturaUtilDoMonitor is not { } util || util <= 0)
        {
            return (AlturaInicialPadrao, AlturaMinimaPadrao);
        }

        var teto = Math.Floor(util * FracaoMaximaDaAreaUtil);
        var inicial = Math.Min(AlturaInicialPadrao, teto);

        return (inicial, Math.Min(AlturaMinimaPadrao, inicial));
    }

    /// <summary>A altura útil do monitor onde está <paramref name="dona"/>, em pixels lógicos (área de trabalho em pixels físicos dividida pela escala), ou <see langword="null"/> sem monitor.</summary>
    /// <param name="dona">A janela dona do diálogo.</param>
    public static double? AlturaUtilDoMonitorDe(Window dona)
    {
        ArgumentNullException.ThrowIfNull(dona);

        return dona.Screens?.ScreenFromWindow(dona) is { } tela ? AlturaUtilLogica(tela.WorkingArea, tela.Scaling) : null;
    }

    /// <summary>A altura da área de trabalho <paramref name="areaUtil"/> (pixels físicos) em pixels lógicos na escala <paramref name="escala"/>.</summary>
    /// <param name="areaUtil">A área de trabalho do monitor.</param>
    /// <param name="escala">A escala do Windows (1, 1,25, 1,5...).</param>
    public static double AlturaUtilLogica(PixelRect areaUtil, double escala) => areaUtil.Height / (escala > 0 ? escala : 1);

    /// <summary>Se a janela de <paramref name="largura"/> x <paramref name="altura"/> usa o layout compacto: altura menor que <see cref="AlturaDaFotoReduzida"/> ou largura menor que <see cref="LarguraDoLayoutAlto"/>.</summary>
    /// <param name="largura">A largura da janela, em pixels lógicos.</param>
    /// <param name="altura">A altura da janela, em pixels lógicos.</param>
    public static bool UsaLayoutCompacto(double largura, double altura) => altura < AlturaDaFotoReduzida || largura < LarguraDoLayoutAlto;

    /// <summary>
    /// Ajusta o cabeçalho ao tamanho da janela. No layout compacto (<see cref="UsaLayoutCompacto"/>: janela baixa ou estreita): a foto encolhe (200 para 120 px), o nome fica em no máximo 2 linhas
    /// com reticências, ID e SKU e EAN e unidade vão dois por linha e cada valor ocupa uma linha só (a dica traz o texto inteiro), de modo que o cabeçalho tem altura
    /// limitada e a descrição, a única que rola, sempre sobra ao menos 80 px. Em janela alta tudo quebra de linha, como antes.
    /// </summary>
    private void AjustarAoTamanho(double largura, double altura)
    {
        var baixa = UsaLayoutCompacto(largura, altura);
        FotoDoProdutoNaJanela.Classes.Set("foto-reduzida", baixa);

        NomeDoProdutoNaJanela.MaxLines = baixa ? 2 : 0;
        NomeDoProdutoNaJanela.TextTrimming = baixa ? TextTrimming.CharacterEllipsis : TextTrimming.None;

        // Posição de cada campo: janela alta, um por linha; janela baixa, ID e SKU, EAN e unidade lado a lado, e seção, preço e estoque inteiros.
        (DockPanel Celula, TextBlock Rotulo, TextBlock Valor, int LinhaAlta, int LinhaBaixa, int ColunaBaixa, int LarguraBaixa)[] campos =
        [
            (CelulaDoId, RotuloDoId, IdDoProdutoNaJanela, 0, 0, 0, 1),
            (CelulaDoSku, RotuloDoSku, SkuDoProdutoNaJanela, 1, 0, 1, 1),
            (CelulaDoEan, RotuloDoEan, EanDoProdutoNaJanela, 2, 1, 0, 1),
            (CelulaDaUnidade, RotuloDaUnidade, UnidadeDoProdutoNaJanela, 3, 1, 1, 1),
            (CelulaDaSecao, RotuloDaSecao, SecaoDoProdutoNaJanela, 4, 2, 0, 2),
            (CelulaDaTabela, RotuloDaTabela, TabelaDoProdutoNaJanela, 5, 3, 0, 2),
            (CelulaDoEstoque, RotuloDoEstoque, EstoqueDoProdutoNaJanela, 6, 4, 0, 2),
        ];
        foreach (var (celula, rotulo, valor, linhaAlta, linhaBaixa, colunaBaixa, larguraBaixa) in campos)
        {
            Grid.SetRow(celula, baixa ? linhaBaixa : linhaAlta);
            Grid.SetColumn(celula, baixa ? colunaBaixa : 0);
            Grid.SetColumnSpan(celula, baixa ? larguraBaixa : 2);
            rotulo.Width = baixa ? double.NaN : LarguraDoRotuloNaJanelaAlta;
            rotulo.Margin = baixa ? new Thickness(0, 0, 6, 0) : default;
            valor.TextWrapping = baixa ? TextWrapping.NoWrap : TextWrapping.Wrap;
            valor.TextTrimming = baixa ? TextTrimming.CharacterEllipsis : TextTrimming.None;
            foreach (var texto in new[] { rotulo, valor })
            {
                if (baixa)
                {
                    texto.FontSize = FonteDosCamposNaJanelaBaixa;
                }
                else
                {
                    texto.ClearValue(TextBlock.FontSizeProperty);
                }
            }
        }

        RotuloDoEan.Text = baixa ? "EAN" : "Cód. barras";
        CamposDasInformacoesDoProduto.ColumnSpacing = baixa ? 12 : 0;
        CamposDasInformacoesDoProduto.RowSpacing = baixa ? 1 : 0;
    }
}
