// AniList and MyAnimeList as the extension asks them (src/Mira.Jellyfin/AnimeLists), and the table of the seasons, on
// this machine only: the checks never reach the real sites. web.yml points the extension here (MIRA_ANILIST_API,
// MIRA_MAL_API, MIRA_ANIME_MAP, loopback only); tools/extension/check.mjs runs it.
//   node tools/extension/fake-anime-lists.mjs [port]     alone, for an app looked at by hand
import http from 'node:http';
import { pathToFileURL } from 'node:url';

export const TOKEN = 'mira-check-anilist-key', CODE = 'mira-check-mal-code';

// Made-up anime: AniList's number, MyAnimeList's, name, episodes, year, out or not, what follows it.
const ANIME = [
  { id: 101, mal: 1101, name: 'Two Times', episodes: 2, year: 2023, next: 102 },
  { id: 102, mal: 1102, name: 'Two Times Season 2', episodes: 12, year: 2025, next: 103 },
  { id: 103, mal: 1103, name: 'Two Times: The Movie', episodes: 1, year: 2026, format: 'MOVIE', minutes: 107 },
  { id: 104, mal: 1104, name: 'Dawn Test', episodes: 1, year: 2021, format: 'MOVIE', minutes: 90 },
  { id: 105, mal: 1105, name: 'Paper Lanterns', episodes: 24, year: 2024, next: 106 },
  { id: 106, mal: 1106, name: 'Paper Lanterns: Winter', episodes: 12, year: 2026 },
  { id: 107, mal: 1107, name: 'The Slow Lighthouse', episodes: 13, year: 2022 },
  { id: 108, mal: 1108, name: 'Not Out Yet', episodes: null, year: 2027, out: false },
];
const find = (id, mal = false) => ANIME.find((x) => (mal ? x.mal : x.id) === Number(id));

export const TABLE = {
  $meta: { schema_version: '3.0.3', generated_on: '2026-12-21T08:28:59Z' },
  ...Object.fromEntries(ANIME.map((x) => [`anilist:${x.id}`, { [`mal:${x.mal}`]: { '1-': '1-' } }])),
  'tmdb_show:990001:s1': { 'anilist:101': { '1-2': '1-2' }, 'mal:1101': { '1-2': '1-2' } },
  'tmdb_show:990001:s2': { 'anilist:102': { '1-12': '1-12' }, 'mal:1102': { '1-12': '1-12' } },
  'tmdb_show:990005:s1': { 'anilist:105': { '1-24': '1-24' }, 'mal:1105': { '1-24': '1-24' } },
  'tmdb_movie:990004': { 'anilist:104': { 1: '1' }, 'mal:1104': { 1: '1' } },
};

