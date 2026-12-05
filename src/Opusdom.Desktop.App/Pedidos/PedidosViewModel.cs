using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Opusdom.Desktop.App.Servicos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Pedidos;

namespace Opusdom.Desktop.App.Pedidos;

/// <summary>Uma linha da lista de pedidos: "Pedido 12", cliente e empresa, total estimado, situação e data.</summary>
/// <param name="Id">O UUID do pedido.</param>
/// <param name="Titulo">"Pedido 12".</param>
/// <param name="Subtitulo">O cliente, a empresa e a quantidade de itens, separados por " · ".</param>
/// <param name="TotalTexto">O total estimado ("R$ 1.120,00").</param>
/// <param name="SituacaoTexto">"Rascunho", "Na fila · Aguardando conexão", "Enviando", "Enviado · Montado", "Recusado" ou "Orçamento · Rascunho".</param>
/// <param name="DataTexto">Quando o pedido foi salvo pela última vez, na hora do computador.</param>
/// <param name="Recusado">O servidor recusou o pedido (a situação aparece com o vermelho da marca).</param>
/// <param name="Enviado">O servidor aceitou o pedido (a situação aparece com o destaque da marca).</param>
/// <param name="TemEspera">O texto da situação traz uma contagem ("Nova tentativa em 2 min") que precisa ser atualizada com o tempo.</param>
/// <param name="MudancaNaoVista">O status do pedido mudou no servidor e o vendedor ainda não abriu o pedido (o ponto de destaque da marca aparece na linha).</param>
public sealed record ItemDePedido(Guid Id, string Titulo, string Subtitulo, string TotalTexto, string SituacaoTexto, string DataTexto, bool Recusado = false, bool Enviado = false, bool TemEspera = false, bool MudancaNaoVista = false)
{
    /// <summary>Monta a linha a partir do resumo gravado.</summary>
    /// <param name="resumo">O resumo do pedido.</param>
    /// <param name="fusoHorario">O fuso do computador, para mostrar a data.</param>
    /// <param name="contexto">O que explica a espera dos pedidos da fila (sem conexão, sessão vencida, hora de agora); <c>null</c> trata como sem nada atrapalhando.</param>
    /// <returns>A linha.</returns>
    public static ItemDePedido De(ResumoDoPedido resumo, TimeZoneInfo fusoHorario, ContextoDaFila? contexto = null)
    {
        var itens = resumo.QuantidadeDeItens == 1 ? "1 item" : $"{Formatacao.Inteiro(resumo.QuantidadeDeItens)} itens";
        var subtitulo = string.Join(" · ", new[] { resumo.ClienteNome ?? "Sem cliente", resumo.EmpresaNome, itens }.Where(parte => !string.IsNullOrWhiteSpace(parte)));
        var data = TimeZoneInfo.ConvertTime(resumo.AtualizadoEm, fusoHorario).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        var (situacao, temEspera) = TextoDaSituacao(resumo, contexto ?? ContextoDaFila.Livre(DateTimeOffset.UtcNow));

        return new ItemDePedido(
            resumo.Id,
            $"Pedido {resumo.NumeroLocal}",
            subtitulo,
            "R$ " + Formatacao.Moeda(resumo.TotalEstimado),
            situacao,
            data,
            Recusado: resumo.Situacao == SituacaoDoPedido.Recusado,
            Enviado: resumo.Situacao == SituacaoDoPedido.Enviado,
            TemEspera: temEspera,
            MudancaNaoVista: resumo.Situacao == SituacaoDoPedido.Enviado && !resumo.ServidorStatusVisto);
    }

