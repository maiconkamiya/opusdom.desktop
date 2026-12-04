# A12.1: sub-abas inteiras no tamanho mínimo (0.13.1)

Issue maiconkamiya/opusdom.desktop#27. Refs #25.

## Problema

Na 0.13.0, em 900 x 680 com o pedido **recusado** ou **enviado**, o cartão de algumas sub-abas do Cabeçalho é cortado e não há barra de rolagem
(Cliente, Condições, Transporte e Fiscal no recusado; Condições e Fiscal no enviado). No Windows a área das abas fica com 217 px (recusado) e
229 px (enviado), e o conteúdo pede até 290 px (Condições, com as parcelas) e 247 px (Fiscal).

## Decisão

A causa é a altura gasta acima das abas somada a duas sub-abas altas. Nada de rolagem nova (A12) e a altura mínima da janela continua 680.

- **Cabeçalho da tela inicial** (sincronização e fila): menos folga vertical. As faixas de aviso e a de versão nova também.
- **Painel do pedido recusado**: o texto "Clique em Corrigir..." passa para a coluna da direita, abaixo dos motivos; a lista de motivos tem altura
  limitada (rola sozinha, é listagem) e o texto de cada motivo quebra linha em vez de sair pela direita.
- **Painel do pedido enviado**: o título e o resultado ficam na mesma linha.
- **Abas do editor**: margem vertical menor.
- **Condições**: as parcelas ficam ao lado dos interruptores "Tipo do pedido" e "Nota fiscal", não embaixo; a lista de parcelas continua com rolagem própria.
- **Fiscal**: espaçamento vertical menor.

## Prova

- `SubAbasSemRolagemTestes` sem alteração.
- Teste novo: em 900 x 680, nos pedidos na fila, enviado e recusado, o cartão de cada sub-aba termina dentro da área das abas e as parcelas mostram
  ao menos uma linha. O teste anterior não via as parcelas, porque o que está dentro de uma rolagem fica fora da medição.
- Capturas no Windows com Open Sans e com Segoe UI.
