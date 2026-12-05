using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Dados;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>A migração 8 (A17: descrição, foto e seção do produto), a sincronização dos três campos novos e a consulta do estoque online.</summary>
public sealed class FotosDosProdutosNoBancoTestes
{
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

    /// <summary>Um banco da A16 (migrações 1 a 7) com produtos já baixados e os cursores de produtos e de clientes preenchidos.</summary>
    private static BancoLocal BancoDaA16(PastaTemporaria pasta)
    {
        var daA16 = new BancoLocal(pasta.Caminho, [.. Migracoes.Todas.Take(7)]);
        daA16.Abrir();
        Executar(
            daA16,
            """
            INSERT INTO produtos (id, sku, nome, ean, unidade_medida, busca, ativo) VALUES
                (1, 'CAF-500', 'Café Torrado 500 g', '7891000100103', 'UN', 'cafe torrado 500 g', 1),
                (2, 'ACU-1KG', 'Açúcar Cristal 1 kg', '7891000200202', 'UN', 'acucar cristal 1 kg', 1);
            INSERT INTO sincronizacao_entidade (entidade, marca_local, ultima_sincronizacao_em, total_servidor, situacao) VALUES
                ('produtos', '2026-11-30T10:00:00.0000000Z', '2026-11-30T11:00:00.0000000Z', 2, 'ok'),
                ('clientes', '2026-11-30T10:00:00.0000000Z', '2026-11-30T11:00:00.0000000Z', 1, 'ok');
            """);

        return daA16;
    }

    [Fact]
    public void Migracao_8_a_partir_de_um_banco_da_A16_cria_as_colunas_preserva_os_produtos_e_zera_so_o_cursor_de_produtos()
    {
        using var pasta = new PastaTemporaria();
        var daA16 = BancoDaA16(pasta);
        Assert.Equal(7, daA16.VersaoDoEsquema());
        Assert.DoesNotContain("imagem_url", Colunas(daA16, "produtos"));

        var atual = new BancoLocal(pasta.Caminho);
        atual.Abrir();

        Assert.Equal(8, atual.VersaoDoEsquema());
        var colunas = Colunas(atual, "produtos");
        Assert.Contains("descricao", colunas);
        Assert.Contains("imagem_url", colunas);
        Assert.Contains("secao_nome", colunas);

        // Os produtos que já estavam no banco seguem intactos, com os campos novos vazios.
        Assert.Equal(2L, Valor(atual, "SELECT COUNT(*) FROM produtos;"));
        Assert.Equal("Café Torrado 500 g", Valor(atual, "SELECT nome FROM produtos WHERE id = 1;"));
        Assert.Equal("7891000200202", Valor(atual, "SELECT ean FROM produtos WHERE id = 2;"));
        Assert.Equal(0L, Valor(atual, "SELECT COUNT(*) FROM produtos WHERE descricao IS NOT NULL OR imagem_url IS NOT NULL OR secao_nome IS NOT NULL;"));

        // O cursor de produtos volta ao início para baixar de novo os três campos; o de clientes não muda.
        Assert.Null(Valor(atual, "SELECT marca_local FROM sincronizacao_entidade WHERE entidade = 'produtos';"));
        Assert.Equal("nunca", Valor(atual, "SELECT situacao FROM sincronizacao_entidade WHERE entidade = 'produtos';"));
        Assert.Equal("2026-11-30T10:00:00.0000000Z", Valor(atual, "SELECT marca_local FROM sincronizacao_entidade WHERE entidade = 'clientes';"));
        Assert.Equal("ok", Valor(atual, "SELECT situacao FROM sincronizacao_entidade WHERE entidade = 'clientes';"));
    }

