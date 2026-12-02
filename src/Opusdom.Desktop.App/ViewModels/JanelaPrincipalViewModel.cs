using System;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Opusdom.Desktop.App.Servicos;
using Opusdom.Desktop.Core.Atualizacao;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Configuracao;
using Opusdom.Desktop.Core.Pedidos;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.App.ViewModels;

/// <summary>
/// A janela única: mostra o login quando não há sessão e a tela inicial quando há. Ouve a sessão para trocar de tela (entrou, saiu) e só mostra o login
/// por cima de uma sessão vencida quando o usuário pede, para nunca apagar dados locais sem querer.
/// </summary>
public sealed partial class JanelaPrincipalViewModel : ObservableObject, IDisposable
{
    private readonly ServicoDeSessao _sessao;
    private readonly MonitorDeConexao _monitor;
    private readonly CadastrosLocais _cadastros;
    private readonly PedidosLocais _pedidos;
    private readonly EnvioDePedidos _envio;
    private readonly AcompanhamentoDePedidos _acompanhamento;
    private readonly ConfiguracaoDoServidor _servidor;
    private readonly ServicoDeAtualizacao _servicoDeAtualizacao;
    private readonly IServicoDeDialogos _dialogos;
    private readonly Action<Action> _naInterface;

    /// <summary>Cria a janela.</summary>
    /// <param name="sessao">O serviço de sessão (já restaurado).</param>
    /// <param name="monitor">O monitor de conexão.</param>
    /// <param name="cadastros">Os cadastros locais e a sincronização.</param>
    /// <param name="pedidos">O módulo Pedido de venda (pedidos locais).</param>
    /// <param name="envio">O envio dos pedidos fechados ao servidor (enviador e agendador).</param>
    /// <param name="acompanhamento">O acompanhamento do andamento dos pedidos enviados.</param>
    /// <param name="servidor">A configuração do servidor.</param>
    /// <param name="atualizacao">O serviço que avisa de versão nova e atualiza o app.</param>
    /// <param name="dialogos">Os diálogos.</param>
    /// <param name="naInterface">Leva um trecho à thread de interface; <c>null</c> roda direto.</param>
    public JanelaPrincipalViewModel(
        ServicoDeSessao sessao,
        MonitorDeConexao monitor,
        CadastrosLocais cadastros,
        PedidosLocais pedidos,
        EnvioDePedidos envio,
        AcompanhamentoDePedidos acompanhamento,
        ConfiguracaoDoServidor servidor,
        ServicoDeAtualizacao atualizacao,
        IServicoDeDialogos dialogos,
        Action<Action>? naInterface = null)
    {
        ArgumentNullException.ThrowIfNull(sessao);
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(cadastros);
        ArgumentNullException.ThrowIfNull(pedidos);
        ArgumentNullException.ThrowIfNull(envio);
        ArgumentNullException.ThrowIfNull(acompanhamento);
        ArgumentNullException.ThrowIfNull(servidor);
        ArgumentNullException.ThrowIfNull(atualizacao);
        ArgumentNullException.ThrowIfNull(dialogos);

        _sessao = sessao;
        _monitor = monitor;
        _cadastros = cadastros;
        _pedidos = pedidos;
        _envio = envio;
        _acompanhamento = acompanhamento;
        _servidor = servidor;
        _servicoDeAtualizacao = atualizacao;
        _dialogos = dialogos;
        _naInterface = naInterface ?? (acao => acao());
        Atualizacao = new AtualizacaoViewModel(atualizacao, envio, modelo => _dialogos.MostrarAtualizacaoAsync(modelo), _naInterface);
        Tela = sessao.SessaoAtual is null ? CriarLogin(podeVoltar: false) : CriarInicial();
        _sessao.Alterada += AoMudarASessao;
    }

    /// <summary>A tela em exibição: <see cref="LoginViewModel"/> ou <see cref="InicialViewModel"/>.</summary>
    [ObservableProperty]
    public partial object Tela { get; set; }

    /// <summary>A faixa "Nova versão disponível", o diálogo de atualização e a linha do "Sobre".</summary>
    public AtualizacaoViewModel Atualizacao { get; }

