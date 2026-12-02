using System;

using Opusdom.Desktop.Core.Cadastros;

namespace Opusdom.Desktop.App.Pedidos;

/// <summary>
/// O que as telas precisam para cadastrar e corrigir cliente (a pesquisa do pedido e a tela Clientes): onde o cliente novo é gravado e se o usuário pode cadastrar
/// (<c>tenant.clientes.gerenciar</c>, lida na hora porque a permissão muda com o <c>/me</c>).
/// </summary>
/// <param name="Repositorio">Os clientes cadastrados neste computador.</param>
/// <param name="TemPermissao">Diz se o usuário conectado pode cadastrar cliente.</param>
public sealed record AcessoAoCadastroDeCliente(RepositorioDeClientesPendentes Repositorio, Func<bool> TemPermissao);
