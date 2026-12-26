// The rule of the site's film (site/js/film.js): never two things over each other, but what is meant to be (the film on
// its screen, the player's subtitles). Holds the shot at every fiftieth of a screen, then plays it forwards, backwards
// and in jumps at several speeds, on every shape of screen, in both languages, and names each pair that touches, with
// when and by how much. Also fails on a script error, a missing file or a page wider than its window.
//   node tools/site/build.mjs 0.0.0 dist/site && PLAYWRIGHT=<.../playwright/index.mjs> node tools/site/check.mjs [dist/site] [WxH ...]
// WxH-L: a phone whose browser bars hide L pixels of its height until the page is scrolled.
import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import { extname, join, normalize } from 'node:path';

const { chromium } = await import(process.env.PLAYWRIGHT ?? 'playwright');
const [folder = 'dist/site', ...asked] = process.argv.slice(2);
const sizes = (asked.length ? asked : ['1990x1130', '1440x900', '1200x609', '1024x768', '768x700', '683x620', '844x390', '820x1180', '430x932', '402x800-90', '390x745-81', '390x844', '375x620-67', '360x700-56'])
  .map(size => size.split(/[x-]/).map(Number));
const types = { '.html': 'text/html; charset=utf-8', '.css': 'text/css', '.js': 'text/javascript', '.svg': 'image/svg+xml', '.webp': 'image/webp', '.jpg': 'image/jpeg', '.png': 'image/png', '.woff2': 'font/woff2' };
const server = createServer(async (request, response) => {
  const path = normalize(decodeURIComponent(new URL(request.url, 'http://site').pathname));
  try {
    const body = await readFile(join(folder, path.endsWith('/') ? `${path}index.html` : path));
    response.writeHead(200, { 'content-type': types[extname(path) || '.html'] ?? 'application/octet-stream' }).end(body);
  } catch { response.writeHead(404).end(); }
});
await new Promise(done => server.listen(0, '127.0.0.1', done));
const address = `http://127.0.0.1:${server.address().port}`;

