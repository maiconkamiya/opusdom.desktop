using System.Collections.Generic;

using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.Core.Cadastros;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>
/// A14.1: o núcleo do diálogo do item, sem tela. Valor unitário e desconto em % se recalculam sobre o preço de tabela (as regras do opusdom.web), sem laço; o
/// sub-total acompanha cada digitação; texto que não é número trava "Confirmar" e nunca é descartado; preço abaixo do mínimo trava "Confirmar".
/// </summary>
public sealed class DialogoDoItemTestes
{
    private static DialogoDoItemViewModel Abrir(
        decimal? tabela = 100m,
        decimal? minimo = 80m,
        bool conferido = true,
        ModoDoDialogoDoItem modo = ModoDoDialogoDoItem.Editar,
        string quantidade = "1",
        string? preco = null,
        decimal descontoDoItem = 0m,
        string descricao = "Café Torrado 500 g")
    {
        var precoDeTabela = tabela is { } valor ? new PrecoDoItem(valor, minimo, null) : null;
        var unitario = preco ?? (precoDeTabela is null ? string.Empty : Formatacao.Moeda(precoDeTabela.Final));

        return new DialogoDoItemViewModel(
            modo,
            new DadosDoItemNoDialogo(1, "Café Torrado 500 g", "UN", "CAF-500", "7891000100103", precoDeTabela, conferido, descricao, quantidade, unitario, descontoDoItem));
    }

    // ---- desconto em %: unitário -> % ----

    [Theory]
    [InlineData("100,00", "100,00", "0")]
    [InlineData("100,00", "87,50", "12,5")]
    [InlineData("100,00", "66,67", "33,33")]
    [InlineData("100,00", "66,6667", "33,33")]
    [InlineData("100,00", "0", "100")]
    [InlineData("100,00", "120", "0")]
    [InlineData("33,33", "33,33", "0")]
    [InlineData("33,33", "29,1638", "12,5")]
    [InlineData("33,33", "29,16", "12,51")]
    [InlineData("33,33", "40", "0")]
    public void Digitar_o_valor_unitario_mostra_o_percentual_sobre_a_tabela_em_duas_casas_de_0_a_100(string tabela, string unitario, string esperado)
    {
        var dialogo = Abrir(tabela: decimal.Parse(tabela.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture), minimo: null);

        dialogo.PrecoTexto = unitario;

        Assert.Equal(esperado, dialogo.PercentualTexto);
        Assert.Equal(unitario, dialogo.PrecoTexto);
    }

    // ---- desconto em %: % -> unitário ----

    [Theory]
    [InlineData("100,00", "0", "100,00")]
    [InlineData("100,00", "12,5", "87,50")]
    [InlineData("100,00", "33,333", "66,667")]
    [InlineData("100,00", "100", "0,00")]
    [InlineData("100,00", "150", "0,00")]
    [InlineData("100,00", "-5", "100,00")]
    [InlineData("100,00", "", "100,00")]
    [InlineData("33,33", "0", "33,33")]
    [InlineData("33,33", "12,5", "29,1638")]
    [InlineData("33,33", "33,333", "22,2201")]
    [InlineData("33,33", "100", "0,00")]
    public void Digitar_o_percentual_mostra_o_valor_unitario_em_quatro_casas_e_nao_reescreve_o_percentual(string tabela, string percentual, string esperado)
    {
        var dialogo = Abrir(tabela: decimal.Parse(tabela.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture), minimo: null);

        dialogo.PercentualTexto = percentual;

        Assert.Equal(percentual, dialogo.PercentualTexto);
        Assert.Equal(esperado, dialogo.PrecoTexto);
    }

    [Fact]
    public void A_edicao_cruzada_nos_dois_sentidos_nao_entra_em_laco_nem_reescreve_o_que_a_pessoa_digita()
    {
        var dialogo = Abrir(minimo: null);

        // % -> unitário: o 33,333 fica como foi digitado (um laço o reescreveria para 33,33 com o unitário de volta).
        dialogo.PercentualTexto = "33,333";
        Assert.Equal("66,667", dialogo.PrecoTexto);
        Assert.Equal("33,333", dialogo.PercentualTexto);

        // unitário -> %: o unitário digitado fica como foi (87,5 não vira 87,50) e o % é o recalculado.
        dialogo.PrecoTexto = "87,5";
        Assert.Equal("87,5", dialogo.PrecoTexto);
        Assert.Equal("12,5", dialogo.PercentualTexto);

        // De novo no sentido contrário, a partir do que o outro campo mostrou.
        dialogo.PercentualTexto = "12,6";
        Assert.Equal("87,40", dialogo.PrecoTexto);
        Assert.Equal("12,6", dialogo.PercentualTexto);
    }

