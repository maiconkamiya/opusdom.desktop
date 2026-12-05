using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

using Avalonia.Threading;

using Opusdom.Desktop.App.Pedidos;
using Opusdom.Desktop.App.Servicos;
using Opusdom.Desktop.App.ViewModels;
using Opusdom.Desktop.App.Views;
using Opusdom.Desktop.Core.Atualizacao;
using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Conexao;
using Opusdom.Desktop.Core.Configuracao;
using Opusdom.Desktop.Core.Pedidos;
using Opusdom.Desktop.Core.Testes;

namespace Opusdom.Desktop.App.Testes;

/// <summary>Dublê dos diálogos: devolve respostas combinadas e registra o que a interface pediu.</summary>
internal sealed class DialogosFalsos : IServicoDeDialogos
{
    public bool RespostaDaConfirmacao { get; set; }

    public List<(string Mensagem, string Confirmar, string Cancelar)> Confirmacoes { get; } = [];

    /// <summary>As perguntas de várias opções que a interface fez (mensagem, opções e o texto de cancelar).</summary>
    public List<(string Mensagem, IReadOnlyList<string> Opcoes, string Cancelar)> Escolhas { get; } = [];

    /// <summary>As respostas combinadas das perguntas de várias opções, na ordem (índice da opção, ou -1 para cancelar). Acabando a fila, cancela.</summary>
    public Queue<int> RespostasDaEscolha { get; } = new();

    /// <summary>Roda antes de devolver cada resposta de escolha (o teste usa para mexer no ambiente entre um diálogo e outro).</summary>
    public Action<int>? AoEscolher { get; set; }

    public int AberturasDoServidor { get; private set; }

    public string? NovaUrlDoServidor { get; set; }

    public int AberturasDoSobre { get; private set; }

    public Task<bool> ConfirmarAsync(string mensagem, string textoDeConfirmar, string textoDeCancelar)
    {
        Confirmacoes.Add((mensagem, textoDeConfirmar, textoDeCancelar));

        return Task.FromResult(RespostaDaConfirmacao);
    }

    public Task<int> EscolherAsync(string mensagem, IReadOnlyList<string> opcoes, string textoDeCancelar)
    {
        Escolhas.Add((mensagem, opcoes, textoDeCancelar));
        var resposta = RespostasDaEscolha.Count > 0 ? RespostasDaEscolha.Dequeue() : -1;
        AoEscolher?.Invoke(resposta);

        return Task.FromResult(resposta);
    }

    public Task<bool> EditarServidorAsync(ConfiguracaoDoServidor configuracao)
    {
        AberturasDoServidor++;
        if (NovaUrlDoServidor is { } url)
        {
            return Task.FromResult(configuracao.TentarAlterar(url, out _));
        }

        return Task.FromResult(false);
    }

    public Task MostrarSobreAsync(AtualizacaoViewModel atualizacao)
    {
        AberturasDoSobre++;

        return Task.CompletedTask;
    }

    /// <summary>Quantas vezes o diálogo de atualização foi aberto.</summary>
    public int AberturasDaAtualizacao { get; private set; }

    public Task MostrarAtualizacaoAsync(AtualizacaoViewModel atualizacao)
    {
        AberturasDaAtualizacao++;

        return Task.CompletedTask;
    }

    /// <summary>Quantas vezes o formulário de cliente foi aberto.</summary>
    public int AberturasDoFormularioDeCliente { get; private set; }

    /// <summary>O view model do último formulário aberto (o teste confere o que veio preenchido).</summary>
    public CadastroDoClienteViewModel? UltimoFormularioDeCliente { get; private set; }

    /// <summary>O que o "usuário" faz no formulário: preenche campos e aciona <c>Cadastrar</c>. Sem ação, o formulário é cancelado.</summary>
    public Action<CadastroDoClienteViewModel>? AoAbrirFormularioDeCliente { get; set; }

    public Task<ResultadoDoFormularioDeCliente> CadastrarClienteAsync(CadastroDoClienteViewModel modelo)
    {
        AberturasDoFormularioDeCliente++;
        UltimoFormularioDeCliente = modelo;
        AoAbrirFormularioDeCliente?.Invoke(modelo);

        return Task.FromResult(modelo.Resultado ?? ResultadoDoFormularioDeCliente.Cancelado);
    }

