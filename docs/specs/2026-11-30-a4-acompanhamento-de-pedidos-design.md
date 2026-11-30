# A4: Acompanhamento dos pedidos enviados

Fase A4 do plano "OpusDom Desktop (Pedido de venda offline)". Depois do envio (A3), o pedido segue vivo no servidor: um pedido **Bloqueado** (crédito) pode ser liberado, um **Pendente** (sem saldo)
pode virar Montado, e qualquer um pode ser concluído ou cancelado pela retaguarda. A A4 faz o app **acompanhar** esse andamento e mostrá-lo ao vendedor, mesmo depois de um tempo offline.
**Cancelar pelo app não entra**: o servidor não tem rota para isso (issue opusdom.app #1836, "S3"). Fora também: websocket, instalador (A5).

Contrato do servidor (somente leitura): `GET /api/mobile/v1/pedidos-venda/{id}` (`show`) do opusdom.app, em `/home/user/opusdom.app` (a branch local atual contém a S1 e a S2):
`routes/api.php` (grupo `tenant.pedidos-venda.ver`), `app/Http/Controllers/Api/Mobile/V1/PedidoVendaController.php` (`show`, `detalhe`, `resumo`, constantes de status em `app/Models/PedidoVenda.php`),
`tests/Feature/Api/AppMobileApiTest.php` (exemplos de resposta do `show`). **Leia o `show` real** para os nomes de campo e os valores de `status` (em minúsculas: `pendente`, `montado`, `bloqueado`, `orcamento`, `concluido`, `cancelado`; confira se há outros).
Não modifique nada em `/home/user/opusdom.app`. O servidor decide; o app só mostra.

## Decisões já tomadas

- **Só lê.** Nenhuma escrita no servidor nesta fase.
- **Permissão**: `show` exige `tenant.pedidos-venda.ver`, que uma conta só com `gerenciar` (a que monta e envia) pode não ter. Então o app trata **403 como situação normal**: para o acompanhamento, mostra o último status conhecido (o da resposta do envio) e o aviso
  "Sua conta não pode consultar o andamento dos pedidos. Peça a permissão de ver Pedidos de venda ao administrador.", uma vez por sessão, sem erro vermelho e sem tentar de novo a cada ciclo (guarda a falta de permissão até o próximo login).
- **Quais pedidos**: os `Enviado` com `servidor_pedido_id` cujo último status conhecido **não é terminal** (`concluido`, `cancelado`; qualquer valor desconhecido é tratado como não terminal) e enviados nos últimos 60 dias; no máximo 100 por ciclo, do mais antigo sem atualização para o mais novo.
  Pedido terminal não é mais consultado.
- **404** em um pedido: o servidor não o mostra mais (fora do escopo ou removido): marca "Não encontrado no servidor" e para de consultá-lo; **nunca apaga** nada local.
- 401: sessão vencida (comportamento da A0), ciclo termina, nada é apagado. Rede, timeout, 5xx, 429 (respeita `Retry-After`): ciclo termina em silêncio, tenta no próximo gatilho. Nunca sobrescrever um status com resposta de erro.
- Arquitetura aberta a módulos: tudo em `Pedidos` (Core e App). Mesmos pacotes (nenhum novo). Interface em pt-BR, marca da A0, sem gradiente e sem sombra, **sem travessão**, dados fictícios.

## Core (`Opusdom.Desktop.Core/Pedidos`)

### Banco (migração 5, idempotente, uma transação)
Em `pedidos_locais`: `servidor_status_anterior` TEXT, `servidor_status_atualizado_em` TEXT (UTC), `servidor_nao_encontrado` INTEGER NOT NULL DEFAULT 0, `servidor_status_visto` INTEGER NOT NULL DEFAULT 1 (0 = mudança que o vendedor ainda não viu).
Reaproveitar `servidor_status`, `servidor_motivo_bloqueio` e `servidor_total` da A3 (atualizar com o que vier no `show`). Migração 5 sobre banco A3 deixa tudo intacto; sair da conta apaga tudo (teste).

### `AcompanhadorDePedidos`
- `AtualizarAsync(IProgress<>?, CancellationToken)`: um ciclo (um por vez; segunda chamada devolve `JaEmAndamento`), consulta um pedido por vez com `GET /pedidos-venda/{servidor_pedido_id}` e devolve `ResultadoDoAcompanhamento` (por pedido: atualizado, mudou de status, não encontrado; totais e `SemPermissao`) sem lançar exceção para a UI.
- Resposta 200: atualiza status, motivo de bloqueio e total; se o **status mudou**, guarda o anterior, a data e `servidor_status_visto = 0`. Mesma resposta (nada mudou) só atualiza `servidor_status_atualizado_em`.
- 403: ciclo termina com `SemPermissao`, memoriza em memória até o próximo login (não grava no banco). 404: `servidor_nao_encontrado = 1`. Sem permissão `tenant.pedidos-venda.gerenciar` na `Sessao`: não roda (mesma regra do envio).
- Nunca roda sem conexão ou com sessão vencida.

### Gatilhos (`AgendadorDeAcompanhamento`, relógio e `MonitorDeConexao` injetáveis)
Logo depois de um envio com sucesso (para pegar a primeira atualização), ao abrir o app com sessão em dia, quando o monitor volta a `Conectado`, a cada 10 minutos enquanto `Conectado` e sob demanda ("Atualizar status"). Nunca com sessão vencida ou sem conexão. Reaproveite o padrão do `AgendadorDeEnvio` (A3).

## App
- Lista de Pedidos: a situação "Enviado · Bloqueado: <motivo>" etc. passa a refletir o status mais recente; ponto de destaque (marca, sem sombra) quando há **mudança não vista** (`servidor_status_visto = 0`); filtro novo **Aguardando liberação** (enviados Bloqueado ou Pendente); status terminal "Concluído" e "Cancelado" com rótulo próprio; "Não encontrado no servidor" quando for o caso.
- Detalhe do pedido Enviado: mostra o status atual, "Mudou de Bloqueado para Montado em 30/11/2026 14:10" quando houver mudança, "Atualizado há 5 min" (relógio vivo como no status dos dados da A1), e abrir o detalhe marca a mudança como vista. Botão **Atualizar status** (desabilitado offline, sem permissão ou com sessão vencida, com a explicação).
  Texto fixo no detalhe: "Para cancelar este pedido, use o OpusDom na web." (sem travessão).
- Faixa de aviso discreta quando algum pedido mudou ("O pedido 4 foi liberado e está Montado.", com fechar), no máximo uma faixa que resume ("3 pedidos mudaram de status"), e o aviso de falta de permissão descrito acima.
- Cabeçalho: o contador "N pedidos na fila" da A3 continua; acrescente "N aguardando liberação" só quando N > 0.
- Funciona offline (mostra o que está gravado) e com sessão vencida (a faixa da A0 continua, e o acompanhamento pausa). MVVM, lógica em view models e no Core.

## Testes esperados
Core (sem tela e sem rede; `ServidorFalso` estendido com `GET /pedidos-venda/{id}`, status mutáveis, 403/404/401/429/5xx, relógio injetável):
migração 5 a partir de banco A3 e sair da conta; só consulta pedidos Enviados não terminais, com `servidor_pedido_id` e dos últimos 60 dias, no máximo 100 por ciclo, mais antigo sem atualização primeiro; terminal (`concluido`, `cancelado`) não é consultado; status desconhecido é consultado;
mudança de status guarda anterior, data e "não visto"; resposta igual não marca mudança; 403 vira `SemPermissao` sem erro, não repete no mesmo login e volta a tentar depois de novo login; 404 marca não encontrado e não apaga; 401 sessão vencida sem apagar; rede/5xx/429 não alteram dados; sem permissão `gerenciar` não roda; ciclo único (`JaEmAndamento`);
agendador: dispara depois do envio, ao abrir, ao reconectar, a cada 10 min, sob demanda, nunca offline nem com sessão vencida; resposta de erro nunca sobrescreve status.
App (headless): lista mostra o status atualizado, o ponto de mudança não vista e o filtro "Aguardando liberação"; detalhe com "Mudou de X para Y" e marcação como visto; "Atualizar status" (habilitado/desabilitado com a explicação); aviso de falta de permissão uma vez; "Não encontrado no servidor"; texto de cancelamento na web.

## Sabotagens mínimas (o subagente confirma e reverte cada uma)
1. Consultar também pedidos terminais: o teste de terminal tem de falhar.
2. Tratar 403 como falha comum (tentar de novo a cada ciclo e mostrar erro): o teste do 403 tem de falhar.
3. Sobrescrever o status com a resposta de erro (por exemplo, zerar em 5xx): o teste de erro não destrutivo tem de falhar.
4. Apagar o pedido local no 404: o teste do 404 tem de falhar.

## Versão
`Directory.Build.props` 0.4.0 → **0.5.0** e seção `## [0.5.0] – 2026-11-30` no `CHANGELOG.md`, para quem usa o app ("Adicionado: o app acompanha o andamento dos pedidos enviados e avisa quando um pedido bloqueado é liberado...").

## Fora de escopo
Cancelar pedido (S3, opusdom.app #1836), editar pedido enviado, websocket, notificação do Windows, histórico de mudanças além da última, limpeza automática de pedidos antigos, instalador e publicação (A5).

## Entrega do subagente
Commits e push na branch indicada (sem abrir PR; sem force-push); números reais de `dotnet build -c Release` (avisos e erros) e `dotnet test -c Release` (por projeto: total, falhas, pulados); as quatro sabotagens (teste visto falhar com o nome, revertida com cp do backup, `git diff` limpo depois);
captura `docs/capturas/a4-acompanhamento.png` (lista com mudança não vista, filtro "Aguardando liberação" e a faixa de aviso; headless, dados fictícios, sem "Invalid Date"; conferir visualmente) e `docs/capturas/a4-detalhe.png`; decisões fora do óbvio; divergências com o `show` real; o que ficou de fora.
Teste de volume: 100 pedidos por ciclo contra o servidor falso (tempo total, sem meta rígida). Rode a suíte completa pelo menos 3 vezes seguidas ao final e relate qualquer teste instável.

## Sem prova (esperado)
Servidor real (S1 ainda não está em produção), conta real só com `gerenciar` (comportamento do 403 visto só no servidor falso), Windows real, uso real por vendedor.
