using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Api;
using Opusdom.Desktop.Core.Pedidos;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>A resposta de <c>POST /clientes</c>: <c>{"data": {"id": ..., "nome": ...}}</c>. Só o que o app guarda.</summary>
internal sealed class RespostaDoCadastroDeCliente
{
    [JsonPropertyName("data")]
    public DadosDoClienteCadastrado? Data { get; set; }
}

/// <summary>O id e o nome do cliente que o servidor cadastrou.</summary>
internal sealed class DadosDoClienteCadastrado
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("nome")]
    public string? Nome { get; set; }
}

/// <summary>Como terminou o cadastro de um cliente no servidor, num ciclo.</summary>
public enum SituacaoDoEnvioDoCliente
{
    /// <summary>O servidor cadastrou o cliente.</summary>
    Cadastrado,

    /// <summary>O CPF/CNPJ já existia no servidor: os pedidos foram vinculados ao cadastro existente.</summary>
    Vinculado,

    /// <summary>O servidor recusou o cadastro (negócio): o cliente saiu da fila até ser corrigido.</summary>
    Recusado,

    /// <summary>Não foi possível agora (rede, servidor, limite): o cliente volta à fila.</summary>
    Adiado,
}

/// <summary>O que aconteceu com um cliente num ciclo de envio.</summary>
/// <param name="Uuid">O UUID do cadastro.</param>
/// <param name="IdLocal">O id local que o cliente tinha.</param>
/// <param name="Nome">O nome digitado.</param>
/// <param name="Situacao">Como terminou.</param>
/// <param name="Mensagem">O aviso do vínculo, a recusa ou o motivo do adiamento, em português.</param>
/// <param name="IdServidor">O id no servidor, quando cadastrou ou vinculou.</param>
public sealed record ResultadoDoClienteEnviado(Guid Uuid, long IdLocal, string Nome, SituacaoDoEnvioDoCliente Situacao, string? Mensagem = null, long? IdServidor = null);

/// <summary>O resultado de um ciclo de envio de clientes novos. Nunca lança exceção para a interface.</summary>
/// <param name="Desfecho">Como o ciclo terminou (os mesmos desfechos do envio de pedidos).</param>
/// <param name="Mensagem">Texto em português para a tela, quando o ciclo não concluiu limpo.</param>
/// <param name="Clientes">O que aconteceu com cada cliente tratado.</param>
public sealed record ResultadoDoEnvioDeClientes(DesfechoDoEnvio Desfecho, string? Mensagem, IReadOnlyList<ResultadoDoClienteEnviado> Clientes)
{
    /// <summary>A mensagem quando a conta não pode cadastrar clientes.</summary>
    public const string MensagemSemPermissao = "Sua conta não tem permissão para cadastrar clientes.";

    /// <summary>O ciclo concluiu.</summary>
    public bool Concluiu => Desfecho == DesfechoDoEnvio.Concluido;

    /// <summary>Quantos clientes o servidor cadastrou neste ciclo.</summary>
    public int Cadastrados => Clientes.Count(cliente => cliente.Situacao == SituacaoDoEnvioDoCliente.Cadastrado);

    /// <summary>Quantos clientes foram vinculados a um cadastro que já existia.</summary>
    public int Vinculados => Clientes.Count(cliente => cliente.Situacao == SituacaoDoEnvioDoCliente.Vinculado);

    /// <summary>Quantos clientes o servidor recusou neste ciclo.</summary>
    public int Recusados => Clientes.Count(cliente => cliente.Situacao == SituacaoDoEnvioDoCliente.Recusado);

    /// <summary>Um resultado sem clientes.</summary>
    /// <param name="desfecho">O desfecho.</param>
    /// <param name="mensagem">A mensagem, se houver.</param>
    /// <returns>O resultado.</returns>
    public static ResultadoDoEnvioDeClientes Sem(DesfechoDoEnvio desfecho, string? mensagem = null) => new(desfecho, mensagem, []);
}

