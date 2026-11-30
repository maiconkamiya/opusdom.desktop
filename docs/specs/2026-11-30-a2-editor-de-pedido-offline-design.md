# A2: Editor de pedido de venda offline

Fase A2 do plano "OpusDom Desktop (Pedido de venda offline)". Com os cadastros no banco local (A1), o vendedor **monta, edita e fecha pedidos sem
internet**. Esta fase termina no pedido **fechado** (pronto para enviar). O envio, a fila e o retorno do servidor são da A3.

Contrato do servidor: S1 (`POST /api/mobile/v1/pedidos-venda`), spec `docs/superpowers/specs/2026-11-30-pedido-venda-app-desktop-api-design.md` do repo
`maiconkamiya/opusdom.app` (PR #1829, issue #1827), e S2 para os cadastros (já usados pela A1). **Leia a spec da S1 inteira.** O servidor continua sendo
a autoridade (revalida tudo no envio); o app valida e calcula o que dá offline, só para a experiência e para não montar pedido que o servidor vai recusar.
O app **nunca** calcula imposto nem decide crédito e estoque.

## Decisões já tomadas

- Só **Saída normal** e **orçamento** (`rascunho: true` na S1). Nada de Pecuária, veículo, chassi, devolução ou outro tipo.
- **Preço abaixo do mínimo é bloqueado offline** (o servidor também recusa, 422 `preco_abaixo_minimo`, e não há autorização de gestor nesta rota).
- Pedido local = **UUID gerado no aparelho** (será a `referencia_externa` da S1). O UUID nasce na criação e nunca muda (nem ao reabrir, editar ou duplicar a ideia de "mesmo pedido").
- Situações locais nesta fase: `Rascunho` (editável, salvo sozinho) e `Fechado` (pronto para enviar, somente leitura; pode ser **reaberto** enquanto não foi enviado).
  A3 acrescenta `Enviando`, `Enviado`, `Recusado` etc. A coluna de situação é TEXT e o código não pode quebrar com valor desconhecido.
- `criado_offline_em` (S1) = o instante em que o vendedor **fecha** o pedido (UTC, ISO-8601 com `Z`), regravado se ele reabrir e fechar de novo. Rascunho não tem.
- Arquitetura aberta a módulos (decisão do dono): o pedido entra numa pasta própria `Pedidos` no Core e no App; nada de regra de pedido em código compartilhado
  (sessão, banco, API, sincronização, tema). A janela ganha o item de navegação **Pedidos** ao lado de Clientes e Produtos.
- Mesmos pacotes (nenhum novo). Interface e texto em pt-BR, marca da A0, sem gradiente e sem sombra, **sem travessão** nos textos, dados fictícios.

## Core (`Opusdom.Desktop.Core/Pedidos`)

### Banco (migração 3, idempotente, uma transação)
- `pedidos_locais`: `id` TEXT PK (UUID), `situacao` TEXT, `orcamento` INTEGER (0/1), `empresa_id`, `cliente_id`, `regiao_id`, `tipo_cobranca_id`, `plano_pagamento_id`,
  `cliente_endereco_id` (todos INTEGER NULL), `data_prevista` TEXT NULL (`yyyy-MM-dd`), `observacao` TEXT NULL, `frete` e `desconto` TEXT decimal (padrão `0`),
  `criado_em`, `atualizado_em`, `fechado_em` (TEXT ISO-8601 UTC; `fechado_em` NULL em rascunho), `numero_local` INTEGER (sequência para mostrar "Pedido 12" na lista).
- `pedido_itens_locais`: `id` INTEGER PK AUTOINCREMENT, `pedido_id` TEXT FK com `ON DELETE CASCADE`, `ordem` INTEGER, `produto_id` INTEGER, `descricao` TEXT (nome do produto
  no momento, para o pedido continuar legível se o cadastro mudar), `unidade_medida` TEXT, `quantidade` TEXT decimal, `preco_unitario` TEXT decimal, `desconto` TEXT decimal (padrão `0`).
- Valores em TEXT decimal e `decimal` no C# (nunca `double`). Índices em `situacao` e `cliente_id`.
- Migração 3 sobre um banco da A1 deixa os dados da A0 e da A1 intactos. Sair da conta (A0) apaga o arquivo inteiro: confirme com teste que as tabelas novas somem.

### Modelo e repositório
- `PedidoLocal` e `ItemDoPedidoLocal` (records imutáveis, `decimal` para valores). `RepositorioDePedidos`: `Criar()` (devolve rascunho vazio com UUID novo), `Obter(id)`, `Salvar(pedido)`
  (substitui cabeçalho e itens numa transação, atualiza `atualizado_em`), `Listar(situacao?, texto?, limite, deslocamento)` (busca pelo nome do cliente, normalizada como na A1, e por número local),
  `Excluir(id)` (só rascunho ou fechado; A3 proíbe o resto), `Fechar(id)` e `Reabrir(id)` (validam antes, veja abaixo), `ContarNaoEnviados()`.
- O `Salvar` aceita pedido incompleto (rascunho). Quem fecha passa pelo validador.

### Regras offline (`ValidadorDoPedido`)
Devolve uma lista de problemas com campo e texto em pt-BR (`Itens[2].PrecoUnitario`, `Cabecalho.Cliente` etc.). **Fechar** só passa sem problema. Salvar rascunho nunca bloqueia.
- Cliente obrigatório e **ativo**; empresa obrigatória (do cadastro local de empresas, ativa); região obrigatória (padrão: a do cliente) e ativa.
- Tipo de cobrança: se informado, ativo e **permitido para a empresa** (`empresa_ids` vazio = todas, como `TipoCobranca::permiteEmpresa`). Plano: se informado, ativo e **vinculado ao tipo**
  (`plano_ids`; lista vazia = nenhum plano aceito com aquele tipo, como o servidor). Padrão vem do cliente. Endereço, se informado, é do cliente.
- Pelo menos 1 e no máximo **100 itens**. Produto ativo; quantidade > 0, máx. 99.999.999, até 4 casas; preço unitário ≥ 0, até 4 casas, máx. 99.999.999; desconto do item ≥ 0, até 2 casas,
  **não passa do valor bruto** do item. Frete e desconto do pedido ≥ 0, 2 casas; **desconto do pedido não passa de (soma dos itens + frete)**.
- **Preço mínimo**: para cada item, o preço unitário não pode ser menor que o `Minimo` de `PrecoLocal.Calcular(empresa, região, produto)`. Sem linha de preço ativa para a combinação, o item
  **não pode ser incluído** ("Sem preço cadastrado para esta empresa e região"), porque não há mínimo para conferir. Trocar empresa ou região revalida e mostra o que ficou fora da regra, sem apagar nada.
- `data_prevista`, se informada, não é anterior a hoje.

### Cálculo (`CalculoDoPedido`), `decimal` com `MidpointRounding.AwayFromZero`
Mesma conta do servidor (`PedidoVendaIntegracaoService`): `bruto = quantidade × preço` ; `total_item = round(max(0, bruto − desconto_item), 2)` ;
`subtotal = round(Σ total_item, 2)` ; `total = round(subtotal + frete − desconto_pedido, 2)`. É uma **estimativa** (sem imposto): a tela escreve "Total estimado" e o texto de apoio
"O valor final é calculado pelo servidor ao enviar."

### Corpo da S1 (`MontadorDoCorpoDoPedido`)
Gera o JSON do `POST /pedidos-venda` a partir do pedido **fechado**: `referencia_externa` (UUID), `empresa_id`, `cliente_id`, `regiao_id`, `tipo_cobranca_id`, `plano_pagamento_id`, `cliente_endereco_id`
(os nulos saem omitidos), `data_prevista`, `observacao`, `frete`/`desconto` (string com 2 casas), `rascunho` (`true` só em orçamento), `criado_offline_em` e `itens[]` com `produto_id`, `quantidade` (4 casas),
`preco_unitario` (4 casas), `desconto` (2 casas). Teste de contrato: o JSON gerado cumpre as regras do `CriarPedidoVendaMobileRequest` (obrigatórios, formatos, `uuid`, limites) conforme a spec da S1.
O envio em si (cabeçalho `Idempotency-Key`, tratamento de 201/200/409/422) é da A3.

## App (`Opusdom.Desktop.App`, pasta Pedidos)
- Navegação lateral ganha **Pedidos** (primeira, antes de Clientes). Tela de **lista**: busca, filtro de situação (Todos, Rascunho, Fechado), cada linha com "Pedido N", cliente, empresa, total estimado, situação e data;
  botão **Novo pedido**. Estado vazio: "Nenhum pedido ainda. Clique em Novo pedido para começar."
  Sem cadastros baixados (A1 ainda não terminou a primeira carga): botão desabilitado com a explicação, igual ao estado vazio de Clientes.
- **Editor** (à direita da lista ou tela cheia, o que casar melhor com a janela; documente a escolha):
  - Cabeçalho: cliente (busca local com a mesma lógica da tela de Clientes; ao escolher, preenche região, tipo de cobrança, plano e endereço padrão), empresa (se só há uma, já vem escolhida), região,
    tipo de cobrança e plano (só as opções válidas para a empresa e o tipo), endereço, data prevista, observação, interruptor **Orçamento**.
  - Itens: tabela com produto (busca por nome, SKU ou EAN), quantidade, preço unitário (inicia no preço final da tabela, editável), desconto, total do item; adicionar, remover e reordenar não é necessário.
    O mínimo aparece ao lado do preço ("Mínimo R$ 88,00"); preço abaixo do mínimo ganha erro em linha e impede **Fechar**.
  - Rodapé: subtotal, frete, desconto do pedido, **total estimado**, e a lista de problemas que impedem o fechamento (clicar leva ao campo).
  - **Salvar automático** a cada alteração (debounce de 500 ms) e ao sair da tela, com indicação "Salvo agora". Botões: **Fechar pedido**, **Excluir** (com confirmação), e em pedido fechado **Reabrir**.
    Pedido fechado é somente leitura e mostra "Pronto para enviar. O envio chega na próxima versão." (a A3 troca esse texto).
- **Sair da conta**: o diálogo de confirmação da A0 passa a avisar quando há pedidos locais ("Há 2 pedidos que ainda não foram enviados. Sair apaga esses pedidos deste computador.") usando `ContarNaoEnviados()`.
- Funciona sem internet e com sessão vencida (o editor não depende de rede; só o envio, na A3, depende). Faixa de sessão vencida da A0 continua.
- Lista e busca de produto/cliente no editor em segundo plano (não travam a janela), reaproveitando `CatalogoLocal` e `PrecoLocal` da A1. MVVM, lógica em view models e no Core.

## Testes esperados

Core (sem tela e sem rede): migração 3 a partir de banco A1 (dados A0/A1 intactos) e idempotência; sair da conta apaga as tabelas; criar, salvar, obter (ida e volta com todos os campos e `decimal` exato), listar (filtros e busca sem acento),
excluir (cascata nos itens), fechar (grava `fechado_em`), reabrir e fechar de novo (UUID igual, `fechado_em` novo); UUID único; cálculo numérico (casos de tabela: quantidade com 4 casas, preço com 4 casas, desconto de item,
total do item que zera, subtotal, frete, desconto do pedido, arredondamento de meio para longe do zero, valores grandes); validador (um teste por regra, incluindo mínimo com `PrecoLocal` e região com acréscimo,
item sem preço cadastrado, 100 itens passa e 101 não, desconto maior que o item, desconto maior que o pedido, tipo de cobrança restrito por empresa, plano não vinculado ao tipo, endereço de outro cliente, cliente inativo,
data prevista no passado); troca de empresa/região revalida; montador do corpo (contrato da S1, omissão de nulos, formatos decimais, orçamento, `criado_offline_em` em UTC com `Z`).
App (headless): criar pedido ponta a ponta (escolher cliente preenche padrões, adicionar item usa o preço da tabela, total atualiza, fechar); preço abaixo do mínimo bloqueia o fechamento e mostra o motivo;
salvar automático (fecha e reabre o app e o rascunho está lá); reabrir pedido fechado; estado vazio da lista; botão desabilitado sem cadastros; aviso no diálogo de Sair com pedidos não enviados e sem aviso quando não há.

## Sabotagens mínimas (o subagente confirma e reverte cada uma)

1. Remover a checagem do preço mínimo: o teste do validador e o do fechamento na tela têm de falhar.
2. Arredondar o total do item truncando em vez de meio para longe do zero: o teste numérico tem de falhar.
3. Não descontar `desconto_item` do total do item: o teste de cálculo tem de falhar.
4. Aceitar plano não vinculado ao tipo de cobrança: o teste da regra tem de falhar.
5. Gravar `fechado_em` ao criar em vez de ao fechar: o teste de rascunho sem data e o de reabrir têm de falhar.

## Versão

`Directory.Build.props` 0.2.0 → **0.3.0** e seção `## [0.3.0] – 2026-11-30` no `CHANGELOG.md`, para quem usa o app ("Adicionado: pedidos de venda offline, montar e fechar sem internet...").

## Fora de escopo

Envio, fila, tentativas, resposta do servidor (A3); lista de pendências e cancelamento online (A4); autorização de gestor; outros tipos de pedido; impressão; imagens de produto; criar cliente no pedido;
websocket; instalador.

## Entrega do subagente

Commits e push na branch indicada (sem abrir PR); números reais de `dotnet build -c Release` (avisos e erros) e `dotnet test -c Release` (por projeto: total, falhas, pulados); as cinco sabotagens;
capturas `docs/capturas/a2-pedidos.png` (lista) e `docs/capturas/a2-editor.png` (editor com itens, mínimo visível e total; headless, dados fictícios, sem "Invalid Date"); decisões tomadas fora do óbvio; e o que ficou de fora.
Teste de volume: um teste (pode ser marcado como lento) com 5.000 pedidos de 10 itens: tempo de listagem e de busca e tempo de salvar um pedido de 100 itens (milissegundos; meta abaixo de 100 ms por operação).

## Sem prova (esperado)

Servidor real (S1 ainda não está em produção), Windows real (DPI, Open Sans, foco e teclado reais), uso real por vendedor, volume real.
