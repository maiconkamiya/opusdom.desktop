// Testes de texto do script NSIS (tools/instalador/*): o makensis não roda na maioria das máquinas, então o que protege o usuário é conferir o
// próprio script. Um teste a mais compila o instalador de verdade quando o makensis existe (senão é PULADO, dito). Rode com: node --test tools/*.test.mjs
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

import { ICONE, SCRIPT_DO_INSTALADOR, argumentosDoMakensis, localizarMakensis, nomeDoInstalador } from './empacotar.mjs';

const RAIZ = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const PASTA = join(RAIZ, 'tools', 'instalador');
const BYTES_BOM = Buffer.from([0xef, 0xbb, 0xbf]);

const bytesDoNsi = readFileSync(join(PASTA, 'instalador.nsi'));
const bytesDaIdentidade = readFileSync(join(PASTA, 'identidade.nsh'));
const bytesDosProcessos = readFileSync(join(PASTA, 'processos.nsh'));
const nsi = bytesDoNsi.toString('utf8');
const identidade = bytesDaIdentidade.toString('utf8');
const processos = bytesDosProcessos.toString('utf8');

/** Os `!define NOME "valor"` da identidade, para expandir `${NOME}` nas linhas do script como o makensis faria. */
function lerDefinicoes(texto) {
  const definicoes = new Map();
  for (const linha of texto.split(/\r?\n/)) {
    const m = /^!define\s+(\w+)\s+"(.*)"\s*$/.exec(linha.trim());
    if (m) {
      definicoes.set(m[1], m[2]);
    }
  }

  return definicoes;
}

const definicoes = lerDefinicoes(identidade);

function expandir(texto) {
  let atual = texto;
  for (let i = 0; i < 6; i += 1) {
    atual = atual.replace(/\$\{(\w+)\}/g, (inteiro, nome) => (definicoes.has(nome) ? definicoes.get(nome) : inteiro));
  }

  return atual;
}

/** As instruções do script (sem comentários nem linhas em branco), já com as definições expandidas. */
function instrucoes(texto) {
  return texto
    .split(/\r?\n/)
    .map((linha) => linha.trim())
    .filter((linha) => linha !== '' && !linha.startsWith(';') && !linha.startsWith('!define'))
    .map(expandir);
}

const instrucoesDoNsi = instrucoes(nsi);
const instrucoesDosProcessos = instrucoes(processos);
const todasAsInstrucoes = [...instrucoesDoNsi, ...instrucoesDosProcessos];

