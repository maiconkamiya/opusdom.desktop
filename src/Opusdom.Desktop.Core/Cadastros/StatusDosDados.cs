using System;
using System.Collections.Generic;
using System.Linq;

using Opusdom.Desktop.Core.Dados;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>O estado dos dados locais de uma entidade, para a tela.</summary>
/// <param name="Entidade">O nome da entidade.</param>
/// <param name="Nome">O nome para o usuário ("clientes", "tipos de cobrança").</param>
/// <param name="UltimaSincronizacaoEm">Quando foi conferida com o servidor pela última vez.</param>
/// <param name="Situacao">A situação.</param>
/// <param name="TotalLocal">Quantos itens ativos há no banco local.</param>
/// <param name="TotalServidor">Quantos o servidor informou na última conferência.</param>
/// <param name="Texto">"Atualizado há 5 min", "Sem sincronizar" ou "Divergente".</param>
public sealed record StatusDaEntidade(
    string Entidade,
    string Nome,
    DateTimeOffset? UltimaSincronizacaoEm,
    SituacaoDaEntidade Situacao,
    int TotalLocal,
    int? TotalServidor,
    string Texto);

/// <summary>O estado dos dados locais como um todo.</summary>
/// <param name="Entidades">O estado de cada entidade, na ordem do manifesto.</param>
/// <param name="UltimaSincronizacaoEm">A conferência mais antiga entre as entidades já sincronizadas; <c>null</c> se nenhuma foi.</param>
/// <param name="NuncaSincronizou">Nenhuma entidade foi sincronizada.</param>
/// <param name="PrimeiraCargaCompleta">Todas as entidades já foram sincronizadas ao menos uma vez.</param>
/// <param name="Divergentes">Os nomes (para o usuário) das entidades divergentes.</param>
/// <param name="Texto">O texto curto geral: "Atualizado há 5 min" ou "Sem sincronizar".</param>
public sealed record ResumoDosDados(
    IReadOnlyList<StatusDaEntidade> Entidades,
    DateTimeOffset? UltimaSincronizacaoEm,
    bool NuncaSincronizou,
    bool PrimeiraCargaCompleta,
    IReadOnlyList<string> Divergentes,
    string Texto)
{
    /// <summary>O estado de uma entidade.</summary>
    /// <param name="entidade">O nome da entidade.</param>
    /// <returns>O estado.</returns>
    public StatusDaEntidade De(string entidade) => Entidades.First(e => e.Entidade == entidade);
}

/// <summary>Lê do banco local a situação de cada entidade sincronizada e a traduz em texto para a tela.</summary>
public sealed class StatusDosDados
{
    private readonly RepositorioDeCadastros _repositorio;
    private readonly TimeProvider _relogio;

    /// <summary>Cria o leitor de status.</summary>
    /// <param name="banco">O banco local (já aberto).</param>
    /// <param name="relogio">O relógio (os testes injetam um).</param>
    public StatusDosDados(BancoLocal banco, TimeProvider? relogio = null)
    {
        ArgumentNullException.ThrowIfNull(banco);

        _repositorio = new RepositorioDeCadastros(banco);
        _relogio = relogio ?? TimeProvider.System;
    }

    /// <summary>A fonte de tempo, para quem precisa formatar horas no mesmo relógio.</summary>
    public TimeProvider Relogio => _relogio;

    /// <summary>"Atualizado agora", "Atualizado há 5 min", "Atualizado há 3 h", "Atualizado há 2 dias" ou, sem data, "Sem sincronizar".</summary>
    /// <param name="ultimaSincronizacao">Quando foi sincronizado, se foi.</param>
    /// <param name="agora">O instante atual.</param>
    /// <returns>O texto.</returns>
    public static string TextoDeAtualizacao(DateTimeOffset? ultimaSincronizacao, DateTimeOffset agora)
    {
        if (ultimaSincronizacao is not { } ultima)
        {
            return "Sem sincronizar";
        }

        var decorrido = agora - ultima;
        if (decorrido < TimeSpan.FromMinutes(1))
        {
            return "Atualizado agora";
        }

        if (decorrido < TimeSpan.FromHours(1))
        {
            return $"Atualizado há {(int)decorrido.TotalMinutes} min";
        }

        if (decorrido < TimeSpan.FromDays(1))
        {
            return $"Atualizado há {(int)decorrido.TotalHours} h";
        }

        var dias = (int)decorrido.TotalDays;

        return dias == 1 ? "Atualizado há 1 dia" : $"Atualizado há {dias} dias";
    }

    /// <summary>Lê o estado de todas as entidades.</summary>
    /// <returns>O resumo.</returns>
    public ResumoDosDados Resumo()
    {
        var agora = _relogio.GetUtcNow();
        var entidades = new List<StatusDaEntidade>();
        foreach (var estado in _repositorio.LerEstados())
        {
            var texto = estado.Situacao switch
            {
                SituacaoDaEntidade.Divergente => "Divergente",
                SituacaoDaEntidade.Nunca => "Sem sincronizar",
                _ => TextoDeAtualizacao(estado.UltimaSincronizacaoEm, agora),
            };

            entidades.Add(new StatusDaEntidade(
                estado.Entidade,
                Entidades.NomeAmigavel(estado.Entidade),
                estado.UltimaSincronizacaoEm,
                estado.Situacao,
                _repositorio.ContarAtivos(estado.Entidade),
                estado.TotalServidor,
                texto));
        }

        var sincronizadas = entidades.Where(e => e.Situacao != SituacaoDaEntidade.Nunca && e.UltimaSincronizacaoEm is not null).ToList();
        DateTimeOffset? ultima = sincronizadas.Count == 0 ? null : sincronizadas.Min(e => e.UltimaSincronizacaoEm!.Value);

        return new ResumoDosDados(
            entidades,
            ultima,
            sincronizadas.Count == 0,
            sincronizadas.Count == entidades.Count,
            [.. entidades.Where(e => e.Situacao == SituacaoDaEntidade.Divergente).Select(e => e.Nome)],
            TextoDeAtualizacao(ultima, agora));
    }
}
