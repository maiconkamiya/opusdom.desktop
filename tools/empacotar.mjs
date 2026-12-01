#!/usr/bin/env node
/**
 * Empacota o OpusDom Desktop no instalador Windows (NSIS), A5 (spec docs/specs/2026-12-01-a5-instalador-design.md, item 2).
 *
 *   node tools/empacotar.mjs                      # publica, compila o instalador e confere o .exe
 *   node tools/empacotar.mjs --exigir-limpa       # recusa árvore com mudança não commitada (use ao entregar)
 *   node tools/empacotar.mjs --dry-run            # só imprime o comando do makensis (não publica, não compila)
 *   node tools/empacotar.mjs --pasta-publicada <pasta>   # usa uma pasta já publicada (sem rodar o dotnet publish)
 *
 * O que faz, em ordem (qualquer falha para tudo, com código de saída diferente de zero):
 *   1. acha o `makensis` ANTES de gastar tempo publicando (sem ele: código 4 e a instrução de instalar);
 *   2. `dotnet publish src/Opusdom.Desktop.App -c Release -r win-x64 --self-contained` (pasta, não arquivo único), com a versão da `<Version>` do
 *      `Directory.Build.props` (a fonte única) e, nos dois caminhos, lê o `OpusDomDesktop.deps.json` e RECUSA a pasta cujo runtime .NET embutido seja
 *      menor que `RUNTIME_MINIMO_SEGURO` (código 5), sem chamar o makensis;
 *   3. chama o `makensis` sobre `tools/instalador/instalador.nsi`, passando por `-D` a versão, a versão numérica (`0.6.0` vira `0.6.0.0`;
 *      `-rc.3` vira `.3`), o commit curto, a pasta publicada, o ícone, o tamanho e o arquivo de saída;
 *   4. confere o `.exe`: nome `opusdom-desktop-<versão>-<commit>-instalador.exe`, tamanho, cabeçalho de instalador NSIS, e imprime o tamanho, o
 *      runtime embutido e o sha256.
 *
 * NÃO cria tag, NÃO envia nada ao opusdom.app (publicar só com o "pode publicar" do dono) e NÃO assina o instalador (sem certificado Authenticode
 * o SmartScreen avisará). Nenhum segredo, nenhuma chamada de rede.
 *
 * Códigos de saída: 0 ok · 1 falha na publicação, no makensis ou na conferência · 2 uso inválido · 3 árvore suja com --exigir-limpa ·
 * 4 makensis não encontrado · 5 runtime .NET embutido abaixo do mínimo seguro (ou não identificável no deps.json).
 */
