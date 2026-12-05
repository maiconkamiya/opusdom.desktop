using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.Servicos;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Pedidos;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.App.ViewModels;

/// <summary>
/// A tela inicial (com sessão): empresa, usuário, estado da conexão e dos dados, "Sincronizar agora", "Sair" e a navegação lateral entre Pedidos,
/// Clientes e Produtos (só o que existe). Funciona sem internet: tudo vem da sessão gravada e do banco local.
/// </summary>
public sealed partial class InicialViewModel : ObservableObject, IDisposable
{
    private readonly ServicoDeSessao _sessao;
    private readonly MonitorDeConexao _monitor;
    private readonly CadastrosLocais _cadastros;
    private readonly PedidosLocais _pedidosLocais;
    private readonly EnvioDePedidos _envioDePedidos;
    private readonly AcompanhamentoDePedidos _acompanhamentoDePedidos;
    private readonly IServicoDeDialogos _dialogos;
    private readonly Action _aoEntrarDeNovo;
    private readonly Action<Action> _naInterface;

    /// <summary>Cria a tela.</summary>
    /// <param name="sessao">O serviço de sessão.</param>
    /// <param name="monitor">O monitor de conexão.</param>
    /// <param name="cadastros">Os cadastros locais e a sincronização.</param>
    /// <param name="pedidos">O módulo Pedido de venda (pedidos locais).</param>
    /// <param name="envio">O envio dos pedidos fechados (enviador e agendador).</param>
    /// <param name="acompanhamento">O acompanhamento do andamento dos pedidos enviados.</param>
    /// <param name="dialogos">Os diálogos.</param>
    /// <param name="aoEntrarDeNovo">O que fazer ao tocar em "Entrar" na faixa de sessão vencida (reabre o login sem apagar nada).</param>
    /// <param name="naInterface">Leva um trecho à thread de interface; <c>null</c> roda direto.</param>
    public InicialViewModel(
        ServicoDeSessao sessao,
        MonitorDeConexao monitor,
        CadastrosLocais cadastros,
        PedidosLocais pedidos,
        EnvioDePedidos envio,
        AcompanhamentoDePedidos acompanhamento,
        IServicoDeDialogos dialogos,
        Action aoEntrarDeNovo,
        Action<Action>? naInterface = null)
    {
        ArgumentNullException.ThrowIfNull(sessao);
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(cadastros);
        ArgumentNullException.ThrowIfNull(pedidos);
        ArgumentNullException.ThrowIfNull(envio);
        ArgumentNullException.ThrowIfNull(acompanhamento);
        ArgumentNullException.ThrowIfNull(dialogos);
        ArgumentNullException.ThrowIfNull(aoEntrarDeNovo);

        _sessao = sessao;
        _monitor = monitor;
        _cadastros = cadastros;
        _pedidosLocais = pedidos;
        _envioDePedidos = envio;
        _acompanhamentoDePedidos = acompanhamento;
        _dialogos = dialogos;
        _aoEntrarDeNovo = aoEntrarDeNovo;
        _naInterface = naInterface ?? (acao => acao());
        Sincronizacao = new SincronizacaoViewModel(cadastros, sessao, monitor, _naInterface);
        Envio = new EnvioViewModel(envio, sessao, monitor, _naInterface);
        Acompanhamento = new AcompanhamentoViewModel(acompanhamento, sessao, monitor, _naInterface);
        var acessoAoCadastro = new AcessoAoCadastroDeCliente(cadastros.ClientesPendentes, PodeCadastrarCliente, new AcessoAsConsultas(cadastros.Consultas, monitor, _naInterface));
        Pedidos = new PedidosViewModel(pedidos, Envio, Sincronizacao, dialogos, acompanhamento: Acompanhamento, nomeDoVendedor: () => UsuarioNome, cadastroDeCliente: acessoAoCadastro, servicosDoProduto: new ServicosDoProduto(cadastros.Catalogo, cadastros.Imagens, cadastros.Estoque));
        Clientes = new ClientesViewModel(cadastros.Catalogo, Sincronizacao, cadastro: acessoAoCadastro, dialogos: dialogos);
        Produtos = new ProdutosViewModel(cadastros.Catalogo, cadastros.Precos, Sincronizacao);
        Secao = Pedidos;
        _sessao.Alterada += AoMudar;
        _monitor.Alterado += AoMudar;
    }

