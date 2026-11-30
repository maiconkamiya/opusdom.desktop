using System;
using System.Threading;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Api;

namespace Opusdom.Desktop.Core.Conexao;

/// <summary>
/// Sabe se o servidor está ao alcance. Duas fontes: (a) o resultado de cada chamada à API (resposta ⇒ <see cref="EstadoDeConexao.Conectado"/>, falta de
/// resposta ⇒ <see cref="EstadoDeConexao.SemConexao"/>) e (b) um teste de alcance, disparado quando o sistema avisa que a rede voltou e, enquanto sem
/// conexão, a cada 30 segundos (<c>GET /me</c> sem token: qualquer resposta HTTP, mesmo 401, prova que o servidor responde).
/// </summary>
public sealed class MonitorDeConexao : IDisposable
{
    /// <summary>O intervalo do teste de alcance enquanto não há conexão.</summary>
    public static readonly TimeSpan IntervaloDoTeste = TimeSpan.FromSeconds(30);

    private readonly ClienteApi _api;
    private readonly IAgendador _agendador;
    private readonly INotificadorDeRede _rede;
    private readonly TimeProvider _relogio;
    private readonly object _trava = new();
    private EstadoDeConexao _estado = EstadoDeConexao.Desconhecido;
    private DateTimeOffset? _desde;
    private IDisposable? _repeticao;
    private bool _descartado;

    /// <summary>Cria o monitor e começa a escutar o cliente da API e a rede.</summary>
    /// <param name="api">O cliente da API, que também faz o teste de alcance.</param>
    /// <param name="agendador">O agendador do ciclo de 30 s.</param>
    /// <param name="rede">O aviso de rede do sistema.</param>
    /// <param name="relogio">O relógio (os testes injetam um).</param>
    public MonitorDeConexao(ClienteApi api, IAgendador agendador, INotificadorDeRede rede, TimeProvider? relogio = null)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(agendador);
        ArgumentNullException.ThrowIfNull(rede);

        _api = api;
        _agendador = agendador;
        _rede = rede;
        _relogio = relogio ?? TimeProvider.System;
        _api.ServidorRespondeu += RegistrarResultado;
        _rede.DisponibilidadeAlterada += AoMudarARede;
    }

    /// <summary>Disparado quando o estado muda (não a cada chamada).</summary>
    public event Action? Alterado;

    /// <summary>O estado atual.</summary>
    public EstadoDeConexao Estado
    {
        get
        {
            lock (_trava)
            {
                return _estado;
            }
        }
    }

    /// <summary>Desde quando o estado atual vale, ou <c>null</c> enquanto <see cref="EstadoDeConexao.Desconhecido"/>.</summary>
    public DateTimeOffset? Desde
    {
        get
        {
            lock (_trava)
            {
                return _desde;
            }
        }
    }

    /// <summary>Registra o resultado de uma tentativa de falar com o servidor.</summary>
    /// <param name="alcancou"><c>true</c> se o servidor respondeu (qualquer status).</param>
    public void RegistrarResultado(bool alcancou)
    {
        var mudou = false;
        lock (_trava)
        {
            if (_descartado)
            {
                return;
            }

            var novo = alcancou ? EstadoDeConexao.Conectado : EstadoDeConexao.SemConexao;
            if (_estado != novo)
            {
                _estado = novo;
                _desde = _relogio.GetUtcNow();
                mudou = true;
            }

            if (novo == EstadoDeConexao.SemConexao)
            {
                _repeticao ??= _agendador.Repetir(IntervaloDoTeste, () => TestarAgoraAsync());
            }
            else
            {
                _repeticao?.Dispose();
                _repeticao = null;
            }
        }

        if (mudou)
        {
            Alterado?.Invoke();
        }
    }

    /// <summary>Testa agora se o servidor responde e atualiza o estado.</summary>
    /// <param name="cancelamento">Cancelamento.</param>
    /// <returns>Conclui com o teste feito.</returns>
    public async Task TestarAgoraAsync(CancellationToken cancelamento = default)
    {
        // O próprio cliente avisa o resultado por ServidorRespondeu, que chama RegistrarResultado.
        await _api.TestarAlcanceAsync(cancelamento: cancelamento).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_trava)
        {
            _descartado = true;
            _repeticao?.Dispose();
            _repeticao = null;
        }

        _api.ServidorRespondeu -= RegistrarResultado;
        _rede.DisponibilidadeAlterada -= AoMudarARede;
    }

    /// <inheritdoc />
    public override string ToString() => $"{nameof(MonitorDeConexao)}({Estado})";

    private void AoMudarARede(bool disponivel)
    {
        if (!disponivel)
        {
            RegistrarResultado(alcancou: false);

            return;
        }

        _ = TestarAgoraAsync();
    }
}
