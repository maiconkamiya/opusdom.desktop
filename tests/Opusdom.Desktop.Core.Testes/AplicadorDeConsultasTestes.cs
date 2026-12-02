using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Consultas;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>As funções puras que aplicam a consulta ao formulário (A9) e os textos de situação.</summary>
public sealed class AplicadorDeConsultasTestes
{
    /// <summary>O cliente como o vendedor deixou, com os três padrões do servidor e campos digitados à mão.</summary>
    private static ClienteNovo Digitado() => new(
        ClienteNovo.TipoPessoaJuridica,
        ServidorDeConsultasFalso.CnpjDeDemonstracao,
        "Nome Digitado Ltda",
        "Fantasia Digitada",
        "123",
        "digitado@exemplo.test",
        "9233334444",
        "9299990000",
        "69000-000",
        "Rua Digitada",
        "99",
        "Casa",
        "Bairro Digitado",
        "Cidade Digitada",
        "AM",
        RegiaoId: 1,
        ConsumidorFinal: true,
        Contribuinte: false,
        TipoCobrancaId: 2,
        PlanoPagamentoId: 3,
        Observacoes: "Obs do vendedor");

    private static ConsultaDeCnpj Cnpj(string razao = "Comercial Rio Negro Ltda", string fantasia = "Rio Negro Atacado", string telefone = "(92) 3333-4444") => new()
    {
        Cnpj = ServidorDeConsultasFalso.CnpjDeDemonstracao,
        RazaoSocial = razao,
        NomeFantasia = fantasia,
        Situacao = "ATIVA",
        Email = "contato@rionegro.example.test",
        Telefone = telefone,
        Cep = "69010000",
        Logradouro = "Rua das Palmeiras",
        Numero = "10",
        Complemento = "Sala 2",
        Bairro = "Centro",
        Municipio = "Manaus",
        Uf = "am",
    };

    private static OcorrenciaDoCadastroSefaz Sefaz(string ie = "041234567", bool habilitado = true) => new()
    {
        Ie = ie,
        Habilitado = habilitado,
        Situacao = habilitado ? "Habilitado" : "Suspenso",
        RazaoSocial = "Comercial Rio Negro Ltda",
        Logradouro = "Rua das Palmeiras",
        Numero = "10",
        Bairro = "Centro",
        Municipio = "Manaus",
        Uf = "AM",
        Cep = "69010000",
    };

    // ---- CNPJ ----

    [Fact]
    public void A_consulta_de_CNPJ_preenche_nome_fantasia_email_telefone_e_endereco()
    {
        var vazio = new ClienteNovo(Documento: ServidorDeConsultasFalso.CnpjDeDemonstracao);

        var resultado = AplicadorDeConsultas.AplicarConsultaDeCnpj(vazio, Cnpj());

        Assert.Equal("Comercial Rio Negro Ltda", resultado.Nome);
        Assert.Equal("Rio Negro Atacado", resultado.NomeFantasia);
        Assert.Equal("contato@rionegro.example.test", resultado.Email);
        Assert.Equal("(92) 3333-4444", resultado.Telefone);
        Assert.Equal("69010-000", resultado.Cep);
        Assert.Equal("Rua das Palmeiras", resultado.Logradouro);
        Assert.Equal("10", resultado.Numero);
        Assert.Equal("Sala 2", resultado.Complemento);
        Assert.Equal("Centro", resultado.Bairro);
        Assert.Equal("Manaus", resultado.Cidade);
        Assert.Equal("AM", resultado.Uf);
    }

    [Fact]
    public void Campo_vazio_da_consulta_nao_apaga_o_que_o_vendedor_digitou()
    {
        var vazia = new ConsultaDeCnpj { Cnpj = ServidorDeConsultasFalso.CnpjDeDemonstracao, Situacao = "ATIVA", RazaoSocial = "   ", Uf = "?" };

        var resultado = AplicadorDeConsultas.AplicarConsultaDeCnpj(Digitado(), vazia);

        Assert.Equal(Digitado(), resultado);
    }

    [Fact]
    public void Campo_com_valor_da_consulta_sobrescreve_e_o_vazio_preserva_so_aquele_campo()
    {
        var resultado = AplicadorDeConsultas.AplicarConsultaDeCnpj(Digitado(), Cnpj(fantasia: string.Empty));

        Assert.Equal("Comercial Rio Negro Ltda", resultado.Nome);
        Assert.Equal("Fantasia Digitada", resultado.NomeFantasia);
        Assert.Equal("Sala 2", resultado.Complemento);
    }

