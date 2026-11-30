using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.App.ViewModels;

/// <summary>
/// O estado dos dados locais para a tela: o texto do cabeçalho ("Dados atualizados há 5 min", "Sincronizando clientes 1.200 de 5.000", "Sem conexão,
/// dados de 14:32"), a barra de progresso, o botão "Sincronizar agora" e os avisos (divergência, sem permissão). Os ciclos vêm do
/// <see cref="AgendadorDeSincronizacao"/>, também os automáticos; os avisos chegam de qualquer thread e são levados à thread de interface.
/// </summary>
public sealed partial class SincronizacaoViewModel : ObservableObject, IDisposable
{
    private readonly CadastrosLocais _cadastros;
    private readonly ServicoDeSessao _sessao;
    private readonly MonitorDeConexao _monitor;
    private readonly Action<Action> _naInterface;
    private ResumoDosDados _resumo;
    private bool _estavaSincronizando;
    private bool _descartado;

    /// <summary>Cria o estado de sincronização.</summary>
    /// <param name="cadastros">Os cadastros locais.</param>
    /// <param name="sessao">A sessão.</param>
    /// <param name="monitor">O monitor de conexão.</param>
    /// <param name="naInterface">Leva um trecho à thread de interface; <c>null</c> roda direto.</param>
    public SincronizacaoViewModel(CadastrosLocais cadastros, ServicoDeSessao sessao, MonitorDeConexao monitor, Action<Action>? naInterface = null)
    {
        ArgumentNullException.ThrowIfNull(cadastros);
        ArgumentNullException.ThrowIfNull(sessao);
        ArgumentNullException.ThrowIfNull(monitor);

        _cadastros = cadastros;
        _sessao = sessao;
        _monitor = monitor;
        _naInterface = naInterface ?? (acao => acao());
        _resumo = cadastros.Status.Resumo();
        _estavaSincronizando = cadastros.Agendamento.EmAndamento;
        cadastros.Agendamento.Alterado += AoMudarOAgendamento;
        monitor.Alterado += AoMudarOutraCoisa;
        sessao.Alterada += AoMudarOutraCoisa;
    }

    /// <summary>Disparado (na thread de interface) quando um ciclo termina: as listas relêem o banco local.</summary>
    public event Action? DadosAtualizados;

    /// <summary>Há um ciclo em andamento.</summary>
    public bool Sincronizando => _cadastros.Agendamento.EmAndamento;

    /// <summary>O andamento do ciclo em curso.</summary>
    public ProgressoDaSincronizacao? Progresso => _cadastros.Agendamento.Progresso;

    /// <summary>A sessão está em dia (não vencida).</summary>
    public bool SessaoEmDia => _sessao.SessaoAtual is { Vencida: false };

    /// <summary>O botão "Sincronizar agora" pode ser usado.</summary>
    public bool PodeSincronizar => !Sincronizando && SessaoEmDia;

    /// <summary>A barra de progresso é mostrada durante o ciclo.</summary>
    public bool ProgressoVisivel => Sincronizando;

    /// <summary>A barra não sabe quanto falta (fase do manifesto, delta ou conferência).</summary>
    public bool ProgressoIndeterminado => Progresso is not { Total: > 0 };

    /// <summary>O valor da barra, de 0 a 100.</summary>
    public double ValorDoProgresso => Progresso is { Total: > 0 } progresso ? Math.Min(100d, progresso.Baixados * 100d / progresso.Total.Value) : 0d;

    /// <summary>O texto do cabeçalho.</summary>
    public string TextoDoStatus
    {
        get
        {
            if (Sincronizando)
            {
                return Progresso?.Texto ?? "Sincronizando";
            }

            var semConexao = _monitor.Estado == EstadoDeConexao.SemConexao || _cadastros.Agendamento.UltimoResultado?.Desfecho == DesfechoDaSincronizacao.SemConexao;
            if (semConexao)
            {
                return _resumo.UltimaSincronizacaoEm is { } ultima ? $"Sem conexão, dados de {HoraLocal(ultima)}" : "Sem conexão";
            }

            if (_resumo.NuncaSincronizou)
            {
                return "Sem sincronizar";
            }

            // O "há 5 min" é recalculado a cada leitura com o relógio, para envelhecer sem reler o banco.
            return StatusDosDados.TextoDeAtualizacao(_resumo.UltimaSincronizacaoEm, _cadastros.Status.Relogio.GetUtcNow())
                .Replace("Atualizado", "Dados atualizados", StringComparison.Ordinal);
        }
    }

    /// <summary>Há alguma entidade divergente do servidor.</summary>
    public bool MostrarAvisoDeDivergencia => _resumo.Divergentes.Count > 0;

    /// <summary>O aviso de divergência.</summary>
    public string TextoDoAvisoDeDivergencia =>
        $"Os cadastros de {JuntarNomes(_resumo.Divergentes)} ainda não conferem com o servidor. A próxima sincronização tenta de novo.";

    /// <summary>A mensagem do último ciclo quando ele não pôde rodar por permissão ou por erro do servidor.</summary>
    public string? MensagemDaSincronizacao => _cadastros.Agendamento.UltimoResultado is { Desfecho: DesfechoDaSincronizacao.SemPermissao or DesfechoDaSincronizacao.Erro } resultado
        ? resultado.Mensagem
        : null;

