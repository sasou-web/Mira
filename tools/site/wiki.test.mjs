// The wiki's Markdown and its build: node --test tools/site/wiki.test.mjs (run by site.yml).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, writeFileSync, readFileSync, cpSync, existsSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { inline, render, slugify, frontMatter, published, figure, figureStyles, buildWiki } from './wiki.mjs';

test('inline: escapes HTML, keeps kbd, code is literal', () => {
  assert.equal(inline('<b> & **bold**'), '&lt;b&gt; &amp; <strong>bold</strong>');
  assert.equal(inline('<kbd>F1</kbd>'), '<kbd>F1</kbd>');
  assert.equal(inline('`**not bold**`'), '<code>**not bold**</code>');
  assert.equal(inline('<script>x</script>'), '&lt;script&gt;x&lt;/script&gt;');
});

test('inline: outside links get noopener, inside links go through the resolver', () => {
  assert.equal(inline('[a](https://example.com)'), '<a href="https://example.com" rel="noopener">a</a>');
  assert.equal(inline('[b](mac.md#updates)', () => '../mac/#updates'), '<a href="../mac/#updates">b</a>');
});

test('slugify drops accents and punctuation', () => {
  assert.equal(slugify('Quand Tailscale lui-même est en panne'), 'quand-tailscale-lui-meme-est-en-panne');
  assert.equal(slugify('Loin de la maison : la qualité'), 'loin-de-la-maison-la-qualite');
});

test('render: headings, nested lists with a tail, code, tables and callouts', () => {
  const { html, headings } = render([
    '## One',
    '1. First',
    '   - child',
    '   Back to the first item.',
    '2. Second',
    '',
    '```sh',
    'echo <hi>',
    '```',
    '',
    '| A | B |',
    '| --- | --- |',
    '| 1 | 2 |',
    '',
    '> [!WARNING]',
    '> Careful.',
    '',
    '## One',
  ].join('\n'));
  assert.deepEqual(headings.map(h => h.id), ['one', 'one-2']);
  assert.match(html, /<li>First<ul><li>child<\/li><\/ul><p>Back to the first item\.<\/p><\/li>/);
  assert.match(html, /echo &lt;hi&gt;/);
  assert.match(html, /<td>1<\/td><td>2<\/td>/);
  assert.match(html, /class="callout warning"/);
});

test('render refuses an unknown callout and an unclosed code block', () => {
  assert.throws(() => render('> [!DANGER]\n> no'));
  assert.throws(() => render('```\nnever closed'));
});

test('published: a line or a section waits for its version', () => {
  const page = [
    '| Key | Does |', '| --- | --- |', '| X | closes | {since 0.10.0}', '| I | shrinks |', '',
    '## New {since 0.10.0}', 'Text.', '### Part', 'More.', '', '## Old', 'Kept.',
  ].join('\n');
  assert.equal(published(page, '0.9.33'), '| Key | Does |\n| --- | --- |\n| I | shrinks |\n\n## Old\nKept.');
  for (const version of ['0.10.0', '0.10.1', '1.0.0']) {
    assert.equal(published(page, version), page.replaceAll(' {since 0.10.0}', ''));
  }
  assert.equal(published('### A {since 1.0.0}\nx\n### B\ny', '0.9.9'), '### B\ny');
  const changed = 'The old button. {until 1.0.0}\nThe new menu. {since 1.0.0}';
  assert.equal(published(changed, '0.9.33'), 'The old button.');
  assert.equal(published(changed, '1.0.0'), 'The new menu.');
  assert.throws(() => published('Gone {until} now', '0.9.33'));
  assert.throws(() => published('Soon {since 0.10}', '0.9.33'));
  assert.throws(() => published('{since 0.10.0} at the start', '0.9.33'));
});

const figures = {
  bar: {
    windows: { from: 'bar', size: [1000, 500], points: [[10, 50], [90, 50]], cuts: [[0, 40, 20, 20], [80, 40, 20, 20]] },
    iphone: { from: 'bar-phone', size: [400, 800], points: [null, [50, 90]] },
  },
  keys: { windows: { from: 'keys', size: [1000, 500], under: true, points: [[25, 80]] } },
};
const lines = ['The bar of a <window>.', '1. [Home](home.md) | Where it starts', '2. **Find** | Press <kbd>/</kbd>'];