/** UUID v5 de `nome` no namespace do instalador (o mesmo método do electron-builder), calculado aqui de forma independente do script. */
function uuidV5(nome) {
  const espaco = Buffer.from('50e065bc-3134-11e6-9bab-38c9862bdaf3'.replace(/-/g, ''), 'hex');
  const hash = createHash('sha1').update(espaco).update(Buffer.from(nome, 'utf8')).digest();
  hash[6] = (hash[6] & 0x0f) | 0x50;
  hash[8] = (hash[8] & 0x3f) | 0x80;
  const hex = hash.subarray(0, 16).toString('hex');

  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

test('os scripts são UTF-8 com BOM (sem ele o NSIS Unicode lê os acentos pela página de código de quem compila)', () => {
  for (const bytes of [bytesDoNsi, bytesDaIdentidade, bytesDosProcessos]) {
    assert.deepEqual(bytes.subarray(0, 3), BYTES_BOM);
  }
});

test('o instalador pede administrador, comprime com LZMA sólido, fala português do Brasil e exige Windows 10 ou 11 de 64 bits', () => {
  assert.ok(instrucoesDoNsi.includes('RequestExecutionLevel admin'));
  assert.ok(instrucoesDoNsi.includes('SetCompressor /SOLID lzma'));
  assert.ok(instrucoesDoNsi.includes('!insertmacro MUI_LANGUAGE "PortugueseBR"'));
  assert.ok(instrucoesDoNsi.includes('!ifdef SEM_COMPRESSAO'), '-DSEM_COMPRESSAO só para os testes lerem as strings');
  assert.ok(instrucoesDoNsi.includes('${IfNot} ${RunningX64}'));
  assert.ok(instrucoesDoNsi.includes('${OrIfNot} ${AtLeastWin10}'));
  assert.ok(instrucoesDoNsi.includes('InstallDir "$PROGRAMFILES64\\OpusDom Desktop"'), 'instala por máquina em Arquivos de Programas\\OpusDom Desktop');
});

test('o app não abre arquivos: o instalador não registra tipo de arquivo nenhum (nada em Software\\Classes)', () => {
  assert.doesNotMatch(nsi + identidade + processos, /Software\\Classes|ProgID|PROGID|\.odls/i);
  const escritasEmHklm = todasAsInstrucoes.filter((linha) => /^(WriteRegStr|WriteRegDWORD|DeleteRegKey)\b/.test(linha));
  assert.ok(escritasEmHklm.length > 0);
  for (const linha of escritasEmHklm) {
    assert.match(linha, /Software\\(Microsoft\\Windows\\CurrentVersion\\Uninstall\\)?e535dd0a-41ef-5d66-a3fd-da0e52e15086/, `chave fora da identidade do produto: ${linha}`);
  }
});

test('o shell é avisado dos atalhos novos ao instalar e dos atalhos removidos ao desinstalar (SHChangeNotify)', () => {
  const avisos = instrucoesDoNsi.filter((linha) => linha.includes('shell32::SHChangeNotify(i 0x08000000'));
  assert.equal(avisos.length, 2);
  const indiceDaDesinstalacao = instrucoesDoNsi.indexOf('Section "Uninstall"');
  assert.ok(indiceDaDesinstalacao > 0);
  assert.ok(instrucoesDoNsi.findIndex((linha) => linha.includes('SHChangeNotify')) < indiceDaDesinstalacao);
  assert.ok(instrucoesDoNsi.findLastIndex((linha) => linha.includes('SHChangeNotify')) > indiceDaDesinstalacao);
});

test('a desinstalação remove só as duas chaves que o instalador criou, as dele, e nenhuma outra', () => {
  const secao = instrucoesDoNsi.slice(instrucoesDoNsi.indexOf('Section "Uninstall"'));
  const removidas = secao.filter((linha) => linha.startsWith('DeleteRegKey'));
  assert.deepEqual(removidas, [
    `DeleteRegKey HKLM "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\${definicoes.get('APP_GUID')}"`,
    `DeleteRegKey HKLM "Software\\${definicoes.get('APP_GUID')}"`,
  ]);
});

test('NUNCA toca nos dados do usuário: nenhum RMDir, Delete, Rename, CopyFiles ou escrita alcança AppData nem a pasta de dados do app', () => {
  const comandosDeArquivo = /^(RMDir|Delete|Rename|CopyFiles|SetOutPath|File|FileOpen|CreateDirectory|WriteINIStr|WriteUninstaller|CreateShortCut)\b/;
  // A pasta de dados (OpusDomDesktop), sem o `.exe`, o `.dll` e o `.deps.json` do próprio programa, que moram na pasta do programa.
  const proibidos = [/APPDATA/i, /LOCALAPPDATA/i, /\$PROFILE/i, /\$DOCUMENTS/i, /\$APPDATA/i, /\bOpusDomDesktop(?!\.(exe|dll|deps))/];
  for (const linha of todasAsInstrucoes.filter((l) => comandosDeArquivo.test(l))) {
    for (const proibido of proibidos) {
      assert.doesNotMatch(linha, proibido, `esta instrução alcança dados do usuário: ${linha}`);
    }
  }
  // Nenhuma variável de pasta de dados do Windows aparece em instrução alguma, de qualquer tipo (o texto só pode citar a pasta em mensagem).
  const naoMensagens = todasAsInstrucoes.filter((l) => !/^MessageBox\b/.test(l) && !/^DetailPrint\b/.test(l));
  for (const linha of naoMensagens) {
    assert.doesNotMatch(linha, /LOCALAPPDATA|\$APPDATA|\$PROFILE|\$DOCUMENTS/i, `variável de pasta de dados numa instrução: ${linha}`);
  }
});

test('o único RMDir é o da pasta do programa, só depois de checar a pasta e o executável; os Delete são só dos atalhos', () => {
  const rmdirs = todasAsInstrucoes.filter((linha) => /^RMDir\b/.test(linha));
  assert.deepEqual(rmdirs, ['RMDir /r "$INSTDIR"']);
  const indice = instrucoesDoNsi.indexOf('RMDir /r "$INSTDIR"');
  assert.equal(instrucoesDoNsi[indice - 2], '${If} $ret == "1"');
  assert.equal(instrucoesDoNsi[indice - 1], '${AndIf} ${FileExists} "$INSTDIR\\OpusDomDesktop.exe"');

  const deletes = todasAsInstrucoes.filter((linha) => /^Delete\b/.test(linha));
  assert.deepEqual(deletes, ['Delete "$SMPROGRAMS\\OpusDom Desktop.lnk"', 'Delete "$DESKTOP\\OpusDom Desktop.lnk"']);
});

test('o instalador leva a pasta publicada inteira, sem exclusões', () => {
  const copias = instrucoesDoNsi.filter((linha) => /^File\b/.test(linha) && linha.includes('PASTA_PUBLICADA'));
  assert.deepEqual(copias, ['File /r "${PASTA_PUBLICADA}\\*.*"']);
  assert.ok(!instrucoesDoNsi.some((linha) => /^File\b.*\/x\b/.test(linha)), 'nenhum File pode excluir arquivos da publicação');
});

test('a pasta de dados é a PastasDoApp.NomeDaPasta do Core, só aparece em mensagem, e a mensagem diz que ela é preservada e como apagá-la', () => {
  const pastasDoApp = readFileSync(join(RAIZ, 'src', 'Opusdom.Desktop.Core', 'PastasDoApp.cs'), 'utf8');
  const nomeNoCore = /NomeDaPasta\s*=\s*"([^"]+)"/.exec(pastasDoApp);
  assert.ok(nomeNoCore, 'PastasDoApp.NomeDaPasta não encontrada no Core');
  assert.equal(definicoes.get('PASTA_DE_DADOS'), nomeNoCore[1]);
  assert.match(pastasDoApp, /LocalApplicationData/, 'o Core guarda os dados em %LOCALAPPDATA%');

  assert.match(expandir('${MSG_REMOVIDO}'), /NÃO foram apagados\. Ficam na pasta de dados do seu usuário do Windows: %LOCALAPPDATA%\\OpusDomDesktop\. Para apagá-los, saia da conta no aplicativo antes de desinstalar\./);
  assert.match(expandir('${MSG_REMOCAO_FALHOU}'), /NÃO foram apagados nem alterados/);
  // Instalar em AppData é recusado: a pasta de dados e a do programa nunca se misturam.
  assert.ok(processos.includes('StrCpy $textoB "\\AppData\\"'));
  assert.ok(instrucoesDoNsi.includes(`MessageBox MB_OK|MB_ICONSTOP "${expandir('${MSG_PASTA_INVALIDA}')}" /SD IDOK`));
  assert.ok(instrucoesDoNsi.includes(`MessageBox MB_OK|MB_ICONINFORMATION "${expandir('${MSG_REMOVIDO}')}" /SD IDOK`), 'a tela final do desinstalador mostra a mensagem');
});

