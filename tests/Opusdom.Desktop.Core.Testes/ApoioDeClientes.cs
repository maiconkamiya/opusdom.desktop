using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>Os clientes novos fictícios dos testes da A7.</summary>
internal static class ClientesDeTeste
{
    /// <summary>CPF válido que não existe no cenário padrão.</summary>
    public const string CpfNovo = "11144477735";

    /// <summary>Outro CPF válido que não existe no cenário padrão.</summary>
    public const string OutroCpf = "12345678909";

    /// <summary>CNPJ válido que não existe no cenário padrão.</summary>
    public const string CnpjNovo = "11222333000181";

    /// <summary>
    /// Pessoa física que passa em todas as regras do formulário: região 1 "Capital", tipo "Dinheiro" (1) e plano "À vista" (1), com endereço principal.
    /// </summary>
    public static ClienteNovo Valido(string documento = CpfNovo, string nome = "Maria das Dores Lima") =>
        new(
            ClienteNovo.TipoPessoaFisica,
            documento,
            nome,
            Telefone: "(92) 99999-0000",
            Cep: "69010-000",
            Logradouro: "Rua das Palmeiras",
            Numero: "10",
            Bairro: "Centro",
            Cidade: "Manaus",
            Uf: "am",
            RegiaoId: 1,
            ConsumidorFinal: true,
            TipoCobrancaId: 1,
            PlanoPagamentoId: 1);

    /// <summary>Pessoa jurídica que passa em todas as regras, sem endereço.</summary>
    public static ClienteNovo ValidoPj(string documento = CnpjNovo, string nome = "Armazém Rio Negro Ltda") =>
        new(ClienteNovo.TipoPessoaJuridica, documento, nome, "Armazém Rio Negro", RegiaoId: 2, TipoCobrancaId: 2, PlanoPagamentoId: 2, Contribuinte: true);
}

/// <summary>Um cliente que o servidor falso conhece (cadastrado pelo app ou já existente).</summary>
internal sealed class ClienteNoServidor
{
    public long Id { get; init; }

    public string Documento { get; init; } = string.Empty;

    public string Nome { get; init; } = string.Empty;

    /// <summary>Se a consulta <c>GET /clientes?busca=</c> o enxerga (um vendedor pode não ver o cliente que já existe).</summary>
    public bool Visivel { get; init; } = true;

    public JsonObject? Corpo { get; init; }
}

/// <summary>
/// O servidor de clientes em memória (<c>POST /api/mobile/v1/clientes</c>, <c>GET /clientes?busca=</c>, <c>GET /clientes/padroes</c>): idempotência por
/// <c>Idempotency-Key</c> (devolve a mesma resposta, 200), 422 com <c>errors.cpf_cnpj</c> quando o documento já existe e respostas injetáveis. O cliente
/// que ele cria também entra na sincronização (<see cref="ServidorFalso"/>), com um endereço, como o delta real o devolveria.
/// </summary>
internal sealed class ServidorDeClientesFalso(ServidorFalso sincronizacao, RelogioFalso relogio)
{
    public const string TextoDoDocumentoRepetido = "Já existe um cadastro com este CPF/CNPJ.";

    private const string Rota = "/api/mobile/v1/clientes";

    private readonly object _trava = new();
    private readonly Queue<AcaoDoServidor> _roteiro = new();
    private readonly Dictionary<string, (int Status, string Json)> _porChave = new(StringComparer.Ordinal);
    private long _proximoId = 7000;

    /// <summary>Os clientes que o servidor tem (os que o teste declarou e os que o app cadastrou).</summary>
    public List<ClienteNoServidor> Clientes { get; } = [];

    /// <summary>Todos os <c>POST /clientes</c> recebidos, na ordem.</summary>
    public List<RequisicaoRegistrada> Recebidas { get; } = [];

    /// <summary>Todos os <c>GET /clientes?busca=</c> recebidos, na ordem.</summary>
    public List<RequisicaoRegistrada> Buscas { get; } = [];

    /// <summary>Quantos <c>GET /clientes/padroes</c> o servidor recebeu.</summary>
    public int ConsultasDePadroes { get; private set; }

    /// <summary>Os padrões que o servidor devolve (região, tipo de cobrança, plano).</summary>
    public (long? Regiao, long? TipoCobranca, long? Plano) Padroes { get; set; } = (null, null, null);

    /// <summary>Se <c>true</c>, <c>GET /clientes/padroes</c> responde 500.</summary>
    public bool FalharOsPadroes { get; set; }

