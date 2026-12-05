using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Opusdom.Desktop.App.Testes;

/// <summary>A sessão headless única (com Skia desenhando de verdade), compartilhada pelos testes de interface.</summary>
public static class SessaoDeInterface
{
    public static HeadlessUnitTestSession Sessao { get; } = HeadlessUnitTestSession.StartNew(typeof(ConstrutorHeadless));

    /// <summary>Roda um trecho na thread de interface do Avalonia headless.</summary>
    /// <param name="acao">O que rodar.</param>
    /// <returns>Conclui quando o trecho termina.</returns>
    public static Task Rodar(Action acao) => Sessao.Dispatch(acao, CancellationToken.None);

    /// <summary>
    /// Roda um trecho assíncrono na thread de interface do Avalonia headless e espera ele terminar (uma falha de asserção dentro dele falha o teste).
    /// O <c>Dispatch</c> do headless só tem versões com <c>Func&lt;Task&lt;T&gt;&gt;</c>: passar um <c>Func&lt;Task&gt;</c> direto cairia no
    /// <c>Func&lt;T&gt;</c> e o teste terminaria antes da parte assíncrona.
    /// </summary>
    /// <param name="acao">O que rodar.</param>
    /// <returns>Conclui quando o trecho termina.</returns>
    public static Task Rodar(Func<Task> acao) =>
        Sessao.Dispatch<int>(
            async () =>
            {
                await acao();

                return 0;
            },
            CancellationToken.None);
}

/// <summary>Configura o Avalonia para os testes: sem display, mas com o Skia desenhando os pixels.</summary>
public static class ConstrutorHeadless
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>Atalhos para achar controles dentro dos templates (que têm escopo de nomes próprio) e esperar a interface assentar.</summary>
internal static class AuxiliarDeInterface
{
    public static T Achar<T>(this Visual raiz, string nome)
        where T : Control =>
        raiz.GetVisualDescendants().OfType<T>().FirstOrDefault(controle => controle.Name == nome)
        ?? throw new InvalidOperationException($"Não achei {typeof(T).Name} com o nome '{nome}'.");

    public static bool Existe<T>(this Visual raiz, string nome)
        where T : Control =>
        raiz.GetVisualDescendants().OfType<T>().Any(controle => controle.Name == nome);

    public static void Assentar() => Dispatcher.UIThread.RunJobs();

    /// <summary>Espera (até 10 s, deixando a interface trabalhar) uma condição que depende de trabalho em segundo plano.</summary>
    public static async Task AguardarAteAsync(Func<bool> condicao)
    {
        var limite = DateTime.UtcNow.AddSeconds(10);
        while (!condicao())
        {
            if (DateTime.UtcNow > limite)
            {
                throw new TimeoutException("A condição esperada não aconteceu em 10 s.");
            }

            await Task.Delay(10);
            Assentar();
        }
    }
}
