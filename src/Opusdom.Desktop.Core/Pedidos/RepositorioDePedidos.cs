using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

using Microsoft.Data.Sqlite;

using Opusdom.Desktop.Core.Cadastros;
using Opusdom.Desktop.Core.Dados;

namespace Opusdom.Desktop.Core.Pedidos;

/// <summary>
/// Os pedidos de venda deste computador no banco local: criar, salvar (cabeçalho e itens numa transação), listar com busca, excluir, fechar e reabrir.
/// Valores monetários ficam como texto decimal no banco e viram <see cref="decimal"/> aqui (nunca <c>double</c>). Cada operação abre a sua própria
/// conexão, então a classe pode ser usada de várias threads. Salvar aceita pedido incompleto (rascunho); quem fecha passa pelo
/// <see cref="ValidadorDoPedido"/>. Fechar, reabrir e excluir avisam os ouvintes (<see cref="PedidoFechado"/> e <see cref="FilaAlterada"/>) para a fila de
/// envio reagir; o envio em si fica no <see cref="FilaDeEnvio"/> e no <see cref="EnviadorDePedidos"/>.
/// </summary>
public sealed class RepositorioDePedidos
{
    /// <summary>
    /// O valor de filtro "Aguardando liberação" (no lugar de uma situação): pedidos enviados que o servidor deixou Bloqueados ou Pendentes e que ainda
    /// são acompanhados.
    /// </summary>
    public const string FiltroAguardandoLiberacao = "aguardando-liberacao";

    private const string ChaveDoUltimoNumero = "pedidos_ultimo_numero_local";
    private const int TamanhoDoLoteDeIds = 400;

    private readonly BancoLocal _banco;
    private readonly ValidadorDoPedido _validador;
    private readonly TimeProvider _relogio;

    /// <summary>Cria o repositório sobre o banco local.</summary>
    /// <param name="banco">O banco local (já aberto, com a migração 3).</param>
    /// <param name="validador">O validador que decide se o pedido pode ser fechado.</param>
    /// <param name="relogio">O relógio (os testes injetam um); <c>null</c> usa o do sistema.</param>
    public RepositorioDePedidos(BancoLocal banco, ValidadorDoPedido validador, TimeProvider? relogio = null)
    {
        ArgumentNullException.ThrowIfNull(banco);
        ArgumentNullException.ThrowIfNull(validador);

        _banco = banco;
        _validador = validador;
        _relogio = relogio ?? TimeProvider.System;
    }

    /// <summary>Disparado depois que um pedido foi fechado (entrou na fila de envio). Pode vir de qualquer thread; o ouvinte não deve demorar.</summary>
    public event Action<Guid>? PedidoFechado;

    /// <summary>Disparado depois que um pedido entrou na fila, saiu dela (reaberto ou excluído) ou mudou de situação por aqui. Pode vir de qualquer thread.</summary>
    public event Action? FilaAlterada;

    /// <summary>
    /// Devolve um rascunho vazio com um UUID novo. O pedido <b>ainda não está no banco</b>: ele entra no primeiro <see cref="Salvar"/>, e só então ganha o
    /// número local. Assim abrir "Novo pedido" e desistir não deixa pedido vazio na lista.
    /// </summary>
    /// <returns>O rascunho vazio.</returns>
    public PedidoLocal Criar()
    {
        var agora = _relogio.GetUtcNow();

        return new PedidoLocal(Guid.NewGuid(), 0, SituacaoDoPedido.Rascunho, false, null, null, null, null, null, null, null, null, 0m, 0m, agora, agora, null, [], FreteModalidade: PedidoLocal.FreteModalidadePadrao, IndicadorPresenca: PedidoLocal.IndicadorPresencaPadrao);
    }

    /// <summary>Lê um pedido com os itens.</summary>
    /// <param name="id">O UUID do pedido.</param>
    /// <returns>O pedido, ou <c>null</c> se não existe neste computador.</returns>
    public PedidoLocal? Obter(Guid id)
    {
        using var conexao = _banco.CriarConexao();

        return Ler(conexao, null, id);
    }

