using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.Servicos;
using Opusdom.Desktop.Core.Cadastros;

namespace Opusdom.Desktop.App.ViewModels;

/// <summary>Uma linha da lista de clientes: nome em cima; fantasia, documento mascarado e cidade embaixo.</summary>
/// <param name="Id">O id do cliente.</param>
/// <param name="Titulo">O nome.</param>
/// <param name="Subtitulo">A fantasia, o documento e a cidade, separados por " · ".</param>
/// <param name="SituacaoDoCadastro">"pendente", "enviando" ou "recusado" no cliente cadastrado só neste computador; <c>null</c> nos demais.</param>
/// <param name="MotivoDaRecusa">Por que o servidor recusou o cadastro (só no recusado).</param>
public sealed record ItemDeCliente(long Id, string Titulo, string Subtitulo, string? SituacaoDoCadastro = null, string? MotivoDaRecusa = null)
{
    /// <summary>O cliente ainda não foi aceito pelo servidor (mostra o selo).</summary>
    public bool TemSituacao => SituacaoDoCadastro is not null;

    /// <summary>O selo: "Pendente" (também no que está sendo enviado) ou "Recusado".</summary>
    public string TextoDaSituacao => SituacaoDoCadastro == SituacaoDoClientePendente.Recusado ? "Recusado" : "Pendente";

    /// <summary>O servidor recusou o cadastro.</summary>
    public bool Recusado => SituacaoDoCadastro == SituacaoDoClientePendente.Recusado;

    /// <summary>Existe motivo de recusa para mostrar.</summary>
    public bool TemMotivoDaRecusa => Recusado && !string.IsNullOrWhiteSpace(MotivoDaRecusa);

    /// <summary>Monta a linha a partir do resumo do catálogo.</summary>
    /// <param name="resumo">O cliente.</param>
    /// <returns>A linha.</returns>
    public static ItemDeCliente De(ClienteResumo resumo)
    {
        var partes = new List<string>();
        if (!string.IsNullOrWhiteSpace(resumo.NomeFantasia) && !string.Equals(resumo.NomeFantasia, resumo.Nome, StringComparison.OrdinalIgnoreCase))
        {
            partes.Add(resumo.NomeFantasia.Trim());
        }

        if (!string.IsNullOrWhiteSpace(resumo.Documento))
        {
            partes.Add(Formatacao.Documento(resumo.Documento));
        }

        if (!string.IsNullOrWhiteSpace(resumo.Cidade))
        {
            partes.Add(resumo.Cidade.Trim());
        }

        return new ItemDeCliente(resumo.Id, resumo.Nome, string.Join(" · ", partes), resumo.SituacaoDoCadastro, resumo.MotivoDaRecusa);
    }
}

/// <summary>Um rótulo e um valor no painel de detalhe.</summary>
/// <param name="Rotulo">O rótulo ("Região").</param>
/// <param name="Valor">O valor.</param>
public sealed record CampoDeDetalhe(string Rotulo, string Valor);

/// <summary>Um endereço do cliente já formatado em linhas.</summary>
/// <param name="Titulo">O apelido (Entrega, Cobrança...).</param>
/// <param name="Linha1">Rua, número e complemento.</param>
/// <param name="Linha2">Bairro, cidade e UF.</param>
/// <param name="Linha3">O CEP.</param>
public sealed record EnderecoFormatado(string Titulo, string Linha1, string Linha2, string Linha3);

/// <summary>O painel de detalhe de um cliente: campos, endereços e nomes (não ids) da região, do tipo de cobrança e do plano padrão.</summary>
public sealed class DetalheDoClienteViewModel
{
    private const string NaoInformado = "Não informado";

