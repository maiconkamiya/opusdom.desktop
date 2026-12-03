using System;
using System.Collections.Generic;
using System.Linq;

using Opusdom.Desktop.Core.Cadastros;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>O que a validação concluiu: os problemas e, para cada item, o preço de tabela (com o mínimo) usado na conferência.</summary>
/// <param name="Problemas">Os problemas que impedem fechar (vazio = o pedido pode ser fechado).</param>
/// <param name="PrecosDosItens">Um preço por item, na ordem dos itens; <c>null</c> quando não há preço de tabela (ou faltam empresa e região).</param>
public sealed record ResultadoDaValidacao(IReadOnlyList<ProblemaDoPedido> Problemas, IReadOnlyList<PrecoDoItem?> PrecosDosItens)
{
    /// <summary>O pedido pode ser fechado.</summary>
    public bool EstaValido => Problemas.Count == 0;
}

/// <summary>
/// As regras do pedido que dá para conferir sem internet, as mesmas que o servidor aplica ao receber (<c>CriarPedidoVendaMobileRequest</c> e
/// <c>PedidoVendaIntegracaoService</c>), só para a experiência e para não montar um pedido que o servidor vai recusar. Quem decide é o servidor, que
/// revalida tudo no envio. <b>Fechar só passa sem problema</b>; salvar um rascunho nunca é bloqueado. O app não calcula imposto nem decide crédito e
/// estoque. Os cadastros inativos continuam no banco local (um pedido antigo pode apontar para eles), então a conferência os enxerga e os recusa.
/// </summary>
public sealed class ValidadorDoPedido
{
    /// <summary>Quantos itens um pedido aceita.</summary>
    public const int MaximoDeItens = 100;

    /// <summary>O maior valor de quantidade e de preço unitário.</summary>
    public const decimal MaximoDeQuantidadeEPreco = 99_999_999m;

    /// <summary>O maior valor de frete e de desconto.</summary>
    public const decimal MaximoDeFreteEDesconto = 9_999_999_999m;

    /// <summary>O tamanho máximo da observação.</summary>
    public const int MaximoDeCaracteresDaObservacao = 1000;

    /// <summary>O tamanho máximo da natureza da operação.</summary>
    public const int MaximoDeCaracteresDaNatureza = 255;

    /// <summary>O tamanho máximo da espécie dos volumes.</summary>
    public const int MaximoDeCaracteresDaEspecie = 60;

    /// <summary>O tamanho máximo das informações complementares da NF-e.</summary>
    public const int MaximoDeCaracteresDasInformacoesComplementares = 2000;

    /// <summary>O tamanho máximo da descrição de um item.</summary>
    public const int MaximoDeCaracteresDaDescricaoDoItem = 120;

    /// <summary>O maior peso (bruto ou líquido) aceito, em kg.</summary>
    public const decimal MaximoDePeso = 9_999_999_999m;

    /// <summary>As modalidades do frete que o pedido aceita (0 emitente, 1 destinatário, 2 terceiros, 3 e 4 transporte próprio, 9 sem transporte).</summary>
    public static IReadOnlyList<int> ModalidadesDeFrete { get; } = [0, 1, 2, 3, 4, 9];

    /// <summary>As presenças do comprador que o pedido aceita (1 presencial, 2 internet, 3 teleatendimento, 4 delivery, 5 fora do estabelecimento, 9 outros).</summary>
    public static IReadOnlyList<int> PresencasDoComprador { get; } = [1, 2, 3, 4, 5, 9];

    private readonly CatalogoLocal _catalogo;
    private readonly PrecoLocal _precos;
    private readonly TimeProvider _relogio;

    /// <summary>Cria o validador.</summary>
    /// <param name="catalogo">A consulta dos cadastros locais.</param>
    /// <param name="precos">O preço local (preço de tabela e preço mínimo).</param>
    /// <param name="relogio">O relógio (os testes injetam um); <c>null</c> usa o do sistema.</param>
    public ValidadorDoPedido(CatalogoLocal catalogo, PrecoLocal precos, TimeProvider? relogio = null)
    {
        ArgumentNullException.ThrowIfNull(catalogo);
        ArgumentNullException.ThrowIfNull(precos);

        _catalogo = catalogo;
        _precos = precos;
        _relogio = relogio ?? TimeProvider.System;
    }