    /// <summary>O que responder a todo <c>POST</c> quando o roteiro está vazio (por padrão, o comportamento normal).</summary>
    public AcaoDoServidor? Padrao { get; set; }

    /// <summary>O que responder a todo <c>GET /clientes?busca=</c> (por padrão, o comportamento normal).</summary>
    public AcaoDoServidor? PadraoDaBusca { get; set; }

    /// <summary>As chaves de idempotência recebidas, na ordem.</summary>
    public IReadOnlyList<string> Chaves
    {
        get
        {
            lock (_trava)
            {
                return [.. Recebidas.Select(requisicao => requisicao.Cabecalhos.GetValueOrDefault("Idempotency-Key") ?? string.Empty)];
            }
        }
    }

    /// <summary>Quantos clientes o servidor criou a partir dos cadastros do app (não conta os declarados).</summary>
    public int Criados => Clientes.Count(cliente => cliente.Corpo is not null);

    /// <summary>Enfileira o que fazer com o próximo <c>POST</c> (uma ação por requisição).</summary>
    public void Enfileirar(params AcaoDoServidor[] acoes)
    {
        lock (_trava)
        {
            foreach (var acao in acoes)
            {
                _roteiro.Enqueue(acao);
            }
        }
    }

    /// <summary>
    /// Declara um cliente que o servidor já tinha (CPF ou CNPJ repetido). <paramref name="naSincronizacao"/> o põe também no delta de clientes, que é
    /// por onde o app o baixa; sem isso ele só existe para a consulta (e, se não é <paramref name="visivel"/>, nem para ela).
    /// </summary>
    public ClienteNoServidor JaExiste(string documento, string nome, long id, bool visivel = true, bool naSincronizacao = false)
    {
        var cliente = new ClienteNoServidor { Id = id, Documento = documento, Nome = nome, Visivel = visivel };
        lock (_trava)
        {
            Clientes.Add(cliente);
        }

        if (naSincronizacao)
        {
            sincronizacao.Adicionar(
                Entidades.Clientes,
                id,
                relogio.GetUtcNow(),
                new
                {
                    tipo = documento.Length == 11 ? "F" : "J",
                    cpf_cnpj = documento,
                    nome,
                    nome_fantasia = (string?)null,
                    regiao_id = 1,
                    tipo_cobranca_id = 1,
                    plano_pagamento_id = 1,
                    consumidor_final = true,
                    enderecos = new object[]
                    {
                        new { id = 900_000 + id, apelido = "Principal", logradouro = "Rua do Servidor", numero = "1", complemento = (string?)null, bairro = "Centro", cidade = "Manaus", uf = "AM", cep = "69000000" },
                    },
                });
        }

        return cliente;
    }

    /// <summary>Instala as rotas no manipulador simulado.</summary>
    public void Instalar(ManipuladorSimulado manipulador)
    {
        manipulador.Responder("POST", Rota, (requisicao, _) => Task.FromResult(TratarCadastro(requisicao)));
        manipulador.Responder("GET", Rota, (requisicao, _) => Task.FromResult(TratarBusca(requisicao)));
        manipulador.Responder("GET", Rota + "/padroes", (_, _) => Task.FromResult(TratarPadroes()));
    }

    private static HttpResponseMessage Resposta(HttpStatusCode status, string json, params (string Nome, string Valor)[] cabecalhos) => ManipuladorSimulado.Resposta(status, json, cabecalhos);

    private static HttpResponseMessage? Forcada(AcaoDoServidor? acao) => acao switch
    {
        AcaoDoServidor.QuedaAntes => throw new HttpRequestException("Rede simulada fora do ar."),
        AcaoDoServidor.TempoEsgotado => throw new TaskCanceledException("Tempo esgotado simulado."),
        AcaoDoServidor.Responder forcada => Resposta(forcada.Status, forcada.Json, forcada.Cabecalhos ?? []),
        _ => null,
    };

    private HttpResponseMessage TratarCadastro(RequisicaoRegistrada requisicao)
    {
        lock (_trava)
        {
            Recebidas.Add(requisicao);
            var acao = _roteiro.Count > 0 ? _roteiro.Dequeue() : Padrao;
            if (Forcada(acao) is { } forcada)
            {
                return forcada;
            }

            var resposta = Processar(requisicao);
            if (acao is AcaoDoServidor.QuedaDepoisDeCriar)
            {
                throw new HttpRequestException("A rede caiu antes de a resposta chegar.");
            }

            return resposta;
        }
    }