    /// <summary>Monta o detalhe.</summary>
    /// <param name="cliente">O cliente completo.</param>
    public DetalheDoClienteViewModel(ClienteLocal cliente)
    {
        ArgumentNullException.ThrowIfNull(cliente);

        Nome = cliente.Nome;
        NomeFantasia = string.IsNullOrWhiteSpace(cliente.NomeFantasia) ? string.Empty : cliente.NomeFantasia.Trim();
        Situacao = cliente.Ativo ? "Ativo" : "Inativo";
        Campos =
        [
            new CampoDeDetalhe("Documento", string.IsNullOrWhiteSpace(cliente.Documento) ? NaoInformado : Formatacao.Documento(cliente.Documento)),
            new CampoDeDetalhe("Tipo", TextoDoTipo(cliente)),
            new CampoDeDetalhe("Região", cliente.RegiaoNome ?? NaoInformado),
            new CampoDeDetalhe("Tipo de cobrança padrão", cliente.TipoCobrancaNome ?? NaoInformado),
            new CampoDeDetalhe("Plano de pagamento padrão", cliente.PlanoPagamentoNome ?? NaoInformado),
            new CampoDeDetalhe("Consumidor final", cliente.ConsumidorFinal ? "Sim" : "Não"),
        ];
        Enderecos = [.. cliente.Enderecos.Select(Formatar)];
    }

    /// <summary>O nome (ou razão social).</summary>
    public string Nome { get; }

    /// <summary>O nome fantasia, ou vazio.</summary>
    public string NomeFantasia { get; }

    /// <summary>Existe nome fantasia.</summary>
    public bool TemNomeFantasia => NomeFantasia.Length > 0;

    /// <summary>"Ativo" ou "Inativo".</summary>
    public string Situacao { get; }

    /// <summary>Os campos do cadastro.</summary>
    public IReadOnlyList<CampoDeDetalhe> Campos { get; }

    /// <summary>Os endereços.</summary>
    public IReadOnlyList<EnderecoFormatado> Enderecos { get; }

    /// <summary>O cliente tem endereço cadastrado.</summary>
    public bool TemEnderecos => Enderecos.Count > 0;

    /// <summary>Não há endereço cadastrado.</summary>
    public bool SemEnderecos => Enderecos.Count == 0;

    private static string TextoDoTipo(ClienteLocal cliente)
    {
        var tipo = (cliente.Tipo ?? string.Empty).Trim().ToUpperInvariant();
        if (tipo is "F" or "PF" or "FISICA" or "FÍSICA" or "PESSOA FISICA" or "PESSOA FÍSICA")
        {
            return "Pessoa física";
        }

        if (tipo is "J" or "PJ" or "JURIDICA" or "JURÍDICA" or "PESSOA JURIDICA" or "PESSOA JURÍDICA")
        {
            return "Pessoa jurídica";
        }

        return NormalizadorDeBusca.Documento(cliente.Documento).Length switch
        {
            11 => "Pessoa física",
            14 => "Pessoa jurídica",
            _ => NaoInformado,
        };
    }

    private static EnderecoFormatado Formatar(EnderecoDoCliente endereco)
    {
        var rua = string.Join(", ", new[] { endereco.Logradouro, endereco.Numero }.Where(parte => !string.IsNullOrWhiteSpace(parte)).Select(parte => parte!.Trim()));
        if (!string.IsNullOrWhiteSpace(endereco.Complemento))
        {
            rua += " (" + endereco.Complemento.Trim() + ")";
        }

        var cidade = string.Join("/", new[] { endereco.Cidade, endereco.Uf }.Where(parte => !string.IsNullOrWhiteSpace(parte)).Select(parte => parte!.Trim()));
        var bairroECidade = string.Join(", ", new[] { endereco.Bairro?.Trim(), cidade }.Where(parte => !string.IsNullOrWhiteSpace(parte)));
        var cep = string.IsNullOrWhiteSpace(endereco.Cep) ? string.Empty : "CEP " + FormatarCep(endereco.Cep);

        return new EnderecoFormatado(string.IsNullOrWhiteSpace(endereco.Apelido) ? "Endereço" : endereco.Apelido.Trim(), rua, bairroECidade, cep);
    }

    private static string FormatarCep(string cep)
    {
        var digitos = new string([.. cep.Where(char.IsAsciiDigit)]);

        return digitos.Length == 8 ? $"{digitos[..5]}-{digitos[5..]}" : cep.Trim();
    }
}

