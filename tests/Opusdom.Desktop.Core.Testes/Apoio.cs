using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Api;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Configuracao;
using Opusdom.Desktop.Core.Dados;
using Opusdom.Desktop.Core.Seguranca;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>Uma pasta temporária que some no fim do teste.</summary>
internal sealed class PastaTemporaria : IDisposable
{
    public PastaTemporaria()
    {
        Caminho = Path.Combine(Path.GetTempPath(), "opusdom-desktop-testes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Caminho);
    }

    public string Caminho { get; }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Caminho, recursive: true);
        }
        catch (IOException)
        {
            // Resíduo em /tmp não derruba o teste.
        }
    }
}

/// <summary>O que o app enviou numa requisição.</summary>
internal sealed record RequisicaoRegistrada(string Metodo, string Caminho, IReadOnlyDictionary<string, string> Cabecalhos, string Corpo, string Consulta = "");

/// <summary>O servidor simulado: responde por "METODO /caminho" e registra tudo o que recebeu. Sem rota, responde 404.</summary>
internal sealed class ManipuladorSimulado : HttpMessageHandler
{
    private readonly Dictionary<string, Func<RequisicaoRegistrada, CancellationToken, Task<HttpResponseMessage>>> _rotas = new(StringComparer.Ordinal);
    private readonly List<(string Metodo, string Prefixo, Func<RequisicaoRegistrada, CancellationToken, Task<HttpResponseMessage>> Acao)> _rotasPorPrefixo = [];

    public List<RequisicaoRegistrada> Requisicoes { get; } = [];

    /// <summary>Quando verdadeiro, toda chamada falha como se não houvesse rede.</summary>
    public bool SemRede { get; set; }

    public void Responder(string metodo, string caminho, HttpStatusCode status, string json, params (string Nome, string Valor)[] cabecalhos) =>
        _rotas[Chave(metodo, caminho)] = (_, _) => Task.FromResult(Resposta(status, json, cabecalhos));

    public void Responder(string metodo, string caminho, Func<RequisicaoRegistrada, CancellationToken, Task<HttpResponseMessage>> acao) =>
        _rotas[Chave(metodo, caminho)] = acao;

    /// <summary>Responde a qualquer caminho que comece com o prefixo (rotas com id no meio, como <c>/pedidos-venda/1001</c>). A rota exata, se houver, vence.</summary>
    public void ResponderPorPrefixo(string metodo, string prefixo, Func<RequisicaoRegistrada, CancellationToken, Task<HttpResponseMessage>> acao) =>
        _rotasPorPrefixo.Add((metodo, prefixo, acao));

    public int Quantidade(string metodo, string caminho) => Requisicoes.FindAll(r => r.Metodo == metodo && r.Caminho == caminho).Count;

    public static HttpResponseMessage Resposta(HttpStatusCode status, string json, params (string Nome, string Valor)[] cabecalhos)
    {
        var resposta = new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        foreach (var (nome, valor) in cabecalhos)
        {
            resposta.Headers.TryAddWithoutValidation(nome, valor);
        }

        return resposta;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var cabecalhos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cabecalho in request.Headers)
        {
            cabecalhos[cabecalho.Key] = string.Join(",", cabecalho.Value);
        }

        var corpo = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        var registro = new RequisicaoRegistrada(request.Method.Method, request.RequestUri!.AbsolutePath, cabecalhos, corpo, request.RequestUri.Query);
        lock (Requisicoes)
        {
            Requisicoes.Add(registro);
        }

        if (SemRede)
        {
            throw new HttpRequestException("Rede simulada fora do ar.");
        }

        if (_rotas.TryGetValue(Chave(registro.Metodo, registro.Caminho), out var acao))
        {
            return await acao(registro, cancellationToken);
        }

        foreach (var (metodo, prefixo, porPrefixo) in _rotasPorPrefixo)
        {
            if (metodo == registro.Metodo && registro.Caminho.StartsWith(prefixo, StringComparison.Ordinal))
            {
                return await porPrefixo(registro, cancellationToken);
            }
        }

        return Resposta(HttpStatusCode.NotFound, "{\"message\":\"No query results.\"}");
    }

    private static string Chave(string metodo, string caminho) => metodo + " " + caminho;
}

/// <summary>O agendador falso: guarda a ação e só roda quando o teste manda.</summary>
internal sealed class AgendadorFalso : IAgendador
{
    public Func<Task>? Acao { get; private set; }

    public TimeSpan? Intervalo { get; private set; }

    public int Agendamentos { get; private set; }

    public bool Ativo { get; private set; }

    public IDisposable Repetir(TimeSpan intervalo, Func<Task> acao)
    {
        Acao = acao;
        Intervalo = intervalo;
        Agendamentos++;
        Ativo = true;

        return new Descarte(this);
    }

    public Task Disparar() => Acao!();

