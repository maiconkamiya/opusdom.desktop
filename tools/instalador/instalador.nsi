; Instalador do OpusDom Desktop para Windows, A5 (spec docs/specs/2026-12-01-a5-instalador-design.md).
;
; Compilado por `node tools/empacotar.mjs` (makensis, que passa as definicoes -D abaixo). Nao rode o makensis a mao sem elas.
; A identidade (nome, pasta, GUID, chaves, atalhos) e propria do OpusDom Desktop (ver identidade.nsh).
;
; O QUE FAZ
;   1. Instala por maquina em "Arquivos de Programas\OpusDom Desktop" (escolha de pasta permitida na primeira instalacao), com o atalho
;      "OpusDom Desktop" no Menu Iniciar, o desinstalador "Desinstalar OpusDom Desktop.exe" e a entrada em "Aplicativos" (versao, editora OpusDom,
;      icone e tamanho).
;   2. Um segundo componente, MARCADO por padrao e desmarcavel, cria o atalho "OpusDom Desktop" na Area de Trabalho. Numa atualizacao, quem tinha
;      desmarcado continua desmarcado.
;   3. ATUALIZA NO LUGAR: se este mesmo instalador ja instalou uma versao anterior, acha a instalacao pela chave de desinstalacao (HKLM, 64 bits),
;      fecha o programa, roda o desinstalador antigo em silencio, confere o codigo de saida, instala na MESMA pasta e regrava atalhos e chaves.
;      Falhou a remocao: para com mensagem clara, sem ter tocado nos dados.
;   4. NUNCA mexe nos dados do usuario (%LOCALAPPDATA%\OpusDomDesktop: o banco local com os pedidos e cadastros e o cofre da sessao): nenhuma
;      instrucao deste instalador nem do desinstalador apaga, move ou grava fora da pasta do programa, dos atalhos e das chaves do registro. Sair da
;      conta, dentro do aplicativo, e o jeito de apagar esses dados.
;
;   5. Aceita "/S /REABRIR" (usado pelo proprio aplicativo ao se atualizar): ao fim, com sucesso, abre o programa sem privilegio de administrador.
;
; Exige Windows 10 ou 11 de 64 bits. Sem assinatura Authenticode ate o dono providenciar o certificado: o SmartScreen avisara.

Unicode true
RequestExecutionLevel admin
ManifestSupportedOS all
; -DSEM_COMPRESSAO existe so para os testes lerem as strings do instalador (cabecalho legivel); o produto sai sempre comprimido.
!ifdef SEM_COMPRESSAO
  SetCompress off
!else
  SetCompressor /SOLID lzma
!endif

!ifndef VERSAO
  !error "Falta -DVERSAO=<versao semver, ex. 0.6.0>. Use tools/empacotar.mjs."
!endif
!ifndef VERSAO_NUMERICA
  !error "Falta -DVERSAO_NUMERICA=<a.b.c.d, ex. 0.6.0.0>. Use tools/empacotar.mjs."
!endif
!ifndef ID_BUILD
  !error "Falta -DID_BUILD=<commit curto>. Use tools/empacotar.mjs."
!endif
!ifndef PASTA_PUBLICADA
  !error "Falta -DPASTA_PUBLICADA=<pasta do dotnet publish>. Use tools/empacotar.mjs."
!endif
!ifndef ARQUIVO_SAIDA
  !error "Falta -DARQUIVO_SAIDA=<caminho do instalador>. Use tools/empacotar.mjs."
!endif
!ifndef TAMANHO_KB
  !error "Falta -DTAMANHO_KB=<tamanho da pasta publicada em KiB>. Use tools/empacotar.mjs."
!endif
!ifndef ICONE
  !error "Falta -DICONE=<caminho do icone.ico, src/Opusdom.Desktop.App/Recursos/icone.ico>. Use tools/empacotar.mjs."
!endif

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"
!include "WinVer.nsh"
!include "FileFunc.nsh"
!include "Sections.nsh"
!insertmacro GetParent
!insertmacro GetParameters
!insertmacro GetOptions

!include "identidade.nsh"