/// <summary>
/// A tela de Clientes: busca com debounce (a consulta roda em segundo plano), lista em páginas de 200 com "Mostrar mais" e o detalhe do selecionado.
/// Funciona sem internet porque só lê o banco local; relê a busca quando um ciclo de sincronização termina.
/// </summary>
public sealed partial class ClientesViewModel : ObservableObject, IDisposable
{
    /// <summary>Quantos clientes cada página da lista traz.</summary>
    public const int TamanhoDaPagina = 200;

    /// <summary>O atraso padrão entre a última tecla e a busca.</summary>
    public static readonly TimeSpan AtrasoPadraoDaBusca = TimeSpan.FromMilliseconds(250);

    private readonly CatalogoLocal _catalogo;
    private readonly SincronizacaoViewModel _sincronizacao;
    private readonly TimeSpan _atraso;
    private readonly AcessoAoCadastroDeCliente? _cadastro;
    private readonly IServicoDeDialogos? _dialogos;
    private readonly SynchronizationContext? _contextoDaInterface = SynchronizationContext.Current;
    private CancellationTokenSource? _cancelamentoDaBusca;
    private Task _ultimaBusca = Task.CompletedTask;
    private bool _descartado;

    /// <summary>Cria a tela e faz a primeira busca (a lista inicial).</summary>
    /// <param name="catalogo">A consulta local.</param>
    /// <param name="sincronizacao">O estado da sincronização (estado vazio e relida da lista).</param>
    /// <param name="atrasoDaBusca">O atraso entre a última tecla e a busca; <c>null</c> usa 250 ms.</param>
    /// <param name="cadastro">Os clientes cadastrados neste computador (filtro "Pendentes", corrigir e excluir); <c>null</c> esconde tudo isso.</param>
    /// <param name="dialogos">Os diálogos (o formulário de correção e a confirmação de excluir).</param>
    public ClientesViewModel(CatalogoLocal catalogo, SincronizacaoViewModel sincronizacao, TimeSpan? atrasoDaBusca = null, AcessoAoCadastroDeCliente? cadastro = null, IServicoDeDialogos? dialogos = null)
    {
        ArgumentNullException.ThrowIfNull(catalogo);
        ArgumentNullException.ThrowIfNull(sincronizacao);

        _catalogo = catalogo;
        _sincronizacao = sincronizacao;
        _atraso = atrasoDaBusca ?? AtrasoPadraoDaBusca;
        _cadastro = cadastro;
        _dialogos = dialogos;
        if (cadastro is not null)
        {
            cadastro.Repositorio.Alterado += AoMudarOsClientesCadastrados;
        }

        _sincronizacao.DadosAtualizados += AoAtualizarOsDados;
        _sincronizacao.EstadoAlterado += AoMudarOEstado;
        Resultados = [];
        _ultimaBusca = BuscarAgoraAsync();
    }

    /// <summary>O texto da busca.</summary>
    [ObservableProperty]
    public partial string TextoDaBusca { get; set; } = string.Empty;

    /// <summary>Mostra só os clientes cadastrados neste computador que o servidor ainda não aceitou (pendentes e recusados).</summary>
    [ObservableProperty]
    public partial bool ApenasPendentes { get; set; }

    /// <summary>O aviso do último "Excluir" que não excluiu (por exemplo, o cliente está em pedido).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemMensagemDaAcao))]
    public partial string MensagemDaAcao { get; set; } = string.Empty;

    /// <summary>A lista (até a página atual).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ItemDeCliente> Resultados { get; set; }

    /// <summary>O cliente selecionado.</summary>
    [ObservableProperty]
    public partial ItemDeCliente? Selecionado { get; set; }

    /// <summary>O detalhe do cliente selecionado.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemDetalhe), nameof(SemDetalhe))]
    public partial DetalheDoClienteViewModel? Detalhe { get; set; }

    /// <summary>Quantos clientes a busca encontra, no total.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoDoTotal), nameof(PodeMostrarMais), nameof(NenhumResultado))]
    public partial int TotalEncontrado { get; set; }

    /// <summary>A mensagem se a leitura do banco local falhar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemMensagemDeErro))]
    public partial string MensagemDeErro { get; set; } = string.Empty;

    /// <summary>Existe um detalhe para mostrar.</summary>
    public bool TemDetalhe => Detalhe is not null;

