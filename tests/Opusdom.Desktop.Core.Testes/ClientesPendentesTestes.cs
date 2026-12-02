using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>O corpo do <c>POST /clientes</c> e o repositório dos clientes cadastrados offline (criar, corrigir, excluir, buscar).</summary>
public sealed class ClientesPendentesTestes
{
    /// <summary>Os campos que o <c>ClienteDoAppValidador::CAMPOS</c> do servidor aceita (opusdom.app, <c>app/Services/AppMobile</c>).</summary>
    private static readonly string[] CamposDoServidor =
    [
        "tipo", "cpf_cnpj", "nome", "nome_fantasia", "ie", "email", "telefone", "telefone_alternativo",
        "cep", "logradouro", "numero", "complemento", "bairro", "cidade", "uf", "regiao_id",
        "fornecedor", "transportadora", "observacoes",
        "tipo_cobranca_id", "plano_pagamento_id", "consumidor_final", "contribuinte",
    ];

    [Fact]
    public void O_corpo_da_pessoa_fisica_leva_so_digitos_nos_campos_numericos_e_omite_o_que_esta_vazio()
    {
        var corpo = MontadorDoCorpoDoClienteNovo.Montar(ClientesDeTeste.Valido("111.444.777-35"));

        Assert.Equal("PF", corpo["tipo"]!.GetValue<string>());
        Assert.Equal("11144477735", corpo["cpf_cnpj"]!.GetValue<string>());
        Assert.Equal("Maria das Dores Lima", corpo["nome"]!.GetValue<string>());
        Assert.Equal("92999990000", corpo["telefone"]!.GetValue<string>());
        Assert.Equal("69010000", corpo["cep"]!.GetValue<string>());
        Assert.Equal("AM", corpo["uf"]!.GetValue<string>());
        Assert.Equal(1, corpo["regiao_id"]!.GetValue<long>());
        Assert.Equal(1, corpo["tipo_cobranca_id"]!.GetValue<long>());
        Assert.Equal(1, corpo["plano_pagamento_id"]!.GetValue<long>());
        Assert.True(corpo["consumidor_final"]!.GetValue<bool>());
        Assert.False(corpo["contribuinte"]!.GetValue<bool>());

        // Nada de null nem de texto vazio: o servidor trata "ausente" e "vazio" diferente na edição, e aqui só interessa o que foi preenchido.
        Assert.DoesNotContain(corpo, par => par.Value is null);
        Assert.False(corpo.ContainsKey("nome_fantasia"));
        Assert.False(corpo.ContainsKey("ie"));
        Assert.False(corpo.ContainsKey("email"));
        Assert.False(corpo.ContainsKey("telefone_alternativo"));
        Assert.False(corpo.ContainsKey("complemento"));
        Assert.False(corpo.ContainsKey("observacoes"));
    }

    [Fact]
    public void O_corpo_da_pessoa_juridica_leva_PJ_e_o_cnpj_alfanumerico_em_maiusculas()
    {
        var corpo = MontadorDoCorpoDoClienteNovo.Montar(ClientesDeTeste.ValidoPj("ab.12c.d34/ef56-02") with { Email = " compras@armazem.test ", NomeFantasia = "  " });

        Assert.Equal("PJ", corpo["tipo"]!.GetValue<string>());
        Assert.Equal("AB12CD34EF5602", corpo["cpf_cnpj"]!.GetValue<string>());
        Assert.Equal("compras@armazem.test", corpo["email"]!.GetValue<string>());
        Assert.False(corpo.ContainsKey("nome_fantasia"));
        Assert.True(corpo["contribuinte"]!.GetValue<bool>());
        Assert.False(corpo["consumidor_final"]!.GetValue<bool>());
    }

    [Fact]
    public void Todo_campo_do_corpo_existe_no_validador_do_servidor_e_o_que_o_formulario_nao_preenche_nao_vai()
    {
        var completo = new ClienteNovo(
            ClienteNovo.TipoPessoaJuridica,
            ClientesDeTeste.CnpjNovo,
            "Armazém Rio Negro Ltda",
            "Armazém",
            "123456",
            "a@b.test",
            "9233334444",
            "92999994444",
            "69010000",
            "Rua A",
            "1",
            "Sala 1",
            "Centro",
            "Manaus",
            "AM",
            1,
            true,
            true,
            1,
            1,
            "Obs");

        var corpo = MontadorDoCorpoDoClienteNovo.Montar(completo);

        Assert.All(corpo.Select(par => par.Key), campo => Assert.Contains(campo, CamposDoServidor));
        Assert.Equal(21, corpo.Count);
        Assert.False(corpo.ContainsKey("fornecedor"));
        Assert.False(corpo.ContainsKey("transportadora"));
    }

