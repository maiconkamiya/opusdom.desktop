using System;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Consultas;

namespace Opusdom.Desktop.App.Pedidos;

/// <summary>
/// O que as telas precisam para cadastrar e corrigir cliente (a pesquisa do pedido e a tela Clientes): onde o cliente novo é gravado e se o usuário pode cadastrar
/// (<c>tenant.clientes.gerenciar</c>, lida na hora porque a permissão muda com o <c>/me</c>).
/// </summary>
/// <param name="Repositorio">Os clientes cadastrados neste computador.</param>
/// <param name="TemPermissao">Diz se o usuário conectado pode cadastrar cliente.</param>
/// <param name="Consultas">As consultas de CNPJ, CEP e SEFAZ do formulário (só com internet); <c>null</c> deixa o formulário sem os botões "Buscar".</param>
public sealed record AcessoAoCadastroDeCliente(RepositorioDeClientesPendentes Repositorio, Func<bool> TemPermissao, AcessoAsConsultas? Consultas = null);

/// <summary>
/// O que o formulário "Cadastrar cliente" precisa para as consultas (A9): o serviço, o monitor de conexão (os botões ficam desativados sem internet) e a
/// empresa cujo certificado faz a consulta na SEFAZ.
/// </summary>
/// <param name="Servico">O serviço das consultas.</param>
/// <param name="Monitor">O monitor de conexão.</param>
/// <param name="NaInterface">Leva um trecho à thread de interface (o monitor avisa de outras threads); <c>null</c> roda direto.</param>
/// <param name="EmpresaDoPedido">A empresa do pedido que está sendo montado, quando o formulário abre pela pesquisa de cliente do pedido; <c>null</c> ou sem empresa usa a primeira do catálogo local.</param>
public sealed record AcessoAsConsultas(ServicoDeConsultas Servico, MonitorDeConexao Monitor, Action<Action>? NaInterface = null, Func<long?>? EmpresaDoPedido = null)
{
    /// <summary>A mesma ligação, com a empresa do pedido aberto no editor.</summary>
    /// <param name="empresaDoPedido">Devolve a empresa escolhida no pedido (lida na hora da consulta).</param>
    /// <returns>As consultas com a empresa do pedido.</returns>
    public AcessoAsConsultas ComEmpresaDoPedido(Func<long?> empresaDoPedido) => this with { EmpresaDoPedido = empresaDoPedido };
}
