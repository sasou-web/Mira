#!/usr/bin/env node
// How reliable « Sync automatically » is on a real library: for one episode or film per series (or the titles named),
// its own subtitles, already timed, are sent to the extension moved by known amounts at a few positions, as the apps
// send them; the answer must find the amount back. Reads only: nothing is written, nothing leaves the server.
//
//   MIRA_PW=<password> node tools/extension/sync-survey.mjs <server> <user> [--titles 12] [--include Haikyu] [--only a,b] [--at 8,300,720] [--skip a,b] [--limit 3900000] [--out survey.jsonl]
//   MIRA_TOKEN=<token> MIRA_DEVICE=<device id of that token> node tools/extension/sync-survey.mjs <server> [options]
// --include: these series first, then others at random; --only: these series and no other.
//
// Each new position makes the server read 8 minutes of the video (10 to 40 s on a USB drive); the moved copies of the
// same position are answered from that read.

const args = process.argv.slice(2);
const option = (name, fallback) => { const i = args.indexOf(`--${name}`); return i >= 0 ? args[i + 1] : fallback; };
const [server, user] = args.filter((a, i) => !a.startsWith('--') && !(i > 0 && args[i - 1].startsWith('--')));
if (!server || !(process.env.MIRA_TOKEN || (user && process.env.MIRA_PW))) {
  console.error('MIRA_PW=<password> node sync-survey.mjs <server> <user> [options]  or  MIRA_TOKEN=<token> MIRA_DEVICE=<id> node sync-survey.mjs <server> [options]');
  process.exit(2);
}
const base = server.replace(/\/$/, '');
const titles = Number(option('titles', '12'));
const include = option('include', '').split(',').map((x) => x.trim().toLowerCase()).filter(Boolean);
const skip = option('skip', '').split(',').map((x) => x.trim().toLowerCase()).filter(Boolean);
const limit = Number(option('limit', '3900000'));
const only = option('only', '').split(',').map((x) => x.trim().toLowerCase()).filter(Boolean);
const positions = option('at', '8,300,720').split(',').map(Number);
const shifts = [0, 3, -2.5];
const out = option('out', '');
const TEXT = new Set(['subrip', 'srt', 'ass', 'ssa', 'webvtt', 'vtt', 'mov_text', 'text']);

const authorization = (token) => `MediaBrowser Client="Mira survey", Device="survey", DeviceId="${process.env.MIRA_DEVICE ?? 'mira-sync-survey'}", Version="1"${token ? `, Token="${token}"` : ''}`;
let token = null;
async function call(method, path, body, raw = false) {
  const response = await fetch(`${base}/${path}`, {
    method, headers: { Authorization: authorization(token), ...(body === undefined ? {} : { 'Content-Type': 'application/json' }) },
    body: body === undefined ? undefined : JSON.stringify(body), signal: AbortSignal.timeout(180000),
  });
  const text = await response.text();
  let json = null;
  if (!raw) try { json = JSON.parse(text); } catch { }
  return { status: response.status, text, json };
}

let userId;
if (process.env.MIRA_TOKEN) {
  token = process.env.MIRA_TOKEN;
  const me = await call('GET', 'Users/Me');
  userId = me.json?.Id;
  if (!userId) { console.error(`token refused: ${me.status}`); process.exit(1); }
} else {
  const signed = await call('POST', 'Users/AuthenticateByName', { Username: user, Pw: process.env.MIRA_PW });
  token = signed.json?.AccessToken;
  userId = signed.json?.User?.Id;
  if (!token) { console.error(`sign-in refused: ${signed.status}`); process.exit(1); }
}

// The titles: their text subtitle tracks (a file beside the video or a track of the file), one per series.
const items = (await call('GET', `Users/${userId}/Items?recursive=true&includeItemTypes=Episode,Movie&fields=MediaStreams,MediaSources,Path&limit=5000`)).json?.Items ?? [];
const chosen = [];
const seen = new Set();
const groupOf = (item) => (item.SeriesName ?? item.Name ?? '').toLowerCase();
const first = (item) => (include.some((o) => groupOf(item).includes(o)) ? 0 : 1);
for (const item of items.map((x) => [x, Math.random()]).sort((a, b) => first(a[0]) - first(b[0]) || a[1] - b[1]).map(([x]) => x)) {
  const group = (item.SeriesName ?? item.Name ?? '').toLowerCase();
  if (only.length && !only.some((o) => group.includes(o))) continue;
  if (skip.some((o) => group.includes(o))) continue;
  if (seen.has(group)) continue;
  const subtitle = (item.MediaStreams ?? []).find((s) => s.Type === 'Subtitle' && TEXT.has((s.Codec ?? '').toLowerCase()) && !s.IsForced);
  if (!subtitle || !(item.RunTimeTicks > 0)) continue;
  seen.add(group);
  chosen.push({ item, subtitle });
  if (chosen.length >= titles) break;
}
console.log(`${chosen.length} titles, positions ${positions.join(', ')} s, shifts ${shifts.join(', ')} s`);

