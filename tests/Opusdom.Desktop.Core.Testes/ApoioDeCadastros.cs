using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Conexao;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>Os dados fictícios ("Loja Demonstração") que os testes e as capturas de tela usam, com a data de atualização controlada.</summary>
internal static class Cenario
{
    /// <summary>O instante em que o servidor falso "gravou" os itens do cenário padrão (duas horas antes do relógio dos testes).</summary>
    public static readonly DateTimeOffset Base = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Semeia 2 empresas, 3 regiões (acréscimos 0, 10 e -5), 2 planos, 2 tipos de cobrança, 5 clientes, 4 produtos e 8 linhas de preço.
    /// Cada item recebe <c>Base + 10 n minutos</c>, então a maior versão de cada entidade é conhecida e só o último item cai na sobreposição de 5 minutos do delta.
    /// </summary>
    public static void Padrao(ServidorFalso servidor)
    {
        servidor.Adicionar(Entidades.Empresas, 1, Base.AddMinutes(10), new { razao_social = "Loja Demonstração Matriz Ltda", nome_fantasia = "Loja Demonstração Matriz", cnpj = "11444777000161", uf = "AM" });
        servidor.Adicionar(Entidades.Empresas, 2, Base.AddMinutes(20), new { razao_social = "Loja Demonstração Filial Ltda", nome_fantasia = "Loja Demonstração Filial", cnpj = "11444777000242", uf = "AM" });

        servidor.Adicionar(Entidades.Regioes, 1, Base.AddMinutes(10), new { nome = "Capital", acres_desc = "0.00" });
        servidor.Adicionar(Entidades.Regioes, 2, Base.AddMinutes(20), new { nome = "Interior", acres_desc = "10.00" });
        servidor.Adicionar(Entidades.Regioes, 3, Base.AddMinutes(30), new { nome = "Litoral", acres_desc = "-5.00" });

        servidor.Adicionar(Entidades.PlanosPagamento, 1, Base.AddMinutes(10), new { nome = "À vista", num_parcelas = 1, primeiro_vencimento_dias = 0, intervalo_dias = 0 });
        servidor.Adicionar(Entidades.PlanosPagamento, 2, Base.AddMinutes(20), new { nome = "30 e 60 dias", num_parcelas = 2, primeiro_vencimento_dias = 30, intervalo_dias = 30 });

        servidor.Adicionar(Entidades.TiposCobranca, 1, Base.AddMinutes(10), new { nome = "Dinheiro", empresa_ids = Array.Empty<long>(), plano_ids = new long[] { 1 } });
        servidor.Adicionar(Entidades.TiposCobranca, 2, Base.AddMinutes(20), new { nome = "Boleto", empresa_ids = new long[] { 1 }, plano_ids = new long[] { 1, 2 } });

        servidor.Adicionar(
            Entidades.Clientes,
            1,
            Base.AddMinutes(10),
            new
            {
                tipo = "J",
                cpf_cnpj = "11444777000161",
                nome = "Mercearia Boa Vista Ltda",
                nome_fantasia = "Mercearia Boa Vista",
                regiao_id = 1,
                tipo_cobranca_id = 2,
                plano_pagamento_id = 2,
                consumidor_final = false,
                enderecos = new object[]
                {
                    new { id = 101, apelido = "Entrega", logradouro = "Rua das Flores", numero = "120", complemento = (string?)null, bairro = "Centro", cidade = "Manaus", uf = "AM", cep = "69010000" },
                    new { id = 102, apelido = "Cobrança", logradouro = "Avenida Principal", numero = "55", complemento = "Sala 2", bairro = "Adrianópolis", cidade = "Manaus", uf = "AM", cep = "69057000" },
                },
            });
        servidor.Adicionar(
            Entidades.Clientes,
            2,
            Base.AddMinutes(20),
            new
            {
                tipo = "F",
                cpf_cnpj = "52998224725",
                nome = "Ana Paula Ferreira",
                nome_fantasia = (string?)null,
                regiao_id = 2,
                tipo_cobranca_id = 1,
                plano_pagamento_id = 1,
                consumidor_final = true,
                enderecos = new object[]
                {
                    new { id = 103, apelido = "Residência", logradouro = "Rua Boa Esperança", numero = "8", complemento = (string?)null, bairro = "Palmares", cidade = "Parintins", uf = "AM", cep = "69151000" },
                },
            });
        servidor.Adicionar(
            Entidades.Clientes,
            3,
            Base.AddMinutes(30),
            new
            {
                tipo = "F",
                cpf_cnpj = "39053344705",
                nome = "João da Silva Souza",
                nome_fantasia = (string?)null,
                regiao_id = 1,
                tipo_cobranca_id = 1,
                plano_pagamento_id = 1,
                consumidor_final = true,
                enderecos = Array.Empty<object>(),
            });
        servidor.Adicionar(
            Entidades.Clientes,
            4,
            Base.AddMinutes(40),
            new
            {
                tipo = "J",
                cpf_cnpj = "34028316000103",
                nome = "Padaria Estrela do Sul Ltda",
                nome_fantasia = "Padaria Estrela do Sul",
                regiao_id = 3,
                tipo_cobranca_id = 2,
                plano_pagamento_id = 2,
                consumidor_final = false,
                transportadora = false,
                fornecedor = true,
                enderecos = new object[]
                {
                    new { id = 104, apelido = "Loja", logradouro = "Rua do Porto", numero = "300", complemento = (string?)null, bairro = "Beira Mar", cidade = "Itacoatiara", uf = "AM", cep = "69100000" },
                },
            });
        servidor.Adicionar(
            Entidades.Clientes,
            5,
            Base.AddMinutes(50),
            new
            {
                tipo = "J",
                cpf_cnpj = "12.ABC.345/01DE-35",
                nome = "Distribuidora São Jorge Ltda",
                nome_fantasia = "São Jorge Distribuidora",
                regiao_id = 2,
                tipo_cobranca_id = 2,
                plano_pagamento_id = 2,
                consumidor_final = false,
                transportadora = true,
                fornecedor = false,
                enderecos = Array.Empty<object>(),
            });

        servidor.Adicionar(Entidades.Produtos, 1, Base.AddMinutes(10), new { sku = "CAF-500", nome = "Café Torrado 500 g", ean = "7891000100103", unidade_medida = "UN" });
        servidor.Adicionar(Entidades.Produtos, 2, Base.AddMinutes(20), new { sku = "ACU-1KG", nome = "Açúcar Cristal 1 kg", ean = "7891000200202", unidade_medida = "UN" });
        servidor.Adicionar(Entidades.Produtos, 3, Base.AddMinutes(30), new { sku = "ARR-5KG", nome = "Arroz Agulhinha 5 kg", ean = "7891000300301", unidade_medida = "PC" });
        servidor.Adicionar(Entidades.Produtos, 4, Base.AddMinutes(40), new { sku = "FEI-1KG", nome = "Feijão Carioca 1 kg", ean = "7891000400400", unidade_medida = "UN" });

        servidor.Adicionar(Entidades.Precos, 1, Base.AddMinutes(10), new { empresa_id = 1, regiao_id = 1, produto_id = 1, preco_venda = "100.0000", preco_minimo = "80.0000", desconto_max_percentual = "20.00" });
        servidor.Adicionar(Entidades.Precos, 2, Base.AddMinutes(20), new { empresa_id = 1, regiao_id = 2, produto_id = 1, preco_venda = "100.0000", preco_minimo = "80.0000", desconto_max_percentual = (string?)null });
        servidor.Adicionar(Entidades.Precos, 3, Base.AddMinutes(30), new { empresa_id = 1, regiao_id = 3, produto_id = 1, preco_venda = "100.0000", preco_minimo = "80.0000", desconto_max_percentual = (string?)null });
        servidor.Adicionar(Entidades.Precos, 4, Base.AddMinutes(40), new { empresa_id = 2, regiao_id = 1, produto_id = 1, preco_venda = "105.5000", preco_minimo = (string?)null, desconto_max_percentual = (string?)null });
        servidor.Adicionar(Entidades.Precos, 5, Base.AddMinutes(50), new { empresa_id = 1, regiao_id = 1, produto_id = 2, preco_venda = "7.9000", preco_minimo = "7.0000", desconto_max_percentual = (string?)null });
        servidor.Adicionar(Entidades.Precos, 6, Base.AddMinutes(60), new { empresa_id = 1, regiao_id = 1, produto_id = 3, preco_venda = "29.9000", preco_minimo = "26.0000", desconto_max_percentual = (string?)null });
        servidor.Adicionar(Entidades.Precos, 7, Base.AddMinutes(70), new { empresa_id = 1, regiao_id = 2, produto_id = 3, preco_venda = "29.9000", preco_minimo = "26.0000", desconto_max_percentual = (string?)null });
        servidor.Adicionar(Entidades.Precos, 8, Base.AddMinutes(80), new { empresa_id = 1, regiao_id = 1, produto_id = 4, preco_venda = "9.5000", preco_minimo = (string?)null, desconto_max_percentual = (string?)null });
    }

