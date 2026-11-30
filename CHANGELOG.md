# Changelog

Todas as mudanças do OpusDom Desktop ficam neste arquivo, escritas para quem usa o aplicativo.
O formato segue o [Keep a Changelog](https://keepachangelog.com/pt-BR/1.0.0/) e as versões seguem o [SemVer](https://semver.org/lang/pt-BR/).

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
