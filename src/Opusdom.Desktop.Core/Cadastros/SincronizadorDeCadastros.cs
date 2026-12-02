using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Api;
using Opusdom.Desktop.Core.Dados;
using Opusdom.Desktop.Core.Sessao;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>
/// Baixa e mantém os cadastros locais (manifesto, delta e reconciliação). Um ciclo:
/// <list type="number">
/// <item>lê o manifesto (<c>ultima_versao</c> e <c>total</c> por entidade);</item>
/// <item>por entidade, baixa o delta (<c>desde</c> = marca local menos 5 minutos) se a versão do servidor passou da marca <b>ou</b> o total difere da contagem local de ativos;</item>
/// <item>a nova marca é a <c>ultima_versao</c> lida <b>antes</b> de baixar e só é gravada depois que o delta inteiro foi aplicado;</item>
/// <item>terminado o delta, se a contagem local ainda difere do total, reconcilia: apaga o que sobra, baixa o que falta (<c>?ids=</c>, lotes de 200) e recontagem; se continuar divergente, marca a entidade como <see cref="SituacaoDaEntidade.Divergente"/> sem apagar nada mais.</item>
/// </list>
/// Só um ciclo roda por vez: um segundo pedido <b>não espera</b> e devolve <see cref="DesfechoDaSincronizacao.JaEmAndamento"/>.
/// O ciclo nunca lança exceção para a interface; devolve o <see cref="ResultadoDaSincronizacao"/>.
/// </summary>
public sealed class SincronizadorDeCadastros
{
    /// <summary>A permissão de que o servidor exige para entregar os cadastros.</summary>
    public const string PermissaoNecessaria = "tenant.pedidos-venda.gerenciar";

    /// <summary>A permissão de que o servidor exige para cadastrar cliente e ler os padrões do cliente novo.</summary>
    public const string PermissaoParaCadastrarCliente = "tenant.clientes.gerenciar";

    /// <summary>A sobreposição do delta: o <c>desde</c> começa este tempo antes da marca local (tolerância a transação lenta no servidor).</summary>
    public static readonly TimeSpan Sobreposicao = TimeSpan.FromMinutes(5);

    /// <summary>O tamanho da página pedida ao servidor.</summary>
    public const int TamanhoDaPagina = 500;

    /// <summary>Quantos ids vão em cada <c>?ids=</c> (o servidor aceita até 200).</summary>
    public const int TamanhoDoLoteDeIds = 200;

    private readonly ClienteApi _api;
    private readonly ServicoDeSessao _sessao;
    private readonly RepositorioDeCadastros _repositorio;
    private readonly TimeProvider _relogio;
    private readonly SemaphoreSlim _umPorVez = new(1, 1);

    /// <summary>Cria o sincronizador.</summary>
    /// <param name="banco">O banco local (já aberto).</param>
    /// <param name="api">O cliente da API.</param>
    /// <param name="sessao">A sessão (para a permissão e o vencimento).</param>
    /// <param name="relogio">O relógio (os testes injetam um).</param>
    public SincronizadorDeCadastros(BancoLocal banco, ClienteApi api, ServicoDeSessao sessao, TimeProvider? relogio = null)
    {
        ArgumentNullException.ThrowIfNull(banco);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(sessao);

        _api = api;
        _sessao = sessao;
        _repositorio = new RepositorioDeCadastros(banco);
        _relogio = relogio ?? TimeProvider.System;
    }

    /// <summary>Roda um ciclo completo.</summary>
    /// <param name="progresso">Recebe o andamento (a cada página); pode ser <c>null</c>.</param>
    /// <param name="cancelamento">Cancelamento.</param>
    /// <returns>O resultado do ciclo. Nunca lança.</returns>
    public async Task<ResultadoDaSincronizacao> SincronizarAsync(IProgress<ProgressoDaSincronizacao>? progresso = null, CancellationToken cancelamento = default)
    {
        if (!_umPorVez.Wait(0, CancellationToken.None))
        {
            return ResultadoDaSincronizacao.Sem(DesfechoDaSincronizacao.JaEmAndamento);
        }

        try
        {
            return await ExecutarAsync(progresso, cancelamento).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return ResultadoDaSincronizacao.Sem(DesfechoDaSincronizacao.Cancelada);
        }
        finally
        {
            _umPorVez.Release();
        }
    }