    [Fact]
    public void Ler_devolve_os_campos_normalizados_que_Montar_gravou()
    {
        var original = ClientesDeTeste.Valido("111.444.777-35") with { Observacoes = "Entregar na portaria.", Contribuinte = true };

        var lido = MontadorDoCorpoDoClienteNovo.Ler(MontadorDoCorpoDoClienteNovo.Montar(original).ToJsonString());

        Assert.Equal(MontadorDoCorpoDoClienteNovo.Normalizar(original), lido);
    }

    [Fact]
    public async Task Criar_grava_o_cliente_local_ativo_com_o_endereco_principal_e_o_registro_pendente_na_mesma_hora()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var antes = ambiente.Relogio.GetUtcNow();

        var (idLocal, uuid, enderecoLocal) = ambiente.CadastrarCliente(ClientesDeTeste.Valido(nome: "Maria das Dores Lima"));

        var pendente = ambiente.ClientesPendentes.Obter(uuid)!;
        Assert.Equal(idLocal, pendente.IdLocal);
        Assert.Equal(SituacaoDoClientePendente.Pendente, pendente.Situacao);
        Assert.Equal(0, pendente.Tentativas);
        Assert.Null(pendente.IdServidor);
        Assert.True(pendente.CriadoEm > antes);
        Assert.Equal("11144477735", pendente.Dados.Documento);

