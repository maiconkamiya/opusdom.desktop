using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Pedidos;
using Opusdom.Desktop.Core.Testes;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>Um teste que só gera arquivos quando <c>OPUSDOM_DESKTOP_CAPTURAS_DIR</c> aponta uma pasta; sem ela é PULADO, dito, nunca "passou" sem ter rodado.</summary>
public sealed class FatoComCapturaAttribute : FactAttribute
{
    public FatoComCapturaAttribute()
    {
        if (string.IsNullOrWhiteSpace(CapturaDaJanelaTestes.PastaDeSaida))
        {
            Skip = $"Gera a captura de tela só quando {CapturaDaJanelaTestes.VariavelDaPasta} aponta uma pasta.";
        }
    }
}

/// <summary>
/// As capturas de tela: <c>a0-login.png</c> (a tela de login preenchida com dados fictícios), <c>a0-inicial.png</c> (a tela inicial da usuária
/// "Ana Souza" na "Loja Demonstração", conectada) e, da A1, <c>a1-clientes.png</c> e <c>a1-produtos.png</c> (as telas com os cadastros fictícios baixados).
/// COMO RODAR (a pasta tem de ser um caminho absoluto: o teste roda dentro da pasta de saída do build):
/// <c>OPUSDOM_DESKTOP_CAPTURAS_DIR=$PWD/docs/capturas dotnet test tests/Opusdom.Desktop.App.Testes -c Release --filter CapturaDaJanelaTestes</c>.
/// </summary>
public sealed class CapturaDaJanelaTestes
{
    /// <summary>O nome da variável de ambiente com a pasta de saída.</summary>
    public const string VariavelDaPasta = "OPUSDOM_DESKTOP_CAPTURAS_DIR";

    public static string? PastaDeSaida => Environment.GetEnvironmentVariable(VariavelDaPasta);