import { execFileSync, spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, readdirSync, rmSync, statSync } from 'node:fs';
import { delimiter, dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

export const SAIDA = Object.freeze({ ok: 0, falha: 1, uso: 2, arvoreSuja: 3, semMakensis: 4, runtimeVulneravel: 5 });

export const RUNTIME = 'win-x64';
export const PROJETO_DO_APP = 'src/Opusdom.Desktop.App';
export const ARQUIVO_DE_VERSAO = 'Directory.Build.props';
export const PASTA_DE_SAIDA = 'dist';
/** A publicação fica em `dist/` (ignorada pelo git), numa subpasta que o empacotador apaga e refaz a cada execução. */
export const PASTA_PUBLICADA_PADRAO = `${PASTA_DE_SAIDA}/publicado/${RUNTIME}`;
export const PASTA_DO_INSTALADOR = 'tools/instalador';
export const SCRIPT_DO_INSTALADOR = `${PASTA_DO_INSTALADOR}/instalador.nsi`;
export const ICONE = 'src/Opusdom.Desktop.App/Recursos/icone.ico';
export const EXECUTAVEL_DO_APP = 'OpusDomDesktop.exe';
/** O `deps.json` da aplicação na pasta publicada: é nele que o SDK registra o runtime pack que foi embutido. */
export const ARQUIVO_DEPS_DO_APP = 'OpusDomDesktop.deps.json';

/**
 * O menor runtime .NET que pode ir embutido no instalador (que é autocontido): o Brotli dos runtimes anteriores tem uma falha corrigida no 10.0.14
 * (vem nos SDKs 10.0.114 e 10.0.403). Subir este número, nunca baixar: um runtime menor entregaria a falha ao usuário.
 */
export const RUNTIME_MINIMO_SEGURO = '10.0.14';

/** Um instalador de verdade (runtime do .NET junto, Avalonia, Skia) passa folgado disto; menos é publicação incompleta. */
export const TAMANHO_MINIMO_DO_INSTALADOR = 20 * 1024 * 1024;

/** O que a publicação autocontida precisa conter, conferido pelo caminho exato (relativo à pasta publicada, com `/`). */
export const ARQUIVOS_ESPERADOS = Object.freeze([
  { arquivo: EXECUTAVEL_DO_APP, motivo: 'o executável do OpusDom Desktop' },
  { arquivo: 'OpusDomDesktop.dll', motivo: 'a aplicação' },
  { arquivo: 'Opusdom.Desktop.Core.dll', motivo: 'o núcleo (banco local, cliente da API, fila de envio)' },
  { arquivo: ARQUIVO_DEPS_DO_APP, motivo: 'o registro do runtime embutido' },
  { arquivo: 'Avalonia.Base.dll', motivo: 'o Avalonia' },
  { arquivo: 'coreclr.dll', motivo: 'o runtime do .NET junto (autocontido)' },
  { arquivo: 'hostfxr.dll', motivo: 'o host do runtime (autocontido)' },
  { arquivo: 'libSkiaSharp.dll', motivo: 'o desenho do Avalonia' },
  { arquivo: 'libHarfBuzzSharp.dll', motivo: 'o texto do Avalonia' },
  { arquivo: 'e_sqlite3.dll', motivo: 'o SQLite do banco local' },
]);

const RAIZ = resolve(dirname(fileURLToPath(import.meta.url)), '..');

/** O nome entregue: `opusdom-desktop-<versão>-<commit>-instalador.exe`. O `.nsi` grava o mesmo padrão (um teste confere os dois). */
export function nomeDoInstalador(versao, idBuild) {
  return `opusdom-desktop-${versao}-${idBuild}-instalador.exe`;
}

/** A `<Version>` do `Directory.Build.props` (a fonte única), ignorando os comentários XML. */
export function lerVersaoDoProps(texto) {
  const semComentarios = texto.replace(/<!--[\s\S]*?-->/g, '');
  const marca = /<Version>\s*([^<\s]+)\s*<\/Version>/.exec(semComentarios);
  if (!marca) {
    throw new Error(`${ARQUIVO_DE_VERSAO} não declara <Version>.`);
  }

  return marca[1];
}

/**
 * A versão no formato de 4 números do recurso de versão do Windows (`VIProductVersion` do NSIS): `0.6.0-rc.3` vira `0.6.0.3` e `0.6.0`
 * (estável) vira `0.6.0.0`. Cada parte cabe em 16 bits. Qualquer outro pré-lançamento é recusado: melhor parar do que gravar um número errado.
 */
export function versaoNumerica(versao) {
  const m = /^(\d+)\.(\d+)\.(\d+)(?:-(?:alpha|beta|rc)\.(\d+))?$/.exec(versao);
  if (!m) {
    throw new Error(`Versão "${versao}" não cabe no recurso de versão do Windows (esperado X.Y.Z ou X.Y.Z-rc.N).`);
  }
  const partes = [m[1], m[2], m[3], m[4] ?? '0'].map(Number);
  if (partes.some((parte) => parte > 65535)) {
    throw new Error(`Versão "${versao}" tem um número acima de 65535, que o recurso de versão do Windows não comporta.`);
  }

  return partes.join('.');
}

/**
 * As partes numéricas de uma versão (`10.0.15` vira `[10, 0, 15, 0]`), com o sufixo de pré-lançamento (`-rc.1`) à parte e o de build (`+abc`)
 * ignorado. Devolve null quando não é uma versão (`10.0`, `abc`, vazio).
 *
 * @return {{partes: number[], preLancamento: boolean}|null}
 */
export function lerPartesDaVersao(versao) {
  const m = /^(\d+)\.(\d+)\.(\d+)(?:\.(\d+))?(-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$/.exec(String(versao).trim());
  if (!m) {
    return null;
  }

  return { partes: [m[1], m[2], m[3], m[4] ?? '0'].map(Number), preLancamento: m[5] !== undefined };
}

/**
 * Compara duas versões POR PARTES NUMÉRICAS (`10.0.9` é menor que `10.0.14`, o que a comparação de texto erra): negativo se a < b, 0 se iguais,
 * positivo se a > b. Com as partes iguais, um pré-lançamento fica ABAIXO da estável (`10.0.14-rc.1` < `10.0.14`): ele não prova ter a correção.
 */
export function compararVersoes(a, b) {
  const va = lerPartesDaVersao(a);
  const vb = lerPartesDaVersao(b);
  if (va === null || vb === null) {
    throw new Error(`Versão não comparável: "${va === null ? a : b}".`);
  }
  for (let i = 0; i < va.partes.length; i += 1) {
    if (va.partes[i] !== vb.partes[i]) {
      return va.partes[i] - vb.partes[i];
    }
  }

  return Number(vb.preLancamento) - Number(va.preLancamento);
}

/**
 * A versão do runtime .NET embutido, lida do `deps.json` de uma publicação autocontida. O SDK lista o runtime pack em `libraries` como
 * `runtimepack.Microsoft.NETCore.App.Runtime.win-x64/10.0.15`; aceita também o pacote `Microsoft.NETCore.App.Runtime.<rid>/<versão>`.
 *
 * @param {string} textoDoDeps conteúdo do `*.deps.json`
 * @return {string} a versão; lança com a razão em português quando o runtime não está lá ou o arquivo é inesperado
 */
export function lerVersaoDoRuntimeEmbutido(textoDoDeps) {
  let deps;
  try {
    deps = JSON.parse(textoDoDeps);
  } catch (erro) {
    throw new Error(`o deps.json não é um JSON válido (${erro.message}).`);
  }
  if (deps === null || typeof deps !== 'object' || deps.libraries === null || typeof deps.libraries !== 'object') {
    throw new Error('o deps.json não tem a seção "libraries": formato inesperado.');
  }

  const versoes = [];
  for (const chave of Object.keys(deps.libraries)) {
    const m = /^(?:runtimepack\.)?Microsoft\.NETCore\.App\.Runtime\.[^/]+\/(.+)$/.exec(chave);
    if (m) {
      versoes.push(m[1]);
    }
  }
  if (versoes.length === 0) {
    throw new Error('o deps.json não tem o runtime pack do .NET (Microsoft.NETCore.App.Runtime.*): a publicação não é autocontida?');
  }
  const unicas = [...new Set(versoes)];
  if (unicas.length > 1) {
    throw new Error(`o deps.json lista mais de uma versão do runtime .NET (${unicas.join(', ')}): formato inesperado.`);
  }
  if (lerPartesDaVersao(unicas[0]) === null) {
    throw new Error(`a versão do runtime .NET no deps.json ("${unicas[0]}") não tem o formato X.Y.Z.`);
  }

  return unicas[0];
}

/**
 * Recusa o runtime embutido abaixo do mínimo seguro ({@link RUNTIME_MINIMO_SEGURO}).
 *
 * @param {string} textoDoDeps conteúdo do `*.deps.json`
 * @param {string} [minimo]
 * @return {{versao: string}} a versão embutida; lança com a razão e o que fazer quando é menor, ou quando não dá para identificá-la
 */
export function conferirRuntimeEmbutido(textoDoDeps, minimo = RUNTIME_MINIMO_SEGURO) {
  const versao = lerVersaoDoRuntimeEmbutido(textoDoDeps);
  if (compararVersoes(versao, minimo) < 0) {
    throw new Error(`o runtime .NET embutido é o ${versao}, abaixo do mínimo seguro ${minimo}. `
      + 'Atualize o SDK do .NET (10.0.114 ou 10.0.403 em diante) e publique de novo.');
  }

  return { versao };
}

/** O id do build entra no nome do arquivo e numa definição do NSIS: só letras, dígitos e hífen. */
export function validarIdBuild(idBuild) {
  if (!/^[0-9A-Za-z][0-9A-Za-z-]*$/.test(idBuild)) {
    throw new Error(`Id de build inválido: "${idBuild}".`);
  }

  return idBuild;
}

/** O id do build: `ab07d43`, `ab07d43-modificado` ou `sem-commit`. */
export function calcularIdBuild(estado) {
  if (estado.commit === null) {
    return 'sem-commit';
  }

  return estado.suja ? `${estado.commit}-modificado` : estado.commit;
}

/**
 * O estado da árvore: o commit curto e se há mudança não commitada. Sem git (tarball), `{commit: null}`.
 *
 * @param {{ executarGit?: (args: readonly string[]) => string }} [opcoes]
 * @return {{commit: string|null, suja: boolean, arquivosSujos: string[]}}
 */
export function lerEstadoDaArvore({ executarGit = (args) => execFileSync('git', args, { cwd: RAIZ, encoding: 'utf8' }).trim() } = {}) {
  let commit;
  try {
    commit = executarGit(['rev-parse', '--short', 'HEAD']);
  } catch {
    return { commit: null, suja: false, arquivosSujos: [] };
  }
  if (!commit) {
    return { commit: null, suja: false, arquivosSujos: [] };
  }

  // Erro ao perguntar o estado NÃO vira "limpa": com --exigir-limpa, árvore que não sei dizer se está suja é recusada.
  let porcelana;
  try {
    porcelana = executarGit(['status', '--porcelain']);
  } catch {
    return { commit, suja: true, arquivosSujos: ['(não foi possível ler `git status`)'] };
  }

  const arquivosSujos = porcelana.split('\n').map((linha) => linha.trimEnd()).filter((linha) => linha.length > 0);

  return { commit, suja: arquivosSujos.length > 0, arquivosSujos };
}

/**
 * Valida a árvore contra `--exigir-limpa`.
 *
 * @return {string|null} o motivo da recusa, ou null quando pode seguir
 */
export function motivoDeRecusaDaArvore(estado, exigirLimpa) {
  if (!exigirLimpa) {
    return null;
  }
  if (estado.commit === null) {
    return 'sem repositório git não dá para provar que a árvore está limpa (--exigir-limpa).';
  }
  if (estado.suja) {
    const lista = estado.arquivosSujos.slice(0, 10).map((linha) => `    ${linha}`).join('\n');
    const resto = estado.arquivosSujos.length > 10 ? `\n    ... e mais ${estado.arquivosSujos.length - 10}` : '';

    return `a árvore tem ${estado.arquivosSujos.length} mudança(s) não commitada(s) (--exigir-limpa):\n${lista}${resto}`;
  }

  return null;
}

/** Os argumentos do `dotnet publish` autocontido para o Windows. */
export function argumentosDoPublish(pastaDeSaida) {
  return [
    'publish',
    PROJETO_DO_APP,
    '-c', 'Release',
    '-r', RUNTIME,
    '--self-contained', 'true',
    '-p:PublishSingleFile=false',
    '-o', pastaDeSaida,
    '--nologo',
  ];
}

/**
 * Confere a pasta publicada contra {@link ARQUIVOS_ESPERADOS}.
 *
 * @param {ReadonlyArray<string>} arquivosNaRaiz nomes dos arquivos da raiz da pasta publicada
 * @return {Array<{arquivo: string, motivo: string}>} o que falta (vazio = completo)
 */
export function arquivosFaltando(arquivosNaRaiz) {
  const presentes = new Set(arquivosNaRaiz);

  return ARQUIVOS_ESPERADOS.filter(({ arquivo }) => !presentes.has(arquivo));
}

/** Os nomes dos arquivos da raiz da pasta publicada. */
export function arquivosDaPublicacao(pasta) {
  return existsSync(pasta) ? readdirSync(pasta, { withFileTypes: true }).filter((e) => e.isFile()).map((e) => e.name) : [];
}

/**
 * Os argumentos do `makensis`. `-WX` faz qualquer aviso do script virar erro; o script `.nsi` é passado por caminho absoluto (o NSIS procura os
 * `.nsh` ao lado dele). Nada vindo do usuário é interpolado: cada valor é um argumento próprio (não passa por shell).
 *
 * @param {{versao: string, idBuild: string, pastaPublicada: string, arquivoSaida: string, tamanhoKb: number, icone: string, script: string, semCompressao?: boolean}} p
 */
export function argumentosDoMakensis(p) {
  return [
    '-WX',
    '-V3',
    `-DVERSAO=${p.versao}`,
    `-DVERSAO_NUMERICA=${versaoNumerica(p.versao)}`,
    `-DID_BUILD=${validarIdBuild(p.idBuild)}`,
    `-DPASTA_PUBLICADA=${p.pastaPublicada}`,
    `-DARQUIVO_SAIDA=${p.arquivoSaida}`,
    `-DTAMANHO_KB=${p.tamanhoKb}`,
    `-DICONE=${p.icone}`,
    ...(p.semCompressao ? ['-DSEM_COMPRESSAO'] : []),
    p.script,
  ];
}

/** O comando como se digitaria no terminal (só para mostrar; a execução não passa por shell). */
export function formatarComando(executavel, argumentos) {
  const citar = (texto) => (/[\s"]/.test(texto) ? `"${texto.replace(/"/g, '\\"')}"` : texto);

  return [executavel, ...argumentos].map(citar).join(' ');
}

/** O tamanho instalado em KiB, arredondado para cima (a entrada `EstimatedSize` de "Aplicativos"). */
export function tamanhoEmKb(bytes) {
  return Math.ceil(bytes / 1024);
}

/**
 * Procura o `makensis`: variável `MAKENSIS`, o PATH e as pastas padrão do instalador do NSIS no Windows.
 *
 * @param {{ ambiente?: Record<string, string|undefined>, existe?: (caminho: string) => boolean, plataforma?: string }} [opcoes]
 * @return {string|null} o caminho, ou null
 */
export function localizarMakensis({ ambiente = process.env, existe = existsSync, plataforma = process.platform } = {}) {
  const nomes = plataforma === 'win32' ? ['makensis.exe'] : ['makensis'];
  const candidatos = [];
  if (ambiente.MAKENSIS) {
    candidatos.push(ambiente.MAKENSIS);
  }
  for (const pasta of (ambiente.PATH ?? ambiente.Path ?? '').split(delimiter).filter(Boolean)) {
    for (const nome of nomes) {
      candidatos.push(join(pasta, nome));
    }
  }
  if (plataforma === 'win32') {
    for (const base of [ambiente['ProgramFiles(x86)'], ambiente.ProgramFiles, 'C:\\Program Files (x86)', 'C:\\Program Files']) {
      if (base) {
        candidatos.push(join(base, 'NSIS', 'makensis.exe'));
      }
    }
  }

  return candidatos.find((caminho) => existe(caminho)) ?? null;
}

export const INSTRUCAO_DE_INSTALAR_MAKENSIS = 'makensis (NSIS 3.x) não encontrado. No Linux: apt-get install -y nsis. No Windows: instale o NSIS '
  + '(https://nsis.sourceforge.io) ou aponte a variável MAKENSIS para o makensis.exe.';

/**
 * Lê as opções da linha de comando. Devolve `{erro}` (e nunca lança) para argumento desconhecido.
 *
 * @param {ReadonlyArray<string>} argv argumentos depois do script
 */
export function lerOpcoes(argv) {
  const opcoes = { exigirLimpa: false, dryRun: false, ajuda: false, pastaPublicada: null };
  for (let i = 0; i < argv.length; i += 1) {
    const argumento = argv[i];
    if (argumento === '--exigir-limpa') {
      opcoes.exigirLimpa = true;
    } else if (argumento === '--dry-run') {
      opcoes.dryRun = true;
    } else if (argumento === '--ajuda' || argumento === '-h') {
      opcoes.ajuda = true;
    } else if (argumento === '--pasta-publicada') {
      const valor = argv[i + 1];
      if (valor === undefined || valor.startsWith('--')) {
        return { erro: '--pasta-publicada pede o caminho da pasta.' };
      }
      opcoes.pastaPublicada = valor;
      i += 1;
    } else {
      return { erro: `Argumento desconhecido: ${argumento}` };
    }
  }

  return opcoes;
}

export const USO = 'Uso: node tools/empacotar.mjs [--exigir-limpa] [--dry-run] [--pasta-publicada <pasta>]\n'
  + '  --exigir-limpa              recusa empacotar com mudança não commitada na árvore (código de saída 3)\n'
  + '  --dry-run                   só imprime o comando do makensis; não publica nem compila\n'
  + '  --pasta-publicada <pasta>   usa uma pasta já publicada em vez de rodar o dotnet publish (a checagem do runtime continua)\n'
  + `  (sempre, fora do --dry-run) recusa runtime .NET embutido abaixo de ${RUNTIME_MINIMO_SEGURO} (código de saída 5)\n`;

/**
 * Confere o instalador gerado: nome exato, tamanho mínimo, executável do Windows (MZ) e cabeçalho de instalador NSIS.
 *
 * @param {{caminho: string, nomeEsperado: string, minimoBytes: number}} p
 * @return {{tamanho: number}} o tamanho em bytes; lança com a razão em português quando algo não bate
 */
export function conferirInstalador({ caminho, nomeEsperado, minimoBytes }) {
  const nome = caminho.split(/[\\/]/).pop();
  if (nome !== nomeEsperado) {
    throw new Error(`O nome do instalador é "${nome}"; o esperado é "${nomeEsperado}".`);
  }
  if (!existsSync(caminho)) {
    throw new Error(`O instalador não foi gerado: ${caminho}`);
  }
  const tamanho = statSync(caminho).size;
  if (tamanho < minimoBytes) {
    throw new Error(`O instalador tem só ${formatarTamanho(tamanho)}, abaixo do mínimo de ${formatarTamanho(minimoBytes)}: a publicação veio incompleta?`);
  }
  const conteudo = readFileSync(caminho);
  if (conteudo[0] !== 0x4d || conteudo[1] !== 0x5a) {
    throw new Error('O arquivo gerado não é um executável do Windows (falta o cabeçalho MZ).');
  }
  if (!conteudo.includes(Buffer.from('NullsoftInst', 'latin1'))) {
    throw new Error('O arquivo gerado não tem o cabeçalho de um instalador NSIS.');
  }

  return { tamanho };
}

export function formatarTamanho(bytes) {
  return `${bytes} bytes (${(bytes / (1024 * 1024)).toFixed(1)} MiB)`;
}

export function sha256DoArquivo(caminho) {
  return createHash('sha256').update(readFileSync(caminho)).digest('hex');
}

/** Soma o que o instalador de fato instala: tudo da pasta publicada. */
function somarBytes(pasta) {
  let soma = 0;
  for (const entrada of readdirSync(pasta, { withFileTypes: true })) {
    const caminho = join(pasta, entrada.name);
    soma += entrada.isDirectory() ? somarBytes(caminho) : statSync(caminho).size;
  }

  return soma;
}

function dizer(texto) {
  console.log(`[empacotar] ${texto}`);
}

function principal(argv) {
  const opcoes = lerOpcoes(argv);
  if (opcoes.erro) {
    console.error(opcoes.erro);
    console.error(USO);

    return SAIDA.uso;
  }
  if (opcoes.ajuda) {
    console.log(USO);

    return SAIDA.ok;
  }

  const estado = lerEstadoDaArvore();
  const recusa = motivoDeRecusaDaArvore(estado, opcoes.exigirLimpa);
  if (recusa !== null) {
    console.error(`[empacotar] RECUSADO: ${recusa}`);

    return SAIDA.arvoreSuja;
  }

  const versao = lerVersaoDoProps(readFileSync(join(RAIZ, ARQUIVO_DE_VERSAO), 'utf8'));
  try {
    versaoNumerica(versao);
  } catch (erro) {
    console.error(`[empacotar] ${erro.message}`);

    return SAIDA.falha;
  }

  const makensis = localizarMakensis();
  if (makensis === null && !opcoes.dryRun) {
    console.error(`[empacotar] ${INSTRUCAO_DE_INSTALAR_MAKENSIS}`);

    return SAIDA.semMakensis;
  }

  const pastaPublicada = opcoes.pastaPublicada ? resolve(opcoes.pastaPublicada) : join(RAIZ, PASTA_PUBLICADA_PADRAO);
  const idBuild = calcularIdBuild(estado);

  if (!opcoes.dryRun && !opcoes.pastaPublicada) {
    if (estado.suja) {
      dizer(`AVISO: árvore com mudança não commitada; o build sai como ${idBuild} e NÃO serve para entregar.`);
    }
    dizer(`versão ${versao}, id do build ${idBuild}`);
    rmSync(pastaPublicada, { recursive: true, force: true });
    mkdirSync(pastaPublicada, { recursive: true });

    dizer(`dotnet publish ${RUNTIME} --self-contained -> ${relative(RAIZ, pastaPublicada)}`);
    const publicacao = spawnSync('dotnet', argumentosDoPublish(pastaPublicada), { cwd: RAIZ, stdio: 'inherit' });
    if (publicacao.error || publicacao.status !== 0) {
      console.error(`[empacotar] a publicação falhou (${publicacao.error ? publicacao.error.message : `código ${publicacao.status}`}).`);

      return SAIDA.falha;
    }
  } else if (!opcoes.dryRun && !existsSync(pastaPublicada)) {
    console.error(`[empacotar] a pasta publicada não existe: ${pastaPublicada}`);

    return SAIDA.falha;
  }

  let versaoDoRuntime = null;
  if (!opcoes.dryRun) {
    const faltando = arquivosFaltando(arquivosDaPublicacao(pastaPublicada));
    if (faltando.length > 0) {
      console.error(`[empacotar] a pasta publicada está incompleta, faltam: ${faltando.map((f) => f.arquivo).join(', ')}`);

      return SAIDA.falha;
    }
    try {
      ({ versao: versaoDoRuntime } = conferirRuntimeEmbutido(readFileSync(join(pastaPublicada, ARQUIVO_DEPS_DO_APP), 'utf8')));
    } catch (erro) {
      console.error(`[empacotar] RECUSADO: ${erro.message}`);

      return SAIDA.runtimeVulneravel;
    }
    dizer(`runtime .NET embutido: ${versaoDoRuntime} (mínimo seguro ${RUNTIME_MINIMO_SEGURO})`);
  }

  const icone = join(RAIZ, ICONE);
  const bytesDaPasta = existsSync(pastaPublicada) ? somarBytes(pastaPublicada) : 0;
  const nome = nomeDoInstalador(versao, idBuild);
  const pastaDeSaida = join(RAIZ, PASTA_DE_SAIDA);
  const arquivoSaida = join(pastaDeSaida, nome);
  const argumentos = argumentosDoMakensis({
    versao,
    idBuild,
    pastaPublicada,
    arquivoSaida,
    tamanhoKb: tamanhoEmKb(bytesDaPasta + statSync(icone).size),
    icone,
    script: join(RAIZ, SCRIPT_DO_INSTALADOR),
  });

  dizer(`versão ${versao} (arquivo ${versaoNumerica(versao)}), id do build ${idBuild}`);
  dizer(`makensis: ${formatarComando(makensis ?? 'makensis', argumentos)}`);
  if (opcoes.dryRun) {
    dizer('--dry-run: nada foi publicado nem compilado.');

    return SAIDA.ok;
  }

  mkdirSync(pastaDeSaida, { recursive: true });
  rmSync(arquivoSaida, { force: true });
  const compilacao = spawnSync(makensis, argumentos, { cwd: join(RAIZ, PASTA_DO_INSTALADOR), stdio: 'inherit' });
  if (compilacao.error || compilacao.status !== 0) {
    console.error(`[empacotar] o makensis falhou (${compilacao.error ? compilacao.error.message : `código ${compilacao.status}`}).`);

    return SAIDA.falha;
  }

  try {
    const { tamanho } = conferirInstalador({
      caminho: arquivoSaida,
      nomeEsperado: nome,
      minimoBytes: opcoes.pastaPublicada ? 1 : TAMANHO_MINIMO_DO_INSTALADOR,
    });
    dizer(`instalador: ${relative(RAIZ, arquivoSaida)}`);
    dizer(`runtime .NET embutido: ${versaoDoRuntime}`);
    dizer(`tamanho: ${formatarTamanho(tamanho)}`);
    dizer(`sha256: ${sha256DoArquivo(arquivoSaida)}`);
    dizer('AVISO: o instalador NÃO está assinado (Authenticode); o SmartScreen do Windows pode avisar na primeira execução.');
    dizer('Nada foi enviado ao opusdom.app e nenhuma tag foi criada (publicar só com o "pode publicar" do dono).');
  } catch (erro) {
    console.error(`[empacotar] ${erro.message}`);

    return SAIDA.falha;
  }

  return SAIDA.ok;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  try {
    process.exit(principal(process.argv.slice(2)));
  } catch (erro) {
    console.error(`[empacotar] ${erro.message}`);
    process.exit(SAIDA.falha);
  }
}
