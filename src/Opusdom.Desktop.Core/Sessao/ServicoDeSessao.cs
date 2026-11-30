using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Api;
using Opusdom.Desktop.Core.Dados;
using Opusdom.Desktop.Core.Seguranca;

namespace Opusdom.Desktop.Core.Sessao;

/// <summary>Como terminou a atualização do perfil (<c>/me</c>).</summary>
public enum ResultadoDaAtualizacao
{
    /// <summary>Perfil e permissões atualizados.</summary>
    Atualizado,

    /// <summary>Não há sessão aberta.</summary>
    SemSessao,

    /// <summary>Sem conexão com o servidor: a sessão segue como estava.</summary>
    SemConexao,

    /// <summary>O servidor recusou o token (401): a sessão foi marcada como vencida, sem apagar dados.</summary>
    SessaoVencida,

    /// <summary>O servidor respondeu com outro erro.</summary>
    Erro,
}

/// <summary>
/// A sessão do usuário neste computador. O token fica só no cofre; o banco guarda o retrato da <see cref="Sessao"/> (quem, empresa, permissões) e um
/// marcador de que há token. Um 401 marca a sessão como vencida **sem apagar nada** (a fila de envio das próximas fases depende disso); só "Sair"
/// apaga o banco e o cofre.
/// </summary>
public sealed class ServicoDeSessao
{
    /// <summary>O nome do token no cofre.</summary>
    public const string ChaveDoToken = "token";

    /// <summary>A mensagem quando não se alcança o servidor na hora de entrar.</summary>
    public const string MensagemSemConexaoAoEntrar = "Sem conexão com o servidor. Conecte-se à internet para entrar pela primeira vez.";

    private const string MensagemDeRespostaInvalida = "O servidor devolveu uma resposta que o aplicativo não entendeu.";

    private readonly ClienteApi _api;
    private readonly BancoLocal _banco;
    private readonly ICofreDeSegredos _cofre;
    private readonly RepositorioDeSessao _repositorio;
    private readonly string _nomeDoDispositivo;
    private readonly TimeProvider _relogio;
    private readonly object _trava = new();
    private Sessao? _sessao;

    /// <summary>Cria o serviço.</summary>
    /// <param name="api">O cliente da API.</param>
    /// <param name="banco">O banco local (já aberto).</param>
    /// <param name="cofre">O cofre onde fica o token.</param>
    /// <param name="nomeDoDispositivo">O <c>device_name</c> enviado no login, por exemplo <c>OpusDom Desktop (CAIXA-01)</c>.</param>
    /// <param name="relogio">O relógio (os testes injetam um).</param>
    public ServicoDeSessao(ClienteApi api, BancoLocal banco, ICofreDeSegredos cofre, string nomeDoDispositivo, TimeProvider? relogio = null)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(banco);
        ArgumentNullException.ThrowIfNull(cofre);
        ArgumentException.ThrowIfNullOrWhiteSpace(nomeDoDispositivo);

