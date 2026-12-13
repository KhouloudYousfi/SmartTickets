import fs from 'node:fs/promises';
import path from 'node:path';
import process from 'node:process';

export async function resolveReportPdfBrowserPath() {
  const candidates = [
    process.env.PDF_BROWSER_PATH,
    process.env.LOCALAPPDATA && path.join(process.env.LOCALAPPDATA, 'Google', 'Chrome', 'Application', 'chrome.exe'),
    'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
  ].filter(Boolean);

  for (const candidate of candidates) {
    try {
      await fs.access(candidate);
      return candidate;
    } catch {
      continue;
    }
  }

  return undefined;
}

export function createReportPdfOptions() {
  return {
    format: 'A4',
    printBackground: true,
    preferCSSPageSize: true,
    displayHeaderFooter: true,
    headerTemplate: '<div></div>',
    footerTemplate: '<div style="width:100%;text-align:right;padding-right:12mm;font:8pt Arial,sans-serif;color:#5E544A;">Page <span class="pageNumber"></span> / <span class="totalPages"></span></div>',
    margin: { top: '0', right: '0', bottom: '12mm', left: '0' },
  };
}