/// <summary>
/// Cadastra no opusdom.app os clientes criados neste computador (A7), um por vez, do mais antigo para o mais novo, <b>antes</b> de qualquer pedido. Mesma
/// regra de ouro do pedido: o commit de "enviando" vem antes da chamada, o <c>Idempotency-Key</c> é o UUID do cadastro (nunca muda, então repetir a
/// chamada devolve o mesmo cliente sem duplicar) e só um 2xx faz o cliente virar "cadastrado".
/// <list type="bullet">
/// <item>201 ou 200: o servidor devolveu o id real; o id local vira o real em clientes, endereços e pedidos (<see cref="RepositorioDeClientesPendentes.Promover"/>) e a carga de clientes traz o cadastro como o servidor o guardou.</item>
/// <item>422 de CPF/CNPJ que já existe: não é recusa, é vínculo. O app acha o cadastro existente (no banco local, por <c>GET /clientes?busca=</c> ou depois de baixar o delta) e os pedidos passam a usá-lo. Sem achar, o cliente fica recusado com a orientação de escolher o existente.</item>
/// <item>Outro 422 ou 409 de negócio: recusado, com o campo e o texto. Os pedidos que dependem dele esperam na fila sem gastar tentativa.</item>
/// <item>401, 403, 429, rede, timeout e 5xx: as mesmas regras e esperas do <see cref="EnviadorDePedidos"/> (e a mesma pausa do 429).</item>
/// </list>
/// Só um ciclo roda por vez; o ciclo nunca lança exceção para a interface. O token, o corpo e a resposta do servidor nunca vão para log nem para mensagem de erro.
/// </summary>
public sealed class EnviadorDeClientes
{
    /// <summary>A permissão de que o servidor exige para cadastrar clientes.</summary>
    public const string PermissaoNecessaria = SincronizadorDeCadastros.PermissaoParaCadastrarCliente;

    private const string MensagemDeFalhaLocal = "Não foi possível acessar os clientes deste computador.";
    private const string TextoDoDocumentoRepetido = "Já existe um cadastro com este CPF/CNPJ";

    private readonly RepositorioDeClientesPendentes _clientes;
    private readonly CatalogoLocal _catalogo;
    private readonly SincronizadorDeCadastros _sincronizador;
    private readonly ClienteApi _api;
    private readonly ServicoDeSessao _sessao;
    private readonly TimeProvider _relogio;
    private readonly PausaDoServidor _pausa;
    private readonly SemaphoreSlim _umPorVez = new(1, 1);

    /// <summary>Cria o enviador.</summary>
    /// <param name="clientes">Os clientes cadastrados neste computador e a fila deles.</param>
    /// <param name="catalogo">A consulta dos cadastros locais (acha o cliente existente quando o CPF/CNPJ se repete).</param>
    /// <param name="sincronizador">O sincronizador (traz o cadastro depois de o servidor aceitar).</param>
    /// <param name="api">O cliente da API.</param>
    /// <param name="sessao">A sessão (permissão e vencimento).</param>
    /// <param name="relogio">O relógio (os testes injetam um).</param>
    /// <param name="pausa">A pausa do 429, compartilhada com o envio de pedidos; <c>null</c> cria uma própria.</param>
    public EnviadorDeClientes(
        RepositorioDeClientesPendentes clientes,
        CatalogoLocal catalogo,
        SincronizadorDeCadastros sincronizador,
        ClienteApi api,
        ServicoDeSessao sessao,
        TimeProvider? relogio = null,
        PausaDoServidor? pausa = null)
    {
        ArgumentNullException.ThrowIfNull(clientes);
        ArgumentNullException.ThrowIfNull(catalogo);
        ArgumentNullException.ThrowIfNull(sincronizador);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(sessao);

        _clientes = clientes;
        _catalogo = catalogo;
        _sincronizador = sincronizador;
        _api = api;
        _sessao = sessao;
        _relogio = relogio ?? TimeProvider.System;
        _pausa = pausa ?? new PausaDoServidor();
    }

    /// <summary>Volta para a fila os clientes que ficaram em "enviando" (o app caiu no meio de uma chamada), com o mesmo UUID e sem consumir tentativa.</summary>
    /// <returns>Quantos voltaram para a fila.</returns>
    public int RecolocarPresosNaFila()
    {
        if (!_umPorVez.Wait(0, CancellationToken.None))
        {
            return 0;
        }

        try
        {
            return _clientes.RecolocarPresosNaFila();
        }
        catch (Exception excecao) when (excecao is SqliteException or IOException)
        {
            return 0;
        }
        finally
        {
            _umPorVez.Release();
        }
    }

