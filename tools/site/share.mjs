// The cards shown where a link to the site is shared (site/img/share.jpg, share-en.jpg and invite-en.jpg, 1200 × 630):
// the first screen of the site itself, with its name and its title alone. Run it after a change of the posters, the
// title or tools/site/images.py.
//   PLAYWRIGHT=<.../playwright/index.mjs> node tools/site/share.mjs
import { createServer } from 'node:http';
import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import { extname, join, normalize } from 'node:path';

const { chromium } = await import(process.env.PLAYWRIGHT ?? 'playwright');
const cards = [
  ['share-en.jpg', '/'],
  ['share.jpg', '/fr/'],
  // A friend's invite or a home link (site/join, site/home): the same card for every link, the link itself never sent.
  ['invite-en.jpg', '/', '<b>You’re invited</b><br>to watch.'],
];
const types = { '.html': 'text/html; charset=utf-8', '.css': 'text/css', '.js': 'text/javascript', '.svg': 'image/svg+xml', '.webp': 'image/webp', '.woff2': 'font/woff2' };
const server = createServer((request, response) => {
  const path = normalize(decodeURIComponent(new URL(request.url, 'http://site').pathname));
  try {
    const body = readFileSync(join('site', path.endsWith('/') ? `${path}index.html` : path));
    response.writeHead(200, { 'content-type': types[extname(path) || '.html'] ?? 'application/octet-stream' }).end(body);
  } catch { response.writeHead(404).end(); }
});
await new Promise(done => server.listen(0, '127.0.0.1', done));

const browser = await chromium.launch();
const context = await browser.newContext({ viewport: { width: 1200, height: 630 }, bypassCSP: true });
for (const [file, path, title] of cards) {
  const page = await context.newPage();
  await page.goto(`http://127.0.0.1:${server.address().port}${path}`, { waitUntil: 'networkidle' });
  await page.addStyleTag({ content: '#bar nav, .more { display: none !important; } #bar { padding: 30px 48px; } .brand { font-size: 34px !important; } .brand img { width: 44px !important; height: 44px !important; } #stage > #hero { left: 48px; bottom: 40px; } h1 { font-size: 118px !important; }' });
  await page.evaluate(async html => {
    if (html) document.querySelector('h1').innerHTML = html;
    await document.fonts.ready;
    dispatchEvent(new Event('resize'));
    globalThis.oneTake.hold(0, 2);
    await Promise.all([...document.querySelectorAll('#posters img')].map(img => img.decode()));
  }, title);
  await page.screenshot({ path: `site/img/${file}`, type: 'jpeg', quality: 86 });
  await page.close();
}
await browser.close();
server.close();

// Discord, Slack and the others keep a card by its address, for weeks: each page names its card with the card's own
// fingerprint, a new address as soon as the card changes.
for (const [page, file] of [['site/fr/index.html', 'share.jpg'], ['site/index.html', 'share-en.jpg'], ['site/join/index.html', 'invite-en.jpg'], ['site/home/index.html', 'invite-en.jpg']]) {
  const version = createHash('sha256').update(readFileSync(`site/img/${file}`)).digest('hex').slice(0, 10);
  const before = readFileSync(page, 'utf8');
  const after = before.replace(new RegExp(`/img/${file.replace('.', '\\.')}(\\?v=[0-9a-f]+)?"`), `/img/${file}?v=${version}"`);
  if (after === before && !before.includes(`/img/${file}?v=${version}"`)) throw new Error(`No og:image for ${file} in ${page}`);
  writeFileSync(page, after);
}
