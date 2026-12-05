# A14.1: diálogo do item, lista de itens somente leitura e aba Produto (issue #30)

Pedido do Maicon (04/12/2026), aba Itens: a lista mostra o **ID do produto** e **nada é editável nela**; **duplo clique** abre o **diálogo do item** (informações do produto, quantidade, valor unitário, % de desconto e **sub-total imutável**). Editar o valor unitário recalcula o %; editar o % recalcula o valor unitário. O preço passa pela validação do preço mínimo. Aba Produto: depois de filtrar, o foco vai ao primeiro item, navegável por setas; **Enter** ou **duplo clique** abrem o **mesmo diálogo**. Fora de escopo: autorização de preço (A14.3, espera o servidor 1.87.0 no ar), Core, dependências, versão e CHANGELOG (a sessão principal sobe a 0.16.0), a linha de entrada de item (A10) e a tela de login.

Base: `main` na 0.15.0 (A13 mergeada). Regras de layout da A12/A13 valem inteiras: sem rolagem nova fora das listagens; janela mínima 800 x 480; densidades compacta/padrão/ampla; os testes `TabelaDeItensNaJanelaTestes`, `TextoCortadoNoEditorTestes`, `EditorResponsivoTestes`, `SubAbasSemRolagemTestes` e `SubAbasNoTamanhoMinimoTestes` seguem verdes (ajuste-os só no que mudou de propósito, e diga o quê).

## 1. Lista de itens somente leitura

- A tabela da aba Itens deixa de ter caixa de texto, mas conserva `x:Name` úteis aos testes. Colunas: número, **ID do produto**, produto e descrição (nome truncado com reticências, dica com o texto inteiro), quantidade, preço unitário, desconto (R$, só se o item tem), total do item e o botão de remover (remover não é edição; continua).
- A linha mostra, como hoje, "Mínimo R$ x" e os erros da linha (texto, não campo).
- A linha é selecionável (`ListBox` ou equivalente com teclado): setas movem, **Enter** e **duplo clique** abrem o diálogo do item em modo "editar". Item com erro continua abrindo.
- Pedido que não é editável (enviado, na fila, recusado sem corrigir): Enter e duplo clique abrem o diálogo em modo "ver": campos somente leitura, só o botão "Fechar".
- O foco depois de fechar o diálogo volta à linha.

## 2. Diálogo do item (novo, mesmo padrão dos diálogos de pesquisa)

`IServicoDeDialogos.EditarItemAsync(DialogoDoItemViewModel)` devolve o resultado (confirmado com quantidade, preço e descrição; ou cancelado). `JanelaDoItem` + `DialogoDoItemViewModel`; o dublê `DialogosFalsos` dos testes ganha a chamada. A janela cabe em 800 x 480 sem rolagem (largura fixa de uns 520, altura pelo conteúdo, centralizada sobre a janela principal), com Open Sans e a marca.

Conteúdo, nesta ordem:
- Produto: ID, nome, unidade, SKU/código de barras se houver, preço de tabela ("Sem preço" quando não há) e preço mínimo ("Mínimo R$ x", "Sem mínimo" ou "Sem preço cadastrado", os mesmos textos da `LinhaDoItemViewModel`).
- Descrição do item (editável, como a caixa que sai da lista; vazia o diálogo recusa).
- **Quantidade** (foco ao abrir, texto selecionado), **Valor unitário (R$)**, **Desconto (%)**.
- **Sub-total**: somente leitura, não focável, igual a `CalculoDoPedido` (quantidade x preço menos o desconto em R$ do item, 2 casas).
- Se o item tem desconto em R$ vindo da linha de entrada, uma linha somente leitura "Desconto do item: R$ x" (não é editável aqui e é preservado).
- Botões "Confirmar" e "Cancelar"; **Enter** confirma (se válido), **Esc** cancela. Ordem do Tab: quantidade, valor unitário, desconto, descrição? (decida e teste, mas quantidade, valor e % ficam seguidos).

Regras de cálculo (as do opusdom.web, `resources/js/lib/regrasDoItem.ts`, e o servidor):
- Base do desconto é o **preço de tabela** do produto para a empresa e a região do pedido (`modulo.Precos.Calcular(...).Final`), só quando positivo. Sem preço de tabela, o campo "Desconto (%)" fica desabilitado e o valor unitário é livre.
- Digitou o **valor unitário**: o % passa a mostrar `round((tabela - unitário) / tabela x 100, 2)`, limitado de 0 a 100 (unitário igual ou acima da tabela dá 0).
- Digitou o **%**: o valor unitário vira `round(tabela x (1 - % / 100), 4)` (% limitado de 0 a 100, vazio conta 0). O % digitado **não é reescrito** enquanto a pessoa digita (sem laço de recálculo); o valor unitário recalculado aparece com a formatação normal ao sair do campo.
- Números no jeito brasileiro (`LeitorDeNumero`); texto que não é número fica em erro no campo e trava "Confirmar", nunca é descartado em silêncio.
- Validações: as mesmas de `ValidadorDoPedido.ConferirQuantidadePrecoEDesconto` (quantidade > 0 e até 4 casas, preço 4 casas, máximos) e a do **preço mínimo** com o mínimo sincronizado (mesmo cálculo que a linha já usa): preço abaixo do mínimo deixa o campo em erro com "O preço está abaixo do mínimo permitido (mínimo R$ x).", e "Confirmar" travado. Não oferecer autorização de preço agora (A14.3). Sem mínimo conferido (produto sem preço), não bloqueia, como hoje.
- O sub-total e o status de mínimo atualizam a cada digitação (com o texto lido até ali), sem esperar sair do campo.

