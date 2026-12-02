using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Dados;

namespace Opusdom.Desktop.Core.Cadastros;

/// <summary>As situações de um cliente cadastrado neste computador, como ficam em <c>clientes_pendentes.situacao</c>.</summary>
public static class SituacaoDoClientePendente
{
    /// <summary>Na fila: o servidor ainda não o cadastrou.</summary>
    public const string Pendente = "pendente";

    /// <summary>A chamada ao servidor está em curso (ou o app caiu no meio dela: volta a <see cref="Pendente"/> ao reabrir).</summary>
    public const string Enviando = "enviando";

    /// <summary>O servidor cadastrou o cliente (histórico curto).</summary>
    public const string Cadastrado = "cadastrado";

    /// <summary>O CPF/CNPJ já existia no servidor: os pedidos foram vinculados ao cadastro existente (histórico curto).</summary>
    public const string Vinculado = "vinculado";

    /// <summary>O servidor recusou o cadastro: sai da fila até o vendedor corrigir.</summary>
    public const string Recusado = "recusado";

    /// <summary>O texto da situação para a tela: "Pendente", "Enviando", "Cadastrado", "Vinculado" ou "Recusado".</summary>
    /// <param name="situacao">A situação gravada.</param>
    /// <returns>O texto.</returns>
    public static string Texto(string? situacao) => situacao switch
    {
        Pendente => "Pendente",
        Enviando => "Enviando",
        Cadastrado => "Cadastrado",
        Vinculado => "Vinculado",
        Recusado => "Recusado",
        _ => string.Empty,
    };
}

/// <summary>Um cliente cadastrado neste computador e o que falta para o servidor tê-lo.</summary>
/// <param name="Uuid">O UUID do cadastro, gerado na criação e nunca trocado: é o <c>Idempotency-Key</c> do <c>POST /clientes</c>.</param>
/// <param name="IdLocal">O id (negativo) do cliente na tabela <c>clientes</c> enquanto o servidor não o cadastra; depois do cadastro, o id que ele teve.</param>
/// <param name="Dados">Os campos digitados, como foram gravados.</param>
/// <param name="Situacao">A situação (<see cref="SituacaoDoClientePendente"/>).</param>
/// <param name="Tentativas">Quantas tentativas falharam por erro transitório.</param>
/// <param name="ProximaTentativaEm">Antes disto o envio automático não tenta de novo (UTC).</param>
/// <param name="UltimoErro">O motivo da última falha ou da recusa; no cliente vinculado, o aviso do vínculo.</param>
/// <param name="IdServidor">O id do cliente no servidor, depois do cadastro ou do vínculo.</param>
/// <param name="CriadoEm">Quando o cliente foi cadastrado neste computador (UTC).</param>
/// <param name="AtualizadoEm">Quando o registro mudou pela última vez (UTC).</param>
public sealed record ClientePendente(
    Guid Uuid,
    long IdLocal,
    ClienteNovo Dados,
    string Situacao,
    int Tentativas,
    DateTimeOffset? ProximaTentativaEm,
    string? UltimoErro,
    long? IdServidor,
    DateTimeOffset CriadoEm,
    DateTimeOffset AtualizadoEm)
{
    /// <summary>Ainda dá para corrigir e excluir (pendente ou recusado).</summary>
    public bool PodeEditar => Situacao is SituacaoDoClientePendente.Pendente or SituacaoDoClientePendente.Recusado;

    /// <summary>Espera o servidor aceitar (pendente, enviando ou recusado): conta nos avisos de "Sair".</summary>
    public bool AindaNaoCadastrado => Situacao is SituacaoDoClientePendente.Pendente or SituacaoDoClientePendente.Enviando or SituacaoDoClientePendente.Recusado;
}

/// <summary>O resultado de gravar um cliente novo ou a correção de um pendente.</summary>
/// <param name="Gravou"><c>true</c> se gravou.</param>
/// <param name="IdLocal">O id local do cliente (zero se não gravou).</param>
/// <param name="Uuid">O UUID do cadastro.</param>
/// <param name="Problemas">Os problemas que impediram de gravar.</param>
public sealed record ResultadoDaGravacaoDoCliente(bool Gravou, long IdLocal, Guid Uuid, IReadOnlyList<ProblemaDoClienteNovo> Problemas);

/// <summary>O resultado de excluir um cliente pendente.</summary>
/// <param name="Excluiu"><c>true</c> se excluiu.</param>
/// <param name="Mensagem">Por que não excluiu, em português.</param>
public sealed record ResultadoDaExclusaoDoCliente(bool Excluiu, string? Mensagem = null);