    /// <summary>
    /// Grava o pedido: cabeçalho e itens, numa transação. Se o pedido ainda não existe, ele entra como rascunho e ganha o próximo número local. A
    /// situação, o número, a data de criação e a data de fechamento <b>não</b> vêm do argumento: só o cabeçalho e os itens são substituídos.
    /// </summary>
    /// <param name="pedido">O pedido (pode estar incompleto).</param>
    /// <returns>O pedido como ficou gravado (com o número local e a nova data de atualização).</returns>
    /// <exception cref="InvalidOperationException">O pedido existe e não está em rascunho (fechado ou em outra situação não se edita).</exception>
    public PedidoLocal Salvar(PedidoLocal pedido)
    {
        ArgumentNullException.ThrowIfNull(pedido);

        var agora = _relogio.GetUtcNow();
        using var conexao = _banco.CriarConexao();
        using var transacao = conexao.BeginTransaction();

        string? situacaoGravada = null;
        int numero;
        DateTimeOffset criadoEm;
        using (var consulta = Comando(conexao, transacao, "SELECT situacao, numero_local, criado_em FROM pedidos_locais WHERE id = $id;"))
        {
            consulta.Parameters.AddWithValue("$id", TextoDoId(pedido.Id));
            using var leitor = consulta.ExecuteReader();
            if (leitor.Read())
            {
                situacaoGravada = leitor.GetString(0);
            }

            numero = situacaoGravada is null ? 0 : leitor.GetInt32(1);
            criadoEm = situacaoGravada is null ? pedido.CriadoEm : LerInstante(leitor.GetString(2));
        }

        if (situacaoGravada is null)
        {
            numero = ReservarNumero(conexao, transacao);
            using var inserir = Comando(
                conexao,
                transacao,
                """
                INSERT INTO pedidos_locais (id, numero_local, situacao, orcamento, empresa_id, cliente_id, regiao_id, tipo_cobranca_id, plano_pagamento_id,
                                            cliente_endereco_id, data_prevista, observacao, frete, desconto, criado_em, atualizado_em, fechado_em,
                                            endereco_retirada_empresa_id, transportadora_id, frete_modalidade, indicador_presenca, natureza_operacao,
                                            especie, cpf_cnpj_consumidor, volume, peso_bruto, peso_liquido, info_adicionais)
                VALUES ($id, $numero, 'rascunho', $orcamento, $empresa, $cliente, $regiao, $tipo, $plano, $endereco, $data, $observacao, $frete, $desconto,
                        $criado_em, $atualizado_em, NULL,
                        $retirada, $transportadora, $modalidade, $presenca, $natureza, $especie, $cpf_cnpj, $volume, $peso_bruto, $peso_liquido, $info);
                """);
            PreencherCabecalho(inserir, pedido, agora);
            inserir.Parameters.AddWithValue("$numero", numero);
            inserir.Parameters.AddWithValue("$criado_em", TextoDoInstante(criadoEm));
            inserir.ExecuteNonQuery();
        }
        else
        {
            if (situacaoGravada != SituacaoDoPedido.Rascunho)
            {
                throw new InvalidOperationException("Só é possível editar um pedido em rascunho. Reabra o pedido antes.");
            }

            using var atualizar = Comando(
                conexao,
                transacao,
                """
                UPDATE pedidos_locais
                SET orcamento = $orcamento, empresa_id = $empresa, cliente_id = $cliente, regiao_id = $regiao, tipo_cobranca_id = $tipo,
                    plano_pagamento_id = $plano, cliente_endereco_id = $endereco, data_prevista = $data, observacao = $observacao,
                    frete = $frete, desconto = $desconto, atualizado_em = $atualizado_em,
                    endereco_retirada_empresa_id = $retirada, transportadora_id = $transportadora, frete_modalidade = $modalidade,
                    indicador_presenca = $presenca, natureza_operacao = $natureza, especie = $especie, cpf_cnpj_consumidor = $cpf_cnpj,
                    volume = $volume, peso_bruto = $peso_bruto, peso_liquido = $peso_liquido, info_adicionais = $info
                WHERE id = $id;
                """);
            PreencherCabecalho(atualizar, pedido, agora);
            atualizar.ExecuteNonQuery();

            using var apagar = Comando(conexao, transacao, "DELETE FROM pedido_itens_locais WHERE pedido_id = $id;");
            apagar.Parameters.AddWithValue("$id", TextoDoId(pedido.Id));
            apagar.ExecuteNonQuery();
        }

        using (var item = Comando(
            conexao,
            transacao,
            """
            INSERT INTO pedido_itens_locais (pedido_id, ordem, produto_id, descricao, unidade_medida, quantidade, preco_unitario, desconto, descricao_editada)
            VALUES ($pedido, $ordem, $produto, $descricao, $unidade, $quantidade, $preco, $desconto, $editada);
            """))
        {
            var pedidoId = item.Parameters.Add("$pedido", SqliteType.Text);
            var ordem = item.Parameters.Add("$ordem", SqliteType.Integer);
            var produto = item.Parameters.Add("$produto", SqliteType.Integer);
            var descricao = item.Parameters.Add("$descricao", SqliteType.Text);
            var unidade = item.Parameters.Add("$unidade", SqliteType.Text);
            var quantidade = item.Parameters.Add("$quantidade", SqliteType.Text);
            var preco = item.Parameters.Add("$preco", SqliteType.Text);
            var desconto = item.Parameters.Add("$desconto", SqliteType.Text);
            var editada = item.Parameters.Add("$editada", SqliteType.Text);
            pedidoId.Value = TextoDoId(pedido.Id);
            for (var indice = 0; indice < pedido.Itens.Count; indice++)
            {
                var atual = pedido.Itens[indice];
                ordem.Value = indice;
                produto.Value = atual.ProdutoId;
                descricao.Value = atual.Descricao ?? string.Empty;
                unidade.Value = (object?)atual.UnidadeDeMedida ?? DBNull.Value;
                quantidade.Value = TextoDoDecimal(atual.Quantidade);
                preco.Value = TextoDoDecimal(atual.PrecoUnitario);
                desconto.Value = TextoDoDecimal(atual.Desconto);
                editada.Value = (object?)atual.DescricaoEditada ?? DBNull.Value;
                item.ExecuteNonQuery();
            }
        }

        transacao.Commit();

        return pedido with
        {
            NumeroLocal = numero,
            Situacao = SituacaoDoPedido.Rascunho,
            CriadoEm = criadoEm,
            AtualizadoEm = agora,
            FechadoEm = null,
        };
    }

