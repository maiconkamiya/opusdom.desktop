using System;
using System.Linq;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>Ida e volta no banco e regras do validador dos campos que a A6 acrescentou ao pedido.</summary>
public sealed class CamposDoPedidoEmAbasTestes
{
    /// <summary>Um pedido para o consumidor final (cliente 2, Ana Paula Ferreira), que passa em todas as regras.</summary>
    private static PedidoLocal PedidoDoConsumidor(AmbienteDePedidos ambiente) =>
        ambiente.PedidoValido() with { ClienteId = 2, RegiaoId = 2, TipoCobrancaId = 1, PlanoPagamentoId = 1, ClienteEnderecoId = 103 };

    private static PedidoLocal PedidoCompleto(AmbienteDePedidos ambiente) =>
        ambiente.PedidoValido() with
        {
            ClienteEnderecoId = null,
            EnderecoRetiradaEmpresaId = 2,
            TransportadoraId = 5,
            FreteModalidade = 1,
            IndicadorPresenca = 2,
            NaturezaOperacao = "Venda de mercadoria adquirida de terceiros",
            Especie = "Caixas",
            Volume = 12,
            PesoBruto = 123.456m,
            PesoLiquido = 120.5m,
            InfoAdicionais = "Entregar na doca 2.\nAgendar com a portaria.",
            Itens = [AmbienteDePedidos.Cafe() with { DescricaoEditada = "Café Torrado 500 g (lote 7)" }],
        };

    // ---- ida e volta ----

    [Fact]
    public async Task Salvar_e_obter_fazem_a_ida_e_volta_de_todos_os_campos_novos_com_decimal_exato()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var original = PedidoCompleto(ambiente);

        var gravado = ambiente.Repositorio.Salvar(original);
        var lido = ambiente.Repositorio.Obter(gravado.Id)!;