; Variaveis globais usadas como parametros e resultados das funcoes (instalador e desinstalador).
Var ret
Var textoA
Var textoB
Var pastaParaFechar
Var pastaTeste
Var tentativas
Var tmpA
Var tmpB
Var tmpC
Var tmpD
Var tmpE
Var tmpF

; Instalador: o que ja existe instalado.
Var comandoAnterior
Var pastaAnterior
Var desinstaladorAnterior
Var copiaDesinstalador
Var codigoRemocao

!include "processos.nsh"
!insertmacro DEFINIR_FUNCOES_COMUNS ""
!insertmacro DEFINIR_FUNCOES_COMUNS "un."

Name "${PRODUTO_NOME}"
BrandingText "${PRODUTO_NOME} ${VERSAO} (${ID_BUILD})"
OutFile "${ARQUIVO_SAIDA}"
InstallDir "$PROGRAMFILES64\${PRODUTO_PASTA}"
ShowInstDetails show
ShowUnInstDetails show

!define MUI_ICON "${ICONE}"
!define MUI_UNICON "${ICONE}"
!define MUI_ABORTWARNING

; Os componentes: o programa (obrigatorio) e o atalho da Area de Trabalho (marcado, desmarcavel).
!insertmacro MUI_PAGE_COMPONENTS
; Atualizacao: a pasta ja esta decidida (a da instalacao anterior), a pagina de pasta nao aparece.
!define MUI_PAGE_CUSTOMFUNCTION_PRE PularPastaNaAtualizacao
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE AjustarPastaEscolhida
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "${TEXTO_ABRIR_O_APP}"
!define MUI_FINISHPAGE_RUN_FUNCTION AbrirPrograma
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "PortugueseBR"

VIProductVersion "${VERSAO_NUMERICA}"
VIAddVersionKey /LANG=${LANG_PORTUGUESEBR} "ProductName" "${PRODUTO_NOME}"
VIAddVersionKey /LANG=${LANG_PORTUGUESEBR} "FileDescription" "Instalador do ${PRODUTO_NOME}"
VIAddVersionKey /LANG=${LANG_PORTUGUESEBR} "CompanyName" "${PRODUTO_EDITORA}"
VIAddVersionKey /LANG=${LANG_PORTUGUESEBR} "LegalCopyright" "${PRODUTO_EDITORA}"
VIAddVersionKey /LANG=${LANG_PORTUGUESEBR} "OriginalFilename" "opusdom-desktop-${VERSAO}-${ID_BUILD}-instalador.exe"
VIAddVersionKey /LANG=${LANG_PORTUGUESEBR} "FileVersion" "${VERSAO}"
VIAddVersionKey /LANG=${LANG_PORTUGUESEBR} "ProductVersion" "${VERSAO}+${ID_BUILD}"

