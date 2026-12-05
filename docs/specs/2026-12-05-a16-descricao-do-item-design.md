# A16: descrição do item vem do cadastro do produto e não é editável (issue #35)

Pedido do Maicon (05/12/2026): no app Windows, o campo descrição do produto do item está editável; a descrição tem que ser a do cadastro do produto e não pode ser alterada no pedido. Correção, versão 0.16.1 (a sessão principal sobe a versão e o CHANGELOG; **não mexa neles**). Base: `main` em 4fe7bbd (0.16.0).

## Regra
- A descrição do item é sempre o nome do produto como o cadastro sincronizado o tem (`ItemDoPedidoLocal.Descricao`, preenchida ao incluir o item). Ninguém a edita: nem no diálogo do item, nem na tabela, nem pela linha de entrada.
- O item **nunca** leva `descricao` ao servidor (o servidor usa o nome do produto). `ItemDoPedidoLocal.DescricaoEditada` continua existindo no Core (pedidos já fechados e na fila com texto editado seguem como estão), mas o App nunca mais produz um valor nele.
- Rascunho antigo com `DescricaoEditada` gravada: ao carregar a linha no editor, a descrição mostrada é a do cadastro (`item.Descricao`) e o valor editado é descartado ao salvar (`ParaItem` devolve `null` na descrição editada). Isso é o desejado: a descrição vem do cadastro.

## O que muda
1. **Diálogo do item**: remover o campo "Descrição do item" (`JanelaDoItem.axaml`, `CampoDescricaoNoDialogo`), a propriedade `DescricaoTexto`, a validação de descrição vazia e a descrição de `ResultadoDoDialogoDoItem`. O nome do produto continua no cartão do topo do diálogo. Ajuste a ordem do Tab (quantidade, valor unitário, desconto %, Cancelar, Confirmar) e a altura do diálogo (ele fica menor; confira que continua cabendo em 800 x 480 e 911 x 512, sem rolagem e sem texto cortado). No modo "ver" nada muda além de não ter o campo.
2. **`LinhaDoItemViewModel`**: `DescricaoTexto` deixa de ser editável (propriedade somente leitura com o nome do produto, sem notificação de alteração nem validação de vazio) e `Aplicar` não recebe nem mexe na descrição; `ParaItem` passa `DescricaoEditada = null`.
3. **`EditorDoPedidoViewModel`** (incluir pela aba Produto, linha de entrada A10, abrir o diálogo): nada mais passa descrição editada; ajuste o que referenciava `DescricaoTexto`/o resultado do diálogo.
4. **Tabela de itens**: o texto da descrição continua só de leitura (como hoje, sem `TextBox`).
5. **Testes**: ajuste os que digitavam ou conferiam descrição no diálogo (`DialogoDoItemTestes`, `JanelaDoItemTestes`, `ItemDoPedidoNaTelaTestes`, `PedidosTestes`, `EnvioTestes`, `PedidoEmAbasTestes`, `LinhasDaTabelaDeItensTestes`, `TextoCortadoNoEditorTestes` etc.), sem apagar teste sem dizer qual e por quê. Testes novos: (a) o diálogo do item não tem nenhum campo de descrição (nenhum `TextBox` com esse nome) e o resultado só leva quantidade e preço; (b) um rascunho antigo com `DescricaoEditada` carrega com o nome do cadastro e, depois de qualquer alteração e do salvamento, o item salvo tem `DescricaoEditada` nulo; (c) o corpo enviado ao servidor (`MontadorDoCorpoDoPedido`) de um pedido montado pelo editor não tem a chave `descricao` nos itens. Capturas: refaça `docs/capturas/a14-dialogo-*.png` (4 arquivos) e olhe.
6. **Sabotagens mínimas** (vistas vermelhas e restauradas com `cp`): (1) recolocar o campo de descrição no diálogo; (2) `ParaItem` voltando a repassar o texto da descrição como editada.

## Fora de escopo
Core (exceto se algo realmente exigir; diga), servidor, dependências, versão, CHANGELOG, autorização de preço (A14.3).

## Entrega
Commits e push na branch `feat/a16-descricao-do-item` (sem abrir PR), com números reais: `dotnet build -c Release` (avisos e erros), `dotnet test -c Release` (Core e App: total, passaram, falhas, pulados), `node --test tools/*.test.mjs`, as 2 sabotagens e o que não foi verificado (Windows real). Disco curto: apague só seus `bin/obj` e capturas temporárias; sem `git stash`; restaure sabotagens com `cp`.
