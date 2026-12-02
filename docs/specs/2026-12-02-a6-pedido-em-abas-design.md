# A6: Pedido de venda em abas, com os campos do opusdom web

Issue #17. Pedido do dono (02/12/2026): o formulário do pedido de venda no app Windows passa a usar **abas** e a ter os **campos que faltam** em
relação ao pedido do opusdom.app web. A referência é `resources/js/pages/Tenant/PedidosVenda/FormDialog.vue` do repo `maiconkamiya/opusdom.app`
(abas Cabeçalho, Itens, Produto e Observações). Contrato do servidor: S1 (`POST /api/mobile/v1/pedidos-venda`) estendida pela issue
maiconkamiya/opusdom.app#1861 (spec `docs/superpowers/specs/2026-12-02-pedido-venda-desktop-campos-design.md`; leia as duas). O servidor decide
imposto, crédito e estoque; o app nunca recalcula nada fiscal.

**Ordem de merge:** o servidor (#1861) entra e vai a produção **antes** deste PR. Servidor antigo ignora em silêncio os campos novos, então o app
novo não pode ser publicado antes. Registre isso no PR.

## Decisões já tomadas

- Só **Saída normal** e **orçamento**, como na A2. Nada de Pecuária, veículo, chassi, devolução, vendedor escolhido, campos fiscais por item
  (ICMS, IPI, PIS/COFINS, IBS/CBS: o servidor calcula no envio) nem Guia de Trânsito/defensivos (agro).
- **Gerar NF-e**: no web é obrigatório e fixo para Saída normal. O app mostra a linha "Gerar NF-e: Sim" desligada (somente leitura), sem campo novo
  na API.
- **Vendedor**: somente leitura, o usuário logado ("Ana Souza (você)"); o servidor assina o pedido com o dono do token.
- **Estoque** não existe offline (não é sincronizado): a aba Produto não tem a coluna Estoque e diz isso em uma linha de apoio.
- Itens com **descrição editável** (como o web, até 120 caracteres): o campo nasce com o nome do produto e vai em `itens[].descricao` só quando o
  vendedor mudou o texto.
- Marca da A0 (Open Sans, #142D4E, sem gradiente e sem sombra), **sem travessão** nos textos, dados fictícios. Mesmos pacotes (nenhum novo).

## As abas (Avalonia `TabControl`)

O editor continua com a barra do topo (Voltar, título, salvo agora, Excluir/Reabrir/Corrigir/Fechar pedido) e os avisos de situação (na fila,
enviando, recusado, enviado). Abaixo, quatro abas. Pedido fechado, enviando ou enviado: todas somente leitura, como hoje. O painel "O que impede
fechar" (problemas, cada item leva ao campo) fica **abaixo das abas**, visível em todas; clicar num problema troca para a aba do campo e põe o foco nele.

1. **Cabeçalho**
   - Cliente (com a pesquisa de hoje), empresa, **Vendedor** (somente leitura).
   - Condições: região, tipo de cobrança, plano de pagamento, **prévia das parcelas** (veja abaixo), data prevista, interruptor Orçamento.
   - **Endereço**, três opções lado a lado como no web: "Sem endereço", "Retirada em empresa" (escolhe a empresa) e "Entrega ao cliente" (escolhe um
     endereço do cliente, desabilitada sem cliente). Substitui o seletor de endereço de hoje. Trocar de modo limpa o outro campo.
   - **Transporte**: Transportadora (pesquisa local entre os clientes com a flag `transportadora`, com o mesmo painel de busca do cliente),
     **Modalidade do frete** (0 Emitente, 1 Destinatário, 2 Terceiros, 3 Transporte próprio por conta do remetente, 4 Transporte próprio por conta do
     destinatário, 9 Sem transporte; padrão 9, como o web) e **Presença do comprador** (1 Presencial, 2 Internet, 3 Teleatendimento, 4 Delivery,
     5 Fora do estabelecimento, 9 Outros; padrão 1). O servidor aceita para presença só 1, 2, 3, 4, 5 e 9 (sem "Não se aplica").
   - **Fiscal e volumes**: Natureza da operação (opcional, "Automático: descrição do CFOP predominante dos itens" no texto de apoio), **CPF/CNPJ do
     consumidor** (só aparece quando o cliente escolhido é o consumidor final, `ConsumidorFinal`; máscara e dígito verificador, aceita CNPJ
     alfanumérico como no `Cnpj::normalizar` do servidor: leia a regra no repo opusdom.app), Espécie (até 60), Volume (inteiro >= 0), Peso bruto e
     Peso líquido (kg, 3 casas).
   - **Frete** e **Desconto do pedido** passam dos Totais para o Cabeçalho (como o web), com a mesma validação de hoje.
2. **Itens (N)**: a tabela de hoje (produto, quantidade, preço, mínimo, desconto, total do item) mais **Descrição** editável na linha. O botão
   "Adicionar item" e o painel de busca ficam aqui. Totais (subtotal, **total estimado**, texto "O valor final é calculado pelo servidor ao enviar.")
   no rodapé da aba. A aba só habilita com empresa e cliente escolhidos (o web exige também tipo de cobrança e plano; aqui eles vêm do cliente quando
   não escolhidos, como na A2); desabilitada, o texto de apoio diz o que falta. Se a aba ativa deixa de estar habilitada, volta ao Cabeçalho.
   Com itens, **empresa e cliente ficam travados** (como o web: "Remova os itens para alterar"). Hoje o app permite trocar e revalida; troque o
   comportamento e **acerte os testes** que dependiam disso, dizendo no relatório quais mudaram.
3. **Produto**: busca (nome, SKU ou EAN) com lista: ID, Nome, SKU, UN e **Preço** (da tabela local para a empresa e região do pedido, via `PrecoLocal`,
   "—" quando não há preço cadastrado). Duplo clique ou Enter adiciona 1 unidade ao pedido (ou soma 1 na quantidade se o produto já está nos
   itens: confira a regra atual do editor e mantenha) e mostra "Adicionado" por um instante. Habilitada só com empresa escolhida (o web não exige cliente).
   Linha de apoio: "O estoque só aparece no OpusDom pela internet." A busca roda em segundo plano (`BuscaEmSegundoPlano`), sem travar a janela.
4. **Observações**: **Observação interna** (a de hoje, até 1000) e **Informações complementares da NF-e** (texto livre, até 2000, texto de apoio:
   "Vai no campo de informações complementares da nota.").

Cada aba mostra um ponto de erro no cabeçalho dela quando há problema nos campos dela (texto "Cabeçalho •", por exemplo, ou o contador de problemas;
escolha e documente). Aba ativa e posição de rolagem não precisam sobreviver ao fechar o editor.

## Prévia das parcelas

Cálculo local (`decimal`, sem rede) das parcelas do plano escolhido sobre o **total estimado**, como `PlanoPagamentoService::gerarParcelas` do
servidor (leia o código no repo opusdom.app: data base, `primeiro_vencimento_dias`, `intervalo_dias`, divisão do centavo). A base é a data de hoje.
Texto "Parcelas (estimativa)" e linha de apoio "O servidor define as datas e os valores ao enviar." Sem plano ou total zero: some. Plano **sem**
`intervalo_dias` (carga antiga): mostra só "N parcelas" sem datas. Nada disso vai no corpo do pedido.

## Dados e migração

- Migração nova (a próxima da `Migracoes`), idempotente, em uma transação: `pedidos_locais` ganha `endereco_retirada_empresa_id` (INTEGER NULL),
  `transportadora_id` (INTEGER NULL), `frete_modalidade` (INTEGER, padrão 9), `indicador_presenca` (INTEGER, padrão 1), `natureza_operacao`,
  `especie`, `cpf_cnpj_consumidor` (TEXT NULL), `volume` (INTEGER NULL), `peso_bruto` e `peso_liquido` (TEXT decimal NULL), `info_adicionais`
  (TEXT NULL); `pedido_itens_locais` ganha `descricao_editada` (TEXT NULL; `descricao` continua sendo o nome do produto no momento). Pedidos e filas
  antigos continuam válidos (valores padrão) e **os já fechados seguem para o servidor como foram fechados**.
- **Carga**: `clientes` ganha `transportadora` e `fornecedor` (INTEGER 0/1) e `planos_pagamento` ganha `intervalo_dias` (INTEGER NULL), lidos do que o
  servidor passou a mandar (#1861). A mesma migração **zera o cursor e a versão** dessas duas entidades (`clientes` e `planos_pagamento`) para a
  próxima sincronização baixar tudo de novo, sem apagar os registros nem derrubar o app offline. Confirme em teste que dados da A0 a A5 ficam
  intactos e que o login/sessão não é tocado.
- `PedidoLocal` e `ItemDoPedidoLocal` ganham os campos (valores padrão nos construtores para não quebrar os testes existentes); `RepositorioDePedidos`
  grava e lê tudo (ida e volta exata, `decimal` sem `double`); duplicar/reabrir/corrigir preservam os campos.
- **Validador** (`ValidadorDoPedido`): transportadora, se informada, ativa e com a flag; retirada, se informada, é empresa ativa do cadastro local;
  retirada e entrega juntas é problema; natureza até 255; espécie até 60; volume >= 0; pesos >= 0 com 3 casas; CPF/CNPJ do consumidor, se
  informado, com dígito verificador válido (CNPJ alfanumérico aceito) e **só quando o cliente é consumidor final**; informações complementares até 2000;
  descrição do item até 120 e não vazia. Mensagens em pt-BR, sem travessão, com campo (`Cabecalho.Transportadora`, `Itens[2].Descricao`...).
- **Corpo da S1** (`MontadorDoCorpoDoPedido`): manda `transportadora_id`, `endereco_retirada_empresa_id`, `frete_modalidade`, `indicador_presenca`,
  `natureza_operacao`, `especie`, `volume`, `peso_bruto` e `peso_liquido` (3 casas), `cpf_cnpj_consumidor` (só dígitos e letras), `info_adicionais` e
  `itens[].descricao` (só se editada); nulos e vazios saem **omitidos**. Atualize o teste de contrato contra o `CriarPedidoVendaMobileRequest`.
  `frete_modalidade` e `indicador_presenca` saem sempre (valores padrão), exceto em pedidos antigos sem o dado (omitidos, para o servidor usar o padrão dele).

## Testes esperados

Core (sem tela e sem rede): migração a partir de banco A5 (intacto, idempotente, cursores de `clientes` e `planos_pagamento` zerados, sair da conta
apaga tudo); ida e volta de todos os campos novos; validador (um teste por regra nova, incluindo consumidor final x outro cliente, CNPJ alfanumérico,
retirada x entrega, transportadora sem a flag/inativa); corpo da S1 (cada campo novo, omissão de nulos, pedido antigo sem campos novos, casas decimais);
parcelas (casos de tabela: 1x, 3x com sobra de centavo, plano sem `intervalo_dias`, total zero, arredondamento); sincronização lê `transportadora`,
`fornecedor` e `intervalo_dias` (e ausentes = falso/nulo).
App (headless): as quatro abas existem e a ordem; Itens e Produto desabilitadas até a empresa/cliente; problema no painel troca de aba e foca o
campo; endereço em três modos (limpa o outro campo); CPF/CNPJ do consumidor só aparece para consumidor final; transportadora escolhida aparece no
resumo e vai ao corpo; aba Produto lista com preço da tabela e adiciona ao pedido por duplo clique; descrição editada vai ao corpo; empresa e
cliente travados com itens; observação e informações complementares salvam sozinhas; pedido fechado/enviado: tudo somente leitura em todas as abas;
fechar pedido ponta a ponta com os campos novos; fluxo antigo (só os campos da A2) continua fechando.

## Sabotagens mínimas (o subagente confirma e reverte cada uma)

1. Tirar `transportadora_id` do corpo da S1: o teste do montador e o ponta a ponta têm de falhar.
2. Aceitar CPF/CNPJ do consumidor para cliente que não é consumidor final: o teste do validador tem de falhar.
3. Não zerar o cursor de `clientes` na migração: o teste da migração tem de falhar.
4. Deixar a aba Itens habilitada sem cliente: o teste das abas tem de falhar.
5. Calcular a última parcela sem a sobra do centavo: o teste das parcelas tem de falhar.

## Versão

`Directory.Build.props` 0.6.0 para **0.7.0** e seção `## [0.7.0] – 2026-12-02` no `CHANGELOG.md`, para quem usa o app ("Alterado: o pedido de venda
agora tem abas...; Adicionado: transportadora, modalidade do frete, ..."). Quem integra sobe a versão; o subagente **não** mexe em versão nem em
CHANGELOG.

## Fora de escopo

Cadastro de cliente na pesquisa (A7, #18), vendedor escolhido, tipos de pedido além de Saída normal, estoque, campos fiscais por item, agro, impressão,
websocket, publicação do instalador, artigo e vídeos (issue de continuação).

## Entrega do subagente

Commits e push na branch indicada (sem abrir PR); números reais de `dotnet build -c Release` (avisos e erros) e `dotnet test -c Release` (por
projeto: total, falhas, pulados; linha de base antes de começar: Core 479/0/0 e App 94 passados, 10 pulados); as cinco sabotagens; capturas
headless com dados fictícios (Loja Demonstração, Ana Souza) em `docs/capturas/a6-cabecalho.png`, `a6-itens.png`, `a6-produto.png` e
`a6-observacoes.png`, sem "Invalid Date"; decisões fora do óbvio; testes existentes que mudaram e por quê; o que ficou de fora.

## Sem prova (esperado)

Servidor real com os campos novos (a #1861 ainda não está em produção), Windows real (DPI, Open Sans, foco e teclado reais), uso por vendedor real.
