using System;
using System.Linq;

using Avalonia;
using Avalonia.Controls;

namespace Opusdom.Desktop.App.Pedidos;

/// <summary>
/// Um conteúdo que enche a altura que sobrar, mas nunca fica menor que a sua altura mínima. Vai dentro de um <see cref="ScrollViewer"/> de último recurso (A13): o
/// <see cref="ScrollViewer"/> mede o filho com altura infinita, o que faria uma lista com rolagem própria crescer até o último item. Aqui o filho é medido com a
/// altura mínima e depois organizado com a altura inteira da área visível; só abaixo da mínima aparece a barra de rolagem.
/// A altura mínima é <see cref="AlturaMinima"/> e, quando o filho é uma <see cref="Grid"/>, também a soma das linhas <c>Auto</c> (medidas agora) com a
/// <see cref="RowDefinition.MinHeight"/> das linhas <c>*</c>: assim as faixas de aviso, que mudam de altura, não comem o espaço mínimo das abas.
/// </summary>
public sealed class AreaDeAlturaMinima : Decorator
{
    /// <summary>A altura mínima do conteúdo, em pixels lógicos.</summary>
    public static readonly StyledProperty<double> AlturaMinimaProperty =
        AvaloniaProperty.Register<AreaDeAlturaMinima, double>(nameof(AlturaMinima));

    static AreaDeAlturaMinima()
    {
        AffectsMeasure<AreaDeAlturaMinima>(AlturaMinimaProperty);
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

        var minima = Math.Max(AlturaMinima, Child is Grid grade ? AlturaMinimaDaGrade(grade, availableSize.Width) : 0);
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

    private static double AlturaMinimaDaGrade(Grid grade, double largura)
    {
        var total = 0d;
        for (var linha = 0; linha < grade.RowDefinitions.Count; linha++)
        {
            var definicao = grade.RowDefinitions[linha];
            if (definicao.Height.IsAbsolute)
            {
                total += definicao.Height.Value;
            }
            else if (definicao.Height.IsAuto)
            {
                var indice = linha;
                total += grade.Children.OfType<Control>().Where(filho => Grid.GetRow(filho) == indice && filho.IsVisible).Select(filho =>
                {
                    filho.Measure(new Size(largura, double.PositiveInfinity));

                    return filho.DesiredSize.Height;
                }).DefaultIfEmpty(0).Max();
            }
            else
            {
                total += definicao.MinHeight;
            }
        }

        return total;
    }
}