    /// <summary>O título da janela.</summary>
    public string Titulo => InformacoesDoProduto.Nome;

    /// <summary>O texto do rodapé: <c>OpusDom Desktop v0.1.0</c>.</summary>
    public string TextoDoRodape => InformacoesDoProduto.TextoDoRodape;

    /// <summary>
    /// O que o app faz ao abrir: com sessão em dia, renova o perfil (o que também descobre a conexão); com sessão vencida, só testa a conexão. Sem
    /// sessão não faz nada, porque o login já mostra o resultado de cada chamada. Depois, o agendador decide se sincroniza os cadastros (sessão em
    /// dia e conexão); o ciclo roda em segundo plano e esta chamada não espera por ele. O envio dos pedidos faz o mesmo: volta para a fila o pedido que
    /// ficou "enviando" quando o app fechou, arma o alarme da próxima tentativa e, com sessão em dia e conexão, envia o que está na fila.
    /// </summary>
    /// <returns>Conclui quando a primeira tentativa de falar com o servidor terminou.</returns>
    public async Task IniciarAsync()
    {
        var atual = _sessao.SessaoAtual;
        if (atual is null)
        {
            // Sem sessão não há o que sincronizar, mas o ciclo periódico precisa estar armado para quando a pessoa entrar.
            _ = _cadastros.Agendamento.AoAbrirOAppAsync();
            _ = _envio.Agendamento.AoAbrirOAppAsync();
            _ = _acompanhamento.Agendamento.AoAbrirOAppAsync();
            _ = _servicoDeAtualizacao.IniciarAsync();

            return;
        }

        if (atual.Vencida)
        {
            await _monitor.TestarAgoraAsync();
        }
        else
        {
            await _sessao.AtualizarPerfilAsync();
        }

        _ = _cadastros.Agendamento.AoAbrirOAppAsync();
        _ = _envio.Agendamento.AoAbrirOAppAsync();
        _ = _acompanhamento.Agendamento.AoAbrirOAppAsync();

        // Por último: a consulta da versão nunca atrasa a sessão nem os ciclos de dados; falha dela é silenciosa.
        _ = _servicoDeAtualizacao.IniciarAsync();
    }

    /// <summary>Abre a janela "Sobre".</summary>
    /// <returns>Conclui quando a janela fecha.</returns>
    [RelayCommand]
    public async Task MostrarSobreAsync() => await _dialogos.MostrarSobreAsync(Atualizacao);

    /// <summary>Para de ouvir a sessão e solta a tela atual.</summary>
    public void Dispose()
    {
        _sessao.Alterada -= AoMudarASessao;
        Atualizacao.Dispose();
        EncerrarTela(Tela);
    }

    private LoginViewModel CriarLogin(bool podeVoltar)
    {
        var atual = _sessao.SessaoAtual;

        return new LoginViewModel(
            _sessao,
            _servidor,
            _dialogos,
            aoCancelar: podeVoltar ? () => _naInterface(() => Trocar(CriarInicial())) : null,
            empresaInicial: podeVoltar ? atual?.TenantId : null,
            emailInicial: podeVoltar ? atual?.UsuarioEmail : null,
            naInterface: _naInterface);
    }

    private InicialViewModel CriarInicial() =>
        new(_sessao, _monitor, _cadastros, _pedidos, _envio, _acompanhamento, _dialogos, () => _naInterface(() => Trocar(CriarLogin(podeVoltar: true))), _naInterface);

    private void AoMudarASessao() => _naInterface(() =>
    {
        var sessao = _sessao.SessaoAtual;
        if (sessao is null)
        {
            if (Tela is not LoginViewModel)
            {
                Trocar(CriarLogin(podeVoltar: false));
            }
        }
        else if (Tela is LoginViewModel && !sessao.Vencida)
        {
            Trocar(CriarInicial());
        }
    });

    private void Trocar(object nova)
    {
        var antiga = Tela;
        Tela = nova;
        EncerrarTela(antiga);
    }

    private static void EncerrarTela(object tela)
    {
        switch (tela)
        {
            case InicialViewModel inicial:
                inicial.Dispose();
                break;
            case LoginViewModel login:
                login.Encerrar();
                break;
        }
    }
}
