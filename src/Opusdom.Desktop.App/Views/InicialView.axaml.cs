using System;

using Avalonia.Controls;
using Avalonia.Threading;

using Opusdom.Desktop.App.ViewModels;

namespace Opusdom.Desktop.App.Views;

/// <summary>A tela inicial. A lógica está em <see cref="ViewModels.InicialViewModel"/>; aqui só o relógio que mantém o "há 5 min" do cabeçalho honesto.</summary>
public partial class InicialView : UserControl
{
    private static readonly TimeSpan IntervaloDoTexto = TimeSpan.FromSeconds(30);

    private DispatcherTimer? _relogio;

    /// <summary>Cria a tela.</summary>
    public InicialView() => InitializeComponent();

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _relogio = new DispatcherTimer { Interval = IntervaloDoTexto };
        _relogio.Tick += (_, _) =>
        {
            if (DataContext is InicialViewModel inicial)
            {
                inicial.Sincronizacao.AtualizarTexto();
                inicial.Pedidos.AtualizarTextosDeEspera();
            }
        };
        _relogio.Start();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        _relogio?.Stop();
        _relogio = null;
        base.OnDetachedFromVisualTree(e);
    }
}
