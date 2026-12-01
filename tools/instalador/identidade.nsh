; Identidade do instalador do OpusDom Desktop (A5, spec docs/specs/2026-12-01-a5-instalador-design.md).
;
; Identidade PROPRIA e DISJUNTA de qualquer outro produto instalado na mesma maquina (os demais aplicativos OpusDom): nome,
; pasta, GUID, chaves do registro, atalhos e desinstalador sao so do OpusDom Desktop. Mudar o GUID ou a chave depois de publicado quebra a
; atualizacao no lugar das instalacoes ja feitas.
;
; Como o GUID e calculado (um teste recalcula de forma independente):
;   guid = UUID v5 do APP_ID no namespace 50e065bc-3134-11e6-9bab-38c9862bdaf3  (minusculo, sem chaves)
;   CHAVE_DESINSTALACAO = Software\Microsoft\Windows\CurrentVersion\Uninstall\<guid>
;   CHAVE_INSTALACAO    = Software\<guid>   (InstallLocation, ShortcutName)
;
; Este arquivo tambem e lido como UTF-8 com BOM (o NSIS em modo Unicode so assim entende os acentos das mensagens, qualquer que seja a pagina
; de codigo do Windows de quem compila).

!define APP_ID "br.com.opusdom.desktop"
!define APP_GUID "e535dd0a-41ef-5d66-a3fd-da0e52e15086"

!define PRODUTO_NOME "OpusDom Desktop"
!define PRODUTO_PASTA "OpusDom Desktop"
!define PRODUTO_EDITORA "OpusDom"
!define PRODUTO_DESCRICAO "OpusDom Desktop: pedidos de venda que funcionam sem internet"
!define NOME_ATALHO "OpusDom Desktop"

; O executavel do programa (o AssemblyName do projeto Opusdom.Desktop.App) e o icone copiado para a pasta de instalacao.
!define EXE_PRINCIPAL "OpusDomDesktop.exe"
!define ARQUIVO_ICONE "icone.ico"

!define DESINSTALADOR_NOME "Desinstalar OpusDom Desktop.exe"

!define CHAVE_INSTALACAO "Software\${APP_GUID}"
!define CHAVE_DESINSTALACAO "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP_GUID}"

; A pasta de dados do usuario (o banco local dos pedidos e cadastros e o cofre da sessao), que este instalador NUNCA toca. E a PastasDoApp.NomeDaPasta
; do Core, dentro de %LOCALAPPDATA% (um teste confere os dois). So aparece em mensagem.
!define PASTA_DE_DADOS "OpusDomDesktop"

; Mensagens para o usuario (pt-BR). Nada de travessao.
!define MSG_REQUER_WINDOWS "O OpusDom Desktop precisa do Windows 10 ou 11, de 64 bits."
!define MSG_JA_EM_EXECUCAO "O instalador do OpusDom Desktop já está aberto. Termine a instalação que está em andamento."
!define MSG_FECHAR "O OpusDom Desktop está aberto e precisa ser fechado para continuar.$\r$\n$\r$\nOs pedidos já ficam guardados neste computador, mas termine o que estiver fazendo. Clique em OK para fechar o programa. Clique em Cancelar para sair sem alterar nada."
!define MSG_NAO_FECHOU "Não foi possível fechar o OpusDom Desktop.$\r$\n$\r$\nFeche o programa manualmente (veja também o gerenciador de tarefas do Windows) e clique em Tentar novamente. Nada foi alterado até agora."
!define MSG_REMOCAO_FALHOU "Não foi possível remover a versão anterior do OpusDom Desktop (código $codigoRemocao).$\r$\n$\r$\nSeus pedidos e cadastros NÃO foram apagados nem alterados.$\r$\n$\r$\nFeche o OpusDom Desktop, reinicie o computador se for preciso e clique em Tentar novamente. Se o problema continuar, chame o suporte."
!define MSG_DESINSTALADOR_NAO_EXECUTA "Não foi possível executar o desinstalador da versão anterior do OpusDom Desktop:$\r$\n$desinstaladorAnterior$\r$\n$\r$\nSeus pedidos e cadastros NÃO foram apagados nem alterados. Chame o suporte."
!define MSG_PASTA_INVALIDA "A pasta escolhida ($INSTDIR) fica dentro dos dados do Windows (AppData).$\r$\n$\r$\nEscolha outra pasta, como a sugerida dentro de Arquivos de Programas, para o programa não se misturar com os seus dados."
!define MSG_REMOVIDO "O OpusDom Desktop foi removido deste computador.$\r$\n$\r$\nSeus pedidos e cadastros NÃO foram apagados. Ficam na pasta de dados do seu usuário do Windows: %LOCALAPPDATA%\${PASTA_DE_DADOS}. Para apagá-los, saia da conta no aplicativo antes de desinstalar."
!define TEXTO_ABRIR_O_APP "Abrir o OpusDom Desktop agora"
!define TEXTO_ATALHO_DA_AREA_DE_TRABALHO "Atalho na Área de Trabalho"
!define DESCRICAO_PROGRAMA "O OpusDom Desktop e o atalho do Menu Iniciar."
!define DESCRICAO_ATALHO_DA_AREA_DE_TRABALHO "Cria um atalho do OpusDom Desktop na Área de Trabalho. Desmarque se preferir abrir o programa pelo Menu Iniciar."
