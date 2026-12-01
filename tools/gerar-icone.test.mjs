// Testes do gerador de ícone (tools/gerar-icone.mjs) e do .ico versionado. Rode com: node --test tools/*.test.mjs
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

import {
  CAMINHO_PADRAO_DO_ICONE,
  COR_DO_FUNDO,
  COR_DO_TRACO,
  TAMANHOS_DO_ICONE,
  decodificarPng,
  desenharIcone,
  montarIco,
} from './gerar-icone.mjs';

const PNG_ASSINATURA = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);

/** As entradas do diretório do ICO. */
function lerEntradas(ico) {
  const quantidade = ico.readUInt16LE(4);
  const entradas = [];
  for (let i = 0; i < quantidade; i += 1) {
    const base = 6 + (i * 16);
    entradas.push({
      largura: ico[base] === 0 ? 256 : ico[base],
      altura: ico[base + 1] === 0 ? 256 : ico[base + 1],
      planos: ico.readUInt16LE(base + 4),
      bits: ico.readUInt16LE(base + 6),
      bytes: ico.readUInt32LE(base + 8),
      deslocamento: ico.readUInt32LE(base + 12),
    });
  }

  return entradas;
}

function pixel(decodificado, coluna, linha) {
  const base = ((linha * decodificado.tamanho) + coluna) * 4;

  return [...decodificado.rgba.subarray(base, base + 4)];
}

test('o ICO versionado tem o cabeçalho certo e 7 entradas de 16 a 256 px, em PNG de 32 bits', () => {
  const ico = readFileSync(CAMINHO_PADRAO_DO_ICONE);
  assert.equal(ico.readUInt16LE(0), 0, 'reservado');
  assert.equal(ico.readUInt16LE(2), 1, 'tipo 1 = ícone');
  assert.equal(ico.readUInt16LE(4), 7, 'sete entradas');
  assert.deepEqual(TAMANHOS_DO_ICONE, [16, 24, 32, 48, 64, 128, 256]);

  const entradas = lerEntradas(ico);
  assert.deepEqual(entradas.map((e) => e.largura), [16, 24, 32, 48, 64, 128, 256]);
  assert.deepEqual(entradas.map((e) => e.altura), [16, 24, 32, 48, 64, 128, 256]);
  assert.ok(entradas.every((e) => e.planos === 1 && e.bits === 32));

  let esperado = 6 + (16 * entradas.length);
  for (const entrada of entradas) {
    assert.equal(entrada.deslocamento, esperado, 'os PNGs ficam em sequência, sem sobra');
    assert.deepEqual(ico.subarray(entrada.deslocamento, entrada.deslocamento + 8), PNG_ASSINATURA);
    esperado += entrada.bytes;
  }
  assert.equal(esperado, ico.length, 'o último PNG termina no fim do arquivo');
});

test('cada PNG do ICO decodifica no tamanho da entrada, com cantos transparentes e as cores da marca', () => {
  const ico = readFileSync(CAMINHO_PADRAO_DO_ICONE);
  for (const entrada of lerEntradas(ico)) {
    const png = decodificarPng(ico.subarray(entrada.deslocamento, entrada.deslocamento + entrada.bytes));
    assert.equal(png.tamanho, entrada.largura);
    assert.equal(png.rgba.length, entrada.largura * entrada.largura * 4);

    assert.equal(pixel(png, 0, 0)[3], 0, `${entrada.largura} px: o canto do quadrado arredondado é transparente`);
    const meioEsquerda = pixel(png, Math.floor(entrada.largura * 0.12), Math.floor(entrada.largura * 0.5));
    assert.deepEqual(meioEsquerda, [...COR_DO_FUNDO, 255], `${entrada.largura} px: o fundo é #142D4E opaco`);
    const naFolha = pixel(png, Math.floor(entrada.largura * 0.5), Math.floor(entrada.largura * 0.4));
    assert.deepEqual(naFolha, [...COR_DO_TRACO, 255], `${entrada.largura} px: o meio da folha da prancheta é #F5F7FA opaco`);
    if (entrada.largura >= 32) {
      const naLinha = pixel(png, Math.floor(entrada.largura * 0.45), Math.floor(entrada.largura * 0.5));
      assert.deepEqual(naLinha, [...COR_DO_FUNDO, 255], `${entrada.largura} px: a linha de texto da folha é #142D4E opaca`);
    }
  }
});

test('o ícone usa só as duas cores da marca (mais a suavização entre elas): sem gradiente, sem sombra', () => {
  const rgba = desenharIcone(256);
  const intermediarios = new Set();
  for (let i = 0; i < rgba.length; i += 4) {
    const alfa = rgba[i + 3];
    if (alfa === 255) {
      const chave = `${rgba[i]},${rgba[i + 1]},${rgba[i + 2]}`;
      if (chave !== COR_DO_FUNDO.join(',') && chave !== COR_DO_TRACO.join(',')) {
        intermediarios.add(chave);
      }
    }
  }
  // Pixels opacos de borda entre fundo e traço têm cor misturada, mas são poucos perto da área do ícone: um gradiente teria dezenas de milhares.
  const opacosMisturados = [...intermediarios].length;
  assert.ok(opacosMisturados < 200, `cores misturadas demais (${opacosMisturados}): parece gradiente`);
});

test('o .ico versionado é o que o gerador produz hoje (decodificado, pixel a pixel)', () => {
  const versionado = readFileSync(CAMINHO_PADRAO_DO_ICONE);
  const gerado = montarIco();
  const entradasVersionadas = lerEntradas(versionado);
  const entradasGeradas = lerEntradas(gerado);
  assert.equal(entradasVersionadas.length, entradasGeradas.length);
  entradasVersionadas.forEach((entrada, indice) => {
    const a = decodificarPng(versionado.subarray(entrada.deslocamento, entrada.deslocamento + entrada.bytes));
    const g = entradasGeradas[indice];
    const b = decodificarPng(gerado.subarray(g.deslocamento, g.deslocamento + g.bytes));
    assert.equal(a.tamanho, b.tamanho);
    assert.ok(Buffer.compare(Buffer.from(a.rgba), Buffer.from(b.rgba)) === 0, `a entrada de ${entrada.largura} px mudou: rode node tools/gerar-icone.mjs e versione o resultado`);
  });
});
