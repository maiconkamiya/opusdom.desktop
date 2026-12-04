# A15: cliente único achado pelo campo ID do cliente é escolhido sozinho

Pedido do Maicon (04/12/2026): "no campo de id do cliente, ao informar o cpf/cnpj ou nome do cliente, se o resultado da pesquisa for somente de um cadastro o mesmo é selecionado para o pedido. Somente se o usuário informar a condição dentro do campo ID; se o usuário clicar no botão de pesquisar e abrir o dialog, o usuário precisará selecionar o cadastro para ser utilizado no pedido."

Muda a decisão 2 da A11 (`2026-12-03-a11-id-do-cliente-no-pedido-design.md`), que dizia que a janela "nunca escolhe sozinha". Base: `origin/main` (0.13.1). Versão: minor (0.14.0 ou a próxima livre no momento do merge; quem integra decide).

## Regra
Em `EditorDoPedidoViewModel`:
1. **Enter ou Tab no campo "ID do cliente"** (`ConfirmarClienteDoCampoAsync` → `ResolverClienteDoCampoAsync`), com texto que não é ID (dígitos até 9 continuam sendo ID):
   - busca no catálogo local pelo texto (a mesma busca que o diálogo usa: documento com ou sem pontuação, razão social, fantasia, nome), só cadastros **ativos**;
   - **exatamente um resultado**: o cliente é aplicado ao pedido pelo mesmo caminho do ID (`AplicarClienteAsync`, com trava de empresa e cliente, avisos, endereço e padrões), o campo passa a mostrar o ID dele, o foco vai ao próximo campo, sem abrir diálogo;
   - **mais de um resultado ou nenhum**: abre o diálogo "Pesquisar cliente" com o texto e a busca feita, como hoje (nenhum resultado mostra "Nenhum cadastro encontrado" e o "Cadastrar cliente" de sempre).
2. **Lupa ao lado do campo, tecla F2 e botão "Escolher cliente"** (`PesquisarClienteDoCampoAsync`, `EscolherClienteCommand`): continuam abrindo o diálogo, com o texto digitado e a busca feita, e **mesmo com um único resultado o usuário precisa selecionar** o cadastro (comportamento atual da A11, não mexer).
3. A busca do item 1 e a do diálogo usam a **mesma consulta** (uma função compartilhada, não duas cópias), para o "um resultado" do campo ser o mesmo "um resultado" que o diálogo mostraria. Se a consulta do diálogo tem limite de linhas, a decisão de "exatamente um" olha a lista inteira que ela devolve para esse texto (não é "um" se a consulta foi cortada).
4. Cliente achado sozinho que o pedido **não pode usar** (inativo não entra na busca; trava de empresa/cliente ativa não chega aqui porque o campo está desabilitado): sem caso novo. Se `AplicarClienteAsync` recusar, mostrar a mensagem que ele já mostra e manter o texto no campo.
5. A linha de entrada do item (ID do produto, A10) **não muda**.

## Testes esperados
- ViewModel (`DialogosFalsos`): texto de CPF com 1 resultado aplica o cliente sem abrir diálogo (diálogo não aberto, cliente do pedido trocado, campo mostra o ID, foco no próximo campo); mesmo para CNPJ e para parte do nome; 2 ou mais resultados abrem o diálogo com o texto; nenhum resultado abre o diálogo; o diálogo aberto pela lupa e por F2 com 1 resultado **não** escolhe sozinho (usuário confirma); "Escolher cliente" idem; ID numérico segue como antes; cliente inativo não é escolhido sozinho; busca do campo e do diálogo dão o mesmo conjunto (teste de contrato entre as duas).
- Interface (Headless): digitar um CPF único e dar Tab/Enter troca o cliente e o foco; F2 com o mesmo CPF abre o diálogo.
- Os testes da A11 que afirmavam "uma só resposta não escolhe sozinha" ficam restritos aos caminhos da lupa, de F2 e do botão (ajustar o texto do teste, sem afrouxar o resto).
- Sabotagens mínimas (cada uma vista vermelha e restaurada com `cp`): (1) escolher sozinho com 2 resultados; (2) a lupa passar a escolher sozinha com 1 resultado; (3) o campo não usar a mesma consulta do diálogo (limite de linhas).

## Fora de escopo
Campo de produto, transportadora, servidor, Core, layout, A13 (editor responsivo) e A14 (diálogo do item). Não mexa em `EditorDoPedidoView.axaml` além do indispensável.

## Sem prova
Foco, Tab e Enter no Windows real (só headless).