/// <summary>
/// Os clientes cadastrados neste computador (A7) e a fila deles para o servidor. Cada cliente é uma linha de <c>clientes</c> com <b>id local negativo</b>
/// (assim a busca, o validador, o preço, o endereço e o editor funcionam sem mudança) mais uma linha em <c>clientes_pendentes</c> com o UUID (a chave de
/// idempotência), o corpo do <c>POST</c> e a situação. Quando o servidor cadastra, <see cref="Promover"/> troca o id local pelo real numa transação só,
/// nos cadastros, nos endereços e em todos os pedidos locais. Cada operação abre a sua própria conexão e muda uma linha só com a situação esperada na
/// condição; a classe pode ser usada de várias threads.
/// </summary>
public sealed class RepositorioDeClientesPendentes
{
    /// <summary>Quantos dias o histórico dos cadastrados e vinculados fica no banco.</summary>
    public const int DiasDoHistorico = 30;

    private readonly BancoLocal _banco;
    private readonly ValidadorDoClienteNovo _validador;
    private readonly TimeProvider _relogio;

    /// <summary>Cria o repositório sobre o banco local.</summary>
    /// <param name="banco">O banco local (já aberto, com a migração 7).</param>
    /// <param name="validador">O validador das regras do cliente novo.</param>
    /// <param name="relogio">O relógio (os testes injetam um); <c>null</c> usa o do sistema.</param>
    public RepositorioDeClientesPendentes(BancoLocal banco, ValidadorDoClienteNovo validador, TimeProvider? relogio = null)
    {
        ArgumentNullException.ThrowIfNull(banco);
        ArgumentNullException.ThrowIfNull(validador);

        _banco = banco;
        _validador = validador;
        _relogio = relogio ?? TimeProvider.System;
    }

    /// <summary>Disparado depois que um cliente foi criado (entrou na fila). Pode vir de qualquer thread; o ouvinte não deve demorar.</summary>
    public event Action<long>? ClienteCriado;

    /// <summary>Disparado depois que a fila de clientes mudou (criado, corrigido, excluído, enviado, recusado, promovido). Pode vir de qualquer thread.</summary>
    public event Action? Alterado;

    /// <summary>O validador usado nas gravações (a tela o usa para mostrar os problemas antes de gravar).</summary>
    public ValidadorDoClienteNovo Validador => _validador;

    /// <summary>
    /// Cadastra o cliente neste computador: confere as regras e, se não há problema, grava o cliente (id local negativo, ativo, com o endereço principal
    /// quando há logradouro) e o registro pendente, numa transação. O UUID nasce aqui e nunca muda.
    /// </summary>
    /// <param name="cliente">Os campos do formulário.</param>
    /// <returns>O resultado: o id local do cliente, ou os problemas.</returns>
    public ResultadoDaGravacaoDoCliente Criar(ClienteNovo cliente)
    {
        ArgumentNullException.ThrowIfNull(cliente);

        var limpo = MontadorDoCorpoDoClienteNovo.Normalizar(cliente);
        var problemas = _validador.Validar(limpo);
        if (problemas.Count > 0)
        {
            return new ResultadoDaGravacaoDoCliente(false, 0, Guid.Empty, problemas);
        }

        var uuid = Guid.NewGuid();
        var agora = TextoDoInstante(_relogio.GetUtcNow());
        long idLocal;
        using (var conexao = _banco.CriarConexao())
        using (var transacao = conexao.BeginTransaction(deferred: false))
        {
            idLocal = ProximoIdLocal(conexao, transacao);
            GravarCliente(conexao, transacao, idLocal, limpo, inserir: true);
            GravarEnderecoPrincipal(conexao, transacao, idLocal, limpo);
            using (var comando = Comando(
                conexao,
                transacao,
                """
                INSERT INTO clientes_pendentes (uuid, id_local, corpo, situacao, tentativas, proxima_tentativa_em, ultimo_erro, id_servidor, criado_em, atualizado_em)
                VALUES ($uuid, $id_local, $corpo, 'pendente', 0, NULL, NULL, NULL, $agora, $agora);
                """))
            {
                comando.Parameters.AddWithValue("$uuid", TextoDoUuid(uuid));
                comando.Parameters.AddWithValue("$id_local", idLocal);
                comando.Parameters.AddWithValue("$corpo", MontadorDoCorpoDoClienteNovo.Montar(limpo).ToJsonString());
                comando.Parameters.AddWithValue("$agora", agora);
                comando.ExecuteNonQuery();
            }

            transacao.Commit();
        }

        Alterado?.Invoke();
        ClienteCriado?.Invoke(idLocal);

        return new ResultadoDaGravacaoDoCliente(true, idLocal, uuid, []);
    }

    /// <summary>Lê um cliente pendente pelo UUID.</summary>
    /// <param name="uuid">O UUID do cadastro.</param>
    /// <returns>O cliente, ou <c>null</c> se não existe.</returns>
    public ClientePendente? Obter(Guid uuid) => Ler("WHERE uuid = $chave", ("$chave", TextoDoUuid(uuid))).FirstOrDefault();

    /// <summary>Lê um cliente pendente pelo id local (o negativo que ele tem em <c>clientes</c>, ou o que teve antes de ser cadastrado).</summary>
    /// <param name="idLocal">O id local.</param>
    /// <returns>O cliente, ou <c>null</c> se não existe.</returns>
    public ClientePendente? ObterPorIdLocal(long idLocal) => Ler("WHERE id_local = $chave", ("$chave", idLocal)).FirstOrDefault();