    /// <summary>O estado dos dados e o botão "Sincronizar agora".</summary>
    public SincronizacaoViewModel Sincronizacao { get; }

    /// <summary>O estado do envio: "N pedidos na fila", "Enviar agora" e o andamento do ciclo.</summary>
    public EnvioViewModel Envio { get; }

    /// <summary>O acompanhamento dos pedidos enviados: "N aguardando liberação", a faixa de mudanças e o aviso de falta de permissão.</summary>
    public AcompanhamentoViewModel Acompanhamento { get; }

    /// <summary>A tela de Pedidos (lista e editor).</summary>
    public PedidosViewModel Pedidos { get; }

    /// <summary>A tela de Clientes.</summary>
    public ClientesViewModel Clientes { get; }

    /// <summary>A tela de Produtos.</summary>
    public ProdutosViewModel Produtos { get; }

    /// <summary>A seção em exibição: <see cref="Pedidos"/>, <see cref="Clientes"/> ou <see cref="Produtos"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NaSecaoPedidos), nameof(NaSecaoClientes), nameof(NaSecaoProdutos))]
    public partial object Secao { get; set; }

    /// <summary>A seção Pedidos está aberta.</summary>
    public bool NaSecaoPedidos => ReferenceEquals(Secao, Pedidos);

    /// <summary>A seção Clientes está aberta.</summary>
    public bool NaSecaoClientes => ReferenceEquals(Secao, Clientes);

    /// <summary>A seção Produtos está aberta.</summary>
    public bool NaSecaoProdutos => ReferenceEquals(Secao, Produtos);

    /// <summary>O nome da empresa.</summary>
    public string EmpresaNome => _sessao.SessaoAtual?.TenantNome ?? string.Empty;

    /// <summary>O usuário conectado pode cadastrar cliente (<c>tenant.clientes.gerenciar</c>).</summary>
    public bool PodeCadastrarCliente() => _sessao.SessaoAtual?.Permissoes.Contains(SincronizadorDeCadastros.PermissaoParaCadastrarCliente, StringComparer.Ordinal) == true;

    /// <summary>O nome do usuário.</summary>
    public string UsuarioNome => _sessao.SessaoAtual?.UsuarioNome ?? string.Empty;

    /// <summary>O estado da conexão.</summary>
    public EstadoDeConexao Conexao => _monitor.Estado;

    /// <summary>O texto do indicador: "Conectado", "Sem conexão" ou, antes da primeira tentativa, "Verificando conexão".</summary>
    public string TextoDaConexao => Conexao switch
    {
        EstadoDeConexao.Conectado => "Conectado",
        EstadoDeConexao.SemConexao => "Sem conexão",
        _ => "Verificando conexão",
    };

    /// <summary>O servidor respondeu na última tentativa.</summary>
    public bool EstaConectado => Conexao == EstadoDeConexao.Conectado;

    /// <summary>O servidor não respondeu na última tentativa.</summary>
    public bool EstaSemConexao => Conexao == EstadoDeConexao.SemConexao;

    /// <summary>Mostra a faixa "Trabalhando sem conexão".</summary>
    public bool MostrarFaixaSemConexao => EstaSemConexao;

    /// <summary>O texto da faixa de falta de conexão.</summary>
    public string TextoDaFaixaSemConexao => "Trabalhando sem conexão";

    /// <summary>Mostra a faixa de sessão vencida (com o botão "Entrar").</summary>
    public bool MostrarFaixaDeSessaoVencida => _sessao.SessaoAtual?.Vencida == true;

    /// <summary>O texto da faixa de sessão vencida.</summary>
    public string TextoDaFaixaDeSessaoVencida => "Sua sessão venceu. Entre de novo para sincronizar.";