/** In the page: every pair of things that touch while they are both seen. */
function touching() {
  const stage = document.getElementById('stage');
  const [width, height] = [stage.clientWidth, stage.clientHeight];
  const $ = selector => document.querySelector(selector);
  const seen = element => {
    const style = getComputedStyle(element);
    return style.display !== 'none' && style.visibility !== 'hidden' && Number(style.opacity) > 0.02;
  };
  const things = [
    ...[...document.querySelectorAll('.phone')].map((e, n) => [`phone ${n}`, e, 2]),
    ...[...document.querySelectorAll('.name')].map((e, n) => [`name ${n}`, e, 0]),
    ...[...document.querySelectorAll('.friend')].map((e, n) => [`friend ${n}`, e, 0]),
    ['monitor', $('#monitor b'), 0], ['stand', $('#monitor i'), 0], ['Mac', $('#mac'), 0], ['who', $('#who'), 0], ['mark', $('#mark'), 4],
    ['title', $('h1'), 4], ['text under the title', $('.more'), 0],
    ...[...document.querySelectorAll('#lines p')].map((e, n) => [`line ${n}`, e, 3, e.classList.contains('up')]),
  ];
  const player = [['tracks', $('#tracks'), 0], ['film’s title', $('#player .title'), 0], ['time', $('#player .time'), 0]];
  const found = {};
  const look = t => {
    const boxes = [];
    const add = (name, element, inset, low = height) => {
      for (let e = element; e !== stage; e = e.parentElement) if (!seen(e)) return;
      const r = element.getBoundingClientRect();
      const box = { name, l: Math.max(0, r.left + inset), t: Math.max(0, r.top + inset), r: Math.min(width, r.right - inset), b: Math.min(low, r.bottom - inset) };
      if (box.r - box.l > 1 && box.b - box.t > 1) boxes.push(box);
    };
    // What is under the black at the foot of the Movies page is not seen.
    const black = seen($('#floor')) ? parseFloat($('#floor').style.getPropertyValue('--to')) : height;
    [...$('#posters').children].forEach((e, n) => add(`poster ${n}`, e, 4, black));
    for (const [name, element, inset, subtitle] of things) if (!subtitle || t < 6.3) add(name, element, inset);
    if (t < 6.3) for (const [name, element, inset] of player) add(name, element, inset);
    boxes.forEach((a, n) => {
      for (const b of boxes.slice(n + 1)) {
        const [w, h] = [Math.min(a.r, b.r) - Math.max(a.l, b.l), Math.min(a.b, b.b) - Math.max(a.t, b.t)];
        if (w <= 1 || h <= 1 || (a.name === 'monitor' && b.name === 'stand')) continue;
        const pair = found[`${a.name} × ${b.name}`] ??= { from: t, to: t, by: 0 };
        pair.from = Math.min(pair.from, t);
        pair.to = Math.max(pair.to, t);
        pair.by = Math.max(pair.by, Math.round(Math.min(w, h)));
      }
    });
  };
  const { length, hold } = globalThis.oneTake;
  let clock = 2;
  const at = t => { hold(t, clock += 1 / 60); look(t); };
  // Held: a second passes at each place, everything that fades has faded.
  for (let t = 0; t <= length + 0.001; t += 0.02) { hold(t, clock += 0.6); look(t); }
  // Played, in screens per second.
  for (const speed of [0.8, 2.5, 6, 12]) {
    const frames = Math.ceil(length / speed * 60);
    for (let n = 0; n <= frames; n++) at(Math.min(length, n * speed / 60));
    for (let n = 0; n <= frames; n++) at(Math.max(0, length - n * speed / 60));
  }
  // Thrown here and there, as the page follows the wheel; the same places at each run.
  let seed = 7, t = 6;
  for (let n = 0; n < 60; n++) {
    const goal = (seed = seed * 16807 % 2147483647) / 2147483647 * length;
    for (let frame = 0; frame < 30; frame++) at(t = Math.abs(goal - t) > 2.6 ? goal : t + (goal - t) * (1 - Math.exp(-8 / 60)));
  }
  const wide = document.documentElement.scrollWidth - innerWidth;
  if (wide > 0) found['the page and its window'] = { from: 0, to: length, by: wide };
  // The page clips what goes past its edge instead of scrolling: the opening's buttons are measured one by one.
  hold(0, clock += 0.6);
  for (const link of document.querySelectorAll('#hero a')) {
    const past = Math.round(link.getBoundingClientRect().right - width);
    if (seen(link) && link.offsetWidth && past > 0) found[`“${link.textContent.trim()}” and the edge of the window`] = { from: 0, to: 0, by: past };
  }
  return Object.entries(found).map(([pair, { from, to, by }]) => `${pair}, ${from.toFixed(2)} to ${to.toFixed(2)}, ${by}px`);
}

const browser = await chromium.launch();
let failed = false;
await Promise.all(['/', '/fr/'].map(async language => {
  for (const [width, height, low = 0] of sizes) {
    // As a PC: the longest button, and the link to the other devices beside it.
    const page = await browser.newPage({ viewport: { width, height }, userAgent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64)' });
    const problems = [];
    if (low) await page.addInitScript(hidden => document.addEventListener('readystatechange', () => document.documentElement.style.setProperty('--low', `${hidden}px`)), low);
    page.on('pageerror', error => problems.push(error.message));
    page.on('console', message => { if (message.type() === 'error') problems.push(message.text()); });
    page.on('response', response => { if (response.status() >= 400) problems.push(`${response.status()} ${response.url()}`); });
    await page.goto(address + language, { waitUntil: 'networkidle' });
    await page.evaluate(() => document.fonts.ready);
    problems.push(...await page.evaluate(touching));
    failed ||= problems.length > 0;
    console.log(`${problems.length ? '✗' : '✓'} ${language} ${width}×${height}${low ? ` (${low} hidden)` : ''}${problems.map(p => `\n    ${p}`).join('')}`);
    await page.close();
  }
}));
await browser.close();
server.close();
process.exit(failed ? 1 : 0);