    /// <summary>Os diálogos "Pesquisar cliente", "Pesquisar transportadora" e "Pesquisar fornecedor" que a interface abriu, na ordem.</summary>
    public List<PesquisaDePessoaViewModel> PesquisasDePessoa { get; } = [];

    /// <summary>O que o "usuário" faz no diálogo de pessoa: digita, marca uma linha e seleciona (ou cadastra). Sem ação, o diálogo é cancelado.</summary>
    public Func<PesquisaDePessoaViewModel, Task>? AoPesquisarPessoa { get; set; }

    /// <summary>Os diálogos "Pesquisar produto" que a interface abriu, na ordem.</summary>
    public List<PesquisaDeProdutoViewModel> PesquisasDeProduto { get; } = [];

    /// <summary>O que o "usuário" faz no diálogo de produto. Sem ação, o diálogo é cancelado.</summary>
    public Func<PesquisaDeProdutoViewModel, Task>? AoPesquisarProduto { get; set; }

    public async Task<ItemDeCliente?> PesquisarPessoaAsync(PesquisaDePessoaViewModel modelo)
    {
        PesquisasDePessoa.Add(modelo);
        await modelo.AguardarBuscaAsync();
        if (AoPesquisarPessoa is { } acao)
        {
            await acao(modelo);
        }

        return modelo.Escolhido;
    }

    public async Task<LinhaDoProdutoDaAba?> PesquisarProdutoAsync(PesquisaDeProdutoViewModel modelo)
    {
        PesquisasDeProduto.Add(modelo);
        await modelo.AguardarBuscaAsync();
        if (AoPesquisarProduto is { } acao)
        {
            await acao(modelo);
        }

        return modelo.Escolhido;
    }

    /// <summary>Os diálogos do item (editar, incluir e ver) que a interface abriu, na ordem.</summary>
    public List<DialogoDoItemViewModel> DialogosDeItem { get; } = [];

    /// <summary>O que o "usuário" faz no diálogo do item: digita nos campos e confirma ou cancela. Sem ação, o diálogo é cancelado.</summary>
    public Func<DialogoDoItemViewModel, Task>? AoEditarItem { get; set; }

    public async Task<ResultadoDoDialogoDoItem?> EditarItemAsync(DialogoDoItemViewModel modelo)
    {
        DialogosDeItem.Add(modelo);
        if (AoEditarItem is { } acao)
        {
            await acao(modelo);
        }

        return modelo.Resultado;
    }

    /// <summary>As janelas de informações do produto que a interface abriu, na ordem.</summary>
    public List<InformacoesDoProdutoViewModel> InformacoesAbertas { get; } = [];

    /// <summary>O que o "usuário" faz na janela de informações (lê os textos, espera o estoque). Sem ação, a janela é fechada na hora.</summary>
    public Func<InformacoesDoProdutoViewModel, Task>? AoMostrarInformacoes { get; set; }

    public async Task MostrarInformacoesDoProdutoAsync(InformacoesDoProdutoViewModel modelo)
    {
        InformacoesAbertas.Add(modelo);
        if (AoMostrarInformacoes is { } acao)
        {
            await acao(modelo);
        }
    }

    /// <summary>O "usuário" digita nos campos do diálogo do item (só os que vierem) e confirma.</summary>
    /// <param name="quantidade">O texto da quantidade; <c>null</c> deixa o que veio.</param>
    /// <param name="preco">O texto do valor unitário; <c>null</c> deixa o que veio.</param>
    /// <param name="percentual">O texto do desconto em %; <c>null</c> deixa o que veio.</param>
    public void ConfirmarItem(string? quantidade = null, string? preco = null, string? percentual = null) =>
        AoEditarItem = modelo =>
        {
            if (quantidade is not null)
            {
                modelo.QuantidadeTexto = quantidade;
            }

            if (preco is not null)
            {
                modelo.PrecoTexto = preco;
            }

            if (percentual is not null)
            {
                modelo.PercentualTexto = percentual;
            }

            modelo.ConfirmarCommand.Execute(null);

            return Task.CompletedTask;
        };