    /// <summary>O texto do rodapé: <c>OpusDom Desktop v0.1.0</c>.</summary>
    public string TextoDoRodape => InformacoesDoProduto.TextoDoRodape;

    /// <summary>
    /// Sai da conta: apaga o banco e o cofre e volta ao login. Com pedidos na fila e conexão, o diálogo oferece "Enviar agora e sair" (envia e só sai se a
    /// fila esvaziou e o servidor não recusou nenhum; senão volta ao diálogo com o aviso) e "Sair mesmo assim". Sem fila ou sem conexão, pede só a
    /// confirmação, avisando quantos pedidos ainda não enviados serão apagados.
    /// </summary>
    /// <returns>Conclui quando saiu ou quando o usuário desistiu.</returns>
    [RelayCommand]
    public async Task SairAsync()
    {
        // O que o editor ainda não gravou entra na contagem: o aviso diz quantos pedidos o "Sair" vai apagar.
        await Pedidos.GravarPendenteAsync();
        string? aviso = null;
        while (true)
        {
            var naoEnviados = Pedidos.ContarNaoEnviados();
            var naFila = Envio.LerAFila();
            var clientesNaFila = Envio.LerClientesNaFila();
            var clientesNaoCadastrados = ContarClientesNaoCadastrados();
            if ((naFila > 0 || clientesNaFila > 0) && Envio.MotivoDeNaoEnviar.Length == 0)
            {
                var escolha = await _dialogos.EscolherAsync(TextoDoDialogoDeSair(naFila, naoEnviados, aviso, clientesNaFila, clientesNaoCadastrados), [TextoDeEnviarEIr, TextoDeSairMesmoAssim], "Cancelar");
                if (escolha == 1)
                {
                    break;
                }

                if (escolha != 0)
                {
                    return;
                }

                var resultado = await Envio.EnviarAgoraEEsperarAsync();
                aviso = AvisoDoEnvioAntesDeSair(resultado);
                if (aviso is null)
                {
                    break;
                }

                continue;
            }

            // O aviso da tentativa de "Enviar agora e sair" que não terminou limpa (um pedido recusado, por exemplo) vai junto da confirmação.
            var pergunta = TextoDaConfirmacaoDeSair(naoEnviados, clientesNaoCadastrados);
            if (!await _dialogos.ConfirmarAsync(aviso is null ? pergunta : aviso + " " + pergunta, "Sair", "Cancelar"))
            {
                return;
            }

            break;
        }

        // Para os ciclos e o salvamento do editor antes de apagar o banco: nada grava num arquivo que está sendo removido.
        Pedidos.Descartar();
        await _cadastros.Agendamento.PararAsync();
        await _envioDePedidos.Agendamento.PararAsync();
        await _acompanhamentoDePedidos.Agendamento.PararAsync();

        // A sessão avisa a interface ao sair: o estado do acompanhamento não pode reler o banco enquanto ele é apagado (abrir o arquivo de novo recria um banco vazio).
        Acompanhamento.Dispose();
        await _sessao.SairAsync();
    }

    /// <summary>O texto do botão que envia a fila e sai.</summary>
    public const string TextoDeEnviarEIr = "Enviar agora e sair";

    /// <summary>O texto do botão que sai sem enviar.</summary>
    public const string TextoDeSairMesmoAssim = "Sair mesmo assim";

