using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;

using Opusdom.Desktop.App.Servicos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Dados;

namespace Opusdom.Desktop.App;

/// <summary>A aplicação Avalonia do OpusDom Desktop.</summary>
public sealed class App : Application
{
    /// <inheritdoc />
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try
            {
                var contexto = ContextoDoApp.Criar();

                JanelaPrincipal? janela = null;
                var dialogos = new ServicoDeDialogos(() => janela);
                var viewModel = new JanelaPrincipalViewModel(contexto.Sessao, contexto.Monitor, contexto.Cadastros, contexto.Pedidos, contexto.Envio, contexto.Acompanhamento, contexto.Servidor, contexto.Atualizacao, dialogos, ExecutorDeInterface.Executar);
                // Primeiro as telas (o editor grava o que falta), depois os serviços e o banco.
                desktop.Exit += (_, _) =>
                {
                    viewModel.Dispose();
                    contexto.Dispose();
                };
                // Depois de o instalador abrir, o app encerra pelo mesmo caminho de fechar a janela: as telas gravam o que falta e os serviços param.
                viewModel.Atualizacao.FecharAplicativo += () => desktop.Shutdown();
                janela = new JanelaPrincipal(viewModel);
                desktop.MainWindow = janela;
                janela.Opened += async (_, _) => await viewModel.IniciarAsync();
            }
            catch (EsquemaMaisNovoException excecao)
            {
                desktop.MainWindow = CriarJanelaDeFalha(excecao.Message);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static Window CriarJanelaDeFalha(string mensagem) => new()
    {
        Title = InformacoesDoProduto.Nome,
        Width = 480,
        SizeToContent = SizeToContent.Height,
        CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterScreen,
        Content = new TextBlock
        {
            Text = mensagem,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Margin = new Thickness(24),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        },
    };
}
