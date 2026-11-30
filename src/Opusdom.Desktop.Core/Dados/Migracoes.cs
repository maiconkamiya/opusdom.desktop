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
    ];
}