test('atualiza no lugar: acha a instalação pela chave, fecha o programa, roda o desinstalador antigo em silêncio e confere o código de saída', () => {
  assert.ok(instrucoesDoNsi.some((l) => l.startsWith('ReadRegStr $comandoAnterior HKLM "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\')));
  assert.ok(instrucoesDoNsi.includes('ExecWait \'"$copiaDesinstalador" /S _?=$pastaAnterior\' $codigoRemocao'));
  assert.ok(instrucoesDoNsi.includes('${If} $codigoRemocao == 0'));
  assert.ok(instrucoesDoNsi.some((l) => l.startsWith('MessageBox MB_RETRYCANCEL') && l.includes('Não foi possível remover a versão anterior')));
  assert.ok(instrucoesDoNsi.includes('SetErrorLevel 2'), 'falhou a remoção: para com código de saída diferente de zero');
  assert.ok(instrucoesDoNsi.includes('StrCpy $INSTDIR $pastaAnterior'), 'instala na mesma pasta');
  assert.ok(instrucoesDosProcessos.some((l) => l.includes('/IM "OpusDomDesktop.exe"')), 'fecha o processo OpusDomDesktop.exe');
});

test('A8: aceita /REABRIR (FileFunc) e, só com ele e com sucesso, abre o programa sem privilégio de administrador pelo explorer.exe', () => {
  assert.ok(instrucoesDoNsi.includes('!insertmacro GetParameters'));
  assert.ok(instrucoesDoNsi.includes('!insertmacro GetOptions'));
  const inicio = instrucoesDoNsi.indexOf('Function .onInstSuccess');
  assert.ok(inicio >= 0, 'declara .onInstSuccess (só roda quando a instalação terminou bem)');
  const fim = instrucoesDoNsi.indexOf('FunctionEnd', inicio);
  const corpo = instrucoesDoNsi.slice(inicio + 1, fim);
  assert.ok(corpo.includes('${GetParameters} $tmpA'));
  assert.ok(corpo.includes('${GetOptions} $tmpA "/REABRIR" $tmpB'));
  const exec = corpo.indexOf('Exec \'"$WINDIR\\explorer.exe" "$INSTDIR\\OpusDomDesktop.exe"\'');
  assert.ok(exec >= 0, 'abre o app pelo explorer.exe, que lança sem elevação');
  assert.ok(corpo.indexOf('${IfNot} ${Errors}') >= 0 && corpo.indexOf('${IfNot} ${Errors}') < exec, 'só abre quando /REABRIR foi informado');
});

test('A8: nenhum Exec abre o executável do app diretamente (elevado); só o explorer.exe o abre', () => {
  const execs = todasAsInstrucoes.filter((l) => /^Exec\b/.test(l));
  assert.ok(execs.length >= 2, 'a página final e o .onInstSuccess abrem o programa');
  for (const linha of execs) {
    assert.match(linha, /explorer\.exe/, `Exec fora do explorer.exe herdaria a elevação: ${linha}`);
  }
});

test('a identidade é própria: GUID v5 do APP_ID recalculado, chaves derivadas dele e nenhuma string de outros produtos', () => {
  assert.equal(definicoes.get('APP_ID'), 'br.com.opusdom.desktop');
  assert.equal(definicoes.get('APP_GUID'), uuidV5(definicoes.get('APP_ID')));
  assert.equal(expandir('${CHAVE_DESINSTALACAO}'), `Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\${definicoes.get('APP_GUID')}`);
  assert.equal(expandir('${CHAVE_INSTALACAO}'), `Software\\${definicoes.get('APP_GUID')}`);
  assert.equal(definicoes.get('PRODUTO_EDITORA'), 'OpusDom');
  assert.equal(definicoes.get('PRODUTO_NOME'), 'OpusDom Desktop');
  assert.equal(definicoes.get('PRODUTO_PASTA'), 'OpusDom Desktop');
  assert.equal(definicoes.get('DESINSTALADOR_NOME'), 'Desinstalar OpusDom Desktop.exe');
  assert.equal(definicoes.get('EXE_PRINCIPAL'), 'OpusDomDesktop.exe');

  // Nenhum GUID, nome, pasta, executável ou appId dos outros produtos OpusDom (PDV Desktop, quiosque, Suporte, Laser Studio).
  const tudo = [nsi, identidade, processos].join('\n');
  const deOutrosProdutos = [
    /Opusdom\.Pdv|Self-checkout|selfcheckout|Autoatendimento|opusdom PDV|OpusDom Suporte|OpusDomSuporte|Laser ?Studio|laserstudio|\.odls/i,
    /fd909502-f4e7-570f-b08c-e4a451538997|fd7726f6-947d-50b8-926c-9236720c825b|b0f41499-f863-59d2-ba11-38f0b81c4ccf|6c400983-a261-5537-ad52-4f6de1c2f36b/i,
    /br\.com\.opusdom\.(pdv|suporte|laserstudio)/i,
  ];
  for (const padrao of deOutrosProdutos) {
    assert.doesNotMatch(tudo, padrao);
  }
});

test('a entrada em Aplicativos tem versão, editora, ícone, tamanho e os comandos de desinstalação', () => {
  for (const chave of ['DisplayName', 'DisplayVersion', 'Publisher', 'DisplayIcon', 'InstallLocation', 'UninstallString', 'QuietUninstallString']) {
    assert.ok(instrucoesDoNsi.some((l) => l.startsWith('WriteRegStr HKLM "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\') && l.includes(`" "${chave}" `)), chave);
  }
  assert.ok(instrucoesDoNsi.some((l) => l.includes('"Publisher" "OpusDom"')));
  assert.ok(instrucoesDoNsi.some((l) => l.includes('"DisplayVersion" "${VERSAO}"')));
  assert.ok(instrucoesDoNsi.some((l) => l.includes('"EstimatedSize" ${TAMANHO_KB}')));
  assert.ok(instrucoesDoNsi.some((l) => l.includes('"UninstallString"') && l.includes('Desinstalar OpusDom Desktop.exe')));
});

test('o atalho da Área de Trabalho é um componente à parte (desmarcável) e o do Menu Iniciar é do programa', () => {
  assert.ok(instrucoesDoNsi.includes('Section "Atalho na Área de Trabalho" SecAtalhoDaAreaDeTrabalho'));
  assert.ok(instrucoesDoNsi.includes('!insertmacro UnselectSection ${SecAtalhoDaAreaDeTrabalho}'));
  assert.ok(instrucoesDoNsi.some((l) => l.startsWith('CreateShortCut "$SMPROGRAMS\\OpusDom Desktop.lnk"')));
  assert.ok(instrucoesDoNsi.some((l) => l.startsWith('CreateShortCut "$DESKTOP\\OpusDom Desktop.lnk"')));
});

test('o nome do instalador que o .nsi grava no recurso de versão é o mesmo que o empacotador entrega', () => {
  const m = /VIAddVersionKey \/LANG=\$\{LANG_PORTUGUESEBR\} "OriginalFilename" "([^"]+)"/.exec(nsi);
  assert.ok(m, 'o .nsi não grava OriginalFilename');
  const doNsi = m[1].replace('${VERSAO}', '0.6.0').replace('${ID_BUILD}', 'abc1234');
  assert.equal(doNsi, nomeDoInstalador('0.6.0', 'abc1234'));
});

test('as definições obrigatórias do .nsi são as mesmas que o empacotador passa por -D', () => {
  const exigidas = [...nsi.matchAll(/^!ifndef (\w+)$/gm)].map((m) => m[1]).sort();
  const passadas = argumentosDoMakensis({ versao: '0.6.0', idBuild: 'abc', pastaPublicada: 'p', arquivoSaida: 's', tamanhoKb: 1, icone: 'i', script: 'x' })
    .filter((a) => a.startsWith('-D'))
    .map((a) => a.slice(2, a.indexOf('=')))
    .sort();
  assert.deepEqual(exigidas, passadas);
});

test('nenhum texto do instalador tem travessão (U+2014 ou U+2013)', () => {
  for (const texto of [nsi, identidade, processos]) {
    assert.doesNotMatch(texto, /[–—]/);
  }
});

test('o script, o ícone e a pasta do instalador existem onde o empacotador os procura', () => {
  assert.ok(existsSync(join(RAIZ, SCRIPT_DO_INSTALADOR)));
  assert.ok(existsSync(join(RAIZ, ICONE)));
  assert.ok(existsSync(join(RAIZ, 'tools', 'instalador', 'identidade.nsh')));
  assert.ok(existsSync(join(RAIZ, 'tools', 'instalador', 'processos.nsh')));
});

const makensis = localizarMakensis();

test('COMPILA de verdade (makensis -WX, sem compressão) e o instalador traz o texto em UTF-16 e a identidade', { skip: makensis === null ? 'makensis não encontrado: este teste só roda onde o NSIS está instalado' : false }, () => {
  const pasta = mkdtempSync(join(tmpdir(), 'opusdom-nsis-'));
  const publicada = join(pasta, 'publicada');
  mkdirSync(publicada);
  writeFileSync(join(publicada, 'OpusDomDesktop.exe'), 'x');
  const saida = join(pasta, nomeDoInstalador('0.6.0', 'abc1234'));
  const argumentos = argumentosDoMakensis({
    versao: '0.6.0',
    idBuild: 'abc1234',
    pastaPublicada: publicada,
    arquivoSaida: saida,
    tamanhoKb: 10,
    icone: join(RAIZ, ICONE),
    script: join(RAIZ, SCRIPT_DO_INSTALADOR),
    semCompressao: true,
  });
  const resultado = spawnSync(makensis, argumentos, { cwd: PASTA, encoding: 'utf8' });
  assert.equal(resultado.status, 0, `${resultado.stdout}\n${resultado.stderr}`);
  assert.ok(statSync(saida).size > 50_000);

  const binario = readFileSync(saida);
  assert.equal(binario.subarray(0, 2).toString('latin1'), 'MZ');
  assert.ok(binario.includes(Buffer.from('NullsoftInst', 'latin1')));
  for (const texto of ['Desinstalar OpusDom Desktop.exe', 'já está aberto', 'Atalho na Área de Trabalho', 'OpusDomDesktop.exe']) {
    assert.ok(binario.includes(Buffer.from(texto, 'utf16le')), `falta no instalador: ${texto}`);
  }
});