        var cliente = ambiente.Cadastros!.Catalogo.ObterCliente(idLocal)!;
        Assert.Equal("Maria das Dores Lima", cliente.Nome);
        Assert.True(cliente.Ativo);
        Assert.Equal(1, cliente.RegiaoId);
        var endereco = Assert.Single(cliente.Enderecos);
        Assert.Equal(enderecoLocal, endereco.Id);
        Assert.Equal("Rua das Palmeiras", endereco.Logradouro);
        Assert.Equal("AM", endereco.Uf);
        Assert.Equal(1, ambiente.ClientesPendentes.ContarNaoEnviados());
    }

    [Fact]
    public async Task Criar_com_problema_nao_grava_nada_e_devolve_os_problemas()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);

        var resultado = ambiente.ClientesPendentes.Criar(ClientesDeTeste.Valido("11144477736"));

        Assert.False(resultado.Gravou);
        Assert.Equal(Guid.Empty, resultado.Uuid);
        Assert.Contains(resultado.Problemas, problema => problema.Campo == CamposDoClienteNovo.Documento);
        Assert.Empty(ambiente.ClientesPendentes.Listar());
        Assert.Equal(5, ambiente.Cadastros!.Catalogo.ContarClientes(null, true));
    }

    [Fact]
    public async Task O_cliente_novo_aparece_primeiro_na_busca_com_a_situacao_e_o_pendente_filtra_so_os_locais()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var catalogo = ambiente.Cadastros!.Catalogo;
        ambiente.CadastrarCliente(ClientesDeTeste.Valido(nome: "Zélia Prado"));

        var todos = catalogo.BuscarClientes(null);
        var pendentes = catalogo.BuscarClientes(null, apenasPendentes: true);
        var porDocumento = catalogo.BuscarClientes("111.444.777-35");

        Assert.Equal("Zélia Prado", todos[0].Nome);
        Assert.True(todos[0].AindaNaoCadastrado);
        Assert.Equal(SituacaoDoClientePendente.Pendente, todos[0].SituacaoDoCadastro);
        Assert.Equal(6, todos.Count);
        Assert.Equal("Zélia Prado", Assert.Single(pendentes).Nome);
        Assert.Equal("Zélia Prado", Assert.Single(porDocumento).Nome);
        Assert.Equal(1, catalogo.ContarClientes(null, false, apenasPendentes: true));
    }

    [Fact]
    public async Task Atualizar_corrige_o_cliente_com_o_mesmo_uuid_a_mesma_chave_e_o_mesmo_endereco_local()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, uuid, enderecoLocal) = ambiente.CadastrarCliente();
        var pedido = ambiente.FecharPara(idLocal, enderecoLocal);

        var resultado = ambiente.ClientesPendentes.Atualizar(idLocal, ClientesDeTeste.Valido(nome: "Maria das Dores Lima Souza") with { Logradouro = "Rua Nova" });

        Assert.True(resultado.Gravou);
        Assert.Equal(uuid, resultado.Uuid);
        var pendente = ambiente.ClientesPendentes.Obter(uuid)!;
        Assert.Equal("Maria das Dores Lima Souza", pendente.Dados.Nome);
        var cliente = ambiente.Cadastros!.Catalogo.ObterCliente(idLocal)!;
        Assert.Equal("Maria das Dores Lima Souza", cliente.Nome);
        var endereco = Assert.Single(cliente.Enderecos);
        Assert.Equal(enderecoLocal, endereco.Id);
        Assert.Equal("Rua Nova", endereco.Logradouro);
        Assert.Equal(enderecoLocal, ambiente.Repositorio.Obter(pedido.Id)!.ClienteEnderecoId);
    }

    [Fact]
    public async Task Atualizar_um_cliente_recusado_volta_para_a_fila_com_as_tentativas_zeradas()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, uuid, _) = ambiente.CadastrarCliente();
        Assert.True(ambiente.ClientesPendentes.MarcarEnviando(uuid));
        Assert.True(ambiente.ClientesPendentes.GravarRecusado(uuid, "E-mail: formato inválido."));
        Assert.Equal(SituacaoDoClientePendente.Recusado, ambiente.ClientesPendentes.Obter(uuid)!.Situacao);

        var resultado = ambiente.ClientesPendentes.Atualizar(idLocal, ClientesDeTeste.Valido() with { Email = "maria@demonstracao.test" });

        Assert.True(resultado.Gravou);
        var pendente = ambiente.ClientesPendentes.Obter(uuid)!;
        Assert.Equal(SituacaoDoClientePendente.Pendente, pendente.Situacao);
        Assert.Equal(0, pendente.Tentativas);
        Assert.Null(pendente.UltimoErro);
        Assert.Equal([uuid], ambiente.ClientesPendentes.ListarProntos(ambiente.Relogio.GetUtcNow(), ignorarEspera: false));
    }

    [Fact]
    public async Task Atualizar_sem_o_endereco_solta_o_endereco_do_pedido_que_o_usava()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, _, enderecoLocal) = ambiente.CadastrarCliente();
        var pedido = ambiente.FecharPara(idLocal, enderecoLocal);

        var resultado = ambiente.ClientesPendentes.Atualizar(idLocal, ClientesDeTeste.Valido() with { Logradouro = null });

        Assert.True(resultado.Gravou);
        Assert.Empty(ambiente.Cadastros!.Catalogo.ObterCliente(idLocal)!.Enderecos);
        Assert.Null(ambiente.Repositorio.Obter(pedido.Id)!.ClienteEnderecoId);
    }

    [Fact]
    public async Task Atualizar_com_um_documento_de_outro_cadastro_acusa_o_problema_e_nao_muda_nada()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, uuid, _) = ambiente.CadastrarCliente();

        var resultado = ambiente.ClientesPendentes.Atualizar(idLocal, ClientesDeTeste.Valido("52998224725"));

        Assert.False(resultado.Gravou);
        Assert.Equal(2, resultado.Problemas.Single().ClienteExistenteId);
        Assert.Equal("11144477735", ambiente.ClientesPendentes.Obter(uuid)!.Dados.Documento);
    }

    [Fact]
    public async Task Excluir_apaga_o_cliente_sem_pedido_e_o_endereco()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, uuid, _) = ambiente.CadastrarCliente();

        var resultado = ambiente.ClientesPendentes.Excluir(idLocal);

        Assert.True(resultado.Excluiu);
        Assert.Null(ambiente.ClientesPendentes.Obter(uuid));
        Assert.Null(ambiente.Cadastros!.Catalogo.ObterCliente(idLocal));
        Assert.Equal(0, ambiente.Pedidos.Escalar("SELECT COUNT(*) FROM cliente_enderecos WHERE id < 0;"));
    }

    [Fact]
    public async Task Excluir_recusa_o_cliente_que_um_pedido_usa_e_nomeia_a_quantidade()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, uuid, enderecoLocal) = ambiente.CadastrarCliente();
        ambiente.FecharPara(idLocal, enderecoLocal);
        ambiente.FecharPara(idLocal, enderecoLocal);

        var resultado = ambiente.ClientesPendentes.Excluir(idLocal);

        Assert.False(resultado.Excluiu);
        Assert.Equal("Este cliente está em 2 pedidos deste computador. Exclua os pedidos ou troque o cliente deles antes de excluir o cadastro.", resultado.Mensagem);
        Assert.NotNull(ambiente.ClientesPendentes.Obter(uuid));
    }

    [Fact]
    public async Task Cliente_ja_cadastrado_no_servidor_nao_pode_mais_ser_corrigido_nem_excluido()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, uuid, _) = ambiente.CadastrarCliente();
        Assert.True(ambiente.ClientesPendentes.MarcarEnviando(uuid));

        Assert.False(ambiente.ClientesPendentes.Excluir(idLocal).Excluiu);
        Assert.False(ambiente.ClientesPendentes.Atualizar(idLocal, ClientesDeTeste.Valido()).Gravou);
    }
}
