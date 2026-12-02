using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Dados;
using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>A migração 5 (acompanhamento dos pedidos enviados) e o que o repositório do acompanhamento guarda.</summary>
public sealed class MigracaoDoAcompanhamentoTestes
{
    private static readonly string[] ColunasNovas =
    [
        "servidor_status_anterior", "servidor_status_mudou_em", "servidor_status_atualizado_em", "servidor_nao_encontrado", "servidor_status_visto",
    ];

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
    public void Migracao_5_a_partir_de_um_banco_da_A3_deixa_tudo_intacto_e_da_os_valores_padrao()
    {
        using var pasta = new PastaTemporaria();
        var daA3 = new BancoLocal(pasta.Caminho, [.. Migracoes.Todas.Take(4)]);
        daA3.Abrir();
        var enviado = Guid.NewGuid();
        var recusado = Guid.NewGuid();
        var rascunho = Guid.NewGuid();
        using (var conexao = daA3.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText =
                $"""
                INSERT INTO pedidos_locais (id, numero_local, situacao, criado_em, atualizado_em, fechado_em, chave_idempotencia, enviado_em, servidor_pedido_id, servidor_status, servidor_motivo_bloqueio, servidor_total)
                VALUES ('{enviado}', 1, 'enviado', '2026-11-29T10:00:00.0000000Z', '2026-11-29T12:00:00.0000000Z', '2026-11-29T11:00:00.0000000Z', 'a3a3a3a3-0000-4000-8000-000000000001', '2026-11-29T11:30:00.0000000Z', 1001, 'bloqueado', 'Limite de crédito excedido', '250.00');
                INSERT INTO pedidos_locais (id, numero_local, situacao, criado_em, atualizado_em, fechado_em, chave_idempotencia, recusa_codigo, recusa_mensagem)
                VALUES ('{recusado}', 2, 'recusado', '2026-11-29T10:00:00.0000000Z', '2026-11-29T12:00:00.0000000Z', '2026-11-29T11:00:00.0000000Z', 'a3a3a3a3-0000-4000-8000-000000000002', 'cliente_inativo', 'Cliente inativo.');
                INSERT INTO pedidos_locais (id, numero_local, situacao, criado_em, atualizado_em) VALUES ('{rascunho}', 3, 'rascunho', '2026-11-29T10:00:00.0000000Z', '2026-11-29T10:00:00.0000000Z');
                """;
            comando.ExecuteNonQuery();
        }

        Assert.Equal(4, daA3.VersaoDoEsquema());
        Assert.DoesNotContain("servidor_status_visto", Colunas(daA3));

        var atual = new BancoLocal(pasta.Caminho);
        atual.Abrir();

        Assert.Equal(6, atual.VersaoDoEsquema());
        var colunas = Colunas(atual);
        Assert.All(ColunasNovas, coluna => Assert.Contains(coluna, colunas));
        Assert.Equal(3L, Valor(atual, "SELECT COUNT(*) FROM pedidos_locais;"));
        Assert.Equal("enviado", Valor(atual, $"SELECT situacao FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Equal(1001L, Valor(atual, $"SELECT servidor_pedido_id FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Equal("bloqueado", Valor(atual, $"SELECT servidor_status FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Equal("Limite de crédito excedido", Valor(atual, $"SELECT servidor_motivo_bloqueio FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Equal("250.00", Valor(atual, $"SELECT servidor_total FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Equal("cliente_inativo", Valor(atual, $"SELECT recusa_codigo FROM pedidos_locais WHERE id = '{recusado}';"));
        Assert.Equal("a3a3a3a3-0000-4000-8000-000000000001", Valor(atual, $"SELECT chave_idempotencia FROM pedidos_locais WHERE id = '{enviado}';"));

        // Valores padrão: nada "não visto", nada "não encontrado", nenhuma consulta feita ainda.
        Assert.Equal(1L, Valor(atual, $"SELECT servidor_status_visto FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Equal(0L, Valor(atual, $"SELECT servidor_nao_encontrado FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Null(Valor(atual, $"SELECT servidor_status_anterior FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Null(Valor(atual, $"SELECT servidor_status_mudou_em FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Null(Valor(atual, $"SELECT servidor_status_atualizado_em FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Equal(0L, Valor(atual, "SELECT COUNT(*) FROM pedidos_locais WHERE servidor_status_visto = 0 OR servidor_nao_encontrado = 1;"));
        Assert.Equal(6L, Valor(atual, "SELECT COUNT(*) FROM esquema_versao;"));
        Assert.Equal(BancoLocalTestes.TabelasDoApp, BancoLocalTestesAcesso.Tabelas(atual));
    }

    [Fact]
    public void Migracao_5_e_aplicada_uma_vez_so_e_abrir_de_novo_preserva_o_acompanhamento()
    {
        using var pasta = new PastaTemporaria();
        var daA3 = new BancoLocal(pasta.Caminho, [.. Migracoes.Todas.Take(4)]);
        daA3.Abrir();
        var enviado = Guid.NewGuid();
        using (var conexao = daA3.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText = $"INSERT INTO pedidos_locais (id, numero_local, situacao, criado_em, atualizado_em, servidor_pedido_id, servidor_status) VALUES ('{enviado}', 1, 'enviado', '2026-11-29T10:00:00.0000000Z', '2026-11-29T10:00:00.0000000Z', 1001, 'bloqueado');";
            comando.ExecuteNonQuery();
        }

        var primeira = new BancoLocal(pasta.Caminho);
        primeira.Abrir();
        using (var conexao = primeira.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText = $"UPDATE pedidos_locais SET servidor_status = 'montado', servidor_status_anterior = 'bloqueado', servidor_status_visto = 0 WHERE id = '{enviado}';";
            comando.ExecuteNonQuery();
        }

        var segunda = new BancoLocal(pasta.Caminho);
        segunda.Abrir();

        Assert.Equal(6, segunda.VersaoDoEsquema());
        Assert.Equal(6L, Valor(segunda, "SELECT COUNT(*) FROM esquema_versao;"));
        Assert.Equal("montado", Valor(segunda, $"SELECT servidor_status FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Equal("bloqueado", Valor(segunda, $"SELECT servidor_status_anterior FROM pedidos_locais WHERE id = '{enviado}';"));
        Assert.Equal(0L, Valor(segunda, $"SELECT servidor_status_visto FROM pedidos_locais WHERE id = '{enviado}';"));
    }

    [Fact]
    public async Task Sair_da_conta_apaga_o_acompanhamento_junto_com_os_pedidos()
    {
        using var ambiente = await AmbienteDeAcompanhamento.CriarAsync();
        var pedido = await ambiente.EnviarAsync(StatusDoServidor.Bloqueado, "Limite");
        ambiente.Servidor.MudarStatus(pedido.Id, StatusDoServidor.Montado);
        await ambiente.AtualizarAsync();
        Assert.False(ambiente.EstadoDe(pedido.Id).ServidorStatusVisto);
        Assert.Single(ambiente.Acompanhamento.Pedidos.Acompanhamento.ListarMudancasNaoVistas());
        ambiente.Envio.Nucleo.Manipulador.Responder("POST", "/api/mobile/v1/logout", System.Net.HttpStatusCode.NoContent, string.Empty);
        await ambiente.Agendamento.PararAsync();
        await ambiente.Envio.Agendamento.PararAsync();

        await ambiente.Envio.Nucleo.Sessao.SairAsync();

        Assert.Null(ambiente.Envio.Nucleo.Sessao.SessaoAtual);
        Assert.Equal(0L, Valor(ambiente.Envio.Nucleo.Banco, "SELECT COUNT(*) FROM pedidos_locais;"));
        Assert.Empty(ambiente.Acompanhamento.Pedidos.Acompanhamento.ListarMudancasNaoVistas());
        Assert.Equal(0, ambiente.Acompanhamento.Pedidos.Acompanhamento.ContarAguardandoLiberacao());
        Assert.False(ambiente.Acompanhador.SemPermissaoParaConsultar);
    }
}
