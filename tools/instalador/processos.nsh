; Funcoes comuns ao instalador e ao desinstalador do OpusDom Desktop (A5): procurar texto, saber se o programa esta aberto, fecha-lo (primeiro com
; educacao, depois a forca) e validar a pasta de instalacao.
;
; Cada funcao e gerada duas vezes pelo macro DEFINIR_FUNCOES_COMUNS: sem prefixo (instalador) e com o prefixo "un." (desinstalador), porque o
; NSIS exige que o codigo do desinstalador use funcoes "un.". Parametros e resultados vao em variaveis globais (declaradas no .nsi), nunca pela
; pilha, para o fluxo ficar legivel.
;
; NUNCA mexe nos dados do usuario: so le o nome dos processos e encerra programas; nao apaga nem move arquivo nenhum. So o executavel do OpusDom
; Desktop (EXE_PRINCIPAL) e procurado e fechado.

!macro DEFINIR_FUNCOES_COMUNS P

  ; $textoA contem $textoB (sem diferenciar maiusculas)?  Entrada: $textoA, $textoB.  Saida: $ret = "1" ou "0".
  Function ${P}ContemTexto
    StrCpy $ret "0"
    StrLen $tmpA $textoB
    StrLen $tmpB $textoA
    ${If} $tmpA == 0
      StrCpy $ret "1"
      Return
    ${EndIf}
    StrCpy $tmpC 0
    ${Do}
      IntOp $tmpD $tmpC + $tmpA
      ${If} $tmpD > $tmpB
        ${Break}
      ${EndIf}
      StrCpy $tmpD $textoA $tmpA $tmpC
      ${If} $tmpD == $textoB
        StrCpy $ret "1"
        ${Break}
      ${EndIf}
      IntOp $tmpC $tmpC + 1
    ${Loop}
  FunctionEnd

  ; O OpusDom Desktop esta rodando?  Saida: $ret = "1" ou "0".
  Function ${P}ProgramaRodando
    StrCpy $ret "0"
    nsExec::ExecToStack `"$SYSDIR\tasklist.exe" /FI "IMAGENAME eq ${EXE_PRINCIPAL}" /FO CSV /NH`
    Pop $tmpE
    Pop $tmpF
    ${If} $tmpE == 0
      StrCpy $textoA $tmpF
      StrCpy $textoB '"${EXE_PRINCIPAL}"'
      Call ${P}ContemTexto
    ${EndIf}
  FunctionEnd

  ; Pede ao programa que feche (como o botao fechar da janela), sem forcar.
  Function ${P}FecharComEducacao
    nsExec::Exec `"$SYSDIR\taskkill.exe" /IM "${EXE_PRINCIPAL}"`
    Pop $tmpE
  FunctionEnd

  ; Encerra TODO processo que roda de dentro da pasta $pastaParaFechar (o programa e qualquer auxiliar dele, que prenderia os arquivos e faria o
  ; desinstalador falhar). Por caminho, nunca por nome: um programa de outra pasta fica em paz.
  Function ${P}EncerrarPorPasta
    ${If} $pastaParaFechar == ""
      Return
    ${EndIf}
    ${IfNot} ${FileExists} "$pastaParaFechar\*.*"
      Return
    ${EndIf}
    StrCpy $textoA $pastaParaFechar
    StrCpy $textoB "'"
    Call ${P}ContemTexto
    ${If} $ret == "1"
      Return
    ${EndIf}
    System::Call 'kernel32::GetCurrentProcessId() i .r1'
    nsExec::Exec `"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "Get-CimInstance -ClassName Win32_Process | Where-Object { $$_.ExecutablePath -and $$_.ExecutablePath.StartsWith('$pastaParaFechar\', 'CurrentCultureIgnoreCase') -and $$_.ProcessId -ne $1 } | ForEach-Object { Stop-Process -Id $$_.ProcessId -Force }"`
    Pop $tmpE
  FunctionEnd

  ; Ultimo recurso: forca o fim do executavel do programa e de tudo que roda da pasta.
  Function ${P}FecharAForca
    nsExec::Exec `"$SYSDIR\taskkill.exe" /F /IM "${EXE_PRINCIPAL}"`
    Pop $tmpE
    Call ${P}EncerrarPorPasta
  FunctionEnd

  ; Garante que o OpusDom Desktop esta fechado antes de mexer na pasta $pastaParaFechar.
  ; Aberto: pergunta (em instalacao silenciosa, segue), pede para fechar, espera, forca, e se nada funcionar deixa tentar de novo ou sai SEM ter
  ; alterado nada.
  Function ${P}FecharPrograma
    Call ${P}ProgramaRodando
    ${If} $ret == "1"
      MessageBox MB_OKCANCEL|MB_ICONEXCLAMATION "${MSG_FECHAR}" /SD IDOK IDOK ok_fechar
      SetErrorLevel 1
      Quit
      ok_fechar:
      Call ${P}FecharComEducacao
      Sleep 1500
    ${EndIf}

    StrCpy $tentativas 0
    conferir:
      Call ${P}ProgramaRodando
      ${If} $ret == "1"
        IntOp $tentativas $tentativas + 1
        ${If} $tentativas < 4
          Sleep 1500
          Goto conferir
        ${ElseIf} $tentativas < 9
          Call ${P}FecharAForca
          Sleep 1500
          Goto conferir
        ${EndIf}
        MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "${MSG_NAO_FECHOU}" /SD IDCANCEL IDRETRY tentar_de_novo
        SetErrorLevel 2
        Abort
        tentar_de_novo:
        StrCpy $tentativas 0
        Goto conferir
      ${EndIf}

    ; O programa fechou; o que sobrou rodando da pasta sai tambem.
    Call ${P}EncerrarPorPasta
    Sleep 500
  FunctionEnd

  ; A pasta $pastaTeste e segura para o programa morar e para o desinstalador apagar por inteiro?  Entrada: $pastaTeste.  Saida: $ret = "1" ou "0".
  ; Nao e segura se estiver nos dados do Windows (AppData, onde ficam os dados do usuario) ou se for a raiz de um disco.
  Function ${P}PastaDeInstalacaoSegura
    StrCpy $ret "0"
    StrLen $tmpA $pastaTeste
    ${If} $tmpA < 4
      Return
    ${EndIf}
    StrCpy $textoA "$pastaTeste\"
    StrCpy $textoB "\AppData\"
    Call ${P}ContemTexto
    ${If} $ret == "1"
      StrCpy $ret "0"
      Return
    ${EndIf}
    StrCpy $ret "1"
  FunctionEnd

!macroend
