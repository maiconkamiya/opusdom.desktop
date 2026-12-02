using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Api;
using Opusdom.Desktop.Core.Pedidos;

namespace Opusdom.Desktop.Core.Consultas;

/// <summary>
/// As consultas do cadastro de cliente que precisam do servidor (A9): CNPJ na Receita Federal, CEP e cadastro de contribuinte na SEFAZ (o "Sintegra" do
/// web), pelas rotas <c>GET /consultas/...</c> da API do app. Confere o dado <b>antes</b> de chamar (CNPJ de 14 posições com dígitos certos, CEP de 8
/// dígitos, UF de 2 letras, CPF ou CNPJ e empresa na SEFAZ), normaliza (CNPJ alfanumérico em maiúsculas sem pontuação, CEP só com dígitos) e traduz cada
/// resposta em <see cref="ResultadoDaConsulta{T}"/> com texto em português: nunca lança exceção para a interface nem mostra URL, token ou exceção crua.
/// </summary>
/// <remarks>Cria o serviço sobre o cliente da API.</remarks>
/// <param name="api">O cliente da API.</param>
public sealed class ServicoDeConsultas(ClienteApi api)
{
    /// <summary>A mensagem quando o servidor não respondeu.</summary>
    public const string MensagemSemConexao = "Sem conexão com o servidor. Tente de novo.";

    /// <summary>A mensagem quando o servidor não conhece a rota (servidor antigo).</summary>
    public const string MensagemNaoDisponivel = "Esta consulta ainda não está disponível no seu servidor.";

    /// <summary>A mensagem quando a conta não tem permissão para a consulta.</summary>
    public const string MensagemSemPermissao = "Sua conta não tem permissão para fazer esta consulta.";

    /// <summary>A mensagem quando a sessão venceu.</summary>
    public const string MensagemSessaoVencida = "Sua sessão venceu. Entre de novo.";

    /// <summary>A mensagem quando o CNPJ não passa na conferência.</summary>
    public const string MensagemCnpjInvalido = "CNPJ inválido. Confira os números.";

    /// <summary>A mensagem quando o CEP não passa na conferência.</summary>
    public const string MensagemCepInvalido = "O CEP deve ter 8 dígitos.";

    /// <summary>A mensagem quando falta a UF para a consulta na SEFAZ.</summary>
    public const string MensagemUfInvalida = "Informe a UF do endereço para consultar a SEFAZ.";

    /// <summary>A mensagem quando o documento não passa na conferência para a SEFAZ.</summary>
    public const string MensagemDocumentoInvalido = "Informe um CPF ou CNPJ válido para consultar a SEFAZ.";

    /// <summary>A mensagem quando não há empresa para usar o certificado na SEFAZ.</summary>
    public const string MensagemSemEmpresa = "Nenhuma empresa disponível para a consulta à SEFAZ.";

    /// <summary>A mensagem quando a SEFAZ não achou o documento.</summary>
    public const string MensagemSemOcorrencias = "Nenhuma ocorrência encontrada para este documento nesta UF.";

    private static readonly TimeSpan TempoLimiteDaSefaz = TimeSpan.FromSeconds(40);

    private readonly ClienteApi _api = api ?? throw new ArgumentNullException(nameof(api));

    /// <summary>Consulta um CNPJ na Receita Federal.</summary>
    /// <param name="cnpj">O CNPJ, com ou sem máscara (letras valem no CNPJ alfanumérico).</param>
    /// <param name="cancelamento">Cancelamento (o formulário fechou).</param>
    /// <returns>Os dados do CNPJ, ou o motivo da falha.</returns>
    public async Task<ResultadoDaConsulta<ConsultaDeCnpj>> ConsultarCnpjAsync(string? cnpj, CancellationToken cancelamento = default)
    {
        var normalizado = DocumentoDoConsumidor.Normalizar(cnpj);
        if (normalizado.Length != 14 || !DocumentoDoConsumidor.EhValido(normalizado))
        {
            return ResultadoDaConsulta<ConsultaDeCnpj>.DeFalha(FalhaDaConsulta.Invalido, MensagemCnpjInvalido);
        }

        return await ChamarAsync<ConsultaDeCnpj>("/consultas/cnpj/" + normalizado, null, cancelamento).ConfigureAwait(false);
    }

    /// <summary>Consulta um CEP.</summary>
    /// <param name="cep">O CEP, com ou sem máscara.</param>
    /// <param name="cancelamento">Cancelamento (o formulário fechou).</param>
    /// <returns>O endereço, ou o motivo da falha.</returns>
    public async Task<ResultadoDaConsulta<ConsultaDeCep>> ConsultarCepAsync(string? cep, CancellationToken cancelamento = default)
    {
        var normalizado = NormalizarCep(cep);
        if (normalizado.Length != 8)
        {
            return ResultadoDaConsulta<ConsultaDeCep>.DeFalha(FalhaDaConsulta.Invalido, MensagemCepInvalido);
        }

        return await ChamarAsync<ConsultaDeCep>("/consultas/cep/" + normalizado, null, cancelamento).ConfigureAwait(false);
    }

