// What a release's banner shows (tools/banner/banner.mjs), read from tools/banner/scenes.json and the version's entry
// of src/Mira.Core/WhatsNew.json (its English). Read by banner.yml (whether Mira for Windows, Mac or iPhone must be
// captured):
//   node tools/banner/plan.mjs <x.y.z>   → lines « template=… », « windows=true|false », « mac=… », « iphone=… »
//
// Two templates: « announce » (every patch, x.y.z with z > 0, from 0.9.20) and « lineup » (x.y.0); "template" in the
// entry forces one. Kept for their entries only: « closeup » (an entry with a "point" or a "title", 0.9.13 to 0.9.19;
// ogsas chose « L'annonce » instead on 2026-12-04, /mnt/project-files/banniere-release/propositions-2026-12-04/annonce/)
// and « film » (an entry with a "band", 0.9.7 to 0.9.12; « Gros plan » chosen instead on 2026-11-15).
//
// announce (« L'annonce »): read in one second, even 400 px wide (a Discord or a phone preview): Mira, an « UPDATE »
// pill, the version in 92 px, « WHAT'S NEW » and up to three lines in 25 px; on the right a whole window of Mira (its
// left edge and its rail in, it runs out past the banner's right edge), lit by a soft glow of the release's film.
//   "0.9.20": { "film": "suzume", "shot": "windows-home", "news": ["A Random button", "The chapter list in the player"] }
//   - shot: a window that shows pictures (posters, episodes, Home): one of ANNOUNCE.shots, never Settings, Downloads
//     nor a page of text (ogsas, 2026-12-04: the mock-ups on Settings and Downloads looked dull). From PAGES.from
//     (0.9.24) windows-film by default: the page of the release's own film (PAGES below), which windows-player and
//     windows-mini play too (banner.yml gives it to the gallery: « page= » of this script); before, windows-home.
//   - news: the lines, one to three, each on one line (banner.mjs refuses a longer one: write it shorter, never a
//     smaller text); by default the English titles of the version's first three points.
//   - film: on a page (PAGES.shots, from 0.9.24) one of PAGES.titles, never one of the last PAGES.recent banners', by
//     default the one shown longest ago: leave it out. Otherwise as closeup's (a title of the banners' library), else the version's own. Its glow must have a colour (HUES:
//     no grey film) and a hue at least ANNOUNCE.hue degrees from the release before's: never twice the same blue.
//   - glow: { "bright": 1.15, "vivid": 1.5 } as closeup's.
//   The guards of every release (#568): never the same screen as the release before (what it cut from it), never the
//   same film twice in a row. Look at the drawn banner before taking it (banniere-regles): the window's posters whole
//   and its rail lit on its page, the account's real photo.
//
// closeup (« Gros plan »): one news, one real thing of the app whole and readable on the right, lit by a soft glow of
// the release's film; on the left Mira, the version and its date, the point's English title set large, its text below,
// and at the bottom « Also » with the other points' titles. scenes.json, one entry per version:
//   "0.9.13": { "film": "blade-runner-2049", "point": 1, "shot": "windows-player", "at": [530, 150], "size": [910, 730], "scale": 0.62 }
//   - film: a title of the banners' library (tools/banner/media.sh, its folder's name without the year, in lower case,
//     words joined by « - »: « howl-s-moving-castle »), else the version's own (FNV-1a), never the one of the release
//     before. Only its colours show: its backdrop (still-<film>.jpg of stills.mjs) blurred into a glow.
//   - point: the point of WhatsNew.json (from 1) the banner is about: its en.title is the title, its en.text the text
//     under it (« say » shortens it by hand: four lines at most), the other points' titles go to « Also » (« also »
//     by hand: a list, [] for none; those that do not fit on the line are left out, the first ones kept).
//     « title » writes the title by hand.
//   - shot: "windows-<screen>", "mac-<screen>" or "iphone-<screen>" (SHOTS below); at: the thing's top left in the
//     app's units (the capture's pixels ÷ 2, ÷ 3 for the iPhone); size: [width, height] in the same units; scale:
//     banner pixels per unit (0.45 to 1.5). It must fit 636 × 500 banner pixels; it sits centred between x = 500 and
//     1136 (« right »: its distance to the right edge instead), centred in height. « radius »: its corners (18).
//     Mac: the traffic lights drawn when it starts at [0, 0]; iPhone: its corners and Dynamic Island.
//   - glow: { "bright": 1.3, "vivid": 1.7 } the film's glow, brighter or more saturated for a dark film.
//   - no shot (a release of fixes only): Mira for Windows' Home, whole.
//   Every release its own banner (ogsas, 2026-11-14): the thing shown never cuts more than half of what the release
//   before cut from the same screen (its entry is kept for this: never prune the latest one), never Home twice in a row,
//   never the same film twice in a row. The newest version of WhatsNew.json must have its entry (plan.test.mjs, ci.yml).
//   What the thing shows must look finished (ogsas, 2026-11-18, after the first try of 0.9.13): every title whole, never
//   cut by « … » (pick a shorter one: a saga named « Mad Max Collection », not « Spider-Man: Spider-Verse Collection »);
//   its space filled (four titles or more in a row, never a half-empty page); the account's real photo, never its bare
//   initial (tools/gallery/setup.mjs gives it one); the rail lit on the page the thing belongs to. Look at the drawn
//   banner before taking it, and change the capture (tools/banner/media.sh, the gallery) rather than the crop when it fails.
//   And, from 0.9.13's banner (kept as it was by ogsas): a window shown whole (its close button in), framed tight enough
//   that no empty slot is left and the posters are large; the account's photo readable when it shows (simple and
//   contrasted, or a crop that shows it); the point's text names only what the image shows (« say » rewrites it).
//
// film (0.9.7 to 0.9.12): the release's film at the top right, melting into black as Mira shows a title; the version,
// its date and its sentence on the left (en.summary cut at its first comma: the start in bold); below, a band of real
// pieces of screens side by side, each under the English title of its point:
//   "0.9.7": { "film": "spider-verse", "band": [{ "point": 1, "shot": "windows-subtitles", "at": [109, 34], "scale": 1, "width": 284 }, …] }
//   - film: a film with its place in FILMS below. point: the caption (or "caption" by hand). at, scale (0.45 to 1.2),
//     width (banner pixels): pieces start at x = 56, 16 apart, and must reach x = 1144. No band: Windows' Home.
// lineup: the version and its summary over the film, Mira for Windows, Mac and iPhone in front of it.
//   "lineup": { "lead", "focus"?, "back", "phone" } the window in front (focus: [x, y, w, h] in fractions of it, lit),
//   the one behind and the phone; windows-home, mac-films and iphone-home by default.
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
export const platformOf = (shot) => /^(windows|mac|iphone)-/.exec(shot ?? '')?.[1] ?? null;

