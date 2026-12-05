using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

using Opusdom.Desktop.App.Views;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>O ícone do produto (<c>Recursos/icone.ico</c>, gerado por <c>tools/gerar-icone.mjs</c>): contêiner ICO válido, embutido no app e usado pelas janelas.</summary>
public sealed class IconeDoProdutoTestes
{
    private const string CaminhoDoRecurso = "avares://OpusDomDesktop/Recursos/icone.ico";

    private static readonly int[] TamanhosEsperados = [16, 24, 32, 48, 64, 128, 256];

    private static readonly byte[] AssinaturaPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static string CaminhoDoIcone()
    {
        var diretorio = new DirectoryInfo(AppContext.BaseDirectory);
        while (diretorio is not null)
        {
            var candidato = Path.Combine(diretorio.FullName, "src", "Opusdom.Desktop.App", "Recursos", "icone.ico");
            if (File.Exists(candidato))
            {
                return candidato;
            }

            diretorio = diretorio.Parent;
        }

        throw new FileNotFoundException("Não achei src/Opusdom.Desktop.App/Recursos/icone.ico acima de " + AppContext.BaseDirectory);
    }

    private static List<(int Largura, int Altura, int Planos, int Bits, byte[] Png)> Entradas(byte[] ico)
    {
        Assert.Equal(0, BitConverter.ToUInt16(ico, 0));
        Assert.Equal(1, BitConverter.ToUInt16(ico, 2));
        var quantidade = BitConverter.ToUInt16(ico, 4);
        var entradas = new List<(int, int, int, int, byte[])>();
        for (var indice = 0; indice < quantidade; indice++)
        {
            var baseDaEntrada = 6 + (indice * 16);
            var largura = ico[baseDaEntrada] == 0 ? 256 : ico[baseDaEntrada];
            var altura = ico[baseDaEntrada + 1] == 0 ? 256 : ico[baseDaEntrada + 1];
            var planos = BitConverter.ToUInt16(ico, baseDaEntrada + 4);
            var bits = BitConverter.ToUInt16(ico, baseDaEntrada + 6);
            var bytes = (int)BitConverter.ToUInt32(ico, baseDaEntrada + 8);
            var deslocamento = (int)BitConverter.ToUInt32(ico, baseDaEntrada + 12);
            entradas.Add((largura, altura, planos, bits, ico[deslocamento..(deslocamento + bytes)]));
        }

        return entradas;
    }

    [Fact]
    public void O_icone_tem_sete_entradas_de_16_a_256_px_em_32_bits_todas_em_png()
    {
        var entradas = Entradas(File.ReadAllBytes(CaminhoDoIcone()));

        Assert.Equal(TamanhosEsperados, entradas.Select(entrada => entrada.Largura));
        Assert.Equal(TamanhosEsperados, entradas.Select(entrada => entrada.Altura));
        Assert.All(entradas, entrada => Assert.Equal((1, 32), (entrada.Planos, entrada.Bits)));
        Assert.All(entradas, entrada => Assert.Equal(AssinaturaPng, entrada.Png[..8]));
    }

    [Fact]
    public async Task O_icone_esta_embutido_no_app_e_e_o_mesmo_arquivo_versionado()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            var uri = new Uri(CaminhoDoRecurso);

            Assert.True(AssetLoader.Exists(uri), "o ícone não está embutido como recurso do app (AvaloniaResource)");
            using var fluxo = AssetLoader.Open(uri);
            using var memoria = new MemoryStream();
            fluxo.CopyTo(memoria);
            Assert.Equal(File.ReadAllBytes(CaminhoDoIcone()), memoria.ToArray());
        });
    }

    [Fact]
    public async Task A_janela_principal_e_o_sobre_levam_o_icone_do_produto()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            using var ambiente = new AmbienteDeApp();

            var principal = ambiente.Abrir();
            Assert.NotNull(principal.Icon);

            var sobre = new JanelaSobre();
            sobre.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(sobre.Icon);
            Assert.Equal("Fonte Open Sans, licença SIL OFL 1.1", sobre.Achar<Avalonia.Controls.TextBlock>("LicencaDaFonteDoProduto").Text);

            sobre.Close();
            principal.Close();
        });
    }
}