    /// <summary>Lista os pedidos, do mais recentemente salvo para o mais antigo.</summary>
    /// <param name="situacao">Só desta situação (<see cref="SituacaoDoPedido"/>) ou o filtro <see cref="FiltroAguardandoLiberacao"/>; <c>null</c> traz todas.</param>
    /// <param name="texto">Busca pelo nome do cliente (sem caixa e sem acento, como nos cadastros) e pelo número local; vazio traz todos.</param>
    /// <param name="limite">Quantos pedidos devolver.</param>
    /// <param name="deslocamento">Quantos pedidos pular (paginação).</param>
    /// <returns>A página de resumos.</returns>
    public IReadOnlyList<ResumoDoPedido> Listar(string? situacao = null, string? texto = null, int limite = 50, int deslocamento = 0)
    {
        var (condicao, parametros) = Condicao(situacao, texto);

        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText =
            $"""
            SELECT p.id, p.numero_local, p.situacao, p.orcamento, c.nome, COALESCE(NULLIF(e.nome_fantasia, ''), e.razao_social),
                   p.frete, p.desconto, p.atualizado_em, p.fechado_em, p.proxima_tentativa_em, p.servidor_status, p.servidor_motivo_bloqueio,
                   p.servidor_status_visto, p.servidor_nao_encontrado, (COALESCE(p.cliente_id, 0) < 0 OR COALESCE(p.cliente_endereco_id, 0) < 0)
            FROM pedidos_locais p
            LEFT JOIN clientes c ON c.id = p.cliente_id
            LEFT JOIN empresas e ON e.id = p.empresa_id
            {condicao}
            ORDER BY p.atualizado_em DESC, p.numero_local DESC
            LIMIT $limite OFFSET $deslocamento;
            """;
        foreach (var (nome, valor) in parametros)
        {
            comando.Parameters.AddWithValue(nome, valor);
        }

        comando.Parameters.AddWithValue("$limite", Math.Max(0, limite));
        comando.Parameters.AddWithValue("$deslocamento", Math.Max(0, deslocamento));

        var linhas = new List<(Guid Id, int Numero, string Situacao, bool Orcamento, string? Cliente, string? Empresa, decimal Frete, decimal Desconto, DateTimeOffset Atualizado, DateTimeOffset? Fechado, DateTimeOffset? Proxima, string? Status, string? Motivo, bool Visto, bool NaoEncontrado, bool AguardaCliente)>();
        using (var leitor = comando.ExecuteReader())
        {
            while (leitor.Read())
            {
                linhas.Add((
                    Guid.Parse(leitor.GetString(0)),
                    leitor.GetInt32(1),
                    leitor.GetString(2),
                    leitor.GetInt64(3) != 0,
                    leitor.IsDBNull(4) ? null : leitor.GetString(4),
                    leitor.IsDBNull(5) ? null : leitor.GetString(5),
                    LerDecimal(leitor.GetString(6)),
                    LerDecimal(leitor.GetString(7)),
                    LerInstante(leitor.GetString(8)),
                    leitor.IsDBNull(9) ? null : LerInstante(leitor.GetString(9)),
                    leitor.IsDBNull(10) ? null : LerInstante(leitor.GetString(10)),
                    leitor.IsDBNull(11) ? null : leitor.GetString(11),
                    leitor.IsDBNull(12) ? null : leitor.GetString(12),
                    leitor.GetInt64(13) != 0,
                    leitor.GetInt64(14) != 0,
                    leitor.GetInt64(15) != 0));
            }
        }

        var itensPorPedido = LerItensDosPedidos(conexao, linhas.Select(linha => linha.Id).ToList());

        return
        [
            .. linhas.Select(linha =>
            {
                var itens = itensPorPedido.TryGetValue(linha.Id, out var doPedido) ? doPedido : [];
                var totais = CalculoDoPedido.Totais(itens, linha.Frete, linha.Desconto);

                return new ResumoDoPedido(linha.Id, linha.Numero, linha.Situacao, linha.Orcamento, linha.Cliente, linha.Empresa, itens.Count, totais.Total, linha.Atualizado, linha.Fechado, linha.Proxima, linha.Status, linha.Motivo, linha.Visto, linha.NaoEncontrado, linha.AguardaCliente);
            }),
        ];
    }