const srtTime = (ms) => {
  ms = Math.max(0, Math.round(ms));
  const h = Math.floor(ms / 3600000), m = Math.floor(ms / 60000) % 60, s = Math.floor(ms / 1000) % 60;
  return `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')},${String(ms % 1000).padStart(3, '0')}`;
};
const parseTime = (t) => { const [h, m, s] = t.replace(',', '.').split(':'); return (Number(h) * 3600 + Number(m) * 60 + Number(s)) * 1000; };
// The subtitles moved by a few seconds (later when positive), as a badly timed file would be.
const moved = (srt, seconds) => srt.replace(/(\d+:\d\d:\d\d[,.]\d+) --> (\d+:\d\d:\d\d[,.]\d+)/g,
  (_, a, b) => `${srtTime(parseTime(a) + seconds * 1000)} --> ${srtTime(parseTime(b) + seconds * 1000)}`);

const fs = await import('node:fs');
const rows = [];
// Each answer written at once (one JSON per line), so that a run stopped halfway keeps what it measured.
if (out) fs.writeFileSync(out, '');
const keep = (row) => { rows.push(row); if (out) fs.appendFileSync(out, `${JSON.stringify(row)}\n`); };
for (const { item, subtitle } of chosen) try {
  const source = item.MediaSources?.[0]?.Id ?? item.Id;
  const name = item.SeriesName ? `${item.SeriesName} S${item.ParentIndexNumber ?? '?'}E${item.IndexNumber ?? '?'}` : item.Name;
  const srt = (await call('GET', `Videos/${item.Id}/${source}/Subtitles/${subtitle.Index}/0/Stream.srt`, undefined, true)).text;
  const lines = (srt.match(/-->/g) ?? []).length;
  const tracks = (item.MediaStreams ?? []).filter((s) => s.Type === 'Subtitle').map((s) => `${s.Index}:${s.Codec}${s.IsExternal ? '/ext' : ''}${s.IsForced ? '/forced' : ''}${s.Language ? `/${s.Language}` : ''}${s.Title ? `/${s.Title}` : ''}`).join(' ');
  const audio = (item.MediaStreams ?? []).filter((s) => s.Type === 'Audio').map((s) => `${s.Language ?? '?'}${s.Channels ? `/${s.Channels}ch` : ''}`).join(' ');
  console.log(`\n${name} — ${subtitle.Codec}${subtitle.IsExternal ? ' (beside)' : ` (track ${subtitle.Index})`}, ${lines} lines; subtitles ${tracks}; audio ${audio}`);
  for (const at of positions) {
    if (at * 1e7 > item.RunTimeTicks) continue;
    for (const shift of shifts) {
      const clock = Date.now();
      const body = { itemId: item.Id, at, subtitles: moved(srt, shift), ...(subtitle.IsExternal ? {} : { stream: subtitle.Index }) };
      const size = Buffer.byteLength(JSON.stringify(body));
      if (size > limit) {
        keep({ name, at, made: shift, status: 0, reason: 'too-large', bytes: size, right: false, ms: 0 });
        console.log(`  at ${String(at).padStart(4)} s, moved ${String(shift).padStart(4)} s → not sent: ${size} bytes (over ${limit})`);
        continue;
      }
      let answer;
      try { answer = await call('POST', 'Mira/subtitles/sync', body); }
      catch (error) { answer = { status: 0, text: String(error?.cause?.code ?? error), json: null }; }
      const a = answer.json ?? {};
      // Right: confident, and the shift found undoes the one made (within 0.3 s).
      const right = a.confident === true && Math.abs((a.shift ?? 0) + shift) <= 0.3 && Math.abs((a.ratio ?? 1) - 1) < 0.002;
      const row = { name, codec: subtitle.Codec, beside: !!subtitle.IsExternal, at, made: shift, status: answer.status, ...a, right, ms: Date.now() - clock };
      keep(row);
      console.log(`  at ${String(at).padStart(4)} s, moved ${String(shift).padStart(4)} s → ${answer.status} ${a.kind ?? '-'} confident ${a.confident} conf ${a.confidence ?? '-'} shift ${a.shift ?? '-'} ratio ${a.ratio ?? '-'}${a.reason ? ` (${a.reason})` : ''}${a.fit !== undefined ? ` fit ${a.fit} chance ${a.chance} gap ${a.gap}` : ''} ${answer.status !== 200 ? ` ${answer.text.slice(0, 80)}` : ''} ${right ? 'RIGHT' : 'WRONG'} ${row.ms} ms`);
    }
  }
} catch (error) { console.log(`  stopped on this title: ${error?.cause?.code ?? error}`); }
const right = rows.filter((r) => r.right).length;
console.log(`\n${right} of ${rows.length} right (${Math.round((100 * right) / Math.max(1, rows.length))} %)`);
for (const kind of ['track', 'audio']) {
  const some = rows.filter((r) => r.kind === kind);
  if (some.length) console.log(`  from the ${kind}: ${some.filter((r) => r.right).length} of ${some.length}`);
}
