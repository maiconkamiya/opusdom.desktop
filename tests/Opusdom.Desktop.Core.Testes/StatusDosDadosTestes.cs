using System;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class StatusDosDadosTestes
{
    private static readonly DateTimeOffset Agora = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, "Atualizado agora")]
    [InlineData(59, "Atualizado agora")]
    [InlineData(60, "Atualizado há 1 min")]
    [InlineData(5 * 60, "Atualizado há 5 min")]
    [InlineData(59 * 60, "Atualizado há 59 min")]
    [InlineData(3 * 3600, "Atualizado há 3 h")]
    [InlineData(23 * 3600, "Atualizado há 23 h")]
    [InlineData(24 * 3600, "Atualizado há 1 dia")]
    [InlineData(3 * 24 * 3600, "Atualizado há 3 dias")]
    [InlineData(-30, "Atualizado agora")]
    public void Texto_de_atualizacao_conta_o_tempo_desde_a_ultima_sincronizacao(int segundosAtras, string esperado)
    {
        Assert.Equal(esperado, StatusDosDados.TextoDeAtualizacao(Agora.AddSeconds(-segundosAtras), Agora));
    }

    [Fact]
    public void Sem_data_o_texto_e_sem_sincronizar()
    {
        Assert.Equal("Sem sincronizar", StatusDosDados.TextoDeAtualizacao(null, Agora));
    }

    [Fact]
    public async Task Antes_da_primeira_carga_tudo_e_nunca_e_sem_sincronizar()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();

        var resumo = ambiente.Status.Resumo();

        Assert.True(resumo.NuncaSincronizou);
        Assert.False(resumo.PrimeiraCargaCompleta);
        Assert.Null(resumo.UltimaSincronizacaoEm);
        Assert.Equal("Sem sincronizar", resumo.Texto);
        Assert.Equal(7, resumo.Entidades.Count);
        Assert.All(resumo.Entidades, e => Assert.Equal(SituacaoDaEntidade.Nunca, e.Situacao));
        Assert.Equal("Sem sincronizar", resumo.De(Entidades.Clientes).Texto);
    }

    [Fact]
    public async Task Depois_da_carga_o_resumo_traz_totais_e_o_tempo_desde_a_conferencia_mais_antiga()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();
        ambiente.Nucleo.Relogio.Avancar(TimeSpan.FromMinutes(5));

        var resumo = ambiente.Status.Resumo();

        Assert.False(resumo.NuncaSincronizou);
        Assert.True(resumo.PrimeiraCargaCompleta);
        Assert.Equal("Atualizado há 5 min", resumo.Texto);
        Assert.Equal(5, resumo.De(Entidades.Clientes).TotalLocal);
        Assert.Equal(5, resumo.De(Entidades.Clientes).TotalServidor);
        Assert.Equal("clientes", resumo.De(Entidades.Clientes).Nome);
        Assert.Equal("tipos de cobrança", resumo.De(Entidades.TiposCobranca).Nome);
        Assert.Empty(resumo.Divergentes);
    }
}
