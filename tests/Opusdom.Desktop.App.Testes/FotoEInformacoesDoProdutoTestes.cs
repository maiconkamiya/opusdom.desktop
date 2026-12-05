using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.Servicos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>
/// A17 na tela: a foto do produto (o quadrado com a inicial enquanto não há foto, a foto assim que ela chega) na tabela de itens, na lista da aba Produto e na pesquisa de
/// produto; o botão "Informações" e o F3; e a janela "Informações do produto" (descrição, preço de tabela, estoque só online, sem o preço mínimo, Tab e Esc).
/// </summary>
public sealed class FotoEInformacoesDoProdutoTestes
{
    private const string UrlDoCafe = "https://cdn.demonstracao.test/fotos/cafe-500.png";
    private const string Descricao = "Café torrado e moído na hora.\nEmbalagem a vácuo de 500 g.\nConservar em local seco e arejado.";

    /// <summary>Um PNG de verdade (200 x 200), gerado pelo próprio Avalonia: a decodificação na largura da lista é a real.</summary>
    internal static byte[] Png(Color cor, int lado = 200) => Png(cor, lado, lado);

    /// <summary>Um PNG de verdade, de uma cor só, com a largura e a altura pedidas (a foto larga 4:1 e a alta 1:3 dos testes de proporção).</summary>
    internal static byte[] Png(Color cor, int largura, int altura)
    {
        using var bitmap = new WriteableBitmap(new PixelSize(largura, altura), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var quadro = bitmap.Lock())
        {
            var pixels = new int[largura * altura];
            Array.Fill(pixels, unchecked((int)cor.ToUInt32()));
            Marshal.Copy(pixels, 0, quadro.Address, pixels.Length);
        }

        using var fluxo = new MemoryStream();
        bitmap.Save(fluxo, PngBitmapEncoderOptions.Default);

        return fluxo.ToArray();
    }

    internal static HttpResponseMessage RespostaDeImagem(byte[] bytes)
    {
        var resposta = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        resposta.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");

        return resposta;
    }

    /// <summary>O CDN das fotos responde com um PNG para qualquer endereço (sem isto, o CDN está fora do ar e fica o quadrado com a inicial).</summary>
    private static void LigarOCdn(AmbienteDeApp ambiente)
    {
        var png = Png(Color.FromRgb(20, 45, 78));
        ambiente.RespostaDasImagens = (_, _) => Task.FromResult(RespostaDeImagem(png));
    }

    /// <summary>Grava no cadastro local o que a sincronização nova trará do servidor: foto, descrição e seção do produto.</summary>
    internal static void CadastrarFotoEDescricao(AmbienteDeApp ambiente, long produtoId, string? url = UrlDoCafe, string? descricao = Descricao, string? secao = "Mercearia")
    {
        using var conexao = ambiente.Nucleo.Banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "UPDATE produtos SET imagem_url = $url, descricao = $descricao, secao_nome = $secao WHERE id = $id;";
        comando.Parameters.AddWithValue("$url", (object?)url ?? DBNull.Value);
        comando.Parameters.AddWithValue("$descricao", (object?)descricao ?? DBNull.Value);
        comando.Parameters.AddWithValue("$secao", (object?)secao ?? DBNull.Value);
        comando.Parameters.AddWithValue("$id", produtoId);
        Assert.Equal(1, comando.ExecuteNonQuery());
    }

    private static async Task<(JanelaPrincipal Janela, EditorDoPedidoViewModel Editor, ListBox Tabela)> AbrirItensAsync(AmbienteDeApp ambiente, bool comFoto)
    {
        var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
        CadastrarFotoEDescricao(ambiente, 1, comFoto ? UrlDoCafe : null);
        var pedido = PedidosTestes.GravarPedidoValido(
            ambiente,
            p => p with { Itens = [new ItemDoPedidoLocal(1, "Café Torrado 500 g", "UN", 2m, 100m, 0m), new ItemDoPedidoLocal(2, "Açúcar Cristal 1 kg", "UN", 1m, 7.9m, 0m)] });
        var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
        PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);

