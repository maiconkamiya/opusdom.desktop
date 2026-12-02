using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Consultas;
using Opusdom.Desktop.Core.Pedidos;

namespace Opusdom.Desktop.App.ViewModels;

/// <summary>Como o formulário "Cadastrar cliente" terminou.</summary>
public enum DesfechoDoFormularioDeCliente
{
    /// <summary>O vendedor cancelou (botão, Esc ou fechar a janela).</summary>
    Cancelado,

    /// <summary>O cliente foi gravado neste computador (<see cref="ResultadoDoFormularioDeCliente.IdDoCliente"/> é o id local).</summary>
    Gravado,

    /// <summary>O documento já existia e o vendedor escolheu usar o cadastro existente (<see cref="ResultadoDoFormularioDeCliente.IdDoCliente"/> é o dele).</summary>
    UsouOExistente,
}

/// <summary>O que o formulário "Cadastrar cliente" devolve a quem o abriu.</summary>
/// <param name="Desfecho">Como terminou.</param>
/// <param name="IdDoCliente">O id do cliente gravado ou escolhido; 0 se foi cancelado.</param>
public sealed record ResultadoDoFormularioDeCliente(DesfechoDoFormularioDeCliente Desfecho, long IdDoCliente = 0)
{
    /// <summary>O formulário foi cancelado.</summary>
    public static ResultadoDoFormularioDeCliente Cancelado { get; } = new(DesfechoDoFormularioDeCliente.Cancelado);
}

/// <summary>Uma inscrição estadual da lista que a SEFAZ devolveu, para o vendedor escolher.</summary>
/// <param name="Ocorrencia">A inscrição.</param>
/// <param name="Texto">"IE 041234567 · Habilitado · Manaus".</param>
public sealed record LinhaDeOcorrenciaDaSefaz(OcorrenciaDoCadastroSefaz Ocorrencia, string Texto)
{
    /// <inheritdoc />
    public override string ToString() => Texto;
}

/// <summary>Uma linha do resumo de problemas do formulário.</summary>
/// <param name="Campo">O campo (ver <see cref="CamposDoClienteNovo"/>).</param>
/// <param name="Texto">"Rótulo: mensagem".</param>
public sealed record ProblemaDoFormularioDeCliente(string Campo, string Texto);

/// <summary>
/// O formulário "Cadastrar cliente" (e a correção de um cliente que o servidor ainda não aceitou): três abas (Identificação, Contato e endereço,
/// Configurações), com região, tipo de cobrança e plano já escolhidos pelos padrões do servidor. Confere as regras do <see cref="ValidadorDoClienteNovo"/>
/// ao cadastrar, mostra o erro de cada campo e o resumo, e leva o vendedor à aba e ao campo do problema. Não grava nada no servidor: grava neste computador
/// e o envio cuida do resto. Com <see cref="AcessoAsConsultas"/>, os botões "Buscar" (CNPJ e CEP) e "Consultar SEFAZ" preenchem campos pelo servidor, só com
/// internet: o formulário continua inteiro utilizável sem conexão, digitando tudo à mão. A consulta preenche só o que traz (valor vazio não apaga o digitado) e
/// nunca mexe em região, tipo de cobrança nem plano; ela não grava nada, o vendedor revisa e usa "Cadastrar".
/// </summary>
public sealed partial class CadastroDoClienteViewModel : ObservableObject, IDisposable
{
    /// <summary>A dica dos botões de consulta e o aviso do formulário quando não há conexão.</summary>
    public const string TextoSemInternet = "Sem internet. A consulta precisa de conexão.";

    /// <summary>A mensagem da consulta na SEFAZ que não achou o documento.</summary>
    public const string TextoSemOcorrencias = ServicoDeConsultas.MensagemSemOcorrencias;

