using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.Servicos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Consultas;
using Opusdom.Desktop.Core.Testes;

using Xunit;

namespace Opusdom.Desktop.App.Testes;

/// <summary>
/// As consultas de CNPJ, CEP e SEFAZ no formulário "Cadastrar cliente" (A9): os botões só com internet, o preenchimento que não apaga o digitado nem mexe nos
/// padrões do servidor, a cadeia silenciosa da SEFAZ, a lista de várias inscrições, os erros sem diálogo, "Consultando..." e o cancelamento ao fechar.
/// </summary>
public sealed class ConsultasDoClienteTestes
{

    /// <summary>O formulário aberto sobre o servidor de consultas falso, com os padrões (região 1, tipo 2, plano 2) já escolhidos.</summary>
    internal static async Task<(CadastroDoClienteViewModel Formulario, JanelaDeCadastroDeCliente Janela)> AbrirAsync(AmbienteDeApp ambiente, bool comConexao = true, Func<long?>? empresaDoPedido = null, bool pessoaJuridica = true)
    {
        ambiente.Clientes.Padroes = (1, 2, 2);
        await PedidosTestes.AbrirEmPedidosAsync(ambiente, comConexao: comConexao, comPermissaoDeClientes: true);
        var consultas = new AcessoAsConsultas(ambiente.Cadastros.Consultas, ambiente.Monitor, ExecutorDeInterface.Executar, empresaDoPedido);
        var formulario = new CadastroDoClienteViewModel(ambiente.Cadastros.ClientesPendentes, ambiente.Cadastros.Catalogo, consultas: consultas);
        if (pessoaJuridica)
        {
            formulario.PessoaFisica = false;
            formulario.Documento = ServidorDeConsultasFalso.CnpjDeDemonstracao;
        }

        var janela = new JanelaDeCadastroDeCliente(formulario);
        janela.Show();
        AuxiliarDeInterface.Assentar();

        return (formulario, janela);
    }

    internal static void IrParaAba(CadastroDoClienteViewModel formulario, int aba)
    {
        formulario.AbaSelecionada = aba;
        AuxiliarDeInterface.Assentar();
    }

    private static async Task EsperarAsync(Func<bool> condicao)
    {
        for (var tentativa = 0; tentativa < 500 && !condicao(); tentativa++)
        {
            AuxiliarDeInterface.Assentar();
            await Task.Delay(10);
        }

        AuxiliarDeInterface.Assentar();
        Assert.True(condicao(), "A condição não chegou a valer.");
    }

    private static void SemOcorrenciaNaSefaz(AmbienteDeApp ambiente) =>
        ambiente.Consultas.RespostaDaSefaz = (_, _) => ServidorDeConsultasFalso.Json(HttpStatusCode.OK, ServidorDeConsultasFalso.CorpoDaSefaz());

    // ---- só com internet ----