    /// <summary>Nenhum cliente selecionado.</summary>
    public bool SemDetalhe => Detalhe is null;

    /// <summary>O filtro "Pendentes" existe (este computador cadastra clientes).</summary>
    public bool TemFiltroDePendentes => _cadastro is not null;

    /// <summary>Existe aviso do último "Excluir".</summary>
    public bool TemMensagemDaAcao => MensagemDaAcao.Length > 0;

    /// <summary>O cliente selecionado ainda não foi aceito pelo servidor (mostra o selo, o motivo e os botões "Corrigir cadastro" e "Excluir").</summary>
    public bool SelecionadoEhPendente => _cadastro is not null && Selecionado is { TemSituacao: true };

    /// <summary>O texto do selo do cliente selecionado: "Pendente" ou "Recusado".</summary>
    public string SituacaoDoSelecionado => Selecionado?.TextoDaSituacao ?? string.Empty;

    /// <summary>O motivo da recusa do cliente selecionado, ou vazio.</summary>
    public string MotivoDoSelecionado => Selecionado?.MotivoDaRecusa ?? string.Empty;

    /// <summary>O cliente selecionado foi recusado pelo servidor.</summary>
    public bool SelecionadoFoiRecusado => Selecionado is { Recusado: true };

    /// <summary>Existe motivo de recusa para mostrar.</summary>
    public bool TemMotivoDoSelecionado => Selecionado is { TemMotivoDaRecusa: true };

    /// <summary>Existe mensagem de erro.</summary>
    public bool TemMensagemDeErro => !string.IsNullOrEmpty(MensagemDeErro);

    /// <summary>"Mostrando 200 de 5.000" (ou "5 clientes").</summary>
    public string TextoDoTotal => TotalEncontrado <= Resultados.Count
        ? (TotalEncontrado == 1 ? "1 cliente" : $"{Formatacao.Inteiro(TotalEncontrado)} clientes")
        : $"Mostrando {Formatacao.Inteiro(Resultados.Count)} de {Formatacao.Inteiro(TotalEncontrado)}";

    /// <summary>Há mais clientes do que os mostrados.</summary>
    public bool PodeMostrarMais => Resultados.Count < TotalEncontrado;

    /// <summary>A busca não encontrou nada (e a primeira carga já aconteceu).</summary>
    public bool NenhumResultado => TotalEncontrado == 0 && !MostrarEstadoDaPrimeiraCarga;

    /// <summary>O texto de "nenhum resultado".</summary>
    public string TextoDeNenhumResultado => ApenasPendentes && string.IsNullOrWhiteSpace(TextoDaBusca)
        ? "Nenhum cliente pendente."
        : string.IsNullOrWhiteSpace(TextoDaBusca) ? "Nenhum cliente cadastrado." : "Nenhum cliente encontrado para essa busca.";

    /// <summary>Mostra o estado vazio da primeira carga no lugar da lista.</summary>
    public bool MostrarEstadoDaPrimeiraCarga => _sincronizacao.PrimeiraCargaPendente(Entidades.Clientes);

    /// <summary>O texto do estado vazio da primeira carga.</summary>
    public string TextoDaPrimeiraCarga => _sincronizacao.TextoDaPrimeiraCarga;

    /// <summary>A barra de progresso do estado vazio.</summary>
    public bool PrimeiraCargaComProgresso => _sincronizacao.PrimeiraCargaComProgresso;

    /// <summary>A barra do estado vazio não sabe quanto falta.</summary>
    public bool ProgressoIndeterminado => _sincronizacao.ProgressoIndeterminado;

    /// <summary>O valor da barra do estado vazio.</summary>
    public double ValorDoProgresso => _sincronizacao.ValorDoProgresso;

    /// <summary>Espera a última busca disparada terminar (os testes usam).</summary>
    /// <returns>Conclui quando a busca terminou.</returns>
    public Task AguardarBuscaAsync() => _ultimaBusca;

    /// <summary>Busca agora, sem esperar o atraso do debounce, e substitui a lista.</summary>
    /// <returns>Conclui quando a lista foi atualizada.</returns>
    public Task BuscarAgoraAsync()
    {
        var cancelamento = RenovarCancelamento();
        _ultimaBusca = ExecutarBuscaAsync(TextoDaBusca, 0, anexar: false, cancelamento.Token);

        return _ultimaBusca;
    }

