// node --test tools/changelog.test.mjs
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { problems, release, sections, waiting } from './changelog.mjs';

const one = '- **One (Windows)**: first.', two = '- **Two (Mac)**: second.', three = '- **Three (iPhone)**: third.';
const changelog = `# Changelog\n\n> A note.\n\n## 0.9.2 — 2026-12-02\n\n${one}\n\n## 0.9.1 — 2026-12-01\n\n${two}\n`;
const only = (list, pattern) => { assert.equal(list.length, 1, list.join('\n')); assert.match(list[0], pattern); };

test('a new version goes on top, the files one after the other by name, the rest untouched', () => {
  const files = { 'b-topic.md': `${two}\n`, 'a-topic.md': `${three}\n\n- **Four (Mac)**: fourth.\n` };
  const written = release(changelog, files, '0.9.10', '2026-12-10');
  assert.equal(written, changelog.replace('## 0.9.2', `## 0.9.10 — 2026-12-10\n\n${three}\n- **Four (Mac)**: fourth.\n${two}\n\n## 0.9.2`));
  assert.deepEqual(problems(written, {}, { changelog, files }), []);
});
test('what came after the preparation is added to the version, dated again', () => {
  const written = release(changelog, { 'late.md': three }, '0.9.2', '2026-12-03');
  assert.equal(written, changelog.replace('2026-12-02', '2026-12-03').replace(one, `${one}\n${three}`));
  assert.deepEqual(problems(written, {}, { changelog, files: { 'late.md': three } }), []);
  const first = `## 0.9.1 — 2026-12-01\n\n${one}\n`;
  assert.equal(release(first, { 'late.md': three }, '0.9.1', '2026-12-01'), `## 0.9.1 — 2026-12-01\n\n${one}\n${three}\n`);
});
test('nothing to release, an older version and a file without versions are refused', () => {
  assert.throws(() => release(changelog, {}, '0.9.3', '2026-12-03'), /Nothing/);
  assert.throws(() => release(changelog, { 'a.md': three }, '0.9.1', '2026-12-03'), /not newer/);
  assert.throws(() => release('# Changelog\n', { 'a.md': three }, '0.9.3', '2026-12-03'), /no version/);
});

test('a line written straight into CHANGELOG.md is refused, a correction is not', () => {
  const base = { changelog, files: {} };
  only(problems(changelog.replace(one, `${three}\n${one}`), {}, base), /1 more entry .*changelog\/<topic>\.md/);
  only(problems(changelog.replace('## 0.9.2', `## Unreleased\n\n${three}\n\n## 0.9.2`), {}, base), /“## Unreleased” is not a version/);
  assert.deepEqual(problems(changelog.replace('first', 'the first'), { 'topic.md': three }, base), []);
});
test('what a merge of both sides used to leave is refused: an entry or a version twice, a version out of place', () => {
  only(problems(changelog.replace(one, `${one}\n${one}`), {}), /same entry twice under “## 0\.9\.2/);
  const doubled = problems(`${changelog}\n## 0.9.2 — 2026-12-02\n\n${three}\n`, {});
  assert.match(doubled.join('\n'), /0\.9\.2 is there twice/);
  assert.match(doubled.join('\n'), /0\.9\.2 comes after 0\.9\.1/);
  assert.deepEqual(problems(changelog.replace('0.9.2 ', '0.9.10 '), {}), []);
});
test('a file holds entries, a line each, under a plain name, and no title twice', () => {
  assert.deepEqual(problems(changelog, { 'mini-player-2.md': `${two}\n${three}\n` }), []);
  assert.deepEqual(problems(changelog, { 'windows.md': `${three}\r\n` }), []);
  only(problems(changelog, { 'Mini player.md': three }), /name it after its topic/);
  only(problems(changelog, { 'notes.txt': three }), /name it after its topic/);
  only(problems(changelog, { 'empty.md': '\n' }), /empty/);
  only(problems(changelog, { 'title.md': `## Unreleased\n\n${three}` }), /not “- \*\*Title/);
  only(problems(changelog, { 'wrapped.md': `${three}\n  and more` }), /and more/);
  only(problems(changelog, { 'a.md': three, 'b.md': `${three} Again.` }), /Three \(iPhone\)” is there twice/);
});
test('entries are read whatever the line endings', () => {
  assert.deepEqual(sections(changelog.replaceAll('\n', '\r\n')).map((section) => [section.version, section.date, section.entries]), [['0.9.2', '2026-12-02', [one]], ['0.9.1', '2026-12-01', [two]]]);
  assert.deepEqual(waiting({ 'a.md': `${one}\r\n${two}\r\n` }), [one, two]);
});

// The real commands, on a small repository: two branches, one file each, then the version.
test('two branches merge without a conflict nor a line twice, and the version takes both', () => {
  const root = mkdtempSync(join(tmpdir(), 'mira-changelog-'));
  try {
    const git = (...args) => execFileSync('git', ['-c', 'user.name=Mira', '-c', 'user.email=mira@example.invalid', '-c', 'commit.gpgsign=false', ...args], { cwd: root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
    const node = (...args) => spawnSync(process.execPath, ['tools/changelog.mjs', ...args], { cwd: root, encoding: 'utf8', env: { ...process.env, GITHUB_ACTIONS: '' } });
    const write = (name, text) => writeFileSync(join(root, name), text);
    for (const folder of ['tools', 'changelog', 'src/Mira.Core']) mkdirSync(join(root, folder), { recursive: true });
    cpSync(fileURLToPath(new URL('changelog.mjs', import.meta.url)), join(root, 'tools/changelog.mjs'));
    write('CHANGELOG.md', changelog); write('changelog/README.md', '# How\n'); write('src/Mira.Core/WhatsNew.json', '[{ "version": "0.9.3", "date": "2026-12-03" }]');
    git('init', '-q', '-b', 'main'); git('add', '.'); git('commit', '-qm', 'Start');
    assert.match(node().stdout, /Nothing yet/);
    for (const [branch, entry] of [['left', two], ['right', three]]) {
      git('checkout', '-q', '-b', branch, 'main'); write(`changelog/${branch}.md`, `${entry}\n`); git('add', '.'); git('commit', '-qm', branch);
      assert.equal(node('check', 'main').status, 0);
    }
    git('rebase', '-q', 'left');
    assert.equal(node().stdout, `${two}\n${three}\n`);

    write('CHANGELOG.md', changelog.replace(one, `${three}\n${one}`));
    const refused = node('check', 'HEAD');
    assert.equal(refused.status, 1); assert.match(refused.stdout, /1 more entry/);
    git('checkout', '-q', '--', 'CHANGELOG.md');

    assert.match(node('release', '0.9.4').stderr, /WhatsNew\.json first/);
    assert.equal(node('release', '0.9.3').status, 0);
    assert.equal(readFileSync(join(root, 'CHANGELOG.md'), 'utf8'), changelog.replace('## 0.9.2', `## 0.9.3 — 2026-12-03\n\n${two}\n${three}\n\n## 0.9.2`));
    assert.deepEqual(readdirSync(join(root, 'changelog')), ['README.md']);
    assert.equal(node('check', 'HEAD').status, 0);
    assert.equal(node('nonsense').status, 1);
  } finally { rmSync(root, { recursive: true, force: true }); }
  assert.equal(existsSync(root), false);
});