        return (janela, editor, janela.Achar<ListBox>("TabelaDeItensDoPedido"));
    }

    private static async Task<(JanelaPrincipal Janela, EditorDoPedidoViewModel Editor, ListBox Lista)> AbrirProdutoAsync(AmbienteDeApp ambiente)
    {
        var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
        CadastrarFotoEDescricao(ambiente, 1);
        var pedido = PedidosTestes.GravarPedidoValido(ambiente);
        var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
        PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaProduto);
        await editor.AguardarAsync();
        await editor.AguardarBuscaDaAbaProdutoAsync();
        AuxiliarDeInterface.Assentar();

        return (janela, editor, janela.Achar<ListBox>("ListaDeProdutosDaAba"));
    }

    private static ListBoxItem Linha(ListBox lista, int indice) =>
        (ListBoxItem)(lista.ContainerFromIndex(indice) ?? throw new InvalidOperationException($"A linha {indice} não foi desenhada."));

    private static FotoDoProdutoView FotoDaLinha(Control linha, string nome) =>
        linha.GetVisualDescendants().OfType<FotoDoProdutoView>().First(foto => foto.Name == nome);

    private static string InicialDe(FotoDoProdutoView foto) => foto.GetVisualDescendants().OfType<TextBlock>().First(texto => texto.Name == "InicialDaFoto").Text ?? string.Empty;

    private static bool InicialVisivel(FotoDoProdutoView foto) => foto.GetVisualDescendants().OfType<TextBlock>().First(texto => texto.Name == "InicialDaFoto").IsEffectivelyVisible;

    private static bool ImagemVisivel(FotoDoProdutoView foto) => foto.GetVisualDescendants().OfType<Image>().First(imagem => imagem.Name == "ImagemDaFoto").IsEffectivelyVisible;

    private static void Tecla(Window janela, PhysicalKey tecla)
    {
        janela.KeyPressQwerty(tecla, RawInputModifiers.None);
        AuxiliarDeInterface.Assentar();
    }

    private static IInputElement? Focado(Window janela) => TopLevel.GetTopLevel(janela)!.FocusManager!.GetFocusedElement();

    // ---- a foto na tabela de itens, na lista da aba Produto e na pesquisa ----

    [Fact]
    public async Task Sem_foto_e_sem_internet_a_tabela_de_itens_mostra_o_quadrado_com_a_inicial_e_nada_trava()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, tabela) = await AbrirItensAsync(ambiente, comFoto: true);

            var foto = FotoDaLinha(Linha(tabela, 0), "FotoDoItem");
            await editor.Itens[0].Foto.CarregarAsync();
            AuxiliarDeInterface.Assentar();

            Assert.Equal("C", InicialDe(foto));
            Assert.True(InicialVisivel(foto));
            Assert.False(ImagemVisivel(foto));
            Assert.Null(editor.Itens[0].Foto.Imagem);
            Assert.Equal("Sem foto", editor.Itens[0].Foto.NomeAcessivel);
            Assert.NotEmpty(ambiente.CdnDasFotos.Requisicoes);

            // Sem foto cadastrada, nem tenta baixar: o quadrado com a inicial do açúcar.
            var semFoto = FotoDaLinha(Linha(tabela, 1), "FotoDoItem");
            await editor.Itens[1].Foto.CarregarAsync();
            Assert.Equal("A", InicialDe(semFoto));
            Assert.Single(ambiente.CdnDasFotos.Requisicoes);
            janela.Close();
        });
    }

    [Fact]
    public async Task Com_a_foto_baixada_a_tabela_de_itens_troca_a_inicial_pela_imagem_decodificada_na_largura_da_lista_sem_levar_o_token()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            LigarOCdn(ambiente);
            var (janela, editor, tabela) = await AbrirItensAsync(ambiente, comFoto: true);

            var foto = FotoDaLinha(Linha(tabela, 0), "FotoDoItem");
            await editor.Itens[0].Foto.CarregarAsync();
            AuxiliarDeInterface.Assentar();

            Assert.True(ImagemVisivel(foto));
            Assert.False(InicialVisivel(foto));
            var bitmap = Assert.IsAssignableFrom<Bitmap>(editor.Itens[0].Foto.Imagem);
            Assert.Equal(FotoDoProdutoViewModel.LarguraDaLista, bitmap.PixelSize.Width);
            Assert.Equal("Foto de Café Torrado 500 g", editor.Itens[0].Foto.NomeAcessivel);
            Assert.Equal(40, foto.Bounds.Width);

            var requisicao = Assert.Single(ambiente.CdnDasFotos.Requisicoes);
            Assert.Equal(UrlDoCafe, requisicao.Endereco.AbsoluteUri);
            Assert.False(requisicao.LevouAuthorization);

            // O arquivo ficou no disco: baixar de novo não acontece.
            await editor.Itens[0].Foto.CarregarAsync();
            Assert.Single(ambiente.CdnDasFotos.Requisicoes);
            janela.Close();
        });
    }

    [Fact]
    public async Task A_lista_da_aba_Produto_mostra_a_foto_do_cafe_e_a_inicial_do_acucar()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            LigarOCdn(ambiente);
            var (janela, editor, lista) = await AbrirProdutoAsync(ambiente);

            var cafe = editor.ProdutosDaAba.First(linha => linha.Id == 1);
            var acucar = editor.ProdutosDaAba.First(linha => linha.Id == 2);
            await cafe.Foto.CarregarAsync();
            await acucar.Foto.CarregarAsync();
            AuxiliarDeInterface.Assentar();

            var fotos = lista.GetVisualDescendants().OfType<FotoDoProdutoView>().Where(foto => foto.Name == "FotoDoProdutoNaLista").ToList();
            Assert.Equal(editor.ProdutosDaAba.Count, fotos.Count);
            var fotoDoCafe = fotos.First(foto => ReferenceEquals(foto.DataContext, cafe.Foto));
            var fotoDoAcucar = fotos.First(foto => ReferenceEquals(foto.DataContext, acucar.Foto));
            Assert.True(ImagemVisivel(fotoDoCafe));
            Assert.Equal(FotoDoProdutoViewModel.LarguraDaLista, cafe.Foto.Imagem!.PixelSize.Width);
            Assert.True(InicialVisivel(fotoDoAcucar));
            Assert.Equal("A", InicialDe(fotoDoAcucar));
            janela.Close();
        });
    }

    [Fact]
    public async Task A_pesquisa_de_produto_mostra_a_foto_de_quem_tem_e_a_inicial_de_quem_nao_tem()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            LigarOCdn(ambiente);
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            CadastrarFotoEDescricao(ambiente, 1);
            var servicos = new ServicosDoProduto(ambiente.Cadastros.Catalogo, ambiente.Cadastros.Imagens, ambiente.Cadastros.Estoque);
            var modelo = new PesquisaDeProdutoViewModel(
                texto => BuscaDeProdutosComPreco.Buscar(ambiente.Pedidos, texto, 1, 1, PesquisaEmDialogoViewModel.LimiteDeResultados, servicos),
                string.Empty,
                TimeSpan.Zero);
            var pesquisa = new JanelaDePesquisa(modelo);
            pesquisa.Show();
            await modelo.AguardarBuscaAsync();
            AuxiliarDeInterface.Assentar();

            var linhas = modelo.Resultados.OfType<LinhaDoProdutoDaAba>().ToList();
            foreach (var linha in linhas)
            {
                await linha.Foto.CarregarAsync();
            }

            AuxiliarDeInterface.Assentar();
            var fotos = pesquisa.GetVisualDescendants().OfType<FotoDoProdutoView>().Where(foto => foto.Name == "FotoDoProdutoNaPesquisa").ToList();
            Assert.Equal(linhas.Count, fotos.Count);
            Assert.True(ImagemVisivel(fotos.First(foto => ReferenceEquals(foto.DataContext, linhas.First(linha => linha.Id == 1).Foto))));
            Assert.True(InicialVisivel(fotos.First(foto => ReferenceEquals(foto.DataContext, linhas.First(linha => linha.Id == 3).Foto))));
            pesquisa.Close();
            janela.Close();
        });
    }

    [Fact]
    public async Task O_cache_de_bitmaps_guarda_no_maximo_200_e_devolve_o_mesmo_bitmap_enquanto_ele_esta_la()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            using var pasta = new Opusdom.Desktop.Core.Testes.PastaTemporaria();
            var caminho = Path.Combine(pasta.Caminho, "foto.png");
            File.WriteAllBytes(caminho, Png(Color.FromRgb(200, 100, 0)));
            CacheDeBitmapsDasFotos.Limpar();

            var primeiro = CacheDeBitmapsDasFotos.Obter(caminho, 50);
            Assert.NotNull(primeiro);
            Assert.Same(primeiro, CacheDeBitmapsDasFotos.Obter(caminho, 50));
            for (var largura = 51; largura <= 50 + CacheDeBitmapsDasFotos.Capacidade + 20; largura++)
            {
                Assert.NotNull(CacheDeBitmapsDasFotos.Obter(caminho, largura));
            }

            Assert.True(CacheDeBitmapsDasFotos.Quantidade <= CacheDeBitmapsDasFotos.Capacidade);
            Assert.NotSame(primeiro, CacheDeBitmapsDasFotos.Obter(caminho, 50));
            Assert.Null(CacheDeBitmapsDasFotos.Obter(Path.Combine(pasta.Caminho, "nao-existe.png"), 50));
            CacheDeBitmapsDasFotos.Limpar();

            return Task.CompletedTask;
        });
    }

    // ---- a tabela de itens nos tamanhos de janela ----

    [Fact]
    public async Task Em_cada_tamanho_a_tabela_de_itens_tem_a_foto_e_o_botao_Informacoes_inteiros_dentro_da_largura()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _, editor) = await EditorResponsivoTestes.AbrirAsync(ambiente, EditorResponsivoTestes.Estado.Rascunho);
            var problemas = new System.Collections.Generic.List<string>();

            foreach (var (largura, altura, densidade) in EditorResponsivoTestes.Tamanhos)
            {
                janela.Width = largura;
                janela.Height = altura;
                AuxiliarDeInterface.Assentar();
                AuxiliarDeInterface.Assentar();
                PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaItens);
                AuxiliarDeInterface.Assentar();

                var rotulo = $"{largura}x{altura}";
                var tabela = janela.Achar<ListBox>("TabelaDeItensDoPedido");
                var linha = Linha(tabela, 0);
                var foto = FotoDaLinha(linha, "FotoDoItem");
                var informacoes = linha.GetVisualDescendants().OfType<Button>().First(botao => botao.Name == "BotaoInformacoesDoItem");
                var remover = linha.GetVisualDescendants().OfType<Button>().First(botao => botao.Name == "BotaoRemoverItem");
                var descricao = linha.GetVisualDescendants().OfType<TextBlock>().First(texto => texto.Name == "TextoDaDescricaoDoItem");

                var esperada = densidade == DensidadeDoEditor.Compacta ? 28 : 40;
                if (Math.Abs(foto.Bounds.Width - esperada) > 0.75)
                {
                    problemas.Add($"{rotulo}: a foto tem {foto.Bounds.Width:0.#} px (esperado {esperada}).");
                }

                foreach (var botao in new[] { informacoes, remover })
                {
                    var direita = botao.TranslatePoint(new Point(botao.Bounds.Width, 0), tabela)!.Value.X;
                    if (!botao.IsEffectivelyVisible || direita > tabela.Bounds.Width + 0.75)
                    {
                        problemas.Add($"{rotulo}: o botão '{botao.Name}' passa da borda direita da tabela (borda em {direita:0.#} de {tabela.Bounds.Width:0.#}).");
                    }
                }

                if (descricao.Bounds.Width < 60)
                {
                    problemas.Add($"{rotulo}: a descrição do item ficou com {descricao.Bounds.Width:0.#} px.");
                }

                var noFim = informacoes.TranslatePoint(default, tabela)!.Value.X;
                var removerX = remover.TranslatePoint(default, tabela)!.Value.X;
                if (noFim + informacoes.Bounds.Width > removerX + 0.75)
                {
                    problemas.Add($"{rotulo}: o botão Informações encosta no botão Remover.");
                }
            }

            janela.Close();
            Assert.True(problemas.Count == 0, string.Join(Environment.NewLine, problemas));
        });
    }

    // ---- o botão Informações e o F3 ----

    [Fact]
    public async Task O_botao_Informacoes_da_linha_e_o_F3_com_a_linha_marcada_abrem_as_informacoes_do_produto_da_linha()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, tabela) = await AbrirItensAsync(ambiente, comFoto: false);

            var botao = Linha(tabela, 1).GetVisualDescendants().OfType<Button>().First(candidato => candidato.Name == "BotaoInformacoesDoItem");
            botao.Command!.Execute(botao.CommandParameter);
            await editor.AguardarAsync();
            Assert.Equal(2, Assert.Single(ambiente.Dialogos.InformacoesAbertas).ProdutoId);

            tabela.SelectedIndex = 0;
            Linha(tabela, 0).Focus();
            AuxiliarDeInterface.Assentar();
            Tecla(janela, PhysicalKey.F3);
            await editor.AguardarAsync();

            Assert.Equal(2, ambiente.Dialogos.InformacoesAbertas.Count);
            Assert.Equal(1, ambiente.Dialogos.InformacoesAbertas[1].ProdutoId);
            janela.Close();
        });
    }

    [Fact]
    public async Task Na_aba_Produto_o_botao_da_linha_e_o_F3_abrem_as_informacoes()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, lista) = await AbrirProdutoAsync(ambiente);

            var primeira = Linha(lista, 0);
            var botao = primeira.GetVisualDescendants().OfType<Button>().First(candidato => candidato.Name == "BotaoInformacoesDoProdutoNaLista");
            botao.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await editor.AguardarAsync();
            Assert.Single(ambiente.Dialogos.InformacoesAbertas);
            var idDaPrimeira = ((LinhaDoProdutoDaAba)lista.Items[0]!).Id;
            Assert.Equal(idDaPrimeira, ambiente.Dialogos.InformacoesAbertas[0].ProdutoId);

            lista.SelectedIndex = 1;
            Linha(lista, 1).Focus();
            AuxiliarDeInterface.Assentar();
            Tecla(janela, PhysicalKey.F3);
            await editor.AguardarAsync();

            Assert.Equal(2, ambiente.Dialogos.InformacoesAbertas.Count);
            Assert.Equal(((LinhaDoProdutoDaAba)lista.Items[1]!).Id, ambiente.Dialogos.InformacoesAbertas[1].ProdutoId);
            janela.Close();
        });
    }

    /// <summary>A 4ª rodada no AMD: com o foco no botão "Informações" ou "Remover" da linha da tabela de itens, o F3 não fazia nada (só valia com o foco na linha).</summary>
    [Theory]
    [InlineData("BotaoInformacoesDoItem")]
    [InlineData("BotaoRemoverItem")]
    public async Task Na_tabela_de_itens_o_F3_com_o_foco_num_botao_da_linha_abre_as_informacoes_do_produto_dessa_linha(string nomeDoBotao)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, tabela) = await AbrirItensAsync(ambiente, comFoto: false);

            // O foco no botão da 2ª linha, com a 1ª linha marcada: o F3 vale para a linha do botão, não para a marcada.
            tabela.SelectedIndex = 0;
            var botao = Linha(tabela, 1).GetVisualDescendants().OfType<Button>().First(candidato => candidato.Name == nomeDoBotao);
            Assert.True(botao.Focus());
            AuxiliarDeInterface.Assentar();
            Assert.Same(botao, Focado(janela));
            Tecla(janela, PhysicalKey.F3);
            await editor.AguardarAsync();

            Assert.Equal(2, Assert.Single(ambiente.Dialogos.InformacoesAbertas).ProdutoId);
            Assert.Equal(2, editor.Itens.Count);
            janela.Close();
        });
    }

    [Fact]
    public async Task Na_aba_Produto_o_F3_com_o_foco_no_botao_Informacoes_da_linha_abre_as_informacoes_do_produto_dessa_linha()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, lista) = await AbrirProdutoAsync(ambiente);

            Assert.True(lista.ItemCount >= 2, "a lista da aba Produto devia ter ao menos 2 produtos");
            lista.SelectedIndex = 0;
            var botao = Linha(lista, 1).GetVisualDescendants().OfType<Button>().First(candidato => candidato.Name == "BotaoInformacoesDoProdutoNaLista");
            Assert.True(botao.Focus());
            AuxiliarDeInterface.Assentar();
            Assert.Same(botao, Focado(janela));
            Tecla(janela, PhysicalKey.F3);
            await editor.AguardarAsync();

            Assert.Equal(((LinhaDoProdutoDaAba)lista.Items[1]!).Id, Assert.Single(ambiente.Dialogos.InformacoesAbertas).ProdutoId);
            janela.Close();
        });
    }

    /// <summary>Só o F3 muda: Enter no botão "Remover" continua acionando o botão (remove o item) e não abre as informações.</summary>
    [Fact]
    public async Task Na_tabela_de_itens_o_Enter_com_o_foco_no_botao_da_linha_continua_acionando_o_botao_e_nao_abre_informacoes()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, tabela) = await AbrirItensAsync(ambiente, comFoto: false);

            var botao = Linha(tabela, 1).GetVisualDescendants().OfType<Button>().First(candidato => candidato.Name == "BotaoRemoverItem");
            Assert.True(botao.Focus());
            AuxiliarDeInterface.Assentar();
            janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            AuxiliarDeInterface.Assentar();
            await editor.AguardarAsync();

            Assert.Empty(ambiente.Dialogos.InformacoesAbertas);
            Assert.Single(editor.Itens);
            janela.Close();
        });
    }

    [Fact]
    public async Task O_dialogo_do_item_tem_a_foto_e_o_botao_Informacoes_que_abre_as_informacoes_do_mesmo_produto()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor, _) = await AbrirItensAsync(ambiente, comFoto: false);
            DialogoDoItemViewModel? dialogo = null;
            ambiente.Dialogos.AoEditarItem = async modelo =>
            {
                dialogo = modelo;
                Assert.True(modelo.TemInformacoes);
                Assert.Equal("C", modelo.Foto.Inicial);
                await modelo.MostrarInformacoesCommand.ExecuteAsync(null);
                modelo.CancelarCommand.Execute(null);
            };

            await editor.EditarItemCommand.ExecuteAsync(editor.Itens[0]);
            await editor.AguardarAsync();

            Assert.NotNull(dialogo);
            Assert.Equal(1, Assert.Single(ambiente.Dialogos.InformacoesAbertas).ProdutoId);
            janela.Close();
        });
    }

    // ---- a lista da aba Produto mostra várias linhas inteiras ----

    /// <summary>Quantas linhas da lista da aba Produto aparecem INTEIRAS, dentro da área rolável da lista e da área visível da aba.</summary>
    private static int LinhasInteirasDaLista(Window janela, ListBox lista)
    {
        var rolagemDaAba = janela.Achar<ScrollViewer>("RolagemDaAbaProduto");
        var rolagemDaLista = lista.GetVisualDescendants().OfType<ScrollViewer>().First();
        var inteiras = 0;
        for (var indice = 0; indice < lista.ItemCount; indice++)
        {
            if (lista.ContainerFromIndex(indice) is not ListBoxItem linha)
            {
                continue;
            }

            var naLista = linha.TranslatePoint(default, rolagemDaLista)!.Value.Y;
            var naAba = linha.TranslatePoint(default, rolagemDaAba)!.Value.Y;
            var altura = linha.Bounds.Height;
            if (naLista >= -0.75 && naLista + altura <= rolagemDaLista.Viewport.Height + 0.75 && naAba >= -0.75 && naAba + altura <= rolagemDaAba.Viewport.Height + 0.75)
            {
                inteiras++;
            }
        }

        return inteiras;
    }

    [Theory]
    [InlineData(800, 480, 3)]
    [InlineData(911, 512, 3)]
    [InlineData(1093, 614, 3)]
    [InlineData(1100, 720, 4)]
    [InlineData(1366, 768, 5)]
    [InlineData(1440, 900, 5)]
    public async Task A_lista_da_aba_Produto_mostra_ao_menos_3_linhas_inteiras_em_800x480_e_5_em_1366x768(int largura, int altura, int minimo)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            foreach (var numero in Enumerable.Range(11, 12))
            {
                ambiente.Servidor.Adicionar(
                    Opusdom.Desktop.Core.Cadastros.Entidades.Produtos,
                    numero,
                    Opusdom.Desktop.Core.Testes.Cenario.Base.AddMinutes(100 + numero),
                    new { sku = $"PRD-{numero}", nome = $"Produto de teste {numero} 500 g", ean = $"78910004{numero:00000}", unidade_medida = "UN" });
            }

            var (janela, editor, lista) = await AbrirProdutoAsync(ambiente);
            janela.Width = largura;
            janela.Height = altura;
            AuxiliarDeInterface.Assentar();
            AuxiliarDeInterface.Assentar();
            await editor.AguardarBuscaDaAbaProdutoAsync();
            AuxiliarDeInterface.Assentar();

            Assert.True(lista.ItemCount >= 6, $"a lista de teste devia ter ao menos 6 produtos, tem {lista.ItemCount}");
            var inteiras = LinhasInteirasDaLista(janela, lista);
            Assert.True(inteiras >= minimo, $"{largura}x{altura}: só {inteiras} linha(s) inteira(s) na lista da aba Produto (mínimo {minimo}); linha de {Linha(lista, 0).Bounds.Height:0.#} px.");
            janela.Close();
        });
    }

    // ---- a janela de informações ----

    /// <summary>
    /// Abre as informações do produto do primeiro item como o app faz e, com a janela de verdade aberta e o modelo ainda vivo (o dono o descarta quando o diálogo volta),
    /// roda a conferência do teste.
    /// </summary>
    private static async Task ComAJanelaAbertaAsync(AmbienteDeApp ambiente, EditorDoPedidoViewModel editor, Func<JanelaDeInformacoesDoProduto, InformacoesDoProdutoViewModel, Task> conferir, double? alturaUtilDoMonitor = null)
    {
        ambiente.Dialogos.AoMostrarInformacoes = async modelo =>
        {
            var janela = new JanelaDeInformacoesDoProduto(modelo, alturaUtilDoMonitor);
            janela.Show();
            try
            {
                await conferir(janela, modelo);
            }
            finally
            {
                if (janela.IsVisible)
                {
                    janela.Close();
                }
            }
        };
        await editor.MostrarInformacoesDoItemCommand.ExecuteAsync(editor.Itens[0]);
        await editor.AguardarAsync();
    }

    private static string[] TextosDaJanela(Window janela) =>
        [
            .. janela.GetVisualDescendants().OfType<TextBlock>().Where(texto => texto.IsEffectivelyVisible && !string.IsNullOrEmpty(texto.Text)).Select(texto => texto.Text!),
            .. janela.GetVisualDescendants().OfType<TextBox>().Where(caixa => caixa.IsEffectivelyVisible && !string.IsNullOrEmpty(caixa.Text)).Select(caixa => caixa.Text!),
        ];

    [Fact]
    public async Task A_janela_mostra_nome_ID_SKU_codigo_unidade_secao_descricao_completa_e_o_preco_de_tabela_e_nunca_o_preco_minimo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (principal, editor, _) = await AbrirItensAsync(ambiente, comFoto: true);

            await ComAJanelaAbertaAsync(ambiente, editor, async (janela, modelo) =>
            {
                await modelo.CarregarEstoqueAsync();
                AuxiliarDeInterface.Assentar();

                Assert.Equal("Informações do produto", janela.Title);
                Assert.Equal("Café Torrado 500 g", janela.Achar<TextBlock>("NomeDoProdutoNaJanela").Text);
                Assert.Equal("1", janela.Achar<TextBlock>("IdDoProdutoNaJanela").Text);
                Assert.Equal("CAF-500", janela.Achar<TextBlock>("SkuDoProdutoNaJanela").Text);
                Assert.Equal("7891000100103", janela.Achar<TextBlock>("EanDoProdutoNaJanela").Text);
                Assert.Equal("UN", janela.Achar<TextBlock>("UnidadeDoProdutoNaJanela").Text);
                Assert.Equal("Mercearia", janela.Achar<TextBlock>("SecaoDoProdutoNaJanela").Text);
                Assert.Equal("R$ 100,00", janela.Achar<TextBlock>("TabelaDoProdutoNaJanela").Text);
                Assert.Equal(Descricao, janela.Achar<TextBox>("DescricaoDoProdutoNaJanela").Text);

                // O preço mínimo (R$ 80,00 no cadastro de preços) não aparece em lugar nenhum da janela, nem como texto, nem como propriedade do modelo.
                var textos = TextosDaJanela(janela);
                Assert.DoesNotContain(textos, texto => texto.Contains("80,00", StringComparison.Ordinal) || texto.Contains("mínimo", StringComparison.OrdinalIgnoreCase) || texto.Contains("minimo", StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(typeof(InformacoesDoProdutoViewModel).GetProperties(), propriedade => propriedade.Name.Contains("Minimo", StringComparison.OrdinalIgnoreCase));
            });

            Assert.Single(ambiente.Dialogos.InformacoesAbertas);
            principal.Close();
        });
    }

    [Fact]
    public async Task Sem_descricao_a_janela_diz_que_nao_ha_descricao_cadastrada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (principal, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var pedido = PedidosTestes.GravarPedidoValido(ambiente);
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);

            await ComAJanelaAbertaAsync(ambiente, editor, (janela, _) =>
            {
                AuxiliarDeInterface.Assentar();
                Assert.Equal(InformacoesDoProdutoViewModel.SemDescricao, janela.Achar<TextBox>("DescricaoDoProdutoNaJanela").Text);
                Assert.Equal("Não informada", janela.Achar<TextBlock>("SecaoDoProdutoNaJanela").Text);

                return Task.CompletedTask;
            });

            principal.Close();
        });
    }

    [Fact]
    public async Task Offline_ou_sem_permissao_o_estoque_diz_Disponivel_apenas_online_e_nunca_mostra_erro()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Estoque.Quantidade = null;
            var (principal, editor, _) = await AbrirItensAsync(ambiente, comFoto: true);

            await ComAJanelaAbertaAsync(ambiente, editor, async (janela, modelo) =>
            {
                await modelo.CarregarEstoqueAsync();
                AuxiliarDeInterface.Assentar();

                Assert.Equal("Disponível apenas online", janela.Achar<TextBlock>("EstoqueDoProdutoNaJanela").Text);
                Assert.Equal((1L, 1L), Assert.Single(ambiente.Estoque.Consultas));
            });

            principal.Close();
        });
    }

    [Fact]
    public async Task Online_o_estoque_disponivel_aparece_com_a_unidade()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Estoque.Quantidade = 12.5m;
            var (principal, editor, _) = await AbrirItensAsync(ambiente, comFoto: true);

            await ComAJanelaAbertaAsync(ambiente, editor, async (janela, modelo) =>
            {
                await modelo.CarregarEstoqueAsync();
                AuxiliarDeInterface.Assentar();

                Assert.Equal("12,5 UN", janela.Achar<TextBlock>("EstoqueDoProdutoNaJanela").Text);
            });

            principal.Close();
        });
    }

    [Fact]
    public async Task A_janela_abre_com_o_foco_na_foto_o_Tab_vai_para_a_descricao_e_para_Fechar_e_o_Esc_fecha()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            LigarOCdn(ambiente);
            ambiente.Estoque.Quantidade = 3m;
            var (principal, editor, _) = await AbrirItensAsync(ambiente, comFoto: true);

            await ComAJanelaAbertaAsync(ambiente, editor, async (janela, modelo) =>
            {
                var fechada = false;
                janela.Closed += (_, _) => fechada = true;
                await modelo.CarregarEstoqueAsync();
                await modelo.Foto.CarregarAsync();
                AuxiliarDeInterface.Assentar();
                AuxiliarDeInterface.Assentar();

                Assert.Equal("FotoDoProdutoNaJanela", (Focado(janela) as Control)?.Name);
                Assert.Equal("Foto de Café Torrado 500 g", Avalonia.Automation.AutomationProperties.GetName(janela.Achar<FotoDoProdutoView>("FotoDoProdutoNaJanela")));
                Assert.NotNull(modelo.Foto.Imagem);

                Tecla(janela, PhysicalKey.Tab);
                Assert.Equal("DescricaoDoProdutoNaJanela", (Focado(janela) as Control)?.Name);
                Tecla(janela, PhysicalKey.Tab);
                Assert.Equal("BotaoFecharInformacoes", (Focado(janela) as Control)?.Name);

                Tecla(janela, PhysicalKey.Escape);
                Assert.True(fechada, "o Esc devia fechar a janela");
            });

            principal.Close();
        });
    }

    private const string NomeLongo = "Café Torrado e Moído Especial Gourmet 500 g em Embalagem a Vácuo com Válvula (Safra 2026, Lote 0417)";
    private const string SkuLongo = "CAFE-TORRADO-MOIDO-ESPECIAL-500G-VACUO";
    private const string SecaoLonga = "Mercearia e Bebidas Quentes Selecionadas";

    private static string DescricaoEnorme { get; } = string.Join("\n", Enumerable.Range(1, 80).Select(numero => $"Parágrafo {numero}: café torrado e moído especial da Loja Demonstração, embalado a vácuo com válvula."));

    /// <summary>O pior caso da janela: nome de 3 linhas, SKU e seção que quebram de linha e uma descrição enorme.</summary>
    private static void UsarOProdutoMaisLongo(AmbienteDeApp ambiente)
    {
        CadastrarFotoEDescricao(ambiente, 1, UrlDoCafe, DescricaoEnorme, SecaoLonga);
        using var conexao = ambiente.Nucleo.Banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "UPDATE produtos SET nome = $nome, sku = $sku WHERE id = 1;";
        comando.Parameters.AddWithValue("$nome", NomeLongo);
        comando.Parameters.AddWithValue("$sku", SkuLongo);
        Assert.Equal(1, comando.ExecuteNonQuery());
    }

    /// <summary>As rolagens que aparecem na janela agora: as barras (de qualquer caixa de rolagem, inclusive a que mora dentro da caixa de texto) que têm o que rolar.</summary>
    private static string[] RolagensAtivas(Window janela) =>
        [
            .. janela.GetVisualDescendants().OfType<ScrollViewer>()
                .Where(rolagem => rolagem.IsEffectivelyVisible && rolagem.VerticalScrollBarVisibility != Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled && rolagem.Extent.Height > rolagem.Viewport.Height + 0.75)
                .Select(rolagem => rolagem.GetVisualAncestors().OfType<TextBox>().FirstOrDefault()?.Name ?? rolagem.Name ?? "sem nome"),
        ];

    public static TheoryData<int, int> TamanhosDaJanelaDeInformacoes => new()
    {
        { 480, 360 },
        { 480, 499 },
        { 480, 500 },
        { 480, 520 },
        { 520, 500 },
        { 600, 520 },
        { 600, 700 },
        { 900, 560 },
        { 1100, 900 },
    };

    [Theory]
    [MemberData(nameof(TamanhosDaJanelaDeInformacoes))]
    public async Task Com_a_descricao_enorme_so_a_descricao_rola_o_cabecalho_e_o_botao_Fechar_ficam_fixos_e_a_descricao_tem_ao_menos_80_px(int largura, int altura)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            LigarOCdn(ambiente);
            var (principal, editor, _) = await AbrirItensAsync(ambiente, comFoto: true);
            UsarOProdutoMaisLongo(ambiente);

            await ComAJanelaAbertaAsync(ambiente, editor, async (janela, modelo) =>
            {
                await modelo.Foto.CarregarAsync();
                janela.Width = largura;
                janela.Height = altura;
                AuxiliarDeInterface.Assentar();
                AuxiliarDeInterface.Assentar();
                var rotulo = $"{janela.Width}x{janela.Height}";
                Assert.Equal(altura, janela.Bounds.Height);

                Assert.Equal(DescricaoEnorme, janela.Achar<TextBox>("DescricaoDoProdutoNaJanela").Text);
                Assert.Equal(["DescricaoDoProdutoNaJanela"], RolagensAtivas(janela));
                Assert.DoesNotContain(janela.GetVisualDescendants().OfType<ScrollViewer>(), rolagem => rolagem.Name == "CorpoDasInformacoesDoProduto");

                // O cabeçalho inteiro (foto e campos) e o botão Fechar cabem na janela, sem rolar.
                var cabecalho = janela.Achar<Grid>("CabecalhoDasInformacoesDoProduto");
                var fechar = janela.Achar<Button>("BotaoFecharInformacoes");
                var descricao = janela.Achar<TextBox>("DescricaoDoProdutoNaJanela");
                var rolagemDaDescricao = descricao.GetVisualDescendants().OfType<ScrollViewer>().First();
                var baseDoCabecalho = cabecalho.TranslatePoint(new Point(0, cabecalho.Bounds.Height), janela)!.Value.Y;
                var baseDoFechar = fechar.TranslatePoint(new Point(0, fechar.Bounds.Height), janela)!.Value.Y;
                var topoDaDescricao = descricao.TranslatePoint(default, janela)!.Value.Y;
                Assert.True(baseDoFechar <= janela.Bounds.Height + 0.75, $"{rotulo}: o botão Fechar passou da borda de baixo ({baseDoFechar:0.#})");
                Assert.True(baseDoCabecalho <= topoDaDescricao + 0.75, $"{rotulo}: o cabeçalho ({baseDoCabecalho:0.#}) entra na descrição ({topoDaDescricao:0.#})");
                Assert.True(descricao.Bounds.Height >= 80 - 0.75, $"{rotulo}: a descrição tem só {descricao.Bounds.Height:0.#} px");
                Assert.True(rolagemDaDescricao.Viewport.Height >= 40, $"{rotulo}: a área de leitura da descrição tem só {rolagemDaDescricao.Viewport.Height:0.#} px");
                Assert.True(descricao.TranslatePoint(new Point(0, descricao.Bounds.Height), janela)!.Value.Y <= baseDoFechar + 0.75);

                // Nenhum texto do cabeçalho fica cortado sem querer. Em janela baixa o nome e os valores cortam de propósito (reticências e dica com o texto inteiro, conferidos
                // em Em_janela_baixa_o_cabecalho_cabe...); em janela alta nada corta.
                var cortados = TextoCortadoNoEditorTestes.Cortados(cabecalho, rotulo);
                if (!JanelaDeInformacoesDoProduto.UsaLayoutCompacto(largura, altura))
                {
                    Assert.Empty(cortados);
                }
                else
                {
                    Assert.All(cortados, corte => Assert.Contains("ProdutoNaJanela'", corte, StringComparison.Ordinal));
                }

                // A foto encolhe (200 para 120 px) quando a janela é baixa.
                var foto = janela.Achar<FotoDoProdutoView>("FotoDoProdutoNaJanela");
                var esperada = JanelaDeInformacoesDoProduto.UsaLayoutCompacto(largura, altura) ? 120 : 200;
                Assert.Equal(esperada, foto.Bounds.Width);
                Assert.Equal(esperada, foto.Bounds.Height);
            });

            principal.Close();
        });
    }

    // ---- janela baixa: o cabeçalho cabe sempre (A17, 2ª rodada de verificação no AMD) ----

    /// <summary>O pior produto possível: nome de muitas linhas, SKU e seção enormes. O SKU é um bloco de hifens, o que quebra é a própria palavra.</summary>
    private static void UsarOProdutoExtremo(AmbienteDeApp ambiente)
    {
        CadastrarFotoEDescricao(ambiente, 1, UrlDoCafe, DescricaoEnorme, string.Join(' ', Enumerable.Repeat(SecaoLonga, 5)));
        using var conexao = ambiente.Nucleo.Banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "UPDATE produtos SET nome = $nome, sku = $sku WHERE id = 1;";
        comando.Parameters.AddWithValue("$nome", string.Join(' ', Enumerable.Repeat(NomeLongo, 5)));
        comando.Parameters.AddWithValue("$sku", string.Join('-', Enumerable.Repeat(SkuLongo, 4)));
        Assert.Equal(1, comando.ExecuteNonQuery());
    }

    private static double Topo(Control controle, Visual referencia) => controle.TranslatePoint(default, referencia)!.Value.Y;

    private static double Base(Control controle, Visual referencia) => controle.TranslatePoint(new Point(0, controle.Bounds.Height), referencia)!.Value.Y;

    public static TheoryData<int, int> TamanhosBaixosDaJanelaDeInformacoes => new()
    {
        { 480, 360 },
        { 480, 400 },
        { 480, 499 },
        { 520, 380 },
        { 600, 420 },
    };

    /// <summary>
    /// No AMD (480 x 360, nome de 3 linhas, SKU e seção longos) o cabeçalho ocupava 234 px, a caixa da descrição cobria o rótulo "Descrição" e passava por baixo do botão
    /// Fechar. Em janela baixa o nome fica em 2 linhas (dica com o inteiro), os campos curtos vão dois por linha e cada valor em uma linha: a descrição sobra 80 px ou mais
    /// e nunca cobre o rótulo nem o Fechar, qualquer que seja o produto.
    /// </summary>
    [Theory]
    [MemberData(nameof(TamanhosBaixosDaJanelaDeInformacoes))]
    public async Task Em_janela_baixa_o_cabecalho_cabe_e_a_descricao_nao_cobre_o_rotulo_nem_o_botao_Fechar_com_o_pior_produto(int largura, int altura)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            LigarOCdn(ambiente);
            var (principal, editor, _) = await AbrirItensAsync(ambiente, comFoto: true);
            UsarOProdutoExtremo(ambiente);

            await ComAJanelaAbertaAsync(ambiente, editor, async (janela, modelo) =>
            {
                await modelo.Foto.CarregarAsync();
                await modelo.CarregarEstoqueAsync();
                janela.Width = largura;
                janela.Height = altura;
                AuxiliarDeInterface.Assentar();
                AuxiliarDeInterface.Assentar();
                var rotulo = $"{largura}x{altura}";

                var nome = janela.Achar<TextBlock>("NomeDoProdutoNaJanela");
                Assert.Equal(2, nome.MaxLines);
                Assert.Equal(TextTrimming.CharacterEllipsis, nome.TextTrimming);
                Assert.Equal(modelo.Nome, ToolTip.GetTip(nome));
                Assert.True(nome.Bounds.Height <= (2 * nome.FontSize * 1.6) + 0.75, $"{rotulo}: o nome ocupa {nome.Bounds.Height:0.#} px (mais de 2 linhas)");

                // Cada valor numa linha só, com a dica trazendo o texto inteiro.
                foreach (var campo in new[] { "IdDoProdutoNaJanela", "SkuDoProdutoNaJanela", "EanDoProdutoNaJanela", "UnidadeDoProdutoNaJanela", "SecaoDoProdutoNaJanela", "TabelaDoProdutoNaJanela", "EstoqueDoProdutoNaJanela" })
                {
                    var valor = janela.Achar<TextBlock>(campo);
                    Assert.Equal(TextWrapping.NoWrap, valor.TextWrapping);
                    Assert.Equal(TextTrimming.CharacterEllipsis, valor.TextTrimming);
                    Assert.Equal(valor.Text, ToolTip.GetTip(valor));
                    Assert.True(valor.Bounds.Height <= (valor.FontSize * 1.6) + 0.75, $"{rotulo}: '{campo}' ocupa {valor.Bounds.Height:0.#} px (mais de 1 linha)");
                }

                // ID e SKU na mesma linha, EAN e unidade na mesma linha.
                Assert.Equal(Topo(janela.Achar<TextBlock>("IdDoProdutoNaJanela"), janela), Topo(janela.Achar<TextBlock>("SkuDoProdutoNaJanela"), janela), 0.75);
                Assert.Equal(Topo(janela.Achar<TextBlock>("EanDoProdutoNaJanela"), janela), Topo(janela.Achar<TextBlock>("UnidadeDoProdutoNaJanela"), janela), 0.75);
                Assert.True(Topo(janela.Achar<TextBlock>("EanDoProdutoNaJanela"), janela) > Topo(janela.Achar<TextBlock>("IdDoProdutoNaJanela"), janela) + 8);

                ConferirDescricaoSobraEntreOCabecalhoEOFechar(janela, rotulo);
                var descricao = janela.Achar<TextBox>("DescricaoDoProdutoNaJanela");
                Assert.True(descricao.Bounds.Height >= 100 || altura > 360, $"{rotulo}: a descrição tem {descricao.Bounds.Height:0.#} px; em 480 x 360 a folga para a fonte do Windows pede 100 px ou mais");
            });

            principal.Close();
        });
    }

    /// <summary>A descrição não cobre o rótulo, não passa por baixo do botão Fechar, o cabeçalho cabe acima dela e ela tem 80 px ou mais.</summary>
    private static void ConferirDescricaoSobraEntreOCabecalhoEOFechar(Window janela, string rotulo)
    {
        var descricao = janela.Achar<TextBox>("DescricaoDoProdutoNaJanela");
        var rotuloDaDescricao = janela.Achar<TextBlock>("RotuloDaDescricao");
        var fechar = janela.Achar<Button>("BotaoFecharInformacoes");
        var cabecalho = janela.Achar<Grid>("CabecalhoDasInformacoesDoProduto");
        Assert.True(Topo(descricao, janela) >= Base(rotuloDaDescricao, janela) - 0.75, $"{rotulo}: a descrição ({Topo(descricao, janela):0.#}) cobre o rótulo (que termina em {Base(rotuloDaDescricao, janela):0.#})");
        Assert.True(Topo(rotuloDaDescricao, janela) >= Base(cabecalho, janela) - 0.75, $"{rotulo}: o rótulo da descrição ({Topo(rotuloDaDescricao, janela):0.#}) entra no cabeçalho (que termina em {Base(cabecalho, janela):0.#})");
        Assert.True(Base(descricao, janela) <= Topo(fechar, janela) + 0.75, $"{rotulo}: a descrição ({Base(descricao, janela):0.#}) passa por baixo do botão Fechar (que começa em {Topo(fechar, janela):0.#})");
        Assert.True(Base(fechar, janela) <= janela.Bounds.Height + 0.75, $"{rotulo}: o botão Fechar passou da borda de baixo");
        Assert.True(descricao.Bounds.Height >= 80 - 0.75, $"{rotulo}: a descrição tem só {descricao.Bounds.Height:0.#} px");
    }

    private static readonly int[] LargurasDaVarredura = [480, 500, 520, 560, 600, 760];

    private static readonly int[] AlturasDaVarredura = [360, 400, 500, 509, 520, 540, 600];

    /// <summary>Toda combinação de largura (480 a 760) e altura (360 a 600) da varredura.</summary>
    public static TheoryData<int, int> TodosOsTamanhosDaJanelaDeInformacoes
    {
        get
        {
            var dados = new TheoryData<int, int>();
            foreach (var largura in LargurasDaVarredura)
            {
                foreach (var altura in AlturasDaVarredura)
                {
                    dados.Add(largura, altura);
                }
            }

            return dados;
        }
    }

    /// <summary>As combinações da varredura em que a janela usa o layout compacto (largura menor que 560 ou altura menor que 500).</summary>
    public static TheoryData<int, int> TamanhosCompactosDaJanelaDeInformacoes
    {
        get
        {
            var dados = new TheoryData<int, int>();
            foreach (var largura in LargurasDaVarredura)
            {
                foreach (var altura in AlturasDaVarredura.Where(altura => JanelaDeInformacoesDoProduto.UsaLayoutCompacto(largura, altura)))
                {
                    dados.Add(largura, altura);
                }
            }

            return dados;
        }
    }

    /// <summary>
    /// No AMD (480 de largura, 500 a 540 de altura, produto de nome longo) a janela usava o layout alto na largura mínima: a coluna dos campos fica estreita, o nome ocupava 5
    /// linhas, o cabeçalho 348 px e a descrição cobria o rótulo "Descrição" e passava por baixo do Fechar (456 contra 448). O layout compacto vale também para a janela estreita
    /// (menos de 560 px): em toda combinação de largura (480 a 760) e altura (360 a 600) o cabeçalho cabe, a descrição tem 80 px ou mais e não cobre o rótulo nem o Fechar.
    /// </summary>
    [Theory]
    [MemberData(nameof(TodosOsTamanhosDaJanelaDeInformacoes))]
    public async Task Em_toda_largura_de_480_a_760_e_altura_de_360_a_600_o_cabecalho_cabe_com_o_produto_de_nome_longo(int largura, int altura) =>
        await ConferirOCabecalhoNaVarreduraAsync(largura, altura, UsarOProdutoMaisLongo);

    /// <summary>O pior produto possível (nome de 5 vezes o nome longo, SKU e seção enormes) em todo tamanho em que a janela usa o layout compacto, que limita o cabeçalho qualquer que seja o produto.</summary>
    [Theory]
    [MemberData(nameof(TamanhosCompactosDaJanelaDeInformacoes))]
    public async Task Em_todo_tamanho_compacto_o_cabecalho_cabe_com_o_pior_produto(int largura, int altura) =>
        await ConferirOCabecalhoNaVarreduraAsync(largura, altura, UsarOProdutoExtremo);

    private static async Task ConferirOCabecalhoNaVarreduraAsync(int largura, int altura, Action<AmbienteDeApp> cadastrarProduto)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            LigarOCdn(ambiente);
            var (principal, editor, _) = await AbrirItensAsync(ambiente, comFoto: true);
            cadastrarProduto(ambiente);

            await ComAJanelaAbertaAsync(ambiente, editor, async (janela, modelo) =>
            {
                await modelo.Foto.CarregarAsync();
                await modelo.CarregarEstoqueAsync();
                janela.Width = largura;
                janela.Height = altura;
                AuxiliarDeInterface.Assentar();
                AuxiliarDeInterface.Assentar();
                var rotulo = $"{largura}x{altura}";

                var nome = janela.Achar<TextBlock>("NomeDoProdutoNaJanela");
                Assert.Equal(JanelaDeInformacoesDoProduto.UsaLayoutCompacto(largura, altura), nome.MaxLines == 2);

                // Janela estreita (menos de 560 px) ou baixa (menos de 500 px): layout compacto, com a foto reduzida, qualquer que seja o par.
                if (largura < 560 || altura < 500)
                {
                    Assert.Equal(2, nome.MaxLines);
                    Assert.Equal(120, janela.Achar<FotoDoProdutoView>("FotoDoProdutoNaJanela").Bounds.Width);
                }

                ConferirDescricaoSobraEntreOCabecalhoEOFechar(janela, rotulo);
            });

            principal.Close();
        });
    }

    [Fact]
    public async Task Em_janela_alta_os_campos_continuam_um_por_linha_e_o_nome_e_o_SKU_quebram_de_linha()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            LigarOCdn(ambiente);
            var (principal, editor, _) = await AbrirItensAsync(ambiente, comFoto: true);
            UsarOProdutoExtremo(ambiente);

            await ComAJanelaAbertaAsync(ambiente, editor, async (janela, modelo) =>
            {
                await modelo.Foto.CarregarAsync();
                janela.Width = 600;
                janela.Height = 760;
                AuxiliarDeInterface.Assentar();
                AuxiliarDeInterface.Assentar();

                var nome = janela.Achar<TextBlock>("NomeDoProdutoNaJanela");
                Assert.Equal(0, nome.MaxLines);
                Assert.Equal(TextTrimming.None, nome.TextTrimming);
                Assert.Equal(TextWrapping.Wrap, nome.TextWrapping);
                Assert.True(nome.Bounds.Height > 3 * nome.FontSize, "o nome inteiro devia aparecer em várias linhas na janela alta");
                Assert.Equal(TextWrapping.Wrap, janela.Achar<TextBlock>("SkuDoProdutoNaJanela").TextWrapping);
                Assert.True(Topo(janela.Achar<TextBlock>("SkuDoProdutoNaJanela"), janela) > Topo(janela.Achar<TextBlock>("IdDoProdutoNaJanela"), janela) + 8, "ID e SKU devem estar em linhas diferentes na janela alta");
                Assert.Equal("Cód. barras", janela.GetVisualDescendants().OfType<TextBlock>().First(texto => texto.Name == "RotuloDoEan").Text);
            });

            principal.Close();
        });
    }

    // ---- a altura inicial da janela nunca passa de 90 % da área útil do monitor ----

    [Theory]
    [InlineData(512.0, 460.0)]
    [InlineData(728.0, 520.0)]
    [InlineData(1000.0, 520.0)]
    [InlineData(400.0, 360.0)]
    [InlineData(300.0, 270.0)]
    public void A_altura_inicial_e_90_por_cento_da_area_util_no_maximo(double util, double esperada)
    {
        var (inicial, minima) = JanelaDeInformacoesDoProduto.AlturasPara(util);

        Assert.Equal(esperada, inicial);
        Assert.True(inicial <= (util * 0.9) + 1e-9, $"a altura inicial {inicial} passa de 90 % de {util}");
        Assert.True(minima <= inicial, "a altura mínima nunca passa da inicial");
        Assert.Equal((520.0, 360.0), JanelaDeInformacoesDoProduto.AlturasPara(null));
    }

    [Fact]
    public void A_area_util_de_1366_por_768_a_150_por_cento_tem_uns_512_pixels_logicos()
    {
        Assert.Equal(512.0, JanelaDeInformacoesDoProduto.AlturaUtilLogica(new PixelRect(0, 0, 1366, 768), 1.5), 3);

        // Com a barra de tarefas (40 px físicos) a área útil são 728 px físicos, uns 485 lógicos.
        var logica = JanelaDeInformacoesDoProduto.AlturaUtilLogica(new PixelRect(0, 0, 1366, 728), 1.5);
        Assert.Equal(728 / 1.5, logica, 3);
        var (inicial, _) = JanelaDeInformacoesDoProduto.AlturasPara(logica);
        Assert.True(inicial <= (logica * 0.9) + 1e-9);
    }

    [Fact]
    public async Task Com_um_monitor_baixo_a_janela_abre_com_o_botao_Fechar_dentro_da_area_util()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            LigarOCdn(ambiente);
            var (principal, editor, _) = await AbrirItensAsync(ambiente, comFoto: true);
            UsarOProdutoExtremo(ambiente);
            const double areaUtil = 512;

            await ComAJanelaAbertaAsync(ambiente, editor, async (janela, modelo) =>
            {
                await modelo.Foto.CarregarAsync();
                AuxiliarDeInterface.Assentar();
                AuxiliarDeInterface.Assentar();

                Assert.True(janela.Height <= (areaUtil * 0.9) + 1e-9, $"a janela abriu com {janela.Height} px em uma área útil de {areaUtil}");
                var fechar = janela.Achar<Button>("BotaoFecharInformacoes");
                Assert.True(Base(fechar, janela) <= janela.Height + 0.75, "o botão Fechar ficou fora da janela");
                Assert.True(janela.Achar<TextBox>("DescricaoDoProdutoNaJanela").Bounds.Height >= 80 - 0.75);
            }, areaUtil);

            principal.Close();
        });
    }

    [Fact]
    public async Task Com_a_descricao_curta_nao_aparece_rolagem_nenhuma()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (principal, editor, _) = await AbrirItensAsync(ambiente, comFoto: true);

            await ComAJanelaAbertaAsync(ambiente, editor, (janela, _) =>
            {
                janela.Width = 600;
                janela.Height = 520;
                AuxiliarDeInterface.Assentar();
                AuxiliarDeInterface.Assentar();

                Assert.Empty(RolagensAtivas(janela));
                Assert.True(janela.Achar<TextBox>("DescricaoDoProdutoNaJanela").Bounds.Height >= 80 - 0.75);

                return Task.CompletedTask;
            });

            principal.Close();
        });
    }

    // ---- foto que não é quadrada: inteira no quadro e decodificada pelo maior lado ----

    private static readonly Color CorDaFoto = Color.FromRgb(20, 45, 78);
    private static readonly Color CorDoFundoDoQuadro = Color.FromRgb(0xF5, 0xF7, 0xFA);

    private static Color Pixel(WriteableBitmap quadro, int x, int y)
    {
        using var travado = quadro.Lock();
        var bytes = new byte[4];
        Marshal.Copy(travado.Address + (y * travado.RowBytes) + (x * 4), bytes, 0, 4);

        return travado.Format == PixelFormat.Bgra8888 ? Color.FromRgb(bytes[2], bytes[1], bytes[0]) : Color.FromRgb(bytes[0], bytes[1], bytes[2]);
    }

    private static bool Parecidas(Color a, Color b) => Math.Abs(a.R - b.R) <= 6 && Math.Abs(a.G - b.G) <= 6 && Math.Abs(a.B - b.B) <= 6;

    [Fact]
    public async Task A_foto_e_decodificada_pelo_maior_lado_e_mantem_a_proporcao()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            using var pasta = new Opusdom.Desktop.Core.Testes.PastaTemporaria();
            CacheDeBitmapsDasFotos.Limpar();
            string Gravar(string nome, int largura, int altura)
            {
                var caminho = Path.Combine(pasta.Caminho, nome);
                File.WriteAllBytes(caminho, Png(CorDaFoto, largura, altura));

                return caminho;
            }

            var larga = CacheDeBitmapsDasFotos.Obter(Gravar("larga.png", 400, 100), FotoDoProdutoViewModel.LarguraDaLista)!;
            var alta = CacheDeBitmapsDasFotos.Obter(Gravar("alta.png", 100, 300), FotoDoProdutoViewModel.LarguraDaLista)!;
            var quadrada = CacheDeBitmapsDasFotos.Obter(Gravar("quadrada.png", 200, 200), FotoDoProdutoViewModel.LarguraDaLista)!;

            Assert.Equal(new PixelSize(96, 24), larga.PixelSize);
            Assert.Equal(new PixelSize(32, 96), alta.PixelSize);
            Assert.Equal(new PixelSize(96, 96), quadrada.PixelSize);
            CacheDeBitmapsDasFotos.Limpar();

            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData(400, 100, "foto-lista")]
    [InlineData(100, 300, "foto-lista")]
    [InlineData(400, 100, "foto-janela")]
    [InlineData(100, 300, "foto-janela")]
    public async Task A_foto_larga_ou_alta_aparece_inteira_no_quadro_e_o_que_sobra_fica_no_fundo_neutro_da_marca(int largura, int altura, string tamanho)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var principal = ambiente.Abrir();
            var png = Png(CorDaFoto, largura, altura);
            ambiente.RespostaDasImagens = (_, _) => Task.FromResult(RespostaDeImagem(png));
            var servicos = new ServicosDoProduto(ambiente.Cadastros.Catalogo, ambiente.Cadastros.Imagens, ambiente.Cadastros.Estoque);
            var lado = tamanho == "foto-lista" ? FotoDoProdutoViewModel.LarguraDaLista : FotoDoProdutoViewModel.LarguraDaJanela;
            var modelo = new FotoDoProdutoViewModel(1, "Café Torrado 500 g", servicos, lado, UrlDoCafe);
            var foto = new FotoDoProdutoView { DataContext = modelo, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
            foto.Classes.Add(tamanho);
            var janela = new Window { Width = 400, Height = 300, Content = foto };
            janela.Show();
            await modelo.CarregarAsync();
            AuxiliarDeInterface.Assentar();
            AuxiliarDeInterface.Assentar();

            var quadro = (double)(tamanho == "foto-lista" ? 48 : 200);
            Assert.Equal(quadro, foto.Bounds.Width);
            Assert.Equal(quadro, foto.Bounds.Height);
            var bitmap = Assert.IsAssignableFrom<Bitmap>(modelo.Imagem);
            Assert.Equal((double)largura / altura, (double)bitmap.PixelSize.Width / bitmap.PixelSize.Height, 0.05);
            Assert.Equal(lado, Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height));

            // O tamanho em que a imagem é desenhada: mantém a proporção e nunca passa do quadro.
            var imagem = foto.Achar<Image>("ImagemDaFoto");
            Assert.Equal(Stretch.Uniform, imagem.Stretch);
            var desenhada = Stretch.Uniform.CalculateSize(imagem.Bounds.Size, bitmap.Size);
            Assert.Equal((double)largura / altura, desenhada.Width / desenhada.Height, 0.05);
            Assert.True(desenhada.Width <= quadro + 0.75 && desenhada.Height <= quadro + 0.75);

            // Nos pixels: o centro é a foto e a faixa que sobra (em cima da larga, nos lados da alta) é o fundo neutro, não a foto esticada ou cortada.
            var desenho = janela.CaptureRenderedFrame()!;
            var centro = (int)(quadro / 2);
            Assert.True(Parecidas(CorDaFoto, Pixel(desenho, centro, centro)), $"o centro do quadro devia ser a foto, mas é {Pixel(desenho, centro, centro)}");
            var (x, y) = largura > altura ? (centro, 4) : (4, centro);
            Assert.True(Parecidas(CorDoFundoDoQuadro, Pixel(desenho, x, y)), $"a sobra do quadro em ({x},{y}) devia ser o fundo da marca, mas é {Pixel(desenho, x, y)}");
            janela.Close();
            principal.Close();
        });
    }

    // ---- sair da tela cancela o pedido pendente de foto ----

    [Fact]
    public async Task A_foto_que_sai_da_tela_cancela_o_pedido_pendente_e_a_que_volta_pede_de_novo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var principal = ambiente.Abrir();
            var png = Png(CorDaFoto);
            var portoes = new System.Collections.Concurrent.ConcurrentDictionary<int, TaskCompletionSource>();
            TaskCompletionSource Portao(int id) => portoes.GetOrAdd(id, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            ambiente.RespostaDasImagens = async (requisicao, cancelamento) =>
            {
                await Portao(int.Parse(Path.GetFileNameWithoutExtension(requisicao.RequestUri!.AbsolutePath), System.Globalization.CultureInfo.InvariantCulture)).Task.WaitAsync(cancelamento);

                return RespostaDeImagem(png);
            };
            var servicos = new ServicosDoProduto(ambiente.Cadastros.Catalogo, ambiente.Cadastros.Imagens, ambiente.Cadastros.Estoque);
            var painel = new StackPanel();
            var modelos = Enumerable.Range(1, 8).Select(id => new FotoDoProdutoViewModel(id, $"Produto {id}", servicos, FotoDoProdutoViewModel.LarguraDaLista, $"https://cdn.demonstracao.test/fotos/{id}.png")).ToList();
            var fotos = modelos.Select(modelo => new FotoDoProdutoView { DataContext = modelo, Width = 20, Height = 20 }).ToList();
            foreach (var foto in fotos.Take(4))
            {
                painel.Children.Add(foto);
            }

            var janela = new Window { Width = 300, Height = 400, Content = painel };
            janela.Show();
            AuxiliarDeInterface.Assentar();
            await AuxiliarDeInterface.AguardarAteAsync(() => ambiente.CdnDasFotos.Requisicoes.Count == Opusdom.Desktop.Core.Cadastros.CacheDeImagensDoProduto.MaximoEmParalelo);

            // Os 4 primeiros baixam; as outras 4 entram na tela e esperam vaga. Elas saem da tela (a lista rolou): cancelam o pedido.
            foreach (var foto in fotos.Skip(4))
            {
                painel.Children.Add(foto);
            }

            AuxiliarDeInterface.Assentar();
            await Task.Delay(200);
            foreach (var foto in fotos.Skip(4))
            {
                painel.Children.Remove(foto);
            }

            AuxiliarDeInterface.Assentar();
            foreach (var id in Enumerable.Range(1, 8))
            {
                Portao(id).TrySetResult();
            }

            await Task.WhenAll(modelos.Take(4).Select(modelo => modelo.CarregarAsync()));
            AuxiliarDeInterface.Assentar();
            await Task.Delay(100);
            Assert.Equal(4, ambiente.CdnDasFotos.Requisicoes.Count);
            Assert.All(modelos.Take(4), modelo => Assert.NotNull(modelo.Imagem));
            Assert.All(modelos.Skip(4), modelo => Assert.Null(modelo.Imagem));

            // A 5ª volta para a tela: o pedido recomeça e a foto aparece.
            painel.Children.Add(fotos[4]);
            AuxiliarDeInterface.Assentar();
            await modelos[4].CarregarAsync();
            Assert.NotNull(modelos[4].Imagem);
            Assert.Equal(5, ambiente.CdnDasFotos.Requisicoes.Count);
            janela.Close();
            principal.Close();
        });
    }

    [Fact]
    public async Task A_linha_que_passa_a_mostrar_outro_produto_cancela_a_carga_do_produto_anterior()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var principal = ambiente.Abrir();
            var png = Png(CorDaFoto);
            var portao = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ambiente.RespostaDasImagens = async (_, cancelamento) =>
            {
                await portao.Task.WaitAsync(cancelamento);

                return RespostaDeImagem(png);
            };
            var servicos = new ServicosDoProduto(ambiente.Cadastros.Catalogo, ambiente.Cadastros.Imagens, ambiente.Cadastros.Estoque);
            var ocupadas = Enumerable.Range(1, 4).Select(id => new FotoDoProdutoViewModel(id, $"Produto {id}", servicos, FotoDoProdutoViewModel.LarguraDaLista, $"https://cdn.demonstracao.test/fotos/{id}.png")).ToList();
            var painel = new StackPanel();
            foreach (var modelo in ocupadas)
            {
                painel.Children.Add(new FotoDoProdutoView { DataContext = modelo, Width = 20, Height = 20 });
            }

            var reaproveitada = new FotoDoProdutoView { Width = 20, Height = 20 };
            var antiga = new FotoDoProdutoViewModel(5, "Produto 5", servicos, FotoDoProdutoViewModel.LarguraDaLista, "https://cdn.demonstracao.test/fotos/5.png");
            var nova = new FotoDoProdutoViewModel(6, "Produto 6", servicos, FotoDoProdutoViewModel.LarguraDaLista, "https://cdn.demonstracao.test/fotos/6.png");
            painel.Children.Add(reaproveitada);
            var janela = new Window { Width = 300, Height = 400, Content = painel };
            janela.Show();
            AuxiliarDeInterface.Assentar();
            await AuxiliarDeInterface.AguardarAteAsync(() => ambiente.CdnDasFotos.Requisicoes.Count == Opusdom.Desktop.Core.Cadastros.CacheDeImagensDoProduto.MaximoEmParalelo);
            reaproveitada.DataContext = antiga;
            AuxiliarDeInterface.Assentar();
            await Task.Delay(200);

            // A lista reaproveitou a linha para outro produto (o 5 saiu da tela, o 6 entrou): só o 6 continua na fila.
            reaproveitada.DataContext = nova;
            AuxiliarDeInterface.Assentar();
            portao.TrySetResult();
            await Task.WhenAll(ocupadas.Select(modelo => modelo.CarregarAsync()));
            await nova.CarregarAsync();
            AuxiliarDeInterface.Assentar();

            Assert.NotNull(nova.Imagem);
            Assert.Null(antiga.Imagem);
            Assert.DoesNotContain(ambiente.CdnDasFotos.Requisicoes, requisicao => requisicao.Endereco.AbsolutePath.EndsWith("/5.png", StringComparison.Ordinal));
            janela.Close();
            principal.Close();
        });
    }
}
