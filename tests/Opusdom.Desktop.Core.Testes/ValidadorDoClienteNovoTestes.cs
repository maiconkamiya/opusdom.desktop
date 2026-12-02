using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>As regras do formulário "Cadastrar cliente", uma a uma, sobre os cadastros da "Loja Demonstração".</summary>
public sealed class ValidadorDoClienteNovoTestes
{
    private const string CnpjAlfanumerico = "AB12CD34EF5602";

    private static async Task<(AmbienteDePedidos Ambiente, ValidadorDoClienteNovo Validador)> CriarAsync()
    {
        var ambiente = await AmbienteDePedidos.CriarAsync(comPermissaoDeClientes: true);

        return (ambiente, new ValidadorDoClienteNovo(ambiente.Cadastros.Catalogo));
    }

    private static List<string> Campos(IEnumerable<ProblemaDoClienteNovo> problemas) => [.. problemas.Select(problema => problema.Campo)];

    private static string Mensagem(IEnumerable<ProblemaDoClienteNovo> problemas, string campo) => problemas.Single(problema => problema.Campo == campo).Mensagem;

    [Fact]
    public async Task Pessoa_fisica_completa_e_pessoa_juridica_enxuta_passam_sem_problema()
    {
        var (ambiente, validador) = await CriarAsync();
        using (ambiente)
        {
            Assert.Empty(validador.Validar(ClientesDeTeste.Valido()));
            Assert.Empty(validador.Validar(ClientesDeTeste.ValidoPj()));
        }
    }

    [Fact]
    public async Task O_cliente_vazio_acusa_documento_nome_e_regiao_na_ordem_das_abas()
    {
        var (ambiente, validador) = await CriarAsync();
        using (ambiente)
        {
            var problemas = validador.Validar(new ClienteNovo());

            Assert.Equal([CamposDoClienteNovo.Documento, CamposDoClienteNovo.Nome, CamposDoClienteNovo.Regiao], Campos(problemas));
            Assert.Equal("Informe o CNPJ.", Mensagem(problemas, CamposDoClienteNovo.Documento));
            Assert.Equal("Informe a razão social.", Mensagem(problemas, CamposDoClienteNovo.Nome));
            Assert.Equal("Escolha a região.", Mensagem(problemas, CamposDoClienteNovo.Regiao));
        }
    }

    [Fact]
    public async Task O_tipo_precisa_ser_pessoa_fisica_ou_juridica()
    {
        var (ambiente, validador) = await CriarAsync();
        using (ambiente)
        {
            var problemas = validador.Validar(ClientesDeTeste.Valido() with { Tipo = "XX" });

            Assert.Contains(CamposDoClienteNovo.Tipo, Campos(problemas));
            Assert.Equal("Escolha pessoa física ou pessoa jurídica.", Mensagem(problemas, CamposDoClienteNovo.Tipo));
        }
    }

    [Theory]
    [InlineData("1114447773", "O CPF deve ter 11 dígitos.")]
    [InlineData("11144477736", "CPF inválido. Confira os números.")]
    [InlineData("11111111111", "CPF inválido. Confira os números.")]
    [InlineData("1114447773A", "CPF inválido. Confira os números.")]
    public async Task O_cpf_confere_o_tamanho_e_os_digitos_verificadores(string documento, string esperado)
    {
        var (ambiente, validador) = await CriarAsync();
        using (ambiente)
        {
            var problemas = validador.Validar(ClientesDeTeste.Valido(documento));

            Assert.Equal(esperado, Mensagem(problemas, CamposDoClienteNovo.Documento));
        }
    }

    [Theory]
    [InlineData("11222333000181", true)]
    [InlineData("11.222.333/0001-81", true)]
    [InlineData(CnpjAlfanumerico, true)]
    [InlineData("ab12cd34ef5602", true)]
    [InlineData("AB12CD34EF5603", false)]
    [InlineData("11222333000182", false)]
    [InlineData("1122233300018", false)]
    public async Task O_cnpj_aceita_o_alfanumerico_e_confere_os_digitos_verificadores(string documento, bool valido)
    {
        var (ambiente, validador) = await CriarAsync();
        using (ambiente)
        {
            var problemas = validador.Validar(ClientesDeTeste.ValidoPj(documento));

            Assert.Equal(valido, !Campos(problemas).Contains(CamposDoClienteNovo.Documento));
        }
    }

    [Fact]
    public async Task O_documento_que_ja_existe_nomeia_o_cadastro_existente()
    {
        var (ambiente, validador) = await CriarAsync();
        using (ambiente)
        {
            // O cliente 2 do cenário, "Ana Paula Ferreira", tem este CPF (digitado com máscara de propósito).
            var problemas = validador.Validar(ClientesDeTeste.Valido("529.982.247-25"));

            var problema = Assert.Single(problemas);
            Assert.Equal(CamposDoClienteNovo.Documento, problema.Campo);
            Assert.Equal("Já existe um cadastro com este CPF/CNPJ: Ana Paula Ferreira.", problema.Mensagem);
            Assert.Equal(2, problema.ClienteExistenteId);
            Assert.Equal("Ana Paula Ferreira", problema.ClienteExistenteNome);
            Assert.True(problema.DocumentoJaCadastrado);
        }
    }

