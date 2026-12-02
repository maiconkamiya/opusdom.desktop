using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Pedidos;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>
/// O Core simulado com os cadastros do cenário padrão ("Loja Demonstração") já baixados e o módulo de pedidos ligado, com o relógio dos testes.
/// Ids do cenário: empresas 1 (Matriz) e 2 (Filial); regiões 1 Capital (0%), 2 Interior (+10%) e 3 Litoral (-5%); planos 1 "À vista" e 2 "30 e 60 dias";
/// tipos 1 "Dinheiro" (todas as empresas, plano 1) e 2 "Boleto" (só a empresa 1, planos 1 e 2); clientes 1 a 5; produtos 1 a 4.
/// </summary>
internal sealed class AmbienteDePedidos : IDisposable
{
    private AmbienteDePedidos(AmbienteDeCadastros cadastros)
    {
        Cadastros = cadastros;
        Pedidos = new PedidosLocais(cadastros.Nucleo.Banco, cadastros.Catalogo, cadastros.Precos, cadastros.Nucleo.Relogio);
    }

    public AmbienteDeCadastros Cadastros { get; }

    public PedidosLocais Pedidos { get; }

    public RepositorioDePedidos Repositorio => Pedidos.Repositorio;

    public ValidadorDoPedido Validador => Pedidos.Validador;

    public RelogioFalso Relogio => Cadastros.Nucleo.Relogio;

    /// <summary>O dia de hoje no relógio dos testes (no fuso do computador).</summary>
    public DateOnly Hoje => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Relogio.GetUtcNow(), Relogio.LocalTimeZone).DateTime);

    public static async Task<AmbienteDePedidos> CriarAsync(bool baixarCadastros = true, bool comPermissaoDeClientes = false)
    {
        var cadastros = await AmbienteDeCadastros.CriarAsync(comPermissaoDeClientes: comPermissaoDeClientes);
        if (baixarCadastros)
        {
            await cadastros.Sincronizador.SincronizarAsync();
        }

        return new AmbienteDePedidos(cadastros);
    }

    /// <summary>Um item do produto 1 (Café Torrado 500 g) pelo preço da empresa 1 na região 1 (100,0000; mínimo 80,0000).</summary>
    public static ItemDoPedidoLocal Cafe(decimal quantidade = 2m, decimal preco = 100m, decimal desconto = 0m) =>
        new(1, "Café Torrado 500 g", "UN", quantidade, preco, desconto);

    /// <summary>
    /// Um rascunho que passa em todas as regras: cliente 1 (Mercearia Boa Vista), empresa 1, região 1, tipo Boleto, plano "30 e 60 dias", o primeiro
    /// endereço do cliente e dois cafés a 100,0000.
    /// </summary>
    public PedidoLocal PedidoValido() =>
        Repositorio.Criar() with
        {
            EmpresaId = 1,
            ClienteId = 1,
            RegiaoId = 1,
            TipoCobrancaId = 2,
            PlanoPagamentoId = 2,
            ClienteEnderecoId = 101,
            Itens = [Cafe()],
        };

    /// <summary>Executa um SQL de teste (por exemplo, inativar um cadastro direto no banco local).</summary>
    public void ExecutarSql(string sql)
    {
        using var conexao = Cadastros.Nucleo.Banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = sql;
        comando.ExecuteNonQuery();
    }

    /// <summary>Executa uma consulta de teste e devolve o primeiro valor como número (0 se não há linha ou o valor é nulo).</summary>
    public long Escalar(string sql)
    {
        using var conexao = Cadastros.Nucleo.Banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = sql;

        var valor = comando.ExecuteScalar();

        return valor is null or DBNull ? 0 : Convert.ToInt64(valor, CultureInfo.InvariantCulture);
    }

    /// <summary>Os problemas do pedido como "Campo: texto", para comparar de forma legível.</summary>
    public static List<string> Campos(IEnumerable<ProblemaDoPedido> problemas) => [.. problemas.Select(problema => problema.Campo)];

    public static string Texto(decimal valor) => valor.ToString(CultureInfo.InvariantCulture);

    public void Dispose() => Cadastros.Dispose();
}