export function fakeAnimeLists(port = 8768) {
  const state = { anilist: new Map(), mal: new Map(), down: new Set(), queries: [], writes: 0, malKey: '', refresh: '', tables: 0, other: [], agents: new Set() };
  const seconds = () => Math.floor(Date.now() / 1000);
  const media = (x, deep = false) => ({
    id: x.id, idMal: x.mal, format: x.format ?? 'TV', status: x.out === false ? 'NOT_YET_RELEASED' : 'FINISHED', episodes: x.episodes, duration: x.minutes ?? 24, averageScore: 84,
    startDate: { year: x.year }, title: { romaji: x.name, english: x.name }, coverImage: { large: null },
    ...(deep ? { relations: { edges: x.next ? [{ relationType: 'SEQUEL', node: { type: 'ANIME', ...media(find(x.next)) } }] : [] } } : {}),
  });
  const entry = (id) => { const e = state.anilist.get(id); return e ? { id: id * 10, private: false, completedAt: { year: null, month: null, day: null }, ...e } : null; };
  const node = (x, deep = false) => ({
    id: x.mal, title: x.name, num_episodes: x.episodes ?? 0, media_type: x.format === 'MOVIE' ? 'movie' : 'tv', status: x.out === false ? 'not_yet_aired' : 'finished_airing', mean: 8.4,
    average_episode_duration: (x.minutes ?? 24) * 60, start_date: `${x.year}-01-06`,
    ...(deep && x.next ? { related_anime: [{ relation_type: 'sequel', node: node(find(x.next)) }] } : {}),
  });

  function graph(query, variables) {
    state.queries.push(query);
    if (query.includes('Viewer')) return { Viewer: { id: 7, name: 'Alex', mediaListOptions: { scoreFormat: 'POINT_10_DECIMAL' } } };
    if (query.includes('MediaListCollection')) return { MediaListCollection: { hasNextChunk: false, lists: [{ entries: [...state.anilist.keys()].map((id) => ({ ...entry(id), media: media(find(id), true) })) }] } };
    if (query.includes('DeleteMediaListEntry')) { state.writes++; state.anilist.delete(variables.id / 10); return { DeleteMediaListEntry: { deleted: true } }; }
    if (query.includes('SaveMediaListEntry')) {
      state.writes++;
      state.anilist.set(variables.id, { status: variables.status, score: variables.score, progress: variables.progress, updatedAt: seconds() });
      return { SaveMediaListEntry: entry(variables.id) };
    }
    if (query.includes('search:')) return { Page: { media: ANIME.filter((x) => x.name.toLowerCase().includes(variables.text.toLowerCase())).map((x) => media(x)) } };
    const x = find(variables.id);
    return x ? { Media: { ...media(x, query.includes('relations')), mediaListEntry: entry(x.id) } } : null;
  }

  function rest(method, url, form) {
    if (url.pathname === '/v2/users/@me') return { id: 9, name: 'Alex' };
    const status = (id) => { const e = state.mal.get(id); return e ? { ...e, is_rewatching: false, updated_at: new Date().toISOString() } : undefined; };
    if (url.pathname === '/v2/users/@me/animelist') return { data: [...state.mal.keys()].map((id) => ({ node: node(find(id, true)), list_status: status(id) })), paging: {} };
    if (url.pathname === '/v2/anime') return { data: ANIME.filter((x) => x.name.toLowerCase().includes((url.searchParams.get('q') ?? '').toLowerCase())).map((x) => ({ node: node(x) })) };
    const id = Number(url.pathname.split('/')[3]), x = find(id, true);
    if (!x) return null;
    if (method === 'DELETE') { state.writes++; state.mal.delete(id); return []; }
    if (method === 'PATCH') {
      state.writes++;
      state.mal.set(id, { status: form.get('status'), score: Number(form.get('score')), num_episodes_watched: Number(form.get('num_watched_episodes')) });
      return status(id);
    }
    return { ...node(x, true), my_list_status: status(id) };
  }

  const server = http.createServer((request, response) => {
    const url = new URL(request.url, `http://127.0.0.1:${port}`);
    const answer = (code, body) => { response.writeHead(code, { 'Content-Type': 'application/json' }); response.end(JSON.stringify(body)); };
    let body = '';
    request.on('data', (chunk) => { body += chunk; });
    request.on('end', () => {
      if (request.headers['user-agent']) state.agents.add(request.headers['user-agent']);
      const key = (request.headers.authorization ?? '').replace('Bearer ', '');
      if (url.pathname === '/mappings.json') { state.tables++; return answer(200, TABLE); }
      if (url.pathname === '/graphql') {
        if (state.down.has('anilist')) return answer(503, {});
        if (key !== TOKEN) return answer(400, { errors: [{ message: 'Invalid token', status: 400 }], data: null });
        const { query, variables } = JSON.parse(body);
        const data = graph(query, variables ?? {});
        return data ? answer(200, { data }) : answer(404, { errors: [{ message: 'Not Found.', status: 404 }], data: { Media: null } });
      }
      if (state.down.has('mal')) return answer(503, {});
      const form = new URLSearchParams(body);
      if (url.pathname === '/v1/oauth2/token') {
        if (form.get('grant_type') === 'authorization_code' ? form.get('code') !== CODE || (form.get('code_verifier') ?? '').length < 43 : form.get('refresh_token') !== state.refresh) return answer(400, { error: 'invalid_grant' });
        state.malKey = 'mira-check-mal-key-' + seconds(); state.refresh = 'mira-check-mal-refresh-' + seconds();
        return answer(200, { token_type: 'Bearer', expires_in: 2678400, access_token: state.malKey, refresh_token: state.refresh });
      }
      if (url.pathname.startsWith('/v2/')) {
        if (key !== state.malKey) return answer(401, { error: 'invalid_token' });
        const found = rest(request.method, url, form);
        return found ? answer(200, found) : answer(404, { error: 'not_found' });
      }
      state.other.push(request.method + ' ' + url.pathname);
      return answer(404, {});
    });
  });
  return new Promise((resolve, reject) => { server.once('error', reject); server.listen(port, '127.0.0.1', () => resolve({ state, close: () => new Promise((done) => server.close(done)) })); });
}

if (import.meta.url === pathToFileURL(process.argv[1] ?? '').href) {
  const { state } = await fakeAnimeLists(Number(process.argv[2] ?? 8768));
  const now = Math.floor(Date.now() / 1000);
  state.anilist.set(101, { status: 'CURRENT', score: 85, progress: 1, updatedAt: now }).set(104, { status: 'PLANNING', score: 0, progress: 0, updatedAt: now - 60 })
    .set(105, { status: 'PLANNING', score: 0, progress: 0, updatedAt: now - 90 }).set(107, { status: 'COMPLETED', score: 80, progress: 13, updatedAt: now - 9000 });
  console.log('Stand-in AniList and MyAnimeList on 127.0.0.1');
}
