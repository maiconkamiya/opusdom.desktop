using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

public sealed class SincronizadorDeCadastrosTestes
{
    private static long Contar(AmbienteDeCadastros ambiente, string tabela, string? onde = null)
    {
        using var conexao = ambiente.Nucleo.Banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = $"SELECT COUNT(*) FROM {tabela}" + (onde is null ? string.Empty : " WHERE " + onde) + ";";

        return Convert.ToInt64(comando.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static EstadoDaEntidade Estado(AmbienteDeCadastros ambiente, string entidade) => new RepositorioDeCadastros(ambiente.Nucleo.Banco).LerEstado(entidade);

    private static ResultadoDaEntidade DaEntidade(ResultadoDaSincronizacao resultado, string entidade) => resultado.Entidades.Single(e => e.Entidade == entidade);

    [Fact]
    public async Task Primeira_carga_baixa_as_sete_entidades_sem_desde_e_sem_reconciliacao()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.Concluida, resultado.Desfecho);
        Assert.Equal(Entidades.Todas, resultado.Entidades.Select(e => e.Entidade).ToArray());
        Assert.All(resultado.Entidades, e => Assert.Equal(SituacaoDaEntidade.Ok, e.Situacao));
        Assert.Equal(2, DaEntidade(resultado, Entidades.Empresas).Baixados);
        Assert.Equal(5, DaEntidade(resultado, Entidades.Clientes).Baixados);
        Assert.Equal(8, DaEntidade(resultado, Entidades.Precos).Baixados);

        Assert.Equal(2, Contar(ambiente, "empresas"));
        Assert.Equal(3, Contar(ambiente, "regioes"));
        Assert.Equal(2, Contar(ambiente, "planos_pagamento"));
        Assert.Equal(2, Contar(ambiente, "tipos_cobranca"));
        Assert.Equal(5, Contar(ambiente, "clientes"));
        Assert.Equal(4, Contar(ambiente, "cliente_enderecos"));
        Assert.Equal(4, Contar(ambiente, "produtos"));
        Assert.Equal(8, Contar(ambiente, "precos"));

        Assert.Equal(1, ambiente.Chamadas().Count(c => c.Caminho.EndsWith("/manifesto", StringComparison.Ordinal)));
        foreach (var entidade in Entidades.Todas)
        {
            var delta = Assert.Single(ambiente.Deltas(entidade));
            Assert.DoesNotContain("desde=", delta.Consulta, StringComparison.Ordinal);
            Assert.Contains("limite=500", delta.Consulta, StringComparison.Ordinal);
            Assert.Empty(ambiente.ListasDeIds(entidade));

            var estado = Estado(ambiente, entidade);
            Assert.Equal(SituacaoDaEntidade.Ok, estado.Situacao);
            Assert.Equal(ambiente.Servidor.UltimaVersao(entidade), DateTimeOffset.Parse(estado.MarcaLocal!, CultureInfo.InvariantCulture));
            Assert.Equal(ambiente.Nucleo.Relogio.GetUtcNow(), estado.UltimaSincronizacaoEm);
        }
    }

    [Fact]
    public async Task Cliente_chega_com_os_campos_dos_enderecos_e_os_nomes_resolvidos()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();

        var cliente = ambiente.Catalogo.ObterCliente(1)!;