    /// <summary>Consulta o cadastro de contribuinte na SEFAZ da UF, com o certificado da empresa.</summary>
    /// <param name="uf">A UF do endereço do cliente (2 letras).</param>
    /// <param name="documento">O CPF ou CNPJ, com ou sem máscara.</param>
    /// <param name="empresaId">A empresa cujo certificado A1 faz a consulta.</param>
    /// <param name="cancelamento">Cancelamento (o formulário fechou).</param>
    /// <returns>As ocorrências (zero, uma ou várias), ou o motivo da falha.</returns>
    public async Task<ResultadoDaConsulta<ResultadoDoCadastroSefaz>> ConsultarCadastroSefazAsync(string? uf, string? documento, long? empresaId, CancellationToken cancelamento = default)
    {
        var ufNormalizada = (uf ?? string.Empty).Trim().ToUpperInvariant();
        if (ufNormalizada.Length != 2 || !ufNormalizada.All(char.IsAsciiLetterUpper))
        {
            return ResultadoDaConsulta<ResultadoDoCadastroSefaz>.DeFalha(FalhaDaConsulta.Invalido, MensagemUfInvalida);
        }

        var normalizado = DocumentoDoConsumidor.Normalizar(documento);
        if (!DocumentoDoConsumidor.EhValido(normalizado))
        {
            return ResultadoDaConsulta<ResultadoDoCadastroSefaz>.DeFalha(FalhaDaConsulta.Invalido, MensagemDocumentoInvalido);
        }

        if (empresaId is not { } empresa)
        {
            return ResultadoDaConsulta<ResultadoDoCadastroSefaz>.DeFalha(FalhaDaConsulta.EmpresaInvalida, MensagemSemEmpresa);
        }

        var consulta = $"?uf={ufNormalizada}&documento={normalizado}&empresa_id={empresa.ToString(CultureInfo.InvariantCulture)}";

        return await ChamarAsync<ResultadoDoCadastroSefaz>("/consultas/cadastro-sefaz" + consulta, TempoLimiteDaSefaz, cancelamento).ConfigureAwait(false);
    }

    /// <summary>Só os dígitos do CEP.</summary>
    /// <param name="cep">O CEP, com ou sem máscara.</param>
    /// <returns>Os dígitos.</returns>
    public static string NormalizarCep(string? cep) => string.IsNullOrEmpty(cep) ? string.Empty : new string([.. cep.Where(char.IsAsciiDigit)]);

    /// <inheritdoc />
    public override string ToString() => nameof(ServicoDeConsultas);

    /// <summary>Traduz o erro do servidor em motivo e texto. O <c>codigo</c> do servidor decide; sem <c>codigo</c> em 404 ou 405 a rota não existe (servidor antigo).</summary>
    /// <param name="erro">O erro da API.</param>
    /// <returns>O motivo e o texto.</returns>
    internal static (FalhaDaConsulta Falha, string Mensagem) TraduzirErro(ErroDaApi erro)
    {
        ArgumentNullException.ThrowIfNull(erro);

        switch (erro.Codigo)
        {
            case "invalido":
                return (FalhaDaConsulta.Invalido, DoServidor(erro, "Os dados informados não são válidos."));
            case "nao_encontrado":
                return (FalhaDaConsulta.NaoEncontrado, DoServidor(erro, "Nenhum resultado encontrado."));
            case "limite_atingido":
                return (FalhaDaConsulta.LimiteAtingido, DoServidor(erro, "Limite de consultas atingido. Aguarde 1 minuto e tente novamente."));
            case "empresa_invalida":
                return (FalhaDaConsulta.EmpresaInvalida, DoServidor(erro, "Selecione a empresa cujo certificado será usado na consulta à SEFAZ."));
            case "erro_servico":
                return (FalhaDaConsulta.ErroNoServico, DoServidor(erro, "Serviço de consulta indisponível. Tente de novo em instantes."));
        }

        return erro.Status switch
        {
            404 or 405 => (FalhaDaConsulta.NaoDisponivel, MensagemNaoDisponivel),
            401 => (FalhaDaConsulta.SessaoVencida, MensagemSessaoVencida),
            403 => (FalhaDaConsulta.SemPermissao, MensagemSemPermissao),
            429 => (FalhaDaConsulta.LimiteAtingido, erro.Mensagem),
            _ => (FalhaDaConsulta.Outra, erro.Mensagem),
        };
    }

    private static string DoServidor(ErroDaApi erro, string padrao)
    {
        var texto = erro.MensagemDoServidor;
        if (string.IsNullOrWhiteSpace(texto))
        {
            return padrao;
        }

        texto = texto.Trim();

        return texto.Length <= 300 ? texto : texto[..300];
    }

    private async Task<ResultadoDaConsulta<T>> ChamarAsync<T>(string caminho, TimeSpan? tempoLimite, CancellationToken cancelamento)
        where T : class
    {
        ResultadoApi<EnvelopeDeConsulta<T>> resposta;
        try
        {
            resposta = await _api.ObterAsync<EnvelopeDeConsulta<T>>(caminho, tempoLimite is { } limite ? new OpcoesDaChamada { TempoLimite = limite } : null, cancelamento).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return ResultadoDaConsulta<T>.DeFalha(FalhaDaConsulta.Cancelada, string.Empty);
        }

        if (resposta.FalhaDeConexao)
        {
            return ResultadoDaConsulta<T>.DeFalha(FalhaDaConsulta.SemConexao, MensagemSemConexao);
        }

        if (!resposta.Sucesso)
        {
            var (falha, mensagem) = TraduzirErro(resposta.Erro!);

            return ResultadoDaConsulta<T>.DeFalha(falha, mensagem);
        }

        return resposta.Valor.Data is { } dados
            ? ResultadoDaConsulta<T>.DeSucesso(dados)
            : ResultadoDaConsulta<T>.DeFalha(FalhaDaConsulta.Outra, "O servidor devolveu uma resposta que o aplicativo não entendeu.");
    }
}
