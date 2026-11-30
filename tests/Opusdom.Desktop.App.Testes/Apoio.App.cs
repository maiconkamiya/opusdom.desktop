using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Avalonia.Threading;

using Opusdom.Desktop.App.Servicos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Configuracao;
using Opusdom.Desktop.Core.Pedidos;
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

/// <summary>
/// O Core simulado (servidor, cofre, pasta temporária) mais o monitor com agendador e rede falsos, prontos para abrir a janela. O servidor de
/// sincronização falso já está instalado (vazio; os testes de cadastros o semeiam com <see cref="Cenario"/> antes de entrar) e os cadastros usam um
/// agendador falso, então nenhum ciclo periódico roda sozinho; os ciclos de login e de abertura rodam de verdade contra o servidor falso.
/// </summary>
internal sealed class AmbienteDeApp : IDisposable
{
    private JanelaPrincipalViewModel? _viewModel;

    public AmbienteDeApp() => Servidor.Instalar(Nucleo.Manipulador);

    public Ambiente Nucleo { get; } = new();

    public ServidorFalso Servidor { get; } = new();

    public AgendadorFalso AgendadorDoCiclo { get; } = new();

    /// <summary>Os cadastros locais: nascem em <see cref="Abrir"/>.</summary>
    public CadastrosLocais Cadastros { get; private set; } = null!;

    /// <summary>Os pedidos locais: nascem em <see cref="Abrir"/>.</summary>
    public PedidosLocais Pedidos { get; private set; } = null!;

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
        Cadastros = new CadastrosLocais(Nucleo.Banco, Nucleo.Api, Nucleo.Sessao, Monitor, AgendadorDoCiclo, Nucleo.Relogio);
        Pedidos = new PedidosLocais(Nucleo.Banco, Cadastros.Catalogo, Cadastros.Precos, Nucleo.Relogio);
        _viewModel = new JanelaPrincipalViewModel(Nucleo.Sessao, Monitor, Cadastros, Pedidos, Nucleo.Servidor, Dialogos, ExecutorDeInterface.Executar);
        var janela = new JanelaPrincipal(_viewModel);
        janela.Show();
        Dispatcher.UIThread.RunJobs();

        return janela;
    }

    /// <summary>Espera o ciclo de sincronização em curso (se houver) terminar e deixa a interface assentar.</summary>
    public async Task AguardarCicloAsync()
    {
        await Cadastros.Agendamento.AguardarCicloAsync();
        AuxiliarDeInterface.Assentar();
    }

    public void Dispose()
    {
        // Primeiro as telas (param de ouvir os ciclos), depois os cadastros, o monitor e o banco: nada posta aviso para um banco já apagado.
        _viewModel?.Dispose();
        Cadastros?.Dispose();
        Monitor?.Dispose();
        Nucleo.Dispose();
    }
}