    /// <summary>O "usuário" digita o texto no diálogo de pessoa, marca a primeira linha e seleciona.</summary>
    /// <param name="texto">O que digitar na caixa de busca.</param>
    public void EscolherPessoaDigitando(string texto) =>
        AoPesquisarPessoa = async modelo =>
        {
            modelo.Texto = texto;
            await modelo.AguardarBuscaAsync();
            modelo.Selecionado = modelo.Resultados.First();
            modelo.SelecionarCommand.Execute(null);
        };

    /// <summary>O "usuário" digita o texto no diálogo de produto, marca a primeira linha e seleciona.</summary>
    /// <param name="texto">O que digitar na caixa de busca; <c>null</c> deixa o texto que já veio.</param>
    public void EscolherProdutoDigitando(string? texto = null) =>
        AoPesquisarProduto = async modelo =>
        {
            if (texto is not null)
            {
                modelo.Texto = texto;
                await modelo.AguardarBuscaAsync();
            }

            modelo.Selecionado = modelo.Resultados.First();
            modelo.SelecionarCommand.Execute(null);
        };
}

/// <summary>
/// O Core simulado (servidor, cofre, pasta temporária) mais o monitor com agendador e rede falsos, prontos para abrir a janela. O servidor de
/// sincronização falso já está instalado (vazio; os testes de cadastros o semeiam com <see cref="Cenario"/> antes de entrar) e os cadastros usam um
/// agendador falso, então nenhum ciclo periódico roda sozinho; os ciclos de login e de abertura rodam de verdade contra o servidor falso.
/// </summary>
internal sealed class AmbienteDeApp : IDisposable
{
    private JanelaPrincipalViewModel? _viewModel;
    private HttpClient? _httpDoDownload;
    private CacheDeImagensDoProduto? _imagens;

    public AmbienteDeApp()
    {
        Servidor.Instalar(Nucleo.Manipulador);
        ServidorDePedidos.Instalar(Nucleo.Manipulador);
        Clientes = new ServidorDeClientesFalso(Servidor, Nucleo.Relogio);
        Clientes.Instalar(Nucleo.Manipulador);
        Consultas = new ServidorDeConsultasFalso(Nucleo.Manipulador);
        CdnDasFotos = new ManipuladorDeDownload((requisicao, cancelamento) =>
            RespostaDasImagens is { } resposta ? resposta(requisicao, cancelamento) : throw new HttpRequestException("Sem internet."));
    }

    /// <summary>O servidor de consultas falso (<c>GET /consultas/cnpj</c>, <c>/cep</c> e <c>/cadastro-sefaz</c>), com respostas de uma "Comercial Rio Negro Ltda" fictícia.</summary>
    public ServidorDeConsultasFalso Consultas { get; }

    /// <summary>O servidor de clientes falso (<c>POST</c> e <c>GET /clientes</c>, <c>/clientes/padroes</c>), espelhado na sincronização.</summary>
    public ServidorDeClientesFalso Clientes { get; }

    public Ambiente Nucleo { get; } = new();

    /// <summary>O CDN das fotos simulado: registra cada requisição (endereço e se levava o token) e responde com <see cref="RespostaDasImagens"/>; sem ela, a rede cai (sem internet).</summary>
    public ManipuladorDeDownload CdnDasFotos { get; private set; } = null!;

    /// <summary>A resposta do CDN das fotos; <c>null</c> deixa o CDN fora do ar (a foto não chega e o quadrado com a inicial fica).</summary>
    public Func<HttpRequestMessage, System.Threading.CancellationToken, Task<HttpResponseMessage>>? RespostaDasImagens { get; set; }

    /// <summary>A consulta de estoque falsa: o teste escolhe o que ela devolve (<c>null</c> é offline, 403 ou 404).</summary>
    public EstoqueFalso Estoque { get; } = new();

    public ServidorFalso Servidor { get; } = new();

    public AgendadorFalso AgendadorDoCiclo { get; } = new();

    /// <summary>O servidor de pedidos falso (<c>POST /pedidos-venda</c>), já instalado no servidor simulado.</summary>
    public ServidorDePedidosFalso ServidorDePedidos { get; } = new();

    /// <summary>O alarme da próxima tentativa de envio (falso: só dispara quando o teste manda).</summary>
    public AlarmeFalso Alarme { get; } = new();

