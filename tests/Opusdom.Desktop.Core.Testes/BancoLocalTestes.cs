using System;
using System.IO;
using System.Linq;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Dados;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class BancoLocalTestes
{
    /// <summary>As tabelas do app depois de todas as migrações (A0: configuracao e sessao; A1: os cadastros offline; A2: os pedidos).</summary>
    internal static readonly string[] TabelasDoApp =
    [
        "cliente_enderecos", "clientes", "configuracao", "empresas", "esquema_versao", "pedido_itens_locais", "pedidos_locais", "planos_pagamento",
        "precos", "produtos", "regioes", "sessao", "sincronizacao_entidade", "tipo_cobranca_empresas", "tipo_cobranca_planos", "tipos_cobranca",
    ];

    private static string[] Tabelas(BancoLocal banco)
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

    private static string Pragma(BancoLocal banco, string nome)
    {
        using var conexao = banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = $"PRAGMA {nome};";

        return Convert.ToString(comando.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)!;
    }

    [Fact]
    public void Cria_o_esquema_do_zero_com_configuracao_sessao_cadastros_e_a_versao()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(Path.Combine(pasta.Caminho, "ainda", "nao", "existe"));

        banco.Abrir();

        Assert.True(File.Exists(banco.CaminhoDoArquivo));
        Assert.Equal(TabelasDoApp, Tabelas(banco));
        Assert.Equal(Migracoes.Todas.Count, banco.VersaoDoEsquema());
        Assert.Equal(4, Migracoes.Todas.Count);
        Assert.Equal(Migracoes.Todas.Count, banco.VersaoConhecida);
    }

    [Fact]
    public void Abrir_duas_vezes_e_idempotente_e_preserva_os_dados()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();
        banco.GravarConfiguracao("chave", "valor");

        banco.Abrir();
        new BancoLocal(pasta.Caminho).Abrir();

        Assert.Equal("valor", banco.LerConfiguracao("chave"));
        Assert.Equal(Migracoes.Todas.Count, banco.VersaoDoEsquema());
        using var conexao = banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT COUNT(*) FROM esquema_versao;";
        Assert.Equal((long)Migracoes.Todas.Count, comando.ExecuteScalar());
    }

    [Fact]
    public void Abre_com_diario_wal_e_chaves_estrangeiras_ligadas()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();

        Assert.Equal("wal", Pragma(banco, "journal_mode"));
        Assert.Equal("1", Pragma(banco, "foreign_keys"));
    }

    [Fact]
    public void Recusa_esquema_mais_novo_que_o_conhecido_com_mensagem_em_portugues()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();
        using (var conexao = banco.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText = "INSERT INTO esquema_versao (versao, aplicada_em) VALUES (99, '2099-01-01');";
            comando.ExecuteNonQuery();
        }

        var excecao = Assert.Throws<EsquemaMaisNovoException>(() => new BancoLocal(pasta.Caminho).Abrir());

        Assert.Equal(99, excecao.VersaoDoBanco);
        Assert.Equal(Migracoes.Todas.Count, excecao.VersaoConhecida);
        Assert.Contains("Atualize o aplicativo", excecao.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Migracao_com_falha_desfaz_a_transacao_inteira_e_nao_registra_a_versao()
    {
        using var pasta = new PastaTemporaria();
        Migracao[] passos =
        [
            new(1, "boa", "CREATE TABLE boa (id INTEGER);"),
            new(2, "quebrada", "CREATE TABLE meio (id INTEGER); INSERT INTO tabela_que_nao_existe VALUES (1);"),
        ];
        var banco = new BancoLocal(pasta.Caminho, passos);

        Assert.Throws<SqliteException>(banco.Abrir);

        Assert.Equal(["boa", "esquema_versao"], Tabelas(banco));
        Assert.Equal(1, banco.VersaoDoEsquema());
    }

    [Fact]
    public void Passos_aplicados_numa_abertura_anterior_nao_rodam_de_novo_e_os_novos_rodam()
    {
        using var pasta = new PastaTemporaria();
        new BancoLocal(pasta.Caminho, [new(1, "um", "CREATE TABLE um (id INTEGER);")]).Abrir();

        var banco = new BancoLocal(pasta.Caminho, [new(1, "um", "CREATE TABLE um (id INTEGER);"), new(2, "dois", "CREATE TABLE dois (id INTEGER);")]);
        banco.Abrir();

        Assert.Equal(["dois", "esquema_versao", "um"], Tabelas(banco));
        Assert.Equal(2, banco.VersaoDoEsquema());
    }

    [Fact]
    public void Exige_passos_numerados_sem_buracos()
    {
        using var pasta = new PastaTemporaria();

        Assert.Throws<ArgumentException>(() => new BancoLocal(pasta.Caminho, [new(2, "pula o um", "SELECT 1;")]));
    }

    [Fact]
    public void Apagar_remove_os_dados_e_recria_o_esquema_vazio()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();
        banco.GravarConfiguracao("chave", "valor");

        banco.Apagar();

        Assert.Null(banco.LerConfiguracao("chave"));
        Assert.Equal(Migracoes.Todas.Count, banco.VersaoDoEsquema());
        Assert.Equal(TabelasDoApp, Tabelas(banco));
        Assert.Empty(Directory.GetFiles(pasta.Caminho, "*.db-journal"));
    }

    [Fact]
    public void Configuracao_grava_troca_e_le()
    {
        using var pasta = new PastaTemporaria();
        var banco = new BancoLocal(pasta.Caminho);
        banco.Abrir();

        Assert.Null(banco.LerConfiguracao("a"));
        banco.GravarConfiguracao("a", "1");
        banco.GravarConfiguracao("a", "2");

        Assert.Equal("2", banco.LerConfiguracao("a"));
        Assert.Single(Directory.GetFiles(pasta.Caminho, "dados.db"));
        Assert.DoesNotContain(Tabelas(banco), nome => nome == "token");
    }
}
