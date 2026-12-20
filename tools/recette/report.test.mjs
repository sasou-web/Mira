// tools/recette/report.mjs: a step passes only when everything it lists passed; a test run again after a failure counts
// by its last run; a check renamed (absent from the results) is « not run »; every check of steps.json is named by
// the Mac's self-check, every test a UI test of the iPhone.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { checkLines, report, testOutcomes } from './report.mjs';

const steps = [
  { code: 'I1', platform: 'iphone', title: 'One', tests: ['MiraUITests/testA'], left: null },
  { code: 'I2', platform: 'iphone', title: 'Two', tests: ['RecetteTests/testB'], left: 'Under a finger.' },
  { code: 'I3', platform: 'iphone', title: 'Three', tests: [], left: 'Everything.' },
  { code: 'M1', platform: 'mac', title: 'Mac', jobs: ['update'], checks: ['trousseau'], left: null },
];

test('a test failed then passed counts as passed; one never run fails its step', () => {
  const log = "Test Case '-[MiraUITests.MiraUITests testA]' failed (3 s).\nTest Case '-[MiraUITests.MiraUITests testA]' passed (2 s).\n";
  const { text, failed } = report('iphone', { tests: testOutcomes([log]), screens: ['I2-shot'] }, steps);
  assert.match(text, /\| I1 \| One \| ✅ \| testA \| — \|/);
  assert.match(text, /\| I2 \| Two \| ❌ \| \*\*testB \(not run\)\*\*<br>🖼 I2-shot \| Under a finger\. \|/);
  assert.match(text, /\| I3 \| Three \| — \| — \| Everything\. \|/);
  assert.deepEqual(failed, ['I2: testB (not run)']);
});

test("the Mac's lines and its jobs", () => {
  const checks = checkLines(['PASS  trousseau : écrire — ok\nFAIL  autre chose\n']);
  assert.deepEqual(checks, [{ ok: true, name: 'trousseau : écrire' }, { ok: false, name: 'autre chose' }]);
  assert.deepEqual(report('mac', { checks, jobs: new Map([['update', 'success']]) }, steps).failed, []);
  assert.deepEqual(report('mac', { checks, jobs: new Map([['update', 'failure']]) }, steps).failed, ['M1: mac.yml: update (failure)']);
});

test("steps.json names real checks and real UI tests", () => {
  const all = JSON.parse(readFileSync(new URL('steps.json', import.meta.url), 'utf8')).steps;
  // Where the Mac's checks are named: its self-check, the player's safety shared with Windows, their cases.
  const named = ['src/Mira.Mac/Checks/', 'src/Mira.Desktop/Checks/', 'tests/fixtures/'].flatMap((dir) => {
    const at = new URL(`../../${dir}`, import.meta.url);
    return readdirSync(at).filter((f) => /\.(cs|json)$/.test(f)).map((f) => readFileSync(new URL(f, at), 'utf8'));
  }).join('\n');
  const folder = new URL('../../src/Mira.iOS/MiraUITests/', import.meta.url);
  const swift = readdirSync(folder).filter((f) => f.endsWith('.swift')).map((f) => readFileSync(new URL(f, folder), 'utf8')).join('\n');
  for (const step of all) {
    assert.match(step.code, /^[IM]\d{1,2}$/);
    assert.ok(step.left === null || step.left.length > 0, step.code);
    // A name made of parts (« lecteur : » + « sous-titres au départ, » + a case, « … (OpenGL) »): its first part.
    for (const check of step.checks ?? []) {
      const first = check.split(/,| \(/)[0];
      assert.ok(named.includes(first) || named.includes(first.replace(/^[^:]+ : /, '')), `${step.code}: no check « ${check} » on the Mac`);
    }
    for (const name of step.tests ?? []) {
      const [type, method] = name.split('/');
      assert.match(swift, new RegExp(`class ${type}\\b[\\s\\S]*func ${method}\\(`), `${step.code}: no ${name}`);
    }
  }
});