    /// <summary>Traz a próxima página de resultados e a junta à lista.</summary>
    /// <returns>Conclui quando a página chegou.</returns>
    [RelayCommand(CanExecute = nameof(PodeMostrarMais))]
    public Task MostrarMaisAsync()
    {
        var cancelamento = RenovarCancelamento();
        _ultimaBusca = ExecutarBuscaAsync(TextoDaBusca, Resultados.Count, anexar: true, cancelamento.Token);

        return _ultimaBusca;
    }

    /// <summary>Para de ouvir a sincronização e cancela a busca em curso.</summary>
    public void Dispose()
    {
        _descartado = true;
        _sincronizacao.DadosAtualizados -= AoAtualizarOsDados;
        _sincronizacao.EstadoAlterado -= AoMudarOEstado;
        if (_cadastro is not null)
        {
            _cadastro.Repositorio.Alterado -= AoMudarOsClientesCadastrados;
        }

        _cancelamentoDaBusca?.Cancel();
    }

    partial void OnTextoDaBuscaChanged(string value)
    {
        OnPropertyChanged(nameof(TextoDeNenhumResultado));
        var cancelamento = RenovarCancelamento();
        _ultimaBusca = BuscarComAtrasoAsync(value, cancelamento.Token);
    }

    partial void OnSelecionadoChanged(ItemDeCliente? value)
    {
        AtualizarDetalhe();
        NotificarOSelecionado();
    }

    partial void OnApenasPendentesChanged(bool value)
    {
        OnPropertyChanged(nameof(TextoDeNenhumResultado));
        var cancelamento = RenovarCancelamento();
        _ultimaBusca = ExecutarBuscaAsync(TextoDaBusca, 0, anexar: false, cancelamento.Token);
    }

    /// <summary>Abre o formulário para corrigir o cadastro do cliente selecionado (pendente ou recusado). Ao salvar, o cliente volta à fila.</summary>
    /// <returns>Conclui quando o formulário fechou.</returns>
    [RelayCommand]
    public async Task CorrigirSelecionadoAsync()
    {
        if (_cadastro is null || _dialogos is null || Selecionado is not { TemSituacao: true } item)
        {
            return;
        }

        MensagemDaAcao = string.Empty;
        try
        {
            if (_cadastro.Repositorio.ObterPorIdLocal(item.Id) is not { PodeEditar: true } pendente)
            {
                MensagemDaAcao = "Este cliente já está sendo enviado ou já foi cadastrado no servidor. Não dá para corrigi-lo aqui.";

                return;
            }

            await _dialogos.CadastrarClienteAsync(new CadastroDoClienteViewModel(_cadastro.Repositorio, _catalogo, emEdicao: pendente, consultas: _cadastro.Consultas));
        }
        catch (SqliteException)
        {
            MensagemDeErro = "Não foi possível ler os cadastros deste computador.";
        }
    }

    /// <summary>Exclui o cadastro do cliente selecionado (pendente ou recusado), se nenhum pedido deste computador o usa.</summary>
    /// <returns>Conclui quando terminou.</returns>
    [RelayCommand]
    public async Task ExcluirSelecionadoAsync()
    {
        if (_cadastro is null || _dialogos is null || Selecionado is not { TemSituacao: true } item)
        {
            return;
        }

        MensagemDaAcao = string.Empty;
        if (!await _dialogos.ConfirmarAsync($"Excluir o cadastro de {item.Titulo}? Ele ainda não foi enviado ao servidor.", "Excluir", "Cancelar"))
        {
            return;
        }

        try
        {
            var resultado = _cadastro.Repositorio.Excluir(item.Id);
            if (!resultado.Excluiu)
            {
                MensagemDaAcao = resultado.Mensagem ?? "Não foi possível excluir este cliente.";
            }
        }
        catch (SqliteException)
        {
            MensagemDeErro = "Não foi possível ler os cadastros deste computador.";
        }
    }

