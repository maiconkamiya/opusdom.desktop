using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Cadastros;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>
/// A14.1: a janela do diálogo do item. Foco e teclado (Tab, Enter, Esc), os três modos e o layout medido na janela real do Avalonia.Headless: a janela cabe em 800 x 480
/// e em 911 x 512 (contando a barra de título), sem rolagem e sem texto cortado, nos piores casos de texto e de erro.
/// </summary>
public sealed class JanelaDoItemTestes
{
    private const double Tolerancia = 0.75;

    /// <summary>A barra de título que o Windows põe em cima da área da janela (a altura da área do cliente não a conta).</summary>
    private const double BarraDeTitulo = 32;

    private const string NomeLongo = "Café Torrado e Moído Especial Gourmet 500 g em Embalagem a Vácuo com Válvula (Safra 2026, Lote 0417)";

    private static DialogoDoItemViewModel Dialogo(
        ModoDoDialogoDoItem modo = ModoDoDialogoDoItem.Editar,
        string nome = "Café Torrado 500 g",
        PrecoDoItem? tabela = null,
        bool semTabela = false,
        string quantidade = "2",
        string? preco = null,
        decimal desconto = 0m,
        string? sku = "CAF-500",
        string? ean = "7891000100103")
    {
        var precoDeTabela = semTabela ? null : tabela ?? new PrecoDoItem(100m, 80m, null);

        return new DialogoDoItemViewModel(
            modo,
            new DadosDoItemNoDialogo(1, nome, "UN", sku, ean, precoDeTabela, true, quantidade, preco ?? (precoDeTabela is null ? string.Empty : Formatacao.Moeda(precoDeTabela.Final)), desconto),
            mostrarInformacoes: () =>
            {
                InformacoesPedidas++;

                return Task.CompletedTask;
            });
    }

    /// <summary>Quantas vezes o botão "Informações" ou o F3 do diálogo pediram as informações do produto (A17).</summary>
    private static int InformacoesPedidas;

    private static JanelaDoItem Abrir(DialogoDoItemViewModel modelo)
    {
        var janela = new JanelaDoItem(modelo);
        janela.Show();
        AuxiliarDeInterface.Assentar();
        AuxiliarDeInterface.Assentar();

        return janela;
    }

    private static IInputElement? Focado(Window janela) => TopLevel.GetTopLevel(janela)!.FocusManager!.GetFocusedElement();

    private static void Tecla(Window janela, PhysicalKey tecla, RawInputModifiers modificadores = RawInputModifiers.None)
    {
        janela.KeyPressQwerty(tecla, modificadores);
        AuxiliarDeInterface.Assentar();
    }

    // ---- foto e informações do produto (A17) ----

    [Fact]
    public async Task O_dialogo_mostra_a_foto_com_a_inicial_e_o_botao_Informacoes_e_o_F3_pedem_as_informacoes_do_produto()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            InformacoesPedidas = 0;
            var modelo = Dialogo();
            var janela = Abrir(modelo);

            var foto = janela.Achar<FotoDoProdutoView>("FotoDoItemNoDialogo");
            Assert.True(foto.IsEffectivelyVisible);
            Assert.Equal(64, foto.Bounds.Width);
            Assert.Equal("C", foto.GetVisualDescendants().OfType<TextBlock>().First(texto => texto.Name == "InicialDaFoto").Text);

            var botao = janela.Achar<Button>("BotaoInformacoesDoItemNoDialogo");
            Assert.True(botao.IsEffectivelyVisible);
            botao.Command!.Execute(null);
            Assert.Equal(1, InformacoesPedidas);

