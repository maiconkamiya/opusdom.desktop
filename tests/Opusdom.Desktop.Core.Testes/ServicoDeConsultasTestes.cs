using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Consultas;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>As consultas de CNPJ, CEP e SEFAZ (A9): normalização, conferência antes de chamar, leitura da resposta e tradução de cada erro do servidor.</summary>
public sealed class ServicoDeConsultasTestes
{
    private static (Ambiente Ambiente, ServidorDeConsultasFalso Servidor, ServicoDeConsultas Servico) Montar()
    {
        var ambiente = new Ambiente();

        return (ambiente, new ServidorDeConsultasFalso(ambiente.Manipulador), new ServicoDeConsultas(ambiente.Api));
    }

    // ---- normalização e rota ----

    [Theory]
    [InlineData("11.222.333/0001-81", "11222333000181")]
    [InlineData(" 11222333000181 ", "11222333000181")]
    [InlineData("12.abc.345/01de-35", "12ABC34501DE35")]
    public async Task O_CNPJ_vai_normalizado_em_maiusculas_sem_pontuacao_inclusive_o_alfanumerico(string digitado, string esperado)
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;

        var resultado = await servico.ConsultarCnpjAsync(digitado);

        Assert.True(resultado.Sucesso, resultado.Mensagem);
        var chamada = Assert.Single(servidor.Recebidas);
        Assert.Equal("GET", chamada.Metodo);
        Assert.Equal($"{ServidorDeConsultasFalso.Prefixo}/cnpj/{esperado}", chamada.Caminho);
    }

    [Fact]
    public async Task O_CEP_com_mascara_vai_so_com_os_digitos()
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;

        var resultado = await servico.ConsultarCepAsync("69010-000");

        Assert.True(resultado.Sucesso, resultado.Mensagem);
        Assert.Equal($"{ServidorDeConsultasFalso.Prefixo}/cep/69010000", Assert.Single(servidor.Recebidas).Caminho);
    }

    [Fact]
    public async Task A_SEFAZ_vai_com_a_UF_o_documento_normalizado_e_a_empresa()
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;

        var resultado = await servico.ConsultarCadastroSefazAsync(" am ", "11.222.333/0001-81", 7);

        Assert.True(resultado.Sucesso, resultado.Mensagem);
        var chamada = Assert.Single(servidor.Recebidas);
        Assert.Equal($"{ServidorDeConsultasFalso.Prefixo}/cadastro-sefaz", chamada.Caminho);
        Assert.Equal("?uf=AM&documento=11222333000181&empresa_id=7", chamada.Consulta);
    }

    [Fact]
    public async Task A_SEFAZ_aceita_CPF()
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;

        var resultado = await servico.ConsultarCadastroSefazAsync("AM", "529.982.247-25", 1);

        Assert.True(resultado.Sucesso, resultado.Mensagem);
        Assert.Equal("?uf=AM&documento=52998224725&empresa_id=1", Assert.Single(servidor.Recebidas).Consulta);
    }

    // ---- conferência antes de chamar ----

    [Theory]
    [InlineData("1122233300018")]
    [InlineData("11222333000182")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("112223330001811")]
    public async Task CNPJ_invalido_nao_chama_a_API(string? cnpj)
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;

        var resultado = await servico.ConsultarCnpjAsync(cnpj);

        Assert.False(resultado.Sucesso);
        Assert.Equal(FalhaDaConsulta.Invalido, resultado.Falha);
        Assert.Equal(ServicoDeConsultas.MensagemCnpjInvalido, resultado.Mensagem);
        Assert.Empty(servidor.Recebidas);
        Assert.Empty(ambiente.Manipulador.Requisicoes);
    }

    [Theory]
    [InlineData("6901000")]
    [InlineData("690100000")]
    [InlineData("")]
    [InlineData(null)]
    public async Task CEP_sem_8_digitos_nao_chama_a_API(string? cep)
    {
        var (ambiente, _, servico) = Montar();
        using var _ = ambiente;

        var resultado = await servico.ConsultarCepAsync(cep);

        Assert.Equal(FalhaDaConsulta.Invalido, resultado.Falha);
        Assert.Equal("O CEP deve ter 8 dígitos.", resultado.Mensagem);
        Assert.Empty(ambiente.Manipulador.Requisicoes);
    }

    [Theory]
    [InlineData("A", "11222333000181", 1L, ServicoDeConsultas.MensagemUfInvalida)]
    [InlineData("", "11222333000181", 1L, ServicoDeConsultas.MensagemUfInvalida)]
    [InlineData("A1", "11222333000181", 1L, ServicoDeConsultas.MensagemUfInvalida)]
    [InlineData("AM", "11222333000182", 1L, ServicoDeConsultas.MensagemDocumentoInvalido)]
    [InlineData("AM", "1234", 1L, ServicoDeConsultas.MensagemDocumentoInvalido)]
    [InlineData("AM", "", 1L, ServicoDeConsultas.MensagemDocumentoInvalido)]
    [InlineData("AM", "52998224726", 1L, ServicoDeConsultas.MensagemDocumentoInvalido)]
    [InlineData("AM", "11222333000181", null, ServicoDeConsultas.MensagemSemEmpresa)]
    public async Task SEFAZ_com_dado_invalido_nao_chama_a_API(string uf, string documento, long? empresa, string mensagem)
    {
        var (ambiente, _, servico) = Montar();
        using var _ = ambiente;

        var resultado = await servico.ConsultarCadastroSefazAsync(uf, documento, empresa);

        Assert.False(resultado.Sucesso);
        Assert.Equal(mensagem, resultado.Mensagem);
        Assert.Empty(ambiente.Manipulador.Requisicoes);
    }

    // ---- leitura da resposta ----

    [Fact]
    public async Task O_CNPJ_le_os_campos_e_ignora_os_que_o_app_nao_usa()
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;
        servidor.RespostaDoCnpj = (_, _) => ServidorDeConsultasFalso.Json(
            HttpStatusCode.OK,
            """{"data":{"cnpj":"11222333000181","razao_social":"Comercial Rio Negro Ltda","nome_fantasia":null,"situacao":"ATIVA","regime_rfb":null,"numero":10,"campo_novo":{"a":1},"municipio_id":1303,"uf":"AM"}}""");

        var resultado = await servico.ConsultarCnpjAsync(ServidorDeConsultasFalso.CnpjDeDemonstracao);

        Assert.True(resultado.Sucesso, resultado.Mensagem);
        var consulta = resultado.Valor;
        Assert.Equal("Comercial Rio Negro Ltda", consulta.RazaoSocial);
        Assert.Equal(string.Empty, consulta.NomeFantasia);
        Assert.Equal(string.Empty, consulta.RegimeRfb);
        Assert.Equal("10", consulta.Numero);
        Assert.Equal("AM", consulta.Uf);
        Assert.Equal(string.Empty, consulta.Telefone);
    }

    [Fact]
    public async Task A_SEFAZ_le_as_ocorrencias()
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;
        servidor.RespostaDaSefaz = (_, _) => ServidorDeConsultasFalso.Json(
            HttpStatusCode.OK,
            ServidorDeConsultasFalso.CorpoDaSefaz(ServidorDeConsultasFalso.Ocorrencia("041234567"), ServidorDeConsultasFalso.Ocorrencia("049999999", habilitado: false, situacao: "Suspenso", municipio: "Itacoatiara")));

        var resultado = await servico.ConsultarCadastroSefazAsync("AM", ServidorDeConsultasFalso.CnpjDeDemonstracao, 1);

        Assert.True(resultado.Sucesso, resultado.Mensagem);
        Assert.Equal(["041234567", "049999999"], resultado.Valor.Ocorrencias.Select(ocorrencia => ocorrencia.Ie).ToArray());
        Assert.True(resultado.Valor.Ocorrencias[0].Habilitado);
        Assert.False(resultado.Valor.Ocorrencias[1].Habilitado);
        Assert.Equal("Itacoatiara", resultado.Valor.Ocorrencias[1].Municipio);
    }

    [Fact]
    public async Task Resposta_de_sucesso_sem_data_vira_erro_sem_mostrar_o_corpo()
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;
        servidor.RespostaDoCep = (_, _) => ServidorDeConsultasFalso.Json(HttpStatusCode.OK, """{"segredo":"x"}""");

        var resultado = await servico.ConsultarCepAsync("69010000");

        Assert.False(resultado.Sucesso);
        Assert.Equal(FalhaDaConsulta.Outra, resultado.Falha);
        Assert.DoesNotContain("segredo", resultado.Mensagem, StringComparison.Ordinal);
    }

    // ---- erros do servidor ----

    public static TheoryData<int, string, string, FalhaDaConsulta> ErrosDoServidor => new()
    {
        { 422, "invalido", "CNPJ inválido", FalhaDaConsulta.Invalido },
        { 404, "nao_encontrado", "CNPJ não encontrado", FalhaDaConsulta.NaoEncontrado },
        { 429, "limite_atingido", "Limite de consultas atingido. Aguarde 1 minuto e tente novamente.", FalhaDaConsulta.LimiteAtingido },
        { 422, "empresa_invalida", "Selecione a empresa cujo certificado será usado na consulta à SEFAZ.", FalhaDaConsulta.EmpresaInvalida },
        { 502, "erro_servico", "Serviço de consulta indisponível. Tente de novo em instantes.", FalhaDaConsulta.ErroNoServico },
    };

    [Theory]
    [MemberData(nameof(ErrosDoServidor))]
    public async Task Cada_codigo_de_erro_do_servidor_mostra_a_mensagem_dele(int status, string codigo, string mensagem, FalhaDaConsulta falha)
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;
        servidor.RespostaDoCnpj = (_, _) => ServidorDeConsultasFalso.Erro((HttpStatusCode)status, codigo, mensagem);

        var resultado = await servico.ConsultarCnpjAsync(ServidorDeConsultasFalso.CnpjDeDemonstracao);

        Assert.False(resultado.Sucesso);
        Assert.Equal(falha, resultado.Falha);
        Assert.Equal(mensagem, resultado.Mensagem);
    }

    [Fact]
    public async Task O_erro_da_SEFAZ_com_a_mensagem_do_servico_aparece_como_veio()
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;
        servidor.RespostaDaSefaz = (_, _) => ServidorDeConsultasFalso.Erro(HttpStatusCode.BadGateway, "erro_servico", "SEFAZ-AM: serviço paralisado temporariamente.");

        var resultado = await servico.ConsultarCadastroSefazAsync("AM", ServidorDeConsultasFalso.CnpjDeDemonstracao, 1);

        Assert.Equal(FalhaDaConsulta.ErroNoServico, resultado.Falha);
        Assert.Equal("SEFAZ-AM: serviço paralisado temporariamente.", resultado.Mensagem);
    }

    [Fact]
    public async Task Codigo_conhecido_sem_mensagem_usa_o_texto_padrao_do_codigo()
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;
        servidor.RespostaDoCnpj = (_, _) => ServidorDeConsultasFalso.Json(HttpStatusCode.NotFound, """{"codigo":"nao_encontrado"}""");

        var resultado = await servico.ConsultarCnpjAsync(ServidorDeConsultasFalso.CnpjDeDemonstracao);

        Assert.Equal(FalhaDaConsulta.NaoEncontrado, resultado.Falha);
        Assert.Equal("Nenhum resultado encontrado.", resultado.Mensagem);
    }

    [Theory]
    [InlineData(404)]
    [InlineData(405)]
    public async Task Resposta_sem_codigo_em_404_ou_405_vira_ainda_nao_esta_disponivel_no_seu_servidor(int status)
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;
        servidor.RespostaDoCep = (_, _) => ServidorDeConsultasFalso.Json((HttpStatusCode)status, """{"message":"The route api/mobile/v1/consultas/cep/69010000 could not be found."}""");

        var resultado = await servico.ConsultarCepAsync("69010000");

        Assert.Equal(FalhaDaConsulta.NaoDisponivel, resultado.Falha);
        Assert.Equal("Esta consulta ainda não está disponível no seu servidor.", resultado.Mensagem);
        Assert.DoesNotContain("route", resultado.Mensagem, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task O_404_de_nao_encontrado_com_codigo_nunca_vira_ainda_nao_esta_disponivel()
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;
        servidor.RespostaDoCep = (_, _) => ServidorDeConsultasFalso.Erro(HttpStatusCode.NotFound, "nao_encontrado", "CEP não encontrado");

        var resultado = await servico.ConsultarCepAsync("69010000");

        Assert.Equal(FalhaDaConsulta.NaoEncontrado, resultado.Falha);
        Assert.Equal("CEP não encontrado", resultado.Mensagem);
    }

    [Theory]
    [InlineData(401, FalhaDaConsulta.SessaoVencida, ServicoDeConsultas.MensagemSessaoVencida)]
    [InlineData(403, FalhaDaConsulta.SemPermissao, ServicoDeConsultas.MensagemSemPermissao)]
    [InlineData(500, FalhaDaConsulta.Outra, "O servidor não conseguiu atender agora. Tente novamente em instantes.")]
    [InlineData(429, FalhaDaConsulta.LimiteAtingido, "Muitas tentativas, tente em instantes.")]
    public async Task Erros_sem_codigo_viram_o_texto_do_app_sem_expor_o_corpo(int status, FalhaDaConsulta falha, string mensagem)
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;
        servidor.RespostaDoCnpj = (_, _) => ServidorDeConsultasFalso.Json((HttpStatusCode)status, """{"message":"Server Error em /var/www/app/Http/Controller.php"}""");

        var resultado = await servico.ConsultarCnpjAsync(ServidorDeConsultasFalso.CnpjDeDemonstracao);

        Assert.Equal(falha, resultado.Falha);
        Assert.Equal(mensagem, resultado.Mensagem);
        Assert.DoesNotContain("/var/www", resultado.Mensagem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_mensagem_do_servidor_e_limitada_a_300_caracteres()
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;
        servidor.RespostaDoCnpj = (_, _) => ServidorDeConsultasFalso.Erro(HttpStatusCode.BadGateway, "erro_servico", new string('x', 900));

        var resultado = await servico.ConsultarCnpjAsync(ServidorDeConsultasFalso.CnpjDeDemonstracao);

        Assert.Equal(300, resultado.Mensagem.Length);
    }

    // ---- rede, cancelamento e segredo ----

    [Fact]
    public async Task Falha_de_rede_vira_sem_conexao_com_o_servidor()
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;
        servidor.RespostaDoCnpj = (_, _) => throw new HttpRequestException("Rede simulada fora do ar: https://opusdom.app/segredo");

        var resultado = await servico.ConsultarCnpjAsync(ServidorDeConsultasFalso.CnpjDeDemonstracao);

        Assert.Equal(FalhaDaConsulta.SemConexao, resultado.Falha);
        Assert.Equal("Sem conexão com o servidor. Tente de novo.", resultado.Mensagem);
        Assert.DoesNotContain("opusdom.app", resultado.Mensagem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tempo_esgotado_tambem_vira_sem_conexao()
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;
        servidor.RespostaDaSefaz = (_, _) => throw new TaskCanceledException("Tempo esgotado simulado.");

        var resultado = await servico.ConsultarCadastroSefazAsync("AM", ServidorDeConsultasFalso.CnpjDeDemonstracao, 1);

        Assert.Equal(FalhaDaConsulta.SemConexao, resultado.Falha);
    }

    [Fact]
    public async Task Cancelar_devolve_cancelada_sem_mensagem()
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;
        using var cancelamento = new CancellationTokenSource();
        var chegou = new TaskCompletionSource();
        servidor.RespostaDoCnpj = async (_, token) =>
        {
            chegou.SetResult();
            await Task.Delay(Timeout.Infinite, token);

            return new HttpResponseMessage(HttpStatusCode.OK);
        };

        var tarefa = servico.ConsultarCnpjAsync(ServidorDeConsultasFalso.CnpjDeDemonstracao, cancelamento.Token);
        await chegou.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await cancelamento.CancelAsync();
        var resultado = await tarefa.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(FalhaDaConsulta.Cancelada, resultado.Falha);
        Assert.Equal(string.Empty, resultado.Mensagem);
    }

    [Fact]
    public async Task O_token_nunca_aparece_na_mensagem_nem_no_texto_do_resultado()
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;
        ambiente.Cofre.Gravar(Opusdom.Desktop.Core.Sessao.ServicoDeSessao.ChaveDoToken, Ambiente.TokenDeTeste);
        servidor.RespostaDoCnpj = (requisicao, _) => ServidorDeConsultasFalso.Erro(HttpStatusCode.UnprocessableEntity, "invalido", "CNPJ inválido");

        var resultado = await servico.ConsultarCnpjAsync(ServidorDeConsultasFalso.CnpjDeDemonstracao);

        Assert.Equal($"Bearer {Ambiente.TokenDeTeste}", Assert.Single(servidor.Recebidas).Cabecalhos["Authorization"]);
        Assert.DoesNotContain(Ambiente.TokenDeTeste, resultado.Mensagem, StringComparison.Ordinal);
        Assert.DoesNotContain(Ambiente.TokenDeTeste, resultado.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task O_401_com_token_avisa_a_sessao_vencida_e_mostra_o_texto_do_app()
    {
        var (ambiente, servidor, servico) = Montar();
        using var _ = ambiente;
        ambiente.Cofre.Gravar(Opusdom.Desktop.Core.Sessao.ServicoDeSessao.ChaveDoToken, Ambiente.TokenDeTeste);
        var avisos = 0;
        ambiente.Api.SessaoVencida += () => avisos++;
        servidor.RespostaDoCep = (_, _) => ServidorDeConsultasFalso.Json(HttpStatusCode.Unauthorized, """{"message":"Unauthenticated."}""");

        var resultado = await servico.ConsultarCepAsync("69010000");

        Assert.Equal(1, avisos);
        Assert.Equal(FalhaDaConsulta.SessaoVencida, resultado.Falha);
        Assert.Equal("Sua sessão venceu. Entre de novo.", resultado.Mensagem);
    }
}
