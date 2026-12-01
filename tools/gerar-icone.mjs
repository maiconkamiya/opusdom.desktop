#!/usr/bin/env node
/**
 * Gera o ícone do OpusDom Desktop (`src/Opusdom.Desktop.App/Recursos/icone.ico`), em Node puro (só `zlib` e `fs`), sem dependência nenhuma.
 *
 *   node tools/gerar-icone.mjs                 # grava o ícone versionado
 *   node tools/gerar-icone.mjs --saida <ico>   # grava em outro caminho
 *
 * O desenho é nosso e de traço único, sem gradiente nem sombra: um quadrado arredondado #142D4E com uma prancheta de pedido (uma folha de
 * cantos arredondados, com a presilha no alto e duas linhas de texto) em #F5F7FA. O contêiner ICO leva 7 entradas (16, 24, 32, 48, 64, 128 e
 * 256 px), cada uma um PNG de 32 bits. Nos tamanhos pequenos os traços ficam um pouco mais grossos para não sumirem.
 */
import { mkdirSync, writeFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { deflateSync, inflateSync } from 'node:zlib';

/** Os tamanhos das entradas do ICO, do menor ao maior. */
export const TAMANHOS_DO_ICONE = Object.freeze([16, 24, 32, 48, 64, 128, 256]);

/** A cor primária da marca (#142D4E) e a da superfície (#F5F7FA). */
export const COR_DO_FUNDO = Object.freeze([0x14, 0x2d, 0x4e]);
export const COR_DO_TRACO = Object.freeze([0xf5, 0xf7, 0xfa]);

const SUBAMOSTRAS_POR_LADO = 4;
const RAIO_DO_CANTO = 0.22;

/** Retângulos arredondados do desenho: centro (x, y), meia largura, meia altura e raio do canto, tudo em fração do lado. */
const FOLHA = Object.freeze({ x: 0.5, y: 0.57, meiaLargura: 0.26, meiaAltura: 0.27, raio: 0.06 });
const PRESILHA = Object.freeze({ x: 0.5, y: 0.3, meiaLargura: 0.14, meiaAltura: 0.065, raio: 0.04 });
const FURO_DA_PRESILHA = Object.freeze({ x: 0.5, y: 0.3, meiaLargura: 0.055, meiaAltura: 0.02, raio: 0.02 });
const LINHA_LONGA = Object.freeze({ x: 0.5, y: 0.5, meiaLargura: 0.16, meiaAltura: 0.03, raio: 0.03 });
const LINHA_CURTA = Object.freeze({ x: 0.45, y: 0.65, meiaLargura: 0.11, meiaAltura: 0.03, raio: 0.03 });

/** Quanto os traços engrossam nos tamanhos pequenos, onde um traço fino viraria meio pixel. */
export function fatorDeEspessura(tamanho) {
  if (tamanho <= 24) {
    return 1.45;
  }

  return tamanho <= 32 ? 1.3 : 1;
}

function dentroDoQuadrado(x, y) {
  const dx = Math.abs(x - 0.5) - (0.5 - RAIO_DO_CANTO);
  const dy = Math.abs(y - 0.5) - (0.5 - RAIO_DO_CANTO);
  if (dx <= 0 || dy <= 0) {
    return Math.abs(x - 0.5) <= 0.5 && Math.abs(y - 0.5) <= 0.5;
  }

  return Math.hypot(dx, dy) <= RAIO_DO_CANTO;
}

/** O ponto (x, y) está dentro do retângulo arredondado `r`, com a meia altura (e o raio) multiplicados por `fator`? */
function dentroDoRetangulo(x, y, r, fator = 1) {
  const meiaAltura = r.meiaAltura * fator;
  const raio = Math.min(r.raio * fator, meiaAltura, r.meiaLargura);
  const dx = Math.abs(x - r.x) - (r.meiaLargura - raio);
  const dy = Math.abs(y - r.y) - (meiaAltura - raio);
  if (dx <= 0 && dy <= 0) {
    return true;
  }
  if (dx <= 0) {
    return dy <= raio;
  }
  if (dy <= 0) {
    return dx <= raio;
  }

  return Math.hypot(dx, dy) <= raio;
}

function dentroDoTraco(x, y, fator) {
  const naFolhaOuNaPresilha = dentroDoRetangulo(x, y, FOLHA) || dentroDoRetangulo(x, y, PRESILHA);
  const noVazado = dentroDoRetangulo(x, y, FURO_DA_PRESILHA, fator)
    || dentroDoRetangulo(x, y, LINHA_LONGA, fator)
    || dentroDoRetangulo(x, y, LINHA_CURTA, fator);

  return naFolhaOuNaPresilha && !noVazado;
}

/**
 * Desenha o ícone num quadrado de `tamanho` pixels, com suavização por supersampling.
 *
 * @param {number} tamanho lado, em pixels
 * @return {Uint8Array} RGBA, linha por linha, alfa direto (não pré-multiplicado)
 */
export function desenharIcone(tamanho) {
  const fator = fatorDeEspessura(tamanho);
  const pixels = new Uint8Array(tamanho * tamanho * 4);
  const subamostras = SUBAMOSTRAS_POR_LADO * SUBAMOSTRAS_POR_LADO;

  for (let linha = 0; linha < tamanho; linha += 1) {
    for (let coluna = 0; coluna < tamanho; coluna += 1) {
      let cobertura = 0;
      let vermelho = 0;
      let verde = 0;
      let azul = 0;
      for (let sy = 0; sy < SUBAMOSTRAS_POR_LADO; sy += 1) {
        for (let sx = 0; sx < SUBAMOSTRAS_POR_LADO; sx += 1) {
          const x = (coluna + ((sx + 0.5) / SUBAMOSTRAS_POR_LADO)) / tamanho;
          const y = (linha + ((sy + 0.5) / SUBAMOSTRAS_POR_LADO)) / tamanho;
          if (!dentroDoQuadrado(x, y)) {
            continue;
          }
          const cor = dentroDoTraco(x, y, fator) ? COR_DO_TRACO : COR_DO_FUNDO;
          cobertura += 1;
          vermelho += cor[0];
          verde += cor[1];
          azul += cor[2];
        }
      }
      const destino = ((linha * tamanho) + coluna) * 4;
      if (cobertura > 0) {
        pixels[destino] = Math.round(vermelho / cobertura);
        pixels[destino + 1] = Math.round(verde / cobertura);
        pixels[destino + 2] = Math.round(azul / cobertura);
        pixels[destino + 3] = Math.round((cobertura / subamostras) * 255);
      }
    }
  }

  return pixels;
}

const TABELA_CRC = (() => {
  const tabela = new Uint32Array(256);
  for (let n = 0; n < 256; n += 1) {
    let c = n;
    for (let k = 0; k < 8; k += 1) {
      c = (c & 1) !== 0 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
    }
    tabela[n] = c >>> 0;
  }

  return tabela;
})();

function crc32(bytes) {
  let c = 0xffffffff;
  for (const byte of bytes) {
    c = TABELA_CRC[(c ^ byte) & 0xff] ^ (c >>> 8);
  }

  return (c ^ 0xffffffff) >>> 0;
}

function pedaco(tipo, dados) {
  const comprimento = Buffer.alloc(4);
  comprimento.writeUInt32BE(dados.length, 0);
  const corpo = Buffer.concat([Buffer.from(tipo, 'latin1'), dados]);
  const crc = Buffer.alloc(4);
  crc.writeUInt32BE(crc32(corpo), 0);

  return Buffer.concat([comprimento, corpo, crc]);
}

/**
 * Codifica RGBA como PNG de 8 bits por canal (cor tipo 6), sem filtro.
 *
 * @param {number} tamanho lado do quadrado
 * @param {Uint8Array} rgba pixels de {@link desenharIcone}
 * @return {Buffer}
 */
export function codificarPng(tamanho, rgba) {
  const cabecalho = Buffer.alloc(13);
  cabecalho.writeUInt32BE(tamanho, 0);
  cabecalho.writeUInt32BE(tamanho, 4);
  cabecalho[8] = 8;
  cabecalho[9] = 6;

  const linhas = Buffer.alloc(tamanho * ((tamanho * 4) + 1));
  for (let linha = 0; linha < tamanho; linha += 1) {
    const inicio = linha * ((tamanho * 4) + 1);
    linhas[inicio] = 0;
    Buffer.from(rgba.buffer, rgba.byteOffset + (linha * tamanho * 4), tamanho * 4).copy(linhas, inicio + 1);
  }

  return Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
    pedaco('IHDR', cabecalho),
    pedaco('IDAT', deflateSync(linhas, { level: 9 })),
    pedaco('IEND', Buffer.alloc(0)),
  ]);
}

