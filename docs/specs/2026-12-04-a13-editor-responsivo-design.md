# A13: editor do pedido de venda 100% responsivo (0.14.0)

Issue #28 (Refs #25, #27). Pedido do Maicon (03/12/2026): "Analisa a tela de digitar pedido de venda e adapta o mesmo para 100% responsivo."
Decisão do Maicon (03/12/2026): rolagem **dentro da aba** só como último recurso em janela muito pequena; em tamanho normal só rolam as listagens de dados (regra da A12).

## Problema (resumo da análise na issue #28)
1. `MinWidth=900` e `MinHeight=680` não cabem num notebook 1366x768 com escala do Windows em 125 % (área lógica ~1093x614) ou 150 % (~911x512, e ~485 de altura útil com a barra de tarefas).
2. A Open Sans não é embarcada (`Marca.Fonte` = "Open Sans, Segoe UI, Arial"): cada PC mede o texto de um jeito, e a suíte do Linux não prova o layout do Windows (foi o defeito da 0.13.0 / #27).
3. Larguras fixas (`Width` de 100 a 480) e colunas fixas (tabela de itens `32,*,90,130,100,110,40`, parcelas `70,*,160,60,120`, título dos pontos pendentes 260) e barras com colunas `Auto` cortam o que não cabe.
4. A altura de cada sub-aba depende da fonte, do aviso presente (enviado, recusado, na fila, versão nova) e do tamanho da janela, sem adaptação.

## Regra
O editor se adapta ao tamanho **lógico** da janela (o Avalonia já divide pela escala do Windows; 125 % e 150 % só diminuem a área lógica). Três densidades, escolhidas pelo tamanho da área do editor (não da tela):
- **Compacta:** altura < 640 ou largura < 1000. Menos margens e espaçamentos, rótulos menores, avisos em uma linha, botões da barra do editor só com ícone (o texto vai para a dica e para `AutomationProperties.Name`), linha de entrada do item em duas linhas, cartões sem borda dupla.
- **Padrão:** o que existe hoje (1100 x 720 abre assim).
- **Ampla:** altura ≥ 800 e largura ≥ 1300. Mais espaço entre blocos, campos mais largos (sem passar de `MaxWidth`), tabela de itens com mais colunas visíveis.

A densidade é uma classe (`compacta` ou `ampla`, nenhuma = padrão) no `UserControl` do editor, ajustada no `SizeChanged` (com histerese de 16 px para não piscar na borda) e lida pelos estilos em `Tema/Estilos.axaml`. Sem regra de pedido nova e sem tocar no Core.

## O que fazer
1. **Embarcar a Open Sans** (arquivos prontos em `/mnt/project-files/opusdom-desktop/fontes/`: `OpenSans-Regular.ttf` 400, `OpenSans-SemiBold.ttf` 600, `OpenSans-Bold.ttf` 700 e `OFL.txt`, licença SIL OFL 1.1, gerados da fonte variável oficial do Google Fonts):
   - copiar para `src/Opusdom.Desktop.App/Recursos/Fontes/`, incluir como `AvaloniaResource`, e apontar `Marca.Fonte` para `avares://OpusDomDesktop/Recursos/Fontes#Open Sans`, com `Segoe UI, Arial` de reserva;
   - `OFL.txt` junto dos arquivos e citado na tela "Sobre" (uma linha: "Fonte Open Sans, licença SIL OFL 1.1");
   - o instalador NSIS (`tools` ou script de empacotamento) já embute os recursos do assembly: conferir que o `.exe` publicado não depende da fonte instalada no Windows;
   - sem pacote NuGet novo.
   - O teste `TemaTestes.Fonte_da_marca_comeca_por_open_sans...` é ajustado para a nova família; a fonte tem que resolver nos testes headless (conferir com `FontManager.Current` / `TextLayout`), para o layout do Linux e o do Windows usarem a mesma métrica.
2. **Janela:** `MinWidth` 800 e `MinHeight` 480 (hoje 900 x 680); abre em 1100 x 720 como hoje, mas limitada à área útil da tela do monitor (se a tela lógica for menor, abre no máximo no tamanho da área útil).
3. **Densidade** (item "Regra") aplicada em `EditorDoPedidoView.axaml`: barra do editor, avisos (enviado, recusado, na fila, versão nova), as seis sub-abas do Cabeçalho, aba Itens (linha de entrada, tabela, totais), aba Produto, aba Observações e painel de pontos pendentes. Larguras fixas viram `MinWidth`/`MaxWidth` ou colunas `*`; `WrapPanel` onde o conteúdo pode quebrar; colunas `Auto` da barra do editor e da linha de entrada passam a quebrar (compacta) em vez de cortar. A tabela de itens no compacto esconde a coluna "Desconto" atrás do texto do item ou a mostra abaixo do nome (decisão do subagente, descrita no relatório), sem perder o campo.
4. **Rolagem de último recurso:** cada sub-aba do Cabeçalho, a aba Produto e a aba Observações ficam dentro de um `ScrollViewer` com `VerticalScrollBarVisibility="Auto"` (nome `RolagemDaAba...`), que só mostra barra quando o conteúdo não cabe. Na prática, com a densidade compacta o conteúdo cabe em altura ≥ 560 e a barra não aparece; abaixo disso (por exemplo 800 x 480 e 911 x 512) a barra pode aparecer, mas **nenhum campo fica cortado ou inalcançável**. Em altura ≥ 614 a barra nunca pode aparecer (teste).
5. **Itens:** a linha de entrada e os totais continuam fixos, só a tabela rola (como na A12), em qualquer densidade.
6. **Janelas de pesquisa e demais diálogos:** não mexer (fora de escopo); só conferir que abrem dentro de 800 x 480 e relatar.

## Testes esperados (xunit + Avalonia.Headless, com a Open Sans embarcada)
- `SubAbasSemRolagemTestes` e `SubAbasNoTamanhoMinimoTestes` existentes continuam passando sem afrouxar; as listas de exceções crescem só com as rolagens novas `RolagemDaAba...`.
- Novo `EditorResponsivoTestes`, matriz de tamanhos lógicos (largura x altura): 1440x900 (ampla), 1280x720 (150 % em 1080p), 1100x720 (padrão), 1093x614 (125 % em 1366x768), 911x512 (150 % em 1366x768), 900x680, 800x480 (mínimo). Estados: rascunho, na fila, enviado, recusado, e recusado com a faixa de versão nova mais outra faixa de aviso. Para cada combinação e cada aba e sub-aba: (a) nenhum controle fora de listagem passa da borda da área das abas **sem** estar dentro de uma rolagem permitida; (b) com altura ≥ 614 nenhuma `RolagemDaAba...` tem `Extent.Height > Viewport.Height`; (c) a classe de densidade certa está aplicada; (d) a linha de entrada e os totais ficam visíveis; (e) nada passa da borda direita.
- Teste da densidade: redimensionar a janela atravessando os limites (640, 1000, 800, 1300) troca a classe sem piscar (histerese) e sem perder o texto digitado nos campos.
- Teste de cliente/teclado: Tab, Enter, F2 do ID do cliente e do produto seguem funcionando em compacta e ampla.
- Sabotagens mínimas (cada uma vista vermelha e restaurada com `cp`): (1) voltar uma largura fixa de 480 num campo; (2) tirar a classe `compacta` do estilo da barra do editor; (3) tirar o `ScrollViewer` de uma sub-aba.
- Capturas em `docs/capturas/a13-*.png` (dados fictícios): Cliente e Itens em 1440x900, 1100x720, 911x512 e 800x480; recusado em 900x680.

## Versão
0.14.0 em `Directory.Build.props` e seção `## [0.14.0]` no `CHANGELOG.md` (para quem usa o app: o pedido se ajusta ao tamanho da janela e ao zoom do Windows; a janela pode ficar menor; a fonte Open Sans agora vai dentro do aplicativo). O subagente **não** sobe a versão nem edita o CHANGELOG; quem integra faz.

## Fora de escopo
Regra de pedido, Core, servidor, diálogos de pesquisa, tela de pedidos (lista), tela inicial e login (só relatar se algo estourar em 800 x 480).

## Sem prova (a preencher no PR)
Windows real em 100, 125 e 150 % e com a Open Sans embarcada medida no AMD; o instalador publicado com a fonte dentro (sem depender da fonte instalada); Segoe UI de reserva.