    /// <summary>
    /// O texto da situação na lista. Pedido na fila explica por que ainda não saiu: sessão vencida, sem conexão ou a hora da próxima tentativa; pedido
    /// enviado traz o status do servidor ("Montado", "Pendente por falta de saldo", "Bloqueado: motivo", "Orçamento").
    /// </summary>
    /// <param name="resumo">O resumo do pedido.</param>
    /// <param name="contexto">O contexto do envio.</param>
    /// <returns>O texto e se ele traz uma contagem de tempo.</returns>
    public static (string Texto, bool TemEspera) TextoDaSituacao(ResumoDoPedido resumo, ContextoDaFila contexto)
    {
        ArgumentNullException.ThrowIfNull(resumo);
        ArgumentNullException.ThrowIfNull(contexto);

        var situacao = SituacaoDoPedido.Texto(resumo.Situacao);
        var temEspera = false;
        if (resumo.Situacao == SituacaoDoPedido.Fechado)
        {
            string? motivo = null;
            if (resumo.AguardaCadastroDoCliente)
            {
                motivo = TextosDoEnvio.AguardandoOCadastroDoCliente;
            }
            else if (contexto.SessaoVencida)
            {
                motivo = "Aguardando sessão";
            }
            else if (contexto.SemConexao)
            {
                motivo = "Aguardando conexão";
            }
            else if (resumo.ProximaTentativaEm is { } quando && quando > contexto.Agora)
            {
                motivo = "Nova tentativa em " + TextosDoEnvio.Espera(quando - contexto.Agora);
                temEspera = true;
            }

            situacao = motivo is null ? situacao : $"{situacao} · {motivo}";
        }
        else if (resumo.Situacao == SituacaoDoPedido.Enviado)
        {
            if (resumo.ServidorNaoEncontrado)
            {
                return ($"{situacao} · {TextosDoAcompanhamento.NaoEncontradoNoServidor}", false);
            }

            var status = TextosDoEnvio.StatusNaLista(resumo.ServidorStatus, resumo.ServidorMotivoBloqueio);

            return (status.Length == 0 ? situacao : $"{situacao} · {status}", false);
        }

        return (resumo.Orcamento ? $"Orçamento · {situacao}" : situacao, temEspera);
    }
}

/// <summary>Uma opção do filtro de situação da lista ("Todos" tem <see cref="Valor"/> nulo).</summary>
/// <param name="Valor">A situação gravada no banco, ou <c>null</c> para todas.</param>
/// <param name="Nome">O texto mostrado.</param>
public sealed record OpcaoDeSituacao(string? Valor, string Nome)
{
    /// <inheritdoc />
    public override string ToString() => Nome;
}

/// <summary>
/// A seção Pedidos: a lista (busca, filtro de situação, "Mostrar mais") e, no lugar dela, o editor do pedido aberto. O editor ocupa a área toda (a tabela
/// de itens precisa da largura), e "Voltar" traz a lista de volta. Funciona sem internet: só lê e grava o banco local.
/// </summary>
public sealed partial class PedidosViewModel : ObservableObject, IDisposable
{
    /// <summary>Quantos pedidos cada página da lista traz.</summary>
    public const int TamanhoDaPagina = 100;

    private readonly PedidosLocais _modulo;
    private readonly EnvioViewModel _envio;
    private readonly AcompanhamentoViewModel? _acompanhamento;
    private readonly Func<string>? _nomeDoVendedor;
    private readonly AcessoAoCadastroDeCliente? _cadastroDeCliente;
    private readonly ServicosDoProduto? _servicosDoProduto;
    private readonly SincronizacaoViewModel _sincronizacao;
    private readonly IServicoDeDialogos _dialogos;
    private readonly TimeSpan? _atrasoDoSalvamento;
    private readonly BuscaEmSegundoPlano<ConsultaDaLista, (IReadOnlyList<ResumoDoPedido> Itens, int Total)> _busca;
    private Task _ultimaOperacao = Task.CompletedTask;
    private bool _descartado;

