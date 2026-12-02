using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mail;

using Opusdom.Desktop.Core.Pedidos;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>
/// As regras do formulário "Cadastrar cliente", as mesmas do <c>ClienteStoreRequest</c> web e do <c>ClienteDoAppValidador</c> do servidor: tipo PF ou PJ;
/// CPF de 11 dígitos ou CNPJ de 14 posições (alfanumérico aceito) com os dígitos verificadores certos; nome obrigatório (até 255); fantasia até 255;
/// inscrição estadual até 20; e-mail válido; telefones só com dígitos (10 ou 11, com DDD); CEP de 8 dígitos; UF de 2 letras; região obrigatória e ativa;
/// tipo de cobrança ativo e liberado (o que está no banco local é o que o servidor liberou ao usuário); plano ativo e vinculado ao tipo; observações até
/// 2.000. O documento que já existe neste computador (cliente real ou ainda pendente) é um problema, com o cadastro existente nomeado. O servidor continua
/// sendo a autoridade: passar aqui não dispensa a validação dele.
/// </summary>
public sealed class ValidadorDoClienteNovo
{
    private readonly CatalogoLocal _catalogo;

    /// <summary>Cria o validador sobre os cadastros locais.</summary>
    /// <param name="catalogo">A consulta dos cadastros locais.</param>
    public ValidadorDoClienteNovo(CatalogoLocal catalogo)
    {
        ArgumentNullException.ThrowIfNull(catalogo);

        _catalogo = catalogo;
    }

    /// <summary>Confere os campos (já normalizados ou não: a normalização roda aqui).</summary>
    /// <param name="cliente">Os campos do formulário.</param>
    /// <param name="idLocalAtual">O id local do cliente pendente que está sendo corrigido: o documento dele não conta como duplicado. <c>null</c> num cadastro novo.</param>
    /// <returns>Os problemas, na ordem das abas; vazia se pode cadastrar.</returns>
    public IReadOnlyList<ProblemaDoClienteNovo> Validar(ClienteNovo cliente, long? idLocalAtual = null)
    {
        ArgumentNullException.ThrowIfNull(cliente);

        var limpo = MontadorDoCorpoDoClienteNovo.Normalizar(cliente);
        var problemas = new List<ProblemaDoClienteNovo>();

        ValidarIdentificacao(limpo, idLocalAtual, problemas);
        ValidarContatoEEndereco(limpo, problemas);
        ValidarConfiguracoes(limpo, problemas);

        return problemas;
    }

    /// <inheritdoc />
    public override string ToString() => nameof(ValidadorDoClienteNovo);

    private static void Adicionar(List<ProblemaDoClienteNovo> problemas, string campo, string mensagem) => problemas.Add(new ProblemaDoClienteNovo(campo, mensagem));

    private static void LimitarTamanho(List<ProblemaDoClienteNovo> problemas, string campo, string? valor, int maximo, string rotulo)
    {
        if (valor is not null && valor.Length > maximo)
        {
            Adicionar(problemas, campo, $"{rotulo} deve ter no máximo {maximo.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} caracteres.");
        }
    }

    private static bool EmailValido(string email)
    {
        if (!MailAddress.TryCreate(email, out var endereco) || !string.Equals(endereco.Address, email, StringComparison.Ordinal))
        {
            return false;
        }

        return endereco.Host.Contains('.', StringComparison.Ordinal) && !endereco.Host.StartsWith('.') && !endereco.Host.EndsWith('.');
    }

    private void ValidarIdentificacao(ClienteNovo cliente, long? idLocalAtual, List<ProblemaDoClienteNovo> problemas)
    {
        var fisica = cliente.EhPessoaFisica;
        if (!fisica && !string.Equals(cliente.Tipo, ClienteNovo.TipoPessoaJuridica, StringComparison.Ordinal))
        {
            Adicionar(problemas, CamposDoClienteNovo.Tipo, "Escolha pessoa física ou pessoa jurídica.");
        }

        var rotuloDoDocumento = fisica ? "CPF" : "CNPJ";
        var documento = cliente.Documento;
        if (string.IsNullOrEmpty(documento))
        {
            Adicionar(problemas, CamposDoClienteNovo.Documento, $"Informe o {rotuloDoDocumento}.");
        }
        else
        {
            var tamanho = fisica ? 11 : 14;
            if (documento.Length != tamanho)
            {
                Adicionar(problemas, CamposDoClienteNovo.Documento, $"O {rotuloDoDocumento} deve ter {tamanho} {(fisica ? "dígitos" : "caracteres")}.");
            }
            else if (!DocumentoDoConsumidor.EhValido(documento) || (fisica && !documento.All(char.IsAsciiDigit)))
            {
                Adicionar(problemas, CamposDoClienteNovo.Documento, $"{rotuloDoDocumento} inválido. Confira os números.");
            }
            else if (_catalogo.ObterClientePorDocumento(documento, idLocalAtual) is { } existente)
            {
                problemas.Add(new ProblemaDoClienteNovo(
                    CamposDoClienteNovo.Documento,
                    $"Já existe um cadastro com este CPF/CNPJ: {existente.Nome}.",
                    existente.Id,
                    existente.Nome));
            }
        }

        if (string.IsNullOrEmpty(cliente.Nome))
        {
            Adicionar(problemas, CamposDoClienteNovo.Nome, fisica ? "Informe o nome completo." : "Informe a razão social.");
        }
        else
        {
            LimitarTamanho(problemas, CamposDoClienteNovo.Nome, cliente.Nome, 255, fisica ? "O nome" : "A razão social");
        }

        LimitarTamanho(problemas, CamposDoClienteNovo.NomeFantasia, cliente.NomeFantasia, 255, "O nome fantasia");
        LimitarTamanho(problemas, CamposDoClienteNovo.InscricaoEstadual, cliente.InscricaoEstadual, 20, "A inscrição estadual");
    }

