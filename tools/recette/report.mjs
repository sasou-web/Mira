// The short recette's report, step by step (tools/recette/steps.json): for each step of a platform, whether what the CI
// plays instead of a person passed, its proof, and what is left for a real device. Markdown, for a run's summary.
//   node tools/recette/report.mjs iphone <tests.log>… [--screens <folder>…]
//     the logs of xcodebuild test (lines « Test Case '-[MiraUITests.Class test]' passed »), the captures' folders
//   node tools/recette/report.mjs mac <results.txt>… [--job name=outcome]…
//     the self-check's results (lines « PASS  name — detail »), mac.yml's steps that check alone (success, failure…)
// Exits 1 when a step that the CI plays failed or did not run.
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

export function report(platform, { tests = new Map(), checks = [], jobs = new Map(), screens = [] }, steps) {
  const rows = [], failed = [];
  for (const step of steps.filter((s) => s.platform === platform)) {
    const proofs = [];
    for (const test of step.tests ?? []) proofs.push({ name: test.split('/').pop(), outcome: tests.get(test) ?? 'not run' });
    for (const job of step.jobs ?? []) proofs.push({ name: `mac.yml: ${job}`, outcome: jobs.get(job) ?? 'not run' });
    for (const check of step.checks ?? []) {
      const found = checks.filter((c) => c.name.startsWith(check));
      const outcome = !found.length ? 'not run' : found.every((c) => c.ok) ? 'passed' : 'failed';
      proofs.push({ name: check, outcome });
    }
    const pictures = screens.filter((name) => name.startsWith(`${step.code}-`));
    const bad = proofs.filter((p) => p.outcome !== 'passed' && p.outcome !== 'success');
    const result = !proofs.length ? '—' : bad.length ? '❌' : '✅';
    if (bad.length) failed.push(`${step.code}: ${bad.map((p) => `${p.name} (${p.outcome})`).join(', ')}`);
    const proof = proofs.map((p) => `${p.outcome === 'passed' || p.outcome === 'success' ? '' : '**'}${p.name}${p.outcome === 'passed' || p.outcome === 'success' ? '' : ` (${p.outcome})**`}`)
      .concat(pictures.map((name) => `🖼 ${name}`)).join('<br>') || '—';
    rows.push(`| ${step.code} | ${step.title} | ${result} | ${proof} | ${step.left ?? '—'} |`);
  }
  const left = steps.filter((s) => s.platform === platform && s.left);
  const lines = [
    `## Short recette, ${platform === 'mac' ? 'Mac' : 'iPhone'}`,
    '',
    `${rows.length - left.length} of ${rows.length} steps played by the CI alone; ${left.length} still ask a real ${platform === 'mac' ? 'Mac' : 'iPhone'} for part or all of them.`,
    '',
    '| Step | What | CI | Proof | Left for a real device |',
    '| --- | --- | --- | --- | --- |',
    ...rows,
  ];
  if (failed.length) lines.push('', '**Failed or not run:**', ...failed.map((f) => `- ${f}`));
  return { text: lines.join('\n') + '\n', failed };
}

/** The last outcome of each UI test (a test run again after a failure counts by its last run). */
export function testOutcomes(logs) {
  const outcomes = new Map();
  for (const log of logs)
    for (const m of log.matchAll(/Test Case '-\[(\w+)\.(\w+) (\w+)\]' (passed|failed|skipped)/g)) outcomes.set(`${m[2]}/${m[3]}`, m[4]);
  return outcomes;
}

/** The self-check's lines: « PASS  name — detail », « FAIL  name ». */
export function checkLines(texts) {
  return texts.flatMap((text) => text.split('\n').map((line) => /^(PASS|FAIL)\s+(.*?)(?: — .*)?$/.exec(line.trim())).filter(Boolean)
    .map((m) => ({ ok: m[1] === 'PASS', name: m[2] })));
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const [platform, ...rest] = process.argv.slice(2);
  if (!['iphone', 'mac'].includes(platform)) { console.error('usage: report.mjs iphone|mac <files>… [--screens <folder>…] [--job name=outcome]…'); process.exit(2); }
  const files = [], folders = [], jobs = new Map();
  for (let i = 0, list = files; i < rest.length; i++) {
    if (rest[i] === '--screens') { list = folders; continue; }
    if (rest[i] === '--job') { const [name, outcome] = (rest[++i] ?? '').split('='); jobs.set(name, outcome || 'not run'); continue; }
    list.push(rest[i]);
  }
  const texts = files.filter((f) => existsSync(f)).map((f) => readFileSync(f, 'utf8'));
  const screens = folders.filter((f) => existsSync(f)).flatMap((f) => readdirSync(f)).filter((n) => n.endsWith('.png')).map((n) => n.slice(0, -4)).sort();
  const steps = JSON.parse(readFileSync(new URL('steps.json', import.meta.url), 'utf8')).steps;
  const { text, failed } = report(platform, { tests: testOutcomes(texts), checks: checkLines(texts), jobs, screens }, steps);
  process.stdout.write(text);
  process.exit(failed.length ? 1 : 0);
}