    /// <summary>
    /// Sincroniza só os clientes (manifesto, delta e reconciliação dessa entidade). É o que o envio do cliente novo roda logo depois de o servidor
    /// cadastrá-lo, para trazer o cadastro como o servidor o guardou (inclusive o id do endereço). Se um ciclo completo está em curso, espera ele terminar.
    /// </summary>
    /// <param name="cancelamento">Cancelamento.</param>
    /// <returns>O resultado. Nunca lança.</returns>
    public async Task<ResultadoDaSincronizacao> SincronizarClientesAsync(CancellationToken cancelamento = default)
    {
        try
        {
            await _umPorVez.WaitAsync(cancelamento).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return ResultadoDaSincronizacao.Sem(DesfechoDaSincronizacao.Cancelada);
        }

        try
        {
            return await ExecutarAsync(null, cancelamento, Entidades.Clientes).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return ResultadoDaSincronizacao.Sem(DesfechoDaSincronizacao.Cancelada);
        }
        finally
        {
            _umPorVez.Release();
        }
    }

    /// <inheritdoc />
    public override string ToString() => nameof(SincronizadorDeCadastros);

    private static string FormatarDesde(DateTimeOffset instante) =>
        instante.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);

    private static DateTimeOffset? LerData(string? texto) =>
        DateTimeOffset.TryParse(texto, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.RoundtripKind, out var data) ? data : null;

    private async Task<ResultadoDaSincronizacao> ExecutarAsync(IProgress<ProgressoDaSincronizacao>? progresso, CancellationToken cancelamento, string? apenas = null)
    {
        var sessao = _sessao.SessaoAtual;
        if (sessao is null)
        {
            return ResultadoDaSincronizacao.Sem(DesfechoDaSincronizacao.SemSessao, "Entre na sua conta para sincronizar.");
        }

        if (sessao.Vencida)
        {
            return ResultadoDaSincronizacao.Sem(DesfechoDaSincronizacao.SessaoVencida, ResultadoDaSincronizacao.MensagemSessaoVencida);
        }

        if (!sessao.Permissoes.Contains(PermissaoNecessaria, StringComparer.Ordinal))
        {
            return ResultadoDaSincronizacao.Sem(DesfechoDaSincronizacao.SemPermissao, ResultadoDaSincronizacao.MensagemSemPermissao);
        }

        var resultados = new List<ResultadoDaEntidade>();

        try
        {
            progresso?.Report(new ProgressoDaSincronizacao(string.Empty, FaseDaSincronizacao.Manifesto, 0, null));
            var manifesto = await _api.ObterAsync<RespostaDoManifesto>("/sincronizacao/manifesto", cancelamento: cancelamento).ConfigureAwait(false);
            var falha = TraduzirFalha(manifesto, resultados);
            if (falha is not null)
            {
                return falha;
            }

            var itens = (manifesto.Valor.Data ?? []).ToDictionary(item => item.Entidade, StringComparer.Ordinal);
            foreach (var entidade in Entidades.Todas)
            {
                if ((apenas is not null && !string.Equals(entidade, apenas, StringComparison.Ordinal)) || !itens.TryGetValue(entidade, out var itemDoManifesto))
                {
                    continue;
                }

                if (_sessao.SessaoAtual is null)
                {
                    return new ResultadoDaSincronizacao(DesfechoDaSincronizacao.Cancelada, null, resultados);
                }

                var resultado = await SincronizarEntidadeAsync(itemDoManifesto, progresso, cancelamento).ConfigureAwait(false);
                if (resultado.Falha is not null)
                {
                    return resultado.Falha with { Entidades = [.. resultados, .. resultado.Parcial is null ? [] : new[] { resultado.Parcial }] };
                }

                resultados.Add(resultado.Entidade!);
            }

            if (apenas is null)
            {
                await BuscarOsPadroesDoClienteNovoAsync(sessao, cancelamento).ConfigureAwait(false);
            }

            return new ResultadoDaSincronizacao(DesfechoDaSincronizacao.Concluida, null, resultados);
        }
        catch (OperationCanceledException)
        {
            return new ResultadoDaSincronizacao(DesfechoDaSincronizacao.Cancelada, null, resultados);
        }
        catch (Exception excecao) when (excecao is SqliteException or IOException or RespostaInvalidaException or JsonException or FormatException or OverflowException)
        {
            return new ResultadoDaSincronizacao(DesfechoDaSincronizacao.Erro, MensagemDeFalhaLocal(excecao), resultados);
        }
    }

    /// <summary>
    /// Busca <c>GET /clientes/padroes</c> (região, tipo de cobrança e plano que o cliente novo já traz) e grava. É o último passo do ciclo e nunca o derruba:
    /// sem a permissão de cadastrar cliente, com falha de rede, erro do servidor ou resposta que não se entende, o que estava gravado continua valendo.
    /// </summary>
    private async Task BuscarOsPadroesDoClienteNovoAsync(Sessao.Sessao sessao, CancellationToken cancelamento)
    {
        if (!sessao.Permissoes.Contains(PermissaoParaCadastrarCliente, StringComparer.Ordinal))
        {
            return;
        }

        var resposta = await _api.ObterAsync<JsonElement>("/clientes/padroes", cancelamento: cancelamento).ConfigureAwait(false);
        if (!resposta.Sucesso)
        {
            return;
        }

        try
        {
            var raiz = resposta.Valor;
            if (raiz.ValueKind == JsonValueKind.Object && raiz.TryGetProperty("data", out var dentro) && dentro.ValueKind == JsonValueKind.Object)
            {
                raiz = dentro;
            }

            if (raiz.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            var padroes = new PadroesDoClienteNovo(ItemJson.IdOuNulo(raiz, "regiao_id"), ItemJson.IdOuNulo(raiz, "tipo_cobranca_id"), ItemJson.IdOuNulo(raiz, "plano_pagamento_id"));
            _repositorio.GravarPadroes(padroes, _relogio.GetUtcNow());
        }
        catch (Exception excecao) when (excecao is RespostaInvalidaException or SqliteException or IOException)
        {
            // Padrão é só conforto do formulário: o que já estava gravado fica.
        }
    }

    private static string MensagemDeFalhaLocal(Exception excecao) => excecao is SqliteException or IOException
        ? "Não foi possível gravar os cadastros neste computador."
        : "O servidor devolveu dados que o aplicativo não entendeu.";

    /// <summary>Traduz uma chamada que não teve sucesso em resultado de ciclo; <c>null</c> se teve sucesso.</summary>
    private static ResultadoDaSincronizacao? TraduzirFalha<T>(ResultadoApi<T> resposta, IReadOnlyList<ResultadoDaEntidade> resultados)
    {
        if (resposta.Sucesso)
        {
            return null;
        }

        if (resposta.FalhaDeConexao)
        {
            return new ResultadoDaSincronizacao(DesfechoDaSincronizacao.SemConexao, "Sem conexão com o servidor.", resultados);
        }

        var erro = resposta.Erro!;

        return erro.Status switch
        {
            401 => new ResultadoDaSincronizacao(DesfechoDaSincronizacao.SessaoVencida, ResultadoDaSincronizacao.MensagemSessaoVencida, resultados),
            403 => new ResultadoDaSincronizacao(DesfechoDaSincronizacao.SemPermissao, ResultadoDaSincronizacao.MensagemSemPermissao, resultados),
            _ => new ResultadoDaSincronizacao(DesfechoDaSincronizacao.Erro, erro.Mensagem, resultados),
        };
    }

    private async Task<ResultadoDaEntidadeOuFalha> SincronizarEntidadeAsync(ItemDoManifesto manifesto, IProgress<ProgressoDaSincronizacao>? progresso, CancellationToken cancelamento)
    {
        var entidade = manifesto.Entidade;
        var estado = _repositorio.LerEstado(entidade);
        var versaoDoServidor = LerData(manifesto.UltimaVersao);
        var marca = LerData(estado.MarcaLocal);
        var contagemLocal = _repositorio.ContarAtivos(entidade);

        var versaoAvancou = versaoDoServidor is { } versao && (marca is null || versao > marca);
        var contagemDiferente = manifesto.Total != contagemLocal;
        if (!versaoAvancou && !contagemDiferente)
        {
            _repositorio.GravarEstado(estado with
            {
                UltimaSincronizacaoEm = _relogio.GetUtcNow(),
                TotalServidor = manifesto.Total,
                Situacao = SituacaoDaEntidade.Ok,
            });

            return ResultadoDaEntidadeOuFalha.De(new ResultadoDaEntidade(entidade, 0, 0, SituacaoDaEntidade.Ok));
        }

        var baixados = 0;
        var desde = marca is { } m ? FormatarDesde(m - Sobreposicao) : null;
        int? totalParaProgresso = desde is null ? manifesto.Total : null;
        string? cursor = null;
        var cursoresVistos = new HashSet<string>(StringComparer.Ordinal);

        do
        {
            cancelamento.ThrowIfCancellationRequested();
            var consulta = $"?limite={TamanhoDaPagina}";
            if (desde is not null)
            {
                consulta += "&desde=" + Uri.EscapeDataString(desde);
            }

            if (cursor is not null)
            {
                consulta += "&cursor=" + Uri.EscapeDataString(cursor);
            }

            var pagina = await _api.ObterAsync<PaginaDoDelta>($"/sincronizacao/{entidade}{consulta}", cancelamento: cancelamento).ConfigureAwait(false);
            var falha = TraduzirFalha(pagina, []);
            if (falha is not null)
            {
                return ResultadoDaEntidadeOuFalha.DeFalha(falha, new ResultadoDaEntidade(entidade, baixados, 0, estado.Situacao, falha.Mensagem));
            }

            if (_sessao.SessaoAtual is null)
            {
                throw new OperationCanceledException();
            }

            var dados = pagina.Valor.Data ?? [];
            _repositorio.GravarPagina(entidade, dados);
            baixados += dados.Count;
            progresso?.Report(new ProgressoDaSincronizacao(entidade, FaseDaSincronizacao.Baixando, baixados, totalParaProgresso));

            cursor = pagina.Valor.Meta?.ProximoCursor;
            if (cursor is not null && !cursoresVistos.Add(cursor))
            {
                throw new RespostaInvalidaException("O servidor repetiu o cursor da página.");
            }
        }
        while (cursor is not null);

        var removidos = 0;
        var idsDoServidor = -1;
        var reconciliou = false;
        if (_repositorio.ContarAtivos(entidade) != manifesto.Total)
        {
            progresso?.Report(new ProgressoDaSincronizacao(entidade, FaseDaSincronizacao.Reconciliando, baixados, null));
            var reconciliacao = await ReconciliarAsync(entidade, cancelamento).ConfigureAwait(false);
            if (reconciliacao.Falha is not null)
            {
                return ResultadoDaEntidadeOuFalha.DeFalha(
                    reconciliacao.Falha,
                    new ResultadoDaEntidade(entidade, baixados + reconciliacao.Baixados, reconciliacao.Removidos, estado.Situacao, reconciliacao.Falha.Mensagem));
            }

            baixados += reconciliacao.Baixados;
            removidos = reconciliacao.Removidos;
            idsDoServidor = reconciliacao.IdsDoServidor;
            reconciliou = reconciliacao.Executada;
        }

        // O delta inteiro foi aplicado: a marca avança para a versão lida antes de baixar. Depois da reconciliação, a contagem confere com o total do
        // manifesto ou, se o servidor mudou no meio do ciclo, com a lista de ids que ele acabou de dar.
        var contagemFinal = _repositorio.ContarAtivos(entidade);
        var consistente = contagemFinal == manifesto.Total || (reconciliou && idsDoServidor >= 0 && contagemFinal == idsDoServidor);
        var situacao = consistente ? SituacaoDaEntidade.Ok : SituacaoDaEntidade.Divergente;
        _repositorio.GravarEstado(new EstadoDaEntidade(entidade, manifesto.UltimaVersao ?? estado.MarcaLocal, _relogio.GetUtcNow(), manifesto.Total, situacao));

        return ResultadoDaEntidadeOuFalha.De(new ResultadoDaEntidade(entidade, baixados, removidos, situacao));
    }

    private async Task<ResultadoDaReconciliacao> ReconciliarAsync(string entidade, CancellationToken cancelamento)
    {
        var resposta = await _api.ObterAsync<RespostaDeIds>($"/sincronizacao/{entidade}/ids", cancelamento: cancelamento).ConfigureAwait(false);
        if (!resposta.Sucesso && resposta.Erro is { Status: 422 })
        {
            // "escopo_grande_demais": o servidor não entrega a lista; não há como reconciliar, a entidade fica divergente e nada é apagado.
            return new ResultadoDaReconciliacao(null, 0, 0, -1, Executada: false);
        }

        var falha = TraduzirFalha(resposta, []);
        if (falha is not null)
        {
            return new ResultadoDaReconciliacao(falha, 0, 0, -1, Executada: false);
        }

        var idsDoServidor = new HashSet<long>(resposta.Valor.Data ?? []);
        var locais = _repositorio.IdsAtivos(entidade);
        var sobram = locais.Where(id => !idsDoServidor.Contains(id)).ToList();
        var faltam = idsDoServidor.Where(id => !locais.Contains(id)).Order().ToList();

        var removidos = _repositorio.Remover(entidade, sobram);

        var baixados = 0;
        foreach (var lote in faltam.Chunk(TamanhoDoLoteDeIds))
        {
            cancelamento.ThrowIfCancellationRequested();
            var lista = string.Join(',', lote.Select(id => id.ToString(CultureInfo.InvariantCulture)));
            var pagina = await _api.ObterAsync<PaginaDoDelta>($"/sincronizacao/{entidade}?ids={lista}", cancelamento: cancelamento).ConfigureAwait(false);
            var falhaDoLote = TraduzirFalha(pagina, []);
            if (falhaDoLote is not null)
            {
                return new ResultadoDaReconciliacao(falhaDoLote, baixados, removidos, idsDoServidor.Count, Executada: true);
            }

            var dados = pagina.Valor.Data ?? [];
            _repositorio.GravarPagina(entidade, dados);
            baixados += dados.Count;
        }

        return new ResultadoDaReconciliacao(null, baixados, removidos, idsDoServidor.Count, Executada: true);
    }

    private sealed record ResultadoDaReconciliacao(ResultadoDaSincronizacao? Falha, int Baixados, int Removidos, int IdsDoServidor, bool Executada);

    private sealed record ResultadoDaEntidadeOuFalha(ResultadoDaEntidade? Entidade, ResultadoDaSincronizacao? Falha, ResultadoDaEntidade? Parcial)
    {
        public static ResultadoDaEntidadeOuFalha De(ResultadoDaEntidade entidade) => new(entidade, null, null);

        public static ResultadoDaEntidadeOuFalha DeFalha(ResultadoDaSincronizacao falha, ResultadoDaEntidade parcial) => new(null, falha, parcial);
    }
}
