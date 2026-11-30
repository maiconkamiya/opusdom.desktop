using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Dados;
using Opusdom.Desktop.Core.Pedidos;

using Xunit;
using Xunit.Abstractions;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>
/// O teste de volume do módulo de pedidos: 5.000 pedidos de 10 itens no banco local, com a listagem, a busca e o salvamento de um pedido de 100 itens
/// medidos em milissegundos (saída do teste: <c>dotnet test --logger "console;verbosity=detailed"</c>). A meta é abaixo de 100 ms por operação; o
/// limite que derruba o teste é mais folgado (500 ms) para não falhar em máquina carregada. Os pedidos são gravados direto por SQL, numa transação só,
/// só para montar o volume; as operações medidas passam pelo <see cref="RepositorioDePedidos"/>.
/// </summary>
public sealed class VolumeDePedidosTestes(ITestOutputHelper saida)
{
    private const int QuantidadeDePedidos = 5_000;
    private const int ItensPorPedido = 10;

    private static void Semear(BancoLocal banco, DateTimeOffset base_)
    {
        using var conexao = banco.CriarConexao();
        using var transacao = conexao.BeginTransaction();
        using var pedido = conexao.CreateCommand();
        pedido.Transaction = transacao;
        pedido.CommandText =
            """
            INSERT INTO pedidos_locais (id, numero_local, situacao, orcamento, empresa_id, cliente_id, regiao_id, tipo_cobranca_id, plano_pagamento_id,
                                        frete, desconto, criado_em, atualizado_em, fechado_em)
            VALUES ($id, $numero, $situacao, 0, 1, $cliente, 1, 1, 1, '5.00', '0', $quando, $quando, $fechado);
            """;
        var id = pedido.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Text);
        var numero = pedido.Parameters.Add("$numero", Microsoft.Data.Sqlite.SqliteType.Integer);
        var situacao = pedido.Parameters.Add("$situacao", Microsoft.Data.Sqlite.SqliteType.Text);
        var cliente = pedido.Parameters.Add("$cliente", Microsoft.Data.Sqlite.SqliteType.Integer);
        var quando = pedido.Parameters.Add("$quando", Microsoft.Data.Sqlite.SqliteType.Text);
        var fechado = pedido.Parameters.Add("$fechado", Microsoft.Data.Sqlite.SqliteType.Text);

        using var item = conexao.CreateCommand();
        item.Transaction = transacao;
        item.CommandText =
            """
            INSERT INTO pedido_itens_locais (pedido_id, ordem, produto_id, descricao, unidade_medida, quantidade, preco_unitario, desconto)
            VALUES ($pedido, $ordem, $produto, 'Café Torrado 500 g', 'UN', '2.5000', '100.0000', '1.50');
            """;
        var itemPedido = item.Parameters.Add("$pedido", Microsoft.Data.Sqlite.SqliteType.Text);
        var itemOrdem = item.Parameters.Add("$ordem", Microsoft.Data.Sqlite.SqliteType.Integer);
        var itemProduto = item.Parameters.Add("$produto", Microsoft.Data.Sqlite.SqliteType.Integer);

        for (var indice = 1; indice <= QuantidadeDePedidos; indice++)
        {
            var identificador = Guid.NewGuid().ToString("D");
            var instante = base_.AddSeconds(indice).UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
            id.Value = identificador;
            numero.Value = indice;
            situacao.Value = indice % 4 == 0 ? SituacaoDoPedido.Fechado : SituacaoDoPedido.Rascunho;
            cliente.Value = 6 + (indice % 1000);
            quando.Value = instante;
            fechado.Value = indice % 4 == 0 ? instante : DBNull.Value;
            pedido.ExecuteNonQuery();

            itemPedido.Value = identificador;
            for (var ordem = 0; ordem < ItensPorPedido; ordem++)
            {
                itemOrdem.Value = ordem;
                itemProduto.Value = 1 + (ordem % 4);
                item.ExecuteNonQuery();
            }
        }

