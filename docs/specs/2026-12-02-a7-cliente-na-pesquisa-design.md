# A7: Cadastrar cliente na pesquisa do pedido (offline, sem duplicar)

Issue #18. Pedido do dono (02/12/2026): no opusdom web, quando a pesquisa de cliente do pedido não acha ninguém, há a opção de abrir o formulário e
cadastrar um cliente novo sem sair do pedido (opusdom.app #1799 e #1802; padrões de Região, Tipo de cobrança e Plano em #1841 e #1844). O OpusDom
Desktop tem de ter isso **e funcionar sem internet**. Depende da API da issue maiconkamiya/opusdom.app#1861 (`GET /clientes/padroes`, `POST
/clientes` com tipo de cobrança e plano, endereço principal gravado; leia a spec
`docs/superpowers/specs/2026-12-02-pedido-venda-desktop-campos-design.md`). **Faz depois da A6** (mesmos arquivos do editor): parta da `main` com a
A6 integrada.

## Decisão de desenho (já tomada, não rediscutir)

O cliente criado offline é uma linha da própria tabela `clientes` com **id local negativo**, mais uma linha em `clientes_pendentes` com o que falta
para cadastrá-lo no servidor. Assim busca, validador, preço, endereço e editor funcionam sem mudança. Na hora de enviar:

1. O envio cadastra os clientes pendentes **antes** de qualquer pedido, do mais antigo para o mais novo, com `POST /api/mobile/v1/clientes` e o
   `Idempotency-Key` = o UUID do cliente pendente (gerado na criação, nunca muda). Repetir a chamada (timeout, queda, reinício) devolve o mesmo
   cliente, sem duplicar. Mesma regra de ouro do pedido: só vira "cadastrado" com 2xx; o commit de "enviando" vem antes da chamada.
2. 201/200: o servidor devolveu o id real. Numa **única transação** o id local vira o real em `clientes`, nos endereços e em **todos** os pedidos
   locais (rascunho, na fila, recusado) que apontam para ele (`cliente_id` e, se o pedido usava o endereço do cliente novo, `cliente_endereco_id`
   passa para o endereço principal que a próxima carga trouxer; sem ele, fica nulo). Depois roda a carga de `clientes` (delta) para trazer o cadastro
   como o servidor o guardou (inclusive o id do endereço), e a linha pendente fica `cadastrado` (histórico curto, limpo depois de 30 dias).
3. **CPF/CNPJ que já existe** (422 com `errors.cpf_cnpj`, "Já existe um cadastro com este CPF/CNPJ."): não é recusa, é **vínculo**. O app acha o
   cadastro existente (primeiro no banco local pelo documento; senão `GET /clientes?busca=<documento>` e confere o documento igual; senão baixa o delta de
   clientes e procura de novo), troca o id local pelo dele (mesma transação do passo 2, dados digitados descartados em favor dos do servidor) e avisa:
   "O cliente X já estava cadastrado. Os pedidos foram vinculados a ele." Se não achar de jeito nenhum (sem permissão de ver cliente, por exemplo), fica
   `recusado` com a mensagem do servidor e orientação para escolher o cliente existente.
4. Outro 422 ou 409 de negócio: o cliente fica `recusado` com o motivo em pt-BR (campo + texto). Os pedidos que dependem dele ficam na fila **sem gastar
   tentativa**, com o texto "Aguardando o cadastro do cliente". O vendedor abre o cliente pendente, corrige e o envio tenta de novo (mesmo UUID).
5. 401, 403, 429, rede, timeout e 5xx: mesmas regras e esperas do `EnviadorDePedidos` (reaproveite a classe de espera/pausa em vez de duplicar). Pedido
   cujo cliente ainda tem id negativo **nunca** vai ao servidor.

Cliente real (id positivo) nunca é alterado por este fluxo: não há edição de cliente existente.

## Core (`Opusdom.Desktop.Core/Cadastros`, nada de regra de cliente em código compartilhado)

- **Migração** (a próxima da `Migracoes`, idempotente, uma transação): tabela `clientes_pendentes` (`uuid` TEXT PK, `id_local` INTEGER UNIQUE,
  `corpo` TEXT com o JSON do `POST`, `situacao` TEXT `pendente|enviando|cadastrado|vinculado|recusado`, `tentativas`, `proxima_tentativa_em`,
  `ultimo_erro`, `id_servidor` NULL, `criado_em`, `atualizado_em`) e tabela `padroes_cliente_novo` (uma linha com `regiao_id`, `tipo_cobranca_id`,
  `plano_pagamento_id`, `atualizado_em`). A sequência dos ids locais é `MIN(0, menor id em clientes) - 1`, dentro da transação de criar.
- **Reconciliação e delta da carga não podem tocar em id negativo**: a reconciliação por `ids` do servidor hoje trata como removido o que não está na
  lista; cliente com `id < 0` fica de fora. Teste com cliente pendente e uma carga que não o conhece.
- `ClienteNovo` (record) com os campos do formulário; `ValidadorDoClienteNovo` com as regras do `ClienteStoreRequest` web e do
  `ClienteDoAppValidador` do servidor (leia os dois no repo opusdom.app): tipo PF/PJ; CPF 11 dígitos ou CNPJ 14 (alfanumérico aceito, dígito
  verificador conferido; reaproveite a rotina que a A6 criou para o consumidor); nome obrigatório até 255; fantasia até 255; IE até 20; e-mail válido; telefones só
  dígitos, 10 ou 11 com DDD; CEP 8 dígitos; UF 2 letras; região obrigatória e ativa; tipo de cobrança ativo e liberado (está no escopo local);
  plano ativo **e vinculado ao tipo** (como o web); observações até 2000; **documento que já existe no banco local = problema** com o cliente existente
  nomeado (o formulário oferece "Usar este cliente").
- `RepositorioDeClientesPendentes`: `Criar(ClienteNovo)` (devolve o id local), `Obter`, `Atualizar` (só `pendente` ou `recusado`, mesmo UUID),
  `Excluir` (só se **nenhum pedido** usa o cliente; senão problema claro), `Listar`, `ContarNaoEnviados()`, e a promoção de id (passos 2 e 3) numa
  transação, com teste de que um erro no meio não deixa pedido apontando para id que não existe.
- `EnviadorDeClientes`: o ciclo acima, um por vez, sem lançar exceção para a interface, sem token, corpo ou resposta em log ou mensagem de erro.
  `AgendadorDeEnvio` chama o `EnviadorDeClientes` antes do `EnviadorDePedidos` em cada ciclo e depois de salvar um cliente novo se há conexão
  (acorda o ciclo na hora). Sem conexão o cliente fica `pendente` e o pedido segue editável e fechável normalmente.
- **Padrões do cliente novo**: o ciclo de cadastros (A1) busca `GET /clientes/padroes` ao fim de cada sincronização bem-sucedida e grava na tabela.
  Falha ao buscar não derruba a sincronização e mantém o que havia. Sem padrões gravados, o formulário abre sem padrão. Padrão que aponta para
  cadastro que sumiu ou ficou inativo no banco local vale como sem padrão.
- Corpo do `POST /clientes` (nulos e vazios omitidos): `tipo` (`PF`/`PJ`), `cpf_cnpj` (só dígitos/letras), `nome`, `nome_fantasia`, `ie`, `email`,
  `telefone`, `telefone_alternativo`, `cep`, `logradouro`, `numero`, `complemento`, `bairro`, `cidade`, `uf`, `regiao_id`, `tipo_cobranca_id`,
  `plano_pagamento_id`, `consumidor_final`, `contribuinte`, `observacoes`. Teste de contrato contra o `ClienteDoAppValidador` (campos aceitos e formatos).
- Linha em `clientes` do cliente pendente: `ativo`, com `tipo`, documento, nome, região, tipo de cobrança, plano e **um endereço principal** local
  (id negativo) quando o logradouro foi informado. A busca da A1 acha o cliente pendente como qualquer outro.
- **Sair da conta** apaga tudo. O diálogo de confirmação acrescenta quantos clientes ainda não foram cadastrados ("Há 1 cliente que ainda não foi
  cadastrado no servidor. Sair apaga esse cliente deste computador."), somado ao aviso dos pedidos.

## App (`Opusdom.Desktop.App`)

- **Pesquisa de cliente do editor** (cabeçalho do pedido): botão **Cadastrar cliente** no painel de busca, sempre visível quando a sessão tem a
  permissão `tenant.clientes.gerenciar` (a sessão já guarda as permissões do último `/me`; sem ela, o botão some e o estado vazio só diz "Nenhum
  cliente encontrado."). Sem resultado, o estado vazio mostra "Nenhum cliente encontrado para "texto". Cadastrar este cliente?" com o mesmo botão.
  O texto digitado preenche o formulário: 11 ou 14 dígitos (com ou sem máscara) vira CPF/CNPJ e escolhe o tipo; o resto vira nome.
- **Formulário** em janela de diálogo (como `DialogoConfirmacao`/`DialogoEscolha`; teclado completo, Esc cancela, Enter não salva sozinho), com **abas**
  como o do web: **Identificação** (Tipo Pessoa jurídica/física, CPF/CNPJ com máscara, Razão social ou Nome completo, Nome fantasia, Inscrição
  estadual), **Contato e endereço** (E-mail, Telefone, Telefone alternativo, CEP, Logradouro, Número, Complemento, Bairro, Cidade, UF),
  **Configurações** (Região obrigatória, Consumidor final, Contribuinte, Tipo de cobrança, Plano de pagamento só com os planos do tipo, Observações).
  Região, tipo de cobrança e plano abrem com os **padrões** (A pré-seleção vale só para cliente novo; trocar tipo limpa o plano que não pertence a ele).
  Erros por campo, em pt-BR, sem travessão, e um resumo no pé do diálogo; o problema leva à aba e ao campo. Botões **Cadastrar** e **Cancelar**.
  Documento já existente: o erro do campo traz o botão **Usar este cliente** (fecha o diálogo e escolhe o existente no pedido).
- **Depois de cadastrar**: o diálogo fecha, o cliente novo já vem **escolhido no pedido** (com região, tipo de cobrança, plano e endereço padrão
  aplicados pela lógica de hoje) e o cabeçalho mostra a faixa "Cliente novo. Será cadastrado no servidor antes do envio do pedido." (a faixa some
  quando o cadastro conclui e muda para "Cadastrado no servidor." por um instante; vínculo mostra o texto do passo 3).
- **Tela Clientes**: cliente pendente aparece com selo "Pendente" (e "Recusado" com o motivo, em texto), no topo e com filtro "Pendentes". Abrir um
  pendente ou recusado mostra o mesmo formulário para corrigir; "Excluir" só se nenhum pedido usa. Cliente de id positivo não tem edição.
- **Pedido na fila** cujo cliente está pendente ou recusado: o texto da situação e do editor dizem "Aguardando o cadastro do cliente" (e o motivo da
  recusa, com o caminho para corrigir). Indicador de pendências do app conta clientes e pedidos.
- Marca da A0, **sem travessão**, dados fictícios ("Loja Demonstração", "Ana Souza"). Nenhum pacote novo.

## Testes esperados

Core (sem tela e sem rede, API simulada): migração a partir de banco da A6 (intacto, idempotente; sair da conta apaga as tabelas novas); ids locais
negativos sequenciais (inclusive com carga em andamento); criar/obter/atualizar/excluir pendente; validador (um teste por regra, incluindo documento
duplicado no banco local, plano fora do tipo, CNPJ alfanumérico, telefone com 9 e 10 dígitos, região inativa); corpo do `POST` (contrato, omissão de
nulos, `PF`/`PJ`); envio: 201 promove o id em clientes, endereços e pedidos (rascunho, na fila, recusado) e traz o endereço do delta, 200 repetido
idem, **dois ciclos seguidos com a mesma chave não criam dois clientes** (servidor simulado conta), queda depois do commit de "enviando" reenvia com a
**mesma** chave, 422 de CPF repetido vincula (achado no local, achado por `GET`, achado só depois do delta, não achado = recusado com orientação),
outro 422 recusa e deixa o pedido na fila sem gastar tentativa, 401/403/429/5xx/rede como no pedido, pedido com cliente pendente nunca é enviado e
**depois** do cliente promovido é enviado no mesmo ciclo com o id real; reconciliação ignora id negativo; padrões gravados, falha ao buscar mantém o
anterior, padrão inativo vale como sem padrão; sair da conta com cliente pendente (contagem).
App (headless): botão Cadastrar cliente (visível com a permissão, oculto sem), texto digitado preenche CPF/CNPJ e tipo ou nome, formulário com as
três abas e os padrões, plano filtrado pelo tipo, erro leva à aba certa, "Usar este cliente" para documento existente, cliente novo fica escolhido no
pedido com a faixa, tela Clientes mostra o selo Pendente e o filtro, abrir pendente e corrigir, excluir bloqueado com pedido, diálogo de sair com
contagem; fluxo ponta a ponta offline: cadastrar cliente, montar e fechar o pedido, voltar a conexão e ver cliente e pedido enviados com o id real.

## Sabotagens mínimas (o subagente confirma e reverte cada uma)

1. Mandar o `POST /clientes` sem o `Idempotency-Key` ou com uma chave nova a cada tentativa: o teste de "dois ciclos" tem de falhar.
2. Não atualizar `cliente_id` dos pedidos já fechados na promoção: o teste da promoção tem de falhar.
3. Deixar a reconciliação apagar id negativo: o teste da carga tem de falhar.
4. Tratar o 422 de CPF repetido como recusa: o teste de vínculo tem de falhar.
5. Deixar o `EnviadorDePedidos` enviar pedido com cliente de id negativo: o teste tem de falhar.

## Versão

Sobe para **0.8.0** (a A6 é 0.7.0) e seção `## [0.8.0] – 2026-12-02` no `CHANGELOG.md`. Quem integra sobe a versão; o subagente **não** mexe em
versão nem em CHANGELOG.

## Fora de escopo

Editar cliente já cadastrado, cadastrar fornecedor ou transportadora, consulta de CNPJ na Receita (precisa de internet e de rota no servidor), CEP
por consulta de endereço, vários endereços, status e limite de crédito do cliente novo (o servidor decide), estoque, publicação do instalador,
artigo e vídeos (issue de continuação).

## Entrega do subagente

Commits e push na branch indicada (sem abrir PR); números reais de `dotnet build -c Release` e `dotnet test -c Release` (por projeto: total,
falhas, pulados; compare com a linha de base da A6 integrada); as cinco sabotagens; capturas headless com dados fictícios em
`docs/capturas/a7-pesquisa-sem-resultado.png`, `a7-formulario-identificacao.png`, `a7-formulario-configuracoes.png` e `a7-cliente-pendente.png`,
sem "Invalid Date"; decisões fora do óbvio; o que ficou de fora.

## Sem prova (esperado)

Servidor real com a API nova (#1861 ainda não está em produção), Windows real (DPI, Open Sans, foco e teclado reais), corrida real entre dois
computadores cadastrando o mesmo CPF.
