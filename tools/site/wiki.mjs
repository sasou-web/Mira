// The wiki of Mira, wiki.miracinema.app: Markdown pages in wiki/<language>/<page>.md, their order and groups in
// wiki/nav.json, turned into static pages in the style of miracinema.app (its stylesheet, font and icons copied along),
// with nothing loaded from anywhere else. English at the root, French in /fr/, each page under the same name in both.
// The build refuses a page missing from one language, a link to a page or a heading that does not exist, and HTML
// written in the Markdown (only <kbd> is let through). site.yml publishes the result to sasou-web/mira-wiki, whose
// GitHub Pages serve it (one custom domain per repository: miracinema.app is this one's).
// The wiki is published at every merge, the apps at every release: a line that ends with {since 0.9.34} waits for that
// version, one that ends with {until 0.9.34} leaves with it (see published).
// The look is a manual's, « La notice »: numbered pictures of Mira, each number explained under it. Where the numbers
// go, for each device, is in wiki/figures.json (see figureStyles); their words are in the page (see figure).
// node tools/site/wiki.mjs <x.y.z> [out=dist/wiki]
import { copyFileSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join, posix } from 'node:path';
import { fileURLToPath } from 'node:url';

export const languages = ['en', 'fr'];
export const origin = 'https://wiki.miracinema.app';
const site = 'https://miracinema.app';
const repository = 'https://github.com/sasou-web/Mira';

// The devices a reader chooses between (js/device.js), and the picture each of them gets: its own, or the first there is.
const devices = { windows: 'Windows', mac: 'Mac', iphone: 'iPhone' };

const words = {
  en: {
    wiki: 'Wiki', skip: 'Skip to content', site: 'Mira', download: 'Download', other: 'Français', otherShort: 'FR',
    search: 'Search the wiki', searchHint: 'Search', noResults: 'Nothing found for “{0}”', pages: 'Pages', onThisPage: 'On this page',
    previous: 'Previous', next: 'Next', edit: 'Edit this page on GitHub', ask: 'Ask on Discord', copy: 'Copy', copied: 'Copied',
    anchor: 'Link to this section', home: 'Mira wiki, home', foot: 'Free and open source. Not affiliated with Jellyfin. No films provided.',
    callouts: { NOTE: 'Note', TIP: 'Tip', IMPORTANT: 'Important', WARNING: 'Careful', PRIVACY: 'Privacy' },
    device: 'Your device', shown: name => `Shown on ${name}.`, english: '', allPages: 'All pages', around: 'Previous and next page', close: 'Close',
    only: list => `For ${list}`, and: 'and',
    links: { code: 'Source code', discord: 'Discord', releases: 'Releases', security: 'Security' },
  },
  fr: {
    wiki: 'Wiki', skip: 'Aller au contenu', site: 'Mira', download: 'Télécharger', other: 'English', otherShort: 'EN',
    search: 'Chercher dans le wiki', searchHint: 'Chercher', noResults: 'Rien trouvé pour «\u00a0{0}\u00a0»', pages: 'Pages', onThisPage: 'Sur cette page',
    previous: 'Précédent', next: 'Suivant', edit: 'Modifier cette page sur GitHub', ask: 'Demander sur Discord', copy: 'Copier', copied: 'Copié',
    anchor: 'Lien vers cette partie', home: 'Wiki de Mira, accueil', foot: 'Libre et gratuit. Sans lien avec Jellyfin. Aucun film fourni.',
    callouts: { NOTE: 'À savoir', TIP: 'Astuce', IMPORTANT: 'Important', WARNING: 'Attention', PRIVACY: 'Vie privée' },
    device: 'Ton appareil', shown: name => `Vu sur ${name}.`, english: 'Image de l’app en anglais.', allPages: 'Toutes les pages', around: 'Page d’avant et page d’après', close: 'Fermer',
    only: list => `Pour ${list}`, and: 'et',
    links: { code: 'Code source', discord: 'Discord', releases: 'Versions', security: 'Sécurité' },
  },
};

// French puts a space before : ; ! ? » %, after « and in 5 000. The guides are written with ordinary ones, where a line
// can break and leave the mark alone at its start: a page gets them unbreakable, outside its tags and its code. Never the
// search's words (search.json): what a reader types has ordinary spaces.
export function unbreakable(html) {
  let code = 0;
  return html.split(/(<[^>]+>)/).map(part => {
    const tag = part.match(/^<(\/?)(code|pre)\b/);
    if (tag) code += tag[1] ? -1 : 1;
    return part.startsWith('<') || code ? part : part.replace(/ (?=[:;!?»%])|(?<=\d) (?=\d{3}\b)/g, '\u00a0').replaceAll('« ', '«\u00a0');
  }).join('');
}

// The page's place in the wiki: its folder, from the wiki's root ('', 'fr/tailscale/').
const folder = (lang, slug) => `${lang === 'en' ? '' : `${lang}/`}${slug === 'index' ? '' : `${slug}/`}`;
// From one folder to another, as a relative address ('../tailscale/', './').
const relative = (from, to) => {
  const path = posix.relative(`/${from}`, `/${to}`);
  return path === '' ? './' : `${path}/`;
};
const up = from => '../'.repeat(from.split('/').filter(Boolean).length);