    [FatoComCaptura]
    public async Task Gera_a_captura_da_tela_de_login()
    {
        var pasta = PastaDeSaida!;
        Directory.CreateDirectory(pasta);

        await SessaoDeInterface.Rodar(() =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = ambiente.Abrir();
            janela.Width = 1100;
            janela.Height = 720;
            janela.Achar<TextBox>("CampoEmpresa").Text = "loja-demo";
            janela.Achar<TextBox>("CampoEmail").Text = "ana@demonstracao.test";
            janela.Achar<TextBox>("CampoSenha").Text = "senha-ficticia";
            AuxiliarDeInterface.Assentar();

            janela.CaptureRenderedFrame()!.Save(Path.Combine(pasta, "a0-login.png"), PngBitmapEncoderOptions.Default);
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_tela_inicial()
    {
        var pasta = PastaDeSaida!;
        Directory.CreateDirectory(pasta);

        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Nucleo.ConfigurarLoginNormal();
            await ambiente.Nucleo.EntrarComoAnaAsync();
            var janela = ambiente.Abrir();
            janela.Width = 1100;
            janela.Height = 720;
            await janela.ViewModelDaJanela.IniciarAsync();
            AuxiliarDeInterface.Assentar();

            janela.CaptureRenderedFrame()!.Save(Path.Combine(pasta, "a0-inicial.png"), PngBitmapEncoderOptions.Default);
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_tela_de_clientes()
    {
        var pasta = PastaDeSaida!;
        Directory.CreateDirectory(pasta);

        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await CadastrosTestes.AbrirComDadosAsync(ambiente);
            janela.Width = 1100;
            janela.Height = 720;
            janela.Achar<ListBox>("ListaDeClientes").SelectedIndex = 0;
            AuxiliarDeInterface.Assentar();
            Assert.NotNull(inicial.Clientes.Detalhe);

            janela.CaptureRenderedFrame()!.Save(Path.Combine(pasta, "a1-clientes.png"), PngBitmapEncoderOptions.Default);
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_tela_de_produtos()
    {
        var pasta = PastaDeSaida!;
        Directory.CreateDirectory(pasta);

        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await CadastrosTestes.AbrirComDadosAsync(ambiente);
            janela.Width = 1100;
            janela.Height = 720;
            janela.Achar<Button>("BotaoNavegacaoProdutos").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();
            janela.Achar<ListBox>("ListaDeProdutos").SelectedItem = inicial.Produtos.Resultados.First(item => item.Titulo.StartsWith("Café", StringComparison.Ordinal));
            AuxiliarDeInterface.Assentar();
            Assert.NotNull(inicial.Produtos.Detalhe);

            janela.CaptureRenderedFrame()!.Save(Path.Combine(pasta, "a1-produtos.png"), PngBitmapEncoderOptions.Default);
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_lista_de_pedidos()
    {
        var pasta = PastaDeSaida!;
        Directory.CreateDirectory(pasta);

        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await CadastrosTestes.AbrirComDadosAsync(ambiente);
            GravarPedidosDeDemonstracao(ambiente);
            inicial.IrParaPedidos();
            janela.Width = 1100;
            janela.Height = 720;
            await inicial.Pedidos.BuscarAgoraAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal(4, inicial.Pedidos.Resultados.Count);

            janela.CaptureRenderedFrame()!.Save(Path.Combine(pasta, "a2-pedidos.png"), PngBitmapEncoderOptions.Default);
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_do_editor_de_pedido()
    {
        var pasta = PastaDeSaida!;
        Directory.CreateDirectory(pasta);

        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await CadastrosTestes.AbrirComDadosAsync(ambiente);
            var pedido = PedidosTestes.GravarPedidoValido(ambiente, original => original with
            {
                Observacao = "Entregar no período da manhã.",
                Frete = 35m,
                Desconto = 50m,
                DataPrevista = new DateOnly(2026, 12, 4),
                Itens =
                [
                    new ItemDoPedidoLocal(1, "Café Torrado 500 g", "UN", 12m, 100m, 0m),
                    new ItemDoPedidoLocal(2, "Açúcar Cristal 1 kg", "UN", 20m, 7.9m, 0m),
                    new ItemDoPedidoLocal(3, "Arroz Agulhinha 5 kg", "PC", 10m, 29.9m, 15m),
                ],
            });
            inicial.IrParaPedidos();
            janela.Width = 1100;
            janela.Height = 720;
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
            Assert.Empty(editor.Problemas);
            Assert.Equal("Mínimo R$ 80,00", editor.Itens[0].MinimoTexto);
            AuxiliarDeInterface.Assentar();

            janela.CaptureRenderedFrame()!.Save(Path.Combine(pasta, "a2-editor.png"), PngBitmapEncoderOptions.Default);
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_fila_de_envio()
    {
        var pasta = PastaDeSaida!;
        Directory.CreateDirectory(pasta);

        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, _) = await EnvioTestes.AbrirComFilaAsync(ambiente);
            janela.Width = 1100;
            janela.Height = 720;
            AuxiliarDeInterface.Assentar();
            Assert.Equal("1 pedido na fila", janela.Achar<TextBlock>("TextoDaFilaDeEnvio").Text);
            Assert.Equal(7, inicial.Pedidos.Resultados.Count);

            janela.CaptureRenderedFrame()!.Save(Path.Combine(pasta, "a3-fila.png"), PngBitmapEncoderOptions.Default);
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_do_pedido_recusado()
    {
        var pasta = PastaDeSaida!;
        Directory.CreateDirectory(pasta);

        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await EnvioTestes.AbrirComFilaAsync(ambiente);
            janela.Width = 1100;
            janela.Height = 720;
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, cenario.Recusado.Id);
            AuxiliarDeInterface.Assentar();
            Assert.True(editor.EstaRecusado);

            janela.CaptureRenderedFrame()!.Save(Path.Combine(pasta, "a3-recusado.png"), PngBitmapEncoderOptions.Default);
            janela.Close();
        });
    }

    /// <summary>
    /// O cenário das capturas da A4: quatro pedidos enviados e, depois de dez minutos, a retaguarda muda três (um pendente passa a bloqueado, um
    /// bloqueado é liberado e um montado é concluído) e o app consulta o servidor.
    /// </summary>
    private static async Task<(JanelaPrincipal Janela, InicialViewModel Inicial, CenarioDoAcompanhamento Cenario)> AbrirComMudancasAsync(AmbienteDeApp ambiente)
    {
        var (janela, inicial, cenario) = await AcompanhamentoTestes.AbrirComEnviadosAsync(ambiente);
        ambiente.ServidorDePedidos.MudarStatus(cenario.Pendente.Id, StatusDoServidor.Bloqueado, "Limite de crédito excedido");
        ambiente.ServidorDePedidos.MudarStatus(cenario.BloqueadoUm.Id, StatusDoServidor.Montado);
        ambiente.ServidorDePedidos.MudarStatus(cenario.Montado.Id, StatusDoServidor.Concluido);
        ambiente.Nucleo.Relogio.Avancar(TimeSpan.FromMinutes(10));
        var resultado = await ambiente.Acompanhamento.Agendamento.AtualizarAgoraAsync();
        Assert.Equal(3, resultado.Mudaram);
        await EnvioTestes.AssentarAsync(inicial);

        return (janela, inicial, cenario);
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_do_acompanhamento()
    {
        var pasta = PastaDeSaida!;
        Directory.CreateDirectory(pasta);

        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, _) = await AbrirComMudancasAsync(ambiente);
            janela.Width = 1100;
            janela.Height = 720;
            inicial.Pedidos.FiltroSelecionado = inicial.Pedidos.Filtros.Single(opcao => opcao.Nome == "Aguardando liberação");
            await EnvioTestes.AssentarAsync(inicial);
            Assert.Equal(2, inicial.Pedidos.Resultados.Count);
            Assert.Equal("2 aguardando liberação", janela.Achar<TextBlock>("TextoDoAguardandoLiberacao").Text);
            Assert.Equal("3 pedidos mudaram de status", janela.Achar<TextBlock>("TextoDaFaixaDeMudancaDeStatus").Text);
            Assert.Single(inicial.Pedidos.Resultados, linha => linha.MudancaNaoVista);

            janela.CaptureRenderedFrame()!.Save(Path.Combine(pasta, "a4-acompanhamento.png"), PngBitmapEncoderOptions.Default);
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_do_detalhe_do_pedido_acompanhado()
    {
        var pasta = PastaDeSaida!;
        Directory.CreateDirectory(pasta);

        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await AbrirComMudancasAsync(ambiente);
            janela.Width = 1100;
            janela.Height = 720;
            await PedidosTestes.AbrirEditorAsync(inicial, cenario.BloqueadoUm.Id);
            ambiente.Nucleo.Relogio.Avancar(TimeSpan.FromMinutes(5));
            inicial.Pedidos.AtualizarTextosDeEspera();
            AuxiliarDeInterface.Assentar();
            Assert.StartsWith("Mudou de Bloqueado para Montado em ", janela.Achar<TextBlock>("TextoDaMudancaDeStatus").Text, StringComparison.Ordinal);
            Assert.Equal("Atualizado há 5 min", janela.Achar<TextBlock>("TextoDaAtualizacaoDoStatus").Text);

            janela.CaptureRenderedFrame()!.Save(Path.Combine(pasta, "a4-detalhe.png"), PngBitmapEncoderOptions.Default);
            janela.Close();
        });
    }

    /// <summary>Um pedido fictício completo da "Loja Demonstração", com os campos da A6, aberto no editor em abas.</summary>
    private static async Task<(Window Janela, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel Editor)> AbrirPedidoEmAbasAsync(AmbienteDeApp ambiente, double altura = 720, double largura = 1100, ItemDoPedidoLocal[]? itens = null)
    {
        var (janela, inicial) = await CadastrosTestes.AbrirComDadosAsync(ambiente);
        var pedido = PedidosTestes.GravarPedidoValido(ambiente, original => original with
        {
            TipoCobrancaId = 2,
            PlanoPagamentoId = 2,
            TransportadoraId = 5,
            FreteModalidade = 1,
            IndicadorPresenca = 1,
            NaturezaOperacao = "Venda de mercadoria",
            Especie = "Caixas",
            Volume = 12,
            PesoBruto = 148.5m,
            PesoLiquido = 140m,
            Frete = 35m,
            Desconto = 50m,
            DataPrevista = new DateOnly(2026, 12, 4),
            Observacao = "Entregar no período da manhã.",
            InfoAdicionais = "Pedido conferido com o cliente por telefone. Mercadoria com seguro contratado.",
            Itens = itens is not null
                ? [.. itens]
                :
                [
                    new ItemDoPedidoLocal(1, "Café Torrado 500 g", "UN", 12m, 100m, 0m),
                    new ItemDoPedidoLocal(2, "Açúcar Cristal 1 kg", "UN", 20m, 7.9m, 0m),
                    new ItemDoPedidoLocal(3, "Arroz Agulhinha 5 kg", "PC", 10m, 29.9m, 15m),
                ],
        });
        inicial.IrParaPedidos();
        janela.Width = largura;
        janela.Height = altura;
        var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
        Assert.Empty(editor.Problemas);

        return (janela, editor);
    }

    private static void SalvarCaptura(Window janela, string nome)
    {
        var pasta = PastaDeSaida!;
        Directory.CreateDirectory(pasta);
        janela.CaptureRenderedFrame()!.Save(Path.Combine(pasta, nome), PngBitmapEncoderOptions.Default);
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_aba_Cabecalho_do_pedido()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaCabecalho);
            Assert.False(string.IsNullOrEmpty(editor.TransportadoraNome));
            SalvarCaptura(janela, "a6-cabecalho.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_aba_Itens_do_pedido()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaItens);
            SalvarCaptura(janela, "a6-itens.png");
            janela.Close();
        });
    }

    // ---- A12: sub-abas do Cabeçalho e editor sem barra de rolagem ----

    private static readonly (int SubAba, string Arquivo)[] SubAbasParaCaptura =
    [
        (Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.SubAbaCliente, "a12-cabecalho-cliente.png"),
        (Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.SubAbaCondicoes, "a12-cabecalho-condicoes.png"),
        (Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.SubAbaEntrega, "a12-cabecalho-entrega.png"),
        (Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.SubAbaTransporte, "a12-cabecalho-transporte.png"),
        (Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.SubAbaFiscal, "a12-cabecalho-fiscal.png"),
        (Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.SubAbaFreteEDesconto, "a12-cabecalho-frete-e-desconto.png"),
    ];

    [FatoComCaptura]
    public async Task Gera_as_capturas_de_cada_sub_aba_do_Cabecalho_em_1100_por_720()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
            foreach (var (subAba, arquivo) in SubAbasParaCaptura)
            {
                PedidosTestes.IrParaSubAba(editor, subAba);
                SalvarCaptura(janela, arquivo);
            }

            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_as_capturas_da_aba_Itens_com_poucos_e_com_muitos_itens()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaItens);
            SalvarCaptura(janela, "a12-itens-poucos.png");
            janela.Close();
        });

        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente, itens: ItensParaCapturaDeRolagem(14));
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaItens);
            Assert.Equal(14, editor.Itens.Count);
            SalvarCaptura(janela, "a12-itens-muitos.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_as_capturas_das_abas_Produto_e_Observacoes_em_1100_por_720()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaProduto);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            SalvarCaptura(janela, "a12-produto.png");
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaObservacoes);
            SalvarCaptura(janela, "a12-observacoes.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_do_pedido_recusado_sem_barra_de_rolagem()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await EnvioTestes.AbrirComFilaAsync(ambiente);
            janela.Width = 1100;
            janela.Height = 720;
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, cenario.Recusado.Id);
            AuxiliarDeInterface.Assentar();
            Assert.True(editor.EstaRecusado);
            SalvarCaptura(janela, "a12-recusado.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_as_capturas_do_tamanho_minimo_900_por_680()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente, altura: 680, largura: 900);
            PedidosTestes.IrParaSubAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.SubAbaCliente);
            SalvarCaptura(janela, "a12-900x680-cliente.png");
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaItens);
            SalvarCaptura(janela, "a12-900x680-itens.png");
            janela.Close();
        });
    }

    // ---- A13: editor responsivo (densidade compacta, padrão e ampla) ----

    [FatoComCaptura]
    public async Task Gera_as_capturas_do_editor_responsivo_em_cada_tamanho()
    {
        foreach (var (largura, altura) in new[] { (1440, 900), (1100, 720), (911, 512), (800, 480) })
        {
            await SessaoDeInterface.Rodar(async () =>
            {
                using var ambiente = new AmbienteDeApp();
                var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente, altura: altura, largura: largura);
                PedidosTestes.IrParaSubAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.SubAbaCliente);
                SalvarCaptura(janela, $"a13-cliente-{largura}x{altura}.png");
                PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaItens);
                SalvarCaptura(janela, $"a13-itens-{largura}x{altura}.png");
                janela.Close();
            });
        }
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_do_pedido_recusado_em_900_por_680()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await EnvioTestes.AbrirComFilaAsync(ambiente);
            janela.Width = 900;
            janela.Height = 680;
            var editor = await PedidosTestes.AbrirEditorAsync(inicial, cenario.Recusado.Id);
            AuxiliarDeInterface.Assentar();
            Assert.True(editor.EstaRecusado);
            SalvarCaptura(janela, "a13-recusado-900x680.png");
            janela.Close();
        });
    }

    /// <summary>A13.1: a aba Itens do pedido na fila, enviado e recusado nos três tamanhos mais apertados, com três itens. A tabela mostra ao menos uma linha.</summary>
    [FatoComCaptura]
    public async Task Gera_as_capturas_da_aba_Itens_na_fila_enviado_e_recusado_nos_tamanhos_apertados()
    {
        foreach (var (estado, nome) in new[] { (EditorResponsivoTestes.Estado.NaFila, "na-fila"), (EditorResponsivoTestes.Estado.Enviado, "enviado"), (EditorResponsivoTestes.Estado.Recusado, "recusado") })
        {
            foreach (var (largura, altura) in new[] { (1093, 535), (911, 512), (800, 480) })
            {
                await SessaoDeInterface.Rodar(async () =>
                {
                    using var ambiente = new AmbienteDeApp();
                    var (janela, _, editor) = await EditorResponsivoTestes.AbrirAsync(ambiente, estado, ajustar: pedido => pedido with { Itens = [.. ItensParaCapturaDeRolagem(3)] });
                    janela.Width = largura;
                    janela.Height = altura;
                    AuxiliarDeInterface.Assentar();
                    AuxiliarDeInterface.Assentar();
                    PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaItens);
                    AuxiliarDeInterface.Assentar();
                    SalvarCaptura(janela, $"a13-itens-{nome}-{largura}x{altura}.png");
                    janela.Close();
                });
            }
        }
    }

    private static ItemDoPedidoLocal[] ItensParaCapturaDeRolagem(int quantidade)
    {
        var modelos = new[]
        {
            new ItemDoPedidoLocal(1, "Café Torrado 500 g", "UN", 12m, 100m, 0m),
            new ItemDoPedidoLocal(2, "Açúcar Cristal 1 kg", "UN", 20m, 7.9m, 0m),
            new ItemDoPedidoLocal(3, "Arroz Agulhinha 5 kg", "PC", 10m, 29.9m, 15m),
            new ItemDoPedidoLocal(4, "Feijão Carioca 1 kg", "UN", 8m, 9.5m, 0m),
        };

        return [.. Enumerable.Range(0, quantidade).Select(indice => modelos[indice % modelos.Length])];
    }

    // ---- A10: pesquisa em diálogo e linha de entrada de item ----

    private static async Task CapturarPesquisaDePessoaAsync(string arquivo, ModoDePesquisaDePessoa modo, string texto, string inicioDoSelecionado)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);
            var modelo = new PesquisaDePessoaViewModel(
                ambiente.Cadastros.Catalogo,
                modo,
                texto,
                TimeSpan.Zero,
                modo == ModoDePesquisaDePessoa.Cliente ? _ => Task.FromResult<long?>(null) : null);
            var pesquisa = new JanelaDePesquisa(modelo);
            pesquisa.Show();
            await modelo.AguardarBuscaAsync();
            modelo.Selecionado = modelo.Resultados.OfType<ItemDeCliente>().First(item => item.Titulo.StartsWith(inicioDoSelecionado, StringComparison.Ordinal));
            AuxiliarDeInterface.Assentar();
            SalvarCaptura(pesquisa, arquivo);
            pesquisa.Close();
            janela.Close();
        });
    }

    [FatoComCaptura]
    public Task Gera_a_captura_da_pesquisa_de_cliente() => CapturarPesquisaDePessoaAsync("a10-pesquisa-cliente.png", ModoDePesquisaDePessoa.Cliente, string.Empty, "Mercearia");

    [FatoComCaptura]
    public Task Gera_a_captura_da_pesquisa_de_transportadora() => CapturarPesquisaDePessoaAsync("a10-pesquisa-transportadora.png", ModoDePesquisaDePessoa.Transportadora, string.Empty, "Distribuidora");

    [FatoComCaptura]
    public Task Gera_a_captura_da_pesquisa_de_fornecedor() => CapturarPesquisaDePessoaAsync("a10-pesquisa-fornecedor.png", ModoDePesquisaDePessoa.Fornecedor, string.Empty, "Padaria");

    [FatoComCaptura]
    public async Task Gera_a_captura_da_pesquisa_de_produto()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, _) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
            var modelo = new PesquisaDeProdutoViewModel(
                texto => Opusdom.Desktop.App.Pedidos.BuscaDeProdutosComPreco.Buscar(ambiente.Pedidos, texto, 1, 1, PesquisaEmDialogoViewModel.LimiteDeResultados),
                string.Empty,
                TimeSpan.Zero);
            var pesquisa = new JanelaDePesquisa(modelo);
            pesquisa.Show();
            await modelo.AguardarBuscaAsync();
            modelo.Selecionado = modelo.Resultados.OfType<Opusdom.Desktop.App.Pedidos.LinhaDoProdutoDaAba>().First(linha => linha.Id == 3);
            AuxiliarDeInterface.Assentar();
            SalvarCaptura(pesquisa, "a10-pesquisa-produto.png");
            pesquisa.Close();
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_linha_de_entrada_com_produto_achado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaItens);
            editor.IdDoProdutoTexto = "4";
            await editor.ConfirmarProdutoDaEntradaCommand.ExecuteAsync(null);
            editor.QuantidadeDaEntradaTexto = "6";
            editor.DescontoDaEntradaTexto = "2,50";
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Feijão Carioca 1 kg · UN", janela.Achar<TextBlock>("TextoDoProdutoDaEntrada").Text);
            SalvarCaptura(janela, "a10-entrada-produto-achado.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_linha_de_entrada_com_erro()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaItens);
            editor.IdDoProdutoTexto = "99";
            await editor.ConfirmarProdutoDaEntradaCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Produto 99 não encontrado neste computador.", janela.Achar<TextBlock>("MensagemDaEntradaDeItem").Text);
            SalvarCaptura(janela, "a10-entrada-erro.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_aba_Itens_com_itens_lancados_pela_linha_de_entrada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaItens);
            await PedidosTestes.AdicionarProdutoPelaEntradaAsync(editor, 4, quantidade: "6", preco: "9,80", desconto: "2,50");
            Assert.Equal(4, editor.Itens.Count);
            SalvarCaptura(janela, "a10-itens.png");
            janela.Close();
        });
    }

    // ---- A11: campo ID do cliente no pedido ----

    /// <summary>Abre um pedido novo da "Loja Demonstração" (Matriz escolhida, sem cliente) na aba Cabeçalho, com a janela larga como a do app.</summary>
    private static async Task<(Window Janela, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel Editor)> AbrirPedidoNovoParaCapturaAsync(AmbienteDeApp ambiente)
    {
        var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente);
        janela.Width = 1100;
        janela.Height = 720;
        janela.Achar<Button>("BotaoNovoPedido").Command!.Execute(null);
        AuxiliarDeInterface.Assentar();
        var editor = Assert.IsType<Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel>(inicial.Pedidos.Editor);
        await editor.AguardarAsync();
        editor.EmpresaSelecionada = editor.Empresas.First(opcao => opcao.Id == 1);
        PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaCabecalho);

        return (janela, editor);
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_do_campo_ID_do_cliente_com_cliente_achado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoNovoParaCapturaAsync(ambiente);
            editor.IdDoClienteTexto = "1";
            await editor.ConfirmarClienteDoCampoCommand.ExecuteAsync(null);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Mercearia Boa Vista Ltda", janela.Achar<TextBlock>("NomeDoClienteDoPedido").Text);
            SalvarCaptura(janela, "a11-campo-cliente-achado.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_do_campo_ID_do_cliente_com_erro()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoNovoParaCapturaAsync(ambiente);
            editor.IdDoClienteTexto = "99";
            await editor.ConfirmarClienteDoCampoCommand.ExecuteAsync(null);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            Assert.Equal("Cliente 99 não encontrado neste computador.", janela.Achar<TextBlock>("MensagemDoClienteDoPedido").Text);
            SalvarCaptura(janela, "a11-campo-cliente-erro.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public Task Gera_a_captura_da_pesquisa_de_cliente_aberta_por_CPF() => CapturarPesquisaDePessoaAsync("a11-pesquisa-por-cpf.png", ModoDePesquisaDePessoa.Cliente, "529.982.247-25", "Ana");

    [FatoComCaptura]
    public Task Gera_a_captura_da_pesquisa_de_cliente_aberta_por_CNPJ() => CapturarPesquisaDePessoaAsync("a11-pesquisa-por-cnpj.png", ModoDePesquisaDePessoa.Cliente, "11.444.777/0001-61", "Mercearia");

    [FatoComCaptura]
    public Task Gera_a_captura_da_pesquisa_de_cliente_aberta_por_razao_social() => CapturarPesquisaDePessoaAsync("a11-pesquisa-por-razao-social.png", ModoDePesquisaDePessoa.Cliente, "distribuidora", "Distribuidora");

    [FatoComCaptura]
    public async Task Gera_a_captura_da_aba_Produto_do_pedido()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaProduto);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();
            SalvarCaptura(janela, "a6-produto.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_aba_Observacoes_do_pedido()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaObservacoes);
            SalvarCaptura(janela, "a6-observacoes.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_pesquisa_de_cliente_sem_resultado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);
            janela.Width = 1100;
            janela.Height = 720;
            janela.Achar<Button>("BotaoNovoPedido").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();
            var editor = Assert.IsType<Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel>(inicial.Pedidos.Editor);
            await editor.AguardarAsync();
            ambiente.Dialogos.AoPesquisarPessoa = async modelo =>
            {
                var pesquisa = new JanelaDePesquisa(modelo);
                pesquisa.Show();
                modelo.Texto = "Zélia Moura";
                await modelo.AguardarBuscaAsync();
                AuxiliarDeInterface.Assentar();
                Assert.True(pesquisa.Achar<TextBlock>("TextoDeNenhumNaPesquisa").IsEffectivelyVisible);
                SalvarCaptura(pesquisa, "a7-pesquisa-sem-resultado.png");
                pesquisa.Close();
            };
            await editor.EscolherClienteCommand.ExecuteAsync(null);
            janela.Close();
        });
    }

    private static async Task<(CadastroDoClienteViewModel Formulario, JanelaDeCadastroDeCliente Janela)> AbrirFormularioDeClienteAsync(AmbienteDeApp ambiente)
    {
        ambiente.Clientes.Padroes = (1, 2, 2);
        await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);
        var formulario = new CadastroDoClienteViewModel(ambiente.Cadastros.ClientesPendentes, ambiente.Cadastros.Catalogo, "Zélia Moura");
        formulario.Documento = ClientesDeTeste.CpfNovo;
        formulario.Telefone = "(92) 99999-0000";
        formulario.Email = "zelia.moura@exemplo.test";
        formulario.Cep = "69010-000";
        formulario.Logradouro = "Rua das Palmeiras";
        formulario.Numero = "10";
        formulario.Bairro = "Centro";
        formulario.Cidade = "Manaus";
        formulario.Uf = "AM";
        var janela = new JanelaDeCadastroDeCliente(formulario);
        janela.Show();
        AuxiliarDeInterface.Assentar();

        return (formulario, janela);
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_do_formulario_de_cliente_na_aba_Identificacao()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (_, janela) = await AbrirFormularioDeClienteAsync(ambiente);
            SalvarCaptura(janela, "a7-formulario-identificacao.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_do_formulario_de_cliente_na_aba_Configuracoes()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirFormularioDeClienteAsync(ambiente);
            formulario.AbaSelecionada = 2;
            AuxiliarDeInterface.Assentar();
            SalvarCaptura(janela, "a7-formulario-configuracoes.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_consulta_de_CNPJ_no_formulario_de_cliente()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await ConsultasDoClienteTestes.AbrirAsync(ambiente);
            formulario.Uf = string.Empty;
            await formulario.BuscarCnpjCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();
            SalvarCaptura(janela, "a9-cnpj.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_consulta_de_CEP_no_formulario_de_cliente()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await ConsultasDoClienteTestes.AbrirAsync(ambiente);
            ConsultasDoClienteTestes.IrParaAba(formulario, 1);
            formulario.Cep = "69010-000";
            await formulario.BuscarCepCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();
            SalvarCaptura(janela, "a9-cep.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_consulta_de_SEFAZ_no_formulario_de_cliente()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await ConsultasDoClienteTestes.AbrirAsync(ambiente);
            formulario.Uf = "AM";
            await formulario.ConsultarSefazCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();
            SalvarCaptura(janela, "a9-sefaz.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_lista_de_ocorrencias_da_SEFAZ()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await ConsultasDoClienteTestes.AbrirAsync(ambiente);
            formulario.Uf = "AM";
            ambiente.Consultas.RespostaDaSefaz = (_, _) => ServidorDeConsultasFalso.Json(
                System.Net.HttpStatusCode.OK,
                ServidorDeConsultasFalso.CorpoDaSefaz(
                    ServidorDeConsultasFalso.Ocorrencia("041234567", municipio: "Manaus"),
                    ServidorDeConsultasFalso.Ocorrencia("049999999", habilitado: false, situacao: "Suspenso", municipio: "Itacoatiara")));
            await formulario.ConsultarSefazCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();
            janela.Height = 820;
            janela.Achar<Avalonia.Controls.ListBox>("ListaDeOcorrenciasDaSefaz").SelectedIndex = 0;
            AuxiliarDeInterface.Assentar();
            SalvarCaptura(janela, "a9-ocorrencias.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_do_formulario_de_cliente_sem_internet()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await ConsultasDoClienteTestes.AbrirAsync(ambiente, comConexao: false);
            formulario.Uf = "AM";
            AuxiliarDeInterface.Assentar();
            SalvarCaptura(janela, "a9-offline.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_tela_de_clientes_com_o_cliente_pendente()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Clientes.Padroes = (1, 2, 2);
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);
            janela.Width = 1100;
            janela.Height = 720;
            Assert.True(ambiente.Cadastros.ClientesPendentes.Criar(ClientesDeTeste.Valido(nome: "Zélia Moura")).Gravou);
            inicial.IrParaClientes();
            await inicial.Clientes.AguardarBuscaAsync();
            AuxiliarDeInterface.Assentar();
            await inicial.Clientes.AguardarBuscaAsync();
            inicial.Clientes.Selecionado = inicial.Clientes.Resultados[0];
            AuxiliarDeInterface.Assentar();
            Assert.True(janela.Achar<Border>("PainelDoClientePendente").IsEffectivelyVisible);
            SalvarCaptura(janela, "a7-cliente-pendente.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_faixa_de_nova_versao()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = await AtualizacaoTestes.AbrirComVersaoNovaAsync(ambiente, tamanho: AtualizacaoTestes.TamanhoInformado);
            Assert.True(janela.Achar<Border>("FaixaDeAtualizacao").IsEffectivelyVisible);
            SalvarCaptura(janela, "a8-faixa.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_do_dialogo_de_atualizacao()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = await AtualizacaoTestes.AbrirComVersaoNovaAsync(ambiente, tamanho: AtualizacaoTestes.TamanhoInformado);
            var dialogo = AtualizacaoTestes.AbrirDialogo(janela);
            SalvarCaptura(dialogo, "a8-dialogo.png");
            dialogo.Close();
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_do_dialogo_baixando()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var travou = AtualizacaoTestes.DownloadQueTrava(ambiente, bytesEntregues: 30_030_000);
            var janela = await AtualizacaoTestes.AbrirComVersaoNovaAsync(ambiente, tamanho: AtualizacaoTestes.TamanhoInformado);
            var dialogo = AtualizacaoTestes.AbrirDialogo(janela);
            var tarefa = AtualizacaoTestes.ClicarAsync(dialogo, "BotaoBaixarEInstalar");
            await travou.Task.WaitAsync(TimeSpan.FromSeconds(10));
            AuxiliarDeInterface.Assentar();
            Assert.StartsWith("Baixando", dialogo.Achar<TextBlock>("TextoDoAndamento").Text, StringComparison.Ordinal);
            SalvarCaptura(dialogo, "a8-baixando.png");
            AtualizacaoTestes.Clicar(dialogo, "BotaoCancelarDownload");
            await tarefa.WaitAsync(TimeSpan.FromSeconds(10));
            dialogo.Close();
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_do_dialogo_com_falha_no_download()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = await AtualizacaoTestes.AbrirComVersaoNovaAsync(ambiente, sha256: new string('d', 64));
            var dialogo = AtualizacaoTestes.AbrirDialogo(janela);
            await AtualizacaoTestes.ClicarAsync(dialogo, "BotaoBaixarEInstalar");
            AuxiliarDeInterface.Assentar();
            Assert.True(dialogo.Achar<TextBlock>("MensagemDeFalhaDaAtualizacao").IsEffectivelyVisible);
            SalvarCaptura(dialogo, "a8-falha.png");
            dialogo.Close();
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_do_sobre_com_versao_nova()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var janela = await AtualizacaoTestes.AbrirComVersaoNovaAsync(ambiente, tamanho: AtualizacaoTestes.TamanhoInformado);
            var sobre = new JanelaSobre(janela.ViewModelDaJanela.Atualizacao);
            sobre.Show();
            AuxiliarDeInterface.Assentar();
            Assert.True(sobre.Achar<Button>("BotaoAtualizarNoSobre").IsEffectivelyVisible);
            SalvarCaptura(sobre, "a8-sobre.png");
            sobre.Close();
            janela.Close();
        });
    }

    // ---- A14.1: o diálogo do item, a lista de itens com a coluna ID e a aba Produto ----

    private static void Redimensionar(Window janela, double largura, double altura)
    {
        janela.Width = largura;
        janela.Height = altura;
        AuxiliarDeInterface.Assentar();
        AuxiliarDeInterface.Assentar();
    }

    /// <summary>A janela principal do tamanho pedido com o diálogo aberto no centro, como o Windows mostra (o diálogo é uma janela à parte; aqui os dois quadros se juntam).</summary>
    private static void SalvarCapturaComDialogo(Window janela, Window dialogo, string nome)
    {
        var fundo = janela.CaptureRenderedFrame()!;
        var frente = dialogo.CaptureRenderedFrame()!;
        var pixels = new PixelSize(fundo.PixelSize.Width, fundo.PixelSize.Height);
        using var composta = new RenderTargetBitmap(pixels, new Vector(96, 96));
        using (var contexto = composta.CreateDrawingContext(true))
        {
            contexto.DrawImage(fundo, new Rect(0, 0, pixels.Width, pixels.Height));
            contexto.DrawRectangle(new SolidColorBrush(Color.FromArgb(70, 20, 45, 78)), null, new Rect(0, 0, pixels.Width, pixels.Height));
            var x = Math.Max(0, (pixels.Width - frente.PixelSize.Width) / 2d);
            var y = Math.Max(0, (pixels.Height - frente.PixelSize.Height) / 2d);
            var destino = new Rect(x, y, frente.PixelSize.Width, frente.PixelSize.Height);
            contexto.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#D8E0EA")), 1), destino.Inflate(1));
            contexto.DrawImage(frente, destino);
        }

        var pasta = PastaDeSaida!;
        Directory.CreateDirectory(pasta);
        composta.Save(Path.Combine(pasta, nome), PngBitmapEncoderOptions.Default);
    }

    private static async Task CapturarDialogoAsync(bool incluir, int largura, int altura, string arquivo)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
            Window? dialogo = null;
            ambiente.Dialogos.AoEditarItem = async modelo =>
            {
                dialogo = new JanelaDoItem(modelo);
                dialogo.Show();
                AuxiliarDeInterface.Assentar();
                if (!incluir)
                {
                    modelo.PrecoTexto = "90";
                }

                AuxiliarDeInterface.Assentar();
                AuxiliarDeInterface.Assentar();
                SalvarCapturaComDialogo(janela, dialogo, arquivo);
                dialogo.Close();
                await Task.CompletedTask;
            };

            if (incluir)
            {
                PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaProduto);
                await editor.AguardarAsync();
                await editor.AguardarBuscaDaAbaProdutoAsync();
                Redimensionar(janela, largura, altura);
                await editor.AdicionarProdutoDaAbaCommand.ExecuteAsync(null);
            }
            else
            {
                PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaItens);
                Redimensionar(janela, largura, altura);
                await editor.EditarItemCommand.ExecuteAsync(editor.Itens[0]);
            }

            Assert.NotNull(dialogo);
            janela.Close();
        });
    }

    [FatoComCaptura]
    public Task Gera_a_captura_do_dialogo_do_item_editar_em_1100x720() => CapturarDialogoAsync(false, 1100, 720, "a14-dialogo-editar-1100x720.png");

    [FatoComCaptura]
    public Task Gera_a_captura_do_dialogo_do_item_editar_em_800x480() => CapturarDialogoAsync(false, 800, 480, "a14-dialogo-editar-800x480.png");

    [FatoComCaptura]
    public Task Gera_a_captura_do_dialogo_do_item_incluir_em_1100x720() => CapturarDialogoAsync(true, 1100, 720, "a14-dialogo-incluir-1100x720.png");

    [FatoComCaptura]
    public Task Gera_a_captura_do_dialogo_do_item_incluir_em_800x480() => CapturarDialogoAsync(true, 800, 480, "a14-dialogo-incluir-800x480.png");

    [FatoComCaptura]
    public async Task Gera_as_capturas_da_tabela_de_itens_com_a_coluna_ID_do_produto()
    {
        foreach (var (largura, altura) in new[] { (1100, 720), (800, 480) })
        {
            await SessaoDeInterface.Rodar(async () =>
            {
                using var ambiente = new AmbienteDeApp();
                var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
                PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaItens);
                Redimensionar(janela, largura, altura);
                Assert.Equal("1", janela.Achar<ListBox>("TabelaDeItensDoPedido").GetVisualDescendants().OfType<TextBlock>().First(texto => texto.Name == "TextoDoIdDoProdutoDoItem").Text);
                SalvarCaptura(janela, $"a14-itens-{largura}x{altura}.png");
                janela.Close();
            });
        }
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_aba_Produto_com_o_primeiro_item_selecionado()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaProduto);
            await editor.AguardarAsync();
            await editor.AguardarBuscaDaAbaProdutoAsync();
            AuxiliarDeInterface.Assentar();
            Assert.NotNull(editor.ProdutoDaAbaSelecionado);
            SalvarCaptura(janela, "a14-produto-primeiro-item.png");
            janela.Close();
        });
    }

    /// <summary>Quatro pedidos fictícios da "Loja Demonstração": dois rascunhos, um orçamento e um fechado, em dias diferentes.</summary>
    private static void GravarPedidosDeDemonstracao(AmbienteDeApp ambiente)
    {
        var repositorio = ambiente.Pedidos.Repositorio;
        ambiente.Nucleo.Relogio.Avancar(TimeSpan.FromDays(-3));
        var fechado = PedidosTestes.GravarPedidoValido(ambiente, pedido => pedido with { Itens = [new ItemDoPedidoLocal(1, "Café Torrado 500 g", "UN", 12m, 100m, 0m), new ItemDoPedidoLocal(2, "Açúcar Cristal 1 kg", "UN", 20m, 7.9m, 0m)], Frete = 35m });
        Assert.True(repositorio.Fechar(fechado.Id).Fechado);

        ambiente.Nucleo.Relogio.Avancar(TimeSpan.FromDays(1));
        PedidosTestes.GravarPedidoValido(ambiente, pedido => pedido with { ClienteId = 4, ClienteEnderecoId = 104, RegiaoId = 3, Itens = [new ItemDoPedidoLocal(1, "Café Torrado 500 g", "UN", 6m, 95m, 0m)] });

        ambiente.Nucleo.Relogio.Avancar(TimeSpan.FromDays(1));
        PedidosTestes.GravarPedidoValido(ambiente, pedido => pedido with { Orcamento = true, ClienteId = 5, ClienteEnderecoId = null, RegiaoId = 2, Itens = [new ItemDoPedidoLocal(3, "Arroz Agulhinha 5 kg", "PC", 40m, 29.9m, 0m)] });

        ambiente.Nucleo.Relogio.Avancar(TimeSpan.FromDays(1));
        PedidosTestes.GravarPedidoValido(ambiente, pedido => pedido with { ClienteId = 2, ClienteEnderecoId = 103, RegiaoId = 1, TipoCobrancaId = 1, PlanoPagamentoId = 1, Itens = [new ItemDoPedidoLocal(4, "Feijão Carioca 1 kg", "UN", 30m, 9.5m, 0m)] });
    }

    /// <summary>O CDN fictício das capturas da A17: cada produto devolve uma foto de uma cor da paleta (sem gradiente), o açúcar fica sem foto cadastrada.</summary>
    private static void PrepararAsFotosDaA17(AmbienteDeApp ambiente)
    {
        var cafe = FotoEInformacoesDoProdutoTestes.Png(Color.Parse("#142D4E"), 240);
        var arroz = FotoEInformacoesDoProdutoTestes.Png(Color.Parse("#536174"), 240);
        ambiente.RespostaDasImagens = (requisicao, _) => Task.FromResult(FotoEInformacoesDoProdutoTestes.RespostaDeImagem(requisicao.RequestUri!.AbsolutePath.Contains("arroz", StringComparison.Ordinal) ? arroz : cafe));
        FotoEInformacoesDoProdutoTestes.CadastrarFotoEDescricao(ambiente, 1, "https://cdn.demonstracao.test/fotos/cafe-500.png", "Café torrado e moído na hora.\nEmbalagem a vácuo de 500 g.\nConservar em local seco e arejado.", "Mercearia");
        FotoEInformacoesDoProdutoTestes.CadastrarFotoEDescricao(ambiente, 3, "https://cdn.demonstracao.test/fotos/arroz-5kg.png", "Arroz agulhinha tipo 1, grãos selecionados.", "Grãos");
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_tabela_de_itens_com_foto()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(
                ambiente,
                itens:
                [
                    new ItemDoPedidoLocal(1, "Café Torrado 500 g", "UN", 12m, 100m, 0m),
                    new ItemDoPedidoLocal(2, "Açúcar Cristal 1 kg", "UN", 20m, 7.9m, 0m),
                    new ItemDoPedidoLocal(3, "Arroz Agulhinha 5 kg", "PC", 8m, 29.9m, 0m),
                ]);
            PrepararAsFotosDaA17(ambiente);
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaItens);
            foreach (var linha in editor.Itens)
            {
                await linha.Foto.CarregarAsync();
            }

            AuxiliarDeInterface.Assentar();
            SalvarCaptura(janela, "a17-itens-com-foto.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_lista_da_aba_Produto_com_foto()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
            PrepararAsFotosDaA17(ambiente);
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaProduto);
            await editor.AguardarAsync();
            await editor.AguardarBuscaDaAbaProdutoAsync();
            foreach (var produto in editor.ProdutosDaAba)
            {
                await produto.Foto.CarregarAsync();
            }

            AuxiliarDeInterface.Assentar();
            SalvarCaptura(janela, "a17-produto-lista.png");
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_janela_de_informacoes_do_produto()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Estoque.Quantidade = 148m;
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
            PrepararAsFotosDaA17(ambiente);
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaItens);
            ambiente.Dialogos.AoMostrarInformacoes = async modelo =>
            {
                var informacoes = new JanelaDeInformacoesDoProduto(modelo);
                informacoes.Show();
                await modelo.CarregarEstoqueAsync();
                await modelo.Foto.CarregarAsync();
                AuxiliarDeInterface.Assentar();
                AuxiliarDeInterface.Assentar();
                SalvarCapturaComDialogo(janela, informacoes, "a17-informacoes-do-produto.png");
                informacoes.Close();
            };
            await editor.MostrarInformacoesDoItemCommand.ExecuteAsync(editor.Itens[0]);
            await editor.AguardarAsync();
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_janela_de_informacoes_do_produto_em_480x360_com_nome_longo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Estoque.Quantidade = 148m;
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
            PrepararAsFotosDaA17(ambiente);
            using (var conexao = ambiente.Nucleo.Banco.CriarConexao())
            using (var comando = conexao.CreateCommand())
            {
                comando.CommandText = "UPDATE produtos SET nome = $nome, sku = $sku, secao_nome = $secao WHERE id = 1;";
                comando.Parameters.AddWithValue("$nome", "Café Torrado e Moído Especial Gourmet 500 g em Embalagem a Vácuo com Válvula (Safra 2026, Lote 0417)");
                comando.Parameters.AddWithValue("$sku", "CAFE-TORRADO-MOIDO-ESPECIAL-500G-VACUO");
                comando.Parameters.AddWithValue("$secao", "Mercearia e Bebidas Quentes Selecionadas");
                Assert.Equal(1, comando.ExecuteNonQuery());
            }

            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaItens);
            ambiente.Dialogos.AoMostrarInformacoes = async modelo =>
            {
                var informacoes = new JanelaDeInformacoesDoProduto(modelo)
                {
                    Width = 480,
                    Height = 360,
                };
                informacoes.Show();
                await modelo.CarregarEstoqueAsync();
                await modelo.Foto.CarregarAsync();
                AuxiliarDeInterface.Assentar();
                AuxiliarDeInterface.Assentar();
                SalvarCaptura(informacoes, "a17-informacoes-do-produto-480x360-nome-longo.png");
                informacoes.Close();
            };
            await editor.MostrarInformacoesDoItemCommand.ExecuteAsync(editor.Itens[0]);
            await editor.AguardarAsync();
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_janela_de_informacoes_do_produto_em_480x520_com_nome_longo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            ambiente.Estoque.Quantidade = 148m;
            var (janela, editor) = await AbrirPedidoEmAbasAsync(ambiente);
            PrepararAsFotosDaA17(ambiente);
            using (var conexao = ambiente.Nucleo.Banco.CriarConexao())
            using (var comando = conexao.CreateCommand())
            {
                comando.CommandText = "UPDATE produtos SET nome = $nome, sku = $sku, secao_nome = $secao WHERE id = 1;";
                comando.Parameters.AddWithValue("$nome", "Café Torrado e Moído Especial Gourmet 500 g em Embalagem a Vácuo com Válvula (Safra 2026, Lote 0417)");
                comando.Parameters.AddWithValue("$sku", "CAFE-TORRADO-MOIDO-ESPECIAL-500G-VACUO");
                comando.Parameters.AddWithValue("$secao", "Mercearia e Bebidas Quentes Selecionadas");
                Assert.Equal(1, comando.ExecuteNonQuery());
            }

            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaItens);
            ambiente.Dialogos.AoMostrarInformacoes = async modelo =>
            {
                var informacoes = new JanelaDeInformacoesDoProduto(modelo)
                {
                    Width = 480,
                    Height = 520,
                };
                informacoes.Show();
                await modelo.CarregarEstoqueAsync();
                await modelo.Foto.CarregarAsync();
                AuxiliarDeInterface.Assentar();
                AuxiliarDeInterface.Assentar();
                SalvarCaptura(informacoes, "a17-informacoes-do-produto-480x520-nome-longo.png");
                informacoes.Close();
            };
            await editor.MostrarInformacoesDoItemCommand.ExecuteAsync(editor.Itens[0]);
            await editor.AguardarAsync();
            janela.Close();
        });
    }

    [FatoComCaptura]
    public async Task Gera_a_captura_da_tabela_de_itens_em_800x480_com_o_minimo_de_quatro_digitos()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, editor) = await AbrirPedidoEmAbasAsync(
                ambiente,
                altura: 480,
                largura: 800,
                itens:
                [
                    new ItemDoPedidoLocal(1, "Café Torrado 500 g", "UN", 12m, 100m, 0m),
                    new ItemDoPedidoLocal(1, "Café Torrado e Moído Especial Gourmet 500 g em Embalagem a Vácuo com Válvula", "UN", 1250m, 159.9m, 0m),
                    new ItemDoPedidoLocal(2, "Açúcar Cristal 1 kg", "UN", 20m, 7.9m, 0m),
                    new ItemDoPedidoLocal(3, "Arroz Agulhinha 5 kg", "PC", 10m, 29.9m, 15m),
                ]);
            PrepararAsFotosDaA17(ambiente);
            PedidosTestes.IrParaAba(editor, Opusdom.Desktop.App.Pedidos.EditorDoPedidoViewModel.AbaItens);
            editor.Itens[0].MostrarReferencia(new PrecoDoItem(10000m, 9999.99m, null), true);
            editor.Itens[1].MostrarReferencia(new PrecoDoItem(159.9m, 123.45m, null), true);
            foreach (var linha in editor.Itens)
            {
                await linha.Foto.CarregarAsync();
            }

            AuxiliarDeInterface.Assentar();
            AuxiliarDeInterface.Assentar();
            SalvarCaptura(janela, "a17-itens-800x480-minimo-em-uma-linha.png");
            janela.Close();
        });
    }
}
