using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.App.Servicos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Pedidos;

namespace Opusdom.Desktop.App.Pedidos;

/// <summary>Um problema da lista do rodapé do editor: o campo (para levar o foco até ele) e o texto.</summary>
/// <param name="Campo">O campo no formato do validador (<c>Cabecalho.Cliente</c>, <c>Itens[2].PrecoUnitario</c>).</param>
/// <param name="Texto">O que está errado e o que fazer.</param>
public sealed record ItemDeProblema(string Campo, string Texto);

/// <summary>Como o pedido chega ao cliente: sem endereço, retirada em uma empresa ou entrega em um endereço do cliente.</summary>
public enum ModoDeEndereco
{
    /// <summary>Nenhum endereço.</summary>
    SemEndereco,

    /// <summary>O cliente retira em uma empresa.</summary>
    Retirada,

    /// <summary>A entrega vai a um endereço do cliente.</summary>
    Entrega,
}

/// <summary>Uma linha da lista da aba Produto: o produto e o preço da tabela para a empresa e a região do pedido.</summary>
/// <param name="Id">O id do produto.</param>
/// <param name="Nome">O nome.</param>
/// <param name="Sku">O SKU, ou vazio.</param>
/// <param name="Unidade">A unidade de medida, ou vazio.</param>
/// <param name="PrecoTexto">O preço de tabela ("100,00") ou "Sem preço" quando não há preço para a empresa e a região.</param>
/// <param name="ImagemUrl">O endereço da foto do cadastro, ou <c>null</c>.</param>
public sealed record LinhaDoProdutoDaAba(long Id, string Nome, string Sku, string Unidade, string PrecoTexto, string? ImagemUrl = null)
{
    /// <summary>A foto do produto na lista (48 px); sem os serviços do produto, só o quadrado com a inicial.</summary>
    public FotoDoProdutoViewModel Foto { get; init; } = new(Id, Nome, null, FotoDoProdutoViewModel.LarguraDaLista, ImagemUrl);
}

/// <summary>A entrada da busca da aba Produto: o texto e a empresa e a região de que o preço depende.</summary>
/// <param name="Texto">O texto digitado.</param>
/// <param name="EmpresaId">A empresa do pedido.</param>
/// <param name="RegiaoId">A região do pedido.</param>
internal sealed record BuscaDaAbaProduto(string Texto, long? EmpresaId, long? RegiaoId);

/// <summary>
/// O editor de um pedido de venda: cabeçalho, itens, totais estimados e a lista do que impede fechar. Salva sozinho (a cada alteração, com atraso de
/// 500 ms, e ao sair da tela), confere as regras em segundo plano e nunca depende de rede. O pedido fechado fica somente leitura até ser reaberto.
/// O app não calcula imposto: o total é uma estimativa e o valor final vem do servidor ao enviar.
/// </summary>
public sealed partial class EditorDoPedidoViewModel : ObservableObject, IDisposable
{
    /// <summary>O atraso padrão entre a última alteração e o salvamento.</summary>
    public static readonly TimeSpan AtrasoPadraoDoSalvamento = TimeSpan.FromMilliseconds(500);

    /// <summary>O atraso padrão entre a última tecla e as buscas de cliente e de produto.</summary>
    public static readonly TimeSpan AtrasoPadraoDaBusca = TimeSpan.FromMilliseconds(250);

    /// <summary>A posição da aba Cabeçalho.</summary>
    public const int AbaCabecalho = 0;

    /// <summary>A posição da aba Itens.</summary>
    public const int AbaItens = 1;

    /// <summary>A posição da aba Produto.</summary>
    public const int AbaProduto = 2;

    /// <summary>A posição da aba Observações.</summary>
    public const int AbaObservacoes = 3;

    /// <summary>A posição da sub-aba Cliente (ID do cliente, empresa, vendedor e região) da aba Cabeçalho.</summary>
    public const int SubAbaCliente = 0;

    /// <summary>A posição da sub-aba Condições (tipo de cobrança, plano, data prevista, tipo do pedido e parcelas) da aba Cabeçalho.</summary>
    public const int SubAbaCondicoes = 1;

    /// <summary>A posição da sub-aba Entrega (sem endereço, retirada ou entrega ao cliente) da aba Cabeçalho.</summary>
    public const int SubAbaEntrega = 2;

    /// <summary>A posição da sub-aba Transporte (transportadora, modalidade do frete e presença do comprador) da aba Cabeçalho.</summary>
    public const int SubAbaTransporte = 3;

    /// <summary>A posição da sub-aba Fiscal (natureza da operação, CPF ou CNPJ do consumidor e volumes) da aba Cabeçalho.</summary>
    public const int SubAbaFiscal = 4;

    /// <summary>A posição da sub-aba Frete e desconto da aba Cabeçalho.</summary>
    public const int SubAbaFreteEDesconto = 5;

    /// <summary>Por quanto tempo o "Adicionado" fica à vista na aba Produto.</summary>
    public static readonly TimeSpan DuracaoDoAvisoDeAdicionado = TimeSpan.FromMilliseconds(1500);

    /// <summary>O campo (no formato do foco) do ID do produto da linha de entrada de item.</summary>
    public const string CampoDoIdDaEntrada = "Itens.Entrada.Id";

    /// <summary>O campo da quantidade da linha de entrada de item.</summary>
    public const string CampoDaQuantidadeDaEntrada = "Itens.Entrada.Quantidade";

    /// <summary>O campo do valor unitário da linha de entrada de item.</summary>
    public const string CampoDoPrecoDaEntrada = "Itens.Entrada.Preco";

    /// <summary>O campo do desconto da linha de entrada de item.</summary>
    public const string CampoDoDescontoDaEntrada = "Itens.Entrada.Desconto";

    /// <summary>O campo (no formato do foco) da caixa de busca da aba Produto.</summary>
    public const string CampoDaBuscaDaAbaProduto = "Produto.Busca";

    /// <summary>O campo (no formato do foco) da linha da tabela de itens com o índice dado (a linha inteira, que abre o diálogo do item com Enter).</summary>
    /// <param name="indice">A posição da linha, a partir de 0.</param>
    /// <returns>O campo.</returns>
    public static string CampoDaLinhaDoItem(int indice) => $"{PrefixoDaLinhaDoItem}[{indice.ToString(CultureInfo.InvariantCulture)}]";

    /// <summary>O começo do campo de uma linha da tabela de itens (<see cref="CampoDaLinhaDoItem"/>).</summary>
    public const string PrefixoDaLinhaDoItem = "Itens.Linha";

    /// <summary>O campo (no formato do foco) do ID do cliente do cabeçalho.</summary>
    public const string CampoDoIdDoCliente = "Cabecalho.IdDoCliente";

    /// <summary>O campo que vem depois do ID do cliente: a empresa (o foco vai para ele quando o cliente foi escolhido).</summary>
    private const string CampoDaEmpresa = "Cabecalho.Empresa";

    /// <summary>O ID mostrado no campo quando o cliente do pedido ainda só existe neste computador (cadastrado offline, sem id no servidor).</summary>
    private const string IdDoClienteNovo = "Novo";

    /// <summary>Até quantos dígitos um texto só de números é lido como ID do cliente; acima disso (CPF, CNPJ, outros números) é texto de pesquisa.</summary>
    private const int MaximoDeDigitosDoIdDoCliente = 9;

    private const int LimiteDasBuscas = 30;
    private const string PadraoDoCliente = "Padrão do cliente";

    private readonly PedidosLocais _modulo;
    private readonly AcompanhamentoViewModel? _acompanhamento;
    private readonly IServicoDeDialogos _dialogos;
    private readonly Action _aoSair;
    private readonly TimeSpan _atrasoDoSalvamento;
    private readonly SemaphoreSlim _trava = new(1, 1);
    private readonly BuscaEmSegundoPlano<PedidoLocal, ResultadoDaValidacao> _analise;
    private readonly BuscaEmSegundoPlano<BuscaDaAbaProduto, IReadOnlyList<LinhaDoProdutoDaAba>> _buscaDaAbaProduto;
    private readonly string _vendedor;
    private readonly AcessoAoCadastroDeCliente? _cadastroDeCliente;
    private readonly ServicosDoProduto? _servicosDoProduto;
    private readonly SynchronizationContext? _contextoDaInterface = SynchronizationContext.Current;
    private readonly TimeSpan _atrasoDaBusca;
    private long? _produtoDaEntradaId;
    private string? _precoPreenchidoPeloApp;
    private bool _atualizandoEntrada;
    private bool _atualizandoIdDoCliente;
    private string? _textoDoIdDoClienteMostrado;
    private CancellationTokenSource? _cancelamentoDoAviso;
    private long? _transportadoraId;
    private long? _empresaDoPedido;
    private readonly IReadOnlyList<TipoDeCobrancaLocal> _tipos;
    private readonly IReadOnlyList<PlanoDePagamentoLocal> _planos;
    private readonly IReadOnlyList<RegiaoLocal> _todasAsRegioes;
    private PedidoLocal _pedido;
    private EstadoDoEnvio? _estadoDoEnvio;
    private ClienteLocal? _cliente;
    private long? _clienteId;
    private IReadOnlyList<ProblemaDoPedido> _problemasDoValidador = [];
    private Dictionary<string, string> _errosDoCabecalho = [];
    private CancellationTokenSource? _cancelamentoDoSalvamento;
    private Task _ultimoSalvamento = Task.CompletedTask;
    private Task _ultimaOperacao = Task.CompletedTask;
    private int _versao;
    private bool _carregando = true;
    private bool _atualizandoOpcoes;
    private bool _sujo;
    private bool _persistido;
    private bool _encerrado;
    private bool _mostrarErrosDoCabecalho;

    /// <summary>Abre o editor sobre um pedido.</summary>
    /// <param name="modulo">O módulo Pedido de venda (repositório, validador, cadastros e preços).</param>
    /// <param name="pedido">O pedido (novo, em rascunho ou fechado).</param>
    /// <param name="dialogos">Os diálogos (confirmação de excluir).</param>
    /// <param name="aoSair">Avisado quando o editor deve fechar (voltar ou excluir): a lista reaparece.</param>
    /// <param name="atrasoDoSalvamento">O atraso do salvamento automático; <c>null</c> usa 500 ms.</param>
    /// <param name="atrasoDaBusca">O atraso das buscas; <c>null</c> usa 250 ms.</param>
    /// <param name="acompanhamento">O acompanhamento dos pedidos enviados (botão "Atualizar status"); <c>null</c> não mostra o botão.</param>
    /// <param name="vendedor">O nome do usuário conectado, mostrado como vendedor (somente leitura); <c>null</c> mostra um texto genérico.</param>
    /// <param name="cadastroDeCliente">Liga o botão "Cadastrar cliente" da pesquisa de cliente; <c>null</c> não oferece o cadastro.</param>
    /// <param name="servicosDoProduto">Liga a foto do produto (cache em disco e download sem o token) e o estoque online da janela de informações; <c>null</c> deixa o quadrado com a inicial e "Disponível apenas online".</param>
    public EditorDoPedidoViewModel(
        PedidosLocais modulo,
        PedidoLocal pedido,
        IServicoDeDialogos dialogos,
        Action aoSair,
        TimeSpan? atrasoDoSalvamento = null,
        TimeSpan? atrasoDaBusca = null,
        AcompanhamentoViewModel? acompanhamento = null,
        string? vendedor = null,
        AcessoAoCadastroDeCliente? cadastroDeCliente = null,
        ServicosDoProduto? servicosDoProduto = null)
    {
        ArgumentNullException.ThrowIfNull(modulo);
        ArgumentNullException.ThrowIfNull(pedido);
        ArgumentNullException.ThrowIfNull(dialogos);
        ArgumentNullException.ThrowIfNull(aoSair);

        _modulo = modulo;
        _cadastroDeCliente = cadastroDeCliente;
        _servicosDoProduto = servicosDoProduto;
        _acompanhamento = acompanhamento;
        _vendedor = string.IsNullOrWhiteSpace(vendedor) ? "Usuário conectado" : vendedor.Trim() + " (você)";
        _pedido = pedido;
        _dialogos = dialogos;
        _aoSair = aoSair;
        _atrasoDoSalvamento = atrasoDoSalvamento ?? AtrasoPadraoDoSalvamento;
        var atrasoDasBuscas = atrasoDaBusca ?? AtrasoPadraoDaBusca;
        _atrasoDaBusca = atrasoDasBuscas;
        _persistido = pedido.NumeroLocal > 0;

        _tipos = modulo.Catalogo.ListarTiposDeCobranca(incluirInativos: true);
        _planos = modulo.Catalogo.ListarPlanos(incluirInativos: true);
        _todasAsRegioes = modulo.Catalogo.ListarRegioes(incluirInativas: true);
        Empresas = [.. modulo.Catalogo.ListarEmpresas(incluirInativas: true)
            .Where(empresa => empresa.Ativo || empresa.Id == pedido.EmpresaId)
            .Select(empresa => new OpcaoDeFiltro(empresa.Id, empresa.Nome))];
        Regioes = [.. _todasAsRegioes
            .Where(regiao => regiao.Ativo || regiao.Id == pedido.RegiaoId)
            .Select(regiao => new OpcaoDeFiltro(regiao.Id, regiao.Nome))];

        _analise = new BuscaEmSegundoPlano<PedidoLocal, ResultadoDaValidacao>(
            entrada => modulo.Validador.Analisar(entrada),
            AoChegarAAnalise,
            TimeSpan.Zero);
        _buscaDaAbaProduto = new BuscaEmSegundoPlano<BuscaDaAbaProduto, IReadOnlyList<LinhaDoProdutoDaAba>>(
            entrada => BuscaDeProdutosComPreco.Buscar(modulo, entrada.Texto, entrada.EmpresaId, entrada.RegiaoId, LimiteDasBuscas, servicosDoProduto),
            (resultado, _) =>
            {
                ProdutosDaAba = resultado;
                ProdutoDaAbaSelecionado = resultado.Count > 0 ? resultado[0] : null;
            },
            atrasoDasBuscas,
            () => MensagemDeErro = "Não foi possível ler os cadastros deste computador.");

        Itens.CollectionChanged += AoMudarOsItens;
        if (cadastroDeCliente is not null)
        {
            cadastroDeCliente.Repositorio.Alterado += AoMudarOsClientesCadastrados;
        }

        CarregarEstadoDoEnvio();
        Carregar(pedido);
    }

    /// <summary>Avisado quando um problema da lista pede o foco num campo (o argumento é o campo no formato do validador).</summary>
    public event Action<string>? FocoSolicitado;

    /// <summary>As empresas para escolher.</summary>
    public IReadOnlyList<OpcaoDeFiltro> Empresas { get; }

    /// <summary>As regiões para escolher.</summary>
    public IReadOnlyList<OpcaoDeFiltro> Regioes { get; }

    /// <summary>Os itens do pedido, na ordem.</summary>
    public ObservableCollection<LinhaDoItemViewModel> Itens { get; } = [];

    /// <summary>O UUID do pedido.</summary>
    public Guid Id => _pedido.Id;

    /// <summary>"Novo pedido" até o primeiro salvamento; depois "Pedido 12".</summary>
    public string Titulo => _pedido.NumeroLocal == 0 ? "Novo pedido" : $"Pedido {_pedido.NumeroLocal}";

    /// <summary>A situação para mostrar: "Rascunho", "Na fila", "Enviando", "Enviado" ou "Recusado".</summary>
    public string SituacaoTexto => SituacaoDoPedido.Texto(_pedido.Situacao);

    /// <summary>O pedido pode ser editado (está em rascunho).</summary>
    public bool Editavel => _pedido.EstaEmRascunho;

    /// <summary>O pedido não pode ser editado (fechado ou em outra situação).</summary>
    public bool SomenteLeitura => !Editavel;

    /// <summary>O pedido está na fila (fechado) e pode ser reaberto.</summary>
    public bool PodeReabrir => _pedido.EstaFechado;

    /// <summary>O pedido foi recusado pelo servidor e pode ser corrigido (volta a rascunho).</summary>
    public bool PodeCorrigir => _pedido.EstaRecusado;

    /// <summary>O pedido ainda não saiu para o servidor, então pode ser excluído (rascunho, na fila ou recusado).</summary>
    public bool PodeExcluir => _pedido.EstaEmRascunho || _pedido.EstaFechado || _pedido.EstaRecusado;

    /// <summary>O pedido está na fila de envio.</summary>
    public bool NaFila => _pedido.EstaFechado;

    /// <summary>O pedido está sendo enviado agora.</summary>
    public bool EstaEnviando => _pedido.EstaEnviando;