Section "${PRODUTO_NOME}" SecInstalar
  SectionIn RO
  SetShellVarContext all
  SetRegView 64
  SetOverwrite on

  Call AjustarPastaEscolhida
  StrCpy $pastaTeste "$INSTDIR"
  Call PastaDeInstalacaoSegura
  ${If} $ret != "1"
    MessageBox MB_OK|MB_ICONSTOP "${MSG_PASTA_INVALIDA}" /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}

  Call RemoverInstalacaoAnterior

  ; Programa aberto a partir da pasta de destino (instalacao sem registro, copia manual): fecha tambem.
  ${If} ${FileExists} "$INSTDIR\${EXE_PRINCIPAL}"
    StrCpy $pastaParaFechar "$INSTDIR"
    Call FecharPrograma
  ${EndIf}

  SetOutPath "$INSTDIR"
  File /r "${PASTA_PUBLICADA}\*.*"
  File "/oname=${ARQUIVO_ICONE}" "${ICONE}"
  WriteUninstaller "$INSTDIR\${DESINSTALADOR_NOME}"

  ; Chaves do registro (ver identidade.nsh), no registro de 64 bits.
  WriteRegStr HKLM "${CHAVE_INSTALACAO}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${CHAVE_INSTALACAO}" "ShortcutName" "${NOME_ATALHO}"
  WriteRegStr HKLM "${CHAVE_DESINSTALACAO}" "DisplayName" "${PRODUTO_NOME}"
  WriteRegStr HKLM "${CHAVE_DESINSTALACAO}" "DisplayVersion" "${VERSAO}"
  WriteRegStr HKLM "${CHAVE_DESINSTALACAO}" "Publisher" "${PRODUTO_EDITORA}"
  WriteRegStr HKLM "${CHAVE_DESINSTALACAO}" "Comments" "${PRODUTO_DESCRICAO}"
  WriteRegStr HKLM "${CHAVE_DESINSTALACAO}" "DisplayIcon" "$INSTDIR\${ARQUIVO_ICONE}"
  WriteRegStr HKLM "${CHAVE_DESINSTALACAO}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${CHAVE_DESINSTALACAO}" "UninstallString" '"$INSTDIR\${DESINSTALADOR_NOME}" /allusers'
  WriteRegStr HKLM "${CHAVE_DESINSTALACAO}" "QuietUninstallString" '"$INSTDIR\${DESINSTALADOR_NOME}" /allusers /S'
  WriteRegDWORD HKLM "${CHAVE_DESINSTALACAO}" "NoModify" 1
  WriteRegDWORD HKLM "${CHAVE_DESINSTALACAO}" "NoRepair" 1
  WriteRegDWORD HKLM "${CHAVE_DESINSTALACAO}" "EstimatedSize" ${TAMANHO_KB}

  ; Atalho do Menu Iniciar (de todos os usuarios) e aviso ao shell dos atalhos novos.
  SetOutPath "$INSTDIR"
  CreateShortCut "$SMPROGRAMS\${NOME_ATALHO}.lnk" "$INSTDIR\${EXE_PRINCIPAL}" "" "$INSTDIR\${ARQUIVO_ICONE}" 0 SW_SHOWNORMAL "" "${PRODUTO_DESCRICAO}"
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
SectionEnd

; O atalho da Area de Trabalho (de todos os usuarios). So roda se a caixa estiver marcada (padrao marcada).
Section "${TEXTO_ATALHO_DA_AREA_DE_TRABALHO}" SecAtalhoDaAreaDeTrabalho
  SetShellVarContext all
  SetOutPath "$INSTDIR"
  CreateShortCut "$DESKTOP\${NOME_ATALHO}.lnk" "$INSTDIR\${EXE_PRINCIPAL}" "" "$INSTDIR\${ARQUIVO_ICONE}" 0 SW_SHOWNORMAL "" "${PRODUTO_DESCRICAO}"
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecInstalar} "${DESCRICAO_PROGRAMA}"
  !insertmacro MUI_DESCRIPTION_TEXT ${SecAtalhoDaAreaDeTrabalho} "${DESCRICAO_ATALHO_DA_AREA_DE_TRABALHO}"
!insertmacro MUI_FUNCTION_DESCRIPTION_END

Function .onInit
  ${IfNot} ${RunningX64}
  ${OrIfNot} ${AtLeastWin10}
    MessageBox MB_OK|MB_ICONSTOP "${MSG_REQUER_WINDOWS}" /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}

  System::Call 'kernel32::CreateMutex(p 0, i 1, t "${APP_GUID}-instalador") p .r1 ?e'
  Pop $0
  ${If} $0 == 183
    MessageBox MB_OK|MB_ICONEXCLAMATION "${MSG_JA_EM_EXECUCAO}" /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}

  SetRegView 64
  SectionSetSize ${SecInstalar} ${TAMANHO_KB}
  Call DetectarInstalacaoAnterior

  ; Atualizacao: instala na MESMA pasta da instalacao anterior (a menos que /D= tenha mandado outra).
  ${If} $pastaAnterior != ""
  ${AndIf} $INSTDIR == "$PROGRAMFILES64\${PRODUTO_PASTA}"
    StrCpy $INSTDIR $pastaAnterior
  ${EndIf}

  ; Atualizacao: quem tinha desmarcado o atalho da Area de Trabalho continua desmarcado (a primeira instalacao parte do padrao, marcado).
  ${If} $comandoAnterior != ""
    SetShellVarContext all
    ${IfNot} ${FileExists} "$DESKTOP\${NOME_ATALHO}.lnk"
      !insertmacro UnselectSection ${SecAtalhoDaAreaDeTrabalho}
    ${EndIf}
  ${EndIf}