    /// <summary>Acrescenta clientes "Cliente 0001", "Cliente 0002"... (um endereço cada), atualizados uma hora depois da <see cref="Base"/>, um por segundo.</summary>
    public static void Clientes(ServidorFalso servidor, int de, int ate, string prefixo = "Cliente")
    {
        for (var numero = de; numero <= ate; numero++)
        {
            servidor.Adicionar(
                Entidades.Clientes,
                numero,
                Base.AddHours(1).AddSeconds(numero),
                new
                {
                    tipo = "F",
                    cpf_cnpj = numero.ToString("00000000000", System.Globalization.CultureInfo.InvariantCulture),
                    nome = $"{prefixo} {numero:0000}",
                    nome_fantasia = (string?)null,
                    regiao_id = 1,
                    tipo_cobranca_id = 1,
                    plano_pagamento_id = 1,
                    consumidor_final = true,
                    enderecos = new object[]
                    {
                        new { id = 100_000 + numero, apelido = "Principal", logradouro = "Rua Teste", numero = "1", complemento = (string?)null, bairro = "Centro", cidade = "Manaus", uf = "AM", cep = "69000000" },
                    },
                });
        }
    }
}

/// <summary>
/// O Core simulado com os cadastros ligados: servidor de sincronização falso, banco temporário e sessão. Por padrão só o sincronizador e a consulta
/// (sem monitor nem agendador, para o teste controlar tudo); <c>comAgendamento</c> liga o monitor e o agendador, para os gatilhos.
/// </summary>
internal sealed class AmbienteDeCadastros : IDisposable
{
    private AmbienteDeCadastros()
    {
        Servidor.Instalar(Nucleo.Manipulador);
        Clientes = new ServidorDeClientesFalso(Servidor, Nucleo.Relogio);
        Clientes.Instalar(Nucleo.Manipulador);
        Nucleo.ConfigurarLoginNormal();
        Catalogo = new CatalogoLocal(Nucleo.Banco);
        Precos = new PrecoLocal(Nucleo.Banco);
        Status = new StatusDosDados(Nucleo.Banco, Nucleo.Relogio);
        Sincronizador = new SincronizadorDeCadastros(Nucleo.Banco, Nucleo.Api, Nucleo.Sessao, Nucleo.Relogio);
    }

