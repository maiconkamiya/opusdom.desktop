using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Cadastros;

namespace Opusdom.Desktop.App.ViewModels;

/// <summary>Quem o diálogo de pesquisa de pessoa procura.</summary>
public enum ModoDePesquisaDePessoa
{
    /// <summary>Qualquer cadastro ativo (o cliente do pedido).</summary>
    Cliente,

    /// <summary>Só os cadastros marcados como transportadora.</summary>
    Transportadora,

    /// <summary>Só os cadastros marcados como fornecedor.</summary>
    Fornecedor,
}

/// <summary>
/// O diálogo "Pesquisar cliente", "Pesquisar transportadora" ou "Pesquisar fornecedor": o mesmo diálogo para os três, que só trocam o título, os
/// textos e o filtro da busca. Só cadastros ativos. No modo Cliente oferece "Cadastrar cliente" (o formulário da 0.8.0, inclusive offline) e o cliente
/// recém-cadastrado volta já escolhido.
/// </summary>
public sealed class PesquisaDePessoaViewModel : PesquisaEmDialogoViewModel
{
    private readonly CatalogoLocal _catalogo;
    private readonly Func<string, Task<long?>>? _cadastrar;
    private readonly Func<bool>? _podeCadastrar;
    private readonly Func<long, long>? _idAposOCadastro;

    /// <summary>Abre a pesquisa e dispara a primeira busca.</summary>
    /// <param name="catalogo">Os cadastros locais.</param>
    /// <param name="modo">Quem procurar.</param>
    /// <param name="textoInicial">O que já vem digitado na caixa de busca.</param>
    /// <param name="atraso">O atraso entre a última tecla e a busca; <c>null</c> usa 250 ms.</param>
    /// <param name="cadastrar">Abre o formulário de cadastro com o texto digitado e devolve o id do cliente gravado (<c>null</c> se cancelou); só vale no modo Cliente.</param>
    /// <param name="podeCadastrar">Diz se o usuário pode cadastrar (a permissão muda com o <c>/me</c>, então é lida na hora); <c>null</c> deixa cadastrar.</param>
    /// <param name="idAposOCadastro">Com conexão o servidor pode aceitar o cliente novo antes de o diálogo lê-lo; converte o id local no que o catálogo tem agora. <c>null</c> usa o id como veio.</param>
    public PesquisaDePessoaViewModel(
        CatalogoLocal catalogo,
        ModoDePesquisaDePessoa modo,
        string? textoInicial = null,
        TimeSpan? atraso = null,
        Func<string, Task<long?>>? cadastrar = null,
        Func<bool>? podeCadastrar = null,
        Func<long, long>? idAposOCadastro = null)
        : base(TituloDoModo(modo), TextoDoCampoDoModo(modo), textoInicial, atraso)
    {
        ArgumentNullException.ThrowIfNull(catalogo);

        _catalogo = catalogo;
        Modo = modo;
        _cadastrar = modo == ModoDePesquisaDePessoa.Cliente ? cadastrar : null;
        _podeCadastrar = podeCadastrar;
        _idAposOCadastro = idAposOCadastro;
        _ = BuscarAgora();
    }

    /// <summary>Quem o diálogo procura.</summary>
    public ModoDePesquisaDePessoa Modo { get; }

    /// <summary>O cadastro escolhido (<c>null</c> se o diálogo foi cancelado).</summary>
    public ItemDeCliente? Escolhido => ResultadoBruto as ItemDeCliente;

    /// <inheritdoc />
    public override bool PodeCadastrar => _cadastrar is not null && (_podeCadastrar?.Invoke() ?? true);

    /// <inheritdoc />
    protected override string NenhumSemTexto => "Nenhum cadastro encontrado.";

    /// <inheritdoc />
    public override async Task CadastrarAsync()
    {
        if (_cadastrar is null || !PodeCadastrar)
        {
            return;
        }

        var id = await _cadastrar(Texto.Trim());
        if (id is not { } idDoCliente)
        {
            return;
        }

        try
        {
            if ((_catalogo.ObterCliente(idDoCliente) ?? (_idAposOCadastro is null ? null : _catalogo.ObterCliente(_idAposOCadastro(idDoCliente)))) is { } cliente)
            {
                var resumo = new ClienteResumo(cliente.Id, cliente.Nome, cliente.NomeFantasia, cliente.Documento, cliente.Enderecos.FirstOrDefault()?.Cidade, cliente.Ativo);
                Concluir(ItemDeCliente.De(resumo));
            }
        }
        catch (SqliteException)
        {
            MensagemDeErro = "Não foi possível ler os cadastros deste computador.";
        }
    }

    /// <summary>
    /// A consulta do diálogo, em uma função só: o campo "ID do cliente" do pedido a usa para saber se o texto digitado acha exatamente um cadastro, e o
    /// "um resultado" dele é, por construção, o mesmo que o diálogo mostraria para esse texto. Só cadastros ativos, no máximo
    /// <see cref="PesquisaEmDialogoViewModel.LimiteDeResultados"/> linhas.
    /// </summary>
    /// <param name="catalogo">Os cadastros locais.</param>
    /// <param name="modo">Quem procurar.</param>
    /// <param name="texto">O texto digitado.</param>
    /// <returns>As linhas da lista, na ordem do diálogo.</returns>
    public static IReadOnlyList<ItemDeCliente> Consultar(CatalogoLocal catalogo, ModoDePesquisaDePessoa modo, string texto)
    {
        ArgumentNullException.ThrowIfNull(catalogo);

        return
        [
            .. catalogo.BuscarClientes(
                    texto,
                    null,
                    LimiteDeResultados,
                    apenasTransportadoras: modo == ModoDePesquisaDePessoa.Transportadora,
                    apenasFornecedores: modo == ModoDePesquisaDePessoa.Fornecedor)
                .Select(ItemDeCliente.De),
        ];
    }

    /// <inheritdoc />
    protected override IReadOnlyList<object> Buscar(string texto) => [.. Consultar(_catalogo, Modo, texto)];

    private static string TituloDoModo(ModoDePesquisaDePessoa modo) => modo switch
    {
        ModoDePesquisaDePessoa.Transportadora => "Pesquisar transportadora",
        ModoDePesquisaDePessoa.Fornecedor => "Pesquisar fornecedor",
        _ => "Pesquisar cliente",
    };

    private static string TextoDoCampoDoModo(ModoDePesquisaDePessoa modo) => modo switch
    {
        ModoDePesquisaDePessoa.Transportadora => "Buscar transportadora por nome, documento ou código",
        ModoDePesquisaDePessoa.Fornecedor => "Buscar fornecedor por nome, documento ou código",
        _ => "Buscar cliente por nome, documento ou código",
    };
}