    /// <summary>Cria a seção e faz a primeira busca.</summary>
    /// <param name="modulo">O módulo Pedido de venda.</param>
    /// <param name="envio">O estado do envio dos pedidos (fila, "Enviar agora" e o contexto da lista).</param>
    /// <param name="sincronizacao">O estado da sincronização (decide se já dá para criar pedidos).</param>
    /// <param name="dialogos">Os diálogos.</param>
    /// <param name="atrasoDaBusca">O atraso entre a última tecla e a busca; <c>null</c> usa 250 ms.</param>
    /// <param name="atrasoDoSalvamento">O atraso do salvamento automático do editor; <c>null</c> usa 500 ms.</param>
    /// <param name="acompanhamento">O acompanhamento dos pedidos enviados (status mais recente, mudança não vista e "Atualizar status"); <c>null</c> mostra só o que está gravado.</param>
    /// <param name="servicosDoProduto">A foto do produto e o estoque online da janela de informações; <c>null</c> deixa só o quadrado com a inicial.</param>
    public PedidosViewModel(
        PedidosLocais modulo,
        EnvioViewModel envio,
        SincronizacaoViewModel sincronizacao,
        IServicoDeDialogos dialogos,
        TimeSpan? atrasoDaBusca = null,
        TimeSpan? atrasoDoSalvamento = null,
        AcompanhamentoViewModel? acompanhamento = null,
        Func<string>? nomeDoVendedor = null,
        AcessoAoCadastroDeCliente? cadastroDeCliente = null,
        ServicosDoProduto? servicosDoProduto = null)
    {
        ArgumentNullException.ThrowIfNull(modulo);
        ArgumentNullException.ThrowIfNull(envio);
        ArgumentNullException.ThrowIfNull(sincronizacao);
        ArgumentNullException.ThrowIfNull(dialogos);

        _modulo = modulo;
        _envio = envio;
        _acompanhamento = acompanhamento;
        _nomeDoVendedor = nomeDoVendedor;
        _cadastroDeCliente = cadastroDeCliente;
        _servicosDoProduto = servicosDoProduto;
        _sincronizacao = sincronizacao;
        _dialogos = dialogos;
        _atrasoDoSalvamento = atrasoDoSalvamento;
        AtrasoDaBusca = atrasoDaBusca ?? TimeSpan.FromMilliseconds(250);
        Filtros =
        [
            new OpcaoDeSituacao(null, "Todos"),
            new OpcaoDeSituacao(SituacaoDoPedido.Rascunho, "Rascunho"),
            new OpcaoDeSituacao(SituacaoDoPedido.Fechado, "Na fila"),
            new OpcaoDeSituacao(SituacaoDoPedido.Enviando, "Enviando"),
            new OpcaoDeSituacao(SituacaoDoPedido.Enviado, "Enviado"),
            new OpcaoDeSituacao(RepositorioDePedidos.FiltroAguardandoLiberacao, "Aguardando liberação"),
            new OpcaoDeSituacao(SituacaoDoPedido.Recusado, "Recusado"),
        ];
        _busca = new BuscaEmSegundoPlano<ConsultaDaLista, (IReadOnlyList<ResumoDoPedido> Itens, int Total)>(
            consulta => (
                _modulo.Repositorio.Listar(consulta.Situacao, consulta.Texto, TamanhoDaPagina, consulta.Deslocamento),
                _modulo.Repositorio.Contar(consulta.Situacao, consulta.Texto)),
            AoChegarAPagina,
            AtrasoDaBusca,
            () => MensagemDeErro = "Não foi possível ler os pedidos deste computador.");
        _sincronizacao.DadosAtualizados += AoAtualizarOsDados;
        _sincronizacao.EstadoAlterado += AoMudarOEstado;
        _envio.Alterado += AoMudarOEnvio;
        if (_acompanhamento is not null)
        {
            _acompanhamento.Alterado += AoMudarOAcompanhamento;
        }

        Resultados = [];

        // Escolher o filtro inicial já dispara a primeira busca (a lista inicial).
        FiltroSelecionado = Filtros[0];
    }

    /// <summary>O atraso entre a última tecla e a busca.</summary>
    public TimeSpan AtrasoDaBusca { get; }