    /// <summary>Confere o pedido.</summary>
    /// <param name="pedido">O pedido (rascunho ou não).</param>
    /// <returns>Os problemas, em ordem: cabeçalho, itens, rodapé. Vazio se o pedido pode ser fechado.</returns>
    public IReadOnlyList<ProblemaDoPedido> Validar(PedidoLocal pedido) => Analisar(pedido).Problemas;

    /// <summary>Confere o pedido e devolve também o preço de tabela de cada item.</summary>
    /// <param name="pedido">O pedido (rascunho ou não).</param>
    /// <returns>Os problemas e os preços.</returns>
    public ResultadoDaValidacao Analisar(PedidoLocal pedido)
    {
        ArgumentNullException.ThrowIfNull(pedido);

        var problemas = new List<ProblemaDoPedido>();
        var empresa = ConferirEmpresa(pedido, problemas);
        var cliente = ConferirCliente(pedido, problemas);
        var regiao = ConferirRegiao(pedido, problemas);
        ConferirCondicaoDePagamento(pedido, cliente, empresa, problemas);
        ConferirEndereco(pedido, cliente, problemas);
        ConferirRetirada(pedido, problemas);
        ConferirTransporte(pedido, problemas);
        ConferirFiscalEVolumes(pedido, cliente, problemas);
        ConferirDataPrevista(pedido, problemas);
        if (pedido.Observacao is { Length: > MaximoDeCaracteresDaObservacao })
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Observacao", $"A observação passa de {Formatacao.Inteiro(MaximoDeCaracteresDaObservacao)} caracteres."));
        }

        var precos = ConferirItens(pedido, empresa, regiao, problemas);
        ConferirFreteEDesconto(pedido, problemas);

