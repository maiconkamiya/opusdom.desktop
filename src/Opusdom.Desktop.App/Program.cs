using System;

using Avalonia;

namespace Opusdom.Desktop.App;

/// <summary>Ponto de entrada do OpusDom Desktop.</summary>
public static class Program
{
    /// <summary>Abre a janela principal.</summary>
    /// <param name="args">Os argumentos de linha de comando.</param>
    /// <returns>O código de saída.</returns>
    [STAThread]
    public static int Main(string[] args) => ConstruirAplicacao().StartWithClassicDesktopLifetime(args);

    /// <summary>A configuração da aplicação, reutilizada pelo designer.</summary>
    /// <returns>O construtor da aplicação.</returns>
    public static AppBuilder ConstruirAplicacao() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