    /// <summary>O servidor aceitou o pedido.</summary>
    public bool EstaEnviado => _pedido.EstaEnviado;

    /// <summary>O servidor recusou o pedido.</summary>
    public bool EstaRecusado => _pedido.EstaRecusado;

    /// <summary>O texto de apoio do pedido na fila.</summary>
    public string TextoDoPedidoFechado => "Na fila de envio. O pedido sai sozinho quando houver conexão.";

    /// <summary>O texto de apoio do pedido que está sendo enviado.</summary>
    public string TextoDoPedidoEnviando => "Enviando este pedido ao servidor. Aguarde um instante.";

    /// <summary>O pedido não está em nenhuma situação que esta versão conheça.</summary>
    public bool EmOutraSituacao => !(_pedido.EstaEmRascunho || _pedido.EstaFechado || _pedido.EstaEnviando || _pedido.EstaEnviado || _pedido.EstaRecusado);

    /// <summary>O resultado que o servidor deu ao pedido enviado: "Pedido aceito.", "Aceito, aguardando estoque." e as demais frases.</summary>
    public string TextoDoResultadoDoEnvio => _estadoDoEnvio is { } estado ? TextosDoEnvio.ResultadoDoServidor(estado.ServidorStatus, estado.ServidorMotivoBloqueio) : string.Empty;

    /// <summary>"Mudou de Bloqueado para Montado em 30/11/2026 14:10" quando o status mudou depois do envio; vazio se não mudou.</summary>
    public string TextoDaMudanca => _estadoDoEnvio is { ServidorStatusAnterior: { Length: > 0 } anterior } estado
        ? TextosDoAcompanhamento.Mudanca(anterior, estado.ServidorStatus, estado.ServidorStatusMudouEm, _modulo.Relogio.LocalTimeZone)
        : string.Empty;

    /// <summary>O status mudou depois do envio.</summary>
    public bool TemMudanca => TextoDaMudanca.Length > 0;

    /// <summary>"Atualizado há 5 min" (relógio vivo) a partir da última consulta, ou do envio se o app ainda não consultou.</summary>
    public string TextoDaAtualizacao => _estadoDoEnvio is { } estado
        ? TextosDoAcompanhamento.Atualizacao(estado.ServidorStatusAtualizadoEm ?? estado.EnviadoEm, _modulo.Relogio.GetUtcNow())
        : string.Empty;

    /// <summary>O servidor deixou de mostrar o pedido: "Não encontrado no servidor".</summary>
    public bool MostrarNaoEncontrado => _estadoDoEnvio?.ServidorNaoEncontrado == true;

    /// <summary>"Não encontrado no servidor".</summary>
    public string TextoDoNaoEncontrado => TextosDoAcompanhamento.NaoEncontradoNoServidor;

    /// <summary>Por que o app parou de consultar o pedido que o servidor não mostra mais.</summary>
    public string TextoDaExplicacaoDoNaoEncontrado => TextosDoAcompanhamento.ExplicacaoDoNaoEncontrado;

    /// <summary>O pedido já terminou no servidor (concluído ou cancelado): o app não o consulta mais.</summary>
    public bool MostrarPedidoTerminal => !MostrarNaoEncontrado && StatusDoServidor.EhTerminal(_estadoDoEnvio?.ServidorStatus);

    /// <summary>Por que o app não consulta mais o pedido que já terminou.</summary>
    public string TextoDoPedidoTerminal => TextosDoAcompanhamento.ExplicacaoDoPedidoTerminal;

    /// <summary>"Para cancelar este pedido, use o OpusDom na web.": o app não cancela pedidos.</summary>
    public string TextoDeComoCancelar => TextosDoAcompanhamento.ComoCancelar;

    /// <summary>O botão "Atualizar status" existe nesta tela.</summary>
    public bool MostrarBotaoAtualizarStatus => _acompanhamento is not null;

    /// <summary>
    /// Por que "Atualizar status" está desabilitado: o pedido já terminou ou sumiu do servidor, ou o acompanhamento não pode rodar (sessão vencida,
    /// sem permissão, sem conexão). Vazio quando pode atualizar.
    /// </summary>
    public string MotivoDeNaoAtualizarStatus =>
        _acompanhamento is null
            ? string.Empty
            : MostrarNaoEncontrado
                ? TextosDoAcompanhamento.ExplicacaoDoNaoEncontrado
                : MostrarPedidoTerminal
                    ? TextosDoAcompanhamento.ExplicacaoDoPedidoTerminal
                    : _acompanhamento.MotivoDeNaoAtualizar;

    /// <summary>"Atualizar status" pode ser usado agora.</summary>
    public bool PodeAtualizarStatus => _acompanhamento is not null && !_acompanhamento.EmAndamento && MotivoDeNaoAtualizarStatus.Length == 0;

    /// <summary>Mostra a explicação do botão desabilitado.</summary>
    public bool MostrarMotivoDeNaoAtualizarStatus => _acompanhamento is not null && !_acompanhamento.EmAndamento && MotivoDeNaoAtualizarStatus.Length > 0;

    /// <summary>Um ciclo de acompanhamento está em andamento (o botão mostra o progresso).</summary>
    public bool AtualizandoStatus => _acompanhamento?.EmAndamento == true;

    /// <summary>O botão "Atualizar status": consulta já o servidor.</summary>
    /// <returns>Conclui quando o ciclo terminou.</returns>
    [RelayCommand(CanExecute = nameof(PodeAtualizarStatus))]
    public async Task AtualizarStatusAsync()
    {
        if (_acompanhamento is null)
        {
            return;
        }

        await _acompanhamento.AtualizarStatusAsync();
        AtualizarEnvio();
    }

    /// <summary>Refaz o "Atualizado há 5 min" e a explicação do botão: o relógio da tela inicial chama.</summary>
    public void AtualizarTextosDeTempo()
    {
        if (_encerrado || !EstaEnviado)
        {
            return;
        }

        OnPropertyChanged(nameof(TextoDaAtualizacao));
        NotificarAtualizacaoDoStatus();
    }

    private void NotificarAtualizacaoDoStatus()
    {
        foreach (var nome in new[]
        {
            nameof(MotivoDeNaoAtualizarStatus), nameof(PodeAtualizarStatus), nameof(MostrarMotivoDeNaoAtualizarStatus), nameof(AtualizandoStatus),
        })
        {
            OnPropertyChanged(nome);
        }

        AtualizarStatusCommand.NotifyCanExecuteChanged();
    }

    /// <summary>"Número do pedido no servidor: 1001".</summary>
    public string TextoDoNumeroNoServidor => _estadoDoEnvio?.ServidorPedidoId is { } numero ? $"Número do pedido no servidor: {numero.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : string.Empty;

