using System;
using System.Linq;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class RepositorioDePedidosTestes
{
    [Fact]
    public async Task Criar_devolve_um_rascunho_vazio_com_uuid_novo_que_ainda_nao_esta_no_banco()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var primeiro = ambiente.Repositorio.Criar();
        var segundo = ambiente.Repositorio.Criar();

        Assert.NotEqual(Guid.Empty, primeiro.Id);
        Assert.NotEqual(primeiro.Id, segundo.Id);
        Assert.Equal(SituacaoDoPedido.Rascunho, primeiro.Situacao);
        Assert.True(primeiro.EstaEmRascunho);
        Assert.True(primeiro.EstaVazio);
        Assert.Empty(primeiro.Itens);
        Assert.Null(primeiro.FechadoEm);
        Assert.Equal(0m, primeiro.Frete);
        Assert.Equal(0m, primeiro.Desconto);
        Assert.Equal(0, primeiro.NumeroLocal);
        Assert.Null(ambiente.Repositorio.Obter(primeiro.Id));
        Assert.Empty(ambiente.Repositorio.Listar());
        Assert.Equal(0, ambiente.Repositorio.ContarNaoEnviados());
    }

    [Fact]
    public async Task Salvar_e_obter_fazem_a_ida_e_volta_de_todos_os_campos_com_decimal_exato()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var original = ambiente.Repositorio.Criar() with
        {
            Orcamento = true,
            EmpresaId = 1,
            ClienteId = 1,
            RegiaoId = 2,
            TipoCobrancaId = 2,
            PlanoPagamentoId = 2,
            ClienteEnderecoId = 102,
            DataPrevista = new DateOnly(2026, 12, 15),
            Observacao = "Entregar de manhã. Ligar antes: João & Cia (\"portão azul\").",
            Frete = 12.34m,
            Desconto = 5.5m,
            Itens =
            [
                new ItemDoPedidoLocal(1, "Café Torrado 500 g", "UN", 1.2345m, 110.0055m, 3.21m),
                new ItemDoPedidoLocal(3, "Arroz Agulhinha 5 kg", "PC", 99_999_999m, 0.0001m, 0m),
                new ItemDoPedidoLocal(2, "Açúcar Cristal 1 kg", null, 0.0001m, 99_999_999m),
            ],
        };

        var gravado = ambiente.Repositorio.Salvar(original);
        var lido = ambiente.Repositorio.Obter(original.Id);

        Assert.NotNull(lido);
        Assert.Equal(gravado, lido);
        Assert.Equal(original.Id, lido.Id);
        Assert.Equal(1, lido.NumeroLocal);
        Assert.Equal(SituacaoDoPedido.Rascunho, lido.Situacao);
        Assert.True(lido.Orcamento);
        Assert.Equal((1L, 1L, 2L, 2L, 2L, 102L), (lido.EmpresaId!.Value, lido.ClienteId!.Value, lido.RegiaoId!.Value, lido.TipoCobrancaId!.Value, lido.PlanoPagamentoId!.Value, lido.ClienteEnderecoId!.Value));
        Assert.Equal(new DateOnly(2026, 12, 15), lido.DataPrevista);
        Assert.Equal(original.Observacao, lido.Observacao);
        Assert.Equal(12.34m, lido.Frete);
        Assert.Equal(5.5m, lido.Desconto);
        Assert.Null(lido.FechadoEm);
        Assert.Equal(3, lido.Itens.Count);
        Assert.Equal(original.Itens, lido.Itens);
        Assert.Equal([1L, 3L, 2L], lido.Itens.Select(item => item.ProdutoId).ToArray());
        Assert.Equal(1.2345m, lido.Itens[0].Quantidade);
        Assert.Equal(110.0055m, lido.Itens[0].PrecoUnitario);
        Assert.Equal(99_999_999m, lido.Itens[1].Quantidade);
        Assert.Equal(0.0001m, lido.Itens[1].PrecoUnitario);
        Assert.Null(lido.Itens[2].UnidadeDeMedida);
        Assert.Equal(ambiente.Relogio.GetUtcNow(), lido.AtualizadoEm);
        Assert.Equal(ambiente.Relogio.GetUtcNow(), lido.CriadoEm);
    }

    [Fact]
    public async Task Salvar_um_pedido_incompleto_funciona_porque_rascunho_nunca_e_bloqueado()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var vazio = ambiente.Repositorio.Criar();

        var gravado = ambiente.Repositorio.Salvar(vazio with { Observacao = "só uma anotação" });

        Assert.Equal(1, gravado.NumeroLocal);
        Assert.NotEmpty(ambiente.Validador.Validar(gravado));
        Assert.NotNull(ambiente.Repositorio.Obter(vazio.Id));
    }

    [Fact]
    public async Task Salvar_de_novo_substitui_cabecalho_e_itens_e_atualiza_a_data_mantendo_numero_uuid_e_criacao()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var primeiro = ambiente.Repositorio.Salvar(ambiente.PedidoValido() with { Itens = [AmbienteDePedidos.Cafe(), AmbienteDePedidos.Cafe(5m)] });
        ambiente.Relogio.Avancar(TimeSpan.FromMinutes(7));

        var segundo = ambiente.Repositorio.Salvar(primeiro with { Observacao = "mudou", Frete = 3m, Itens = [new ItemDoPedidoLocal(2, "Açúcar Cristal 1 kg", "UN", 4m, 7.9m)] });
        var lido = ambiente.Repositorio.Obter(primeiro.Id)!;

        Assert.Equal(primeiro.Id, lido.Id);
        Assert.Equal(primeiro.NumeroLocal, lido.NumeroLocal);
        Assert.Equal(primeiro.CriadoEm, lido.CriadoEm);
        Assert.Equal(primeiro.AtualizadoEm.AddMinutes(7), lido.AtualizadoEm);
        Assert.Equal(segundo.AtualizadoEm, lido.AtualizadoEm);
        Assert.Equal("mudou", lido.Observacao);
        Assert.Equal(3m, lido.Frete);
        var item = Assert.Single(lido.Itens);
        Assert.Equal(2, item.ProdutoId);
        Assert.Single(ambiente.Repositorio.Listar());
    }

    [Fact]
    public async Task O_numero_local_sobe_de_um_em_um_e_nao_se_repete_nem_depois_de_excluir_o_ultimo()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var um = ambiente.Repositorio.Salvar(ambiente.Repositorio.Criar());
        var dois = ambiente.Repositorio.Salvar(ambiente.Repositorio.Criar());
        Assert.True(ambiente.Repositorio.Excluir(dois.Id));
        var tres = ambiente.Repositorio.Salvar(ambiente.Repositorio.Criar());

        Assert.Equal(1, um.NumeroLocal);
        Assert.Equal(2, dois.NumeroLocal);
        Assert.Equal(3, tres.NumeroLocal);
    }

    [Fact]
    public async Task Salvar_nao_edita_pedido_fechado()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var pedido = ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        Assert.True(ambiente.Repositorio.Fechar(pedido.Id).Fechado);

        var excecao = Assert.Throws<InvalidOperationException>(() => ambiente.Repositorio.Salvar(pedido with { Observacao = "tentando editar" }));

        Assert.Contains("rascunho", excecao.Message, StringComparison.Ordinal);
        Assert.Null(ambiente.Repositorio.Obter(pedido.Id)!.Observacao);
    }

    [Fact]
    public async Task O_uuid_e_unico_a_cada_criacao()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();

        var ids = Enumerable.Range(0, 500).Select(_ => ambiente.Repositorio.Criar().Id).ToHashSet();

        Assert.Equal(500, ids.Count);
    }

    [Fact]
    public async Task Excluir_apaga_rascunho_e_fechado_e_diz_quando_nao_havia_nada()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var rascunho = ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        var fechado = ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        ambiente.Repositorio.Fechar(fechado.Id);

        Assert.True(ambiente.Repositorio.Excluir(rascunho.Id));
        Assert.True(ambiente.Repositorio.Excluir(fechado.Id));
        Assert.False(ambiente.Repositorio.Excluir(fechado.Id));
        Assert.False(ambiente.Repositorio.Excluir(Guid.NewGuid()));
        Assert.Empty(ambiente.Repositorio.Listar());
    }

    [Fact]
    public async Task Fechar_grava_a_situacao_e_o_instante_do_fechamento_em_utc_e_rascunho_nao_tem_data()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var rascunho = ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        Assert.Null(rascunho.FechadoEm);
        Assert.Null(ambiente.Repositorio.Obter(rascunho.Id)!.FechadoEm);
        ambiente.Relogio.Avancar(TimeSpan.FromMinutes(5));

        var resultado = ambiente.Repositorio.Fechar(rascunho.Id);

        Assert.True(resultado.Fechado);
        Assert.Empty(resultado.Problemas);
        var fechado = resultado.Pedido!;
        Assert.Equal(SituacaoDoPedido.Fechado, fechado.Situacao);
        Assert.True(fechado.EstaFechado);
        Assert.Equal(ambiente.Relogio.GetUtcNow(), fechado.FechadoEm);
        Assert.Equal(TimeSpan.Zero, fechado.FechadoEm!.Value.Offset);
        Assert.NotEqual(fechado.CriadoEm, fechado.FechadoEm);
        Assert.Equal(fechado, ambiente.Repositorio.Obter(rascunho.Id));
    }

    [Fact]
    public async Task Fechar_com_problema_nao_muda_nada_e_devolve_a_lista()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var pedido = ambiente.Repositorio.Salvar(ambiente.PedidoValido() with { ClienteId = null, Itens = [] });

        var resultado = ambiente.Repositorio.Fechar(pedido.Id);

        Assert.False(resultado.Fechado);
        Assert.Contains(resultado.Problemas, problema => problema.Campo == "Cabecalho.Cliente");
        Assert.Contains(resultado.Problemas, problema => problema.Campo == "Itens");
        Assert.Contains("Escolha o cliente.", resultado.TextoDosProblemas, StringComparison.Ordinal);
        var lido = ambiente.Repositorio.Obter(pedido.Id)!;
        Assert.Equal(SituacaoDoPedido.Rascunho, lido.Situacao);
        Assert.Null(lido.FechadoEm);
    }

    [Fact]
    public async Task Fechar_pedido_que_nao_existe_ou_que_ja_esta_fechado_nao_fecha()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var pedido = ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        Assert.True(ambiente.Repositorio.Fechar(pedido.Id).Fechado);

        var denovo = ambiente.Repositorio.Fechar(pedido.Id);
        var inexistente = ambiente.Repositorio.Fechar(Guid.NewGuid());

        Assert.False(denovo.Fechado);
        Assert.NotEmpty(denovo.Problemas);
        Assert.False(inexistente.Fechado);
        Assert.Null(inexistente.Pedido);
    }

    [Fact]
    public async Task Reabrir_e_fechar_de_novo_mantem_o_uuid_e_regrava_o_instante_do_fechamento()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var pedido = ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        var primeiroFechamento = ambiente.Repositorio.Fechar(pedido.Id).Pedido!;

        ambiente.Relogio.Avancar(TimeSpan.FromHours(1));
        var reaberto = ambiente.Repositorio.Reabrir(pedido.Id);

        Assert.NotNull(reaberto);
        Assert.Equal(pedido.Id, reaberto.Id);
        Assert.Equal(SituacaoDoPedido.Rascunho, reaberto.Situacao);
        Assert.Null(reaberto.FechadoEm);
        Assert.Null(ambiente.Repositorio.Obter(pedido.Id)!.FechadoEm);
        Assert.Equal(pedido.NumeroLocal, reaberto.NumeroLocal);

        ambiente.Relogio.Avancar(TimeSpan.FromMinutes(30));
        var segundoFechamento = ambiente.Repositorio.Fechar(pedido.Id).Pedido!;

        Assert.Equal(pedido.Id, segundoFechamento.Id);
        Assert.Equal(SituacaoDoPedido.Fechado, segundoFechamento.Situacao);
        Assert.Equal(primeiroFechamento.FechadoEm!.Value.AddMinutes(90), segundoFechamento.FechadoEm);
    }

    [Fact]
    public async Task Reabrir_so_vale_para_pedido_fechado()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var rascunho = ambiente.Repositorio.Salvar(ambiente.PedidoValido());

        Assert.Null(ambiente.Repositorio.Reabrir(rascunho.Id));
        Assert.Null(ambiente.Repositorio.Reabrir(Guid.NewGuid()));
    }

    [Fact]
    public async Task Pedido_reaberto_pode_ser_editado_de_novo()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var pedido = ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        ambiente.Repositorio.Fechar(pedido.Id);
        var reaberto = ambiente.Repositorio.Reabrir(pedido.Id)!;

        var salvo = ambiente.Repositorio.Salvar(reaberto with { Observacao = "ajustado" });

        Assert.Equal("ajustado", ambiente.Repositorio.Obter(pedido.Id)!.Observacao);
        Assert.Equal(SituacaoDoPedido.Rascunho, salvo.Situacao);
    }

    [Fact]
    public async Task Contar_nao_enviados_conta_rascunhos_e_fechados()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        Assert.Equal(0, ambiente.Repositorio.ContarNaoEnviados());

        ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        var fechado = ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        ambiente.Repositorio.Fechar(fechado.Id);

        Assert.Equal(2, ambiente.Repositorio.ContarNaoEnviados());
    }

    [Fact]
    public async Task Listar_traz_os_mais_recentemente_salvos_primeiro_com_cliente_empresa_itens_e_total()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var antigo = ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        ambiente.Relogio.Avancar(TimeSpan.FromMinutes(1));
        var recente = ambiente.Repositorio.Salvar(
            ambiente.PedidoValido() with
            {
                ClienteId = 2,
                Frete = 10m,
                Desconto = 5m,
                Orcamento = true,
                Itens = [AmbienteDePedidos.Cafe(2m, 100m, 15m), new ItemDoPedidoLocal(2, "Açúcar Cristal 1 kg", "UN", 3m, 7.9m)],
            });

        var lista = ambiente.Repositorio.Listar();

        Assert.Equal([recente.Id, antigo.Id], lista.Select(resumo => resumo.Id).ToArray());
        var primeiro = lista[0];
        Assert.Equal(2, primeiro.NumeroLocal);
        Assert.Equal("Ana Paula Ferreira", primeiro.ClienteNome);
        Assert.Equal("Loja Demonstração Matriz", primeiro.EmpresaNome);
        Assert.True(primeiro.Orcamento);
        Assert.Equal(2, primeiro.QuantidadeDeItens);

        // (200 - 15) + 23,70 = 208,70; mais frete 10, menos desconto 5 = 213,70.
        Assert.Equal(213.70m, primeiro.TotalEstimado);
        Assert.Equal(200m, lista[1].TotalEstimado);
        Assert.Null(primeiro.FechadoEm);
    }

    [Fact]
    public async Task Listar_filtra_por_situacao_e_conta_igual_ao_filtro()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        var fechado = ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        ambiente.Repositorio.Fechar(fechado.Id);
        ambiente.Repositorio.Salvar(ambiente.PedidoValido());

        Assert.Equal(3, ambiente.Repositorio.Listar().Count);
        Assert.Equal(2, ambiente.Repositorio.Listar(SituacaoDoPedido.Rascunho).Count);
        Assert.Equal(1, ambiente.Repositorio.Contar(SituacaoDoPedido.Fechado));
        Assert.Equal(fechado.Id, Assert.Single(ambiente.Repositorio.Listar(SituacaoDoPedido.Fechado)).Id);
        Assert.NotNull(ambiente.Repositorio.Listar(SituacaoDoPedido.Fechado)[0].FechadoEm);
        Assert.Equal(3, ambiente.Repositorio.Contar());
        Assert.Empty(ambiente.Repositorio.Listar("enviado"));
    }

    [Theory]
    [InlineData("mercearia", 1)]
    [InlineData("MERCEARIA BOA", 1)]
    [InlineData("ana paula", 1)]
    [InlineData("ferreira", 1)]
    [InlineData("sao jorge", 1)]
    [InlineData("São Jorge", 1)]
    [InlineData("estrela", 0)]
    [InlineData("zzz", 0)]
    public async Task Listar_busca_pelo_nome_do_cliente_sem_acento_e_sem_caixa(string texto, int esperado)
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        ambiente.Repositorio.Salvar(ambiente.PedidoValido() with { ClienteId = 2 });
        ambiente.Repositorio.Salvar(ambiente.PedidoValido() with { ClienteId = 5 });
        ambiente.Repositorio.Salvar(ambiente.Repositorio.Criar() with { Observacao = "sem cliente" });

        var porNome = ambiente.Repositorio.Listar(null, texto);

        // Cada nome acha o pedido do cliente dele; "estrela" é de um cliente sem pedido e "zzz" não é de ninguém.
        Assert.Equal(esperado, porNome.Count);
        Assert.Equal(esperado, ambiente.Repositorio.Contar(null, texto));
    }

    [Fact]
    public async Task Listar_busca_pelo_numero_local_e_combina_com_o_filtro_de_situacao()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var um = ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        var dois = ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        ambiente.Repositorio.Fechar(dois.Id);

        Assert.Equal(um.Id, Assert.Single(ambiente.Repositorio.Listar(null, "1")).Id);
        Assert.Equal(dois.Id, Assert.Single(ambiente.Repositorio.Listar(null, "2")).Id);
        Assert.Empty(ambiente.Repositorio.Listar(SituacaoDoPedido.Rascunho, "2"));
        Assert.Single(ambiente.Repositorio.Listar(SituacaoDoPedido.Fechado, "2"));
        Assert.Empty(ambiente.Repositorio.Listar(null, "99"));
    }

    [Fact]
    public async Task Listar_busca_com_curingas_do_like_nao_casa_tudo()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        ambiente.Repositorio.Salvar(ambiente.PedidoValido());

        Assert.Empty(ambiente.Repositorio.Listar(null, "%"));
        Assert.Empty(ambiente.Repositorio.Listar(null, "_"));
    }

    [Fact]
    public async Task Listar_pagina_com_limite_e_deslocamento()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        for (var numero = 0; numero < 7; numero++)
        {
            ambiente.Relogio.Avancar(TimeSpan.FromMinutes(1));
            ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        }

        var primeira = ambiente.Repositorio.Listar(null, null, 3, 0);
        var segunda = ambiente.Repositorio.Listar(null, null, 3, 3);
        var terceira = ambiente.Repositorio.Listar(null, null, 3, 6);

        Assert.Equal([7, 6, 5], primeira.Select(resumo => resumo.NumeroLocal).ToArray());
        Assert.Equal([4, 3, 2], segunda.Select(resumo => resumo.NumeroLocal).ToArray());
        Assert.Equal([1], terceira.Select(resumo => resumo.NumeroLocal).ToArray());
        Assert.Equal(7, ambiente.Repositorio.Contar());
    }

    [Fact]
    public async Task Pedido_cujo_cliente_saiu_dos_cadastros_continua_na_lista_sem_nome()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var pedido = ambiente.Repositorio.Salvar(ambiente.PedidoValido() with { ClienteId = 999 });

        var resumo = Assert.Single(ambiente.Repositorio.Listar());

        Assert.Equal(pedido.Id, resumo.Id);
        Assert.Null(resumo.ClienteNome);
    }

    [Fact]
    public async Task Pedido_com_cliente_inativo_continua_legivel_e_a_busca_o_encontra()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var pedido = ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        ambiente.ExecutarSql("UPDATE clientes SET ativo = 0 WHERE id = 1;");

        var resumo = Assert.Single(ambiente.Repositorio.Listar(null, "mercearia"));

        Assert.Equal(pedido.Id, resumo.Id);
        Assert.Equal("Mercearia Boa Vista Ltda", resumo.ClienteNome);
        Assert.Equal(pedido, ambiente.Repositorio.Obter(pedido.Id));
    }
}