    /// <summary>Roda um ciclo: cadastra os clientes pendentes que já podem sair, um por vez, em ordem de criação.</summary>
    /// <param name="ignorarEspera"><c>true</c> ignora a espera de todos os clientes da fila ("Enviar agora"); a pausa pedida pelo servidor (429) continua valendo.</param>
    /// <param name="cancelamento">Cancelamento.</param>
    /// <returns>O resultado do ciclo. Nunca lança.</returns>
    public async Task<ResultadoDoEnvioDeClientes> EnviarPendentesAsync(bool ignorarEspera = false, CancellationToken cancelamento = default)
    {
        if (!_umPorVez.Wait(0, CancellationToken.None))
        {
            return ResultadoDoEnvioDeClientes.Sem(DesfechoDoEnvio.JaEmAndamento);
        }

        try
        {
            return await ExecutarAsync(ignorarEspera, cancelamento).ConfigureAwait(false);
        }
        finally
        {
            _umPorVez.Release();
        }
    }

    /// <inheritdoc />
    public override string ToString() => nameof(EnviadorDeClientes);

    private static ResultadoDoEnvioDeClientes Parcial(DesfechoDoEnvio desfecho, string? mensagem, List<ResultadoDoClienteEnviado> resultados) => new(desfecho, mensagem, resultados);

    /// <summary>"Campo: texto" para cada erro do servidor, sem dado além do que ele devolveu.</summary>
    private static string TextoDaRecusa(ErroDaApi erro)
    {
        var linhas = new List<string>();
        foreach (var (chave, mensagens) in erro.ErrosPorCampo)
        {
            var campo = CamposDoClienteNovo.DoServidor(chave);
            var rotulo = campo is null ? "Cliente" : CamposDoClienteNovo.Rotulo(campo);
            foreach (var mensagem in mensagens)
            {
                linhas.Add($"{rotulo}: {mensagem.Trim()}");
            }
        }

        return linhas.Count > 0 ? string.Join(" ", linhas) : erro.Mensagem;
    }

    private static bool EhDocumentoRepetido(ErroDaApi erro) =>
        erro.Status == 422
        && erro.ErrosPorCampo.TryGetValue("cpf_cnpj", out var mensagens)
        && mensagens.Any(mensagem => mensagem.Contains(TextoDoDocumentoRepetido, StringComparison.OrdinalIgnoreCase));