    /// <summary>"Enviado em 30/11/2026 12:01", na hora do computador.</summary>
    public string TextoDaDataDoEnvio => _estadoDoEnvio?.EnviadoEm is { } enviadoEm
        ? "Enviado em " + TimeZoneInfo.ConvertTime(enviadoEm, _modulo.Relogio.LocalTimeZone).ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture)
        : string.Empty;

    /// <summary>"Total calculado pelo servidor: R$ 200,00" (se o servidor devolveu o total).</summary>
    public string TextoDoTotalDoServidor => _estadoDoEnvio?.ServidorTotal is { } total ? "Total calculado pelo servidor: R$ " + Formatacao.Moeda(total) : string.Empty;

    /// <summary>O servidor devolveu o total do pedido enviado.</summary>
    public bool TemTotalDoServidor => TextoDoTotalDoServidor.Length > 0;

    /// <summary>O motivo da recusa, em português, como o servidor disse.</summary>
    public string TextoDaRecusa => _estadoDoEnvio?.RecusaMensagem is { Length: > 0 } mensagem ? mensagem : "O servidor recusou este pedido.";

    /// <summary>Os campos da recusa, uma linha por mensagem ("Item 2, preço: ...").</summary>
    public IReadOnlyList<string> LinhasDaRecusa => _estadoDoEnvio is { } estado ? TextosDoEnvio.LinhasDosErros(estado.RecusaErros) : [];

    /// <summary>A recusa trouxe campos.</summary>
    public bool TemLinhasDaRecusa => LinhasDaRecusa.Count > 0;

    /// <summary>"Mínimo R$ 80,00, preço de tabela R$ 100,00, preço informado R$ 79,00." na recusa de preço abaixo do mínimo.</summary>
    public string TextoDoPrecoDaRecusa
    {
        get
        {
            if (_estadoDoEnvio is not { } estado || (estado.RecusaPrecoMinimo is null && estado.RecusaPrecoFinal is null))
            {
                return string.Empty;
            }

            decimal? informado = estado.IndiceDoItemRecusado is { } indice && indice >= 0 && indice < _pedido.Itens.Count ? _pedido.Itens[indice].PrecoUnitario : null;

            return TextosDoEnvio.TextoDoPreco(estado.RecusaPrecoMinimo, estado.RecusaPrecoFinal, informado);
        }
    }

    /// <summary>A recusa trouxe os preços.</summary>
    public bool TemPrecoDaRecusa => TextoDoPrecoDaRecusa.Length > 0;

    /// <summary>O aviso do rascunho que veio de uma recusa: o motivo da última recusa fica à vista até o pedido ser fechado de novo.</summary>
    public string TextoDaRecusaAnterior => _estadoDoEnvio?.RecusaMensagem is { Length: > 0 } mensagem ? $"O servidor recusou este pedido: {mensagem} Corrija e feche de novo." : string.Empty;

    /// <summary>Mostra o aviso da recusa anterior (rascunho reaberto depois de uma recusa).</summary>
    public bool MostrarRecusaAnterior => _pedido.EstaEmRascunho && TextoDaRecusaAnterior.Length > 0;

    /// <summary>Mostra o aviso de que a última tentativa de envio falhou e o pedido espera a próxima (pedido na fila).</summary>
    public bool MostrarUltimoErroDoEnvio => _pedido.EstaFechado && !string.IsNullOrWhiteSpace(_estadoDoEnvio?.UltimoErro);

    /// <summary>O motivo da última tentativa que não deu certo e quando ela se repete.</summary>
    public string TextoDoUltimoErroDoEnvio
    {
        get
        {
            if (_estadoDoEnvio is not { UltimoErro: { Length: > 0 } erro } estado)
            {
                return string.Empty;
            }

            if (erro == TextosDoEnvio.AguardandoOCadastroDoCliente)
            {
                return TextosDoEnvio.AguardandoOCadastroDoCliente + ". O pedido sai assim que o servidor aceitar o cliente novo.";
            }

            var agora = _modulo.Relogio.GetUtcNow();

            return estado.ProximaTentativaEm is { } quando && quando > agora
                ? $"A última tentativa não deu certo: {erro.TrimEnd('.')}. Nova tentativa em {TextosDoEnvio.Espera(quando - agora)}."
                : $"A última tentativa não deu certo: {erro}";
        }
    }

    /// <summary>O aviso sobre o cliente do pedido quando ele foi cadastrado neste computador ("Cliente novo...", "Cadastrado no servidor.").</summary>
    public string AvisoDoClienteNovo { get; private set; } = string.Empty;

    /// <summary>Existe aviso sobre o cliente novo.</summary>
    public bool TemAvisoDoClienteNovo => AvisoDoClienteNovo.Length > 0;

    /// <summary>O texto de apoio do total.</summary>
    public string TextoDeApoioDoTotal => "O valor final é calculado pelo servidor ao enviar.";

    /// <summary>A empresa escolhida.</summary>
    [ObservableProperty]
    public partial OpcaoDeFiltro? EmpresaSelecionada { get; set; }

    /// <summary>A região escolhida.</summary>
    [ObservableProperty]
    public partial OpcaoDeFiltro? RegiaoSelecionada { get; set; }

    /// <summary>Os tipos de cobrança que valem para a empresa (mais a opção de usar o padrão do cliente).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<OpcaoDeFiltro> TiposDeCobranca { get; set; } = [];

    /// <summary>O tipo de cobrança escolhido.</summary>
    [ObservableProperty]
    public partial OpcaoDeFiltro? TipoSelecionado { get; set; }

    /// <summary>Os planos vinculados ao tipo escolhido (mais a opção de usar o padrão do cliente).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<OpcaoDeFiltro> Planos { get; set; } = [];

    /// <summary>O plano de pagamento escolhido.</summary>
    [ObservableProperty]
    public partial OpcaoDeFiltro? PlanoSelecionado { get; set; }

    /// <summary>Os endereços do cliente escolhido (mais a opção de não informar endereço).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<OpcaoDeFiltro> Enderecos { get; set; } = [];

    /// <summary>O endereço de entrega escolhido.</summary>
    [ObservableProperty]
    public partial OpcaoDeFiltro? EnderecoSelecionado { get; set; }

    /// <summary>O nome do cliente escolhido, ou "Nenhum cliente escolhido".</summary>
    [ObservableProperty]
    public partial string ClienteNome { get; set; } = string.Empty;

    /// <summary>O documento e a cidade do cliente escolhido.</summary>
    [ObservableProperty]
    public partial string ClienteDetalhe { get; set; } = string.Empty;

    /// <summary>A data prevista.</summary>
    [ObservableProperty]
    public partial DateTime? DataPrevista { get; set; }

    /// <summary>A observação.</summary>
    [ObservableProperty]
    public partial string ObservacaoTexto { get; set; } = string.Empty;

    /// <summary>O pedido é um orçamento.</summary>
    [ObservableProperty]
    public partial bool Orcamento { get; set; }

    /// <summary>O texto do frete, no jeito brasileiro (<c>1.234,56</c>).</summary>
    [ObservableProperty]
    public partial string FreteTexto { get; set; } = string.Empty;

    /// <summary>O texto do desconto do pedido.</summary>
    [ObservableProperty]
    public partial string DescontoTexto { get; set; } = string.Empty;

    /// <summary>O subtotal estimado ("R$ 1.100,00").</summary>
    [ObservableProperty]
    public partial string SubtotalTexto { get; set; } = string.Empty;

    /// <summary>O total estimado ("R$ 1.120,00").</summary>
    [ObservableProperty]
    public partial string TotalTexto { get; set; } = string.Empty;

    /// <summary>"3 itens".</summary>
    [ObservableProperty]
    public partial string QuantidadeDeItensTexto { get; set; } = string.Empty;

    /// <summary>O estado do salvamento ("Salvo agora", "Alterações não salvas").</summary>
    [ObservableProperty]
    public partial string EstadoDoSalvamento { get; set; } = string.Empty;

    /// <summary>A mensagem de erro (cadastros ilegíveis, falha ao salvar).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemMensagemDeErro))]
    public partial string MensagemDeErro { get; set; } = string.Empty;

    /// <summary>A mensagem do último "Fechar pedido" que não passou.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemMensagemDeFechamento))]
    public partial string MensagemDeFechamento { get; set; } = string.Empty;

    /// <summary>A mensagem da área de itens ("Sem preço cadastrado para esta empresa e região.").</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemMensagemDosItens))]
    public partial string MensagemDosItens { get; set; } = string.Empty;

    /// <summary>Os problemas que impedem fechar o pedido.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemProblemas), nameof(SemProblemas), nameof(MostrarPedidoPronto), nameof(TextoDosProblemas))]
    public partial IReadOnlyList<ItemDeProblema> Problemas { get; set; } = [];

    /// <summary>O ID do produto digitado na linha de entrada de item (só dígitos busca pelo id; texto abre a pesquisa de produto).</summary>
    [ObservableProperty]
    public partial string IdDoProdutoTexto { get; set; } = string.Empty;

    /// <summary>
    /// O campo "ID do cliente" do cabeçalho: só dígitos (até 9) busca o cliente pelo id; CPF, CNPJ, razão social ou qualquer outro texto abre a pesquisa já
    /// com o que foi digitado. Com um cliente escolhido, mostra o id dele.
    /// </summary>
    [ObservableProperty]
    public partial string IdDoClienteTexto { get; set; } = string.Empty;

    /// <summary>O que impediu o campo "ID do cliente" de escolher o cliente ("Cliente 99 não encontrado neste computador.").</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemMensagemDoCliente))]
    public partial string MensagemDoCliente { get; set; } = string.Empty;

    /// <summary>O campo "ID do cliente" tem mensagem para mostrar.</summary>
    public bool TemMensagemDoCliente => MensagemDoCliente.Length > 0;

    /// <summary>A quantidade da linha de entrada de item.</summary>
    [ObservableProperty]
    public partial string QuantidadeDaEntradaTexto { get; set; } = string.Empty;

    /// <summary>O valor unitário (R$) da linha de entrada de item; vazio usa o preço da tabela.</summary>
    [ObservableProperty]
    public partial string PrecoDaEntradaTexto { get; set; } = string.Empty;

    /// <summary>O desconto (R$) da linha de entrada de item; vazio é zero.</summary>
    [ObservableProperty]
    public partial string DescontoDaEntradaTexto { get; set; } = string.Empty;

    /// <summary>O nome e a unidade do produto achado pelo ID ("Café Torrado 500 g · UN"); vazio enquanto nenhum foi achado.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemProdutoDaEntrada))]
    public partial string TextoDoProdutoDaEntrada { get; set; } = string.Empty;

    /// <summary>O que impediu a linha de entrada de incluir o item ("Produto 99 não encontrado neste computador.").</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemMensagemDaEntrada))]
    public partial string MensagemDaEntrada { get; set; } = string.Empty;

    /// <summary>A linha de entrada achou um produto (mostra o nome e a unidade abaixo do ID).</summary>
    public bool TemProdutoDaEntrada => TextoDoProdutoDaEntrada.Length > 0;

    /// <summary>A linha de entrada tem mensagem para mostrar.</summary>
    public bool TemMensagemDaEntrada => MensagemDaEntrada.Length > 0;

    /// <summary>As modalidades do frete que o servidor aceita (a mesma lista do pedido web).</summary>
    public static IReadOnlyList<OpcaoDeFiltro> ModalidadesDeFrete { get; } =
    [
        new(0, "0 · Emitente"),
        new(1, "1 · Destinatário"),
        new(2, "2 · Terceiros"),
        new(3, "3 · Transporte próprio por conta do remetente"),
        new(4, "4 · Transporte próprio por conta do destinatário"),
        new(9, "9 · Sem transporte"),
    ];

    /// <summary>As presenças do comprador que o servidor aceita.</summary>
    public static IReadOnlyList<OpcaoDeFiltro> PresencasDoComprador { get; } =
    [
        new(1, "1 · Presencial"),
        new(2, "2 · Internet"),
        new(3, "3 · Teleatendimento"),
        new(4, "4 · Delivery"),
        new(5, "5 · Fora do estabelecimento"),
        new(9, "9 · Outros"),
    ];

    /// <summary>As empresas em que o cliente pode retirar o pedido (as mesmas do pedido).</summary>
    public IReadOnlyList<OpcaoDeFiltro> EmpresasDeRetirada => Empresas;

    /// <summary>O usuário conectado, que assina o pedido no servidor (somente leitura).</summary>
    public string VendedorTexto => _vendedor;

    /// <summary>"Gerar NF-e: Sim": no pedido de saída normal a nota é sempre gerada (somente leitura).</summary>
    public string GerarNfeTexto => "Sim";

    /// <summary>A aba aberta: 0 Cabeçalho, 1 Itens, 2 Produto, 3 Observações.</summary>
    [ObservableProperty]
    public partial int AbaSelecionada { get; set; }

    /// <summary>A sub-aba aberta dentro da aba Cabeçalho: 0 Cliente, 1 Condições, 2 Entrega, 3 Transporte, 4 Fiscal, 5 Frete e desconto. Fica lembrada ao sair da aba e voltar.</summary>
    [ObservableProperty]
    public partial int SubAbaSelecionada { get; set; }

    /// <summary>Como o pedido chega ao cliente.</summary>
    [ObservableProperty]
    public partial ModoDeEndereco ModoDoEndereco { get; set; }

    /// <summary>A empresa em que o cliente retira o pedido.</summary>
    [ObservableProperty]
    public partial OpcaoDeFiltro? RetiradaSelecionada { get; set; }

    /// <summary>A modalidade do frete.</summary>
    [ObservableProperty]
    public partial OpcaoDeFiltro? ModalidadeSelecionada { get; set; }

    /// <summary>A presença do comprador.</summary>
    [ObservableProperty]
    public partial OpcaoDeFiltro? PresencaSelecionada { get; set; }

    /// <summary>A natureza da operação (vazia: o servidor usa a do CFOP predominante dos itens).</summary>
    [ObservableProperty]
    public partial string NaturezaTexto { get; set; } = string.Empty;

    /// <summary>A espécie dos volumes.</summary>
    [ObservableProperty]
    public partial string EspecieTexto { get; set; } = string.Empty;

    /// <summary>A quantidade de volumes, como texto.</summary>
    [ObservableProperty]
    public partial string VolumeTexto { get; set; } = string.Empty;

    /// <summary>O peso bruto em kg, como texto.</summary>
    [ObservableProperty]
    public partial string PesoBrutoTexto { get; set; } = string.Empty;

    /// <summary>O peso líquido em kg, como texto.</summary>
    [ObservableProperty]
    public partial string PesoLiquidoTexto { get; set; } = string.Empty;

    /// <summary>O CPF ou CNPJ do consumidor (só para o cliente consumidor final).</summary>
    [ObservableProperty]
    public partial string CpfCnpjConsumidorTexto { get; set; } = string.Empty;

    /// <summary>As informações complementares da NF-e.</summary>
    [ObservableProperty]
    public partial string InfoAdicionaisTexto { get; set; } = string.Empty;

    /// <summary>O nome da transportadora escolhida, ou "Nenhuma transportadora".</summary>
    [ObservableProperty]
    public partial string TransportadoraNome { get; set; } = "Nenhuma transportadora";

    /// <summary>O documento da transportadora escolhida.</summary>
    [ObservableProperty]
    public partial string TransportadoraDetalhe { get; set; } = string.Empty;

    /// <summary>As linhas da prévia das parcelas ("1/3  10/01/2027  R$ 333,33").</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> LinhasDasParcelas { get; set; } = [];

    /// <summary>"3 parcelas": o que se mostra quando o plano não traz o intervalo entre as parcelas (sem datas).</summary>
    [ObservableProperty]
    public partial string ResumoDasParcelas { get; set; } = string.Empty;

    /// <summary>O texto da busca da aba Produto.</summary>
    [ObservableProperty]
    public partial string TextoDaBuscaDaAbaProduto { get; set; } = string.Empty;

    /// <summary>Os produtos da aba Produto, com o preço de tabela.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<LinhaDoProdutoDaAba> ProdutosDaAba { get; set; } = [];

    /// <summary>O produto selecionado na lista da aba Produto.</summary>
    [ObservableProperty]
    public partial LinhaDoProdutoDaAba? ProdutoDaAbaSelecionado { get; set; }

    /// <summary>"Adicionado" por um instante depois de incluir um produto pela aba Produto.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MostrarAdicionado))]
    public partial string TextoDeAdicionado { get; set; } = string.Empty;

    /// <summary>O aviso "Adicionado" está à vista.</summary>
    public bool MostrarAdicionado => TextoDeAdicionado.Length > 0;

    /// <summary>O pedido sai sem endereço.</summary>
    public bool EnderecoSemEndereco
    {
        get => ModoDoEndereco == ModoDeEndereco.SemEndereco;
        set => EscolherModo(value, ModoDeEndereco.SemEndereco);
    }

    /// <summary>O cliente retira em uma empresa.</summary>
    public bool EnderecoRetirada
    {
        get => ModoDoEndereco == ModoDeEndereco.Retirada;
        set => EscolherModo(value, ModoDeEndereco.Retirada);
    }

    /// <summary>A entrega vai a um endereço do cliente.</summary>
    public bool EnderecoEntrega
    {
        get => ModoDoEndereco == ModoDeEndereco.Entrega;
        set => EscolherModo(value, ModoDeEndereco.Entrega);
    }

    /// <summary>A opção "Entrega ao cliente" só existe com um cliente escolhido.</summary>
    public bool PodeEscolherEntrega => Editavel && _clienteId is not null;

    /// <summary>O CPF ou CNPJ do consumidor só aparece quando o cliente escolhido é o consumidor final.</summary>
    public bool MostrarCpfCnpjConsumidor => _cliente is { ConsumidorFinal: true };

    /// <summary>Há uma transportadora escolhida.</summary>
    public bool TemTransportadora => _transportadoraId is not null;

    /// <summary>A aba Itens abre com a empresa e o cliente escolhidos.</summary>
    public bool ItensHabilitada => EmpresaSelecionada?.Id is not null && _clienteId is not null;

    /// <summary>A aba Produto abre com a empresa escolhida, enquanto o pedido pode ser editado.</summary>
    public bool ProdutoHabilitada => Editavel && EmpresaSelecionada?.Id is not null;

    /// <summary>Empresa e cliente só mudam enquanto o pedido não tem itens (como no pedido web).</summary>
    public bool PodeTrocarEmpresaECliente => Editavel && Itens.Count == 0;

    /// <summary>"Remova os itens para alterar a empresa e o cliente." quando há itens.</summary>
    public string TextoDaTravaDeEmpresaECliente => Editavel && Itens.Count > 0 ? "Remova os itens para alterar a empresa e o cliente." : string.Empty;

    /// <summary>Existe o aviso da trava de empresa e cliente.</summary>
    public bool TemTravaDeEmpresaECliente => TextoDaTravaDeEmpresaECliente.Length > 0;

    /// <summary>O que falta para as abas Itens e Produto abrirem (vazio quando as duas estão abertas).</summary>
    public string TextoDeApoioDasAbas
    {
        get
        {
            if (!Editavel)
            {
                return string.Empty;
            }

            var semEmpresa = EmpresaSelecionada?.Id is null;
            var semCliente = _clienteId is null;

            return (semEmpresa, semCliente) switch
            {
                (true, true) => "As abas Itens e Produto abrem depois que você escolher a empresa e o cliente.",
                (true, false) => "As abas Itens e Produto abrem depois que você escolher a empresa.",
                (false, true) => "A aba Itens abre depois que você escolher o cliente.",
                _ => string.Empty,
            };
        }
    }

    /// <summary>Existe o texto do que falta para as abas abrirem.</summary>
    public bool TemApoioDasAbas => TextoDeApoioDasAbas.Length > 0;

    /// <summary>O título da aba Cabeçalho, com o ponto quando há problema nos campos dela.</summary>
    public string TituloDaAbaCabecalho => "Cabeçalho" + PontoDaAba(AbaCabecalho);

    /// <summary>O título da sub-aba Cliente, com o ponto quando há problema nos campos dela.</summary>
    public string TituloDaSubAbaCliente => "Cliente" + PontoDaSubAba(SubAbaCliente);

    /// <summary>O título da sub-aba Condições, com o ponto quando há problema nos campos dela.</summary>
    public string TituloDaSubAbaCondicoes => "Condições" + PontoDaSubAba(SubAbaCondicoes);

    /// <summary>O título da sub-aba Entrega, com o ponto quando há problema nos campos dela.</summary>
    public string TituloDaSubAbaEntrega => "Entrega" + PontoDaSubAba(SubAbaEntrega);

    /// <summary>O título da sub-aba Transporte, com o ponto quando há problema nos campos dela.</summary>
    public string TituloDaSubAbaTransporte => "Transporte" + PontoDaSubAba(SubAbaTransporte);

    /// <summary>O título da sub-aba Fiscal, com o ponto quando há problema nos campos dela.</summary>
    public string TituloDaSubAbaFiscal => "Fiscal" + PontoDaSubAba(SubAbaFiscal);

    /// <summary>O título da sub-aba Frete e desconto, com o ponto quando há problema nos campos dela.</summary>
    public string TituloDaSubAbaFreteEDesconto => "Frete e desconto" + PontoDaSubAba(SubAbaFreteEDesconto);

    /// <summary>O título da aba Itens com a quantidade de itens.</summary>
    public string TituloDaAbaItens => $"Itens ({Formatacao.Inteiro(Itens.Count)})" + PontoDaAba(AbaItens);

    /// <summary>O título da aba Produto.</summary>
    public string TituloDaAbaProduto => "Produto";

    /// <summary>O título da aba Observações, com o ponto quando há problema nos campos dela.</summary>
    public string TituloDaAbaObservacoes => "Observações" + PontoDaAba(AbaObservacoes);

    /// <summary>"Parcelas (estimativa)".</summary>
    public string TituloDasParcelas => "Parcelas (estimativa)";

    /// <summary>"O servidor define as datas e os valores ao enviar."</summary>
    public string TextoDeApoioDasParcelas => "O servidor define as datas e os valores ao enviar.";

    /// <summary>Há prévia das parcelas (com datas ou só o número de parcelas).</summary>
    public bool MostrarParcelas => LinhasDasParcelas.Count > 0 || ResumoDasParcelas.Length > 0;

    /// <summary>A prévia tem datas e valores.</summary>
    public bool ParcelasComData => LinhasDasParcelas.Count > 0;

    /// <summary>"Natureza da operação: se ficar vazia, o servidor usa a descrição do CFOP predominante dos itens."</summary>
    public string TextoDeApoioDaNatureza => "Automático: descrição do CFOP predominante dos itens.";

    /// <summary>"Vai no campo de informações complementares da nota."</summary>
    public string TextoDeApoioDasInformacoes => "Vai no campo de informações complementares da nota.";

    /// <summary>O estoque não existe offline.</summary>
    public string TextoDeApoioDaAbaProduto => "O preço é o da tabela da empresa e da região do pedido. O estoque só aparece no OpusDom pela internet.";

    /// <summary>Erro da retirada.</summary>
    public string ErroDaRetirada => ErroDoCabecalho("Cabecalho.EnderecoRetirada");

    /// <summary>Erro da transportadora.</summary>
    public string ErroDaTransportadora => ErroDoCabecalho("Cabecalho.Transportadora");

    /// <summary>Erro da modalidade do frete.</summary>
    public string ErroDaModalidade => ErroDoCabecalho("Cabecalho.FreteModalidade");

    /// <summary>Erro da presença do comprador.</summary>
    public string ErroDaPresenca => ErroDoCabecalho("Cabecalho.IndicadorPresenca");

    /// <summary>Erro da natureza da operação.</summary>
    public string ErroDaNatureza => ErroDoCabecalho("Cabecalho.Natureza");

    /// <summary>Erro do CPF ou CNPJ do consumidor.</summary>
    public string ErroDoCpfCnpj => ErroDoCabecalho("Cabecalho.CpfCnpjConsumidor");

    /// <summary>Erro da espécie.</summary>
    public string ErroDaEspecie => ErroDoCabecalho("Cabecalho.Especie");

    /// <summary>Erro do volume.</summary>
    public string ErroDoVolume => ErroDoCabecalho("Cabecalho.Volume");

    /// <summary>Erro do peso bruto.</summary>
    public string ErroDoPesoBruto => ErroDoCabecalho("Cabecalho.PesoBruto");

    /// <summary>Erro do peso líquido.</summary>
    public string ErroDoPesoLiquido => ErroDoCabecalho("Cabecalho.PesoLiquido");

    /// <summary>Erro das informações complementares.</summary>
    public string ErroDasInformacoes => ErroDoCabecalho("Cabecalho.InfoAdicionais");

    /// <summary>Existe mensagem de erro.</summary>
    public bool TemMensagemDeErro => MensagemDeErro.Length > 0;

    /// <summary>Existe mensagem do fechamento.</summary>
    public bool TemMensagemDeFechamento => MensagemDeFechamento.Length > 0;

    /// <summary>Existe mensagem da área de itens.</summary>
    public bool TemMensagemDosItens => MensagemDosItens.Length > 0;

    /// <summary>Há problemas que impedem fechar.</summary>
    public bool TemProblemas => Problemas.Count > 0;

    /// <summary>Nenhum problema: o pedido pode ser fechado.</summary>
    public bool SemProblemas => Problemas.Count == 0;

    /// <summary>Mostra "Nenhum ponto pendente": só um rascunho sem problemas (pedido na fila, enviado ou recusado não se fecha de novo).</summary>
    public bool MostrarPedidoPronto => SemProblemas && Editavel;

    /// <summary>O título da lista de problemas.</summary>
    public string TextoDosProblemas => Problemas.Count == 1 ? "Falta 1 ponto para fechar o pedido" : $"Faltam {Problemas.Count} pontos para fechar o pedido";

    /// <summary>O pedido ainda não tem item.</summary>
    public bool SemItens => Itens.Count == 0;

    /// <summary>Erro do cliente (aparece depois de uma tentativa de fechar).</summary>
    public string ErroDoCliente => ErroDoCabecalho("Cabecalho.Cliente");

    /// <summary>Erro da empresa.</summary>
    public string ErroDaEmpresa => ErroDoCabecalho("Cabecalho.Empresa");

    /// <summary>Erro da região.</summary>
    public string ErroDaRegiao => ErroDoCabecalho("Cabecalho.Regiao");

    /// <summary>Erro do tipo de cobrança.</summary>
    public string ErroDoTipo => ErroDoCabecalho("Cabecalho.TipoCobranca");

    /// <summary>Erro do plano de pagamento.</summary>
    public string ErroDoPlano => ErroDoCabecalho("Cabecalho.PlanoPagamento");

    /// <summary>Erro do endereço.</summary>
    public string ErroDoEndereco => ErroDoCabecalho("Cabecalho.Endereco");

    /// <summary>Erro da data prevista.</summary>
    public string ErroDaData => ErroDoCabecalho("Cabecalho.DataPrevista");

    /// <summary>Erro do frete.</summary>
    public string ErroDoFrete => ErroDoCabecalho("Cabecalho.Frete");

    /// <summary>Erro do desconto do pedido.</summary>
    public string ErroDoDesconto => ErroDoCabecalho("Cabecalho.Desconto");

    /// <summary>Espera o salvamento e a conferência em curso terminarem (os testes usam).</summary>
    /// <returns>Conclui quando terminaram.</returns>
    public async Task AguardarAsync()
    {
        await _ultimaOperacao;
        await _ultimoSalvamento;
        await _analise.Ultima;
        await _buscaDaAbaProduto.Ultima;
    }

    /// <summary>Grava agora o que ainda não foi gravado (sem esperar o atraso do salvamento automático).</summary>
    /// <param name="forcar"><c>true</c> grava mesmo que nada tenha mudado ou que o pedido ainda esteja vazio.</param>
    /// <returns><c>true</c> se está tudo gravado; <c>false</c> se a gravação falhou.</returns>
    public async Task<bool> SalvarAgoraAsync(bool forcar = false)
    {
        await _trava.WaitAsync();
        try
        {
            if (_encerrado || !Editavel)
            {
                return true;
            }

            if (!_sujo && !forcar)
            {
                return true;
            }

            var instantaneo = Montar();
            if (!forcar && !_persistido && instantaneo.EstaVazio)
            {
                _sujo = false;

                return true;
            }

            var versao = _versao;
            PedidoLocal salvo;
            try
            {
                salvo = await Task.Run(() => _modulo.Repositorio.Salvar(instantaneo));
            }
            catch (Exception excecao) when (excecao is SqliteException or InvalidOperationException)
            {
                EstadoDoSalvamento = "Não foi possível salvar este pedido neste computador.";

                return false;
            }

            _persistido = true;
            _pedido = _pedido with { NumeroLocal = salvo.NumeroLocal, AtualizadoEm = salvo.AtualizadoEm };
            if (versao == _versao)
            {
                _sujo = false;
            }

            OnPropertyChanged(nameof(Titulo));
            EstadoDoSalvamento = "Salvo agora";

            return true;
        }
        finally
        {
            _trava.Release();
        }
    }

    /// <summary>Grava o que falta, apaga o rascunho que não saiu do vazio e deixa de salvar: o editor vai fechar.</summary>
    /// <returns>Conclui quando terminou.</returns>
    public async Task EncerrarAsync()
    {
        CancelarSalvamentoAgendado();
        await SalvarAgoraAsync();
        await _trava.WaitAsync();
        try
        {
            if (!_encerrado && _persistido && Editavel && Montar().EstaVazio)
            {
                await Task.Run(() => _modulo.Repositorio.Excluir(_pedido.Id));
            }

            _encerrado = true;
        }
        catch (SqliteException)
        {
            _encerrado = true;
        }
        finally
        {
            _trava.Release();
        }
    }

    /// <summary>Deixa de salvar e de conferir sem gravar nada: o app vai apagar o banco local (Sair da conta).</summary>
    public void Descartar()
    {
        _encerrado = true;
        CancelarSalvamentoAgendado();
    }

    /// <summary>Salva o que falta (de forma síncrona, como o app fecha) e solta as buscas.</summary>
    public void Dispose()
    {
        CancelarSalvamentoAgendado();
        if (!_encerrado && _sujo && Editavel && _trava.Wait(TimeSpan.FromSeconds(2)))
        {
            try
            {
                var instantaneo = Montar();
                if (_persistido || !instantaneo.EstaVazio)
                {
                    _modulo.Repositorio.Salvar(instantaneo);
                }
            }
            catch (Exception excecao) when (excecao is SqliteException or InvalidOperationException)
            {
                // O app está fechando: sem como avisar. O que foi salvo antes continua no banco.
            }
            finally
            {
                _trava.Release();
            }
        }

        _encerrado = true;
        _analise.Dispose();
        if (_cadastroDeCliente is not null)
        {
            _cadastroDeCliente.Repositorio.Alterado -= AoMudarOsClientesCadastrados;
        }

        _buscaDaAbaProduto.Dispose();
        _cancelamentoDoAviso?.Cancel();
    }

    /// <summary>Volta para a lista (salva antes).</summary>
    /// <returns>Conclui quando o editor pediu para fechar.</returns>
    [RelayCommand]
    public async Task VoltarAsync()
    {
        await EncerrarAsync();
        _aoSair();
    }

    /// <summary>Fecha o pedido: salva, confere as regras e, se tudo está certo, deixa o pedido pronto para enviar.</summary>
    /// <returns>Conclui quando terminou.</returns>
    [RelayCommand]
    public async Task FecharPedidoAsync()
    {
        if (!Editavel || _encerrado)
        {
            return;
        }

        CancelarSalvamentoAgendado();
        if (!await SalvarAgoraAsync(forcar: true))
        {
            MensagemDeFechamento = "Não foi possível salvar o pedido neste computador.";

            return;
        }

        var deLeitura = ProblemasDeLeitura();
        if (deLeitura.Count > 0)
        {
            _mostrarErrosDoCabecalho = true;
            AtualizarProblemas();
            MensagemDeFechamento = "Corrija os campos destacados antes de fechar o pedido.";
            SolicitarFocoNoPrimeiroProblema();

            return;
        }

        var resultado = await Task.Run(() => _modulo.Repositorio.Fechar(_pedido.Id));
        if (resultado.Fechado && resultado.Pedido is { } fechado)
        {
            _pedido = _pedido with { Situacao = fechado.Situacao, FechadoEm = fechado.FechadoEm, AtualizadoEm = fechado.AtualizadoEm };
            _sujo = false;
            _mostrarErrosDoCabecalho = false;
            MensagemDeFechamento = string.Empty;
            EstadoDoSalvamento = "Pedido fechado";
            _problemasDoValidador = [];
            AtualizarProblemas();
            NotificarSituacao();

            return;
        }

        _mostrarErrosDoCabecalho = true;
        _problemasDoValidador = resultado.Problemas;
        AtualizarProblemas();
        MensagemDeFechamento = resultado.Problemas.Count == 1
            ? "O pedido não pode ser fechado ainda. Corrija o ponto da lista."
            : "O pedido não pode ser fechado ainda. Corrija os pontos da lista.";
        SolicitarFocoNoPrimeiroProblema();
        _analise.Agendar(Montar());
    }

    /// <summary>Reabre o pedido que está na fila para editar de novo.</summary>
    /// <returns>Conclui quando terminou.</returns>
    [RelayCommand]
    public async Task ReabrirAsync()
    {
        if (!_pedido.EstaFechado || _encerrado)
        {
            return;
        }

        await ReabrirOuCorrigirAsync("Pedido reaberto");
    }

    /// <summary>Corrige o pedido que o servidor recusou: volta a rascunho (o mesmo pedido) com o motivo da recusa à vista.</summary>
    /// <returns>Conclui quando terminou.</returns>
    [RelayCommand]
    public async Task CorrigirAsync()
    {
        if (!_pedido.EstaRecusado || _encerrado)
        {
            return;
        }

        await ReabrirOuCorrigirAsync("Pedido reaberto para correção");
    }

    /// <summary>
    /// Lê de novo a situação do pedido no banco local e o que a fila de envio guarda dele (o pedido na fila que acabou de ser enviado, por exemplo).
    /// Não mexe no que a pessoa está digitando: um pedido em rascunho não muda por causa da fila.
    /// </summary>
    public void AtualizarEnvio()
    {
        if (_encerrado || !_persistido || Editavel)
        {
            return;
        }

        PedidoLocal? atual;
        try
        {
            atual = _modulo.Repositorio.Obter(_pedido.Id);
        }
        catch (SqliteException)
        {
            return;
        }

        if (atual is null)
        {
            return;
        }

        _pedido = _pedido with { Situacao = atual.Situacao, FechadoEm = atual.FechadoEm, AtualizadoEm = atual.AtualizadoEm };
        NotificarSituacao();
    }

    private async Task ReabrirOuCorrigirAsync(string estadoDoSalvamento)
    {
        var reaberto = await Task.Run(() => _modulo.Repositorio.Reabrir(_pedido.Id));
        if (reaberto is null)
        {
            AtualizarEnvio();
            MensagemDeErro = _pedido.EstaEnviando || _pedido.EstaEnviado
                ? "O pedido já saiu para o servidor e não pode ser reaberto."
                : "Não foi possível reabrir o pedido.";

            return;
        }

        _pedido = _pedido with { Situacao = reaberto.Situacao, FechadoEm = null, AtualizadoEm = reaberto.AtualizadoEm };
        MensagemDeErro = string.Empty;
        MensagemDeFechamento = string.Empty;
        EstadoDoSalvamento = estadoDoSalvamento;
        NotificarSituacao();
        _analise.Agendar(Montar());
    }

    /// <summary>Exclui o pedido, depois de confirmar.</summary>
    /// <returns>Conclui quando terminou.</returns>
    [RelayCommand]
    public async Task ExcluirAsync()
    {
        if (_encerrado || !PodeExcluir)
        {
            return;
        }

        var confirmou = await _dialogos.ConfirmarAsync(
            _persistido ? $"Excluir o {Titulo.ToLowerInvariant()}? Isso não pode ser desfeito." : "Descartar este pedido? Isso não pode ser desfeito.",
            "Excluir",
            "Cancelar");
        if (!confirmou)
        {
            return;
        }

        CancelarSalvamentoAgendado();
        await _trava.WaitAsync();
        try
        {
            if (_persistido && !await Task.Run(() => _modulo.Repositorio.Excluir(_pedido.Id)))
            {
                // O pedido já saiu para o servidor (enviando ou enviado) enquanto a pessoa decidia: não é mais dela para apagar.
                AtualizarEnvio();
                MensagemDeErro = "O pedido já saiu para o servidor e não pode ser excluído.";

                return;
            }

            _encerrado = true;
        }
        catch (SqliteException)
        {
            MensagemDeErro = "Não foi possível excluir o pedido.";

            return;
        }
        finally
        {
            _trava.Release();
        }

        _aoSair();
    }

    /// <summary>
    /// Abre o diálogo "Pesquisar cliente" e, escolhido o cadastro, faz dele o cliente do pedido (com a trava de empresa e cliente de sempre). O botão
    /// "Cadastrar cliente" do diálogo grava o cliente novo (inclusive offline) e ele volta já escolhido.
    /// </summary>
    /// <returns>Conclui quando o diálogo fechou e o cliente foi aplicado (ou não).</returns>
    [RelayCommand]
    public Task EscolherClienteAsync()
    {
        _ultimaOperacao = PesquisarEAplicarClienteAsync();

        return _ultimaOperacao;
    }

    /// <summary>
    /// Confere o texto do campo "ID do cliente" (Enter ou Tab): só dígitos, até 9, busca o cliente pelo id e o faz cliente do pedido; qualquer outro texto (CPF,
    /// CNPJ, razão social, parte do nome, números com 10 ou mais dígitos) é pesquisado pela mesma consulta do diálogo "Pesquisar cliente": se acha exatamente
    /// um cadastro ativo, ele vira o cliente do pedido sem abrir o diálogo; se não acha nenhum ou acha vários, o diálogo abre já com o texto e a busca feita.
    /// Escolhido o cliente, o foco vai ao próximo campo do cabeçalho.
    /// </summary>
    /// <returns>Conclui quando o cliente foi aplicado (ou o motivo de não aplicar foi mostrado).</returns>
    [RelayCommand]
    public Task ConfirmarClienteDoCampoAsync()
    {
        _ultimaOperacao = ResolverClienteDoCampoAsync();

        return _ultimaOperacao;
    }

    /// <summary>Abre o diálogo "Pesquisar cliente" pela lupa ou pela tecla F2 do campo "ID do cliente"; o texto digitado (que não seja um ID) vai para a busca. Mesmo com um só resultado o usuário precisa selecionar o cadastro.</summary>
    /// <returns>Conclui quando o diálogo fechou e o cliente escolhido foi aplicado (ou não).</returns>
    [RelayCommand]
    public Task PesquisarClienteDoCampoAsync()
    {
        var texto = IdDoClienteTexto.Trim();
        var ehId = EhIdDoCliente(texto) || string.Equals(texto, _textoDoIdDoClienteMostrado, StringComparison.Ordinal);
        _ultimaOperacao = PesquisarEAplicarClienteDoCampoAsync(ehId ? string.Empty : texto);

        return _ultimaOperacao;
    }

    /// <summary>Abre o diálogo "Pesquisar transportadora" (só cadastros marcados como transportadora) e faz do escolhido a transportadora do pedido.</summary>
    /// <returns>Conclui quando o diálogo fechou e a transportadora foi aplicada (ou não).</returns>
    [RelayCommand]
    public Task EscolherTransportadoraAsync()
    {
        _ultimaOperacao = PesquisarEAplicarTransportadoraAsync();

        return _ultimaOperacao;
    }

    /// <summary>
    /// Confere o ID digitado na linha de entrada (Enter ou Tab no campo): só dígitos busca o produto pelo id; texto abre o diálogo "Pesquisar produto" já com
    /// o texto e a busca feita. Achado o produto, mostra nome e unidade, preenche o valor unitário e leva o foco à quantidade.
    /// </summary>
    /// <returns>Conclui quando o produto foi achado (ou o motivo de não achar foi mostrado).</returns>
    [RelayCommand]
    public Task ConfirmarProdutoDaEntradaAsync()
    {
        _ultimaOperacao = ResolverProdutoDaEntradaAsync();

        return _ultimaOperacao;
    }

    /// <summary>Abre o diálogo "Pesquisar produto" (a lupa e a tecla F2 da linha de entrada); o texto com letras já digitado no ID vai para a busca.</summary>
    /// <returns>Conclui quando o diálogo fechou e o produto escolhido foi conferido.</returns>
    [RelayCommand]
    public Task PesquisarProdutoAsync()
    {
        var texto = IdDoProdutoTexto.Trim();
        _ultimaOperacao = PesquisarEEscolherProdutoAsync(SoTemDigitos(texto) ? string.Empty : texto);

        return _ultimaOperacao;
    }

    /// <summary>Lança no pedido o item da linha de entrada (ID, quantidade, valor unitário e desconto), limpa a linha e devolve o foco ao ID.</summary>
    /// <returns>Conclui quando o item entrou (ou o motivo de não entrar foi mostrado).</returns>
    [RelayCommand]
    public Task AdicionarItemDaEntradaAsync()
    {
        _ultimaOperacao = IncluirDaEntradaAsync();

        return _ultimaOperacao;
    }

    /// <summary>Leva o foco ao campo do problema.</summary>
    /// <param name="problema">O problema da lista.</param>
    [RelayCommand]
    public void IrParaProblema(ItemDeProblema? problema)
    {
        if (problema is not null)
        {
            SolicitarFoco(problema.Campo);
        }
    }

    /// <summary>Tira a transportadora do pedido.</summary>
    [RelayCommand]
    public void LimparTransportadora()
    {
        if (!Editavel || _transportadoraId is null)
        {
            return;
        }

        DefinirTransportadora(null, null);
        AoAlterar();
    }

    /// <summary>
    /// Abre o diálogo do item para um produto da aba Produto (modo "incluir": quantidade 1 e valor unitário igual ao preço de tabela), como o duplo clique e o
    /// Enter na lista. Ninguém inclui um produto sem passar por ele. Confirmado, o item entra no pedido (o mesmo produto de novo entra em outra linha, como em
    /// "Adicionar item"); cancelado, nada entra.
    /// </summary>
    /// <param name="produto">A linha da lista; <c>null</c> usa a selecionada.</param>
    /// <returns>Conclui quando o diálogo fechou e o item entrou (ou não).</returns>
    [RelayCommand]
    public Task AdicionarProdutoDaAbaAsync(LinhaDoProdutoDaAba? produto = null)
    {
        var alvo = produto ?? ProdutoDaAbaSelecionado;
        if (alvo is null || !ProdutoHabilitada)
        {
            return Task.CompletedTask;
        }

        _ultimaOperacao = IncluirProdutoDaAbaAsync(alvo.Id);

        return _ultimaOperacao;
    }

    /// <summary>
    /// Abre o diálogo do item de uma linha da tabela (duplo clique ou Enter na linha): "editar" num pedido em rascunho, "ver" nos demais. Confirmado, a
    /// quantidade, o valor unitário e a descrição passam para a linha pela rota normal de alteração (recalcula, valida e salva).
    /// </summary>
    /// <param name="linha">A linha da tabela de itens.</param>
    /// <returns>Conclui quando o diálogo fechou e a linha foi atualizada (ou não).</returns>
    [RelayCommand]
    public Task EditarItemAsync(LinhaDoItemViewModel? linha)
    {
        _ultimaOperacao = AbrirDialogoDoItemAsync(linha);

        return _ultimaOperacao;
    }

    /// <summary>
    /// Abre a janela "Informações do produto" de uma linha da tabela de itens (botão "Informações" ou F3 com a linha marcada). Vale em qualquer situação do
    /// pedido: ajuda o vendedor e o cliente mesmo com o pedido já enviado.
    /// </summary>
    /// <param name="linha">A linha da tabela de itens.</param>
    /// <returns>Conclui quando a janela fechou.</returns>
    [RelayCommand]
    public Task MostrarInformacoesDoItemAsync(LinhaDoItemViewModel? linha)
    {
        if (linha is null || _encerrado || !Itens.Contains(linha))
        {
            return Task.CompletedTask;
        }

        _ultimaOperacao = AbrirInformacoesAsync(linha.ProdutoId);

        return _ultimaOperacao;
    }

    /// <summary>
    /// Abre a janela "Informações do produto" de uma linha da lista da aba Produto (botão "Informações" ou F3 com a linha marcada).
    /// </summary>
    /// <param name="produto">A linha da lista; <c>null</c> usa a marcada.</param>
    /// <returns>Conclui quando a janela fechou.</returns>
    [RelayCommand]
    public Task MostrarInformacoesDoProdutoDaAbaAsync(LinhaDoProdutoDaAba? produto = null)
    {
        var alvo = produto ?? ProdutoDaAbaSelecionado;
        if (alvo is null || _encerrado)
        {
            return Task.CompletedTask;
        }

        _ultimaOperacao = AbrirInformacoesAsync(alvo.Id);

        return _ultimaOperacao;
    }

    /// <summary>Espera a busca da aba Produto em curso (a que o último texto digitado disparou) terminar; os testes e o Enter na caixa de busca usam.</summary>
    /// <returns>Conclui quando o resultado chegou (ou a busca foi substituída).</returns>
    public Task AguardarBuscaDaAbaProdutoAsync() => _buscaDaAbaProduto.Ultima;

    private static int AbaDoCampoSemTrava(string campo) => campo switch
    {
        "Cabecalho.Observacao" or "Cabecalho.InfoAdicionais" => AbaObservacoes,
        CampoDaBuscaDaAbaProduto => AbaProduto,
        _ when campo.StartsWith("Itens", StringComparison.Ordinal) => AbaItens,
        _ => AbaCabecalho,
    };

    /// <summary>A sub-aba da aba Cabeçalho em que está o campo (a primeira, Cliente, para o que não tem sub-aba própria).</summary>
    private static int SubAbaDoCampo(string campo) => campo switch
    {
        "Cabecalho.TipoCobranca" or "Cabecalho.PlanoPagamento" or "Cabecalho.DataPrevista" => SubAbaCondicoes,
        "Cabecalho.Endereco" or "Cabecalho.EnderecoRetirada" => SubAbaEntrega,
        "Cabecalho.Transportadora" or "Cabecalho.FreteModalidade" or "Cabecalho.IndicadorPresenca" => SubAbaTransporte,
        "Cabecalho.Natureza" or "Cabecalho.CpfCnpjConsumidor" or "Cabecalho.Especie" or "Cabecalho.Volume" or "Cabecalho.PesoBruto" or "Cabecalho.PesoLiquido" => SubAbaFiscal,
        "Cabecalho.Frete" or "Cabecalho.Desconto" => SubAbaFreteEDesconto,
        _ => SubAbaCliente,
    };

    private string PontoDaSubAba(int subAba) =>
        _mostrarErrosDoCabecalho && Problemas.Any(problema => AbaDoCampoSemTrava(problema.Campo) == AbaCabecalho && SubAbaDoCampo(problema.Campo) == subAba)
            ? " •"
            : string.Empty;

    private string PontoDaAba(int aba) =>
        Problemas.Any(problema => AbaDoCampoSemTrava(problema.Campo) == aba && (_mostrarErrosDoCabecalho || problema.Campo.StartsWith("Itens[", StringComparison.Ordinal)))
            ? " •"
            : string.Empty;

    /// <summary>Abre a aba do campo (a do cabeçalho se a dele ainda não pode abrir) e pede o foco nele.</summary>
    private void SolicitarFoco(string campo)
    {
        var aba = AbaDoCampoSemTrava(campo);
        var abaAberta = aba == AbaItens && !ItensHabilitada ? AbaCabecalho : aba;
        if (abaAberta == AbaCabecalho)
        {
            SubAbaSelecionada = SubAbaDoCampo(campo);
        }

        AbaSelecionada = abaAberta;
        FocoSolicitado?.Invoke(campo);
    }

    private void EscolherModo(bool marcado, ModoDeEndereco modo)
    {
        if (marcado)
        {
            ModoDoEndereco = modo;
        }
    }

    partial void OnEmpresaSelecionadaChanged(OpcaoDeFiltro? value)
    {
        if (!_atualizandoOpcoes && !_carregando && Editavel && Itens.Count > 0 && value?.Id != _empresaDoPedido)
        {
            // Com itens a empresa fica travada (como no pedido web): a escolha volta para a que o pedido tem.
            var anterior = Empresas.FirstOrDefault(opcao => opcao.Id == _empresaDoPedido);
            Trocar(() => EmpresaSelecionada = anterior);

            return;
        }

        _empresaDoPedido = value?.Id;
        NotificarAbas();
        if (_atualizandoOpcoes || _carregando)
        {
            return;
        }

        ReconstruirTipos(TipoSelecionado?.Id);
        ReconstruirPlanos(PlanoSelecionado?.Id);
        AoAlterar();
        BuscarNaAbaProduto();
    }

    partial void OnRegiaoSelecionadaChanged(OpcaoDeFiltro? value)
    {
        AoAlterar();
        BuscarNaAbaProduto();
    }

    partial void OnSubAbaSelecionadaChanged(int value)
    {
        if (value is < SubAbaCliente or > SubAbaFreteEDesconto)
        {
            SubAbaSelecionada = SubAbaCliente;
        }
    }

    partial void OnAbaSelecionadaChanged(int value)
    {
        if (value is < AbaCabecalho or > AbaObservacoes)
        {
            AbaSelecionada = AbaCabecalho;

            return;
        }

        if ((value == AbaItens && !ItensHabilitada) || (value == AbaProduto && !ProdutoHabilitada))
        {
            AbaSelecionada = AbaCabecalho;

            return;
        }

        if (value == AbaProduto)
        {
            BuscarNaAbaProduto(imediato: true);
        }
    }

    partial void OnModoDoEnderecoChanged(ModoDeEndereco value)
    {
        OnPropertyChanged(nameof(EnderecoSemEndereco));
        OnPropertyChanged(nameof(EnderecoRetirada));
        OnPropertyChanged(nameof(EnderecoEntrega));
        if (_atualizandoOpcoes || _carregando)
        {
            return;
        }

        Trocar(() =>
        {
            if (value != ModoDeEndereco.Retirada)
            {
                RetiradaSelecionada = null;
            }
            else
            {
                RetiradaSelecionada = Empresas.FirstOrDefault(opcao => opcao.Id == EmpresaSelecionada?.Id) ?? Empresas.FirstOrDefault();
            }

            if (value != ModoDeEndereco.Entrega)
            {
                EnderecoSelecionado = Enderecos.Count > 0 ? Enderecos[0] : null;
            }
            else if (EnderecoSelecionado?.Id is null && Enderecos.Count > 1)
            {
                EnderecoSelecionado = Enderecos[1];
            }
        });
        AoAlterar();
    }

    partial void OnRetiradaSelecionadaChanged(OpcaoDeFiltro? value) => AoAlterar();

    partial void OnModalidadeSelecionadaChanged(OpcaoDeFiltro? value) => AoAlterar();

    partial void OnPresencaSelecionadaChanged(OpcaoDeFiltro? value) => AoAlterar();

    partial void OnNaturezaTextoChanged(string value) => AoAlterar();

    partial void OnEspecieTextoChanged(string value) => AoAlterar();

    partial void OnVolumeTextoChanged(string value) => AoAlterar();

    partial void OnPesoBrutoTextoChanged(string value) => AoAlterar();

    partial void OnPesoLiquidoTextoChanged(string value) => AoAlterar();

    partial void OnCpfCnpjConsumidorTextoChanged(string value) => AoAlterar();

    partial void OnInfoAdicionaisTextoChanged(string value) => AoAlterar();

    partial void OnTextoDaBuscaDaAbaProdutoChanged(string value) => BuscarNaAbaProduto();

    partial void OnTipoSelecionadoChanged(OpcaoDeFiltro? value)
    {
        if (_atualizandoOpcoes || _carregando)
        {
            return;
        }

        ReconstruirPlanos(PlanoSelecionado?.Id);
        AoAlterar();
    }

    partial void OnPlanoSelecionadoChanged(OpcaoDeFiltro? value) => AoAlterar();

    partial void OnEnderecoSelecionadoChanged(OpcaoDeFiltro? value) => AoAlterar();

    partial void OnDataPrevistaChanged(DateTime? value) => AoAlterar();

    partial void OnObservacaoTextoChanged(string value) => AoAlterar();

    partial void OnOrcamentoChanged(bool value) => AoAlterar();

    partial void OnFreteTextoChanged(string value) => AoAlterar();

    partial void OnDescontoTextoChanged(string value) => AoAlterar();

    partial void OnIdDoClienteTextoChanged(string value)
    {
        if (!_atualizandoIdDoCliente)
        {
            // Digitar de novo apaga o aviso da tentativa anterior; o cliente do pedido só muda quando o novo é escolhido.
            MensagemDoCliente = string.Empty;
        }
    }

    partial void OnIdDoProdutoTextoChanged(string value)
    {
        if (!_atualizandoEntrada)
        {
            // O ID mudou depois de achado: o produto achado deixa de valer e o ID novo é conferido só no Enter, no Tab ou em "Adicionar".
            _produtoDaEntradaId = null;
            TextoDoProdutoDaEntrada = string.Empty;
            MensagemDaEntrada = string.Empty;
            if (PrecoDaEntradaTexto == _precoPreenchidoPeloApp)
            {
                PrecoDaEntradaTexto = string.Empty;
            }

            _precoPreenchidoPeloApp = null;
        }
    }

    private static string TextoDoEndereco(EnderecoDoCliente endereco)
    {
        var rua = string.Join(", ", new[] { endereco.Logradouro, endereco.Numero }.Where(parte => !string.IsNullOrWhiteSpace(parte)).Select(parte => parte!.Trim()));
        var cidade = string.Join("/", new[] { endereco.Cidade, endereco.Uf }.Where(parte => !string.IsNullOrWhiteSpace(parte)).Select(parte => parte!.Trim()));
        var partes = new[] { string.IsNullOrWhiteSpace(endereco.Apelido) ? "Endereço" : endereco.Apelido.Trim(), rua, cidade }.Where(parte => parte.Length > 0);

        return string.Join(" · ", partes);
    }

    private string ErroDoCabecalho(string campo) => _mostrarErrosDoCabecalho && _errosDoCabecalho.TryGetValue(campo, out var erro) ? erro : string.Empty;

    private void Carregar(PedidoLocal pedido)
    {
        _carregando = true;
        _pedido = pedido;
        _persistido = pedido.NumeroLocal > 0;
        Orcamento = pedido.Orcamento;
        ObservacaoTexto = pedido.Observacao ?? string.Empty;
        FreteTexto = pedido.Frete == 0m ? string.Empty : Formatacao.Moeda(pedido.Frete);
        DescontoTexto = pedido.Desconto == 0m ? string.Empty : Formatacao.Moeda(pedido.Desconto);
        DataPrevista = pedido.DataPrevista?.ToDateTime(TimeOnly.MinValue);
        NaturezaTexto = pedido.NaturezaOperacao ?? string.Empty;
        EspecieTexto = pedido.Especie ?? string.Empty;
        VolumeTexto = pedido.Volume?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        PesoBrutoTexto = pedido.PesoBruto is { } pesoBruto ? LeitorDeNumero.Quantidade(pesoBruto) : string.Empty;
        PesoLiquidoTexto = pedido.PesoLiquido is { } pesoLiquido ? LeitorDeNumero.Quantidade(pesoLiquido) : string.Empty;
        CpfCnpjConsumidorTexto = pedido.CpfCnpjConsumidor ?? string.Empty;
        InfoAdicionaisTexto = pedido.InfoAdicionais ?? string.Empty;
        ModalidadeSelecionada = ModalidadesDeFrete.FirstOrDefault(opcao => opcao.Id == (pedido.FreteModalidade ?? PedidoLocal.FreteModalidadePadrao))
            ?? new OpcaoDeFiltro(pedido.FreteModalidade, $"{pedido.FreteModalidade}");
        PresencaSelecionada = PresencasDoComprador.FirstOrDefault(opcao => opcao.Id == (pedido.IndicadorPresenca ?? PedidoLocal.IndicadorPresencaPadrao))
            ?? new OpcaoDeFiltro(pedido.IndicadorPresenca, $"{pedido.IndicadorPresenca}");
        ApresentarTransportadora(pedido.TransportadoraId);

        var empresaId = pedido.EmpresaId ?? (Empresas.Count == 1 ? Empresas[0].Id : null);
        EmpresaSelecionada = Empresas.FirstOrDefault(opcao => opcao.Id == empresaId);
        RegiaoSelecionada = Regioes.FirstOrDefault(opcao => opcao.Id == pedido.RegiaoId);

        ClienteLocal? cliente = null;
        if (pedido.ClienteId is { } clienteId)
        {
            try
            {
                cliente = _modulo.Catalogo.ObterCliente(clienteId);
            }
            catch (SqliteException)
            {
                MensagemDeErro = "Não foi possível ler os cadastros deste computador.";
            }
        }

        AplicarCabecalho(pedido with { EmpresaId = empresaId }, cliente);

        Itens.Clear();
        foreach (var item in pedido.Itens)
        {
            Itens.Add(NovaLinha(item));
        }

        Reindexar();
        _carregando = false;
        AtualizarTotais();
        NotificarSituacao();
        NotificarAbas();
        _analise.Agendar(Montar());
    }

    /// <summary>Põe na tela o cliente e as escolhas do cabeçalho que dependem dele (região, tipo, plano, endereço).</summary>
    private void AplicarCabecalho(PedidoLocal pedido, ClienteLocal? cliente)
    {
        var estavaAtualizando = _atualizandoOpcoes;
        _atualizandoOpcoes = true;
        try
        {
            _cliente = cliente;
            _clienteId = pedido.ClienteId;
            MostrarIdDoCliente(pedido.ClienteId);
            ClienteNome = cliente?.Nome ?? (pedido.ClienteId is null ? "Nenhum cliente escolhido" : "Cliente não encontrado nos cadastros");
            ClienteDetalhe = cliente is null
                ? string.Empty
                : string.Join(" · ", new[] { Formatacao.Documento(cliente.Documento), cliente.Enderecos.FirstOrDefault()?.Cidade?.Trim() }.Where(parte => !string.IsNullOrWhiteSpace(parte)));
            EmpresaSelecionada = Empresas.FirstOrDefault(opcao => opcao.Id == pedido.EmpresaId);
            RegiaoSelecionada = Regioes.FirstOrDefault(opcao => opcao.Id == pedido.RegiaoId);
            ReconstruirTipos(pedido.TipoCobrancaId);
            ReconstruirPlanos(pedido.PlanoPagamentoId);
            ReconstruirEnderecos(pedido.ClienteEnderecoId);
            ModoDoEndereco = pedido.EnderecoRetiradaEmpresaId is not null
                ? ModoDeEndereco.Retirada
                : pedido.ClienteEnderecoId is not null ? ModoDeEndereco.Entrega : ModoDeEndereco.SemEndereco;
            RetiradaSelecionada = pedido.EnderecoRetiradaEmpresaId is { } retiradaId
                ? Empresas.FirstOrDefault(opcao => opcao.Id == retiradaId) ?? new OpcaoDeFiltro(retiradaId, $"Empresa {retiradaId}")
                : null;
        }
        finally
        {
            _atualizandoOpcoes = estavaAtualizando;
        }

        OnPropertyChanged(nameof(MostrarCpfCnpjConsumidor));
        AtualizarAvisoDoClienteNovo();
        NotificarAbas();
    }

    private void ReconstruirTipos(long? tipoId)
    {
        var empresaId = EmpresaSelecionada?.Id;
        var lista = new List<OpcaoDeFiltro> { new(null, PadraoDoCliente) };
        lista.AddRange(_tipos
            .Where(tipo => (tipo.Ativo && (empresaId is not { } empresa || tipo.PermiteEmpresa(empresa))) || tipo.Id == tipoId)
            .OrderBy(tipo => tipo.Nome, StringComparer.CurrentCultureIgnoreCase)
            .Select(tipo => new OpcaoDeFiltro(tipo.Id, tipo.Nome)));
        Trocar(() =>
        {
            TiposDeCobranca = lista;
            TipoSelecionado = lista.FirstOrDefault(opcao => opcao.Id == tipoId) ?? lista[0];
        });
    }

    private void ReconstruirPlanos(long? planoId)
    {
        var tipo = _tipos.FirstOrDefault(candidato => candidato.Id == TipoSelecionado?.Id);
        var lista = new List<OpcaoDeFiltro> { new(null, PadraoDoCliente) };
        lista.AddRange(_planos
            .Where(plano => (tipo is not null && plano.Ativo && tipo.PlanoIds.Contains(plano.Id)) || plano.Id == planoId)
            .OrderBy(plano => plano.Nome, StringComparer.CurrentCultureIgnoreCase)
            .Select(plano => new OpcaoDeFiltro(plano.Id, plano.Nome)));
        Trocar(() =>
        {
            Planos = lista;
            PlanoSelecionado = lista.FirstOrDefault(opcao => opcao.Id == planoId) ?? lista[0];
        });
    }

    private void ReconstruirEnderecos(long? enderecoId)
    {
        var lista = new List<OpcaoDeFiltro> { new(null, "Sem endereço de entrega") };
        if (_cliente is not null)
        {
            lista.AddRange(_cliente.Enderecos.Select(endereco => new OpcaoDeFiltro(endereco.Id, TextoDoEndereco(endereco))));
        }

        Trocar(() =>
        {
            Enderecos = lista;
            EnderecoSelecionado = lista.FirstOrDefault(opcao => opcao.Id == enderecoId) ?? lista[0];
        });
    }

    /// <summary>Troca uma lista e a escolha dela sem que a tela (que zera a escolha ao trocar a lista) dispare salvamento.</summary>
    private void Trocar(Action troca)
    {
        var estavaAtualizando = _atualizandoOpcoes;
        _atualizandoOpcoes = true;
        try
        {
            troca();
        }
        finally
        {
            _atualizandoOpcoes = estavaAtualizando;
        }
    }

    private LinhaDoItemViewModel NovaLinha(ItemDoPedidoLocal item) => new(item, AoAlterarUmaLinha, RemoverLinha, linha => _ultimaOperacao = AbrirInformacoesAsync(linha.ProdutoId), _servicosDoProduto);

    private void AoAlterarUmaLinha() => AoAlterar();

    private void RemoverLinha(LinhaDoItemViewModel linha)
    {
        if (!Editavel)
        {
            return;
        }

        Itens.Remove(linha);
        Reindexar();
        foreach (var restante in Itens)
        {
            restante.MostrarProblemas([]);
        }

        AoAlterar();
    }

    private void Reindexar()
    {
        for (var indice = 0; indice < Itens.Count; indice++)
        {
            Itens[indice].Reindexar(indice);
        }

        OnPropertyChanged(nameof(SemItens));
    }

    private void AoAlterar()
    {
        if (_carregando || _atualizandoOpcoes || _encerrado || !Editavel)
        {
            return;
        }

        _sujo = true;
        _versao++;
        EstadoDoSalvamento = "Salvando...";
        AtualizarTotais();
        AgendarSalvamento();
        _analise.Agendar(Montar());
        AtualizarProblemas();
    }

    private void AgendarSalvamento()
    {
        var anterior = _cancelamentoDoSalvamento;
        var novo = new CancellationTokenSource();
        _cancelamentoDoSalvamento = novo;
        anterior?.Cancel();
        _ultimoSalvamento = SalvarDepoisDoAtrasoAsync(novo.Token);
    }

    private void CancelarSalvamentoAgendado()
    {
        _cancelamentoDoSalvamento?.Cancel();
        _cancelamentoDoSalvamento = null;
    }

    private async Task SalvarDepoisDoAtrasoAsync(CancellationToken cancelamento)
    {
        try
        {
            if (_atrasoDoSalvamento > TimeSpan.Zero)
            {
                await Task.Delay(_atrasoDoSalvamento, cancelamento);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!cancelamento.IsCancellationRequested)
        {
            await SalvarAgoraAsync();
        }
    }

    private PedidoLocal Montar()
    {
        LeitorDeNumero.TentarLerOuZero(FreteTexto, out var frete);
        LeitorDeNumero.TentarLerOuZero(DescontoTexto, out var desconto);

        return _pedido with
        {
            Orcamento = Orcamento,
            EmpresaId = EmpresaSelecionada?.Id,
            ClienteId = ClienteIdAtual(),
            RegiaoId = RegiaoSelecionada?.Id,
            TipoCobrancaId = TipoSelecionado?.Id,
            PlanoPagamentoId = PlanoSelecionado?.Id,
            ClienteEnderecoId = ModoDoEndereco == ModoDeEndereco.Entrega ? EnderecoSelecionado?.Id : null,
            EnderecoRetiradaEmpresaId = ModoDoEndereco == ModoDeEndereco.Retirada ? RetiradaSelecionada?.Id : null,
            TransportadoraId = _transportadoraId,
            FreteModalidade = ModalidadeSelecionada?.Id is { } modalidade ? (int)modalidade : null,
            IndicadorPresenca = PresencaSelecionada?.Id is { } presenca ? (int)presenca : null,
            NaturezaOperacao = SeTemTexto(NaturezaTexto),
            Especie = SeTemTexto(EspecieTexto),
            CpfCnpjConsumidor = MostrarCpfCnpjConsumidor ? SeTemTexto(CpfCnpjConsumidorTexto) : null,
            Volume = LerVolume(out var volume) ? volume : null,
            PesoBruto = LerPeso(PesoBrutoTexto, out var pesoBruto) ? pesoBruto : null,
            PesoLiquido = LerPeso(PesoLiquidoTexto, out var pesoLiquido) ? pesoLiquido : null,
            InfoAdicionais = SeTemTexto(InfoAdicionaisTexto),
            DataPrevista = DataPrevista is { } data ? DateOnly.FromDateTime(data) : null,
            Observacao = string.IsNullOrWhiteSpace(ObservacaoTexto) ? null : ObservacaoTexto,
            Frete = frete,
            Desconto = desconto,
            Itens = [.. Itens.Select(linha => linha.ParaItem())],
        };
    }

    private void AtualizarTotais()
    {
        LeitorDeNumero.TentarLerOuZero(FreteTexto, out var frete);
        LeitorDeNumero.TentarLerOuZero(DescontoTexto, out var desconto);
        var totais = CalculoDoPedido.Totais([.. Itens.Select(linha => linha.ParaItem())], frete, desconto);
        SubtotalTexto = "R$ " + Formatacao.Moeda(totais.Subtotal);
        TotalTexto = "R$ " + Formatacao.Moeda(totais.Total);
        QuantidadeDeItensTexto = Itens.Count == 1 ? "1 item" : $"{Formatacao.Inteiro(Itens.Count)} itens";
        OnPropertyChanged(nameof(SemItens));
        AtualizarParcelas(totais.Total);
    }

    /// <summary>Refaz a prévia das parcelas do plano (o escolhido ou, na falta, o do cliente) sobre o total estimado.</summary>
    private void AtualizarParcelas(decimal total)
    {
        var planoId = PlanoSelecionado?.Id ?? _cliente?.PlanoPagamentoId;
        var plano = planoId is { } id ? _planos.FirstOrDefault(candidato => candidato.Id == id) : null;
        if (plano is null || total <= 0m)
        {
            LinhasDasParcelas = [];
            ResumoDasParcelas = string.Empty;
        }
        else
        {
            var agora = TimeZoneInfo.ConvertTime(_modulo.Relogio.GetUtcNow(), _modulo.Relogio.LocalTimeZone);
            var parcelas = PrevisaoDeParcelas.Gerar(plano, DateOnly.FromDateTime(agora.DateTime), total);
            LinhasDasParcelas = [.. parcelas.Select(parcela => PrevisaoDeParcelas.Texto(parcela, parcelas.Count))];
            ResumoDasParcelas = parcelas.Count == 0 ? PrevisaoDeParcelas.TextoDoNumeroDeParcelas(plano) : string.Empty;
        }

        OnPropertyChanged(nameof(MostrarParcelas));
        OnPropertyChanged(nameof(ParcelasComData));
    }

    private void CarregarEstadoDoEnvio()
    {
        try
        {
            _estadoDoEnvio = _persistido ? _modulo.Fila.Obter(_pedido.Id) : null;
        }
        catch (SqliteException)
        {
            _estadoDoEnvio = null;
        }
    }

    private void NotificarSituacao()
    {
        CarregarEstadoDoEnvio();
        foreach (var nome in new[]
        {
            nameof(Titulo), nameof(SituacaoTexto), nameof(Editavel), nameof(SomenteLeitura), nameof(PodeReabrir), nameof(PodeCorrigir), nameof(PodeExcluir),
            nameof(NaFila), nameof(EstaEnviando), nameof(EstaEnviado), nameof(EstaRecusado), nameof(EmOutraSituacao), nameof(TextoDoResultadoDoEnvio),
            nameof(TextoDoNumeroNoServidor), nameof(TextoDaDataDoEnvio), nameof(TextoDoTotalDoServidor), nameof(TemTotalDoServidor), nameof(TextoDaRecusa),
            nameof(LinhasDaRecusa), nameof(TemLinhasDaRecusa), nameof(TextoDoPrecoDaRecusa), nameof(TemPrecoDaRecusa), nameof(TextoDaRecusaAnterior),
            nameof(MostrarRecusaAnterior), nameof(MostrarPedidoPronto), nameof(MostrarUltimoErroDoEnvio), nameof(TextoDoUltimoErroDoEnvio), nameof(TextoDaMudanca),
            nameof(TemMudanca), nameof(TextoDaAtualizacao), nameof(MostrarNaoEncontrado), nameof(MostrarPedidoTerminal), nameof(PodeEscolherEntrega),
            nameof(ProdutoHabilitada), nameof(PodeTrocarEmpresaECliente), nameof(TextoDaTravaDeEmpresaECliente), nameof(TemTravaDeEmpresaECliente),
            nameof(TextoDeApoioDasAbas), nameof(TemApoioDasAbas),
        })
        {
            OnPropertyChanged(nome);
        }

        NotificarAtualizacaoDoStatus();
    }

    private void AoChegarAAnalise(ResultadoDaValidacao resultado, PedidoLocal entrada)
    {
        if (_encerrado || entrada.Itens.Count != Itens.Count)
        {
            return;
        }

        _problemasDoValidador = resultado.Problemas;
        var conferido = EmpresaSelecionada?.Id is not null && RegiaoSelecionada?.Id is not null;
        for (var indice = 0; indice < Itens.Count; indice++)
        {
            var preco = indice < resultado.PrecosDosItens.Count ? resultado.PrecosDosItens[indice] : null;
            Itens[indice].MostrarReferencia(preco, conferido);
            var indiceDaLinha = indice;
            Itens[indice].MostrarProblemas(resultado.Problemas.Where(problema => problema.IndiceDoItem == indiceDaLinha));
        }

        AtualizarProblemas();
    }

    private List<ProblemaDoPedido> ProblemasDeLeitura()
    {
        var problemas = new List<ProblemaDoPedido>();
        foreach (var linha in Itens)
        {
            problemas.AddRange(linha.ProblemasDeLeitura());
        }

        if (!LeitorDeNumero.TentarLerOuZero(FreteTexto, out _))
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Frete", "O frete não é um número válido."));
        }

        if (!LeitorDeNumero.TentarLerOuZero(DescontoTexto, out _))
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Desconto", "O desconto não é um número válido."));
        }

        if (!string.IsNullOrWhiteSpace(VolumeTexto) && !LerVolume(out _))
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Volume", "O volume não é um número inteiro válido."));
        }

        if (!string.IsNullOrWhiteSpace(PesoBrutoTexto) && !LerPeso(PesoBrutoTexto, out _))
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.PesoBruto", "O peso bruto não é um número válido."));
        }

        if (!string.IsNullOrWhiteSpace(PesoLiquidoTexto) && !LerPeso(PesoLiquidoTexto, out _))
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.PesoLiquido", "O peso líquido não é um número válido."));
        }

        return problemas;
    }

    private void AtualizarProblemas()
    {
        var deLeitura = ProblemasDeLeitura();
        var cobertos = deLeitura.Select(problema => problema.Campo).ToHashSet(StringComparer.Ordinal);
        var todos = deLeitura.Concat(_problemasDoValidador.Where(problema => !cobertos.Contains(problema.Campo))).ToList();
        Problemas = [.. todos.Select(problema => new ItemDeProblema(problema.Campo, problema.Descricao))];

        _errosDoCabecalho = todos
            .Where(problema => problema.Campo.StartsWith("Cabecalho.", StringComparison.Ordinal))
            .GroupBy(problema => problema.Campo, StringComparer.Ordinal)
            .ToDictionary(grupo => grupo.Key, grupo => grupo.First().Mensagem, StringComparer.Ordinal);
        OnPropertyChanged(nameof(ErroDoCliente));
        OnPropertyChanged(nameof(ErroDaEmpresa));
        OnPropertyChanged(nameof(ErroDaRegiao));
        OnPropertyChanged(nameof(ErroDoTipo));
        OnPropertyChanged(nameof(ErroDoPlano));
        OnPropertyChanged(nameof(ErroDoEndereco));
        OnPropertyChanged(nameof(ErroDaData));
        OnPropertyChanged(nameof(ErroDoFrete));
        OnPropertyChanged(nameof(ErroDoDesconto));
        foreach (var nome in new[]
        {
            nameof(ErroDaRetirada), nameof(ErroDaTransportadora), nameof(ErroDaModalidade), nameof(ErroDaPresenca), nameof(ErroDaNatureza), nameof(ErroDoCpfCnpj),
            nameof(ErroDaEspecie), nameof(ErroDoVolume), nameof(ErroDoPesoBruto), nameof(ErroDoPesoLiquido), nameof(ErroDasInformacoes),
            nameof(TituloDaAbaCabecalho), nameof(TituloDaAbaItens), nameof(TituloDaAbaObservacoes),
            nameof(TituloDaSubAbaCliente), nameof(TituloDaSubAbaCondicoes), nameof(TituloDaSubAbaEntrega), nameof(TituloDaSubAbaTransporte), nameof(TituloDaSubAbaFiscal),
            nameof(TituloDaSubAbaFreteEDesconto),
        })
        {
            OnPropertyChanged(nome);
        }
    }

    private void SolicitarFocoNoPrimeiroProblema()
    {
        if (Problemas.Count > 0)
        {
            SolicitarFoco(Problemas[0].Campo);
        }
    }

    /// <summary>Abre o diálogo "Pesquisar cliente" (com o texto já digitado, se houver) e aplica o cadastro escolhido.</summary>
    /// <param name="textoInicial">O que já vem na caixa de busca do diálogo.</param>
    /// <returns><c>true</c> se um cliente foi escolhido e aplicado ao pedido.</returns>
    private async Task<bool> PesquisarEAplicarClienteAsync(string textoInicial = "")
    {
        if (_encerrado || !PodeTrocarEmpresaECliente)
        {
            return false;
        }

        var modelo = new PesquisaDePessoaViewModel(
            _modulo.Catalogo,
            ModoDePesquisaDePessoa.Cliente,
            textoInicial,
            _atrasoDaBusca,
            cadastrar: _cadastroDeCliente is null ? null : CadastrarClienteDoPedidoAsync,
            podeCadastrar: () => _cadastroDeCliente?.TemPermissao() == true,
            idAposOCadastro: IdDoClienteAposOCadastro);
        try
        {
            var escolhido = await _dialogos.PesquisarPessoaAsync(modelo);
            if (escolhido is null || _encerrado)
            {
                return false;
            }

            return await AplicarClienteAsync(escolhido.Id) == AplicacaoDoCliente.Aplicado;
        }
        finally
        {
            modelo.Dispose();
        }
    }

    /// <summary>O mesmo diálogo, aberto pelo campo "ID do cliente": escolhido o cliente, o foco vai ao próximo campo; cancelado, volta ao campo com o texto como estava.</summary>
    private async Task<bool> PesquisarEAplicarClienteDoCampoAsync(string textoInicial)
    {
        if (_encerrado || !PodeTrocarEmpresaECliente)
        {
            return false;
        }

        MensagemDoCliente = string.Empty;
        var aplicado = await PesquisarEAplicarClienteAsync(textoInicial);
        if (!_encerrado)
        {
            SolicitarFoco(aplicado ? CampoDaEmpresa : CampoDoIdDoCliente);
        }

        return aplicado;
    }

    /// <summary>Lê o campo "ID do cliente": só dígitos (até 9) é o id; o resto vira pesquisa.</summary>
    private async Task<bool> ResolverClienteDoCampoAsync()
    {
        if (_encerrado || !PodeTrocarEmpresaECliente)
        {
            return false;
        }

        var texto = IdDoClienteTexto.Trim();
        if (texto.Length == 0)
        {
            return false;
        }

        if (_clienteId is not null && string.Equals(texto, _textoDoIdDoClienteMostrado, StringComparison.Ordinal))
        {
            // O campo ainda mostra o id do cliente que já é do pedido: nada a conferir, segue para o próximo campo.
            SolicitarFoco(CampoDaEmpresa);

            return true;
        }

        return EhIdDoCliente(texto) ? await AcharClienteDoCampoAsync(texto) : await AcharClientePeloTextoDoCampoAsync(texto);
    }

    /// <summary>
    /// Procura o texto do campo (CPF, CNPJ, razão social, nome) pela mesma consulta do diálogo "Pesquisar cliente": exatamente um cadastro ativo vira o
    /// cliente do pedido sem abrir o diálogo; nenhum ou mais de um abre o diálogo com o texto e a busca feita. Só o campo decide sozinho: a lupa, o F2 e o
    /// botão "Escolher cliente" sempre abrem o diálogo e o usuário seleciona.
    /// </summary>
    private async Task<bool> AcharClientePeloTextoDoCampoAsync(string texto)
    {
        IReadOnlyList<ItemDeCliente> achados;
        try
        {
            achados = await Task.Run(() => PesquisaDePessoaViewModel.Consultar(_modulo.Catalogo, ModoDePesquisaDePessoa.Cliente, texto));
        }
        catch (SqliteException)
        {
            // O diálogo refaz a busca e mostra o erro de leitura dele.
            achados = [];
        }

        if (_encerrado || !PodeTrocarEmpresaECliente)
        {
            return false;
        }

        return achados.Count == 1
            ? await AplicarClienteDoCampoAsync(achados[0].Id, achados[0].Id.ToString(CultureInfo.InvariantCulture))
            : await PesquisarEAplicarClienteDoCampoAsync(texto);
    }

    /// <summary>Procura o cliente ativo pelo id digitado e o faz cliente do pedido pelo mesmo caminho do diálogo.</summary>
    private async Task<bool> AcharClienteDoCampoAsync(string idDigitado)
    {
        MensagemDoCliente = string.Empty;
        if (!long.TryParse(idDigitado, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            MensagemDoCliente = $"Cliente {idDigitado} não encontrado neste computador.";
            SolicitarFoco(CampoDoIdDoCliente);

            return false;
        }

        return await AplicarClienteDoCampoAsync(id, idDigitado);
    }

    /// <summary>Faz do cliente ativo o cliente do pedido (o caminho do ID e o do achado único): o foco vai ao próximo campo; recusado, o texto fica no campo.</summary>
    private async Task<bool> AplicarClienteDoCampoAsync(long id, string rotulo)
    {
        MensagemDoCliente = string.Empty;
        var resultado = await AplicarClienteAsync(id, exigirAtivo: true);
        if (_encerrado)
        {
            return false;
        }

        if (resultado == AplicacaoDoCliente.Aplicado)
        {
            SolicitarFoco(CampoDaEmpresa);

            return true;
        }

        if (resultado == AplicacaoDoCliente.NaoAchado)
        {
            MensagemDoCliente = $"Cliente {rotulo} não encontrado neste computador.";
        }

        SolicitarFoco(CampoDoIdDoCliente);

        return false;
    }

    private static bool EhIdDoCliente(string texto) => SoTemDigitos(texto) && texto.Length <= MaximoDeDigitosDoIdDoCliente;

    /// <summary>Mostra no campo o id do cliente do pedido (o texto que a pessoa digitou some).</summary>
    private void MostrarIdDoCliente(long? clienteId)
    {
        _atualizandoIdDoCliente = true;
        try
        {
            _textoDoIdDoClienteMostrado = clienteId switch
            {
                null => null,
                < 0 => IdDoClienteNovo,
                { } id => id.ToString(CultureInfo.InvariantCulture),
            };
            IdDoClienteTexto = _textoDoIdDoClienteMostrado ?? string.Empty;
            MensagemDoCliente = string.Empty;
        }
        finally
        {
            _atualizandoIdDoCliente = false;
        }
    }

    private async Task PesquisarEAplicarTransportadoraAsync()
    {
        if (_encerrado || !Editavel)
        {
            return;
        }

        var modelo = new PesquisaDePessoaViewModel(_modulo.Catalogo, ModoDePesquisaDePessoa.Transportadora, atraso: _atrasoDaBusca);
        try
        {
            var escolhida = await _dialogos.PesquisarPessoaAsync(modelo);
            if (escolhida is null || _encerrado)
            {
                return;
            }

            await AplicarTransportadoraAsync(escolhida.Id);
        }
        finally
        {
            modelo.Dispose();
        }
    }

    /// <summary>Abre o formulário "Cadastrar cliente" com o que foi digitado na pesquisa e devolve o id do cliente gravado.</summary>
    /// <param name="textoDigitado">O que estava na caixa de busca do diálogo.</param>
    /// <returns>O id do cliente (local, se ainda não foi ao servidor), ou <c>null</c> se o formulário foi cancelado ou o cadastro não está liberado.</returns>
    private async Task<long?> CadastrarClienteDoPedidoAsync(string textoDigitado)
    {
        if (_cadastroDeCliente is null || _encerrado || !PodeTrocarEmpresaECliente || !_cadastroDeCliente.TemPermissao())
        {
            return null;
        }

        var formulario = new CadastroDoClienteViewModel(_cadastroDeCliente.Repositorio, _modulo.Catalogo, textoDigitado, consultas: _cadastroDeCliente.Consultas?.ComEmpresaDoPedido(() => EmpresaSelecionada?.Id));
        var resultado = await _dialogos.CadastrarClienteAsync(formulario);

        return resultado.Desfecho == DesfechoDoFormularioDeCliente.Cancelado ? null : resultado.IdDoCliente;
    }

    /// <summary>Com conexão o servidor pode aceitar o cliente novo antes de a pesquisa lê-lo: devolve então o id do servidor, que é o que o catálogo passa a ter.</summary>
    private long IdDoClienteAposOCadastro(long id)
    {
        if (_cadastroDeCliente is null || id >= 0)
        {
            return id;
        }

        try
        {
            return _cadastroDeCliente.Repositorio.ObterPorIdLocal(id)?.IdServidor ?? id;
        }
        catch (SqliteException)
        {
            return id;
        }
    }

    /// <summary>O id que vale para o pedido: o cliente cadastrado só aqui troca de id quando o servidor o aceita, e o editor aberto ainda pode ter o antigo.</summary>
    private long? ClienteIdAtual() => _clienteId is { } id ? IdDoClienteAposOCadastro(id) : null;

    private void AoMudarOsClientesCadastrados()
    {
        if (_contextoDaInterface is null)
        {
            AtualizarClienteNovo();

            return;
        }

        _contextoDaInterface.Post(_ => AtualizarClienteNovo(), null);
    }

    /// <summary>
    /// O servidor aceitou (ou vinculou) o cliente novo do pedido aberto: troca o id do cliente e do endereço pelos do servidor e atualiza o aviso,
    /// sem mexer no resto do que o vendedor digitou.
    /// </summary>
    private void AtualizarClienteNovo()
    {
        if (_encerrado || _cadastroDeCliente is null)
        {
            return;
        }

        try
        {
            if (_clienteId is < 0 and { } idLocal
                && _cadastroDeCliente.Repositorio.ObterPorIdLocal(idLocal) is { IdServidor: { } idDoServidor }
                && _modulo.Catalogo.ObterCliente(idDoServidor) is { } cliente)
            {
                var atual = Montar();
                var gravado = _persistido ? _modulo.Repositorio.Obter(_pedido.Id) : null;
                var endereco = gravado?.ClienteEnderecoId ?? (atual.ClienteEnderecoId is < 0 ? null : atual.ClienteEnderecoId);
                AplicarCabecalho(atual with { ClienteId = idDoServidor, ClienteEnderecoId = atual.EnderecoRetiradaEmpresaId is null ? endereco : null }, cliente);
            }
            else
            {
                AtualizarAvisoDoClienteNovo();
            }
        }
        catch (SqliteException)
        {
            MensagemDeErro = "Não foi possível ler os cadastros deste computador.";
        }
    }

    private void AtualizarAvisoDoClienteNovo()
    {
        var aviso = string.Empty;
        if (_cadastroDeCliente is not null && _clienteId is { } id)
        {
            try
            {
                var pendente = id < 0
                    ? _cadastroDeCliente.Repositorio.ObterPorIdLocal(id)
                    : _cadastroDeCliente.Repositorio.ObterPorIdServidor(id);
                aviso = pendente?.Situacao switch
                {
                    SituacaoDoClientePendente.Pendente or SituacaoDoClientePendente.Enviando => "Cliente novo. Será cadastrado no servidor antes do envio do pedido.",
                    SituacaoDoClientePendente.Recusado => "O servidor recusou o cadastro deste cliente" + (string.IsNullOrWhiteSpace(pendente.UltimoErro) ? "." : $": {pendente.UltimoErro.TrimEnd('.')}.")
                        + " Corrija o cadastro na tela Clientes.",
                    SituacaoDoClientePendente.Cadastrado => "Cadastrado no servidor.",
                    SituacaoDoClientePendente.Vinculado => string.IsNullOrWhiteSpace(pendente.UltimoErro) ? "Cadastrado no servidor." : pendente.UltimoErro,
                    _ => string.Empty,
                };
            }
            catch (SqliteException)
            {
                aviso = string.Empty;
            }
        }

        AvisoDoClienteNovo = aviso;
        OnPropertyChanged(nameof(AvisoDoClienteNovo));
        OnPropertyChanged(nameof(TemAvisoDoClienteNovo));
    }

    private async Task<AplicacaoDoCliente> AplicarClienteAsync(long clienteId, bool exigirAtivo = false)
    {
        ClienteLocal? cliente;
        IReadOnlyList<TipoDeCobrancaLocal> tipos = _tipos;
        IReadOnlyList<PlanoDePagamentoLocal> planos = _planos;
        try
        {
            cliente = await Task.Run(() => LerCliente(clienteId));
        }
        catch (SqliteException)
        {
            MensagemDeErro = "Não foi possível ler os cadastros deste computador.";

            return AplicacaoDoCliente.Falhou;
        }

        if (_encerrado || !PodeTrocarEmpresaECliente)
        {
            return AplicacaoDoCliente.Falhou;
        }

        if (cliente is null || (exigirAtivo && !cliente.Ativo))
        {
            return AplicacaoDoCliente.NaoAchado;
        }

        var atual = Montar();
        var aplicado = PadroesDoPedido.AplicarCliente(atual, cliente, _todasAsRegioes, tipos, planos);
        if (aplicado.RegiaoId is null)
        {
            aplicado = aplicado with { RegiaoId = atual.RegiaoId };
        }

        if (atual.EnderecoRetiradaEmpresaId is not null)
        {
            aplicado = aplicado with { ClienteEnderecoId = null };
        }

        AplicarCabecalho(aplicado, cliente);
        if (!cliente.ConsumidorFinal)
        {
            CpfCnpjConsumidorTexto = string.Empty;
        }

        AoAlterar();

        return AplicacaoDoCliente.Aplicado;
    }

    /// <summary>Lê o cliente no banco local; um cliente novo que o servidor aceitou entre a escolha e a leitura é lido pelo id que o servidor deu.</summary>
    private ClienteLocal? LerCliente(long clienteId)
    {
        if (_modulo.Catalogo.ObterCliente(clienteId) is { } cliente)
        {
            return cliente;
        }

        var idAtual = IdDoClienteAposOCadastro(clienteId);

        return idAtual == clienteId ? null : _modulo.Catalogo.ObterCliente(idAtual);
    }

    /// <summary>O que aconteceu ao tentar fazer um cadastro o cliente do pedido.</summary>
    private enum AplicacaoDoCliente
    {
        /// <summary>O cliente virou o do pedido.</summary>
        Aplicado,

        /// <summary>Não existe (ou está inativo, quando o chamador exige ativo) neste computador.</summary>
        NaoAchado,

        /// <summary>A leitura falhou, o editor fechou ou a trava de empresa e cliente impede a troca.</summary>
        Falhou,
    }

    /// <summary>
    /// Abre o diálogo do item em modo "incluir" para o produto da aba Produto e, confirmado, lança o item no pedido. Produto sem preço de tabela abre com o
    /// valor unitário vazio: o item só entra com um preço válido.
    /// </summary>
    private async Task IncluirProdutoDaAbaAsync(long produtoId)
    {
        if (!PodeIncluirItens(out var empresaId, out var regiaoId))
        {
            return;
        }

        var (produto, preco) = await CarregarProdutoEPrecoAsync(produtoId, empresaId, regiaoId);
        if (produto is null || _encerrado || !Editavel)
        {
            return;
        }

        MensagemDosItens = string.Empty;
        var dados = new DadosDoItemNoDialogo(
            produto.Id,
            produto.Nome,
            produto.UnidadeDeMedida,
            produto.Sku,
            produto.Ean,
            preco,
            TabelaConferida: true,
            "1",
            preco is null ? string.Empty : Formatacao.Moeda(preco.Final),
            0m);
        var resultado = await _dialogos.EditarItemAsync(new DialogoDoItemViewModel(ModoDoDialogoDoItem.Incluir, dados, FotoDoDialogo(produto), () => AbrirInformacoesAsync(produto.Id)));
        if (_encerrado)
        {
            return;
        }

        if (resultado is not null && Editavel && PodeIncluirItens(out _, out _))
        {
            AcrescentarLinha(produto, preco, resultado.Quantidade, resultado.PrecoUnitario, 0m);
            MostrarAvisoDeAdicionado();
        }

        SolicitarFoco(CampoDaBuscaDaAbaProduto);
    }

    /// <summary>A foto de 64 px do diálogo do item, com o endereço que o cadastro local já deu (ou a linha, se o cadastro não tem mais o produto).</summary>
    private FotoDoProdutoViewModel FotoDoDialogo(ProdutoLocal? produto, LinhaDoItemViewModel? linha = null) =>
        new(produto?.Id ?? linha?.ProdutoId ?? 0, produto?.Nome ?? linha?.Descricao ?? string.Empty, _servicosDoProduto, FotoDoProdutoViewModel.LarguraDoDialogo, produto?.ImagemUrl, urlConhecida: produto is not null);

    /// <summary>
    /// Lê o produto e o preço de tabela no banco local e abre a janela "Informações do produto". O estoque só vem com internet (consulta da API, com a empresa do
    /// pedido): sem empresa escolhida, sem rede ou com qualquer erro a janela diz "Disponível apenas online". Nunca mostra o preço mínimo.
    /// </summary>
    private async Task AbrirInformacoesAsync(long produtoId)
    {
        var empresaId = EmpresaSelecionada?.Id;
        var regiaoId = RegiaoSelecionada?.Id;
        var (produto, preco) = await CarregarProdutoEPrecoAsync(produtoId, empresaId, regiaoId);
        if (produto is null || _encerrado)
        {
            return;
        }

        var foto = new FotoDoProdutoViewModel(produto.Id, produto.Nome, _servicosDoProduto, FotoDoProdutoViewModel.LarguraDaJanela, produto.ImagemUrl, urlConhecida: true);
        Func<CancellationToken, Task<decimal?>>? consultarEstoque = _servicosDoProduto is { } servicos && empresaId is { } empresa
            ? cancelamento => servicos.Estoque.ConsultarAsync(produto.Id, empresa, cancelamento)
            : null;
        var informacoes = new InformacoesDoProdutoViewModel(produto, preco, foto, consultarEstoque);
        try
        {
            await _dialogos.MostrarInformacoesDoProdutoAsync(informacoes);
        }
        finally
        {
            informacoes.Dispose();
        }
    }

    /// <summary>Abre o diálogo do item de uma linha da tabela e aplica o que foi confirmado.</summary>
    private async Task AbrirDialogoDoItemAsync(LinhaDoItemViewModel? linha)
    {
        if (linha is null || _encerrado || !Itens.Contains(linha))
        {
            return;
        }

        var empresaId = EmpresaSelecionada?.Id;
        var regiaoId = RegiaoSelecionada?.Id;
        var conferido = empresaId is not null && regiaoId is not null;
        var (produto, preco) = await CarregarProdutoEPrecoAsync(linha.ProdutoId, empresaId, regiaoId);
        if (_encerrado || !Itens.Contains(linha))
        {
            return;
        }

        var dados = new DadosDoItemNoDialogo(
            linha.ProdutoId,
            produto?.Nome ?? linha.Descricao,
            linha.UnidadeDeMedida,
            produto?.Sku,
            produto?.Ean,
            conferido ? preco : null,
            conferido,
            linha.QuantidadeTexto,
            linha.PrecoTexto,
            linha.Desconto);
        var resultado = await _dialogos.EditarItemAsync(new DialogoDoItemViewModel(Editavel ? ModoDoDialogoDoItem.Editar : ModoDoDialogoDoItem.Ver, dados, FotoDoDialogo(produto, linha), () => AbrirInformacoesAsync(linha.ProdutoId)));
        if (_encerrado || !Itens.Contains(linha))
        {
            return;
        }

        if (resultado is not null && Editavel)
        {
            linha.Aplicar(resultado.Quantidade, resultado.PrecoUnitario);
        }

        SolicitarFoco(CampoDaLinhaDoItem(linha.Indice));
    }

    /// <summary>Confere se dá para incluir mais um item (pedido editável, abaixo do limite, com empresa e região); senão deixa o motivo em <see cref="MensagemDosItens"/>.</summary>
    private bool PodeIncluirItens(out long empresaId, out long regiaoId)
    {
        empresaId = 0;
        regiaoId = 0;
        if (!Editavel || _encerrado)
        {
            return false;
        }

        if (Itens.Count >= ValidadorDoPedido.MaximoDeItens)
        {
            MensagemDosItens = $"O pedido aceita no máximo {ValidadorDoPedido.MaximoDeItens} itens.";

            return false;
        }

        if (EmpresaSelecionada?.Id is not { } empresa || RegiaoSelecionada?.Id is not { } regiao)
        {
            MensagemDosItens = "Escolha a empresa e a região antes de incluir itens.";

            return false;
        }

        empresaId = empresa;
        regiaoId = regiao;

        return true;
    }

    /// <summary>Lê o produto e o preço de tabela dele no banco local (fora da thread de interface); falha de leitura deixa o aviso e devolve vazio.</summary>
    private async Task<(ProdutoLocal? Produto, PrecoDoItem? Preco)> CarregarProdutoEPrecoAsync(long produtoId, long? empresaId, long? regiaoId)
    {
        try
        {
            return await Task.Run(() => (_modulo.Catalogo.ObterProduto(produtoId), empresaId is { } empresa ? _modulo.Precos.Calcular(empresa, regiaoId, produtoId) : null));
        }
        catch (SqliteException)
        {
            MensagemDeErro = "Não foi possível ler os cadastros deste computador.";

            return (null, null);
        }
    }

    private void AcrescentarLinha(ProdutoLocal produto, PrecoDoItem? preco, decimal quantidade, decimal precoUnitario, decimal desconto)
    {
        var linha = NovaLinha(new ItemDoPedidoLocal(produto.Id, produto.Nome, produto.UnidadeDeMedida, quantidade, precoUnitario, desconto));
        Itens.Add(linha);
        Reindexar();
        linha.MostrarReferencia(preco, conferido: true);
        MensagemDosItens = string.Empty;
        AoAlterar();
    }

    private static bool SoTemDigitos(string texto) => texto.Length > 0 && texto.All(char.IsAsciiDigit);

    /// <summary>Acha o produto que a linha de entrada aponta: só dígitos é o id; texto abre o diálogo "Pesquisar produto" já com o texto digitado.</summary>
    private async Task<bool> ResolverProdutoDaEntradaAsync()
    {
        if (_encerrado || !Editavel)
        {
            return false;
        }

        var texto = IdDoProdutoTexto.Trim();
        if (texto.Length == 0)
        {
            return false;
        }

        if (_produtoDaEntradaId is not null)
        {
            SolicitarFoco(CampoDaQuantidadeDaEntrada);

            return true;
        }

        return SoTemDigitos(texto) ? await AcharProdutoDaEntradaAsync(texto) : await PesquisarEEscolherProdutoAsync(texto);
    }

    private async Task<bool> PesquisarEEscolherProdutoAsync(string textoInicial)
    {
        if (_encerrado || !Editavel)
        {
            return false;
        }

        MensagemDaEntrada = string.Empty;
        var empresaId = EmpresaSelecionada?.Id;
        var regiaoId = RegiaoSelecionada?.Id;
        var modelo = new PesquisaDeProdutoViewModel(texto => BuscaDeProdutosComPreco.Buscar(_modulo, texto, empresaId, regiaoId, LimiteDasBuscas, _servicosDoProduto), textoInicial, _atrasoDaBusca);
        try
        {
            var escolhido = await _dialogos.PesquisarProdutoAsync(modelo);
            if (escolhido is null || _encerrado || !Editavel)
            {
                SolicitarFoco(CampoDoIdDaEntrada);

                return false;
            }

            return await AcharProdutoDaEntradaAsync(escolhido.Id.ToString(CultureInfo.InvariantCulture));
        }
        finally
        {
            modelo.Dispose();
        }
    }

    /// <summary>Procura o produto pelo id digitado; achado e ativo, mostra o nome, preenche o preço da tabela e leva o foco à quantidade.</summary>
    private async Task<bool> AcharProdutoDaEntradaAsync(string idDigitado)
    {
        MensagemDaEntrada = string.Empty;
        ProdutoLocal? produto = null;
        PrecoDoItem? preco = null;
        if (long.TryParse(idDigitado, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            (produto, preco) = await CarregarProdutoEPrecoAsync(id, EmpresaSelecionada?.Id, RegiaoSelecionada?.Id);
        }

        if (_encerrado || !Editavel)
        {
            return false;
        }

        if (produto is not { Ativo: true })
        {
            _produtoDaEntradaId = null;
            TextoDoProdutoDaEntrada = string.Empty;
            MensagemDaEntrada = $"Produto {idDigitado} não encontrado neste computador.";
            SolicitarFoco(CampoDoIdDaEntrada);

            return false;
        }

        _atualizandoEntrada = true;
        try
        {
            IdDoProdutoTexto = produto.Id.ToString(CultureInfo.InvariantCulture);
            _produtoDaEntradaId = produto.Id;
            TextoDoProdutoDaEntrada = string.IsNullOrWhiteSpace(produto.UnidadeDeMedida) ? produto.Nome : $"{produto.Nome} · {produto.UnidadeDeMedida.Trim()}";
            if (string.IsNullOrWhiteSpace(PrecoDaEntradaTexto) || PrecoDaEntradaTexto == _precoPreenchidoPeloApp)
            {
                _precoPreenchidoPeloApp = preco is null ? null : Formatacao.Moeda(preco.Final);
                PrecoDaEntradaTexto = _precoPreenchidoPeloApp ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(QuantidadeDaEntradaTexto))
            {
                QuantidadeDaEntradaTexto = "1";
            }
        }
        finally
        {
            _atualizandoEntrada = false;
        }

        SolicitarFoco(CampoDaQuantidadeDaEntrada);

        return true;
    }

    /// <summary>Lança a linha de entrada no pedido com o que foi digitado, limpa a linha e devolve o foco ao ID.</summary>
    private async Task IncluirDaEntradaAsync()
    {
        if (_encerrado || !Editavel)
        {
            return;
        }

        MensagemDaEntrada = string.Empty;
        var texto = IdDoProdutoTexto.Trim();
        if (texto.Length == 0)
        {
            MensagemDaEntrada = "Informe o ID do produto.";
            SolicitarFoco(CampoDoIdDaEntrada);

            return;
        }

        if (_produtoDaEntradaId is null)
        {
            // O ID ainda não foi conferido (nem Enter nem Tab): confere agora. Texto com letras abre a pesquisa e para aí, para a pessoa rever quantidade e preço.
            var letras = !SoTemDigitos(texto);
            if (!await ResolverProdutoDaEntradaAsync() || letras)
            {
                return;
            }
        }

        if (!PodeIncluirItens(out var empresaId, out var regiaoId) || _produtoDaEntradaId is not { } produtoId)
        {
            return;
        }

        var (produto, tabela) = await CarregarProdutoEPrecoAsync(produtoId, empresaId, regiaoId);
        if (_encerrado || !Editavel)
        {
            return;
        }

        if (produto is not { Ativo: true })
        {
            MensagemDaEntrada = $"Produto {texto} não encontrado neste computador.";
            SolicitarFoco(CampoDoIdDaEntrada);

            return;
        }

        if (LinhaDoItemViewModel.LerQuantidade(QuantidadeDaEntradaTexto, out var quantidade) is { } erroDaQuantidade)
        {
            ReprovarEntrada(erroDaQuantidade, CampoDaQuantidadeDaEntrada);

            return;
        }

        decimal precoUnitario;
        if (string.IsNullOrWhiteSpace(PrecoDaEntradaTexto))
        {
            if (tabela is null)
            {
                ReprovarEntrada("Sem preço cadastrado para esta empresa e região.", CampoDoPrecoDaEntrada);

                return;
            }

            precoUnitario = tabela.Final;
        }
        else if (LinhaDoItemViewModel.LerPreco(PrecoDaEntradaTexto, out precoUnitario) is { } erroDoPreco)
        {
            ReprovarEntrada(erroDoPreco, CampoDoPrecoDaEntrada);

            return;
        }

        if (LinhaDoItemViewModel.LerDesconto(DescontoDaEntradaTexto, out var desconto) is { } erroDoDesconto)
        {
            ReprovarEntrada(erroDoDesconto, CampoDoDescontoDaEntrada);

            return;
        }

        var problema = ValidadorDoPedido.ConferirQuantidadePrecoEDesconto(new ItemDoPedidoLocal(produto.Id, produto.Nome, produto.UnidadeDeMedida, quantidade, precoUnitario, desconto)).FirstOrDefault();
        if (problema is not null)
        {
            ReprovarEntrada(problema.Mensagem, problema.Campo switch
            {
                "Quantidade" => CampoDaQuantidadeDaEntrada,
                "Desconto" => CampoDoDescontoDaEntrada,
                _ => CampoDoPrecoDaEntrada,
            });

            return;
        }

        AcrescentarLinha(produto, tabela, quantidade, precoUnitario, desconto);
        LimparEntrada();
        SolicitarFoco(CampoDoIdDaEntrada);
    }

    private void ReprovarEntrada(string mensagem, string campo)
    {
        MensagemDaEntrada = mensagem;
        SolicitarFoco(campo);
    }

    private void LimparEntrada()
    {
        _atualizandoEntrada = true;
        try
        {
            IdDoProdutoTexto = string.Empty;
            QuantidadeDaEntradaTexto = string.Empty;
            PrecoDaEntradaTexto = string.Empty;
            DescontoDaEntradaTexto = string.Empty;
            TextoDoProdutoDaEntrada = string.Empty;
            MensagemDaEntrada = string.Empty;
            _produtoDaEntradaId = null;
            _precoPreenchidoPeloApp = null;
        }
        finally
        {
            _atualizandoEntrada = false;
        }
    }

    private async Task AplicarTransportadoraAsync(long transportadoraId)
    {
        ClienteLocal? transportadora;
        try
        {
            transportadora = await Task.Run(() => _modulo.Catalogo.ObterCliente(transportadoraId));
        }
        catch (SqliteException)
        {
            MensagemDeErro = "Não foi possível ler os cadastros deste computador.";

            return;
        }

        if (transportadora is null || _encerrado || !Editavel)
        {
            return;
        }

        DefinirTransportadora(transportadora.Id, transportadora);
        AoAlterar();
    }

    /// <summary>Mostra a transportadora do pedido (lida do cadastro local); sem cadastro, só o número dela.</summary>
    private void ApresentarTransportadora(long? transportadoraId)
    {
        ClienteLocal? transportadora = null;
        if (transportadoraId is { } id)
        {
            try
            {
                transportadora = _modulo.Catalogo.ObterCliente(id);
            }
            catch (SqliteException)
            {
                MensagemDeErro = "Não foi possível ler os cadastros deste computador.";
            }
        }

        DefinirTransportadora(transportadoraId, transportadora);
    }

    private void DefinirTransportadora(long? transportadoraId, ClienteLocal? transportadora)
    {
        _transportadoraId = transportadoraId;
        TransportadoraNome = transportadoraId is null
            ? "Nenhuma transportadora"
            : transportadora?.Nome ?? "Transportadora não encontrada nos cadastros";
        TransportadoraDetalhe = transportadora is null ? string.Empty : Formatacao.Documento(transportadora.Documento);
        OnPropertyChanged(nameof(TemTransportadora));
    }

    private static string? SeTemTexto(string texto) => string.IsNullOrWhiteSpace(texto) ? null : texto;

    private bool LerVolume(out int? volume)
    {
        volume = null;
        if (string.IsNullOrWhiteSpace(VolumeTexto))
        {
            return true;
        }

        if (!int.TryParse(VolumeTexto.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var lido))
        {
            return false;
        }

        volume = lido;

        return true;
    }

    private static bool LerPeso(string texto, out decimal? peso)
    {
        peso = null;
        if (string.IsNullOrWhiteSpace(texto))
        {
            return true;
        }

        if (!LeitorDeNumero.TentarLer(texto, out var lido))
        {
            return false;
        }

        peso = lido;

        return true;
    }

    private void AoMudarOsItens(object? remetente, NotifyCollectionChangedEventArgs argumentos)
    {
        OnPropertyChanged(nameof(TituloDaAbaItens));
        NotificarAbas();
    }

    /// <summary>Reavalia o que as abas Itens e Produto exigem e volta ao Cabeçalho se a aba aberta deixou de poder abrir.</summary>
    private void NotificarAbas()
    {
        foreach (var nome in new[]
        {
            nameof(ItensHabilitada), nameof(ProdutoHabilitada), nameof(PodeTrocarEmpresaECliente), nameof(PodeEscolherEntrega), nameof(TextoDaTravaDeEmpresaECliente),
            nameof(TemTravaDeEmpresaECliente), nameof(TextoDeApoioDasAbas), nameof(TemApoioDasAbas), nameof(MostrarCpfCnpjConsumidor), nameof(TituloDaAbaItens),
        })
        {
            OnPropertyChanged(nome);
        }

        if ((AbaSelecionada == AbaItens && !ItensHabilitada) || (AbaSelecionada == AbaProduto && !ProdutoHabilitada))
        {
            AbaSelecionada = AbaCabecalho;
        }
    }

    /// <summary>Busca os produtos da aba Produto com o preço da tabela (só com a aba aberta e habilitada).</summary>
    private void BuscarNaAbaProduto(bool imediato = false)
    {
        if (_encerrado || AbaSelecionada != AbaProduto || !ProdutoHabilitada)
        {
            return;
        }

        var entrada = new BuscaDaAbaProduto(TextoDaBuscaDaAbaProduto, EmpresaSelecionada?.Id, RegiaoSelecionada?.Id);
        if (imediato)
        {
            _ = _buscaDaAbaProduto.BuscarAgora(entrada);
        }
        else
        {
            _buscaDaAbaProduto.Agendar(entrada);
        }
    }

    private void MostrarAvisoDeAdicionado()
    {
        _cancelamentoDoAviso?.Cancel();
        var cancelamento = new CancellationTokenSource();
        _cancelamentoDoAviso = cancelamento;
        TextoDeAdicionado = "Adicionado";
        _ = EsconderAvisoDepoisAsync(cancelamento.Token);
    }

    private async Task EsconderAvisoDepoisAsync(CancellationToken cancelamento)
    {
        try
        {
            await Task.Delay(DuracaoDoAvisoDeAdicionado, cancelamento);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!_encerrado)
        {
            TextoDeAdicionado = string.Empty;
        }
    }
}
