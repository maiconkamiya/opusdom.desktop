using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

using Opusdom.Desktop.App.Tema;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

public sealed class TemaTestes
{
    private static readonly string[] NomesDosIcones = ["Icone.Sair", "Icone.Aviso", "Icone.Servidor", "Icone.Voltar", "Icone.Clientes", "Icone.Produtos", "Icone.Sincronizar", "Icone.Busca", "Icone.Pedidos", "Icone.Adicionar", "Icone.Excluir", "Icone.Confirmar", "Icone.Reabrir", "Icone.Enviar", "Icone.Baixar"];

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
}