        Assert.Equal("Mercearia Boa Vista Ltda", cliente.Nome);
        Assert.Equal("Mercearia Boa Vista", cliente.NomeFantasia);
        Assert.Equal("11444777000161", cliente.Documento);
        Assert.Equal("Capital", cliente.RegiaoNome);
        Assert.Equal("Boleto", cliente.TipoCobrancaNome);
        Assert.Equal("30 e 60 dias", cliente.PlanoPagamentoNome);
        Assert.False(cliente.ConsumidorFinal);
        Assert.Equal(["Entrega", "Cobrança"], cliente.Enderecos.Select(e => e.Apelido!).ToArray());
        Assert.Equal("Rua das Flores", cliente.Enderecos[0].Logradouro);
        Assert.Null(cliente.Enderecos[0].Complemento);
        Assert.Equal("Sala 2", cliente.Enderecos[1].Complemento);
    }

    [Fact]
    public async Task Sem_mudanca_no_servidor_o_segundo_ciclo_so_le_o_manifesto()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();
        ambiente.Nucleo.Manipulador.Requisicoes.Clear();
        ambiente.Nucleo.Relogio.Avancar(TimeSpan.FromMinutes(7));

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.Concluida, resultado.Desfecho);
        Assert.Single(ambiente.Chamadas());
        Assert.All(resultado.Entidades, e => Assert.Equal(0, e.Baixados));
        Assert.Equal(ambiente.Nucleo.Relogio.GetUtcNow(), Estado(ambiente, Entidades.Clientes).UltimaSincronizacaoEm);
    }

    [Fact]
    public async Task Delta_so_traz_o_que_mudou_com_desde_igual_a_marca_menos_5_minutos()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();
        ambiente.Nucleo.Manipulador.Requisicoes.Clear();

        ambiente.Servidor.Alterar(Entidades.Clientes, 2, Cenario.Base.AddHours(1), new { nome = "Ana Paula Ferreira Lima" });
        ambiente.Servidor.Adicionar(Entidades.Clientes, 6, Cenario.Base.AddHours(1).AddSeconds(1), new { tipo = "F", cpf_cnpj = "11122233396", nome = "Bruno Lima Neto", regiao_id = 1, enderecos = Array.Empty<object>() });

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.Concluida, resultado.Desfecho);
        var clientes = DaEntidade(resultado, Entidades.Clientes);
        Assert.Equal(3, clientes.Baixados); // o alterado, o novo e o último de antes, que cai na sobreposição de 5 minutos
        Assert.Equal(SituacaoDaEntidade.Ok, clientes.Situacao);
        Assert.All(Entidades.Todas.Where(e => e != Entidades.Clientes), e => Assert.Equal(0, DaEntidade(resultado, e).Baixados));
        Assert.Equal("Ana Paula Ferreira Lima", ambiente.Catalogo.ObterCliente(2)!.Nome);
        Assert.NotNull(ambiente.Catalogo.ObterCliente(6));
        Assert.Equal(6, Contar(ambiente, "clientes"));

        var delta = Assert.Single(ambiente.Deltas(Entidades.Clientes));
        Assert.Contains("desde=2026-11-30T10%3A45%3A00.000000Z", delta.Consulta, StringComparison.Ordinal);
        Assert.Empty(ambiente.ListasDeIds(Entidades.Clientes));
        Assert.Empty(ambiente.Deltas(Entidades.Produtos));
    }

    [Fact]
    public async Task Sobreposicao_de_5_minutos_regrava_item_com_updated_at_logo_antes_da_marca_sem_duplicar_e_sem_reconciliar()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();
        ambiente.Nucleo.Manipulador.Requisicoes.Clear();

        // A marca de clientes é 10:50:00. Uma transação lenta grava agora o cliente 6 com updated_at 10:48:00 (dois minutos antes da marca):
        // a versão do manifesto não muda, só o total, e um delta sem sobreposição não o veria (ele só apareceria pela reconciliação).
        ambiente.Servidor.Adicionar(Entidades.Clientes, 6, Cenario.Base.AddMinutes(48), new { tipo = "F", cpf_cnpj = "11122233396", nome = "Carla Mendes", regiao_id = 1, enderecos = Array.Empty<object>() });

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        var delta = Assert.Single(ambiente.Deltas(Entidades.Clientes));
        Assert.Contains("desde=2026-11-30T10%3A45%3A00.000000Z", delta.Consulta, StringComparison.Ordinal);
        Assert.Empty(ambiente.ListasDeIds(Entidades.Clientes));
        Assert.NotNull(ambiente.Catalogo.ObterCliente(6));
        Assert.Equal(6, Contar(ambiente, "clientes"));
        Assert.Equal(1, Contar(ambiente, "clientes", "id = 6"));
        Assert.Equal(SituacaoDaEntidade.Ok, DaEntidade(resultado, Entidades.Clientes).Situacao);
        Assert.Equal(0, DaEntidade(resultado, Entidades.Clientes).Removidos);
        Assert.Equal(2, DaEntidade(resultado, Entidades.Clientes).Baixados); // o cliente 6 e o 5, que também cai na janela
    }

    [Fact]
    public async Task Marca_so_avanca_depois_do_delta_inteiro_falha_na_pagina_3_deixa_a_marca_antiga_e_as_paginas_1_e_2_gravadas()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync(cenarioPadrao: false);
        Cenario.Padrao(ambiente.Servidor);
        Cenario.Clientes(ambiente.Servidor, 6, 10);
        ambiente.Servidor.LimiteMaximoDaPagina = 2;
        ambiente.Servidor.FalharNaPagina(Entidades.Clientes, 3);

        var primeiro = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.SemConexao, primeiro.Desfecho);
        Assert.Equal(4, Contar(ambiente, "clientes"));
        var estado = Estado(ambiente, Entidades.Clientes);
        Assert.Null(estado.MarcaLocal);
        Assert.Equal(SituacaoDaEntidade.Nunca, estado.Situacao);
        Assert.Equal(SituacaoDaEntidade.Ok, Estado(ambiente, Entidades.Empresas).Situacao);
        Assert.Equal(SituacaoDaEntidade.Nunca, Estado(ambiente, Entidades.Produtos).Situacao);
        Assert.Equal(0, Contar(ambiente, "produtos"));

        var segundo = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.Concluida, segundo.Desfecho);
        Assert.Equal(10, Contar(ambiente, "clientes"));
        Assert.Equal(4, Contar(ambiente, "produtos"));
        Assert.Equal(SituacaoDaEntidade.Ok, Estado(ambiente, Entidades.Clientes).Situacao);
        Assert.NotNull(Estado(ambiente, Entidades.Clientes).MarcaLocal);
    }

    [Fact]
    public async Task Falha_no_delta_com_marca_existente_mantem_a_marca_antiga_e_o_proximo_ciclo_completa()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();
        var marcaAntiga = Estado(ambiente, Entidades.Clientes).MarcaLocal;
        Cenario.Clientes(ambiente.Servidor, 20, 24, "Novo");
        ambiente.Servidor.LimiteMaximoDaPagina = 2;
        ambiente.Servidor.FalharNaPagina(Entidades.Clientes, 3); // páginas do delta: 2 (clientes 5 e 20), 3 (21 e 22, falha), 4 (23 e 24)

        var falhou = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.SemConexao, falhou.Desfecho);
        Assert.Equal(marcaAntiga, Estado(ambiente, Entidades.Clientes).MarcaLocal);
        Assert.Equal(6, Contar(ambiente, "clientes"));

        var completou = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.Concluida, completou.Desfecho);
        Assert.Equal(10, Contar(ambiente, "clientes"));
        Assert.NotEqual(marcaAntiga, Estado(ambiente, Entidades.Clientes).MarcaLocal);
    }

    [Fact]
    public async Task Exclusao_fisica_no_servidor_e_detectada_pela_contagem_e_removida_pela_reconciliacao()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();
        ambiente.Nucleo.Manipulador.Requisicoes.Clear();
        ambiente.Servidor.Remover(Entidades.Clientes, 3);
        ambiente.Servidor.Remover(Entidades.Clientes, 1);

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        var clientes = DaEntidade(resultado, Entidades.Clientes);
        Assert.Equal(2, clientes.Removidos);
        Assert.Equal(SituacaoDaEntidade.Ok, clientes.Situacao);
        Assert.Null(ambiente.Catalogo.ObterCliente(3));
        Assert.Null(ambiente.Catalogo.ObterCliente(1));
        Assert.Equal(3, Contar(ambiente, "clientes"));
        Assert.Equal(2, Contar(ambiente, "cliente_enderecos"));
        Assert.Single(ambiente.ListasDeIds(Entidades.Clientes));
        Assert.Empty(ambiente.ListasDeIds(Entidades.Produtos));
    }

    [Fact]
    public async Task Perda_de_escopo_remove_o_cliente_que_sumiu_da_lista_de_ids()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();
        ambiente.Servidor.TirarDoEscopo(Entidades.Clientes, 4);

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(1, DaEntidade(resultado, Entidades.Clientes).Removidos);
        Assert.Null(ambiente.Catalogo.ObterCliente(4));
        Assert.Equal(4, Contar(ambiente, "clientes"));
        Assert.DoesNotContain(ambiente.Catalogo.BuscarClientes("padaria"), c => c.Id == 4);
    }

    [Fact]
    public async Task Reconciliacao_baixa_por_ids_o_que_o_delta_perdeu()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();
        ambiente.Nucleo.Manipulador.Requisicoes.Clear();

        // updated_at muito antigo (fora da sobreposição): o delta não o traz, só a contagem denuncia.
        ambiente.Servidor.Adicionar(Entidades.Clientes, 7, Cenario.Base.AddDays(-3), new { tipo = "F", cpf_cnpj = "99988877700", nome = "Davi Antigo", regiao_id = 1, enderecos = Array.Empty<object>() });

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        var clientes = DaEntidade(resultado, Entidades.Clientes);
        Assert.Equal(SituacaoDaEntidade.Ok, clientes.Situacao);
        Assert.Equal(2, clientes.Baixados); // o último de antes, que cai na sobreposição, e o cliente 7, que só veio pela reconciliação
        Assert.NotNull(ambiente.Catalogo.ObterCliente(7));
        Assert.Single(ambiente.ListasDeIds(Entidades.Clientes));
        Assert.Contains(ambiente.Chamadas(Entidades.Clientes), c => c.Consulta.Contains("ids=7", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Reconciliacao_baixa_os_ids_em_lotes_de_200()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync(cenarioPadrao: false);
        Cenario.Padrao(ambiente.Servidor);
        await ambiente.Sincronizador.SincronizarAsync();
        ambiente.Nucleo.Manipulador.Requisicoes.Clear();
        for (var numero = 1000; numero < 1450; numero++)
        {
            ambiente.Servidor.Adicionar(Entidades.Clientes, numero, Cenario.Base.AddDays(-5), new { tipo = "F", cpf_cnpj = "1", nome = $"Antigo {numero}", regiao_id = 1, enderecos = Array.Empty<object>() });
        }

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.Concluida, resultado.Desfecho);
        Assert.Equal(455, Contar(ambiente, "clientes"));
        var lotes = ambiente.Chamadas(Entidades.Clientes).Where(c => c.Consulta.Contains("ids=", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, lotes.Count);
        Assert.All(lotes, lote => Assert.True(lote.Consulta[(lote.Consulta.IndexOf("ids=", StringComparison.Ordinal) + 4)..].Split(',').Length <= 200));
    }

    [Fact]
    public async Task Item_inativo_e_gravado_como_inativo_some_da_busca_mas_continua_no_banco()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();
        ambiente.Nucleo.Manipulador.Requisicoes.Clear();
        ambiente.Servidor.Alterar(Entidades.Clientes, 4, Cenario.Base.AddHours(1), ativo: false);
        ambiente.Servidor.Alterar(Entidades.Produtos, 2, Cenario.Base.AddHours(1), ativo: false);

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(SituacaoDaEntidade.Ok, DaEntidade(resultado, Entidades.Clientes).Situacao);
        Assert.Empty(ambiente.ListasDeIds(Entidades.Clientes));
        Assert.Empty(ambiente.BuscarClientesPorTexto("padaria"));
        Assert.Single(ambiente.Catalogo.BuscarClientes("padaria", incluirInativos: true));
        Assert.False(ambiente.Catalogo.ObterCliente(4)!.Ativo);
        Assert.Equal(4, Contar(ambiente, "clientes", "ativo = 1"));
        Assert.Equal(5, Contar(ambiente, "clientes"));
        Assert.Empty(ambiente.Catalogo.BuscarProdutos("acucar"));
        Assert.False(ambiente.Catalogo.ObterProduto(2)!.Ativo);
    }

    [Fact]
    public async Task Entidade_que_continua_divergente_vira_divergente_sem_apagar_nada_e_se_cura_no_ciclo_seguinte()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();
        ambiente.Nucleo.Manipulador.Requisicoes.Clear();
        var novo = ambiente.Servidor.Adicionar(Entidades.Clientes, 8, Cenario.Base.AddDays(-2), new { tipo = "F", cpf_cnpj = "55566677788", nome = "Elisa Inconsistente", regiao_id = 1, enderecos = Array.Empty<object>() });
        novo.NaoServirPorIds = true;

        var divergente = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.Concluida, divergente.Desfecho);
        Assert.True(divergente.HaDivergencia);
        Assert.Equal(SituacaoDaEntidade.Divergente, DaEntidade(divergente, Entidades.Clientes).Situacao);
        Assert.Equal(0, DaEntidade(divergente, Entidades.Clientes).Removidos);
        Assert.Equal(5, Contar(ambiente, "clientes"));
        Assert.Equal(SituacaoDaEntidade.Divergente, Estado(ambiente, Entidades.Clientes).Situacao);
        var resumo = ambiente.Status.Resumo();
        Assert.Equal(["clientes"], resumo.Divergentes);
        Assert.Equal("Divergente", resumo.De(Entidades.Clientes).Texto);

        novo.NaoServirPorIds = false;
        ambiente.Nucleo.Relogio.Avancar(TimeSpan.FromMinutes(10));
        var curado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(SituacaoDaEntidade.Ok, DaEntidade(curado, Entidades.Clientes).Situacao);
        Assert.Equal(6, Contar(ambiente, "clientes"));
        Assert.Empty(ambiente.Status.Resumo().Divergentes);
    }

    [Fact]
    public async Task Servidor_que_muda_entre_o_manifesto_e_a_lista_de_ids_nao_gera_divergencia_falsa()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();

        // O manifesto (lido antes) diz total 6, mas quando a lista de ids é lida o servidor já tem 7: o banco local bate com a lista, então fica ok.
        ambiente.Servidor.Adicionar(Entidades.Clientes, 9, Cenario.Base.AddDays(-2), new { tipo = "F", cpf_cnpj = "1", nome = "Fabio Atrasado", regiao_id = 1, enderecos = Array.Empty<object>() });
        ambiente.Servidor.Adicionar(Entidades.Clientes, 10, Cenario.Base.AddDays(-2), new { tipo = "F", cpf_cnpj = "2", nome = "Gil Atrasado", regiao_id = 1, enderecos = Array.Empty<object>() });
        ambiente.Servidor.TotalForcadoNoManifesto[Entidades.Clientes] = 6;

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        var clientes = DaEntidade(resultado, Entidades.Clientes);
        Assert.Equal(SituacaoDaEntidade.Ok, clientes.Situacao);
        Assert.Equal(7, Contar(ambiente, "clientes"));
    }

    [Fact]
    public async Task Tipo_de_cobranca_tem_empresas_e_planos_refeitos_a_cada_delta()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();

        var antes = ambiente.Catalogo.ListarTiposDeCobranca();
        Assert.Equal([1L], antes.Single(t => t.Id == 1).PlanoIds);
        Assert.Empty(antes.Single(t => t.Id == 1).EmpresaIds);
        Assert.True(antes.Single(t => t.Id == 1).PermiteEmpresa(2));
        Assert.Equal([1L], antes.Single(t => t.Id == 2).EmpresaIds);
        Assert.False(antes.Single(t => t.Id == 2).PermiteEmpresa(2));
        Assert.Equal([1L, 2L], antes.Single(t => t.Id == 2).PlanoIds);

        ambiente.Servidor.Alterar(Entidades.TiposCobranca, 2, Cenario.Base.AddHours(1), new { empresa_ids = new long[] { 1, 2 }, plano_ids = new long[] { 2 } });
        ambiente.Servidor.Alterar(Entidades.TiposCobranca, 1, Cenario.Base.AddHours(1), new { empresa_ids = new long[] { 2 }, plano_ids = Array.Empty<long>() });
        await ambiente.Sincronizador.SincronizarAsync();

        var depois = ambiente.Catalogo.ListarTiposDeCobranca();
        Assert.Equal([1L, 2L], depois.Single(t => t.Id == 2).EmpresaIds);
        Assert.Equal([2L], depois.Single(t => t.Id == 2).PlanoIds);
        Assert.True(depois.Single(t => t.Id == 2).PermiteEmpresa(2));
        Assert.Equal([2L], depois.Single(t => t.Id == 1).EmpresaIds);
        Assert.Empty(depois.Single(t => t.Id == 1).PlanoIds);
        Assert.Equal(3, Contar(ambiente, "tipo_cobranca_empresas"));
        Assert.Equal(1, Contar(ambiente, "tipo_cobranca_planos"));
    }

    [Fact]
    public async Task Endereco_do_cliente_e_refeito_quando_o_cliente_muda()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();

        ambiente.Servidor.Alterar(
            Entidades.Clientes,
            1,
            Cenario.Base.AddHours(1),
            new { enderecos = new object[] { new { id = 101, apelido = "Entrega", logradouro = "Rua Nova", numero = "9", bairro = "Centro", cidade = "Manacapuru", uf = "AM", cep = "69400000" } } });
        await ambiente.Sincronizador.SincronizarAsync();

        var cliente = ambiente.Catalogo.ObterCliente(1)!;
        var endereco = Assert.Single(cliente.Enderecos);
        Assert.Equal("Rua Nova", endereco.Logradouro);
        Assert.Equal("Manacapuru", endereco.Cidade);
    }

    [Fact]
    public async Task Resposta_401_no_ciclo_marca_a_sessao_vencida_sem_apagar_nada()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        ambiente.Servidor.ForcarResposta(Entidades.Clientes, HttpStatusCode.Unauthorized, "{\"message\":\"Unauthenticated.\"}");

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.SessaoVencida, resultado.Desfecho);
        Assert.Equal("Sua sessão venceu. Entre de novo para sincronizar.", resultado.Mensagem);
        Assert.True(ambiente.Nucleo.Sessao.SessaoAtual!.Vencida);
        Assert.Equal(Ambiente.TokenDeTeste, ambiente.Nucleo.Cofre.Ler("token"));
        Assert.Equal(2, Contar(ambiente, "empresas"));
        Assert.Equal(0, Contar(ambiente, "clientes"));
        Assert.Equal(SituacaoDaEntidade.Ok, Estado(ambiente, Entidades.Empresas).Situacao);
        Assert.Equal("Ana Souza", ambiente.Nucleo.Sessao.SessaoAtual.UsuarioNome);
    }

    [Fact]
    public async Task Com_cadastros_ja_baixados_o_401_nao_apaga_os_dados_locais()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();
        ambiente.Servidor.ForcarResposta("manifesto", HttpStatusCode.Unauthorized, "{}");

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.SessaoVencida, resultado.Desfecho);
        Assert.Equal(5, Contar(ambiente, "clientes"));
        Assert.Equal(8, Contar(ambiente, "precos"));

        var seguinte = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.SessaoVencida, seguinte.Desfecho);
        Assert.Equal(5, Contar(ambiente, "clientes"));
    }

    [Fact]
    public async Task Sem_a_permissao_de_pedidos_de_venda_nao_sincroniza_e_nao_chama_o_servidor()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync(entrar: false);
        ambiente.Nucleo.Manipulador.Responder(
            "GET",
            "/api/mobile/v1/me",
            HttpStatusCode.OK,
            "{\"usuario\":{\"id\":7,\"nome\":\"Ana Souza\",\"email\":\"ana@demonstracao.test\"},\"tenant\":{\"id\":\"loja-demo\",\"nome\":\"Loja Demonstração\"},\"permissoes\":[\"tenant.pedidos-venda.ver\"]}");
        await ambiente.Nucleo.EntrarComoAnaAsync();
        ambiente.Nucleo.Manipulador.Requisicoes.Clear();

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.SemPermissao, resultado.Desfecho);
        Assert.Equal("Sua conta não tem permissão para montar pedidos de venda.", resultado.Mensagem);
        Assert.Empty(ambiente.Chamadas());
        Assert.Equal(0, Contar(ambiente, "empresas"));
    }

    [Fact]
    public async Task Resposta_403_do_servidor_vira_sem_permissao()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        ambiente.Servidor.ForcarResposta("manifesto", HttpStatusCode.Forbidden, "{\"message\":\"This action is unauthorized.\"}");

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.SemPermissao, resultado.Desfecho);
        Assert.Equal("Sua conta não tem permissão para montar pedidos de venda.", resultado.Mensagem);
        Assert.False(ambiente.Nucleo.Sessao.SessaoAtual!.Vencida);
    }

    [Fact]
    public async Task Sem_sessao_ou_com_sessao_vencida_nao_chama_o_servidor()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync(entrar: false);

        var semSessao = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.SemSessao, semSessao.Desfecho);
        Assert.Empty(ambiente.Chamadas());

        await ambiente.Nucleo.EntrarComoAnaAsync();
        ambiente.Nucleo.Manipulador.Responder("GET", "/api/mobile/v1/me", HttpStatusCode.Unauthorized, "{}");
        await ambiente.Nucleo.Sessao.AtualizarPerfilAsync();
        ambiente.Nucleo.Manipulador.Requisicoes.Clear();

        var vencida = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.SessaoVencida, vencida.Desfecho);
        Assert.Empty(ambiente.Chamadas());
    }

    [Fact]
    public async Task Sem_rede_o_ciclo_devolve_sem_conexao_sem_lancar_e_nada_e_apagado()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();
        ambiente.Nucleo.Manipulador.SemRede = true;

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.SemConexao, resultado.Desfecho);
        Assert.Equal("Sem conexão com o servidor.", resultado.Mensagem);
        Assert.Equal(5, Contar(ambiente, "clientes"));
        Assert.False(ambiente.Nucleo.Sessao.SessaoAtual!.Vencida);
    }

    [Fact]
    public async Task Erro_do_servidor_no_delta_devolve_erro_e_preserva_o_que_ja_estava_gravado()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();
        ambiente.Servidor.Alterar(Entidades.Clientes, 2, Cenario.Base.AddHours(1), new { nome = "Ana Mudou" });
        ambiente.Servidor.ForcarResposta(Entidades.Clientes, HttpStatusCode.InternalServerError, "{\"message\":\"Server Error\"}");

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.Erro, resultado.Desfecho);
        Assert.Equal("O servidor não conseguiu atender agora. Tente novamente em instantes.", resultado.Mensagem);
        Assert.Equal("Ana Paula Ferreira", ambiente.Catalogo.ObterCliente(2)!.Nome);
        Assert.Equal(5, Contar(ambiente, "clientes"));
    }

    [Fact]
    public async Task Item_que_o_aplicativo_nao_entende_vira_erro_sem_gravar_a_pagina()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync(cenarioPadrao: false);
        ambiente.Servidor.Adicionar(Entidades.Empresas, 1, Cenario.Base, new { razao_social = "Loja Demonstração Matriz Ltda" });
        ambiente.Nucleo.Manipulador.Responder(
            "GET",
            "/api/mobile/v1/sincronizacao/regioes",
            HttpStatusCode.OK,
            "{\"data\":[{\"nome\":\"Sem id\",\"acres_desc\":\"0.00\"}],\"meta\":{\"proximo_cursor\":null}}");
        ambiente.Servidor.Adicionar(Entidades.Regioes, 1, Cenario.Base, new { nome = "Capital", acres_desc = "0.00" });

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.Erro, resultado.Desfecho);
        Assert.Equal("O servidor devolveu dados que o aplicativo não entendeu.", resultado.Mensagem);
        Assert.Equal(0, Contar(ambiente, "regioes"));
        Assert.Equal(1, Contar(ambiente, "empresas"));
    }

    [Fact]
    public async Task Um_segundo_pedido_durante_o_ciclo_devolve_ja_em_andamento_sem_esperar_nem_chamar_o_servidor()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        var pausa = ambiente.Servidor.PausarNaPagina(Entidades.Clientes, 1);

        var primeiro = ambiente.Sincronizador.SincronizarAsync();
        await pausa.Chegou.WaitAsync(TimeSpan.FromSeconds(10));
        var manifestosAntes = ambiente.Chamadas().Count(c => c.Caminho.EndsWith("/manifesto", StringComparison.Ordinal));

        var segundo = await ambiente.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.JaEmAndamento, segundo.Desfecho);
        Assert.Equal(manifestosAntes, ambiente.Chamadas().Count(c => c.Caminho.EndsWith("/manifesto", StringComparison.Ordinal)));

        pausa.Liberar();
        var concluido = await primeiro.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(DesfechoDaSincronizacao.Concluida, concluido.Desfecho);
        Assert.Equal(5, Contar(ambiente, "clientes"));

        var depois = await ambiente.Sincronizador.SincronizarAsync();
        Assert.Equal(DesfechoDaSincronizacao.Concluida, depois.Desfecho);
    }

    [Fact]
    public async Task Cancelar_o_ciclo_devolve_cancelada_e_deixa_o_que_ja_foi_gravado()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        var pausa = ambiente.Servidor.PausarNaPagina(Entidades.Clientes, 1);
        using var cancelamento = new CancellationTokenSource();

        var ciclo = ambiente.Sincronizador.SincronizarAsync(cancelamento: cancelamento.Token);
        await pausa.Chegou.WaitAsync(TimeSpan.FromSeconds(10));
        await cancelamento.CancelAsync();
        var resultado = await ciclo.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(DesfechoDaSincronizacao.Cancelada, resultado.Desfecho);
        Assert.Equal(2, Contar(ambiente, "empresas"));
        Assert.Equal(0, Contar(ambiente, "clientes"));
        Assert.Equal(SituacaoDaEntidade.Nunca, Estado(ambiente, Entidades.Clientes).Situacao);
    }

    [Fact]
    public async Task O_progresso_informa_a_entidade_a_quantidade_e_o_total_da_carga_inicial()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync(cenarioPadrao: false);
        Cenario.Padrao(ambiente.Servidor);
        Cenario.Clientes(ambiente.Servidor, 6, 10);
        ambiente.Servidor.LimiteMaximoDaPagina = 2;
        var avisos = new System.Collections.Generic.List<ProgressoDaSincronizacao>();

        await ambiente.Sincronizador.SincronizarAsync(new ProgressoSincrono(avisos.Add));

        Assert.Equal(FaseDaSincronizacao.Manifesto, avisos[0].Fase);
        var deClientes = avisos.Where(a => a.Entidade == Entidades.Clientes && a.Fase == FaseDaSincronizacao.Baixando).ToList();
        Assert.Equal([2, 4, 6, 8, 10], deClientes.Select(a => a.Baixados).ToArray());
        Assert.All(deClientes, a => Assert.Equal(10, a.Total));
        Assert.Equal("Sincronizando clientes 4 de 10", deClientes[1].Texto);
        Assert.Equal("Verificando atualizações", avisos[0].Texto);
    }

    [Fact]
    public async Task No_delta_o_progresso_nao_promete_total()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        await ambiente.Sincronizador.SincronizarAsync();
        ambiente.Servidor.Alterar(Entidades.Clientes, 2, Cenario.Base.AddHours(1), new { nome = "Ana Mudou" });
        var avisos = new System.Collections.Generic.List<ProgressoDaSincronizacao>();

        await ambiente.Sincronizador.SincronizarAsync(new ProgressoSincrono(avisos.Add));

        var aviso = Assert.Single(avisos, a => a.Fase == FaseDaSincronizacao.Baixando);
        Assert.Null(aviso.Total);
        Assert.Equal("Atualizando clientes", aviso.Texto);
    }

    [Fact]
    public async Task O_token_nao_aparece_no_resultado_nem_no_banco_dos_cadastros()
    {
        using var ambiente = await AmbienteDeCadastros.CriarAsync();
        ambiente.Servidor.ForcarResposta(Entidades.Produtos, HttpStatusCode.InternalServerError, "{\"message\":\"" + Ambiente.TokenDeTeste + "\"}");

        var resultado = await ambiente.Sincronizador.SincronizarAsync();

        Assert.DoesNotContain(Ambiente.TokenDeTeste, resultado.Mensagem ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain(Ambiente.TokenDeTeste, resultado.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Ambiente.TokenDeTeste, System.Text.Encoding.Latin1.GetString(LeituraDeArquivoDoBanco.LerBytes(ambiente.Nucleo.Banco.CaminhoDoArquivo)), StringComparison.Ordinal);
    }

    private sealed class ProgressoSincrono(Action<ProgressoDaSincronizacao> tratador) : IProgress<ProgressoDaSincronizacao>
    {
        public void Report(ProgressoDaSincronizacao value) => tratador(value);
    }
}