        transacao.Commit();
    }

    private double Medir(string rotulo, Action acao)
    {
        acao();
        var cronometro = Stopwatch.StartNew();
        acao();
        cronometro.Stop();
        saida.WriteLine($"{rotulo}: {cronometro.Elapsed.TotalMilliseconds:0.0} ms");
        Assert.True(cronometro.ElapsedMilliseconds < 500, $"{rotulo} levou {cronometro.ElapsedMilliseconds} ms (limite 500 ms, meta 100 ms).");

        return cronometro.Elapsed.TotalMilliseconds;
    }

    [Fact]
    public async Task Cinco_mil_pedidos_de_dez_itens_listam_buscam_e_salvam_um_pedido_de_cem_itens_rapido()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync(baixarCadastros: false);
        Cenario.Clientes(ambiente.Cadastros.Servidor, 6, 1005);
        await ambiente.Cadastros.Sincronizador.SincronizarAsync();
        var cronometroDaCarga = Stopwatch.StartNew();
        Semear(ambiente.Cadastros.Nucleo.Banco, new DateTimeOffset(2026, 11, 1, 8, 0, 0, TimeSpan.Zero));
        cronometroDaCarga.Stop();
        saida.WriteLine($"Gravação direta de {QuantidadeDePedidos} pedidos de {ItensPorPedido} itens (montagem do volume): {cronometroDaCarga.ElapsedMilliseconds} ms");

        var repositorio = ambiente.Repositorio;
        Assert.Equal(QuantidadeDePedidos, repositorio.Contar());

        Medir("Listar a primeira página (50 de 5.000, com total estimado de cada pedido)", () => Assert.Equal(50, repositorio.Listar(null, null, 50, 0).Count));
        Medir("Listar uma página do meio (50 a partir do 2.500º)", () => Assert.Equal(50, repositorio.Listar(null, null, 50, 2_500).Count));
        Medir("Listar uma página de 200 (a página da tela)", () => Assert.Equal(200, repositorio.Listar(null, null, 200, 0).Count));
        Medir("Listar só os fechados (1.250)", () => Assert.Equal(50, repositorio.Listar(SituacaoDoPedido.Fechado, null, 50, 0).Count));
        Medir("Contar os fechados", () => Assert.Equal(1_250, repositorio.Contar(SituacaoDoPedido.Fechado)));
        Medir("Buscar pelo nome do cliente: \"cliente 0500\"", () => Assert.NotEmpty(repositorio.Listar(null, "cliente 0500", 50, 0)));
        Medir("Buscar pelo nome do cliente: \"cliente\" (casa tudo)", () => Assert.Equal(50, repositorio.Listar(null, "cliente", 50, 0).Count));
        Medir("Buscar pelo número local: \"4321\"", () => Assert.Contains(repositorio.Listar(null, "4321", 50, 0), resumo => resumo.NumeroLocal == 4321));
        Medir("Buscar sem resultado: \"zzzz\"", () => Assert.Empty(repositorio.Listar(null, "zzzz", 50, 0)));
        Medir("Contar a busca \"cliente 05\"", () => Assert.True(repositorio.Contar(null, "cliente 05") > 0));
        Medir("Contar os não enviados", () => Assert.Equal(QuantidadeDePedidos, repositorio.ContarNaoEnviados()));

        var cemItens = ambiente.PedidoValido() with { Itens = [.. Enumerable.Range(0, 100).Select(indice => AmbienteDePedidos.Cafe(1m + (indice % 3), 100m + indice, 0.5m))] };
        Medir("Salvar um pedido novo de 100 itens", () => repositorio.Salvar(cemItens with { Id = Guid.NewGuid() }));
        var gravado = repositorio.Salvar(cemItens);
        Medir("Salvar de novo (substitui os 100 itens)", () => repositorio.Salvar(gravado with { Observacao = "mudou" }));
        Medir("Obter o pedido de 100 itens", () => Assert.Equal(100, repositorio.Obter(gravado.Id)!.Itens.Count));
        Medir("Validar o pedido de 100 itens (cadastros e preços locais)", () => Assert.Empty(ambiente.Validador.Validar(gravado)));

        var paraFechar = repositorio.Salvar(cemItens with { Id = Guid.NewGuid() });
        var cronometro = Stopwatch.StartNew();
        var fechamento = repositorio.Fechar(paraFechar.Id);
        cronometro.Stop();
        Assert.True(fechamento.Fechado, fechamento.TextoDosProblemas);
        saida.WriteLine($"Fechar o pedido de 100 itens (valida cadastros e preços e grava): {cronometro.Elapsed.TotalMilliseconds:0.0} ms");
        Assert.True(cronometro.ElapsedMilliseconds < 500, $"Fechar levou {cronometro.ElapsedMilliseconds} ms (limite 500 ms, meta 100 ms).");

        var paraExcluir = repositorio.Salvar(cemItens with { Id = Guid.NewGuid() });
        cronometro.Restart();
        Assert.True(repositorio.Excluir(paraExcluir.Id));
        cronometro.Stop();
        saida.WriteLine($"Excluir o pedido de 100 itens (cascata): {cronometro.Elapsed.TotalMilliseconds:0.0} ms");
        Assert.True(cronometro.ElapsedMilliseconds < 500, $"Excluir levou {cronometro.ElapsedMilliseconds} ms (limite 500 ms, meta 100 ms).");
    }
}
