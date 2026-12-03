using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>
/// O servidor simulado das consultas da A9 (<c>GET /consultas/cnpj/{cnpj}</c>, <c>/consultas/cep/{cep}</c> e <c>/consultas/cadastro-sefaz</c>), com os corpos
/// do contrato do servidor (<c>{"data": ...}</c>) e dados fictícios. Cada resposta pode ser trocada pelo teste.
/// </summary>
internal sealed class ServidorDeConsultasFalso
{
    public const string Prefixo = "/api/mobile/v1/consultas";

    /// <summary>Um CNPJ de teste com os dígitos verificadores certos.</summary>
    public const string CnpjDeDemonstracao = "11222333000181";

    /// <summary>Um CEP de teste (Manaus).</summary>
    public const string CepDeDemonstracao = "69010000";

    private readonly ManipuladorSimulado _manipulador;

    public ServidorDeConsultasFalso(ManipuladorSimulado manipulador)
    {
        _manipulador = manipulador;
        _manipulador.ResponderPorPrefixo("GET", Prefixo + "/cnpj/", (requisicao, cancelamento) => RespostaDoCnpj(requisicao, cancelamento));
        _manipulador.ResponderPorPrefixo("GET", Prefixo + "/cep/", (requisicao, cancelamento) => RespostaDoCep(requisicao, cancelamento));
        _manipulador.Responder("GET", Prefixo + "/cadastro-sefaz", (requisicao, cancelamento) => RespostaDaSefaz(requisicao, cancelamento));
    }

    /// <summary>Quem responde ao CNPJ (o teste troca para simular erro, demora ou queda).</summary>
    public Func<RequisicaoRegistrada, CancellationToken, Task<HttpResponseMessage>> RespostaDoCnpj { get; set; } = (_, _) => Json(HttpStatusCode.OK, CorpoDoCnpj());

    /// <summary>Quem responde ao CEP.</summary>
    public Func<RequisicaoRegistrada, CancellationToken, Task<HttpResponseMessage>> RespostaDoCep { get; set; } = (_, _) => Json(HttpStatusCode.OK, CorpoDoCep());

    /// <summary>Quem responde à SEFAZ (por padrão, uma ocorrência habilitada).</summary>
    public Func<RequisicaoRegistrada, CancellationToken, Task<HttpResponseMessage>> RespostaDaSefaz { get; set; } = (_, _) => Json(HttpStatusCode.OK, CorpoDaSefaz(Ocorrencia()));

    /// <summary>As chamadas de consulta que o app fez, na ordem.</summary>
    public IReadOnlyList<RequisicaoRegistrada> Recebidas
    {
        get
        {
            lock (_manipulador.Requisicoes)
            {
                return [.. _manipulador.Requisicoes.Where(requisicao => requisicao.Caminho.StartsWith(Prefixo, StringComparison.Ordinal))];
            }
        }
    }

    public static Task<HttpResponseMessage> Json(HttpStatusCode status, string json) => Task.FromResult(ManipuladorSimulado.Resposta(status, json));

    /// <summary>Um erro do contrato do servidor: <c>{"message": ..., "codigo": ...}</c>.</summary>
    public static Task<HttpResponseMessage> Erro(HttpStatusCode status, string codigo, string mensagem) =>
        Json(status, $$$"""{"message":"{{{mensagem}}}","codigo":"{{{codigo}}}"}""");

    public static string CorpoDoCnpj(string situacao = "ATIVA", string regime = "simples", string razaoSocial = "Comercial Rio Negro Ltda", string telefone = "(92) 3333-4444", string email = "contato@rionegro.example.test", string fantasia = "Rio Negro Atacado") =>
        $$$"""
        {"data":{"cnpj":"{{{CnpjDeDemonstracao}}}","razao_social":"{{{razaoSocial}}}","nome_fantasia":"{{{fantasia}}}","situacao":"{{{situacao}}}","regime_rfb":"{{{regime}}}",
        "consultado_em":"2026-12-02 09:00:00","logradouro":"Rua das Palmeiras","numero":"10","complemento":"Sala 2","bairro":"Centro","municipio":"Manaus","uf":"AM",
        "cep":"{{{CepDeDemonstracao}}}","email":"{{{email}}}","telefone":"{{{telefone}}}","municipio_id":1303}}
        """;

    public static string CorpoDoCep(string complemento = "") =>
        $$$"""
        {"data":{"cep":"{{{CepDeDemonstracao}}}","logradouro":"Avenida das Acácias","complemento":"{{{complemento}}}","bairro":"Adrianópolis","municipio":"Manaus","uf":"AM","ibge":"1302603","municipio_id":1303}}
        """;

    public static string Ocorrencia(string ie = "041234567", bool habilitado = true, string situacao = "Habilitado", string municipio = "Manaus", string regime = "Normal", string razaoSocial = "Comercial Rio Negro Ltda") =>
        $$$"""
        {"ie":"{{{ie}}}","documento":"{{{CnpjDeDemonstracao}}}","uf":"AM","habilitado":{{{(habilitado ? "true" : "false")}}},"situacao":"{{{situacao}}}","razao_social":"{{{razaoSocial}}}","nome_fantasia":"",
        "regime_apuracao":"{{{regime}}}","cnae":"4639701","inicio_atividade":"2010-03-01","logradouro":"Rua das Palmeiras","numero":"10","complemento":"","bairro":"Centro","municipio":"{{{municipio}}}",
        "municipio_id":1303,"cep":"{{{CepDeDemonstracao}}}"}
        """;

    public static string CorpoDaSefaz(params string[] ocorrencias) =>
        $$$"""{"data":{"ocorrencias":[{{{string.Join(",", ocorrencias)}}}],"consultado_em":"2026-12-02 09:00:05"}}""";
}
