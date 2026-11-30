# Changelog

Todas as mudanças do OpusDom Desktop ficam neste arquivo, escritas para quem usa o aplicativo.
O formato segue o [Keep a Changelog](https://keepachangelog.com/pt-BR/1.0.0/) e as versões seguem o [SemVer](https://semver.org/lang/pt-BR/).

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