    [Theory]
    [InlineData("(92) 3333-4444 / (92) 99999-0000", "(92) 3333-4444")]
    [InlineData("(92) 99999-0000, (92) 3333-4444", "(92) 99999-0000")]
    [InlineData("3333-4444", "")]
    [InlineData("", "")]
    public void O_telefone_da_consulta_so_entra_se_o_primeiro_tem_DDD_e_10_ou_11_digitos(string telefones, string esperado)
    {
        Assert.Equal(esperado, AplicadorDeConsultas.PrimeiroTelefone(telefones));
        var resultado = AplicadorDeConsultas.AplicarConsultaDeCnpj(new ClienteNovo(Telefone: "9211112222"), Cnpj(telefone: telefones));

        Assert.Equal(esperado.Length == 0 ? "9211112222" : esperado, resultado.Telefone);
    }

    // ---- as consultas nunca mexem em Região, Tipo de cobrança e Plano ----

    [Fact]
    public void Nenhuma_consulta_mexe_em_regiao_tipo_de_cobranca_plano_nem_nos_demais_campos_fora_do_escopo()
    {
        var antes = Digitado();

        foreach (var depois in new[]
        {
            AplicadorDeConsultas.AplicarConsultaDeCnpj(antes, Cnpj()),
            AplicadorDeConsultas.AplicarConsultaDeCep(antes, new ConsultaDeCep { Cep = "69010000", Logradouro = "Rua", Bairro = "B", Municipio = "M", Uf = "AM" }),
            AplicadorDeConsultas.AplicarOcorrenciaDaSefaz(antes, Sefaz()),
        })
        {
            Assert.Equal(1, depois.RegiaoId);
            Assert.Equal(2, depois.TipoCobrancaId);
            Assert.Equal(3, depois.PlanoPagamentoId);
            Assert.True(depois.ConsumidorFinal);
            Assert.Equal("Obs do vendedor", depois.Observacoes);
            Assert.Equal(ClienteNovo.TipoPessoaJuridica, depois.Tipo);
            Assert.Equal(ServidorDeConsultasFalso.CnpjDeDemonstracao, depois.Documento);
        }
    }

    // ---- CEP ----

    [Fact]
    public void A_consulta_de_CEP_preenche_logradouro_bairro_cidade_e_UF_e_o_complemento_so_se_vier()
    {
        var consulta = new ConsultaDeCep { Cep = "69010000", Logradouro = "Avenida das Acácias", Complemento = string.Empty, Bairro = "Adrianópolis", Municipio = "Manaus", Uf = "AM" };

        var resultado = AplicadorDeConsultas.AplicarConsultaDeCep(Digitado(), consulta);

        Assert.Equal("Avenida das Acácias", resultado.Logradouro);
        Assert.Equal("Adrianópolis", resultado.Bairro);
        Assert.Equal("Manaus", resultado.Cidade);
        Assert.Equal("AM", resultado.Uf);
        Assert.Equal("Casa", resultado.Complemento);
        Assert.Equal("99", resultado.Numero);
        Assert.Equal("69000-000", resultado.Cep);

        consulta.Complemento = "Lado par";

        Assert.Equal("Lado par", AplicadorDeConsultas.AplicarConsultaDeCep(Digitado(), consulta).Complemento);
    }

    // ---- SEFAZ ----

    [Fact]
    public void A_ocorrencia_da_SEFAZ_preenche_IE_nome_endereco_e_marca_contribuinte_quando_habilitada()
    {
        var resultado = AplicadorDeConsultas.AplicarOcorrenciaDaSefaz(Digitado(), Sefaz());

        Assert.Equal("041234567", resultado.InscricaoEstadual);
        Assert.True(resultado.Contribuinte);
        Assert.Equal("Comercial Rio Negro Ltda", resultado.Nome);
        Assert.Equal("Rua das Palmeiras", resultado.Logradouro);
        Assert.Equal("69010-000", resultado.Cep);
        Assert.Equal("Fantasia Digitada", resultado.NomeFantasia);
    }

    [Theory]
    [InlineData("041234567", false, false)]
    [InlineData("", true, false)]
    [InlineData("041234567", true, true)]
    public void Contribuinte_e_habilitado_e_IE_preenchida(string ie, bool habilitado, bool esperado)
    {
        var antes = Digitado() with { Contribuinte = !esperado };

        var resultado = AplicadorDeConsultas.AplicarOcorrenciaDaSefaz(antes, Sefaz(ie, habilitado));

        Assert.Equal(esperado, resultado.Contribuinte);
    }

