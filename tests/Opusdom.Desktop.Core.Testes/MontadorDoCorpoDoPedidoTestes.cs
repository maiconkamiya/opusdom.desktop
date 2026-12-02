using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>
/// As regras do <c>CriarPedidoVendaMobileRequest</c> do servidor (fase S1, <c>POST /api/mobile/v1/pedidos-venda</c>) reescritas em C# para o teste de
/// contrato: obrigatórios, tipos, formatos (<c>uuid</c>, <c>Y-m-d</c>, <c>decimal:0,N</c>) e limites. Campo fora do contrato é recusado aqui, para o app
/// nunca mandar o que o servidor ignoraria em silêncio (total, imposto, token de autorização de preço).
/// </summary>
internal static partial class ContratoDaS1
{
    private static readonly HashSet<string> CamposDoCorpo =
    [
        "referencia_externa", "cliente_id", "empresa_id", "regiao_id", "plano_pagamento_id", "tipo_cobranca_id", "cliente_endereco_id",
        "data_prevista", "observacao", "frete", "desconto", "rascunho", "criado_offline_em", "itens",
        "transportadora_id", "endereco_retirada_empresa_id", "frete_modalidade", "indicador_presenca", "natureza_operacao", "especie", "volume",
        "peso_bruto", "peso_liquido", "cpf_cnpj_consumidor", "info_adicionais",
    ];

    private static readonly HashSet<string> CamposDoItem = ["produto_id", "quantidade", "preco_unitario", "desconto", "descricao"];

