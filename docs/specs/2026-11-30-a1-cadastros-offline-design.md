# A1: Cadastros offline (carga, delta, reconciliação e consulta)

Fase A1 do plano "OpusDom Desktop (Pedido de venda offline)". Depois do login (A0), o app baixa os cadastros de que o pedido precisa, os mantém
atualizados e permite **consultar clientes e produtos sem internet**. Sem editor de pedido (A2) e sem fila de envio (A3).

Contrato do servidor: spec `docs/superpowers/specs/2026-11-30-sincronizacao-app-desktop-design.md` do repo `maiconkamiya/opusdom.app` (fase S2,
issue #1827), que está sendo implementada em paralelo. **Leia a spec da S2 inteira** (manifesto, delta, `ids`, `?ids=`, campos por entidade) e,
se o código da S2 já estiver em `/home/user/opusdom.app`, confira os nomes de campo nele. Se o servidor real divergir da spec, a spec vale e a
divergência vai no relatório.

## Decisões já tomadas

- Mesmos pacotes da A0 (nenhum novo). SQLite local (`Microsoft.Data.Sqlite`), mesma pasta de dados e mesmo mecanismo de migrações (a A1 é a migração 2).
- **Padrão de sincronização** (decidido com o dono): manifesto + delta + reconciliação.
  1. `GET /api/mobile/v1/sincronizacao/manifesto` devolve, por entidade, `{entidade, ultima_versao, total}`.
  2. Para cada entidade (ordem do manifesto: `empresas`, `regioes`, `tipos_cobranca`, `planos_pagamento`, `clientes`, `produtos`, `precos`), baixa o delta
     (`GET /sincronizacao/{entidade}?desde=&cursor=&limite=500`) quando `ultima_versao` do servidor for maior que a marca local **ou** o `total` do servidor
     for diferente da contagem local de ativos. O `desde` é a **marca local menos 5 minutos** (sobreposição, tolerância a transação lenta); a gravação é por
     `id` (upsert), então repetir é inofensivo. Sem marca local (primeira vez) não envia `desde`.
  3. A **nova marca** da entidade é a `ultima_versao` do manifesto lida **antes** de baixar, e só é gravada depois que o delta inteiro foi aplicado sem erro.
  4. **Reconciliação**: terminado o delta, se a contagem local de ativos da entidade ainda difere do `total` do manifesto, chame `GET .../ids`, apague local o que
     não está na lista, baixe o que falta por `GET ...?ids=` (lotes de 200) e recontagem. Se continuar divergente, marque a entidade como `divergente`
     (sem apagar nada), tente de novo no próximo ciclo e mostre o aviso na tela de status.
  5. Item com `ativo: false` é gravado como inativo (some das buscas e dos seletores, mas o registro fica, porque pedido antigo pode apontar para ele).
- O websocket (aviso de mudança) **não** entra nesta fase; só o ciclo de verificação.
- O servidor sempre revalida tudo no envio do pedido: o dado local serve para a experiência, não é a autoridade (mas deve ser confiável).
- Interface e texto em pt-BR, marca da A0, sem gradiente e sem sombra, sem travessão nos textos, dados fictícios.

## Core

### Banco (migração 2, idempotente, uma transação)
Tabelas (nomes em português, `id` = id do servidor, `INTEGER PRIMARY KEY`, `ativo INTEGER NOT NULL`):
`empresas`, `regioes` (com `acres_desc` TEXT decimal), `tipos_cobranca` (com `empresa_ids` e `plano_ids` em tabelas de ligação
`tipo_cobranca_empresas` e `tipo_cobranca_planos`), `planos_pagamento`, `clientes` (campos da spec S2 + coluna `busca` normalizada), `cliente_enderecos`,
`produtos` (+ `busca` normalizada), `precos` (`id`, `empresa_id`, `regiao_id`, `produto_id`, `preco_venda`, `preco_minimo`, `desconto_max_percentual` como TEXT
decimal; índice em `(empresa_id, regiao_id, produto_id)`), e `sincronizacao_entidade` (`entidade` PK, `marca_local`, `ultima_sincronizacao_em`,
`total_servidor`, `situacao`: `ok`, `divergente`, `nunca`). Índices para busca por `busca`, `cpf_cnpj`, `sku`, `ean`. Valores monetários e percentuais ficam
como TEXT decimal e viram `decimal` no C# (nunca `double`).
Sair da conta (A0) já apaga o arquivo inteiro: confirme com teste que as tabelas novas somem junto.

### Sincronizador
- `SincronizadorDeCadastros.SincronizarAsync(IProgress<ProgressoDaSincronizacao>?, CancellationToken)`: um ciclo completo (algoritmo acima). Uma execução por vez
  (se já houver uma em andamento, a segunda espera ou retorna `JaEmAndamento`; escolha e teste). Falha de rede no meio: o que já foi gravado fica (transação por
  página), a marca não avança, devolve `ResultadoDaSincronizacao` (por entidade: baixados, removidos, situação) sem lançar exceção para a UI.
- 401 durante o ciclo: a sessão vira vencida (comportamento da A0), o ciclo termina e nada é apagado.
- Sem a permissão `tenant.pedidos-venda.gerenciar` na `Sessao`, não sincroniza e informa "Sua conta não tem permissão para montar pedidos de venda." (o servidor responderia 403).
- Gatilhos (um `AgendadorDeSincronizacao`, relógio e `MonitorDeConexao` injetáveis): depois do login, ao abrir o app com sessão em dia e conexão, quando o monitor volta
  a `Conectado`, a cada 10 minutos enquanto `Conectado` e sob demanda ("Sincronizar agora"). Nunca com sessão vencida ou sem conexão.
- Normalização de busca: minúsculas, sem acento (`Normalize(FormD)` sem marcas), espaços colapsados; CPF/CNPJ só dígitos (CNPJ alfanumérico mantém letras maiúsculas).

### Consulta local
- `CatalogoLocal.BuscarClientes(texto, empresaId?, limite, deslocamento)`: casa por nome, fantasia, documento (só dígitos ou parcial) e id; só ativos por padrão (parâmetro `incluirInativos`).
  `ObterCliente(id)` com endereços.
- `CatalogoLocal.BuscarProdutos(texto, limite, deslocamento)`: nome, SKU, EAN; só ativos por padrão. `ObterProduto(id)`.
- `PrecoLocal.Calcular(empresaId, regiaoId, produtoId)` → `PrecoDoItem { Final, Minimo, DescontoMaximoPercentual }` ou `null` sem linha de preço ativa. Fórmula do servidor
  (`TabelaPrecoService::precoFinal`): `acres = regioes.acres_desc`; `final = round(preco_venda × (1 + acres/100), 4)`; `minimo = round(preco_minimo × (1 + acres/100), 4)`.
  Arredondamento `MidpointRounding.AwayFromZero` (PHP `round`). Aritmética em `decimal`.
- `StatusDosDados`: por entidade, data da última sincronização e situação; texto "Atualizado há 5 min" / "Sem sincronizar" / "Divergente".

## App

- A tela inicial ganha navegação lateral estreita com **Clientes** e **Produtos** (só as que existem; nada de "Pedidos" ainda) e, no cabeçalho, o status dos dados
  ("Dados atualizados há 5 min", "Sincronizando clientes 1.200 de 5.000", "Sem conexão, dados de 14:32") com o botão **Sincronizar agora**.
- **Clientes**: campo de busca (debounce de 250 ms), lista rolável com nome, fantasia, documento mascarado e cidade; detalhe à direita com endereços, região, tipo de cobrança e plano
  padrão (nomes, não ids). Estado vazio antes da primeira carga: online "Baixando cadastros pela primeira vez..." com barra de progresso; offline "Conecte-se à internet para baixar os cadastros pela primeira vez."
- **Produtos**: busca, lista (nome, SKU, EAN, unidade) e detalhe com a tabela de preços por empresa e região (final e mínimo, via `PrecoLocal`), com seletor de empresa e região.
- Aviso quando uma entidade está `divergente`. Faixa de sessão vencida da A0 continua e pausa a sincronização.
- Lista com virtualização (milhares de linhas) e busca em segundo plano (não trava a janela).
- MVVM, lógica em view models e no Core.

## Testes esperados

Core (sem tela, servidor **simulado** por um `ServidorFalso` em memória que implementa manifesto, delta com cursor, `ids` e `?ids=`, escopo e `updated_at`):
primeira carga completa das 7 entidades; delta só traz o que mudou; sobreposição de 5 minutos (item com `updated_at` pouco antes da marca é regravado sem duplicar); marca só avança depois do delta
inteiro (falha de rede na página 3 deixa a marca antiga e as páginas 1 e 2 gravadas, e o ciclo seguinte completa); exclusão física no servidor detectada pela contagem e removida pela reconciliação;
perda de escopo (cliente some do `ids`) removida; item inativo gravado como `ativo:false` e fora da busca; entidade que continua divergente vira `divergente` sem apagar nada; tipo de cobrança com empresas/planos
(tabelas de ligação) refeitas a cada delta; busca sem acento e sem caixa, por documento parcial, por EAN; paginação da busca; `PrecoLocal` com casos numéricos (base 100,00, acres 10,00 → final 110,0000;
mínimo 80,00 → 88,0000; acres negativo; arredondamento de 4 casas em valor com 5 casas) e `null` sem preço; migração 2 a partir de um banco A0 existente (dados da A0 intactos); sair da conta apaga tudo;
401 durante o ciclo marca a sessão vencida sem apagar; sem permissão não sincroniza.
App (headless): tela de Clientes com busca filtra a lista; produto mostra preço por região; estado vazio offline; status "Sincronizando" com progresso; botão "Sincronizar agora" dispara um ciclo.

## Sabotagens mínimas (o subagente confirma e reverte cada uma)

1. Avançar a marca antes de terminar o delta: o teste de falha na página 3 tem de falhar.
2. Pular a reconciliação: o teste de exclusão física tem de falhar.
3. Tirar a sobreposição de 5 minutos: o teste do item com `updated_at` logo antes da marca tem de falhar.
4. Calcular o mínimo sem o ajuste da região: o teste numérico de `PrecoLocal` tem de falhar.

## Versão

`Directory.Build.props` 0.1.0 → **0.2.0** (funcionalidade) e seção `## [0.2.0] – AAAA-MM-DD` no `CHANGELOG.md`, para quem usa o app ("Adicionado: cadastros de clientes e produtos baixados para uso sem internet...").

## Fora de escopo

Editor de pedido, fila de envio, websocket, imagens de produto, estoque, criar/editar cliente, instalador e publicação, qualquer dado fiscal.

## Entrega do subagente

Commits e push na branch indicada (sem abrir PR); números reais de `dotnet build -c Release` (avisos e erros) e `dotnet test -c Release` (por projeto: total, falhas, pulados); as quatro sabotagens;
captura das telas de Clientes e Produtos em `docs/capturas/a1-clientes.png` e `docs/capturas/a1-produtos.png` (headless, dados fictícios, sem "Invalid Date"); e o que ficou de fora. Teste de volume: um teste (pode ser marcado
como lento) com 20.000 clientes e 20.000 produtos: tempo da carga inicial no Core com servidor falso e tempo da busca (relate os milissegundos; busca abaixo de 100 ms é a meta).

## Sem prova (esperado)

Servidor real (a S2 ainda não está em produção), Windows real (DPI, Open Sans, rolagem de lista grande), volume real.
