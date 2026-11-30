using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Avalonia.Threading;

using Opusdom.Desktop.App.Servicos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Configuracao;
using Opusdom.Desktop.Core.Testes;

namespace Opusdom.Desktop.App.Testes;

/// <summary>Dublê dos diálogos: devolve respostas combinadas e registra o que a interface pediu.</summary>
internal sealed class DialogosFalsos : IServicoDeDialogos
{
    public bool RespostaDaConfirmacao { get; set; }

    public List<(string Mensagem, string Confirmar, string Cancelar)> Confirmacoes { get; } = [];

    public int AberturasDoServidor { get; private set; }

    public string? NovaUrlDoServidor { get; set; }

    public int AberturasDoSobre { get; private set; }

    public Task<bool> ConfirmarAsync(string mensagem, string textoDeConfirmar, string textoDeCancelar)
    {
        Confirmacoes.Add((mensagem, textoDeConfirmar, textoDeCancelar));

        return Task.FromResult(RespostaDaConfirmacao);
    }

    public Task<bool> EditarServidorAsync(ConfiguracaoDoServidor configuracao)
    {
        AberturasDoServidor++;
        if (NovaUrlDoServidor is { } url)
        {
            return Task.FromResult(configuracao.TentarAlterar(url, out _));
        }

        return Task.FromResult(false);
    }

    public Task MostrarSobreAsync()
    {
        AberturasDoSobre++;

        return Task.CompletedTask;
    }
}

/// <summary>O Core simulado (servidor, cofre, pasta temporária) mais o monitor com agendador e rede falsos, prontos para abrir a janela.</summary>
internal sealed class AmbienteDeApp : IDisposable
{
    public Ambiente Nucleo { get; } = new();

    public AgendadorFalso Agendador { get; } = new();

    public NotificadorDeRedeFalso Rede { get; } = new();

    /// <summary>O monitor nasce em <see cref="Abrir"/>, como no app (cada abertura começa em "Desconhecido"), e não nas chamadas de preparo do teste.</summary>
    public MonitorDeConexao Monitor { get; private set; } = null!;

    public DialogosFalsos Dialogos { get; } = new();

    /// <summary>Abre a janela como o app faz: restaura a sessão gravada e monta o view model (a primeira chamada ao servidor fica por conta do teste).</summary>
    public JanelaPrincipal Abrir()
    {
        Nucleo.Sessao.Restaurar();
        Monitor = new MonitorDeConexao(Nucleo.Api, Agendador, Rede, Nucleo.Relogio);
        var viewModel = new JanelaPrincipalViewModel(Nucleo.Sessao, Monitor, Nucleo.Servidor, Dialogos);
        var janela = new JanelaPrincipal(viewModel);
        janela.Show();
        Dispatcher.UIThread.RunJobs();

        return janela;
    }

    public void Dispose()
    {
        Monitor?.Dispose();
        Nucleo.Dispose();
    }
}