// The screens each gallery captures. For a banner only: the films' filters open, Invincible's missing episodes at
// their place (tools/web/fake-tvdb) and, on Windows, the mini-player out against the right edge over Home, the player
// whole (paused, its controls shown) and the Downloads page at rest (« Régie », the README's posters, real releases' names and sizes).
export const SHOTS = {
  windows: ['home', 'film', 'series', 'films', 'subtitles', 'films-more', 'filters', 'missing', 'shelf', 'family', 'mini', 'player', 'downloads', 'settings', 'security', 'privacy', 'discord', 'season-subtitles'],
  mac: ['home', 'film', 'series', 'films', 'settings', 'filters', 'missing'],
  iphone: ['home', 'movies', 'film', 'together', 'series'],
};
// Where each film's backdrop sits (banner pixels; 16:9, w wide; faded on the left over `fade` pixels): its subjects
// between x = 480 and 1200, nothing bright under the sentence (x < 470) nor under the captions (y > 282).
export const FILMS = {
  'spider-verse': { x: 372, y: -62, w: 910, fade: 290 },
  'wild-robot': { x: 330, y: -150, w: 960, fade: 300 },
  arcane: { x: 400, y: -40, w: 800, fade: 240 },
  coco: { x: 350, y: -10, w: 1000, fade: 290 },
  klaus: { x: 420, y: -20, w: 1050, fade: 250 },
  nimona: { x: 310, y: -30, w: 1000, fade: 260 },
  'puss-in-boots': { x: 350, y: -60, w: 1000, fade: 290 },
  'your-name': { x: 340, y: 0, w: 960, fade: 200 },
};

// The banner's geometry (CSS pixels of a 1200 × 600 page, drawn at ×2).
export const BAND = { left: 56, right: 1144, gap: 16, top: 318, caption: 288, bottom: 600 };
const SCALE = [0.45, 1.2];
const WHOLE = [{ shot: 'windows-home', at: [0, 0], scale: 0.756, width: 1088 }];

const units = (shot) => (platformOf(shot) === 'iphone' ? 3 : 2);
const fnv = (text) => {
  let seed = 0x811c9dc5;
  for (const c of text) seed = Math.imul(seed ^ c.charCodeAt(0), 0x01000193) >>> 0;
  return seed;
};

// The sentence: the summary cut at its first comma, the start (comma kept) in bold.
export function sentence(summary) {
  const i = summary.indexOf(',');
  return i < 0 ? { bold: summary.trim(), rest: '' } : { bold: summary.slice(0, i + 1).trim(), rest: summary.slice(i + 1).trim() };
}

// « November 13, 2026 » from « 2026-11-13 ».
export const longDate = (date) => new Date(`${date}T12:00:00Z`).toLocaleDateString('en-US', { timeZone: 'UTC', month: 'long', day: 'numeric', year: 'numeric' });

