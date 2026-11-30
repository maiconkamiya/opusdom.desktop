using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Pedidos;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.App.Pedidos;

/// <summary>
/// O estado do acompanhamento dos pedidos enviados para a tela: o "N aguardando liberação" do cabeçalho, a faixa que resume as mudanças de status, o
/// aviso de que a conta não pode consultar o andamento (uma vez por sessão) e o botão "Atualizar status" do detalhe, sempre com a explicação quando está
/// desabilitado. Os ciclos vêm do <see cref="AgendadorDeAcompanhamento"/>; os avisos chegam de qualquer thread e são levados à thread de interface.
/// </summary>
public sealed partial class AcompanhamentoViewModel : ObservableObject, IDisposable
{
    private readonly AcompanhamentoDePedidos _acompanhamento;
    private readonly ServicoDeSessao _sessao;
    private readonly MonitorDeConexao _monitor;
    private readonly Action<Action> _naInterface;
    private readonly HashSet<(Guid Id, DateTimeOffset? MudouEm)> _faixasFechadas = [];
    private bool _avisoDePermissaoDispensado;
    private bool _descartado;

    /// <summary>Cria o estado do acompanhamento e lê o que está gravado.</summary>
    /// <param name="acompanhamento">O acompanhamento (acompanhador e agendador).</param>
    /// <param name="sessao">A sessão.</param>
    /// <param name="monitor">O monitor de conexão.</param>
    /// <param name="naInterface">Leva um trecho à thread de interface; <c>null</c> roda direto.</param>
    public AcompanhamentoViewModel(AcompanhamentoDePedidos acompanhamento, ServicoDeSessao sessao, MonitorDeConexao monitor, Action<Action>? naInterface = null)
    {
        ArgumentNullException.ThrowIfNull(acompanhamento);
        ArgumentNullException.ThrowIfNull(sessao);
        ArgumentNullException.ThrowIfNull(monitor);

        _acompanhamento = acompanhamento;
        _sessao = sessao;
        _monitor = monitor;
        _naInterface = naInterface ?? (acao => acao());
        LerOEstado();
        _acompanhamento.Agendamento.Alterado += AoMudar;
        _sessao.Alterada += AoMudar;
        _monitor.Alterado += AoMudar;
    }

    /// <summary>Disparado (na thread de interface) quando algo do acompanhamento muda (o ciclo começa, anda ou termina; a conexão ou a sessão mudam).</summary>
    public event Action? Alterado;

    /// <summary>Quantos pedidos enviados estão Bloqueados ou Pendentes no servidor.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MostrarAguardandoLiberacao), nameof(TextoAguardandoLiberacao))]
    public partial int AguardandoLiberacao { get; set; }

    /// <summary>O cabeçalho mostra "N aguardando liberação" só quando N é maior que zero.</summary>
    public bool MostrarAguardandoLiberacao => AguardandoLiberacao > 0;

    /// <summary>"2 aguardando liberação".</summary>
    public string TextoAguardandoLiberacao => TextosDoAcompanhamento.AguardandoLiberacao(AguardandoLiberacao);

    /// <summary>O texto da faixa de mudanças: "O pedido 4 foi liberado e está Montado." ou "3 pedidos mudaram de status"; vazio sem mudança nova.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MostrarFaixaDeMudanca))]
    public partial string TextoDaFaixaDeMudanca { get; set; } = string.Empty;

    /// <summary>Mostra a faixa de mudanças (no máximo uma, que resume todas).</summary>
    public bool MostrarFaixaDeMudanca => TextoDaFaixaDeMudanca.Length > 0;

    /// <summary>A conta não pode consultar o andamento dos pedidos e a pessoa ainda não fechou o aviso.</summary>
    [ObservableProperty]
    public partial bool MostrarAvisoSemPermissao { get; set; }

    /// <summary>O aviso de falta de permissão (o combinado com a retaguarda).</summary>
    public string TextoDoAvisoSemPermissao => TextosDoAcompanhamento.MensagemSemPermissaoParaConsultar;

    /// <summary>Há um ciclo de acompanhamento em andamento.</summary>
    public bool EmAndamento => _acompanhamento.Agendamento.EmAndamento;

    /// <summary>"Atualizando status 2 de 3" durante o ciclo; vazio fora dele.</summary>
    public string TextoDoProgresso => EmAndamento ? _acompanhamento.Agendamento.Progresso?.Texto ?? "Atualizando status" : string.Empty;

    /// <summary>
    /// Por que o botão "Atualizar status" está desabilitado: sessão vencida, conta sem permissão de enviar/acompanhar, conta que não pode consultar
    /// ou sem conexão. Vazio quando pode atualizar.
    /// </summary>
    public string MotivoDeNaoAtualizar
    {
        get
        {
            if (EmAndamento)
            {
                return string.Empty;
            }

            var sessao = _sessao.SessaoAtual;
            if (sessao is null || sessao.Vencida)
            {
                return TextosDoAcompanhamento.MensagemSessaoVencida;
            }

            if (!sessao.Permissoes.Contains(AcompanhadorDePedidos.PermissaoNecessaria, StringComparer.Ordinal))
            {
                return TextosDoAcompanhamento.MensagemSemPermissaoDaConta;
            }

            if (_acompanhamento.Agendamento.SemPermissaoParaConsultar)
            {
                return TextosDoAcompanhamento.MensagemSemPermissaoParaConsultar;
            }

            return _monitor.Estado == EstadoDeConexao.SemConexao ? TextosDoAcompanhamento.MensagemSemConexao : string.Empty;
        }
    }