    private void NotificarOSelecionado()
    {
        MensagemDaAcao = string.Empty;
        OnPropertyChanged(nameof(SelecionadoEhPendente));
        OnPropertyChanged(nameof(SituacaoDoSelecionado));
        OnPropertyChanged(nameof(MotivoDoSelecionado));
        OnPropertyChanged(nameof(SelecionadoFoiRecusado));
        OnPropertyChanged(nameof(TemMotivoDoSelecionado));
    }

    private void AoMudarOsClientesCadastrados()
    {
        if (_contextoDaInterface is null)
        {
            AoAtualizarOsDados();

            return;
        }

        _contextoDaInterface.Post(_ => AoAtualizarOsDados(), null);
    }

    partial void OnResultadosChanged(IReadOnlyList<ItemDeCliente> value)
    {
        OnPropertyChanged(nameof(TextoDoTotal));
        OnPropertyChanged(nameof(PodeMostrarMais));
        MostrarMaisCommand.NotifyCanExecuteChanged();
    }

    partial void OnTotalEncontradoChanged(int value) => MostrarMaisCommand.NotifyCanExecuteChanged();

    private CancellationTokenSource RenovarCancelamento()
    {
        var anterior = _cancelamentoDaBusca;
        var novo = new CancellationTokenSource();
        _cancelamentoDaBusca = novo;
        anterior?.Cancel();

        return novo;
    }

    private async Task BuscarComAtrasoAsync(string texto, CancellationToken cancelamento)
    {
        try
        {
            if (_atraso > TimeSpan.Zero)
            {
                await Task.Delay(_atraso, cancelamento);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await ExecutarBuscaAsync(texto, 0, anexar: false, cancelamento);
    }

    private async Task ExecutarBuscaAsync(string texto, int deslocamento, bool anexar, CancellationToken cancelamento)
    {
        try
        {
            var apenasPendentes = ApenasPendentes;
            var (itens, total) = await Task.Run(
                () => (_catalogo.BuscarClientes(texto, null, TamanhoDaPagina, deslocamento, apenasPendentes: apenasPendentes), _catalogo.ContarClientes(texto, apenasPendentes: apenasPendentes)),
                cancelamento);
            if (cancelamento.IsCancellationRequested || _descartado)
            {
                return;
            }

            var linhas = itens.Select(ItemDeCliente.De);
            var selecionadoId = Selecionado?.Id;
            Resultados = anexar ? [.. Resultados, .. linhas] : [.. linhas];
            TotalEncontrado = total;
            MensagemDeErro = string.Empty;
            if (selecionadoId is { } id && Resultados.FirstOrDefault(item => item.Id == id) is { } igual)
            {
                Selecionado = igual;
            }
            else if (Selecionado is { TemSituacao: true })
            {
                Selecionado = null;
            }

            OnPropertyChanged(nameof(NenhumResultado));
        }
        catch (OperationCanceledException)
        {
            // Uma busca mais nova tomou o lugar desta.
        }
        catch (SqliteException)
        {
            MensagemDeErro = "Não foi possível ler os cadastros deste computador.";
        }
    }

    private void AoAtualizarOsDados()
    {
        if (_descartado)
        {
            return;
        }

        _ = BuscarAgoraAsync();
        if (Selecionado is not null)
        {
            AtualizarDetalhe();
        }
    }

    private void AtualizarDetalhe()
    {
        try
        {
            Detalhe = Selecionado is null || _catalogo.ObterCliente(Selecionado.Id) is not { } cliente ? null : new DetalheDoClienteViewModel(cliente);
        }
        catch (SqliteException)
        {
            MensagemDeErro = "Não foi possível ler os cadastros deste computador.";
        }
    }

    private void AoMudarOEstado()
    {
        OnPropertyChanged(nameof(MostrarEstadoDaPrimeiraCarga));
        OnPropertyChanged(nameof(TextoDaPrimeiraCarga));
        OnPropertyChanged(nameof(PrimeiraCargaComProgresso));
        OnPropertyChanged(nameof(ProgressoIndeterminado));
        OnPropertyChanged(nameof(ValorDoProgresso));
        OnPropertyChanged(nameof(NenhumResultado));
    }
}