    /// <summary>As opções do filtro de situação.</summary>
    public IReadOnlyList<OpcaoDeSituacao> Filtros { get; }

    /// <summary>O texto da busca (nome do cliente ou número do pedido).</summary>
    [ObservableProperty]
    public partial string TextoDaBusca { get; set; } = string.Empty;

    /// <summary>O filtro de situação escolhido.</summary>
    [ObservableProperty]
    public partial OpcaoDeSituacao FiltroSelecionado { get; set; }

    /// <summary>A lista (até a página atual).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ItemDePedido> Resultados { get; set; }

    /// <summary>O pedido clicado na lista (abre o editor e volta a ser <c>null</c>).</summary>
    [ObservableProperty]
    public partial ItemDePedido? Selecionado { get; set; }

    /// <summary>Quantos pedidos a busca encontra, no total.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextoDoTotal), nameof(PodeMostrarMais), nameof(NenhumResultado), nameof(TextoDeNenhumResultado))]
    public partial int TotalEncontrado { get; set; }

    /// <summary>A mensagem se a leitura do banco local falhar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemMensagemDeErro))]
    public partial string MensagemDeErro { get; set; } = string.Empty;

    /// <summary>O editor do pedido aberto, ou <c>null</c> quando a lista está à mostra.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorAberto), nameof(ListaAberta))]
    public partial EditorDoPedidoViewModel? Editor { get; set; }

    /// <summary>O editor está aberto.</summary>
    public bool EditorAberto => Editor is not null;

    /// <summary>A lista está à mostra.</summary>
    public bool ListaAberta => Editor is null;

    /// <summary>Existe mensagem de erro.</summary>
    public bool TemMensagemDeErro => MensagemDeErro.Length > 0;

    /// <summary>Já dá para criar pedidos: as empresas, os clientes, os produtos e os preços foram baixados ao menos uma vez.</summary>
    public bool PodeCriarPedido =>
        !_sincronizacao.PrimeiraCargaPendente(Entidades.Empresas)
        && !_sincronizacao.PrimeiraCargaPendente(Entidades.Clientes)
        && !_sincronizacao.PrimeiraCargaPendente(Entidades.Produtos)
        && !_sincronizacao.PrimeiraCargaPendente(Entidades.Precos);

    /// <summary>Mostra a explicação de por que ainda não dá para criar pedidos.</summary>
    public bool MostrarAvisoSemCadastros => !PodeCriarPedido;

    /// <summary>A explicação do botão "Novo pedido" desabilitado.</summary>
    public string TextoDoAvisoSemCadastros =>
        "Para criar pedidos, o app precisa baixar os cadastros (empresas, clientes, produtos e preços). Conecte-se à internet e aguarde a primeira sincronização.";

    /// <summary>"Mostrando 100 de 250" (ou "5 pedidos").</summary>
    public string TextoDoTotal => TotalEncontrado <= Resultados.Count
        ? (TotalEncontrado == 1 ? "1 pedido" : $"{Formatacao.Inteiro(TotalEncontrado)} pedidos")
        : $"Mostrando {Formatacao.Inteiro(Resultados.Count)} de {Formatacao.Inteiro(TotalEncontrado)}";

    /// <summary>Há mais pedidos do que os mostrados.</summary>
    public bool PodeMostrarMais => Resultados.Count < TotalEncontrado;

    /// <summary>A busca não encontrou nada.</summary>
    public bool NenhumResultado => TotalEncontrado == 0;

    /// <summary>O texto de "nenhum resultado": o estado vazio da primeira vez ou o da busca sem resposta.</summary>
    public string TextoDeNenhumResultado =>
        string.IsNullOrWhiteSpace(TextoDaBusca) && FiltroSelecionado.Valor is null
            ? "Nenhum pedido ainda. Clique em Novo pedido para começar."
            : "Nenhum pedido encontrado para essa busca.";

