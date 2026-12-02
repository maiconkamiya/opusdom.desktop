using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Cadastros;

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

/// <summary>Uma linha do resumo de problemas do formulário.</summary>
/// <param name="Campo">O campo (ver <see cref="CamposDoClienteNovo"/>).</param>
/// <param name="Texto">"Rótulo: mensagem".</param>
public sealed record ProblemaDoFormularioDeCliente(string Campo, string Texto);

/// <summary>
/// O formulário "Cadastrar cliente" (e a correção de um cliente que o servidor ainda não aceitou): três abas (Identificação, Contato e endereço,
/// Configurações), com região, tipo de cobrança e plano já escolhidos pelos padrões do servidor. Confere as regras do <see cref="ValidadorDoClienteNovo"/>
/// ao cadastrar, mostra o erro de cada campo e o resumo, e leva o vendedor à aba e ao campo do problema. Não grava nada no servidor: grava neste computador
/// e o envio cuida do resto.
/// </summary>
public sealed partial class CadastroDoClienteViewModel : ObservableObject
{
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
    private Dictionary<string, string> _erros = [];
    private bool _montandoOpcoes;

    /// <summary>Abre o formulário.</summary>
    /// <param name="repositorio">Os clientes cadastrados neste computador (valida e grava).</param>
    /// <param name="catalogo">Os cadastros locais (regiões, tipos de cobrança, planos e os padrões do cliente novo).</param>
    /// <param name="textoDigitado">O que o vendedor digitou na pesquisa: 11 ou 14 dígitos viram o CPF ou CNPJ (e escolhem o tipo); qualquer outro texto vira o nome.</param>
    /// <param name="emEdicao">O cliente pendente ou recusado que está sendo corrigido; <c>null</c> num cadastro novo.</param>
    public CadastroDoClienteViewModel(RepositorioDeClientesPendentes repositorio, CatalogoLocal catalogo, string? textoDigitado = null, ClientePendente? emEdicao = null)
    {
        ArgumentNullException.ThrowIfNull(repositorio);
        ArgumentNullException.ThrowIfNull(catalogo);

        _repositorio = repositorio;
        _catalogo = catalogo;
        _emEdicao = emEdicao;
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
    [NotifyPropertyChangedFor(nameof(PessoaJuridica), nameof(RotuloDoDocumento), nameof(RotuloDoNome), nameof(PlaceholderDoDocumento))]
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
