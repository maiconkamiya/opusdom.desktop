using System.Threading.Tasks;

using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class PadroesDoPedidoTestes
{
    private static PedidoLocal Aplicar(AmbienteDePedidos ambiente, PedidoLocal pedido, long clienteId)
    {
        var catalogo = ambiente.Cadastros.Catalogo;

        return PadroesDoPedido.AplicarCliente(
            pedido,
            catalogo.ObterCliente(clienteId)!,
            catalogo.ListarRegioes(incluirInativas: true),
            catalogo.ListarTiposDeCobranca(incluirInativos: true),
            catalogo.ListarPlanos(incluirInativos: true));
    }

    [Fact]
    public async Task Escolher_o_cliente_preenche_regiao_tipo_plano_e_o_primeiro_endereco()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var vazio = ambiente.Repositorio.Criar() with { EmpresaId = 1 };

        var pedido = Aplicar(ambiente, vazio, 1);

        Assert.Equal(1, pedido.ClienteId);
        Assert.Equal(1, pedido.RegiaoId);
        Assert.Equal(2, pedido.TipoCobrancaId);
        Assert.Equal(2, pedido.PlanoPagamentoId);
        Assert.Equal(101, pedido.ClienteEnderecoId);
        Assert.Equal(1, pedido.EmpresaId);
    }

    [Fact]
    public async Task Cliente_sem_endereco_deixa_o_endereco_em_branco()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var pedido = Aplicar(ambiente, ambiente.Repositorio.Criar() with { EmpresaId = 1 }, 3);

        Assert.Null(pedido.ClienteEnderecoId);
        Assert.Equal(1, pedido.RegiaoId);
        Assert.Equal(1, pedido.TipoCobrancaId);
        Assert.Equal(1, pedido.PlanoPagamentoId);
    }

    [Fact]
    public async Task Trocar_de_cliente_troca_todos_os_padroes()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var primeiro = Aplicar(ambiente, ambiente.Repositorio.Criar() with { EmpresaId = 1 }, 1);

        var segundo = Aplicar(ambiente, primeiro, 2);

        Assert.Equal(2, segundo.ClienteId);
        Assert.Equal(2, segundo.RegiaoId);
        Assert.Equal(1, segundo.TipoCobrancaId);
        Assert.Equal(1, segundo.PlanoPagamentoId);
        Assert.Equal(103, segundo.ClienteEnderecoId);
    }

    [Fact]
    public async Task Tipo_do_cliente_que_nao_vale_para_a_empresa_nao_entra_e_leva_o_plano_junto()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        // O Boleto (padrão do cliente 1) só vale para a empresa 1.
        var pedido = Aplicar(ambiente, ambiente.Repositorio.Criar() with { EmpresaId = 2 }, 1);

        Assert.Null(pedido.TipoCobrancaId);
        Assert.Null(pedido.PlanoPagamentoId);
        Assert.Equal(1, pedido.RegiaoId);
    }

    [Fact]
    public async Task Regiao_inativa_do_cliente_e_plano_inativo_nao_entram()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        ambiente.ExecutarSql("UPDATE regioes SET ativo = 0 WHERE id = 1; UPDATE planos_pagamento SET ativo = 0 WHERE id = 2;");

        var pedido = Aplicar(ambiente, ambiente.Repositorio.Criar() with { EmpresaId = 1 }, 1);

        Assert.Null(pedido.RegiaoId);
        Assert.Equal(2, pedido.TipoCobrancaId);
        Assert.Null(pedido.PlanoPagamentoId);
    }

    [Fact]
    public async Task Sem_empresa_escolhida_o_tipo_do_cliente_entra_e_a_validacao_confere_depois()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var pedido = Aplicar(ambiente, ambiente.Repositorio.Criar(), 1);

        Assert.Equal(2, pedido.TipoCobrancaId);
        Assert.Equal(2, pedido.PlanoPagamentoId);
    }
}