FunctionEnd

; Le, no registro de 64 bits (HKLM), o que este instalador deixou numa instalacao anterior: o comando de desinstalacao e a pasta.
Function DetectarInstalacaoAnterior
  StrCpy $comandoAnterior ""
  StrCpy $pastaAnterior ""

  ReadRegStr $comandoAnterior HKLM "${CHAVE_DESINSTALACAO}" "UninstallString"
  ReadRegStr $pastaAnterior HKLM "${CHAVE_INSTALACAO}" "InstallLocation"
  ${If} $pastaAnterior == ""
  ${AndIf} $comandoAnterior != ""
    Call ExtrairExecutavelDoComando
    ${GetParent} $ret $pastaAnterior
  ${EndIf}

  ; Pasta anterior dentro do AppData nao e adotada como destino (protege os dados); a instalacao cai na pasta padrao.
  ${If} $pastaAnterior != ""
    StrCpy $pastaTeste $pastaAnterior
    Call PastaDeInstalacaoSegura
    ${If} $ret != "1"
      StrCpy $pastaAnterior ""
    ${EndIf}
  ${EndIf}
FunctionEnd

; O comando de desinstalacao ("C:\...\Desinstalar OpusDom Desktop.exe" /allusers) e so o caminho do executavel.  Entrada: $comandoAnterior.  Saida: $ret.
Function ExtrairExecutavelDoComando
  StrCpy $ret $comandoAnterior
  StrCpy $tmpA $comandoAnterior 1
  ${If} $tmpA == '"'
    StrCpy $tmpB 1
    ${Do}
      StrCpy $tmpC $comandoAnterior 1 $tmpB
      ${If} $tmpC == ""
      ${OrIf} $tmpC == '"'
        ${Break}
      ${EndIf}
      IntOp $tmpB $tmpB + 1
    ${Loop}
    IntOp $tmpB $tmpB - 1
    StrCpy $ret $comandoAnterior $tmpB 1
  ${EndIf}
FunctionEnd

Function PularPastaNaAtualizacao
  ${If} $pastaAnterior != ""
    Abort
  ${EndIf}
FunctionEnd

; A pasta escolhida termina em "\OpusDom Desktop": senao o desinstalador, que apaga a pasta do programa, poderia apagar uma pasta com outras coisas.
; Instalacao anterior em pasta com outro nome (escolhida na primeira instalacao) e mantida como esta.
Function AjustarPastaEscolhida
  ${If} $pastaAnterior != ""
  ${AndIf} $INSTDIR == $pastaAnterior
    Return
  ${EndIf}
  StrLen $tmpA "\${PRODUTO_PASTA}"
  StrCpy $tmpB $INSTDIR "" -$tmpA
  ${If} $tmpB != "\${PRODUTO_PASTA}"
    StrCpy $INSTDIR "$INSTDIR\${PRODUTO_PASTA}"
  ${EndIf}
FunctionEnd

