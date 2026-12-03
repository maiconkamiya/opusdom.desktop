# A12: sub-abas no pedido de venda, sem barra de rolagem

Issue: maiconkamiya/opusdom.desktop#25. Pedido do Maicon (03/12/2026): "no pedido de venda, implementar sub-tabs para evitar scrollbar, utilizando scrollbar somente em listagem de dados e de itens".

Base: `origin/main` (0.12.0). Versão desta frente: 0.13.0.

## Problema

O editor do pedido (`src/Opusdom.Desktop.App/Pedidos/EditorDoPedidoView.axaml`) tem um `ScrollViewer` na página inteira, e a aba "Cabeçalho" empilha cinco cartões (Cliente e condições, Endereço, Transporte, Fiscal e volumes, Frete e desconto), o que obriga a rolar a janela inteira. A janela abre em 1100 x 720 e vai até 900 x 600 de mínimo, que a A12 sobe para 900 x 680 (altura mínima nova).

## Decisões

1. **O `ScrollViewer` da página some.** O editor passa a ser um layout que ocupa a janela (barra do editor em cima, avisos compactos, o `TabControl` ocupando o espaço que sobra, painel de pontos pendentes embaixo). Nenhuma tela do pedido rola como página.
2. **Sub-abas na aba "Cabeçalho"** (um `TabControl` interno, estilo de abas secundárias, mesmo tema, sem gradiente e sem sombra): 
   - **Cliente**: o cartão "Cliente e condições" (cliente, ID do cliente, empresa, região, tipo de cobrança, plano de pagamento e o resto que já está nele);
   - **Entrega**: o cartão "Endereço" e o cartão "Transporte" lado a lado ou empilhados conforme couber;
   - **Fiscal**: o cartão "Fiscal e volumes";
   - **Frete e desconto**: o cartão "Frete e desconto".
   Se, no tamanho mínimo da janela (900 x 680), uma sub-aba ainda não couber sem rolar, divida-a em duas colunas ou em mais uma sub-aba; a regra manda, não os nomes acima. O objetivo é nenhuma barra de rolagem vertical fora das exceções do item 4.
3. **Aba "Itens"**: linha de entrada (A10) e totais ficam fixos e visíveis; a tabela de itens ocupa o espaço restante e é a **única** coisa que rola nessa aba, com a barra de rolagem só nela. O cabeçalho da tabela (colunas) permanece fixo em cima da rolagem. Totais compactos (subtotal e total estimado na mesma faixa, na base da aba). A aba "Produto" (lista com preço) rola só a lista. A aba "Observações" usa as duas caixas de texto preenchendo a altura (a rolagem interna da caixa de texto é do próprio campo e é aceita).
4. **Exceções permitidas de rolagem**: a tabela de itens, a lista da aba "Produto", a lista dos pontos pendentes (altura limitada, com rolagem própria quando passar de 3 pontos), as listas dos diálogos de pesquisa e as caixas de texto das observações. Qualquer outra rolagem vertical é defeito.
5. **Navegação e pontos pendentes**: a sub-aba mostra o " •" quando algum campo dela tem problema (como as abas de cima já fazem). Clicar num ponto pendente, `SolicitarFoco` e os atalhos (Enter/Tab dos campos de ID) abrem a aba e a sub-aba do campo antes de focar. O mapa campo para aba (`AbaDoCampoSemTrava` e seus usos) ganha o nível da sub-aba; a aba selecionada e a sub-aba selecionada são propriedades do view model (testáveis sem tela), com a sub-aba lembrada ao voltar para o Cabeçalho na mesma edição.
6. **Pedido fechado, enviado ou recusado**: continua somente leitura em todas as sub-abas e os avisos (faixas "Pedido enviado" e "O servidor recusou este pedido") ficam compactos no topo, sem empurrar o conteúdo para fora da janela (texto longo quebra em até 3 linhas e o resto vai para uma dica).
7. **Sem mudança de regra**: validação, cálculo, trava de empresa e cliente, A10, A11 e o salvamento seguem iguais. Só layout e navegação.

## Fora de escopo

Lista de pedidos, tela de clientes e produtos, diálogos, servidor, regras do pedido.

## Testes esperados

- View model: sub-aba padrão, troca, lembrar a sub-aba ao trocar de aba, ponto (" •") por sub-aba com problema, `SolicitarFoco` abrindo aba e sub-aba certas para cada campo do cabeçalho (cliente, empresa, endereço, retirada, transportadora, natureza, frete, desconto etc.), clique no ponto pendente leva à sub-aba, pedido fechado trava todas as sub-abas.
- Interface (Avalonia.Headless), nos tamanhos 1100 x 720 e 900 x 680: para cada sub-aba do Cabeçalho, a aba Itens (com 3 e com 40 itens), a aba Produto e a aba Observações, medir se algum `ScrollViewer` fora das exceções do item 4 tem `Extent.Height` maior que o `Viewport.Height` (e que não existe `ScrollViewer` de página); o teste lista o que estourar. A tabela de itens com 40 itens rola e a linha de entrada e os totais continuam visíveis.
- Capturas em `docs/capturas/a12-*.png` (dados fictícios): cada sub-aba do Cabeçalho, Itens com poucos e muitos itens, Produto, Observações, e o pedido recusado, todas em 1100 x 720; mais as de 900 x 680 do Cliente e dos Itens.
- Sabotagens mínimas (cada uma deixa teste vermelho): recolocar o `ScrollViewer` de página, esquecer o `" •"` de uma sub-aba, deixar o foco de um campo abrir a sub-aba errada, tirar o limite de altura do painel de pontos pendentes, fazer a tabela de itens crescer sem rolar.

## Versão

0.13.0 em `Directory.Build.props` e seção `[0.13.0]` no CHANGELOG (feitas por quem integra).

## Sem prova

Aparência e espaçamento no Windows real, DPI e escala 125/150 %, e fonte Open Sans: só headless. Em escala 150 % a janela mínima pode não caber algum cartão; avisar no PR.