    public static List<string> Conferir(JsonObject corpo, DateTimeOffset agora)
    {
        var erros = new List<string>();
        foreach (var chave in corpo.Select(par => par.Key).Where(chave => !CamposDoCorpo.Contains(chave)))
        {
            erros.Add($"{chave}: campo fora do contrato");
        }

        if (!Texto(corpo, "referencia_externa", out var referencia) || !Uuid().IsMatch(referencia))
        {
            erros.Add("referencia_externa: obrigatória e uuid");
        }

        Inteiro(corpo, "cliente_id", obrigatorio: true, erros);
        Inteiro(corpo, "empresa_id", obrigatorio: true, erros);
        Inteiro(corpo, "regiao_id", obrigatorio: false, erros);
        Inteiro(corpo, "plano_pagamento_id", obrigatorio: false, erros);
        Inteiro(corpo, "tipo_cobranca_id", obrigatorio: false, erros);
        Inteiro(corpo, "cliente_endereco_id", obrigatorio: false, erros);
        Inteiro(corpo, "transportadora_id", obrigatorio: false, erros);
        Inteiro(corpo, "endereco_retirada_empresa_id", obrigatorio: false, erros);
        if (corpo.ContainsKey("endereco_retirada_empresa_id") && corpo.ContainsKey("cliente_endereco_id"))
        {
            erros.Add("endereco_retirada_empresa_id: endereco_retirada_e_entrega (excludente com cliente_endereco_id)");
        }

        // As regras dos campos que a spec do servidor (opusdom.app #1861) acrescentou, iguais às do formulário web.
        Faixa(corpo, "frete_modalidade", [0, 1, 2, 3, 4, 5, 9], erros);
        Faixa(corpo, "indicador_presenca", [1, 2, 3, 4, 5, 9], erros);
        TextoAte(corpo, "natureza_operacao", 255, erros);
        TextoAte(corpo, "especie", 60, erros);
        TextoAte(corpo, "info_adicionais", int.MaxValue, erros);
        if (corpo.ContainsKey("volume") && (corpo["volume"] is not JsonValue volume || volume.GetValueKind() != JsonValueKind.Number || !long.TryParse(volume.ToJsonString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var quantidadeDeVolumes) || quantidadeDeVolumes < 0))
        {
            erros.Add("volume: integer min 0");
        }

        Decimal(corpo, "peso_bruto", 3, 9_999_999_999m, 0m, erros);
        Decimal(corpo, "peso_liquido", 3, 9_999_999_999m, 0m, erros);
        if (corpo.ContainsKey("cpf_cnpj_consumidor")
            && (!Texto(corpo, "cpf_cnpj_consumidor", out var documento) || !DocumentoDoConsumidorDoContrato().IsMatch(documento) || (documento.Length == 14 && !DocumentoDoConsumidor.EhValido(documento))))
        {
            erros.Add("cpf_cnpj_consumidor: 11 dígitos ou CNPJ (alfanumérico) com dígito verificador");
        }

        if (corpo.ContainsKey("data_prevista") && (!Texto(corpo, "data_prevista", out var data) || !DataSimples().IsMatch(data) || !DateOnly.TryParseExact(data, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
        {
            erros.Add("data_prevista: date_format Y-m-d");
        }

        if (corpo.ContainsKey("observacao") && (!Texto(corpo, "observacao", out var observacao) || observacao.Length > 1000))
        {
            erros.Add("observacao: string até 1000");
        }

        Decimal(corpo, "frete", 2, 9_999_999_999m, 0m, erros);
        Decimal(corpo, "desconto", 2, 9_999_999_999m, 0m, erros);

        if (corpo.ContainsKey("rascunho") && corpo["rascunho"]!.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
        {
            erros.Add("rascunho: boolean");
        }

        if (corpo.ContainsKey("criado_offline_em"))
        {
            if (!Texto(corpo, "criado_offline_em", out var criado) || !DateTimeOffset.TryParse(criado, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var instante))
            {
                erros.Add("criado_offline_em: date");
            }
            else if (instante > agora.AddMinutes(5) || instante < agora.AddDays(-90))
            {
                erros.Add("criado_offline_em: fora da janela de 5 min no futuro e 90 dias no passado");
            }
        }

        if (corpo["itens"] is not JsonArray itens || itens.Count < 1 || itens.Count > 100)
        {
            erros.Add("itens: obrigatório, de 1 a 100");
        }
        else
        {
            for (var indice = 0; indice < itens.Count; indice++)
            {
                if (itens[indice] is not JsonObject item)
                {
                    erros.Add($"itens.{indice}: array");

                    continue;
                }

                foreach (var chave in item.Select(par => par.Key).Where(chave => !CamposDoItem.Contains(chave)))
                {
                    erros.Add($"itens.{indice}.{chave}: campo fora do contrato");
                }

                var errosDoItem = new List<string>();
                Inteiro(item, "produto_id", obrigatorio: true, errosDoItem);
                Decimal(item, "quantidade", 4, 99_999_999m, 0.0001m, errosDoItem, obrigatorio: true);
                Decimal(item, "preco_unitario", 4, 99_999_999m, 0m, errosDoItem);
                Decimal(item, "desconto", 2, 9_999_999_999m, 0m, errosDoItem);
                if (item.ContainsKey("descricao") && (!Texto(item, "descricao", out var descricao) || descricao.Length is 0 or > 120))
                {
                    errosDoItem.Add("descricao: string de 1 a 120");
                }

                erros.AddRange(errosDoItem.Select(erro => $"itens.{indice}.{erro}"));
            }
        }

        return erros;
    }

    private static void Faixa(JsonObject objeto, string chave, int[] validos, List<string> erros)
    {
        if (objeto.ContainsKey(chave) && (objeto[chave] is not JsonValue valor || valor.GetValueKind() != JsonValueKind.Number || !valor.TryGetValue<int>(out var numero) || !validos.Contains(numero)))
        {
            erros.Add($"{chave}: in {string.Join(",", validos)}");
        }
    }

    private static void TextoAte(JsonObject objeto, string chave, int maximo, List<string> erros)
    {
        if (objeto.ContainsKey(chave) && (!Texto(objeto, chave, out var texto) || texto.Length > maximo))
        {
            erros.Add($"{chave}: string até {maximo}");
        }
    }

    private static bool Texto(JsonObject objeto, string chave, out string texto)
    {
        texto = string.Empty;
        if (objeto[chave] is JsonValue valor && valor.GetValueKind() == JsonValueKind.String)
        {
            texto = valor.GetValue<string>();

            return true;
        }

        return false;
    }

    private static void Inteiro(JsonObject objeto, string chave, bool obrigatorio, List<string> erros)
    {
        if (!objeto.ContainsKey(chave))
        {
            if (obrigatorio)
            {
                erros.Add($"{chave}: obrigatório");
            }

            return;
        }

        if (objeto[chave] is not JsonValue valor || valor.GetValueKind() != JsonValueKind.Number || !valor.TryGetValue<long>(out var numero) || numero < 1)
        {
            erros.Add($"{chave}: integer min 1");
        }
    }

    /// <summary>O <c>numeric</c> do Laravel aceita número ou texto numérico; o <c>decimal:0,N</c> olha as casas do texto.</summary>
    private static void Decimal(JsonObject objeto, string chave, int casas, decimal maximo, decimal minimo, List<string> erros, bool obrigatorio = false)
    {
        if (!objeto.ContainsKey(chave))
        {
            if (obrigatorio)
            {
                erros.Add($"{chave}: obrigatório");
            }

            return;
        }

        var texto = objeto[chave] is JsonValue valor && valor.GetValueKind() is JsonValueKind.String or JsonValueKind.Number ? objeto[chave]!.ToString() : null;
        if (texto is null || !NumeroDecimal().IsMatch(texto))
        {
            erros.Add($"{chave}: numeric");

            return;
        }

        var partes = texto.Split('.');
        if (partes.Length == 2 && partes[1].Length > casas)
        {
            erros.Add($"{chave}: decimal:0,{casas}");
        }

        var numero = decimal.Parse(texto, CultureInfo.InvariantCulture);
        if (numero < minimo || numero > maximo)
        {
            erros.Add($"{chave}: entre {minimo} e {maximo}");
        }
    }

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$", RegexOptions.IgnoreCase)]
    private static partial Regex Uuid();

    [GeneratedRegex(@"^\d{11}$|^[A-Z0-9]{12}\d{2}$")]
    private static partial Regex DocumentoDoConsumidorDoContrato();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex DataSimples();

    [GeneratedRegex(@"^-?\d+(\.\d+)?$")]
    private static partial Regex NumeroDecimal();
}

public sealed class MontadorDoCorpoDoPedidoTestes
{
    private static async Task<(AmbienteDePedidos Ambiente, PedidoLocal Fechado)> FecharAsync(Func<PedidoLocal, PedidoLocal>? ajustar = null)
    {
        var ambiente = await AmbienteDePedidos.CriarAsync();
        var pedido = ambiente.PedidoValido();
        pedido = ajustar?.Invoke(pedido) ?? pedido;
        var gravado = ambiente.Repositorio.Salvar(pedido);
        var resultado = ambiente.Repositorio.Fechar(gravado.Id);
        Assert.True(resultado.Fechado, resultado.TextoDosProblemas);

        return (ambiente, resultado.Pedido!);
    }

    [Fact]
    public async Task O_corpo_de_um_pedido_completo_cumpre_o_contrato_da_S1_e_tem_so_os_campos_esperados()
    {
        var (ambiente, fechado) = await FecharAsync(pedido => pedido with
        {
            DataPrevista = new DateOnly(2026, 12, 20),
            Observacao = "  Entregar pela manhã.  ",
            Frete = 12.5m,
            Desconto = 4m,
            Itens = [AmbienteDePedidos.Cafe(1.5m, 100.5m, 10m), new ItemDoPedidoLocal(2, "Açúcar Cristal 1 kg", "UN", 3m, 7.9m)],
        });
        using (ambiente)
        {
            var corpo = MontadorDoCorpoDoPedido.Montar(fechado);

            Assert.Empty(ContratoDaS1.Conferir(corpo, ambiente.Relogio.GetUtcNow()));
            Assert.Equal(fechado.Id.ToString("D"), corpo["referencia_externa"]!.GetValue<string>());
            Assert.Equal(1, corpo["empresa_id"]!.GetValue<long>());
            Assert.Equal(1, corpo["cliente_id"]!.GetValue<long>());
            Assert.Equal(1, corpo["regiao_id"]!.GetValue<long>());
            Assert.Equal(2, corpo["tipo_cobranca_id"]!.GetValue<long>());
            Assert.Equal(2, corpo["plano_pagamento_id"]!.GetValue<long>());
            Assert.Equal(101, corpo["cliente_endereco_id"]!.GetValue<long>());
            Assert.Equal("2026-12-20", corpo["data_prevista"]!.GetValue<string>());
            Assert.Equal("Entregar pela manhã.", corpo["observacao"]!.GetValue<string>());
            Assert.Equal("12.50", corpo["frete"]!.GetValue<string>());
            Assert.Equal("4.00", corpo["desconto"]!.GetValue<string>());
            Assert.Equal(9, corpo["frete_modalidade"]!.GetValue<int>());
            Assert.Equal(1, corpo["indicador_presenca"]!.GetValue<int>());
            Assert.False(corpo.ContainsKey("rascunho"));
            Assert.Equal(
                ["referencia_externa", "empresa_id", "cliente_id", "regiao_id", "tipo_cobranca_id", "plano_pagamento_id", "cliente_endereco_id", "frete_modalidade", "indicador_presenca", "data_prevista", "observacao", "frete", "desconto", "criado_offline_em", "itens"],
                corpo.Select(par => par.Key).ToArray());

            var itens = corpo["itens"]!.AsArray();
            Assert.Equal(2, itens.Count);
            Assert.Equal(1, itens[0]!["produto_id"]!.GetValue<long>());
            Assert.Equal("1.5000", itens[0]!["quantidade"]!.GetValue<string>());
            Assert.Equal("100.5000", itens[0]!["preco_unitario"]!.GetValue<string>());
            Assert.Equal("10.00", itens[0]!["desconto"]!.GetValue<string>());
            Assert.Equal("3.0000", itens[1]!["quantidade"]!.GetValue<string>());
            Assert.Equal("7.9000", itens[1]!["preco_unitario"]!.GetValue<string>());
            Assert.Equal("0.00", itens[1]!["desconto"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task Campos_sem_valor_saem_omitidos_e_o_corpo_continua_valido()
    {
        var (ambiente, fechado) = await FecharAsync(pedido => pedido with { TipoCobrancaId = null, PlanoPagamentoId = null, ClienteEnderecoId = null, DataPrevista = null, Observacao = "   " });
        using (ambiente)
        {
            var corpo = MontadorDoCorpoDoPedido.Montar(fechado);

            Assert.Empty(ContratoDaS1.Conferir(corpo, ambiente.Relogio.GetUtcNow()));
            foreach (var omitido in new[] { "tipo_cobranca_id", "plano_pagamento_id", "cliente_endereco_id", "data_prevista", "observacao", "rascunho" })
            {
                Assert.False(corpo.ContainsKey(omitido), omitido);
            }

            Assert.Equal("0.00", corpo["frete"]!.GetValue<string>());
            Assert.Equal("0.00", corpo["desconto"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task Orcamento_vai_com_rascunho_verdadeiro_e_pedido_normal_sem_o_campo()
    {
        var (ambienteOrcamento, orcamento) = await FecharAsync(pedido => pedido with { Orcamento = true });
        var (ambienteNormal, normal) = await FecharAsync();
        using (ambienteOrcamento)
        using (ambienteNormal)
        {
            var corpoOrcamento = MontadorDoCorpoDoPedido.Montar(orcamento);
            var corpoNormal = MontadorDoCorpoDoPedido.Montar(normal);

            Assert.True(corpoOrcamento["rascunho"]!.GetValue<bool>());
            Assert.Empty(ContratoDaS1.Conferir(corpoOrcamento, ambienteOrcamento.Relogio.GetUtcNow()));
            Assert.False(corpoNormal.ContainsKey("rascunho"));
        }
    }

    [Fact]
    public async Task O_instante_do_fechamento_sai_em_utc_com_z()
    {
        var (ambiente, fechado) = await FecharAsync();
        using (ambiente)
        {
            var corpo = MontadorDoCorpoDoPedido.Montar(fechado);

            Assert.Equal("2026-11-30T12:00:00Z", corpo["criado_offline_em"]!.GetValue<string>());
            Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", corpo["criado_offline_em"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task O_instante_e_o_do_fechamento_e_muda_quando_o_pedido_e_reaberto_e_fechado_de_novo()
    {
        var (ambiente, fechado) = await FecharAsync();
        using (ambiente)
        {
            var primeiro = MontadorDoCorpoDoPedido.Montar(fechado)["criado_offline_em"]!.GetValue<string>();
            ambiente.Repositorio.Reabrir(fechado.Id);
            ambiente.Relogio.Avancar(TimeSpan.FromHours(2));
            var refechado = ambiente.Repositorio.Fechar(fechado.Id).Pedido!;

            var segundo = MontadorDoCorpoDoPedido.Montar(refechado)["criado_offline_em"]!.GetValue<string>();

            Assert.Equal("2026-11-30T12:00:00Z", primeiro);
            Assert.Equal("2026-11-30T14:00:00Z", segundo);
            Assert.Equal(fechado.Id.ToString("D"), MontadorDoCorpoDoPedido.Montar(refechado)["referencia_externa"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task Os_decimais_saem_como_texto_com_as_casas_do_contrato_sem_notacao_cientifica()
    {
        var (ambiente, fechado) = await FecharAsync(pedido => pedido with
        {
            Frete = 1234567.8m,
            Desconto = 0m,
            Itens = [new ItemDoPedidoLocal(4, "Feijão Carioca 1 kg", "UN", 0.0001m, 99_999_999m), new ItemDoPedidoLocal(4, "Feijão Carioca 1 kg", "UN", 99_999_999m, 0.0001m, 0.5m)],
        });
        using (ambiente)
        {
            var corpo = MontadorDoCorpoDoPedido.Montar(fechado);

            Assert.Empty(ContratoDaS1.Conferir(corpo, ambiente.Relogio.GetUtcNow()));
            Assert.Equal("1234567.80", corpo["frete"]!.GetValue<string>());
            var itens = corpo["itens"]!.AsArray();
            Assert.Equal("0.0001", itens[0]!["quantidade"]!.GetValue<string>());
            Assert.Equal("99999999.0000", itens[0]!["preco_unitario"]!.GetValue<string>());
            Assert.Equal("99999999.0000", itens[1]!["quantidade"]!.GetValue<string>());
            Assert.Equal("0.0001", itens[1]!["preco_unitario"]!.GetValue<string>());
            Assert.Equal("0.50", itens[1]!["desconto"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task O_texto_do_corpo_e_json_de_uma_linha_com_acentos_e_pode_ser_lido_de_volta()
    {
        var (ambiente, fechado) = await FecharAsync(pedido => pedido with { Observacao = "Avenida São João, \"fundos\" & portão 2" });
        using (ambiente)
        {
            var texto = MontadorDoCorpoDoPedido.MontarTexto(fechado);

            Assert.DoesNotContain('\n', texto);
            Assert.Contains("São João", texto, StringComparison.Ordinal);
            var lido = JsonNode.Parse(texto)!.AsObject();
            Assert.Equal("Avenida São João, \"fundos\" & portão 2", lido["observacao"]!.GetValue<string>());
            Assert.Empty(ContratoDaS1.Conferir(lido, ambiente.Relogio.GetUtcNow()));
        }
    }

    [Fact]
    public async Task So_pedido_fechado_e_completo_vira_corpo()
    {
        using var ambiente = await AmbienteDePedidos.CriarAsync();
        var rascunho = ambiente.Repositorio.Salvar(ambiente.PedidoValido());

        Assert.Throws<InvalidOperationException>(() => MontadorDoCorpoDoPedido.Montar(rascunho));
        var fechado = ambiente.Repositorio.Fechar(rascunho.Id).Pedido!;
        Assert.Throws<InvalidOperationException>(() => MontadorDoCorpoDoPedido.Montar(fechado with { Itens = [] }));
        Assert.Throws<InvalidOperationException>(() => MontadorDoCorpoDoPedido.Montar(fechado with { ClienteId = null }));
        Assert.Throws<InvalidOperationException>(() => MontadorDoCorpoDoPedido.Montar(fechado with { FechadoEm = null }));
    }

    [Fact]
    public void O_verificador_de_contrato_recusa_o_que_o_servidor_recusaria()
    {
        var agora = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        var bom = () => JsonNode.Parse(
            """
            {"referencia_externa":"b2f6c9a0-1111-4222-8333-444455556666","empresa_id":1,"cliente_id":1,"frete":"0.00","desconto":"0.00",
             "criado_offline_em":"2026-11-30T12:00:00Z","itens":[{"produto_id":1,"quantidade":"1.0000","preco_unitario":"10.0000","desconto":"0.00"}]}
            """)!.AsObject();

        Assert.Empty(ContratoDaS1.Conferir(bom(), agora));

        var semReferencia = bom();
        semReferencia.Remove("referencia_externa");
        Assert.NotEmpty(ContratoDaS1.Conferir(semReferencia, agora));

        var referenciaRuim = bom();
        referenciaRuim["referencia_externa"] = "123";
        Assert.NotEmpty(ContratoDaS1.Conferir(referenciaRuim, agora));

        var semEmpresa = bom();
        semEmpresa.Remove("empresa_id");
        Assert.NotEmpty(ContratoDaS1.Conferir(semEmpresa, agora));

        var futuro = bom();
        futuro["criado_offline_em"] = "2026-11-30T12:06:00Z";
        Assert.NotEmpty(ContratoDaS1.Conferir(futuro, agora));

        var antigo = bom();
        antigo["criado_offline_em"] = "2026-08-01T12:00:00Z";
        Assert.NotEmpty(ContratoDaS1.Conferir(antigo, agora));

        var tresCasas = bom();
        tresCasas["frete"] = "1.005";
        Assert.NotEmpty(ContratoDaS1.Conferir(tresCasas, agora));

        var extra = bom();
        extra["vtotal_nfe"] = "10.00";
        Assert.NotEmpty(ContratoDaS1.Conferir(extra, agora));

        var semItens = bom();
        semItens["itens"] = new JsonArray();
        Assert.NotEmpty(ContratoDaS1.Conferir(semItens, agora));

        var quantidadeZero = bom();
        quantidadeZero["itens"]!.AsArray()[0]!["quantidade"] = "0.0000";
        Assert.NotEmpty(ContratoDaS1.Conferir(quantidadeZero, agora));
    }
}