    /// <summary>O envio dos pedidos fechados: nasce em <see cref="Abrir"/>.</summary>
    public EnvioDePedidos Envio { get; private set; } = null!;

    /// <summary>O acompanhamento dos pedidos enviados: nasce em <see cref="Abrir"/>.</summary>
    public AcompanhamentoDePedidos Acompanhamento { get; private set; } = null!;

    /// <summary>O agendador do ciclo de 10 minutos do acompanhamento (falso: só dispara quando o teste manda).</summary>
    public AgendadorFalso AgendadorDoAcompanhamento { get; } = new();

    /// <summary>Os cadastros locais: nascem em <see cref="Abrir"/>.</summary>
    public CadastrosLocais Cadastros { get; private set; } = null!;

    /// <summary>Os pedidos locais: nascem em <see cref="Abrir"/>.</summary>
    public PedidosLocais Pedidos { get; private set; } = null!;

    public AgendadorFalso Agendador { get; } = new();

    /// <summary>O servidor de arquivos simulado do download da atualização (responde com <see cref="ConteudoDoInstalador"/>).</summary>
    public ManipuladorDeDownload Download { get; private set; } = null!;

    /// <summary>Troca a resposta do servidor de arquivos (por exemplo, um download que trava no meio); <c>null</c> devolve <see cref="ConteudoDoInstalador"/>.</summary>
    public Func<HttpRequestMessage, System.Threading.CancellationToken, Task<HttpResponseMessage>>? RespostaDoDownload { get; set; }

    /// <summary>Os bytes fictícios do instalador que o servidor de arquivos devolve.</summary>
    public byte[] ConteudoDoInstalador { get; } = AmbienteDeAtualizacao.ConteudoFicticio(400_000);

    /// <summary>O executor falso do instalador (registra o que foi aberto, sem abrir nada).</summary>
    public ExecutorFalso ExecutorDoInstalador { get; } = new();

    /// <summary>O agendador falso da verificação de 6 em 6 horas.</summary>
    public AgendadorFalso AgendadorDaAtualizacao { get; } = new();

    /// <summary>Faz o serviço de atualização enxergar um envio de pedidos em andamento (sem precisar de um ciclo real parado no meio).</summary>
    public bool EnvioForcadoEmAndamento { get; set; }

    /// <summary>O serviço de atualização: nasce em <see cref="Abrir"/>.</summary>
    public ServicoDeAtualizacao Atualizacao { get; private set; } = null!;

    /// <summary>A pasta onde o instalador é baixado.</summary>
    public string PastaDasAtualizacoes => Path.Combine(Nucleo.Pasta, BaixadorDoInstalador.NomeDaPasta);

    public NotificadorDeRedeFalso Rede { get; } = new();

    /// <summary>O monitor nasce em <see cref="Abrir"/>, como no app (cada abertura começa em "Desconhecido"), e não nas chamadas de preparo do teste.</summary>
    public MonitorDeConexao Monitor { get; private set; } = null!;

    public DialogosFalsos Dialogos { get; } = new();

    /// <summary>Abre a janela como o app faz: restaura a sessão gravada e monta o view model (a primeira chamada ao servidor fica por conta do teste).</summary>
    public JanelaPrincipal Abrir()
    {
        Nucleo.Sessao.Restaurar();
        Monitor = new MonitorDeConexao(Nucleo.Api, Agendador, Rede, Nucleo.Relogio);
        _imagens = new CacheDeImagensDoProduto(CdnDasFotos, CacheDeImagensDoProduto.PastaDoBanco(Nucleo.Banco.PastaDeDados), Nucleo.Relogio);
        Cadastros = new CadastrosLocais(Nucleo.Banco, Nucleo.Api, Nucleo.Sessao, Monitor, AgendadorDoCiclo, Nucleo.Relogio, _imagens, Estoque);
        Pedidos = new PedidosLocais(Nucleo.Banco, Cadastros.Catalogo, Cadastros.Precos, Nucleo.Relogio);
        Envio = new EnvioDePedidos(Pedidos, Nucleo.Api, Nucleo.Sessao, Monitor, Alarme, Cadastros);
        Acompanhamento = new AcompanhamentoDePedidos(Pedidos, Nucleo.Api, Nucleo.Sessao, Monitor, Envio, AgendadorDoAcompanhamento);
        Download = new ManipuladorDeDownload((requisicao, cancelamento) => RespostaDoDownload is { } resposta ? resposta(requisicao, cancelamento) : Task.FromResult(ManipuladorDeDownload.Arquivo(ConteudoDoInstalador)));
        _httpDoDownload = new HttpClient(Download, disposeHandler: false);
        Atualizacao = new ServicoDeAtualizacao(
            new ConsultaDeVersao(Nucleo.Api),
            new BaixadorDoInstalador(_httpDoDownload, PastaDasAtualizacoes),
            ExecutorDoInstalador,
            Nucleo.Sessao,
            AgendadorDaAtualizacao,
            () => EnvioForcadoEmAndamento || Envio.Agendamento.EmAndamento,
            "0.8.0");
        _viewModel = new JanelaPrincipalViewModel(Nucleo.Sessao, Monitor, Cadastros, Pedidos, Envio, Acompanhamento, Nucleo.Servidor, Atualizacao, Dialogos, ExecutorDeInterface.Executar);
        var janela = new JanelaPrincipal(_viewModel);
        janela.Show();
        Dispatcher.UIThread.RunJobs();

        return janela;
    }

