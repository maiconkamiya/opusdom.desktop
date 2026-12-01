// Testes do empacotador (tools/empacotar.mjs): funções puras, sem rede e sem makensis. Rode com: node --test tools/*.test.mjs
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { delimiter, dirname, join, resolve } from 'node:path';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

import {
  ARQUIVOS_ESPERADOS,
  RUNTIME_MINIMO_SEGURO,
  SAIDA,
  argumentosDoMakensis,
  argumentosDoPublish,
  arquivosDaPublicacao,
  arquivosFaltando,
  calcularIdBuild,
  compararVersoes,
  conferirInstalador,
  conferirRuntimeEmbutido,
  formatarComando,
  lerEstadoDaArvore,
  lerOpcoes,
  lerPartesDaVersao,
  lerVersaoDoProps,
  lerVersaoDoRuntimeEmbutido,
  localizarMakensis,
  motivoDeRecusaDaArvore,
  nomeDoInstalador,
  tamanhoEmKb,
  validarIdBuild,
  versaoNumerica,
} from './empacotar.mjs';

const RAIZ = resolve(dirname(fileURLToPath(import.meta.url)), '..');

/** Um deps.json mínimo, no formato que o SDK grava numa publicação autocontida, com o runtime na versão dada. */
function depsComRuntime(versao) {
  return JSON.stringify({
    runtimeTarget: { name: '.NETCoreApp,Version=v10.0/win-x64' },
    libraries: {
      'OpusDomDesktop/0.6.0': { type: 'project' },
      [`runtimepack.Microsoft.NETCore.App.Runtime.win-x64/${versao}`]: { type: 'runtimepack' },
    },
  });
}

test('o nome do instalador segue opusdom-desktop-<versão>-<commit>-instalador.exe', () => {
  assert.equal(nomeDoInstalador('0.6.0', 'abc1234'), 'opusdom-desktop-0.6.0-abc1234-instalador.exe');
  assert.equal(nomeDoInstalador('1.2.3-rc.1', 'abc1234-modificado'), 'opusdom-desktop-1.2.3-rc.1-abc1234-modificado-instalador.exe');
});

test('a versão numérica do arquivo tem 4 partes: estável termina em .0 e rc.N termina em .N', () => {
  assert.equal(versaoNumerica('0.6.0'), '0.6.0.0');
  assert.equal(versaoNumerica('0.6.0-rc.3'), '0.6.0.3');
  assert.equal(versaoNumerica('1.20.300'), '1.20.300.0');
  assert.throws(() => versaoNumerica('0.6'), /não cabe no recurso de versão/);
  assert.throws(() => versaoNumerica('0.6.0-experimento'), /não cabe no recurso de versão/);
  assert.throws(() => versaoNumerica('0.70000.0'), /65535/);
});

test('a versão vem da <Version> do Directory.Build.props, ignorando comentários', () => {
  const texto = '<Project><!-- <Version>9.9.9</Version> --><PropertyGroup><Version>0.6.0</Version></PropertyGroup></Project>';
  assert.equal(lerVersaoDoProps(texto), '0.6.0');
  assert.throws(() => lerVersaoDoProps('<Project><!-- <Version>1.0.0</Version> --></Project>'), /não declara <Version>/);

  // O arquivo de verdade da solução: a versão lida é um SemVer que o recurso de versão do Windows aceita.
  const real = lerVersaoDoProps(readFileSync(join(RAIZ, 'Directory.Build.props'), 'utf8'));
  assert.match(real, /^\d+\.\d+\.\d+(-rc\.\d+)?$/);
  assert.doesNotThrow(() => versaoNumerica(real));
});

test('a comparação de versões é por partes numéricas, não por texto', () => {
  assert.ok(compararVersoes('10.0.9', '10.0.14') < 0, '10.0.9 é menor que 10.0.14 (o texto "10.0.9" seria maior)');
  assert.ok(compararVersoes('10.0.100', '10.0.14') > 0);
  assert.equal(compararVersoes('10.0.14', '10.0.14'), 0);
  assert.ok(compararVersoes('10.0.14-rc.1', '10.0.14') < 0, 'pré-lançamento fica abaixo da estável');
  assert.ok(compararVersoes('10.0.15+abc', '10.0.14') > 0, 'o sufixo de build é ignorado');
  assert.throws(() => compararVersoes('10.0', '10.0.14'), /não comparável/);
  assert.deepEqual(lerPartesDaVersao('10.0.15'), { partes: [10, 0, 15, 0], preLancamento: false });
  assert.equal(lerPartesDaVersao('abc'), null);
});