    [Fact]
    public async Task Sem_internet_os_tres_botoes_ficam_desativados_com_a_dica_e_o_formulario_continua_utilizavel()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente, comConexao: false);

            Assert.Equal(Opusdom.Desktop.Core.Conexao.EstadoDeConexao.SemConexao, ambiente.Monitor.Estado);
            Assert.True(janela.Achar<TextBlock>("AvisoDeConsultaOffline").IsEffectivelyVisible);
            Assert.Equal("Sem internet. A consulta precisa de conexão.", janela.Achar<TextBlock>("AvisoDeConsultaOffline").Text);
            var buscarCnpj = janela.Achar<Button>("BotaoBuscarCnpj");
            var consultarSefaz = janela.Achar<Button>("BotaoConsultarSefaz");
            Assert.False(buscarCnpj.IsEnabled);
            Assert.False(consultarSefaz.IsEnabled);
            Assert.Equal(CadastroDoClienteViewModel.TextoSemInternet, ToolTip.GetTip(buscarCnpj));
            Assert.Equal(CadastroDoClienteViewModel.TextoSemInternet, ToolTip.GetTip(consultarSefaz));

            IrParaAba(formulario, 1);
            var buscarCep = janela.Achar<Button>("BotaoBuscarCep");
            Assert.False(buscarCep.IsEnabled);
            Assert.Equal(CadastroDoClienteViewModel.TextoSemInternet, ToolTip.GetTip(buscarCep));

            // Os comandos também não chamam o servidor sem conexão.
            await formulario.BuscarCnpjCommand.ExecuteAsync(null);
            await formulario.BuscarCepCommand.ExecuteAsync(null);
            await formulario.ConsultarSefazCommand.ExecuteAsync(null);
            Assert.Empty(ambiente.Consultas.Recebidas);

            // Cadastrar à mão continua valendo, como na A7.
            formulario.Nome = "Comercial Rio Negro Ltda";
            formulario.Cadastrar();
            Assert.Equal(DesfechoDoFormularioDeCliente.Gravado, formulario.Resultado!.Desfecho);
            Assert.Single(ambiente.Cadastros.ClientesPendentes.Listar());

            janela.Close();
        });
    }

    [Fact]
    public async Task Com_internet_os_botoes_ativam_e_a_volta_da_conexao_reativa_na_hora()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente, comConexao: false);
            Assert.False(janela.Achar<Button>("BotaoBuscarCnpj").IsEnabled);

            ambiente.Monitor.RegistrarResultado(alcancou: true);
            await ambiente.AguardarCiclosAsync();
            AuxiliarDeInterface.Assentar();

            Assert.True(janela.Achar<Button>("BotaoBuscarCnpj").IsEnabled);
            Assert.True(janela.Achar<Button>("BotaoConsultarSefaz").IsEnabled);
            Assert.False(janela.Achar<TextBlock>("AvisoDeConsultaOffline").IsEffectivelyVisible);
            Assert.Equal("Buscar os dados do CNPJ na Receita Federal", ToolTip.GetTip(janela.Achar<Button>("BotaoBuscarCnpj")));
            IrParaAba(formulario, 1);
            Assert.True(janela.Achar<Button>("BotaoBuscarCep").IsEnabled);
            Assert.Equal("Buscar", janela.Achar<TextBlock>("TextoDoBotaoBuscarCep").Text);

            ambiente.Monitor.RegistrarResultado(alcancou: false);
            AuxiliarDeInterface.Assentar();
            Assert.False(janela.Achar<Button>("BotaoBuscarCep").IsEnabled);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_botao_do_CNPJ_so_aparece_para_pessoa_juridica_e_os_botoes_tem_nome_para_leitor_de_tela()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente, pessoaJuridica: false);

            Assert.True(formulario.PessoaFisica);
            Assert.False(janela.Achar<Button>("BotaoBuscarCnpj").IsEffectivelyVisible);
            Assert.True(janela.Achar<Button>("BotaoConsultarSefaz").IsEffectivelyVisible);

            formulario.PessoaFisica = false;
            AuxiliarDeInterface.Assentar();

            Assert.True(janela.Achar<Button>("BotaoBuscarCnpj").IsEffectivelyVisible);
            Assert.Equal("Buscar CNPJ na Receita Federal", Avalonia.Automation.AutomationProperties.GetName(janela.Achar<Button>("BotaoBuscarCnpj")));
            Assert.Equal("Consultar cadastro na SEFAZ", Avalonia.Automation.AutomationProperties.GetName(janela.Achar<Button>("BotaoConsultarSefaz")));
            IrParaAba(formulario, 1);
            Assert.Equal("Buscar endereço pelo CEP", Avalonia.Automation.AutomationProperties.GetName(janela.Achar<Button>("BotaoBuscarCep")));

            janela.Close();
        });
    }

    [Fact]
    public async Task Formulario_sem_consultas_ligadas_nao_mostra_os_botoes()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);
            var formulario = new CadastroDoClienteViewModel(ambiente.Cadastros.ClientesPendentes, ambiente.Cadastros.Catalogo);
            formulario.PessoaFisica = false;
            var janela = new JanelaDeCadastroDeCliente(formulario);
            janela.Show();
            AuxiliarDeInterface.Assentar();

            Assert.False(janela.Achar<Button>("BotaoBuscarCnpj").IsEffectivelyVisible);
            Assert.False(janela.Achar<Button>("BotaoConsultarSefaz").IsEffectivelyVisible);
            await formulario.BuscarCnpjCommand.ExecuteAsync(null);
            Assert.Empty(ambiente.Consultas.Recebidas);

            janela.Close();
        });
    }

    // ---- CNPJ ----

    [Fact]
    public async Task Buscar_o_CNPJ_preenche_os_campos_mostra_a_situacao_e_nao_mexe_nos_padroes_do_servidor()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            SemOcorrenciaNaSefaz(ambiente);
            formulario.Uf = "AM";
            formulario.Nome = string.Empty;

            await formulario.BuscarCnpjCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Comercial Rio Negro Ltda", formulario.Nome);
            Assert.Equal("Rio Negro Atacado", formulario.NomeFantasia);
            Assert.Equal("contato@rionegro.example.test", formulario.Email);
            Assert.Equal("(92) 3333-4444", formulario.Telefone);
            Assert.Equal("69010-000", formulario.Cep);
            Assert.Equal("Rua das Palmeiras", formulario.Logradouro);
            Assert.Equal("10", formulario.Numero);
            Assert.Equal("Sala 2", formulario.Complemento);
            Assert.Equal("Centro", formulario.Bairro);
            Assert.Equal("Manaus", formulario.Cidade);
            Assert.Equal("AM", formulario.Uf);
            Assert.Equal("Situação na Receita: ATIVA · Simples Nacional", janela.Achar<TextBlock>("SituacaoNaReceitaDoCliente").Text);
            Assert.True(janela.Achar<TextBlock>("SituacaoNaReceitaDoCliente").IsEffectivelyVisible);
            Assert.DoesNotContain("erro", janela.Achar<TextBlock>("SituacaoNaReceitaDoCliente").Classes);
            Assert.False(janela.Achar<TextBlock>("AvisoDaSituacaoNaReceitaDoCliente").IsEffectivelyVisible);

            // Região, tipo de cobrança e plano seguem os padrões de Parâmetros Gerais; nada foi gravado.
            Assert.Equal(1, formulario.RegiaoSelecionada?.Id);
            Assert.Equal(2, formulario.TipoSelecionado?.Id);
            Assert.Equal(2, formulario.PlanoSelecionado?.Id);
            Assert.Empty(ambiente.Cadastros.ClientesPendentes.Listar());
            var chamada = ambiente.Consultas.Recebidas[0];
            Assert.Equal("/api/mobile/v1/consultas/cnpj/11222333000181", chamada.Caminho);

            janela.Close();
        });
    }

    [Fact]
    public async Task Campo_vazio_na_resposta_nao_apaga_o_que_o_vendedor_digitou()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            SemOcorrenciaNaSefaz(ambiente);
            ambiente.Consultas.RespostaDoCnpj = (_, _) => ServidorDeConsultasFalso.Json(
                HttpStatusCode.OK,
                ServidorDeConsultasFalso.CorpoDoCnpj(razaoSocial: "Comercial Rio Negro Ltda", fantasia: string.Empty, telefone: string.Empty, email: string.Empty));
            formulario.NomeFantasia = "Fantasia Digitada";
            formulario.Email = "digitado@exemplo.test";
            formulario.Telefone = "(92) 99999-0000";
            formulario.Observacoes = "Obs do vendedor";

            await formulario.BuscarCnpjCommand.ExecuteAsync(null);

            Assert.Equal("Comercial Rio Negro Ltda", formulario.Nome);
            Assert.Equal("Fantasia Digitada", formulario.NomeFantasia);
            Assert.Equal("digitado@exemplo.test", formulario.Email);
            Assert.Equal("(92) 99999-0000", formulario.Telefone);
            Assert.Equal("Obs do vendedor", formulario.Observacoes);

            janela.Close();
        });
    }

    [Fact]
    public async Task CNPJ_com_situacao_irregular_aparece_em_vermelho_com_o_aviso_e_nao_bloqueia_o_cadastro()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            SemOcorrenciaNaSefaz(ambiente);
            ambiente.Consultas.RespostaDoCnpj = (_, _) => ServidorDeConsultasFalso.Json(HttpStatusCode.OK, ServidorDeConsultasFalso.CorpoDoCnpj(situacao: "BAIXADA", regime: "outros"));

            await formulario.BuscarCnpjCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Situação na Receita: BAIXADA · Fora do Simples Nacional", janela.Achar<TextBlock>("SituacaoNaReceitaDoCliente").Text);
            Assert.Contains("erro", janela.Achar<TextBlock>("SituacaoNaReceitaDoCliente").Classes);
            Assert.True(janela.Achar<TextBlock>("AvisoDaSituacaoNaReceitaDoCliente").IsEffectivelyVisible);
            Assert.StartsWith("O CNPJ está com situação BAIXADA na Receita Federal.", janela.Achar<TextBlock>("AvisoDaSituacaoNaReceitaDoCliente").Text, StringComparison.Ordinal);
            Assert.False(formulario.TemProblemas);

            janela.Close();
        });
    }

    [Fact]
    public async Task Mudar_o_documento_depois_de_consultar_apaga_o_texto_da_situacao()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            formulario.Uf = "AM";

            await formulario.BuscarCnpjCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();
            Assert.NotEqual(string.Empty, formulario.SituacaoNaReceita);
            Assert.NotEqual(string.Empty, formulario.SituacaoNaSefaz);

            // A máscara não muda o documento: a situação fica.
            formulario.Documento = "11.222.333/0001-81";
            Assert.NotEqual(string.Empty, formulario.SituacaoNaReceita);

            formulario.Documento = "11444777000161";
            AuxiliarDeInterface.Assentar();

            Assert.Equal(string.Empty, formulario.SituacaoNaReceita);
            Assert.Equal(string.Empty, formulario.SituacaoNaSefaz);
            Assert.False(janela.Achar<TextBlock>("SituacaoNaReceitaDoCliente").IsEffectivelyVisible);
            Assert.False(janela.Achar<TextBlock>("SituacaoNaSefazDoCliente").IsEffectivelyVisible);

            janela.Close();
        });
    }

    // ---- cadeia silenciosa da SEFAZ ----

    [Fact]
    public async Task Achar_o_CNPJ_com_UF_e_uma_ocorrencia_clara_preenche_IE_e_contribuinte_em_silencio()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            formulario.Uf = "AM";
            Assert.False(formulario.Contribuinte);

            await formulario.BuscarCnpjCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal("041234567", formulario.InscricaoEstadual);
            Assert.True(formulario.Contribuinte);
            Assert.Equal("Situação na SEFAZ-AM: Habilitado · Normal", janela.Achar<TextBlock>("SituacaoNaSefazDoCliente").Text);
            Assert.Equal(2, ambiente.Consultas.Recebidas.Count);
            Assert.Equal("?uf=AM&documento=11222333000181&empresa_id=2", ambiente.Consultas.Recebidas[1].Consulta);

            janela.Close();
        });
    }

    [Fact]
    public async Task Sem_UF_a_cadeia_nao_acontece()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            ambiente.Consultas.RespostaDoCnpj = (_, _) => ServidorDeConsultasFalso.Json(HttpStatusCode.OK, ServidorDeConsultasFalso.CorpoDoCnpj().Replace("\"uf\":\"AM\"", "\"uf\":\"\"", StringComparison.Ordinal));

            await formulario.BuscarCnpjCommand.ExecuteAsync(null);

            Assert.Equal(string.Empty, formulario.Uf);
            Assert.Single(ambiente.Consultas.Recebidas);
            Assert.Equal(string.Empty, formulario.InscricaoEstadual);

            janela.Close();
        });
    }

    public static TheoryData<string> DesfechosSilenciosDaSefaz => new()
    {
        "varias",
        "nenhuma",
        "erro_servico",
        "empresa_invalida",
        "nao_disponivel",
        "rede",
    };

    [Theory]
    [MemberData(nameof(DesfechosSilenciosDaSefaz))]
    public async Task Na_cadeia_qualquer_outro_desfecho_da_SEFAZ_nao_interrompe_nem_avisa(string desfecho)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            formulario.Uf = "AM";
            ambiente.Consultas.RespostaDaSefaz = desfecho switch
            {
                "varias" => (_, _) => ServidorDeConsultasFalso.Json(HttpStatusCode.OK, ServidorDeConsultasFalso.CorpoDaSefaz(ServidorDeConsultasFalso.Ocorrencia("1"), ServidorDeConsultasFalso.Ocorrencia("2"))),
                "nenhuma" => (_, _) => ServidorDeConsultasFalso.Json(HttpStatusCode.OK, ServidorDeConsultasFalso.CorpoDaSefaz()),
                "erro_servico" => (_, _) => ServidorDeConsultasFalso.Erro(HttpStatusCode.BadGateway, "erro_servico", "SEFAZ fora do ar"),
                "empresa_invalida" => (_, _) => ServidorDeConsultasFalso.Erro(HttpStatusCode.UnprocessableEntity, "empresa_invalida", "Selecione a empresa cujo certificado será usado na consulta à SEFAZ."),
                "nao_disponivel" => (_, _) => ServidorDeConsultasFalso.Json(HttpStatusCode.NotFound, """{"message":"Not Found"}"""),
                _ => (_, _) => throw new HttpRequestException("Rede simulada fora do ar."),
            };

            await formulario.BuscarCnpjCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            // O CNPJ preencheu; a SEFAZ não preencheu IE nem avisou nada, e não há lista nem diálogo.
            Assert.Equal("Comercial Rio Negro Ltda", formulario.Nome);
            Assert.Equal(string.Empty, formulario.InscricaoEstadual);
            Assert.False(formulario.Contribuinte);
            Assert.Equal(string.Empty, formulario.MensagemDaSefaz);
            Assert.Equal(string.Empty, formulario.MensagemDoCnpj);
            Assert.Equal(string.Empty, formulario.SituacaoNaSefaz);
            Assert.False(formulario.MostrarOcorrencias);
            Assert.Empty(ambiente.Dialogos.Confirmacoes);
            Assert.Empty(ambiente.Dialogos.Escolhas);

            janela.Close();
        });
    }

    // ---- CEP ----

    [Fact]
    public async Task Buscar_o_CEP_preenche_o_endereco_sem_apagar_o_complemento_digitado_e_Enter_no_campo_tambem_busca()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente, pessoaJuridica: false);
            formulario.Cep = "69010-000";
            formulario.Complemento = "Loja 3";
            formulario.Numero = "55";

            IrParaAba(formulario, 1);
            await formulario.BuscarCepCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Avenida das Acácias", formulario.Logradouro);
            Assert.Equal("Adrianópolis", formulario.Bairro);
            Assert.Equal("Manaus", formulario.Cidade);
            Assert.Equal("AM", formulario.Uf);
            Assert.Equal("Loja 3", formulario.Complemento);
            Assert.Equal("55", formulario.Numero);
            Assert.Equal("69010-000", formulario.Cep);
            Assert.Equal("/api/mobile/v1/consultas/cep/69010000", Assert.Single(ambiente.Consultas.Recebidas).Caminho);
            Assert.Equal(1, formulario.RegiaoSelecionada?.Id);

            // Enter no campo CEP busca de novo.
            formulario.Logradouro = string.Empty;
            janela.Achar<TextBox>("CampoCepDoCliente").Focus();
            janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await EsperarAsync(() => ambiente.Consultas.Recebidas.Count == 2 && formulario.Logradouro.Length > 0);

            Assert.Equal("Avenida das Acácias", formulario.Logradouro);
            Assert.Null(formulario.Resultado);

            janela.Close();
        });
    }

    [Fact]
    public async Task CEP_incompleto_mostra_o_erro_abaixo_do_campo_sem_chamar_o_servidor()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente, pessoaJuridica: false);
            formulario.Cep = "6901";
            IrParaAba(formulario, 1);

            await formulario.BuscarCepCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal("O CEP deve ter 8 dígitos.", janela.Achar<TextBlock>("MensagemDaConsultaDeCep").Text);
            Assert.True(janela.Achar<TextBlock>("MensagemDaConsultaDeCep").IsEffectivelyVisible);
            Assert.Empty(ambiente.Consultas.Recebidas);

            // Digitar de novo tira a mensagem.
            formulario.Cep = "69010-000";
            AuxiliarDeInterface.Assentar();
            Assert.False(janela.Achar<TextBlock>("MensagemDaConsultaDeCep").IsEffectivelyVisible);

            janela.Close();
        });
    }

    // ---- SEFAZ ("Sintegra") ----

    [Fact]
    public async Task Consultar_a_SEFAZ_com_uma_ocorrencia_preenche_IE_contribuinte_nome_e_endereco_e_mostra_a_situacao()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            formulario.Uf = "AM";

            Assert.Equal("Consultar SEFAZ-AM", janela.Achar<TextBlock>("TextoDoBotaoConsultarSefaz").Text);
            await formulario.ConsultarSefazCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal("041234567", formulario.InscricaoEstadual);
            Assert.True(formulario.Contribuinte);
            Assert.Equal("Comercial Rio Negro Ltda", formulario.Nome);
            Assert.Equal("Rua das Palmeiras", formulario.Logradouro);
            Assert.Equal("Situação na SEFAZ-AM: Habilitado · Normal", janela.Achar<TextBlock>("SituacaoNaSefazDoCliente").Text);
            Assert.DoesNotContain("erro", janela.Achar<TextBlock>("SituacaoNaSefazDoCliente").Classes);
            Assert.False(janela.Achar<TextBlock>("AvisoDaSituacaoNaSefazDoCliente").IsEffectivelyVisible);
            Assert.Equal(1, formulario.RegiaoSelecionada?.Id);
            Assert.Equal(2, formulario.TipoSelecionado?.Id);
            Assert.Equal(2, formulario.PlanoSelecionado?.Id);
            Assert.Empty(ambiente.Cadastros.ClientesPendentes.Listar());

            janela.Close();
        });
    }

    [Fact]
    public async Task Inscricao_nao_habilitada_aparece_em_vermelho_com_o_aviso_de_NF_e_denegada_e_desmarca_contribuinte()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            formulario.Uf = "AM";
            formulario.Contribuinte = true;
            ambiente.Consultas.RespostaDaSefaz = (_, _) => ServidorDeConsultasFalso.Json(
                HttpStatusCode.OK,
                ServidorDeConsultasFalso.CorpoDaSefaz(ServidorDeConsultasFalso.Ocorrencia(habilitado: false, situacao: "Suspenso")));

            await formulario.ConsultarSefazCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal("041234567", formulario.InscricaoEstadual);
            Assert.False(formulario.Contribuinte);
            Assert.Equal("Situação na SEFAZ-AM: Suspenso · Normal", janela.Achar<TextBlock>("SituacaoNaSefazDoCliente").Text);
            Assert.Contains("erro", janela.Achar<TextBlock>("SituacaoNaSefazDoCliente").Classes);
            Assert.Equal("NF-e para este destinatário pode ser denegada", janela.Achar<TextBlock>("AvisoDaSituacaoNaSefazDoCliente").Text);
            Assert.True(janela.Achar<TextBlock>("AvisoDaSituacaoNaSefazDoCliente").IsEffectivelyVisible);

            janela.Close();
        });
    }

    [Fact]
    public async Task Varias_ocorrencias_abrem_a_lista_sem_preencher_e_a_escolha_aplica_a_inscricao()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            formulario.Uf = "AM";
            ambiente.Consultas.RespostaDaSefaz = (_, _) => ServidorDeConsultasFalso.Json(
                HttpStatusCode.OK,
                ServidorDeConsultasFalso.CorpoDaSefaz(
                    ServidorDeConsultasFalso.Ocorrencia("041234567", municipio: "Manaus"),
                    ServidorDeConsultasFalso.Ocorrencia("049999999", habilitado: false, situacao: "Suspenso", municipio: "Itacoatiara")));

            await formulario.ConsultarSefazCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal(string.Empty, formulario.InscricaoEstadual);
            Assert.False(formulario.Contribuinte);
            Assert.True(janela.Achar<Border>("PainelDeOcorrenciasDaSefaz").IsEffectivelyVisible);
            var lista = janela.Achar<ListBox>("ListaDeOcorrenciasDaSefaz");
            Assert.Equal(["IE 041234567 · Habilitado · Manaus", "IE 049999999 · Suspenso · Itacoatiara"], formulario.OcorrenciasDaSefaz.Select(linha => linha.Texto).ToArray());
            Assert.Equal(2, lista.ItemCount);
            Assert.False(janela.Achar<Button>("BotaoUsarOcorrenciaDaSefaz").IsEnabled);

            lista.SelectedIndex = 1;
            AuxiliarDeInterface.Assentar();
            Assert.True(janela.Achar<Button>("BotaoUsarOcorrenciaDaSefaz").IsEnabled);
            janela.Achar<Button>("BotaoUsarOcorrenciaDaSefaz").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal("049999999", formulario.InscricaoEstadual);
            Assert.False(formulario.Contribuinte);
            Assert.False(janela.Achar<Border>("PainelDeOcorrenciasDaSefaz").IsEffectivelyVisible);
            Assert.Equal("Situação na SEFAZ-AM: Suspenso · Normal", formulario.SituacaoNaSefaz);

            janela.Close();
        });
    }

    [Fact]
    public async Task Fechar_a_lista_de_ocorrencias_nao_preenche_nada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            formulario.Uf = "AM";
            ambiente.Consultas.RespostaDaSefaz = (_, _) => ServidorDeConsultasFalso.Json(
                HttpStatusCode.OK,
                ServidorDeConsultasFalso.CorpoDaSefaz(ServidorDeConsultasFalso.Ocorrencia("1"), ServidorDeConsultasFalso.Ocorrencia("2")));
            await formulario.ConsultarSefazCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();
            Assert.True(formulario.MostrarOcorrencias);

            janela.Achar<Button>("BotaoDescartarOcorrenciasDaSefaz").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();

            Assert.False(formulario.MostrarOcorrencias);
            Assert.Equal(string.Empty, formulario.InscricaoEstadual);

            janela.Close();
        });
    }

    [Fact]
    public async Task Nenhuma_ocorrencia_mostra_o_texto_no_rodape_da_IE_sem_dialogo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            formulario.Uf = "AM";
            SemOcorrenciaNaSefaz(ambiente);

            await formulario.ConsultarSefazCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal("Nenhuma ocorrência encontrada para este documento nesta UF.", janela.Achar<TextBlock>("MensagemDaConsultaDaSefaz").Text);
            Assert.True(janela.Achar<TextBlock>("MensagemDaConsultaDaSefaz").IsEffectivelyVisible);
            Assert.Empty(ambiente.Dialogos.Confirmacoes);

            janela.Close();
        });
    }

    [Fact]
    public async Task A_SEFAZ_sem_UF_ou_com_documento_invalido_explica_sem_chamar_o_servidor()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);

            await formulario.ConsultarSefazCommand.ExecuteAsync(null);
            Assert.Equal("Informe a UF do endereço para consultar a SEFAZ.", formulario.MensagemDaSefaz);
            Assert.Equal("Consultar SEFAZ", formulario.TextoDoBotaoSefaz);

            formulario.Uf = "AM";
            formulario.Documento = "123";
            await formulario.ConsultarSefazCommand.ExecuteAsync(null);
            Assert.Equal("Informe um CPF ou CNPJ válido para consultar a SEFAZ.", formulario.MensagemDaSefaz);
            Assert.Empty(ambiente.Consultas.Recebidas);

            janela.Close();
        });
    }

    [Fact]
    public async Task A_SEFAZ_aceita_CPF_de_pessoa_fisica()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente, pessoaJuridica: false);
            formulario.Documento = "529.982.247-25";
            formulario.Uf = "AM";

            await formulario.ConsultarSefazCommand.ExecuteAsync(null);

            Assert.Equal("?uf=AM&documento=52998224725&empresa_id=2", Assert.Single(ambiente.Consultas.Recebidas).Consulta);
            Assert.Equal("041234567", formulario.InscricaoEstadual);

            janela.Close();
        });
    }

    // ---- empresa da consulta ----

    [Fact]
    public async Task A_empresa_da_consulta_e_a_do_pedido_e_sem_pedido_a_primeira_do_catalogo()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente, empresaDoPedido: () => 1);
            formulario.Uf = "AM";
            await formulario.ConsultarSefazCommand.ExecuteAsync(null);
            Assert.EndsWith("&empresa_id=1", ambiente.Consultas.Recebidas[^1].Consulta, StringComparison.Ordinal);
            janela.Close();

            using var outro = new AmbienteDeApp();
            var (semPedido, janelaDois) = await AbrirAsync(outro, empresaDoPedido: () => null);
            semPedido.Uf = "AM";
            await semPedido.ConsultarSefazCommand.ExecuteAsync(null);

            // "Loja Demonstração Filial" vem antes de "Loja Demonstração Matriz" na ordem alfabética do catálogo.
            Assert.EndsWith("&empresa_id=2", outro.Consultas.Recebidas[^1].Consulta, StringComparison.Ordinal);
            janelaDois.Close();
        });
    }

    [Fact]
    public async Task O_editor_do_pedido_abre_o_formulario_com_as_consultas_e_a_empresa_escolhida_no_pedido()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comConexao: true, comPermissaoDeClientes: true);
            janela.Achar<Button>("BotaoNovoPedido").Command!.Execute(null);
            AuxiliarDeInterface.Assentar();
            var editor = Assert.IsType<EditorDoPedidoViewModel>(inicial.Pedidos.Editor);
            await editor.AguardarAsync();
            editor.EmpresaSelecionada = editor.Empresas.First(opcao => opcao.Id == 1);
            ambiente.Dialogos.AoPesquisarPessoa = async modelo =>
            {
                modelo.Texto = "zzz sem resultado";
                await modelo.AguardarBuscaAsync();
                await modelo.CadastrarCommand.ExecuteAsync(null);
            };
            await editor.EscolherClienteCommand.ExecuteAsync(null);
            await editor.AguardarAsync();
            AuxiliarDeInterface.Assentar();

            var formulario = ambiente.Dialogos.UltimoFormularioDeCliente!;
            Assert.True(formulario.ConsultasDisponiveis);
            formulario.PessoaFisica = false;
            formulario.Documento = ServidorDeConsultasFalso.CnpjDeDemonstracao;
            formulario.Uf = "AM";
            await formulario.ConsultarSefazCommand.ExecuteAsync(null);
            Assert.EndsWith("&empresa_id=1", ambiente.Consultas.Recebidas[^1].Consulta, StringComparison.Ordinal);

            janela.Close();
        });
    }

    [Fact]
    public async Task Ao_corrigir_um_cliente_pendente_pela_tela_Clientes_as_consultas_tambem_estao_ligadas()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (janela, inicial) = await PedidosTestes.AbrirEmPedidosAsync(ambiente, comPermissaoDeClientes: true);
            inicial.IrParaClientes();
            await inicial.Clientes.AguardarBuscaAsync();
            AuxiliarDeInterface.Assentar();
            Assert.True(ambiente.Cadastros.ClientesPendentes.Criar(ClientesDeTeste.Valido(nome: "Zélia Moura")).Gravou);
            AuxiliarDeInterface.Assentar();
            await inicial.Clientes.AguardarBuscaAsync();
            AuxiliarDeInterface.Assentar();
            var item = inicial.Clientes.Resultados[0];
            Assert.True(item.TemSituacao);
            inicial.Clientes.Selecionado = item;
            AuxiliarDeInterface.Assentar();

            await inicial.Clientes.CorrigirSelecionadoCommand.ExecuteAsync(null);

            Assert.True(ambiente.Dialogos.UltimoFormularioDeCliente!.ConsultasDisponiveis);
            Assert.Equal("Corrigir cadastro do cliente", ambiente.Dialogos.UltimoFormularioDeCliente.Titulo);

            janela.Close();
        });
    }

    // ---- erros ----

    public static TheoryData<int, string, string, string> ErrosDoServidor => new()
    {
        { 422, "invalido", "CNPJ inválido", "CNPJ inválido" },
        { 404, "nao_encontrado", "CNPJ não encontrado", "CNPJ não encontrado" },
        { 429, "limite_atingido", "Limite de consultas atingido. Aguarde 1 minuto e tente novamente.", "Limite de consultas atingido. Aguarde 1 minuto e tente novamente." },
        { 502, "erro_servico", "Serviço de consulta indisponível. Tente de novo em instantes.", "Serviço de consulta indisponível. Tente de novo em instantes." },
    };

    [Theory]
    [MemberData(nameof(ErrosDoServidor))]
    public async Task O_erro_do_servidor_aparece_no_rodape_do_campo_sem_dialogo_e_sem_preencher(int status, string codigo, string mensagem, string esperado)
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            ambiente.Consultas.RespostaDoCnpj = (_, _) => ServidorDeConsultasFalso.Erro((HttpStatusCode)status, codigo, mensagem);

            await formulario.BuscarCnpjCommand.ExecuteAsync(null);
            AuxiliarDeInterface.Assentar();

            Assert.Equal(esperado, janela.Achar<TextBlock>("MensagemDaConsultaDeCnpj").Text);
            Assert.True(janela.Achar<TextBlock>("MensagemDaConsultaDeCnpj").IsEffectivelyVisible);
            Assert.Equal(string.Empty, formulario.Nome);
            Assert.Equal(string.Empty, formulario.SituacaoNaReceita);
            Assert.Empty(ambiente.Dialogos.Confirmacoes);
            Assert.Empty(ambiente.Dialogos.Escolhas);
            Assert.True(formulario.PodeBuscarCnpj, "O botão volta a funcionar depois do erro.");

            janela.Close();
        });
    }

    [Fact]
    public async Task Servidor_antigo_sem_a_rota_diz_que_a_consulta_ainda_nao_esta_disponivel()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            formulario.Uf = "AM";
            ambiente.Consultas.RespostaDoCnpj = (_, _) => ServidorDeConsultasFalso.Json(HttpStatusCode.NotFound, """{"message":"The route api/mobile/v1/consultas/cnpj/11222333000181 could not be found."}""");
            ambiente.Consultas.RespostaDaSefaz = (_, _) => ServidorDeConsultasFalso.Json(HttpStatusCode.MethodNotAllowed, """{"message":"The GET method is not supported for this route."}""");

            await formulario.BuscarCnpjCommand.ExecuteAsync(null);
            Assert.Equal("Esta consulta ainda não está disponível no seu servidor.", formulario.MensagemDoCnpj);
            Assert.DoesNotContain("route", formulario.MensagemDoCnpj, StringComparison.OrdinalIgnoreCase);

            await formulario.ConsultarSefazCommand.ExecuteAsync(null);
            Assert.Equal("Esta consulta ainda não está disponível no seu servidor.", formulario.MensagemDaSefaz);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_404_de_nao_encontrado_com_codigo_nao_vira_ainda_nao_esta_disponivel()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente, pessoaJuridica: false);
            formulario.Cep = "69010000";
            ambiente.Consultas.RespostaDoCep = (_, _) => ServidorDeConsultasFalso.Erro(HttpStatusCode.NotFound, "nao_encontrado", "CEP não encontrado");

            await formulario.BuscarCepCommand.ExecuteAsync(null);

            Assert.Equal("CEP não encontrado", formulario.MensagemDoCep);

            janela.Close();
        });
    }

    [Fact]
    public async Task Falha_de_rede_diz_que_nao_ha_conexao_com_o_servidor_sem_expor_detalhe()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            ambiente.Consultas.RespostaDoCnpj = (_, _) => throw new HttpRequestException("Falha em https://opusdom.app/api/mobile/v1/consultas/cnpj/11222333000181");

            await formulario.BuscarCnpjCommand.ExecuteAsync(null);

            Assert.Equal("Sem conexão com o servidor. Tente de novo.", formulario.MensagemDoCnpj);
            Assert.DoesNotContain("opusdom.app", formulario.MensagemDoCnpj, StringComparison.Ordinal);
            Assert.DoesNotContain(Ambiente.TokenDeTeste, formulario.MensagemDoCnpj, StringComparison.Ordinal);

            janela.Close();
        });
    }

    // ---- "Consultando...", repetição e fechamento ----

    [Fact]
    public async Task Consultando_desativa_o_botao_e_a_consulta_repetida_e_ignorada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            var liberar = new TaskCompletionSource();
            var chegou = new TaskCompletionSource();
            ambiente.Consultas.RespostaDoCnpj = async (_, _) =>
            {
                chegou.TrySetResult();
                await liberar.Task;

                return (await ServidorDeConsultasFalso.Json(HttpStatusCode.OK, ServidorDeConsultasFalso.CorpoDoCnpj()));
            };

            var primeira = formulario.BuscarCnpjCommand.ExecuteAsync(null);
            await chegou.Task.WaitAsync(TimeSpan.FromSeconds(10));
            AuxiliarDeInterface.Assentar();

            Assert.True(formulario.ConsultandoCnpj);
            Assert.False(janela.Achar<Button>("BotaoBuscarCnpj").IsEnabled);
            Assert.Equal("Consultando...", janela.Achar<TextBlock>("TextoDoBotaoBuscarCnpj").Text);
            await formulario.BuscarCnpjCommand.ExecuteAsync(null);
            Assert.Single(ambiente.Consultas.Recebidas);

            liberar.SetResult();
            await primeira.WaitAsync(TimeSpan.FromSeconds(10));
            AuxiliarDeInterface.Assentar();

            Assert.False(formulario.ConsultandoCnpj);
            Assert.True(janela.Achar<Button>("BotaoBuscarCnpj").IsEnabled);
            Assert.Equal("Buscar", janela.Achar<TextBlock>("TextoDoBotaoBuscarCnpj").Text);
            Assert.Equal("Comercial Rio Negro Ltda", formulario.Nome);
            Assert.Single(ambiente.Consultas.Recebidas, chamada => chamada.Caminho.Contains("/cnpj/", StringComparison.Ordinal));

            janela.Close();
        });
    }

    [Fact]
    public async Task Fechar_o_formulario_cancela_a_consulta_em_andamento_e_nao_preenche_campos_nem_escuta_mais_a_conexao()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            var chegou = new TaskCompletionSource();
            var cancelada = new TaskCompletionSource();
            ambiente.Consultas.RespostaDoCnpj = async (_, token) =>
            {
                chegou.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                catch (OperationCanceledException)
                {
                    cancelada.TrySetResult();
                    throw;
                }

                return new HttpResponseMessage(HttpStatusCode.OK);
            };

            var consulta = formulario.BuscarCnpjCommand.ExecuteAsync(null);
            await chegou.Task.WaitAsync(TimeSpan.FromSeconds(10));
            formulario.Cancelar();
            await cancelada.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await consulta.WaitAsync(TimeSpan.FromSeconds(10));
            AuxiliarDeInterface.Assentar();

            Assert.Equal(string.Empty, formulario.Nome);
            Assert.Equal(string.Empty, formulario.MensagemDoCnpj);
            Assert.Equal(string.Empty, formulario.SituacaoNaReceita);
            Assert.Equal(DesfechoDoFormularioDeCliente.Cancelado, formulario.Resultado!.Desfecho);

            // Fechado, o formulário não reage mais à conexão.
            var avisos = new List<string?>();
            formulario.PropertyChanged += (_, argumentos) => avisos.Add(argumentos.PropertyName);
            ambiente.Monitor.RegistrarResultado(alcancou: false);
            AuxiliarDeInterface.Assentar();
            Assert.DoesNotContain(nameof(CadastroDoClienteViewModel.EstaSemInternet), avisos);

            janela.Close();
        });
    }

    [Fact]
    public async Task Fechar_a_janela_pelo_X_tambem_cancela_a_consulta()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            var chegou = new TaskCompletionSource();
            var cancelada = new TaskCompletionSource();
            ambiente.Consultas.RespostaDoCep = async (_, token) =>
            {
                chegou.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                catch (OperationCanceledException)
                {
                    cancelada.TrySetResult();
                    throw;
                }

                return new HttpResponseMessage(HttpStatusCode.OK);
            };
            formulario.Cep = "69010000";

            var consulta = formulario.BuscarCepCommand.ExecuteAsync(null);
            await chegou.Task.WaitAsync(TimeSpan.FromSeconds(10));
            janela.Close();
            await cancelada.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await consulta.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(string.Empty, formulario.Logradouro);
            Assert.Equal(string.Empty, formulario.MensagemDoCep);
        });
    }

    [Fact]
    public async Task Resposta_de_um_documento_que_o_vendedor_ja_trocou_nao_preenche_nada()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            var liberar = new TaskCompletionSource();
            var chegou = new TaskCompletionSource();
            ambiente.Consultas.RespostaDoCnpj = async (_, _) =>
            {
                chegou.TrySetResult();
                await liberar.Task;

                return await ServidorDeConsultasFalso.Json(HttpStatusCode.OK, ServidorDeConsultasFalso.CorpoDoCnpj());
            };

            var consulta = formulario.BuscarCnpjCommand.ExecuteAsync(null);
            await chegou.Task.WaitAsync(TimeSpan.FromSeconds(10));
            formulario.Documento = "11444777000161";
            liberar.SetResult();
            await consulta.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(string.Empty, formulario.Nome);
            Assert.Equal(string.Empty, formulario.SituacaoNaReceita);

            janela.Close();
        });
    }

    [Fact]
    public async Task O_texto_dos_botoes_e_das_mensagens_do_formulario_nao_tem_travessao()
    {
        await SessaoDeInterface.Rodar(async () =>
        {
            using var ambiente = new AmbienteDeApp();
            var (formulario, janela) = await AbrirAsync(ambiente);
            formulario.Uf = "AM";
            ambiente.Consultas.RespostaDoCnpj = (_, _) => ServidorDeConsultasFalso.Json(HttpStatusCode.OK, ServidorDeConsultasFalso.CorpoDoCnpj(situacao: "SUSPENSA"));
            ambiente.Consultas.RespostaDaSefaz = (_, _) => ServidorDeConsultasFalso.Json(HttpStatusCode.OK, ServidorDeConsultasFalso.CorpoDaSefaz(ServidorDeConsultasFalso.Ocorrencia(habilitado: false, situacao: "Suspenso")));
            await formulario.BuscarCnpjCommand.ExecuteAsync(null);

            var textos = new[]
            {
                formulario.TextoDoBotaoDeCnpj, formulario.TextoDoBotaoDeCep, formulario.TextoDoBotaoSefaz, formulario.DicaDoBotaoDeCnpj, formulario.DicaDoBotaoDeCep, formulario.DicaDoBotaoSefaz,
                formulario.SituacaoNaReceita, formulario.AvisoDaSituacaoNaReceita, formulario.SituacaoNaSefaz, formulario.AvisoDaSituacaoNaSefaz, CadastroDoClienteViewModel.TextoSemInternet,
            };
            Assert.All(textos, texto =>
            {
                Assert.DoesNotContain('—', texto);
                Assert.DoesNotContain('–', texto);
            });

            janela.Close();
        });
    }
}