    /// <summary>Quantos pedidos a busca encontra (sem paginação).</summary>
    /// <param name="situacao">Só desta situação; <c>null</c> traz todas.</param>
    /// <param name="texto">O texto da busca.</param>
    /// <returns>A contagem.</returns>
    public int Contar(string? situacao = null, string? texto = null)
    {
        var (condicao, parametros) = Condicao(situacao, texto);

        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = $"SELECT COUNT(*) FROM pedidos_locais p LEFT JOIN clientes c ON c.id = p.cliente_id {condicao};";
        foreach (var (nome, valor) in parametros)
        {
            comando.Parameters.AddWithValue(nome, valor);
        }

        return Convert.ToInt32(comando.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Exclui o pedido e os itens dele. Só rascunho, fechado (na fila) e recusado se excluem; um pedido enviando ou enviado (e qualquer situação que
    /// esta versão não conhece) fica como está.
    /// </summary>
    /// <param name="id">O UUID do pedido.</param>
    /// <returns><c>true</c> se excluiu.</returns>
    public bool Excluir(Guid id)
    {
        bool excluiu;
        using (var conexao = _banco.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText = "DELETE FROM pedidos_locais WHERE id = $id AND situacao IN ('rascunho', 'fechado', 'recusado');";
            comando.Parameters.AddWithValue("$id", TextoDoId(id));
            excluiu = comando.ExecuteNonQuery() > 0;
        }

        if (excluiu)
        {
            FilaAlterada?.Invoke();
        }

        return excluiu;
    }

    /// <summary>
    /// Fecha o pedido (entra na fila de envio): confere as regras e, se não há problema, grava a situação "fechado", o instante do fechamento (UTC), que
    /// vira o <c>criado_offline_em</c> do envio, e uma <b>chave de idempotência nova</b> (o corpo muda quando o vendedor corrige e fecha de novo; a mesma
    /// chave vale para todas as tentativas deste fechamento). Com problema, nada muda e o resultado traz a lista.
    /// </summary>
    /// <param name="id">O UUID do pedido.</param>
    /// <returns>O resultado do fechamento.</returns>
    public ResultadoDoFechamento Fechar(Guid id)
    {
        var pedido = Obter(id);
        if (pedido is null)
        {
            return new ResultadoDoFechamento(false, [new ProblemaDoPedido("Cabecalho", "O pedido não foi encontrado neste computador.")], null);
        }

        if (!pedido.EstaEmRascunho)
        {
            return new ResultadoDoFechamento(false, [new ProblemaDoPedido("Cabecalho", "Só é possível fechar um pedido em rascunho.")], pedido);
        }

        var problemas = _validador.Validar(pedido);
        if (problemas.Count > 0)
        {
            return new ResultadoDoFechamento(false, problemas, pedido);
        }

        var agora = TextoDoInstante(_relogio.GetUtcNow());
        using (var conexao = _banco.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText =
                """
                UPDATE pedidos_locais
                SET situacao = 'fechado', fechado_em = $agora, atualizado_em = $agora, chave_idempotencia = $chave, tentativas = 0, proxima_tentativa_em = NULL,
                    ultimo_erro = NULL, recusa_mensagem = NULL
                WHERE id = $id AND situacao = 'rascunho';
                """;
            comando.Parameters.AddWithValue("$id", TextoDoId(id));
            comando.Parameters.AddWithValue("$agora", agora);
            comando.Parameters.AddWithValue("$chave", Guid.NewGuid().ToString("D", CultureInfo.InvariantCulture));
            if (comando.ExecuteNonQuery() == 0)
            {
                return new ResultadoDoFechamento(false, [new ProblemaDoPedido("Cabecalho", "O pedido mudou enquanto era fechado. Tente de novo.")], Obter(id));
            }
        }

        var fechado = Obter(id);
        FilaAlterada?.Invoke();
        PedidoFechado?.Invoke(id);

        return new ResultadoDoFechamento(true, [], fechado);
    }

    /// <summary>
    /// Reabre um pedido fechado (na fila) ou recusado: volta a rascunho, <b>com o mesmo UUID</b>, sem a data de fechamento. No pedido recusado, o
    /// código, os erros e os preços da recusa são apagados, mas o texto da última recusa (<c>recusa_mensagem</c>) fica para o editor mostrar até o
    /// vendedor fechar de novo. Pedido enviando ou enviado não reabre.
    /// </summary>
    /// <param name="id">O UUID do pedido.</param>
    /// <returns>O pedido reaberto, ou <c>null</c> se ele não existe ou não está fechado nem recusado.</returns>
    public PedidoLocal? Reabrir(Guid id)
    {
        using (var conexao = _banco.CriarConexao())
        using (var comando = conexao.CreateCommand())
        {
            comando.CommandText =
                """
                UPDATE pedidos_locais
                SET situacao = 'rascunho', fechado_em = NULL, atualizado_em = $agora, tentativas = 0, proxima_tentativa_em = NULL, ultimo_erro = NULL,
                    recusa_codigo = NULL, recusa_erros_json = NULL, recusa_preco_minimo = NULL, recusa_preco_final = NULL
                WHERE id = $id AND situacao IN ('fechado', 'recusado');
                """;
            comando.Parameters.AddWithValue("$id", TextoDoId(id));
            comando.Parameters.AddWithValue("$agora", TextoDoInstante(_relogio.GetUtcNow()));
            if (comando.ExecuteNonQuery() == 0)
            {
                return null;
            }
        }

        FilaAlterada?.Invoke();

        return Obter(id);
    }

    /// <summary>
    /// Quantos pedidos o servidor ainda não aceitou (rascunhos, na fila, enviando e recusados): os que o "Sair" apaga deste computador.
    /// </summary>
    /// <returns>A contagem.</returns>
    public int ContarNaoEnviados()
    {
        using var conexao = _banco.CriarConexao();
        using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT COUNT(*) FROM pedidos_locais WHERE situacao IN ('rascunho', 'fechado', 'enviando', 'recusado');";

        return Convert.ToInt32(comando.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static SqliteCommand Comando(SqliteConnection conexao, SqliteTransaction transacao, string sql)
    {
        var comando = conexao.CreateCommand();
        comando.Transaction = transacao;
        comando.CommandText = sql;

        return comando;
    }

    private static void PreencherCabecalho(SqliteCommand comando, PedidoLocal pedido, DateTimeOffset agora)
    {
        comando.Parameters.AddWithValue("$id", TextoDoId(pedido.Id));
        comando.Parameters.AddWithValue("$orcamento", pedido.Orcamento ? 1 : 0);
        comando.Parameters.AddWithValue("$empresa", (object?)pedido.EmpresaId ?? DBNull.Value);
        comando.Parameters.AddWithValue("$cliente", (object?)pedido.ClienteId ?? DBNull.Value);
        comando.Parameters.AddWithValue("$regiao", (object?)pedido.RegiaoId ?? DBNull.Value);
        comando.Parameters.AddWithValue("$tipo", (object?)pedido.TipoCobrancaId ?? DBNull.Value);
        comando.Parameters.AddWithValue("$plano", (object?)pedido.PlanoPagamentoId ?? DBNull.Value);
        comando.Parameters.AddWithValue("$endereco", (object?)pedido.ClienteEnderecoId ?? DBNull.Value);
        comando.Parameters.AddWithValue("$data", pedido.DataPrevista is { } data ? data.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : DBNull.Value);
        comando.Parameters.AddWithValue("$observacao", (object?)pedido.Observacao ?? DBNull.Value);
        comando.Parameters.AddWithValue("$frete", TextoDoDecimal(pedido.Frete));
        comando.Parameters.AddWithValue("$desconto", TextoDoDecimal(pedido.Desconto));
        comando.Parameters.AddWithValue("$atualizado_em", TextoDoInstante(agora));
        comando.Parameters.AddWithValue("$retirada", (object?)pedido.EnderecoRetiradaEmpresaId ?? DBNull.Value);
        comando.Parameters.AddWithValue("$transportadora", (object?)pedido.TransportadoraId ?? DBNull.Value);
        comando.Parameters.AddWithValue("$modalidade", (object?)pedido.FreteModalidade ?? DBNull.Value);
        comando.Parameters.AddWithValue("$presenca", (object?)pedido.IndicadorPresenca ?? DBNull.Value);
        comando.Parameters.AddWithValue("$natureza", (object?)pedido.NaturezaOperacao ?? DBNull.Value);
        comando.Parameters.AddWithValue("$especie", (object?)pedido.Especie ?? DBNull.Value);
        comando.Parameters.AddWithValue("$cpf_cnpj", (object?)pedido.CpfCnpjConsumidor ?? DBNull.Value);
        comando.Parameters.AddWithValue("$volume", (object?)pedido.Volume ?? DBNull.Value);
        comando.Parameters.AddWithValue("$peso_bruto", pedido.PesoBruto is { } bruto ? TextoDoDecimal(bruto) : DBNull.Value);
        comando.Parameters.AddWithValue("$peso_liquido", pedido.PesoLiquido is { } liquido ? TextoDoDecimal(liquido) : DBNull.Value);
        comando.Parameters.AddWithValue("$info", (object?)pedido.InfoAdicionais ?? DBNull.Value);
    }

    /// <summary>O próximo número local: nunca repete, mesmo depois de excluir o último pedido.</summary>
    private static int ReservarNumero(SqliteConnection conexao, SqliteTransaction transacao)
    {
        var maiorGravado = 0;
        using (var consulta = Comando(conexao, transacao, "SELECT COALESCE(MAX(numero_local), 0) FROM pedidos_locais;"))
        {
            maiorGravado = Convert.ToInt32(consulta.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        var ultimoUsado = 0;
        using (var consulta = Comando(conexao, transacao, "SELECT valor FROM configuracao WHERE chave = $chave;"))
        {
            consulta.Parameters.AddWithValue("$chave", ChaveDoUltimoNumero);
            if (consulta.ExecuteScalar() is string texto && int.TryParse(texto, NumberStyles.None, CultureInfo.InvariantCulture, out var lido))
            {
                ultimoUsado = lido;
            }
        }

        var proximo = Math.Max(maiorGravado, ultimoUsado) + 1;
        using (var gravar = Comando(conexao, transacao, "INSERT INTO configuracao (chave, valor) VALUES ($chave, $valor) ON CONFLICT(chave) DO UPDATE SET valor = excluded.valor;"))
        {
            gravar.Parameters.AddWithValue("$chave", ChaveDoUltimoNumero);
            gravar.Parameters.AddWithValue("$valor", proximo.ToString(CultureInfo.InvariantCulture));
            gravar.ExecuteNonQuery();
        }

        return proximo;
    }

    private static PedidoLocal? Ler(SqliteConnection conexao, SqliteTransaction? transacao, Guid id)
    {
        PedidoLocal? pedido = null;
        using (var comando = Comando(
            conexao,
            transacao!,
            """
            SELECT numero_local, situacao, orcamento, empresa_id, cliente_id, regiao_id, tipo_cobranca_id, plano_pagamento_id, cliente_endereco_id,
                   data_prevista, observacao, frete, desconto, criado_em, atualizado_em, fechado_em,
                   endereco_retirada_empresa_id, transportadora_id, frete_modalidade, indicador_presenca, natureza_operacao, especie,
                   cpf_cnpj_consumidor, volume, peso_bruto, peso_liquido, info_adicionais
            FROM pedidos_locais WHERE id = $id;
            """))
        {
            comando.Parameters.AddWithValue("$id", TextoDoId(id));
            using var leitor = comando.ExecuteReader();
            if (leitor.Read())
            {
                pedido = new PedidoLocal(
                    id,
                    leitor.GetInt32(0),
                    leitor.GetString(1),
                    leitor.GetInt64(2) != 0,
                    NumeroOuNulo(leitor, 3),
                    NumeroOuNulo(leitor, 4),
                    NumeroOuNulo(leitor, 5),
                    NumeroOuNulo(leitor, 6),
                    NumeroOuNulo(leitor, 7),
                    NumeroOuNulo(leitor, 8),
                    leitor.IsDBNull(9) ? null : DateOnly.ParseExact(leitor.GetString(9), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    leitor.IsDBNull(10) ? null : leitor.GetString(10),
                    LerDecimal(leitor.GetString(11)),
                    LerDecimal(leitor.GetString(12)),
                    LerInstante(leitor.GetString(13)),
                    LerInstante(leitor.GetString(14)),
                    leitor.IsDBNull(15) ? null : LerInstante(leitor.GetString(15)),
                    [],
                    NumeroOuNulo(leitor, 16),
                    NumeroOuNulo(leitor, 17),
                    leitor.IsDBNull(18) ? null : (int)leitor.GetInt64(18),
                    leitor.IsDBNull(19) ? null : (int)leitor.GetInt64(19),
                    leitor.IsDBNull(20) ? null : leitor.GetString(20),
                    leitor.IsDBNull(21) ? null : leitor.GetString(21),
                    leitor.IsDBNull(22) ? null : leitor.GetString(22),
                    leitor.IsDBNull(23) ? null : (int)leitor.GetInt64(23),
                    leitor.IsDBNull(24) ? null : LerDecimal(leitor.GetString(24)),
                    leitor.IsDBNull(25) ? null : LerDecimal(leitor.GetString(25)),
                    leitor.IsDBNull(26) ? null : leitor.GetString(26));
            }
        }

        if (pedido is null)
        {
            return null;
        }

        var itens = new List<ItemDoPedidoLocal>();
        using (var comando = Comando(
            conexao,
            transacao!,
            "SELECT produto_id, descricao, unidade_medida, quantidade, preco_unitario, desconto, descricao_editada FROM pedido_itens_locais WHERE pedido_id = $id ORDER BY ordem, id;"))
        {
            comando.Parameters.AddWithValue("$id", TextoDoId(id));
            using var leitor = comando.ExecuteReader();
            while (leitor.Read())
            {
                itens.Add(new ItemDoPedidoLocal(
                    leitor.GetInt64(0),
                    leitor.GetString(1),
                    leitor.IsDBNull(2) ? null : leitor.GetString(2),
                    LerDecimal(leitor.GetString(3)),
                    LerDecimal(leitor.GetString(4)),
                    LerDecimal(leitor.GetString(5)),
                    leitor.IsDBNull(6) ? null : leitor.GetString(6)));
            }
        }

        return pedido with { Itens = itens };
    }

    private static Dictionary<Guid, List<ItemDoPedidoLocal>> LerItensDosPedidos(SqliteConnection conexao, IReadOnlyList<Guid> ids)
    {
        var porPedido = new Dictionary<Guid, List<ItemDoPedidoLocal>>();
        for (var inicio = 0; inicio < ids.Count; inicio += TamanhoDoLoteDeIds)
        {
            var lote = ids.Skip(inicio).Take(TamanhoDoLoteDeIds).ToList();
            using var comando = conexao.CreateCommand();
            var nomes = new StringBuilder();
            for (var indice = 0; indice < lote.Count; indice++)
            {
                nomes.Append(indice == 0 ? "$p" : ", $p").Append(indice.ToString(CultureInfo.InvariantCulture));
                comando.Parameters.AddWithValue("$p" + indice.ToString(CultureInfo.InvariantCulture), TextoDoId(lote[indice]));
            }

            comando.CommandText =
                $"SELECT pedido_id, produto_id, descricao, unidade_medida, quantidade, preco_unitario, desconto FROM pedido_itens_locais WHERE pedido_id IN ({nomes}) ORDER BY pedido_id, ordem, id;";
            using var leitor = comando.ExecuteReader();
            while (leitor.Read())
            {
                var pedidoId = Guid.Parse(leitor.GetString(0));
                if (!porPedido.TryGetValue(pedidoId, out var lista))
                {
                    lista = [];
                    porPedido[pedidoId] = lista;
                }

                lista.Add(new ItemDoPedidoLocal(
                    leitor.GetInt64(1),
                    leitor.GetString(2),
                    leitor.IsDBNull(3) ? null : leitor.GetString(3),
                    LerDecimal(leitor.GetString(4)),
                    LerDecimal(leitor.GetString(5)),
                    LerDecimal(leitor.GetString(6))));
            }
        }

        return porPedido;
    }

    /// <summary>Escapa os curingas do LIKE (a consulta usa <c>ESCAPE '\'</c>).</summary>
    private static string Escapar(string texto) =>
        texto.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private static (string Condicao, List<(string Nome, object Valor)> Parametros) Condicao(string? situacao, string? texto)
    {
        var condicoes = new List<string>();
        var parametros = new List<(string, object)>();
        if (situacao == FiltroAguardandoLiberacao)
        {
            condicoes.Add(
                "(p.situacao = 'enviado' AND p.servidor_nao_encontrado = 0 AND lower(trim(COALESCE(p.servidor_status, ''))) IN ('bloqueado', 'pendente'))");
        }
        else if (!string.IsNullOrEmpty(situacao))
        {
            condicoes.Add("p.situacao = $situacao");
            parametros.Add(("$situacao", situacao));
        }

        var indice = 0;
        foreach (var palavra in NormalizadorDeBusca.Texto(texto).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var alternativas = new StringBuilder($"c.busca LIKE $b{indice} ESCAPE '\\'");
            parametros.Add(($"$b{indice}", "%" + Escapar(palavra) + "%"));
            if (palavra.Length <= 9 && palavra.All(char.IsAsciiDigit))
            {
                alternativas.Append($" OR p.numero_local = $n{indice}");
                parametros.Add(($"$n{indice}", long.Parse(palavra, CultureInfo.InvariantCulture)));
            }

            condicoes.Add($"({alternativas})");
            indice++;
        }

        return (condicoes.Count == 0 ? string.Empty : "WHERE " + string.Join(" AND ", condicoes), parametros);
    }

    private static string TextoDoId(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    private static string TextoDoDecimal(decimal valor) => valor.ToString(CultureInfo.InvariantCulture);

    private static string TextoDoInstante(DateTimeOffset instante) => instante.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset LerInstante(string texto) =>
        DateTimeOffset.Parse(texto, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal);

    private static decimal LerDecimal(string texto) => decimal.Parse(texto, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    private static long? NumeroOuNulo(SqliteDataReader leitor, int coluna) => leitor.IsDBNull(coluna) ? null : leitor.GetInt64(coluna);
}