test('o runtime embutido: 10.0.13 e 10.0.9 são recusados; 10.0.14 e 10.0.100 são aceitos', () => {
  assert.equal(RUNTIME_MINIMO_SEGURO, '10.0.14');
  assert.throws(() => conferirRuntimeEmbutido(depsComRuntime('10.0.13')), /10\.0\.13.*abaixo do mínimo seguro 10\.0\.14/);
  assert.throws(() => conferirRuntimeEmbutido(depsComRuntime('10.0.9')), /abaixo do mínimo seguro/);
  assert.deepEqual(conferirRuntimeEmbutido(depsComRuntime('10.0.14')), { versao: '10.0.14' });
  assert.deepEqual(conferirRuntimeEmbutido(depsComRuntime('10.0.100')), { versao: '10.0.100' });
  assert.deepEqual(conferirRuntimeEmbutido(depsComRuntime('10.1.0')), { versao: '10.1.0' });
});

test('o deps.json é lido com rigor: sem runtime, com dois, quebrado ou fora de formato', () => {
  assert.equal(lerVersaoDoRuntimeEmbutido(depsComRuntime('10.0.15')), '10.0.15');
  const pacote = JSON.stringify({ libraries: { 'Microsoft.NETCore.App.Runtime.win-x64/10.0.16': {} } });
  assert.equal(lerVersaoDoRuntimeEmbutido(pacote), '10.0.16');
  assert.throws(() => lerVersaoDoRuntimeEmbutido(JSON.stringify({ libraries: { 'A/1.0.0': {} } })), /não é autocontida/);
  const dois = JSON.stringify({ libraries: { 'runtimepack.Microsoft.NETCore.App.Runtime.win-x64/10.0.14': {}, 'runtimepack.Microsoft.NETCore.App.Runtime.win-x86/10.0.15': {} } });
  assert.throws(() => lerVersaoDoRuntimeEmbutido(dois), /mais de uma versão/);
  assert.throws(() => lerVersaoDoRuntimeEmbutido('{não é json'), /não é um JSON válido/);
  assert.throws(() => lerVersaoDoRuntimeEmbutido('{}'), /seção "libraries"/);
  assert.throws(() => lerVersaoDoRuntimeEmbutido(depsComRuntime('10.0')), /não tem o formato X\.Y\.Z/);
});

test('a linha do makensis leva cada definição como argumento próprio, com -WX e o script por último', () => {
  const argumentos = argumentosDoMakensis({
    versao: '0.6.0-rc.3',
    idBuild: 'abc1234',
    pastaPublicada: '/tmp/pub',
    arquivoSaida: '/tmp/saida.exe',
    tamanhoKb: 1234,
    icone: '/tmp/icone.ico',
    script: '/tmp/instalador.nsi',
  });
  assert.deepEqual(argumentos, [
    '-WX',
    '-V3',
    '-DVERSAO=0.6.0-rc.3',
    '-DVERSAO_NUMERICA=0.6.0.3',
    '-DID_BUILD=abc1234',
    '-DPASTA_PUBLICADA=/tmp/pub',
    '-DARQUIVO_SAIDA=/tmp/saida.exe',
    '-DTAMANHO_KB=1234',
    '-DICONE=/tmp/icone.ico',
    '/tmp/instalador.nsi',
  ]);
  assert.ok(argumentosDoMakensis({ versao: '0.6.0', idBuild: 'a', pastaPublicada: 'p', arquivoSaida: 's', tamanhoKb: 1, icone: 'i', script: 'x', semCompressao: true }).includes('-DSEM_COMPRESSAO'));
  assert.throws(() => argumentosDoMakensis({ versao: '0.6.0', idBuild: 'a b; rm -rf', pastaPublicada: 'p', arquivoSaida: 's', tamanhoKb: 1, icone: 'i', script: 'x' }), /Id de build inválido/);
});

test('o comando é mostrado com aspas só onde há espaço', () => {
  assert.equal(formatarComando('makensis', ['-WX', '-DPASTA=C:\\Meus Documentos\\pub']), 'makensis -WX "-DPASTA=C:\\Meus Documentos\\pub"');
});

test('o publish é autocontido, em pasta (não arquivo único) e para win-x64', () => {
  assert.deepEqual(argumentosDoPublish('/tmp/saida'), [
    'publish', 'src/Opusdom.Desktop.App', '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-p:PublishSingleFile=false', '-o', '/tmp/saida', '--nologo',
  ]);
});

test('o id do build: commit, commit sujo, sem git; só caracteres seguros', () => {
  assert.equal(calcularIdBuild({ commit: 'abc1234', suja: false }), 'abc1234');
  assert.equal(calcularIdBuild({ commit: 'abc1234', suja: true }), 'abc1234-modificado');
  assert.equal(calcularIdBuild({ commit: null, suja: false }), 'sem-commit');
  assert.equal(validarIdBuild('abc1234-modificado'), 'abc1234-modificado');
  assert.throws(() => validarIdBuild('-x'), /inválido/);
  assert.throws(() => validarIdBuild('a"b'), /inválido/);
});