    private static void ValidarContatoEEndereco(ClienteNovo cliente, List<ProblemaDoClienteNovo> problemas)
    {
        if (cliente.Email is { } email)
        {
            if (email.Length > 255)
            {
                Adicionar(problemas, CamposDoClienteNovo.Email, "O e-mail deve ter no máximo 255 caracteres.");
            }
            else if (!EmailValido(email))
            {
                Adicionar(problemas, CamposDoClienteNovo.Email, "Informe um e-mail válido.");
            }
        }

        ValidarTelefone(problemas, CamposDoClienteNovo.Telefone, cliente.Telefone, "O telefone");
        ValidarTelefone(problemas, CamposDoClienteNovo.TelefoneAlternativo, cliente.TelefoneAlternativo, "O telefone alternativo");

        if (cliente.Cep is { } cep && (cep.Length != 8 || !cep.All(char.IsAsciiDigit)))
        {
            Adicionar(problemas, CamposDoClienteNovo.Cep, "O CEP deve ter 8 dígitos.");
        }

        LimitarTamanho(problemas, CamposDoClienteNovo.Logradouro, cliente.Logradouro, 255, "O logradouro");
        LimitarTamanho(problemas, CamposDoClienteNovo.Numero, cliente.Numero, 20, "O número");
        LimitarTamanho(problemas, CamposDoClienteNovo.Complemento, cliente.Complemento, 255, "O complemento");
        LimitarTamanho(problemas, CamposDoClienteNovo.Bairro, cliente.Bairro, 255, "O bairro");
        LimitarTamanho(problemas, CamposDoClienteNovo.Cidade, cliente.Cidade, 255, "A cidade");

        if (cliente.Uf is { } uf && (uf.Length != 2 || !uf.All(char.IsAsciiLetterUpper)))
        {
            Adicionar(problemas, CamposDoClienteNovo.Uf, "A UF deve ter 2 letras.");
        }
    }

    private static void ValidarTelefone(List<ProblemaDoClienteNovo> problemas, string campo, string? telefone, string rotulo)
    {
        if (telefone is not null && (telefone.Length is not (10 or 11) || !telefone.All(char.IsAsciiDigit)))
        {
            Adicionar(problemas, campo, $"{rotulo} deve ter 10 ou 11 dígitos, com DDD.");
        }
    }

    private void ValidarConfiguracoes(ClienteNovo cliente, List<ProblemaDoClienteNovo> problemas)
    {
        if (cliente.RegiaoId is not { } regiaoId)
        {
            Adicionar(problemas, CamposDoClienteNovo.Regiao, "Escolha a região.");
        }
        else
        {
            var regiao = _catalogo.ListarRegioes(incluirInativas: true).FirstOrDefault(item => item.Id == regiaoId);
            if (regiao is null)
            {
                Adicionar(problemas, CamposDoClienteNovo.Regiao, "A região escolhida não existe neste computador. Atualize os cadastros.");
            }
            else if (!regiao.Ativo)
            {
                Adicionar(problemas, CamposDoClienteNovo.Regiao, "A região escolhida está inativa.");
            }
        }

        TipoDeCobrancaLocal? tipo = null;
        if (cliente.TipoCobrancaId is { } tipoId)
        {
            tipo = _catalogo.ListarTiposDeCobranca(incluirInativos: true).FirstOrDefault(item => item.Id == tipoId);
            if (tipo is null)
            {
                Adicionar(problemas, CamposDoClienteNovo.TipoCobranca, "O tipo de cobrança escolhido não está liberado para você.");
            }
            else if (!tipo.Ativo)
            {
                Adicionar(problemas, CamposDoClienteNovo.TipoCobranca, "O tipo de cobrança escolhido está inativo.");
            }
        }

        if (cliente.PlanoPagamentoId is { } planoId)
        {
            var plano = _catalogo.ListarPlanos(incluirInativos: true).FirstOrDefault(item => item.Id == planoId);
            if (plano is null)
            {
                Adicionar(problemas, CamposDoClienteNovo.PlanoPagamento, "O plano de pagamento escolhido não existe neste computador. Atualize os cadastros.");
            }
            else if (!plano.Ativo)
            {
                Adicionar(problemas, CamposDoClienteNovo.PlanoPagamento, "O plano de pagamento escolhido está inativo.");
            }
            else if (tipo is { Ativo: true } && !tipo.PlanoIds.Contains(planoId))
            {
                Adicionar(problemas, CamposDoClienteNovo.PlanoPagamento, $"O plano \"{plano.Nome}\" não está vinculado ao tipo de cobrança \"{tipo.Nome}\".");
            }
        }

        LimitarTamanho(problemas, CamposDoClienteNovo.Observacoes, cliente.Observacoes, 2000, "O campo observações");
    }
}
