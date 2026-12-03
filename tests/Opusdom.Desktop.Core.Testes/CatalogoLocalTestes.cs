using System;
using System.Linq;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class CatalogoLocalTestes
{
    private static async Task<AmbienteDeCadastros> AmbienteCarregadoAsync()
    {
        var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();

        return ambiente;
    }

    [Theory]
    [InlineData("mercearia", 1)]
    [InlineData("MERCEARIA BOA", 1)]
    [InlineData("boa vista", 1)]
    [InlineData("vista mercearia", 1)]
    [InlineData("joao", 3)]
    [InlineData("JOÃO DA SILVA", 3)]
    [InlineData("sao jorge", 5)]
    [InlineData("São", 5)]
    [InlineData("estrela", 4)]
    [InlineData("ferreira", 2)]
    public async Task Busca_de_cliente_ignora_caixa_e_acento_e_casa_nome_e_fantasia(string texto, long idEsperado)
    {
        using var ambiente = await AmbienteCarregadoAsync();

        var resultado = ambiente.Catalogo.BuscarClientes(texto);

        Assert.Contains(resultado, c => c.Id == idEsperado);
    }

    [Fact]
    public async Task Busca_por_fantasia_acha_mesmo_quando_o_nome_e_outro()
    {
        using var ambiente = await AmbienteCarregadoAsync();

        var resultado = ambiente.Catalogo.BuscarClientes("distribuidora sao jorge");

        Assert.Equal([5L], resultado.Select(c => c.Id).ToArray());
    }

    [Fact]
    public async Task Busca_de_fornecedores_traz_so_os_marcados_e_ativos()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        ambiente.Servidor.Adicionar(Entidades.Clientes, 6, Cenario.Base.AddMinutes(60), new { tipo = "J", cpf_cnpj = "04252011000110", nome = "Fornecedora Inativa Ltda", regiao_id = 1, consumidor_final = false, fornecedor = true, enderecos = Array.Empty<object>() }, ativo: false);
        ambiente.Servidor.Adicionar(Entidades.Clientes, 7, Cenario.Base.AddMinutes(70), new { tipo = "J", cpf_cnpj = "07526557000100", nome = "Transporte e Fornecimento Rio Ltda", regiao_id = 1, consumidor_final = false, transportadora = true, fornecedor = true, enderecos = Array.Empty<object>() });
        await ambiente.Sincronizador.SincronizarAsync();

        var fornecedores = ambiente.Catalogo.BuscarClientes(null, apenasFornecedores: true);
        var todos = ambiente.Catalogo.BuscarClientes(null);

        Assert.Equal([4L, 7L], fornecedores.Select(c => c.Id).Order().ToArray());
        Assert.DoesNotContain(fornecedores, c => c.Id == 6);
        Assert.Contains(todos, c => c.Id == 5);
        Assert.Contains(ambiente.Catalogo.BuscarClientes(null, incluirInativos: true, apenasFornecedores: true), c => c.Id == 6);
    }

    [Fact]
    public async Task Busca_de_fornecedores_combina_com_transportadora_e_com_o_texto()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        ambiente.Servidor.Adicionar(Entidades.Clientes, 7, Cenario.Base.AddMinutes(70), new { tipo = "J", cpf_cnpj = "07526557000100", nome = "Transporte e Fornecimento Rio Ltda", regiao_id = 1, consumidor_final = false, transportadora = true, fornecedor = true, enderecos = Array.Empty<object>() });
        await ambiente.Sincronizador.SincronizarAsync();

        var ambos = ambiente.Catalogo.BuscarClientes(null, apenasTransportadoras: true, apenasFornecedores: true);
        var porNome = ambiente.Catalogo.BuscarClientes("padaria", apenasFornecedores: true);
        var porDocumento = ambiente.Catalogo.BuscarClientes("34.028.316/0001-03", apenasFornecedores: true);
        var porCodigo = ambiente.Catalogo.BuscarClientes("4", apenasFornecedores: true);
        var naoFornecedorPorNome = ambiente.Catalogo.BuscarClientes("sao jorge", apenasFornecedores: true);

        Assert.Equal([7L], ambos.Select(c => c.Id).ToArray());
        Assert.Equal([4L], porNome.Select(c => c.Id).ToArray());
        Assert.Equal([4L], porDocumento.Select(c => c.Id).ToArray());
        Assert.Contains(porCodigo, c => c.Id == 4);
        Assert.Empty(naoFornecedorPorNome);
    }

    [Theory]
    [InlineData("529982", 2)]
    [InlineData("529.982.247-25", 2)]
    [InlineData("52998224725", 2)]
    [InlineData("224725", 2)]
    [InlineData("11.444.777/0001", 1)]
    [InlineData("11444777000161", 1)]
    [InlineData("39053344705", 3)]
    [InlineData("abc345", 5)]
    [InlineData("12.ABC.345/01DE-35", 5)]
    public async Task Busca_por_documento_vale_com_ou_sem_mascara_e_por_parte(string texto, long idEsperado)
    {
        using var ambiente = await AmbienteCarregadoAsync();

        var resultado = ambiente.Catalogo.BuscarClientes(texto);

        Assert.Contains(resultado, c => c.Id == idEsperado);
    }

    [Fact]
    public async Task Busca_por_id_so_com_digitos_acha_o_cliente()
    {
        using var ambiente = await AmbienteCarregadoAsync();

        var resultado = ambiente.Catalogo.BuscarClientes("4");

        Assert.Contains(resultado, c => c.Id == 4);
    }

    [Fact]
    public async Task Palavras_sem_relacao_nao_casam_e_curingas_do_like_valem_como_texto()
    {
        using var ambiente = await AmbienteCarregadoAsync();

        Assert.Empty(ambiente.Catalogo.BuscarClientes("mercearia xyz"));
        Assert.Empty(ambiente.Catalogo.BuscarClientes("%"));
        Assert.Empty(ambiente.Catalogo.BuscarClientes("_"));
        Assert.Empty(ambiente.Catalogo.BuscarProdutos("%"));
        Assert.Equal(0, ambiente.Catalogo.ContarClientes("%"));
    }

    [Fact]
    public async Task Sem_texto_lista_todos_os_ativos_em_ordem_alfabetica_sem_acento_com_cidade_do_primeiro_endereco()
    {
        using var ambiente = await AmbienteCarregadoAsync();

        var todos = ambiente.Catalogo.BuscarClientes(null);

        Assert.Equal(["Ana Paula Ferreira", "Distribuidora São Jorge Ltda", "João da Silva Souza", "Mercearia Boa Vista Ltda", "Padaria Estrela do Sul Ltda"], todos.Select(c => c.Nome).ToArray());
        Assert.Equal("Manaus", todos.Single(c => c.Id == 1).Cidade);
        Assert.Equal("Parintins", todos.Single(c => c.Id == 2).Cidade);
        Assert.Null(todos.Single(c => c.Id == 3).Cidade);
        Assert.Equal("Mercearia Boa Vista", todos.Single(c => c.Id == 1).NomeFantasia);
        Assert.Equal("11444777000161", todos.Single(c => c.Id == 1).Documento);
        Assert.Equal(5, ambiente.Catalogo.ContarClientes(string.Empty));
    }

    [Fact]
    public async Task Paginacao_da_busca_respeita_limite_e_deslocamento_sem_repetir_nem_pular()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync(cenarioPadrao: false);
        Cenario.Clientes(ambiente.Servidor, 1, 25);
        await ambiente.Sincronizador.SincronizarAsync();

        var primeira = ambiente.Catalogo.BuscarClientes("cliente", null, 10, 0);
        var segunda = ambiente.Catalogo.BuscarClientes("cliente", null, 10, 10);
        var terceira = ambiente.Catalogo.BuscarClientes("cliente", null, 10, 20);
        var alem = ambiente.Catalogo.BuscarClientes("cliente", null, 10, 30);

        Assert.Equal(10, primeira.Count);
        Assert.Equal(10, segunda.Count);
        Assert.Equal(5, terceira.Count);
        Assert.Empty(alem);
        var nomes = primeira.Concat(segunda).Concat(terceira).Select(c => c.Nome).ToList();
        Assert.Equal(25, nomes.Distinct().Count());
        Assert.Equal(nomes.Order(StringComparer.Ordinal).ToList(), nomes);
        Assert.Equal("Cliente 0001", nomes[0]);
        Assert.Equal("Cliente 0025", nomes[^1]);
        Assert.Equal(25, ambiente.Catalogo.ContarClientes("cliente"));
        Assert.Equal(1, ambiente.Catalogo.ContarClientes("0007"));
    }

    [Fact]
    public async Task Cliente_detalhado_tem_enderecos_e_nomes_nao_ids()
    {
        using var ambiente = await AmbienteCarregadoAsync();

        var cliente = ambiente.Catalogo.ObterCliente(2)!;

        Assert.Equal("Interior", cliente.RegiaoNome);
        Assert.Equal("Dinheiro", cliente.TipoCobrancaNome);
        Assert.Equal("À vista", cliente.PlanoPagamentoNome);
        Assert.True(cliente.ConsumidorFinal);
        Assert.Equal("Parintins", Assert.Single(cliente.Enderecos).Cidade);
        Assert.Null(ambiente.Catalogo.ObterCliente(999));
    }

    [Theory]
    [InlineData("cafe", 1)]
    [InlineData("CAFÉ TORRADO", 1)]
    [InlineData("acucar", 2)]
    [InlineData("arroz 5", 3)]
    [InlineData("FEI-1KG", 4)]
    [InlineData("fei-1", 4)]
    [InlineData("7891000100103", 1)]
    [InlineData("789100020", 2)]
    [InlineData("300301", 3)]
    public async Task Busca_de_produto_casa_nome_sku_e_ean_sem_acento_e_sem_caixa(string texto, long idEsperado)
    {
        using var ambiente = await AmbienteCarregadoAsync();

        var resultado = ambiente.Catalogo.BuscarProdutos(texto);

        Assert.Contains(resultado, p => p.Id == idEsperado);
    }

    [Fact]
    public async Task Produtos_vem_em_ordem_alfabetica_com_unidade_e_paginados()
    {
        using var ambiente = await AmbienteCarregadoAsync();

        var todos = ambiente.Catalogo.BuscarProdutos(null);
        var pagina2 = ambiente.Catalogo.BuscarProdutos(null, 2, 2);

        Assert.Equal(["Açúcar Cristal 1 kg", "Arroz Agulhinha 5 kg", "Café Torrado 500 g", "Feijão Carioca 1 kg"], todos.Select(p => p.Nome).ToArray());
        Assert.Equal(["Café Torrado 500 g", "Feijão Carioca 1 kg"], pagina2.Select(p => p.Nome).ToArray());
        Assert.Equal("PC", todos.Single(p => p.Id == 3).UnidadeDeMedida);
        Assert.Equal("7891000100103", todos.Single(p => p.Id == 1).Ean);
        Assert.Equal("CAF-500", ambiente.Catalogo.ObterProduto(1)!.Sku);
        Assert.Equal(4, ambiente.Catalogo.ContarProdutos(null));
        Assert.Equal(3, ambiente.Catalogo.ContarProdutos("kg"));
        Assert.Equal(1, ambiente.Catalogo.ContarProdutos("cristal kg"));
    }

    [Fact]
    public async Task Listas_de_apoio_trazem_empresas_regioes_e_planos_ativos()
    {
        using var ambiente = await AmbienteCarregadoAsync();

        Assert.Equal(["Loja Demonstração Filial", "Loja Demonstração Matriz"], ambiente.Catalogo.ListarEmpresas().Select(e => e.Nome).ToArray());
        Assert.Equal(["Capital", "Interior", "Litoral"], ambiente.Catalogo.ListarRegioes().Select(r => r.Nome).ToArray());
        Assert.Equal([0m, 10m, -5m], ambiente.Catalogo.ListarRegioes().Select(r => r.AcrescimoOuDescontoPercentual).ToArray());
        Assert.Equal(["30 e 60 dias", "À vista"], ambiente.Catalogo.ListarPlanos().Select(p => p.Nome).ToArray());

        ambiente.Servidor.Alterar(Entidades.Regioes, 3, Cenario.Base.AddHours(2), ativo: false);
        ambiente.Servidor.Alterar(Entidades.Empresas, 2, Cenario.Base.AddHours(2), ativo: false);
        await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(["Capital", "Interior"], ambiente.Catalogo.ListarRegioes().Select(r => r.Nome).ToArray());
        Assert.Equal(3, ambiente.Catalogo.ListarRegioes(incluirInativas: true).Count);
        Assert.Equal(["Loja Demonstração Matriz"], ambiente.Catalogo.ListarEmpresas().Select(e => e.Nome).ToArray());
    }

    [Fact]
    public void Normalizacao_remove_acento_caixa_e_espacos_repetidos()
    {
        Assert.Equal("joao da silva", NormalizadorDeBusca.Texto("  JOÃO   da\tSilVa  "));
        Assert.Equal("acucar cafe nao", NormalizadorDeBusca.Texto("Açúcar Café NÃO"));
        Assert.Equal(string.Empty, NormalizadorDeBusca.Texto("   "));
        Assert.Equal(string.Empty, NormalizadorDeBusca.Texto(null));
    }

    [Fact]
    public void Normalizacao_de_documento_mantem_digitos_e_as_letras_do_cnpj_alfanumerico_em_maiuscula()
    {
        Assert.Equal("52998224725", NormalizadorDeBusca.Documento("529.982.247-25"));
        Assert.Equal("11444777000161", NormalizadorDeBusca.Documento("11.444.777/0001-61"));
        Assert.Equal("12ABC34501DE35", NormalizadorDeBusca.Documento("12.abc.345/01de-35"));
        Assert.Equal(string.Empty, NormalizadorDeBusca.Documento(null));
    }

    [Fact]
    public void Formatacao_usa_ponto_de_milhar_virgula_decimal_e_mascara_de_documento()
    {
        Assert.Equal("1.200", Formatacao.Inteiro(1200));
        Assert.Equal("20.000", Formatacao.Inteiro(20000));
        Assert.Equal("7", Formatacao.Inteiro(7));
        Assert.Equal("110,00", Formatacao.Moeda(110m));
        Assert.Equal("1.100,50", Formatacao.Moeda(1100.5m));
        Assert.Equal("11,0055", Formatacao.Moeda(11.0055m));
        Assert.Equal("5,5%", Formatacao.Percentual(5.50m));
        Assert.Equal("20%", Formatacao.Percentual(20.00m));
        Assert.Equal("529.982.247-25", Formatacao.Documento("52998224725"));
        Assert.Equal("11.444.777/0001-61", Formatacao.Documento("11444777000161"));
        Assert.Equal("12.ABC.345/01DE-35", Formatacao.Documento("12abc34501de35"));
        Assert.Equal("123", Formatacao.Documento("123"));
        Assert.Equal(string.Empty, Formatacao.Documento(null));
    }
}