test('o estado da árvore vem do git, e erro ao perguntar nunca vira "limpa"', () => {
  const limpo = lerEstadoDaArvore({ executarGit: (args) => (args[0] === 'rev-parse' ? 'abc1234' : '') });
  assert.deepEqual(limpo, { commit: 'abc1234', suja: false, arquivosSujos: [] });
  const sujo = lerEstadoDaArvore({ executarGit: (args) => (args[0] === 'rev-parse' ? 'abc1234' : ' M a.cs\n?? b.cs\n') });
  assert.equal(sujo.suja, true);
  assert.deepEqual(sujo.arquivosSujos, [' M a.cs', '?? b.cs']);
  const semGit = lerEstadoDaArvore({ executarGit: () => { throw new Error('sem git'); } });
  assert.deepEqual(semGit, { commit: null, suja: false, arquivosSujos: [] });
  const statusFalhou = lerEstadoDaArvore({ executarGit: (args) => { if (args[0] === 'rev-parse') { return 'abc1234'; } throw new Error('falhou'); } });
  assert.equal(statusFalhou.suja, true);
});

test('--exigir-limpa recusa árvore suja ou sem git; sem a opção, nunca recusa', () => {
  const suja = { commit: 'abc1234', suja: true, arquivosSujos: [' M a.cs'] };
  assert.match(motivoDeRecusaDaArvore(suja, true), /1 mudança\(s\) não commitada\(s\)/);
  assert.equal(motivoDeRecusaDaArvore(suja, false), null);
  assert.match(motivoDeRecusaDaArvore({ commit: null, suja: false, arquivosSujos: [] }, true), /sem repositório git/);
  assert.equal(motivoDeRecusaDaArvore({ commit: 'abc1234', suja: false, arquivosSujos: [] }, true), null);
});

test('as opções: padrão, cada uma, e erro para argumento desconhecido', () => {
  assert.deepEqual(lerOpcoes([]), { exigirLimpa: false, dryRun: false, ajuda: false, pastaPublicada: null });
  assert.deepEqual(lerOpcoes(['--exigir-limpa', '--dry-run']), { exigirLimpa: true, dryRun: true, ajuda: false, pastaPublicada: null });
  assert.equal(lerOpcoes(['--pasta-publicada', '/tmp/p']).pastaPublicada, '/tmp/p');
  assert.match(lerOpcoes(['--pasta-publicada']).erro, /pede o caminho/);
  assert.match(lerOpcoes(['--pasta-publicada', '--dry-run']).erro, /pede o caminho/);
  assert.match(lerOpcoes(['--voar']).erro, /Argumento desconhecido: --voar/);
});

test('a pasta publicada é conferida pelos arquivos esperados', () => {
  assert.deepEqual(arquivosFaltando(ARQUIVOS_ESPERADOS.map((e) => e.arquivo)), []);
  const faltando = arquivosFaltando(['OpusDomDesktop.dll']).map((e) => e.arquivo);
  assert.ok(faltando.includes('OpusDomDesktop.exe'));
  assert.ok(faltando.includes('OpusDomDesktop.deps.json'));
  assert.ok(faltando.includes('Opusdom.Desktop.Core.dll'));
  assert.ok(faltando.includes('e_sqlite3.dll'), 'o SQLite nativo do banco local faz parte da publicação');
  assert.ok(!faltando.includes('OpusDomDesktop.dll'));
  const semOExecutavel = ARQUIVOS_ESPERADOS.map((e) => e.arquivo).filter((arquivo) => arquivo !== 'OpusDomDesktop.exe');
  assert.deepEqual(arquivosFaltando(semOExecutavel).map((e) => e.arquivo), ['OpusDomDesktop.exe']);
});

test('os arquivos da publicação são os da raiz da pasta (subpastas não contam)', () => {
  const pasta = mkdtempSync(join(tmpdir(), 'opusdom-pub-'));
  try {
    writeFileSync(join(pasta, 'OpusDomDesktop.exe'), '');
    writeFileSync(join(pasta, 'e_sqlite3.dll'), '');
    mkdirSync(join(pasta, 'outra'));
    writeFileSync(join(pasta, 'outra', 'x.txt'), '');
    assert.deepEqual(arquivosDaPublicacao(pasta).sort(), ['OpusDomDesktop.exe', 'e_sqlite3.dll']);
    assert.deepEqual(arquivosDaPublicacao(join(pasta, 'nao-existe')), []);
  } finally {
    rmSync(pasta, { recursive: true, force: true });
  }
});

