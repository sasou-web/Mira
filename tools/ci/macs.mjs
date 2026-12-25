// GitHub's Macs, few since November 2026 (docs/DECISIONS.md, 2026-12-23), for macs.yml:
//   node tools/ci/macs.mjs retry     the runs of ios.yml and mac.yml that got no Mac are run again
//   node tools/ci/macs.mjs nightly   main is checked on a Mac, once a day, when what that checks changed
//   node tools/ci/macs.mjs nightly now   the same, even if the day's check was asked for
// Both through gh (GH_TOKEN, GITHUB_REPOSITORY). Tests: node --test tools/ci/macs.test.mjs.
import { execFileSync } from 'node:child_process';
import { pathToFileURL } from 'node:url';

/** Tries of a run before its Mac is given up: about three hours, at the quarter of an hour GitHub looks for one. */
export const ATTEMPTS = 12;
/** Runs older than this are left alone. */
export const DAYS = 2;
/** What each workflow checks on main (git pathspecs). mac.yml also checks Mira.Core, which its pull requests leave to Linux. */
export const PATHS = {
  'ios.yml': ['src/Mira.iOS', 'src/Mira.Tailscale', 'tools/ios', 'tools/recette', 'tools/perf', 'tests/fixtures', '.github/workflows/ios.yml'],
  'mac.yml': ['src/Mira.Mac', 'src/Mira.Core', 'src/Mira.Tailscale', 'tools/mac', 'tools/tailscale', 'tools/recette', 'tools/perf',
    'tests/Mira.Core.Tests/*Tailnet*', '.github/workflows/mac.yml'],
};
const NO_MAC = 'was not acquired by Runner';
const PASSED = ['success', 'skipped', 'neutral'];

/** Did every job that did not pass only lack a Mac? A real failure is for whoever pushed: a Mac would not mend it. */
export function onlyLackedMac(jobs, annotations) {
  const failed = jobs.filter((job) => !PASSED.includes(job.conclusion));
  return failed.length > 0 && failed.every((job) => job.conclusion === 'cancelled' && !job.runner_id
    && annotations(job.id).some((text) => text.includes(NO_MAC)));
}

/** The runs worth looking at: ended red, not tried too often, the latest of their branch, of this repository (a fork's
 *  branch may bear the same name: its runs count for nothing here). A release's are tools/release.ps1's, which runs
 *  them again itself. */
export function candidates(runs, repository) {
  const ours = runs.filter((run) => run.head_repository?.full_name.toLowerCase() === repository.toLowerCase());
  return ours.filter((run) => run.status === 'completed' && !PASSED.includes(run.conclusion) && run.run_attempt < ATTEMPTS
    && !run.head_branch.startsWith('release/')
    && !ours.some((other) => other.id > run.id && other.event === run.event && other.head_branch === run.head_branch));
}

/** Is main to be checked? `runs`: the workflow's runs on main, newest first; `changed(from)`: the files it checks
 *  that changed since that commit; `lacked(run)`: did that run only lack a Mac? */
export function due(head, runs, changed, lacked) {
  const here = runs.find((run) => run.head_sha === head);
  if (here && here.status !== 'completed') return 'no: already on its way';
  if (here && !(here.conclusion === 'cancelled' || (here.conclusion === 'failure' && lacked(here)))) return `no: this commit already ended in ${here.conclusion}`;
  const last = runs.find((run) => run.conclusion === 'success');
  if (!last) return 'yes: main never passed';
  const files = changed(last.head_sha);
  return files.length ? `yes: ${files.length} files changed since ${last.head_sha.slice(0, 7)}` : `no: nothing it checks changed since ${last.head_sha.slice(0, 7)}`;
}

/** Is the day's check of main still to be asked for? A day starts at 1:30 UTC, when GitHub's Macs are the least asked
 *  for, and whatever starts macs.yml first from then on asks for it: GitHub drops scheduled runs when it is busy (the
 *  first night, 2026-12-24, one came out of seven). */