## 3. Modos do diálogo e onde ele abre

- **Editar** (aba Itens, linha existente): Confirmar grava quantidade, preço e descrição na linha (`LinhaDoItemViewModel` ganha um método para aplicar, que passa pela rota de alteração normal: recalcula totais, valida e salva sozinho). O desconto em R$ do item não muda.
- **Incluir** (aba Produto): abre com o produto escolhido, quantidade 1 e valor unitário igual ao preço de tabela (0% de desconto). Confirmar inclui o item no pedido (o mesmo caminho que `AdicionarProdutoDaAbaAsync` usa hoje para criar a linha, mas com os valores do diálogo), mostra o aviso de adicionado e leva o foco de volta ao campo de busca da aba, com o texto selecionado. Cancelar não inclui nada. Produto sem preço de tabela: abre com valor unitário vazio e o item só entra com preço válido (como a linha de entrada).
- **Ver** (pedido não editável): só leitura, botão "Fechar".
- O `AdicionarProdutoDaAbaCommand` (hoje inclui 1 unidade direto) passa a abrir o diálogo; ninguém mais inclui sem passar por ele. A linha de entrada de item da A10 não muda.

## 4. Aba Produto

- Quando o resultado da busca chega, o **primeiro item fica selecionado** (e a seleção anterior some). **Foco**: Enter ou seta para baixo na caixa de busca leva o foco ao primeiro item da lista; **não** tomar o foco sozinho enquanto a pessoa digita (isso engoliria as teclas seguintes). Registre essa decisão na descrição do PR.
- Na lista: setas para cima e para baixo movem; **Enter** e **duplo clique** abrem o diálogo (modo incluir); a seta para cima no primeiro item volta à caixa de busca.
- Lista vazia: Enter na busca não faz nada.
- Pedido não editável: a aba Produto já fica desabilitada (`ProdutoHabilitada`); nada muda.

## 5. Testes esperados (suíte do Linux headless)

- Núcleo do diálogo (sem tela): tabela de casos de arredondamento (tabela 100,00 e 33,33; % 0, 12,5, 33,333 e 100; unitário acima, igual e abaixo da tabela; 4 casas), edição cruzada nos dois sentidos sem laço, sem preço de tabela (campo % desabilitado), texto inválido trava Confirmar e não é descartado, preço abaixo do mínimo trava Confirmar, sub-total com e sem desconto em R$ do item, descrição vazia.
- Tela: duplo clique e Enter na lista abrem o diálogo (dublê) com o item certo; Confirmar atualiza a linha, o total do pedido e salva; Cancelar não muda nada; a tabela não tem nenhum `TextBox` editável nas linhas; pedido não editável abre em modo ver.
- Aba Produto: primeiro item selecionado depois da busca; Enter/seta para baixo na busca leva o foco à lista; Enter e duplo clique abrem o diálogo em modo incluir com quantidade 1 e preço de tabela; Confirmar inclui e devolve o foco à busca; Cancelar não inclui; setas movem.
- Layout: o diálogo cabe em 800 x 480 e em 911 x 512 sem rolagem e sem texto cortado (use a mesma técnica de `TextoCortadoNoEditorTestes`); os testes de layout da A13 seguem verdes com a tabela nova (ID do produto e menos colunas editáveis), em todos os tamanhos e estados, com 3 e 40 itens.
- Os testes antigos que digitavam na tabela passam a usar o diálogo ou o view model; não apague teste sem dizer qual e por quê.
- Capturas em `docs/capturas/a14-*.png`: diálogo em 1100x720 e 800x480 (editar e incluir), tabela de itens com a coluna ID em 1100x720 e 800x480, aba Produto com o primeiro item selecionado. Dados fictícios (Loja Demonstração, Ana Souza). Olhe cada uma antes de entregar.

## 6. Sabotagens mínimas (cada uma vista vermelha e restaurada com `cp`)

1. Trocar o arredondamento do valor unitário (4 casas) por 2 casas.
2. Tirar a trava do preço mínimo do "Confirmar".
3. Voltar uma caixa de texto editável para a tabela ou fazer o duplo clique incluir direto sem diálogo na aba Produto.

## 7. Entrega

Commits e push na branch `feat/a14-dialogo-do-item` (sem abrir PR, sem mexer em versão e CHANGELOG), com números reais: `dotnet build -c Release` (avisos e erros), `dotnet test -c Release` (Core e App: total, passaram, falhas, pulados) e `node --test tools/*.test.mjs`; as 3 sabotagens; o que ficou de fora ou não foi verificado. Nada de "funciona no Windows": isso só o AMD confirma (layout só vale com a janela real; o AMD verifica depois). Cuidado com o disco (apague só seus bin/obj e capturas temporárias).

## Sem prova (prevista)

Renderização no Windows real a 100, 125 e 150%; foco e navegação por teclado com a janela real; diálogo com o servidor de verdade (autorização de preço é A14.3).