/**
 * Decodifica um PNG gerado por {@link codificarPng} (8 bits, RGBA, sem filtro), para os testes conferirem os pixels.
 *
 * @param {Buffer} png
 * @return {{tamanho: number, rgba: Uint8Array}}
 */
export function decodificarPng(png) {
  if (png.readUInt32BE(0) !== 0x89504e47) {
    throw new Error('Não é um PNG.');
  }
  let posicao = 8;
  let largura = 0;
  let altura = 0;
  const dados = [];
  while (posicao < png.length) {
    const comprimento = png.readUInt32BE(posicao);
    const tipo = png.toString('latin1', posicao + 4, posicao + 8);
    const corpo = png.subarray(posicao + 8, posicao + 8 + comprimento);
    if (tipo === 'IHDR') {
      largura = corpo.readUInt32BE(0);
      altura = corpo.readUInt32BE(4);
      if (corpo[8] !== 8 || corpo[9] !== 6) {
        throw new Error('Só PNG RGBA de 8 bits.');
      }
    } else if (tipo === 'IDAT') {
      dados.push(corpo);
    }
    posicao += 12 + comprimento;
  }
  if (largura !== altura) {
    throw new Error('O ícone é quadrado.');
  }
  const bruto = inflateSync(Buffer.concat(dados));
  const rgba = new Uint8Array(largura * altura * 4);
  for (let linha = 0; linha < altura; linha += 1) {
    const inicio = linha * ((largura * 4) + 1);
    if (bruto[inicio] !== 0) {
      throw new Error('Só linhas sem filtro.');
    }
    rgba.set(bruto.subarray(inicio + 1, inicio + 1 + (largura * 4)), linha * largura * 4);
  }

  return { tamanho: largura, rgba };
}