        return new ResultadoDaValidacao(problemas, precos);
    }

    private EmpresaLocal? ConferirEmpresa(PedidoLocal pedido, List<ProblemaDoPedido> problemas)
    {
        if (pedido.EmpresaId is not { } empresaId)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Empresa", "Escolha a empresa."));

            return null;
        }

        var empresa = _catalogo.ListarEmpresas(incluirInativas: true).FirstOrDefault(candidata => candidata.Id == empresaId);
        if (empresa is null)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Empresa", "A empresa escolhida não está nos cadastros deste computador. Escolha outra."));

            return null;
        }

        if (!empresa.Ativo)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Empresa", "A empresa escolhida está inativa. Escolha outra."));

            return null;
        }

        return empresa;
    }

    private ClienteLocal? ConferirCliente(PedidoLocal pedido, List<ProblemaDoPedido> problemas)
    {
        if (pedido.ClienteId is not { } clienteId)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Cliente", "Escolha o cliente."));

            return null;
        }

        var cliente = _catalogo.ObterCliente(clienteId);
        if (cliente is null)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Cliente", "O cliente escolhido não está nos cadastros deste computador. Escolha outro."));

            return null;
        }

        if (!cliente.Ativo)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Cliente", "O cliente está inativo. Escolha outro cliente."));
        }

        return cliente;
    }

    private RegiaoLocal? ConferirRegiao(PedidoLocal pedido, List<ProblemaDoPedido> problemas)
    {
        if (pedido.RegiaoId is not { } regiaoId)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Regiao", "Escolha a região."));

            return null;
        }

        var regiao = _catalogo.ListarRegioes(incluirInativas: true).FirstOrDefault(candidata => candidata.Id == regiaoId);
        if (regiao is null)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Regiao", "A região escolhida não está nos cadastros deste computador. Escolha outra."));

            return null;
        }

        if (!regiao.Ativo)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Regiao", "A região escolhida está inativa. Escolha outra."));

            return null;
        }

        return regiao;
    }

    /// <summary>
    /// O tipo de cobrança e o plano valem os informados ou, na falta, os do cadastro do cliente (como o servidor faz). O tipo precisa valer para a empresa
    /// (lista de empresas vazia vale para todas) e o plano precisa estar vinculado ao tipo (lista de planos vazia aceita nenhum plano).
    /// </summary>
    private void ConferirCondicaoDePagamento(PedidoLocal pedido, ClienteLocal? cliente, EmpresaLocal? empresa, List<ProblemaDoPedido> problemas)
    {
        var tipos = _catalogo.ListarTiposDeCobranca(incluirInativos: true);
        var planos = _catalogo.ListarPlanos(incluirInativos: true);

        TipoDeCobrancaLocal? tipo = null;
        var tipoVeioDoCliente = false;
        if (pedido.TipoCobrancaId is { } tipoId)
        {
            tipo = tipos.FirstOrDefault(candidato => candidato.Id == tipoId);
            if (tipo is not { Ativo: true })
            {
                problemas.Add(new ProblemaDoPedido("Cabecalho.TipoCobranca", "O tipo de cobrança escolhido não está disponível. Escolha outro."));
                tipo = null;
            }
        }
        else if (cliente?.TipoCobrancaId is { } tipoDoCliente)
        {
            tipo = tipos.FirstOrDefault(candidato => candidato.Id == tipoDoCliente);
            tipoVeioDoCliente = true;
        }

        if (tipo is not null && empresa is not null && !tipo.PermiteEmpresa(empresa.Id))
        {
            problemas.Add(new ProblemaDoPedido(
                "Cabecalho.TipoCobranca",
                $"O tipo de cobrança \"{tipo.Nome}\" não vale para a empresa \"{empresa.Nome}\"."
                + (tipoVeioDoCliente ? " Esse tipo é o padrão do cliente: escolha outro tipo de cobrança." : " Escolha outro tipo.")));
            tipo = null;
        }

        PlanoDePagamentoLocal? plano = null;
        if (pedido.PlanoPagamentoId is { } planoId)
        {
            plano = planos.FirstOrDefault(candidato => candidato.Id == planoId);
            if (plano is not { Ativo: true })
            {
                problemas.Add(new ProblemaDoPedido("Cabecalho.PlanoPagamento", "O plano de pagamento escolhido não está disponível. Escolha outro."));
                plano = null;
            }
        }
        else if (cliente?.PlanoPagamentoId is { } planoDoCliente)
        {
            plano = planos.FirstOrDefault(candidato => candidato.Id == planoDoCliente);
        }

        if (tipo is not null && plano is not null && !tipo.PlanoIds.Contains(plano.Id))
        {
            problemas.Add(new ProblemaDoPedido(
                "Cabecalho.PlanoPagamento",
                $"O plano \"{plano.Nome}\" não está vinculado ao tipo de cobrança \"{tipo.Nome}\". Escolha um plano desse tipo."));
        }
    }

    private static void ConferirEndereco(PedidoLocal pedido, ClienteLocal? cliente, List<ProblemaDoPedido> problemas)
    {
        if (pedido.ClienteEnderecoId is { } enderecoId && cliente is not null && cliente.Enderecos.All(endereco => endereco.Id != enderecoId))
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Endereco", "O endereço escolhido não é deste cliente. Escolha outro."));
        }
    }

    /// <summary>A retirada em empresa e a entrega ao cliente não andam juntas; a empresa de retirada tem de estar nos cadastros e ativa.</summary>
    private void ConferirRetirada(PedidoLocal pedido, List<ProblemaDoPedido> problemas)
    {
        if (pedido.EnderecoRetiradaEmpresaId is not { } retiradaId)
        {
            return;
        }

        if (pedido.ClienteEnderecoId is not null)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Endereco", "Escolha a retirada em empresa ou a entrega ao cliente, não as duas."));
        }

        var empresa = _catalogo.ListarEmpresas(incluirInativas: true).FirstOrDefault(candidata => candidata.Id == retiradaId);
        if (empresa is null)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.EnderecoRetirada", "A empresa de retirada não está nos cadastros deste computador. Escolha outra."));
        }
        else if (!empresa.Ativo)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.EnderecoRetirada", "A empresa de retirada está inativa. Escolha outra."));
        }
    }

    private void ConferirTransporte(PedidoLocal pedido, List<ProblemaDoPedido> problemas)
    {
        if (pedido.TransportadoraId is { } transportadoraId)
        {
            var transportadora = _catalogo.ObterCliente(transportadoraId);
            if (transportadora is null)
            {
                problemas.Add(new ProblemaDoPedido("Cabecalho.Transportadora", "A transportadora escolhida não está nos cadastros deste computador. Escolha outra."));
            }
            else if (!transportadora.Ativo)
            {
                problemas.Add(new ProblemaDoPedido("Cabecalho.Transportadora", "A transportadora escolhida está inativa. Escolha outra."));
            }
            else if (!transportadora.Transportadora)
            {
                problemas.Add(new ProblemaDoPedido("Cabecalho.Transportadora", "O cadastro escolhido não é uma transportadora. Escolha outro."));
            }
        }

        if (pedido.FreteModalidade is { } modalidade && !ModalidadesDeFrete.Contains(modalidade))
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.FreteModalidade", "A modalidade do frete escolhida não existe. Escolha outra."));
        }

        if (pedido.IndicadorPresenca is { } presenca && !PresencasDoComprador.Contains(presenca))
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.IndicadorPresenca", "A presença do comprador escolhida não existe. Escolha outra."));
        }
    }

    private static void ConferirFiscalEVolumes(PedidoLocal pedido, ClienteLocal? cliente, List<ProblemaDoPedido> problemas)
    {
        if (pedido.NaturezaOperacao is { Length: > MaximoDeCaracteresDaNatureza })
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Natureza", $"A natureza da operação passa de {MaximoDeCaracteresDaNatureza} caracteres."));
        }

        if (pedido.Especie is { Length: > MaximoDeCaracteresDaEspecie })
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Especie", $"A espécie passa de {MaximoDeCaracteresDaEspecie} caracteres."));
        }

        if (pedido.Volume is < 0)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Volume", "O volume não pode ser negativo."));
        }

        ConferirPeso(pedido.PesoBruto, "Cabecalho.PesoBruto", "O peso bruto", problemas);
        ConferirPeso(pedido.PesoLiquido, "Cabecalho.PesoLiquido", "O peso líquido", problemas);

        if (pedido.InfoAdicionais is { Length: > MaximoDeCaracteresDasInformacoesComplementares })
        {
            problemas.Add(new ProblemaDoPedido(
                "Cabecalho.InfoAdicionais",
                $"As informações complementares passam de {Formatacao.Inteiro(MaximoDeCaracteresDasInformacoesComplementares)} caracteres."));
        }

        var documento = DocumentoDoConsumidor.Normalizar(pedido.CpfCnpjConsumidor);
        if (documento.Length == 0)
        {
            return;
        }

        if (cliente is { ConsumidorFinal: false })
        {
            problemas.Add(new ProblemaDoPedido(
                "Cabecalho.CpfCnpjConsumidor",
                "O CPF ou CNPJ do consumidor só vale quando o cliente é o consumidor final. Apague o campo ou escolha o consumidor final."));
        }
        else if (!DocumentoDoConsumidor.EhValido(documento))
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.CpfCnpjConsumidor", "O CPF ou CNPJ do consumidor não é válido. Confira os números."));
        }
    }

    private static void ConferirPeso(decimal? peso, string campo, string nome, List<ProblemaDoPedido> problemas)
    {
        if (peso is not { } valor)
        {
            return;
        }

        if (valor < 0m)
        {
            problemas.Add(new ProblemaDoPedido(campo, $"{nome} não pode ser negativo."));
        }
        else if (valor > MaximoDePeso)
        {
            problemas.Add(new ProblemaDoPedido(campo, $"{nome} passa do máximo de {Formatacao.Inteiro((long)MaximoDePeso)} kg."));
        }
        else if (TemMaisCasasQue(valor, 3))
        {
            problemas.Add(new ProblemaDoPedido(campo, $"{nome} aceita no máximo 3 casas decimais."));
        }
    }

    private void ConferirDataPrevista(PedidoLocal pedido, List<ProblemaDoPedido> problemas)
    {
        if (pedido.DataPrevista is { } data && data < Hoje())
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.DataPrevista", "A data prevista não pode ser anterior a hoje."));
        }
    }

    private DateOnly Hoje() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_relogio.GetUtcNow(), _relogio.LocalTimeZone).DateTime);

    private IReadOnlyList<PrecoDoItem?> ConferirItens(PedidoLocal pedido, EmpresaLocal? empresa, RegiaoLocal? regiao, List<ProblemaDoPedido> problemas)
    {
        var precos = new List<PrecoDoItem?>(pedido.Itens.Count);
        if (pedido.Itens.Count == 0)
        {
            problemas.Add(new ProblemaDoPedido("Itens", "Inclua pelo menos um item."));

            return precos;
        }

        if (pedido.Itens.Count > MaximoDeItens)
        {
            problemas.Add(new ProblemaDoPedido("Itens", $"O pedido aceita no máximo {MaximoDeItens} itens."));
        }

        var produtos = new Dictionary<long, ProdutoLocal?>();
        var tabela = new Dictionary<long, PrecoDoItem?>();
        for (var indice = 0; indice < pedido.Itens.Count; indice++)
        {
            var item = pedido.Itens[indice];
            var prefixo = $"Itens[{indice}].";

            if (!produtos.TryGetValue(item.ProdutoId, out var produto))
            {
                produto = _catalogo.ObterProduto(item.ProdutoId);
                produtos[item.ProdutoId] = produto;
            }

            if (produto is null)
            {
                problemas.Add(new ProblemaDoPedido(prefixo + "Produto", "O produto não está nos cadastros deste computador. Remova o item."));
            }
            else if (!produto.Ativo)
            {
                problemas.Add(new ProblemaDoPedido(prefixo + "Produto", $"O produto \"{produto.Nome}\" está inativo. Remova o item."));
            }

            ConferirDescricao(item, prefixo, problemas);
            ConferirQuantidadeEPreco(item, prefixo, problemas);

            PrecoDoItem? preco = null;
            if (empresa is not null && regiao is not null)
            {
                if (!tabela.TryGetValue(item.ProdutoId, out preco))
                {
                    preco = _precos.Calcular(empresa.Id, regiao.Id, item.ProdutoId);
                    tabela[item.ProdutoId] = preco;
                }

                if (preco is null)
                {
                    problemas.Add(new ProblemaDoPedido(prefixo + "Produto", "Sem preço cadastrado para esta empresa e região."));
                }
                else if (preco.Minimo is { } minimo && item.PrecoUnitario < minimo)
                {
                    problemas.Add(new ProblemaDoPedido(prefixo + "PrecoUnitario", $"Preço abaixo do mínimo de R$ {Formatacao.Moeda(minimo)}."));
                }
            }

            precos.Add(preco);
        }

        return precos;
    }

    private static void ConferirDescricao(ItemDoPedidoLocal item, string prefixo, List<ProblemaDoPedido> problemas)
    {
        if (item.DescricaoEditada is not { } descricao)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(descricao))
        {
            problemas.Add(new ProblemaDoPedido(prefixo + "Descricao", "A descrição do item não pode ficar vazia."));
        }
        else if (descricao.Trim().Length > MaximoDeCaracteresDaDescricaoDoItem)
        {
            problemas.Add(new ProblemaDoPedido(prefixo + "Descricao", $"A descrição do item passa de {MaximoDeCaracteresDaDescricaoDoItem} caracteres."));
        }
    }

    /// <summary>
    /// Confere só a quantidade, o preço unitário e o desconto de um item, com as mesmas regras e mensagens da validação do pedido inteiro (a linha de entrada
    /// de item usa antes de incluir). O preço mínimo da tabela fica de fora: ele aparece na linha depois de incluída, como sempre.
    /// </summary>
    /// <param name="item">O item.</param>
    /// <returns>Os problemas, com a propriedade em <see cref="ProblemaDoPedido.Campo"/> (<c>Quantidade</c>, <c>PrecoUnitario</c> ou <c>Desconto</c>); vazio se está tudo certo.</returns>
    public static IReadOnlyList<ProblemaDoPedido> ConferirQuantidadePrecoEDesconto(ItemDoPedidoLocal item)
    {
        ArgumentNullException.ThrowIfNull(item);

        var problemas = new List<ProblemaDoPedido>();
        ConferirQuantidadeEPreco(item, string.Empty, problemas);

        return problemas;
    }

    private static void ConferirQuantidadeEPreco(ItemDoPedidoLocal item, string prefixo, List<ProblemaDoPedido> problemas)
    {
        var quantidadeValida = false;
        if (item.Quantidade <= 0m)
        {
            problemas.Add(new ProblemaDoPedido(prefixo + "Quantidade", "A quantidade deve ser maior que zero."));
        }
        else if (item.Quantidade > MaximoDeQuantidadeEPreco)
        {
            problemas.Add(new ProblemaDoPedido(prefixo + "Quantidade", $"A quantidade passa do máximo de {Formatacao.Inteiro((long)MaximoDeQuantidadeEPreco)}."));
        }
        else if (TemMaisCasasQue(item.Quantidade, 4))
        {
            problemas.Add(new ProblemaDoPedido(prefixo + "Quantidade", "A quantidade aceita no máximo 4 casas decimais."));
        }
        else
        {
            quantidadeValida = true;
        }

        var precoValido = false;
        if (item.PrecoUnitario < 0m)
        {
            problemas.Add(new ProblemaDoPedido(prefixo + "PrecoUnitario", "O preço não pode ser negativo."));
        }
        else if (item.PrecoUnitario > MaximoDeQuantidadeEPreco)
        {
            problemas.Add(new ProblemaDoPedido(prefixo + "PrecoUnitario", $"O preço passa do máximo de R$ {Formatacao.Moeda(MaximoDeQuantidadeEPreco)}."));
        }
        else if (TemMaisCasasQue(item.PrecoUnitario, 4))
        {
            problemas.Add(new ProblemaDoPedido(prefixo + "PrecoUnitario", "O preço aceita no máximo 4 casas decimais."));
        }
        else
        {
            precoValido = true;
        }

        if (item.Desconto < 0m)
        {
            problemas.Add(new ProblemaDoPedido(prefixo + "Desconto", "O desconto não pode ser negativo."));
        }
        else if (item.Desconto > MaximoDeFreteEDesconto)
        {
            problemas.Add(new ProblemaDoPedido(prefixo + "Desconto", $"O desconto passa do máximo de R$ {Formatacao.Moeda(MaximoDeFreteEDesconto)}."));
        }
        else if (TemMaisCasasQue(item.Desconto, 2))
        {
            problemas.Add(new ProblemaDoPedido(prefixo + "Desconto", "O desconto aceita no máximo 2 casas decimais."));
        }
        else if (quantidadeValida && precoValido && item.Desconto > CalculoDoPedido.Arredondar(CalculoDoPedido.BrutoDoItem(item.Quantidade, item.PrecoUnitario)))
        {
            problemas.Add(new ProblemaDoPedido(prefixo + "Desconto", "O desconto não pode passar do valor do item."));
        }
    }

    private static void ConferirFreteEDesconto(PedidoLocal pedido, List<ProblemaDoPedido> problemas)
    {
        var freteValido = false;
        if (pedido.Frete < 0m)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Frete", "O frete não pode ser negativo."));
        }
        else if (pedido.Frete > MaximoDeFreteEDesconto)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Frete", $"O frete passa do máximo de R$ {Formatacao.Moeda(MaximoDeFreteEDesconto)}."));
        }
        else if (TemMaisCasasQue(pedido.Frete, 2))
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Frete", "O frete aceita no máximo 2 casas decimais."));
        }
        else
        {
            freteValido = true;
        }

        if (pedido.Desconto < 0m)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Desconto", "O desconto do pedido não pode ser negativo."));
        }
        else if (pedido.Desconto > MaximoDeFreteEDesconto)
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Desconto", $"O desconto do pedido passa do máximo de R$ {Formatacao.Moeda(MaximoDeFreteEDesconto)}."));
        }
        else if (TemMaisCasasQue(pedido.Desconto, 2))
        {
            problemas.Add(new ProblemaDoPedido("Cabecalho.Desconto", "O desconto do pedido aceita no máximo 2 casas decimais."));
        }
        else if (freteValido && pedido.Itens.Count <= MaximoDeItens && ItensComValoresConferiveis(pedido))
        {
            var limite = CalculoDoPedido.Arredondar(CalculoDoPedido.Subtotal(pedido.Itens) + pedido.Frete);
            if (pedido.Desconto > limite)
            {
                problemas.Add(new ProblemaDoPedido("Cabecalho.Desconto", $"O desconto do pedido (R$ {Formatacao.Moeda(pedido.Desconto)}) passa do valor dos itens mais o frete (R$ {Formatacao.Moeda(limite)})."));
            }
        }
    }

    /// <summary>Evita estourar o <see cref="decimal"/> na soma quando um item traz um valor absurdo (que já foi apontado como problema do item).</summary>
    private static bool ItensComValoresConferiveis(PedidoLocal pedido) =>
        pedido.Itens.All(item => item.Quantidade is >= 0m and <= MaximoDeQuantidadeEPreco && item.PrecoUnitario is >= 0m and <= MaximoDeQuantidadeEPreco
            && item.Desconto is >= 0m and <= MaximoDeFreteEDesconto);

    private static bool TemMaisCasasQue(decimal valor, int casas) => Math.Round(valor, casas, MidpointRounding.AwayFromZero) != valor;
}
