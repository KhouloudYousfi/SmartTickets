import fs from 'node:fs/promises';
import path from 'node:path';
import process from 'node:process';
import { chromium } from 'playwright';
import { createReportPdfOptions, resolveReportPdfBrowserPath } from './report-pdf-support.mjs';

function argument(name, fallback) {
  const index = process.argv.indexOf(`--${name}`);
  return index >= 0 ? process.argv[index + 1] : fallback;
}

const url = argument('url', 'http://localhost:5173/analytics/report');
const output = path.resolve(argument('output', 'Rapport_Decisionnel_Intelligent.pdf'));
const storageState = argument('storage-state');

if (!storageState) {
  throw new Error('Missing --storage-state. Export an authenticated Playwright storage state before generating the PDF.');
}

const executablePath = await resolveReportPdfBrowserPath();
const browser = await chromium.launch({ headless: true, executablePath });
try {
  const context = await browser.newContext({
    storageState: path.resolve(storageState),
    viewport: { width: 1440, height: 1024 },
    deviceScaleFactor: 1,
  });
  const page = await context.newPage();
  await page.goto(url, { waitUntil: 'domcontentloaded' });
  await page.waitForTimeout(1500);

  if (page.url().includes('/login')) {
    throw new Error('The supplied storage state is not authenticated; the report route redirected to /login.');
  }

  await page.locator('button', { hasText: 'Imprimer / Enregistrer en PDF' }).waitFor({ state: 'visible', timeout: 30_000 });
  await page.evaluate(() => {
    window.print = () => undefined;
  });
  await page.getByRole('button', { name: 'Imprimer / Enregistrer en PDF' }).click();
  await page.waitForTimeout(250);
  await page.emulateMedia({ media: 'print' });
  await page.locator('.report-print-document').waitFor({ state: 'visible', timeout: 30_000 });
  await page.evaluate(async () => {
    await document.fonts.ready;
    await Promise.all([...document.images].map((image) => image.complete
      ? Promise.resolve()
      : new Promise((resolve) => {
        image.addEventListener('load', resolve, { once: true });
        image.addEventListener('error', resolve, { once: true });
      })));
  });
  const exportState = await page.evaluate(() => ({
    printMode: document.documentElement.classList.contains('report-exporting'),
    shellHeaderVisible: [...document.querySelectorAll('.report-print-layout > .relative > header')].some((element) => getComputedStyle(element).display !== 'none'),
    sidebarVisible: [...document.querySelectorAll('.report-print-layout aside')].some((element) => getComputedStyle(element).display !== 'none'),
    printDocumentVisible: getComputedStyle(document.querySelector('.report-print-document')).display !== 'none',
  }));
  if (!exportState.printMode || exportState.shellHeaderVisible || exportState.sidebarVisible || !exportState.printDocumentVisible) {
    throw new Error(`The button did not prepare an isolated print document: ${JSON.stringify(exportState)}`);
  }
  await page.pdf({ path: output, ...createReportPdfOptions() });

  const stat = await fs.stat(output);
  console.log(`PDF generated: ${output} (${stat.size} bytes)`);
} finally {
  await browser.close();
}
