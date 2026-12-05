# Changelog

Todas as mudanças do OpusDom Desktop ficam neste arquivo, escritas para quem usa o aplicativo.
O formato segue o [Keep a Changelog](https://keepachangelog.com/pt-BR/1.0.0/) e as versões seguem o [SemVer](https://semver.org/lang/pt-BR/).

## [0.17.0] – 2026-12-05

O pedido de venda agora mostra a **foto do produto** e uma janela com **mais informações**, para tirar dúvidas do cliente e do vendedor.

### Adicionado

- Foto do produto na aba "Itens", na lista da aba "Produto", na pesquisa de produto e no diálogo do item. Produto sem foto, ou sem internet para baixá-la, mostra um quadrado com a inicial do nome.
- Botão "Informações" (e tecla F3) na linha do item, na lista de produtos e no diálogo do item. A janela mostra a foto grande, nome, ID, SKU, EAN, unidade, seção, descrição completa e o preço de tabela. O estoque disponível aparece quando há internet; sem ela, a janela avisa "Disponível apenas online".

### Alterado

- Na tabela de itens, o cabeçalho "Produto e descrição" passou a "Produto" e as colunas foram reajustadas para a foto.
- O diálogo do item ficou mais largo (640 px) para caber a foto e o botão sem cortar o nome.
- Na primeira sincronização depois da atualização, os produtos são baixados de novo por inteiro, uma única vez, para trazer foto e descrição. As fotos e descrições só aparecem quando o servidor estiver atualizado (versão 1.91.0 ou mais nova).
- Ao sair da conta, as fotos guardadas no computador também são apagadas.

## [0.16.1] – 2026-12-05

A descrição do item agora vem sempre do **cadastro do produto** e não pode ser alterada no pedido.

### Corrigido

- No diálogo do item, a descrição deixa de ser um campo editável: o nome do produto aparece no topo, como no cadastro, e o item é enviado ao servidor com a descrição do cadastro.
- Pedidos em rascunho que tinham uma descrição digitada à mão voltam a mostrar a descrição do cadastro.

## [0.16.0] – 2026-12-05

Os itens do pedido agora são editados num **diálogo do item**, e a lista deixa de ter campos para digitar.

### Adicionado

- **Diálogo do item**: dê dois cliques num item da aba Itens (ou selecione e pressione Enter) para abrir as informações do produto e os campos Quantidade, Valor unitário e Desconto (%), com o Sub-total que não pode ser editado. Ao mudar o valor unitário, o desconto é recalculado sobre o preço de tabela, e ao mudar o desconto, o valor unitário é recalculado.
- O diálogo confere o **preço mínimo**: abaixo dele o campo fica em erro e o botão Confirmar fica travado. Em pedido já enviado, o diálogo abre só para consulta.
- A lista de itens mostra o **ID do produto**.
- Na aba **Produto**, o primeiro resultado da busca já vem selecionado. Pressione Enter ou a seta para baixo na busca para ir à lista, use as setas para navegar e Enter ou dois cliques para abrir o diálogo, com quantidade 1 e o preço de tabela, antes de incluir o item.

### Alterado

- Quantidade, preço e descrição não são mais digitados dentro da lista de itens; a lista é só de leitura.
- O texto selecionado nos campos agora aparece com fundo escuro e letra branca, para ler melhor.

## [0.15.0] – 2026-12-04

A tela de digitar o pedido de venda ficou **100% responsiva**: ela se adapta à janela e à escala do Windows (100%, 125% e 150%), sem cortar nada e sem barra de rolagem de página.

### Adicionado

- A fonte Open Sans agora vai dentro do aplicativo (licença SIL OFL na tela Sobre), então o texto ocupa o mesmo espaço em qualquer computador.
- O editor do pedido escolhe sozinho entre três densidades conforme o tamanho da janela: compacta (menos margens e botões da barra só com ícone), padrão e ampla (mais espaço entre os campos).

### Alterado

- A janela pode ser reduzida até 800 x 480 e abre limitada à área útil da tela.
- Campos e colunas do editor passam a ter largura flexível; a tabela de itens trunca o nome longo em vez de estourar.
- Em janela muito pequena, o corpo do editor ganha uma barra de rolagem como último recurso; fora isso, só as listagens rolam.

## [0.14.0] – 2026-12-04

No pedido, o **campo "ID do cliente" escolhe sozinho o cliente quando a busca acha um só cadastro**.

### Alterado

- Ao digitar um **CPF, CNPJ, razão social ou parte do nome** no campo "ID do cliente" e pressionar Enter ou Tab: se existir **um único cadastro ativo** com aquele texto, ele entra no pedido na hora, sem abrir a janela de pesquisa. Se houver vários cadastros, ou nenhum, a janela "Pesquisar cliente" abre já com o texto e a busca feita, como antes.
- Pela **lupa**, pela tecla **F2** e pelo botão **"Escolher cliente"** a janela de pesquisa continua abrindo, e você sempre precisa selecionar o cadastro que quer usar no pedido, mesmo quando só existe um.

## [0.13.1] – 2026-12-03

O pedido de venda agora **cabe inteiro na janela no tamanho mínimo**, também quando o pedido já foi enviado ou recusado.

### Corrigido

- No pedido recusado ou enviado, com a janela no tamanho mínimo, o fim de algumas sub-abas do Cabeçalho (Cliente, Condições, Transporte e Fiscal) ficava cortado.
- No pedido recusado, o texto de um motivo longo saía pela direita; agora ele continua na linha de baixo.

### Alterado

- O topo da tela (sincronização, fila de envio e avisos) e o quadro do pedido enviado ou recusado ocupam menos altura.
- Na sub-aba Condições, as parcelas passam a aparecer ao lado de "Tipo do pedido" e "Nota fiscal".

## [0.13.0] – 2026-12-03

O pedido de venda **não rola mais como uma página**: o Cabeçalho ganhou sub-abas, e só as listagens de dados têm barra de rolagem.

### Alterado

- **Sub-abas no Cabeçalho do pedido**: Cliente, Condições, Entrega, Transporte, Fiscal e Frete e desconto. Cada uma cabe na janela sem barra de rolagem. Uma sub-aba com ponto pendente ganha um marcador (•), e ao clicar num ponto pendente o aplicativo abre a aba e a sub-aba do campo.
- **Aba Itens**: a linha de entrada do item e os totais ficam sempre à vista; só a tabela de itens rola.
- A barra de rolagem fica só nas listagens de dados (itens, parcelas, pontos pendentes, listas das janelas de pesquisa) e nas caixas de texto longas, como as Observações.
- A altura mínima da janela passou de 600 para 680 pixels, para o pedido enviado ou recusado e a faixa de sincronização caberem sem rolar.

## [0.12.0] – 2026-12-03

No pedido, agora você **informa o cliente pelo ID**, e o que não for um ID abre a pesquisa já preenchida.

### Adicionado

- **Campo "ID do cliente"** no cartão "Cliente e condições". Digite o ID (número de até 9 dígitos) e pressione Enter ou Tab: o cliente entra no pedido, com o nome e o documento ao lado e o cursor segue para a empresa. Se o ID não existir ou o cadastro estiver inativo, o aplicativo avisa e mantém o cliente atual.
- Se você digitar um **CPF, um CNPJ** (com ou sem pontuação), a **razão social** ou parte do nome, a janela "Pesquisar cliente" abre já com o que você digitou e a busca feita. A janela nunca escolhe sozinha, mesmo com um único resultado: você confirma. A lupa e a tecla F2 abrem a pesquisa, e o botão "Escolher cliente" continua abrindo a pesquisa vazia.
- Quando o pedido já tem cliente, o campo mostra o ID dele (e "Novo" para um cliente cadastrado sem internet que o servidor ainda não aceitou). O campo trava junto com o botão "Escolher cliente" quando o pedido já tem itens.

### Corrigido

- Ao cadastrar um cliente novo pela janela de pesquisa com internet, o servidor às vezes aceitava o cadastro antes de o aplicativo ler o cliente, e o pedido ficava sem cliente. Agora o cliente cadastrado volta sempre escolhido.

## [0.11.0] – 2026-12-03

Agora você **pesquisa e escolhe cliente, transportadora e fornecedor numa janela própria** e **lança o item do pedido digitando o ID do produto**.

### Adicionado

- **Janela de pesquisa de cliente e de transportadora no pedido**: o botão "Escolher" abre uma janela com busca por nome, documento ou código, lista com documento e cidade, e confirmação por duplo clique, Enter ou "Selecionar" (Esc cancela). No cliente, o botão "Cadastrar cliente" continua dentro da janela, inclusive sem internet, e o cliente criado já volta escolhido. A janela também pesquisa fornecedores, para as telas que forem precisar.
- **Linha de entrada de item** no topo da aba "Itens", com **ID do produto**, **Quantidade**, **Valor unitário (R$)** e **Desconto (R$)**. Digite o ID e pressione Enter: o nome, a unidade e o preço aparecem e o cursor vai para a quantidade. Se digitar um texto (nome, SKU ou código de barras), abre a janela de pesquisa de produto já com o texto, e F2 ou a lupa abrem a pesquisa vazia. "Adicionar" ou Enter no último campo lança o item com os valores digitados e deixa a linha pronta para o próximo produto.

### Alterado

- Os painéis de busca de cliente, de transportadora e de produto que abriam dentro do formulário do pedido foram trocados pelas janelas de pesquisa. As regras continuam as mesmas, como a trava de troca de empresa e cliente depois de lançar itens.

## [0.10.0] – 2026-12-02

No cadastro de cliente, agora você pode **buscar os dados pelo CNPJ, pelo CEP e na SEFAZ**, como no OpusDom web.

### Adicionado

- **Buscar pelo CNPJ**: o botão "Buscar" ao lado do CNPJ preenche razão social, nome fantasia, e-mail, telefone e endereço, e mostra a situação do CNPJ na Receita (com aviso quando não está ativa).
- **Buscar pelo CEP**: o botão "Buscar" ao lado do CEP (ou Enter no campo) preenche rua, bairro, cidade e UF.
- **Consultar a SEFAZ**: o botão ao lado da Inscrição Estadual consulta o cadastro de contribuinte na UF e preenche a IE e se é contribuinte. Quando a SEFAZ devolve mais de uma inscrição, você escolhe a certa numa lista. Ao buscar um CNPJ, o aplicativo já tenta a SEFAZ sozinho e só preenche se houver uma única inscrição.
- As consultas **nunca apagam o que você já digitou** (só preenchem o que vier com valor) e não mexem em Região, Tipo de cobrança e Plano de pagamento.
- As consultas precisam de internet: sem conexão os botões ficam desativados, e o cadastro continua funcionando digitando tudo à mão.
- Precisa do servidor OpusDom atualizado; num servidor antigo o aplicativo avisa que a consulta ainda não está disponível.

## [0.9.0] – 2026-12-02

O aplicativo agora **avisa quando existe uma versão nova e se atualiza sozinho**, sem você baixar nada no navegador.

### Adicionado

- **Aviso de nova versão** no alto da janela: "Nova versão X.Y.Z disponível", com os botões "Atualizar", "Ver novidades" e "Depois". O aplicativo confere ao abrir e a cada 6 horas, e fica em silêncio quando está sem internet.
- **Atualizar no próprio aplicativo**: o diálogo mostra as novidades da versão e o botão "Baixar e instalar". O aplicativo baixa o instalador, confere se o arquivo é o publicado (SHA-256), pede a permissão do Windows, fecha, atualiza no lugar e abre de novo. Seus pedidos e cadastros ficam como estavam.
- **Proteção do envio**: enquanto os pedidos estão sendo enviados, "Atualizar" fica desativado ("Aguarde o envio dos pedidos terminar.").
- **Tela "Sobre"**: mostra se você está na versão mais recente e tem o botão "Verificar atualizações".

### Alterado

- O instalador aceita ser aberto pelo próprio aplicativo para atualizar em silêncio e reabrir o programa.

### Observação

- Esta é a primeira versão com o aviso: quem está na 0.8.0 ou antes precisa instalar a 0.9.0 uma vez, de forma manual. As próximas chegam pelo aviso.

## [0.8.0] – 2026-12-02

Agora você pode **cadastrar um cliente novo sem sair do pedido**, mesmo sem internet.

### Adicionado

- **Botão "Cadastrar cliente"** na pesquisa de cliente do pedido. Quando a pesquisa não acha ninguém, o aplicativo oferece cadastrar o que você digitou: 11 ou 14 dígitos viram CPF ou CNPJ, o resto vira o nome.
- **Formulário com três abas**: "Identificação", "Contato e endereço" e "Configurações". Região, tipo de cobrança e plano de pagamento já vêm preenchidos com os padrões definidos em "Parâmetros Gerais" do OpusDom.
- **Funciona sem internet.** O cliente fica "Pendente" neste computador, já pode ser escolhido no pedido e é cadastrado no servidor antes do pedido ser enviado. Repetir o envio não duplica o cadastro.
- **CPF ou CNPJ que já existe**: o aplicativo avisa na hora, se o cadastro já está baixado, e oferece "Usar este cliente". Se o servidor descobrir o repetido no envio, o pedido é ligado ao cadastro que já existia, e você vê um aviso.
- **Tela "Clientes"**: mostra os clientes pendentes e recusados, com filtro "Pendentes". Você pode corrigir ou excluir um cliente que ainda não foi cadastrado (a exclusão só vale se nenhum pedido o usa).
- Um pedido cujo cliente ainda não foi cadastrado aparece como "Aguardando o cadastro do cliente" e sai sozinho quando o servidor aceita.
- O aviso ao sair da conta também conta os clientes que ainda não foram cadastrados.

### Alterado

- O botão "Cadastrar cliente" só aparece para quem tem a permissão de gerenciar clientes.

## [0.7.0] – 2026-12-02

O pedido de venda agora tem **abas**, como no OpusDom da web, e os **campos que faltavam**.

### Adicionado

- **Quatro abas no pedido**: "Cabeçalho", "Itens", "Produto" e "Observações". A lista "O que impede fechar" fica abaixo das abas e, ao clicar num ponto, o aplicativo leva você à aba e ao campo.
- **Transporte**: transportadora (escolhida entre os clientes marcados como transportadora), modalidade do frete e presença do comprador.
- **Endereço em três modos**: "Sem endereço", "Retirada em empresa" e "Entrega ao cliente".
- **Fiscal e volumes**: natureza da operação, espécie, volume, peso bruto e peso líquido, e CPF ou CNPJ do consumidor quando o cliente é consumidor final.
- **Informações complementares da NF-e** na aba "Observações".
- **Descrição do item editável**, como no OpusDom da web.
- **Prévia das parcelas** do plano de pagamento, calculada no próprio computador, mesmo sem internet. O servidor define as datas e os valores ao enviar.
- **Aba "Produto"**: busca por nome, SKU ou código de barras com o preço da tabela para a empresa e a região do pedido, e adiciona o produto ao pedido. O estoque só aparece no OpusDom pela internet.
- **Vendedor** e **Gerar NF-e: Sim** aparecem no cabeçalho, somente para leitura.

### Alterado

- **Empresa e cliente ficam travados quando o pedido já tem itens.** Para trocar, remova os itens, como no OpusDom da web.
- **Frete e desconto do pedido** passaram para o cabeçalho.
- O aplicativo baixa de novo os clientes e os planos de pagamento na próxima sincronização, para trazer os campos novos. Seus pedidos e os cadastros já baixados continuam no lugar.

## [0.6.0] – 2026-12-01

O OpusDom Desktop agora tem **instalador** e **ícone próprio**.

### Adicionado

- **Instalador do Windows**: instala o aplicativo em Arquivos de Programas, com atalho no Menu Iniciar e na Área de Trabalho (este você pode desmarcar) e entrada em "Aplicativos" do Windows.
- **Atualização sobre a versão anterior**: ao instalar uma versão nova, o instalador fecha o aplicativo e troca a versão sem pedir que você desinstale antes.
- **Desinstalação que preserva os seus dados**: os pedidos e os cadastros guardados neste computador não são apagados. Para apagá-los, saia da conta no aplicativo antes de desinstalar.
- **Ícone do OpusDom Desktop** na janela, na barra de tarefas e nos atalhos.

### Corrigido

- **Sair da conta ficou mais seguro**: o aplicativo apaga os dados deste computador de uma vez só, sem deixar o banco incompleto por um instante. Antes, uma tela que relia os dados nessa fração de segundo podia encontrar o banco sem tabelas e mostrar erro.

## [0.5.0] – 2026-11-30

Agora o aplicativo **acompanha o andamento dos pedidos enviados**. Um pedido que ficou bloqueado por crédito ou pendente por falta de saldo é consultado de tempos em tempos, e você vê na lista quando ele é liberado, concluído ou cancelado, mesmo depois de ficar um tempo sem internet.

### Adicionado

- **Acompanhamento automático**: o aplicativo consulta o OpusDom logo depois de enviar um pedido, ao abrir, quando a internet volta e a cada 10 minutos. Só são acompanhados os pedidos enviados nos últimos 60 dias que ainda não terminaram, até 100 por vez. Pedido **Concluído** ou **Cancelado** deixa de ser consultado.
- **Mudança de status na lista**: a situação do pedido enviado sempre mostra o status mais recente, e um **ponto de destaque** marca o pedido cujo status mudou e que você ainda não abriu. Abrir o pedido tira o ponto.
- **Faixa de aviso**: quando algum pedido muda, uma faixa discreta diz o que aconteceu (**O pedido 4 foi liberado e está Montado.**) ou resume (**3 pedidos mudaram de status**). Dá para fechá-la.
- **Aguardando liberação**: novo filtro da lista com os pedidos enviados **Bloqueados** ou **Pendentes**, e o alto da tela passa a mostrar **N aguardando liberação** quando houver algum. O contador **N pedidos na fila** continua como antes.
- **Detalhe do pedido enviado**: mostra **Mudou de Bloqueado para Montado em 30/11/2026 14:10**, **Atualizado há 5 min** e o botão **Atualizar status**, que consulta o OpusDom na hora. Sem conexão, com a sessão vencida ou sem permissão, o botão fica desabilitado e a tela explica o motivo.
- **Não encontrado no servidor**: se o OpusDom deixar de mostrar um pedido, ele aparece assim na lista e no detalhe e deixa de ser consultado. Nada é apagado deste computador.
- **Cancelar**: o detalhe lembra que, para cancelar um pedido, é preciso usar o OpusDom na web.

### Alterado

- Se a sua conta não tiver permissão para consultar o andamento dos pedidos, o aplicativo mostra o último status que conhece e uma faixa avisando (**Peça a permissão de ver Pedidos de venda ao administrador.**), uma vez por sessão, sem mensagem de erro e sem insistir a cada ciclo.

## [0.4.0] – 2026-11-30

Agora o pedido fechado **sai sozinho para o OpusDom**. Com internet, ele é enviado assim que você fecha; sem internet, espera na fila e segue quando a conexão volta, sem você precisar fazer nada e sem nunca duplicar o pedido.

### Adicionado

- **Envio automático**: o pedido fechado entra na **fila de envio** e é enviado ao OpusDom ao fechar, quando a conexão volta, depois de entrar, ao abrir o aplicativo e em novas tentativas programadas. Os pedidos saem do mais antigo para o mais novo. Se o servidor estiver com problema, o aplicativo tenta de novo depois de 30 segundos, 1, 2, 5 e 10 minutos, e segue a cada 10 minutos.
- **Fila no alto da tela**: **N pedidos na fila**, e durante o envio **Enviando pedido 2 de 3**. O botão **Enviar agora** manda tudo na hora, sem esperar a próxima tentativa. Quando não dá para enviar, o botão fica desabilitado e a tela explica o motivo: sem conexão, sessão vencida ou falta de permissão.
- **Situação de cada pedido na lista**: **Na fila** (com **Nova tentativa em 30 s**, **Aguardando conexão** ou **Aguardando sessão**), **Enviando**, **Enviado** (com o resultado do servidor: **Montado**, **Pendente por falta de saldo**, **Bloqueado** com o motivo, ou **Orçamento**) e **Recusado**. O filtro da lista ganhou **Na fila**, **Enviando**, **Enviado** e **Recusado**.
- **Pedido enviado**: abre somente leitura, com o resultado do servidor (**Pedido aceito.**, **Aceito, aguardando estoque.**, **Aceito, mas bloqueado: motivo. A área de crédito precisa liberar.** ou **Registrado como orçamento.**), o número do pedido no OpusDom e a data do envio.
- **Pedido recusado**: mostra o motivo em português, o campo com problema e, quando o preço ficou abaixo do mínimo, o **mínimo**, o preço de tabela e o preço que você informou. **Corrigir** volta o pedido a rascunho para você ajustar e fechar de novo (ele continua sendo o mesmo pedido, sem duplicar), e **Excluir** o apaga deste computador.
- **Sair com pedidos na fila**: o aplicativo pergunta **Enviar agora e sair** ou **Sair mesmo assim**. Se o envio não terminar, você volta à pergunta, com o motivo.
- **Avisos do envio**: pedido recusado, servidor com problema ou pedindo para esperar aparecem numa faixa no alto da tela.

### Alterado

- **Fechar** o pedido agora o coloca na fila de envio; o aviso do pedido fechado passou a ser **Na fila de envio**, e a opção **Reabrir** continua valendo enquanto ele não foi enviado.
- **Excluir** passa a valer também para pedidos fechados que ainda não saíram e para os recusados.
- **Sair** conta como pedidos não enviados os rascunhos, os fechados na fila e os recusados.

### Corrigido

- Se a resposta do servidor se perder no caminho (queda da internet no meio do envio), o pedido não é duplicado: o aplicativo reenvia com a mesma identificação e o servidor devolve o pedido já criado.
- Um pedido que ficou "Enviando" quando o aplicativo foi fechado volta para a fila ao abrir de novo.

## [0.3.0] – 2026-11-30

Agora você **monta pedidos de venda sem internet**. Escolha o cliente, inclua os itens com o preço da tabela, confira o total estimado e feche o pedido, que fica pronto para enviar. O envio chega na próxima versão.

### Adicionado

- **Pedidos**: nova seção na navegação lateral (é a primeira e a que abre ao entrar). A lista mostra o número do pedido, o cliente, a empresa, o total estimado, a situação e a data, com busca por cliente ou número e filtro por **Rascunho** ou **Fechado**. Antes da primeira carga dos cadastros, o botão **Novo pedido** fica desabilitado e a tela explica o motivo.
- **Montar o pedido**: ao escolher o cliente, a região, o tipo de cobrança, o plano de pagamento e o endereço de entrega já vêm preenchidos com os padrões dele. Há também empresa, data prevista, observação e a opção **Orçamento**. Com uma só empresa, ela já vem escolhida.
- **Itens**: busca de produto por nome, SKU ou código de barras. O preço entra pela tabela da empresa e da região, com o **Mínimo** ao lado, e a quantidade, o preço e o desconto do item podem ser ajustados. Você digita no jeito brasileiro (`1.234,56`).
- **Total estimado** na hora: subtotal, frete, desconto do pedido e total. É uma estimativa sem impostos: o valor final é calculado pelo servidor ao enviar.
- **O que falta para fechar**: uma lista no rodapé aponta cada problema (cliente não escolhido, produto sem preço cadastrado, preço abaixo do mínimo, plano que não pertence ao tipo de cobrança etc.). Clicar em um deles leva ao campo. Um valor digitado que não é número nunca é trocado por zero em silêncio: ele fica destacado e impede o fechamento.
- **Salvamento automático**: o rascunho é salvo sozinho a cada alteração, ao trocar de seção e ao fechar o aplicativo, com o aviso **Salvo agora**. Um pedido que nunca foi preenchido não fica na lista.
- **Fechar, reabrir e excluir**: o pedido fechado fica somente leitura com o aviso **Pronto para enviar**, e pode ser reaberto para editar enquanto não foi enviado. **Excluir** pede confirmação.
- Funciona sem internet e com a sessão vencida.

### Alterado

- **Sair** avisa quando há pedidos que ainda não foram enviados, dizendo quantos serão apagados deste computador.
- A tela inicial agora abre em **Pedidos**.

## [0.2.0] – 2026-11-30

O OpusDom Desktop agora baixa os cadastros de que o pedido de venda precisa e deixa você consultar **clientes** e **produtos** sem internet. O editor de pedido chega nas próximas versões.

### Adicionado

- **Cadastros baixados para uso sem internet**: empresas, regiões, tipos de cobrança, planos de pagamento, clientes, produtos e tabela de preços. A primeira carga acontece logo depois de entrar (ou ao abrir o aplicativo com a sessão em dia) e mostra o andamento, por exemplo **Sincronizando clientes 1.200 de 5.000**.
- **Atualização automática**: o aplicativo traz só o que mudou, quando a conexão volta e a cada 10 minutos enquanto está conectado. O botão **Sincronizar agora**, no alto da tela, faz isso na hora.
- **Estado dos dados** no alto da tela: **Dados atualizados há 5 min**, **Sem sincronizar** ou, sem internet, **Sem conexão, dados de 14:32**.
- **Conferência dos cadastros**: se algo foi excluído ou deixou de estar disponível para você no OpusDom, o aplicativo percebe e corrige a cópia deste computador. Se ainda assim os números não baterem com os do servidor, aparece um aviso e a conferência é tentada de novo na próxima atualização.
- **Clientes**: busca por nome, nome fantasia, CPF/CNPJ (inteiro ou só um pedaço) ou código, sem diferenciar maiúsculas nem acentos. A lista mostra nome, fantasia, documento e cidade, e o detalhe traz os endereços, a região, o tipo de cobrança e o plano de pagamento padrão. Funciona com milhares de clientes.
- **Produtos**: busca por nome, SKU ou código de barras (EAN). O detalhe mostra a tabela de preços por empresa e região (preço final, preço mínimo e desconto máximo), com seletores de empresa e de região. O preço já considera o acréscimo ou desconto da região, igual ao servidor.
- **Navegação lateral** com **Clientes** e **Produtos**.
- Antes da primeira carga, as telas explicam o que está acontecendo: **Baixando cadastros pela primeira vez...** com a barra de progresso, ou **Conecte-se à internet para baixar os cadastros pela primeira vez.** sem conexão.
- Cadastros inativos continuam guardados (pedidos antigos podem apontar para eles), mas não aparecem nas buscas.
- Quem não tem a permissão para montar pedidos de venda vê o aviso **Sua conta não tem permissão para montar pedidos de venda.** e nada é baixado.

### Alterado

- A tela inicial deixou de mostrar o texto de que o módulo Pedido de venda chega nas próximas versões, porque agora ela mostra os cadastros.
- Com a sessão vencida, a atualização dos cadastros fica em pausa até você entrar de novo, e nada do que já foi baixado é apagado.
- **Sair** também apaga os cadastros baixados.

## [0.1.0] – 2026-11-30

Primeira versão do OpusDom Desktop para Windows. Ela abre, entra na sua conta do OpusDom e guarda a sessão com segurança. O módulo **Pedido de venda** chega nas próximas versões.

### Adicionado

- **Entrar no OpusDom** com o código da empresa, o e-mail e a senha. Quem usa verificação em duas etapas digita o código do aplicativo de verificação (ou um código de recuperação) numa segunda etapa. O botão **Entrar** fica desabilitado enquanto o envio está em andamento, e a tecla **Enter** também envia.
- **Servidor**: o link na tela de login permite trocar o endereço do servidor, com validação e mensagem clara quando o endereço não serve. O padrão é `https://opusdom.app`.
- **Tela inicial** com o nome da empresa e do usuário, o indicador de conexão (**Conectado** ou **Sem conexão**) e o botão **Sair**.
- **Funciona sem internet**: depois da primeira entrada, o aplicativo abre direto na tela inicial mesmo sem conexão, com o aviso **Trabalhando sem conexão**. Quando a internet volta, o indicador volta a **Conectado** sozinho.
- **Sessão vencida**: se o servidor avisar que a sessão venceu, aparece a faixa **Sua sessão venceu. Entre de novo para sincronizar.** com o botão **Entrar**, e nada do que está neste computador é apagado.
- **Uma conta por computador**: se este computador já guarda a conta de uma pessoa, entrar com outra conta é recusado com o aviso para usar **Sair** antes. Assim os dados de quem usava antes nunca são enviados em nome de outra pessoa.
- **Sair** pede confirmação e, ao confirmar, apaga os dados deste computador e encerra a sessão no servidor (mesmo que a internet esteja fora).
- **Sobre** no rodapé, com o nome, a versão e a editora.
- **Segurança**: a chave de acesso fica guardada no cofre do Windows e nunca em arquivo comum.
