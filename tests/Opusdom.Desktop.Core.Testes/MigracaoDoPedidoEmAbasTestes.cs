using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Dados;
using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>A migração 6 (pedido em abas, fase A6) e o que o banco guarda dos campos novos.</summary>
public sealed class MigracaoDoPedidoEmAbasTestes
{
    private static readonly string[] ColunasNovasDoPedido =
    [
        "endereco_retirada_empresa_id", "transportadora_id", "frete_modalidade", "indicador_presenca", "natureza_operacao", "especie",
        "cpf_cnpj_consumidor", "volume", "peso_bruto", "peso_liquido", "info_adicionais",
    ];

    private static List<string> Colunas(BancoLocal banco, string tabela)
    {
        using var conexao = banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = $"SELECT name FROM pragma_table_info('{tabela}');";
        using var leitor = comando.ExecuteReader();
        var nomes = new List<string>();
        while (leitor.Read())
        {
            nomes.Add(leitor.GetString(0));
        }

        return nomes;
    }

    private static object? Valor(BancoLocal banco, string sql)
    {
        using var conexao = banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = sql;
        var valor = comando.ExecuteScalar();

        return valor is DBNull ? null : valor;
    }

    private static void Executar(BancoLocal banco, string sql)
    {
        using var conexao = banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = sql;
        comando.ExecuteNonQuery();
    }

    /// <summary>Um banco da A5 (migrações 1 a 5) com um pedido enviado, um fechado, um rascunho com itens, cadastros baixados e os cursores de cada entidade.</summary>
    private static (BancoLocal Banco, Guid Enviado, Guid Fechado, Guid Rascunho) BancoDaA5(PastaTemporaria pasta)
    {
        var daA5 = new BancoLocal(pasta.Caminho, [.. Migracoes.Todas.Take(5)]);
        daA5.Abrir();
        var enviado = Guid.NewGuid();
        var fechado = Guid.NewGuid();
        var rascunho = Guid.NewGuid();
        Executar(
            daA5,
            $"""
            INSERT INTO pedidos_locais (id, numero_local, situacao, criado_em, atualizado_em, fechado_em, chave_idempotencia, enviado_em, servidor_pedido_id, servidor_status, servidor_total, empresa_id, cliente_id, frete, desconto, observacao)
            VALUES ('{enviado}', 1, 'enviado', '2026-11-29T10:00:00.0000000Z', '2026-11-29T12:00:00.0000000Z', '2026-11-29T11:00:00.0000000Z', 'a5a5a5a5-0000-4000-8000-000000000001', '2026-11-29T11:30:00.0000000Z', 1001, 'montado', '250.00', 1, 1, '10.00', '0', 'Entregar de manhã.');
            INSERT INTO pedidos_locais (id, numero_local, situacao, criado_em, atualizado_em, fechado_em, chave_idempotencia, empresa_id, cliente_id, frete, desconto)
            VALUES ('{fechado}', 2, 'fechado', '2026-11-29T10:00:00.0000000Z', '2026-11-29T12:00:00.0000000Z', '2026-11-29T11:00:00.0000000Z', 'a5a5a5a5-0000-4000-8000-000000000002', 1, 1, '0', '0');
            INSERT INTO pedidos_locais (id, numero_local, situacao, criado_em, atualizado_em, empresa_id, cliente_id, frete, desconto)
            VALUES ('{rascunho}', 3, 'rascunho', '2026-11-29T10:00:00.0000000Z', '2026-11-29T10:00:00.0000000Z', 1, 1, '0', '0');
            INSERT INTO pedido_itens_locais (pedido_id, ordem, produto_id, descricao, unidade_medida, quantidade, preco_unitario, desconto)
            VALUES ('{rascunho}', 1, 1, 'Café Torrado 500 g', 'UN', '2.0000', '100.0000', '0.00');
            INSERT INTO clientes (id, tipo, cpf_cnpj, documento_busca, nome, nome_fantasia, busca, consumidor_final, ativo)
            VALUES (1, 'J', '11444777000161', '11444777000161', 'Mercearia Boa Vista Ltda', 'Mercearia Boa Vista', 'mercearia boa vista', 0, 1);
            INSERT INTO planos_pagamento (id, nome, num_parcelas, primeiro_vencimento_dias, ativo) VALUES (2, '30 e 60 dias', 2, 30, 1);
            INSERT INTO sincronizacao_entidade (entidade, marca_local, ultima_sincronizacao_em, total_servidor, situacao) VALUES
                ('clientes', '2026-11-30T10:00:00.0000000Z', '2026-11-30T11:00:00.0000000Z', 1, 'ok'),
                ('planos_pagamento', '2026-11-30T10:00:00.0000000Z', '2026-11-30T11:00:00.0000000Z', 1, 'ok'),
                ('produtos', '2026-11-30T10:00:00.0000000Z', '2026-11-30T11:00:00.0000000Z', 4, 'ok');
            """);

        return (daA5, enviado, fechado, rascunho);
    }

