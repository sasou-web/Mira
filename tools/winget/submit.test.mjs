// node --test tools/winget/submit.test.mjs
import assert from 'node:assert/strict';
import test from 'node:test';
import { description, submit } from './submit.mjs';

const files = { 'sasou-web.Mira.yaml': 'PackageVersion: 1.2.3\n', 'sasou-web.Mira.installer.yaml': 'Scope: user\n' };
const place = 'manifests/s/sasou-web/Mira/1.2.3';
const fork = 'repos/alex/winget-pkgs';

/** GitHub as the fork's owner sees it; `change` replaces answers ("METHOD path": value, or a function of the body). */
function github(change = {}) {
  const calls = [];
  const answers = {
    [`GET repos/microsoft/winget-pkgs/contents/${place}`]: null,
    'GET search/issues': { items: [] },
    'GET user': { login: 'alex', id: 42 },
    [`GET ${fork}`]: { full_name: 'alex/winget-pkgs', default_branch: 'master', parent: { full_name: 'microsoft/winget-pkgs' } },
    [`POST ${fork}/merge-upstream`]: {},
    [`GET ${fork}/git/ref/heads/master`]: { object: { sha: 'base' } },
    [`GET ${fork}/git/commits/base`]: { tree: { sha: 'base-tree' } },
    [`POST ${fork}/git/trees`]: { sha: 'tree' },
    [`POST ${fork}/git/commits`]: { sha: 'commit' },
    [`GET ${fork}/git/ref/heads/sasou-web.Mira-1.2.3`]: null,
    [`POST ${fork}/git/refs`]: {},
    [`PATCH ${fork}/git/refs/heads/sasou-web.Mira-1.2.3`]: {},
    'POST repos/microsoft/winget-pkgs/pulls': { html_url: 'https://github.com/microsoft/winget-pkgs/pull/1' },
    ...change,
  };
  const api = async (method, path, body) => {
    const key = `${method} ${path.split('?')[0]}`;
    calls.push({ key, path, body });
    assert.ok(key in answers, `${key} was not expected`);
    return typeof answers[key] === 'function' ? answers[key](body) : answers[key];
  };
  return { api, body: (key) => calls.find((call) => call.key === key)?.body, asked: (key) => calls.some((call) => call.key === key), calls };
}

test('Une version : ses seuls fichiers, dans une branche du fork, puis une pull request', async () => {
  const { api, body, calls } = github();
  assert.equal(await submit({ version: '1.2.3', files, api }), 'Sent to winget-pkgs: https://github.com/microsoft/winget-pkgs/pull/1');
  assert.deepEqual(body(`POST ${fork}/git/trees`), {
    base_tree: 'base-tree',
    tree: Object.entries(files).map(([name, content]) => ({ path: `${place}/${name}`, mode: '100644', type: 'blob', content })),
  });
  const commit = body(`POST ${fork}/git/commits`);
  assert.deepEqual([commit.tree, commit.parents], ['tree', ['base']]);
  // Never the person's own e-mail in a public commit.
  assert.deepEqual(commit.author, { name: 'alex', email: '42+alex@users.noreply.github.com' });
  assert.deepEqual(body(`POST ${fork}/git/refs`), { ref: 'refs/heads/sasou-web.Mira-1.2.3', sha: 'commit' });
  const pull = body('POST repos/microsoft/winget-pkgs/pulls');
  assert.deepEqual([pull.title, pull.head, pull.base], ['Update: sasou-web.Mira to 1.2.3', 'alex:sasou-web.Mira-1.2.3', 'master']);
  assert.match(new URLSearchParams(calls.find((call) => call.key === 'GET search/issues').path.split('?')[1]).get('q'), /is:pr is:open .*"sasou-web\.Mira" "1\.2\.3"/);
});

test('Un fork que GitHub refuse de mettre à jour suffit : la branche part de lui', async () => {
  const { api, body } = github({ [`POST ${fork}/merge-upstream`]: () => { throw new Error('HTTP 422: without `workflow` scope'); } });
  const said = [];
  assert.match(await submit({ version: '1.2.3', files, api, log: (line) => said.push(line) }), /pull\/1$/);
  assert.deepEqual(body(`POST ${fork}/git/commits`).parents, ['base']);
  assert.match(said[0], /without `workflow` scope/);
});

test('Rien n’est envoyé deux fois : version déjà là, ou pull request qui attend', async () => {
  const there = github({ [`GET repos/microsoft/winget-pkgs/contents/${place}`]: [{ name: 'sasou-web.Mira.yaml' }] });
  assert.match(await submit({ version: '1.2.3', files, api: there.api }), /already in winget-pkgs/);
  const waits = github({ 'GET search/issues': { items: [{ title: 'Update: sasou-web.Mira to 1.2.3', html_url: 'https://x/2' }] } });
  assert.equal(await submit({ version: '1.2.3', files, api: waits.api }), 'A pull request already waits for a moderator: https://x/2');
  for (const { calls } of [there, waits]) assert.ok(calls.every((call) => call.key.startsWith('GET ')));
  // Another version's does not count.
  const other = github({ 'GET search/issues': { items: [{ title: 'Update: sasou-web.Mira to 1.2.30', html_url: 'https://x/3' }] } });
  assert.match(await submit({ version: '1.2.3', files, api: other.api }), /pull\/1$/);
});

test('Une branche laissée par un essai raté est reprise', async () => {
  const { api, body, asked } = github({ [`GET ${fork}/git/ref/heads/sasou-web.Mira-1.2.3`]: { object: { sha: 'old' } } });
  await submit({ version: '1.2.3', files, api });
  assert.deepEqual(body(`PATCH ${fork}/git/refs/heads/sasou-web.Mira-1.2.3`), { sha: 'commit', force: true });
  assert.ok(!asked(`POST ${fork}/git/refs`));
});

test('Sans fork, il est créé et attendu ; un dépôt du même nom qui n’en est pas un est refusé', async () => {
  let looks = 0;
  const made = { full_name: 'alex/winget-pkgs', default_branch: 'master', parent: { full_name: 'microsoft/winget-pkgs' } };
  const { api, body } = github({
    [`GET ${fork}`]: null,
    'POST repos/microsoft/winget-pkgs/forks': made,
    [`GET ${fork}/git/ref/heads/master`]: () => (++looks < 3 ? null : { object: { sha: 'base' } }),
  });
  let waited = 0;
  assert.match(await submit({ version: '1.2.3', files, api, wait: async () => { waited++; } }), /pull\/1$/);
  assert.deepEqual([waited, body('POST repos/microsoft/winget-pkgs/forks')], [2, { default_branch_only: true }]);
  const wrong = github({ [`GET ${fork}`]: { full_name: 'alex/winget-pkgs', default_branch: 'master' } });
  await assert.rejects(submit({ version: '1.2.3', files, api: wrong.api }), /not a fork/);
});

test('Le texte de la pull request : le modèle de winget-pkgs, sans case cochée à tort', () => {
  const text = description('1.2.3');
  assert.match(text, /sasou-web\.Mira version 1\.2\.3/);
  assert.match(text, /- \[ \] Linked to an issue/);
  assert.match(text, /\[1\.28 schema\]\([^)]+\/1\.28\.0\)/);
});