    /// <summary>Os clientes de que o servidor ainda não tem notícia ou que ele recusou, do mais antigo para o mais novo.</summary>
    /// <returns>A lista.</returns>
    public IReadOnlyList<ClientePendente> ListarNaoCadastrados() =>
        Ler("WHERE situacao IN ('pendente', 'enviando', 'recusado')");

    /// <summary>Todos os registros (inclusive o histórico dos cadastrados e vinculados), do mais antigo para o mais novo.</summary>
    /// <returns>A lista.</returns>
    public IReadOnlyList<ClientePendente> Listar() => Ler(string.Empty);

    /// <summary>Quantos clientes o servidor ainda não aceitou (pendentes, enviando e recusados): os que o "Sair" apaga deste computador.</summary>
    /// <returns>A contagem.</returns>
    public int ContarNaoEnviados()
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT COUNT(*) FROM clientes_pendentes WHERE situacao IN ('pendente', 'enviando', 'recusado');";

        return Convert.ToInt32(comando.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Lê o registro do cliente que o servidor cadastrou ou vinculou (o histórico guarda 30 dias).</summary>
    /// <param name="idServidor">O id do cliente no servidor.</param>
    /// <returns>O registro mais recente, ou <c>null</c> se este computador não cadastrou esse cliente.</returns>
    public ClientePendente? ObterPorIdServidor(long idServidor) =>
        Ler("WHERE id_servidor = $chave AND situacao IN ('cadastrado', 'vinculado')", ("$chave", idServidor)).LastOrDefault();

    /// <summary>Quantos clientes esperam para sair (pendentes e em envio; os recusados não saem sozinhos).</summary>
    /// <returns>A contagem.</returns>
    public int ContarNaFila()
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT COUNT(*) FROM clientes_pendentes WHERE situacao IN ('pendente', 'enviando');";

        return Convert.ToInt32(comando.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Corrige um cliente pendente ou recusado (o mesmo UUID, a mesma chave de idempotência): confere as regras, regrava o cliente, o endereço e o
    /// corpo e, se estava recusado, volta para a fila com as tentativas zeradas.
    /// </summary>
    /// <param name="idLocal">O id local do cliente.</param>
    /// <param name="cliente">Os campos corrigidos.</param>
    /// <returns>O resultado.</returns>
    public ResultadoDaGravacaoDoCliente Atualizar(long idLocal, ClienteNovo cliente)
    {
        ArgumentNullException.ThrowIfNull(cliente);

        var atual = ObterPorIdLocal(idLocal);
        if (atual is null || !atual.PodeEditar)
        {
            return Falha(atual?.Uuid ?? Guid.Empty, idLocal, atual is null ? "Este cliente não está mais neste computador." : "Este cliente já está sendo enviado ou já foi cadastrado. Não dá mais para corrigir aqui.");
        }

        var limpo = MontadorDoCorpoDoClienteNovo.Normalizar(cliente);
        var problemas = _validador.Validar(limpo, idLocal);
        if (problemas.Count > 0)
        {
            return new ResultadoDaGravacaoDoCliente(false, idLocal, atual.Uuid, problemas);
        }

        using (var conexao = _banco.CriarConexao())
        using (var transacao = conexao.BeginTransaction(deferred: false))
        {
            using (var comando = Comando(
                conexao,
                transacao,
                """
                UPDATE clientes_pendentes
                SET corpo = $corpo, situacao = 'pendente', tentativas = 0, proxima_tentativa_em = NULL, ultimo_erro = NULL, atualizado_em = $agora
                WHERE uuid = $uuid AND situacao IN ('pendente', 'recusado');
                """))
            {
                comando.Parameters.AddWithValue("$uuid", TextoDoUuid(atual.Uuid));
                comando.Parameters.AddWithValue("$corpo", MontadorDoCorpoDoClienteNovo.Montar(limpo).ToJsonString());
                comando.Parameters.AddWithValue("$agora", TextoDoInstante(_relogio.GetUtcNow()));
                if (comando.ExecuteNonQuery() == 0)
                {
                    transacao.Rollback();

                    return Falha(atual.Uuid, idLocal, "Este cliente já está sendo enviado ou já foi cadastrado. Não dá mais para corrigir aqui.");
                }
            }

            GravarCliente(conexao, transacao, idLocal, limpo, inserir: false);
            // O endereço principal é regravado com o MESMO id local: um pedido que já o usa continua apontando para ele depois da correção.
            long? enderecoAnterior;
            using (var ler = Comando(conexao, transacao, "SELECT MIN(id) FROM cliente_enderecos WHERE cliente_id = $id AND id < 0;"))
            {
                ler.Parameters.AddWithValue("$id", idLocal);
                enderecoAnterior = ler.ExecuteScalar() is long encontrado ? encontrado : null;
            }

            using (var apagar = Comando(conexao, transacao, "DELETE FROM cliente_enderecos WHERE cliente_id = $id AND id < 0;"))
            {
                apagar.Parameters.AddWithValue("$id", idLocal);
                apagar.ExecuteNonQuery();
            }

            GravarEnderecoPrincipal(conexao, transacao, idLocal, limpo, enderecoAnterior);
            if (enderecoAnterior is { } anterior && !limpo.TemEndereco)
            {
                // O vendedor tirou o endereço do cadastro: o pedido que o usava fica sem endereço de entrega, para o vendedor escolher outro.
                using var soltar = Comando(conexao, transacao, "UPDATE pedidos_locais SET cliente_endereco_id = NULL WHERE cliente_endereco_id = $endereco;");
                soltar.Parameters.AddWithValue("$endereco", anterior);
                soltar.ExecuteNonQuery();
            }

            transacao.Commit();
        }

        Alterado?.Invoke();

        return new ResultadoDaGravacaoDoCliente(true, idLocal, atual.Uuid, []);
    }

    /// <summary>
    /// Exclui um cliente pendente ou recusado. Só se nenhum pedido deste computador usa o cliente: o pedido não pode ficar apontando para um id que
    /// deixou de existir.
    /// </summary>
    /// <param name="idLocal">O id local do cliente.</param>
    /// <returns>O resultado, com o motivo quando não excluiu.</returns>
    public ResultadoDaExclusaoDoCliente Excluir(long idLocal)
    {
        var atual = ObterPorIdLocal(idLocal);
        if (atual is null)
        {
            return new ResultadoDaExclusaoDoCliente(false, "Este cliente não está mais neste computador.");
        }

        if (!atual.PodeEditar)
        {
            return new ResultadoDaExclusaoDoCliente(false, "Este cliente já está sendo enviado ou já foi cadastrado no servidor. Não dá para excluí-lo aqui.");
        }

        using (var conexao = _banco.CriarConexao())
        using (var transacao = conexao.BeginTransaction(deferred: false))
        {
            using (var contar = Comando(conexao, transacao, "SELECT COUNT(*) FROM pedidos_locais WHERE cliente_id = $id;"))
            {
                contar.Parameters.AddWithValue("$id", idLocal);
                var pedidos = Convert.ToInt32(contar.ExecuteScalar(), CultureInfo.InvariantCulture);
                if (pedidos > 0)
                {
                    transacao.Rollback();

                    return new ResultadoDaExclusaoDoCliente(
                        false,
                        pedidos == 1
                            ? "Este cliente está em 1 pedido deste computador. Exclua o pedido ou troque o cliente dele antes de excluir o cadastro."
                            : $"Este cliente está em {pedidos.ToString(CultureInfo.InvariantCulture)} pedidos deste computador. Exclua os pedidos ou troque o cliente deles antes de excluir o cadastro.");
                }
            }

            using (var apagarPendente = Comando(conexao, transacao, "DELETE FROM clientes_pendentes WHERE uuid = $uuid AND situacao IN ('pendente', 'recusado');"))
            {
                apagarPendente.Parameters.AddWithValue("$uuid", TextoDoUuid(atual.Uuid));
                if (apagarPendente.ExecuteNonQuery() == 0)
                {
                    transacao.Rollback();

                    return new ResultadoDaExclusaoDoCliente(false, "Este cliente já está sendo enviado ou já foi cadastrado no servidor. Não dá para excluí-lo aqui.");
                }
            }

            using (var apagarCliente = Comando(conexao, transacao, "DELETE FROM clientes WHERE id = $id AND id < 0;"))
            {
                apagarCliente.Parameters.AddWithValue("$id", idLocal);
                apagarCliente.ExecuteNonQuery();
            }

            transacao.Commit();
        }

        Alterado?.Invoke();

        return new ResultadoDaExclusaoDoCliente(true);
    }

    /// <summary>
    /// Troca o id local do cliente pelo que o servidor deu, <b>numa transação só</b>: em <c>clientes</c>, nos endereços e em <b>todos</b> os pedidos locais
    /// (rascunho, fechado, recusado) que apontam para ele. Os pedidos que usavam o endereço local do cliente ficam sem ele até a carga trazer o endereço
    /// real (<see cref="ReligarEnderecosDosPedidos"/>). Se qualquer passo falha, nada muda.
    /// <list type="bullet">
    /// <item>Cadastro novo (<paramref name="vincular"/> falso): a linha local vira o cliente real; a carga que vem em seguida a substitui pelo que o servidor guardou.</item>
    /// <item>Vínculo (<paramref name="vincular"/> verdadeiro, o CPF/CNPJ já existia): a linha local some e os dados digitados são descartados em favor dos do servidor.</item>
    /// <item>Se o cliente real já está em <c>clientes</c> (a carga o trouxe antes de a resposta chegar), a linha local também some.</item>
    /// </list>
    /// </summary>
    /// <param name="uuid">O UUID do cadastro (precisa estar "enviando", "pendente" ou "recusado").</param>
    /// <param name="idServidor">O id do cliente no servidor.</param>
    /// <param name="vincular"><c>true</c> se o servidor já tinha o CPF/CNPJ e o pedido passa a usar o cadastro existente.</param>
    /// <param name="aviso">O aviso gravado em <c>ultimo_erro</c> (no vínculo, "O cliente X já estava cadastrado...").</param>
    /// <returns><c>true</c> se promoveu; <c>false</c> se o registro não está mais em condições (excluído, por exemplo).</returns>
    public bool Promover(Guid uuid, long idServidor, bool vincular, string? aviso = null)
    {
        if (idServidor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(idServidor), "O id do servidor é positivo.");
        }

        using (var conexao = _banco.CriarConexao())
        using (var transacao = conexao.BeginTransaction(deferred: false))
        {
            long idLocal;
            using (var consulta = Comando(conexao, transacao, "SELECT id_local FROM clientes_pendentes WHERE uuid = $uuid AND situacao IN ('enviando', 'pendente', 'recusado');"))
            {
                consulta.Parameters.AddWithValue("$uuid", TextoDoUuid(uuid));
                if (consulta.ExecuteScalar() is not long lido)
                {
                    transacao.Rollback();

                    return false;
                }

                idLocal = lido;
            }

            bool realJaExiste;
            using (var consulta = Comando(conexao, transacao, "SELECT COUNT(*) FROM clientes WHERE id = $id;"))
            {
                consulta.Parameters.AddWithValue("$id", idServidor);
                realJaExiste = Convert.ToInt32(consulta.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
            }

            if (vincular || realJaExiste)
            {
                using var apagar = Comando(conexao, transacao, "DELETE FROM clientes WHERE id = $id AND id < 0;");
                apagar.Parameters.AddWithValue("$id", idLocal);
                apagar.ExecuteNonQuery();
            }
            else
            {
                using (var adiar = Comando(conexao, transacao, "PRAGMA defer_foreign_keys = ON;"))
                {
                    adiar.ExecuteNonQuery();
                }

                using (var trocar = Comando(conexao, transacao, "UPDATE clientes SET id = $real WHERE id = $local;"))
                {
                    trocar.Parameters.AddWithValue("$real", idServidor);
                    trocar.Parameters.AddWithValue("$local", idLocal);
                    trocar.ExecuteNonQuery();
                }

                using var enderecos = Comando(conexao, transacao, "UPDATE cliente_enderecos SET cliente_id = $real WHERE cliente_id = $local;");
                enderecos.Parameters.AddWithValue("$real", idServidor);
                enderecos.Parameters.AddWithValue("$local", idLocal);
                enderecos.ExecuteNonQuery();
            }

            using (var pedidos = Comando(conexao, transacao, "UPDATE pedidos_locais SET cliente_id = $real WHERE cliente_id = $local;"))
            {
                pedidos.Parameters.AddWithValue("$real", idServidor);
                pedidos.Parameters.AddWithValue("$local", idLocal);
                pedidos.ExecuteNonQuery();
            }

            using (var registro = Comando(
                conexao,
                transacao,
                """
                UPDATE clientes_pendentes
                SET situacao = $situacao, id_servidor = $real, ultimo_erro = $aviso, tentativas = 0, proxima_tentativa_em = NULL, atualizado_em = $agora
                WHERE uuid = $uuid;
                """))
            {
                registro.Parameters.AddWithValue("$situacao", vincular ? SituacaoDoClientePendente.Vinculado : SituacaoDoClientePendente.Cadastrado);
                registro.Parameters.AddWithValue("$real", idServidor);
                registro.Parameters.AddWithValue("$aviso", (object?)aviso ?? DBNull.Value);
                registro.Parameters.AddWithValue("$agora", TextoDoInstante(_relogio.GetUtcNow()));
                registro.Parameters.AddWithValue("$uuid", TextoDoUuid(uuid));
                registro.ExecuteNonQuery();
            }

            ReligarEnderecos(conexao, transacao);
            transacao.Commit();
        }

        Alterado?.Invoke();

        return true;
    }

    /// <summary>
    /// Aponta para o endereço principal do cliente real os pedidos (rascunho, fechado, recusado) que ainda guardam o id de um endereço local, e solta o
    /// endereço (fica sem) se o cliente não tem nenhum. Só mexe nos pedidos cujo cliente já está neste computador e já não tem endereço local: enquanto a carga não trouxe o cadastro
    /// como o servidor o guardou, o pedido continua como está e o envio dele espera.
    /// </summary>
    /// <returns>Quantos pedidos foram acertados.</returns>
    public int ReligarEnderecosDosPedidos()
    {
        int acertados;
        using (var conexao = _banco.CriarConexao())
        using (var transacao = conexao.BeginTransaction(deferred: false))
        {
            acertados = ReligarEnderecos(conexao, transacao);
            transacao.Commit();
        }

        if (acertados > 0)
        {
            Alterado?.Invoke();
        }

        return acertados;
    }

    /// <summary>Diz se algum pedido ainda guarda o id de um endereço local de um cliente já cadastrado no servidor (falta a carga trazer o endereço real).</summary>
    /// <returns><c>true</c> se há o que religar.</returns>
    public bool HaEnderecosAReligar()
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT COUNT(*) FROM pedidos_locais WHERE cliente_endereco_id < 0 AND cliente_id > 0 AND situacao IN ('rascunho', 'fechado', 'recusado');";

        return Convert.ToInt32(comando.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    /// <summary>Apaga o histórico (cadastrados e vinculados) de mais de <see cref="DiasDoHistorico"/> dias.</summary>
    /// <param name="agora">O instante de agora (UTC).</param>
    /// <returns>Quantos registros saíram.</returns>
    public int LimparHistorico(DateTimeOffset agora)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "DELETE FROM clientes_pendentes WHERE situacao IN ('cadastrado', 'vinculado') AND atualizado_em < $limite;";
        comando.Parameters.AddWithValue("$limite", TextoDoInstante(agora.AddDays(-DiasDoHistorico)));

        return comando.ExecuteNonQuery();
    }

    /// <summary>Os clientes na fila prontos para sair, do mais antigo para o mais novo.</summary>
    /// <param name="agora">O instante de agora (UTC).</param>
    /// <param name="ignorarEspera"><c>true</c> traz todos os pendentes, mesmo os que ainda esperam a próxima tentativa.</param>
    /// <returns>Os UUIDs na ordem de envio.</returns>
    public IReadOnlyList<Guid> ListarProntos(DateTimeOffset agora, bool ignorarEspera)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            $"""
            SELECT uuid FROM clientes_pendentes
            WHERE situacao = 'pendente' {(ignorarEspera ? string.Empty : "AND (proxima_tentativa_em IS NULL OR proxima_tentativa_em <= $agora)")}
            ORDER BY criado_em, rowid;
            """;
        if (!ignorarEspera)
        {
            comando.Parameters.AddWithValue("$agora", TextoDoInstante(agora));
        }

        var ids = new List<Guid>();
        using var leitor = comando.ExecuteReader();
        while (leitor.Read())
        {
            ids.Add(Guid.Parse(leitor.GetString(0)));
        }

        return ids;
    }

    /// <summary>A hora da próxima tentativa agendada: a menor <c>proxima_tentativa_em</c> dos pendentes que ainda é futura.</summary>
    /// <param name="agora">O instante de agora (UTC).</param>
    /// <returns>A hora, ou <c>null</c> se nenhum cliente espera uma tentativa futura.</returns>
    public DateTimeOffset? ProximaTentativaDepoisDe(DateTimeOffset agora)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT MIN(proxima_tentativa_em) FROM clientes_pendentes WHERE situacao = 'pendente' AND proxima_tentativa_em > $agora;";
        comando.Parameters.AddWithValue("$agora", TextoDoInstante(agora));

        return comando.ExecuteScalar() is string texto ? LerInstante(texto) : null;
    }