    private static readonly IReadOnlyDictionary<string, string> CampoDaPropriedade = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [nameof(PessoaFisica)] = CamposDoClienteNovo.Documento,
        [nameof(Documento)] = CamposDoClienteNovo.Documento,
        [nameof(Nome)] = CamposDoClienteNovo.Nome,
        [nameof(NomeFantasia)] = CamposDoClienteNovo.NomeFantasia,
        [nameof(InscricaoEstadual)] = CamposDoClienteNovo.InscricaoEstadual,
        [nameof(Email)] = CamposDoClienteNovo.Email,
        [nameof(Telefone)] = CamposDoClienteNovo.Telefone,
        [nameof(TelefoneAlternativo)] = CamposDoClienteNovo.TelefoneAlternativo,
        [nameof(Cep)] = CamposDoClienteNovo.Cep,
        [nameof(Logradouro)] = CamposDoClienteNovo.Logradouro,
        [nameof(Numero)] = CamposDoClienteNovo.Numero,
        [nameof(Complemento)] = CamposDoClienteNovo.Complemento,
        [nameof(Bairro)] = CamposDoClienteNovo.Bairro,
        [nameof(Cidade)] = CamposDoClienteNovo.Cidade,
        [nameof(Uf)] = CamposDoClienteNovo.Uf,
        [nameof(RegiaoSelecionada)] = CamposDoClienteNovo.Regiao,
        [nameof(TipoSelecionado)] = CamposDoClienteNovo.TipoCobranca,
        [nameof(PlanoSelecionado)] = CamposDoClienteNovo.PlanoPagamento,
        [nameof(Observacoes)] = CamposDoClienteNovo.Observacoes,
    };

    private readonly RepositorioDeClientesPendentes _repositorio;
    private readonly CatalogoLocal _catalogo;
    private readonly ClientePendente? _emEdicao;
    private readonly IReadOnlyList<TipoDeCobrancaLocal> _tipos;
    private readonly IReadOnlyList<PlanoDePagamentoLocal> _planos;
    private readonly AcessoAsConsultas? _consultas;
    private readonly Action<Action> _naInterface;
    private readonly CancellationTokenSource _cancelamento = new();
    private Dictionary<string, string> _erros = [];
    private bool _montandoOpcoes;
    private bool _encerrado;
    private string? _documentoConsultado;

    /// <summary>Abre o formulário.</summary>
    /// <param name="repositorio">Os clientes cadastrados neste computador (valida e grava).</param>
    /// <param name="catalogo">Os cadastros locais (regiões, tipos de cobrança, planos e os padrões do cliente novo).</param>
    /// <param name="textoDigitado">O que o vendedor digitou na pesquisa: 11 ou 14 dígitos viram o CPF ou CNPJ (e escolhem o tipo); qualquer outro texto vira o nome.</param>
    /// <param name="emEdicao">O cliente pendente ou recusado que está sendo corrigido; <c>null</c> num cadastro novo.</param>
    /// <param name="consultas">Liga os botões de consulta de CNPJ, CEP e SEFAZ; <c>null</c> deixa o formulário sem eles.</param>
    public CadastroDoClienteViewModel(RepositorioDeClientesPendentes repositorio, CatalogoLocal catalogo, string? textoDigitado = null, ClientePendente? emEdicao = null, AcessoAsConsultas? consultas = null)
    {
        ArgumentNullException.ThrowIfNull(repositorio);
        ArgumentNullException.ThrowIfNull(catalogo);

        _repositorio = repositorio;
        _catalogo = catalogo;
        _emEdicao = emEdicao;
        _consultas = consultas;
        _naInterface = consultas?.NaInterface ?? (acao => acao());
        _tipos = catalogo.ListarTiposDeCobranca();
        _planos = catalogo.ListarPlanos();
        Regioes = [.. catalogo.ListarRegioes().Select(regiao => new OpcaoDeFiltro(regiao.Id, regiao.Nome))];
        TiposDeCobranca = [new OpcaoDeFiltro(null, "Nenhum"), .. _tipos.Select(tipo => new OpcaoDeFiltro(tipo.Id, tipo.Nome))];

        _montandoOpcoes = true;
        if (emEdicao is not null)
        {
            Carregar(emEdicao.Dados);
            MotivoDaRecusa = emEdicao.Situacao == SituacaoDoClientePendente.Recusado ? emEdicao.UltimoErro ?? string.Empty : string.Empty;
        }
        else
        {
            PreencherPeloTexto(textoDigitado);
            AplicarOsPadroes();
        }

        _montandoOpcoes = false;
        ReconstruirPlanos(PlanoSelecionado?.Id);
        if (consultas is not null)
        {
            consultas.Monitor.Alterado += AoMudarAConexao;
        }
    }

    /// <summary>Disparado quando o formulário deve fechar, com o resultado.</summary>
    public event Action<ResultadoDoFormularioDeCliente>? FecharSolicitado;

    /// <summary>Disparado quando um problema pede o foco num campo (o argumento é um valor de <see cref="CamposDoClienteNovo"/>).</summary>
    public event Action<string>? FocoSolicitado;

    /// <summary>O resultado depois que o formulário fechou; <c>null</c> enquanto está aberto.</summary>
    public ResultadoDoFormularioDeCliente? Resultado { get; private set; }

    /// <summary>O título da janela.</summary>
    public string Titulo => _emEdicao is null ? "Cadastrar cliente" : "Corrigir cadastro do cliente";

    /// <summary>O texto do botão principal.</summary>
    public string TextoDoBotaoPrincipal => _emEdicao is null ? "Cadastrar" : "Salvar correção";

    /// <summary>A frase que explica o que acontece depois de gravar.</summary>
    public string TextoDeApoio => "O cliente fica neste computador e é cadastrado no servidor quando houver conexão. Você já pode usá-lo em pedidos.";

    /// <summary>O motivo de o servidor ter recusado este cadastro (só ao corrigir um cliente recusado).</summary>
    public string MotivoDaRecusa { get; private set; } = string.Empty;

    /// <summary>Mostra o motivo da recusa.</summary>
    public bool TemMotivoDaRecusa => MotivoDaRecusa.Length > 0;

    /// <summary>As regiões ativas.</summary>
    public IReadOnlyList<OpcaoDeFiltro> Regioes { get; }

    /// <summary>Os tipos de cobrança ativos (mais "Nenhum").</summary>
    public IReadOnlyList<OpcaoDeFiltro> TiposDeCobranca { get; }

    /// <summary>Os planos que o tipo escolhido permite (todos os ativos se nenhum tipo foi escolhido), mais "Nenhum".</summary>
    [ObservableProperty]
    public partial IReadOnlyList<OpcaoDeFiltro> Planos { get; set; } = [];

    /// <summary>A aba aberta (0 Identificação, 1 Contato e endereço, 2 Configurações).</summary>
    [ObservableProperty]
    public partial int AbaSelecionada { get; set; }

    /// <summary>Pessoa física (senão, jurídica).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PessoaJuridica), nameof(RotuloDoDocumento), nameof(RotuloDoNome), nameof(PlaceholderDoDocumento), nameof(MostrarBuscaDeCnpj), nameof(PodeBuscarCnpj))]
    public partial bool PessoaFisica { get; set; } = true;

    /// <summary>O CPF ou CNPJ.</summary>
    [ObservableProperty]
    public partial string Documento { get; set; } = string.Empty;

    /// <summary>O nome completo ou a razão social.</summary>
    [ObservableProperty]
    public partial string Nome { get; set; } = string.Empty;

    /// <summary>O nome fantasia.</summary>
    [ObservableProperty]
    public partial string NomeFantasia { get; set; } = string.Empty;

    /// <summary>A inscrição estadual.</summary>
    [ObservableProperty]
    public partial string InscricaoEstadual { get; set; } = string.Empty;

    /// <summary>O e-mail.</summary>
    [ObservableProperty]
    public partial string Email { get; set; } = string.Empty;

    /// <summary>O telefone.</summary>
    [ObservableProperty]
    public partial string Telefone { get; set; } = string.Empty;

    /// <summary>O telefone alternativo.</summary>
    [ObservableProperty]
    public partial string TelefoneAlternativo { get; set; } = string.Empty;

    /// <summary>O CEP.</summary>
    [ObservableProperty]
    public partial string Cep { get; set; } = string.Empty;

    /// <summary>A rua.</summary>
    [ObservableProperty]
    public partial string Logradouro { get; set; } = string.Empty;

    /// <summary>O número.</summary>
    [ObservableProperty]
    public partial string Numero { get; set; } = string.Empty;

    /// <summary>O complemento.</summary>
    [ObservableProperty]
    public partial string Complemento { get; set; } = string.Empty;

    /// <summary>O bairro.</summary>
    [ObservableProperty]
    public partial string Bairro { get; set; } = string.Empty;

    /// <summary>A cidade.</summary>
    [ObservableProperty]
    public partial string Cidade { get; set; } = string.Empty;

    /// <summary>A UF.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoDoBotaoSefaz))]
    public partial string Uf { get; set; } = string.Empty;

    /// <summary>A região escolhida.</summary>
    [ObservableProperty]
    public partial OpcaoDeFiltro? RegiaoSelecionada { get; set; }

    /// <summary>O tipo de cobrança escolhido.</summary>
    [ObservableProperty]
    public partial OpcaoDeFiltro? TipoSelecionado { get; set; }

    /// <summary>O plano de pagamento escolhido.</summary>
    [ObservableProperty]
    public partial OpcaoDeFiltro? PlanoSelecionado { get; set; }

    /// <summary>É consumidor final.</summary>
    [ObservableProperty]
    public partial bool ConsumidorFinal { get; set; }

    /// <summary>É contribuinte do ICMS.</summary>
    [ObservableProperty]
    public partial bool Contribuinte { get; set; }

    /// <summary>As observações.</summary>
    [ObservableProperty]
    public partial string Observacoes { get; set; } = string.Empty;

    /// <summary>Os problemas da última conferência, em ordem das abas.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemProblemas), nameof(TextoDoResumoDeProblemas))]
    public partial IReadOnlyList<ProblemaDoFormularioDeCliente> Problemas { get; set; } = [];

    /// <summary>O cadastro que já tem o documento digitado (o vendedor pode usá-lo); <c>null</c> se o documento está livre.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemClienteExistente), nameof(TextoDoClienteExistente))]
    public partial ProblemaDoClienteNovo? ClienteExistente { get; set; }

    /// <summary>Pessoa jurídica (o contrário de <see cref="PessoaFisica"/>).</summary>
    public bool PessoaJuridica
    {
        get => !PessoaFisica;
        set => PessoaFisica = !value;
    }

    /// <summary>"CPF" ou "CNPJ".</summary>
    public string RotuloDoDocumento => PessoaFisica ? "CPF" : "CNPJ";

    /// <summary>"Nome completo" ou "Razão social".</summary>
    public string RotuloDoNome => PessoaFisica ? "Nome completo" : "Razão social";

    /// <summary>O texto de apoio do campo do documento.</summary>
    public string PlaceholderDoDocumento => PessoaFisica ? "000.000.000-00" : "00.000.000/0000-00";

    /// <summary>Há problemas na tela.</summary>
    public bool TemProblemas => Problemas.Count > 0;

    /// <summary>"Corrija 2 campos para cadastrar."</summary>
    public string TextoDoResumoDeProblemas => Problemas.Count == 1 ? "Corrija 1 campo para continuar." : $"Corrija {Problemas.Count} campos para continuar.";

    /// <summary>Existe um cadastro com o documento digitado.</summary>
    public bool TemClienteExistente => ClienteExistente is not null;

    /// <summary>"Já existe um cadastro com este CPF/CNPJ: Nome."</summary>
    public string TextoDoClienteExistente => ClienteExistente?.Mensagem ?? string.Empty;

    /// <summary>O erro do campo Documento.</summary>
    public string ErroDocumento => ErroDe(CamposDoClienteNovo.Documento);

    /// <summary>O erro do campo Nome.</summary>
    public string ErroNome => ErroDe(CamposDoClienteNovo.Nome);

    /// <summary>O erro do campo Nome fantasia.</summary>
    public string ErroNomeFantasia => ErroDe(CamposDoClienteNovo.NomeFantasia);

    /// <summary>O erro do campo Inscrição estadual.</summary>
    public string ErroInscricaoEstadual => ErroDe(CamposDoClienteNovo.InscricaoEstadual);

    /// <summary>O erro do campo E-mail.</summary>
    public string ErroEmail => ErroDe(CamposDoClienteNovo.Email);

    /// <summary>O erro do campo Telefone.</summary>
    public string ErroTelefone => ErroDe(CamposDoClienteNovo.Telefone);

    /// <summary>O erro do campo Telefone alternativo.</summary>
    public string ErroTelefoneAlternativo => ErroDe(CamposDoClienteNovo.TelefoneAlternativo);

    /// <summary>O erro do campo CEP.</summary>
    public string ErroCep => ErroDe(CamposDoClienteNovo.Cep);

    /// <summary>O erro do campo Logradouro.</summary>
    public string ErroLogradouro => ErroDe(CamposDoClienteNovo.Logradouro);

    /// <summary>O erro do campo Número.</summary>
    public string ErroNumero => ErroDe(CamposDoClienteNovo.Numero);

    /// <summary>O erro do campo Complemento.</summary>
    public string ErroComplemento => ErroDe(CamposDoClienteNovo.Complemento);

    /// <summary>O erro do campo Bairro.</summary>
    public string ErroBairro => ErroDe(CamposDoClienteNovo.Bairro);

    /// <summary>O erro do campo Cidade.</summary>
    public string ErroCidade => ErroDe(CamposDoClienteNovo.Cidade);

    /// <summary>O erro do campo UF.</summary>
    public string ErroUf => ErroDe(CamposDoClienteNovo.Uf);

    /// <summary>O erro do campo Região.</summary>
    public string ErroRegiao => ErroDe(CamposDoClienteNovo.Regiao);

    /// <summary>O erro do campo Tipo de cobrança.</summary>
    public string ErroTipoCobranca => ErroDe(CamposDoClienteNovo.TipoCobranca);

    /// <summary>O erro do campo Plano de pagamento.</summary>
    public string ErroPlanoPagamento => ErroDe(CamposDoClienteNovo.PlanoPagamento);

    /// <summary>O erro do campo Observações.</summary>
    public string ErroObservacoes => ErroDe(CamposDoClienteNovo.Observacoes);

    // ---- consultas de CNPJ, CEP e SEFAZ (A9) ----

    /// <summary>Há consultas ligadas ao formulário (os botões aparecem).</summary>
    public bool ConsultasDisponiveis => _consultas is not null;

    /// <summary>Não há conexão com o servidor: os botões de consulta ficam desativados.</summary>
    public bool EstaSemInternet => _consultas is not null && _consultas.Monitor.Estado == EstadoDeConexao.SemConexao;

    /// <summary>Mostra o aviso "Sem internet. A consulta precisa de conexão." no alto do formulário.</summary>
    public bool MostrarAvisoDeSemInternet => EstaSemInternet;

    /// <summary>O botão "Buscar" do CNPJ aparece (pessoa jurídica).</summary>
    public bool MostrarBuscaDeCnpj => ConsultasDisponiveis && PessoaJuridica;

    /// <summary>"Buscar" do CNPJ pode ser usado: pessoa jurídica, com conexão e sem outra consulta de CNPJ em andamento.</summary>
    public bool PodeBuscarCnpj => _consultas is not null && !EstaSemInternet && PessoaJuridica && !ConsultandoCnpj;

    /// <summary>"Buscar" do CEP pode ser usado: com conexão e sem outra consulta de CEP em andamento.</summary>
    public bool PodeBuscarCep => _consultas is not null && !EstaSemInternet && !ConsultandoCep;

    /// <summary>"Consultar SEFAZ" pode ser usado: com conexão e sem outra consulta à SEFAZ em andamento.</summary>
    public bool PodeConsultarSefaz => _consultas is not null && !EstaSemInternet && !ConsultandoSefaz;

    /// <summary>O texto do botão do CNPJ.</summary>
    public string TextoDoBotaoDeCnpj => ConsultandoCnpj ? "Consultando..." : "Buscar";

    /// <summary>O texto do botão do CEP.</summary>
    public string TextoDoBotaoDeCep => ConsultandoCep ? "Consultando..." : "Buscar";

    /// <summary>O texto do botão da SEFAZ: "Consultar SEFAZ-AM" (a UF do endereço, se já foi digitada).</summary>
    public string TextoDoBotaoSefaz => ConsultandoSefaz
        ? "Consultando..."
        : Uf.Trim().Length == 2 ? "Consultar SEFAZ-" + Uf.Trim().ToUpperInvariant() : "Consultar SEFAZ";

    /// <summary>A dica do botão do CNPJ.</summary>
    public string DicaDoBotaoDeCnpj => EstaSemInternet ? TextoSemInternet : "Buscar os dados do CNPJ na Receita Federal";

    /// <summary>A dica do botão do CEP.</summary>
    public string DicaDoBotaoDeCep => EstaSemInternet ? TextoSemInternet : "Buscar o endereço do CEP";

    /// <summary>A dica do botão da SEFAZ.</summary>
    public string DicaDoBotaoSefaz => EstaSemInternet ? TextoSemInternet : "Consultar o cadastro de contribuinte na SEFAZ da UF do endereço";

    /// <summary>Há uma consulta de CNPJ em andamento.</summary>
    [ObservableProperty]
    public partial bool ConsultandoCnpj { get; set; }

    /// <summary>Há uma consulta de CEP em andamento.</summary>
    [ObservableProperty]
    public partial bool ConsultandoCep { get; set; }

    /// <summary>Há uma consulta à SEFAZ em andamento.</summary>
    [ObservableProperty]
    public partial bool ConsultandoSefaz { get; set; }

    /// <summary>O erro da última consulta de CNPJ, mostrado abaixo do campo; vazio se não houve.</summary>
    [ObservableProperty]
    public partial string MensagemDoCnpj { get; set; } = string.Empty;

    /// <summary>O erro da última consulta de CEP, mostrado abaixo do campo; vazio se não houve.</summary>
    [ObservableProperty]
    public partial string MensagemDoCep { get; set; } = string.Empty;

    /// <summary>O erro (ou o "nenhuma ocorrência") da última consulta à SEFAZ, mostrado abaixo da inscrição estadual; vazio se não houve.</summary>
    [ObservableProperty]
    public partial string MensagemDaSefaz { get; set; } = string.Empty;

    /// <summary>"Situação na Receita: ATIVA · Simples Nacional" do CNPJ consultado; vazio sem consulta. Só é exibida: não é gravada nem enviada.</summary>
    [ObservableProperty]
    public partial string SituacaoNaReceita { get; set; } = string.Empty;

    /// <summary>A situação do CNPJ na Receita é diferente de ATIVA (o texto aparece em vermelho).</summary>
    [ObservableProperty]
    public partial bool SituacaoNaReceitaIrregular { get; set; }

    /// <summary>O aviso do CNPJ irregular (a SEFAZ rejeita nota para ele); vazio se está ativo.</summary>
    [ObservableProperty]
    public partial string AvisoDaSituacaoNaReceita { get; set; } = string.Empty;

    /// <summary>"Situação na SEFAZ-AM: Habilitado · Normal" da inscrição aplicada; vazio sem consulta. Só é exibida: não é gravada nem enviada.</summary>
    [ObservableProperty]
    public partial string SituacaoNaSefaz { get; set; } = string.Empty;

    /// <summary>A inscrição não está habilitada (o texto aparece em vermelho).</summary>
    [ObservableProperty]
    public partial bool SituacaoNaSefazIrregular { get; set; }

    /// <summary>"NF-e para este destinatário pode ser denegada" quando a inscrição não está habilitada; vazio se está.</summary>
    [ObservableProperty]
    public partial string AvisoDaSituacaoNaSefaz { get; set; } = string.Empty;

    /// <summary>As inscrições que a SEFAZ devolveu quando são várias, para o vendedor escolher; vazia fora desse caso.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MostrarOcorrencias))]
    public partial IReadOnlyList<LinhaDeOcorrenciaDaSefaz> OcorrenciasDaSefaz { get; set; } = [];

    /// <summary>A inscrição escolhida na lista.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PodeUsarOcorrencia))]
    public partial LinhaDeOcorrenciaDaSefaz? OcorrenciaSelecionada { get; set; }

    /// <summary>A lista de inscrições está aberta.</summary>
    public bool MostrarOcorrencias => OcorrenciasDaSefaz.Count > 0;

    /// <summary>"Usar esta inscrição" pode ser usado: há uma escolhida.</summary>
    public bool PodeUsarOcorrencia => OcorrenciaSelecionada is not null;

    /// <summary>Busca o CNPJ na Receita Federal e preenche nome, fantasia, e-mail, telefone e endereço (só o que veio). Com UF, encadeia a consulta à SEFAZ em silêncio.</summary>
    /// <returns>Conclui quando a consulta (e a cadeia) termina.</returns>
    [RelayCommand]
    public async Task BuscarCnpjAsync()
    {
        if (!PodeBuscarCnpj || _encerrado || _consultas is null)
        {
            return;
        }

        var documento = DocumentoDoConsumidor.Normalizar(Documento);
        MensagemDoCnpj = string.Empty;
        ConsultandoCnpj = true;
        ResultadoDaConsulta<ConsultaDeCnpj> resultado;
        try
        {
            resultado = await _consultas.Servico.ConsultarCnpjAsync(Documento, _cancelamento.Token);
        }
        finally
        {
            ConsultandoCnpj = false;
        }

        // O formulário fechou, ou o vendedor mudou o CNPJ enquanto a consulta corria: o resultado não vale mais.
        if (_encerrado || resultado.Falha == FalhaDaConsulta.Cancelada || documento != DocumentoDoConsumidor.Normalizar(Documento))
        {
            return;
        }

        if (!resultado.Sucesso)
        {
            MensagemDoCnpj = resultado.Mensagem;

            return;
        }

        var consulta = resultado.Valor;
        AplicarCampos(AplicadorDeConsultas.AplicarConsultaDeCnpj(Montar(), consulta));
        _documentoConsultado = documento;
        SituacaoNaReceita = TextosDasConsultas.SituacaoNaReceita(consulta);
        SituacaoNaReceitaIrregular = TextosDasConsultas.SituacaoIrregular(consulta.Situacao);
        AvisoDaSituacaoNaReceita = TextosDasConsultas.AvisoDaSituacaoNaReceita(consulta.Situacao);

        // Como no web: achou o CNPJ e há UF, tenta a SEFAZ sem interromper nem avisar (só preenche com uma ocorrência clara).
        if (Uf.Trim().Length > 0)
        {
            await ConsultarSefazAsync(silencioso: true);
        }
    }

    /// <summary>Busca o CEP e preenche logradouro, complemento (se vier), bairro, cidade e UF (só o que veio).</summary>
    /// <returns>Conclui quando a consulta termina.</returns>
    [RelayCommand]
    public async Task BuscarCepAsync()
    {
        if (!PodeBuscarCep || _encerrado || _consultas is null)
        {
            return;
        }

        var cep = ServicoDeConsultas.NormalizarCep(Cep);
        MensagemDoCep = string.Empty;
        ConsultandoCep = true;
        ResultadoDaConsulta<ConsultaDeCep> resultado;
        try
        {
            resultado = await _consultas.Servico.ConsultarCepAsync(Cep, _cancelamento.Token);
        }
        finally
        {
            ConsultandoCep = false;
        }

        if (_encerrado || resultado.Falha == FalhaDaConsulta.Cancelada || cep != ServicoDeConsultas.NormalizarCep(Cep))
        {
            return;
        }

        if (!resultado.Sucesso)
        {
            MensagemDoCep = resultado.Mensagem;

            return;
        }

        AplicarCampos(AplicadorDeConsultas.AplicarConsultaDeCep(Montar(), resultado.Valor));
    }

    /// <summary>Consulta o cadastro de contribuinte na SEFAZ da UF do endereço (o "Sintegra"): uma ocorrência preenche; várias abrem a lista para escolher.</summary>
    /// <returns>Conclui quando a consulta termina.</returns>
    [RelayCommand]
    public async Task ConsultarSefazAsync()
    {
        if (!PodeConsultarSefaz)
        {
            return;
        }

        await ConsultarSefazAsync(silencioso: false);
    }

    /// <summary>Aplica a inscrição escolhida na lista e fecha a lista.</summary>
    [RelayCommand]
    public void UsarOcorrenciaSelecionada()
    {
        if (OcorrenciaSelecionada is not { } linha || _encerrado)
        {
            return;
        }

        AplicarOcorrencia(linha.Ocorrencia, Uf);
    }

    /// <summary>Fecha a lista de inscrições sem escolher nenhuma.</summary>
    [RelayCommand]
    public void DescartarOcorrencias()
    {
        OcorrenciaSelecionada = null;
        OcorrenciasDaSefaz = [];
    }

    /// <summary>Cancela a consulta em andamento e para de ouvir a conexão (o formulário fechou).</summary>
    public void Dispose()
    {
        Encerrar();
        _cancelamento.Dispose();
    }

    partial void OnDocumentoChanged(string value)
    {
        MensagemDoCnpj = string.Empty;
        MensagemDaSefaz = string.Empty;
        if (_documentoConsultado is not null && DocumentoDoConsumidor.Normalizar(value) != _documentoConsultado)
        {
            // A situação vale para o documento que foi consultado: mudou o documento, o texto some.
            _documentoConsultado = null;
            SituacaoNaReceita = string.Empty;
            SituacaoNaReceitaIrregular = false;
            AvisoDaSituacaoNaReceita = string.Empty;
            SituacaoNaSefaz = string.Empty;
            SituacaoNaSefazIrregular = false;
            AvisoDaSituacaoNaSefaz = string.Empty;
        }

        if (OcorrenciasDaSefaz.Count > 0)
        {
            DescartarOcorrencias();
        }
    }

    partial void OnCepChanged(string value) => MensagemDoCep = string.Empty;

    partial void OnConsultandoCnpjChanged(bool value) => NotificarBotoesDeConsulta();

    partial void OnConsultandoCepChanged(bool value) => NotificarBotoesDeConsulta();

    partial void OnConsultandoSefazChanged(bool value) => NotificarBotoesDeConsulta();

    private async Task ConsultarSefazAsync(bool silencioso)
    {
        if (_consultas is null || _encerrado || ConsultandoSefaz)
        {
            return;
        }

        var documento = DocumentoDoConsumidor.Normalizar(Documento);
        var uf = Uf;
        var empresa = EmpresaDaConsulta();
        if (!silencioso)
        {
            MensagemDaSefaz = string.Empty;
            DescartarOcorrencias();
        }

        ConsultandoSefaz = true;
        ResultadoDaConsulta<ResultadoDoCadastroSefaz> resultado;
        try
        {
            resultado = await _consultas.Servico.ConsultarCadastroSefazAsync(uf, documento, empresa, _cancelamento.Token);
        }
        finally
        {
            ConsultandoSefaz = false;
        }

        if (_encerrado || resultado.Falha == FalhaDaConsulta.Cancelada || documento != DocumentoDoConsumidor.Normalizar(Documento) || uf != Uf)
        {
            return;
        }

        if (!resultado.Sucesso)
        {
            if (!silencioso)
            {
                MensagemDaSefaz = resultado.Mensagem;
            }

            return;
        }

        var ocorrencias = resultado.Valor.Ocorrencias;
        if (ocorrencias.Count == 1)
        {
            AplicarOcorrencia(ocorrencias[0], uf);

            return;
        }

        if (silencioso)
        {
            // Várias ocorrências ou nenhuma, em silêncio: não interrompe o preenchimento com uma pergunta que o vendedor não fez.
            return;
        }

        if (ocorrencias.Count == 0)
        {
            MensagemDaSefaz = TextoSemOcorrencias;

            return;
        }

        OcorrenciaSelecionada = null;
        OcorrenciasDaSefaz = [.. ocorrencias.Select(ocorrencia => new LinhaDeOcorrenciaDaSefaz(ocorrencia, TextosDasConsultas.LinhaDaOcorrencia(ocorrencia)))];
    }

    private void AplicarOcorrencia(OcorrenciaDoCadastroSefaz ocorrencia, string ufConsultada)
    {
        AplicarCampos(AplicadorDeConsultas.AplicarOcorrenciaDaSefaz(Montar(), ocorrencia));
        _documentoConsultado = DocumentoDoConsumidor.Normalizar(Documento);
        SituacaoNaSefaz = TextosDasConsultas.SituacaoNaSefaz(ocorrencia, ufConsultada);
        SituacaoNaSefazIrregular = !ocorrencia.Habilitado;
        AvisoDaSituacaoNaSefaz = ocorrencia.Habilitado ? string.Empty : TextosDasConsultas.AvisoDeNaoHabilitado;
        MensagemDaSefaz = string.Empty;
        DescartarOcorrencias();
    }

    /// <summary>
    /// Leva ao formulário só os campos que uma consulta pode preencher. Região, tipo de cobrança, plano, consumidor final, observações, tipo de pessoa e
    /// documento ficam fora de propósito: as consultas nunca mexem neles.
    /// </summary>
    private void AplicarCampos(ClienteNovo cliente)
    {
        Nome = cliente.Nome ?? string.Empty;
        NomeFantasia = cliente.NomeFantasia ?? string.Empty;
        InscricaoEstadual = cliente.InscricaoEstadual ?? string.Empty;
        Email = cliente.Email ?? string.Empty;
        Telefone = cliente.Telefone ?? string.Empty;
        Cep = cliente.Cep ?? string.Empty;
        Logradouro = cliente.Logradouro ?? string.Empty;
        Numero = cliente.Numero ?? string.Empty;
        Complemento = cliente.Complemento ?? string.Empty;
        Bairro = cliente.Bairro ?? string.Empty;
        Cidade = cliente.Cidade ?? string.Empty;
        Uf = cliente.Uf ?? string.Empty;
        Contribuinte = cliente.Contribuinte;
    }

    /// <summary>A empresa cujo certificado faz a consulta na SEFAZ: a do pedido aberto; sem ela (tela Clientes), a primeira empresa do catálogo local.</summary>
    private long? EmpresaDaConsulta()
    {
        if (_consultas?.EmpresaDoPedido?.Invoke() is { } doPedido)
        {
            return doPedido;
        }

        try
        {
            return _catalogo.ListarEmpresas().FirstOrDefault()?.Id;
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    private void Encerrar()
    {
        if (_encerrado)
        {
            return;
        }

        _encerrado = true;
        _cancelamento.Cancel();
        if (_consultas is not null)
        {
            _consultas.Monitor.Alterado -= AoMudarAConexao;
        }
    }

    private void AoMudarAConexao() => _naInterface(() =>
    {
        if (!_encerrado)
        {
            NotificarBotoesDeConsulta();
        }
    });

    private void NotificarBotoesDeConsulta()
    {
        foreach (var nome in new[]
        {
            nameof(EstaSemInternet), nameof(MostrarAvisoDeSemInternet), nameof(PodeBuscarCnpj), nameof(PodeBuscarCep), nameof(PodeConsultarSefaz),
            nameof(TextoDoBotaoDeCnpj), nameof(TextoDoBotaoDeCep), nameof(TextoDoBotaoSefaz), nameof(DicaDoBotaoDeCnpj), nameof(DicaDoBotaoDeCep), nameof(DicaDoBotaoSefaz),
        })
        {
            OnPropertyChanged(nome);
        }
    }

    /// <summary>Confere os campos; se estão certos, grava o cliente neste computador e fecha o formulário. Com problemas, mostra-os e leva ao primeiro.</summary>
    [RelayCommand]
    public void Cadastrar()
    {
        var cliente = Montar();
        ResultadoDaGravacaoDoCliente resultado;
        try
        {
            resultado = _emEdicao is null ? _repositorio.Criar(cliente) : _repositorio.Atualizar(_emEdicao.IdLocal, cliente);
        }
        catch (Exception excecao) when (excecao is SqliteException or System.IO.IOException)
        {
            MostrarProblemas([new ProblemaDoClienteNovo(CamposDoClienteNovo.Documento, "Não foi possível gravar o cliente neste computador.")]);

            return;
        }

        if (!resultado.Gravou)
        {
            MostrarProblemas(resultado.Problemas);
            IrParaProblema(resultado.Problemas[0].Campo);

            return;
        }

        Fechar(new ResultadoDoFormularioDeCliente(DesfechoDoFormularioDeCliente.Gravado, resultado.IdLocal));
    }

    /// <summary>Fecha sem gravar.</summary>
    [RelayCommand]
    public void Cancelar() => Fechar(ResultadoDoFormularioDeCliente.Cancelado);

    /// <summary>Usa o cadastro que já tem o documento digitado, em vez de cadastrar um novo.</summary>
    [RelayCommand]
    public void UsarClienteExistente()
    {
        if (ClienteExistente?.ClienteExistenteId is { } id)
        {
            Fechar(new ResultadoDoFormularioDeCliente(DesfechoDoFormularioDeCliente.UsouOExistente, id));
        }
    }

    /// <summary>Abre a aba do campo e pede o foco nele.</summary>
    /// <param name="campo">O campo (ver <see cref="CamposDoClienteNovo"/>).</param>
    [RelayCommand]
    public void IrParaProblema(string campo)
    {
        AbaSelecionada = CamposDoClienteNovo.AbaDo(campo);
        FocoSolicitado?.Invoke(campo);
    }

    /// <summary>Monta o cliente com o que está na tela.</summary>
    /// <returns>Os campos, como digitados.</returns>
    public ClienteNovo Montar() => new(
        PessoaFisica ? ClienteNovo.TipoPessoaFisica : ClienteNovo.TipoPessoaJuridica,
        Documento,
        Nome,
        NomeFantasia,
        InscricaoEstadual,
        Email,
        Telefone,
        TelefoneAlternativo,
        Cep,
        Logradouro,
        Numero,
        Complemento,
        Bairro,
        Cidade,
        Uf,
        RegiaoSelecionada?.Id,
        ConsumidorFinal,
        Contribuinte,
        TipoSelecionado?.Id,
        PlanoSelecionado?.Id,
        Observacoes);

    /// <inheritdoc />
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (!_montandoOpcoes && e.PropertyName is { } nome && CampoDaPropriedade.TryGetValue(nome, out var campo))
        {
            // Mexer num campo tira o erro dele da tela; a conferência de verdade roda de novo ao cadastrar.
            if (nome != nameof(PessoaFisica) || _erros.ContainsKey(CamposDoClienteNovo.Documento))
            {
                LimparErro(campo);
            }
        }
    }

    partial void OnTipoSelecionadoChanged(OpcaoDeFiltro? value)
    {
        if (!_montandoOpcoes)
        {
            // O plano que o novo tipo não permite sai da escolha (como o pedido faz).
            ReconstruirPlanos(PlanoSelecionado?.Id);
        }
    }

    private static string? SomenteDigitos(string? texto) => texto is null ? null : new string([.. texto.Where(char.IsAsciiDigit)]);

    private string ErroDe(string campo) => _erros.GetValueOrDefault(campo, string.Empty);

    private void Fechar(ResultadoDoFormularioDeCliente resultado)
    {
        Encerrar();
        Resultado = resultado;
        FecharSolicitado?.Invoke(resultado);
    }

    private void PreencherPeloTexto(string? textoDigitado)
    {
        var texto = textoDigitado?.Trim();
        if (string.IsNullOrEmpty(texto))
        {
            return;
        }

        var documento = NormalizadorDeBusca.Documento(texto);
        var soDigitos = SomenteDigitos(texto) ?? string.Empty;
        if (documento.Length == 11 && soDigitos.Length == 11 && texto.All(letra => char.IsAsciiDigit(letra) || letra is '.' or '-' or ' '))
        {
            PessoaFisica = true;
            Documento = documento;
        }
        else if (documento.Length == 14 && texto.All(letra => char.IsAsciiLetterOrDigit(letra) || letra is '.' or '-' or '/' or ' '))
        {
            PessoaFisica = false;
            Documento = documento;
        }
        else
        {
            Nome = texto;
        }
    }

    private void AplicarOsPadroes()
    {
        PadroesDoClienteNovo padroes;
        try
        {
            padroes = _catalogo.ObterPadroesDoClienteNovo();
        }
        catch (SqliteException)
        {
            return;
        }

        RegiaoSelecionada = Regioes.FirstOrDefault(opcao => opcao.Id == padroes.RegiaoId);
        TipoSelecionado = TiposDeCobranca.FirstOrDefault(opcao => opcao.Id == padroes.TipoCobrancaId);
        PlanoSelecionado = new OpcaoDeFiltro(padroes.PlanoPagamentoId, string.Empty);
    }

    private void Carregar(ClienteNovo dados)
    {
        PessoaFisica = dados.EhPessoaFisica;
        Documento = dados.Documento ?? string.Empty;
        Nome = dados.Nome ?? string.Empty;
        NomeFantasia = dados.NomeFantasia ?? string.Empty;
        InscricaoEstadual = dados.InscricaoEstadual ?? string.Empty;
        Email = dados.Email ?? string.Empty;
        Telefone = dados.Telefone ?? string.Empty;
        TelefoneAlternativo = dados.TelefoneAlternativo ?? string.Empty;
        Cep = dados.Cep ?? string.Empty;
        Logradouro = dados.Logradouro ?? string.Empty;
        Numero = dados.Numero ?? string.Empty;
        Complemento = dados.Complemento ?? string.Empty;
        Bairro = dados.Bairro ?? string.Empty;
        Cidade = dados.Cidade ?? string.Empty;
        Uf = dados.Uf ?? string.Empty;
        ConsumidorFinal = dados.ConsumidorFinal;
        Contribuinte = dados.Contribuinte;
        Observacoes = dados.Observacoes ?? string.Empty;
        RegiaoSelecionada = Regioes.FirstOrDefault(opcao => opcao.Id == dados.RegiaoId);
        TipoSelecionado = TiposDeCobranca.FirstOrDefault(opcao => opcao.Id == dados.TipoCobrancaId) ?? TiposDeCobranca[0];
        PlanoSelecionado = new OpcaoDeFiltro(dados.PlanoPagamentoId, string.Empty);
    }

    /// <summary>Refaz a lista de planos conforme o tipo escolhido e mantém o plano atual só se o tipo o permite.</summary>
    private void ReconstruirPlanos(long? planoAtual)
    {
        var tipo = TipoSelecionado?.Id is { } tipoId ? _tipos.FirstOrDefault(item => item.Id == tipoId) : null;
        var permitidos = _planos.Where(plano => tipo is null || tipo.PlanoIds.Contains(plano.Id));
        var lista = new List<OpcaoDeFiltro> { new(null, "Nenhum") };
        lista.AddRange(permitidos.Select(plano => new OpcaoDeFiltro(plano.Id, plano.Nome)));
        var estavaMontando = _montandoOpcoes;
        _montandoOpcoes = true;
        try
        {
            Planos = lista;
            PlanoSelecionado = lista.FirstOrDefault(opcao => opcao.Id == planoAtual && planoAtual is not null) ?? lista[0];
        }
        finally
        {
            _montandoOpcoes = estavaMontando;
        }
    }

    private void MostrarProblemas(IReadOnlyList<ProblemaDoClienteNovo> problemas)
    {
        _erros = problemas.GroupBy(problema => problema.Campo).ToDictionary(grupo => grupo.Key, grupo => grupo.First().Mensagem, StringComparer.Ordinal);
        ClienteExistente = problemas.FirstOrDefault(problema => problema.DocumentoJaCadastrado);
        Problemas = [.. problemas.Select(problema => new ProblemaDoFormularioDeCliente(problema.Campo, CamposDoClienteNovo.Rotulo(problema.Campo) + ": " + problema.Mensagem))];
        NotificarErros();
    }

    private void LimparErro(string campo)
    {
        if (!_erros.Remove(campo))
        {
            return;
        }

        if (campo == CamposDoClienteNovo.Documento)
        {
            ClienteExistente = null;
        }

        Problemas = [.. Problemas.Where(problema => problema.Campo != campo)];
        NotificarErros();
    }

    private void NotificarErros()
    {
        foreach (var nome in new[]
        {
            nameof(ErroDocumento), nameof(ErroNome), nameof(ErroNomeFantasia), nameof(ErroInscricaoEstadual), nameof(ErroEmail), nameof(ErroTelefone),
            nameof(ErroTelefoneAlternativo), nameof(ErroCep), nameof(ErroLogradouro), nameof(ErroNumero), nameof(ErroComplemento), nameof(ErroBairro),
            nameof(ErroCidade), nameof(ErroUf), nameof(ErroRegiao), nameof(ErroTipoCobranca), nameof(ErroPlanoPagamento), nameof(ErroObservacoes),
        })
        {
            OnPropertyChanged(nome);
        }
    }
}
