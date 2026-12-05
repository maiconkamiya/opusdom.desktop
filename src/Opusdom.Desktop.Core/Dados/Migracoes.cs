using System.Collections.Generic;

namespace Opusdom.Desktop.Core.Dados;

/// <summary>
/// Os passos do esquema do banco local, em ordem. As fases seguintes acrescentam passos no fim da lista; um passo já publicado nunca é editado.
/// </summary>
public static class Migracoes
{
    /// <summary>Todos os passos conhecidos por esta versão do app.</summary>
    public static IReadOnlyList<Migracao> Todas { get; } =
    [
        new(
            1,
            "configuracao e sessao",
            """
            CREATE TABLE configuracao (
                chave TEXT NOT NULL PRIMARY KEY,
                valor TEXT NOT NULL
            );
            CREATE TABLE sessao (
                id INTEGER NOT NULL PRIMARY KEY CHECK (id = 1),
                usuario_id INTEGER NOT NULL,
                usuario_nome TEXT NOT NULL,
                usuario_email TEXT NOT NULL,
                tenant_id TEXT NOT NULL,
                tenant_nome TEXT NOT NULL,
                permissoes TEXT NOT NULL,
                expira_em TEXT NULL,
                vencida INTEGER NOT NULL DEFAULT 0,
                perfil_atualizado_em TEXT NULL,
                tem_token INTEGER NOT NULL DEFAULT 0
            );
            """),
        new(
            2,
            "cadastros offline (A1): empresas, regioes, tipos de cobranca, planos, clientes, produtos, precos e o estado da sincronizacao",
            """
            CREATE TABLE IF NOT EXISTS empresas (
                id INTEGER NOT NULL PRIMARY KEY,
                razao_social TEXT NOT NULL,
                nome_fantasia TEXT NULL,
                cnpj TEXT NULL,
                uf TEXT NULL,
                ativo INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS regioes (
                id INTEGER NOT NULL PRIMARY KEY,
                nome TEXT NOT NULL,
                acres_desc TEXT NOT NULL,
                ativo INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS planos_pagamento (
                id INTEGER NOT NULL PRIMARY KEY,
                nome TEXT NOT NULL,
                num_parcelas INTEGER NULL,
                primeiro_vencimento_dias INTEGER NULL,
                ativo INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS tipos_cobranca (
                id INTEGER NOT NULL PRIMARY KEY,
                nome TEXT NOT NULL,
                ativo INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS tipo_cobranca_empresas (
                tipo_cobranca_id INTEGER NOT NULL REFERENCES tipos_cobranca (id) ON DELETE CASCADE,
                empresa_id INTEGER NOT NULL,
                PRIMARY KEY (tipo_cobranca_id, empresa_id)
            );
            CREATE TABLE IF NOT EXISTS tipo_cobranca_planos (
                tipo_cobranca_id INTEGER NOT NULL REFERENCES tipos_cobranca (id) ON DELETE CASCADE,
                plano_pagamento_id INTEGER NOT NULL,
                PRIMARY KEY (tipo_cobranca_id, plano_pagamento_id)
            );
            CREATE TABLE IF NOT EXISTS clientes (
                id INTEGER NOT NULL PRIMARY KEY,
                tipo TEXT NULL,
                cpf_cnpj TEXT NULL,
                documento_busca TEXT NOT NULL,
                nome TEXT NOT NULL,
                nome_fantasia TEXT NULL,
                busca TEXT NOT NULL,
                regiao_id INTEGER NULL,
                tipo_cobranca_id INTEGER NULL,
                plano_pagamento_id INTEGER NULL,
                consumidor_final INTEGER NOT NULL,
                ativo INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS cliente_enderecos (
                id INTEGER NOT NULL PRIMARY KEY,
                cliente_id INTEGER NOT NULL REFERENCES clientes (id) ON DELETE CASCADE,
                apelido TEXT NULL,
                logradouro TEXT NULL,
                numero TEXT NULL,
                complemento TEXT NULL,
                bairro TEXT NULL,
                cidade TEXT NULL,
                uf TEXT NULL,
                cep TEXT NULL
            );
            CREATE TABLE IF NOT EXISTS produtos (
                id INTEGER NOT NULL PRIMARY KEY,
                sku TEXT NULL,
                nome TEXT NOT NULL,
                ean TEXT NULL,
                unidade_medida TEXT NULL,
                busca TEXT NOT NULL,
                ativo INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS precos (
                id INTEGER NOT NULL PRIMARY KEY,
                empresa_id INTEGER NOT NULL,
                regiao_id INTEGER NULL,
                produto_id INTEGER NOT NULL,
                preco_venda TEXT NOT NULL,
                preco_minimo TEXT NULL,
                desconto_max_percentual TEXT NULL,
                ativo INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS sincronizacao_entidade (
                entidade TEXT NOT NULL PRIMARY KEY,
                marca_local TEXT NULL,
                ultima_sincronizacao_em TEXT NULL,
                total_servidor INTEGER NULL,
                situacao TEXT NOT NULL DEFAULT 'nunca' CHECK (situacao IN ('nunca', 'ok', 'divergente'))
            );

            CREATE INDEX IF NOT EXISTS ix_clientes_busca ON clientes (busca);
            CREATE INDEX IF NOT EXISTS ix_clientes_cpf_cnpj ON clientes (cpf_cnpj);
            CREATE INDEX IF NOT EXISTS ix_clientes_documento_busca ON clientes (documento_busca);
            CREATE INDEX IF NOT EXISTS ix_cliente_enderecos_cliente ON cliente_enderecos (cliente_id);
            CREATE INDEX IF NOT EXISTS ix_produtos_busca ON produtos (busca);
            CREATE INDEX IF NOT EXISTS ix_produtos_sku ON produtos (sku);
            CREATE INDEX IF NOT EXISTS ix_produtos_ean ON produtos (ean);
            CREATE INDEX IF NOT EXISTS ix_precos_empresa_regiao_produto ON precos (empresa_id, regiao_id, produto_id);
            CREATE INDEX IF NOT EXISTS ix_precos_produto ON precos (produto_id);
            """),
        new(
            3,
            "pedido de venda offline (A2): pedidos e itens montados neste computador",
            """
            CREATE TABLE IF NOT EXISTS pedidos_locais (
                id TEXT NOT NULL PRIMARY KEY,
                numero_local INTEGER NOT NULL,
                situacao TEXT NOT NULL,
                orcamento INTEGER NOT NULL DEFAULT 0,
                empresa_id INTEGER NULL,
                cliente_id INTEGER NULL,
                regiao_id INTEGER NULL,
                tipo_cobranca_id INTEGER NULL,
                plano_pagamento_id INTEGER NULL,
                cliente_endereco_id INTEGER NULL,
                data_prevista TEXT NULL,
                observacao TEXT NULL,
                frete TEXT NOT NULL DEFAULT '0',
                desconto TEXT NOT NULL DEFAULT '0',
                criado_em TEXT NOT NULL,
                atualizado_em TEXT NOT NULL,
                fechado_em TEXT NULL
            );
            CREATE TABLE IF NOT EXISTS pedido_itens_locais (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                pedido_id TEXT NOT NULL REFERENCES pedidos_locais (id) ON DELETE CASCADE,
                ordem INTEGER NOT NULL,
                produto_id INTEGER NOT NULL,
                descricao TEXT NOT NULL,
                unidade_medida TEXT NULL,
                quantidade TEXT NOT NULL,
                preco_unitario TEXT NOT NULL,
                desconto TEXT NOT NULL DEFAULT '0'
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_pedidos_locais_numero ON pedidos_locais (numero_local);
            CREATE INDEX IF NOT EXISTS ix_pedidos_locais_situacao ON pedidos_locais (situacao);
            CREATE INDEX IF NOT EXISTS ix_pedidos_locais_cliente ON pedidos_locais (cliente_id);
            CREATE INDEX IF NOT EXISTS ix_pedidos_locais_atualizado ON pedidos_locais (atualizado_em);
            CREATE INDEX IF NOT EXISTS ix_pedido_itens_locais_pedido ON pedido_itens_locais (pedido_id, ordem);
            """),
        new(
            4,
            "fila de envio dos pedidos (A3): chave de idempotencia, tentativas, resposta do servidor e recusa",
            """
            ALTER TABLE pedidos_locais ADD COLUMN chave_idempotencia TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN tentativas INTEGER NOT NULL DEFAULT 0;
            ALTER TABLE pedidos_locais ADD COLUMN proxima_tentativa_em TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN ultimo_erro TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN enviado_em TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN servidor_pedido_id INTEGER NULL;
            ALTER TABLE pedidos_locais ADD COLUMN servidor_status TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN servidor_motivo_bloqueio TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN servidor_total TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN recusa_codigo TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN recusa_mensagem TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN recusa_erros_json TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN recusa_preco_minimo TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN recusa_preco_final TEXT NULL;

            CREATE INDEX IF NOT EXISTS ix_pedidos_locais_situacao_fechado ON pedidos_locais (situacao, fechado_em);

            UPDATE pedidos_locais
            SET chave_idempotencia = lower(hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-4' || substr(hex(randomblob(2)), 2) || '-'
                                           || substr('89ab', abs(random()) % 4 + 1, 1) || substr(hex(randomblob(2)), 2) || '-' || hex(randomblob(6)))
            WHERE situacao = 'fechado' AND chave_idempotencia IS NULL;
            """),
        new(
            5,
            "acompanhamento dos pedidos enviados (A4): status anterior, quando mudou, ultima consulta, nao encontrado e mudanca ainda nao vista",
            """
            ALTER TABLE pedidos_locais ADD COLUMN servidor_status_anterior TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN servidor_status_mudou_em TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN servidor_status_atualizado_em TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN servidor_nao_encontrado INTEGER NOT NULL DEFAULT 0;
            ALTER TABLE pedidos_locais ADD COLUMN servidor_status_visto INTEGER NOT NULL DEFAULT 1;

            CREATE INDEX IF NOT EXISTS ix_pedidos_locais_acompanhamento ON pedidos_locais (situacao, servidor_status_atualizado_em);
            """),
        new(
            6,
            "pedido em abas (A6): retirada, transportadora, frete, presenca, fiscal e volumes, descricao do item; flags de cliente e intervalo do plano",
            """
            ALTER TABLE pedidos_locais ADD COLUMN endereco_retirada_empresa_id INTEGER NULL;
            ALTER TABLE pedidos_locais ADD COLUMN transportadora_id INTEGER NULL;
            ALTER TABLE pedidos_locais ADD COLUMN frete_modalidade INTEGER NULL;
            ALTER TABLE pedidos_locais ADD COLUMN indicador_presenca INTEGER NULL;
            ALTER TABLE pedidos_locais ADD COLUMN natureza_operacao TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN especie TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN cpf_cnpj_consumidor TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN volume INTEGER NULL;
            ALTER TABLE pedidos_locais ADD COLUMN peso_bruto TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN peso_liquido TEXT NULL;
            ALTER TABLE pedidos_locais ADD COLUMN info_adicionais TEXT NULL;
            ALTER TABLE pedido_itens_locais ADD COLUMN descricao_editada TEXT NULL;

            ALTER TABLE clientes ADD COLUMN transportadora INTEGER NOT NULL DEFAULT 0;
            ALTER TABLE clientes ADD COLUMN fornecedor INTEGER NOT NULL DEFAULT 0;
            ALTER TABLE planos_pagamento ADD COLUMN intervalo_dias INTEGER NULL;

            UPDATE sincronizacao_entidade SET marca_local = NULL WHERE entidade IN ('clientes', 'planos_pagamento');
            """),
        new(
            7,
            "cliente novo na pesquisa do pedido (A7): clientes pendentes de cadastro no servidor e os padroes do cliente novo",
            """
            CREATE TABLE IF NOT EXISTS clientes_pendentes (
                uuid TEXT NOT NULL PRIMARY KEY,
                id_local INTEGER NOT NULL UNIQUE,
                corpo TEXT NOT NULL,
                situacao TEXT NOT NULL DEFAULT 'pendente' CHECK (situacao IN ('pendente', 'enviando', 'cadastrado', 'vinculado', 'recusado')),
                tentativas INTEGER NOT NULL DEFAULT 0,
                proxima_tentativa_em TEXT NULL,
                ultimo_erro TEXT NULL,
                id_servidor INTEGER NULL,
                criado_em TEXT NOT NULL,
                atualizado_em TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS padroes_cliente_novo (
                id INTEGER NOT NULL PRIMARY KEY CHECK (id = 1),
                regiao_id INTEGER NULL,
                tipo_cobranca_id INTEGER NULL,
                plano_pagamento_id INTEGER NULL,
                atualizado_em TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_clientes_pendentes_situacao ON clientes_pendentes (situacao, criado_em);
            """),
        new(
            8,
            "foto e informacoes do produto (A17): descricao, endereco da imagem e secao; a carga completa de produtos volta a rodar uma vez",
            """
            ALTER TABLE produtos ADD COLUMN descricao TEXT NULL;
            ALTER TABLE produtos ADD COLUMN imagem_url TEXT NULL;
            ALTER TABLE produtos ADD COLUMN secao_nome TEXT NULL;

            UPDATE sincronizacao_entidade SET marca_local = NULL, situacao = 'nunca' WHERE entidade = 'produtos';
            """),
    ];
}