    /// <summary>Volta para a fila os clientes que ficaram em "enviando" (o app caiu no meio da chamada), com o mesmo UUID e sem consumir tentativa.</summary>
    /// <returns>Quantos voltaram.</returns>
    public int RecolocarPresosNaFila()
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "UPDATE clientes_pendentes SET situacao = 'pendente' WHERE situacao = 'enviando';";

        return comando.ExecuteNonQuery();
    }

    /// <summary>Marca o cliente pendente como "enviando" (commit antes da chamada ao servidor).</summary>
    /// <param name="uuid">O UUID do cadastro.</param>
    /// <returns><c>false</c> se o cliente deixou de estar pendente (corrigido, excluído) no meio do caminho: não deve ser enviado.</returns>
    public bool MarcarEnviando(Guid uuid)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "UPDATE clientes_pendentes SET situacao = 'enviando' WHERE uuid = $uuid AND situacao = 'pendente';";
        comando.Parameters.AddWithValue("$uuid", TextoDoUuid(uuid));

        return comando.ExecuteNonQuery() > 0;
    }

    /// <summary>Devolve o cliente "enviando" à fila depois de uma resposta que não decide nada (rede, 5xx, 429, 401, 403, cancelamento).</summary>
    /// <param name="uuid">O UUID do cadastro.</param>
    /// <param name="consumirTentativa"><c>true</c> soma uma tentativa falha.</param>
    /// <param name="ultimoErro">O motivo, em português simples; <c>null</c> mantém o que havia.</param>
    /// <param name="proximaTentativaEm">Antes disto o envio automático não tenta de novo; <c>null</c> libera já.</param>
    public void DevolverAFila(Guid uuid, bool consumirTentativa, string? ultimoErro, DateTimeOffset? proximaTentativaEm)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            """
            UPDATE clientes_pendentes
            SET situacao = 'pendente', tentativas = tentativas + $soma, ultimo_erro = COALESCE($erro, ultimo_erro), proxima_tentativa_em = $proxima,
                atualizado_em = $agora
            WHERE uuid = $uuid AND situacao = 'enviando';
            """;
        comando.Parameters.AddWithValue("$uuid", TextoDoUuid(uuid));
        comando.Parameters.AddWithValue("$soma", consumirTentativa ? 1 : 0);
        comando.Parameters.AddWithValue("$erro", (object?)ultimoErro ?? DBNull.Value);
        comando.Parameters.AddWithValue("$proxima", proximaTentativaEm is { } proxima ? TextoDoInstante(proxima) : DBNull.Value);
        comando.Parameters.AddWithValue("$agora", TextoDoInstante(_relogio.GetUtcNow()));
        comando.ExecuteNonQuery();
    }

    /// <summary>Quantas tentativas falhas o cliente já tem (para calcular a espera).</summary>
    /// <param name="uuid">O UUID do cadastro.</param>
    /// <returns>As tentativas.</returns>
    public int Tentativas(Guid uuid)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT tentativas FROM clientes_pendentes WHERE uuid = $uuid;";
        comando.Parameters.AddWithValue("$uuid", TextoDoUuid(uuid));

        return comando.ExecuteScalar() is { } valor ? Convert.ToInt32(valor, CultureInfo.InvariantCulture) : 0;
    }

    /// <summary>Grava a recusa do servidor: o cliente sai da fila até o vendedor corrigir (só se estava "enviando" ou "pendente").</summary>
    /// <param name="uuid">O UUID do cadastro.</param>
    /// <param name="motivo">O motivo, em português ("CPF/CNPJ: ...").</param>
    /// <returns><c>true</c> se gravou.</returns>
    public bool GravarRecusado(Guid uuid, string motivo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(motivo);

        bool gravou;
        using (var conexao = _banco.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText =
                """
                UPDATE clientes_pendentes
                SET situacao = 'recusado', ultimo_erro = $erro, proxima_tentativa_em = NULL, atualizado_em = $agora
                WHERE uuid = $uuid AND situacao IN ('enviando', 'pendente');
                """;
            comando.Parameters.AddWithValue("$uuid", TextoDoUuid(uuid));
            comando.Parameters.AddWithValue("$erro", motivo);
            comando.Parameters.AddWithValue("$agora", TextoDoInstante(_relogio.GetUtcNow()));
            gravou = comando.ExecuteNonQuery() > 0;
        }

        if (gravou)
        {
            Alterado?.Invoke();
        }

        return gravou;
    }

    /// <inheritdoc />
    public override string ToString() => nameof(RepositorioDeClientesPendentes);

    private static ResultadoDaGravacaoDoCliente Falha(Guid uuid, long idLocal, string mensagem) =>
        new(false, idLocal, uuid, [new ProblemaDoClienteNovo(CamposDoClienteNovo.Documento, mensagem)]);

    private static SqliteCommand Comando(SqliteConnection conexao, SqliteTransaction transacao, string sql)
    {
        var comando = conexao.CreateCommand();
        comando.Transaction = transacao;
        comando.CommandText = sql;

        return comando;
    }

    /// <summary>O próximo id local: abaixo do menor id de cliente e de qualquer id local já usado (a linha pendente guarda o dele depois de cadastrado).</summary>
    private static long ProximoIdLocal(SqliteConnection conexao, SqliteTransaction transacao)
    {
        using var comando = Comando(
            conexao,
            transacao,
            "SELECT MIN(0, COALESCE((SELECT MIN(id) FROM clientes), 0), COALESCE((SELECT MIN(id_local) FROM clientes_pendentes), 0)) - 1;");

        return Convert.ToInt64(comando.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void GravarCliente(SqliteConnection conexao, SqliteTransaction transacao, long id, ClienteNovo cliente, bool inserir)
    {
        var nome = cliente.Nome ?? string.Empty;
        var documento = cliente.DocumentoNormalizado;
        using var comando = Comando(
            conexao,
            transacao,
            inserir
                ? """
                  INSERT INTO clientes (id, tipo, cpf_cnpj, documento_busca, nome, nome_fantasia, busca, regiao_id, tipo_cobranca_id, plano_pagamento_id,
                                        consumidor_final, ativo, transportadora, fornecedor)
                  VALUES ($id, $tipo, $documento, $documento, $nome, $fantasia, $busca, $regiao, $tipo_cobranca, $plano, $consumidor_final, 1, 0, 0);
                  """
                : """
                  UPDATE clientes
                  SET tipo = $tipo, cpf_cnpj = $documento, documento_busca = $documento, nome = $nome, nome_fantasia = $fantasia, busca = $busca,
                      regiao_id = $regiao, tipo_cobranca_id = $tipo_cobranca, plano_pagamento_id = $plano, consumidor_final = $consumidor_final
                  WHERE id = $id;
                  """);
        comando.Parameters.AddWithValue("$id", id);
        comando.Parameters.AddWithValue("$tipo", cliente.Tipo);
        comando.Parameters.AddWithValue("$documento", documento);
        comando.Parameters.AddWithValue("$nome", nome);
        comando.Parameters.AddWithValue("$fantasia", (object?)cliente.NomeFantasia ?? DBNull.Value);
        comando.Parameters.AddWithValue("$busca", NormalizadorDeBusca.Texto(nome + " " + cliente.NomeFantasia));
        comando.Parameters.AddWithValue("$regiao", cliente.RegiaoId is { } regiao ? regiao : DBNull.Value);
        comando.Parameters.AddWithValue("$tipo_cobranca", cliente.TipoCobrancaId is { } tipoDeCobranca ? tipoDeCobranca : DBNull.Value);
        comando.Parameters.AddWithValue("$plano", cliente.PlanoPagamentoId is { } plano ? plano : DBNull.Value);
        comando.Parameters.AddWithValue("$consumidor_final", cliente.ConsumidorFinal ? 1 : 0);
        comando.ExecuteNonQuery();
    }

    private static void GravarEnderecoPrincipal(SqliteConnection conexao, SqliteTransaction transacao, long idDoCliente, ClienteNovo cliente, long? idPreferido = null)
    {
        if (!cliente.TemEndereco)
        {
            return;
        }

        long idDoEndereco;
        if (idPreferido is { } reaproveitado)
        {
            idDoEndereco = reaproveitado;
        }
        else
        {
            using var proximo = Comando(conexao, transacao, "SELECT MIN(0, COALESCE((SELECT MIN(id) FROM cliente_enderecos), 0)) - 1;");
            idDoEndereco = Convert.ToInt64(proximo.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        using var comando = Comando(
            conexao,
            transacao,
            """
            INSERT INTO cliente_enderecos (id, cliente_id, apelido, logradouro, numero, complemento, bairro, cidade, uf, cep)
            VALUES ($id, $cliente, 'Principal', $logradouro, $numero, $complemento, $bairro, $cidade, $uf, $cep);
            """);
        comando.Parameters.AddWithValue("$id", idDoEndereco);
        comando.Parameters.AddWithValue("$cliente", idDoCliente);
        comando.Parameters.AddWithValue("$logradouro", (object?)cliente.Logradouro ?? DBNull.Value);
        comando.Parameters.AddWithValue("$numero", (object?)cliente.Numero ?? DBNull.Value);
        comando.Parameters.AddWithValue("$complemento", (object?)cliente.Complemento ?? DBNull.Value);
        comando.Parameters.AddWithValue("$bairro", (object?)cliente.Bairro ?? DBNull.Value);
        comando.Parameters.AddWithValue("$cidade", (object?)cliente.Cidade ?? DBNull.Value);
        comando.Parameters.AddWithValue("$uf", (object?)cliente.Uf ?? DBNull.Value);
        comando.Parameters.AddWithValue("$cep", (object?)cliente.Cep ?? DBNull.Value);
        comando.ExecuteNonQuery();
    }

    private static int ReligarEnderecos(SqliteConnection conexao, SqliteTransaction transacao)
    {
        using var comando = Comando(
            conexao,
            transacao,
            """
            UPDATE pedidos_locais
            SET cliente_endereco_id = (SELECT MIN(e.id) FROM cliente_enderecos e WHERE e.cliente_id = pedidos_locais.cliente_id AND e.id > 0)
            WHERE cliente_endereco_id < 0 AND cliente_id > 0 AND situacao IN ('rascunho', 'fechado', 'recusado')
              AND EXISTS (SELECT 1 FROM clientes c WHERE c.id = pedidos_locais.cliente_id)
              AND NOT EXISTS (SELECT 1 FROM cliente_enderecos e WHERE e.cliente_id = pedidos_locais.cliente_id AND e.id < 0);
            """);

        return comando.ExecuteNonQuery();
    }

    private IReadOnlyList<ClientePendente> Ler(string condicao, params (string Nome, object Valor)[] parametros)
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            $"""
            SELECT uuid, id_local, corpo, situacao, tentativas, proxima_tentativa_em, ultimo_erro, id_servidor, criado_em, atualizado_em
            FROM clientes_pendentes
            {condicao}
            ORDER BY criado_em, rowid;
            """;
        foreach (var (nome, valor) in parametros)
        {
            comando.Parameters.AddWithValue(nome, valor);
        }

        var lista = new List<ClientePendente>();
        using var leitor = comando.ExecuteReader();
        while (leitor.Read())
        {
            ClienteNovo dados;
            try
            {
                dados = MontadorDoCorpoDoClienteNovo.Ler(leitor.GetString(2));
            }
            catch (JsonException)
            {
                dados = new ClienteNovo();
            }

            lista.Add(new ClientePendente(
                Guid.Parse(leitor.GetString(0)),
                leitor.GetInt64(1),
                dados,
                leitor.GetString(3),
                leitor.GetInt32(4),
                leitor.IsDBNull(5) ? null : LerInstante(leitor.GetString(5)),
                leitor.IsDBNull(6) ? null : leitor.GetString(6),
                leitor.IsDBNull(7) ? null : leitor.GetInt64(7),
                LerInstante(leitor.GetString(8)),
                LerInstante(leitor.GetString(9))));
        }

        return lista;
    }

    private static string TextoDoUuid(Guid uuid) => uuid.ToString("D", CultureInfo.InvariantCulture);

    private static string TextoDoInstante(DateTimeOffset instante) => instante.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset LerInstante(string texto) =>
        DateTimeOffset.Parse(texto, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal);
}