export const escape = text => text.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');

// A heading's id: its words, lower case, without accents ('Sign in to Jellyfin' → 'sign-in-to-jellyfin').
export const slugify = text => text.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase()
  .replace(/<[^>]+>/g, '').replace(/&[a-z]+;/g, '').replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');

// Inline Markdown: `code`, **strong**, *em*, [links](target), <kbd>keys</kbd>. Code first, untouched by the rest.
export function inline(text, link = target => target) {
  const codes = [];
  let out = escape(text).replace(/`([^`]+)`/g, (_, code) => `\u0000${codes.push(code) - 1}\u0000`);
  out = out.replace(/&lt;kbd&gt;(.+?)&lt;\/kbd&gt;/g, '<kbd>$1</kbd>')
    .replace(/\*\*(.+?)\*\*/g, '<strong>$1</strong>')
    .replace(/(^|[^*\w])\*(?!\s)(.+?)\*(?!\w)/g, '$1<em>$2</em>')
    .replace(/\[([^\]]+)\]\(([^)\s]+)\)/g, (_, label, target) => {
      const href = link(target.replaceAll('&amp;', '&'));
      const outside = /^https?:/.test(href);
      return `<a href="${escape(href)}"${outside ? ' rel="noopener"' : ''}>${label}</a>`;
    });
  return out.replace(/\u0000(\d+)\u0000/g, (_, index) => `<code>${codes[index]}</code>`);
}

// A numbered picture. In the page: ```figure <name>, its description (what a reader who can't see it is told), then one
// line for each number, "1. Title | what it does", the title a link or not. In wiki/figures.json, for each device it was
// taken on: "size" of wiki/img/<name>-<device>.webp, "points" (each number's place in % of the picture, null where that
// device doesn't have it: the next ones move up), "under" (the numbers below the picture, a line up to each point) and
// "cuts" (left, top, width, height in %: the parts a phone shows larger, where the whole picture is too small for
// numbers). "credit": what the picture owes to someone. "layout": "wide" (the default), "split" (the words beside the
// picture) or "beside" (in the text's margin).
export function figure(name, block, { figures, link, lang = 'en' }) {
  const w = words[lang];
  const { layout = 'wide', credit, ...shots } = figures[name] ?? {};
  const names = Object.keys(devices).filter(device => shots[device]);
  if (!names.length) throw new Error(`figure ${name}: not in wiki/figures.json`);
  const first = block.findIndex(line => /^\d+\.\s/.test(line));
  const about = block.slice(0, first < 0 ? undefined : first).join(' ').trim();
  if (!about) throw new Error(`figure ${name}: no description`);
  const items = first < 0 ? [] : block.slice(first).filter(line => line.trim()).map((line, i) => {
    const match = line.match(/^(\d+)\.\s+(.+?)\s+\|\s+(.+)$/);
    if (!match || Number(match[1]) !== i + 1) throw new Error(`figure ${name}: "${i + 1}. Title | text" expected: ${line}`);
    const title = inline(match[2], link);
    return { title, text: inline(match[3], link), href: title.match(/^<a href="([^"]+)"/)?.[1], label: title.replace(/<[^>]+>/g, '') };
  });
  const html = names.map((device, index) => {
    const { size: [width, height], points = [], cuts = [], under } = shots[device];
    if (points.length !== items.length) throw new Error(`figure ${name}, ${device}: ${items.length} lines for ${points.length} points`);
    const shown = items.flatMap((item, i) => points[i] ? [{ ...item, at: points[i] }] : []);
    const root = `__IMG__${name}-${device}`;
    const image = (sizes, alt) => `<div class="glass"><img src="${root}-half.webp" srcset="${root}-half.webp ${width >> 1}w, ${root}.webp ${width}w" sizes="${sizes}" width="${width}" height="${height}" alt="${escape(alt)}" loading="lazy" decoding="async"></div>`;
    const disc = (item, number) => {
      const tag = item.href ? `a href="${item.href}" tabindex="-1"` : 'span';
      return `<${tag} class="n p${number}${item.at[0] > 50 ? ' end' : ''}" aria-hidden="true">${number}<span class="tip"><b>${item.label}</b> ${item.text.replace(/<\/?a\b[^>]*>/g, '')}</span></${tag.split(' ')[0]}>`;
    };
    const discs = keep => shown.map((item, i) => keep(item.at) ? disc(item, i + 1) : '').join('');
    const cutOf = at => cuts.findIndex(([x, y, wide, high]) => at[0] >= x && at[0] <= x + wide && at[1] >= y && at[1] <= y + high);
    if (cuts.length) for (const item of shown) if (cutOf(item.at) < 0) throw new Error(`figure ${name}, ${device}: "${item.label}" is in none of its cuts`);
    const widths = { wide: '(max-width: 1000px) 92vw, (max-width: 1360px) calc(100vw - 350px), 1016px', split: '(max-width: 760px) 92vw, 560px', beside: '(max-width: 760px) 92vw, 400px' };
    // Whose picture this is: the device's own, and the first one's for the devices that have none.
    const who = Object.keys(devices).filter(other => other === device || (index === 0 && !names.includes(other)));
    const notes = [
      ...who.filter(other => other !== device).map(other => `<span class="only-${other}">${escape(w.shown(devices[device]))}</span>`),
      w.english && `<span>${escape(w.english)}</span>`, credit && `<span>${escape(credit)}</span>`,
    ].filter(Boolean).join(' ');
    return `<div class="shot s-${name}-${device}${width < height ? ' tall' : ''}${under ? ' under' : ''}${cuts.length ? ' has-cuts' : ''}${index ? '' : ' first'} ${who.map(other => `on-${other}`).join(' ')}"${index ? ' data-again' : ''}>`
      + `<div class="pics"><div class="pic whole">${image(width < height ? '(max-width: 760px) 78vw, 330px' : widths[layout], `${devices[device]}${lang === 'fr' ? ' :' : ':'} ${about}`)}${discs(() => true)}</div>`
      + cuts.map(([, , wide], i) => `<div class="pic cut c${i + 1}" aria-hidden="true">${image(`${Math.round(9200 / wide)}vw`, '')}${discs(at => cutOf(at) === i)}</div>`).join('')
      + `</div>${notes ? `<p class="note">${notes}</p>` : ''}${shown.length ? `<ol class="legend">${shown.map((item, i) => `<li class="l${i + 1}"><b class="n" aria-hidden="true">${i + 1}</b><div><strong>${item.title}</strong><span>${item.text}</span></div></li>`).join('')}</ol>` : ''}</div><!--/shot-->`;
  }).join('');
  return `<figure class="fig ${layout}">${html}</figure>`;
}

// css/figures.css: the place of each number, and each cut. Pages allow no style of their own (Content-Security-Policy).
export function figureStyles(figures) {
  const css = ['/* Made by tools/site/wiki.mjs from wiki/figures.json: where the numbers go on the wiki\'s pictures. */'];
  const percent = value => `${Math.round(value * 100) / 100}%`;
  for (const [name, { layout, credit, ...shots }] of Object.entries(figures)) {
    for (const [device, { size: [width, height], points = [], cuts = [], under }] of Object.entries(shots)) {
      const shown = points.filter(Boolean);
      const at = `.s-${name}-${device}`;
      const place = (pic, [x, y], number, ratio) => css.push(`${at} ${pic} .p${number} { left: ${percent(x)}; ${under ? `--line: ${Math.round((100 - y) * ratio * 100) / 100}cqw` : `top: ${percent(y)}`}; }`);
      css.push(`${at} .whole .glass { aspect-ratio: ${width} / ${height}; }`);
      shown.forEach((point, i) => place('.whole', point, i + 1, height / width));
      const taken = new Set();
      cuts.forEach(([x, y, wide, high], c) => {
        const ratio = (high * height) / (wide * width);
        css.push(`${at} .c${c + 1} .glass { aspect-ratio: ${wide * width} / ${high * height}; }`,
          `${at} .c${c + 1} img { width: ${percent(10000 / wide)}; left: ${percent(-100 * x / wide)}; top: ${percent(-100 * y / high)}; }`);
        shown.forEach((point, i) => {
          if (taken.has(i) || point[0] < x || point[0] > x + wide || point[1] < y || point[1] > y + high) return;
          taken.add(i);
          place(`.c${c + 1}`, [100 * (point[0] - x) / wide, 100 * (point[1] - y) / high], i + 1, ratio);
        });
      });
    }
  }
  return `${css.join('\n')}\n`;
}

// Block Markdown: ## and ### headings (with ids), paragraphs, lists (one level of nesting), ``` code, | tables |, and
// > [!NOTE] callouts (GitHub's syntax, plus PRIVACY). Returns the HTML and the headings, for the contents and search.
export function render(markdown, { link, callouts = words.en.callouts, anchor = words.en.anchor, figures = {}, lang = 'en' } = {}) {
  const lines = markdown.replace(/\r\n/g, '\n').split('\n');
  const html = [];
  const headings = [];
  const ids = new Set();
  const text = value => inline(value, link);
  let i = 0;
  const heading = (level, title) => {
    let id = slugify(title);
    for (let n = 2; ids.has(id); n++) id = `${slugify(title)}-${n}`;
    ids.add(id);
    headings.push({ level, title: title.replace(/`/g, ''), id });
    html.push(`<h${level} id="${id}">${text(title)}<a class="anchor" href="#${id}" aria-label="${escape(anchor)}">#</a></h${level}>`);
  };
  const list = (start) => {
    const ordered = /^\d+\.\s/.test(lines[start]);
    const items = [];
    while (i < lines.length) {
      const line = lines[i];
      const item = line.match(/^(\d+\.|[-*])\s+(.*)$/);
      if (item && (/^\d/.test(item[1]) === ordered)) { items.push({ body: [item[2]], children: [], tail: [] }); i++; continue; }
      const child = line.match(/^(\s{2,4})(\d+\.|[-*])\s+(.*)$/);
      if (child && items.length) {
        const last = items.at(-1);
        const kind = /^\d/.test(child[2]) ? 'ol' : 'ul';
        if (!last.children.length || last.children.at(-1).kind !== kind) last.children.push({ kind, items: [], indent: child[1].length });
        last.children.at(-1).items.push([child[3]]);
        i++; continue;
      }
      const code = line.match(/^\s{2,4}```/);
      if (code && items.length) {
        const block = [];
        i++;
        while (i < lines.length && !/^\s*```/.test(lines[i])) block.push(lines[i++].replace(/^\s{2,4}/, ''));
        i++;
        items.at(-1).children.push({ kind: 'code', block });
        continue;
      }
      // A line indented further: more of the item, of its last sub-item when indented past that one's marker, or
      // what follows its sub-list when indented like the item's own text.
      const more = line.match(/^(\s{2,})(\S.*)$/);
      if (more && items.length) {
        const last = items.at(-1);
        const group = last.children.at(-1);
        if (group && group.kind !== 'code' && more[1].length > group.indent) group.items.at(-1).push(more[2]);
        else if (group) last.tail.push(more[2]);
        else last.body.push(more[2]);
        i++; continue;
      }
      break;
    }
    const tag = ordered ? 'ol' : 'ul';
    html.push(`<${tag}>${items.map(item => `<li>${text(item.body.join(' '))}${item.children.map(group => group.kind === 'code'
      ? codeBlock(group.block, '')
      : `<${group.kind}>${group.items.map(body => `<li>${text(body.join(' '))}</li>`).join('')}</${group.kind}>`).join('')}${item.tail.length ? `<p>${text(item.tail.join(' '))}</p>` : ''}</li>`).join('')}</${tag}>`);
  };
  const codeBlock = (block, language) => `<div class="code"><pre${language ? ` data-language="${escape(language)}"` : ''}><code>${escape(block.join('\n'))}</code></pre></div>`;
  const cells = line => line.trim().replace(/^\||\|$/g, '').split(/(?<!\\)\|/).map(cell => cell.trim().replaceAll('\\|', '|'));
  while (i < lines.length) {
    const line = lines[i];
    if (!line.trim()) { i++; continue; }
    let match;
    if ((match = line.match(/^(#{2,3})\s+(.*)$/))) { heading(match[1].length, match[2].trim()); i++; continue; }
    if (/^#\s/.test(line)) throw new Error(`a page's title is in its front matter, not a "# " heading: ${line}`);
    if ((match = line.match(/^```(\S*)(?: (\S+))?\s*$/))) {
      const block = [];
      i++;
      while (i < lines.length && !/^```\s*$/.test(lines[i])) block.push(lines[i++]);
      if (i >= lines.length) throw new Error('a code block is never closed');
      i++;
      html.push(match[1] === 'figure' ? figure(match[2], block, { figures, link, lang }) : codeBlock(block, match[1]));
      continue;
    }
    if (/^>\s?/.test(line)) {
      const quote = [];
      while (i < lines.length && /^>\s?/.test(lines[i])) quote.push(lines[i++].replace(/^>\s?/, ''));
      const kind = quote[0].match(/^\[!([A-Z]+)\]\s*$/);
      if (kind && !callouts[kind[1]]) throw new Error(`unknown callout [!${kind[1]}]`);
      const body = render(quote.slice(kind ? 1 : 0).join('\n'), { link, callouts, anchor }).html;
      if (kind) {
        const name = kind[1].toLowerCase();
        const icon = name === 'warning' ? 'warning' : 'info';
        html.push(`<aside class="callout callout-${name}"><p class="label"><svg class="icon" aria-hidden="true"><use href="__ICONS__#${icon}"/></svg>${escape(callouts[kind[1]])}</p>${body}</aside>`);
      } else html.push(`<blockquote>${body}</blockquote>`);
      continue;
    }
    if (/^(\d+\.|[-*])\s+/.test(line)) { list(i); continue; }
    if (/^\|/.test(line) && /^\|?\s*:?-{3,}/.test(lines[i + 1] ?? '')) {
      const head = cells(line);
      i += 2;
      const rows = [];
      while (i < lines.length && /^\|/.test(lines[i])) rows.push(cells(lines[i++]));
      // Columns that are devices, the keyboard's: only the reader's stays once a device is chosen.
      const own = head.map(cell => Object.keys(devices).find(device => devices[device] === cell));
      const column = own.filter(Boolean).length > 1 ? own.map(device => device ? ` class="for-${device}"` : '') : [];
      html.push(`<div class="table"><table><thead><tr>${head.map((cell, c) => `<th scope="col"${column[c] ?? ''}>${text(cell)}</th>`).join('')}</tr></thead><tbody>${rows.map(row => `<tr>${row.map((cell, c) => `<td${column[c] ?? ''}>${text(cell)}</td>`).join('')}</tr>`).join('')}</tbody></table></div>`);
      continue;
    }
    const paragraph = [];
    while (i < lines.length && lines[i].trim() && !/^(#{2,3}\s|```|>|\||(\d+\.|[-*])\s)/.test(lines[i])) paragraph.push(lines[i++].trim());
    html.push(`<p>${text(paragraph.join(' '))}</p>`);
  }
  return { html: html.join('\n'), headings };
}

const order = version => version.split('.').map(Number);
const reached = (version, since) => {
  const [have, need] = [order(version), order(since)];
  const at = need.findIndex((part, i) => part !== have[i]);
  return at < 0 || have[at] > need[at];
};

// What the published version has: a line ending with "{since x.y.z}" (a paragraph, a list item, a table row after its
// last "|") is left out until version x.y.z, and so is a heading that ends with it, with its whole section. From that
// version on, the marker alone goes: nothing to come back to at the release, which builds the wiki again. "{until x.y.z}"
// is the other way round, for what that version changes: the line as it was, then the new one with {since x.y.z}.
export function published(markdown, version) {
  const kept = [];
  let hidden = 0;
  for (const line of markdown.replace(/\r\n/g, '\n').split('\n')) {
    const heading = line.match(/^(#{2,3})\s/)?.[1].length ?? 0;
    if (hidden && !(heading && heading <= hidden)) continue;
    hidden = 0;
    const marker = line.match(/\s*\{(since|until) (\d+\.\d+\.\d+)\}\s*$/);
    if (!marker && /\{(since|until)/.test(line)) throw new Error(`{since x.y.z} or {until x.y.z} goes at the end of a line: ${line}`);
    if (marker && reached(version, marker[2]) !== (marker[1] === 'since')) { hidden = heading; continue; }
    kept.push(marker ? line.slice(0, marker.index) : line);
  }
  return kept.join('\n');
}

// "---\ntitle: …\ndescription: …\n---" at the top of each page.
export function frontMatter(source, file) {
  const match = source.match(/^---\n([\s\S]*?)\n---\n/);
  if (!match) throw new Error(`${file}: no front matter`);
  const fields = Object.fromEntries(match[1].split('\n').map(line => {
    const at = line.indexOf(':');
    return [line.slice(0, at).trim(), line.slice(at + 1).trim()];
  }));
  for (const key of ['title', 'description']) if (!fields[key]) throw new Error(`${file}: no ${key}`);
  return { fields, body: source.slice(match[0].length) };
}

// Words for search: the text of an HTML fragment.
// Cells of a row are kept apart by " · ", blocks by a space, inline tags leave nothing (no space before a comma).
// Of a picture, its words once: the other devices' copies and what shows on pointing at a number are left out.
const plain = html => html.replace(/<div class="shot[^>]* data-again>[\s\S]*?<!--\/shot-->/g, '').replace(/<(a|span) [^>]*class="n p[\s\S]*?<\/span><\/\1>/g, '')
  .replace(/<b class="n"[^>]*>\d+<\/b>/g, '').replace(/<\/strong><span>/g, ' · ').replace(/<\/span><\/div><\/li>(?=<li)/g, '; ').replace(/<p class="note">.*?<\/p>/g, '')
  .replace(/<a class="anchor"[^>]*>#<\/a>/g, '').replace(/<\/t[dh]>(?=<t[dh])/g, ' · ')
  .replace(/<\/?(p|li|ul|ol|tr|td|th|table|div|pre|aside|h\d)\b[^>]*>/g, ' ').replace(/<[^>]+>/g, '')
  .replaceAll('&lt;', '<').replaceAll('&gt;', '>').replaceAll('&quot;', '"').replaceAll('&amp;', '&').replace(/\s+/g, ' ').trim();

function page({ lang, slug, fields, html, headings, nav, previous, next, version }) {
  const w = words[lang];
  const here = folder(lang, slug);
  const root = up(here);
  const wikiHome = relative(here, folder(lang, 'index'));
  const other = languages.find(code => code !== lang);
  const otherHref = relative(here, folder(other, slug));
  const asset = path => `${root}${path}`;
  const home = `${site}/${lang === 'en' ? '' : 'fr/'}`;
  const contents = headings.filter(h => h.level === 2);
  const isHome = slug === 'index';
  const title = slug === 'index' ? `${fields.title} · Mira` : `${fields.title} · Mira wiki`;
  const alternates = languages.map(code => `  <link rel="alternate" hreflang="${code}" href="${origin}/${folder(code, slug)}">`).join('\n');
  const list = here => nav.map(group => `<li><p class="group">${escape(group.title[lang])}</p><ul>${group.pages.map(item => {
    const current = here && item.slug === slug;
    const parts = current && !isHome && contents.length > 1 ? `<ul class="parts" aria-label="${escape(w.onThisPage)}">${contents.map(h => `<li><a href="#${h.id}">${inline(h.title).replace(/<\/?a\b[^>]*>/g, '')}</a></li>`).join('')}</ul>` : '';
    return `<li><a href="${relative(folder(lang, slug), folder(lang, item.slug))}"${current ? ' aria-current="page"' : ''}>${escape(item.label)}</a>${parts}</li>`;
  }).join('')}</ul></li>`).join('');
  const pager = [previous && ['previous', previous], next && ['next', next]].filter(Boolean).map(([kind, item]) =>
    `<a class="${kind}" href="${relative(here, folder(lang, item.slug))}" rel="${kind === 'previous' ? 'prev' : 'next'}"><span>${escape(w[kind])}</span>${escape(item.label)}</a>`).join('');
  // Said only when the page isn't for every device.
  const platforms = fields.platforms && fields.platforms !== Object.values(devices).join(', ')
    ? `<p class="for">${escape(w.only(fields.platforms.replace(/, ([^,]+)$/, ` ${w.and} $1`)))}</p>` : '';
  let body = html.replaceAll('__ICONS__', asset('img/icons.svg')).replaceAll('__IMG__', asset('img/wiki/')).replaceAll('__VERSION__', version);
  // The home: each part on two columns, its name on the left.
  if (isHome) {
    body = body.split(/(?=<h2 id=")/).map((part, i) => i === 0 ? part
      : `<section class="part">${part.replace('</h2>', '</h2><div>')}</div></section>`).join('');
  }
  const icon = name => `<svg class="icon" aria-hidden="true"><use href="${asset('img/icons.svg')}#${name}"/></svg>`;
  // Which device: only where something depends on it. Shown by the script, which remembers it.
  const choice = /data-again|class="for-(windows|mac)"/.test(html)
    ? `<fieldset class="device" hidden><legend class="visually-hidden">${escape(w.device)}</legend>${Object.entries(devices).map(([value, name]) => `<label><input type="radio" name="device" value="${value}"><span>${name}</span></label>`).join('')}</fieldset>` : '';
  const source = `${repository}/blob/main/wiki/${lang}/${slug}.md`;
  return `<!doctype html>
<html lang="${lang}">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
  <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src 'self' data:; style-src 'self'; font-src 'self'; script-src 'self'; connect-src 'self'; base-uri 'none'; form-action 'none'">
  <meta name="referrer" content="no-referrer">
  <title>${escape(title)}</title>
  <meta name="description" content="${escape(fields.description)}">
  <meta name="theme-color" content="#000000">
  <link rel="canonical" href="${origin}/${here}">
${alternates}
  <link rel="alternate" hreflang="x-default" href="${origin}/${folder('en', slug)}">
  <meta property="og:type" content="article">
  <meta property="og:site_name" content="Mira">
  <meta property="og:title" content="${escape(fields.title)}">
  <meta property="og:description" content="${escape(fields.description)}">
  <meta property="og:url" content="${origin}/${here}">
  <meta property="og:image" content="${origin}/img/${lang === 'en' ? 'share-en' : 'share'}.jpg">
  <meta property="og:image:width" content="1200">
  <meta property="og:image:height" content="630">
  <meta property="og:locale" content="${lang === 'en' ? 'en_US' : 'fr_FR'}">
  <meta name="twitter:card" content="summary_large_image">
  <link rel="icon" href="${asset('img/mark.svg')}" type="image/svg+xml">
  <link rel="icon" href="${asset('img/icon-192.png')}" type="image/png" sizes="192x192">
  <link rel="apple-touch-icon" href="${asset('img/apple-touch-icon.png')}">
  <link rel="preload" href="${asset('fonts/nunito.woff2')}" as="font" type="font/woff2" crossorigin>
  <link rel="stylesheet" href="${asset('css/wiki.css')}">
  <link rel="stylesheet" href="${asset('css/figures.css')}">
  <script src="${asset('js/device.js')}"></script>
  <script src="${asset('js/wiki.js')}" defer></script>
</head>
<body class="${isHome ? 'home' : 'page'}" data-search="${relative(here, folder(lang, 'index'))}search.json" data-copy="${escape(w.copy)}" data-copied="${escape(w.copied)}" data-none="${escape(w.noResults)}">
  <a class="skip" href="#main">${escape(w.skip)}</a>

  <header class="bar wrap">
    <a class="brand" href="${wikiHome}" aria-label="${escape(w.home)}"><img src="${asset('img/mark.svg')}" alt="" width="28" height="28">Mira <span class="kind">${w.wiki}</span></a>
    <nav aria-label="Mira">
      <a href="${home}">${lang === 'en' ? 'Website' : 'Site'}</a>
      <a href="https://discord.miracinema.app">Discord</a>
    </nav>
    <a class="lang" href="${otherHref}" hreflang="${other}" lang="${other}" aria-label="${escape(w.other)}">${w.otherShort}</a>
    <a class="get" href="${home}#download">${escape(w.download)}</a>
  </header>

  <div class="wiki wrap">
    <aside class="side" id="side">
      <button class="shut" type="button" aria-label="${escape(w.close)}" hidden>${icon('close')}</button>
      <form class="find" role="search" hidden>
        <label class="field">${icon('search')}<span class="visually-hidden">${escape(w.search)}</span><input type="search" placeholder="${escape(isHome ? w.search : w.searchHint)}" autocomplete="off" spellcheck="false" enterkeyhint="go" role="combobox" aria-expanded="false" aria-controls="found" aria-autocomplete="list"><kbd class="hint" aria-hidden="true">/</kbd></label>
        <ul class="found" id="found" role="listbox" hidden></ul>
        <p class="nothing" role="status"></p>
      </form>
      <details class="pages" open>
        <summary>${escape(w.allPages)}</summary>
        <nav aria-label="${escape(w.pages)}"><ul>${list(true)}</ul></nav>
      </details>
    </aside>

    <main id="main" class="doc">
      <header class="doc-head">
        <div>
          <h1>${inline(fields.headline ?? fields.title)}</h1>
          ${isHome ? '' : `<p class="lede">${inline(fields.description)}</p>`}
          ${platforms}
        </div>
        ${isHome ? `<div class="tools">${choice}<div class="slot"></div></div>` : choice}
      </header>
      <article class="prose">
${body}
      </article>
      ${isHome ? `<nav class="every" aria-label="${escape(w.allPages)}"><h2>${escape(w.allPages)}</h2><ul>${list(false)}</ul></nav>` : ''}
      <footer class="doc-foot">
        ${pager && !isHome ? `<nav class="pager" aria-label="${escape(w.around)}">${pager}</nav>` : ''}
        <p class="help"><a href="${source}"><svg class="icon" aria-hidden="true"><use href="${asset('img/icons.svg')}#pencil"/></svg>${escape(w.edit)}</a><a href="https://discord.miracinema.app"><svg class="icon" aria-hidden="true"><use href="${asset('img/icons.svg')}#users"/></svg>${escape(w.ask)}</a></p>
      </footer>
    </main>
  </div>

  <div class="dock" hidden>
    <button type="button" class="to-find" aria-controls="side" aria-expanded="false">${icon('search')}${escape(w.searchHint)}</button>
    <button type="button" class="to-pages" aria-controls="side" aria-expanded="false">${icon('stack')}<span>${escape(isHome ? w.allPages : fields.short ?? fields.title)}</span></button>
  </div>

  <footer class="foot wrap">
    <div class="sign">
      <a class="brand" href="${home}"><img src="${asset('img/mark.svg')}" alt="" width="24" height="24">Mira</a>
      <p>${escape(w.foot)}</p>
    </div>
    <nav aria-label="Links">
      <a href="${repository}">${escape(w.links.code)}</a>
      <a href="https://discord.miracinema.app">${escape(w.links.discord)}</a>
      <a href="${repository}/releases">${escape(w.links.releases)}</a>
      <a href="${repository}/blob/main/${lang === 'en' ? '' : 'docs/'}SECURITY${lang === 'en' ? '' : '.fr'}.md">${escape(w.links.security)}</a>
      <a href="${otherHref}" hreflang="${other}" lang="${other}">${escape(w.other)}</a>
    </nav>
  </footer>
</body>
</html>
`;
}

// GitHub Pages' page for an address that leads nowhere: served at any depth, so its links start at the root.
const lost = () => `<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
  <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src 'self' data:; style-src 'self'; font-src 'self'; base-uri 'none'; form-action 'none'">
  <meta name="referrer" content="no-referrer">
  <meta name="robots" content="noindex">
  <title>Page not found · Mira wiki</title>
  <meta name="theme-color" content="#000000">
  <link rel="icon" href="/img/mark.svg" type="image/svg+xml">
  <link rel="stylesheet" href="/css/wiki.css">
</head>
<body>
  <main class="lost">
    <img src="/img/mark.svg" alt="" width="56" height="56">
    <p class="code num">404</p>
    <h1>This page isn’t in the wiki.</h1>
    <p lang="fr">Cette page n’est pas dans le wiki.</p>
    <div class="actions">
      <a class="btn primary" href="/">Wiki home</a>
      <a class="btn quiet" href="/fr/" lang="fr">Accueil du wiki</a>
    </div>
  </main>
</body>
</html>
`;

export function buildWiki(out, version, source = 'wiki') {
  const nav = JSON.parse(readFileSync(join(source, 'nav.json'), 'utf8'));
  const slugs = nav.flatMap(group => group.pages);
  const figures = JSON.parse(readFileSync(join(source, 'figures.json'), 'utf8'));
  const problems = [];
  for (const lang of languages) {
    const files = readdirSync(join(source, lang)).filter(name => name.endsWith('.md')).map(name => name.slice(0, -3));
    for (const name of files) if (!slugs.includes(name)) problems.push(`wiki/${lang}/${name}.md is in no group of wiki/nav.json`);
    for (const slug of slugs) if (!files.includes(slug)) problems.push(`wiki/${lang}/${slug}.md is missing`);
  }
  if (problems.length) throw new Error(problems.join('\n'));

  rmSync(out, { recursive: true, force: true });
  // What the pages share with the showcase site: the font, the mark, the icons and the share cards. The stylesheet is
  // the wiki's own (wiki/css/wiki.css), so a new look of the site never changes the wiki by accident.
  for (const file of ['fonts/nunito.woff2', 'fonts/OFL.txt', 'img/mark.svg', 'img/icons.svg', 'img/icon-192.png',
    'img/icon-512.png', 'img/apple-touch-icon.png', 'img/share.jpg', 'img/share-en.jpg', 'css/wiki.css', 'js/wiki.js', 'js/device.js']) {
    mkdirSync(dirname(join(out, file)), { recursive: true });
    copyFileSync(join(/^(css|js)\//.test(file) ? source : 'site', file), join(out, file));
  }
  writeFileSync(join(out, 'css/figures.css'), figureStyles(figures));
  mkdirSync(join(out, 'img/wiki'), { recursive: true });
  for (const [name, { layout, credit, ...shots }] of Object.entries(figures)) {
    for (const device of Object.keys(shots)) for (const half of ['', '-half']) copyFileSync(join(source, 'img', `${name}-${device}${half}.webp`), join(out, 'img/wiki', `${name}-${device}${half}.webp`));
  }
  const urls = [];
  for (const lang of languages) {
    const pages = new Map(slugs.map(slug => {
      const file = join(source, lang, `${slug}.md`);
      const { fields, body } = frontMatter(readFileSync(file, 'utf8'), file);
      try {
        return [slug, { slug, file, fields, body: published(body, version) }];
      } catch (error) { throw new Error(`${file}: ${error.message}`); }
    }));
    const labels = slug => pages.get(slug).fields.short ?? pages.get(slug).fields.title;
    const localNav = nav.map(group => ({ title: group.title, pages: group.pages.map(slug => ({ slug, label: labels(slug) })) }));
    const order = localNav.flatMap(group => group.pages);
    // Each page rendered once to know its headings, then again with links checked against them.
    const anchors = new Map([...pages.values()].map(p => {
      try {
        return [p.slug, new Set(render(p.body, { figures, lang }).headings.map(h => h.id))];
      } catch (error) { throw new Error(`${p.file}: ${error.message}`); }
    }));
    const index = [];
    for (const p of pages.values()) {
      const here = folder(lang, p.slug);
      const link = target => {
        if (/^(https?:|mailto:)/.test(target)) return target;
        const [path, hash] = target.split('#');
        const slug = path === '' ? p.slug : path.replace(/\.md$/, '');
        if (!pages.has(slug)) { problems.push(`${p.file}: link to ${target}, no such page`); return target; }
        if (hash && !anchors.get(slug).has(hash)) problems.push(`${p.file}: link to ${target}, no such heading`);
        return path === '' ? `#${hash}` : `${relative(here, folder(lang, slug))}${hash ? `#${hash}` : ''}`;
      };
      const rendered = render(p.body, { link, callouts: words[lang].callouts, anchor: words[lang].anchor, figures, lang });
      const at = order.findIndex(item => item.slug === p.slug);
      const html = page({
        lang, slug: p.slug, fields: p.fields, html: rendered.html, headings: rendered.headings, nav: localNav,
        previous: order[at - 1], next: order[at + 1], version,
      });
      const target = join(out, here, 'index.html');
      mkdirSync(dirname(target), { recursive: true });
      writeFileSync(target, lang === 'fr' ? unbreakable(html) : html);
      urls.push(`${origin}/${here}`);
      // Search: one entry for the page, one for each section, with its words.
      const url = relative(folder(lang, 'index'), here);
      const sections = rendered.html.split(/(?=<h[23] id=")/);
      index.push({ p: p.fields.title, s: '', u: url, t: plain(`${p.fields.description} ${sections[0]}`) });
      for (const section of sections.slice(1)) {
        const id = section.match(/^<h[23] id="([^"]+)"/)[1];
        const title = plain(section.match(/^<h[23][^>]*>([\s\S]*?)<\/h[23]>/)[1]);
        index.push({ p: p.fields.title, s: title, u: `${url}#${id}`, t: plain(section.replace(/^<h[23][^>]*>[\s\S]*?<\/h[23]>/, '')) });
      }
    }
    writeFileSync(join(out, folder(lang, 'index'), 'search.json'), JSON.stringify(index));
  }
  if (problems.length) throw new Error(problems.join('\n'));
  writeFileSync(join(out, 'sitemap.xml'), `<?xml version="1.0" encoding="UTF-8"?>
<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
${urls.map(url => `  <url><loc>${url}</loc></url>`).join('\n')}
</urlset>
`);
  writeFileSync(join(out, 'robots.txt'), `User-agent: *\nAllow: /\nSitemap: ${origin}/sitemap.xml\n`);
  // GitHub Pages: the custom domain, and no Jekyll (it would hide nothing here, but costs a build).
  writeFileSync(join(out, 'CNAME'), `${new URL(origin).host}\n`);
  writeFileSync(join(out, '.nojekyll'), '');
  writeFileSync(join(out, '404.html'), lost());
  return urls.length;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const [version, out = 'dist/wiki'] = process.argv.slice(2);
  if (!/^\d+\.\d+\.\d+$/.test(version ?? '')) {
    console.error('Usage: node tools/site/wiki.mjs <x.y.z> [out]');
    process.exit(1);
  }
  console.log(`${out}: ${buildWiki(out, version)} pages`);
}
