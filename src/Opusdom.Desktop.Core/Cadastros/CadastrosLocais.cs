using System;

using Opusdom.Desktop.Core.Api;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Consultas;
using Opusdom.Desktop.Core.Dados;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>Os cadastros offline ligados entre si: consulta, preço, status, sincronizador e o agendador dos ciclos.</summary>
public sealed class CadastrosLocais : IDisposable
{
    private readonly bool _imagensSaoDeste;

    /// <summary>Liga os cadastros ao banco, à API, à sessão e ao monitor de conexão.</summary>
    /// <param name="banco">O banco local (já aberto).</param>
    /// <param name="api">O cliente da API.</param>
    /// <param name="sessao">A sessão.</param>
    /// <param name="monitor">O monitor de conexão.</param>
    /// <param name="agendador">O agendador do ciclo periódico de 10 minutos.</param>
    /// <param name="relogio">O relógio (os testes injetam um).</param>
    /// <param name="imagens">O cache das fotos dos produtos; <c>null</c> cria o do app, na pasta de dados do banco, com download real.</param>
    /// <param name="estoque">A consulta do estoque online; <c>null</c> usa a da API.</param>
    public CadastrosLocais(BancoLocal banco, ClienteApi api, ServicoDeSessao sessao, MonitorDeConexao monitor, IAgendador agendador, TimeProvider? relogio = null, CacheDeImagensDoProduto? imagens = null, IConsultaDeEstoque? estoque = null)
    {
        Catalogo = new CatalogoLocal(banco);
        Imagens = imagens ?? new CacheDeImagensDoProduto(CacheDeImagensDoProduto.PastaDoBanco(banco.PastaDeDados), relogio);
        _imagensSaoDeste = imagens is null;
        Estoque = estoque ?? new ConsultaDeEstoqueDoProduto(api);
        ClientesPendentes = new RepositorioDeClientesPendentes(banco, new ValidadorDoClienteNovo(Catalogo), relogio);
        Consultas = new ServicoDeConsultas(api);
        Precos = new PrecoLocal(banco);
        Status = new StatusDosDados(banco, relogio);
        Sincronizador = new SincronizadorDeCadastros(banco, api, sessao, relogio);
        Agendamento = new AgendadorDeSincronizacao(Sincronizador, sessao, monitor, agendador);
    }

    /// <summary>As fotos dos produtos: baixadas uma vez do endereço do cadastro e guardadas neste computador.</summary>
    public CacheDeImagensDoProduto Imagens { get; }

    /// <summary>O estoque de um produto, que só existe com internet.</summary>
    public IConsultaDeEstoque Estoque { get; }

    /// <summary>A consulta de clientes, produtos e listas de apoio.</summary>
    public CatalogoLocal Catalogo { get; }

    /// <summary>Os clientes cadastrados neste computador que ainda esperam o servidor (criar, corrigir, excluir e a fila de envio).</summary>
    public RepositorioDeClientesPendentes ClientesPendentes { get; }

    /// <summary>As consultas do cadastro de cliente (CNPJ, CEP e SEFAZ), que só funcionam com internet.</summary>
    public ServicoDeConsultas Consultas { get; }

    /// <summary>O cálculo de preço.</summary>
    public PrecoLocal Precos { get; }

    /// <summary>O estado dos dados locais.</summary>
    public StatusDosDados Status { get; }

    /// <summary>O sincronizador.</summary>
    public SincronizadorDeCadastros Sincronizador { get; }

    /// <summary>O agendador dos ciclos.</summary>
    public AgendadorDeSincronizacao Agendamento { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        Agendamento.Dispose();
        if (_imagensSaoDeste)
        {
            Imagens.Dispose();
        }
    }
}