// The version's own film, never the one before it.
export function filmOf(version, scenes, news) {
  const own = scenes[version]?.film;
  if (own) return own;
  const names = Object.keys(FILMS).sort();
  const before = previousOf(version, news);
  const avoid = before ? scenes[before]?.film ?? scenes[before]?.backdrop ?? names[fnv(before) % names.length] : null;
  const seed = fnv(version);
  const film = names[seed % names.length];
  return film === avoid ? names[(seed + 1) % names.length] : film;
}

// The band, checked and laid out: each piece's left, its caption and the capture it is cut from.
export function band(version, entry, items) {
  const pieces = entry.band?.length ? entry.band : WHOLE;
  const where = (i) => `${version}, piece ${i + 1}`;
  if (pieces.length > 4) throw new Error(`${version}: ${pieces.length} pieces in the band, 4 at most (each one would be too small to read)`);
  let left = BAND.left;
  const laid = pieces.map((piece, i) => {
    const platform = platformOf(piece.shot);
    if (!platform || !SHOTS[platform].includes(piece.shot.slice(platform.length + 1))) {
      throw new Error(`${where(i)}: no gallery takes ${piece.shot ?? '(no shot)'} (${Object.entries(SHOTS).map(([p, s]) => s.map((x) => `${p}-${x}`).join(', ')).join('; ')})`);
    }
    if (!Array.isArray(piece.at) || piece.at.length !== 2 || piece.at.some((v) => typeof v !== 'number' || v < 0)) throw new Error(`${where(i)}: at is [x, y] in the app's units`);
    if (typeof piece.scale !== 'number' || piece.scale < SCALE[0] || piece.scale > SCALE[1]) {
      throw new Error(`${where(i)}: scale ${piece.scale} is out of ${SCALE[0]} to ${SCALE[1]} (too small to read, or blurred)`);
    }
    if (typeof piece.width !== 'number' || piece.width < 80) throw new Error(`${where(i)}: width is the piece's width in banner pixels (80 at least)`);
    let caption = null;
    if (piece.caption != null) caption = String(piece.caption);
    else if (piece.point != null) {
      const point = items[piece.point - 1];
      if (!Number.isInteger(piece.point) || !point) throw new Error(`${where(i)}: point ${piece.point} is not one of the ${items.length} points of WhatsNew.json`);
      caption = point.en?.title ?? point.title;
    } else if (entry.band?.length) throw new Error(`${where(i)}: no point nor caption (each piece shows one of this version's news, under its title)`);
    const at = left;
    left += piece.width + BAND.gap;
    return { shot: piece.shot, at: piece.at, scale: piece.scale, width: piece.width, left: at, caption, units: units(piece.shot) };
  });
  const end = left - BAND.gap;
  if (end < BAND.right) throw new Error(`${version}: the band ends at x = ${end}, short of ${BAND.right} (widen a piece by ${BAND.right - end} px)`);
  return laid;
}

// ——— closeup ———
// The banner's geometry: the words on the left, the thing shown in the room on the right.
export const CLOSEUP = { left: 64, words: 420, room: [500, 1136], width: 636, height: 500, scale: [0.45, 1.5], radius: 18 };
const HOME = { shot: 'windows-home', at: [0, 0], size: [1440, 900], scale: 0.44 };

// A title of the library by its folder's name: « Howl's Moving Castle (2004) » → « howl-s-moving-castle ».
export const slug = (name) => name.replace(/\s*\(\d{4}\)\s*$/, '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase()
  .replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '');