    public Ambiente Nucleo { get; } = new();

    public ServidorFalso Servidor { get; } = new();

    /// <summary>O servidor de clientes (POST e GET de <c>/clientes</c> e <c>/clientes/padroes</c>), espelhado na sincronização.</summary>
    public ServidorDeClientesFalso Clientes { get; private set; } = null!;

    public AgendadorFalso AgendadorDoMonitor { get; } = new();

    public AgendadorFalso AgendadorDoCiclo { get; } = new();

    public NotificadorDeRedeFalso Rede { get; } = new();

    public MonitorDeConexao? Monitor { get; private set; }

    public CadastrosLocais? Cadastros { get; private set; }

    public CatalogoLocal Catalogo { get; }

    public PrecoLocal Precos { get; }

    public StatusDosDados Status { get; }

    public SincronizadorDeCadastros Sincronizador { get; private set; }

    /// <summary>
    /// Cria o ambiente; <paramref name="entrar"/> faz o login da "Ana Souza" (com a permissão de pedidos de venda) <b>antes</b> de ligar o monitor e o
    /// agendador (<paramref name="comAgendamento"/>), como ao abrir o app com a sessão gravada. Sem <paramref name="entrar"/>, o login fica por conta do teste.
    /// </summary>
    public static async Task<AmbienteDeCadastros> CriarAsync(bool entrar = true, bool comAgendamento = false, bool cenarioPadrao = true, bool comPermissaoDeClientes = false)
    {
        var ambiente = new AmbienteDeCadastros();
        if (comPermissaoDeClientes)
        {
            ambiente.Nucleo.ConfigurarLoginNormal(permissaoDeClientes: true);
        }

        if (cenarioPadrao)
        {
            Cenario.Padrao(ambiente.Servidor);
        }

        if (entrar)
        {
            await ambiente.Nucleo.EntrarComoAnaAsync();
        }

        if (comAgendamento)
        {
            // O monitor e o agendador nascem depois do login (como ao abrir o app com sessão gravada): o monitor ainda não sabe da conexão.
            ambiente.Monitor = new MonitorDeConexao(ambiente.Nucleo.Api, ambiente.AgendadorDoMonitor, ambiente.Rede, ambiente.Nucleo.Relogio);
            ambiente.Cadastros = new CadastrosLocais(ambiente.Nucleo.Banco, ambiente.Nucleo.Api, ambiente.Nucleo.Sessao, ambiente.Monitor, ambiente.AgendadorDoCiclo, ambiente.Nucleo.Relogio);
            ambiente.Sincronizador = ambiente.Cadastros.Sincronizador;
        }

        ambiente.Nucleo.Manipulador.Requisicoes.Clear();

        return ambiente;
    }