    [Fact]
    public void Migracao_6_a_partir_de_um_banco_da_A5_deixa_tudo_intacto_e_da_os_valores_padrao()
    {
        using var pasta = new PastaTemporaria();
        var (daA5, enviado, fechado, rascunho) = BancoDaA5(pasta);
        Assert.Equal(5, daA5.VersaoDoEsquema());
        Assert.DoesNotContain("transportadora_id", Colunas(daA5, "pedidos_locais"));

        var atual = new BancoLocal(pasta.Caminho);
        atual.Abrir();

        Assert.Equal(8, atual.VersaoDoEsquema());
        var colunas = Colunas(atual, "pedidos_locais");
        Assert.All(ColunasNovasDoPedido, coluna => Assert.Contains(coluna, colunas));
        Assert.Contains("descricao_editada", Colunas(atual, "pedido_itens_locais"));
        Assert.Contains("transportadora", Colunas(atual, "clientes"));
        Assert.Contains("fornecedor", Colunas(atual, "clientes"));
        Assert.Contains("intervalo_dias", Colunas(atual, "planos_pagamento"));

        // O que já existia continua igual.
        Assert.Equal(3L, Valor(atual, "SELECT COUNT(*) FROM pedidos_locais;"));
        Assert.Equal(1L, Valor(atual, "SELECT COUNT(*) FROM pedido_itens_locais;"));
        Assert.Equal("enviado", Valor(atual, $"SELECT situacao FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Equal(1001L, Valor(atual, $"SELECT servidor_pedido_id FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Equal("montado", Valor(atual, $"SELECT servidor_status FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Equal("Entregar de manhã.", Valor(atual, $"SELECT observacao FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Equal("fechado", Valor(atual, $"SELECT situacao FROM pedidos_locais WHERE id = '{fechado}';"));
        Assert.Equal("rascunho", Valor(atual, $"SELECT situacao FROM pedidos_locais WHERE id = '{rascunho}';"));
        Assert.Equal("Café Torrado 500 g", Valor(atual, "SELECT descricao FROM pedido_itens_locais;"));
        Assert.Equal(8L, Valor(atual, "SELECT COUNT(*) FROM esquema_versao;"));
        Assert.Equal(BancoLocalTestes.TabelasDoApp, BancoLocalTestesAcesso.Tabelas(atual));

        // Valores padrão: nenhum campo novo preenchido nos pedidos antigos (modalidade e presença nulas, para o corpo não mudar).
        foreach (var coluna in ColunasNovasDoPedido)
        {
            Assert.Equal(0L, Valor(atual, $"SELECT COUNT(*) FROM pedidos_locais WHERE {coluna} IS NOT NULL;"));
        }

        Assert.Equal(0L, Valor(atual, "SELECT COUNT(*) FROM pedido_itens_locais WHERE descricao_editada IS NOT NULL;"));
        Assert.Equal(0L, Valor(atual, "SELECT transportadora FROM clientes WHERE id = 1;"));
        Assert.Equal(0L, Valor(atual, "SELECT fornecedor FROM clientes WHERE id = 1;"));
        Assert.Null(Valor(atual, "SELECT intervalo_dias FROM planos_pagamento WHERE id = 2;"));
    }

    [Fact]
    public void Migracao_6_zera_so_o_cursor_de_clientes_e_de_planos_para_baixar_de_novo_os_campos_novos()
    {
        using var pasta = new PastaTemporaria();
        BancoDaA5(pasta);

        // Só até a migração 7: a 8 (A17) também zera o cursor de produtos e tem o próprio teste.
        var atual = new BancoLocal(pasta.Caminho, [.. Migracoes.Todas.Take(7)]);
        atual.Abrir();

        Assert.Null(Valor(atual, "SELECT marca_local FROM sincronizacao_entidade WHERE entidade = 'clientes';"));
        Assert.Null(Valor(atual, "SELECT marca_local FROM sincronizacao_entidade WHERE entidade = 'planos_pagamento';"));
        Assert.Equal("2026-11-30T10:00:00.0000000Z", Valor(atual, "SELECT marca_local FROM sincronizacao_entidade WHERE entidade = 'produtos';"));

        // A situação e a última sincronização ficam: o app continua dizendo "em dia" até a próxima rodada e não vira "nunca sincronizado".
        Assert.Equal("ok", Valor(atual, "SELECT situacao FROM sincronizacao_entidade WHERE entidade = 'clientes';"));
        Assert.Equal("2026-11-30T11:00:00.0000000Z", Valor(atual, "SELECT ultima_sincronizacao_em FROM sincronizacao_entidade WHERE entidade = 'clientes';"));
        Assert.Equal(1L, Valor(atual, "SELECT total_servidor FROM sincronizacao_entidade WHERE entidade = 'planos_pagamento';"));
    }

    [Fact]
    public void Migracao_6_e_aplicada_uma_vez_so_e_abrir_de_novo_preserva_os_campos_novos()
    {
        using var pasta = new PastaTemporaria();
        var (_, enviado, _, _) = BancoDaA5(pasta);

        var primeira = new BancoLocal(pasta.Caminho);
        primeira.Abrir();
        Executar(primeira, $"UPDATE pedidos_locais SET transportadora_id = 5, frete_modalidade = 1, especie = 'Caixas' WHERE id = '{enviado}';");
        Executar(primeira, "UPDATE sincronizacao_entidade SET marca_local = '2026-12-01T10:00:00.0000000Z' WHERE entidade = 'clientes';");

        var segunda = new BancoLocal(pasta.Caminho);
        segunda.Abrir();

        Assert.Equal(8, segunda.VersaoDoEsquema());
        Assert.Equal(8L, Valor(segunda, "SELECT COUNT(*) FROM esquema_versao;"));
        Assert.Equal(5L, Valor(segunda, $"SELECT transportadora_id FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Equal(1L, Valor(segunda, $"SELECT frete_modalidade FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Equal("Caixas", Valor(segunda, $"SELECT especie FROM pedidos_locais WHERE id = '{enviado}';"));

        // O cursor novo (baixado depois da migração) não é zerado na segunda abertura.
        Assert.Equal("2026-12-01T10:00:00.0000000Z", Valor(segunda, "SELECT marca_local FROM sincronizacao_entidade WHERE entidade = 'clientes';"));
    }

    [Fact]
    public void A_sessao_e_a_configuracao_do_banco_da_A5_passam_intactas_pela_migracao_6()
    {
        using var pasta = new PastaTemporaria();
        var daA5 = new BancoLocal(pasta.Caminho, [.. Migracoes.Todas.Take(5)]);
        daA5.Abrir();
        daA5.GravarConfiguracao("servidor_url", "http://192.168.0.10:8000");
        Executar(
            daA5,
            "INSERT INTO sessao (id, usuario_id, usuario_nome, usuario_email, tenant_id, tenant_nome, permissoes, vencida, tem_token) VALUES (1, 7, 'Ana Souza', 'ana@demonstracao.test', 'loja-demo', 'Loja Demonstração', '[\"tenant.pedidos-venda.gerenciar\"]', 0, 1);");

        var atual = new BancoLocal(pasta.Caminho);
        atual.Abrir();

        Assert.Equal("http://192.168.0.10:8000", atual.LerConfiguracao("servidor_url"));
        Assert.Equal("Ana Souza", Valor(atual, "SELECT usuario_nome FROM sessao WHERE id = 1;"));
        Assert.Equal(1L, Valor(atual, "SELECT tem_token FROM sessao WHERE id = 1;"));
        Assert.Equal(0L, Valor(atual, "SELECT vencida FROM sessao WHERE id = 1;"));
    }

    [Fact]
    public async Task Um_pedido_fechado_antes_da_A6_continua_sem_os_campos_novos_e_o_corpo_nao_os_leva()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var gravado = ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        var fechado = ambiente.Repositorio.Fechar(gravado.Id).Pedido!;

        // Como ficou no banco de quem fechou o pedido antes da migração 6: todas as colunas novas nulas.
        ambiente.ExecutarSql(
            $"UPDATE pedidos_locais SET frete_modalidade = NULL, indicador_presenca = NULL WHERE id = '{fechado.Id}';");
        var pedido = ambiente.Repositorio.Obter(fechado.Id)!;

        Assert.Null(pedido.TransportadoraId);
        Assert.Null(pedido.EnderecoRetiradaEmpresaId);
        Assert.Null(pedido.FreteModalidade);
        Assert.Null(pedido.IndicadorPresenca);
        Assert.Null(pedido.NaturezaOperacao);
        Assert.Null(pedido.Especie);
        Assert.Null(pedido.CpfCnpjConsumidor);
        Assert.Null(pedido.Volume);
        Assert.Null(pedido.PesoBruto);
        Assert.Null(pedido.PesoLiquido);
        Assert.Null(pedido.InfoAdicionais);
        Assert.All(pedido.Itens, item => Assert.Null(item.DescricaoEditada));

        var corpo = MontadorDoCorpoDoPedido.Montar(pedido);
        foreach (var chave in new[]
        {
            "transportadora_id", "endereco_retirada_empresa_id", "frete_modalidade", "indicador_presenca", "natureza_operacao", "especie", "volume",
            "peso_bruto", "peso_liquido", "cpf_cnpj_consumidor", "info_adicionais",
        })
        {
            Assert.False(corpo.ContainsKey(chave), chave);
        }

        Assert.Empty(ContratoDaS1.Conferir(corpo, ambiente.Relogio.GetUtcNow()));
    }

    [Fact]
    public async Task Sair_da_conta_apaga_os_campos_novos_junto_com_os_pedidos_e_os_cadastros()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var banco = ambiente.Cadastros.Nucleo.Banco;
        ambiente.Repositorio.Salvar(ambiente.PedidoValido() with
        {
            TransportadoraId = 5,
            NaturezaOperacao = "Venda de mercadoria",
            Especie = "Caixas",
            Volume = 3,
            PesoBruto = 12.5m,
            InfoAdicionais = "Entregar na doca 2.",
            Itens = [AmbienteDePedidos.Cafe() with { DescricaoEditada = "Café Torrado 500 g (lote 7)" }],
        });
        Assert.Equal(1L, Valor(banco, "SELECT COUNT(*) FROM pedidos_locais WHERE transportadora_id = 5;"));
        Assert.Equal(1L, Valor(banco, "SELECT COUNT(*) FROM clientes WHERE transportadora = 1;"));

        await ambiente.Cadastros.Nucleo.Sessao.SairAsync();

        Assert.Equal(0L, Valor(banco, "SELECT COUNT(*) FROM pedidos_locais;"));
        Assert.Equal(0L, Valor(banco, "SELECT COUNT(*) FROM pedido_itens_locais;"));
        Assert.Equal(0L, Valor(banco, "SELECT COUNT(*) FROM clientes;"));
        Assert.Equal(0L, Valor(banco, "SELECT COUNT(*) FROM planos_pagamento;"));
        Assert.Equal(BancoLocalTestes.TabelasDoApp, BancoLocalTestesAcesso.Tabelas(banco));
        Assert.Contains("transportadora_id", Colunas(banco, "pedidos_locais"));
    }
}