// The banners' library (tools/banner/media.sh): every film and series, whose backdrops stills.mjs takes.
export function library(script = readFileSync(join(root, 'tools/banner/media.sh'), 'utf8')) {
  return [...new Set([...script.matchAll(/^\s*(?:film|series) "([^"]+)"/gm)].map((m) => slug(m[1])))];
}
// The films of « film » by their short names, the same titles in the library.
const ALIASES = { 'spider-verse': 'spider-man-across-the-spider-verse', 'wild-robot': 'the-wild-robot', 'puss-in-boots': 'puss-in-boots-the-last-wish' };
const titleOf = (film) => (film ? ALIASES[film] ?? film : null);
// Titles whose backdrop is no film's colours.
// (Spirited Away's was a photo of Hayao Miyazaki until TMDb's artwork of 2026-11-15: its page and its backdrop show the
// film since, and ogsas chose it among PAGES on 2026-12-06.)
export const NO_GLOW = {};

// Each title's glow: the mean hue of its backdrop (degrees) weighted by its colours, and how strong that colour is
// (0 = grey). Measured on the backdrops of 2026-11-15 (the gallery's TMDb artwork, 96 × 54, chroma-weighted circular
// mean); measure again a title added to tools/banner/media.sh (a test asks for it).
export const HUES = {
  '5-centimeters-per-second': [212, 0.185], akira: [30, 0.082], arcane: [227, 0.14], arrival: [0, 0], 'blade-runner-2049': [284, 0.273],
  'blade-runner': [218, 0.114], 'blue-eye-samurai': [12, 0.32], 'castle-in-the-sky': [181, 0.056], coco: [352, 0.226], 'cowboy-bebop': [155, 0.011],
  'cyberpunk-edgerunners': [237, 0.042], 'django-unchained': [34, 0.122], drive: [198, 0.281], dune: [216, 0.087], flow: [142, 0.123],
  'frieren-beyond-journey-s-end': [158, 0.125], 'ghost-in-the-shell-stand-alone-complex': [148, 0.071], 'ghost-in-the-shell': [14, 0.009],
  'howl-s-moving-castle': [209, 0.116], 'in-the-mood-for-love': [8, 0.187], 'interstella-5555-the-5tory-of-the-5ecret-5tar-5ystem': [329, 0.091],
  invincible: [240, 0.161], 'isle-of-dogs': [80, 0.007], 'kiki-s-delivery-service': [211, 0.389], 'kill-bill-vol-1': [48, 0.926], klaus: [43, 0.065],
  'love-death-robots': [330, 0.065], 'my-neighbor-totoro': [163, 0.13], nightcrawler: [22, 0.136], nimona: [2, 0.223],
  'once-upon-a-time-in-hollywood': [42, 0.254], paprika: [13, 0.25], 'perfect-blue': [212, 0.141], 'porco-rosso': [328, 0.159],
  'princess-mononoke': [174, 0.13], 'pulp-fiction': [35, 0.068], 'puss-in-boots-the-last-wish': [6, 0.06], 'robot-dreams': [62, 0.034],
  'samurai-champloo': [30, 0.273], severance: [200, 0.178], 'spider-man-across-the-spider-verse': [359, 0.227], 'spider-man-into-the-spider-verse': [44, 0.149],
  'spirited-away': [204, 0.063], suzume: [206, 0.243], 'teenage-mutant-ninja-turtles-mutant-mayhem': [34, 0.184], 'the-boy-and-the-heron': [65, 0.088],
  'the-mitchells-vs-the-machines': [130, 0.053], 'the-wild-robot': [133, 0.046], 'the-wind-rises': [186, 0.32], 'true-detective': [51, 0.021],
  'whisper-of-the-heart': [28, 0.192], wolfwalkers: [36, 0.246], 'your-name': [196, 0.264],
  // Not measured (no backdrop in the gallery of 2026-11-15): refused by an announce until they are.
  'mad-max': null, 'mad-max-2': null, 'mad-max-beyond-thunderdome': null, 'mad-max-fury-road': null, 'furiosa-a-mad-max-saga': null,
};
// How far apart two hues are, in degrees (0 to 180).
export const hueGap = (a, b) => { const d = Math.abs(a - b) % 360; return d > 180 ? 360 - d : d; };

// The titles whose page a release banner shows, from PAGES.from on (ogsas, 2026-12-06: the banners went round Howl's
// page and Blade Runner 2049's player; he chose these 40 among every page of the library,
// /mnt/project-files/banniere-release/films-2026-12-06/). An announce on a page (PAGES.shots: the title's page, the
// player or the mini-player playing it) shows the release's own film, which lights its glow too: never one of the
// PAGES.recent banners before, by default the one shown longest ago (never shown first, in this order). Their grey
// glows are taken (ogsas saw them); two coloured ones still keep ANNOUNCE.hue apart.
export const PAGES = {
  from: '0.9.24', recent: 12, shots: ['windows-film', 'windows-player', 'windows-mini'],
  titles: [
    'akira', 'your-name', 'kill-bill-vol-1', 'blue-eye-samurai', 'my-neighbor-totoro', 'drive', 'paprika', 'frieren-beyond-journey-s-end',
    'pulp-fiction', 'kiki-s-delivery-service', 'cyberpunk-edgerunners', 'once-upon-a-time-in-hollywood', 'porco-rosso', 'severance',
    'wolfwalkers', 'perfect-blue', 'django-unchained', 'princess-mononoke', 'nimona', 'the-wind-rises', 'love-death-robots', 'flow',
    'samurai-champloo', 'castle-in-the-sky', 'invincible', 'whisper-of-the-heart', 'ghost-in-the-shell', 'coco', 'spirited-away',
    'nightcrawler', 'interstella-5555-the-5tory-of-the-5ecret-5tar-5ystem', 'the-boy-and-the-heron', 'arcane', 'puss-in-boots-the-last-wish',
    'in-the-mood-for-love', 'suzume', 'cowboy-bebop', '5-centimeters-per-second', 'ghost-in-the-shell-stand-alone-complex', 'the-wild-robot',
  ],
};
// « 0.9.24 » ≥ « 0.9.3 »: versions compared number by number.
export const atLeast = (version, from) => {
  const a = version.split('.').map(Number), b = from.split('.').map(Number);
  for (let i = 0; i < 3; i++) if (a[i] !== b[i]) return a[i] > b[i];
  return true;
};
// An announce of PAGES.from on, on a page: it shows its film's page or its film playing.
const onPage = (version, template, shot) => template === 'announce' && atLeast(version, PAGES.from) && PAGES.shots.includes(shot);
// The titles of the library as media.sh names their folders, and whether each is a film or a series.
export function folders(script = readFileSync(join(root, 'tools/banner/media.sh'), 'utf8')) {
  const out = {};
  for (const m of script.matchAll(/^\s*(film|series) "([^"]+)"/gm)) out[slug(m[2])] ??= { name: m[2], kind: m[1] };
  return out;
}
// The glows of the banners before this one, the release before's first (titles of the library).
function shownBefore(version, scenes, news, titles) {
  const out = [];
  for (let v = version, last; (last = before(v, scenes, news)); v = last.version) {
    const t = templateOf(last.version, last.entry);
    out.push(titleOf(last.entry.film ?? (t === 'closeup' || t === 'announce' ? glowOf(last.version, scenes, news, titles) : filmOf(last.version, scenes, news))));
  }
  return out;
}

// The glow of the release before (any template), as a title of the library, or null.
function lastGlow(version, scenes, news, titles) {
  const last = before(version, scenes, news);
  if (!last) return null;
  const t = templateOf(last.version, last.entry);
  return titleOf(last.entry.film ?? (t === 'closeup' || t === 'announce' ? glowOf(last.version, scenes, news, titles) : filmOf(last.version, scenes, news)));
}
// Why a film cannot light an announce after `last` (null when it can).
export function glowRefused(film, last) {
  const title = titleOf(film), hue = HUES[title];
  if (NO_GLOW[title]) return NO_GLOW[title];
  if (!hue) return `its backdrop has no measured colour (HUES of plan.mjs: measure it)`;
  const chosen = PAGES.titles.includes(title);
  if (hue[1] < ANNOUNCE.colour && !chosen) return `its backdrop is grey (colour ${hue[1]}, ${ANNOUNCE.colour} at least): a dull glow`;
  if (!last) return null;
  if (title === last) return `the same film as the release before`;
  const theirs = HUES[last];
  if (theirs && theirs[1] >= ANNOUNCE.colour && hue[1] >= ANNOUNCE.colour && hueGap(hue[0], theirs[0]) < ANNOUNCE.hue) {
    return `its glow (hue ${hue[0]}°) looks like the release before's, ${last} (${theirs[0]}°): ${ANNOUNCE.hue}° apart at least`;
  }
  return null;
}

// The version's own glow, never the film of the release before (for an announce: never its hue either, never grey).
export function glowOf(version, scenes, news, titles = library()) {
  const own = scenes[version]?.film;
  if (own) return own;
  // Each version's glow once per scenes and news: a page's choice reads every banner before.
  const memo = glows.get(scenes) ?? new Map(); glows.set(scenes, memo);
  const key = `${version}|${news.length}|${titles.length}`;
  if (!memo.has(key)) memo.set(key, chooseGlow(version, scenes, news, titles));
  return memo.get(key);
}
const glows = new WeakMap();
function chooseGlow(version, scenes, news, titles) {
  const avoid = lastGlow(version, scenes, news, titles);
  const entry = scenes[version] ?? {};
  const names = titles.filter((x) => !NO_GLOW[x]).sort(), seed = fnv(version);
  if (onPage(version, templateOf(version, entry), entry.shot ?? 'windows-film')) {
    // The page shown longest ago (never shown first, in PAGES' order), never one of the last PAGES.recent.
    const shown = shownBefore(version, scenes, news, titles);
    const age = (t) => { const i = shown.indexOf(t); return i < 0 ? Infinity : i; };
    const order = PAGES.titles.filter((x) => !NO_GLOW[x]).map((t, i) => ({ t, i, age: age(t) })).sort((a, b) => b.age - a.age || a.i - b.i);
    return (order.find((x) => x.age >= PAGES.recent && !glowRefused(x.t, avoid)) ?? order.find((x) => !glowRefused(x.t, avoid)) ?? order[0]).t;
  }
  if (templateOf(version, entry) === 'announce') {
    for (let i = 0; i < names.length; i++) {
      const film = names[(seed + i) % names.length];
      if (!glowRefused(film, avoid)) return film;
    }
  }
  const film = names[seed % names.length];
  return film === avoid ? names[(seed + 1) % names.length] : film;
}

// The thing shown, checked and placed, and the words around it.
export function closeUp(version, entry, release) {
  const items = release.items;
  const thing = entry.shot ? entry : HOME;
  const platform = platformOf(thing.shot);
  if (!platform || !SHOTS[platform].includes(thing.shot.slice(platform.length + 1))) {
    throw new Error(`${version}: no gallery takes ${thing.shot} (${Object.entries(SHOTS).map(([p, s]) => s.map((x) => `${p}-${x}`).join(', ')).join('; ')})`);
  }
  const numbers = (v, n) => Array.isArray(v) && v.length === n && v.every((x) => typeof x === 'number' && x >= 0);
  if (!numbers(thing.at, 2)) throw new Error(`${version}: at is [x, y] in the app's units`);
  if (!numbers(thing.size, 2) || thing.size.some((x) => x <= 0)) throw new Error(`${version}: size is [width, height] in the app's units`);
  if (thing !== HOME && (typeof thing.scale !== 'number' || thing.scale < CLOSEUP.scale[0] || thing.scale > CLOSEUP.scale[1])) {
    throw new Error(`${version}: scale ${thing.scale} is out of ${CLOSEUP.scale[0]} to ${CLOSEUP.scale[1]} (too small to read, or blurred)`);
  }
  const width = Math.round(thing.size[0] * thing.scale), height = Math.round(thing.size[1] * thing.scale);
  if (width > CLOSEUP.width) throw new Error(`${version}: the thing shown is ${width} px wide, ${CLOSEUP.width} at most (lower its scale to ${Math.floor((CLOSEUP.width / thing.size[0]) * 100) / 100} or cut it narrower)`);
  if (height > CLOSEUP.height) throw new Error(`${version}: the thing shown is ${height} px high, ${CLOSEUP.height} at most (lower its scale to ${Math.floor((CLOSEUP.height / thing.size[1]) * 100) / 100} or cut it lower)`);
  let left = CLOSEUP.room[0] + Math.round((CLOSEUP.width - width) / 2);
  if (entry.right != null) {
    if (typeof entry.right !== 'number') throw new Error(`${version}: right is a number of banner pixels`);
    left = 1200 - entry.right - width;
    if (left < CLOSEUP.room[0]) throw new Error(`${version}: right ${entry.right} puts the thing shown at x = ${left}, over the words (${CLOSEUP.room[0]} at least)`);
  }
  let point = null;
  if (entry.point != null) {
    point = items[entry.point - 1];
    if (!Number.isInteger(entry.point) || !point) throw new Error(`${version}: point ${entry.point} is not one of the ${items.length} points of WhatsNew.json`);
  } else if (entry.title == null) throw new Error(`${version}: no point nor title (the banner is about one of this version's news)`);
  const title = String(entry.title ?? point.en?.title ?? point.title);
  const say = String(entry.say ?? (point ? point.en?.text ?? point.text : release.en?.summary ?? release.summary));
  if (entry.also != null && !(Array.isArray(entry.also) && entry.also.every((x) => typeof x === 'string'))) throw new Error(`${version}: also is a list of titles`);
  const also = entry.also ?? items.filter((x) => x !== point).map((x) => x.en?.title ?? x.title);
  const glow = { bright: entry.glow?.bright ?? 1.3, vivid: entry.glow?.vivid ?? 1.7 };
  return {
    shot: thing.shot, at: thing.at, size: thing.size, scale: thing.scale, units: units(thing.shot), radius: entry.radius ?? CLOSEUP.radius,
    left, top: Math.round((600 - height) / 2), width, height, title, say, also, glow,
  };
}

// ——— announce ———
// The banner's geometry: the words from x = 64 (WORDS wide, up to the window), the window at [left, top], `scale`
// banner pixels per unit of the app (1440 × 900 units: 760 × 475 px, its right part past the edge); the glow behind it.
// Text sizes fixed (never shrunk to fit): 92 px for the version, 25 px for the lines, 17 px for « WHAT'S NEW »: at 400 px
// wide, a third, the lines are still 8 px high and the version 31.
export const ANNOUNCE = {
  left: 64, words: 522, window: { left: 610, top: 92, scale: 0.528, radius: 14 }, lines: 3, version: 92, line: 25, title: 17,
  colour: 0.065, hue: 45,
  shots: ['windows-home', 'windows-film', 'windows-series', 'windows-films', 'windows-films-more', 'windows-filters', 'windows-missing',
    'windows-shelf', 'windows-mini', 'windows-player', 'windows-season-subtitles', 'mac-home', 'mac-film', 'mac-series', 'mac-films', 'mac-filters', 'mac-missing'],
};
// What of the window shows (the rest runs past the banner's right edge), in the app's units.
const shown = () => ({ w: Math.round((1200 - ANNOUNCE.window.left) / ANNOUNCE.window.scale), h: Math.round((600 - ANNOUNCE.window.top) / ANNOUNCE.window.scale) });

// The window shown, checked, and the lines.
export function announce(version, entry, release) {
  const shot = entry.shot ?? (atLeast(version, PAGES.from) ? 'windows-film' : 'windows-home');
  if (!ANNOUNCE.shots.includes(shot)) {
    const plain = platformOf(shot) && SHOTS[platformOf(shot)].includes(shot.slice(platformOf(shot).length + 1));
    throw new Error(`${version}: ${shot} ${plain ? 'is no screen of pictures (posters, episodes, Home): never Settings, Downloads nor a page of text' : 'is taken by no gallery'}; one of ${ANNOUNCE.shots.join(', ')}`);
  }
  let lines = entry.news;
  if (lines != null && !(Array.isArray(lines) && lines.every((x) => typeof x === 'string' && x.trim()))) throw new Error(`${version}: news is a list of lines`);
  lines ??= release.items.slice(0, ANNOUNCE.lines).map((x) => x.en?.title ?? x.title);
  if (lines.length < 1 || lines.length > ANNOUNCE.lines) throw new Error(`${version}: ${lines.length} lines of news, 1 to ${ANNOUNCE.lines} (each must be read at a glance)`);
  const glow = { bright: entry.glow?.bright ?? 1.15, vivid: entry.glow?.vivid ?? 1.5 };
  return { shot, units: units(shot), lines: lines.map((x) => x.trim()), glow, ...ANNOUNCE.window };
}

// What a piece cuts from its capture, in the app's units.
const cut = (piece) => ({ shot: piece.shot, x: piece.at[0], y: piece.at[1], w: piece.width / piece.scale, h: (BAND.bottom - BAND.top + 2) / piece.scale });
const overlap = (a, b) => Math.max(0, Math.min(a.x + a.w, b.x + b.w) - Math.max(a.x, b.x)) * Math.max(0, Math.min(a.y + a.h, b.y + b.h) - Math.max(a.y, b.y));

// The release with a banner before this one: the next entry of WhatsNew.json that is not a quick fix ("fix": true,
// published by release.ps1 -Quick without a banner).
export function previousOf(version, news) {
  const at = news.findIndex((x) => x.version === version);
  return at >= 0 ? news.slice(at + 1).find((x) => !x.fix)?.version ?? null : null;
}
// The release before this one (previousOf) and its scene, if scenes.json still has it.
export function before(version, scenes, news) {
  const previous = previousOf(version, news);
  return previous && scenes[previous] ? { version: previous, entry: scenes[previous] } : null;
}

// What an entry cuts from its captures, film or closeup (null for lineup).
function cuts(version, entry, template) {
  if (template === 'film') return (entry.band?.length ? entry.band : WHOLE).map(cut);
  if (template === 'closeup') {
    const t = entry.shot ? entry : HOME;
    return [{ shot: t.shot, x: t.at?.[0] ?? 0, y: t.at?.[1] ?? 0, w: t.size?.[0] ?? 0, h: t.size?.[1] ?? 0 }];
  }
  if (template === 'announce') return [{ shot: entry.shot ?? (atLeast(version, PAGES.from) ? 'windows-film' : 'windows-home'), x: 0, y: 0, ...shown() }];
  return null;
}
const templateOf = (version, entry) => entry.template
  ?? (entry.band ? 'film' : entry.point != null || entry.title != null ? 'closeup' : Number(version.split('.')[2]) > 0 ? 'announce' : 'lineup');
const homeOnly = (entry, template) => (template === 'film' ? !entry.band?.length : template === 'closeup' ? !entry.shot : false);

// Never the banner of the release before: a thing that cuts more than half of what it cut from the same screen, Home
// twice in a row, the same glow twice in a row, the same lineup twice in a row.
function repeats(version, entry, template, scenes, news, film) {
  const last = before(version, scenes, news);
  if (!last) return;
  const lastTemplate = templateOf(last.version, last.entry);
  if (template === 'lineup' || lastTemplate === 'lineup') {
    if (template !== lastTemplate) return;
    const l = (e) => JSON.stringify([e.lineup?.lead ?? 'windows-home', e.lineup?.back ?? 'mac-films', e.lineup?.phone ?? 'iphone-home', e.lineup?.focus ?? null]);
    if (l(entry) === l(last.entry)) throw new Error(`${version}: the same lineup as ${last.version}: show this version's own screens`);
    return;
  }
  if (template === 'closeup' && last.entry.film && titleOf(film) === titleOf(last.entry.film)) throw new Error(`${version}: the film ${film} again, as ${last.version}: take another one`);
  if (template === 'announce') {
    const why = glowRefused(film, lastGlow(version, scenes, news, library()));
    if (why) throw new Error(`${version}: not ${film}: ${why}`);
  }
  const shot = template === 'announce' ? cuts(version, entry, template)[0].shot : null;
  if (onPage(version, template, shot)) {
    const at = shownBefore(version, scenes, news, library()).slice(0, PAGES.recent).indexOf(titleOf(film));
    if (at >= 0) throw new Error(`${version}: not ${film}: shown ${at + 1} banner${at ? 's' : ''} ago, never again before ${PAGES.recent}`);
    // Another film's page or picture: the same screen, not the same banner.
    return;
  }
  if (homeOnly(entry, template) && homeOnly(last.entry, lastTemplate)) throw new Error(`${version}: no ${template === 'film' ? 'band' : 'shot'}, as ${last.version}: show at least one of this version's points`);
  const theirs = cuts(last.version, last.entry, lastTemplate);
  cuts(version, entry, template).forEach((a, i) => {
    for (const b of theirs) {
      if (a.shot === b.shot && overlap(a, b) > 0.5 * Math.min(a.w * a.h, b.w * b.h)) {
        const at = template === 'film' ? (entry.band?.length ? entry.band : WHOLE)[i].at : template === 'announce' ? [0, 0] : (entry.shot ? entry : HOME).at;
        throw new Error(`${version}${template === 'film' ? `, piece ${i + 1}` : ''}: ${a.shot} at [${at}] shows again what ${last.version}'s banner showed: show this version's own news`);
      }
    }
  });
}

export function plan(version, { template: forced = null, scenes, news } = {}) {
  if (!/^\d+\.\d+\.\d+$/.test(version ?? '')) throw new Error(`not a version: ${version}`);
  scenes ??= JSON.parse(readFileSync(join(root, 'tools/banner/scenes.json'), 'utf8'));
  news ??= JSON.parse(readFileSync(join(root, 'src/Mira.Core/WhatsNew.json'), 'utf8'));
  const entry = scenes[version];
  if (!entry) throw new Error(`tools/banner/scenes.json has no entry for ${version}`);
  const release = news.find((x) => x.version === version);
  if (!release) throw new Error(`src/Mira.Core/WhatsNew.json has no entry for ${version}`);
  const template = forced ?? templateOf(version, entry);
  if (!['announce', 'closeup', 'film', 'lineup'].includes(template)) throw new Error(`${version}: unknown template ${template} (announce, closeup, film or lineup)`);
  let film;
  const glows = template === 'closeup' || template === 'announce';
  if (glows) {
    const titles = library();
    film = glowOf(version, scenes, news, titles);
    if (NO_GLOW[titleOf(film)]) throw new Error(`${version}: not ${film}: ${NO_GLOW[titleOf(film)]}`);
    if (!titles.includes(titleOf(film))) throw new Error(`${version}: the film ${film} is not in the banners' library (tools/banner/media.sh: ${titles.join(', ')})`);
  } else {
    film = filmOf(version, scenes, news);
    if (!FILMS[film]) throw new Error(`${version}: the film ${film} has no place in FILMS of plan.mjs (${Object.keys(FILMS).join(', ')})`);
  }
  const summary = release.en?.summary ?? release.summary;
  let pieces = [], lineup = null, close = null, told = null;
  if (template === 'film') pieces = band(version, entry, release.items);
  else if (template === 'closeup') close = closeUp(version, entry, release);
  else if (template === 'announce') told = announce(version, entry, release);
  else {
    const l = entry.lineup ?? {};
    lineup = { lead: l.lead ?? 'windows-home', back: l.back ?? 'mac-films', phone: l.phone ?? 'iphone-home', focus: l.focus ?? null };
    if (lineup.focus && (lineup.focus.length !== 4 || lineup.focus.some((v) => v < 0 || v > 1))) throw new Error(`${version}: lineup.focus is four fractions of the capture`);
    for (const s of [lineup.lead, lineup.back, lineup.phone]) {
      const p = platformOf(s);
      if (!p || !SHOTS[p].includes(s.slice(p.length + 1))) throw new Error(`${version}: no gallery takes ${s}`);
    }
  }
  let page = null;
  if (told && onPage(version, template, told.shot)) {
    const title = folders()[titleOf(film)];
    if (!PAGES.titles.includes(titleOf(film)) || !title) throw new Error(`${version}: ${film} is not one of the pages a banner shows (PAGES of plan.mjs: ${PAGES.titles.join(', ')})`);
    if (told.shot !== 'windows-film' && title.kind !== 'film') throw new Error(`${version}: ${told.shot} plays a film, ${film} is a series: take windows-film`);
    page = title.name;
  }
  repeats(version, entry, template, scenes, news, film);
  const shots = [...new Set([...pieces.map((x) => x.shot), close?.shot, told?.shot, lineup?.lead, lineup?.back, lineup?.phone].filter(Boolean))];
  return {
    version, template, date: longDate(release.date), summary, sentence: sentence(summary), film, still: glows ? titleOf(film) : film, place: FILMS[film] ?? null, band: pieces, closeup: close, announce: told, lineup, shots, page,
    windows: shots.some((s) => platformOf(s) === 'windows'), mac: shots.some((s) => platformOf(s) === 'mac'), iphone: shots.some((s) => platformOf(s) === 'iphone'),
  };
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  try {
    const p = plan(process.argv[2]);
    console.log(`template=${p.template}\nwindows=${p.windows}\nmac=${p.mac}\niphone=${p.iphone}\npage=${p.page ?? ''}`);
  } catch (e) { console.error(e.message); process.exit(1); }
}