    /// <summary>Atalho: busca de clientes ativos por texto.</summary>
    public IReadOnlyList<ClienteResumo> BuscarClientesPorTexto(string texto) => Catalogo.BuscarClientes(texto);

    /// <summary>Quantas chamadas de sincronização (manifesto, delta, ids, ?ids=) o servidor recebeu.</summary>
    public List<RequisicaoRegistrada> Chamadas(string? entidade = null)
    {
        lock (Nucleo.Manipulador.Requisicoes)
        {
            return Nucleo.Manipulador.Requisicoes.FindAll(r =>
                r.Caminho.Contains("/sincronizacao/", StringComparison.Ordinal) && (entidade is null || r.Caminho.Contains("/sincronizacao/" + entidade, StringComparison.Ordinal)));
        }
    }

    /// <summary>As chamadas de delta (sem <c>ids</c> na rota) de uma entidade.</summary>
    public List<RequisicaoRegistrada> Deltas(string entidade) =>
        Chamadas(entidade).FindAll(r => r.Caminho.EndsWith("/sincronizacao/" + entidade, StringComparison.Ordinal) && !r.Consulta.Contains("ids=", StringComparison.Ordinal));

    /// <summary>As chamadas à lista de ids (<c>/ids</c>) de uma entidade.</summary>
    public List<RequisicaoRegistrada> ListasDeIds(string entidade) => Chamadas(entidade).FindAll(r => r.Caminho.EndsWith("/ids", StringComparison.Ordinal));

    public void Dispose()
    {
        Cadastros?.Dispose();
        Monitor?.Dispose();
        Nucleo.Dispose();
    }
}
