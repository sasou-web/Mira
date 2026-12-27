// A video still arriving, sent to Apple's player (src/Mira.Jellyfin/LivePlay), against a real Jellyfin and its ffmpeg: a
// download that arrives piece by piece (arriving.mjs), its picture copied then converted, asked from its start and from
// further on as a seek does, its subtitles in time; never a second of it before it is there.
import crypto from 'node:crypto';
import { Arriving } from './arriving.mjs';

const sleep = (ms) => new Promise((done) => setTimeout(done, ms));
const hash = (bytes) => crypto.createHash('sha256').update(bytes).digest('hex');

/** @param {{ call: Function, check: Function, base: string, host: string, friend: string, media: string, seen: string }} given */
export async function checkLive({ call, check, base, host, friend, media, seen }) {
  const phone = { hevc: true, av1: false, hdr: true, hevcLevel: 156 };
  const rate = 700_000;
  // An anime as they come: H.264, its ASS and SRT subtitles inside (tools/web/media.sh), 45 s.
  const arriving = new Arriving({ call, token: host, source: `${media}/Films/Signes Test (2022)/Signes Test (2022).mkv`, folder: `${media}/Arriving`, seen: `${seen}/Arriving`, rate, piece: 65_536 });
  const get = async (path) => {
    const response = await fetch(`${base}${path}${path.includes('?') ? '&' : '?'}ApiKey=${host}`);
    return { status: response.status, type: response.headers.get('content-type') ?? '', bytes: Buffer.from(await response.arrayBuffer()) };
  };
  const open = (id, body, token = host) => call('POST', `Mira/live/${id}/stream`, { token, body });
  try {
    const id = await arriving.start();
    arriving.paused = true;
    const [stranger, unknown, feed] = [await open(id, { device: phone }, friend), await open('0'.repeat(32), { device: phone }), await call('GET', `Mira/live/feed/${'0'.repeat(64)}`, { token: null })];
    arriving.paused = false;
    const opened = await open(id, { device: phone });
    const source = opened.json ?? {};
    const root = String(source.transcodingUrl ?? '').replace('/master.m3u8', '');
    const unsigned = (await fetch(`${base}${source.transcodingUrl}`)).status;
    check('live: a stream of a video still arriving, for the account that asked it only',
      opened.status === 200 && source.supportsDirectStream === true && Math.abs(source.runTimeTicks / 1e7 - 45) < 0.5 && source.mediaStreams?.filter((s) => s.type === 'Subtitle' && s.isTextSubtitleStream).length === 4
        && [403, 404].includes(stranger.status) && unknown.status === 404 && unsigned === 401 && feed.status === 404,
      `${opened.status} ${opened.text.slice(0, 160)}; another account ${stranger.status}, unknown ${unknown.status}, without a session ${unsigned}, feed ${feed.status}`);
    if (!root.startsWith('/')) return;

    const master = (await get(`${root}/master.m3u8?MiraNames=2:Fran%C3%A7ais`)).bytes.toString();
    const main = (await get(`${root}/main.m3u8`)).bytes.toString();
    const lengths = [...main.matchAll(/#EXTINF:([\d.]+)/g)].map((m) => Number(m[1]));
    const starts = lengths.map((_, i) => lengths.slice(0, i).reduce((a, b) => a + b, 0));
    check('live: the whole film listed at once, cut on its own keyframes, its subtitles named by the app',
      lengths.length >= 4 && Math.abs(lengths.reduce((a, b) => a + b, 0) - 45) < 0.5 && main.includes('#EXT-X-ENDLIST') && /NAME="Français"/.test(master) && /CODECS="avc1\.\w{6},mp4a\.40\.2"/.test(master) && master.includes(`ApiKey=${host}`),
      `${lengths.map((l) => l.toFixed(1)).join(' ')} s; ${master.split('\n').filter((l) => /STREAM-INF|Fran/.test(l)).join(' ')}`);

    // Each segment as soon as it is there, not before; how far it plays, said in seconds.
    const init = await get(`${root}/init.mp4`);
    const segments = [], early = [], said = [];
    for (let i = 0; i < lengths.length; i++) {
      const segment = await get(`${root}/${i}.m4s`);
      segments.push(segment);
      if (arriving.edge < arriving.bytes.length * (starts[i] / 45) * 0.8) early.push(i);
      said.push((await call('GET', `Mira/live/${id}`, { token: host })).json?.seconds ?? -1);
    }
    check('live: each segment given once it has arrived, never before, and how far the film plays',
      init.status === 200 && init.bytes.subarray(4, 8).toString() === 'ftyp' && segments.every((s) => s.status === 200 && s.bytes.subarray(4, 8).toString() === 'moof') && !early.length
        && said.every((s, i) => s >= starts[i] - 0.1 && (!i || s >= said[i - 1])) && said.at(-1) > 40,
      `init ${init.status}; ${segments.map((s) => `${s.status}:${s.bytes.length}`).join(' ')}; too early ${early.join(',') || 'none'}; plays to ${said.map((s) => s.toFixed(1)).join(' ')}`);

    // The French dialogue at 5 s and 35 s, in the segments of those times only.
    const lines = await Promise.all(starts.map(async (_, i) => (await get(`${root}/sub2_${i}.vtt`)).bytes.toString()));
    const within = (line, from, to) => lines.every((text, i) => text.includes(line) === (starts[i] < to && starts[i] + lengths[i] > from));
    check('live: its subtitles in the segments where they show', within('Cinq secondes', 5, 8) && within('Trente-cinq', 35, 38) && lines.every((text) => text.startsWith('WEBVTT')), lines.map((text) => text.length).join(' '));

    // A seek: another stream asked near the end first, then back; the same bytes as from the start.
    const seek = (await open(id, { device: phone, from: starts.at(-2) })).json ?? {};
    const other = String(seek.transcodingUrl ?? '').replace('/master.m3u8', '');
    const same = [];
    for (const i of [lengths.length - 2, 0, lengths.length - 1]) same.push(hash((await get(`${other}/${i}.m4s`)).bytes) === hash(segments[i].bytes));
    // The bytes a session sends are its own: Jellyfin 10.9's ffmpeg numbers its fragments from where it starts.
    const sizes = [];
    for (const i of [lengths.length - 2, 0]) sizes.push((await get(`${other}/${i}.m4s`)).bytes.length === segments[i].bytes.length);
    check('live: the same segments wherever the film is started', sizes.every(Boolean), `same bytes ${same.join(' ')}, same sizes ${sizes.join(' ')}`);

    // Converted: another picture, every 6 s.
    const small = (await open(id, { device: phone, stage: 1, bitrate: 1_500_000 })).json ?? {};
    const path = String(small.transcodingUrl ?? '').replace('/master.m3u8', '');
    const smallMain = (await get(`${path}/main.m3u8`)).bytes.toString();
    const pieces = [await get(`${path}/init.mp4`), await get(`${path}/0.m4s`), await get(`${path}/6.m4s`), await get(`${path}/1.m4s`)];
    check('live: converted when the iPhone or its connection needs it, from anywhere in the film',
      small.supportsDirectStream === false && (smallMain.match(/#EXTINF:6\.000000/g) ?? []).length >= 7 && pieces.every((p) => p.status === 200 && p.bytes.length > 500),
      `${pieces.map((p) => `${p.status}:${p.bytes.length}`).join(' ')}`);

    const closed = [];
    for (const stream of [root, other, path]) closed.push((await call('DELETE', stream, { token: host })).status);
    const after = (await get(`${root}/0.m4s`)).status;
    check('live: closed, nothing more is given', closed.every((s) => s === 204) && after === 404, `${closed.join(' ')}, then ${after}`);

    const stopped = await arriving.stop();
    check('live: “Stop and delete” reaches the PC that downloads it', stopped.status === 204 && stopped.orders.join() === 'delete', `${stopped.status}, told ${stopped.orders.join(', ') || 'nothing'}`);
  } finally {
    await arriving.stop();
  }

  // Converted, a picture with a hole of 14 s and a sound longer than it: every segment listed is given, from the start and
  // opened in the hole. One that no picture starts was asked again and again of ffmpeg, and never came.
  const broken = new Arriving({ call, token: host, source: `${media}/Sources/Trou Test.mkv`, folder: `${media}/Arriving`, seen: `${seen}/Arriving`, rate: 0, piece: 65_536 });
  try {
    const id = await broken.start();
    // Opened while nothing of it is there, and left by the app: the next one who asks gets the film.
    const left = await fetch(`${base}/Mira/live/${id}/stream?ApiKey=${host}`, { method: 'POST', headers: { 'content-type': 'application/json' }, body: '{}', signal: AbortSignal.timeout(4000) }).then((r) => r.status, () => 'left');
    broken.rate = 1e9;
    await sleep(2500);
    const [first, second] = [await open(id, { device: phone, stage: 1 }), await open(id, { device: phone, stage: 1, from: 20 })];
    check('live: opened too early then left by the app, the film opens once it is there', left === 'left' && first.status === 200, `first ${left}, then ${first.status} ${first.status === 200 ? '' : first.text.slice(0, 120)}`);
    if (first.status !== 200 || second.status !== 200) return;
    const roots = [first, second].map((o) => String(o.json?.transcodingUrl ?? '').replace('/master.m3u8', ''));
    const cuts = [...(await get(`${roots[0]}/main.m3u8`)).bytes.toString().matchAll(/#EXTINF:([\d.]+)/g)].map((m) => Number(m[1]));
    const within = (path) => Promise.race([get(path).then((r) => (r.status === 200 && r.bytes.subarray(4, 8).toString() === 'moof' ? firstShown(r.bytes) : r.status)), sleep(15_000).then(() => 'never')]);
    const [whole, hole] = [[], []];
    for (let i = 0; i < cuts.length; i++) whole.push(await within(`${roots[0]}/${i}.m4s`));
    for (const i of [3, 4, 2]) hole.push(await within(`${roots[1]}/${i}.m4s`));
    // Each starts where the list says, on the clock of the first part of the video.
    const clock = (await get(`${roots[0]}/init.mp4`)).bytes;
    const scale = clock.readUInt32BE(clock.indexOf('mdhd') + 16);
    const right = (times, at) => times.length === at.length && times.every((t, i) => typeof t === 'bigint' && Math.abs(Number(t) / scale - at[i] * 6) < 0.2);
    check('live: a hole in the picture and a longer sound, every segment given at its place', cuts.length === 8 && Math.abs(cuts.reduce((a, b) => a + b, 0) - 53) < 0.5 && right(whole, cuts.map((_, i) => i)) && right(hole, [3, 4, 2]),
      `${cuts.map((c) => c.toFixed(1)).join(' ')} s; from the start ${whole.map((t) => (typeof t === 'bigint' ? (Number(t) / scale).toFixed(2) : t)).join(' ')}; from the hole ${hole.map((t) => (typeof t === 'bigint' ? (Number(t) / scale).toFixed(2) : t)).join(' ')}`);
  } finally {
    await broken.stop();
  }
}

/** When the first track of a fragment starts, in its own clock (« tfdt »). */
const firstShown = (bytes) => {
  const at = bytes.indexOf('tfdt');
  return bytes[at + 4] === 1 ? bytes.readBigUInt64BE(at + 8) : BigInt(bytes.readUInt32BE(at + 8));
};
