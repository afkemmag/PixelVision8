// Builds a single offline PDF of the Docs/ wiki, following the order in Docs/_Sidebar.md.
//
// Markdown is rendered with `marked` and printed with `puppeteer-core`, which drives an
// installed Chrome, Chromium or Edge instead of downloading one. Set CHROME_PATH (or
// PUPPETEER_EXECUTABLE_PATH) to choose a specific browser, and DOCS_CHROME_NO_SANDBOX=1 where
// Chrome's sandbox is unavailable.

const gulp = require('gulp');
const fs = require('node:fs');
const path = require('node:path');
const { fileURLToPath, pathToFileURL } = require('node:url');

const docsDir = path.resolve('Docs');
const markdownFile = 'Releases/Source/docs.md';
const htmlFile = 'Releases/Source/docs.html';
const pdfFile = 'Releases/Final/docs.pdf';

function findDocPage(name) {
  const wanted = (name + '.md').toLowerCase();
  // Sidebar links are lowercase wiki slugs; some files are not (e.g. Introduction.md).
  return fs.readdirSync(docsDir).find(file => file.toLowerCase() === wanted);
}

// Each wiki page becomes an h2 chapter, so push the page's own headings below it (h3+).
// Fenced code blocks are left alone so `#` comments in samples are not touched.
function demoteHeadings(text) {
  let fenced = false;
  return text.split(/\r?\n/).map(line => {
    if (/^\s*(```|~~~)/.test(line)) fenced = !fenced;
    if (fenced) return line;
    return line.replace(/^(#{1,6})(?=\s)/, hashes => '#'.repeat(Math.min(6, Math.max(3, hashes.length + 1))));
  }).join('\n');
}

gulp.task('docs-concatenate-markdown', function (cb) {
  const imagesUrl = pathToFileURL(path.join(docsDir, 'images')).href + '/';
  const lines = fs.readFileSync(path.join(docsDir, '_Sidebar.md'), 'utf8').split(/\r?\n/);
  lines.splice(1, 0, '* [About](Home)');

  const missing = [];
  const missingImages = [];
  let markdown = '';
  for (const line of lines) {
    // Sidebar section headings ("## API") become top-level parts of the book.
    const section = /^#+\s+(.+)$/.exec(line);
    if (section) {
      markdown += '# ' + section[1].trim() + '\n\n';
      continue;
    }

    const link = /^\* \[(.+?)\]\(([^)]+)\)/.exec(line);
    if (!link) continue; // Unlinked "coming soon" entries.

    const page = findDocPage(link[2]);
    if (!page) {
      missing.push(link[2]);
      continue;
    }

    const text = fs.readFileSync(path.join(docsDir, page), 'utf8');
    // Point Markdown and inline <img> image paths at Docs/images. Some pages use `Images/`,
    // which only resolves on case-insensitive file systems, so match case-insensitively.
    const withImages = text.replace(/(\]\(\s*<?|src=["'])images\//gi, '$1' + imagesUrl);
    for (const [, image] of withImages.matchAll(/(?:\]\(\s*<?|src=["'])(file:[^)\s>"']+)/g)) {
      if (!fs.existsSync(fileURLToPath(image))) missingImages.push(page + ': ' + path.relative(docsDir, fileURLToPath(image)));
    }
    markdown += '## ' + link[1] + '\n\n' + demoteHeadings(withImages) + '\n\n';
  }

  if (missing.length)
    console.warn('Skipped sidebar pages with no Markdown file: ' + missing.join(', '));
  if (missingImages.length)
    console.warn('Images referenced by the docs but missing on disk:\n  ' + missingImages.join('\n  '));

  fs.mkdirSync(path.dirname(markdownFile), { recursive: true });
  fs.writeFile(markdownFile, markdown, cb);
});

function findBrowser() {
  const configured = process.env.CHROME_PATH || process.env.PUPPETEER_EXECUTABLE_PATH;
  if (configured) return configured;

  const env = process.env;
  const candidates = {
    win32: [env.ProgramFiles, env['ProgramFiles(x86)'], env.LOCALAPPDATA].filter(Boolean).flatMap(root => [
      path.join(root, 'Google/Chrome/Application/chrome.exe'),
      path.join(root, 'Microsoft/Edge/Application/msedge.exe'),
    ]),
    darwin: [
      '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
      '/Applications/Chromium.app/Contents/MacOS/Chromium',
      '/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge',
    ],
    linux: [
      '/usr/bin/google-chrome', '/usr/bin/google-chrome-stable', '/usr/bin/chromium',
      '/usr/bin/chromium-browser', '/usr/bin/microsoft-edge',
    ],
  }[process.platform] || [];

  const found = candidates.find(file => fs.existsSync(file));
  if (!found)
    throw new Error('No Chrome, Chromium or Edge found to print the docs PDF. Set CHROME_PATH to a browser executable.');
  return found;
}

gulp.task('docs-build-pdf', async function () {
  const { marked } = await import('marked');
  const puppeteer = (await import('puppeteer-core')).default;

  const body = marked.parse(fs.readFileSync(markdownFile, 'utf8'), { gfm: true });
  const html = `<!doctype html>
<html><head><meta charset="utf-8"><title>Pixel Vision 8</title>
<style>
  body { font-family: system-ui, sans-serif; font-size: 11pt; line-height: 1.45; }
  h1, h2, h3 { break-after: avoid; }
  /* New page per part (h1) and per wiki page (h2), but not between a part and its first page. */
  h1, h2 { break-before: page; }
  h1:first-child, h1 + h2 { break-before: auto; }
  h1 { font-size: 22pt; }
  pre, table, img { break-inside: avoid; }
  img { max-width: 100%; max-height: 4.5in; image-rendering: pixelated; }
  pre, code { font-family: ui-monospace, Consolas, monospace; font-size: 9pt; }
  pre { white-space: pre-wrap; background: #f4f4f4; padding: 8px; }
  table { border-collapse: collapse; }
  th, td { border: 1px solid #ccc; padding: 4px 6px; }
</style></head>
<body>${body}</body></html>`;
  fs.writeFileSync(htmlFile, html);
  fs.mkdirSync(path.dirname(pdfFile), { recursive: true });

  // Chrome's sandbox cannot start as root, nor on hosts that block unprivileged user namespaces
  // (e.g. Ubuntu 24.04 CI runners); DOCS_CHROME_NO_SANDBOX=1 opts out explicitly there.
  const isRoot = typeof process.getuid === 'function' && process.getuid() === 0;
  const args = isRoot || process.env.DOCS_CHROME_NO_SANDBOX === '1' ? ['--no-sandbox'] : [];
  const browser = await puppeteer.launch({ executablePath: findBrowser(), headless: true, args });
  try {
    const page = await browser.newPage();
    await page.goto(pathToFileURL(path.resolve(htmlFile)).href, { waitUntil: 'load' });
    await page.pdf({
      path: pdfFile,
      format: 'Letter',
      printBackground: true,
      margin: { top: '0.6in', bottom: '0.6in', left: '0.6in', right: '0.6in' },
    });
  } finally {
    await browser.close();
  }
});

gulp.task('build-docs', gulp.series('docs-concatenate-markdown', 'docs-build-pdf'));