    [Fact]
    public void O_percentual_de_abertura_vem_do_valor_unitario_do_item()
    {
        Assert.Equal("0", Abrir().PercentualTexto);
        Assert.Equal("12,5", Abrir(preco: "87,50").PercentualTexto);
        Assert.Equal("0", Abrir(preco: "130,00").PercentualTexto);
    }

    [Fact]
    public void Sem_preco_de_tabela_o_percentual_fica_desabilitado_e_o_valor_unitario_e_livre()
    {
        var dialogo = Abrir(tabela: null, minimo: null, preco: string.Empty);

        Assert.False(dialogo.TemTabela);
        Assert.False(dialogo.PercentualHabilitado);
        Assert.Equal(string.Empty, dialogo.PercentualTexto);
        Assert.Equal("Sem preço", dialogo.TabelaTexto);
        Assert.Equal("Sem preço cadastrado", dialogo.MinimoTexto);

        // Sem preço o item não entra: o campo vazio é erro.
        Assert.False(dialogo.PodeConfirmar);
        Assert.True(dialogo.PrecoComErro);
        Assert.Equal("Informe o preço.", dialogo.MensagemDeErro);

        dialogo.PrecoTexto = "12,34";
        Assert.True(dialogo.PodeConfirmar);
        Assert.Equal(string.Empty, dialogo.PercentualTexto);
    }

    [Fact]
    public void Preco_de_tabela_zero_nao_serve_de_base_para_o_desconto()
    {
        var dialogo = Abrir(tabela: 0m, minimo: null, preco: "5,00");

        Assert.False(dialogo.PercentualHabilitado);
        Assert.Equal(string.Empty, dialogo.PercentualTexto);
    }

    // ---- sub-total ----

    [Fact]
    public void O_sub_total_acompanha_cada_digitacao_com_a_mesma_conta_do_pedido_e_nao_se_edita()
    {
        var dialogo = Abrir(minimo: null, descontoDoItem: 10m);

        Assert.Equal("R$ 90,00", dialogo.SubtotalTexto);
        dialogo.QuantidadeTexto = "3";
        Assert.Equal("R$ 290,00", dialogo.SubtotalTexto);
        dialogo.PrecoTexto = "33,3333";
        Assert.Equal("R$ 90,00", dialogo.SubtotalTexto);
        dialogo.PercentualTexto = "50";
        Assert.Equal("R$ 140,00", dialogo.SubtotalTexto);

        // Quantidade ilegível: a conta usa 0 e o texto fica como está.
        dialogo.QuantidadeTexto = "x";
        Assert.Equal("R$ 0,00", dialogo.SubtotalTexto);
        Assert.Equal("x", dialogo.QuantidadeTexto);

        // O arredondamento é o do pedido (meio para longe do zero, 2 casas).
        var semDesconto = Abrir(minimo: null, preco: "0,335", quantidade: "3");
        Assert.Equal("R$ 1,01", semDesconto.SubtotalTexto);

        // O sub-total é só leitura para quem usa o view model: não há como gravar nele de fora.
        Assert.False(typeof(DialogoDoItemViewModel).GetProperty(nameof(DialogoDoItemViewModel.SubtotalTexto))!.SetMethod!.IsPublic);
    }

    [Fact]
    public void O_desconto_em_reais_do_item_aparece_so_para_ler_e_nao_vai_ao_resultado()
    {
        var com = Abrir(descontoDoItem: 5m);
        var sem = Abrir();

        Assert.True(com.TemDescontoDoItem);
        Assert.Equal("Desconto do item: R$ 5,00", com.DescontoDoItemTexto);
        Assert.False(sem.TemDescontoDoItem);

        com.QuantidadeTexto = "2";
        com.ConfirmarCommand.Execute(null);
        Assert.Equal(new ResultadoDoDialogoDoItem(2m, 100m, "Café Torrado 500 g"), com.Resultado);

        // Se a quantidade cai e o desconto passa do valor do item, o erro da regra do pedido trava o "Confirmar".
        var excedido = Abrir(descontoDoItem: 150m, minimo: null);
        Assert.False(excedido.PodeConfirmar);
        Assert.Equal("O desconto não pode passar do valor do item.", excedido.MensagemDeErro);
    }

    // ---- texto inválido ----