test('figure: a picture for each device, numbered without a gap, its words under it', () => {
  const html = figure('bar', lines, { figures, link: () => '../home/' });
  const [windows, iphone] = html.split('<!--/shot-->');
  assert.match(windows, /class="shot s-bar-windows has-cuts first on-windows on-mac"/);
  assert.match(windows, /alt="Windows: The bar of a &lt;window&gt;\."/);
  assert.match(windows, /<a href="\.\.\/home\/" tabindex="-1" class="n p1" aria-hidden="true">1/);
  assert.match(windows, /<strong><a href="\.\.\/home\/">Home<\/a><\/strong><span>Where it starts<\/span>/);
  assert.match(windows, /<span class="only-mac">Shown on Windows\.<\/span>/);
  // Each cut has its own number; the whole picture has them all.
  assert.equal(windows.match(/class="n p1"/g).length, 2);
  // What this device doesn't have takes no number.
  assert.match(iphone, /on-iphone" data-again>/);
  assert.match(iphone, /<li class="l1">.*Find/);
  assert.doesNotMatch(iphone, /class="l2"/);
  assert.match(figure('bar', lines, { figures, lang: 'fr' }), /Image de l’app en anglais\./);
});

test('figure refuses what would leave a number without words, or words without a number', () => {
  assert.throws(() => figure('nowhere', lines, { figures }), /not in wiki\/figures\.json/);
  assert.throws(() => figure('bar', lines.slice(0, 2), { figures }), /1 lines for 2 points/);
  assert.throws(() => figure('bar', lines.slice(1), { figures }), /no description/);
  assert.throws(() => figure('bar', [lines[0], '1. No text', lines[2]], { figures }), /Title \| text/);
  const away = { bar: { windows: { ...figures.bar.windows, cuts: [[0, 40, 20, 20]] } } };
  assert.throws(() => figure('bar', lines, { figures: away }), /none of its cuts/);
});

test('figureStyles: where each number goes, on the whole picture and on its cuts', () => {
  const css = figureStyles(figures);
  assert.match(css, /\.s-bar-windows \.whole \.p2 \{ left: 90%; top: 50%; \}/);
  assert.match(css, /\.s-bar-windows \.c2 \.p2 \{ left: 50%; top: 50%; \}/);
  assert.match(css, /\.s-bar-windows \.c2 img \{ width: 500%; left: -400%; top: -200%; \}/);
  assert.match(css, /\.s-bar-iphone \.whole \.p1 \{ left: 50%; top: 90%; \}/);
  // Under the picture: the line goes up to 80 % of a picture half as tall as it is wide.
  assert.match(css, /\.s-keys-windows \.whole \.p1 \{ left: 25%; --line: 10cqw; \}/);
});

test('a table with a column for each device says whose column it is', () => {
  const { html } = render('| Action | Windows | Mac |\n| --- | --- | --- |\n| Find | A | B |');
  assert.match(html, /<th scope="col">Action<\/th><th scope="col" class="for-windows">/);
  assert.match(html, /<td>Find<\/td><td class="for-windows">A<\/td><td class="for-mac">B<\/td>/);
  assert.doesNotMatch(render('| Windows | Page |\n| --- | --- |\n| A | B |').html, /for-/);
});

test('front matter is required', () => {
  assert.deepEqual(frontMatter('---\ntitle: T\ndescription: D\n---\nbody', 'x.md').fields.title, 'T');
  assert.throws(() => frontMatter('# no front matter', 'x.md'));
});

test('build: every page in both languages, links and anchors checked', () => {
  const out = mkdtempSync(join(tmpdir(), 'wiki-'));
  try {
    assert.ok(buildWiki(out, '1.2.3') >= 2);
    assert.ok(existsSync(join(out, 'index.html')) && existsSync(join(out, 'fr/index.html')));
    assert.equal(readFileSync(join(out, 'CNAME'), 'utf8').trim(), 'wiki.miracinema.app');
    const windows = readFileSync(join(out, 'windows/index.html'), 'utf8');
    assert.ok(windows.includes('Mira-1.2.3-win-x64-setup.exe'));
    assert.ok(!windows.includes('__VERSION__'));
    assert.match(windows, /Content-Security-Policy/);
  } finally { rmSync(out, { recursive: true, force: true }); }
});

test('build refuses a link to a missing anchor', () => {
  const root = mkdtempSync(join(tmpdir(), 'wiki-src-'));
  const out = mkdtempSync(join(tmpdir(), 'wiki-out-'));
  try {
    cpSync('wiki', join(root, 'wiki'), { recursive: true });
    const page = join(root, 'wiki/en/faq.md');
    writeFileSync(page, readFileSync(page, 'utf8') + '\n[broken](mac.md#nowhere)\n');
    assert.throws(() => buildWiki(out, '1.2.3', join(root, 'wiki')), /nowhere/);
  } finally {
    rmSync(root, { recursive: true, force: true });
    rmSync(out, { recursive: true, force: true });
  }
});