    private async Task<ResultadoDoEnvioDeClientes> ExecutarAsync(bool ignorarEspera, CancellationToken cancelamento)
    {
        var resultados = new List<ResultadoDoClienteEnviado>();
        try
        {
            var agora = _relogio.GetUtcNow();
            _clientes.LimparHistorico(agora);
            _clientes.RecolocarPresosNaFila();
            if (_clientes.ListarProntos(agora, ignorarEspera: true).Count == 0)
            {
                // Nada na fila: só acerta o endereço dos pedidos de um cliente que o servidor já cadastrou e cuja carga já chegou.
                _clientes.ReligarEnderecosDosPedidos();

                return Parcial(DesfechoDoEnvio.Concluido, null, resultados);
            }

            var sessao = _sessao.SessaoAtual;
            if (sessao is null)
            {
                return ResultadoDoEnvioDeClientes.Sem(DesfechoDoEnvio.SemSessao, "Entre na sua conta para cadastrar os clientes.");
            }

            if (sessao.Vencida)
            {
                return ResultadoDoEnvioDeClientes.Sem(DesfechoDoEnvio.SessaoVencida, ResultadoDoEnvio.MensagemSessaoVencida);
            }

            if (!sessao.Permissoes.Contains(PermissaoNecessaria, StringComparer.Ordinal))
            {
                return ResultadoDoEnvioDeClientes.Sem(DesfechoDoEnvio.SemPermissao, ResultadoDoEnvioDeClientes.MensagemSemPermissao);
            }

            if (_pausa.Vale(agora))
            {
                return ResultadoDoEnvioDeClientes.Sem(DesfechoDoEnvio.LimiteDeRequisicoes, "O servidor pediu para esperar um pouco. O envio recomeça sozinho.");
            }

            var tratados = new HashSet<Guid>();
            var falhasSeguidas = 0;
            while (true)
            {
                cancelamento.ThrowIfCancellationRequested();
                var prontos = _clientes.ListarProntos(_relogio.GetUtcNow(), ignorarEspera).Where(uuid => !tratados.Contains(uuid)).ToList();
                if (prontos.Count == 0)
                {
                    break;
                }

                foreach (var uuid in prontos)
                {
                    tratados.Add(uuid);
                    var passo = await EnviarUmAsync(uuid, resultados, cancelamento).ConfigureAwait(false);
                    falhasSeguidas = passo.FalhaDoServidor ? falhasSeguidas + 1 : passo.Continuou ? 0 : falhasSeguidas;
                    if (passo.Parar is { } desfecho)
                    {
                        return Parcial(desfecho, passo.Mensagem, resultados);
                    }

                    if (falhasSeguidas >= EnviadorDePedidos.LimiteDeFalhasSeguidas)
                    {
                        return Parcial(DesfechoDoEnvio.ServidorComProblema, "O servidor não conseguiu atender agora. O envio tenta de novo mais tarde.", resultados);
                    }
                }
            }

            return Parcial(DesfechoDoEnvio.Concluido, null, resultados);
        }
        catch (OperationCanceledException)
        {
            return Parcial(DesfechoDoEnvio.Cancelado, null, resultados);
        }
        catch (Exception excecao) when (excecao is SqliteException or IOException)
        {
            return Parcial(DesfechoDoEnvio.Erro, MensagemDeFalhaLocal, resultados);
        }
        catch (Exception)
        {
            // Fronteira com a interface: qualquer surpresa vira um ciclo com erro. Um cliente que ficou "enviando" volta à fila no começo do próximo ciclo.
            return Parcial(DesfechoDoEnvio.Erro, "Não foi possível cadastrar os clientes agora.", resultados);
        }
    }

    private async Task<PassoDoEnvioDeCliente> EnviarUmAsync(Guid uuid, List<ResultadoDoClienteEnviado> resultados, CancellationToken cancelamento)
    {
        var cliente = _clientes.Obter(uuid);
        if (cliente is null || cliente.Situacao != SituacaoDoClientePendente.Pendente)
        {
            // O vendedor corrigiu ou excluiu o cliente depois de a lista ser lida: não é mais desta rodada.
            return PassoDoEnvioDeCliente.Seguir;
        }

        var corpo = MontadorDoCorpoDoClienteNovo.Montar(cliente.Dados);

        // O commit de "enviando" vem ANTES da chamada: se o app cair daqui em diante, o cliente volta à fila com o mesmo UUID.
        if (!_clientes.MarcarEnviando(uuid))
        {
            return PassoDoEnvioDeCliente.Seguir;
        }

        ResultadoApi<RespostaDoCadastroDeCliente> resposta;
        try
        {
            resposta = await _api.PostarAsync<RespostaDoCadastroDeCliente>("/clientes", corpo, new OpcoesDaChamada { ChaveDeIdempotencia = TextoDoUuid(uuid) }, cancelamento).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _clientes.DevolverAFila(uuid, consumirTentativa: false, ultimoErro: null, proximaTentativaEm: null);

            throw;
        }

        return await TratarAsync(cliente, resposta, resultados, cancelamento).ConfigureAwait(false);
    }

