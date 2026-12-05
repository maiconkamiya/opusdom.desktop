using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;
using Avalonia.Styling;

using Opusdom.Desktop.App.Tema;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

public sealed class TemaTestes
{
    private static readonly string[] NomesDosIcones = ["Icone.Sair", "Icone.Aviso", "Icone.Servidor", "Icone.Voltar", "Icone.Clientes", "Icone.Produtos", "Icone.Sincronizar", "Icone.Busca", "Icone.Pedidos", "Icone.Adicionar", "Icone.Excluir", "Icone.Confirmar", "Icone.Reabrir", "Icone.Enviar", "Icone.Baixar", "Icone.Informacoes"];

    private static object? Recurso(string chave)
    {
        Assert.True(Application.Current!.TryGetResource(chave, ThemeVariant.Light, out var valor), $"Recurso {chave} não encontrado.");

        return valor;
    }

    private static string PastaDoApp()
    {
        var diretorio = new DirectoryInfo(AppContext.BaseDirectory);
        while (diretorio is not null)
        {
            var candidata = Path.Combine(diretorio.FullName, "src", "Opusdom.Desktop.App");
            if (Directory.Exists(candidata))
            {
                return candidata;
            }

            diretorio = diretorio.Parent;
        }

        throw new InvalidOperationException("Não achei src/Opusdom.Desktop.App acima de " + AppContext.BaseDirectory);
    }

