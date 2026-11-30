using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class ValidadorDoPedidoTestes
{
    private static ItemDoPedidoLocal Feijao(decimal quantidade, decimal preco, decimal desconto = 0m) => new(4, "Feijão Carioca 1 kg", "UN", quantidade, preco, desconto);

    private static List<string> Campos(IEnumerable<ProblemaDoPedido> problemas) => AmbienteDePedidos.Campos(problemas);

    [Fact]
    public async Task O_pedido_completo_dentro_das_regras_nao_tem_problema()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var resultado = ambiente.Validador.Analisar(ambiente.PedidoValido());

        Assert.True(resultado.EstaValido);
        Assert.Empty(resultado.Problemas);
        var preco = Assert.Single(resultado.PrecosDosItens);
        Assert.Equal(new PrecoDoItem(100m, 80m, 20m), preco);
    }

    [Fact]
    public async Task Pedido_vazio_aponta_cliente_empresa_regiao_e_itens()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var problemas = ambiente.Validador.Validar(ambiente.Repositorio.Criar());

        Assert.Equal(["Cabecalho.Empresa", "Cabecalho.Cliente", "Cabecalho.Regiao", "Itens"], Campos(problemas));
        Assert.Equal("Escolha o cliente.", problemas.First(problema => problema.Campo == "Cabecalho.Cliente").Mensagem);
    }

    [Fact]
    public async Task Cliente_e_obrigatorio()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var problemas = ambiente.Validador.Validar(ambiente.PedidoValido() with { ClienteId = null });

        Assert.Equal(["Cabecalho.Cliente"], Campos(problemas));
    }

    [Fact]
    public async Task Cliente_inativo_e_recusado()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        ambiente.ExecutarSql("UPDATE clientes SET ativo = 0 WHERE id = 1;");

        var problemas = ambiente.Validador.Validar(ambiente.PedidoValido());

        var problema = Assert.Single(problemas);
        Assert.Equal("Cabecalho.Cliente", problema.Campo);
        Assert.Contains("inativo", problema.Mensagem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cliente_que_nao_esta_nos_cadastros_e_recusado()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var problemas = ambiente.Validador.Validar(ambiente.PedidoValido() with { ClienteId = 999 });

        Assert.Equal(["Cabecalho.Cliente"], Campos(problemas));
    }

    [Fact]
    public async Task Empresa_e_obrigatoria_ativa_e_dos_cadastros()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        Assert.Equal(["Cabecalho.Empresa"], Campos(ambiente.Validador.Validar(ambiente.PedidoValido() with { EmpresaId = null })));
        Assert.Equal(["Cabecalho.Empresa"], Campos(ambiente.Validador.Validar(ambiente.PedidoValido() with { EmpresaId = 999 })));

        ambiente.ExecutarSql("UPDATE empresas SET ativo = 0 WHERE id = 1;");
        var inativa = ambiente.Validador.Validar(ambiente.PedidoValido());
        Assert.Contains(inativa, problema => problema.Campo == "Cabecalho.Empresa" && problema.Mensagem.Contains("inativa", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Regiao_e_obrigatoria_e_ativa()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        Assert.Equal(["Cabecalho.Regiao"], Campos(ambiente.Validador.Validar(ambiente.PedidoValido() with { RegiaoId = null })));
        Assert.Equal(["Cabecalho.Regiao"], Campos(ambiente.Validador.Validar(ambiente.PedidoValido() with { RegiaoId = 999 })));

        ambiente.ExecutarSql("UPDATE regioes SET ativo = 0 WHERE id = 1;");
        Assert.Contains("Cabecalho.Regiao", Campos(ambiente.Validador.Validar(ambiente.PedidoValido())));
    }

    [Fact]
    public async Task Tipo_de_cobranca_restrito_por_empresa_nao_vale_para_outra_empresa()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        // O Boleto (tipo 2) só vale para a empresa 1; a Filial (empresa 2) não o aceita.
        var problemas = ambiente.Validador.Validar(ambiente.PedidoValido() with { EmpresaId = 2, TipoCobrancaId = 2 });

        var problema = Assert.Single(problemas);
        Assert.Equal("Cabecalho.TipoCobranca", problema.Campo);
        Assert.Contains("Boleto", problema.Mensagem, StringComparison.Ordinal);
        Assert.Contains("Loja Demonstração Filial", problema.Mensagem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tipo_de_cobranca_sem_restricao_de_empresa_vale_para_todas()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        // O Dinheiro (tipo 1) não tem lista de empresas: vale para todas. Plano 1 é o dele.
        var problemas = ambiente.Validador.Validar(ambiente.PedidoValido() with { EmpresaId = 2, TipoCobrancaId = 1, PlanoPagamentoId = 1 });

        Assert.Empty(problemas);
    }

    [Fact]
    public async Task O_tipo_padrao_do_cliente_tambem_e_conferido_quando_o_pedido_nao_informa_tipo()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        // O cliente 1 tem o Boleto como padrão; sem tipo no pedido o servidor usaria o do cliente e recusaria na Filial.
        var problemas = ambiente.Validador.Validar(ambiente.PedidoValido() with { EmpresaId = 2, TipoCobrancaId = null, PlanoPagamentoId = null });

        var problema = Assert.Single(problemas);
        Assert.Equal("Cabecalho.TipoCobranca", problema.Campo);
        Assert.Contains("padrão do cliente", problema.Mensagem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tipo_de_cobranca_inativo_e_recusado()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        ambiente.ExecutarSql("UPDATE tipos_cobranca SET ativo = 0 WHERE id = 2;");

        var problemas = ambiente.Validador.Validar(ambiente.PedidoValido());

        Assert.Contains("Cabecalho.TipoCobranca", Campos(problemas));
    }

    [Fact]
    public async Task Plano_nao_vinculado_ao_tipo_de_cobranca_e_recusado()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        // O Dinheiro (tipo 1) só aceita o plano 1; o plano 2 ("30 e 60 dias") não é dele.
        var problemas = ambiente.Validador.Validar(ambiente.PedidoValido() with { TipoCobrancaId = 1, PlanoPagamentoId = 2 });

        var problema = Assert.Single(problemas);
        Assert.Equal("Cabecalho.PlanoPagamento", problema.Campo);
        Assert.Contains("30 e 60 dias", problema.Mensagem, StringComparison.Ordinal);
        Assert.Contains("Dinheiro", problema.Mensagem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tipo_sem_nenhum_plano_vinculado_nao_aceita_plano_nenhum()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        ambiente.ExecutarSql("INSERT INTO tipos_cobranca (id, nome, ativo) VALUES (9, 'Cortesia', 1);");

        var problemas = ambiente.Validador.Validar(ambiente.PedidoValido() with { TipoCobrancaId = 9, PlanoPagamentoId = 1 });

        Assert.Equal(["Cabecalho.PlanoPagamento"], Campos(problemas));
    }

    [Fact]
    public async Task Plano_inativo_e_recusado_e_plano_vinculado_passa()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { TipoCobrancaId = 2, PlanoPagamentoId = 1 }));

        ambiente.ExecutarSql("UPDATE planos_pagamento SET ativo = 0 WHERE id = 2;");

        Assert.Equal(["Cabecalho.PlanoPagamento"], Campos(ambiente.Validador.Validar(ambiente.PedidoValido())));
    }

    [Fact]
    public async Task Tipo_e_plano_em_branco_usam_os_do_cliente_e_passam_quando_valem()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { TipoCobrancaId = null, PlanoPagamentoId = null }));
    }

    [Fact]
    public async Task Endereco_de_outro_cliente_e_recusado_e_sem_endereco_passa()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        // O endereço 103 é da Ana Paula (cliente 2).
        Assert.Equal(["Cabecalho.Endereco"], Campos(ambiente.Validador.Validar(ambiente.PedidoValido() with { ClienteEnderecoId = 103 })));
        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { ClienteEnderecoId = 102 }));
        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { ClienteEnderecoId = null }));
    }

    [Fact]
    public async Task Cem_itens_passam_e_cento_e_um_nao()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var cem = ambiente.PedidoValido() with { Itens = [.. Enumerable.Range(0, 100).Select(_ => AmbienteDePedidos.Cafe(1m))] };
        var cemEUm = ambiente.PedidoValido() with { Itens = [.. Enumerable.Range(0, 101).Select(_ => AmbienteDePedidos.Cafe(1m))] };

        Assert.Empty(ambiente.Validador.Validar(cem));
        var problemas = ambiente.Validador.Validar(cemEUm);
        var problema = Assert.Single(problemas);
        Assert.Equal("Itens", problema.Campo);
        Assert.Contains("100", problema.Mensagem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pedido_sem_itens_pede_pelo_menos_um()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var problema = Assert.Single(ambiente.Validador.Validar(ambiente.PedidoValido() with { Itens = [] }));

        Assert.Equal("Itens", problema.Campo);
        Assert.Equal("Inclua pelo menos um item.", problema.Mensagem);
    }

    [Fact]
    public async Task Produto_inativo_ou_fora_dos_cadastros_e_recusado()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        ambiente.ExecutarSql("UPDATE produtos SET ativo = 0 WHERE id = 2;");

        var inativo = ambiente.Validador.Validar(ambiente.PedidoValido() with { Itens = [new ItemDoPedidoLocal(2, "Açúcar Cristal 1 kg", "UN", 1m, 7.9m)] });
        var inexistente = ambiente.Validador.Validar(ambiente.PedidoValido() with { Itens = [new ItemDoPedidoLocal(999, "Fantasma", "UN", 1m, 1m)] });

        Assert.Contains("Itens[0].Produto", Campos(inativo));
        Assert.Contains("Itens[0].Produto", Campos(inexistente));
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("-1", false)]
    [InlineData("0.0001", true)]
    [InlineData("0.00001", false)]
    [InlineData("1.23456", false)]
    [InlineData("99999999", true)]
    [InlineData("99999999.0001", false)]
    [InlineData("100000000", false)]
    public async Task Quantidade_maior_que_zero_ate_99999999_e_ate_4_casas(string texto, bool valida)
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var quantidade = decimal.Parse(texto, System.Globalization.CultureInfo.InvariantCulture);

        var problemas = ambiente.Validador.Validar(ambiente.PedidoValido() with { Itens = [Feijao(quantidade, 1m)] });

        Assert.Equal(valida, !Campos(problemas).Contains("Itens[0].Quantidade"));
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("-0.01", false)]
    [InlineData("0.0001", true)]
    [InlineData("0.00001", false)]
    [InlineData("99999999", true)]
    [InlineData("99999999.01", false)]
    public async Task Preco_unitario_nao_negativo_ate_99999999_e_ate_4_casas(string texto, bool valido)
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var preco = decimal.Parse(texto, System.Globalization.CultureInfo.InvariantCulture);

        // O feijão (produto 4) não tem preço mínimo: só as regras do próprio campo entram.
        var problemas = ambiente.Validador.Validar(ambiente.PedidoValido() with { Itens = [Feijao(1m, preco)] });

        Assert.Equal(valido, !Campos(problemas).Contains("Itens[0].PrecoUnitario"));
    }

    [Fact]
    public async Task Desconto_do_item_nao_passa_do_valor_bruto_do_item()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var igual = ambiente.Validador.Validar(ambiente.PedidoValido() with { Itens = [Feijao(2m, 10m, 20m)] });
        var maior = ambiente.Validador.Validar(ambiente.PedidoValido() with { Itens = [Feijao(2m, 10m, 20.01m)] });

        Assert.Empty(igual);
        var problema = Assert.Single(maior);
        Assert.Equal("Itens[0].Desconto", problema.Campo);
        Assert.Contains("valor do item", problema.Mensagem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task O_bruto_do_item_e_arredondado_para_2_casas_antes_de_comparar_com_o_desconto_como_no_servidor()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        // 3 x 0,3333 = 0,9999, que arredonda para 1,00.
        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { Itens = [Feijao(3m, 0.3333m, 1.00m)] }));
        Assert.Equal(["Itens[0].Desconto"], Campos(ambiente.Validador.Validar(ambiente.PedidoValido() with { Itens = [Feijao(3m, 0.3333m, 1.01m)] })));
    }

    [Theory]
    [InlineData("-0.01")]
    [InlineData("0.001")]
    public async Task Desconto_do_item_nao_negativo_e_com_ate_2_casas(string texto)
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var desconto = decimal.Parse(texto, System.Globalization.CultureInfo.InvariantCulture);

        var problemas = ambiente.Validador.Validar(ambiente.PedidoValido() with { Itens = [Feijao(10m, 10m, desconto)] });

        Assert.Equal(["Itens[0].Desconto"], Campos(problemas));
    }

    [Fact]
    public async Task Preco_abaixo_do_minimo_da_tabela_e_recusado_e_no_minimo_passa()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var abaixo = ambiente.Validador.Validar(ambiente.PedidoValido() with { Itens = [AmbienteDePedidos.Cafe(2m, 79.99m)] });
        var noMinimo = ambiente.Validador.Validar(ambiente.PedidoValido() with { Itens = [AmbienteDePedidos.Cafe(2m, 80m)] });

        var problema = Assert.Single(abaixo);
        Assert.Equal("Itens[0].PrecoUnitario", problema.Campo);
        Assert.Contains("80,00", problema.Mensagem, StringComparison.Ordinal);
        Assert.Empty(noMinimo);
    }

    [Fact]
    public async Task O_preco_minimo_considera_o_acrescimo_da_regiao()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        // Interior (+10%): o mínimo de 80,00 vira 88,00.
        var interior = ambiente.PedidoValido() with { RegiaoId = 2 };

        Assert.Equal(["Itens[0].PrecoUnitario"], Campos(ambiente.Validador.Validar(interior with { Itens = [AmbienteDePedidos.Cafe(2m, 87.99m)] })));
        Assert.Empty(ambiente.Validador.Validar(interior with { Itens = [AmbienteDePedidos.Cafe(2m, 88m)] }));
        var litoral = ambiente.PedidoValido() with { RegiaoId = 3 };

        // Litoral (-5%): o mínimo cai para 76,00.
        Assert.Empty(ambiente.Validador.Validar(litoral with { Itens = [AmbienteDePedidos.Cafe(2m, 76m)] }));
        Assert.Equal(["Itens[0].PrecoUnitario"], Campos(ambiente.Validador.Validar(litoral with { Itens = [AmbienteDePedidos.Cafe(2m, 75.99m)] })));
    }

    [Fact]
    public async Task Item_sem_preco_de_tabela_para_a_empresa_e_a_regiao_nao_pode_ser_incluido()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        // O açúcar (produto 2) só tem preço para a empresa 1 na região 1; a Filial não tem linha de preço para ele.
        var problemas = ambiente.Validador.Validar(
            ambiente.PedidoValido() with { EmpresaId = 2, TipoCobrancaId = 1, PlanoPagamentoId = 1, Itens = [new ItemDoPedidoLocal(2, "Açúcar Cristal 1 kg", "UN", 1m, 7.9m)] });

        var problema = Assert.Single(problemas);
        Assert.Equal("Itens[0].Produto", problema.Campo);
        Assert.Equal("Sem preço cadastrado para esta empresa e região.", problema.Mensagem);
        Assert.Equal("Item 1: Sem preço cadastrado para esta empresa e região.", problema.Descricao);
    }

    [Fact]
    public async Task Preco_inativo_conta_como_sem_preco_cadastrado()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        ambiente.ExecutarSql("UPDATE precos SET ativo = 0 WHERE produto_id = 4;");

        var problemas = ambiente.Validador.Validar(ambiente.PedidoValido() with { Itens = [Feijao(1m, 9.5m)] });

        Assert.Equal(["Itens[0].Produto"], Campos(problemas));
    }

    [Fact]
    public async Task Trocar_empresa_ou_regiao_revalida_e_aponta_o_que_ficou_fora_da_regra_sem_apagar_nada()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var original = ambiente.PedidoValido() with { Itens = [AmbienteDePedidos.Cafe(2m, 82m), new ItemDoPedidoLocal(2, "Açúcar Cristal 1 kg", "UN", 3m, 7.9m)] };
        Assert.Empty(ambiente.Validador.Validar(original));

        // Interior (+10%): o café a 82,00 fica abaixo do novo mínimo (88,00) e o açúcar, que só tem preço na Capital, fica sem preço.
        var trocada = original with { RegiaoId = 2 };
        var problemas = ambiente.Validador.Validar(trocada);

        Assert.Equal(["Itens[0].PrecoUnitario", "Itens[1].Produto"], Campos(problemas));
        Assert.Equal(original.Itens, trocada.Itens);
        Assert.Equal(2, trocada.Itens.Count);
    }

    [Fact]
    public async Task Frete_e_desconto_do_pedido_nao_negativos_com_2_casas()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        Assert.Equal(["Cabecalho.Frete"], Campos(ambiente.Validador.Validar(ambiente.PedidoValido() with { Frete = -1m })));
        Assert.Equal(["Cabecalho.Frete"], Campos(ambiente.Validador.Validar(ambiente.PedidoValido() with { Frete = 1.005m })));
        Assert.Equal(["Cabecalho.Desconto"], Campos(ambiente.Validador.Validar(ambiente.PedidoValido() with { Desconto = -1m })));
        Assert.Equal(["Cabecalho.Desconto"], Campos(ambiente.Validador.Validar(ambiente.PedidoValido() with { Desconto = 1.005m })));
        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { Frete = 10.55m, Desconto = 3.25m }));
    }

    [Fact]
    public async Task Desconto_do_pedido_nao_passa_da_soma_dos_itens_mais_o_frete()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        // Itens: 2 x 100 = 200,00; mais frete de 10,00 = 210,00.
        var igual = ambiente.Validador.Validar(ambiente.PedidoValido() with { Frete = 10m, Desconto = 210m });
        var maior = ambiente.Validador.Validar(ambiente.PedidoValido() with { Frete = 10m, Desconto = 210.01m });

        Assert.Empty(igual);
        var problema = Assert.Single(maior);
        Assert.Equal("Cabecalho.Desconto", problema.Campo);
        Assert.Contains("210,00", problema.Mensagem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Data_prevista_nao_pode_ser_anterior_a_hoje()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        Assert.Equal(["Cabecalho.DataPrevista"], Campos(ambiente.Validador.Validar(ambiente.PedidoValido() with { DataPrevista = ambiente.Hoje.AddDays(-1) })));
        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { DataPrevista = ambiente.Hoje }));
        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { DataPrevista = ambiente.Hoje.AddDays(30) }));
        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { DataPrevista = null }));
    }

    [Fact]
    public async Task Observacao_tem_no_maximo_mil_caracteres()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        Assert.Empty(ambiente.Validador.Validar(ambiente.PedidoValido() with { Observacao = new string('a', 1000) }));
        Assert.Equal(["Cabecalho.Observacao"], Campos(ambiente.Validador.Validar(ambiente.PedidoValido() with { Observacao = new string('a', 1001) })));
    }

    [Fact]
    public async Task Valores_absurdos_nao_estouram_a_conta_e_viram_problema()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var absurdo = ambiente.PedidoValido() with
        {
            Frete = decimal.MaxValue,
            Desconto = decimal.MaxValue,
            Itens = [new ItemDoPedidoLocal(4, "Feijão", "UN", decimal.MaxValue, decimal.MaxValue, decimal.MinValue)],
        };

        var problemas = ambiente.Validador.Validar(absurdo);

        Assert.Contains("Itens[0].Quantidade", Campos(problemas));
        Assert.Contains("Itens[0].PrecoUnitario", Campos(problemas));
        Assert.Contains("Itens[0].Desconto", Campos(problemas));
        Assert.Contains("Cabecalho.Frete", Campos(problemas));
        Assert.Contains("Cabecalho.Desconto", Campos(problemas));
    }

    [Fact]
    public async Task Os_problemas_de_item_trazem_o_indice_e_a_propriedade_para_a_tela_achar_o_campo()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var pedido = ambiente.PedidoValido() with { Itens = [AmbienteDePedidos.Cafe(), AmbienteDePedidos.Cafe(1m, 50m), AmbienteDePedidos.Cafe(1m, 70m)] };

        var problemas = ambiente.Validador.Validar(pedido);

        Assert.Equal(["Itens[1].PrecoUnitario", "Itens[2].PrecoUnitario"], Campos(problemas));
        Assert.Equal([1, 2], problemas.Select(problema => problema.IndiceDoItem!.Value).ToArray());
        Assert.All(problemas, problema => Assert.Equal("PrecoUnitario", problema.Propriedade));
        Assert.StartsWith("Item 2: ", problemas[0].Descricao, StringComparison.Ordinal);
        var cabecalho = new ProblemaDoPedido("Cabecalho.Cliente", "Escolha o cliente.");
        Assert.Null(cabecalho.IndiceDoItem);
        Assert.Equal("Escolha o cliente.", cabecalho.Descricao);
        Assert.Null(new ProblemaDoPedido("Itens", "x").IndiceDoItem);
    }

    [Fact]
    public async Task Analisar_devolve_um_preco_por_item_inclusive_para_itens_repetidos()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var pedido = ambiente.PedidoValido() with { RegiaoId = 2, Itens = [AmbienteDePedidos.Cafe(1m, 120m), AmbienteDePedidos.Cafe(1m, 130m), new ItemDoPedidoLocal(2, "Açúcar", "UN", 1m, 7.9m)] };

        var resultado = ambiente.Validador.Analisar(pedido);

        Assert.Equal(3, resultado.PrecosDosItens.Count);
        Assert.Equal(110m, resultado.PrecosDosItens[0]!.Final);
        Assert.Equal(88m, resultado.PrecosDosItens[0]!.Minimo);
        Assert.Equal(resultado.PrecosDosItens[0], resultado.PrecosDosItens[1]);
        Assert.Null(resultado.PrecosDosItens[2]);
    }
}
