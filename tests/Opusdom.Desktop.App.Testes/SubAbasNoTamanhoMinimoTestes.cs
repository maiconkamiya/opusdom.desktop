using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

using Opusdom.Desktop.App.Pedidos;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>
/// A12.1: em 900 x 680, com o cabeçalho de sincronização e a fila de envio à vista, o cartão de cada sub-aba do Cabeçalho aparece inteiro, com o que há
/// dentro dele, nos pedidos em rascunho, na fila, enviado e recusado. A A12 não via as parcelas, porque o que mora numa rolagem fica fora da medição.
/// </summary>
public sealed class SubAbasNoTamanhoMinimoTestes
{
    private const double Tolerancia = 0.75;

    /// <summary>A altura de uma linha de parcela: menos que isto e a lista está lá, mas ninguém lê.</summary>
    private const double UmaLinha = 16;

    [Fact]
    public async Task O_cartao_de_cada_sub_aba_aparece_inteiro_e_as_parcelas_mostram_ao_menos_uma_linha()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await EnvioTestes.AbrirComFilaAsync(ambiente);
            janela.Width = 900;
            janela.Height = 680;
            var rascunho = PedidosTestes.GravarPedidoValido(ambiente);
            var problemas = new List<string>();

            foreach (var (pedido, estado) in new[] { (rascunho, "rascunho"), (cenario.EmEspera, "na fila"), (cenario.Montado, "enviado"), (cenario.Recusado, "recusado") })
            {
                var editor = await PedidosTestes.AbrirEditorAsync(inicial, pedido.Id);
                AuxiliarDeInterface.Assentar();
                PedidosTestes.IrParaAba(editor, EditorDoPedidoViewModel.AbaCabecalho);

                for (var subAba = EditorDoPedidoViewModel.SubAbaCliente; subAba <= EditorDoPedidoViewModel.SubAbaFreteEDesconto; subAba++)
                {
                    PedidosTestes.IrParaSubAba(editor, subAba);
                    AuxiliarDeInterface.Assentar();
                    var rotulo = $"{estado} / sub-aba {subAba}";
                    var abas = janela.Achar<TabControl>("AbasDoPedido");
                    var cartao = abas.GetVisualDescendants().OfType<Border>().First(borda => borda.IsEffectivelyVisible && borda.Classes.Contains("cartao"));

                    foreach (var controle in cartao.GetVisualDescendants().OfType<Control>())
                    {
                        if (!controle.IsEffectivelyVisible || controle.Bounds.Height <= 0 || controle.GetVisualAncestors().TakeWhile(ancestral => ancestral != cartao).OfType<ScrollViewer>().Any())
                        {
                            continue;
                        }

                        var baseDoControle = controle.TranslatePoint(new Point(0, controle.Bounds.Height), cartao)!.Value.Y;
                        if (baseDoControle > cartao.Bounds.Height + Tolerancia)
                        {
                            problemas.Add($"{rotulo}: {controle.GetType().Name} '{controle.Name ?? "sem nome"}' passa do cartão (base {baseDoControle:0.#} de {cartao.Bounds.Height:0.#}).");
                        }
                    }

                    var baseDoCartao = cartao.TranslatePoint(new Point(0, cartao.Bounds.Height), abas)!.Value.Y;
                    if (baseDoCartao > abas.Bounds.Height + Tolerancia)
                    {
                        problemas.Add($"{rotulo}: o cartão passa da área das abas (base {baseDoCartao:0.#} de {abas.Bounds.Height:0.#}).");
                    }

                    if (subAba == EditorDoPedidoViewModel.SubAbaCondicoes)
                    {
                        var parcelas = janela.Achar<ScrollViewer>("RolagemDasParcelas");
                        if (!parcelas.IsEffectivelyVisible || parcelas.Viewport.Height < UmaLinha)
                        {
                            problemas.Add($"{rotulo}: as parcelas não mostram uma linha (altura {parcelas.Viewport.Height:0.#}).");
                        }
                    }
                }

                await editor.VoltarCommand.ExecuteAsync(null);
                await EnvioTestes.AssentarAsync(inicial);
            }

            janela.Close();
            Assert.True(problemas.Count == 0, string.Join(Environment.NewLine, problemas));
        });
    }

    [Fact]
    public async Task Os_motivos_da_recusa_quebram_linha_em_vez_de_sair_pela_direita()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial, cenario) = await EnvioTestes.AbrirComFilaAsync(ambiente);
            janela.Width = 900;
            janela.Height = 680;
            await PedidosTestes.AbrirEditorAsync(inicial, cenario.Recusado.Id);
            AuxiliarDeInterface.Assentar();

            var lista = janela.Achar<ItemsControl>("ListaDeLinhasDaRecusa");
            var textos = lista.GetVisualDescendants().OfType<TextBlock>().ToList();
            Assert.NotEmpty(textos);
            foreach (var texto in textos)
            {
                var direita = texto.TranslatePoint(new Point(texto.Bounds.Width, 0), lista)!.Value.X;
                Assert.True(direita <= lista.Bounds.Width + Tolerancia, $"'{texto.Text}' sai pela direita ({direita:0.#} de {lista.Bounds.Width:0.#}).");
            }

            janela.Close();
        });
    }
}