    /// <summary>A pergunta do diálogo de "Sair" quando há pedidos na fila e conexão.</summary>
    /// <param name="naFila">Quantos pedidos esperam para sair.</param>
    /// <param name="naoEnviados">Quantos pedidos o servidor ainda não aceitou (rascunhos, na fila e recusados): os que "Sair mesmo assim" apaga.</param>
    /// <param name="aviso">O motivo de a tentativa anterior de enviar e sair não ter saído; <c>null</c> na primeira vez.</param>
    /// <returns>O texto da pergunta.</returns>
    /// <param name="clientesNaFila">Quantos clientes novos esperam para sair.</param>
    /// <param name="clientesNaoCadastrados">Quantos clientes novos o servidor ainda não aceitou (pendentes e recusados): os que "Sair mesmo assim" apaga.</param>
    public static string TextoDoDialogoDeSair(int naFila, int naoEnviados, string? aviso, int clientesNaFila = 0, int clientesNaoCadastrados = 0)
    {
        var partes = new List<string>();
        if (!string.IsNullOrWhiteSpace(aviso))
        {
            partes.Add(aviso);
        }

        if (naFila > 0 || clientesNaFila == 0)
        {
            partes.Add(naFila == 1 ? "Há 1 pedido na fila de envio." : $"Há {Formatacao.Inteiro(naFila)} pedidos na fila de envio.");
        }

        if (clientesNaFila > 0)
        {
            partes.Add(clientesNaFila == 1 ? "Há 1 cliente na fila de envio." : $"Há {Formatacao.Inteiro(clientesNaFila)} clientes na fila de envio.");
        }

        partes.Add(clientesNaFila > 0
            ? "\"Enviar agora e sair\" leva os clientes e os pedidos ao servidor antes de sair."
            : "\"Enviar agora e sair\" leva os pedidos ao servidor antes de sair.");
        if (naoEnviados > 0 || clientesNaFila == 0)
        {
            partes.Add(naoEnviados == 1
                ? "\"Sair mesmo assim\" apaga esse pedido deste computador sem enviar."
                : $"\"Sair mesmo assim\" apaga os {Formatacao.Inteiro(naoEnviados)} pedidos que ainda não foram enviados deste computador, sem enviar.");
        }

        if (naoEnviados > naFila)
        {
            partes.Add("Os rascunhos e os pedidos recusados, que não saem sozinhos, são apagados nas duas opções.");
        }

        if (clientesNaoCadastrados > 0)
        {
            partes.Add(FraseDosClientesNaoCadastrados(clientesNaoCadastrados));
        }

        return string.Join(" ", partes);
    }

    /// <summary>"Há 1 cliente que ainda não foi cadastrado no servidor. Sair apaga esse cliente deste computador."</summary>
    /// <param name="quantidade">Quantos clientes novos o servidor ainda não aceitou.</param>
    /// <returns>A frase.</returns>
    public static string FraseDosClientesNaoCadastrados(int quantidade) => quantidade == 1
        ? "Há 1 cliente que ainda não foi cadastrado no servidor. Sair apaga esse cliente deste computador."
        : $"Há {Formatacao.Inteiro(quantidade)} clientes que ainda não foram cadastrados no servidor. Sair apaga esses clientes deste computador.";

    /// <summary>A pergunta do diálogo de "Sair": avisa quantos pedidos ainda não enviados serão apagados deste computador.</summary>
    /// <param name="naoEnviados">Quantos pedidos (rascunhos, na fila, enviando e recusados) o servidor ainda não aceitou.</param>
    /// <returns>O texto da pergunta.</returns>
    /// <param name="clientesNaoCadastrados">Quantos clientes novos o servidor ainda não aceitou.</param>
    public static string TextoDaConfirmacaoDeSair(int naoEnviados, int clientesNaoCadastrados = 0)
    {
        if (naoEnviados <= 0 && clientesNaoCadastrados <= 0)
        {
            return "Sair apaga os dados deste computador. Continuar?";
        }

        var partes = new List<string>();
        if (naoEnviados > 0)
        {
            partes.Add(naoEnviados == 1
                ? "Há 1 pedido que ainda não foi enviado. Sair apaga esse pedido deste computador."
                : $"Há {naoEnviados} pedidos que ainda não foram enviados. Sair apaga esses pedidos deste computador.");
        }

        if (clientesNaoCadastrados > 0)
        {
            partes.Add(FraseDosClientesNaoCadastrados(clientesNaoCadastrados));
        }

        partes.Add("Continuar?");

        return string.Join(" ", partes);
    }