    private async Task<PassoDoEnvioDeCliente> TratarAsync(ClientePendente cliente, ResultadoApi<RespostaDoCadastroDeCliente> resposta, List<ResultadoDoClienteEnviado> resultados, CancellationToken cancelamento)
    {
        var agora = _relogio.GetUtcNow();
        var uuid = cliente.Uuid;
        var nome = cliente.Dados.Nome ?? string.Empty;

        if (resposta.Sucesso)
        {
            var dados = resposta.Valor.Data;
            if (dados is null || dados.Id <= 0)
            {
                return Adiar(cliente, "Resposta inesperada do servidor (código 200).", resultados);
            }

            _clientes.Promover(uuid, dados.Id, vincular: false);
            resultados.Add(new ResultadoDoClienteEnviado(uuid, cliente.IdLocal, nome, SituacaoDoEnvioDoCliente.Cadastrado, null, dados.Id));
            await TrazerOsClientesDoServidorAsync(cancelamento).ConfigureAwait(false);

            return PassoDoEnvioDeCliente.Seguir;
        }

        if (resposta.FalhaDeConexao)
        {
            const string mensagem = "Sem conexão com o servidor.";
            Adiar(cliente, mensagem, resultados);

            return PassoDoEnvioDeCliente.ParadaPor(DesfechoDoEnvio.SemConexao, mensagem);
        }

        var erro = resposta.Erro!;
        switch (erro.Status)
        {
            case 401:
                _clientes.DevolverAFila(uuid, consumirTentativa: false, ultimoErro: null, proximaTentativaEm: null);

                return PassoDoEnvioDeCliente.ParadaPor(DesfechoDoEnvio.SessaoVencida, ResultadoDoEnvio.MensagemSessaoVencida);
            case 403:
                _clientes.DevolverAFila(uuid, consumirTentativa: false, ultimoErro: null, proximaTentativaEm: null);

                return PassoDoEnvioDeCliente.ParadaPor(DesfechoDoEnvio.SemPermissao, ResultadoDoEnvioDeClientes.MensagemSemPermissao);
            case 429:
                return Pausar(cliente, erro, agora, resultados);
            case 409 when string.Equals(erro.Codigo, "idempotency_in_progress", StringComparison.Ordinal):
            {
                // O servidor ainda processa a chamada anterior com esta chave: não é recusa nem falha, só esperar e repetir.
                var espera = erro.EsperarPor is { } sugerida && sugerida > EnviadorDePedidos.EsperaDoServidorOcupado ? sugerida : EnviadorDePedidos.EsperaDoServidorOcupado;
                _clientes.DevolverAFila(uuid, consumirTentativa: false, ultimoErro: "O servidor ainda está processando este cadastro.", proximaTentativaEm: agora + espera);
                resultados.Add(new ResultadoDoClienteEnviado(uuid, cliente.IdLocal, nome, SituacaoDoEnvioDoCliente.Adiado, "O servidor ainda está processando este cadastro."));

                return PassoDoEnvioDeCliente.Seguir;
            }

            case 422 when EhDocumentoRepetido(erro):
                return await VincularAoExistenteAsync(cliente, resultados, cancelamento).ConfigureAwait(false);
            case 409:
            case 422:
            {
                var motivo = TextoDaRecusa(erro);
                if (_clientes.GravarRecusado(uuid, motivo))
                {
                    resultados.Add(new ResultadoDoClienteEnviado(uuid, cliente.IdLocal, nome, SituacaoDoEnvioDoCliente.Recusado, motivo));
                }

                return PassoDoEnvioDeCliente.Seguir;
            }

            case >= 500:
                return Adiar(cliente, "O servidor não conseguiu atender agora.", resultados);
            default:
                return Adiar(cliente, $"Resposta inesperada do servidor (código {erro.Status.ToString(CultureInfo.InvariantCulture)}).", resultados);
        }
    }