    [Fact]
    public void Migracao_8_e_aplicada_uma_vez_so_e_abrir_de_novo_preserva_o_cursor_novo_e_os_campos_baixados()
    {
        using var pasta = new PastaTemporaria();
        BancoDaA16(pasta);
        var primeira = new BancoLocal(pasta.Caminho);
        primeira.Abrir();
        Executar(primeira, "UPDATE produtos SET imagem_url = 'https://cdn.demonstracao.test/cafe.jpg', descricao = 'Moído na hora.' WHERE id = 1;");
        Executar(primeira, "UPDATE sincronizacao_entidade SET marca_local = '2026-12-05T10:00:00.0000000Z', situacao = 'ok' WHERE entidade = 'produtos';");

        var segunda = new BancoLocal(pasta.Caminho);
        segunda.Abrir();

        Assert.Equal(8, segunda.VersaoDoEsquema());
        Assert.Equal(8L, Valor(segunda, "SELECT COUNT(*) FROM esquema_versao;"));
        Assert.Equal("https://cdn.demonstracao.test/cafe.jpg", Valor(segunda, "SELECT imagem_url FROM produtos WHERE id = 1;"));
        Assert.Equal("2026-12-05T10:00:00.0000000Z", Valor(segunda, "SELECT marca_local FROM sincronizacao_entidade WHERE entidade = 'produtos';"));
        Assert.Equal("ok", Valor(segunda, "SELECT situacao FROM sincronizacao_entidade WHERE entidade = 'produtos';"));
    }

    [Fact]
    public async Task A_sincronizacao_grava_descricao_foto_e_secao_quando_o_servidor_manda()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        ambiente.Servidor.Adicionar(
            Entidades.Produtos,
            5,
            Cenario.Base.AddMinutes(50),
            new
            {
                sku = "CAF-250",
                nome = "Café Torrado 250 g",
                ean = "7891000500505",
                unidade_medida = "UN",
                descricao = "Café torrado e moído.\nEmbalagem a vácuo.",
                imagem_url = "https://cdn.demonstracao.test/fotos/cafe-250.jpg",
                secao_nome = "Mercearia",
            });

        await ambiente.Sincronizador.SincronizarAsync();

        var produto = ambiente.Catalogo.ObterProduto(5);
        Assert.NotNull(produto);
        Assert.Equal("Café torrado e moído.\nEmbalagem a vácuo.", produto.Descricao);
        Assert.Equal("https://cdn.demonstracao.test/fotos/cafe-250.jpg", produto.ImagemUrl);
        Assert.Equal("Mercearia", produto.SecaoNome);
        Assert.Equal("Mercearia", ambiente.Catalogo.BuscarProdutos("250").Single().SecaoNome);
    }

    [Fact]
    public async Task A_sincronizacao_de_um_servidor_que_ainda_nao_manda_os_campos_grava_nulos_sem_erro()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.Concluida, resultado.Desfecho);
        var produto = ambiente.Catalogo.ObterProduto(1);
        Assert.NotNull(produto);
        Assert.Equal("Café Torrado 500 g", produto.Nome);
        Assert.Null(produto.Descricao);
        Assert.Null(produto.ImagemUrl);
        Assert.Null(produto.SecaoNome);
    }

    [Fact]
    public async Task O_estoque_vem_do_endpoint_do_produto_com_a_empresa_na_consulta()
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/produtos/1", HttpStatusCode.OK, """{"data":{"id":1,"estoque":{"disponivel":12.5}}}""");
        var consulta = new ConsultaDeEstoqueDoProduto(ambiente.Api);

        var disponivel = await consulta.ConsultarAsync(1, 2);

        Assert.Equal(12.5m, disponivel);
        var requisicao = Assert.Single(ambiente.Manipulador.Requisicoes);
        Assert.Contains("empresa_id=2", requisicao.Consulta, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, """{"message":"Sem permissão."}""")]
    [InlineData(HttpStatusCode.NotFound, """{"message":"Não encontrado."}""")]
    [InlineData(HttpStatusCode.InternalServerError, "erro")]
    [InlineData(HttpStatusCode.OK, "isto não é json")]
    [InlineData(HttpStatusCode.OK, """{"data":{"id":1}}""")]
    public async Task Sem_permissao_sem_produto_com_erro_ou_sem_estoque_na_resposta_o_estoque_e_nulo(HttpStatusCode status, string corpo)
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.Responder("GET", "/api/mobile/v1/produtos/1", status, corpo);
        var consulta = new ConsultaDeEstoqueDoProduto(ambiente.Api);

        Assert.Null(await consulta.ConsultarAsync(1, 2));
    }

    [Fact]
    public async Task Sem_rede_o_estoque_e_nulo_e_nunca_lanca()
    {
        using var ambiente = new Ambiente();
        ambiente.Manipulador.SemRede = true;
        var consulta = new ConsultaDeEstoqueDoProduto(ambiente.Api);

        Assert.Null(await consulta.ConsultarAsync(1, 2));
    }
}
