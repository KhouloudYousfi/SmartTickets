import assert from 'node:assert/strict';
import { inflateSync } from 'node:zlib';
import { after, before, test } from 'node:test';
import { chromium } from 'playwright';
import { createReportPdfOptions, resolveReportPdfBrowserPath } from './report-pdf-support.mjs';

let browser;

before(async () => {
  browser = await chromium.launch({
    headless: true,
    executablePath: await resolveReportPdfBrowserPath(),
  });
});

after(async () => {
  await browser?.close();
});

for (const expectedPages of [1, 3]) {
  test(`prints correct footer counters on a ${expectedPages}-page PDF`, async () => {
    const page = await browser.newPage();
    try {
      const sections = Array.from({ length: expectedPages }, (_, index) => {
        const pageType = index === 0 ? 'cover' : index === 1 ? 'toc' : 'interior';
        const pageBreak = index === 0 ? '' : ' style="break-before:page"';
        return `<section class="${pageType}"${pageBreak}>Fixture page ${index + 1}</section>`;
      }).join('');
      await page.setContent(`<style>
        @page{size:A4 portrait;margin:0}
        @page cover{size:A4 portrait;margin:0;@bottom-right{content:none}@bottom-center{content:none}}
        @page toc{size:A4 portrait;margin:0;@bottom-right{content:none}@bottom-center{content:none}}
        body{margin:0}section{height:240mm}.cover{page:cover}.toc{page:toc}
      </style>${sections}`);

      const pdf = await page.pdf(createReportPdfOptions());
      assert.equal(countPdfPages(pdf), expectedPages);

      const extractedText = extractPdfText(pdf);
      for (let pageNumber = 1; pageNumber <= expectedPages; pageNumber += 1) {
        assert.ok(
          extractedText.includes(`Page ${pageNumber} / ${expectedPages}`),
          `Expected page ${pageNumber} to be numbered out of ${expectedPages}.`,
        );
      }
    } finally {
      await page.close();
    }
  });
}

function countPdfPages(pdf) {
  return (pdf.toString('latin1').match(/\/Type\s*\/Page\b/g) ?? []).length;
}

function extractPdfText(pdf) {
  const raw = pdf.toString('latin1');
  const objects = new Map(
    [...raw.matchAll(/(\d+)\s+0\s+obj([\s\S]*?)endobj/g)]
      .map((match) => [Number(match[1]), match[2]]),
  );
  const fontMaps = [...objects.values()]
    .map((object) => {
      const reference = object.match(/\/ToUnicode\s+(\d+)\s+0\s+R/);
      return reference ? decodeCharacterMap(readStream(objects.get(Number(reference[1])))) : null;
    })
    .filter((fontMap) => fontMap?.size);
  const text = [];

  for (const object of objects.values()) {
    if (!object.includes('stream')) continue;
    const stream = readStream(object);
    if (!/\bTj\b/.test(stream)) continue;

    for (const fontMap of fontMaps) {
      const decoded = [...stream.matchAll(/<([0-9A-Fa-f]+)>\s*Tj/g)]
        .map((match) => decodeGlyphs(match[1], fontMap))
        .join('');
      if (decoded.includes('Page')) text.push(decoded);
    }
  }

  return text.join('\n');
}

function readStream(object = '') {
  const match = object.match(/stream\r?\n([\s\S]*?)\r?\nendstream/);
  if (!match) return '';

  const dictionary = object.slice(0, object.indexOf('stream'));
  const bytes = Buffer.from(match[1], 'latin1');
  try {
    return (dictionary.includes('/FlateDecode') ? inflateSync(bytes) : bytes).toString('latin1');
  } catch {
    return '';
  }
}

function decodeCharacterMap(cmap) {
  const characters = new Map();
  for (const block of cmap.matchAll(/\d+\s+beginbfchar([\s\S]*?)endbfchar/g)) {
    for (const pair of block[1].matchAll(/<([0-9A-Fa-f]{4})>\s*<([0-9A-Fa-f]+)>/g)) {
      characters.set(pair[1].toUpperCase(), decodeUnicode(pair[2]));
    }
  }
  for (const block of cmap.matchAll(/\d+\s+beginbfrange([\s\S]*?)endbfrange/g)) {
    for (const range of block[1].matchAll(/<([0-9A-Fa-f]{4})>\s*<([0-9A-Fa-f]{4})>\s*<([0-9A-Fa-f]{4})>/g)) {
      for (let code = Number.parseInt(range[1], 16), unicode = Number.parseInt(range[3], 16);
        code <= Number.parseInt(range[2], 16);
        code += 1, unicode += 1) {
        characters.set(code.toString(16).padStart(4, '0').toUpperCase(), String.fromCharCode(unicode));
      }
    }
  }
  return characters;
}

function decodeUnicode(hex) {
  let value = '';
  for (let index = 0; index < hex.length; index += 4) {
    value += String.fromCharCode(Number.parseInt(hex.slice(index, index + 4), 16));
  }
  return value;
}

function decodeGlyphs(hex, fontMap) {
  let value = '';
  const normalized = hex.toUpperCase();
  for (let index = 0; index < normalized.length; index += 4) {
    value += fontMap.get(normalized.slice(index, index + 4)) ?? '';
  }
  return value;
}
