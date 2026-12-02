using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>Os padrões do formulário de cliente novo (<c>GET /clientes/padroes</c>): buscados no fim da sincronização completa e nunca derrubam o ciclo.</summary>
public sealed class PadroesDoClienteNovoTestes
{
    [Fact]
    public async Task A_sincronizacao_completa_busca_e_guarda_os_padroes()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync(entrar: false, comPermissaoDeClientes: true);
        ambiente.Clientes.Padroes = (2, 2, 2);
        await ambiente.Nucleo.EntrarComoAnaAsync();

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.Concluida, resultado.Desfecho);
        Assert.Equal(1, ambiente.Clientes.ConsultasDePadroes);
        Assert.Equal(new PadroesDoClienteNovo(2, 2, 2), ambiente.Catalogo.ObterPadroesDoClienteNovo());
    }

    [Fact]
    public async Task Sem_a_permissao_de_cadastrar_cliente_os_padroes_nem_sao_pedidos()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        ambiente.Clientes.Padroes = (2, 2, 2);

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.Concluida, resultado.Desfecho);
        Assert.Equal(0, ambiente.Clientes.ConsultasDePadroes);
        Assert.Equal(PadroesDoClienteNovo.Nenhum, ambiente.Catalogo.ObterPadroesDoClienteNovo());
    }

    [Fact]
    public async Task Padroes_nulos_do_servidor_gravam_nenhum_padrao()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync(comPermissaoDeClientes: true);

        await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(1, ambiente.Clientes.ConsultasDePadroes);
        Assert.Equal(PadroesDoClienteNovo.Nenhum, ambiente.Catalogo.ObterPadroesDoClienteNovo());
    }

    [Fact]
    public async Task A_falha_na_busca_dos_padroes_nao_derruba_a_sincronizacao_e_mantem_o_valor_anterior()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync(comPermissaoDeClientes: true);
        ambiente.Clientes.Padroes = (1, 1, 1);
        await ambiente.Sincronizador.SincronizarAsync();
        ambiente.Clientes.Padroes = (3, 2, 2);
        ambiente.Clientes.FalharOsPadroes = true;

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.Concluida, resultado.Desfecho);
        Assert.Equal(2, ambiente.Clientes.ConsultasDePadroes);
        Assert.Equal(new PadroesDoClienteNovo(1, 1, 1), ambiente.Catalogo.ObterPadroesDoClienteNovo());
    }

    [Fact]
    public async Task A_sincronizacao_so_de_clientes_nao_busca_os_padroes()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync(comPermissaoDeClientes: true);
        await ambiente.Sincronizador.SincronizarAsync();
        Assert.Equal(1, ambiente.Clientes.ConsultasDePadroes);

        await ambiente.Sincronizador.SincronizarClientesAsync();

        Assert.Equal(1, ambiente.Clientes.ConsultasDePadroes);
    }

    [Fact]
    public async Task Padrao_de_cadastro_inativo_ou_sem_vinculo_vale_como_sem_padrao()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync(comPermissaoDeClientes: true);
        ambiente.Clientes.Padroes = (3, 1, 2);
        await ambiente.Sincronizador.SincronizarAsync();

        // O plano 2 não está vinculado ao tipo "Dinheiro" (1): o plano cai, o resto vale.
        Assert.Equal(new PadroesDoClienteNovo(3, 1, null), ambiente.Catalogo.ObterPadroesDoClienteNovo());

        ambiente.Clientes.Padroes = (3, 2, 2);
        await ambiente.Sincronizador.SincronizarAsync();
        Assert.Equal(new PadroesDoClienteNovo(3, 2, 2), ambiente.Catalogo.ObterPadroesDoClienteNovo());

        using (var conexao = ambiente.Nucleo.Banco.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText = "UPDATE regioes SET ativo = 0 WHERE id = 3; UPDATE tipos_cobranca SET ativo = 0 WHERE id = 2;";
            comando.ExecuteNonQuery();
        }

        // Região inativa e tipo inativo (e, sem tipo, o plano) deixam de valer.
        Assert.Equal(PadroesDoClienteNovo.Nenhum, ambiente.Catalogo.ObterPadroesDoClienteNovo());
    }
}