export function wanted(runs, now) {
  let start = new Date(now).setUTCHours(1, 30, 0, 0);
  if (now < start) start -= 86400e3;
  return !runs.some((one) => Date.parse(one.created_at) >= start);
}

const run = (command, args) => execFileSync(command, args, { encoding: 'utf8', maxBuffer: 1 << 28 });

function main(what, when) {
  const repository = process.env.GITHUB_REPOSITORY;
  const root = `repos/${repository}`;
  const get = (path) => JSON.parse(run('gh', ['api', `${root}/${path}`]));
  const lacked = (one) => onlyLackedMac(get(`actions/runs/${one.id}/jobs?per_page=100`).jobs,
    (job) => get(`check-runs/${job}/annotations`).map((note) => note.message ?? ''));

  if (what === 'nightly') {
    const head = run('git', ['rev-parse', 'HEAD']).trim();
    for (const [workflow, paths] of Object.entries(PATHS)) {
      const changed = (from) => {
        // Trees only: the names of the files that changed, without their content.
        run('git', ['fetch', '--quiet', '--no-tags', '--depth=1', '--filter=blob:none', 'origin', from]);
        return run('git', ['diff', '--name-only', '--no-renames', from, head, '--', ...paths]).split('\n').filter(Boolean);
      };
      const runs = get(`actions/workflows/${workflow}/runs?branch=main&per_page=100`).workflow_runs.filter((one) => one.event !== 'pull_request');
      const answer = when === 'now' || wanted(runs, Date.now()) ? due(head, runs, changed, lacked) : 'no: already asked for today';
      console.log(`${workflow}: ${answer}`);
      if (answer.startsWith('yes')) run('gh', ['api', '-X', 'POST', `${root}/actions/workflows/${workflow}/dispatches`, '-f', 'ref=main']);
    }
    return;
  }
  if (what !== 'retry') throw new Error('macs.mjs retry | nightly');
  const since = new Date(Date.now() - DAYS * 86400e3).toISOString().slice(0, 19) + 'Z';
  let refused = 0;
  for (const workflow of Object.keys(PATHS)) {
    const runs = [];
    for (let page = 1; page <= 10; page++) {
      const found = get(`actions/workflows/${workflow}/runs?per_page=100&page=${page}&created=${encodeURIComponent(`>=${since}`)}`).workflow_runs;
      runs.push(...found);
      if (found.length < 100) break;
    }
    for (const one of candidates(runs, repository)) {
      const name = `${workflow} ${one.head_branch} (${one.html_url}, try ${one.run_attempt})`;
      // A pull request merged or closed, a branch pushed to since or gone: no Mac is needed any more.
      if (one.event === 'pull_request') {
        const open = get(`pulls?state=open&head=${encodeURIComponent(`${repository.split('/')[0]}:${one.head_branch}`)}`);
        if (!open.some((pull) => pull.head.sha === one.head_sha)) { console.log(`${name}: no longer wanted`); continue; }
      }
      if (one.event !== 'pull_request' && one.head_branch !== 'main'
        && !get(`git/matching-refs/heads/${one.head_branch}`).some((ref) => ref.ref === `refs/heads/${one.head_branch}` && ref.object.sha === one.head_sha)) { console.log(`${name}: no longer wanted`); continue; }
      if (!lacked(one)) { console.log(`${name}: a real failure, left as it is`); continue; }
      try {
        run('gh', ['api', '-X', 'POST', `${root}/actions/runs/${one.id}/rerun-failed-jobs`]);
        console.log(`${name}: no Mac came, run again`);
      } catch (error) { refused++; console.log(`::error::${name}: GitHub refused to run it again: ${error.stderr ?? error}`); }
    }
  }
  if (refused) process.exitCode = 1;
}
if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) main(process.argv[2], process.argv[3]);