/**
 * Monta o contêiner ICO com uma entrada PNG por tamanho.
 *
 * @param {ReadonlyArray<number>} tamanhos
 * @return {Buffer}
 */
export function montarIco(tamanhos = TAMANHOS_DO_ICONE) {
  const imagens = tamanhos.map((tamanho) => codificarPng(tamanho, desenharIcone(tamanho)));
  const cabecalho = Buffer.alloc(6);
  cabecalho.writeUInt16LE(0, 0);
  cabecalho.writeUInt16LE(1, 2);
  cabecalho.writeUInt16LE(tamanhos.length, 4);

  const entradas = [];
  let deslocamento = 6 + (16 * tamanhos.length);
  tamanhos.forEach((tamanho, indice) => {
    const entrada = Buffer.alloc(16);
    entrada[0] = tamanho >= 256 ? 0 : tamanho;
    entrada[1] = tamanho >= 256 ? 0 : tamanho;
    entrada[2] = 0;
    entrada[3] = 0;
    entrada.writeUInt16LE(1, 4);
    entrada.writeUInt16LE(32, 6);
    entrada.writeUInt32LE(imagens[indice].length, 8);
    entrada.writeUInt32LE(deslocamento, 12);
    entradas.push(entrada);
    deslocamento += imagens[indice].length;
  });

  return Buffer.concat([cabecalho, ...entradas, ...imagens]);
}

export const CAMINHO_PADRAO_DO_ICONE = resolve(dirname(fileURLToPath(import.meta.url)), '..', 'src', 'Opusdom.Desktop.App', 'Recursos', 'icone.ico');

function principal(argv) {
  let saida = CAMINHO_PADRAO_DO_ICONE;
  for (let i = 0; i < argv.length; i += 1) {
    if (argv[i] === '--saida' && argv[i + 1] !== undefined) {
      saida = resolve(argv[i + 1]);
      i += 1;
    } else {
      console.error('Uso: node tools/gerar-icone.mjs [--saida <arquivo.ico>]');

      return 2;
    }
  }
  mkdirSync(dirname(saida), { recursive: true });
  const ico = montarIco();
  writeFileSync(saida, ico);
  console.log(`[gerar-icone] ${saida} (${ico.length} bytes, ${TAMANHOS_DO_ICONE.length} entradas: ${TAMANHOS_DO_ICONE.join(', ')})`);

  return 0;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  process.exit(principal(process.argv.slice(2)));
}