    /// <summary>
    /// O servidor já tem um cliente com este CPF/CNPJ: acha-o (no banco local, por <c>GET /clientes?busca=</c> ou depois de baixar o delta de clientes),
    /// passa os pedidos para o id dele e descarta os dados digitados. Não achar de jeito nenhum (sem permissão de ver cliente, por exemplo) é recusa
    /// com a orientação de escolher o cliente existente.
    /// </summary>
    private async Task<PassoDoEnvioDeCliente> VincularAoExistenteAsync(ClientePendente cliente, List<ResultadoDoClienteEnviado> resultados, CancellationToken cancelamento)
    {
        var uuid = cliente.Uuid;
        var documento = cliente.Dados.DocumentoNormalizado;

        var existente = AcharNoBancoLocal(documento, cliente.IdLocal);
        if (existente is null)
        {
            var consulta = await ConsultarNoServidorAsync(documento, cancelamento).ConfigureAwait(false);
            if (consulta.Parar is not null)
            {
                return await DevolverPorFalhaDaConsultaAsync(cliente, consulta, resultados).ConfigureAwait(false);
            }

            existente = consulta.Achado;
        }

        var viaServidor = existente is { Local: false };
        if (existente is null)
        {
            await TrazerOsClientesDoServidorAsync(cancelamento).ConfigureAwait(false);
            existente = AcharNoBancoLocal(documento, cliente.IdLocal);
        }

        if (existente is null)
        {
            const string orientacao = "CPF/CNPJ: Já existe um cadastro com este CPF/CNPJ. Escolha o cliente existente na pesquisa do pedido.";
            if (_clientes.GravarRecusado(uuid, orientacao))
            {
                resultados.Add(new ResultadoDoClienteEnviado(uuid, cliente.IdLocal, cliente.Dados.Nome ?? string.Empty, SituacaoDoEnvioDoCliente.Recusado, orientacao));
            }

            return PassoDoEnvioDeCliente.Seguir;
        }

        var nomeDoExistente = string.IsNullOrWhiteSpace(existente.Nome) ? (cliente.Dados.Nome ?? "informado") : existente.Nome;
        var aviso = $"O cliente {nomeDoExistente} já estava cadastrado. Os pedidos foram vinculados a ele.";
        _clientes.Promover(uuid, existente.Id, vincular: true, aviso);
        resultados.Add(new ResultadoDoClienteEnviado(uuid, cliente.IdLocal, cliente.Dados.Nome ?? string.Empty, SituacaoDoEnvioDoCliente.Vinculado, aviso, existente.Id));
        if (viaServidor)
        {
            await TrazerOsClientesDoServidorAsync(cancelamento).ConfigureAwait(false);
        }
        else
        {
            _clientes.ReligarEnderecosDosPedidos();
        }

        return PassoDoEnvioDeCliente.Seguir;
    }

    private ClienteDoServidor? AcharNoBancoLocal(string documento, long idLocal)
    {
        var achado = _catalogo.ObterClientePorDocumento(documento, idLocal);

        return achado is { Id: > 0 } ? new ClienteDoServidor(achado.Id, achado.Nome, Local: true) : null;
    }

    private async Task<ConsultaDoCliente> ConsultarNoServidorAsync(string documento, CancellationToken cancelamento)
    {
        var resposta = await _api.ObterAsync<PaginaDoDelta>("/clientes?busca=" + Uri.EscapeDataString(documento), cancelamento: cancelamento).ConfigureAwait(false);
        if (resposta.Sucesso)
        {
            foreach (var item in resposta.Valor.Data ?? [])
            {
                var doItem = ItemJson.Texto(item, "cpf_cnpj") ?? ItemJson.Texto(item, "documento");
                if (!string.Equals(NormalizadorDeBusca.Documento(doItem), documento, StringComparison.Ordinal))
                {
                    continue;
                }

                try
                {
                    if (ItemJson.IdOuNulo(item, "id") is { } id and > 0)
                    {
                        return new ConsultaDoCliente(new ClienteDoServidor(id, ItemJson.Texto(item, "nome") ?? string.Empty, Local: false), null, null);
                    }
                }
                catch (RespostaInvalidaException)
                {
                    // Item ilegível: segue para o delta.
                }
            }

            return new ConsultaDoCliente(null, null, null);
        }

        if (resposta.FalhaDeConexao)
        {
            return new ConsultaDoCliente(null, DesfechoDoEnvio.SemConexao, "Sem conexão com o servidor.");
        }

        return resposta.Erro!.Status switch
        {
            401 => new ConsultaDoCliente(null, DesfechoDoEnvio.SessaoVencida, ResultadoDoEnvio.MensagemSessaoVencida),
            429 => new ConsultaDoCliente(null, DesfechoDoEnvio.LimiteDeRequisicoes, "O servidor pediu para esperar um pouco. O envio recomeça sozinho.", resposta.Erro),
            _ => new ConsultaDoCliente(null, null, null),
        };
    }