    /// <summary>Espera a última busca e a última abertura de pedido terminarem (os testes usam).</summary>
    /// <returns>Conclui quando terminaram.</returns>
    public async Task AguardarAsync()
    {
        await _busca.Ultima;
        await _ultimaOperacao;
    }

    /// <summary>Busca agora, sem esperar o atraso do debounce, e substitui a lista.</summary>
    /// <returns>Conclui quando a lista foi atualizada.</returns>
    public Task BuscarAgoraAsync() => _busca.BuscarAgora(new ConsultaDaLista(TextoDaBusca, FiltroSelecionado.Valor, 0, false));

    /// <summary>Traz a próxima página e a junta à lista.</summary>
    /// <returns>Conclui quando a página chegou.</returns>
    [RelayCommand(CanExecute = nameof(PodeMostrarMais))]
    public Task MostrarMaisAsync() => _busca.BuscarAgora(new ConsultaDaLista(TextoDaBusca, FiltroSelecionado.Valor, Resultados.Count, true));

    /// <summary>Abre o editor num pedido novo (só existe no banco depois que o vendedor preencher algo).</summary>
    [RelayCommand(CanExecute = nameof(PodeCriarPedido))]
    public void NovoPedido()
    {
        if (Editor is not null)
        {
            return;
        }

        AbrirEditor(_modulo.Repositorio.Criar());
    }

    /// <summary>Abre o editor num pedido gravado.</summary>
    /// <param name="id">O UUID do pedido.</param>
    /// <returns>Conclui quando o editor abriu.</returns>
    public async Task AbrirPedidoAsync(Guid id)
    {
        if (Editor is not null)
        {
            return;
        }

        PedidoLocal? pedido;
        try
        {
            pedido = await Task.Run(() => _modulo.Repositorio.Obter(id));
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            MensagemDeErro = "Não foi possível ler os pedidos deste computador.";

            return;
        }

        if (pedido is null)
        {
            _ = BuscarAgoraAsync();

            return;
        }

        // Abrir o detalhe de um pedido enviado é "ver" a mudança de status dele: o ponto de destaque some.
        if (pedido.EstaEnviado)
        {
            _acompanhamento?.MarcarComoVisto(pedido.Id);
        }

        AbrirEditor(pedido);
    }

    /// <summary>Grava o que o editor aberto ainda não gravou (ao trocar de seção).</summary>
    /// <returns>Conclui quando gravou.</returns>
    public async Task GravarPendenteAsync()
    {
        if (Editor is { } editor)
        {
            await editor.SalvarAgoraAsync();
        }
    }

    /// <summary>
    /// Refaz a lista se algum pedido mostra uma contagem de tempo ("Nova tentativa em 2 min"), para ela não ficar velha; o relógio da tela inicial chama.
    /// </summary>
    public void AtualizarTextosDeEspera()
    {
        if (!_descartado && ListaAberta && Resultados.Any(linha => linha.TemEspera))
        {
            _ = BuscarAgoraAsync();
        }

        Editor?.AtualizarTextosDeTempo();
    }

    /// <summary>Quantos pedidos o servidor ainda não aceitou (rascunhos, na fila, enviando e recusados): os que "Sair" apaga deste computador.</summary>
    /// <returns>A contagem.</returns>
    public int ContarNaoEnviados() => _modulo.Repositorio.ContarNaoEnviados();

    /// <summary>Faz o editor deixar de gravar: o banco local vai ser apagado (Sair da conta).</summary>
    public void Descartar() => Editor?.Descartar();

    /// <summary>Para de ouvir a sincronização, cancela a busca e fecha o editor (que grava o que falta).</summary>
    public void Dispose()
    {
        _descartado = true;
        _sincronizacao.DadosAtualizados -= AoAtualizarOsDados;
        _sincronizacao.EstadoAlterado -= AoMudarOEstado;
        _envio.Alterado -= AoMudarOEnvio;
        if (_acompanhamento is not null)
        {
            _acompanhamento.Alterado -= AoMudarOAcompanhamento;
        }

        _busca.Dispose();
        Editor?.Dispose();
    }