test('o makensis é procurado na variável MAKENSIS, no PATH e nas pastas do Windows', () => {
  assert.equal(localizarMakensis({ ambiente: { MAKENSIS: '/x/makensis', PATH: '' }, existe: (c) => c === '/x/makensis', plataforma: 'linux' }), '/x/makensis');
  // O PATH usa o separador e a junção de caminho do sistema em que o teste roda (`;` e `\\` no Windows, `:` e `/` no Linux).
  const noPath = ['/a', '/b'].join(delimiter);
  assert.equal(localizarMakensis({ ambiente: { PATH: noPath }, existe: (c) => c === join('/b', 'makensis'), plataforma: 'linux' }), join('/b', 'makensis'));
  assert.equal(localizarMakensis({ ambiente: { PATH: '/a' }, existe: () => false, plataforma: 'linux' }), null);
  assert.equal(
    localizarMakensis({ ambiente: { ProgramFiles: 'C:\\Arquivos' }, existe: (c) => c.endsWith('makensis.exe') && c.includes('NSIS'), plataforma: 'win32' })?.endsWith('makensis.exe'),
    true,
  );
});

test('o tamanho instalado é arredondado para cima em KiB', () => {
  assert.equal(tamanhoEmKb(0), 0);
  assert.equal(tamanhoEmKb(1), 1);
  assert.equal(tamanhoEmKb(1024), 1);
  assert.equal(tamanhoEmKb(1025), 2);
});

test('o instalador gerado é conferido: nome, tamanho, MZ e cabeçalho NSIS', () => {
  const pasta = mkdtempSync(join(tmpdir(), 'opusdom-empacotar-'));
  const nome = 'opusdom-desktop-0.6.0-abc1234-instalador.exe';
  const bom = Buffer.concat([Buffer.from('MZ'), Buffer.alloc(100), Buffer.from('NullsoftInst')]);
  writeFileSync(join(pasta, nome), bom);
  assert.deepEqual(conferirInstalador({ caminho: join(pasta, nome), nomeEsperado: nome, minimoBytes: 10 }), { tamanho: bom.length });
  assert.throws(() => conferirInstalador({ caminho: join(pasta, nome), nomeEsperado: 'outro.exe', minimoBytes: 10 }), /nome do instalador/);
  assert.throws(() => conferirInstalador({ caminho: join(pasta, nome), nomeEsperado: nome, minimoBytes: 1_000_000 }), /abaixo do mínimo/);
  writeFileSync(join(pasta, 'sem-mz.exe'), Buffer.from('XX NullsoftInst'));
  assert.throws(() => conferirInstalador({ caminho: join(pasta, 'sem-mz.exe'), nomeEsperado: 'sem-mz.exe', minimoBytes: 1 }), /MZ/);
  writeFileSync(join(pasta, 'sem-nsis.exe'), Buffer.from('MZ qualquer coisa'));
  assert.throws(() => conferirInstalador({ caminho: join(pasta, 'sem-nsis.exe'), nomeEsperado: 'sem-nsis.exe', minimoBytes: 1 }), /NSIS/);
});

test('o --dry-run só imprime o comando do makensis, com a versão da fonte única, e sai 0 sem publicar nada', () => {
  const resultado = spawnSync(process.execPath, [join(RAIZ, 'tools', 'empacotar.mjs'), '--dry-run'], { cwd: RAIZ, encoding: 'utf8' });
  assert.equal(resultado.status, SAIDA.ok, resultado.stderr);
  const versao = lerVersaoDoProps(readFileSync(join(RAIZ, 'Directory.Build.props'), 'utf8'));
  assert.match(resultado.stdout, new RegExp(`-DVERSAO=${versao.replace(/\./g, '\\.')}\\b`));
  assert.match(resultado.stdout, new RegExp(`-DVERSAO_NUMERICA=${versaoNumerica(versao).replace(/\./g, '\\.')}`));
  assert.match(resultado.stdout, /--dry-run: nada foi publicado nem compilado/);
  assert.match(resultado.stdout, /instalador\.nsi/);
  assert.doesNotMatch(resultado.stdout, /dotnet publish/);
});

test('argumento desconhecido sai com o código de uso (2) e mostra a ajuda', () => {
  const resultado = spawnSync(process.execPath, [join(RAIZ, 'tools', 'empacotar.mjs'), '--voar'], { cwd: RAIZ, encoding: 'utf8' });
  assert.equal(resultado.status, SAIDA.uso);
  assert.match(resultado.stderr, /Argumento desconhecido/);
  assert.match(resultado.stderr, /Uso: node tools\/empacotar\.mjs/);
});
