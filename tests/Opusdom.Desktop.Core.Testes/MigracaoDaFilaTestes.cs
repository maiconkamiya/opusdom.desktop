using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Dados;
using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed partial class MigracaoDaFilaTestes
{
    private static readonly string[] ColunasNovas =
    [
        "chave_idempotencia", "tentativas", "proxima_tentativa_em", "ultimo_erro", "enviado_em", "servidor_pedido_id", "servidor_status",
        "servidor_motivo_bloqueio", "servidor_total", "recusa_codigo", "recusa_mensagem", "recusa_erros_json", "recusa_preco_minimo", "recusa_preco_final",
    ];

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$")]
    private static partial Regex UuidV4();

    private static List<string> Colunas(BancoLocal banco)
    {
        using var conexao = banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT name FROM pragma_table_info('pedidos_locais');";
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

    [Fact]
    public void Migracao_4_a_partir_de_um_banco_da_A2_preserva_os_pedidos_e_da_uma_chave_aos_que_ja_estavam_na_fila()
    {
        using var pasta = new PastaTemporaria();
        var daA2 = new BancoLocal(pasta.Caminho, [.. Migracoes.Todas.Take(3)]);
        daA2.Abrir();
        var rascunho = Guid.NewGuid();
        var fechado = Guid.NewGuid();
        var outroFechado = Guid.NewGuid();
        using (var conexao = daA2.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText =
                $"""
                INSERT INTO pedidos_locais (id, numero_local, situacao, criado_em, atualizado_em) VALUES ('{rascunho}', 1, 'rascunho', '2026-11-29T10:00:00.0000000Z', '2026-11-29T10:00:00.0000000Z');
                INSERT INTO pedidos_locais (id, numero_local, situacao, criado_em, atualizado_em, fechado_em) VALUES ('{fechado}', 2, 'fechado', '2026-11-29T10:00:00.0000000Z', '2026-11-29T11:00:00.0000000Z', '2026-11-29T11:00:00.0000000Z');
                INSERT INTO pedidos_locais (id, numero_local, situacao, criado_em, atualizado_em, fechado_em) VALUES ('{outroFechado}', 3, 'fechado', '2026-11-29T10:00:00.0000000Z', '2026-11-29T12:00:00.0000000Z', '2026-11-29T12:00:00.0000000Z');
                INSERT INTO pedido_itens_locais (pedido_id, ordem, produto_id, descricao, unidade_medida, quantidade, preco_unitario, desconto) VALUES ('{fechado}', 0, 1, 'Café Torrado 500 g', 'UN', '2.0000', '100.0000', '0');
                """;
            comando.ExecuteNonQuery();
        }

        Assert.Equal(3, daA2.VersaoDoEsquema());
        Assert.DoesNotContain("chave_idempotencia", Colunas(daA2));

        var atual = new BancoLocal(pasta.Caminho);
        atual.Abrir();

        Assert.Equal(4, atual.VersaoDoEsquema());
        var colunas = Colunas(atual);
        Assert.All(ColunasNovas, coluna => Assert.Contains(coluna, colunas));
        Assert.Equal(3L, Valor(atual, "SELECT COUNT(*) FROM pedidos_locais;"));
        Assert.Equal(1L, Valor(atual, "SELECT COUNT(*) FROM pedido_itens_locais;"));
        Assert.Equal("rascunho", Valor(atual, $"SELECT situacao FROM pedidos_locais WHERE id = '{rascunho}';"));
        Assert.Equal("fechado", Valor(atual, $"SELECT situacao FROM pedidos_locais WHERE id = '{fechado}';"));
        Assert.Equal("2026-11-29T11:00:00.0000000Z", Valor(atual, $"SELECT fechado_em FROM pedidos_locais WHERE id = '{fechado}';"));
        Assert.Equal(0L, Valor(atual, $"SELECT tentativas FROM pedidos_locais WHERE id = '{fechado}';"));
        Assert.Null(Valor(atual, $"SELECT proxima_tentativa_em FROM pedidos_locais WHERE id = '{fechado}';"));

        Assert.Null(Valor(atual, $"SELECT chave_idempotencia FROM pedidos_locais WHERE id = '{rascunho}';"));
        var chaveUm = (string)Valor(atual, $"SELECT chave_idempotencia FROM pedidos_locais WHERE id = '{fechado}';")!;
        var chaveDois = (string)Valor(atual, $"SELECT chave_idempotencia FROM pedidos_locais WHERE id = '{outroFechado}';")!;
        Assert.Matches(UuidV4(), chaveUm);
        Assert.Matches(UuidV4(), chaveDois);
        Assert.NotEqual(chaveUm, chaveDois);
        Assert.Equal(1L, Valor(atual, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'ix_pedidos_locais_situacao_fechado';"));
        Assert.Equal(4L, Valor(atual, "SELECT COUNT(*) FROM esquema_versao;"));
        Assert.Equal(BancoLocalTestes.TabelasDoApp, BancoLocalTestesAcesso.Tabelas(atual));
    }

    [Fact]
    public void Migracao_4_e_aplicada_uma_vez_so_e_abrir_de_novo_preserva_as_chaves()
    {
        using var pasta = new PastaTemporaria();
        var daA2 = new BancoLocal(pasta.Caminho, [.. Migracoes.Todas.Take(3)]);
        daA2.Abrir();
        var fechado = Guid.NewGuid();
        using (var conexao = daA2.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText = $"INSERT INTO pedidos_locais (id, numero_local, situacao, criado_em, atualizado_em, fechado_em) VALUES ('{fechado}', 1, 'fechado', '2026-11-29T10:00:00.0000000Z', '2026-11-29T10:00:00.0000000Z', '2026-11-29T10:00:00.0000000Z');";
            comando.ExecuteNonQuery();
        }

        var primeira = new BancoLocal(pasta.Caminho);
        primeira.Abrir();
        var chave = Valor(primeira, $"SELECT chave_idempotencia FROM pedidos_locais WHERE id = '{fechado}';");
        var segunda = new BancoLocal(pasta.Caminho);
        segunda.Abrir();

        Assert.Equal(4, segunda.VersaoDoEsquema());
        Assert.Equal(chave, Valor(segunda, $"SELECT chave_idempotencia FROM pedidos_locais WHERE id = '{fechado}';"));
        Assert.Equal(4L, Valor(segunda, "SELECT COUNT(*) FROM esquema_versao;"));
    }

    [Fact]
    public async Task Sair_da_conta_apaga_a_fila_os_pedidos_e_a_resposta_do_servidor()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        ambiente.Fechar();
        ambiente.Fechar();
        await ambiente.Enviador.EnviarPendentesAsync();
        ambiente.Monitor.RegistrarResultado(alcancou: false);
        ambiente.Fechar();
        ambiente.Nucleo.Manipulador.Responder("POST", "/api/mobile/v1/logout", System.Net.HttpStatusCode.NoContent, string.Empty);
        await ambiente.Agendamento.PararAsync();

        await ambiente.Nucleo.Sessao.SairAsync();

        Assert.Null(ambiente.Nucleo.Sessao.SessaoAtual);
        Assert.Equal(0L, Valor(ambiente.Nucleo.Banco, "SELECT COUNT(*) FROM pedidos_locais;"));
        Assert.Equal(0L, Valor(ambiente.Nucleo.Banco, "SELECT COUNT(*) FROM pedido_itens_locais;"));
        Assert.Equal(0L, Valor(ambiente.Nucleo.Banco, "SELECT COUNT(*) FROM sessao;"));
        Assert.Equal(0, ambiente.Fila.ContarNaFila());
        Assert.Equal(0, ambiente.Repositorio.ContarNaoEnviados());
    }
}
