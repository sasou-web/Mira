// The installer's pictures (installer/images), white on black for a light Windows and black on white for a dark one, at
// each scale Windows offers, so that none is stretched: "side", Mira's m larger than the panel and cut by its edges
// (202 x 432 at 100 %), and "mark", Mira's icon with a little room around it (58 x 58), for the uninstaller and the
// contrast themes. Run it after a change of src/Mira.Desktop/Assets/mira.svg or of the panel's width in installer/Mira.iss.
//   PLAYWRIGHT=<.../playwright/index.mjs> node tools/installer-images.mjs
import { readFileSync } from 'node:fs';

const { chromium } = await import(process.env.PLAYWRIGHT ?? 'playwright');
const [plate, stroke] = [...readFileSync('src/Mira.Desktop/Assets/mira.svg', 'utf8').matchAll(/ d="([^"]+)"/g)].map(m => m[1]);
const m = ink => `<path fill="none" stroke="${ink}" stroke-width="2.65" stroke-linecap="round" stroke-linejoin="round" d="${stroke}"/>`;
const pictures = {
  side: [202, 432, (ground, ink) => `<svg viewBox="0 0 202 432"><rect width="202" height="432" fill="${ground}"/><g transform="translate(-91 118) scale(21.5)">${m(ink)}</g></svg>`],
  mark: [58, 58, (ground, ink) => `<svg viewBox="-2.5 -2.5 29 29"><path fill="${ground}" d="${plate}"/>${m(ink)}</svg>`],
};
const [night, paper] = ['#101013', '#f5f5f7'];
const browser = await chromium.launch();
for (const [name, [width, height, draw]] of Object.entries(pictures)) for (const [theme, ground, ink] of [['light', night, paper], ['dark', paper, night]]) for (const scale of [100, 125, 150, 175, 200, 250]) {
  const page = await browser.newPage({ viewport: { width: Math.round(width * scale / 100), height: Math.round(height * scale / 100) } });
  await page.setContent(`<!doctype html><style>body{margin:0}svg{display:block;width:100vw;height:100vh}</style>${draw(ground, ink)}`);
  await page.screenshot({ path: `installer/images/${name}-${theme}-${scale}.png`, omitBackground: true });
  await page.close();
}
await browser.close();
