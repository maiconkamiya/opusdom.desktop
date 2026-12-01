using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Dados;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class MigracaoDosCadastrosTestes
{
    private static long Contar(BancoLocal banco, string tabela)
    {
        using var conexao = banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = $"SELECT COUNT(*) FROM {tabela};";

        return Convert.ToInt64(comando.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    [Fact]
    public void Migracao_2_a_partir_de_um_banco_da_A0_aplica_os_passos_novos_e_preserva_os_dados()
    {
        using var pasta = new PastaTemporaria();
        var daA0 = new BancoLocal(pasta.Caminho, [Migracoes.Todas[0]]);
        daA0.Abrir();
        daA0.GravarConfiguracao("servidor_url", "http://192.168.0.10:8000");
        using (var conexao = daA0.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText =
                "INSERT INTO sessao (id, usuario_id, usuario_nome, usuario_email, tenant_id, tenant_nome, permissoes, vencida, tem_token) VALUES (1, 7, 'Ana Souza', 'ana@demonstracao.test', 'loja-demo', 'Loja Demonstração', '[\"tenant.pedidos-venda.gerenciar\"]', 0, 1);";
            comando.ExecuteNonQuery();
        }

        Assert.Equal(1, daA0.VersaoDoEsquema());
        Assert.DoesNotContain("clientes", BancoLocalTestesAcesso.Tabelas(daA0));

        var atual = new BancoLocal(pasta.Caminho);
        atual.Abrir();

        Assert.Equal(5, atual.VersaoDoEsquema());
        Assert.Equal("http://192.168.0.10:8000", atual.LerConfiguracao("servidor_url"));
        Assert.Equal(1, Contar(atual, "sessao"));
        Assert.Equal(BancoLocalTestes.TabelasDoApp, BancoLocalTestesAcesso.Tabelas(atual));
        Assert.Equal(0, Contar(atual, "clientes"));
        Assert.Equal(5, Contar(atual, "esquema_versao"));
    }

    [Fact]
    public void A_migracao_2_e_idempotente_mesmo_rodando_o_sql_de_novo()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();

        using var conexao = banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = Migracoes.Todas[1].Sql;

        comando.ExecuteNonQuery();
        Assert.Equal(BancoLocalTestes.TabelasDoApp, BancoLocalTestesAcesso.Tabelas(banco));
    }

    [Fact]
    public void Situacao_da_entidade_so_aceita_nunca_ok_ou_divergente()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();

        using var conexao = banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "INSERT INTO sincronizacao_entidade (entidade, situacao) VALUES ('clientes', 'quebrado');";

        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => comando.ExecuteNonQuery());
    }

    [Fact]
    public void Valores_monetarios_e_percentuais_ficam_como_texto_decimal_no_banco()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();

        using var conexao = banco.CriarConexao();
        string TipoDa(string tabela, string coluna)
        {
            using var comando = conexao.CreateCommand();
            comando.CommandText = $"SELECT type FROM pragma_table_info('{tabela}') WHERE name = '{coluna}';";

            return (string)comando.ExecuteScalar()!;
        }

        Assert.Equal("TEXT", TipoDa("regioes", "acres_desc"));
        Assert.Equal("TEXT", TipoDa("precos", "preco_venda"));
        Assert.Equal("TEXT", TipoDa("precos", "preco_minimo"));
        Assert.Equal("TEXT", TipoDa("precos", "desconto_max_percentual"));
    }

    [Fact]
    public async Task Sair_da_conta_apaga_tambem_as_tabelas_de_cadastros_e_o_estado_da_sincronizacao()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();
        Assert.Equal(5, Contar(ambiente.Nucleo.Banco, "clientes"));
        Assert.Equal(7, Contar(ambiente.Nucleo.Banco, "sincronizacao_entidade"));

        await ambiente.Nucleo.Sessao.SairAsync();

        foreach (var tabela in new[] { "empresas", "regioes", "tipos_cobranca", "tipo_cobranca_empresas", "tipo_cobranca_planos", "planos_pagamento", "clientes", "cliente_enderecos", "produtos", "precos", "sincronizacao_entidade", "sessao" })
        {
            Assert.Equal(0, Contar(ambiente.Nucleo.Banco, tabela));
        }

        Assert.True(ambiente.Status.Resumo().NuncaSincronizou);
        Assert.Empty(ambiente.Catalogo.BuscarClientes(null));
        Assert.Equal(BancoLocalTestes.TabelasDoApp, BancoLocalTestesAcesso.Tabelas(ambiente.Nucleo.Banco));
        Assert.Null(ambiente.Nucleo.Cofre.Ler("token"));
    }

    [Fact]
    public async Task O_arquivo_do_banco_nao_guarda_o_token_depois_da_sincronizacao()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();

        var bytes = LeituraDeArquivoDoBanco.LerBytes(ambiente.Nucleo.Banco.CaminhoDoArquivo);
        var textos = System.Text.Encoding.Latin1.GetString(bytes);
        var wal = ambiente.Nucleo.Banco.CaminhoDoArquivo + "-wal";
        if (File.Exists(wal))
        {
            textos += System.Text.Encoding.Latin1.GetString(LeituraDeArquivoDoBanco.LerBytes(wal));
        }

        Assert.DoesNotContain(Ambiente.TokenDeTeste, textos, StringComparison.Ordinal);
    }
}

/// <summary>Acesso às tabelas do banco para os testes de migração.</summary>
internal static class BancoLocalTestesAcesso
{
    public static string[] Tabelas(BancoLocal banco)
    {
        using var conexao = banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
        using var leitor = comando.ExecuteReader();
        var nomes = new System.Collections.Generic.List<string>();
        while (leitor.Read())
        {
            nomes.Add(leitor.GetString(0));
        }

        return [.. nomes];
    }
}