    [Fact]
    public async Task O_documento_de_um_cliente_ainda_pendente_tambem_conta_como_repetido_menos_o_do_proprio()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var validador = ambiente.ClientesPendentes.Validador;
        var (idLocal, _, _) = ambiente.CadastrarCliente();

        var repetido = validador.Validar(ClientesDeTeste.Valido(nome: "Outra Maria"));
        var corrigindoOMesmo = validador.Validar(ClientesDeTeste.Valido(nome: "Maria Corrigida"), idLocal);

        var problema = Assert.Single(repetido);
        Assert.Equal(idLocal, problema.ClienteExistenteId);
        Assert.Equal("Já existe um cadastro com este CPF/CNPJ: Maria das Dores Lima.", problema.Mensagem);
        Assert.Empty(corrigindoOMesmo);
    }

    [Fact]
    public async Task O_nome_e_obrigatorio_com_o_texto_de_cada_tipo_e_tem_limite_de_255()
    {
        var (ambiente, validador) = await CriarAsync();
        using (ambiente)
        {
            var semNomePf = validador.Validar(ClientesDeTeste.Valido() with { Nome = "   " });
            var semNomePj = validador.Validar(ClientesDeTeste.ValidoPj() with { Nome = null });
            var longo = validador.Validar(ClientesDeTeste.Valido() with { Nome = new string('A', 256), NomeFantasia = new string('B', 256), InscricaoEstadual = new string('1', 21) });

            Assert.Equal("Informe o nome completo.", Mensagem(semNomePf, CamposDoClienteNovo.Nome));
            Assert.Equal("Informe a razão social.", Mensagem(semNomePj, CamposDoClienteNovo.Nome));
            Assert.Equal("O nome deve ter no máximo 255 caracteres.", Mensagem(longo, CamposDoClienteNovo.Nome));
            Assert.Equal("O nome fantasia deve ter no máximo 255 caracteres.", Mensagem(longo, CamposDoClienteNovo.NomeFantasia));
            Assert.Equal("A inscrição estadual deve ter no máximo 20 caracteres.", Mensagem(longo, CamposDoClienteNovo.InscricaoEstadual));
        }
    }

    [Theory]
    [InlineData("ana@demonstracao.test", true)]
    [InlineData("sem-arroba", false)]
    [InlineData("ana@semponto", false)]
    [InlineData("ana@.com", false)]
    [InlineData("Ana Souza <ana@demonstracao.test>", false)]
    public async Task O_email_precisa_ser_valido(string email, bool valido)
    {
        var (ambiente, validador) = await CriarAsync();
        using (ambiente)
        {
            var problemas = validador.Validar(ClientesDeTeste.Valido() with { Email = email });

            Assert.Equal(valido, !Campos(problemas).Contains(CamposDoClienteNovo.Email));
        }
    }

    [Theory]
    [InlineData("9233334444", true)]
    [InlineData("92999994444", true)]
    [InlineData("(92) 3333-4444", true)]
    [InlineData("(92) 99999-4444", true)]
    [InlineData("923333444", false)]
    [InlineData("929999944445", false)]
    [InlineData("telefone", false)]
    public async Task O_telefone_tem_10_ou_11_digitos_com_ddd_e_o_alternativo_segue_a_mesma_regra(string telefone, bool valido)
    {
        var (ambiente, validador) = await CriarAsync();
        using (ambiente)
        {
            var campos = Campos(validador.Validar(ClientesDeTeste.Valido() with { Telefone = telefone, TelefoneAlternativo = telefone }));

            Assert.Equal(valido, !campos.Contains(CamposDoClienteNovo.Telefone));
            Assert.Equal(valido, !campos.Contains(CamposDoClienteNovo.TelefoneAlternativo));
        }
    }

    [Fact]
    public async Task O_cep_tem_8_digitos_e_a_uf_2_letras_com_a_uf_normalizada_para_maiuscula()
    {
        var (ambiente, validador) = await CriarAsync();
        using (ambiente)
        {
            var cepCurto = validador.Validar(ClientesDeTeste.Valido() with { Cep = "6901000" });
            var ufDeUmaLetra = validador.Validar(ClientesDeTeste.Valido() with { Uf = "A" });
            var ufComNumero = validador.Validar(ClientesDeTeste.Valido() with { Uf = "A1" });
            var ufMinuscula = validador.Validar(ClientesDeTeste.Valido() with { Uf = "am", Cep = "69.010-000" });

            Assert.Equal("O CEP deve ter 8 dígitos.", Mensagem(cepCurto, CamposDoClienteNovo.Cep));
            Assert.Equal("A UF deve ter 2 letras.", Mensagem(ufDeUmaLetra, CamposDoClienteNovo.Uf));
            Assert.Equal("A UF deve ter 2 letras.", Mensagem(ufComNumero, CamposDoClienteNovo.Uf));
            Assert.Empty(ufMinuscula);
        }
    }

    [Fact]
    public async Task Os_campos_do_endereco_e_as_observacoes_tem_limite_de_tamanho()
    {
        var (ambiente, validador) = await CriarAsync();
        using (ambiente)
        {
            var problemas = validador.Validar(
                ClientesDeTeste.Valido() with
                {
                    Logradouro = new string('R', 256),
                    Numero = new string('9', 21),
                    Complemento = new string('C', 256),
                    Bairro = new string('B', 256),
                    Cidade = new string('M', 256),
                    Observacoes = new string('O', 2001),
                });

            Assert.Equal(
                [CamposDoClienteNovo.Logradouro, CamposDoClienteNovo.Numero, CamposDoClienteNovo.Complemento, CamposDoClienteNovo.Bairro, CamposDoClienteNovo.Cidade, CamposDoClienteNovo.Observacoes],
                Campos(problemas));
            Assert.Equal("O campo observações deve ter no máximo 2.000 caracteres.", Mensagem(problemas, CamposDoClienteNovo.Observacoes));
        }
    }

    [Fact]
    public async Task A_regiao_e_obrigatoria_existe_e_precisa_estar_ativa()
    {
        var (ambiente, validador) = await CriarAsync();
        using (ambiente)
        {
            ambiente.ExecutarSql("UPDATE regioes SET ativo = 0 WHERE id = 3;");

            var inexistente = validador.Validar(ClientesDeTeste.Valido() with { RegiaoId = 99 });
            var inativa = validador.Validar(ClientesDeTeste.Valido() with { RegiaoId = 3 });
            var ativa = validador.Validar(ClientesDeTeste.Valido() with { RegiaoId = 2 });

            Assert.Equal("A região escolhida não existe neste computador. Atualize os cadastros.", Mensagem(inexistente, CamposDoClienteNovo.Regiao));
            Assert.Equal("A região escolhida está inativa.", Mensagem(inativa, CamposDoClienteNovo.Regiao));
            Assert.Empty(ativa);
        }
    }

    [Fact]
    public async Task O_tipo_de_cobranca_e_opcional_mas_se_vier_precisa_existir_no_banco_local_e_estar_ativo()
    {
        var (ambiente, validador) = await CriarAsync();
        using (ambiente)
        {
            ambiente.ExecutarSql("UPDATE tipos_cobranca SET ativo = 0 WHERE id = 2;");

            var semTipo = validador.Validar(ClientesDeTeste.Valido() with { TipoCobrancaId = null, PlanoPagamentoId = null });
            var naoLiberado = validador.Validar(ClientesDeTeste.Valido() with { TipoCobrancaId = 99, PlanoPagamentoId = null });
            var inativo = validador.Validar(ClientesDeTeste.Valido() with { TipoCobrancaId = 2, PlanoPagamentoId = null });

            Assert.Empty(semTipo);
            Assert.Equal("O tipo de cobrança escolhido não está liberado para você.", Mensagem(naoLiberado, CamposDoClienteNovo.TipoCobranca));
            Assert.Equal("O tipo de cobrança escolhido está inativo.", Mensagem(inativo, CamposDoClienteNovo.TipoCobranca));
        }
    }

    [Fact]
    public async Task O_plano_fora_do_tipo_de_cobranca_e_um_problema_com_os_dois_nomes()
    {
        var (ambiente, validador) = await CriarAsync();
        using (ambiente)
        {
            // "Dinheiro" só vincula o plano "À vista"; "30 e 60 dias" é do "Boleto".
            var fora = validador.Validar(ClientesDeTeste.Valido() with { TipoCobrancaId = 1, PlanoPagamentoId = 2 });
            var dentro = validador.Validar(ClientesDeTeste.Valido() with { TipoCobrancaId = 2, PlanoPagamentoId = 2 });
            var semTipo = validador.Validar(ClientesDeTeste.Valido() with { TipoCobrancaId = null, PlanoPagamentoId = 2 });

            Assert.Equal("O plano \"30 e 60 dias\" não está vinculado ao tipo de cobrança \"Dinheiro\".", Mensagem(fora, CamposDoClienteNovo.PlanoPagamento));
            Assert.Empty(dentro);
            Assert.Empty(semTipo);
        }
    }

    [Fact]
    public async Task O_plano_precisa_existir_e_estar_ativo()
    {
        var (ambiente, validador) = await CriarAsync();
        using (ambiente)
        {
            ambiente.ExecutarSql("UPDATE planos_pagamento SET ativo = 0 WHERE id = 2;");

            var inexistente = validador.Validar(ClientesDeTeste.Valido() with { TipoCobrancaId = null, PlanoPagamentoId = 99 });
            var inativo = validador.Validar(ClientesDeTeste.Valido() with { TipoCobrancaId = null, PlanoPagamentoId = 2 });

            Assert.Equal("O plano de pagamento escolhido não existe neste computador. Atualize os cadastros.", Mensagem(inexistente, CamposDoClienteNovo.PlanoPagamento));
            Assert.Equal("O plano de pagamento escolhido está inativo.", Mensagem(inativo, CamposDoClienteNovo.PlanoPagamento));
        }
    }
}
