using System;
using System.Linq;
using System.Net;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Pedidos;

using Xunit;

namespace Opusdom.Desktop.Core.Testes;

/// <summary>O envio dos clientes cadastrados offline: idempotência, promoção do id, vínculo por CPF/CNPJ, recusas e falhas de rede.</summary>
public sealed class EnviadorDeClientesTestes
{
    private static AcaoDoServidor.Responder Erro(HttpStatusCode status, string json = "{}", params (string Nome, string Valor)[] cabecalhos) => new(status, json, cabecalhos);

    private static AcaoDoServidor.Responder Recusa422(string campo, string mensagem) =>
        Erro((HttpStatusCode)422, $$$"""{"message":"{{{mensagem}}}","errors":{"{{{campo}}}":["{{{mensagem}}}"]}}""");

    private static long ClienteDoPedido(AmbienteDeEnvio ambiente, Guid id) => ambiente.Repositorio.Obter(id)!.ClienteId!.Value;

    private static long? EnderecoDoPedido(AmbienteDeEnvio ambiente, Guid id) => ambiente.Repositorio.Obter(id)!.ClienteEnderecoId;

    [Fact]
    public async Task Cadastra_com_a_chave_igual_ao_uuid_e_o_corpo_do_montador_e_promove_o_id_em_clientes_enderecos_e_pedidos()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, uuid, enderecoLocal) = ambiente.CadastrarCliente();
        var rascunho = ambiente.Repositorio.Salvar(ambiente.Pedidos.PedidoValido() with { ClienteId = idLocal, ClienteEnderecoId = enderecoLocal });
        var fechado = ambiente.FecharPara(idLocal, enderecoLocal);
        var recusado = ambiente.FecharPara(idLocal, enderecoLocal);
        ambiente.Pedidos.ExecutarSql($"UPDATE pedidos_locais SET situacao = 'recusado' WHERE id = '{recusado.Id}';");
        var corpoEsperado = MontadorDoCorpoDoClienteNovo.Montar(ClientesDeTeste.Valido());

        var resultado = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.Concluido, resultado.Desfecho);
        Assert.Equal(1, resultado.Cadastrados);
        var enviado = Assert.Single(resultado.Clientes);
        Assert.Equal(SituacaoDoEnvioDoCliente.Cadastrado, enviado.Situacao);
        Assert.Equal(7001, enviado.IdServidor);

        // O servidor recebeu uma chamada só, com a chave do cadastro e o corpo do montador.
        var requisicao = Assert.Single(ambiente.Clientes.Recebidas);
        Assert.Equal(uuid.ToString("D"), requisicao.Cabecalhos["Idempotency-Key"]);
        Assert.Equal("Bearer " + Ambiente.TokenDeTeste, requisicao.Cabecalhos["Authorization"]);
        Assert.True(JsonNode.DeepEquals(corpoEsperado, JsonNode.Parse(requisicao.Corpo)));

        // O id local sumiu e o cliente real, com o endereço que o servidor guardou, ocupa o lugar dele.
        var pendente = ambiente.ClientesPendentes.Obter(uuid)!;
        Assert.Equal(SituacaoDoClientePendente.Cadastrado, pendente.Situacao);
        Assert.Equal(7001, pendente.IdServidor);
        Assert.Null(ambiente.Cadastros!.Catalogo.ObterCliente(idLocal));
        var real = ambiente.Cadastros.Catalogo.ObterCliente(7001)!;
        Assert.Equal("Maria das Dores Lima", real.Nome);
        var enderecoReal = Assert.Single(real.Enderecos);
        Assert.Equal(800_000 + 7001, enderecoReal.Id);
        Assert.Equal(0, ambiente.Pedidos.Escalar("SELECT COUNT(*) FROM clientes WHERE id < 0;"));
        Assert.Equal(0, ambiente.Pedidos.Escalar("SELECT COUNT(*) FROM cliente_enderecos WHERE id < 0;"));

        // Os pedidos de qualquer situação passaram para o id real e para o endereço real.
        foreach (var id in new[] { rascunho.Id, fechado.Id, recusado.Id })
        {
            Assert.Equal(7001, ClienteDoPedido(ambiente, id));
            Assert.Equal(800_000 + 7001, EnderecoDoPedido(ambiente, id));
        }

        Assert.Equal(SituacaoDoPedido.Recusado, ambiente.SituacaoDe(recusado.Id));
        Assert.Equal(SituacaoDoPedido.Rascunho, ambiente.SituacaoDe(rascunho.Id));
        Assert.Equal(0, ambiente.ClientesPendentes.ContarNaoEnviados());
    }

    [Fact]
    public async Task Dois_ciclos_seguidos_nao_duplicam_o_cadastro()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        ambiente.CadastrarCliente();

        await ambiente.EnviadorDeClientes.EnviarPendentesAsync();
        var segundo = await ambiente.EnviadorDeClientes.EnviarPendentesAsync(ignorarEspera: true);

        Assert.Empty(segundo.Clientes);
        Assert.Single(ambiente.Clientes.Recebidas);
        Assert.Equal(1, ambiente.Clientes.Criados);
    }

    [Fact]
    public async Task A_resposta_perdida_depois_de_criar_reenvia_com_a_mesma_chave_e_o_servidor_reconhece_sem_duplicar()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, uuid, _) = ambiente.CadastrarCliente();
        ambiente.Clientes.Enfileirar(new AcaoDoServidor.QuedaDepoisDeCriar());

        var primeiro = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.SemConexao, primeiro.Desfecho);
        var adiado = ambiente.ClientesPendentes.Obter(uuid)!;
        Assert.Equal(SituacaoDoClientePendente.Pendente, adiado.Situacao);
        Assert.Equal(1, adiado.Tentativas);
        Assert.Equal(ambiente.Relogio.GetUtcNow() + TimeSpan.FromSeconds(30), adiado.ProximaTentativaEm);
        Assert.Equal(1, ambiente.Clientes.Criados);

        var segundo = await ambiente.EnviadorDeClientes.EnviarPendentesAsync(ignorarEspera: true);

        Assert.Equal(DesfechoDoEnvio.Concluido, segundo.Desfecho);
        Assert.Equal(1, ambiente.Clientes.Criados);
        Assert.Equal([uuid.ToString("D"), uuid.ToString("D")], ambiente.Clientes.Chaves);
        Assert.Equal(SituacaoDoClientePendente.Cadastrado, ambiente.ClientesPendentes.Obter(uuid)!.Situacao);
        Assert.Null(ambiente.Cadastros!.Catalogo.ObterCliente(idLocal));
        Assert.NotNull(ambiente.Cadastros.Catalogo.ObterCliente(7001));
    }

    [Fact]
    public async Task O_app_que_caiu_depois_de_gravar_enviando_reenvia_com_a_mesma_chave_sem_gastar_tentativa()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (_, uuid, _) = ambiente.CadastrarCliente();
        Assert.True(ambiente.ClientesPendentes.MarcarEnviando(uuid));
        Assert.Equal(SituacaoDoClientePendente.Enviando, ambiente.ClientesPendentes.Obter(uuid)!.Situacao);

        var resultado = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();

        Assert.Equal(1, resultado.Cadastrados);
        Assert.Equal(uuid.ToString("D"), Assert.Single(ambiente.Clientes.Chaves));
        Assert.Equal(0, ambiente.ClientesPendentes.Obter(uuid)!.Tentativas);
    }

    [Fact]
    public async Task O_cliente_antigo_sai_primeiro_e_cada_um_ganha_o_proprio_id_do_servidor()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var primeiro = ambiente.CadastrarCliente(ClientesDeTeste.Valido());
        var segundo = ambiente.CadastrarCliente(ClientesDeTeste.ValidoPj());

        var resultado = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();

        Assert.Equal(2, resultado.Cadastrados);
        Assert.Equal([primeiro.Uuid.ToString("D"), segundo.Uuid.ToString("D")], ambiente.Clientes.Chaves);
        Assert.Equal(7001, ambiente.ClientesPendentes.Obter(primeiro.Uuid)!.IdServidor);
        Assert.Equal(7002, ambiente.ClientesPendentes.Obter(segundo.Uuid)!.IdServidor);
    }

    [Fact]
    public async Task Cpf_repetido_ja_baixado_vincula_ao_cadastro_existente_sem_consultar_o_servidor()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, uuid, enderecoLocal) = ambiente.CadastrarCliente();
        var pedido = ambiente.FecharPara(idLocal, enderecoLocal);

        // O mesmo CPF foi cadastrado por outra pessoa e já chegou na carga deste computador, depois de o vendedor digitar o dele.
        ambiente.Clientes.JaExiste(ClientesDeTeste.CpfNovo, "Maria D. Lima (cadastro antigo)", 7500, naSincronizacao: true);
        await ambiente.Cadastros!.Sincronizador.SincronizarAsync();
        Assert.NotNull(ambiente.Cadastros.Catalogo.ObterCliente(7500));

        var resultado = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.Concluido, resultado.Desfecho);
        Assert.Equal(1, resultado.Vinculados);
        Assert.Equal(0, resultado.Recusados);
        var vinculado = Assert.Single(resultado.Clientes);
        Assert.Equal(SituacaoDoEnvioDoCliente.Vinculado, vinculado.Situacao);
        Assert.Equal(7500, vinculado.IdServidor);
        Assert.Equal("O cliente Maria D. Lima (cadastro antigo) já estava cadastrado. Os pedidos foram vinculados a ele.", vinculado.Mensagem);
        Assert.Empty(ambiente.Clientes.Buscas);
        Assert.Equal(0, ambiente.Clientes.Criados);

        var pendente = ambiente.ClientesPendentes.Obter(uuid)!;
        Assert.Equal(SituacaoDoClientePendente.Vinculado, pendente.Situacao);
        Assert.Equal(7500, pendente.IdServidor);
        Assert.Equal(vinculado.Mensagem, pendente.UltimoErro);
        Assert.Null(ambiente.Cadastros.Catalogo.ObterCliente(idLocal));
        Assert.Equal(7500, ClienteDoPedido(ambiente, pedido.Id));
        Assert.Equal(900_000 + 7500, EnderecoDoPedido(ambiente, pedido.Id));
        Assert.Equal(0, ambiente.ClientesPendentes.ContarNaoEnviados());
    }

    [Fact]
    public async Task Cpf_repetido_que_o_computador_ainda_nao_tem_e_achado_pela_consulta_ao_servidor_e_baixado()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, uuid, enderecoLocal) = ambiente.CadastrarCliente();
        var pedido = ambiente.FecharPara(idLocal, enderecoLocal);
        ambiente.Clientes.JaExiste(ClientesDeTeste.CpfNovo, "Maria D. Lima (cadastro antigo)", 7600, naSincronizacao: true);

        var resultado = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();

        Assert.Equal(1, resultado.Vinculados);
        var busca = Assert.Single(ambiente.Clientes.Buscas);
        Assert.Equal("?busca=" + ClientesDeTeste.CpfNovo, busca.Consulta);
        Assert.Equal(7600, ambiente.ClientesPendentes.Obter(uuid)!.IdServidor);
        Assert.NotNull(ambiente.Cadastros!.Catalogo.ObterCliente(7600));
        Assert.Null(ambiente.Cadastros.Catalogo.ObterCliente(idLocal));
        Assert.Equal(7600, ClienteDoPedido(ambiente, pedido.Id));
        Assert.Equal(900_000 + 7600, EnderecoDoPedido(ambiente, pedido.Id));
    }

    [Fact]
    public async Task Cpf_repetido_que_a_consulta_nao_enxerga_mas_a_carga_traz_vincula_depois_de_baixar_o_delta()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, uuid, enderecoLocal) = ambiente.CadastrarCliente();
        var pedido = ambiente.FecharPara(idLocal, enderecoLocal);
        ambiente.Clientes.JaExiste(ClientesDeTeste.CpfNovo, "Maria D. Lima (cadastro antigo)", 7700, visivel: false, naSincronizacao: true);

        var resultado = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();

        Assert.Equal(1, resultado.Vinculados);
        Assert.Single(ambiente.Clientes.Buscas);
        Assert.Equal(7700, ambiente.ClientesPendentes.Obter(uuid)!.IdServidor);
        Assert.Equal(7700, ClienteDoPedido(ambiente, pedido.Id));
        Assert.Equal(900_000 + 7700, EnderecoDoPedido(ambiente, pedido.Id));
    }

    [Fact]
    public async Task Cpf_repetido_que_ninguem_enxerga_deixa_o_cliente_recusado_com_a_orientacao_e_o_pedido_espera()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, uuid, enderecoLocal) = ambiente.CadastrarCliente();
        var pedido = ambiente.FecharPara(idLocal, enderecoLocal);
        ambiente.Clientes.JaExiste(ClientesDeTeste.CpfNovo, "Cadastro fora do escopo da Ana", 7800, visivel: false, naSincronizacao: false);

        var resultado = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.Concluido, resultado.Desfecho);
        Assert.Equal(1, resultado.Recusados);
        var pendente = ambiente.ClientesPendentes.Obter(uuid)!;
        Assert.Equal(SituacaoDoClientePendente.Recusado, pendente.Situacao);
        Assert.Equal("CPF/CNPJ: Já existe um cadastro com este CPF/CNPJ. Escolha o cliente existente na pesquisa do pedido.", pendente.UltimoErro);
        Assert.NotNull(ambiente.Cadastros!.Catalogo.ObterCliente(idLocal));
        Assert.Equal(idLocal, ClienteDoPedido(ambiente, pedido.Id));
        Assert.Equal(1, ambiente.ClientesPendentes.ContarNaoEnviados());
    }

    [Fact]
    public async Task Outro_422_recusa_o_cliente_com_o_campo_e_o_texto_e_o_pedido_dele_espera_sem_gastar_tentativa()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, uuid, enderecoLocal) = ambiente.CadastrarCliente();
        var pedido = ambiente.FecharPara(idLocal, enderecoLocal);
        ambiente.Clientes.Enfileirar(Recusa422("email", "O e-mail já está em uso."));

        // O ciclo cadastra o cliente antes de tentar o pedido.
        var resultado = await ambiente.Agendamento.EnviarAgoraAsync();

        Assert.Equal(DesfechoDoEnvio.Concluido, resultado.Desfecho);
        var recusado = Assert.Single(resultado.Clientes);
        Assert.Equal(SituacaoDoEnvioDoCliente.Recusado, recusado.Situacao);
        Assert.Equal("E-mail: O e-mail já está em uso.", recusado.Mensagem);
        Assert.Equal(SituacaoDoClientePendente.Recusado, ambiente.ClientesPendentes.Obter(uuid)!.Situacao);

        // O pedido não foi ao servidor, continua fechado, sem tentativa gasta, com o motivo da espera.
        Assert.Equal(0, ambiente.Envios);
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
        var estado = ambiente.EstadoDe(pedido.Id);
        Assert.Equal(0, estado.Tentativas);
        Assert.Equal("Aguardando o cadastro do cliente", estado.UltimoErro);
        Assert.Equal(idLocal, ClienteDoPedido(ambiente, pedido.Id));
        Assert.True(ambiente.Repositorio.Listar().Single(item => item.Id == pedido.Id).AguardaCadastroDoCliente);
    }

    [Fact]
    public async Task O_409_de_negocio_tambem_recusa_o_cliente()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (_, uuid, _) = ambiente.CadastrarCliente();
        ambiente.Clientes.Enfileirar(Erro(HttpStatusCode.Conflict, """{"message":"Cadastro bloqueado para este documento."}"""));

        var resultado = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();

        Assert.Equal(1, resultado.Recusados);
        Assert.Equal(SituacaoDoClientePendente.Recusado, ambiente.ClientesPendentes.Obter(uuid)!.Situacao);
        Assert.Equal("Cadastro bloqueado para este documento.", ambiente.ClientesPendentes.Obter(uuid)!.UltimoErro);
    }

    [Fact]
    public async Task Idempotency_in_progress_nao_e_recusa_nem_gasta_tentativa_e_espera_a_resposta_do_servidor()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (_, uuid, _) = ambiente.CadastrarCliente();
        ambiente.Clientes.Enfileirar(Erro(HttpStatusCode.Conflict, """{"message":"Em processamento.","codigo":"idempotency_in_progress"}"""));

        var resultado = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.Concluido, resultado.Desfecho);
        var pendente = ambiente.ClientesPendentes.Obter(uuid)!;
        Assert.Equal(SituacaoDoClientePendente.Pendente, pendente.Situacao);
        Assert.Equal(0, pendente.Tentativas);
        Assert.True(pendente.ProximaTentativaEm > ambiente.Relogio.GetUtcNow());
    }

    [Fact]
    public async Task O_401_para_o_ciclo_sem_gastar_tentativa_e_sem_recusar()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (_, uuid, _) = ambiente.CadastrarCliente();
        ambiente.Clientes.Enfileirar(Erro(HttpStatusCode.Unauthorized, """{"message":"Unauthenticated."}"""));

        var resultado = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.SessaoVencida, resultado.Desfecho);
        var pendente = ambiente.ClientesPendentes.Obter(uuid)!;
        Assert.Equal(SituacaoDoClientePendente.Pendente, pendente.Situacao);
        Assert.Equal(0, pendente.Tentativas);
        Assert.Null(pendente.UltimoErro);
    }

    [Fact]
    public async Task O_403_para_o_ciclo_sem_gastar_tentativa_e_sem_recusar()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (_, uuid, _) = ambiente.CadastrarCliente();
        ambiente.Clientes.Enfileirar(Erro(HttpStatusCode.Forbidden, """{"message":"Sem permissão."}"""));

        var resultado = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.SemPermissao, resultado.Desfecho);
        Assert.Equal("Sua conta não tem permissão para cadastrar clientes.", resultado.Mensagem);
        Assert.Equal(SituacaoDoClientePendente.Pendente, ambiente.ClientesPendentes.Obter(uuid)!.Situacao);
        Assert.Equal(0, ambiente.ClientesPendentes.Obter(uuid)!.Tentativas);
    }

    [Fact]
    public async Task O_429_pausa_o_ciclo_pelo_retry_after_sem_gastar_tentativa_e_pausa_tambem_os_pedidos()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (_, uuid, _) = ambiente.CadastrarCliente();
        var pedido = ambiente.Fechar();
        ambiente.Clientes.Enfileirar(Erro((HttpStatusCode)429, """{"message":"Muitas requisições."}""", ("Retry-After", "120")));

        var resultado = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();
        var pedidos = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.LimiteDeRequisicoes, resultado.Desfecho);
        var pendente = ambiente.ClientesPendentes.Obter(uuid)!;
        Assert.Equal(0, pendente.Tentativas);
        Assert.Equal(ambiente.Relogio.GetUtcNow() + TimeSpan.FromSeconds(120), pendente.ProximaTentativaEm);

        // A pausa é do servidor, não do tipo de chamada: os pedidos também esperam.
        Assert.Equal(DesfechoDoEnvio.LimiteDeRequisicoes, pedidos.Desfecho);
        Assert.Equal(0, ambiente.Envios);
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(pedido.Id));
    }

    [Fact]
    public async Task Sem_rede_o_cliente_volta_para_a_fila_com_a_espera_crescente_e_a_mesma_chave()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (_, uuid, _) = ambiente.CadastrarCliente();
        ambiente.Clientes.Enfileirar(new AcaoDoServidor.QuedaAntes(), new AcaoDoServidor.TempoEsgotado());

        var primeiro = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();
        var segundo = await ambiente.EnviadorDeClientes.EnviarPendentesAsync(ignorarEspera: true);

        Assert.Equal(DesfechoDoEnvio.SemConexao, primeiro.Desfecho);
        Assert.Equal(DesfechoDoEnvio.SemConexao, segundo.Desfecho);
        var pendente = ambiente.ClientesPendentes.Obter(uuid)!;
        Assert.Equal(2, pendente.Tentativas);
        Assert.Equal(ambiente.Relogio.GetUtcNow() + TimeSpan.FromMinutes(1), pendente.ProximaTentativaEm);
        Assert.Equal("Sem conexão com o servidor.", pendente.UltimoErro);
        Assert.Equal([uuid.ToString("D"), uuid.ToString("D")], ambiente.Clientes.Chaves);
    }

    [Fact]
    public async Task O_ciclo_automatico_respeita_a_espera_e_o_enviar_agora_a_ignora()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        ambiente.CadastrarCliente();
        ambiente.Clientes.Enfileirar(new AcaoDoServidor.QuedaAntes());
        await ambiente.EnviadorDeClientes.EnviarPendentesAsync();

        var cedo = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();
        ambiente.Relogio.Avancar(TimeSpan.FromSeconds(31));
        var naHora = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();

        Assert.Empty(cedo.Clientes);
        Assert.Equal(1, naHora.Cadastrados);
        Assert.Equal(2, ambiente.Clientes.Recebidas.Count);
    }

    [Fact]
    public async Task O_erro_5xx_adia_o_cliente_e_tres_seguidos_param_o_ciclo()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var primeiro = ambiente.CadastrarCliente(ClientesDeTeste.Valido());
        ambiente.CadastrarCliente(ClientesDeTeste.ValidoPj());
        ambiente.CadastrarCliente(ClientesDeTeste.Valido(ClientesDeTeste.OutroCpf, "João Batista Prado"));
        ambiente.CadastrarCliente(ClientesDeTeste.ValidoPj("AB12CD34EF5602", "Comercial Tapajós Ltda"));
        ambiente.Clientes.Padrao = Erro(HttpStatusCode.InternalServerError, """{"message":"Falha."}""");

        var resultado = await ambiente.EnviadorDeClientes.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.ServidorComProblema, resultado.Desfecho);
        Assert.Equal(3, ambiente.Clientes.Recebidas.Count);
        Assert.Equal(1, ambiente.ClientesPendentes.Obter(primeiro.Uuid)!.Tentativas);
        Assert.Equal(SituacaoDoClientePendente.Pendente, ambiente.ClientesPendentes.Obter(primeiro.Uuid)!.Situacao);
    }

    [Fact]
    public async Task Sem_a_permissao_de_cadastrar_cliente_nada_e_enviado()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync();
        var cadastros = new CadastrosLocais(ambiente.Nucleo.Banco, ambiente.Nucleo.Api, ambiente.Nucleo.Sessao, ambiente.Monitor, new AgendadorFalso(), ambiente.Relogio);
        using (cadastros)
        {
            var enviador = new EnviadorDeClientes(cadastros.ClientesPendentes, cadastros.Catalogo, cadastros.Sincronizador, ambiente.Nucleo.Api, ambiente.Nucleo.Sessao, ambiente.Relogio);
            Assert.True(cadastros.ClientesPendentes.Criar(ClientesDeTeste.Valido()).Gravou);

            var resultado = await enviador.EnviarPendentesAsync();

            Assert.Equal(DesfechoDoEnvio.SemPermissao, resultado.Desfecho);
            Assert.Empty(ambiente.Clientes.Recebidas);
        }
    }

    [Fact]
    public async Task Um_pedido_com_cliente_ainda_local_nunca_vai_ao_servidor_e_depois_da_promocao_sai_no_mesmo_ciclo_com_o_id_real()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, _, enderecoLocal) = ambiente.CadastrarCliente();
        var pedido = ambiente.FecharPara(idLocal, enderecoLocal);

        var semCadastro = await ambiente.Enviador.EnviarPendentesAsync();

        Assert.Equal(DesfechoDoEnvio.Concluido, semCadastro.Desfecho);
        Assert.Equal(0, semCadastro.Enviados);
        Assert.Equal(0, ambiente.Envios);
        Assert.Equal(0, ambiente.EstadoDe(pedido.Id).Tentativas);
        Assert.Equal("Aguardando o cadastro do cliente", ambiente.EstadoDe(pedido.Id).UltimoErro);

        var completo = await ambiente.Agendamento.EnviarAgoraAsync();

        Assert.Equal(DesfechoDoEnvio.Concluido, completo.Desfecho);
        Assert.Equal(1, completo.Clientes.Count(item => item.Situacao == SituacaoDoEnvioDoCliente.Cadastrado));
        Assert.Equal(1, completo.Enviados);
        var corpo = JsonNode.Parse(Assert.Single(ambiente.Servidor.Recebidas).Corpo)!;
        Assert.Equal(7001, corpo["cliente_id"]!.GetValue<long>());
        Assert.Equal(800_000 + 7001, corpo["cliente_endereco_id"]!.GetValue<long>());
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(pedido.Id));
    }

    [Fact]
    public async Task O_pedido_de_um_cliente_real_nao_espera_o_cadastro_de_outro_cliente()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, uuid, enderecoLocal) = ambiente.CadastrarCliente();
        var aguardando = ambiente.FecharPara(idLocal, enderecoLocal);
        var normal = ambiente.Fechar();
        ambiente.Clientes.Enfileirar(Recusa422("email", "O e-mail já está em uso."));

        var resultado = await ambiente.Agendamento.EnviarAgoraAsync();

        Assert.Equal(SituacaoDoClientePendente.Recusado, ambiente.ClientesPendentes.Obter(uuid)!.Situacao);
        Assert.Equal(1, resultado.Enviados);
        Assert.Equal(SituacaoDoPedido.Enviado, ambiente.SituacaoDe(normal.Id));
        Assert.Equal(SituacaoDoPedido.Fechado, ambiente.SituacaoDe(aguardando.Id));
    }

    [Fact]
    public async Task A_promocao_que_falha_no_meio_nao_muda_nada_e_o_cliente_continua_pendente()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, uuid, enderecoLocal) = ambiente.CadastrarCliente();
        var pedido = ambiente.FecharPara(idLocal, enderecoLocal);
        Assert.True(ambiente.ClientesPendentes.MarcarEnviando(uuid));

        // Um gatilho que falha ao atualizar o pedido simula o erro no meio da transação: nada do que veio antes pode ficar.
        ambiente.Pedidos.ExecutarSql("CREATE TRIGGER falha_na_promocao BEFORE UPDATE OF cliente_id ON pedidos_locais BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var erro = Record.Exception(() => ambiente.ClientesPendentes.Promover(uuid, 7001, vincular: false));

        Assert.NotNull(erro);
        Assert.NotNull(ambiente.Cadastros!.Catalogo.ObterCliente(idLocal));
        Assert.Null(ambiente.Cadastros.Catalogo.ObterCliente(7001));
        Assert.Equal(idLocal, ClienteDoPedido(ambiente, pedido.Id));
        Assert.Equal(enderecoLocal, EnderecoDoPedido(ambiente, pedido.Id));
        Assert.Equal(1, ambiente.Pedidos.Escalar("SELECT COUNT(*) FROM cliente_enderecos WHERE id < 0;"));
        Assert.Equal(SituacaoDoClientePendente.Enviando, ambiente.ClientesPendentes.Obter(uuid)!.Situacao);
    }

    [Fact]
    public async Task A_reconciliacao_e_a_contagem_do_manifesto_ignoram_os_ids_negativos()
    {
        using var ambiente = await AmbienteDeEnvio.CriarAsync(comClientes: true);
        var (idLocal, _, _) = ambiente.CadastrarCliente();
        ambiente.Clientes.JaExiste("98765432100", "Cliente Novo do Servidor", 7900, naSincronizacao: true);

        var resultado = await ambiente.Cadastros!.Sincronizador.SincronizarAsync();

        Assert.Equal(DesfechoDaSincronizacao.Concluida, resultado.Desfecho);
        Assert.NotNull(ambiente.Cadastros.Catalogo.ObterCliente(idLocal));
        Assert.Equal(1, ambiente.Pedidos.Escalar("SELECT COUNT(*) FROM clientes WHERE id < 0;"));
        Assert.Equal(6, ambiente.Pedidos.Escalar("SELECT COUNT(*) FROM clientes WHERE id > 0;"));
        Assert.Equal(1, ambiente.Pedidos.Escalar("SELECT COUNT(*) FROM cliente_enderecos WHERE id < 0;"));
    }
}
