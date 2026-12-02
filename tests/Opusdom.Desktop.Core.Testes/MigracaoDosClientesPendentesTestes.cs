using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Dados;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>A migração 7 (cliente novo na pesquisa do pedido, fase A7), os ids locais negativos e a saída da conta.</summary>
public sealed class MigracaoDosClientesPendentesTestes
{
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

    private static BancoLocal BancoDaA6(PastaTemporaria pasta)
    {
        var daA6 = new BancoLocal(pasta.Caminho, [.. Migracoes.Todas.Take(6)]);
        daA6.Abrir();
        Executar(
            daA6,
            """
            INSERT INTO clientes (id, tipo, cpf_cnpj, documento_busca, nome, nome_fantasia, busca, consumidor_final, ativo)
            VALUES (1, 'J', '11444777000161', '11444777000161', 'Mercearia Boa Vista Ltda', 'Mercearia Boa Vista', 'mercearia boa vista', 0, 1);
            INSERT INTO pedidos_locais (id, numero_local, situacao, criado_em, atualizado_em, empresa_id, cliente_id, frete, desconto)
            VALUES ('b2f6c9a0-1111-4222-8333-444455556666', 1, 'rascunho', '2026-11-29T10:00:00.0000000Z', '2026-11-29T10:00:00.0000000Z', 1, 1, '0', '0');
            INSERT INTO sincronizacao_entidade (entidade, marca_local, ultima_sincronizacao_em, total_servidor, situacao)
            VALUES ('clientes', '2026-11-30T10:00:00.0000000Z', '2026-11-30T11:00:00.0000000Z', 1, 'ok');
            """);

        return daA6;
    }

    [Fact]
    public void Migracao_7_a_partir_de_um_banco_da_A6_deixa_tudo_intacto_e_cria_as_tabelas_vazias()
    {
        using var pasta = new PastaTemporaria();
        var daA6 = BancoDaA6(pasta);
        Assert.Equal(6, daA6.VersaoDoEsquema());

        var atual = new BancoLocal(pasta.Caminho);
        atual.Abrir();

        Assert.Equal(7, atual.VersaoDoEsquema());
        Assert.Equal(7L, Valor(atual, "SELECT COUNT(*) FROM esquema_versao;"));
        Assert.Equal(BancoLocalTestes.TabelasDoApp, BancoLocalTestesAcesso.Tabelas(atual));
        Assert.Equal(0L, Valor(atual, "SELECT COUNT(*) FROM clientes_pendentes;"));
        Assert.Equal(0L, Valor(atual, "SELECT COUNT(*) FROM padroes_cliente_novo;"));

        // O que já existia continua igual, inclusive o cursor de clientes (a migração 7 não baixa nada de novo).
        Assert.Equal("Mercearia Boa Vista Ltda", Valor(atual, "SELECT nome FROM clientes WHERE id = 1;"));
        Assert.Equal("rascunho", Valor(atual, "SELECT situacao FROM pedidos_locais;"));
        Assert.Equal(1L, Valor(atual, "SELECT cliente_id FROM pedidos_locais;"));
        Assert.Equal("2026-11-30T10:00:00.0000000Z", Valor(atual, "SELECT marca_local FROM sincronizacao_entidade WHERE entidade = 'clientes';"));
    }

