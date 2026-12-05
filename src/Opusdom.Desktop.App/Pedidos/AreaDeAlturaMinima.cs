using System;
using System.Collections.Generic;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;

namespace Opusdom.Desktop.App.Pedidos;

/// <summary>
/// Um conteúdo que enche a altura que sobrar, mas nunca fica menor que a sua altura mínima. Vai dentro de um <see cref="ScrollViewer"/> de último recurso (A13): o
/// <see cref="ScrollViewer"/> mede o filho com altura infinita, o que faria uma lista com rolagem própria crescer até o último item. Aqui o filho é medido com a
/// altura mínima e depois organizado com a altura inteira da área visível; só abaixo da mínima aparece a barra de rolagem.
/// A altura mínima é <see cref="AlturaMinima"/> e, quando o filho é uma <see cref="Grid"/>, também o que a grade exige: a soma das linhas <c>Auto</c> (medidas agora)
/// com, nas linhas <c>*</c>, o maior entre o <see cref="RowDefinition.MinHeight"/> e o que o conteúdo da linha exige. O conteúdo exige: a altura mínima dos controles
/// (a tabela de itens, ao menos uma linha), o conteúdo da aba aberta de um <see cref="TabControl"/> mais o cabeçalho das abas, e o cartão inteiro de uma sub-aba, para
/// que, faltando altura, só a rolagem do corpo do editor apareça (e não uma por aba).
/// </summary>
public sealed class AreaDeAlturaMinima : Decorator
{
    /// <summary>A altura mínima do conteúdo, em pixels lógicos.</summary>
    public static readonly StyledProperty<double> AlturaMinimaProperty =
        AvaloniaProperty.Register<AreaDeAlturaMinima, double>(nameof(AlturaMinima));

    /// <summary>O espaço que cada <see cref="TabControl"/> gastou fora do conteúdo (cabeçalho das abas) na última medição; muda depois da primeira organização.</summary>
    private readonly Dictionary<TabControl, double> _sobrasUsadas = [];

    /// <summary>
    /// A altura do cartão de cada sub-aba na última medição. O cartão mora dentro de um <see cref="ScrollViewer"/>, que não avisa quem está acima quando o conteúdo
    /// muda de altura (os campos que aparecem e somem, o texto que quebra); por isso a altura dele se confere a cada organização.
    /// </summary>
    private readonly Dictionary<Control, double> _naturaisUsados = [];

    /// <summary>A folga somada à altura do cartão de uma sub-aba, em pixels lógicos.</summary>
    private const double FolgaDoCartao = 12;

    static AreaDeAlturaMinima()
    {
        AffectsMeasure<AreaDeAlturaMinima>(AlturaMinimaProperty);
    }

    /// <summary>Cria a área.</summary>
    public AreaDeAlturaMinima()
    {
        LayoutUpdated += (_, _) => ConferirSobras();

        // Trocar de aba não muda o tamanho do <see cref="TabControl"/> (ele enche a linha), então a mudança não chega até aqui sozinha: o que a aba nova exige se mede de novo.
        AddHandler(SelectingItemsControl.SelectionChangedEvent, (_, _) => InvalidateMeasure());
    }

    /// <summary>A altura mínima fixa do conteúdo, em pixels lógicos.</summary>
    public double AlturaMinima
    {
        get => GetValue(AlturaMinimaProperty);
        set => SetValue(AlturaMinimaProperty, value);
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is null)
        {
            return default;
        }

        _sobrasUsadas.Clear();
        _naturaisUsados.Clear();
        var minima = Math.Max(AlturaMinima, Child is Grid grade ? ExigenciaDaGrade(grade, availableSize.Width) : 0);
        var altura = double.IsInfinity(availableSize.Height) ? minima : Math.Max(availableSize.Height, minima);
        Child.Measure(new Size(availableSize.Width, altura));

        return new Size(Child.DesiredSize.Width, Math.Max(minima, Child.DesiredSize.Height));
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        Child?.Arrange(new Rect(finalSize));

