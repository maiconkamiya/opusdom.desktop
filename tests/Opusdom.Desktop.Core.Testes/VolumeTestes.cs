using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;

using Xunit;
using Xunit.Abstractions;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>
/// O teste de volume: 20.000 clientes e 20.000 produtos baixados do servidor falso e consultados no banco local. Os milissegundos vão para a saída do
/// teste (<c>dotnet test --logger "console;verbosity=detailed"</c>). A meta é busca abaixo de 100 ms; o limite que derruba o teste é mais folgado
/// (500 ms) para não falhar em máquina carregada.
/// </summary>
public sealed class VolumeTestes(ITestOutputHelper saida)
{
    private const int Quantidade = 20_000;

    private static readonly string[] Nomes = ["Ana", "Bruno", "Carla", "Daniel", "Elisa", "Fabio", "Gabriela", "Hugo", "Isabela", "João", "Karina", "Lucas", "Marina", "Nelson", "Olívia", "Paulo", "Quitéria", "Rafael", "Sandra", "Tiago"];

    private static readonly string[] Sobrenomes = ["Silva", "Souza", "Ferreira", "Lima", "Santos", "Oliveira", "Costa", "Pereira", "Rodrigues", "Almeida", "Nascimento", "Araújo", "Barbosa", "Cardoso", "Dias"];

    private static readonly string[] Itens = ["Café", "Açúcar", "Arroz", "Feijão", "Farinha", "Macarrão", "Óleo", "Sal", "Leite", "Biscoito"];

    private static readonly string[] Tamanhos = ["500 g", "1 kg", "2 kg", "5 kg", "1 L"];

    [Fact]
    public async Task Vinte_mil_clientes_e_vinte_mil_produtos_carregam_e_a_busca_responde_rapido()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync(cenarioPadrao: false);
        var servidor = ambiente.Servidor;
        servidor.Adicionar(Entidades.Empresas, 1, Cenario.Base, new { razao_social = "Loja Demonstração Matriz Ltda", nome_fantasia = "Loja Demonstração Matriz", cnpj = "11444777000161", uf = "AM" });
        servidor.Adicionar(Entidades.Regioes, 1, Cenario.Base, new { nome = "Capital", acres_desc = "0.00" });
        for (var numero = 1; numero <= Quantidade; numero++)
        {
            var nome = $"{Nomes[numero % Nomes.Length]} {Sobrenomes[(numero / Nomes.Length) % Sobrenomes.Length]} {numero:00000}";
            servidor.Adicionar(
                Entidades.Clientes,
                numero,
                Cenario.Base.AddSeconds(numero),
                new
                {
                    tipo = "F",
                    cpf_cnpj = (10_000_000_000L + (numero * 7919L)).ToString(CultureInfo.InvariantCulture),
                    nome,
                    nome_fantasia = numero % 5 == 0 ? $"Loja {Sobrenomes[numero % Sobrenomes.Length]}" : null,
                    regiao_id = 1,
                    enderecos = new object[] { new { id = 1_000_000 + numero, apelido = "Principal", logradouro = "Rua Teste", numero = "1", bairro = "Centro", cidade = "Manaus", uf = "AM", cep = "69000000" } },
                });
            servidor.Adicionar(
                Entidades.Produtos,
                numero,
                Cenario.Base.AddSeconds(numero),
                new
                {
                    sku = $"SKU-{numero:000000}",
                    nome = $"{Itens[numero % Itens.Length]} {Tamanhos[(numero / Itens.Length) % Tamanhos.Length]} lote {numero:00000}",
                    ean = (7_891_000_000_000L + numero).ToString(CultureInfo.InvariantCulture),
                    unidade_medida = "UN",
                });
        }

        var cronometro = Stopwatch.StartNew();
        var resultado = await ambiente.Sincronizador.SincronizarAsync();
        cronometro.Stop();
        var cargaMs = cronometro.ElapsedMilliseconds;

        Assert.Equal(DesfechoDaSincronizacao.Concluida, resultado.Desfecho);
        Assert.Equal(Quantidade, ambiente.Catalogo.ContarClientes(null));
        Assert.Equal(Quantidade, ambiente.Catalogo.ContarProdutos(null));
        saida.WriteLine($"Carga inicial de {Quantidade} clientes e {Quantidade} produtos: {cargaMs} ms");

        // Esquenta o banco (cache de páginas e comandos) e mede cada busca como a tela as faz: uma página de 200 e a contagem.
        _ = ambiente.Catalogo.BuscarClientes("silva");
        _ = ambiente.Catalogo.BuscarProdutos("cafe");
        var buscas = new (string Rotulo, Func<object> Executar)[]
        {
            ("clientes: \"joão silva\" (duas palavras)", () => ambiente.Catalogo.BuscarClientes("joão silva", null, 200, 0)),
            ("clientes: \"silva\" (muitos resultados)", () => ambiente.Catalogo.BuscarClientes("silva", null, 200, 0)),
            ("clientes: \"09999\" (número do nome)", () => ambiente.Catalogo.BuscarClientes("09999", null, 200, 0)),
            ("clientes: documento parcial \"7919\"", () => ambiente.Catalogo.BuscarClientes("7919", null, 200, 0)),
            ("clientes: sem texto (lista toda, primeira página)", () => ambiente.Catalogo.BuscarClientes(null, null, 200, 0)),
            ("clientes: contagem de \"silva\"", () => ambiente.Catalogo.ContarClientes("silva")),
            ("clientes: sem resultado \"zzzz\"", () => ambiente.Catalogo.BuscarClientes("zzzz", null, 200, 0)),
            ("produtos: \"cafe 500\"", () => ambiente.Catalogo.BuscarProdutos("cafe 500", 200, 0)),
            ("produtos: EAN parcial \"78910000123\"", () => ambiente.Catalogo.BuscarProdutos("78910000123", 200, 0)),
            ("produtos: sem texto (primeira página)", () => ambiente.Catalogo.BuscarProdutos(null, 200, 0)),
            ("produtos: sem resultado \"zzzz\"", () => ambiente.Catalogo.BuscarProdutos("zzzz", 200, 0)),
        };

        foreach (var (rotulo, executar) in buscas)
        {
            _ = executar();
            var medida = Stopwatch.StartNew();
            _ = executar();
            medida.Stop();
            saida.WriteLine($"Busca em {Quantidade} registros, {rotulo}: {medida.Elapsed.TotalMilliseconds:0.0} ms");
            Assert.True(medida.ElapsedMilliseconds < 500, $"A busca {rotulo} levou {medida.ElapsedMilliseconds} ms (limite 500 ms, meta 100 ms).");
        }

        Assert.Contains(ambiente.Catalogo.BuscarClientes("09999"), c => c.Nome.EndsWith("09999", StringComparison.Ordinal));
    }
}
