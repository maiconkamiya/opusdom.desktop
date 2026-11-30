using System;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Dados;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>O módulo Pedido de venda ligado ao banco local e aos cadastros: o repositório de pedidos, o validador, a fila de envio e o acompanhamento dos enviados no banco.</summary>
public sealed class PedidosLocais
{
    /// <summary>Liga o módulo ao banco e à consulta de cadastros e preços.</summary>
    /// <param name="banco">O banco local (já aberto).</param>
    /// <param name="catalogo">A consulta dos cadastros locais.</param>
    /// <param name="precos">O preço local.</param>
    /// <param name="relogio">O relógio (os testes injetam um); <c>null</c> usa o do sistema.</param>
    public PedidosLocais(BancoLocal banco, CatalogoLocal catalogo, PrecoLocal precos, TimeProvider? relogio = null)
    {
        ArgumentNullException.ThrowIfNull(banco);
        ArgumentNullException.ThrowIfNull(catalogo);
        ArgumentNullException.ThrowIfNull(precos);

        Relogio = relogio ?? TimeProvider.System;
        Catalogo = catalogo;
        Precos = precos;
        Validador = new ValidadorDoPedido(catalogo, precos, Relogio);
        Repositorio = new RepositorioDePedidos(banco, Validador, Relogio);
        Fila = new FilaDeEnvio(banco);
        Acompanhamento = new RepositorioDoAcompanhamento(banco);
    }

    /// <summary>O relógio do módulo.</summary>
    public TimeProvider Relogio { get; }

    /// <summary>A consulta dos cadastros locais.</summary>
    public CatalogoLocal Catalogo { get; }

    /// <summary>O preço local.</summary>
    public PrecoLocal Precos { get; }

    /// <summary>O validador das regras do pedido.</summary>
    public ValidadorDoPedido Validador { get; }

    /// <summary>Os pedidos gravados neste computador.</summary>
    public RepositorioDePedidos Repositorio { get; }

    /// <summary>A fila de envio no banco local (estado de envio, recusa e resposta do servidor de cada pedido).</summary>
    public FilaDeEnvio Fila { get; }

    /// <summary>O que o acompanhamento guarda dos pedidos enviados (status mais novo, mudança não vista, pedido não encontrado).</summary>
    public RepositorioDoAcompanhamento Acompanhamento { get; }
}