    [Theory]
    [InlineData("quantidade", "abc", "A quantidade não é um número válido.")]
    [InlineData("quantidade", "", "Informe a quantidade.")]
    [InlineData("quantidade", "0", "A quantidade deve ser maior que zero.")]
    [InlineData("quantidade", "1,23456", "A quantidade aceita no máximo 4 casas decimais.")]
    [InlineData("preco", "abc", "O preço não é um número válido.")]
    [InlineData("preco", "", "Informe o preço.")]
    [InlineData("preco", "100,12345", "O preço aceita no máximo 4 casas decimais.")]
    [InlineData("percentual", "12x", "O desconto não é um número válido.")]
    public void Texto_que_nao_e_numero_fica_em_erro_trava_o_Confirmar_e_nao_e_descartado(string campo, string texto, string mensagem)
    {
        var dialogo = Abrir();
        var precoAntes = dialogo.PrecoTexto;
        var percentualAntes = dialogo.PercentualTexto;

        switch (campo)
        {
            case "quantidade":
                dialogo.QuantidadeTexto = texto;
                Assert.True(dialogo.QuantidadeComErro);
                Assert.Equal(texto, dialogo.QuantidadeTexto);
                break;
            case "preco":
                dialogo.PrecoTexto = texto;
                Assert.True(dialogo.PrecoComErro);
                Assert.Equal(texto, dialogo.PrecoTexto);
                break;
            default:
                dialogo.PercentualTexto = texto;
                Assert.True(dialogo.PercentualComErro);
                Assert.Equal(texto, dialogo.PercentualTexto);

                // Percentual ilegível não recalcula o valor unitário.
                Assert.Equal(precoAntes, dialogo.PrecoTexto);
                break;
        }

        Assert.False(dialogo.PodeConfirmar);
        Assert.False(dialogo.ConfirmarCommand.CanExecute(null));
        Assert.Contains(mensagem, dialogo.MensagemDeErro);
        Assert.True(dialogo.TemMensagemDeErro);

        dialogo.ConfirmarCommand.Execute(null);
        Assert.Null(dialogo.Resultado);

        // Corrigido o texto, o diálogo volta a valer.
        dialogo.QuantidadeTexto = "1";
        dialogo.PrecoTexto = precoAntes;
        dialogo.PercentualTexto = percentualAntes;
        Assert.True(dialogo.PodeConfirmar);
        Assert.Equal(string.Empty, dialogo.MensagemDeErro);
    }

    [Fact]
    public void A_descricao_vazia_ou_longa_demais_trava_o_Confirmar()
    {
        var dialogo = Abrir();

        dialogo.DescricaoTexto = "   ";
        Assert.False(dialogo.PodeConfirmar);
        Assert.True(dialogo.DescricaoComErro);
        Assert.Equal("A descrição do item não pode ficar vazia.", dialogo.MensagemDeErro);

        dialogo.DescricaoTexto = new string('a', 121);
        Assert.False(dialogo.PodeConfirmar);
        Assert.Equal("A descrição do item passa de 120 caracteres.", dialogo.MensagemDeErro);

        dialogo.DescricaoTexto = "  Café (lote 7)  ";
        Assert.True(dialogo.PodeConfirmar);
        dialogo.ConfirmarCommand.Execute(null);
        Assert.Equal("Café (lote 7)", dialogo.Resultado!.Descricao);
    }

    // ---- preço mínimo ----

    [Fact]
    public void Preco_abaixo_do_minimo_trava_o_Confirmar_com_a_mensagem_e_o_minimo_exato_libera()
    {
        var dialogo = Abrir();
        Assert.Equal("Mínimo R$ 80,00", dialogo.MinimoTexto);

        dialogo.PrecoTexto = "79,99";
        Assert.False(dialogo.PodeConfirmar);
        Assert.True(dialogo.PrecoComErro);
        Assert.True(dialogo.AbaixoDoMinimo);
        Assert.Equal("O preço está abaixo do mínimo permitido (mínimo R$ 80,00).", dialogo.MensagemDeErro);
        Assert.False(dialogo.ConfirmarCommand.CanExecute(null));

        // Pelo percentual: 20,01% dá 79,9900; 20% dá exatamente o mínimo.
        dialogo.PercentualTexto = "20,01";
        Assert.Equal("79,99", dialogo.PrecoTexto);
        Assert.False(dialogo.PodeConfirmar);
        dialogo.PercentualTexto = "20";
        Assert.Equal("80,00", dialogo.PrecoTexto);
        Assert.True(dialogo.PodeConfirmar);
        Assert.False(dialogo.AbaixoDoMinimo);
        Assert.False(dialogo.PrecoComErro);
    }

