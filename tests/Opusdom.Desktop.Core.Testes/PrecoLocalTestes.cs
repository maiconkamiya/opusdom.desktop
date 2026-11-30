using System.Linq;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class PrecoLocalTestes
{
    private static async Task<AmbienteDeCadastros> AmbienteCarregadoAsync()
    {
        var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();

        return ambiente;
    }

    [Fact]
    public async Task Base_100_com_acrescimo_10_da_final_110_e_minimo_80_da_88()
    {
        using var ambiente = await AmbienteCarregadoAsync();

        var preco = ambiente.Precos.Calcular(1, 2, 1)!;

        Assert.Equal(110.0000m, preco.Final);
        Assert.Equal(88.0000m, preco.Minimo);
        Assert.Null(preco.DescontoMaximoPercentual);
    }

    [Fact]
    public async Task Regiao_sem_ajuste_mantem_os_valores_e_o_desconto_maximo_vem_do_servidor()
    {
        using var ambiente = await AmbienteCarregadoAsync();

        var preco = ambiente.Precos.Calcular(1, 1, 1)!;

        Assert.Equal(100.0000m, preco.Final);
        Assert.Equal(80.0000m, preco.Minimo);
        Assert.Equal(20.00m, preco.DescontoMaximoPercentual);
    }

    [Fact]
    public async Task Acrescimo_negativo_da_desconto_no_final_e_no_minimo()
    {
        using var ambiente = await AmbienteCarregadoAsync();

        var preco = ambiente.Precos.Calcular(1, 3, 1)!;

        Assert.Equal(95.0000m, preco.Final);
        Assert.Equal(76.0000m, preco.Minimo);
    }

    [Fact]
    public async Task Sem_preco_minimo_o_minimo_e_nulo_e_o_final_continua_calculado()
    {
        using var ambiente = await AmbienteCarregadoAsync();

        var preco = ambiente.Precos.Calcular(2, 1, 1)!;

        Assert.Equal(105.5000m, preco.Final);
        Assert.Null(preco.Minimo);
    }

    [Fact]
    public async Task Sem_linha_de_preco_ativa_devolve_nulo()
    {
        using var ambiente = await AmbienteCarregadoAsync();

        Assert.Null(ambiente.Precos.Calcular(2, 1, 2));
        Assert.Null(ambiente.Precos.Calcular(1, 3, 3));
        Assert.Null(ambiente.Precos.Calcular(1, 1, 999));
        Assert.Null(ambiente.Precos.Calcular(999, 1, 1));

        ambiente.Servidor.Alterar(Entidades.Precos, 5, Cenario.Base.AddHours(2), ativo: false);
        await ambiente.Sincronizador.SincronizarAsync();

        Assert.Null(ambiente.Precos.Calcular(1, 1, 2));
    }

    [Fact]
    public async Task Regiao_nula_aceita_a_primeira_linha_de_preco_da_empresa()
    {
        using var ambiente = await AmbienteCarregadoAsync();

        var preco = ambiente.Precos.Calcular(1, null, 3)!;

        Assert.Equal(29.9000m, preco.Final);
    }

    [Fact]
    public void Arredondamento_de_4_casas_e_meio_para_longe_do_zero_em_valor_com_5_casas()
    {
        var preco = PrecoLocal.Aplicar(0.0010m, 0.0010m, null, 5.00m);

        Assert.Equal(0.0011m, preco.Final);
        Assert.Equal(0.0011m, preco.Minimo);

        var negativo = PrecoLocal.Aplicar(0.0010m, null, null, -5.00m);
        Assert.Equal(0.0010m, negativo.Final);

        var cincoCasas = PrecoLocal.Aplicar(10.0050m, 10.0050m, null, 10.00m);
        Assert.Equal(11.0055m, cincoCasas.Final);
        Assert.Equal(11.0055m, cincoCasas.Minimo);

        var par = PrecoLocal.Aplicar(1.0005m, null, null, 5.00m);
        Assert.Equal(1.0505m, par.Final);
    }

    [Fact]
    public void Desconto_maximo_zero_vale_como_sem_desconto_maximo_igual_ao_servidor()
    {
        Assert.Null(PrecoLocal.Aplicar(10m, 8m, 0m, 0m).DescontoMaximoPercentual);
        Assert.Equal(15.50m, PrecoLocal.Aplicar(10m, 8m, 15.50m, 0m).DescontoMaximoPercentual);
    }

    [Fact]
    public async Task Tabela_de_precos_do_produto_lista_empresa_regiao_final_e_minimo_com_filtros()
    {
        using var ambiente = await AmbienteCarregadoAsync();

        var todas = ambiente.Precos.ListarDoProduto(1);
        var daMatriz = ambiente.Precos.ListarDoProduto(1, empresaId: 1);
        var interior = ambiente.Precos.ListarDoProduto(1, regiaoId: 2);
        var uma = ambiente.Precos.ListarDoProduto(1, 1, 3);

        Assert.Equal(4, todas.Count);
        Assert.Equal(["Loja Demonstração Filial", "Loja Demonstração Matriz", "Loja Demonstração Matriz", "Loja Demonstração Matriz"], todas.Select(l => l.EmpresaNome).ToArray());
        Assert.Equal(["Capital", "Interior", "Litoral"], daMatriz.Select(l => l.RegiaoNome).ToArray());
        Assert.Equal([100.0000m, 110.0000m, 95.0000m], daMatriz.Select(l => l.Preco.Final).ToArray());
        Assert.Equal([80.0000m, 88.0000m, 76.0000m], daMatriz.Select(l => l.Preco.Minimo!.Value).ToArray());
        Assert.Equal(110.0000m, Assert.Single(interior).Preco.Final);
        Assert.Equal(95.0000m, Assert.Single(uma).Preco.Final);
        Assert.Empty(ambiente.Precos.ListarDoProduto(999));
    }

    [Fact]
    public async Task Mudanca_do_acrescimo_da_regiao_chega_pela_entidade_regioes_e_muda_o_preco_calculado()
    {
        using var ambiente = await AmbienteCarregadoAsync();
        Assert.Equal(110.0000m, ambiente.Precos.Calcular(1, 2, 1)!.Final);

        ambiente.Servidor.Alterar(Entidades.Regioes, 2, Cenario.Base.AddHours(2), new { acres_desc = "20.00" });
        await ambiente.Sincronizador.SincronizarAsync();

        var preco = ambiente.Precos.Calcular(1, 2, 1)!;
        Assert.Equal(120.0000m, preco.Final);
        Assert.Equal(96.0000m, preco.Minimo);
    }
}
