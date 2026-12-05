using Opusdom.Desktop.Core.Cadastros;

namespace Opusdom.Desktop.App.Pedidos;

/// <summary>
/// O que a foto e a janela de informações do produto precisam (A17): o cadastro local (o endereço da foto), o cache das fotos (que baixa sem o token) e a
/// consulta do estoque, que só existe com internet.
/// </summary>
/// <param name="Catalogo">O cadastro local de produtos.</param>
/// <param name="Imagens">O cache das fotos.</param>
/// <param name="Estoque">A consulta do estoque online.</param>
public sealed record ServicosDoProduto(CatalogoLocal Catalogo, CacheDeImagensDoProduto Imagens, IConsultaDeEstoque Estoque);