        Assert.Equal(2L, lido.EnderecoRetiradaEmpresaId);
        Assert.Equal(5L, lido.TransportadoraId);
        Assert.Equal(1, lido.FreteModalidade);
        Assert.Equal(2, lido.IndicadorPresenca);
        Assert.Equal("Venda de mercadoria adquirida de terceiros", lido.NaturezaOperacao);
        Assert.Equal("Caixas", lido.Especie);
        Assert.Equal(12, lido.Volume);
        Assert.Equal(123.456m, lido.PesoBruto);
        Assert.Equal(120.5m, lido.PesoLiquido);
        Assert.Equal("Entregar na doca 2.\nAgendar com a portaria.", lido.InfoAdicionais);
        Assert.Null(lido.ClienteEnderecoId);
        Assert.Equal("Café Torrado 500 g (lote 7)", lido.Itens.Single().DescricaoEditada);
    }

    [Fact]
    public async Task O_rascunho_novo_ja_vem_com_frete_sem_ocorrencia_e_presencial_e_o_resto_vazio()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var novo = ambiente.Repositorio.Criar();
        var lido = ambiente.Repositorio.Obter(ambiente.Repositorio.Salvar(novo with { ClienteId = 1 }).Id)!;

        Assert.Equal(9, novo.FreteModalidade);
        Assert.Equal(1, novo.IndicadorPresenca);
        Assert.Equal(9, lido.FreteModalidade);
        Assert.Equal(1, lido.IndicadorPresenca);
        Assert.Null(lido.TransportadoraId);
        Assert.Null(lido.EnderecoRetiradaEmpresaId);
        Assert.Null(lido.NaturezaOperacao);
        Assert.Null(lido.PesoBruto);
        Assert.Null(lido.InfoAdicionais);
    }

    [Fact]
    public async Task Os_padroes_sozinhos_nao_tiram_o_pedido_da_condicao_de_vazio_mas_um_campo_novo_tira()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var vazio = ambiente.Repositorio.Criar();

        Assert.True(vazio.EstaVazio);
        Assert.False((vazio with { Especie = "Caixas" }).EstaVazio);
        Assert.False((vazio with { TransportadoraId = 5 }).EstaVazio);
        Assert.False((vazio with { FreteModalidade = 0 }).EstaVazio);
        Assert.False((vazio with { IndicadorPresenca = 2 }).EstaVazio);
    }

    [Fact]
    public async Task Fechar_reabrir_e_corrigir_preservam_os_campos_novos_e_o_corpo_os_leva()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var gravado = ambiente.Repositorio.Salvar(PedidoCompleto(ambiente));

        var fechado = ambiente.Repositorio.Fechar(gravado.Id);
        Assert.True(fechado.Fechado, fechado.TextoDosProblemas);
        Assert.Equal(5L, fechado.Pedido!.TransportadoraId);
        Assert.Equal("Caixas", fechado.Pedido.Especie);

        var reaberto = ambiente.Repositorio.Reabrir(gravado.Id)!;
        Assert.Equal(5L, reaberto.TransportadoraId);
        Assert.Equal(123.456m, reaberto.PesoBruto);
        Assert.Equal("Café Torrado 500 g (lote 7)", reaberto.Itens.Single().DescricaoEditada);

        var corrigido = ambiente.Repositorio.Salvar(reaberto with { Volume = 13 });
        var refechado = ambiente.Repositorio.Fechar(corrigido.Id).Pedido!;
        Assert.Equal(13, refechado.Volume);
        Assert.Equal(2L, refechado.EnderecoRetiradaEmpresaId);
        Assert.Equal(1, refechado.FreteModalidade);
    }

    // ---- sincronização ----

    [Fact]
    public async Task A_sincronizacao_le_transportadora_fornecedor_e_intervalo_e_o_que_o_servidor_nao_manda_vira_falso_ou_nulo()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        ambiente.Servidor.Adicionar(Entidades.PlanosPagamento, 3, Cenario.Base.AddMinutes(30), new { nome = "Sem intervalo", num_parcelas = 3, primeiro_vencimento_dias = 10 });
        ambiente.Servidor.Adicionar(Entidades.Clientes, 6, Cenario.Base.AddMinutes(60), new { tipo = "J", cpf_cnpj = "11444777000161", nome = "Cliente sem as marcas novas", regiao_id = 1, consumidor_final = false, enderecos = Array.Empty<object>() });

        await ambiente.Sincronizador.SincronizarAsync();

        Assert.True(ambiente.Catalogo.ObterCliente(5)!.Transportadora);
        Assert.False(ambiente.Catalogo.ObterCliente(5)!.Fornecedor);
        Assert.True(ambiente.Catalogo.ObterCliente(4)!.Fornecedor);
        Assert.False(ambiente.Catalogo.ObterCliente(4)!.Transportadora);
        Assert.False(ambiente.Catalogo.ObterCliente(1)!.Transportadora);
        Assert.False(ambiente.Catalogo.ObterCliente(6)!.Transportadora);
        Assert.False(ambiente.Catalogo.ObterCliente(6)!.Fornecedor);

        var planos = ambiente.Catalogo.ListarPlanos();
        Assert.Equal(0, planos.Single(plano => plano.Id == 1).IntervaloEmDias);
        Assert.Equal(30, planos.Single(plano => plano.Id == 2).IntervaloEmDias);
        Assert.Null(planos.Single(plano => plano.Id == 3).IntervaloEmDias);
    }

    [Fact]
    public async Task A_busca_de_transportadoras_traz_so_os_clientes_marcados()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var transportadoras = ambiente.Cadastros.Catalogo.BuscarClientes(null, apenasTransportadoras: true);
        var todos = ambiente.Cadastros.Catalogo.BuscarClientes(null);

        Assert.Equal([5L], transportadoras.Select(cliente => cliente.Id).ToArray());
        Assert.Equal(5, todos.Count);
    }

    // ---- validador: transporte ----

    [Fact]
    public async Task O_pedido_completo_com_os_campos_novos_nao_tem_problema()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        Assert.Empty(ambiente.Validador.Validar(PedidoCompleto(ambiente)));
    }

    [Fact]
    public async Task Transportadora_que_nao_esta_marcada_como_transportadora_e_recusada()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var problema = Assert.Single(ambiente.Validador.Validar(ambiente.PedidoValido() with { TransportadoraId = 4 }));

        Assert.Equal("Cabecalho.Transportadora", problema.Campo);
        Assert.Contains("não é uma transportadora", problema.Mensagem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Transportadora_inativa_ou_fora_dos_cadastros_e_recusada()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        ambiente.ExecutarSql("UPDATE clientes SET ativo = 0 WHERE id = 5;");

        var inativa = Assert.Single(ambiente.Validador.Validar(ambiente.PedidoValido() with { TransportadoraId = 5 }));
        var ausente = Assert.Single(ambiente.Validador.Validar(ambiente.PedidoValido() with { TransportadoraId = 999 }));

        Assert.Equal("Cabecalho.Transportadora", inativa.Campo);
        Assert.Contains("inativa", inativa.Mensagem, StringComparison.Ordinal);
        Assert.Equal("Cabecalho.Transportadora", ausente.Campo);
        Assert.Contains("não está nos cadastros", ausente.Mensagem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(9)]
    public async Task As_modalidades_de_frete_do_formulario_web_sao_aceitas(int modalidade)
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { FreteModalidade = modalidade }));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(-1)]
    public async Task Modalidade_de_frete_fora_da_lista_e_recusada(int modalidade)
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var problema = Assert.Single(ambiente.Validador.Validar(ambiente.PedidoValido() with { FreteModalidade = modalidade }));

        Assert.Equal("Cabecalho.FreteModalidade", problema.Campo);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    [InlineData(9, true)]
    [InlineData(0, false)]
    [InlineData(6, false)]
    public async Task A_presenca_do_comprador_segue_a_lista_da_nfe(int presenca, bool aceita)
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var problemas = ambiente.Validador.Validar(ambiente.PedidoValido() with { IndicadorPresenca = presenca });

        Assert.Equal(aceita, problemas.Count == 0);
        if (!aceita)
        {
            Assert.Equal("Cabecalho.IndicadorPresenca", Assert.Single(problemas).Campo);
        }
    }

    // ---- validador: retirada x entrega ----

    [Fact]
    public async Task Retirada_em_empresa_sozinha_e_aceita()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { ClienteEnderecoId = null, EnderecoRetiradaEmpresaId = 1 }));
    }

    [Fact]
    public async Task Retirada_e_entrega_juntas_sao_recusadas_no_campo_do_endereco()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var problema = Assert.Single(ambiente.Validador.Validar(ambiente.PedidoValido() with { EnderecoRetiradaEmpresaId = 1 }));

        Assert.Equal("Cabecalho.Endereco", problema.Campo);
        Assert.Contains("retirada", problema.Mensagem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Empresa_de_retirada_inativa_ou_fora_dos_cadastros_e_recusada()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        ambiente.ExecutarSql("UPDATE empresas SET ativo = 0 WHERE id = 2;");

        var inativa = Assert.Single(ambiente.Validador.Validar(ambiente.PedidoValido() with { ClienteEnderecoId = null, EnderecoRetiradaEmpresaId = 2 }));
        var ausente = Assert.Single(ambiente.Validador.Validar(ambiente.PedidoValido() with { ClienteEnderecoId = null, EnderecoRetiradaEmpresaId = 77 }));

        Assert.Equal("Cabecalho.EnderecoRetirada", inativa.Campo);
        Assert.Equal("Cabecalho.EnderecoRetirada", ausente.Campo);
    }

    // ---- validador: CPF/CNPJ do consumidor ----

    [Theory]
    [InlineData("529.982.247-25")]
    [InlineData("52998224725")]
    [InlineData("11.444.777/0001-61")]
    [InlineData("12.ABC.345/01DE-35")]
    [InlineData("12abc34501de35")]
    public async Task CPF_e_CNPJ_validos_sao_aceitos_para_o_consumidor_final(string documento)
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        Assert.Empty(ambiente.Validador.Validar(PedidoDoConsumidor(ambiente) with { CpfCnpjConsumidor = documento }));
    }

    [Theory]
    [InlineData("529.982.247-24")]
    [InlineData("111.111.111-11")]
    [InlineData("11.444.777/0001-62")]
    [InlineData("12.ABC.345/01DE-36")]
    [InlineData("12345")]
    public async Task CPF_e_CNPJ_com_digito_errado_ou_tamanho_errado_sao_recusados(string documento)
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var problema = Assert.Single(ambiente.Validador.Validar(PedidoDoConsumidor(ambiente) with { CpfCnpjConsumidor = documento }));

        Assert.Equal("Cabecalho.CpfCnpjConsumidor", problema.Campo);
        Assert.Contains("não é válido", problema.Mensagem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CPF_ou_CNPJ_do_consumidor_so_vale_para_cliente_consumidor_final()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var problema = Assert.Single(ambiente.Validador.Validar(ambiente.PedidoValido() with { CpfCnpjConsumidor = "52998224725" }));

        Assert.Equal("Cabecalho.CpfCnpjConsumidor", problema.Campo);
        Assert.Contains("consumidor final", problema.Mensagem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Documento_em_branco_ou_so_com_mascara_conta_como_vazio_para_qualquer_cliente()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { CpfCnpjConsumidor = "  .  -  " }));
        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { CpfCnpjConsumidor = string.Empty }));
    }

    // ---- validador: fiscal, volumes e informações ----

    [Fact]
    public async Task Natureza_especie_e_informacoes_respeitam_os_tamanhos_do_servidor()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with
        {
            NaturezaOperacao = new string('n', 255),
            Especie = new string('e', 60),
            InfoAdicionais = new string('i', 2000),
        }));

        var campos = AmbienteDePedidos.Campos(ambiente.Validador.Validar(ambiente.PedidoValido() with
        {
            NaturezaOperacao = new string('n', 256),
            Especie = new string('e', 61),
            InfoAdicionais = new string('i', 2001),
        }));

        Assert.Equal(["Cabecalho.Natureza", "Cabecalho.Especie", "Cabecalho.InfoAdicionais"], campos);
    }

    [Fact]
    public async Task Volume_negativo_e_recusado_e_zero_e_aceito()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { Volume = 0 }));
        Assert.Equal("Cabecalho.Volume", Assert.Single(ambiente.Validador.Validar(ambiente.PedidoValido() with { Volume = -1 })).Campo);
    }

    [Fact]
    public async Task Os_pesos_aceitam_ate_3_casas_e_recusam_negativo_excesso_e_mais_casas()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { PesoBruto = 0m, PesoLiquido = 9_999_999_999m }));
        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { PesoBruto = 1.123m, PesoLiquido = 0.001m }));

        Assert.Equal(["Cabecalho.PesoBruto", "Cabecalho.PesoLiquido"], AmbienteDePedidos.Campos(ambiente.Validador.Validar(ambiente.PedidoValido() with { PesoBruto = -1m, PesoLiquido = -0.001m })));
        Assert.Equal(["Cabecalho.PesoBruto"], AmbienteDePedidos.Campos(ambiente.Validador.Validar(ambiente.PedidoValido() with { PesoBruto = 10_000_000_000m })));
        Assert.Equal(["Cabecalho.PesoLiquido"], AmbienteDePedidos.Campos(ambiente.Validador.Validar(ambiente.PedidoValido() with { PesoLiquido = 1.1234m })));
    }

    [Fact]
    public async Task A_descricao_editada_do_item_nao_pode_ficar_vazia_nem_passar_de_120_caracteres()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        PedidoLocal ComDescricao(string descricao) => ambiente.PedidoValido() with { Itens = [AmbienteDePedidos.Cafe() with { DescricaoEditada = descricao }] };

        Assert.Empty(ambiente.Validador.Validar(ComDescricao(new string('d', 120))));
        Assert.Equal(["Itens[0].Descricao"], AmbienteDePedidos.Campos(ambiente.Validador.Validar(ComDescricao("   "))));
        Assert.Equal(["Itens[0].Descricao"], AmbienteDePedidos.Campos(ambiente.Validador.Validar(ComDescricao(new string('d', 121)))));
    }
}
