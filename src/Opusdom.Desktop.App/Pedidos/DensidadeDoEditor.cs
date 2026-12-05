namespace Opusdom.Desktop.App.Pedidos;

/// <summary>
/// A densidade do editor do pedido (A13), escolhida pelo tamanho da área do editor em pixels lógicos (a janela já vem dividida pela escala do Windows).
/// Os limites são medidos na área do editor, que é menor que a janela: ela perde a navegação lateral (89 px de largura) e o cabeçalho e o rodapé (126 px de altura).
/// Assim 1100 x 720 e 1280 x 720 abrem na densidade padrão, 1440 x 900 na ampla, e 1093 x 614 (125 % num 1366 x 768), 911 x 512 (150 %) e 800 x 480 na compacta.
/// </summary>
public enum DensidadeDoEditor
{
    /// <summary>O que existia antes da A13.</summary>
    Padrao,

    /// <summary>Menos margens e espaços, rótulos menores, botões da barra só com ícone.</summary>
    Compacta,

    /// <summary>Mais espaço entre os blocos e campos mais largos.</summary>
    Ampla,
}

/// <summary>Os limites e a escolha da densidade, com histerese para a classe não piscar na borda.</summary>
public static class DensidadesDoEditor
{
    /// <summary>Abaixo desta altura da área do editor a densidade é compacta (janela de 640 px de altura menos 126 de cabeçalho e rodapé).</summary>
    public const double AlturaDaCompacta = 515;

    /// <summary>Abaixo desta largura da área do editor a densidade é compacta (janela de 1000 px de largura menos 89 da navegação).</summary>
    public const double LarguraDaCompacta = 910;

    /// <summary>Desta altura da área do editor para cima (e da largura abaixo) a densidade é ampla (janela de 800 px de altura menos 126).</summary>
    public const double AlturaDaAmpla = 675;

    /// <summary>Desta largura da área do editor para cima (e da altura acima) a densidade é ampla (janela de 1300 px de largura menos 89).</summary>
    public const double LarguraDaAmpla = 1210;

    /// <summary>A folga de histerese: quem está numa densidade só sai dela depois de passar do limite por esta margem.</summary>
    public const double Histerese = 16;

    /// <summary>A densidade para o tamanho da área do editor, dada a que está aplicada hoje.</summary>
    /// <param name="largura">A largura da área do editor.</param>
    /// <param name="altura">A altura da área do editor.</param>
    /// <param name="atual">A densidade aplicada agora.</param>
    /// <returns>A densidade a aplicar.</returns>
    public static DensidadeDoEditor Para(double largura, double altura, DensidadeDoEditor atual)
    {
        if (atual == DensidadeDoEditor.Compacta && (altura < AlturaDaCompacta + Histerese || largura < LarguraDaCompacta + Histerese))
        {
            return DensidadeDoEditor.Compacta;
        }

        if (atual == DensidadeDoEditor.Ampla && altura >= AlturaDaAmpla - Histerese && largura >= LarguraDaAmpla - Histerese)
        {
            return DensidadeDoEditor.Ampla;
        }

        if (altura < AlturaDaCompacta || largura < LarguraDaCompacta)
        {
            return DensidadeDoEditor.Compacta;
        }

        return altura >= AlturaDaAmpla && largura >= LarguraDaAmpla ? DensidadeDoEditor.Ampla : DensidadeDoEditor.Padrao;
    }
}