        return finalSize;
    }

    /// <summary>O cabeçalho de um <see cref="TabControl"/> só se conhece depois de organizado: se mudou desde a medição, mede de novo.</summary>
    private void ConferirSobras()
    {
        if (_sobrasUsadas.Any(par => Math.Abs(SobraDasAbas(par.Key) - par.Value) > 0.5) || _naturaisUsados.Any(par => par.Key.IsMeasureValid && Math.Abs(par.Key.DesiredSize.Height - par.Value) > 0.5))
        {
            InvalidateMeasure();
        }
    }

    private static double SobraDasAbas(TabControl abas)
    {
        var area = abas.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault(apresentador => apresentador.Name == "PART_SelectedContentHost");
        if (area is null || abas.Bounds.Height <= 0)
        {
            return 40;
        }

        return Math.Max(0, abas.Bounds.Height - area.Bounds.Height);
    }

    private double Exigencia(Control controle, double larguraDisponivel)
    {
        // A margem lateral e a do contêiner comem largura: o texto que quebra em menos linhas aqui quebraria em mais na tela.
        var largura = Math.Max(0, larguraDisponivel - controle.Margin.Left - controle.Margin.Right);
        var proprio = controle switch
        {
            Grid grade => ExigenciaDaGrade(grade, largura),
            TabControl abas => ExigenciaDasAbas(abas, largura),
            ScrollViewer { Name: { } nome, Content: Control conteudo } when nome.StartsWith("RolagemDaAba", StringComparison.Ordinal) => AlturaDoCartao(conteudo, largura),
            Border borda => ExigenciaDaBorda(borda, largura),
            _ => 0,
        };

        return Math.Max(controle.MinHeight, proprio) + controle.Margin.Top + controle.Margin.Bottom;
    }

    private double ExigenciaDaBorda(Border borda, double largura)
    {
        var vertical = borda.Padding.Top + borda.Padding.Bottom + borda.BorderThickness.Top + borda.BorderThickness.Bottom;
        var horizontal = borda.Padding.Left + borda.Padding.Right + borda.BorderThickness.Left + borda.BorderThickness.Right;

        return vertical + (borda.Child is Control filho && filho.IsVisible ? Exigencia(filho, Math.Max(0, largura - horizontal)) : 0);
    }

    private double ExigenciaDasAbas(TabControl abas, double largura)
    {
        var sobra = SobraDasAbas(abas);
        _sobrasUsadas[abas] = sobra;

        // Uma folga de 2 px: o arredondamento do layout para pixels do dispositivo soma até 1 px por nível, e um pixel a mais não pode abrir uma barra.
        var lateral = abas.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault(apresentador => apresentador.Name == "PART_SelectedContentHost") is { } area && abas.Bounds.Width > 0
            ? Math.Max(0, abas.Bounds.Width - area.Bounds.Width)
            : 0;

        return abas.SelectedItem is TabItem { Content: Control conteudo } ? sobra + Exigencia(conteudo, largura - lateral) + 2 : sobra;
    }

    /// <summary>A altura do cartão como a rolagem da sub-aba o mediu na última organização; só quando ele ainda não foi medido, mede aqui.</summary>
    private double AlturaDoCartao(Control conteudo, double largura)
    {
        var altura = conteudo.IsMeasureValid && conteudo.DesiredSize.Height > 0 ? conteudo.DesiredSize.Height : AlturaNatural(conteudo, largura);
        _naturaisUsados[conteudo] = altura;

        // A barra de rolagem da sub-aba, quando aparece, tira largura do cartão e o texto que quebra ganha uma linha; sem folga ela se segura (com a barra, o cartão
        // passa de 1 px da altura que sobrou; sem a barra, cabe). Com a folga o cartão cabe nos dois casos e a barra some.
        return altura + FolgaDoCartao;
    }

    private static double AlturaNatural(Control conteudo, double largura)
    {
        conteudo.Measure(new Size(largura, double.PositiveInfinity));

        return conteudo.DesiredSize.Height;
    }

    private double ExigenciaDaGrade(Grid grade, double largura)
    {
        var total = 0d;
        for (var linha = 0; linha < grade.RowDefinitions.Count; linha++)
        {
            var definicao = grade.RowDefinitions[linha];
            var indice = linha;
            var filhos = grade.Children.OfType<Control>().Where(filho => Grid.GetRow(filho) == indice && Grid.GetRowSpan(filho) == 1 && filho.IsVisible).ToList();
            if (definicao.Height.IsAbsolute)
            {
                total += definicao.Height.Value;
            }
            else if (definicao.Height.IsAuto)
            {
                total += filhos.Select(filho => AlturaNatural(filho, largura)).DefaultIfEmpty(0).Max();
            }
            else
            {
                total += Math.Max(definicao.MinHeight, filhos.Select(filho => Exigencia(filho, largura)).DefaultIfEmpty(0).Max());
            }
        }

        return total;
    }
}