    /// <summary>Mostra a faixa com a <see cref="MensagemDaSincronizacao"/>.</summary>
    public bool MostrarMensagemDaSincronizacao => !string.IsNullOrEmpty(MensagemDaSincronizacao);

    /// <summary>Diz se a entidade ainda não foi sincronizada nenhuma vez neste computador.</summary>
    /// <param name="entidade">O nome da entidade.</param>
    /// <returns><c>true</c> se nunca foi.</returns>
    public bool PrimeiraCargaPendente(string entidade) => _resumo.De(entidade).Situacao == SituacaoDaEntidade.Nunca;

    /// <summary>O texto do estado vazio enquanto a primeira carga não aconteceu.</summary>
    public string TextoDaPrimeiraCarga
    {
        get
        {
            if (_cadastros.Agendamento.UltimoResultado is { Desfecho: DesfechoDaSincronizacao.SemPermissao } semPermissao && !Sincronizando)
            {
                return semPermissao.Mensagem ?? ResultadoDaSincronizacao.MensagemSemPermissao;
            }

            if (!SessaoEmDia)
            {
                return "Sua sessão venceu. Entre de novo para baixar os cadastros pela primeira vez.";
            }

            if (!Sincronizando && _monitor.Estado == EstadoDeConexao.SemConexao)
            {
                return "Conecte-se à internet para baixar os cadastros pela primeira vez.";
            }

            return "Baixando cadastros pela primeira vez...";
        }
    }

    /// <summary>A barra de progresso do estado vazio aparece (só enquanto baixa de verdade).</summary>
    public bool PrimeiraCargaComProgresso => Sincronizando && SessaoEmDia;

    /// <summary>Sincroniza agora, a pedido do usuário.</summary>
    /// <returns>Conclui quando o ciclo termina.</returns>
    [RelayCommand(CanExecute = nameof(PodeSincronizar))]
    public async Task SincronizarAgoraAsync() => await _cadastros.Agendamento.SincronizarAgoraAsync();

    /// <summary>Relê o texto do cabeçalho (o "há 5 min" envelhece com o tempo).</summary>
    public void AtualizarTexto() => _naInterface(NotificarTudo);

    /// <summary>Para de ouvir o agendador, o monitor e a sessão.</summary>
    public void Dispose()
    {
        _descartado = true;
        _cadastros.Agendamento.Alterado -= AoMudarOAgendamento;
        _monitor.Alterado -= AoMudarOutraCoisa;
        _sessao.Alterada -= AoMudarOutraCoisa;
    }

    private static string JuntarNomes(System.Collections.Generic.IReadOnlyList<string> nomes) => nomes.Count switch
    {
        0 => string.Empty,
        1 => nomes[0],
        _ => string.Join(", ", nomes.Take(nomes.Count - 1)) + " e " + nomes[^1],
    };

    private string HoraLocal(DateTimeOffset instante) =>
        TimeZoneInfo.ConvertTime(instante, _cadastros.Status.Relogio.LocalTimeZone).ToString("HH:mm", CultureInfo.InvariantCulture);

    private void AoMudarOAgendamento()
    {
        if (_descartado)
        {
            return;
        }

        // O aviso pode vir de uma thread de segundo plano: a leitura do banco fica aqui, fora da interface.
        var terminou = !_cadastros.Agendamento.EmAndamento;
        var novoResumo = terminou ? LerResumo() : null;
        _naInterface(() =>
        {
            if (_descartado)
            {
                return;
            }

            if (novoResumo is not null)
            {
                _resumo = novoResumo;
            }

            NotificarTudo();
            if (terminou && _estavaSincronizando)
            {
                _estavaSincronizando = false;
                DadosAtualizados?.Invoke();
            }
            else if (!terminou)
            {
                _estavaSincronizando = true;
            }
        });
    }

    private ResumoDosDados? LerResumo()
    {
        try
        {
            return _cadastros.Status.Resumo();
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            // O banco local pode estar sendo recriado (sair da conta): fica o último resumo conhecido.
            return null;
        }
    }

    private void AoMudarOutraCoisa() => _naInterface(() =>
    {
        if (!_descartado)
        {
            NotificarTudo();
        }
    });

    private void NotificarTudo()
    {
        OnPropertyChanged(nameof(Sincronizando));
        OnPropertyChanged(nameof(Progresso));
        OnPropertyChanged(nameof(SessaoEmDia));
        OnPropertyChanged(nameof(PodeSincronizar));
        OnPropertyChanged(nameof(ProgressoVisivel));
        OnPropertyChanged(nameof(ProgressoIndeterminado));
        OnPropertyChanged(nameof(ValorDoProgresso));
        OnPropertyChanged(nameof(TextoDoStatus));
        OnPropertyChanged(nameof(MostrarAvisoDeDivergencia));
        OnPropertyChanged(nameof(TextoDoAvisoDeDivergencia));
        OnPropertyChanged(nameof(MensagemDaSincronizacao));
        OnPropertyChanged(nameof(MostrarMensagemDaSincronizacao));
        OnPropertyChanged(nameof(TextoDaPrimeiraCarga));
        OnPropertyChanged(nameof(PrimeiraCargaComProgresso));
        SincronizarAgoraCommand.NotifyCanExecuteChanged();
        EstadoAlterado?.Invoke();
    }

    /// <summary>Disparado (na thread de interface) a cada mudança de estado, para as telas relerem o estado vazio.</summary>
    public event Action? EstadoAlterado;
}
