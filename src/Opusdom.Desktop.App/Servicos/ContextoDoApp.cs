using System;

using Opusdom.Desktop.Core;
using Opusdom.Desktop.Core.Api;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Configuracao;
using Opusdom.Desktop.Core.Dados;
using Opusdom.Desktop.Core.Pedidos;
using Opusdom.Desktop.Core.Seguranca;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.App.Servicos;

/// <summary>Os serviços do Core ligados como o app os usa de verdade: banco em <c>%LOCALAPPDATA%\OpusDomDesktop</c>, cofre DPAPI, rede real.</summary>
public sealed class ContextoDoApp : IDisposable
{
    private readonly ClienteApi _api;
    private readonly NotificadorDeRedeDoSistema _rede;

    private ContextoDoApp(BancoLocal banco, ConfiguracaoDoServidor servidor, ClienteApi api, ServicoDeSessao sessao, MonitorDeConexao monitor, CadastrosLocais cadastros, PedidosLocais pedidos, EnvioDePedidos envio, AcompanhamentoDePedidos acompanhamento, NotificadorDeRedeDoSistema rede)
    {
        Banco = banco;
        Servidor = servidor;
        _api = api;
        Sessao = sessao;
        Monitor = monitor;
        Cadastros = cadastros;
        Pedidos = pedidos;
        Envio = envio;
        Acompanhamento = acompanhamento;
        _rede = rede;
    }

    /// <summary>O banco local.</summary>
    public BancoLocal Banco { get; }

    /// <summary>A configuração do servidor.</summary>
    public ConfiguracaoDoServidor Servidor { get; }

    /// <summary>A sessão.</summary>
    public ServicoDeSessao Sessao { get; }

    /// <summary>O monitor de conexão.</summary>
    public MonitorDeConexao Monitor { get; }

    /// <summary>Os cadastros locais: consulta, preço e sincronização.</summary>
    public CadastrosLocais Cadastros { get; }

    /// <summary>Os pedidos de venda deste computador.</summary>
    public PedidosLocais Pedidos { get; }

    /// <summary>O envio dos pedidos fechados ao opusdom.app (enviador e agendador).</summary>
    public EnvioDePedidos Envio { get; }

    /// <summary>O acompanhamento do andamento dos pedidos enviados (acompanhador e agendador).</summary>
    public AcompanhamentoDePedidos Acompanhamento { get; }

    /// <summary>Abre o banco, restaura a sessão gravada e liga tudo.</summary>
    /// <param name="pasta">A pasta de dados; <c>null</c> usa <c>%LOCALAPPDATA%\OpusDomDesktop</c>.</param>
    /// <returns>O contexto pronto.</returns>
    /// <exception cref="EsquemaMaisNovoException">Os dados locais são de uma versão mais nova do app.</exception>
    public static ContextoDoApp Criar(string? pasta = null)
    {
        var banco = new BancoLocal(pasta ?? PastasDoApp.PastaDeDados());
        banco.Abrir();

        // Fora do Windows (só desenvolvimento) não há DPAPI: o token fica na memória e a sessão não sobrevive ao fechar o app.
        ICofreDeSegredos cofre = OperatingSystem.IsWindows()
            ? new CofreWindowsDpapi(pasta is null ? CofreWindowsDpapi.PastaPadrao() : System.IO.Path.Combine(pasta, "cofre"))
            : new CofreEmMemoria();

        var servidor = new ConfiguracaoDoServidor(banco);
        var api = new ClienteApi(null, () => servidor.UrlBase, () => cofre.Ler(ServicoDeSessao.ChaveDoToken));
        var sessao = new ServicoDeSessao(api, banco, cofre, ServicoDeSessao.NomeDoDispositivoPadrao());
        sessao.Restaurar();
        var rede = new NotificadorDeRedeDoSistema();
        var monitor = new MonitorDeConexao(api, new AgendadorComTemporizador(), rede);

        var cadastros = new CadastrosLocais(banco, api, sessao, monitor, new AgendadorComTemporizador());

        var pedidos = new PedidosLocais(banco, cadastros.Catalogo, cadastros.Precos);

        var envio = new EnvioDePedidos(pedidos, api, sessao, monitor, new AlarmeComTemporizador(), cadastros);

        var acompanhamento = new AcompanhamentoDePedidos(pedidos, api, sessao, monitor, envio, new AgendadorComTemporizador());

        return new ContextoDoApp(banco, servidor, api, sessao, monitor, cadastros, pedidos, envio, acompanhamento, rede);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Acompanhamento.Dispose();
        Envio.Dispose();
        Cadastros.Dispose();
        Monitor.Dispose();
        _rede.Dispose();
        _api.Dispose();
    }
}