    [Fact]
    public async Task Tokens_da_marca_no_xaml_batem_com_os_do_codigo()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            Assert.Equal(CoresDaMarca.Primaria, ((ISolidColorBrush)Recurso("Marca.Primaria")!).Color);
            Assert.Equal(CoresDaMarca.Superficie, ((ISolidColorBrush)Recurso("Marca.Superficie")!).Color);
            Assert.Equal(CoresDaMarca.TextoSecundario, ((ISolidColorBrush)Recurso("Marca.TextoSecundario")!).Color);
            Assert.Equal(CoresDaMarca.Borda, ((ISolidColorBrush)Recurso("Marca.Borda")!).Color);
            Assert.Equal(CoresDaMarca.Branco, ((ISolidColorBrush)Recurso("Marca.Branco")!).Color);
            Assert.Equal(Color.Parse("#142D4E"), CoresDaMarca.Primaria);
            Assert.Equal(Color.Parse("#F5F7FA"), CoresDaMarca.Superficie);
            Assert.Equal(Color.Parse("#536174"), CoresDaMarca.TextoSecundario);
            Assert.Equal(Color.Parse("#D8E0EA"), CoresDaMarca.Borda);
        });
    }

    [Fact]
    public async Task Fonte_da_marca_comeca_por_open_sans_e_o_destaque_do_tema_e_a_cor_primaria()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            var familia = Assert.IsType<FontFamily>(Recurso("Marca.Fonte"));
            Assert.Equal(["Open Sans", "Segoe UI", "Arial"], familia.FamilyNames.ToArray());
            Assert.Contains("avares://OpusDomDesktop/Recursos/Fontes#Open Sans", familia.ToString(), StringComparison.Ordinal);
            Assert.Equal(Color.Parse("#142D4E"), (Color)Recurso("SystemAccentColor")!);
        });
    }

    [Fact]
    public async Task Os_icones_existem_como_geometria_de_traco_unico()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            foreach (var nome in NomesDosIcones)
            {
                Assert.IsAssignableFrom<Geometry>(Recurso(nome));
            }
        });
    }

    [Fact]
    public void O_tema_nao_usa_gradiente_nem_sombra()
    {
        var arquivos = Directory.EnumerateFiles(PastaDoApp(), "*.axaml", SearchOption.AllDirectories).ToList();
        Assert.NotEmpty(arquivos);

        foreach (var arquivo in arquivos)
        {
            var texto = File.ReadAllText(arquivo);
            Assert.DoesNotContain("LinearGradientBrush", texto, StringComparison.Ordinal);
            Assert.DoesNotContain("RadialGradientBrush", texto, StringComparison.Ordinal);
            Assert.DoesNotContain("BoxShadow", texto, StringComparison.Ordinal);
            Assert.DoesNotContain("DropShadow", texto, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Nenhum_texto_do_app_usa_travessao_nem_o_slogan()
    {
        var arquivos = Directory.EnumerateFiles(PastaDoApp(), "*.*", SearchOption.AllDirectories)
            .Where(arquivo => arquivo.EndsWith(".axaml", StringComparison.Ordinal) || arquivo.EndsWith(".cs", StringComparison.Ordinal))
            .Where(arquivo => !arquivo.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !arquivo.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(arquivos);

        foreach (var arquivo in arquivos)
        {
            var texto = File.ReadAllText(arquivo);
            Assert.False(texto.Contains('—', StringComparison.Ordinal), $"Travessão (U+2014) em {arquivo}");
            Assert.False(texto.Contains('–', StringComparison.Ordinal), $"Travessão (U+2013) em {arquivo}");
            Assert.DoesNotContain("Clareza para gerir", texto, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A fonte da marca resolve para os arquivos embarcados (A13): regular, semi-negrito e negrito saem da Open Sans do assembly, sem simulação de negrito e sem cair na
    /// fonte de reserva. É isso que faz o Linux dos testes e o Windows medirem o texto com a mesma métrica.
    /// </summary>
    [Theory]
    [InlineData(400, FontWeight.Normal)]
    [InlineData(600, FontWeight.DemiBold)]
    [InlineData(700, FontWeight.Bold)]
    public async Task A_fonte_da_marca_resolve_para_a_open_sans_embarcada_em_cada_peso(int peso, FontWeight esperado)
    {
        await SessaoDeInterface.Rodar(() =>
        {
            var familia = (FontFamily)Recurso("Marca.Fonte")!;
            Assert.True(FontManager.Current.TryGetGlyphTypeface(new Typeface(familia, FontStyle.Normal, (FontWeight)peso), out var glifos));
            Assert.StartsWith("Open Sans", glifos!.FamilyName, StringComparison.Ordinal);
            Assert.Equal(esperado, glifos.Weight);
            Assert.Equal(FontStyle.Normal, glifos.Style);
            Assert.Equal(FontSimulations.None, glifos.FontSimulations);
        });
    }

    [Fact]
    public async Task O_texto_medido_com_a_fonte_da_marca_tem_a_largura_da_open_sans()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            var familia = (FontFamily)Recurso("Marca.Fonte")!;
            var layout = new TextLayout("Pedido de venda para a Loja Demonstração", new Typeface(familia), 13, Brushes.Black);
            // Medido com a Open Sans embarcada: uma fonte de reserva (Segoe UI, Arial, DejaVu) daria outra largura.
            Assert.InRange(layout.Width, LarguraEsperadaDaOpenSans - 1, LarguraEsperadaDaOpenSans + 1);
        });
    }

    private const double LarguraEsperadaDaOpenSans = 263.8;

    /// <summary>Os arquivos estão dentro do assembly (recurso do Avalonia), então o instalador publicado não depende da fonte instalada no Windows.</summary>
    [Fact]
    public async Task Os_arquivos_da_open_sans_estao_dentro_do_assembly()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            foreach (var arquivo in new[] { "OpenSans-Regular.ttf", "OpenSans-SemiBold.ttf", "OpenSans-Bold.ttf", "OFL.txt" })
            {
                Assert.True(AssetLoader.Exists(new Uri($"avares://OpusDomDesktop/Recursos/Fontes/{arquivo}")), arquivo);
            }
        });
    }

    [Fact]
    public void A_licenca_da_fonte_acompanha_os_arquivos_embarcados()
    {
        var pasta = Path.Combine(PastaDoApp(), "Recursos", "Fontes");
        foreach (var arquivo in new[] { "OpenSans-Regular.ttf", "OpenSans-SemiBold.ttf", "OpenSans-Bold.ttf", "OFL.txt" })
        {
            Assert.True(File.Exists(Path.Combine(pasta, arquivo)), arquivo);
        }

        Assert.Contains("SIL Open Font License, Version 1.1", File.ReadAllText(Path.Combine(pasta, "OFL.txt")), StringComparison.Ordinal);
    }
}