; Remove, em silencio e SEM tocar nos dados, o que o instalador anterior deixou.
; Copia o desinstalador para fora da pasta, roda com /S e `_?=<pasta>` (o NSIS espera de verdade o fim) e confere o codigo de saida.
Function RemoverInstalacaoAnterior
  ${If} $comandoAnterior == ""
    Return
  ${EndIf}
  Call ExtrairExecutavelDoComando
  StrCpy $desinstaladorAnterior $ret
  ${If} $desinstaladorAnterior == ""
    Return
  ${EndIf}
  ${If} $pastaAnterior == ""
    ${GetParent} $desinstaladorAnterior $pastaAnterior
  ${EndIf}

  ${IfNot} ${FileExists} "$desinstaladorAnterior"
    DetailPrint "O desinstalador anterior não está mais em $desinstaladorAnterior; seguindo com a instalação."
    Return
  ${EndIf}

  DetailPrint "Removendo a versão anterior do ${PRODUTO_NOME} (seus pedidos e cadastros ficam como estão)."
  StrCpy $pastaParaFechar $pastaAnterior
  Call FecharPrograma

  InitPluginsDir
  StrCpy $copiaDesinstalador "$PLUGINSDIR\desinstalador-anterior.exe"
  ClearErrors
  CopyFiles /SILENT "$desinstaladorAnterior" "$copiaDesinstalador"
  ${If} ${Errors}
    StrCpy $copiaDesinstalador $desinstaladorAnterior
  ${EndIf}

  StrCpy $tentativas 0
  tentar_remocao:
    IntOp $tentativas $tentativas + 1
    ClearErrors
    ExecWait '"$copiaDesinstalador" /S _?=$pastaAnterior' $codigoRemocao
    ${If} ${Errors}
      ClearErrors
      ExecWait '"$desinstaladorAnterior" /S _?=$pastaAnterior' $codigoRemocao
      ${If} ${Errors}
        MessageBox MB_OK|MB_ICONSTOP "${MSG_DESINSTALADOR_NAO_EXECUTA}" /SD IDOK
        SetErrorLevel 2
        Abort
      ${EndIf}
    ${EndIf}
    ${If} $codigoRemocao == 0
      Return
    ${EndIf}
    ${If} $tentativas < 5
      Sleep 1500
      Goto tentar_remocao
    ${EndIf}
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "${MSG_REMOCAO_FALHOU}" /SD IDCANCEL IDRETRY zerar_tentativas
    SetErrorLevel 2
    Abort
    zerar_tentativas:
    StrCpy $tentativas 0
    Goto tentar_remocao
FunctionEnd

; Abre o programa como o usuario comum (o instalador roda elevado; o explorer.exe lanca sem elevacao).
Function AbrirPrograma
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\${EXE_PRINCIPAL}"'
FunctionEnd

; Atualizacao feita pelo proprio aplicativo (A8): o app abre este instalador elevado com "/S /REABRIR". Ao terminar com sucesso, abre o programa
; de novo SEM privilegio de administrador (o explorer.exe lanca sem elevacao). Sem /REABRIR (instalacao normal), nada muda aqui.
Function .onInstSuccess
  ClearErrors
  ${GetParameters} $tmpA
  ${GetOptions} $tmpA "/REABRIR" $tmpB
  ${IfNot} ${Errors}
    Exec '"$WINDIR\explorer.exe" "$INSTDIR\${EXE_PRINCIPAL}"'
  ${EndIf}
FunctionEnd

; ----------------------------------------------------------------------------------------------------------------------------------
; Desinstalacao: remove o programa, os atalhos e as chaves. Os dados do usuario NAO sao tocados.

Function un.onInit
  SetRegView 64
  SetShellVarContext all
FunctionEnd

Section "Uninstall"
  SetShellVarContext all
  SetRegView 64

  StrCpy $pastaParaFechar "$INSTDIR"
  Call un.FecharPrograma

  ; So apaga a pasta se ela e mesmo a do programa (o executavel esta la) e nao e uma pasta de dados do Windows.
  StrCpy $pastaTeste "$INSTDIR"
  Call un.PastaDeInstalacaoSegura
  SetOutPath "$TEMP"
  ${If} $ret == "1"
  ${AndIf} ${FileExists} "$INSTDIR\${EXE_PRINCIPAL}"
    RMDir /r "$INSTDIR"
  ${Else}
    DetailPrint "A pasta $INSTDIR não parece ser a do programa; ela foi mantida."
  ${EndIf}

  Delete "$SMPROGRAMS\${NOME_ATALHO}.lnk"
  Delete "$DESKTOP\${NOME_ATALHO}.lnk"

  ; Aviso ao shell de que os atalhos sairam.
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'

  DeleteRegKey HKLM "${CHAVE_DESINSTALACAO}"
  DeleteRegKey HKLM "${CHAVE_INSTALACAO}"

  MessageBox MB_OK|MB_ICONINFORMATION "${MSG_REMOVIDO}" /SD IDOK
SectionEnd