    /// <summary>Espera o ciclo de envio em curso (se houver) terminar e deixa a interface assentar.</summary>
    public async Task AguardarEnvioAsync()
    {
        await Envio.Agendamento.AguardarCicloAsync();
        AuxiliarDeInterface.Assentar();
    }

    /// <summary>Espera o ciclo de acompanhamento em curso (se houver) terminar e deixa a interface assentar.</summary>
    public async Task AguardarAcompanhamentoAsync()
    {
        await Acompanhamento.Agendamento.AguardarCicloAsync();
        AuxiliarDeInterface.Assentar();
    }

    /// <summary>Espera o ciclo de sincronização em curso (se houver) terminar e deixa a interface assentar.</summary>
    public async Task AguardarCicloAsync()
    {
        await Cadastros.Agendamento.AguardarCicloAsync();
        AuxiliarDeInterface.Assentar();
    }

    /// <summary>
    /// Espera o estado final: nenhum ciclo em segundo plano (envio, acompanhamento e sincronização) em andamento. O fim de um ciclo dispara outro (o envio
    /// que termina chama o acompanhamento, que consulta o servidor e avisa o monitor de conexão), então esperar só um deles deixa o seguinte rodando e ele
    /// pode desfazer o que o teste acabou de registrar (a conexão volta sozinha). Repete até uma passada inteira sem encontrar nenhum em andamento.
    /// </summary>
    public async Task AguardarCiclosAsync()
    {
        do
        {
            await Envio.Agendamento.AguardarCicloAsync();
            await Acompanhamento.Agendamento.AguardarCicloAsync();
            await Cadastros.Agendamento.AguardarCicloAsync();
            AuxiliarDeInterface.Assentar();
        }
        while (Envio.Agendamento.EmAndamento || Acompanhamento.Agendamento.EmAndamento || Cadastros.Agendamento.EmAndamento);
    }

    public void Dispose()
    {
        // Primeiro as telas (param de ouvir os ciclos), depois os cadastros, o monitor e o banco: nada posta aviso para um banco já apagado.
        _viewModel?.Dispose();
        Atualizacao?.Dispose();
        _httpDoDownload?.Dispose();
        Acompanhamento?.Dispose();
        Envio?.Dispose();
        Cadastros?.Dispose();
        _imagens?.Dispose();
        Monitor?.Dispose();
        Nucleo.Dispose();
    }
}

/// <summary>A consulta de estoque do teste: devolve o que o teste combinar e registra os pedidos.</summary>
internal sealed class EstoqueFalso : IConsultaDeEstoque
{
    /// <summary>O estoque devolvido; <c>null</c> simula offline, 403, 404 ou erro.</summary>
    public decimal? Quantidade { get; set; }

    /// <summary>Os produtos consultados (id, empresa).</summary>
    public List<(long ProdutoId, long EmpresaId)> Consultas { get; } = [];

    public Task<decimal?> ConsultarAsync(long produtoId, long empresaId, System.Threading.CancellationToken cancelamento)
    {
        Consultas.Add((produtoId, empresaId));

        return Task.FromResult(Quantidade);
    }
}
