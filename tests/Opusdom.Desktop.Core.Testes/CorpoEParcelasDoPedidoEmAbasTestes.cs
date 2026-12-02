using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>O corpo da S1 com os campos que a A6 acrescentou e a prévia das parcelas.</summary>
public sealed class CorpoEParcelasDoPedidoEmAbasTestes
{
    private static async Task<(AmbienteDePedidos Ambiente, PedidoLocal Fechado)> FecharAsync(Func<PedidoLocal, PedidoLocal>? ajustar = null)
    {
        var ambiente = await AmbienteDePedidos.CriarAsync();
        var pedido = ambiente.PedidoValido();
        pedido = ajustar?.Invoke(pedido) ?? pedido;
        var resultado = ambiente.Repositorio.Fechar(ambiente.Repositorio.Salvar(pedido).Id);
        Assert.True(resultado.Fechado, resultado.TextoDosProblemas);

        return (ambiente, resultado.Pedido!);
    }

    private static string[] ChavesDoCorpo(JsonObject corpo) => [.. corpo.Select(par => par.Key)];

    // ---- corpo ----

    [Fact]
    public async Task O_corpo_leva_cada_campo_novo_e_cumpre_o_contrato_da_S1()
    {
        var (ambiente, fechado) = await FecharAsync(pedido => pedido with
        {
            ClienteEnderecoId = null,
            EnderecoRetiradaEmpresaId = 2,
            TransportadoraId = 5,
            FreteModalidade = 1,
            IndicadorPresenca = 2,
            NaturezaOperacao = "  Venda de mercadoria  ",
            Especie = " Caixas ",
            Volume = 12,
            PesoBruto = 123.457m,
            PesoLiquido = 120.5m,
            InfoAdicionais = "  Entregar na doca 2.  ",
            Itens = [AmbienteDePedidos.Cafe(), new ItemDoPedidoLocal(2, "Açúcar Cristal 1 kg", "UN", 3m, 7.9m, 0m, "  Açúcar cristal 1 kg (fardo)  ")],
        });
        using (ambiente)
        {
            var corpo = MontadorDoCorpoDoPedido.Montar(fechado);

            Assert.Empty(ContratoDaS1.Conferir(corpo, ambiente.Relogio.GetUtcNow()));
            Assert.Equal(5, corpo["transportadora_id"]!.GetValue<long>());
            Assert.Equal(2, corpo["endereco_retirada_empresa_id"]!.GetValue<long>());
            Assert.False(corpo.ContainsKey("cliente_endereco_id"));
            Assert.Equal(1, corpo["frete_modalidade"]!.GetValue<int>());
            Assert.Equal(2, corpo["indicador_presenca"]!.GetValue<int>());
            Assert.Equal("Venda de mercadoria", corpo["natureza_operacao"]!.GetValue<string>());
            Assert.Equal("Caixas", corpo["especie"]!.GetValue<string>());
            Assert.Equal(12, corpo["volume"]!.GetValue<int>());
            Assert.Equal("123.457", corpo["peso_bruto"]!.GetValue<string>());
            Assert.Equal("120.500", corpo["peso_liquido"]!.GetValue<string>());
            Assert.Equal("Entregar na doca 2.", corpo["info_adicionais"]!.GetValue<string>());

            var itens = corpo["itens"]!.AsArray();
            Assert.False(itens[0]!.AsObject().ContainsKey("descricao"));
            Assert.Equal("Açúcar cristal 1 kg (fardo)", itens[1]!["descricao"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task Os_pesos_saem_com_3_casas_arredondadas_para_longe_do_zero()
    {
        var (ambiente, fechado) = await FecharAsync();
        using (ambiente)
        {
            var corpo = MontadorDoCorpoDoPedido.Montar(fechado with { PesoBruto = 123.4565m, PesoLiquido = 7m });

            Assert.Equal("123.457", corpo["peso_bruto"]!.GetValue<string>());
            Assert.Equal("7.000", corpo["peso_liquido"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task O_CPF_ou_CNPJ_do_consumidor_vai_sem_mascara_e_em_maiusculas()
    {
        var (ambiente, fechado) = await FecharAsync(pedido => pedido with
        {
            ClienteId = 2,
            RegiaoId = 2,
            TipoCobrancaId = 1,
            PlanoPagamentoId = 1,
            ClienteEnderecoId = 103,
            CpfCnpjConsumidor = " 529.982.247-25 ",
        });
        var (ambienteAlfa, fechadoAlfa) = await FecharAsync(pedido => pedido with
        {
            ClienteId = 2,
            RegiaoId = 2,
            TipoCobrancaId = 1,
            PlanoPagamentoId = 1,
            ClienteEnderecoId = 103,
            CpfCnpjConsumidor = "12.abc.345/01de-35",
        });
        using (ambiente)
        using (ambienteAlfa)
        {
            var corpo = MontadorDoCorpoDoPedido.Montar(fechado);
            var corpoAlfa = MontadorDoCorpoDoPedido.Montar(fechadoAlfa);

            Assert.Equal("52998224725", corpo["cpf_cnpj_consumidor"]!.GetValue<string>());
            Assert.Equal("12ABC34501DE35", corpoAlfa["cpf_cnpj_consumidor"]!.GetValue<string>());
            Assert.Empty(ContratoDaS1.Conferir(corpo, ambiente.Relogio.GetUtcNow()));
            Assert.Empty(ContratoDaS1.Conferir(corpoAlfa, ambienteAlfa.Relogio.GetUtcNow()));
        }
    }

    [Fact]
    public async Task Campos_novos_vazios_ou_em_branco_saem_omitidos_e_so_a_modalidade_e_a_presenca_padrao_vao()
    {
        var (ambiente, fechado) = await FecharAsync(pedido => pedido with { NaturezaOperacao = "   ", Especie = string.Empty, InfoAdicionais = " \n ", CpfCnpjConsumidor = "  " });
        using (ambiente)
        {
            var corpo = MontadorDoCorpoDoPedido.Montar(fechado);

            Assert.Empty(ContratoDaS1.Conferir(corpo, ambiente.Relogio.GetUtcNow()));
            foreach (var omitido in new[]
            {
                "transportadora_id", "endereco_retirada_empresa_id", "natureza_operacao", "especie", "volume", "peso_bruto", "peso_liquido", "cpf_cnpj_consumidor", "info_adicionais",
            })
            {
                Assert.False(corpo.ContainsKey(omitido), omitido);
            }

            Assert.Equal(9, corpo["frete_modalidade"]!.GetValue<int>());
            Assert.Equal(1, corpo["indicador_presenca"]!.GetValue<int>());
        }
    }

    [Fact]
    public async Task Volume_zero_e_peso_zero_vao_no_corpo_porque_foram_informados()
    {
        var (ambiente, fechado) = await FecharAsync(pedido => pedido with { Volume = 0, PesoBruto = 0m, PesoLiquido = 0m });
        using (ambiente)
        {
            var corpo = MontadorDoCorpoDoPedido.Montar(fechado);

            Assert.Equal(0, corpo["volume"]!.GetValue<int>());
            Assert.Equal("0.000", corpo["peso_bruto"]!.GetValue<string>());
            Assert.Equal("0.000", corpo["peso_liquido"]!.GetValue<string>());
            Assert.Empty(ContratoDaS1.Conferir(corpo, ambiente.Relogio.GetUtcNow()));
        }
    }

    [Fact]
    public async Task O_pedido_sem_campos_novos_tem_o_corpo_antigo_mais_so_a_modalidade_e_a_presenca_padrao()
    {
        var (ambiente, fechado) = await FecharAsync();
        using (ambiente)
        {
            var corpo = MontadorDoCorpoDoPedido.Montar(fechado);

            Assert.Equal(
                ["referencia_externa", "empresa_id", "cliente_id", "regiao_id", "tipo_cobranca_id", "plano_pagamento_id", "cliente_endereco_id", "frete_modalidade", "indicador_presenca", "frete", "desconto", "criado_offline_em", "itens"],
                ChavesDoCorpo(corpo));
        }
    }

    // ---- documento do consumidor ----

    [Theory]
    [InlineData("529.982.247-25", "52998224725")]
    [InlineData(" 12.abc.345/01de-35 ", "12ABC34501DE35")]
    [InlineData("  .-/ ", "")]
    [InlineData(null, "")]
    public void Normalizar_poe_em_maiusculas_e_tira_a_mascara(string? digitado, string esperado) =>
        Assert.Equal(esperado, DocumentoDoConsumidor.Normalizar(digitado));

    [Theory]
    [InlineData("52998224725", true)]
    [InlineData("39053344705", true)]
    [InlineData("11444777000161", true)]
    [InlineData("34028316000103", true)]
    [InlineData("12ABC34501DE35", true)]
    [InlineData("52998224724", false)]
    [InlineData("00000000000", false)]
    [InlineData("11111111111111", false)]
    [InlineData("12ABC34501DE34", false)]
    [InlineData("12ABC34501DEAB", false)]
    [InlineData("1144477700016", false)]
    [InlineData("", false)]
    public void EhValido_confere_os_digitos_verificadores_de_CPF_e_de_CNPJ_alfanumerico(string documento, bool esperado) =>
        Assert.Equal(esperado, DocumentoDoConsumidor.EhValido(documento));

    // ---- parcelas ----

    private static PlanoDePagamentoLocal Plano(int? parcelas, int? primeiro, int? intervalo) => new(9, "Plano", parcelas, primeiro, true, intervalo);

    [Fact]
    public void A_vista_gera_uma_parcela_com_o_total_inteiro_na_data_base_mais_o_primeiro_vencimento()
    {
        var parcelas = PrevisaoDeParcelas.Gerar(Plano(1, 0, 0), new DateOnly(2026, 12, 2), 250.5m);

        var unica = Assert.Single(parcelas);
        Assert.Equal(new ParcelaPrevista(1, new DateOnly(2026, 12, 2), 250.5m), unica);
    }

    [Fact]
    public void Tres_parcelas_de_30_dias_dividem_o_total_e_a_ultima_leva_a_sobra_do_centavo()
    {
        var parcelas = PrevisaoDeParcelas.Gerar(Plano(3, 30, 30), new DateOnly(2026, 12, 2), 1000m);

        Assert.Equal(
            [
                new ParcelaPrevista(1, new DateOnly(2027, 1, 1), 333.33m),
                new ParcelaPrevista(2, new DateOnly(2027, 1, 31), 333.33m),
                new ParcelaPrevista(3, new DateOnly(2027, 3, 2), 333.34m),
            ],
            parcelas);
        Assert.Equal(1000m, parcelas.Sum(parcela => parcela.Valor));
    }

    [Fact]
    public void O_arredondamento_e_a_2_casas_para_longe_do_zero_e_a_soma_sempre_fecha_com_o_total()
    {
        // 100,01 / 2 = 50,005: a primeira parcela arredonda para 50,01 e a última leva o resto (50,00).
        var parcelas = PrevisaoDeParcelas.Gerar(Plano(2, 0, 30), new DateOnly(2026, 12, 2), 100.01m);

        Assert.Equal([50.01m, 50.00m], parcelas.Select(parcela => parcela.Valor).ToArray());
        Assert.Equal(100.01m, parcelas.Sum(parcela => parcela.Valor));

        // Três parcelas de 0,10: 0,03 cada e 0,04 na última.
        var pequenas = PrevisaoDeParcelas.Gerar(Plano(3, 0, 1), new DateOnly(2026, 12, 2), 0.10m);
        Assert.Equal([0.03m, 0.03m, 0.04m], pequenas.Select(parcela => parcela.Valor).ToArray());
    }

    [Fact]
    public void O_vencimento_e_a_data_base_mais_o_primeiro_vencimento_mais_o_intervalo_por_parcela()
    {
        var parcelas = PrevisaoDeParcelas.Gerar(Plano(3, 10, 15), new DateOnly(2026, 12, 20), 90m);

        Assert.Equal([new DateOnly(2026, 12, 30), new DateOnly(2027, 1, 14), new DateOnly(2027, 1, 29)], parcelas.Select(parcela => parcela.Vencimento).ToArray());
    }

    [Fact]
    public void Sem_intervalo_no_plano_de_carga_antiga_ou_com_total_zero_nao_ha_previa()
    {
        var data = new DateOnly(2026, 12, 2);

        Assert.Empty(PrevisaoDeParcelas.Gerar(Plano(2, 30, null), data, 100m));
        Assert.Empty(PrevisaoDeParcelas.Gerar(Plano(2, 30, 30), data, 0m));
        Assert.Empty(PrevisaoDeParcelas.Gerar(Plano(2, 30, 30), data, -5m));
        Assert.Empty(PrevisaoDeParcelas.Gerar(Plano(null, 30, 30), data, 100m));
        Assert.Empty(PrevisaoDeParcelas.Gerar(Plano(0, 30, 30), data, 100m));
    }

    [Fact]
    public void O_primeiro_vencimento_ausente_conta_como_zero_dias()
    {
        var parcelas = PrevisaoDeParcelas.Gerar(Plano(2, null, 30), new DateOnly(2026, 12, 2), 100m);

        Assert.Equal([new DateOnly(2026, 12, 2), new DateOnly(2027, 1, 1)], parcelas.Select(parcela => parcela.Vencimento).ToArray());
    }

    [Fact]
    public void O_texto_da_parcela_e_o_do_numero_de_parcelas_usam_formato_brasileiro_sem_depender_da_cultura()
    {
        var parcela = new ParcelaPrevista(1, new DateOnly(2027, 1, 10), 1333.33m);

        Assert.Equal("1/3  10/01/2027  R$ 1.333,33", PrevisaoDeParcelas.Texto(parcela, 3));
        Assert.Equal("1 parcela", PrevisaoDeParcelas.TextoDoNumeroDeParcelas(Plano(1, 0, null)));
        Assert.Equal("3 parcelas", PrevisaoDeParcelas.TextoDoNumeroDeParcelas(Plano(3, 0, null)));
        Assert.Equal(string.Empty, PrevisaoDeParcelas.TextoDoNumeroDeParcelas(Plano(null, 0, null)));
    }
}