    [Fact]
    public void Sem_minimo_ou_sem_conferir_a_tabela_o_preco_baixo_nao_bloqueia()
    {
        var semMinimo = Abrir(minimo: null, preco: "1,00");
        Assert.Equal("Sem mínimo", semMinimo.MinimoTexto);
        Assert.True(semMinimo.PodeConfirmar);

        var semConferir = Abrir(conferido: false, preco: "1,00");
        Assert.Equal(string.Empty, semConferir.MinimoTexto);
        Assert.True(semConferir.PodeConfirmar);
    }

    // ---- modos, textos e resultado ----

    [Fact]
    public void Os_textos_do_produto_vem_do_cadastro_e_da_tabela()
    {
        var dialogo = Abrir();

        Assert.Equal("ID 1 · UN", dialogo.IdEUnidadeTexto);
        Assert.Equal("SKU CAF-500 · Cód. barras 7891000100103", dialogo.CodigosTexto);
        Assert.Equal("Tabela R$ 100,00", dialogo.TabelaTexto);
        Assert.Equal("Mínimo R$ 80,00", dialogo.MinimoTexto);
        Assert.Equal("Café Torrado 500 g", dialogo.Nome);
        Assert.Equal("Editar item", dialogo.Titulo);
        Assert.Equal("Incluir item", Abrir(modo: ModoDoDialogoDoItem.Incluir).Titulo);
        Assert.Equal("Item do pedido", Abrir(modo: ModoDoDialogoDoItem.Ver).Titulo);

        var semCodigos = new DialogoDoItemViewModel(ModoDoDialogoDoItem.Editar, new DadosDoItemNoDialogo(7, "Produto sem códigos", null, null, " ", null, true, "Produto sem códigos", "1", "5,00", 0m));
        Assert.Equal(string.Empty, semCodigos.CodigosTexto);
        Assert.Equal("ID 7", semCodigos.IdEUnidadeTexto);
    }

    [Fact]
    public void Confirmar_devolve_quantidade_valor_e_descricao_lidos_e_pede_para_fechar()
    {
        var dialogo = Abrir();
        var fechou = 0;
        dialogo.FecharSolicitado += () => fechou++;

        dialogo.QuantidadeTexto = "1.250,5";
        dialogo.PercentualTexto = "10";
        dialogo.ConfirmarCommand.Execute(null);

        Assert.Equal(new ResultadoDoDialogoDoItem(1250.5m, 90m, "Café Torrado 500 g"), dialogo.Resultado);
        Assert.Equal(1, fechou);
    }

    [Fact]
    public void Cancelar_fecha_sem_resultado()
    {
        var dialogo = Abrir();
        var fechou = 0;
        dialogo.FecharSolicitado += () => fechou++;

        dialogo.QuantidadeTexto = "9";
        dialogo.CancelarCommand.Execute(null);

        Assert.Null(dialogo.Resultado);
        Assert.Equal(1, fechou);
    }

    [Fact]
    public void No_modo_ver_os_campos_so_leem_e_nada_se_confirma()
    {
        var dialogo = Abrir(modo: ModoDoDialogoDoItem.Ver);

        Assert.True(dialogo.SomenteLeitura);
        Assert.False(dialogo.Editavel);
        Assert.False(dialogo.PercentualHabilitado);
        Assert.False(dialogo.PodeConfirmar);
        Assert.False(dialogo.ConfirmarCommand.CanExecute(null));
        dialogo.ConfirmarCommand.Execute(null);
        Assert.Null(dialogo.Resultado);
    }

    [Fact]
    public void Os_calculos_estaticos_seguem_as_regras_do_opusdom_web()
    {
        var casos = new List<(decimal Tabela, decimal Unitario, decimal Percentual)>
        {
            (100m, 87.5m, 12.5m),
            (100m, 100m, 0m),
            (100m, 130m, 0m),
            (100m, -5m, 100m),
            (3m, 2m, 33.33m),
        };
        foreach (var (tabela, unitario, percentual) in casos)
        {
            Assert.Equal(percentual, DialogoDoItemViewModel.PercentualDoDesconto(tabela, unitario));
        }

        Assert.Equal(66.667m, DialogoDoItemViewModel.UnitarioComDesconto(100m, 33.333m));
        Assert.Equal(29.1638m, DialogoDoItemViewModel.UnitarioComDesconto(33.33m, 12.5m));
        Assert.Equal(0m, DialogoDoItemViewModel.UnitarioComDesconto(100m, 500m));
        Assert.Equal(100m, DialogoDoItemViewModel.UnitarioComDesconto(100m, -10m));
    }
}
