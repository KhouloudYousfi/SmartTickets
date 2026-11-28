import fs from 'node:fs/promises';
import path from 'node:path';
import process from 'node:process';
import { chromium } from 'playwright';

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

const browserCandidates = [
  process.env.PDF_BROWSER_PATH,
  process.env.LOCALAPPDATA && path.join(process.env.LOCALAPPDATA, 'Google', 'Chrome', 'Application', 'chrome.exe'),
  'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
  'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
].filter(Boolean);
let executablePath;
for (const candidate of browserCandidates) {
  try {
    await fs.access(candidate);
    executablePath = candidate;
    break;
  } catch {
    // Try the next system browser candidate.
  }
}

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
  await page.locator('.report-print-document .report-page-number').first().waitFor({ state: 'attached', timeout: 30_000 }).catch(() => undefined);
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
  await page.pdf({
    path: output,
    format: 'A4',
    printBackground: true,
    preferCSSPageSize: true,
    displayHeaderFooter: false,
    margin: { top: '0', right: '0', bottom: '0', left: '0' },
  });

  const stat = await fs.stat(output);
  console.log(`PDF generated: ${output} (${stat.size} bytes)`);
} finally {
  await browser.close();
}
