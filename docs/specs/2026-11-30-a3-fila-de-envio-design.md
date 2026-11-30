# A3: Fila de envio dos pedidos (outbox)

Fase A3 do plano "OpusDom Desktop (Pedido de venda offline)". Pedido **fechado** (A2) passa a ser **enviado sozinho** ao opusdom.app quando houver conexão e sessão em dia, sem
duplicar, sem perder e mostrando ao vendedor o que o servidor respondeu. Fora: lista de pendências com consulta de status no servidor e cancelamento online (A4), websocket, instalador (A5).

Contrato do servidor: S1, spec `docs/superpowers/specs/2026-11-30-pedido-venda-app-desktop-api-design.md` do repo `maiconkamiya/opusdom.app` (PR #1829, issue #1827). **Leia a spec da S1 inteira** e,
para os formatos exatos de resposta, o código dela em `/home/user/opusdom.app` (somente leitura; a branch local `feat/sincronizacao-offline` já contém a S1):
`app/Http/Controllers/Api/Mobile/V1/PedidoVendaController.php` (`store`, `recusaDoPedido`), `app/Http/Middleware/Api/IdempotenciaAppMobile.php` e `IdempotenciaApi.php`,
`tests/Feature/Api/AppMobilePedidoVendaCriarTest.php` (exemplos de corpo e de resposta). Se o servidor real divergir da spec, a spec vale e a divergência vai no relatório. Não modifique nada em `/home/user/opusdom.app`.

## Decisões já tomadas

- O envio é **sequencial** (um pedido por vez, do mais antigo para o mais novo por `fechado_em`) e **automático**: não há botão "Enviar" por pedido (há "Enviar agora" para forçar um ciclo e "Tentar de novo").
- **Idempotência em duas camadas** (S1): `referencia_externa` = UUID do pedido (nunca muda) e cabeçalho `Idempotency-Key`. A chave é guardada no pedido e **gerada de novo a cada fechamento** (A2 `Fechar`),
  porque o corpo muda quando o vendedor corrige e fecha outra vez; a mesma chave é reusada em todas as tentativas do mesmo fechamento. Reenvio do mesmo conteúdo devolve 200 com `repetido: true`, que o app trata como **sucesso**.
- Timeout, queda de rede no meio da resposta e reinício do app com pedido `Enviando` **não sabem** se o servidor criou o pedido: a resposta é sempre reenviar com a mesma chave (seguro pela idempotência). Nunca marcar como enviado sem resposta 2xx.
- Erro **transitório** (sem rede, timeout, 5xx, 429) não é recusa: o pedido volta para a fila com espera crescente. Erro **de negócio** (422, 409) é recusa: o pedido vira `Recusado` com o motivo e **sai da fila** até o vendedor corrigir.
- 401: a sessão vira vencida (comportamento da A0), o ciclo para e **nada é apagado nem marcado como recusado**; o envio retoma quando a pessoa entra de novo. 403 (perdeu `tenant.pedidos-venda.gerenciar`): o ciclo para com aviso "Sua conta não tem permissão para enviar pedidos de venda.", pedidos continuam na fila, nada é recusado.
- O app **não** consulta nem atualiza o status do pedido depois do envio (A4). A3 guarda só a resposta do envio.
- Arquitetura aberta a módulos: tudo do envio na pasta `Pedidos` (Core e App). O `ClienteApi` ganha só a chamada genérica de envio; a regra de fila fica em `Pedidos`.
- Mesmos pacotes (nenhum novo). Interface e texto em pt-BR, marca da A0, sem gradiente e sem sombra, **sem travessão**, dados fictícios.

## Core (`Opusdom.Desktop.Core/Pedidos`)

### Banco (migração 4, idempotente, uma transação)
Em `pedidos_locais`, acrescentar colunas (todas NULL ou com padrão, sem mexer nas existentes): `chave_idempotencia` TEXT, `tentativas` INTEGER NOT NULL DEFAULT 0, `proxima_tentativa_em` TEXT (UTC),
`ultimo_erro` TEXT, `enviado_em` TEXT (UTC), `servidor_pedido_id` INTEGER, `servidor_status` TEXT (Montado, Pendente, Bloqueado, Orcamento... como vier), `servidor_motivo_bloqueio` TEXT,
`servidor_total` TEXT decimal, `recusa_codigo` TEXT, `recusa_mensagem` TEXT, `recusa_erros_json` TEXT, `recusa_preco_minimo` TEXT decimal, `recusa_preco_final` TEXT decimal. Índice em `(situacao, fechado_em)`.
Situações novas (TEXT, o código não quebra com valor desconhecido): `Enviando`, `Enviado`, `Recusado`. `Fechado` passa a significar "na fila". `Fechar` (A2) gera `chave_idempotencia` nova e zera `tentativas`, `proxima_tentativa_em` e `ultimo_erro`.
Migração 4 sobre um banco da A2 deixa tudo intacto (pedidos fechados antigos recebem uma chave ao entrarem na fila). Sair da conta apaga tudo, inclusive a fila: o teste confirma.

### Envio (`EnviadorDePedidos`)
- `EnviarPendentesAsync(IProgress<ProgressoDoEnvio>?, CancellationToken)`: um ciclo. Uma execução por vez (segunda chamada devolve `JaEmAndamento` na hora, como no `SincronizadorDeCadastros`). Devolve `ResultadoDoEnvio` (por pedido: enviado, recusado, adiado; totais), sem lançar exceção para a UI.
- Para cada pedido `Fechado` cuja `proxima_tentativa_em` já passou (ou é nula), em ordem de `fechado_em`: marca `Enviando` (com commit **antes** da chamada), monta o corpo (`MontadorDoCorpoDoPedido`, A2) e envia `POST /api/mobile/v1/pedidos-venda` com `Idempotency-Key`.
  - **201 ou 200**: grava `Enviado` com `enviado_em`, `servidor_pedido_id`, `servidor_status`, `servidor_motivo_bloqueio` e `servidor_total` (`vtotal_nfe`), na mesma transação; mostra `repetido` só como informação. Status Bloqueado (crédito) e Pendente (sem saldo) **são sucesso de envio**, e a tela explica o que significam.
  - **422** (`{message, codigo, errors, preco_minimo?, preco_final?}`): `Recusado` com `recusa_*`, sem retentar. **409** (`referencia_externa_em_uso` etc.): `Recusado` com a mensagem do servidor.
  - **401**: sessão vencida, o pedido volta a `Fechado` (sem consumir tentativa), o ciclo termina. **403**: volta a `Fechado`, ciclo termina, resultado `SemPermissao`.
  - **429**: respeita `Retry-After` (`proxima_tentativa_em` do pedido e pausa do ciclo inteiro), volta a `Fechado`, não conta como falha do pedido. **Rede, timeout ou 5xx**: volta a `Fechado`, `tentativas + 1`, `ultimo_erro` em português simples, `proxima_tentativa_em` por **espera crescente**: 30 s, 1 min, 2 min, 5 min, 10 min, depois 10 min; o ciclo para no primeiro erro de rede (não adianta tentar os demais).
  - Qualquer outra resposta inesperada (4xx fora da lista, corpo ilegível): tratada como transitória, com `ultimo_erro` "Resposta inesperada do servidor (código N)", e vai para o relatório; nunca vira `Enviado`.
- Na abertura do app (e antes do primeiro ciclo), pedidos presos em `Enviando` (queda no meio do envio) voltam a `Fechado` com a **mesma** chave, sem consumir tentativa.
- Sem permissão `tenant.pedidos-venda.gerenciar` na `Sessao`, não envia (mesma mensagem da A1).
- Token e segredos nunca em log, `ultimo_erro` ou mensagem. O corpo do pedido pode conter nome de cliente: **não** vai para log.

### Gatilhos (`AgendadorDeEnvio`, relógio e `MonitorDeConexao` injetáveis)
Ao fechar um pedido (se `Conectado` e sessão em dia), ao abrir o app com sessão em dia, quando o monitor volta a `Conectado`, na hora da próxima tentativa do pedido mais antigo (um temporizador armado para ela, mínimo 5 s) e sob demanda ("Enviar agora", que ignora a espera de todos os pedidos da fila). Nunca com sessão vencida ou sem conexão. Depois do login, retoma.
O envio **não** espera a sincronização de cadastros nem depende dela.

### Corrigir recusado
`Reabrir` (A2) passa a aceitar `Recusado`: volta a `Rascunho`, **mesmo UUID**, apaga `recusa_*` e `ultimo_erro`, mantém o histórico mínimo (o texto da última recusa fica visível no editor até o vendedor fechar de novo). `Excluir` aceita `Recusado`. `Enviando` e `Enviado` não podem ser reabertos nem excluídos (o repositório recusa com erro claro e o botão não aparece).

## App
- Lista de Pedidos (A2) ganha as situações com rótulo e cor da marca (sem gradiente): **Rascunho**, **Na fila** (Fechado, com "Aguardando conexão", "Aguardando sessão" ou "Nova tentativa em 2 min" quando for o caso), **Enviando**, **Enviado** (mais o status do servidor: "Montado", "Pendente por falta de saldo", "Bloqueado: <motivo>" e "Orçamento"), **Recusado**. Filtro de situação com as novas.
- Cabeçalho (onde já está o status dos dados): "N pedidos na fila" com o botão **Enviar agora** (some sem fila; desabilitado sem conexão ou com sessão vencida, com a explicação); durante o envio "Enviando pedido 2 de 3".
- Detalhe de pedido **Enviado**: somente leitura, com o resultado do servidor em texto claro (Montado: "Pedido aceito."; Pendente: "Aceito, aguardando estoque."; Bloqueado: "Aceito, mas bloqueado: <motivo>. A área de crédito precisa liberar."; Orçamento: "Registrado como orçamento."), o número do pedido no servidor e a data do envio.
- Detalhe de **Recusado**: motivo em português (`message`), a lista de campos (`errors`, traduzindo `itens.N.campo` para "Item N, preço" etc.), no preço abaixo do mínimo mostra "mínimo R$ x, preço informado R$ y", e o botão **Corrigir** (reabre como rascunho) e **Excluir**.
- **Sair da conta**: se há pedidos na fila e estiver online, o diálogo oferece **Enviar agora e sair** (envia, e só sai se a fila esvaziou; se algo falhar, volta ao diálogo com o aviso) além do **Sair mesmo assim** (apaga, com o aviso forte da A2). Pedido `Recusado` também conta como não enviado no aviso.
- O texto "Pronto para enviar. O envio chega na próxima versão." da A2 é substituído pelos estados acima. Funciona sem internet (o editor não depende de rede) e a faixa de sessão vencida da A0 continua.
- MVVM, lógica em view models e no Core.

## Testes esperados
Core (sem tela, servidor **simulado** `ServidorFalso` da A1 estendido com `POST /pedidos-venda`: idempotência por `Idempotency-Key` e `referencia_externa`, respostas 201/200/409/422/401/403/429/5xx e queda de conexão injetáveis, relógio injetável):
migração 4 a partir de banco A2 (dados intactos, chaves para fechados antigos); sair da conta apaga tudo; envio feliz (Fechado vira Enviado com os campos do servidor; corpo recebido é exatamente o do montador; cabeçalho `Idempotency-Key`); status Bloqueado e Pendente gravados como Enviado;
reenvio do mesmo conteúdo devolve 200 `repetido` e vira Enviado sem duplicar no servidor falso; queda de rede **depois** do servidor criar (resposta perdida): próximo ciclo reenvia com a mesma chave e termina Enviado, um único pedido no servidor;
pedido preso em `Enviando` na abertura volta a `Fechado` com a mesma chave; ordem FIFO por `fechado_em`; um pedido por vez e ciclo único (segunda chamada `JaEmAndamento`); espera crescente (30 s, 1, 2, 5, 10, 10 min) com relógio injetável, não envia antes da hora e "Enviar agora" ignora a espera; 5xx e timeout não recusam;
422 com `preco_abaixo_minimo` (guarda `preco_minimo` e `preco_final`), 422 de cliente inativo, 409: Recusado com os dados; Recusado sai da fila e não é reenviado; Corrigir reabre com o mesmo UUID e, fechado de novo, gera chave nova e envia;
401 marca a sessão vencida, devolve o pedido a Fechado sem consumir tentativa e não apaga nada; 403 para com `SemPermissao`; 429 com `Retry-After` pausa o ciclo; sem permissão na `Sessao` não envia; `Enviado` e `Enviando` não reabrem nem excluem; agendador: dispara ao fechar, ao reconectar, na hora da tentativa, nunca sem conexão ou com sessão vencida; token e corpo do pedido não aparecem em `ultimo_erro` nem em log.
App (headless): lista mostra as situações e o texto de espera; "N pedidos na fila" e "Enviar agora" (some sem fila, desabilitado offline e com sessão vencida); detalhe de Enviado (Montado, Pendente, Bloqueado) e de Recusado (erros traduzidos, mínimo e preço informado); Corrigir e Excluir; diálogo de Sair com "Enviar agora e sair" (esvazia a fila e sai; falha volta ao diálogo) e sem opção quando offline.

## Sabotagens mínimas (o subagente confirma e reverte cada uma)
1. Marcar `Enviado` antes da resposta do servidor (ou sem confirmar o 2xx): o teste de resposta perdida e o de rede têm de falhar.
2. Não recolocar na fila o pedido preso em `Enviando` na abertura: o teste de recuperação tem de falhar.
3. Gerar `Idempotency-Key` nova a cada tentativa: o teste da chave estável tem de falhar.
4. Tratar 5xx como recusa (`Recusado`): o teste de erro transitório tem de falhar.
5. Enviar fora de ordem (mais novo primeiro): o teste de FIFO tem de falhar.

## Versão
`Directory.Build.props` 0.3.0 → **0.4.0** e seção `## [0.4.0] – 2026-11-30` no `CHANGELOG.md`, para quem usa o app ("Adicionado: os pedidos fechados são enviados sozinhos quando a conexão volta...").

## Fora de escopo
Consulta do status no servidor depois do envio, cancelamento online, lista de pendências do servidor (A4); websocket; autorização de gestor; limpeza automática de pedidos enviados antigos; instalador e publicação (A5); notificação do Windows.

## Entrega do subagente
Commits e push na branch indicada (sem abrir PR; sem force-push); números reais de `dotnet build -c Release` (avisos e erros) e `dotnet test -c Release` (por projeto: total, falhas, pulados); as cinco sabotagens (teste visto falhar com o nome, revertida com cp do backup,
`git diff` limpo depois); capturas `docs/capturas/a3-fila.png` (lista com Na fila, Enviado, Bloqueado, Recusado e o cabeçalho "N pedidos na fila") e `docs/capturas/a3-recusado.png` (detalhe de recusa com o mínimo; headless, dados fictícios, sem "Invalid Date"; conferir visualmente);
decisões fora do óbvio; divergências com a S1 real; e o que ficou de fora. Teste de volume: fila com 500 pedidos de 10 itens contra o servidor falso: tempo total do ciclo e memória aproximada (relate; sem meta rígida).

## Sem prova (esperado)
Servidor real (S1 ainda não está em produção; as respostas seguem a spec e o código dela), Windows real (conexão que cai de verdade, DPI, fonte), rede móvel real, uso real por vendedor, atrás de proxy (cabeçalho `Idempotency-Key`).
