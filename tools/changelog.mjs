// CHANGELOG.md, written from one small file per pull request (changelog/<topic>.md, docs/DECISIONS.md, 2026-12-26):
//   node tools/changelog.mjs                   what the next version has so far
//   node tools/changelog.mjs check [base]      what is wrong, if anything; with a commit, that no pull request wrote
//                                              its lines straight into a version already there (ci.yml)
//   node tools/changelog.mjs release <x.y.z>   the files become the version's section and go, on the preparation branch;
//                                              dated as its entry in WhatsNew.json; again: what came since is added
// Tests: node --test tools/changelog.test.mjs.
import { execFileSync } from 'node:child_process';
import { readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const FOLDER = 'changelog';
const ENTRY = /^- \*\*(.+?)\*\*: \S/;
const HEADING = /^## (\d+\.\d+\.\d+) — (\d{4}-\d\d-\d\d)$/;
const lines = (text) => text.split(/\r?\n/);
const isEntry = (line) => line.startsWith('- ');
const titleOf = (line) => ENTRY.exec(line)?.[1];

/** [{ heading, version, date, entries }], in the file's order; no version for a heading that is not one. */
export function sections(changelog) {
  const found = [];
  for (const line of lines(changelog)) {
    if (line.startsWith('## ')) {
      const [, version, date] = HEADING.exec(line) ?? [];
      found.push({ heading: line, version, date, entries: [] });
    } else if (isEntry(line)) found.at(-1)?.entries.push(line);
  }
  return found;
}

/** The entries of changelog/'s files, { 'topic.md': text }, a file after the other by name. */
export const waiting = (files) => Object.keys(files).sort().flatMap((name) => lines(files[name]).filter(isEntry));

const newer = (a, b) => {
  const [x, y] = [a, b].map((version) => version.split('.').map(Number));
  const at = x.findIndex((number, index) => number !== y[index]);
  return at >= 0 && x[at] > y[at];
};
function* twice(values) {
  const seen = new Set();
  for (const value of values) { if (seen.has(value)) yield value; seen.add(value); }
}

/** What is wrong, a sentence each. `base`: the same two before the pull request, { changelog, files }. */
export function problems(changelog, files, base) {
  const wrong = [];
  const all = sections(changelog);
  for (const { heading, version } of all)
    if (!version) wrong.push(`CHANGELOG.md: “${heading}” is not a version (## x.y.z — yyyy-mm-dd). What is not released yet goes in ${FOLDER}/<topic>.md.`);
  const versions = all.filter((section) => section.version);
  for (const version of twice(versions.map((section) => section.version))) wrong.push(`CHANGELOG.md: ${version} is there twice.`);
  for (const [index, { version }] of versions.entries())
    if (index && newer(version, versions[index - 1].version)) wrong.push(`CHANGELOG.md: ${version} comes after ${versions[index - 1].version}.`);
  for (const { heading, entries } of all)
    for (const entry of twice(entries)) wrong.push(`CHANGELOG.md: the same entry twice under “${heading}”: ${entry.slice(0, 80)}…`);

  for (const [name, text] of Object.entries(files)) {
    if (!/^[a-z0-9]+(-[a-z0-9]+)*\.md$/.test(name)) wrong.push(`${FOLDER}/${name}: name it after its topic, in small letters, digits and hyphens, .md.`);
    const written = lines(text).filter((line) => line.trim());
    if (!written.length) wrong.push(`${FOLDER}/${name}: empty.`);
    for (const line of written) if (!ENTRY.test(line)) wrong.push(`${FOLDER}/${name}: not “- **Title (Windows, Mac)**: text”, on one line: ${line.slice(0, 80)}`);
  }
  for (const title of twice(waiting(files).map(titleOf).filter(Boolean))) wrong.push(`${FOLDER}/: “${title}” is there twice.`);

  if (base) {
    // A line corrected, or moved from a version to another, is fine: only the count tells of one more. A version
    // prepared but not published yet takes what came since, which leaves changelog/ in the same pull request.
    const known = new Set(sections(base.changelog).map((section) => section.version));
    const count = (text) => sections(text).filter((section) => known.has(section.version)).reduce((sum, section) => sum + section.entries.length, 0);
    const more = count(changelog) - count(base.changelog);
    if (more > 0 && Object.keys(base.files).every((name) => name in files))
      wrong.push(`CHANGELOG.md: ${more} more ${more > 1 ? 'entries' : 'entry'} in a version already there. A pull request writes its own in ${FOLDER}/<topic>.md, never in CHANGELOG.md.`);
  }
  return wrong;
}

/** CHANGELOG.md with the waiting entries under `version`: a new section on top, or the end of its own if it has one. */
export function release(changelog, files, version, date) {
  const entries = waiting(files);
  if (!entries.length) throw new Error(`Nothing in ${FOLDER}/ to release.`);
  const text = lines(changelog);
  const at = text.findIndex((line) => line.startsWith('## '));
  const top = HEADING.exec(text[at] ?? '');
  if (!top) throw new Error('CHANGELOG.md: no version on top.');
  if (top[1] === version) {
    const next = text.findIndex((line, index) => index > at && line.startsWith('## '));
    let end = next < 0 ? text.length : next;
    while (!text[end - 1].trim()) end--;
    text.splice(end, 0, ...entries);
    text[at] = `## ${version} — ${date}`;
  } else {
    if (!newer(version, top[1])) throw new Error(`${version} is not newer than ${top[1]}.`);
    text.splice(at, 0, `## ${version} — ${date}`, '', ...entries, '');
  }
  return text.join('\n');
}

function main([command, argument]) {
  const root = fileURLToPath(new URL('..', import.meta.url));
  const path = join(root, 'CHANGELOG.md');
  const git = (...args) => execFileSync('git', args, { cwd: root, encoding: 'utf8', maxBuffer: 64 << 20 });
  const isTopic = (name) => name !== 'README.md';
  const changelog = readFileSync(path, 'utf8');
  const files = Object.fromEntries(readdirSync(join(root, FOLDER)).filter(isTopic).map((name) => [name, readFileSync(join(root, FOLDER, name), 'utf8')]));

  if (!command) return console.log(waiting(files).join('\n') || 'Nothing yet.');
  if (command === 'check') {
    const base = argument && {
      changelog: git('show', `${argument}:CHANGELOG.md`),
      files: Object.fromEntries(git('ls-tree', '--name-only', `${argument}:`).split('\n').includes(FOLDER)
        ? git('ls-tree', '--name-only', `${argument}:${FOLDER}`).split('\n').filter((name) => name && isTopic(name)).map((name) => [name, '']) : []),
    };
    const wrong = problems(changelog, files, base);
    for (const problem of wrong) console.log(process.env.GITHUB_ACTIONS ? `::error::${problem}` : problem);
    if (wrong.length) process.exitCode = 1; else console.log(`CHANGELOG.md is fine; ${waiting(files).length} waiting for the next version.`);
    return;
  }
  if (command === 'release' && /^\d+\.\d+\.\d+$/.test(argument ?? '')) {
    const wrong = problems(changelog, files);
    if (wrong.length) throw new Error(wrong.join('\n'));
    const date = JSON.parse(readFileSync(join(root, 'src/Mira.Core/WhatsNew.json'), 'utf8')).find((entry) => entry.version === argument)?.date;
    if (!date) throw new Error(`Write the entry of ${argument} in src/Mira.Core/WhatsNew.json first: its date is the section's.`);
    writeFileSync(path, release(changelog, files, argument, date));
    for (const name of Object.keys(files)) rmSync(join(root, FOLDER, name));
    return console.log(`${waiting(files).length} under ${argument} — ${date}. Read them again: what people gain most comes first.`);
  }
  throw new Error('node tools/changelog.mjs [check [base] | release <x.y.z>]');
}
if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  try { main(process.argv.slice(2)); } catch (error) { console.error(error.message); process.exitCode = 1; }
}
