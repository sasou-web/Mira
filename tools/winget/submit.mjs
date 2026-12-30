// Sends a version's manifests (tools/winget/manifests.mjs) to microsoft/winget-pkgs: a branch of the account's fork with
// the version's files in one commit, then a pull request from it. For winget.yml, through gh, with GH_TOKEN = the
// WINGET_TOKEN secret (a classic token, public_repo scope alone).
//   node tools/winget/submit.mjs <x.y.z> <folder of manifests.mjs>
// Why not wingetcreate, Microsoft's tool: it first brings the fork up to date, which GitHub refuses to a token without
// the "workflow" scope once winget-pkgs changed one of its own workflows ("The forked repository could not be synced",
// 0.9.35, 2026-12-30), and that scope would let the token rewrite Mira's workflows too. A new version only adds files:
// its branch can start from the fork as it is.
import { execFileSync } from 'node:child_process';
import { readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { folder, identifier, manifestVersion } from './manifests.mjs';

const upstream = 'microsoft/winget-pkgs';
const workflow = 'https://github.com/sasou-web/Mira/blob/main/.github/workflows/winget.yml';

/** The pull request's text: the headings of winget-pkgs' template, a box ticked only for what winget.yml did. */
export function description(version) {
  return `## 📖 Description

${identifier} version ${version}, sent by [Mira's release workflow](${workflow}).

## ✅ Checklist

- [x] Signed the [Contributor License Agreement](https://cla.opensource.microsoft.com)
- [ ] Linked to an issue (if applicable)

## 📦 Manifest Checklist

- [x] Checked that there aren't other open [pull requests](https://github.com/${upstream}/pulls) for the same manifest update/change
- [x] This PR only modifies one (1) manifest
- [x] Validated manifest locally with \`winget validate --manifest <path>\`
- [x] Tested manifest locally with \`winget install --manifest <path>\`
- [x] Manifest conforms to the [${manifestVersion.split('.').slice(0, 2).join('.')} schema](https://github.com/${upstream}/tree/master/doc/manifest/schema/${manifestVersion})
`;
}

/** Sends the version. `files`: text by file name; `api(method, path, body)`: GitHub's answer, or null when it is 404.
 *  Returns what to say: the new pull request, or why there is none. */
export async function submit({ version, files, api, wait = (ms) => new Promise((done) => setTimeout(done, ms)), log = () => {} }) {
  const path = folder(version).replaceAll('\\', '/');
  if (await api('GET', `repos/${upstream}/contents/${path}`)) return `${identifier} ${version} is already in winget-pkgs.`;
  const search = new URLSearchParams({ q: `repo:${upstream} is:pr is:open in:title "${identifier}" "${version}"` });
  const open = (await api('GET', `search/issues?${search}`)).items.find((pr) => pr.title.split(/\s+/).includes(version));
  if (open) return `A pull request already waits for a moderator: ${open.html_url}`;

  const user = await api('GET', 'user');
  const fork = `repos/${user.login}/winget-pkgs`;
  let repository = await api('GET', fork);
  if (!repository) {
    // GitHub copies a fork in the background: up to five minutes.
    repository = await api('POST', `repos/${upstream}/forks`, { default_branch_only: true });
    for (let i = 0; i < 30 && !await api('GET', `${fork}/git/ref/heads/${repository.default_branch}`); i++) await wait(10_000);
  }
  if (repository.parent?.full_name !== upstream) throw new Error(`${repository.full_name} is not a fork of ${upstream}.`);
  const main = repository.default_branch;
  // Fresher when GitHub allows it, never needed.
  try { await api('POST', `${fork}/merge-upstream`, { branch: main }); }
  catch (error) { log(`The fork stays as it is: ${error.message}`); }

  const base = (await api('GET', `${fork}/git/ref/heads/${main}`)).object.sha;
  const title = `Update: ${identifier} to ${version}`;
  const tree = await api('POST', `${fork}/git/trees`, {
    base_tree: (await api('GET', `${fork}/git/commits/${base}`)).tree.sha,
    tree: Object.entries(files).map(([name, content]) => ({ path: `${path}/${name}`, mode: '100644', type: 'blob', content })),
  });
  // GitHub's address for the account, never the person's own e-mail.
  const author = { name: user.login, email: `${user.id}+${user.login}@users.noreply.github.com` };
  const commit = await api('POST', `${fork}/git/commits`, { message: title, tree: tree.sha, parents: [base], author });
  // The same branch for each try of a version: one a failed try left behind is moved.
  const branch = `${identifier}-${version}`;
  if (await api('GET', `${fork}/git/ref/heads/${branch}`)) await api('PATCH', `${fork}/git/refs/heads/${branch}`, { sha: commit.sha, force: true });
  else await api('POST', `${fork}/git/refs`, { ref: `refs/heads/${branch}`, sha: commit.sha });
  const pull = await api('POST', `repos/${upstream}/pulls`, { title, head: `${user.login}:${branch}`, base: 'master', body: description(version) });
  return `Sent to winget-pkgs: ${pull.html_url}`;
}

/** GitHub's API through gh: the answer, null for a 404 to a GET, otherwise an error with GitHub's own words. */
function gh(method, path, body) {
  try {
    const out = execFileSync('gh', ['api', '-X', method, path, ...(body ? ['--input', '-'] : [])],
      { input: body && JSON.stringify(body), encoding: 'utf8', stdio: ['pipe', 'pipe', 'pipe'], maxBuffer: 64 * 1024 * 1024 });
    return out ? JSON.parse(out) : {};
  } catch (error) {
    const words = String(error.stderr ?? error.message).trim();
    if (method === 'GET' && /HTTP 404/.test(words)) return null;
    throw new Error(`${method} ${path}: ${words}`);
  }
}

async function main() {
  const [version, dir] = process.argv.slice(2);
  if (!dir) {
    console.error('node tools/winget/submit.mjs <x.y.z> <folder>');
    process.exit(2);
  }
  const from = join(dir, folder(version));
  const files = Object.fromEntries(readdirSync(from).sort().map((name) => [name, readFileSync(join(from, name), 'utf8')]));
  console.log(`::notice::${await submit({ version, files, api: async (...call) => gh(...call), log: console.log })}`);
}

if (import.meta.url === pathToFileURL(process.argv[1] ?? '').href) await main();