            Tecla(janela, PhysicalKey.F3);
            await Task.Yield();
            Assert.Equal(2, InformacoesPedidas);
            janela.Close();
        });
    }

    // ---- foco e teclado ----

    [Fact]
    public async Task A_janela_abre_com_o_foco_na_quantidade_e_o_texto_selecionado_e_nao_tem_campo_de_descricao()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            var modelo = Dialogo();
            var janela = Abrir(modelo);
            var quantidade = janela.Achar<TextBox>("CampoQuantidadeNoDialogo");

            Assert.Same(quantidade, Focado(janela));
            Assert.Equal((0, quantidade.Text!.Length), (Math.Min(quantidade.SelectionStart, quantidade.SelectionEnd), Math.Max(quantidade.SelectionStart, quantidade.SelectionEnd)));
            Assert.False(janela.Existe<TextBox>("CampoDescricaoNoDialogo"));
            Assert.DoesNotContain(janela.GetVisualDescendants().OfType<TextBox>(), caixa => caixa.Name is not null && caixa.Name.Contains("Descricao", StringComparison.Ordinal));
            Assert.DoesNotContain(janela.GetVisualDescendants().OfType<TextBlock>(), texto => texto.Text == "Descrição do item");
            Assert.Equal("Editar item", janela.Title);
            Assert.True(janela.Achar<Button>("BotaoConfirmarItem").IsEffectivelyVisible);
            Assert.True(janela.Achar<Button>("BotaoCancelarItem").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoFecharItem").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_Tab_vai_da_quantidade_ao_valor_ao_percentual_e_aos_botoes_sem_passar_pelo_sub_total()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            var janela = Abrir(Dialogo());
            var ordem = new List<string?> { (Focado(janela) as Control)?.Name };

            for (var passo = 0; passo < 4; passo++)
            {
                Tecla(janela, PhysicalKey.Tab);
                ordem.Add((Focado(janela) as Control)?.Name);
            }

            Assert.Equal(["CampoQuantidadeNoDialogo", "CampoPrecoNoDialogo", "CampoPercentualNoDialogo", "BotaoCancelarItem", "BotaoConfirmarItem"], ordem);
            Assert.False(janela.Achar<TextBlock>("SubtotalDoItemNoDialogo").Focusable);

            janela.Close();
        });
    }

    [Fact]
    public async Task Enter_confirma_quando_o_item_vale_e_Esc_cancela()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            // Enter com campo inválido não fecha nem confirma.
            var invalido = Dialogo();
            var janelaInvalida = Abrir(invalido);
            invalido.QuantidadeTexto = "abc";
            Tecla(janelaInvalida, PhysicalKey.Enter);
            Assert.True(janelaInvalida.IsVisible);
            Assert.Null(invalido.Resultado);

            // Corrigido, o Enter confirma e a janela fecha.
            invalido.QuantidadeTexto = "5";
            Tecla(janelaInvalida, PhysicalKey.Enter);
            Assert.False(janelaInvalida.IsVisible);
            Assert.Equal(5m, invalido.Resultado!.Quantidade);

            // Esc cancela.
            var cancelado = Dialogo();
            var janelaCancelada = Abrir(cancelado);
            cancelado.QuantidadeTexto = "7";
            Tecla(janelaCancelada, PhysicalKey.Escape);
            Assert.False(janelaCancelada.IsVisible);
            Assert.Null(cancelado.Resultado);

            // Enter com o foco no botão "Cancelar" aciona o botão, não a confirmação.
            var noBotao = Dialogo();
            var janelaDoBotao = Abrir(noBotao);
            Assert.True(janelaDoBotao.Achar<Button>("BotaoCancelarItem").Focus());
            Tecla(janelaDoBotao, PhysicalKey.Enter);
            Assert.False(janelaDoBotao.IsVisible);
            Assert.Null(noBotao.Resultado);
        });
    }

    [Fact]
    public async Task Os_campos_mostram_o_erro_o_minimo_e_travam_o_botao_Confirmar()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            var modelo = Dialogo();
            var janela = Abrir(modelo);

            modelo.PrecoTexto = "79";
            AuxiliarDeInterface.Assentar();

            Assert.Contains("invalido", janela.Achar<TextBox>("CampoPrecoNoDialogo").Classes);
            Assert.DoesNotContain("invalido", janela.Achar<TextBox>("CampoQuantidadeNoDialogo").Classes);
            Assert.Equal("O preço está abaixo do mínimo permitido (mínimo R$ 80,00).", janela.Achar<TextBlock>("MensagemDeErroNoDialogo").Text);
            Assert.True(janela.Achar<TextBlock>("MensagemDeErroNoDialogo").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoConfirmarItem").IsEffectivelyEnabled);
            Assert.Equal("21", janela.Achar<TextBox>("CampoPercentualNoDialogo").Text);
            Assert.Equal("R$ 158,00", janela.Achar<TextBlock>("SubtotalDoItemNoDialogo").Text);

            modelo.PrecoTexto = "80";
            AuxiliarDeInterface.Assentar();
            Assert.False(janela.Achar<TextBlock>("MensagemDeErroNoDialogo").IsEffectivelyVisible);
            Assert.True(janela.Achar<Button>("BotaoConfirmarItem").IsEffectivelyEnabled);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sem_preco_de_tabela_o_campo_de_percentual_fica_desabilitado()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            var janela = Abrir(Dialogo(ModoDoDialogoDoItem.Incluir, semTabela: true, quantidade: "1"));

            Assert.False(janela.Achar<TextBox>("CampoPercentualNoDialogo").IsEffectivelyEnabled);
            Assert.Equal("Sem preço", janela.Achar<TextBlock>("TabelaNoDialogo").Text);
            Assert.Equal("Sem preço cadastrado", janela.Achar<TextBlock>("MinimoNoDialogo").Text);
            Assert.False(janela.Achar<Button>("BotaoConfirmarItem").IsEffectivelyEnabled);
            Assert.Equal("Incluir item", janela.Title);

            janela.Close();
        });
    }

    [Fact]
    public async Task No_modo_ver_os_campos_so_leem_e_so_ha_o_botao_Fechar()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            var modelo = Dialogo(ModoDoDialogoDoItem.Ver, desconto: 5m);
            var janela = Abrir(modelo);

            Assert.All(new[] { "CampoQuantidadeNoDialogo", "CampoPrecoNoDialogo", "CampoPercentualNoDialogo" }, nome => Assert.True(janela.Achar<TextBox>(nome).IsReadOnly, nome));
            Assert.False(janela.Achar<Button>("BotaoConfirmarItem").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoCancelarItem").IsEffectivelyVisible);
            Assert.True(janela.Achar<Button>("BotaoFecharItem").IsEffectivelyVisible);
            Assert.Same(janela.Achar<Button>("BotaoFecharItem"), Focado(janela));
            Assert.Equal("Item do pedido", janela.Title);
            Assert.Equal("Desconto do item: R$ 5,00", janela.Achar<TextBlock>("DescontoDoItemNoDialogo").Text);

            Tecla(janela, PhysicalKey.Enter);
            Assert.False(janela.IsVisible);
            Assert.Null(modelo.Resultado);
        });
    }

    // ---- layout ----

    /// <summary>Os casos de pior texto: tudo o que o diálogo pode mostrar ao mesmo tempo.</summary>
    public static TheoryData<string> Casos => new()
    {
        "editar",
        "incluir sem tabela",
        "nome longo com códigos e desconto do item",
        "todos os erros",
        "ver",
    };

    private static DialogoDoItemViewModel DoCaso(string caso) => caso switch
    {
        "incluir sem tabela" => Dialogo(ModoDoDialogoDoItem.Incluir, semTabela: true, quantidade: "1"),
        "nome longo com códigos e desconto do item" => Dialogo(nome: NomeLongo, sku: "CAFE-TORRADO-MOIDO-ESPECIAL-500G-VACUO", ean: "7891000100103", desconto: 5m),
        "todos os erros" => TodosOsErros(),
        "ver" => Dialogo(ModoDoDialogoDoItem.Ver, desconto: 5m),
        _ => Dialogo(),
    };

    private static DialogoDoItemViewModel TodosOsErros()
    {
        // Quantidade com 5 casas, valor abaixo do mínimo, percentual ilegível, e desconto do item acima do valor, todos juntos.
        var modelo = Dialogo(desconto: 150m, quantidade: "1");
        modelo.QuantidadeTexto = "1,23456";
        modelo.PrecoTexto = "5";
        modelo.PercentualTexto = "12x";

        return modelo;
    }

    [Theory]
    [MemberData(nameof(Casos))]
    public async Task A_janela_cabe_em_800_x_480_e_911_x_512_sem_rolagem_e_sem_texto_cortado(string caso)
    {
        await SessaoDeInterface.Rodar(() =>
        {
            var modelo = DoCaso(caso);
            var janela = Abrir(modelo);
            var problemas = new List<string>();

            // A altura renderizada de verdade: o conteúdo mede mais que zero e a barra de título cabe junto, no menor tamanho de janela do app.
            var altura = janela.ClientSize.Height;
            var largura = janela.ClientSize.Width;
            if (altura < 200)
            {
                problemas.Add($"{caso}: a janela renderizou só {altura:0.#} px de altura.");
            }

            foreach (var (areaLargura, areaAltura) in new[] { (800d, 480d), (911d, 512d) })
            {
                if (altura + BarraDeTitulo > areaAltura + Tolerancia || largura > areaLargura + Tolerancia)
                {
                    problemas.Add($"{caso}: {largura:0.#} x {altura:0.#} (mais {BarraDeTitulo:0} da barra de título) não cabe em {areaLargura:0} x {areaAltura:0}.");
                }
            }

            if (janela.GetVisualDescendants().OfType<ScrollViewer>().Any(rolagem => rolagem.FindAncestorOfType<TextBox>() is null))
            {
                problemas.Add($"{caso}: o diálogo tem uma rolagem.");
            }

            foreach (var controle in janela.GetVisualDescendants().OfType<Control>().Where(controle => controle.IsEffectivelyVisible && controle.Bounds.Width > 0 && controle.Bounds.Height > 0 && controle.FindAncestorOfType<TextBox>() is null))
            {
                var canto = controle.TranslatePoint(new Point(controle.Bounds.Width, controle.Bounds.Height), janela);
                if (canto is { } ponto && (ponto.Y > altura + Tolerancia || ponto.X > largura + Tolerancia))
                {
                    problemas.Add($"{caso}: {controle.GetType().Name} '{controle.Name ?? "sem nome"}' passa da borda da janela ({ponto.X:0.#} x {ponto.Y:0.#} de {largura:0.#} x {altura:0.#}).");
                }
            }

            // A linha de botões e o sub-total aparecem inteiros dentro da janela.
            var rodape = janela.Achar<Button>(modelo.SomenteLeitura ? "BotaoFecharItem" : "BotaoConfirmarItem");
            var baseDoRodape = rodape.TranslatePoint(new Point(0, rodape.Bounds.Height), janela)!.Value.Y;
            if (rodape.Bounds.Height < 20 || baseDoRodape > altura - 8 + Tolerancia)
            {
                problemas.Add($"{caso}: o botão do rodapé tem {rodape.Bounds.Height:0.#} px e termina em {baseDoRodape:0.#} de {altura:0.#}.");
            }

            problemas.AddRange(TextoCortadoNoEditorTestes.Cortados(janela, caso));
            janela.Close();
            Assert.True(problemas.Count == 0, string.Join(Environment.NewLine, problemas));
        });
    }

    [Fact]
    public async Task O_nome_longo_quebra_em_duas_linhas_e_o_texto_inteiro_fica_na_dica()
    {
        await SessaoDeInterface.Rodar(() =>
        {
            var janela = Abrir(Dialogo(nome: NomeLongo));
            var nome = janela.Achar<TextBlock>("NomeDoProdutoNoDialogo");

            Assert.Equal(NomeLongo, ToolTip.GetTip(nome));
            Assert.Equal(2, nome.MaxLines);
            Assert.True(nome.Bounds.Height > 0);
            janela.Close();
        });
    }
}