    private int ContarClientesNaoCadastrados()
    {
        try
        {
            return _cadastros.ClientesPendentes.ContarNaoEnviados();
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            return 0;
        }
    }

    /// <summary>
    /// O aviso para o diálogo quando "Enviar agora e sair" não esvaziou a fila ou o servidor recusou algum pedido; <c>null</c> se pode sair.
    /// </summary>
    /// <param name="resultado">O resultado do ciclo.</param>
    /// <returns>O aviso, ou <c>null</c>.</returns>
    private string? AvisoDoEnvioAntesDeSair(ResultadoDoEnvio resultado)
    {
        if (resultado.Recusados > 0)
        {
            return resultado.Recusados == 1
                ? "O servidor recusou 1 pedido, e ele seria apagado ao sair."
                : $"O servidor recusou {resultado.Recusados} pedidos, e eles seriam apagados ao sair.";
        }

        var clientesRecusados = resultado.Clientes.Count(cliente => cliente.Situacao == SituacaoDoEnvioDoCliente.Recusado);
        if (clientesRecusados > 0)
        {
            return clientesRecusados == 1
                ? "O servidor recusou o cadastro de 1 cliente, e ele seria apagado ao sair."
                : $"O servidor recusou o cadastro de {clientesRecusados} clientes, e eles seriam apagados ao sair.";
        }

        var restam = Envio.LerAFila();
        var restamClientes = Envio.LerClientesNaFila();
        if (restam == 0 && restamClientes == 0)
        {
            return null;
        }

        var motivo = resultado.Mensagem is { Length: > 0 } mensagem ? " " + mensagem : string.Empty;
        var restantes = new List<string>();
        if (restamClientes > 0)
        {
            restantes.Add(restamClientes == 1 ? "1 cliente continua na fila." : $"{restamClientes} clientes continuam na fila.");
        }

        if (restam > 0)
        {
            restantes.Add(restam == 1 ? "1 pedido continua na fila." : $"{restam} pedidos continuam na fila.");
        }

        return string.Join(" ", restantes) + motivo;
    }

    /// <summary>Abre a lista de pedidos.</summary>
    [RelayCommand]
    public void IrParaPedidos() => Secao = Pedidos;

    /// <summary>Abre a lista de clientes (o editor de pedido aberto grava o que falta).</summary>
    [RelayCommand]
    public void IrParaClientes() => Ir(Clientes);

    /// <summary>Abre a lista de produtos (o editor de pedido aberto grava o que falta).</summary>
    [RelayCommand]
    public void IrParaProdutos() => Ir(Produtos);

    /// <summary>Reabre o login a partir da faixa de sessão vencida, sem apagar dados locais.</summary>
    [RelayCommand]
    public void EntrarDeNovo() => _aoEntrarDeNovo();

    /// <summary>Para de ouvir a sessão e o monitor (a janela troca de tela).</summary>
    public void Dispose()
    {
        Pedidos.Dispose();
        Acompanhamento.Dispose();
        Envio.Dispose();
        Clientes.Dispose();
        Produtos.Dispose();
        Sincronizacao.Dispose();
        _sessao.Alterada -= AoMudar;
        _monitor.Alterado -= AoMudar;
    }

    private void Ir(object secao)
    {
        // Ao sair da tela de pedidos o editor grava o que falta (ele continua aberto, e a pessoa volta para onde parou).
        _ = Pedidos.GravarPendenteAsync();
        Secao = secao;
    }

    private void AoMudar() => _naInterface(() =>
    {
        OnPropertyChanged(nameof(EmpresaNome));
        OnPropertyChanged(nameof(UsuarioNome));
        OnPropertyChanged(nameof(Conexao));
        OnPropertyChanged(nameof(TextoDaConexao));
        OnPropertyChanged(nameof(EstaConectado));
        OnPropertyChanged(nameof(EstaSemConexao));
        OnPropertyChanged(nameof(MostrarFaixaSemConexao));
        OnPropertyChanged(nameof(MostrarFaixaDeSessaoVencida));
    });
}