    private sealed class Descarte(AgendadorFalso dono) : IDisposable
    {
        public void Dispose() => dono.Ativo = false;
    }
}

/// <summary>O aviso de rede do sistema, disparado à mão.</summary>
internal sealed class NotificadorDeRedeFalso : INotificadorDeRede
{
    public event Action<bool>? DisponibilidadeAlterada;

    public void Disparar(bool disponivel) => DisponibilidadeAlterada?.Invoke(disponivel);
}

/// <summary>Um relógio que só anda quando o teste manda.</summary>
internal sealed class RelogioFalso(DateTimeOffset inicio) : TimeProvider
{
    private DateTimeOffset _agora = inicio;

    public override DateTimeOffset GetUtcNow() => _agora;

    public void Avancar(TimeSpan tempo) => _agora += tempo;
}

/// <summary>Tudo ligado como no app, mas com servidor simulado, cofre em memória e pasta temporária.</summary>
internal sealed class Ambiente : IDisposable
{
    public const string TokenDeTeste = "tok_SEGREDO_9f3a7c1e5b";

    private readonly PastaTemporaria _pasta = new();

    public Ambiente()
    {
        Banco = new BancoLocal(_pasta.Caminho);
        Banco.Abrir();
        Servidor = new ConfiguracaoDoServidor(Banco);
        Api = new ClienteApi(Manipulador, () => Servidor.UrlBase, () => Cofre.Ler(ServicoDeSessao.ChaveDoToken));
        Relogio = new RelogioFalso(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        Sessao = new ServicoDeSessao(Api, Banco, Cofre, "OpusDom Desktop (MAQUINA-01)", Relogio);
    }

    public string Pasta => _pasta.Caminho;

    public ManipuladorSimulado Manipulador { get; } = new();

    public CofreEmMemoria Cofre { get; } = new();

    public BancoLocal Banco { get; }

    public ConfiguracaoDoServidor Servidor { get; }

    public ClienteApi Api { get; }

    public RelogioFalso Relogio { get; }

    public ServicoDeSessao Sessao { get; }

    public string RespostaDeLoginSemDoisFatores(string token = TokenDeTeste) =>
        $$$"""
        {"token":"{{{token}}}","token_type":"Bearer","expires_at":"2026-12-30T12:00:00+00:00",
         "usuario":{"id":7,"nome":"Ana Souza","email":"ana@demonstracao.test"},
         "tenant":{"id":"loja-demo","nome":"Loja Demonstração"}}
        """;

    /// <summary>A resposta de login de uma conta qualquer (para testar a troca de conta).</summary>
    public static string RespostaDeLoginDe(string token, long usuarioId, string usuarioNome, string tenantId, string tenantNome) =>
        $$$"""
        {"token":"{{{token}}}","token_type":"Bearer","expires_at":null,
         "usuario":{"id":{{{usuarioId}}},"nome":"{{{usuarioNome}}}","email":"outra@demonstracao.test"},
         "tenant":{"id":"{{{tenantId}}}","nome":"{{{tenantNome}}}"}}
        """;

    public const string RespostaDoPerfil =
        """
        {"usuario":{"id":7,"nome":"Ana Souza","email":"ana@demonstracao.test"},
         "tenant":{"id":"loja-demo","nome":"Loja Demonstração"},
         "permissoes":["tenant.pedidos-venda.ver","tenant.pedidos-venda.gerenciar"]}
        """;

    /// <summary>O perfil da Ana com a permissão de cadastrar cliente (<c>tenant.clientes.gerenciar</c>), a da A7.</summary>
    public const string RespostaDoPerfilComClientes =
        """
        {"usuario":{"id":7,"nome":"Ana Souza","email":"ana@demonstracao.test"},
         "tenant":{"id":"loja-demo","nome":"Loja Demonstração"},
         "permissoes":["tenant.pedidos-venda.ver","tenant.pedidos-venda.gerenciar","tenant.clientes.ver","tenant.clientes.gerenciar"]}
        """;

    /// <summary>Registra login sem 2FA e /me com sucesso.</summary>
    /// <param name="permissaoDeClientes"><c>true</c> dá à Ana a permissão de cadastrar cliente.</param>
    public void ConfigurarLoginNormal(bool permissaoDeClientes = false)
    {
        Manipulador.Responder("POST", "/api/mobile/v1/login", HttpStatusCode.OK, RespostaDeLoginSemDoisFatores());
        Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.OK, permissaoDeClientes ? RespostaDoPerfilComClientes : RespostaDoPerfil);
        Manipulador.Responder("POST", "/api/mobile/v1/logout", HttpStatusCode.NoContent, string.Empty);
    }

    public async Task<ResultadoDoLogin> EntrarComoAnaAsync() => await Sessao.EntrarAsync("loja-demo", "ana@demonstracao.test", "senha-da-ana-123");

    public void Dispose()
    {
        Api.Dispose();
        _pasta.Dispose();
    }
}