    [Fact]
    public void Migracao_7_e_aplicada_uma_vez_so_e_rodar_o_sql_de_novo_preserva_os_pendentes()
    {
        using var pasta = new PastaTemporaria();
        BancoDaA6(pasta);
        var primeira = new BancoLocal(pasta.Caminho);
        primeira.Abrir();
        Executar(
            primeira,
            """
            INSERT INTO clientes_pendentes (uuid, id_local, corpo, situacao, criado_em, atualizado_em)
            VALUES ('0f1e2d3c-1111-4222-8333-444455556666', -1, '{"tipo":"PF"}', 'pendente', '2026-12-01T10:00:00.0000000Z', '2026-12-01T10:00:00.0000000Z');
            INSERT INTO padroes_cliente_novo (id, regiao_id, tipo_cobranca_id, plano_pagamento_id, atualizado_em) VALUES (1, 1, 2, 2, '2026-12-01T10:00:00.0000000Z');
            """);

        var segunda = new BancoLocal(pasta.Caminho);
        segunda.Abrir();
        Executar(segunda, Migracoes.Todas[6].Sql);

        Assert.Equal(7, segunda.VersaoDoEsquema());
        Assert.Equal(7L, Valor(segunda, "SELECT COUNT(*) FROM esquema_versao;"));
        Assert.Equal(1L, Valor(segunda, "SELECT COUNT(*) FROM clientes_pendentes;"));
        Assert.Equal(1L, Valor(segunda, "SELECT COUNT(*) FROM padroes_cliente_novo;"));
        Assert.Equal(BancoLocalTestes.TabelasDoApp, BancoLocalTestesAcesso.Tabelas(segunda));
    }

    [Fact]
    public async Task Os_ids_locais_dos_clientes_novos_sao_negativos_e_sequenciais_e_um_id_promovido_nao_e_reusado()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);

        var primeiro = ambiente.CadastrarCliente(ClientesDeTeste.Valido());
        var segundo = ambiente.CadastrarCliente(ClientesDeTeste.Valido(ClientesDeTeste.OutroCpf, "João Batista Prado"));

        Assert.Equal(-1, primeiro.IdLocal);
        Assert.Equal(-2, segundo.IdLocal);
        Assert.True(primeiro.EnderecoLocal < 0);
        Assert.True(segundo.EnderecoLocal < 0);
        Assert.NotEqual(primeiro.EnderecoLocal, segundo.EnderecoLocal);

        // O primeiro vira o cliente real: o -1 deixa de existir em clientes, mas o próximo cadastro não o reaproveita.
        Assert.True(ambiente.ClientesPendentes.Promover(primeiro.Uuid, 7001, vincular: false));
        var terceiro = ambiente.CadastrarCliente(ClientesDeTeste.ValidoPj());

        Assert.Equal(-3, terceiro.IdLocal);
    }

    [Fact]
    public async Task Sair_da_conta_apaga_os_clientes_pendentes_e_os_padroes_junto_com_o_resto()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var banco = ambiente.Nucleo.Banco;
        ambiente.CadastrarCliente();
        Executar(banco, "INSERT OR REPLACE INTO padroes_cliente_novo (id, regiao_id, tipo_cobranca_id, plano_pagamento_id, atualizado_em) VALUES (1, 1, 1, 1, '2026-12-01T10:00:00.0000000Z');");
        Assert.Equal(1L, Valor(banco, "SELECT COUNT(*) FROM clientes_pendentes;"));
        Assert.Equal(1, ambiente.ClientesPendentes.ContarNaoEnviados());

        await ambiente.Nucleo.Sessao.SairAsync();

        Assert.Equal(0L, Valor(banco, "SELECT COUNT(*) FROM clientes_pendentes;"));
        Assert.Equal(0L, Valor(banco, "SELECT COUNT(*) FROM padroes_cliente_novo;"));
        Assert.Equal(0L, Valor(banco, "SELECT COUNT(*) FROM clientes;"));
        Assert.Equal(0, ambiente.ClientesPendentes.ContarNaoEnviados());
        Assert.Equal(BancoLocalTestes.TabelasDoApp, BancoLocalTestesAcesso.Tabelas(banco));
    }

    [Fact]
    public void A_situacao_do_cliente_pendente_so_aceita_os_cinco_valores_do_ciclo()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();

        var erro = Record.Exception(() => Executar(
            banco,
            "INSERT INTO clientes_pendentes (uuid, id_local, corpo, situacao, criado_em, atualizado_em) VALUES ('x', -1, '{}', 'qualquer', '2026-12-01T10:00:00.0000000Z', '2026-12-01T10:00:00.0000000Z');"));

        Assert.NotNull(erro);
    }
}