    private HttpResponseMessage Processar(RequisicaoRegistrada requisicao)
    {
        var chave = requisicao.Cabecalhos.GetValueOrDefault("Idempotency-Key");
        if (!string.IsNullOrEmpty(chave) && _porChave.TryGetValue(chave, out var guardada))
        {
            return Resposta((HttpStatusCode)guardada.Status, guardada.Json, ("Idempotent-Replayed", "true"));
        }

        var corpo = JsonNode.Parse(requisicao.Corpo)!.AsObject();
        var documento = corpo["cpf_cnpj"]!.GetValue<string>();
        if (Clientes.Any(cliente => string.Equals(cliente.Documento, documento, StringComparison.Ordinal)))
        {
            return Resposta(
                HttpStatusCode.UnprocessableEntity,
                JsonSerializer.Serialize(new { message = TextoDoDocumentoRepetido, errors = new { cpf_cnpj = new[] { TextoDoDocumentoRepetido } } }));
        }

        var id = ++_proximoId;
        var nome = corpo["nome"]!.GetValue<string>();
        Clientes.Add(new ClienteNoServidor { Id = id, Documento = documento, Nome = nome, Corpo = (JsonObject)corpo.DeepClone() });
        EspelharNaSincronizacao(id, corpo);
        var json = JsonSerializer.Serialize(new { data = new { id, nome, cpf_cnpj = documento } });
        if (!string.IsNullOrEmpty(chave))
        {
            _porChave[chave] = (201, json);
        }

        return Resposta(HttpStatusCode.Created, json);
    }

    private void EspelharNaSincronizacao(long id, JsonObject corpo)
    {
        var enderecos = new List<object>();
        if (corpo["logradouro"] is { } logradouro)
        {
            enderecos.Add(new
            {
                id = 800_000 + id,
                apelido = "Principal",
                logradouro = logradouro.GetValue<string>(),
                numero = corpo["numero"]?.GetValue<string>(),
                complemento = corpo["complemento"]?.GetValue<string>(),
                bairro = corpo["bairro"]?.GetValue<string>(),
                cidade = corpo["cidade"]?.GetValue<string>(),
                uf = corpo["uf"]?.GetValue<string>(),
                cep = corpo["cep"]?.GetValue<string>(),
            });
        }

        sincronizacao.Adicionar(
            Entidades.Clientes,
            id,
            relogio.GetUtcNow(),
            new
            {
                tipo = corpo["tipo"]!.GetValue<string>() == "PF" ? "F" : "J",
                cpf_cnpj = corpo["cpf_cnpj"]!.GetValue<string>(),
                nome = corpo["nome"]!.GetValue<string>(),
                nome_fantasia = corpo["nome_fantasia"]?.GetValue<string>(),
                regiao_id = corpo["regiao_id"]!.GetValue<long>(),
                tipo_cobranca_id = corpo["tipo_cobranca_id"]?.GetValue<long>(),
                plano_pagamento_id = corpo["plano_pagamento_id"]?.GetValue<long>(),
                consumidor_final = corpo["consumidor_final"]?.GetValue<bool>() ?? false,
                enderecos,
            });
    }

    private HttpResponseMessage TratarBusca(RequisicaoRegistrada requisicao)
    {
        lock (_trava)
        {
            Buscas.Add(requisicao);
            if (Forcada(PadraoDaBusca) is { } forcada)
            {
                return forcada;
            }

            var busca = System.Web.HttpUtility.ParseQueryString(requisicao.Consulta)["busca"] ?? string.Empty;
            var achados = Clientes
                .Where(cliente => cliente.Visivel && string.Equals(cliente.Documento, busca, StringComparison.Ordinal))
                .Select(cliente => new { id = cliente.Id, cpf_cnpj = cliente.Documento, nome = cliente.Nome })
                .ToList();

            return Resposta(HttpStatusCode.OK, JsonSerializer.Serialize(new { data = achados, meta = new { proximo_cursor = (string?)null } }));
        }
    }

    private HttpResponseMessage TratarPadroes()
    {
        lock (_trava)
        {
            ConsultasDePadroes++;
            if (FalharOsPadroes)
            {
                return Resposta(HttpStatusCode.InternalServerError, """{"message":"Falha forçada."}""");
            }

            return Resposta(
                HttpStatusCode.OK,
                JsonSerializer.Serialize(new { data = new { regiao_id = Padroes.Regiao, tipo_cobranca_id = Padroes.TipoCobranca, plano_pagamento_id = Padroes.Plano } }));
        }
    }
}