    /// <summary>"Atualizar status" pode ser usado.</summary>
    public bool PodeAtualizar => !EmAndamento && MotivoDeNaoAtualizar.Length == 0;

    /// <summary>Mostra a explicação do botão desabilitado.</summary>
    public bool MostrarMotivo => !EmAndamento && MotivoDeNaoAtualizar.Length > 0;

    /// <summary>O instante de agora (UTC), do relógio do módulo (nos testes, o falso).</summary>
    /// <returns>O instante.</returns>
    public DateTimeOffset Agora() => _acompanhamento.Pedidos.Relogio.GetUtcNow();

    /// <summary>O botão "Atualizar status": consulta já o servidor, sem esperar o próximo ciclo.</summary>
    /// <returns>Conclui quando o ciclo terminou.</returns>
    [RelayCommand(CanExecute = nameof(PodeAtualizar))]
    public async Task AtualizarStatusAsync()
    {
        await _acompanhamento.Agendamento.AtualizarAgoraAsync();
        _naInterface(Atualizar);
    }

    /// <summary>Fecha a faixa de mudanças (o ponto de "não visto" da lista continua até a pessoa abrir o pedido).</summary>
    [RelayCommand]
    public void FecharFaixaDeMudanca()
    {
        foreach (var mudanca in LerMudancas())
        {
            _faixasFechadas.Add((mudanca.Id, mudanca.MudouEm));
        }

        TextoDaFaixaDeMudanca = string.Empty;
    }

    /// <summary>Fecha o aviso de falta de permissão; ele não volta nesta sessão.</summary>
    [RelayCommand]
    public void FecharAvisoSemPermissao()
    {
        _avisoDePermissaoDispensado = true;
        MostrarAvisoSemPermissao = false;
    }

    /// <summary>Abrir o detalhe de um pedido enviado marca a mudança de status como vista.</summary>
    /// <param name="id">O UUID do pedido.</param>
    public void MarcarComoVisto(Guid id)
    {
        try
        {
            if (_acompanhamento.Pedidos.Acompanhamento.MarcarComoVisto(id))
            {
                Atualizar();
            }
        }
        catch (Exception excecao) when (excecao is SqliteException or System.IO.IOException)
        {
            // Não conseguir marcar como visto não pode impedir o vendedor de ler o pedido.
        }
    }

    /// <summary>Para de ouvir o acompanhamento, a sessão e o monitor.</summary>
    public void Dispose()
    {
        _descartado = true;
        _acompanhamento.Agendamento.Alterado -= AoMudar;
        _sessao.Alterada -= AoMudar;
        _monitor.Alterado -= AoMudar;
    }

    private IReadOnlyList<MudancaDeStatus> LerMudancas()
    {
        try
        {
            return _acompanhamento.Pedidos.Acompanhamento.ListarMudancasNaoVistas();
        }
        catch (Exception excecao) when (excecao is SqliteException or System.IO.IOException)
        {
            return [];
        }
    }

    private int LerAguardando()
    {
        try
        {
            return _acompanhamento.Pedidos.Acompanhamento.ContarAguardandoLiberacao();
        }
        catch (Exception excecao) when (excecao is SqliteException or System.IO.IOException)
        {
            return 0;
        }
    }

    private void LerOEstado()
    {
        AguardandoLiberacao = LerAguardando();
        var novas = LerMudancas().Where(mudanca => !_faixasFechadas.Contains((mudanca.Id, mudanca.MudouEm))).ToList();
        TextoDaFaixaDeMudanca = novas.Count switch
        {
            0 => string.Empty,
            1 => TextosDoAcompanhamento.AvisoDaMudanca(novas[0].NumeroLocal, novas[0].StatusAnterior, novas[0].StatusAtual),
            _ => TextosDoAcompanhamento.ResumoDasMudancas(novas.Count),
        };
        MostrarAvisoSemPermissao = _acompanhamento.Agendamento.SemPermissaoParaConsultar && !_avisoDePermissaoDispensado;
        if (!_acompanhamento.Agendamento.SemPermissaoParaConsultar)
        {
            // Um novo login esquece o 403; se ele voltar, o aviso volta a valer uma vez.
            _avisoDePermissaoDispensado = false;
        }
    }

    private void AoMudar() => _naInterface(Atualizar);

    private void Atualizar()
    {
        if (_descartado)
        {
            return;
        }

        LerOEstado();
        OnPropertyChanged(nameof(EmAndamento));
        OnPropertyChanged(nameof(TextoDoProgresso));
        OnPropertyChanged(nameof(MotivoDeNaoAtualizar));
        OnPropertyChanged(nameof(PodeAtualizar));
        OnPropertyChanged(nameof(MostrarMotivo));
        AtualizarStatusCommand.NotifyCanExecuteChanged();
        Alterado?.Invoke();
    }
}