        _api = api;
        _banco = banco;
        _cofre = cofre;
        _repositorio = new RepositorioDeSessao(banco);
        _nomeDoDispositivo = nomeDoDispositivo;
        _relogio = relogio ?? TimeProvider.System;
        _api.SessaoVencida += MarcarVencida;
    }

    /// <summary>Disparado quando a sessão muda (entrou, saiu, venceu, perfil atualizado).</summary>
    public event Action? Alterada;

    /// <summary>A sessão atual, ou <c>null</c> se ninguém entrou neste computador.</summary>
    public Sessao? SessaoAtual
    {
        get
        {
            lock (_trava)
            {
                return _sessao;
            }
        }
    }

    /// <summary>O <c>device_name</c> do app: <c>OpusDom Desktop ({nome da máquina})</c>.</summary>
    /// <returns>O texto.</returns>
    public static string NomeDoDispositivoPadrao() => $"OpusDom Desktop ({Environment.MachineName})";

    /// <summary>
    /// Lê a sessão gravada, para o app abrir direto na tela inicial, sem internet. Se há retrato mas o token sumiu do cofre (outro usuário do Windows,
    /// por exemplo), a sessão volta como vencida: os dados locais ficam e o usuário só precisa entrar de novo.
    /// </summary>
    public void Restaurar()
    {
        var gravada = _repositorio.Ler();
        var tokenExiste = !string.IsNullOrEmpty(_cofre.Ler(ChaveDoToken));

        if (gravada is null)
        {
            if (tokenExiste)
            {
                _cofre.Apagar(ChaveDoToken);
            }

            Definir(null, notificar: false);

            return;
        }

        if (!tokenExiste && !gravada.Vencida)
        {
            gravada = gravada with { Vencida = true };
            _repositorio.Gravar(gravada);
        }

        Definir(gravada, notificar: false);
    }

    /// <summary>Entra com empresa, e-mail e senha.</summary>
    /// <param name="empresa">O código da empresa.</param>
    /// <param name="email">O e-mail.</param>
    /// <param name="senha">A senha. Nunca é guardada nem registrada.</param>
    /// <param name="cancelamento">Cancelamento.</param>
    /// <returns>Entrou, pede o código de verificação ou não entrou.</returns>
    public async Task<ResultadoDoLogin> EntrarAsync(string empresa, string email, string senha, CancellationToken cancelamento = default)
    {
        var pedido = new PedidoDeLogin
        {
            Empresa = (empresa ?? string.Empty).Trim(),
            Email = (email ?? string.Empty).Trim(),
            Senha = senha ?? string.Empty,
            NomeDoDispositivo = _nomeDoDispositivo,
        };

        var resultado = await _api.PostarAsync<RespostaDoLogin>("/login", pedido, new OpcoesDaChamada { Autenticada = false }, cancelamento).ConfigureAwait(false);

        return await TratarRespostaDeLoginAsync(resultado, cancelamento).ConfigureAwait(false);
    }

    /// <summary>Conclui o login de uma conta com verificação em duas etapas.</summary>
    /// <param name="desafio">O desafio devolvido por <see cref="EntrarAsync"/>.</param>
    /// <param name="codigo">O código do aplicativo autenticador ou um código de recuperação. Nunca é guardado nem registrado.</param>
    /// <param name="cancelamento">Cancelamento.</param>
    /// <returns>Entrou ou não entrou.</returns>
    public async Task<ResultadoDoLogin> ConcluirSegundoFatorAsync(string desafio, string codigo, CancellationToken cancelamento = default)
    {
        var pedido = new PedidoDeSegundoFator
        {
            Desafio = desafio ?? string.Empty,
            Codigo = (codigo ?? string.Empty).Trim(),
            NomeDoDispositivo = _nomeDoDispositivo,
        };

        var resultado = await _api.PostarAsync<RespostaDoLogin>("/login/2fa", pedido, new OpcoesDaChamada { Autenticada = false }, cancelamento).ConfigureAwait(false);

        return await TratarRespostaDeLoginAsync(resultado, cancelamento).ConfigureAwait(false);
    }

    /// <summary>Lê <c>/me</c> e renova o retrato do usuário, da empresa e das permissões.</summary>
    /// <param name="cancelamento">Cancelamento.</param>
    /// <returns>Como terminou.</returns>
    public async Task<ResultadoDaAtualizacao> AtualizarPerfilAsync(CancellationToken cancelamento = default)
    {
        var resultado = await AtualizarPerfilSemAvisarAsync(cancelamento).ConfigureAwait(false);
        if (resultado == ResultadoDaAtualizacao.Atualizado)
        {
            Alterada?.Invoke();
        }

        return resultado;
    }

    /// <summary>
    /// Sai da conta: tenta revogar o token no servidor (falha de rede não impede) e apaga o banco local e o cofre.
    /// </summary>
    /// <param name="cancelamento">Cancelamento.</param>
    /// <returns>Conclui quando os dados locais já foram apagados.</returns>
    public async Task SairAsync(CancellationToken cancelamento = default)
    {
        if (!string.IsNullOrEmpty(_cofre.Ler(ChaveDoToken)))
        {
            try
            {
                await _api.PostarAsync<Vazio>("/logout", null, new OpcoesDaChamada { TempoLimite = TimeSpan.FromSeconds(5) }, cancelamento).ConfigureAwait(false);
            }
            catch (Exception) when (!cancelamento.IsCancellationRequested)
            {
                // Sem rede, servidor fora do ar ou qualquer outra falha: sair não depende de o servidor confirmar.
            }
        }

        _banco.Apagar();
        _cofre.Apagar(ChaveDoToken);
        Definir(null, notificar: true);
    }

    /// <inheritdoc />
    public override string ToString() => nameof(ServicoDeSessao);

    private async Task<ResultadoDoLogin> TratarRespostaDeLoginAsync(ResultadoApi<RespostaDoLogin> resultado, CancellationToken cancelamento)
    {
        if (resultado.FalhaDeConexao)
        {
            return ResultadoDoLogin.DeErro(MensagemSemConexaoAoEntrar, semConexao: true);
        }

        if (!resultado.Sucesso)
        {
            return ResultadoDoLogin.DeErro(resultado.Erro!.Mensagem, esperarPor: resultado.Erro.EsperarPor);
        }

        var resposta = resultado.Valor;
        if (resposta.Requer2Fa)
        {
            return string.IsNullOrWhiteSpace(resposta.Desafio)
                ? ResultadoDoLogin.DeErro(MensagemDeRespostaInvalida)
                : ResultadoDoLogin.DeRequer2Fa(resposta.Desafio);
        }

        if (string.IsNullOrEmpty(resposta.Token) || resposta.Usuario is null || resposta.Tenant is null)
        {
            return ResultadoDoLogin.DeErro(MensagemDeRespostaInvalida);
        }

        var existente = SessaoAtual;
        if (existente is not null && (existente.UsuarioId != resposta.Usuario.Id || !string.Equals(existente.TenantId, resposta.Tenant.Id, StringComparison.Ordinal)))
        {
            // Outra conta num computador que ainda guarda os dados da primeira: o token recebido é descartado sem tocar no cofre nem no banco.
            await RevogarTokenRecusadoAsync(resposta.Token).ConfigureAwait(false);

            return ResultadoDoLogin.DeErro(
                $"Este computador está com a conta de {existente.UsuarioNome} ({existente.TenantNome}). Use \"Sair\" antes de entrar com outra conta.");
        }

        _cofre.Gravar(ChaveDoToken, resposta.Token);
        var sessao = new Sessao(
            resposta.Usuario.Id,
            resposta.Usuario.Nome,
            resposta.Usuario.Email,
            resposta.Tenant.Id,
            resposta.Tenant.Nome,
            [],
            resposta.ExpiraEm,
            Vencida: false,
            PerfilAtualizadoEm: null);
        _repositorio.Gravar(sessao);
        Definir(sessao, notificar: false);

        await AtualizarPerfilSemAvisarAsync(cancelamento).ConfigureAwait(false);
        Alterada?.Invoke();

        return ResultadoDoLogin.DeConcluido(SessaoAtual ?? sessao);
    }

    private async Task RevogarTokenRecusadoAsync(string token)
    {
        try
        {
            await _api.PostarAsync<Vazio>("/logout", null, new OpcoesDaChamada { TokenExplicito = token, TempoLimite = TimeSpan.FromSeconds(5) }).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Revogar é só para não deixar token órfão no servidor; falhar aqui não muda a recusa.
        }
    }

    private async Task<ResultadoDaAtualizacao> AtualizarPerfilSemAvisarAsync(CancellationToken cancelamento)
    {
        var atual = SessaoAtual;
        if (atual is null)
        {
            return ResultadoDaAtualizacao.SemSessao;
        }

        var resultado = await _api.ObterAsync<RespostaDoPerfil>("/me", cancelamento: cancelamento).ConfigureAwait(false);
        if (resultado.FalhaDeConexao)
        {
            return ResultadoDaAtualizacao.SemConexao;
        }

        if (!resultado.Sucesso)
        {
            return resultado.Erro!.Status == 401 ? ResultadoDaAtualizacao.SessaoVencida : ResultadoDaAtualizacao.Erro;
        }

        var perfil = resultado.Valor;
        if (perfil.Usuario is null || perfil.Tenant is null)
        {
            return ResultadoDaAtualizacao.Erro;
        }

        var nova = (SessaoAtual ?? atual) with
        {
            UsuarioId = perfil.Usuario.Id,
            UsuarioNome = perfil.Usuario.Nome,
            UsuarioEmail = perfil.Usuario.Email,
            TenantId = perfil.Tenant.Id,
            TenantNome = perfil.Tenant.Nome,
            Permissoes = (perfil.Permissoes ?? []).ToList(),
            Vencida = false,
            PerfilAtualizadoEm = _relogio.GetUtcNow(),
        };
        _repositorio.Gravar(nova);
        Definir(nova, notificar: false);

        return ResultadoDaAtualizacao.Atualizado;
    }

    private void MarcarVencida()
    {
        Sessao? vencida;
        lock (_trava)
        {
            if (_sessao is null || _sessao.Vencida)
            {
                return;
            }

            vencida = _sessao with { Vencida = true };
            _sessao = vencida;
        }

        _repositorio.MarcarVencida();
        Alterada?.Invoke();
    }

    private void Definir(Sessao? sessao, bool notificar)
    {
        lock (_trava)
        {
            _sessao = sessao;
        }

        if (notificar)
        {
            Alterada?.Invoke();
        }
    }
}
