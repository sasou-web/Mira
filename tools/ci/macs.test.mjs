// node --test tools/ci/macs.test.mjs
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { ATTEMPTS, PATHS, candidates, due, onlyLackedMac, wanted } from './macs.mjs';

const NO_MAC = 'The job was not acquired by Runner of type hosted even after multiple attempts';
const lost = { id: 1, conclusion: 'cancelled', runner_id: 0 };
const passed = { id: 2, conclusion: 'success', runner_id: 7 };
const failed = { id: 3, conclusion: 'failure', runner_id: 8 };
const notes = (texts) => (id) => texts[id] ?? [];

test('a run whose only trouble is a Mac that never came is run again', () => {
  assert.equal(onlyLackedMac([lost, passed, { id: 4, conclusion: 'skipped' }], notes({ 1: ['Due to capacity constraints…', NO_MAC] })), true);
});
test('a real failure, a cancellation by hand or by a new push, and a run that passed are left alone', () => {
  assert.equal(onlyLackedMac([lost, failed], notes({ 1: [NO_MAC] })), false);
  assert.equal(onlyLackedMac([lost], notes({ 1: ['The run was canceled by @someone.'] })), false);
  assert.equal(onlyLackedMac([{ id: 1, conclusion: 'cancelled', runner_id: 9 }], notes({ 1: [NO_MAC] })), false);
  assert.equal(onlyLackedMac([passed], notes({})), false);
});

const base = { id: 10, status: 'completed', conclusion: 'failure', run_attempt: 1, event: 'pull_request', head_branch: 'topic', head_sha: 'a', head_repository: { full_name: 'sasou-web/Mira' } };
const chosen = (...runs) => candidates(runs.map((run) => ({ ...base, ...run })), 'sasou-web/mira').map((run) => run.id);
test('only the latest run of a branch, ended red, of this repository, not a release, not tried too often', () => {
  assert.deepEqual(chosen({}), [10]);
  assert.deepEqual(chosen({}, { id: 11, conclusion: 'success' }), []);
  assert.deepEqual(chosen({}, { id: 11, head_branch: 'other', status: 'in_progress', conclusion: null }), [10]);
  assert.deepEqual(chosen({ status: 'queued', conclusion: null }), []);
  assert.deepEqual(chosen({ head_repository: { full_name: 'someone/Mira' } }), []);
  assert.deepEqual(chosen({ head_repository: null }), []);
  // A fork's newer run on a branch of the same name says nothing of ours.
  assert.deepEqual(chosen({}, { id: 11, head_repository: { full_name: 'someone/Mira' } }), [10]);
  assert.deepEqual(chosen({}, { id: 11, head_repository: null }), [10]);
  assert.deepEqual(chosen({ head_branch: 'release/v1.2.3' }), []);
  assert.deepEqual(chosen({ run_attempt: ATTEMPTS - 1 }), [10]);
  assert.deepEqual(chosen({ run_attempt: ATTEMPTS }), []);
});

const onMain = (head_sha, conclusion, status = 'completed') => ({ head_sha, conclusion, status });
const is = (answer, runs, { files = [], lacked = false } = {}) =>
  assert.match(due('new', runs, (from) => { assert.equal(from, 'old'); return files; }, () => lacked), answer);
test('main is checked when what the workflow checks changed since it last passed', () => {
  is(/^yes/, [onMain('old', 'success')], { files: ['src/Mira.Mac/App.axaml'] });
  is(/^no: nothing/, [onMain('old', 'success')]);
  is(/^yes: main never/, []);
  // The night before failed on another commit: compared with the last one that passed.
  is(/^yes/, [onMain('mid', 'failure'), onMain('old', 'success')], { files: ['x'] });
});
test('a commit already checked is not checked again, unless no Mac came for it', () => {
  is(/^no: already/, [onMain('new', null, 'queued')]);
  is(/^no: this commit/, [onMain('new', 'success')]);
  is(/^no: this commit/, [onMain('new', 'failure'), onMain('old', 'success')], { files: ['x'] });
  is(/^yes/, [onMain('new', 'failure'), onMain('old', 'success')], { files: ['x'], lacked: true });
});

test('main is asked for once a day, at the first occasion from 1:30 UTC', () => {
  const at = (time, ...asked) => wanted(asked.map((created_at) => ({ created_at })), Date.parse(`2026-12-24T${time}Z`));
  assert.equal(at('01:29:59', '2026-12-23T14:00:00Z'), false);
  assert.equal(at('01:30:00', '2026-12-23T22:56:08Z'), true);
  assert.equal(at('01:29:59', '2026-12-23T01:00:00Z'), true);
  assert.equal(at('17:00:00', '2026-12-24T01:29:00Z'), true);
  assert.equal(at('02:41:00', '2026-12-24T01:43:10Z', '2026-12-23T01:41:00Z'), false);
});

test('what a pull request starts a Mac for is also checked on main at night', () => {
  for (const [workflow, paths] of Object.entries(PATHS)) {
    const text = readFileSync(new URL(`../../.github/workflows/${workflow}`, import.meta.url), 'utf8');
    const listed = [...text.match(/pull_request:[\s\S]*?paths: \[(.*)\]/)[1].matchAll(/"([^"]+)"/g)].map((match) => match[1].replace(/\/\*\*$/, ''));
    for (const path of listed) assert.ok(paths.some((mine) => path === mine || path.startsWith(`${mine}/`)), `${workflow}: ${path}`);
    assert.doesNotMatch(text, /^ {2}push:/m, `${workflow} would take a Mac at every merge again`);
  }
});