    private async Task<PassoDoEnvioDeCliente> DevolverPorFalhaDaConsultaAsync(ClientePendente cliente, ConsultaDoCliente consulta, List<ResultadoDoClienteEnviado> resultados)
    {
        switch (consulta.Parar)
        {
            case DesfechoDoEnvio.SessaoVencida:
                _clientes.DevolverAFila(cliente.Uuid, consumirTentativa: false, ultimoErro: null, proximaTentativaEm: null);

                return PassoDoEnvioDeCliente.ParadaPor(DesfechoDoEnvio.SessaoVencida, consulta.Mensagem!);
            case DesfechoDoEnvio.LimiteDeRequisicoes:
                return Pausar(cliente, consulta.Erro!, _relogio.GetUtcNow(), resultados);
            default:
                Adiar(cliente, consulta.Mensagem!, resultados);

                return await Task.FromResult(PassoDoEnvioDeCliente.ParadaPor(consulta.Parar!.Value, consulta.Mensagem!)).ConfigureAwait(false);
        }
    }

    /// <summary>A carga de clientes (delta) traz o cadastro como o servidor o guardou, inclusive o id do endereço; depois, os pedidos que usavam o endereço local passam para ele.</summary>
    private async Task TrazerOsClientesDoServidorAsync(CancellationToken cancelamento)
    {
        _ = await _sincronizador.SincronizarClientesAsync(cancelamento).ConfigureAwait(false);
        cancelamento.ThrowIfCancellationRequested();
        _clientes.ReligarEnderecosDosPedidos();
    }

    private PassoDoEnvioDeCliente Pausar(ClientePendente cliente, ErroDaApi erro, DateTimeOffset agora, List<ResultadoDoClienteEnviado> resultados)
    {
        var ate = agora + (erro.EsperarPor is { } espera && espera > TimeSpan.Zero ? espera : EnviadorDePedidos.Esperas[0]);
        _clientes.DevolverAFila(cliente.Uuid, consumirTentativa: false, ultimoErro: "O servidor pediu para esperar um pouco.", proximaTentativaEm: ate);
        _pausa.Pausar(ate);
        resultados.Add(new ResultadoDoClienteEnviado(cliente.Uuid, cliente.IdLocal, cliente.Dados.Nome ?? string.Empty, SituacaoDoEnvioDoCliente.Adiado, "O servidor pediu para esperar um pouco."));

        return PassoDoEnvioDeCliente.ParadaPor(DesfechoDoEnvio.LimiteDeRequisicoes, "O servidor pediu para esperar um pouco. O envio recomeça sozinho.");
    }

    /// <summary>Devolve o cliente à fila consumindo uma tentativa, com a espera crescente (30 s, 1, 2, 5 e 10 min).</summary>
    private PassoDoEnvioDeCliente Adiar(ClientePendente cliente, string motivo, List<ResultadoDoClienteEnviado> resultados)
    {
        var tentativas = _clientes.Tentativas(cliente.Uuid) + 1;
        var espera = EnviadorDePedidos.Esperas[Math.Min(tentativas, EnviadorDePedidos.Esperas.Count) - 1];
        _clientes.DevolverAFila(cliente.Uuid, consumirTentativa: true, ultimoErro: motivo, proximaTentativaEm: _relogio.GetUtcNow() + espera);
        resultados.Add(new ResultadoDoClienteEnviado(cliente.Uuid, cliente.IdLocal, cliente.Dados.Nome ?? string.Empty, SituacaoDoEnvioDoCliente.Adiado, motivo));

        return PassoDoEnvioDeCliente.Falha;
    }

    private static string TextoDoUuid(Guid uuid) => uuid.ToString("D", CultureInfo.InvariantCulture);

    private sealed record ClienteDoServidor(long Id, string Nome, bool Local);

    private sealed record ConsultaDoCliente(ClienteDoServidor? Achado, DesfechoDoEnvio? Parar, string? Mensagem, ErroDaApi? Erro = null);

    /// <summary>O que o ciclo faz depois de tratar um cliente.</summary>
    private readonly record struct PassoDoEnvioDeCliente(DesfechoDoEnvio? Parar, string? Mensagem, bool FalhaDoServidor, bool Continuou)
    {
        public static PassoDoEnvioDeCliente Seguir => new(null, null, false, true);

        public static PassoDoEnvioDeCliente Falha => new(null, null, true, false);

        public static PassoDoEnvioDeCliente ParadaPor(DesfechoDoEnvio desfecho, string mensagem) => new(desfecho, mensagem, false, false);
    }
}
