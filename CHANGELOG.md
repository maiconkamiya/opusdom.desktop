# Changelog

Todas as mudanças do OpusDom Desktop ficam neste arquivo, escritas para quem usa o aplicativo.
O formato segue o [Keep a Changelog](https://keepachangelog.com/pt-BR/1.0.0/) e as versões seguem o [SemVer](https://semver.org/lang/pt-BR/).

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