    [Fact]
    public void IE_vazia_da_SEFAZ_nao_apaga_a_digitada()
    {
        var resultado = AplicadorDeConsultas.AplicarOcorrenciaDaSefaz(Digitado(), Sefaz(ie: string.Empty));

        Assert.Equal("123", resultado.InscricaoEstadual);
    }

    // ---- textos ----

    [Fact]
    public void A_situacao_na_Receita_mostra_a_situacao_e_o_regime_e_so_avisa_se_nao_for_ATIVA()
    {
        Assert.Equal("Situação na Receita: ATIVA · Simples Nacional", TextosDasConsultas.SituacaoNaReceita(new ConsultaDeCnpj { Situacao = "ativa", RegimeRfb = "simples" }));
        Assert.Equal("Situação na Receita: ATIVA · MEI", TextosDasConsultas.SituacaoNaReceita(new ConsultaDeCnpj { Situacao = "ATIVA", RegimeRfb = "mei" }));
        Assert.Equal("Situação na Receita: ATIVA · Fora do Simples Nacional", TextosDasConsultas.SituacaoNaReceita(new ConsultaDeCnpj { Situacao = "ATIVA", RegimeRfb = "outros" }));
        Assert.Equal("Situação na Receita: ATIVA", TextosDasConsultas.SituacaoNaReceita(new ConsultaDeCnpj { Situacao = "ATIVA" }));
        Assert.Equal(string.Empty, TextosDasConsultas.SituacaoNaReceita(new ConsultaDeCnpj()));

        Assert.False(TextosDasConsultas.SituacaoIrregular("ATIVA"));
        Assert.False(TextosDasConsultas.SituacaoIrregular(" ativa "));
        Assert.False(TextosDasConsultas.SituacaoIrregular(string.Empty));
        Assert.True(TextosDasConsultas.SituacaoIrregular("BAIXADA"));
        Assert.Equal(string.Empty, TextosDasConsultas.AvisoDaSituacaoNaReceita("ATIVA"));
        Assert.Equal(
            "O CNPJ está com situação BAIXADA na Receita Federal. A SEFAZ rejeita NF-e e NFC-e para destinatário com CNPJ irregular (rejeição 182).",
            TextosDasConsultas.AvisoDaSituacaoNaReceita("baixada"));
    }

    [Fact]
    public void A_situacao_na_SEFAZ_e_a_linha_da_ocorrencia()
    {
        var habilitada = Sefaz();
        habilitada.RegimeApuracao = "Normal";

        Assert.Equal("Situação na SEFAZ-AM: Habilitado · Normal", TextosDasConsultas.SituacaoNaSefaz(habilitada, "AM"));
        Assert.Equal("Situação na SEFAZ-AM: Suspenso", TextosDasConsultas.SituacaoNaSefaz(Sefaz(habilitado: false), "SP"));
        Assert.Equal("IE 041234567 · Habilitado · Manaus", TextosDasConsultas.LinhaDaOcorrencia(habilitada));
        Assert.Equal("Sem inscrição estadual · Suspenso · Manaus", TextosDasConsultas.LinhaDaOcorrencia(Sefaz(ie: string.Empty, habilitado: false)));
    }

    [Fact]
    public void Nenhum_texto_das_consultas_tem_travessao()
    {
        var textos = new[]
        {
            TextosDasConsultas.AvisoDeNaoHabilitado,
            TextosDasConsultas.AvisoDaSituacaoNaReceita("BAIXADA"),
            TextosDasConsultas.SituacaoNaReceita(new ConsultaDeCnpj { Situacao = "ATIVA", RegimeRfb = "outros" }),
            ServicoDeConsultas.MensagemSemConexao,
            ServicoDeConsultas.MensagemNaoDisponivel,
            ServicoDeConsultas.MensagemSemPermissao,
            ServicoDeConsultas.MensagemSessaoVencida,
            ServicoDeConsultas.MensagemCnpjInvalido,
            ServicoDeConsultas.MensagemCepInvalido,
            ServicoDeConsultas.MensagemUfInvalida,
            ServicoDeConsultas.MensagemDocumentoInvalido,
            ServicoDeConsultas.MensagemSemEmpresa,
            ServicoDeConsultas.MensagemSemOcorrencias,
        };

        Assert.All(textos, texto =>
        {
            Assert.DoesNotContain('—', texto);
            Assert.DoesNotContain('–', texto);
        });
    }
}
