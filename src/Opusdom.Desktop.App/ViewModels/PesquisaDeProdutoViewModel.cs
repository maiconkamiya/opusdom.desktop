using System;
using System.Collections.Generic;
using System.Linq;

using Opusdom.Desktop.App.Pedidos;

namespace Opusdom.Desktop.App.ViewModels;

/// <summary>
/// O diálogo "Pesquisar produto": nome, SKU ou código de barras, com a unidade e o preço de tabela da empresa e da região do pedido. É o mesmo
/// componente visual da pesquisa de pessoa; só a busca e a linha da lista mudam.
/// </summary>
public sealed class PesquisaDeProdutoViewModel : PesquisaEmDialogoViewModel
{
    private readonly Func<string, IReadOnlyList<LinhaDoProdutoDaAba>> _buscar;

    /// <summary>Abre a pesquisa e dispara a primeira busca.</summary>
    /// <param name="buscar">A consulta: devolve os produtos ativos que casam com o texto, já com o preço (roda fora da thread de interface).</param>
    /// <param name="textoInicial">O que já vem digitado na caixa de busca.</param>
    /// <param name="atraso">O atraso entre a última tecla e a busca; <c>null</c> usa 250 ms.</param>
    public PesquisaDeProdutoViewModel(Func<string, IReadOnlyList<LinhaDoProdutoDaAba>> buscar, string? textoInicial = null, TimeSpan? atraso = null)
        : base("Pesquisar produto", "Buscar produto por nome, SKU ou código de barras", textoInicial, atraso)
    {
        ArgumentNullException.ThrowIfNull(buscar);

        _buscar = buscar;
        _ = BuscarAgora();
    }

    /// <summary>O produto escolhido (<c>null</c> se o diálogo foi cancelado).</summary>
    public LinhaDoProdutoDaAba? Escolhido => ResultadoBruto as LinhaDoProdutoDaAba;

    /// <inheritdoc />
    protected override string NenhumSemTexto => "Nenhum produto encontrado.";

    /// <inheritdoc />
    protected override IReadOnlyList<object> Buscar(string texto) => [.. _buscar(texto).Cast<object>()];
}