    partial void OnTextoDaBuscaChanged(string value)
    {
        OnPropertyChanged(nameof(TextoDeNenhumResultado));
        _busca.Agendar(new ConsultaDaLista(value, FiltroSelecionado.Valor, 0, false));
    }

    partial void OnFiltroSelecionadoChanged(OpcaoDeSituacao value)
    {
        OnPropertyChanged(nameof(TextoDeNenhumResultado));
        _ = _busca.BuscarAgora(new ConsultaDaLista(TextoDaBusca, value.Valor, 0, false));
    }

    partial void OnSelecionadoChanged(ItemDePedido? value)
    {
        if (value is null)
        {
            return;
        }

        Selecionado = null;
        _ultimaOperacao = AbrirPedidoAsync(value.Id);
    }

    partial void OnResultadosChanged(IReadOnlyList<ItemDePedido> value)
    {
        OnPropertyChanged(nameof(TextoDoTotal));
        OnPropertyChanged(nameof(PodeMostrarMais));
        MostrarMaisCommand.NotifyCanExecuteChanged();
    }

    partial void OnTotalEncontradoChanged(int value) => MostrarMaisCommand.NotifyCanExecuteChanged();

    private void AbrirEditor(PedidoLocal pedido) =>
        Editor = new EditorDoPedidoViewModel(_modulo, pedido, _dialogos, FecharEditor, _atrasoDoSalvamento, AtrasoDaBusca, _acompanhamento, _nomeDoVendedor?.Invoke(), _cadastroDeCliente, _servicosDoProduto);

    private void FecharEditor()
    {
        var editor = Editor;
        Editor = null;
        editor?.Dispose();
        if (!_descartado)
        {
            _ = BuscarAgoraAsync();
        }
    }

    private void AoChegarAPagina((IReadOnlyList<ResumoDoPedido> Itens, int Total) pagina, ConsultaDaLista consulta)
    {
        var contexto = _envio.Contexto();
        var linhas = pagina.Itens.Select(resumo => ItemDePedido.De(resumo, _modulo.Relogio.LocalTimeZone, contexto));
        Resultados = consulta.Anexar ? [.. Resultados, .. linhas] : [.. linhas];
        TotalEncontrado = pagina.Total;
        MensagemDeErro = string.Empty;
    }

    private void AoAtualizarOsDados()
    {
        if (!_descartado)
        {
            _ = BuscarAgoraAsync();
        }
    }

    private void AoMudarOEnvio()
    {
        if (_descartado)
        {
            return;
        }

        // A fila andou: a lista mostra a situação nova e o editor aberto (um pedido na fila que acabou de ser enviado, por exemplo) também.
        Editor?.AtualizarEnvio();
        _ = BuscarAgoraAsync();
    }

    private void AoMudarOAcompanhamento()
    {
        if (_descartado)
        {
            return;
        }

        // Durante o ciclo só o botão "Atualizar status" do detalhe muda; a lista e o detalhe relêem o banco quando o ciclo termina, não a cada pedido.
        if (_acompanhamento?.EmAndamento == true)
        {
            Editor?.AtualizarTextosDeTempo();

            return;
        }

        Editor?.AtualizarEnvio();
        _ = BuscarAgoraAsync();
    }

    private void AoMudarOEstado()
    {
        OnPropertyChanged(nameof(PodeCriarPedido));
        OnPropertyChanged(nameof(MostrarAvisoSemCadastros));
        NovoPedidoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>O que a busca da lista recebe.</summary>
    /// <param name="Texto">O texto digitado.</param>
    /// <param name="Situacao">A situação filtrada, ou <c>null</c> para todas.</param>
    /// <param name="Deslocamento">Quantos pedidos pular.</param>
    /// <param name="Anexar"><c>true</c> junta o resultado à lista em vez de substituí-la.</param>
    public sealed record ConsultaDaLista(string Texto, string? Situacao, int Deslocamento, bool Anexar);
}
