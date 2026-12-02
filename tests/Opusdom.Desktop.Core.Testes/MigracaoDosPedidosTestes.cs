using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Dados;
using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class MigracaoDosPedidosTestes
{
    private static long Contar(BancoLocal banco, string tabela)
    {
        using var conexao = banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = $"SELECT COUNT(*) FROM {tabela};";

        return Convert.ToInt64(comando.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static string TipoDa(BancoLocal banco, string tabela, string coluna)
    {
        using var conexao = banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = $"SELECT type FROM pragma_table_info('{tabela}') WHERE name = '{coluna}';";

        return (string)comando.ExecuteScalar()!;
    }

    [Fact]
    public void Migracao_3_a_partir_de_um_banco_da_A1_preserva_os_dados_da_A0_e_da_A1()
    {
        using var pasta = new PastaTemporaria();
        var daA1 = new BancoLocal(pasta.Caminho, [.. Migracoes.Todas.Take(2)]);
        daA1.Abrir();
        daA1.GravarConfiguracao("servidor_url", "http://192.168.0.10:8000");
        using (var conexao = daA1.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText =
                """
                INSERT INTO sessao (id, usuario_id, usuario_nome, usuario_email, tenant_id, tenant_nome, permissoes, vencida, tem_token)
                VALUES (1, 7, 'Ana Souza', 'ana@demonstracao.test', 'loja-demo', 'Loja Demonstração', '["tenant.pedidos-venda.gerenciar"]', 0, 1);
                INSERT INTO regioes (id, nome, acres_desc, ativo) VALUES (1, 'Capital', '0.00', 1);
                INSERT INTO clientes (id, nome, busca, documento_busca, consumidor_final, ativo) VALUES (1, 'Mercearia Boa Vista Ltda', 'mercearia boa vista ltda', '', 0, 1);
                """;
            comando.ExecuteNonQuery();
        }

        Assert.Equal(2, daA1.VersaoDoEsquema());
        Assert.DoesNotContain("pedidos_locais", BancoLocalTestesAcesso.Tabelas(daA1));

        var atual = new BancoLocal(pasta.Caminho);
        atual.Abrir();

        Assert.Equal(7, atual.VersaoDoEsquema());
        Assert.Equal("http://192.168.0.10:8000", atual.LerConfiguracao("servidor_url"));
        Assert.Equal(1, Contar(atual, "sessao"));
        Assert.Equal(1, Contar(atual, "regioes"));
        Assert.Equal(1, Contar(atual, "clientes"));
        Assert.Equal(7, Contar(atual, "esquema_versao"));
        Assert.Equal(0, Contar(atual, "pedidos_locais"));
        Assert.Equal(0, Contar(atual, "pedido_itens_locais"));
        Assert.Equal(BancoLocalTestes.TabelasDoApp, BancoLocalTestesAcesso.Tabelas(atual));
    }

    [Fact]
    public void A_migracao_3_e_idempotente_mesmo_rodando_o_sql_de_novo_sobre_pedidos_gravados()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();
        using (var conexao = banco.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText =
                """
                INSERT INTO pedidos_locais (id, numero_local, situacao, criado_em, atualizado_em) VALUES ('b2f6c9a0-1111-4222-8333-444455556666', 1, 'rascunho', '2026-11-30T12:00:00.0000000Z', '2026-11-30T12:00:00.0000000Z');
                INSERT INTO pedido_itens_locais (pedido_id, ordem, produto_id, descricao, quantidade, preco_unitario) VALUES ('b2f6c9a0-1111-4222-8333-444455556666', 0, 1, 'Café', '1', '10');
                """;
            comando.ExecuteNonQuery();
        }

        using (var conexao = banco.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText = Migracoes.Todas[2].Sql;
            comando.ExecuteNonQuery();
        }

        Assert.Equal(1, Contar(banco, "pedidos_locais"));
        Assert.Equal(1, Contar(banco, "pedido_itens_locais"));
        Assert.Equal(BancoLocalTestes.TabelasDoApp, BancoLocalTestesAcesso.Tabelas(banco));
    }

    [Fact]
    public void Valores_do_pedido_ficam_como_texto_decimal_no_banco_e_as_colunas_novas_aceitam_nulo()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();

        Assert.Equal("TEXT", TipoDa(banco, "pedidos_locais", "id"));
        Assert.Equal("TEXT", TipoDa(banco, "pedidos_locais", "frete"));
        Assert.Equal("TEXT", TipoDa(banco, "pedidos_locais", "desconto"));
        Assert.Equal("TEXT", TipoDa(banco, "pedidos_locais", "situacao"));
        Assert.Equal("TEXT", TipoDa(banco, "pedidos_locais", "fechado_em"));
        Assert.Equal("TEXT", TipoDa(banco, "pedido_itens_locais", "quantidade"));
        Assert.Equal("TEXT", TipoDa(banco, "pedido_itens_locais", "preco_unitario"));
        Assert.Equal("TEXT", TipoDa(banco, "pedido_itens_locais", "desconto"));
    }

    [Fact]
    public void A_situacao_e_texto_livre_e_o_codigo_nao_quebra_com_um_valor_desconhecido()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();
        var id = Guid.NewGuid();
        using (var conexao = banco.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText = $"INSERT INTO pedidos_locais (id, numero_local, situacao, criado_em, atualizado_em) VALUES ('{id}', 7, 'em_analise', '2026-11-30T12:00:00.0000000Z', '2026-11-30T12:00:00.0000000Z');";
            comando.ExecuteNonQuery();
        }

        var validador = new ValidadorDoPedido(new CatalogoLocal(banco), new PrecoLocal(banco));
        var repositorio = new RepositorioDePedidos(banco, validador);

        var pedido = repositorio.Obter(id);

        Assert.NotNull(pedido);
        Assert.Equal("em_analise", pedido.Situacao);
        Assert.False(pedido.EstaEmRascunho);
        Assert.Equal("Em_analise", SituacaoDoPedido.Texto(pedido.Situacao));
        Assert.Single(repositorio.Listar());
        Assert.Throws<InvalidOperationException>(() => repositorio.Salvar(pedido));
        Assert.False(repositorio.Excluir(id));
        Assert.Null(repositorio.Reabrir(id));
        Assert.False(repositorio.Fechar(id).Fechado);
        Assert.Equal(0, repositorio.ContarNaoEnviados());
    }

    [Fact]
    public async Task Excluir_o_pedido_apaga_os_itens_em_cascata()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var gravado = ambiente.Repositorio.Salvar(ambiente.PedidoValido() with { Itens = [AmbienteDePedidos.Cafe(), AmbienteDePedidos.Cafe(3m)] });
        Assert.Equal(2, Contar(ambiente.Cadastros.Nucleo.Banco, "pedido_itens_locais"));

        Assert.True(ambiente.Repositorio.Excluir(gravado.Id));

        Assert.Equal(0, Contar(ambiente.Cadastros.Nucleo.Banco, "pedidos_locais"));
        Assert.Equal(0, Contar(ambiente.Cadastros.Nucleo.Banco, "pedido_itens_locais"));
    }

    [Fact]
    public async Task Sair_da_conta_apaga_tambem_as_tabelas_de_pedidos_e_a_numeracao()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var banco = ambiente.Cadastros.Nucleo.Banco;
        ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        ambiente.Repositorio.Salvar(ambiente.PedidoValido());
        Assert.Equal(2, Contar(banco, "pedidos_locais"));
        Assert.Equal(2, Contar(banco, "pedido_itens_locais"));

        await ambiente.Cadastros.Nucleo.Sessao.SairAsync();

        Assert.Equal(0, Contar(banco, "pedidos_locais"));
        Assert.Equal(0, Contar(banco, "pedido_itens_locais"));
        Assert.Equal(BancoLocalTestes.TabelasDoApp, BancoLocalTestesAcesso.Tabelas(banco));
        Assert.Null(banco.LerConfiguracao("pedidos_ultimo_numero_local"));
        Assert.Equal(0, ambiente.Repositorio.ContarNaoEnviados());

        // O banco recriado começa a numerar de novo.
        Assert.Equal(1, ambiente.Repositorio.Salvar(ambiente.Repositorio.Criar()).NumeroLocal);
    }

    [Fact]
    public async Task O_arquivo_do_banco_com_pedidos_nao_guarda_o_token()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        ambiente.Repositorio.Salvar(ambiente.PedidoValido());

        var bytes = LeituraDeArquivoDoBanco.LerBytes(ambiente.Cadastros.Nucleo.Banco.CaminhoDoArquivo);
        var textos = System.Text.Encoding.Latin1.GetString(bytes);
        var wal = ambiente.Cadastros.Nucleo.Banco.CaminhoDoArquivo + "-wal";
        if (File.Exists(wal))
        {
            textos += System.Text.Encoding.Latin1.GetString(LeituraDeArquivoDoBanco.LerBytes(wal));
        }

        Assert.DoesNotContain(Ambiente.TokenDeTeste, textos, StringComparison.Ordinal);
    }

    [Fact]
    public void Chaves_estrangeiras_recusam_item_de_pedido_que_nao_existe()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();
        using var conexao = banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "INSERT INTO pedido_itens_locais (pedido_id, ordem, produto_id, descricao, quantidade, preco_unitario) VALUES ('nao-existe', 0, 1, 'x', '1', '1');";

        Assert.Throws<SqliteException>(() => comando.ExecuteNonQuery());
    }
}
