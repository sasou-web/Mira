// Mira's Jellyfin extension against a real Jellyfin, through its own API, without a browser: what Mira for Windows,
// Mac and iPhone ask of it. Installed from its repository (tools/web/setup.mjs), it must be loaded at its version;
// « Ta party » (the host's link, its page and its JSON, a guest opening it, the gateway's closed list, the host's group
// joined, the guest removed, a new link); the version of Mira of each one in a group; Tailscale Funnel's guard; the TorLink relay with a fake agent (Mira for
// Windows on the PC of Jellyfin): search in the three categories, a download asked, paused and cancelled, a magnet,
// a non-administrator refused, errors in the language asked; « Le foyer » (a password for the family, its profiles, their PIN, its devices, away from home before Tailscale); the HLS playlists of the iPhone app (/Mira/hls); the
// settings of automatic subtitles; each subtitle track of a video its own text once a file comes beside it; a subtitle file added while people watch; the poster relay of « Identifier… »; a video still arriving sent to an iPhone (live.mjs); the extension's own loops, as they run on a
// server: automatic subtitles from a fake OpenSubtitles (tools/extension/fake-opensubtitles.mjs, web.yml points the
// extension at it) and TheTVDB's order of a series (tools/web/fake-tvdb-client), quickened by MIRA_CHECK_TICK_SECONDS.
// results.txt; exit 1 on failure. Jellyfin's log is read after, by tools/extension/log.mjs.
//   node tools/extension/check.mjs <server> <user> <password> <out folder> [media folder]
// The media folder as this machine writes it (tools/web/media.sh made it): episodes come and go in it, put back after.
import { execFileSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';
import { CODE, TOKEN, fakeAnimeLists } from './fake-anime-lists.mjs';
import { KEY, fakeOpenSubtitles } from './fake-opensubtitles.mjs';
import { checkLive } from './live.mjs';

const [server = 'http://127.0.0.1:8096', user = 'mira', password = 'mira-check', out = '.artifacts/extension', media] = process.argv.slice(2);
const base = server.replace(/\/$/, '');
fs.mkdirSync(out, { recursive: true });
const results = [];
const check = (name, ok, detail = '') => { results.push(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? ' — ' + detail : ''}`); console.log(results.at(-1)); };
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const authorization = (device, token) => `MediaBrowser Client="Mira check", Device="check", DeviceId="${device}", Version="1"${token ? `, Token="${token}"` : ''}`;

// One request: its status, its type and its body (JSON when it is).
async function call(method, path, { token, device = 'check-host', body, headers = {} } = {}) {
  const response = await fetch(`${base}/${path.replace(/^\//, '')}`, {
    method, headers: { Authorization: authorization(device, token), ...(body === undefined ? {} : { 'Content-Type': 'application/json' }), ...headers },
    body: body === undefined ? undefined : JSON.stringify(body), redirect: 'manual',
  });
  const text = await response.text();
  const type = response.headers.get('content-type') ?? '';
  let json = null;
  if (/json/.test(type) && text) { try { json = JSON.parse(text); } catch { json = null; } }
  return { status: response.status, type, text, json };
}
const signIn = async (name, pw, device) => (await call('POST', 'Users/AuthenticateByName', { device, body: { Username: name, Pw: pw } })).json?.AccessToken ?? null;
// Each part runs on its own: one that throws is a failure of its own, the next ones still run.
// MIRA_CHECK_ONLY: only the parts whose name contains it, while one is being written (web.yml runs them all).
async function part(name, run) {
  if (process.env.MIRA_CHECK_ONLY && !name.includes(process.env.MIRA_CHECK_ONLY)) return;
  try { await run(); } catch (error) { check(`${name} : déroulé`, false, error.message.split('\n')[0]); }
}

const info = (await call('GET', 'System/Info/Public')).json ?? {};
const olderJellyfin = Number(String(info.Version ?? '').split('.')[0]) < 12;
console.log(`Jellyfin ${info.Version ?? 'inconnu'}`);
const host = await signIn(user, password, 'check-host');
if (!host) { console.error(`Sign-in refused for ${user}`); process.exit(1); }
const me = (await call('GET', 'Users/Me', { token: host })).json;
const items = async (query) => (await call('GET', `Items?userId=${me.Id}&recursive=true&${query}`, { token: host })).json?.Items ?? [];
// Trickplay thumbnails made for these titles by Jellyfin's own task, every library allowed to make them: whether each has them.
async function trickplay(ids) {
  for (const folder of (await call('GET', 'Library/VirtualFolders', { token: host })).json ?? []) {
    if (folder.LibraryOptions?.EnableTrickplayImageExtraction) continue;
    await call('POST', 'Library/VirtualFolders/LibraryOptions', { token: host, body: { Id: folder.ItemId, LibraryOptions: { ...folder.LibraryOptions, EnableTrickplayImageExtraction: true } } });
  }
  const has = async () => (await Promise.all(ids.map(async (id) => Object.keys((await call('GET', `Items/${id}?userId=${me.Id}&fields=Trickplay`, { token: host })).json?.Trickplay ?? {}).length > 0))).every(Boolean);
  if (await has()) return true;
  const task = ((await call('GET', 'ScheduledTasks', { token: host })).json ?? []).find((t) => t.Key === 'RefreshTrickplayImages');
  if (!task) return false;
  await call('POST', `ScheduledTasks/Running/${task.Id}`, { token: host });
  for (const limit = Date.now() + 180_000; Date.now() < limit; await sleep(2000)) if (await has()) return true;
  return false;
}
// Another account, not an administrator: made when it is missing (an earlier run may have made it).
const friendName = 'Ami Extension', friendPassword = 'ami-extension-check';
let friend = await signIn(friendName, friendPassword, 'check-friend');
if (!friend) {
  await call('POST', 'Users/New', { token: host, body: { Name: friendName, Password: friendPassword } });
  friend = await signIn(friendName, friendPassword, 'check-friend');
}

await part('extension', async () => {
  const csproj = fs.readFileSync(new URL('../../src/Mira.Jellyfin/Mira.Jellyfin.csproj', import.meta.url), 'utf8');
  const version = /<Version>([^<]+)<\/Version>/.exec(csproj)?.[1];
  const plugin = ((await call('GET', 'Plugins', { token: host })).json ?? []).find((p) => p.Name === 'Mira');
  check('extension : chargée par Jellyfin, à la version du dépôt', plugin?.Status === 'Active' && plugin?.Version === `${version}.0`,
    plugin ? `${plugin.Version} ${plugin.Status}` : 'absente');
});

// « Ta party »: the host's one link; its page for anyone, its JSON for Mira's apps; a guest opens it (a name, an
// account made for the device), reaches the host's group through the gateway and nothing else; removed, out at once;
// a new link and the old one no longer opens.
const FUNNEL = { 'Tailscale-Funnel-Request': '?1' };
// One request as Tailscale Funnel hands it on, its path as written: its status, 101 for a WebSocket opened (closed at once).
const throughFunnel = (path, headers = {}, method = 'GET') => new Promise((resolve) => {
  const origin = new URL(base);
  const request = http.request({ host: origin.hostname, port: origin.port, path, method, headers: { ...FUNNEL, ...headers } });
  request.on('upgrade', (_, socket) => { socket.destroy(); resolve(101); });
  request.on('response', (response) => { response.resume(); resolve(response.statusCode); });
  request.on('error', () => resolve(0));
  request.setTimeout(10000, () => { request.destroy(); resolve(0); });
  request.end();
});
const SOCKET = { Connection: 'Upgrade', Upgrade: 'websocket', 'Sec-WebSocket-Version': '13', 'Sec-WebSocket-Key': 'dGhlIHNhbXBsZSBub25jZQ==' };
const root = new URL(base).pathname.replace(/\/$/, '');

// The proof that a Jellyfin found at another address is the account's own (ServerProof.cs, ServerMove): each account
// its key, with its session; a nonce signed for the host asked, without one; nothing through Funnel.
await part('preuve', async () => {
  const [hostKey, friendKey, anonymous] = [await call('GET', 'Mira/proof/key', { token: host }), await call('GET', 'Mira/proof/key', { token: friend }), await call('GET', 'Mira/proof/key')];
  const key = Buffer.from(hostKey.json?.key ?? '', 'base64');
  const nonce = crypto.randomBytes(32).toString('base64url');
  const plain = String(me.Id).replace(/-/g, '').toLowerCase();
  const asked = await call('GET', `Mira/proof?user=${me.Id}&nonce=${nonce}`);
  const hostName = new URL(base).host.toLowerCase();
  const expected = key.length === 32 ? crypto.createHmac('sha256', key).update(`${nonce}\n${hostName}`).digest('base64') : '?';
  const [noNonce, funnel] = [await call('GET', `Mira/proof?user=${plain}&nonce=court`), await throughFunnel(`${root}/Mira/proof?user=${plain}&nonce=${nonce}`)];
  check('preuve : une clé par compte avec sa session, le nonce signé pour l’adresse demandée, rien par Funnel',
    hostKey.status === 200 && key.length === 32 && friendKey.status === 200 && friendKey.json?.key !== hostKey.json?.key && anonymous.status === 401
      && asked.status === 200 && asked.json?.proof === expected && noNonce.status === 400 && funnel === 404,
    `clé ${hostKey.status}/${friendKey.status}/${anonymous.status} ; preuve ${asked.status} ${asked.json?.proof === expected ? 'juste' : 'fausse'} ; nonce court ${noNonce.status} ; Funnel ${funnel}`);
});

// « Le foyer » (HomeController): one password for the family, then a profile, an account the administrator offered.
// The password and the accounts offered by an administrator only; a device joins with the password, never at a wrong
// one; an administrator's profile only with a PIN, which it always keeps; a profile opened is a real session of that account under the home's
// device id, a PIN checked by the extension (5 tries, then a wait), one profile at a time on a device; a device
// removed is out, a new password puts out every device but the one it is changed from, the home turned off all of
// them; nothing through Funnel.
await part('foyer', async () => {
  const HOME = 'X-Mira-Home';
  const homeCall = (method, path, token, body) => call(method, `Mira/home/${path}`, { device: 'check-home', body, headers: token ? { [HOME]: token } : {} });
  const account = async (name, pw) => {
    let token = await signIn(name, pw, 'check-home-setup');
    if (!token) { await call('POST', 'Users/New', { token: host, body: { Name: name, Password: pw } }); token = await signIn(name, pw, 'check-home-setup'); }
    return (await call('GET', 'Users/Me', { token, device: 'check-home-setup' })).json?.Id?.replace(/-/g, '');
  };
  const [lina, noa] = [await account('Profil Lina', 'profil-lina-check'), await account('Profil Noa', 'profil-noa-check')];
  const admin = String(me.Id).replace(/-/g, '');
  await call('PUT', 'Mira/home/password', { token: host, body: { password: null } });

  const [off, refusedSettings, refusedPassword, short] = [await call('GET', 'Mira/home'), await call('GET', 'Mira/home/settings', { token: friend, device: 'check-friend' }),
    await call('PUT', 'Mira/home/password', { token: friend, device: 'check-friend', body: { password: 'famille-check-1' } }),
    await call('PUT', 'Mira/home/password', { token: host, body: { password: 'court' } })];
  const set = await call('PUT', 'Mira/home/password', { token: host, body: { password: 'famille-check-1' } });
  const offers = [await call('PUT', `Mira/home/profiles/${lina}`, { token: host, body: { offered: true } }), await call('PUT', `Mira/home/profiles/${noa}`, { token: host, body: { offered: true } })];
  const adminOffer = await call('PUT', `Mira/home/profiles/${admin}`, { token: host, body: { offered: true } });
  const adminWithPin = await call('PUT', `Mira/home/profiles/${admin}`, { token: host, body: { offered: true, pin: '8642' } });
  const adminPinOff = await call('PUT', `Mira/home/profiles/${admin}/pin`, { token: host, body: { pin: null } });
  const settings = (await call('GET', 'Mira/home/settings', { token: host })).json;
  const row = (id) => settings?.profiles?.find((p) => p.id === id);
  check('foyer : réglé par un administrateur seulement (mot de passe d’au moins 8 caractères, profils cochés), un compte administrateur seulement avec un code qu’il garde',
    off.json?.home === false && refusedSettings.status === 403 && refusedPassword.status === 403 && short.status === 400 && set.status === 204
      && offers.every((o) => o.status === 204) && adminOffer.status === 409 && adminWithPin.status === 204 && adminPinOff.status === 409 && settings?.home === true
      && row(lina)?.offered && row(noa)?.offered && row(admin)?.admin && row(admin)?.offered && row(admin)?.pin && (await call('GET', 'Mira/home')).json?.home === true,
    `sans foyer ${off.json?.home} ; un autre compte ${refusedSettings.status}/${refusedPassword.status} ; court ${short.status} ; réglé ${set.status} ; profils ${offers.map((o) => o.status)} ; administrateur ${adminOffer.status}/${adminWithPin.status}, sans code ${adminPinOff.status}`);

  const wrong = await homeCall('POST', 'join', null, { password: 'pas-le-bon', device: 'check-home-tv-01', name: 'Salon' });
  const joined = await homeCall('POST', 'join', null, { password: 'famille-check-1', device: 'check-home-tv-01', name: 'Télé du salon' });
  const home = joined.json?.token;
  const listed = await homeCall('GET', 'profiles', home);
  const ids = (listed.json?.profiles ?? []).map((p) => p.id);
  const [noToken, badToken] = [await homeCall('GET', 'profiles'), await homeCall('GET', 'profiles', 'pas-un-jeton')];
  check('foyer : rejoint avec son mot de passe seulement, les profils cochés, l’administrateur avec son code',
    wrong.status === 401 && joined.status === 200 && home?.length >= 32 && listed.status === 200 && ids.includes(lina) && ids.includes(noa) && ids.includes(admin)
      && listed.json?.profiles?.find((p) => p.id === admin)?.pin === true
      && noToken.status === 401 && badToken.status === 401,
    `mauvais ${wrong.status} ; rejoint ${joined.status} ; profils ${listed.status} ${JSON.stringify(listed.json?.profiles?.map((p) => p.name))} ; sans jeton ${noToken.status}/${badToken.status}`);

  // A profile opened: Jellyfin's own session of the account, under the home's device id, used as any other.
  const openedLina = await homeCall('POST', 'open', home, { profile: lina, client: 'Mira check', version: '1.0' });
  const linaToken = openedLina.json?.accessToken;
  const deviceId = openedLina.json?.deviceId;
  const asLina = await call('GET', 'Users/Me', { token: linaToken, device: deviceId });
  const linaItems = await call('GET', `Items?userId=${lina}&recursive=true&includeItemTypes=Movie`, { token: linaToken, device: deviceId });
  const sessions = (await call('GET', `Sessions?deviceId=${deviceId}`, { token: host })).json ?? [];
  const adminOpen = await homeCall('POST', 'open', home, { profile: admin });
  check('foyer : un profil ouvert est une vraie séance Jellyfin de ce compte, sous l’appareil du foyer ; l’administrateur jamais sans son code',
    openedLina.status === 200 && openedLina.json?.userId === lina && openedLina.json?.serverId === info.Id && /^mira-home-[0-9a-f]{32}$/.test(deviceId ?? '')
      && asLina.json?.Name === 'Profil Lina' && (linaItems.json?.Items?.length ?? 0) > 0 && sessions.some((s) => s.UserName === 'Profil Lina' && s.DeviceName === 'Télé du salon')
      && adminOpen.status === 403 && adminOpen.json?.pin === true,
    `ouvert ${openedLina.status} ${openedLina.text.slice(0, 80)} ; Users/Me ${asLina.json?.Name} ; films ${linaItems.json?.Items?.length} ; séances ${sessions.map((s) => `${s.UserName}@${s.DeviceName}`)} ; administrateur ${adminOpen.status}`);

  // A PIN: asked, wrong (tries left), right; five wrong in a row, then a wait even with the right one. The profile's
  // own session changes it only with the current one.
  const pinSet = await call('PUT', `Mira/home/profiles/${noa}/pin`, { token: host, body: { pin: '2468' } });
  const badPin = await call('PUT', `Mira/home/profiles/${noa}/pin`, { token: host, body: { pin: '12a4' } });
  const asked = await homeCall('POST', 'open', home, { profile: noa });
  const wrongPin = await homeCall('POST', 'open', home, { profile: noa, pin: '0000' });
  const openedNoa = await homeCall('POST', 'open', home, { profile: noa, pin: '2468' });
  const noaToken = openedNoa.json?.accessToken;
  const [linaAfter, noaMe] = [await call('GET', 'Users/Me', { token: linaToken, device: deviceId }), await call('GET', 'Users/Me', { token: noaToken, device: deviceId })];
  const ownWithout = await call('PUT', 'Mira/home/pin', { token: noaToken, device: deviceId, body: { pin: '1357' } });
  const ownWith = await call('PUT', 'Mira/home/pin', { token: noaToken, device: deviceId, body: { pin: '1357', current: '2468' } });
  const pinsBefore = (await call('GET', 'Mira/home/settings', { token: host })).json?.profiles?.find((p) => p.id === noa)?.pin;
  check('foyer : le code d’un profil vérifié par l’extension, un seul profil ouvert par appareil, le code changé par son profil avec l’ancien',
    pinSet.status === 204 && badPin.status === 400 && asked.status === 403 && asked.json?.pin === true && wrongPin.status === 403 && wrongPin.json?.left === 4
      && openedNoa.status === 200 && noaMe.json?.Name === 'Profil Noa' && linaAfter.status === 401 && ownWithout.status === 403 && ownWith.status === 204 && pinsBefore === true,
    `réglé ${pinSet.status}/${badPin.status} ; demandé ${asked.status} ; faux ${wrongPin.status} reste ${wrongPin.json?.left} ; bon ${openedNoa.status} ; Lina après ${linaAfter.status} ; par son profil ${ownWithout.status}/${ownWith.status}`);
  const tries = [];
  for (let i = 0; i < 5; i++) tries.push((await homeCall('POST', 'open', home, { profile: noa, pin: '9999' })).status);
  const locked = await homeCall('POST', 'open', home, { profile: noa, pin: '1357' });
  check('foyer : cinq codes faux de suite, puis il faut attendre, même avec le bon', tries.slice(0, 4).every((s) => s === 403) && tries[4] === 429 && locked.status === 429 && locked.json?.wait > 0,
    `${tries.join(', ')} ; puis le bon ${locked.status} (${locked.json?.wait} s)`);
  await call('PUT', `Mira/home/profiles/${noa}/pin`, { token: host, body: { pin: null } });
  await call('PUT', `Mira/home/profiles/${admin}`, { token: host, body: { offered: false } });

  // Nothing of the home through Funnel.
  const funnel = [await throughFunnel(`${root}/Mira/home`), await throughFunnel(`${root}/Mira/home/profiles`, { [HOME]: home })];
  check('foyer : rien par Tailscale Funnel', funnel.every((s) => s === 404), funnel.join(', '));

  // Removed by the administrator: its home token and its profile's session end; a new password: every device out.
  const second = (await homeCall('POST', 'join', null, { password: 'famille-check-1', device: 'check-home-phone-02', name: 'Téléphone' })).json?.token;
  const tv = (await call('GET', 'Mira/home/settings', { token: host })).json?.devices?.find((d) => d.name === 'Télé du salon');
  const openedAgain = await homeCall('POST', 'open', home, { profile: lina });
  const removed = await call('DELETE', `Mira/home/devices/${tv?.id}`, { token: host });
  const [homeAfter, profileAfter, secondBefore] = [await homeCall('GET', 'profiles', home), await call('GET', 'Users/Me', { token: openedAgain.json?.accessToken, device: deviceId }), await homeCall('GET', 'profiles', second)];
  await call('PUT', 'Mira/home/password', { token: host, body: { password: 'famille-check-2' } });
  const [secondAfter, oldPassword] = [await homeCall('GET', 'profiles', second), await homeCall('POST', 'join', null, { password: 'famille-check-1', device: 'check-home-phone-02', name: 'Téléphone' })];
  check('foyer : un appareil retiré est dehors avec son profil ; un nouveau mot de passe met tous les appareils dehors',
    tv?.profile === noa && openedAgain.status === 200 && removed.status === 204 && homeAfter.status === 401 && profileAfter.status === 401
      && secondBefore.status === 200 && secondAfter.status === 401 && oldPassword.status === 401,
    `appareil ${tv?.profile === noa ? 'sur Noa' : tv?.profile} ; retiré ${removed.status} ; jeton ${homeAfter.status}, profil ${profileAfter.status} ; autre appareil ${secondBefore.status} puis ${secondAfter.status} ; ancien mot de passe ${oldPassword.status}`);

  // Changed from a device of the home, by the administrator's profile open there: that device stays, its session with it.
  await call('PUT', `Mira/home/profiles/${admin}`, { token: host, body: { offered: true, pin: '8642' } });
  const [desk, sofa] = [(await homeCall('POST', 'join', null, { password: 'famille-check-2', device: 'check-home-desk-03', name: 'PC du bureau' })).json?.token,
    (await homeCall('POST', 'join', null, { password: 'famille-check-2', device: 'check-home-sofa-04', name: 'Canapé' })).json?.token];
  const [deskAdmin, sofaLina] = [await homeCall('POST', 'open', desk, { profile: admin, pin: '8642' }), await homeCall('POST', 'open', sofa, { profile: lina })];
  const fromDesk = { token: deskAdmin.json?.accessToken, device: deskAdmin.json?.deviceId };
  const [staysDesk, staysHost] = [(await call('GET', 'Mira/home/settings', fromDesk)).json?.stays, (await call('GET', 'Mira/home/settings', { token: host })).json?.stays];
  const changed = await call('PUT', 'Mira/home/password', { ...fromDesk, body: { password: 'famille-check-3' } });
  const [deskHome, deskSession, sofaHome, sofaSession] = [await homeCall('GET', 'profiles', desk), await call('GET', 'Users/Me', fromDesk),
    await homeCall('GET', 'profiles', sofa), await call('GET', 'Users/Me', { token: sofaLina.json?.accessToken, device: sofaLina.json?.deviceId })];
  check('foyer : le mot de passe changé depuis un appareil du foyer : celui-là y reste avec son profil, les autres sortent',
    deskAdmin.status === 200 && sofaLina.status === 200 && staysDesk === true && staysHost === false && changed.status === 204 && deskHome.status === 200 && deskHome.json?.current === admin && deskSession.status === 200
      && sofaHome.status === 401 && sofaSession.status === 401,
    `ouverts ${deskAdmin.status}/${sofaLina.status} ; restera, dit ${staysDesk} à lui, ${staysHost} à une autre séance ; changé ${changed.status} ; celui qui demande ${deskHome.status} (${deskHome.json?.current === admin ? 'son profil' : deskHome.json?.current}), séance ${deskSession.status} ; l’autre ${sofaHome.status}, séance ${sofaSession.status}`);
  // The same administrator, from another session (an account of their own): that device goes out with the others.
  const elsewhere = await call('PUT', 'Mira/home/password', { token: host, body: { password: 'famille-check-3b' } });
  const [deskOut, deskOutSession] = [await homeCall('GET', 'profiles', desk), await call('GET', 'Users/Me', fromDesk)];
  check('foyer : le mot de passe changé par le même administrateur depuis une autre séance : aucun appareil du foyer ne reste',
    elsewhere.status === 204 && deskOut.status === 401 && deskOutSession.status === 401, `changé ${elsewhere.status} ; appareil ${deskOut.status}, séance ${deskOutSession.status}`);
  // The home turned off from there: every session ends, that device's too, after the others'.
  const deskAgain = (await homeCall('POST', 'join', null, { password: 'famille-check-3b', device: 'check-home-desk-03', name: 'PC du bureau' })).json?.token;
  const adminAgain = await homeCall('POST', 'open', deskAgain, { profile: admin, pin: '8642' });
  const desk2 = { token: adminAgain.json?.accessToken, device: adminAgain.json?.deviceId };
  const sofaAgain = (await homeCall('POST', 'join', null, { password: 'famille-check-3b', device: 'check-home-sofa-04', name: 'Canapé' })).json?.token;
  // Their own profile taken out of the home from there, open on another device that joined later: closed on both.
  const sofaAdmin = await homeCall('POST', 'open', sofaAgain, { profile: admin, pin: '8642' });
  const ownOut = await call('PUT', `Mira/home/profiles/${admin}`, { ...desk2, body: { offered: false } });
  const [askedOver, sofaOver] = [await call('GET', 'Users/Me', desk2), await call('GET', 'Users/Me', { token: sofaAdmin.json?.accessToken, device: sofaAdmin.json?.deviceId })];
  check('foyer : un administrateur retire son propre profil, ouvert sur deux appareils : il se ferme sur les deux',
    sofaAdmin.status === 200 && ownOut.status === 204 && askedOver.status === 401 && sofaOver.status === 401, `ouvert ${sofaAdmin.status} ; retiré ${ownOut.status} ; celui qui demande ${askedOver.status}, l’autre ${sofaOver.status}`);
  await call('PUT', `Mira/home/profiles/${admin}`, { token: host, body: { offered: true, pin: '8642' } });
  const adminBack = await homeCall('POST', 'open', deskAgain, { profile: admin, pin: '8642' });
  const desk3 = { token: adminBack.json?.accessToken, device: adminBack.json?.deviceId };
  const linaAgain = await homeCall('POST', 'open', sofaAgain, { profile: lina });
  const turnedOff = await call('PUT', 'Mira/home/password', { ...desk3, body: { password: null } });
  const [deskOver, linaOver] = [await call('GET', 'Users/Me', desk3), await call('GET', 'Users/Me', { token: linaAgain.json?.accessToken, device: linaAgain.json?.deviceId })];
  check('foyer : désactivé depuis un appareil du foyer, toutes ses séances se ferment, la sienne aussi',
    adminBack.status === 200 && linaAgain.status === 200 && turnedOff.status === 204 && (await call('GET', 'Mira/home')).json?.home === false && deskOver.status === 401 && linaOver.status === 401,
    `ouvert ${linaAgain.status} ; désactivé ${turnedOff.status} ; la sienne ${deskOver.status}, l’autre ${linaOver.status}`);
  await call('PUT', 'Mira/home/password', { token: host, body: { password: 'famille-check-4' } });
  await call('PUT', `Mira/home/profiles/${admin}`, { token: host, body: { offered: false } });

  // Away from home (Tailscale): never connected here (nothing is sent to Tailscale by this check), so what it says before.
  const [tailnet, tailnetFriend, badClient, linkBefore, tailnetFunnel] = [await call('GET', 'Mira/home/tailnet', { token: host }),
    await call('GET', 'Mira/home/tailnet', { token: friend, device: 'check-friend' }), await call('PUT', 'Mira/home/tailnet', { token: host, body: { clientId: 'k 1', clientSecret: 'court' } }),
    await call('POST', 'Mira/home/link', { token: host }), await throughFunnel(`${root}/Mira/home/tailnet`)];
  check('foyer : loin de la maison, rien sans client OAuth (réglage dit, administrateur seulement, pas de lien, rien par Funnel)',
    tailnet.status === 200 && tailnet.json?.connected === false && tailnet.json?.setup?.tag === 'tag:mira-home' && tailnet.json?.setup?.grant?.includes(`tcp:${tailnet.json?.port}`)
      && tailnetFriend.status === 403 && badClient.status === 400 && linkBefore.status === 409 && linkBefore.json?.policy === 'disconnected' && tailnetFunnel === 404,
    `réglages ${tailnet.status} ${tailnet.text.slice(0, 160)} ; autre compte ${tailnetFriend.status} ; client ${badClient.status} ; lien ${linkBefore.status} ${linkBefore.json?.policy} ; Funnel ${tailnetFunnel}`);
  await call('PUT', 'Mira/home/password', { token: host, body: { password: null } });

  // « Inviter un ami » by a link (/Mira/friend): never connected to Tailscale here, so what it says before; the
  // friend's side refuses what is not an invitation, counts wrong tries, and nothing goes through Funnel.
  const [friends, friendsOther, inviteBefore, inviteAdmin] = [await call('GET', 'Mira/friend', { token: host }), await call('GET', 'Mira/friend', { token: friend, device: 'check-friend' }),
    await call('POST', 'Mira/friend/invite', { token: host, body: { user: lina } }), await call('POST', 'Mira/friend/invite', { token: host, body: { user: admin } })];
  const redeems = [];
  for (let i = 0; i < 11; i++) redeems.push((await call('POST', 'Mira/friend/redeem', { device: 'check-friend-redeem', body: { invite: `pas-une-invitation-${i}`, device: 'check-friend-phone', name: 'Téléphone' } })).status);
  const [noDevice, friendFunnel, redeemFunnel] = [await call('POST', 'Mira/friend/redeem', { body: { invite: 'x' } }), await throughFunnel(`${root}/Mira/friend`), await throughFunnel(`${root}/Mira/friend/redeem`, {}, 'POST')];
  const [waitWrong, waitFunnel] = [await call('POST', 'Mira/friend/wait', { body: { wait: 'pas-une-attente' } }), await throughFunnel(`${root}/Mira/friend/wait`, {}, 'POST')];
  check('ami par lien : rien sans Tailscale relié, administrateur seulement, invitation fausse refusée puis essais comptés, rien par Funnel',
    friends.status === 200 && friends.json?.tailnet === 'disconnected' && Array.isArray(friends.json?.invites) && friendsOther.status === 403
      && inviteBefore.status === 409 && inviteBefore.json?.state === 'disconnected' && inviteAdmin.status === 409
      && redeems.slice(0, 10).every((s) => s === 404) && redeems[10] === 429 && noDevice.status === 400 && friendFunnel === 404 && redeemFunnel === 404
      && waitWrong.status === 410 && waitWrong.json?.state === 'refused' && waitFunnel === 404,
    `état ${friends.status} ${friends.json?.tailnet} ; autre compte ${friendsOther.status} ; invitation ${inviteBefore.status} ${inviteBefore.json?.state} ; administrateur ${inviteAdmin.status} ${inviteAdmin.json?.state} ; essais ${redeems.join(',')} ; sans appareil ${noDevice.status} ; attente ${waitWrong.status} ${waitWrong.json?.state} ; Funnel ${friendFunnel}/${redeemFunnel}/${waitFunnel}`);
});

// « Security »: which accounts open without a password, said by the extension (Jellyfin's HasPassword says yes for an
// account made without one, 12.1); an administrator only; nothing through Funnel.
await part('sécurité', async () => {
  const name = 'Sans Mot De Passe';
  let open = (await call('GET', 'Users', { token: host })).json?.find((u) => u.Name === name);
  if (!open) open = (await call('POST', 'Users/New', { token: host, body: { Name: name } })).json;
  const id = String(open?.Id ?? '').replace(/-/g, '').toLowerCase();
  const [asked, other, funnel] = [await call('GET', 'Mira/home/security', { token: host }),
    friend ? await call('GET', 'Mira/home/security', { token: friend, device: 'check-friend' }) : { status: 0 }, await throughFunnel(`${root}/Mira/home/security`)];
  const ids = asked.json?.open ?? [];
  check('sécurité : un compte sans mot de passe dit par l’extension, pas un compte qui en a un, pour un administrateur seulement, rien par Funnel',
    asked.status === 200 && asked.json?.known === true && !!id && ids.includes(id) && !ids.includes(String(me.Id).replace(/-/g, '').toLowerCase()) && other.status === 403 && funnel === 404,
    `réponse ${asked.status} connu ${asked.json?.known} ; sans mot de passe ${ids.includes(id)} ; autre compte ${other.status} ; Funnel ${funnel}`);
});

await part('party', async () => {
  for (const old of (await call('GET', 'Mira/invites', { token: host })).json?.invites ?? []) await call('DELETE', `Mira/invites/${old.id}`, { token: host });
  const address = await call('PUT', 'Mira/invites/address', { token: host, body: { address: 'https://mira-check.tail0000.ts.net' } });
  const party = (await call('GET', 'Mira/party', { token: host })).json;
  const code = party?.code ?? '';
  check('party : le lien de l’hôte, sur l’adresse donnée, et le lien de l’app',
    address.status < 300 && /^[A-Za-z0-9_-]{22}$/.test(code) && party.link === `https://mira-check.tail0000.ts.net/Mira/party/${code}`
      && party.appLink?.startsWith(`mira://party/${code}?server=`) && new URL(party.appLink).searchParams.get('id') === info.Id,
    `adresse ${address.status} ; ${party?.link} ; ${party?.appLink}`);

  // What Mira for Windows reads before it opens anything to the Internet: the guard is in front of this Jellyfin.
  const guard = await call('GET', 'Mira/invites', { token: host });
  check('party : l’extension dit que son barrage tient, avant et après l’adresse',
    guard.json?.guarded === true && address.json?.guarded === true && address.json?.tunnel?.state !== 'open',
    `liste ${guard.status} ${guard.json?.guarded} ; adresse ${address.json?.guarded} ${address.json?.tunnel?.state}`);

  const page = await call('GET', `Mira/party/${code}`);
  const asJson = await call('GET', `Mira/party/${code}`, { headers: { Accept: 'application/json' } });
  const title = /<meta property="og:title" content="([^"]*)"/.exec(page.text)?.[1];
  check('party : la page pour tous (carte Open Graph, « Open in Mira »), le JSON pour les apps',
    page.status === 200 && /text\/html/.test(page.type) && title === 'Join the Mira party' && page.text.includes(`mira://party/${code}`) && !page.text.includes('#/party')
      && asJson.status === 200 && asJson.json?.host === me.Name && asJson.json?.serverId === info.Id,
    `page ${page.status} « ${title} » ; JSON ${asJson.status} ${asJson.text.slice(0, 120)}`);

  // The host's group, then the guest: a name, its own account, a session only through the gateway.
  const film = (await items('includeItemTypes=Movie&searchTerm=Lueur'))[0];
  await call('POST', 'SyncPlay/Leave', { token: host });
  await call('POST', 'SyncPlay/New', { token: host, body: { GroupName: `Groupe de ${me.Name}` } });
  const opened = await call('POST', 'Mira/guest/open', { device: 'check-guest-phone-01', body: { party: code, device: 'check-guest-phone-01', name: 'Téléphone de Léa', guest: 'Léa' } });
  const guest = opened.json?.token ?? '';
  const gateway = (method, path, body) => call(method, `Mira/guest/${path}`, { token: guest, device: 'check-guest-phone-01', body, headers: FUNNEL });
  const [meAsGuest, users, list, title2, groups] = [await gateway('GET', 'Users/Me'), await gateway('GET', 'Users'), await gateway('GET', `Items?userId=${opened.json?.userId}`),
    await gateway('GET', `Items/${film?.Id}?userId=${opened.json?.userId}`), await gateway('GET', 'SyncPlay/List')];
  const hostGroup = (Array.isArray(groups.json) ? groups.json : []).find((g) => g.GroupName === `Groupe de ${me.Name}`);
  const joined = hostGroup ? await gateway('POST', 'SyncPlay/Join', { GroupId: hostGroup.GroupId }) : { status: 0 };
  await sleep(1000);
  const device = ((await call('GET', 'Sessions?deviceId=check-guest-phone-01', { token: host })).json ?? [])[0]?.DeviceName;
  const members = ((await call('GET', 'SyncPlay/List', { token: host })).json ?? []).find((g) => g.GroupId === hostGroup?.GroupId)?.Participants ?? [];
  check('party : l’invité ouvre le lien (un prénom, sans compte, un appareil nommé avec des accents), dans le groupe de l’hôte par la passerelle, et rien d’autre',
    opened.status === 200 && opened.json?.userName === 'Léa' && opened.json?.host === me.Name && opened.json?.serverId === info.Id
      && meAsGuest.json?.Name === 'Léa' && device === 'Téléphone de Léa' && users.status === 404 && list.status === 404 && title2.status === 404 && !!hostGroup && joined.status < 300 && members.length >= 2,
    `ouverture ${opened.status} ${opened.json?.userName ?? opened.text.slice(0, 80)} sur « ${device} » ; Users/Me ${meAsGuest.json?.Name} ; Users ${users.status}, Items ${list.status}, le film hors du groupe ${title2.status} ; groupe ${hostGroup ? 'vu' : 'absent'}, rejoint ${joined.status}, ${members.length} membres`);

  // The title the host puts on, and nothing else: a film, then an episode (its series, its seasons and episodes with
  // it); another film, another series, a season of another series named in the query: 404. The guest's session used
  // straight on Jellyfin, not through the gateway (a guest at home, on Jellyfin's network): 404 too.
  const uid = opened.json?.userId;
  const queue = async (id) => { await call('POST', 'SyncPlay/SetNewQueue', { token: host, body: { PlayingQueue: [id], PlayingItemPosition: 0, StartPositionTicks: 0 } }); await sleep(1000); };
  const other = (await items('includeItemTypes=Movie&searchTerm=Aube'))[0];
  const [webSeries, hlsSeries] = [(await items('includeItemTypes=Series&searchTerm=Courte Web'))[0], (await items('includeItemTypes=Series&searchTerm=Courte HLS'))[0]];
  const episodesOf = async (series) => (await call('GET', `Shows/${series?.Id}/Episodes?userId=${me.Id}`, { token: host })).json?.Items ?? [];
  const [webEpisodes, hlsEpisodes] = [await episodesOf(webSeries), await episodesOf(hlsSeries)];
  await queue(film?.Id);
  const asFilm = {
    film: (await gateway('GET', `Items/${film?.Id}?userId=${uid}`)).status, info: (await gateway('POST', `Items/${film?.Id}/PlaybackInfo?userId=${uid}`, {})).status,
    other: (await gateway('GET', `Items/${other?.Id}?userId=${uid}`)).status, poster: (await gateway('GET', `Items/${other?.Id}/Images/Primary`)).status,
    stream: (await gateway('GET', `Videos/${other?.Id}/stream?static=true`)).status, episodes: (await gateway('GET', `Shows/${webSeries?.Id}/Episodes?userId=${uid}`)).status,
  };
  await queue(webEpisodes[1]?.Id);
  const asEpisode = {
    episode: (await gateway('GET', `Items/${webEpisodes[1]?.Id}?userId=${uid}`)).status, series: (await gateway('GET', `Items/${webSeries?.Id}?userId=${uid}`)).status,
    sibling: (await gateway('GET', `Items/${webEpisodes[0]?.Id}?userId=${uid}`)).status, episodes: (await gateway('GET', `Shows/${webSeries?.Id}/Episodes?userId=${uid}`)).status,
    film: (await gateway('GET', `Items/${film?.Id}?userId=${uid}`)).status, otherSeries: (await gateway('GET', `Items/${hlsEpisodes[0]?.Id}?userId=${uid}`)).status,
    otherSeason: (await gateway('GET', `Shows/${webSeries?.Id}/Episodes?userId=${uid}&seasonId=${hlsEpisodes[0]?.SeasonId}`)).status,
  };
  const direct = { me: (await call('GET', 'Users/Me', { token: guest, device: 'check-guest-phone-01' })).status, film: (await call('GET', `Items/${film?.Id}?userId=${uid}`, { token: guest, device: 'check-guest-phone-01' })).status,
    library: (await call('GET', `Items?userId=${uid}&recursive=true`, { token: guest, device: 'check-guest-phone-01' })).status };
  check('party : l’invité ne lit que le titre du groupe (un film ; un épisode, sa série et ses épisodes), jamais un autre, ni sa séance hors de la passerelle',
    !!film && !!other && webEpisodes.length >= 2 && hlsEpisodes.length >= 1
      && asFilm.film === 200 && asFilm.info === 200 && [asFilm.other, asFilm.poster, asFilm.stream, asFilm.episodes].every((s) => s === 404)
      && [asEpisode.episode, asEpisode.series, asEpisode.sibling, asEpisode.episodes].every((s) => s === 200)
      && [asEpisode.film, asEpisode.otherSeries, asEpisode.otherSeason].every((s) => s === 404)
      && Object.values(direct).every((s) => s === 404),
    `film ${JSON.stringify(asFilm)} ; épisode ${JSON.stringify(asEpisode)} ; sans la passerelle ${JSON.stringify(direct)}`);

  // The trickplay thumbnails of another title, asked through « mediaSourceId » on the group's film: Jellyfin serves the
  // list and the tiles of the title it names (12.1, 2026-12-18), so the extension checks it as a title. Thumbnails made
  // for the two films first (Jellyfin's own task, the Films library allowed to).
  const thumbnails = await trickplay([film?.Id, other?.Id]);
  await queue(film?.Id);
  const tiles = {
    list: (await gateway('GET', `Videos/${film?.Id}/Trickplay/320/tiles.m3u8`)).status, tile: (await gateway('GET', `Videos/${film?.Id}/Trickplay/320/0.jpg?mediaSourceId=${film?.Id}`)).status,
    otherList: (await gateway('GET', `Videos/${film?.Id}/Trickplay/320/tiles.m3u8?mediaSourceId=${other?.Id}`)).status,
    otherTile: (await gateway('GET', `Videos/${film?.Id}/Trickplay/320/0.jpg?mediaSourceId=${other?.Id}`)).status,
  };
  const otherTile = (await call('GET', `Videos/${other?.Id}/Trickplay/320/0.jpg`, { token: host })).status;
  check('party : les vignettes de défilement du film du groupe, jamais celles d’un autre titre nommé par « mediaSourceId »',
    thumbnails && otherTile === 200 && tiles.list === 200 && tiles.tile === 200 && tiles.otherList === 404 && tiles.otherTile === 404,
    `vignettes faites ${thumbnails}, celles de l’autre film pour l’hôte ${otherTile} ; ${JSON.stringify(tiles)}`);

  // « Cancel » on the countdown to the next episode: the whole group stays, said through its repeat mode (Together.StayModes).
  const stays = [(await gateway('POST', 'SyncPlay/SetRepeatMode', { Mode: 'RepeatOne' })).status, (await gateway('POST', 'SyncPlay/SetRepeatMode', { Mode: 'RepeatNone' })).status];
  check('party : l’invité qui annule l’épisode suivant le dit à tout le groupe (mode de répétition par la passerelle)', stays.every((s) => s === 204), `RepeatOne puis RepeatNone : ${stays.join(', ')}`);

  // The guest's session written as Jellyfin reads it but not as it is (a letter URL-encoded, a space before « = », an
  // empty value first), or in its other places: still the guest's for Jellyfin, so still a 404 outside the gateway.
  const encoded = `%${guest.charCodeAt(0).toString(16)}${guest.slice(1)}`;
  const disguised = guest ? [
    { Authorization: `MediaBrowser Client="Mira check", Device="check", DeviceId="check-guest-phone-01", Version="1", Token="${encoded}"` },
    { Authorization: `MediaBrowser Client="Mira check", DeviceId="check-guest-phone-01", Token ="${guest}"` },
    { Authorization: `MediaBrowser Client="Mira check", DeviceId="check-guest-phone-01", Token=,"${guest}"` },
    { 'X-Emby-Authorization': `MediaBrowser Client="Mira check", DeviceId="check-guest-phone-01", Token="${encoded}"` },
    { 'X-Emby-Token': guest }, { 'X-MediaBrowser-Token': guest }, 'ApiKey', 'api_key',
  ] : [];
  const sneaked = [];
  for (const way of disguised) {
    const query = typeof way === 'string' ? `&${way}=${guest}` : '';
    const response = await fetch(`${base}/Items?userId=${uid}&recursive=true${query}`, { headers: typeof way === 'string' ? {} : way, redirect: 'manual' });
    sneaked.push(response.status);
  }
  check('party : la séance de l’invité, encodée, espacée ou ailleurs qu’à sa place, toujours refusée hors de la passerelle',
    disguised.length > 0 && sneaked.every((s) => s === 404), sneaked.join(', '));

  // Through Funnel, nothing but the party's page and the gateway: not Jellyfin, not the extension's other parts, not
  // even by a path that Jellyfin's server reads back to its own (« /Mira/%2e%2e/… »), and no WebSocket of another session.
  const outside = [];
  for (const path of ['/System/Info/Public', '/Mira/%2e%2e/System/Info/Public', '/web/', '/Users/Public', '/Mira/invites', '/Mira/torlink', '/Mira/party', '/Mira/party/new', '/Mira/subtitles', '/Mira/subtitles/sync', '/Mira/hls/x/master.m3u8']) {
    outside.push([path, await throughFunnel(root + path)]);
  }
  const [door, partyPage, guestSocket, hostSocket, elsewhere] = [await throughFunnel(`${root}/Mira/guest/System/Info/Public`), await throughFunnel(`${root}/Mira/party/${code}`),
    await throughFunnel(`${root}/Mira/guest/socket?ApiKey=${guest}&deviceId=check-guest`, SOCKET), await throughFunnel(`${root}/Mira/guest/socket?ApiKey=${host}&deviceId=check-host`, SOCKET),
    await throughFunnel(`${root}/socket?ApiKey=${host}&deviceId=check-host`, SOCKET)];
  check('party : par Tailscale Funnel, seulement la page de la party et la passerelle',
    outside.every(([, status]) => status === 404) && door === 200 && partyPage === 200 && guestSocket === 101 && hostSocket === 404 && elsewhere === 404,
    `${outside.map(([path, status]) => `${path} ${status}`).join(', ')} ; passerelle ${door}, party ${partyPage} ; WebSocket de l’invité ${guestSocket}, de l’hôte ${hostSocket}, ailleurs ${elsewhere}`);

  // The link opened again on the same device while Jellyfin still keeps its session (a Mira that quit or lost its
  // network a moment ago): the same guest, let in at once, not « at their maximum number of sessions ».
  const again = await call('POST', 'Mira/guest/open', { device: 'check-guest-phone-01', body: { party: code, device: 'check-guest-phone-01', name: 'Téléphone de Léa', guest: 'Léa' } });
  const againMe = again.json?.token ? await call('GET', 'Mira/guest/Users/Me', { token: again.json.token, device: 'check-guest-phone-01', headers: FUNNEL }) : { status: 0 };
  check('party : le lien rouvert sur le même appareil, sa séance encore ouverte : le même invité, tout de suite',
    again.status === 200 && again.json?.userName === 'Léa' && again.json?.userId === uid && againMe.json?.Name === 'Léa',
    `ouverture ${again.status} ${again.json?.userName ?? again.text.slice(0, 80)} ; Users/Me ${againMe.status} ${againMe.json?.Name ?? ''}`);

  // Removed by the host: the guest's session ends at once. A new link: the old one's page says the party is over.
  const invite = ((await call('GET', 'Mira/invites', { token: host })).json?.invites ?? []).find((x) => x.name === 'Léa');
  const removed = invite ? await call('DELETE', `Mira/invites/${invite.id}`, { token: host }) : { status: 0 };
  await sleep(500);
  const after = await gateway('GET', 'Users/Me');
  const fresh = (await call('POST', 'Mira/party/new', { token: host })).json;
  const [oldPage, oldJson] = [await call('GET', `Mira/party/${code}`), await call('GET', `Mira/party/${code}`, { headers: { Accept: 'application/json' } })];
  const reopened = await call('POST', 'Mira/guest/open', { device: 'check-guest-phone-02', body: { party: code, device: 'check-guest-phone-02', name: 'Autre', guest: 'Autre' } });
  check('party : l’invité retiré est dehors tout de suite ; un nouveau lien, l’ancien ne marche plus',
    invite?.opened && invite?.party && removed.status < 300 && after.status === 401 && fresh?.code && fresh.code !== code
      && oldPage.status === 404 && /data-state="gone"/.test(oldPage.text) && oldJson.status === 404 && reopened.status === 404,
    `${invite?.opened ? `ouvert sur ${invite.device}` : 'jamais ouvert'} ; retiré ${removed.status} ; ancienne session ${after.status} ; nouveau lien ${fresh?.code === code ? 'le même' : 'autre'} ; ancien : page ${oldPage.status}, JSON ${oldJson.status}, ouverture ${reopened.status}`);

  const refused = friend ? [await call('GET', 'Mira/invites', { token: friend, device: 'check-friend' }), await call('PUT', 'Mira/invites/address', { token: friend, device: 'check-friend', body: { address: 'https://x.ts.net' } })] : [];
  check('party : les liens d’invités et l’adresse refusés à un compte qui n’est pas administrateur', refused.length === 2 && refused.every((r) => r.status === 403),
    refused.map((r) => r.status).join(', ') || 'pas d’autre compte');

  // A host deleted from Jellyfin: their party link stops at once, as a link made again does (seen on a real server,
  // 2026-12-03: « host: … » for an account gone).
  const goneName = 'check-gone-host', gonePassword = 'check-gone-1';
  await call('POST', 'Users/New', { token: host, body: { Name: goneName, Password: gonePassword } });
  const goneToken = await signIn(goneName, gonePassword, 'check-gone-host');
  const goneCode = goneToken ? (await call('GET', 'Mira/party', { token: goneToken, device: 'check-gone-host' })).json?.code ?? '' : '';
  const goneUser = ((await call('GET', 'Users', { token: host })).json ?? []).find((x) => x.Name === goneName);
  const deleted = goneUser ? await call('DELETE', `Users/${goneUser.Id}`, { token: host }) : { status: 0 };
  const [gonePage, goneJson, goneOpen] = goneCode ? [await call('GET', `Mira/party/${goneCode}`), await call('GET', `Mira/party/${goneCode}`, { headers: { Accept: 'application/json' } }),
    await call('POST', 'Mira/guest/open', { device: 'check-guest-phone-03', body: { party: goneCode, device: 'check-guest-phone-03', name: 'Autre', guest: 'Autre' } })] : [{}, {}, {}];
  check('party : l’hôte supprimé de Jellyfin, son lien ne marche plus',
    /^[A-Za-z0-9_-]{22}$/.test(goneCode) && deleted.status < 300 && gonePage.status === 404 && /data-state="gone"/.test(gonePage.text ?? '') && goneJson.status === 404 && goneOpen.status === 404,
    `lien ${goneCode ? 'fait' : 'absent'} ; suppression ${deleted.status} ; page ${gonePage.status}, JSON ${goneJson.status}, ouverture ${goneOpen.status}`);
  await call('POST', 'SyncPlay/Leave', { token: host });
});

// The picture of a party's page: an episode of a series without a poster shows its own picture, a title without any shows
// Mira's logo, never a broken picture.
await part('image de la party', async () => {
  const code = (await call('GET', 'Mira/party', { token: host })).json?.code;
  const series = (await items('includeItemTypes=Series&searchTerm=Courte Web'))[0];
  const episode = (await call('GET', `Shows/${series?.Id}/Episodes?userId=${me.Id}`, { token: host })).json?.Items?.[0];
  // What the page says, and what is there: Mira's logo, or a picture of the title.
  const shown = async () => {
    const page = await call('GET', `Mira/party/${code}`);
    const src = /<figure class="party-now">\s*<img src="([^"]*)"/.exec(page.text)?.[1] ?? '', card = /<meta property="og:image" content="([^"]*)"/.exec(page.text)?.[1] ?? '';
    const picture = await fetch(new URL(src, `${base}/`)), bytes = (await picture.arrayBuffer()).byteLength;
    return { watching: /data-watching="([^"]*)"/.exec(page.text)?.[1], logo: src.includes('/img/apple-touch-icon.png'), same: card.endsWith(src), status: picture.status, type: picture.headers.get('content-type') ?? '', bytes };
  };
  await call('POST', 'Sessions/Playing', { token: host, body: { ItemId: episode?.Id, CanSeek: true, PlayMethod: 'DirectPlay' } });
  try {
    const own = await shown();
    const removed = (await call('DELETE', `Items/${episode?.Id}/Images/Primary`, { token: host })).status;
    const none = await shown(), kept = await fetch(`${base}/Mira/party/${code}/image`);
    check('party : l’image de la page, celle de l’épisode quand sa série n’a pas d’affiche, le logo de Mira quand il n’y a rien',
      !series?.ImageTags?.Primary && !!own.watching && own.status === 200 && own.type.startsWith('image/') && !own.logo && own.same
        && removed === 204 && none.status === 200 && none.logo && none.same && kept.status === 200 && kept.headers.get('content-type') === 'image/png',
      `série ${series?.ImageTags?.Primary ? 'avec' : 'sans'} affiche ; ${JSON.stringify(own)} ; image retirée ${removed} : ${JSON.stringify(none)}, à la même adresse ${kept.status}`);
  } finally {
    await call('POST', 'Sessions/Playing/Stopped', { token: host, body: { ItemId: episode?.Id } });
    await call('POST', `Items/${episode?.Id}/Refresh?metadataRefreshMode=Default&imageRefreshMode=FullRefresh&replaceAllImages=true`, { token: host });
  }
});

// Which Mira each one of the group runs: a member who is no administrator, and a party's guest through the gateway, read
// the app and version of their own group's members; the guest's version is its app's, never the extension's, even after
// a request that says none (a stream, asked by its address alone).
await part('hôte renommé', async () => {
  // A host renamed in Jellyfin, signed in again since: their group carries the new name, their guest still finds it (B8-2).
  const [before, after, pw, device] = ['Hôte Alex', 'Hôte Alexandre', 'hote-alex-check', 'check-renamed-guest'];
  await call('GET', 'Mira/party', { token: host });
  const made = (await call('POST', 'Users/New', { token: host, body: { Name: before, Password: pw } })).json;
  try {
    const first = await signIn(before, pw, 'check-renamed-1');
    const code = (await call('GET', 'Mira/party', { token: first, device: 'check-renamed-1' })).json?.code ?? '';
    const opened = (await call('POST', 'Mira/guest/open', { device, body: { party: code, device, name: 'iPhone', guest: 'Zoé' } })).json ?? {};
    const asGuest = (method, path, body) => call(method, `Mira/guest/${path}`, { token: opened.token, device, body, headers: FUNNEL });
    const renamed = (await call('POST', `Users?userId=${made?.Id}`, { token: host, body: { ...made, Name: after } })).status;
    const again = await signIn(after, pw, 'check-renamed-2');
    await call('POST', 'SyncPlay/New', { token: again, device: 'check-renamed-2', body: { GroupName: `Groupe de ${after}` } });
    const listed = await asGuest('GET', 'SyncPlay/List'), group = (Array.isArray(listed.json) ? listed.json : []).find((g) => g.GroupName === `Groupe de ${after}`);
    const joined = group ? (await asGuest('POST', 'SyncPlay/Join', { GroupId: group.GroupId })).status : 0;
    check('party : l’hôte renommé dans Jellyfin puis reconnecté, son invité déjà venu trouve encore sa séance et s’y joint',
      !!opened.token && opened.host === before && renamed === 204 && !!again && !!group && joined === 204, `invité ${opened.token ? 'entré' : 'refusé'} chez « ${opened.host} » ; renommé ${renamed} ; séances ${listed.status} ${listed.text.slice(0, 160)} ; rejointe ${joined}`);
    await call('POST', 'SyncPlay/Leave', { token: again, device: 'check-renamed-2' });
  } finally { if (made?.Id) await call('DELETE', `Users/${made.Id}`, { token: host }); }
});

await part('versions', async () => {
  const mira = (device, version, token) => ({ Authorization: `MediaBrowser Client="Mira", Device="check", DeviceId="${device}", Version="${version}"${token ? `, Token="${token}"` : ''}` });
  const [sam, lea] = ['check-friend-mira-01', 'check-guest-version-01'];
  const samToken = (await call('POST', 'Users/AuthenticateByName', { headers: mira(sam, '0.9.30'), body: { Username: friendName, Pw: friendPassword } })).json?.AccessToken;
  const asSam = (method, path, body) => call(method, path, { headers: mira(sam, '0.9.30', samToken), body });
  const code = (await call('GET', 'Mira/party', { token: host })).json?.code ?? '';
  const opened = (await call('POST', 'Mira/guest/open', { headers: { ...mira(lea, '0.9.21'), ...FUNNEL }, body: { party: code, device: lea, name: 'iPhone', guest: 'Noa' } })).json ?? {};
  const asLea = (method, path, body, headers = mira(lea, '0.9.21', opened.token)) => call(method, `Mira/guest/${path}`, { headers: { ...headers, ...FUNNEL }, body });
  const alone = await asSam('GET', 'Mira/group');
  await call('POST', 'SyncPlay/Leave', { token: host });
  await call('POST', 'SyncPlay/New', { token: host, body: { GroupName: `Groupe de ${me.Name}` } });
  const group = ((await asSam('GET', 'SyncPlay/List')).json ?? []).find((g) => g.GroupName === `Groupe de ${me.Name}`);
  await asSam('POST', 'SyncPlay/Join', { GroupId: group?.GroupId });
  await asLea('POST', 'SyncPlay/Join', { GroupId: group?.GroupId });
  const bare = (await call('GET', `Mira/guest/GetUtcTime?ApiKey=${opened.token}`, { headers: { Authorization: '', ...FUNNEL } })).status;
  await sleep(500);
  const said = (answer) => (answer.json?.apps ?? []).map((x) => `${x.name}: ${x.client} ${x.version}`).sort().join(', ');
  const [bySam, byLea, nobody, direct] = [await asSam('GET', 'Mira/group'), await asLea('GET', 'Mira/group'), await call('GET', 'Mira/group'), await call('GET', 'Mira/group', { headers: mira(lea, '0.9.21', opened.token) })];
  const expected = [`${me.Name}: Mira check 1`, `${friendName}: Mira 0.9.30`, 'Noa: Mira 0.9.21'].sort().join(', ');
  check('versions : chaque membre du groupe voit l’app et la version des autres, un invité par la passerelle aussi, avec sa vraie version',
    bySam.status === 200 && said(bySam) === expected && byLea.status === 200 && said(byLea) === expected && bare === 200
      && bySam.json.apps.every((x) => Object.keys(x).sort().join() === 'client,name,version'),
    `membre ${bySam.status} « ${said(bySam)} » ; invité ${byLea.status} « ${said(byLea)} » ; requête sans version ${bare}`);
  // Out of the group, with no session, or a guest outside the gateway: nothing.
  await asSam('POST', 'SyncPlay/Leave');
  await sleep(300);
  const [left, rest] = [await asSam('GET', 'Mira/group'), await asLea('GET', 'Mira/group')];
  check('versions : rien hors du groupe ni sans séance, et celui qui part n’est plus dit',
    alone.status === 200 && said(alone) === '' && left.status === 200 && said(left) === '' && !said(rest).includes(friendName) && said(rest).includes('Noa') && nobody.status === 401 && direct.status === 404,
    `avant ${alone.status} « ${said(alone)} » ; parti ${left.status} « ${said(left)} » ; les autres « ${said(rest)} » ; sans séance ${nobody.status} ; invité hors de la passerelle ${direct.status}`);
  const invite = ((await call('GET', 'Mira/invites', { token: host })).json?.invites ?? []).find((x) => x.name === 'Noa');
  if (invite) await call('DELETE', `Mira/invites/${invite.id}`, { token: host });
  await call('POST', 'SyncPlay/Leave', { token: host });
});

// « Télécharger sur le PC serveur »: Mira for Windows on the PC of Jellyfin is played by a fake agent visiting the
// relay as it does. The apps search (one search, three categories), ask for a result, pause and cancel it, send a
// magnet; another account is refused; errors come in the language asked.
await part('relais', async () => {
  const picked = 'c12fe1c06bba254a9dc9f519b335aa7c1367a88a', pasted = '0123456789abcdef0123456789abcdef01234567';
  const magnetOf = (hash, name) => `magnet:?xt=urn:btih:${hash}&dn=${encodeURIComponent(name)}`;
  const fake = { searches: [], requests: [], controls: [], downloads: [], seen: [], stop: false };
  const agent = await signIn(user, password, 'check-agent');
  const loop = (async () => {
    while (!fake.stop) {
      const report = { name: 'PC-CHECK', accepting: true, problem: null, downloads: fake.downloads, placed: [], searches: fake.searches.splice(0), requests: fake.requests.splice(0), controls: fake.controls.splice(0), replaces: true };
      const work = (await call('POST', 'Mira/torlink/agent', { token: agent, device: 'check-agent', body: report }).catch(() => null))?.json;
      for (const s of work?.searches ?? []) {
        fake.seen.push(`search ${s.category} ${s.query}`);
        const film = { id: picked, name: 'Mira Check 2026 1080p WEB-DL', size: Math.round(1.4 * 2 ** 30), seeders: 42, leechers: 3, source: 'check', magnet: magnetOf(picked, 'Mira Check 2026 1080p WEB-DL'), added: null };
        fake.searches.push({ id: s.id, state: 'done', results: s.category === 'movies' ? [film] : [], error: null });
      }
      for (const r of work?.requests ?? []) {
        fake.seen.push(`add ${r.name}`);
        fake.requests.push({ id: r.id, state: 'sent', error: null });
        fake.downloads.push({ id: /btih:([0-9a-f]{40})/i.exec(r.magnet)[1].toLowerCase(), name: r.name, status: 'downloading', progress: 37, speed: 2 ** 20, peers: 4, size: 2 ** 30, downloaded: 2 ** 29, eta: 380 });
      }
      for (const c of work?.controls ?? []) {
        fake.seen.push(`${c.action} ${c.target}`);
        if (c.action === 'delete') fake.downloads = fake.downloads.filter((d) => d.id !== c.target);
        else { const d = fake.downloads.find((x) => x.id === c.target); if (d) d.status = c.action === 'pause' ? 'paused' : 'downloading'; }
        fake.controls.push({ id: c.id, state: 'done', error: null });
      }
      await sleep(300);
    }
  })();
  const until = async (test, seconds = 15) => { for (const limit = Date.now() + seconds * 1000; Date.now() < limit; await sleep(300)) { const value = await test(); if (value) return value; } return null; };
  try {
    const ready = await until(async () => (await call('GET', 'Mira/torlink', { token: host })).json?.agent);
    const asked = await call('POST', 'Mira/torlink/search', { token: host, body: { query: '  --mira   check ', category: 'all' } });
    const search = await until(async () => { const s = (await call('GET', `Mira/torlink/search/${asked.json?.id}`, { token: host })).json; return s?.state === 'done' ? s : null; });
    const hit = search?.results?.find((x) => x.id === picked);
    check('relais : la recherche faite par le PC serveur, dans les films, les séries et les animes à la fois',
      ready?.name === 'PC-CHECK' && ['movies', 'tv', 'anime'].every((kind) => fake.seen.includes(`search ${kind} mira check`)) && hit?.category === 'movies' && hit.seeders === 42 && !('magnet' in hit),
      `agent ${ready?.name ?? 'absent'} ; ${fake.seen.filter((x) => x.startsWith('search')).join(', ')} ; ${hit ? `${hit.name} (${hit.category})` : 'rien trouvé'}`);

    const requested = await call('POST', 'Mira/torlink/requests', { token: host, body: { search: asked.json?.id, result: picked, name: hit?.name, size: hit?.size } });
    const listed = await until(async () => ((await call('GET', 'Mira/torlink', { token: host })).json?.downloads ?? []).find((d) => d.id === picked));
    await call('POST', 'Mira/torlink/control', { token: host, body: { id: picked, action: 'pause' } });
    const paused = await until(async () => ((await call('GET', 'Mira/torlink', { token: host })).json?.downloads ?? []).find((d) => d.id === picked && d.status === 'paused'));
    await call('POST', 'Mira/torlink/control', { token: host, body: { id: picked, action: 'delete' } });
    const gone = await until(async () => !((await call('GET', 'Mira/torlink', { token: host })).json?.downloads ?? []).some((d) => d.id === picked));
    const badMagnet = await call('POST', 'Mira/torlink/requests', { token: host, body: { magnet: 'https://example.test/film' } });
    const magnet = await call('POST', 'Mira/torlink/requests', { token: host, body: { magnet: magnetOf(pasted, 'Collé Check') } });
    const sent = await until(async () => ((await call('GET', 'Mira/torlink', { token: host })).json?.downloads ?? []).find((d) => d.id === pasted));
    check('relais : un résultat demandé, suivi, mis en pause, annulé ; un lien magnet refusé quand il n’en est pas un, puis envoyé',
      requested.status === 200 && listed?.progress === 37 && !!paused && !!gone && fake.seen.includes(`delete ${picked}`) && badMagnet.status === 400 && magnet.status === 200 && sent?.name === 'Collé Check',
      `demande ${requested.status} ; ${listed ? `${listed.progress} %` : 'pas listé'} ; ${paused ? 'en pause' : 'pas en pause'} ; ${gone ? 'annulé' : 'resté'} ; faux lien ${badMagnet.status} ; lien ${magnet.status} ${sent?.name ?? ''}`);

    const [english, french] = [await call('POST', 'Mira/torlink/search', { token: host, body: { query: ' ', category: 'all' }, headers: { 'Accept-Language': 'en-US,en;q=0.9' } }),
      await call('POST', 'Mira/torlink/search', { token: host, body: { query: ' ', category: 'all' }, headers: { 'Accept-Language': 'fr-FR,fr;q=0.9' } })];
    check('relais : erreurs dans la langue demandée', english.json?.error === 'Type what you’re looking for.' && french.json?.error === 'Écris ce que tu cherches.',
      `« ${english.json?.error ?? english.text.slice(0, 80)} » / « ${french.json?.error ?? french.text.slice(0, 80)} »`);
    const other = friend ? [await call('GET', 'Mira/torlink', { token: friend, device: 'check-friend' }), await call('POST', 'Mira/torlink/agent', { token: friend, device: 'check-friend', body: { name: 'X', accepting: true } })] : [];
    check('relais : refusé à un compte qui n’est pas administrateur, comme agent aussi', other.length === 2 && other.every((r) => r.status === 403), other.map((r) => r.status).join(', ') || 'pas d’autre compte');
    // « Can download »: that account let in by an administrator (TorLink, never as the agent), then out again.
    const friendId = friend ? String((await call('GET', 'Users/Me', { token: friend, device: 'check-friend' })).json?.Id).replace(/-/g, '') : null;
    const [refusedByFriend, allowed] = friendId ? [await call('PUT', `Mira/home/profiles/${friendId}/download`, { token: friend, device: 'check-friend', body: { download: true } }),
      await call('PUT', `Mira/home/profiles/${friendId}/download`, { token: host, body: { download: true } })] : [];
    const listedDownload = friendId ? (await call('GET', 'Mira/home/settings', { token: host })).json?.profiles?.find((p) => p.id === friendId)?.download : null;
    // « Manage subtitles » comes with it (what that profile loads in the player is kept on Jellyfin), and goes with it.
    const subtitles = async () => (await call('GET', `Users/${friendId}`, { token: host })).json?.Policy?.EnableSubtitleManagement;
    const subtitlesWith = friendId ? await subtitles() : null;
    const downloader = friendId ? [await call('GET', 'Mira/torlink', { token: friend, device: 'check-friend' }),
      await call('POST', 'Mira/torlink/agent', { token: friend, device: 'check-friend', body: { name: 'X', accepting: true } })] : [];
    if (friendId) await call('PUT', `Mira/home/profiles/${friendId}/download`, { token: host, body: { download: false } });
    const after = friendId ? await call('GET', 'Mira/torlink', { token: friend, device: 'check-friend' }) : null;
    const subtitlesAfter = friendId ? await subtitles() : null;
    check('relais : « Can download » laisse un compte non administrateur utiliser TorLink, jamais comme agent, avec ses sous-titres, et se retire',
      refusedByFriend?.status === 403 && allowed?.status === 204 && listedDownload === true && downloader[0]?.status === 200 && downloader[1]?.status === 403 && after?.status === 403 && subtitlesWith === true && subtitlesAfter === false,
      `par lui-même ${refusedByFriend?.status} ; par l’administrateur ${allowed?.status} ; réglages ${listedDownload} ; TorLink ${downloader[0]?.status}, agent ${downloader[1]?.status} ; retiré ${after?.status} ; sous-titres ${subtitlesWith} puis ${subtitlesAfter}`);
  } finally {
    fake.stop = true; await loop;
  }
});

// The iPhone app's conversions: Jellyfin's master playlist through the extension, its subtitle playlists there too.
await part('hls', async () => {
  const film = (await items('includeItemTypes=Movie&searchTerm=Lueur&fields=MediaSources'))[0];
  const source = film?.MediaSources?.[0];
  const subtitle = source?.MediaStreams?.find((s) => s.Type === 'Subtitle' && !s.IsExternal) ?? source?.MediaStreams?.find((s) => s.Type === 'Subtitle');
  const query = new URLSearchParams({ MediaSourceId: source?.Id ?? '', DeviceId: 'check-host', PlaySessionId: 'check', VideoCodec: 'h264', AudioCodec: 'aac', SegmentContainer: 'ts',
    SubtitleMethod: 'Hls', TranscodingMaxAudioChannels: '2', RequireAvc: 'false', ApiKey: host });
  const master = await call('GET', `Mira/hls/${film?.Id}/master.m3u8?${query}`, { token: host });
  const subtitles = /URI="([^"]*\/Mira\/hls\/[^"]*subtitles\.m3u8[^"]*)"/.exec(master.text)?.[1];
  const playlist = subtitles ? await call('GET', subtitles.replace(/^\//, '').replace(new RegExp(`^${root.replace(/^\//, '')}/?`), ''), { token: host }) : { status: 0, text: '' };
  check('HLS de l’app iPhone : la liste de Jellyfin par l’extension, ses sous-titres par l’extension aussi',
    master.status === 200 && master.text.startsWith('#EXTM3U') && /\/videos\/[0-9a-f]{32}\//i.test(master.text) && !!subtitles && playlist.status === 200 && playlist.text.startsWith('#EXTM3U'),
    `${subtitle ? `sous-titre ${subtitle.Index}` : 'aucun sous-titre'} ; liste ${master.status} ; sous-titres ${subtitles ? playlist.status : 'pas dans la liste'} ${master.status === 200 ? '' : master.text.slice(0, 120)}`);
});

// Automatic subtitles: the settings the apps show, changed and put back; refused to another account.
await part('sous-titres', async () => {
  const before = (await call('GET', 'Mira/subtitles', { token: host })).json?.settings;
  const changed = await call('PUT', 'Mira/subtitles/settings', { token: host, body: { languages: ['fre'] } });
  const now = (await call('GET', 'Mira/subtitles', { token: host })).json?.settings;
  const restored = await call('PUT', 'Mira/subtitles/settings', { token: host, body: { languages: before?.languages ?? [] } });
  const other = friend ? await call('GET', 'Mira/subtitles', { token: friend, device: 'check-friend' }) : { status: 0 };
  check('sous-titres automatiques : réglages lus, changés, remis ; refusés à un compte qui n’est pas administrateur',
    !!before && changed.status < 300 && now?.languages?.join() === 'fre' && restored.status < 300 && other.status === 403,
    `avant ${before?.languages?.join() || 'aucune langue'} ; après ${now?.languages?.join()} ; remis ${restored.status} ; autre compte ${other.status}`);
});

// « Delete this file? » of the player (Jellyfin's own route, no extension): two files of the same language kept on a title,
// one deleted by its number. What Mira counts on, on every version: administrators only, the file gone from the list as soon
// as Jellyfin answers, and every track after it exactly one number lower, the video's own included.
await part('sous-titres supprimés', async () => {
  const film = (await items('includeItemTypes=Movie&fields=MediaStreams')).find((x) => (x.MediaStreams ?? []).some((s) => s.IsExternal && s.Type === 'Subtitle') && (x.MediaStreams ?? []).some((s) => s.Type === 'Audio'));
  const streams = async () => (await call('GET', `Items/${film.Id}`, { token: host })).json?.MediaSources?.[0]?.MediaStreams ?? [];
  const added = (list) => list.filter((s) => s.IsExternal && /\.ita\b/.test(s.Path ?? ''));
  const keep = (text) => call('POST', `Videos/${film.Id}/Subtitles`, { token: host, body: { Language: 'ita', Format: 'srt', IsForced: false, IsHearingImpaired: false, Data: Buffer.from(`1\n00:00:01,000 --> 00:00:03,000\n${text}\n`).toString('base64') } });
  const sent = [];
  let before = [];
  for (const text of ['Prova', 'Seconda']) {
    sent.push((await keep(text)).status);
    for (let i = 0; i < 20 && added(before = await streams()).length < sent.length; i++) await sleep(1500);
  }
  const [first, second] = added(before);
  const refused = friend ? await call('DELETE', `Videos/${film.Id}/Subtitles/${first?.Index}`, { token: friend, device: 'check-friend' }) : { status: 403 };
  const deleted = await call('DELETE', `Videos/${film.Id}/Subtitles/${first?.Index}`, { token: host });
  const after = await streams();
  const name = (s) => `${s.Index} ${s.Type} ${s.IsExternal ? s.Path?.split('/').at(-1) : s.Codec}`;
  const expected = before.filter((s) => s !== first).map((s) => name({ ...s, Index: s.Index > first?.Index ? s.Index - 1 : s.Index }));
  // The media are read-only (web.yml): Jellyfin 10.x keeps a file sent to it in its own folder, Jellyfin 12 answers 500 and
  // keeps nothing. Deleting one there is then tried on a real computer only.
  const kept = sent.every((status) => status < 300);
  if (kept || sent.some((status) => status !== 500)) check('sous-titres supprimés : par un administrateur seulement, le fichier parti dès la réponse, les pistes d’après une place plus bas',
    !!first && !!second && refused.status === 403 && deleted.status === 204 && after.map(name).join() === expected.join(),
    `${film?.Name ?? 'aucun film avec un fichier à côté'} : envoyés ${sent.join()} ; autre compte ${refused.status} ; supprimé ${deleted.status} ; avant [${before.map(name).join(' | ')}] ; après [${after.map(name).join(' | ')}]`);
  const last = added(after)[0];
  if (last) await call('DELETE', `Videos/${film.Id}/Subtitles/${last.Index}`, { token: host });
  check('sous-titres supprimés : le second aussi, le titre comme avant', added(await streams()).length === 0);
  // « Jellyfin can’t delete this file »: one beside the video, in a folder Jellyfin may only read.
  const beside = (await streams()).find((s) => s.IsExternal && s.Type === 'Subtitle' && s.Path?.startsWith('/media/'));
  const stranger = friend ? await call('DELETE', `Videos/${film.Id}/Subtitles/${beside?.Index}`, { token: friend, device: 'check-friend' }) : { status: 403 };
  const stuck = await call('DELETE', `Videos/${film.Id}/Subtitles/${beside?.Index}`, { token: host });
  check('sous-titres supprimés : un fichier que Jellyfin peut seulement lire reste, et Jellyfin répond 500 (403 à un autre compte)',
    !!beside && stranger.status === 403 && stuck.status === 500 && (await streams()).some((s) => s.Path === beside.Path),
    `${beside?.Path ?? 'aucun fichier'} : autre compte ${stranger.status}, administrateur ${stuck.status}`);
});

// The texts Jellyfin keeps out of a video, under each track's number (SubtitleNumbers): a file added beside it moves
// every number, and Jellyfin gave another track's text, whoever added it and however (seen on 10.10, 10.11 and 12.4).
// Read before, with the file there, then without it: each track of the video the same text all along. The first change
// comes once Jellyfin has surely finished keeping them (they move), the second at once.
const words = async (id, index) => {
  const { status, text } = await call('GET', `Videos/${id}/${id}/Subtitles/${index}/0/Stream.vtt`, { token: host });
  return status === 200 ? text.replace(/<[^>]+>/g, '').split(/\r?\n/).filter((line) => line && !/^(WEBVTT|Region|NOTE|\d+$)|-->/.test(line)).join(' / ') : `HTTP ${status}`;
};
await part('sous-titres du fichier', async () => {
  if (!media) { console.log('(the texts of a video once a file comes beside it: no media folder, not tried)'); return; }
  const inside = process.env.MIRA_CHECK_MEDIA ?? '/media';
  const film = (await items('includeItemTypes=Movie&fields=MediaStreams,Path')).find((x) => x.Path?.startsWith(inside) && (x.MediaStreams ?? []).filter((s) => s.Type === 'Subtitle' && !s.IsExternal).length > 2);
  const file = film.Path.replace(inside, media).replace(/\.[^.]+$/, '.ita.srt');
  const streams = async () => (await call('GET', `Items/${film.Id}`, { token: host })).json?.MediaSources?.[0]?.MediaStreams ?? [];
  const beside = (list) => list.some((s) => /\.ita\.srt$/.test(s.Path ?? ''));
  const read = async () => {
    const texts = [];
    for (const s of (await streams()).filter((s) => s.Type === 'Subtitle' && !s.IsExternal)) texts.push({ index: s.Index, text: await words(film.Id, s.Index) });
    return texts;
  };
  const refresh = async (there) => {
    await call('POST', `Items/${film.Id}/Refresh?metadataRefreshMode=Default&imageRefreshMode=None`, { token: host });
    for (const limit = Date.now() + 20_000; Date.now() < limit && beside(await streams()) !== there; await sleep(200));
    await sleep(400);
  };
  const shown = (list) => list.map((t) => `${t.index} « ${t.text.slice(0, 40)} »`).join(' ');
  try {
    const before = await read();
    await sleep(11_000);
    fs.writeFileSync(file, '1\n00:00:01,000 --> 00:00:03,000\nProva\n');
    await refresh(true);
    const during = await read();
    fs.rmSync(file);
    await refresh(false);
    const after = await read();
    const same = (list) => list.map((t) => t.text).join('\n') === before.map((t) => t.text).join('\n');
    check('sous-titres du fichier : un fichier ajouté à côté du film, puis supprimé, chaque piste garde son propre texte',
      before.length > 2 && new Set(before.map((t) => t.text)).size === before.length && during[0].index === before[0].index + 1 && same(during) && after[0].index === before[0].index && same(after),
      `${film.Name} : avant ${shown(before)} ; ajouté ${shown(during)} ; supprimé ${shown(after)}`);
  } finally {
    if (fs.existsSync(file)) { fs.rmSync(file); await refresh(false); }
  }
});

// The same while Jellyfin still takes those texts out of the video, minutes for a large film: half a minute here, its ffmpeg
// slowed (tools/extension/slow-ffmpeg, put in Jellyfin's place by web.yml). A film of its own, whose texts were never read.
// The file just added is given at once; each track asked for before, between and after two files came is its own. And a film
// with an empty track, whose texts Jellyfin 10.11 and later never has all: read once more at most, not at each request.
await part('sous-titres du fichier, vidéo encore lue', async () => {
  if (!media || !process.env.MIRA_CHECK_SLOW) { console.log('(a file added while Jellyfin still reads the video: its ffmpeg not slowed here, not tried)'); return; }
  const slow = path.join(media, '.slow-subtitles'), folder = path.join(media, 'Films', 'Lent Test (2023)'), stem = path.join(folder, 'Lent Test (2023)');
  const emptied = path.join(media, 'Films', 'Vide Test (2023)');
  const films = () => items('includeItemTypes=Movie&fields=MediaStreams,Path');
  const tracks = async (id) => ((await call('GET', `Items/${id}`, { token: host })).json?.MediaSources?.[0]?.MediaStreams ?? []).filter((s) => s.Type === 'Subtitle');
  const model = (await films()).find((x) => x.Path?.startsWith(process.env.MIRA_CHECK_MEDIA ?? '/media') && (x.MediaStreams ?? []).filter((s) => s.Type === 'Subtitle' && !s.IsExternal).length > 2);
  const own = [];
  for (const s of (await tracks(model.Id)).filter((s) => !s.IsExternal)) own.push(await words(model.Id, s.Index));
  const scanned = async (there) => {
    await call('POST', 'Library/Refresh', { token: host });
    for (const limit = Date.now() + 90_000; Date.now() < limit; await sleep(1000)) {
      const all = await films(), added = [/Lent Test/, /Vide Test/].map((name) => all.find((x) => name.test(x.Path ?? '')));
      if (there ? added.every((x, i) => (x?.MediaStreams ?? []).filter((s) => s.Type === 'Subtitle').length === own.length + i) : !added.some(Boolean)) return added;
    }
    throw new Error(there ? 'the two films were not added to the library' : 'one of the two films is still in the library');
  };
  try {
    fs.writeFileSync(slow, '');
    fs.mkdirSync(folder, { recursive: true });
    fs.mkdirSync(emptied, { recursive: true });
    const video = model.Path.replace(process.env.MIRA_CHECK_MEDIA ?? '/media', media);
    fs.copyFileSync(video, `${stem}.mkv`);
    execFileSync('ffmpeg', ['-v', 'error', '-y', '-i', video, '-f', 'srt', '-i', '/dev/null', '-map', '0', '-map', '1', '-c', 'copy', path.join(emptied, 'Vide Test (2023).mkv')]);
    const [film, empty] = await scanned(true), start = Date.now(), asked = [];
    const add = async (language, line) => {
      fs.writeFileSync(`${stem}.${language}.srt`, `1\n00:00:01,000 --> 00:00:03,000\n${line}\n`);
      await call('POST', `Items/${film.Id}/Refresh?metadataRefreshMode=Default&imageRefreshMode=None`, { token: host });
      for (const limit = Date.now() + 20_000; Date.now() < limit; await sleep(200)) if ((await tracks(film.Id)).some((s) => s.Path?.endsWith(`.${language}.srt`))) return;
    };
    const ask = async (index, expected, when) => {
      const from = Date.now(), text = await words(film.Id, index);
      return { index, when, took: (Date.now() - from) / 1000, at: (Date.now() - start) / 1000, right: text === expected, text };
    };
    const all = async (when) => (await tracks(film.Id)).filter((s) => !s.IsExternal).map((s, i) => ask(s.Index, own[i], when));
    asked.push((await all('avant'))[0]);
    await sleep(5000);
    await add('ita', 'Prova');
    const added = ask((await tracks(film.Id)).find((s) => s.Path?.endsWith('.ita.srt')).Index, 'Prova', 'ajouté');
    asked.push(...await all('après un fichier'));
    await sleep(3000);
    await add('spa', 'Prueba');
    asked.push(...await all('après deux'));
    const file = await added, answers = await Promise.all(asked), first = Math.min(...answers.map((a) => a.at));
    const shown = (a) => `${a.index} ${a.when}, ${a.took.toFixed(1)} s${a.right ? '' : ` « ${a.text.slice(0, 40)} »`}`;
    check('sous-titres du fichier, vidéo encore lue : le fichier ajouté est donné tout de suite, avant ceux de la vidéo', file.right && file.took < 5 && file.at < first, `${shown(file)} ; le premier de la vidéo à ${first.toFixed(1)} s`);
    check('sous-titres du fichier, vidéo encore lue : chaque piste garde son propre texte, demandée avant, entre et après deux ajouts',
      own.length > 2 && answers.length === 1 + 2 * own.length && answers.every((a) => a.right), answers.map(shown).join(' ; '));
    fs.rmSync(slow);
    const again = [];
    for (let i = 1; i <= 4; i++) {
      const from = Date.now(), text = await words(empty.Id, (await tracks(empty.Id))[0].Index);
      again.push({ took: (Date.now() - from) / 1000, right: text === own[0] });
    }
    check('sous-titres du fichier, une piste vide dans la vidéo : les autres sont données tout de suite, demande après demande',
      again.every((a) => a.right) && again.slice(2).every((a) => a.took < 2), again.map((a) => `${a.took.toFixed(1)} s${a.right ? '' : ' (autre texte)'}`).join(', '));
  } finally {
    fs.rmSync(slow, { force: true });
    fs.rmSync(folder, { recursive: true, force: true });
    fs.rmSync(emptied, { recursive: true, force: true });
    await scanned(false);
  }
});

// A subtitle file added to the film two people watch, then deleted (SubtitleNews): each one's device told by its socket in a
// few seconds (Jellyfin's own message comes half a minute later), the new list readable at once; a device with that film
// not on screen told nothing. The file is copied into the folder, as by anyone: Jellyfin may only read it here (web.yml).
await part('sous-titres pendant la lecture', async () => {
  if (!media || !friend) { console.log('(subtitles while a film plays: no media folder or no other account, not tried)'); return; }
  const film = (await items('includeItemTypes=Movie&fields=MediaStreams,Path')).find((x) => x.Path?.startsWith(process.env.MIRA_CHECK_MEDIA ?? '/media') && (x.MediaStreams ?? []).some((s) => s.Type === 'Audio'));
  const file = film.Path.replace(process.env.MIRA_CHECK_MEDIA ?? '/media', media).replace(/\.[^.]+$/, '.ita.srt');
  const devices = [{ device: 'check-watch-host', user, password }, { device: 'check-watch-friend', user: friendName, password: friendPassword }, { device: 'check-watch-none', user: friendName, password: friendPassword }];
  const added = (item) => (item?.MediaSources?.[0]?.MediaStreams ?? []).some((s) => s.IsExternal && /\.ita\.srt$/.test(s.Path ?? ''));
  // The answer of each device once told: how long after, and whether the list then has the file.
  const told = async (change) => {
    for (const d of devices) d.told = null;
    const start = performance.now();
    change();
    await call('POST', `Items/${film.Id}/Refresh?metadataRefreshMode=Default&imageRefreshMode=None`, { token: host });
    for (const limit = Date.now() + 15_000; Date.now() < limit && !devices.slice(0, 2).every((d) => d.told); await sleep(100));
    await sleep(500);
    return devices.map((d) => d.told && { after: (d.told.at - start) / 1000, listed: d.told.listed });
  };
  const shown = (answers) => answers.map((a, i) => `${devices[i].device} ${a ? `${a.after.toFixed(1)} s, ${a.listed ? 'listé' : 'pas listé'}` : 'rien'}`).join(' ; ');
  try {
    for (const d of devices) {
      d.token = await signIn(d.user, d.password, d.device);
      d.socket = new WebSocket(`${base.replace(/^http/, 'ws')}/socket?deviceId=${d.device}&ApiKey=${d.token}&api_key=${d.token}`, { headers: { Authorization: authorization(d.device, d.token) } });
      d.socket.onmessage = async ({ data }) => {
        const message = JSON.parse(data), at = performance.now();
        if (message.MessageType !== 'LibraryChanged' || d.told || !(message.Data?.ItemsUpdated ?? []).some((id) => id.replace(/-/g, '') === film.Id)) return;
        d.told = { at, listed: null };
        d.told.listed = added((await call('GET', `Items/${film.Id}`, { token: d.token, device: d.device })).json);
      };
      await new Promise((resolve, reject) => { d.socket.onopen = resolve; d.socket.onerror = () => reject(new Error(`socket refused to ${d.device}`)); });
      if (d.device !== 'check-watch-none') await call('POST', 'Sessions/Playing', { token: d.token, device: d.device, body: { ItemId: film.Id, MediaSourceId: film.Id, PositionTicks: 0, CanSeek: true } });
    }
    const came = await told(() => fs.writeFileSync(file, '1\n00:00:01,000 --> 00:00:03,000\nProva\n'));
    const went = await told(() => fs.rmSync(file));
    check('sous-titres pendant la lecture : un fichier ajouté, dit en quelques secondes aux appareils qui regardent ce film, à eux seuls, et déjà dans la liste',
      came.slice(0, 2).every((a) => a && a.after < 10 && a.listed) && !came[2], `${film.Name} : ${shown(came)}`);
    check('sous-titres pendant la lecture : supprimé, dit de même', went.slice(0, 2).every((a) => a && a.after < 10 && a.listed === false) && !went[2], shown(went));
  } finally {
    fs.rmSync(file, { force: true });
    for (const d of devices) {
      d.socket?.close();
      if (d.token && d.device !== 'check-watch-none') await call('POST', 'Sessions/Playing/Stopped', { token: d.token, device: d.device, body: { ItemId: film.Id, MediaSourceId: film.Id, PositionTicks: 0 } });
      if (d.token) await call('POST', 'Sessions/Logout', { token: d.token, device: d.device });
    }
    await call('POST', `Items/${film.Id}/Refresh?metadataRefreshMode=Default&imageRefreshMode=None`, { token: host });
  }
});

// « Sync automatically » of the player: any account that sees the title; its lines aligned on a stretch of the video
// (the test media have no speech: an answer, never a change of a file's own track), nothing for a title it can't see.
await part('synchro des sous-titres', async () => {
  const film = (await items('includeItemTypes=Movie,Episode&fields=MediaStreams,MediaSources')).find((x) => (x.MediaStreams ?? []).some((s) => s.Type === 'Subtitle' && !s.IsExternal && /subrip|srt|ass/i.test(s.Codec ?? '')));
  const track = film?.MediaStreams.find((s) => s.Type === 'Subtitle' && !s.IsExternal && /subrip|srt|ass/i.test(s.Codec ?? ''));
  const text = film ? (await call('GET', `Videos/${film.Id}/${film.MediaSources[0].Id}/Subtitles/${track.Index}/0/Stream.srt`, { token: host })).text : '';
  const body = { itemId: film?.Id, at: 5, subtitles: text, stream: track?.Index };
  const [mine, friends, nobody, missing, empty] = [await call('POST', 'Mira/subtitles/sync', { token: host, body }), friend ? await call('POST', 'Mira/subtitles/sync', { token: friend, device: 'check-friend', body }) : { status: 0 },
    await call('POST', 'Mira/subtitles/sync', { body }), await call('POST', 'Mira/subtitles/sync', { token: host, body: { ...body, itemId: '0123456789abcdef0123456789abcdef' } }),
    await call('POST', 'Mira/subtitles/sync', { token: host, body: { ...body, subtitles: '' } })];
  check('synchro des sous-titres : une réponse pour qui voit le titre, rien sans session, ni pour un titre inconnu',
    !!film && mine.status === 200 && typeof mine.json?.confident === 'boolean' && mine.json?.changes === false && friends.status === 200 && nobody.status === 401 && missing.status === 404 && empty.status === 400,
    `${film?.Name ?? 'aucun titre avec une piste texte'} : ${mine.status} ${mine.text.slice(0, 120)} ; ami ${friends.status} ; sans session ${nobody.status} ; inconnu ${missing.status} ; vide ${empty.status}`);
  // « Sync the season »: kept for every player by an account that may manage subtitles (that friend may not since
  // « Can download » was taken back), for a track Jellyfin lists; what was kept read back by any signed-in account.
  const keeping = film ? [await call('POST', 'Mira/subtitles/sync', { token: host, body: { ...body, keep: true } }),
    friend ? await call('POST', 'Mira/subtitles/sync', { token: friend, device: 'check-friend', body: { ...body, keep: true } }) : { status: 403 },
    await call('POST', 'Mira/subtitles/sync', { token: host, body: { ...body, stream: 999, keep: true } }),
    await call('GET', `Mira/subtitles/sync/kept?ids=${film.Id},nothing`, { token: friend ?? host, device: 'check-friend' }),
    await call('GET', `Mira/subtitles/sync/kept?ids=${film.Id}`, {})] : [];
  check('synchro de la saison : gardée par qui gère les sous-titres, refusée à un autre compte, relue par tout compte connecté',
    keeping.length === 5 && keeping[0].status === 200 && typeof keeping[0].json?.stored === 'boolean' && keeping[1].status === 403 && keeping[2].status === 400
      && keeping[3].status === 200 && keeping[3].json && typeof keeping[3].json === 'object' && !Array.isArray(keeping[3].json) && keeping[4].status === 401,
    keeping.map((r) => `${r.status} ${r.text?.slice(0, 80) ?? ''}`).join(' ; ') || 'aucun titre avec une piste texte');
  // A « .fr.srt » beside the video: Jellyfin numbers it before the file's own streams, ffmpeg does not (0.9.20 on the
  // Dell: « couldn't read this video's sound »). Its track or sound must still be read.
  const beside = (await items('includeItemTypes=Movie,Episode&fields=MediaStreams')).find((x) => (x.MediaStreams ?? []).some((s) => s.IsExternal) && (x.MediaStreams ?? []).some((s) => s.Type === 'Audio'));
  // Read ahead: the playback started (as the apps report it), the stretch is read in the background after the player's
  // own start (MIRA_CHECK_TICK_SECONDS: 10 s here, 20 s otherwise), and the press answers from it.
  const playing = { ItemId: beside?.Id, PositionTicks: 0, PlayMethod: 'DirectPlay', CanSeek: true };
  if (beside) { await call('POST', 'Sessions/Playing', { token: host, body: playing }); await sleep(25000); }
  const clock = Date.now();
  const heard = beside ? await call('POST', 'Mira/subtitles/sync', { token: host, body: { itemId: beside.Id, at: 5, subtitles: '1\n00:00:01,000 --> 00:00:03,000\nHello\n\n2\n00:00:05,000 --> 00:00:07,000\nAgain\n' } }) : { status: 0, text: '' };
  const took = Date.now() - clock;
  if (beside) await call('POST', 'Sessions/Playing/Stopped', { token: host, body: playing });
  check('synchro des sous-titres : une vidéo avec un fichier de sous-titres à côté est lue (piste ou son)',
    heard.status === 200 && !!heard.json?.kind && heard.json?.reason !== 'no-reference', `${beside?.Name ?? 'aucun titre avec un fichier à côté'} : ${heard.status} ${heard.text.slice(0, 120)}`);
  check('synchro des sous-titres : le passage lu en fond au début de la lecture sert la demande',
    heard.json?.kept === true, `${beside?.Name ?? 'aucun titre avec un fichier à côté'} : kept ${heard.json?.kept}, ${took} ms`);
});

// « Identifier… »: the posters of the proposals through the extension, from a closed list of hosts only.
await part('identifier', async () => {
  const [elsewhere, local, other] = [await call('GET', `Mira/identify/image?url=${encodeURIComponent('https://example.com/poster.jpg')}`, { token: host }),
    await call('GET', `Mira/identify/image?url=${encodeURIComponent(`${base}/System/Info/Public`)}`, { token: host }),
    friend ? await call('GET', `Mira/identify/image?url=${encodeURIComponent('https://image.tmdb.org/t/p/w500/x.jpg')}`, { token: friend, device: 'check-friend' }) : { status: 0 }];
  check('identifier : affiches seulement des hôtes permis, et pour un administrateur',
    elsewhere.status === 400 && local.status === 400 && other.status === 403, `autre site ${elsewhere.status}, ce serveur ${local.status}, autre compte ${other.status}`);
});

// « Discover »: TMDB through the extension only, a closed list of addresses, Mira's key added by the server and never
// given out; for any signed-in account (a friend too), none without one. Asks the real TMDB: Mira's key is checked here.
await part('découvrir', async () => {
  const [state, anonymous, outside, keyed] = [await call('GET', 'Mira/discover', { token: friend ?? host, device: 'check-friend' }),
    await call('GET', 'Mira/discover/api?path=%2F3%2Fmovie%2F129', { token: null }),
    await call('GET', `Mira/discover/api?path=${encodeURIComponent('/3/account')}`, { token: host }),
    await call('GET', 'Mira/discover/api?path=%2F3%2Fdiscover%2Fmovie&include_adult=true', { token: host })];
  check('découvrir : présent, pour un compte connecté seulement, liste fermée',
    state.status === 200 && state.json?.version === 1 && anonymous.status === 401 && outside.status === 400 && keyed.status === 400,
    `état ${state.status}, sans compte ${anonymous.status}, autre adresse ${outside.status}, paramètre refusé ${keyed.status}`);
  const film = await call('GET', 'Mira/discover/api?path=%2F3%2Fmovie%2F129&language=en-US&append_to_response=videos%2Crelease_dates', { token: host });
  const poster = film.json?.poster_path;
  const image = poster ? await fetch(`${base}/Mira/discover/image?path=${encodeURIComponent(`/t/p/w185${poster}`)}`, { headers: { Authorization: authorization('check-host', host) } }) : null;
  check('découvrir : TMDB répond avec la clé de Mira (Spirited Away) et son affiche passe par le serveur',
    film.status === 200 && film.json?.title === 'Spirited Away' && !film.text.includes('api_key') && image?.status === 200 && /^image\//.test(image.headers.get('content-type') ?? ''),
    `film ${film.status} ${film.json?.title ?? film.text.slice(0, 80)}, affiche ${image?.status ?? 'aucune'}`);
  // « La une » (2026-12-10): series, recommendations after a title, this week's trends, a mood, anime; never a person's page.
  const [show, after, trends, mood, anime, person] = [
    await call('GET', 'Mira/discover/api?path=%2F3%2Ftv%2F209867&language=en-US&append_to_response=videos%2Ccontent_ratings', { token: host }),
    await call('GET', 'Mira/discover/api?path=%2F3%2Fmovie%2F129%2Frecommendations&language=en-US', { token: host }),
    await call('GET', 'Mira/discover/api?path=%2F3%2Ftrending%2Fall%2Fweek&language=en-US', { token: host }),
    await call('GET', 'Mira/discover/api?path=%2F3%2Fdiscover%2Fmovie&with_runtime.gte=60&with_runtime.lte=100&vote_count.gte=1500&language=en-US', { token: host }),
    await call('GET', 'Mira/discover/api?path=%2F3%2Fdiscover%2Ftv&with_genres=16&with_original_language=ja&vote_count.gte=200&language=en-US', { token: host }),
    await call('GET', 'Mira/discover/api?path=%2F3%2Ftrending%2Fperson%2Fweek', { token: host })];
  check('découvrir : une série (Frieren), les recommandations d’un film, les tendances, une ambiance, l’anime ; jamais une personne',
    show.status === 200 && show.json?.name?.startsWith('Frieren') && after.status === 200 && after.json?.results?.length > 0 && trends.status === 200 && trends.json?.results?.length > 0
      && mood.status === 200 && mood.json?.results?.length > 0 && anime.status === 200 && anime.json?.results?.length > 0 && person.status === 400,
    `série ${show.status} ${show.json?.name ?? ''}, recommandations ${after.status}, tendances ${trends.status}, ambiance ${mood.status}, anime ${anime.status}, personne ${person.status}`);
});

// « Actualiser les métadonnées » of the apps: through the extension, which never reads all of a title's extras again at
// once (TitleRefresh); for an administrator. Queued: the answer comes at once.
await part('actualiser', async () => {
  const series = (await items('includeItemTypes=Series&searchTerm=Courte Web'))[0];
  // An id no item has, drawn each time: a fixed one can be a real item (00…01 is a placeholder row of Jellyfin 10.11).
  const [asked, unknown, other] = [await call('POST', `Mira/refresh/${series?.Id}?images=false`, { token: host }),
    await call('POST', `Mira/refresh/${crypto.randomBytes(16).toString('hex')}`, { token: host }),
    friend ? await call('POST', `Mira/refresh/${series?.Id}`, { token: friend, device: 'check-friend' }) : { status: 0 }];
  check('actualiser : un titre relu par l’extension, pour un administrateur seulement', !!series && asked.status === 204 && unknown.status === 404 && other.status === 403,
    `demande ${asked.status}, inconnu ${unknown.status}, autre compte ${other.status}`);
});

// The loops the extension runs by itself on a server, which no request of the apps reaches: a failure there shows only
// in Jellyfin's log, hours later (TvdbOrders on 12.4, subtitles on read-only media). Started every few seconds here
// (MIRA_CHECK_TICK_SECONDS, web.yml).
const until = async (test, seconds) => { for (const limit = Date.now() + seconds * 1000; Date.now() < limit; await sleep(1000)) { const value = await test(); if (value) return value; } return null; };

// A bonus video without its still (renamed, moved, met while Jellyfin was busy): Jellyfin's scan never draws it again,
// the extension does after each scan (ExtraStills), one at a time.
await part('image des bonus', async () => {
  const series = (await items('includeItemTypes=Series&searchTerm=Courte Web'))[0];
  const extras = async () => (await call('GET', `Items/${series?.Id}/SpecialFeatures?userId=${me.Id}`, { token: host })).json ?? [];
  const extra = (await extras())[0];
  const removed = extra ? (await call('DELETE', `Items/${extra.Id}/Images/Primary`, { token: host })).status : 0;
  const gone = !(await extras()).find((x) => x.Id === extra?.Id)?.ImageTags?.Primary;
  await call('POST', 'Library/Refresh', { token: host });
  const back = await until(async () => (await extras()).find((x) => x.Id === extra?.Id)?.ImageTags?.Primary, 120);
  const picture = back ? await fetch(`${base}/Items/${extra.Id}/Images/Primary?tag=${back}`) : null;
  check('image des bonus : un bonus sans image en retrouve une après le scan', !!extra && removed === 204 && gone && !!back && picture?.ok && /image\//.test(picture.headers.get('content-type') ?? ''),
    `bonus ${extra?.Name ?? 'absent'}, retirée ${removed}, puis ${back ? 'revenue' : 'toujours absente'}`);
});

// « Sous-titres automatiques » for the whole library, in a language no test title has (German), from the fake
// OpenSubtitles: each title searched, its subtitle downloaded, written by Jellyfin where the library keeps them and
// listed with the title. Nothing reaches the real service.
await part('sous-titres automatiques', async () => {
  const fake = fakeOpenSubtitles(8767);
  await fake.start();
  const before = (await call('GET', 'Mira/subtitles', { token: host })).json?.settings;
  try {
    const set = await call('PUT', 'Mira/subtitles/settings', { token: host, body: { enabled: true, languages: ['ger'], openSubtitles: { username: 'mira-check', password: 'mira-check' } } });
    const tested = (await call('POST', 'Mira/subtitles/test', { token: host })).json?.sources ?? [];
    const opensubtitles = tested.find((x) => x.source === 'OpenSubtitles');
    check('sous-titres automatiques : la source essayée depuis les Réglages (la fausse OpenSubtitles)', set.status < 300 && opensubtitles?.ok === true && opensubtitles.found >= 1,
      `réglages ${set.status} ; ${JSON.stringify(tested).slice(0, 200)}`);
    const queued = (await call('POST', 'Mira/subtitles/library', { token: host })).json;
    const titles = await items('includeItemTypes=Movie,Episode&isMissing=false');
    // Every title tried once: an entry of the journal for each. The media are read-only (web.yml): Jellyfin 10.x writes
    // subtitles in its own folder and keeps them; 12.x only beside the video, refused, which the extension must say
    // title by title in its journal, without spending another download on it, never throw (night audit E1). Titles of
    // the backlog are asked for once only: none waits after.
    const journalOf = async () => (await call('GET', 'Mira/subtitles', { token: host })).json?.journal ?? [];
    const failures = async () => { const count = new Map(); for (const x of await journalOf()) if (x.kind === 'failed') count.set(x.itemId, (count.get(x.itemId) ?? 0) + 1); return [...count.values()]; };
    // Asked for again as soon as a few have failed (each waits two minutes first): what the last check of this part looks at.
    if (!olderJellyfin && await until(async () => (await failures()).length >= 3, 180)) await call('POST', 'Mira/subtitles/library', { token: host });
    const done = await until(async () => new Set((await journalOf()).map((x) => x.itemId)).size >= titles.length, 240);
    const journal = await journalOf();
    const waiting = (await call('GET', 'Mira/subtitles', { token: host })).json?.waiting;
    const kinds = journal.reduce((count, entry) => ({ ...count, [entry.kind]: (count[entry.kind] ?? 0) + 1 }), {});
    const odd = journal.find((x) => x.kind !== (olderJellyfin ? 'kept' : 'failed'));
    const listed = olderJellyfin ? await until(async () => {
      const read = await items('includeItemTypes=Movie,Episode&isMissing=false&fields=MediaStreams');
      const german = read.filter((x) => (x.MediaStreams ?? []).some((m) => m.Type === 'Subtitle' && /^(ger|deu|de)$/i.test(m.Language ?? '')));
      return german.length >= titles.length ? german : null;
    }, 60) : null;
    const summary = `${queued?.added} en attente pour ${titles.length} titres ; ${done ? 'tous essayés' : 'pas tous essayés en 4 min'} ; journal ${JSON.stringify(kinds)} ; encore en attente ${waiting}`
      + (odd ? ` ; ex. ${JSON.stringify(odd).slice(0, 240)}` : '');
    if (olderJellyfin) {
      check('sous-titres automatiques : chaque film et épisode de la bibliothèque trouve, garde et liste son sous-titre (Jellyfin 10, dans son dossier à lui)',
        queued?.added >= titles.length && !!done && (kinds.kept ?? 0) >= titles.length && !odd && !!listed, `${summary} ; ${listed?.length ?? 'pas tous'} listés avec leur sous-titre`);
    } else {
      check('sous-titres automatiques : médias en lecture seule, chaque titre dit « pas écrit » dans le journal, un seul téléchargement, sans exception (Jellyfin 12)',
        queued?.added >= titles.length && !!done && (kinds.failed ?? 0) >= titles.length && !odd && fake.seen.downloads.length <= titles.length, summary);
    }
    check('sous-titres automatiques : rien vers le vrai OpenSubtitles, la clé des Réglages et le nom de Mira envoyés',
      fake.seen.searches.length >= titles.length && fake.seen.files.length >= titles.length && [...fake.seen.keys].every((key) => key === KEY) && fake.seen.keys.size === 1
        && [...fake.seen.agents].every((agent) => /^Mira/.test(agent)) && fake.seen.other.length === 0,
      `${fake.seen.searches.length} recherches, ${fake.seen.downloads.length} téléchargements, ${fake.seen.files.length} fichiers ; clés ${[...fake.seen.keys].join(', ')} ; ${[...fake.seen.agents].join(', ')}${fake.seen.other.length ? ` ; autre : ${fake.seen.other.join(', ')}` : ''}`);
    // Its real sign-in is limited (30 an hour): once for the whole library, not once for each subtitle (analysis E-2).
    check('sous-titres automatiques : le compte OpenSubtitles connecté une seule fois pour toute la bibliothèque',
      fake.seen.downloads.length > 1 && fake.seen.logins.length === 1 && fake.seen.tokens.size === 1 && fake.seen.tokens.has('Bearer mira-check-token-1'),
      `${fake.seen.logins.length} connexions pour ${fake.seen.downloads.length} téléchargements ; jetons ${[...fake.seen.tokens].join(', ')}`);
    // A subtitle Jellyfin could not write is not there: the title is searched again when it is asked for again, not let go
    // as one that has its subtitles (B8-7).
    if (!olderJellyfin) {
      const twice = async () => (await failures()).filter((x) => x > 1).length;
      const again = await until(async () => await twice() >= 3, 180);
      check('sous-titres automatiques : un sous-titre pas écrit est cherché de nouveau quand on le redemande', !!again, `${await twice()} titres essayés deux fois`);
    }
  } finally {
    await call('PUT', 'Mira/subtitles/settings', { token: host, body: { enabled: before?.enabled ?? false, languages: before?.languages ?? [], openSubtitles: { username: '', password: '' } } });
    await fake.stop();
  }
});

// « Anime lists » against a stand-in AniList and MyAnimeList (tools/extension/fake-anime-lists.mjs, where web.yml points the
// extension): signing in, what an account finishes ticked on both, « My list », a season linked by hand, undo, signing out.
await part('listes d’anime', async () => {
  const fake = await fakeAnimeLists(8768);
  const lists = (method, path, body, token = host) => call(method, `Mira/lists${path ? '/' + path : ''}`, { token, body });
  const state = async () => (await lists('GET', '')).json;
  // The series and the film take the ids the stand-in's table knows, then their own again.
  const full = async (id) => (await call('GET', `Items/${id}?userId=${me.Id}`, { token: host })).json;
  const named = async (id, ids) => {
    // Without « Trickplay »: Jellyfin 10.11 and later answer 500 to an item sent back with its own.
    const { Trickplay, ...item } = await full(id), sent = await call('POST', `Items/${id}`, { token: host, body: { ...item, ProviderIds: ids } });
    if (sent.status >= 300) throw new Error(`ids of ${item.Name} not taken: ${sent.status}`);
    return item.ProviderIds;
  };
  const series = (await items('includeItemTypes=Series')).find((x) => x.Name === 'Deux Temps'), film = (await items('includeItemTypes=Movie')).find((x) => x.Name.startsWith('Aube Test'));
  const other = (await items('includeItemTypes=Series')).find((x) => x.Name === 'Courte Web');
  const episodes = (await items(`parentId=${series.Id}&includeItemTypes=Episode&isMissing=false&sortBy=ParentIndexNumber,IndexNumber`)), played = (id, on = true) => call(on ? 'POST' : 'DELETE', `UserPlayedItems/${id}?userId=${me.Id}`, { token: host });
  const seriesIds = await named(series.Id, { Tmdb: '990001' }), filmIds = await named(film.Id, { Tmdb: '990004' });
  try {
    const none = await state();
    check('listes d’anime : rien de connecté, les deux sites proposés, personne d’anonyme', none?.sites?.length === 2 && none.sites.every((x) => x.offered && !x.connected) && (await lists('GET', '', undefined, null)).status === 401, JSON.stringify(none).slice(0, 200));
    check('listes d’anime : rien demandé à personne tant qu’aucune liste n’est connectée', fake.state.tables === 0 && fake.state.queries.length === 0, `${fake.state.tables} tables`);
    fake.state.anilist.set(105, { status: 'PLANNING', score: 0, progress: 0, updatedAt: 1766300000 }).set(107, { status: 'COMPLETED', score: 80, progress: 13, updatedAt: 1766200000 });
    fake.state.mal.set(1101, { status: 'plan_to_watch', score: 0, num_episodes_watched: 0 });
    const uninvited = await lists('POST', 'anilist/finish', { token: 'someone-else' });
    const start = (await lists('POST', 'anilist/start')).json?.address ?? '', connected = await lists('POST', 'anilist/finish', { token: TOKEN, seconds: 31536000 });
    const mal = (await lists('POST', 'mal/start')).json?.address ?? '', wrong = await lists('POST', 'mal/finish', { code: CODE, state: 'wrong' });
    const again = new URL((await lists('POST', 'mal/start')).json?.address ?? 'x:'), both = await lists('POST', 'mal/finish', { code: CODE, state: again.searchParams.get('state') });
    check('listes d’anime : connexion aux deux, une connexion non demandée ou d’un autre refusée', uninvited.status === 409 && wrong.status === 409 && start.startsWith('https://anilist.co/api/v2/oauth/authorize?') && connected.status === 200
      && mal.startsWith('https://myanimelist.net/v1/oauth2/authorize?') && again.searchParams.get('code_challenge')?.length >= 43 && both.json?.sites?.every((x) => x.connected && x.name === 'Alex' && !x.problem?.match(/Down|SignIn|Refused/)),
      `${uninvited.status} ${wrong.status} ${connected.status} ${both.status} ${(both.text ?? '').slice(0, 300)}`);
    check('listes d’anime : aucune clé dans une réponse', !/mira-check-(anilist|mal)-/.test(both.text ?? '') && !/mira-check-(anilist|mal)-/.test(connected.text ?? ''));

    await until(() => fake.state.tables > 0, 15);
    await played(episodes[0].Id);
    const ticked = await until(() => fake.state.anilist.get(101)?.progress === 1 && fake.state.mal.get(1101)?.num_episodes_watched === 1, 60);
    check('listes d’anime : un épisode vu dans Jellyfin coché sur les deux', !!ticked && fake.state.anilist.get(101)?.status === 'CURRENT' && fake.state.mal.get(1101)?.status === 'watching', `table ${fake.state.tables} ; ${JSON.stringify([...fake.state.anilist])} ${JSON.stringify([...fake.state.mal])}`);

    const page = (await lists('GET', 'page')).json;
    const ready = page?.ready?.[0];
    check('listes d’anime : « My list » : prêt à voir au bon épisode, à récupérer avec son numéro TMDB, la suite, terminés',
      page?.site === 'anilist' && ready?.title?.name === 'Two Times' && ready.itemId === series.Id && ready.playId === episodes[1].Id && ready.season === 1 && ready.episode === 2
        && page.toGet?.length === 1 && page.toGet[0].tmdb === 990005 && page.toGet[0].tmdbShow === true && page.next?.some((x) => x.title.id === 102 && x.itemId === series.Id) && page.finished?.[0]?.title?.id === 107,
      JSON.stringify(page).slice(0, 900));
    const line = (await lists('GET', `title/${series.Id}?season=1&episode=2`)).json, movie = (await lists('GET', `title/${film.Id}`)).json, plain = (await lists('GET', `title/${other.Id}?season=1`)).json;
    check('listes d’anime : la ligne d’une fiche sur les deux sites, rien sur une série qui n’est pas un anime', line?.state === 'linked' && line.sites?.length === 2 && line.sites[0].entry?.progress === 1 && line.ticked === 1 && movie?.state === 'linked' && !movie.sites[0].entry && plain?.state === 'none',
      `${JSON.stringify(line).slice(0, 300)} ; ${JSON.stringify(movie).slice(0, 160)} ; ${JSON.stringify(plain)}`);

    const added = await lists('PUT', 'entry', { anilist: movie?.sites?.[0]?.title?.id, key: movie?.key, status: 'Planning' });
    const scored = await lists('PUT', 'entry', { anilist: 101, key: line?.key, score: 85 });
    check('listes d’anime : ajouter et noter écrit sur les deux, la note entière sur MyAnimeList', added.json?.failed?.length === 0 && fake.state.anilist.get(104)?.status === 'PLANNING' && fake.state.mal.get(1104)?.status === 'plan_to_watch' && scored.status === 200 && fake.state.anilist.get(101)?.score === 85 && fake.state.mal.get(1101)?.score === 9,
      `${added.status} ${added.text} ${JSON.stringify([...fake.state.mal])}`);

    fake.state.down.add('mal');
    await played(episodes[1].Id);
    const one = await until(() => fake.state.anilist.get(101)?.progress === 2, 60), waiting = await until(async () => (await state())?.sites?.[1]?.waiting === 1, 20), down = await state();
    fake.state.down.clear();
    check('listes d’anime : un site en panne ne retient pas l’autre, et le dit', !!one && fake.state.anilist.get(101)?.status === 'COMPLETED' && !!waiting && down?.sites?.[1]?.problem === 'Down' && down.sites[0].problem === 'None', JSON.stringify(down?.sites).slice(0, 400));

    // A season linked by hand: Season 2 said to be another anime, then what was watched ticked there.
    const found = (await lists('GET', 'search?q=lighthouse')).json?.found;
    const linked = await lists('PUT', 'link', { itemId: series.Id, season: 2, episode: 1, anilist: 105, none: false, move: false });
    await played(episodes[2].Id);
    const elsewhere = await until(() => fake.state.anilist.get(105)?.progress === 1, 60);
    check('listes d’anime : chercher un anime, relier une saison à la main, cochée là', found?.[0]?.id === 107 && linked.status === 204 && !!elsewhere && !fake.state.anilist.has(102), `${linked.status} ${JSON.stringify(found)} ${JSON.stringify([...fake.state.anilist.keys()])}`);

    const last = (await state())?.sent?.find((x) => x.kind === 'tick' && x.name === 'Paper Lanterns'), undone = await lists('POST', `journal/${last?.id}/undo`);
    check('listes d’anime : « Undo » remet la liste comme elle était', undone.json?.whole === true && fake.state.anilist.get(105)?.progress === 0 && fake.state.anilist.get(105)?.status === 'PLANNING', `${undone.status} ${undone.text} ${JSON.stringify(fake.state.anilist.get(105))}`);

    const auto = await lists('PUT', 'link', { itemId: series.Id, season: 2, episode: 1, auto: true }), back = (await lists('GET', `title/${series.Id}?season=2`)).json;
    check('listes d’anime : « Let Mira choose » rend la saison à la table', auto.status === 204 && back?.sites?.[0]?.title?.id === 102 && back.chosen === false, JSON.stringify(back).slice(0, 200));

    // Two seasons that are one anime (24 episodes), the second one linked first: once the first is linked too, the second goes on after it.
    const links = [];
    for (const season of [2, 1]) links.push((await lists('PUT', 'link', { itemId: series.Id, season, episode: 1, anilist: 105, none: false, move: false })).status);
    await played(episodes[2].Id, false); await played(episodes[2].Id);
    const goesOn = await until(() => fake.state.anilist.get(105)?.progress === 3, 45);
    check('listes d’anime : la saison 2 reliée avant la 1 compte quand même après elle', links.every((x) => x === 204) && !!goesOn, `${links} ; ${JSON.stringify(fake.state.anilist.get(105))}`);
    for (const season of [1, 2]) await lists('PUT', 'link', { itemId: series.Id, season, episode: 1, auto: true });

    const friend = await signIn(friendName, friendPassword, 'check-friend-lists');
    const theirs = friend ? (await lists('GET', '', undefined, friend)).json : null, refused = friend ? await lists('PUT', 'mal/client', { value: 'abc' }, friend) : null;
    check('listes d’anime : chacun la sienne, l’identifiant MyAnimeList du serveur à un administrateur seulement', !friend || (theirs?.sites?.every((x) => !x.connected) && theirs.sent.length === 0 && refused.status === 403), friend ? `${refused.status}` : 'pas de compte ami à ce moment');
    check('listes d’anime : une affiche d’ailleurs refusée', (await lists('GET', `image?url=${encodeURIComponent('https://example.com/a.jpg')}`)).status === 400);
    check('listes d’anime : jamais par Tailscale Funnel', [403, 404].includes(await throughFunnel(`${root}/Mira/lists`)));
    const out = [(await lists('DELETE', 'anilist')).status, (await lists('DELETE', 'mal')).status], after = await state();
    check('listes d’anime : déconnecté, tout est oublié ; aucune autre adresse demandée', out.every((x) => x === 204) && after?.sites?.every((x) => !x.connected) && after.sent.length === 0 && fake.state.other.length === 0, `${out} ${fake.state.other}`);
  } finally {
    for (const episode of episodes) await played(episode.Id, false);
    await named(series.Id, seriesIds); await named(film.Id, filmIds);
    await fake.close();
  }
});

// TheTVDB's order: « Ordre Test » (its id in its folder's name) has files that fit the DVD order of the stand-in for
// TheTVDB's plugin, not the aired one: shown in the DVD order. A series without an id stays as it was.
await part('ordre TheTVDB', async () => {
  const [ordered, courte] = [(await items('includeItemTypes=Series&searchTerm=Ordre Test'))[0], (await items('includeItemTypes=Series&searchTerm=Courte Web'))[0]];
  const order = async (id) => (await call('GET', `Items/${id}?userId=${me.Id}`, { token: host })).json?.DisplayOrder ?? '';
  const dvd = await until(async () => (await order(ordered?.Id)) === 'dvd', 90);
  const other = await order(courte?.Id);
  check('ordre TheTVDB : une série montrée dans l’ordre des DVD où ses fichiers tombent juste, une série sans id laissée telle quelle',
    !!ordered && !!dvd && !!courte && other === '', `Ordre Test « ${await order(ordered?.Id)} » ; Courte Web « ${other} »`);
  if (!media) { console.log('(ordre TheTVDB : pas de dossier des médias, les épisodes ajoutés ne sont pas essayés)'); return; }

  // Episodes added one after the other to a series in an order Mira chose: it is not read again for them (audit of
  // 2026-12-22, T-1: one time out of two, what someone wrote by hand was lost). Then TheTVDB failing, on an error and on a
  // time-out: the order stays, and the loop goes on.
  const folder = `${media}/Séries/Ordre Test [tvdbid-424242]`, down = `${media}/tvdb-down.txt`, aside = `${out}/Ordre Test S01E02.webm`;
  const file = (code) => `${folder}/Season ${code.slice(1, 3)}/Ordre Test ${code}.webm`;
  const episodes = async () => (await items(`parentId=${ordered.Id}&includeItemTypes=Episode&isMissing=false&fields=Overview,ProviderIds`));
  const has = (list, code) => list.some((e) => `S0${e.ParentIndexNumber}E0${e.IndexNumber}` === code);
  // The loop goes round every 10 s: time for it to have weighed the series.
  const weighed = () => sleep(15_000);
  const add = async (...codes) => {
    for (const code of codes) fs.copyFileSync(file('S02E01'), file(code));
    await call('POST', 'Library/Refresh', { token: host });
    if (!await until(async () => { const list = await episodes(); return codes.every((code) => has(list, code)); }, 90)) throw new Error(`${codes} jamais vu par Jellyfin`);
    await weighed();
  };
  const written = 'Résumé écrit à la main', id = '999001';
  const first = async () => (await episodes()).find((e) => e.ParentIndexNumber === 1 && e.IndexNumber === 1);
  try {
    await weighed();
    const whole = (await call('GET', `Items/${(await first()).Id}?userId=${me.Id}`, { token: host })).json;
    const edited = await call('POST', `Items/${whole.Id}`, { token: host, body: { ...whole, Overview: written, ProviderIds: { ...whole.ProviderIds, Tvdb: id } } });
    await add('S01E03');
    await add('S02E02');
    const kept = await first();
    check('ordre TheTVDB : deux épisodes ajoutés l’un après l’autre, un résumé écrit à la main reste', edited.status < 300 && kept?.Overview === written && kept?.ProviderIds?.Tvdb === id,
      `modifié ${edited.status} ; résumé « ${kept?.Overview ?? ''} », identifiant ${kept?.ProviderIds?.Tvdb ?? 'perdu'}`);
    fs.writeFileSync(down, 'error');
    await add('S02E03');
    const failing = await order(ordered.Id);
    check('ordre TheTVDB : TheTVDB en panne, la série garde son ordre', failing === 'dvd', `« ${failing} »`);
    fs.writeFileSync(down, 'timeout');
    await add('S02E04', 'S02E05');
    const slow = await order(ordered.Id);
    fs.rmSync(down);
    // An episode that has just aired, in the aired order only: the DVD order still holds ten files of eleven, and stays.
    // Until 2026-12-31 the series went back to the aired order, read again whole, then to the DVDs' once it was numbered there.
    await add('S01E04', 'S01E05');
    await add('S02E06');
    const airing = await order(ordered.Id), written2 = (await first())?.Overview;
    check('ordre TheTVDB : un épisode à peine sorti, pas encore numéroté dans l’ordre de la série, ne la fait pas changer', airing === 'dvd' && written2 === written, `« ${airing} », résumé « ${written2 ?? ''} »`);
    // Without the files the aired order lacks: back to it, by the loop still running. Seven files are left, a number
    // the series never had: it is weighed again when that number changes.
    fs.copyFileSync(file('S01E02'), aside);
    for (const code of ['S01E02', 'S01E03', 'S01E04', 'S01E05']) fs.rmSync(file(code));
    await call('POST', 'Library/Refresh', { token: host });
    const aired = await until(async () => (await order(ordered.Id)) === '', 120);
    check('ordre TheTVDB : TheTVDB trop lente, la série garde son ordre, puis suit de nouveau ses fichiers', slow === 'dvd' && !!aired, `« ${slow} », puis « ${await order(ordered.Id)} »`);

    // A series Jellyfin knows only later (« Identify »): its files follow TheTVDB's order then, though none changed. Until
    // 2026-12-27 they waited for an episode added or removed.
    const late = 'Ordre Tardif Test', lateCode = ['S01E01', 'S01E02', 'S02E01'];
    for (const code of lateCode) {
      fs.mkdirSync(`${media}/Séries/${late}/Season ${code.slice(1, 3)}`, { recursive: true });
      fs.copyFileSync(file('S02E01'), `${media}/Séries/${late}/Season ${code.slice(1, 3)}/${late} ${code}.webm`);
    }
    await call('POST', 'Library/Refresh', { token: host });
    const found = async () => (await items(`includeItemTypes=Series&searchTerm=${late}`))[0];
    const seen = await until(async () => { const series = await found(); return !!series && (await items(`parentId=${series.Id}&includeItemTypes=Episode&isMissing=false`)).length === 3; }, 90);
    await weighed();
    const unknown = seen ? (await call('GET', `Items/${(await found()).Id}?userId=${me.Id}`, { token: host })).json : null;
    const named = unknown && await call('POST', `Items/${unknown.Id}`, { token: host, body: { ...unknown, ProviderIds: { ...unknown.ProviderIds, Tvdb: '424242' } } });
    const follows = unknown && await until(async () => (await order(unknown.Id)) === 'dvd', 60);
    check('ordre TheTVDB : une série reconnue après coup suit l’ordre de ses fichiers', unknown?.DisplayOrder !== 'dvd' && named?.status < 300 && !!follows,
      `avant « ${unknown?.DisplayOrder ?? ''} », reconnue ${named?.status}, puis « ${unknown ? await order(unknown.Id) : 'jamais vue'} »`);

    // Removed from the library, then put back in the same folder: Jellyfin gives it the same id, without its order. Until
    // 2026-12-31 Mira took that for someone's own choice, and never touched the series again.
    const [home, away] = [`${media}/Séries/${late}`, `${out}/${late}`];
    // Never while Jellyfin still reads it in its new order: that reading, ending after the scan took the series out, kept it
    // (twice out of five, 2026-12-31), until the next scan.
    await weighed();
    fs.rmSync(away, { recursive: true, force: true });
    fs.cpSync(home, away, { recursive: true }); fs.rmSync(home, { recursive: true });
    await call('POST', 'Library/Refresh', { token: host });
    const left = await until(async () => !(await found()), 90);
    fs.cpSync(away, home, { recursive: true }); fs.rmSync(away, { recursive: true });
    await call('POST', 'Library/Refresh', { token: host });
    const again = left && await until(async () => { const series = await found(); return !!series && (await items(`parentId=${series.Id}&includeItemTypes=Episode&isMissing=false`)).length === 3 && series; }, 90);
    await weighed();
    const fresh = again && (await call('GET', `Items/${(await found()).Id}?userId=${me.Id}`, { token: host })).json;
    const renamed = fresh && await call('POST', `Items/${fresh.Id}`, { token: host, body: { ...fresh, ProviderIds: { ...fresh.ProviderIds, Tvdb: '424242' } } });
    const back = fresh && await until(async () => (await order(fresh.Id)) === 'dvd', 60);
    check('ordre TheTVDB : une série supprimée puis remise dans son dossier suit de nouveau ses fichiers', fresh?.Id === unknown?.Id && fresh?.DisplayOrder !== 'dvd' && renamed?.status < 300 && !!back,
      `même identifiant ${fresh?.Id === unknown?.Id}, avant « ${fresh?.DisplayOrder ?? ''} », puis « ${fresh ? await order(fresh.Id) : left ? 'jamais revue' : 'jamais partie'} »`);
  } finally {
    fs.rmSync(`${media}/Séries/Ordre Tardif Test`, { recursive: true, force: true });
    if (fs.existsSync(aside)) { fs.copyFileSync(aside, file('S01E02')); fs.rmSync(aside); }
    for (const extra of [down, ...['S01E03', 'S01E04', 'S01E05', 'S02E02', 'S02E03', 'S02E04', 'S02E05', 'S02E06'].map(file)]) fs.rmSync(extra, { force: true });
    await call('POST', 'Library/Refresh', { token: host });
  }
});

// A video still arriving on the PC of Jellyfin, sent to an iPhone (live.mjs); Jellyfin reads the media folder at /media (web.yml)
// or at MIRA_CHECK_MEDIA.
await part('live', async () => {
  if (!media) { console.log('(live: no media folder, not tried)'); return; }
  await checkLive({ call, check, base, host, friend, media, seen: process.env.MIRA_CHECK_MEDIA ?? '/media' });
});

// /Mira and a party's page, since Mira web is gone: where to get Mira, never the web app; their files served by the
// revision; the manifest Mira for Windows 0.9.3 and before looks for (without it, it installs the extension again).
await part('pages', async () => {
  const [page, deep, manifest] = [await call('GET', 'Mira/', { token: null }), await call('GET', 'Mira/#/titre/abc', { token: null }),
    await call('GET', 'Mira/manifest.webmanifest', { token: null })];
  const assets = [...page.text.matchAll(/(?:href|src)="(v\/[^"]+)"/g)].map((m) => m[1]);
  const served = await Promise.all(assets.map(async (asset) => (await call('GET', `Mira/${asset}`, { token: null })).status));
  check('pages : /Mira dit où prendre Mira, ses fichiers servis, plus de Mira web',
    page.status === 200 && /text\/html/.test(page.type) && page.text.includes('https://miracinema.app') && !/app\.js|hls/.test(page.text)
      && deep.status === 200 && assets.some((a) => a.endsWith('pages.js')) && assets.some((a) => a.endsWith('pages.css')) && served.every((s) => s === 200),
    `page ${page.status}, ${assets.join(' ')} ${served.join(' ')}`);
  check('pages : manifeste encore servi (Mira pour Windows 0.9.3 et avant)', manifest.status === 200 && manifest.json?.name === 'Mira', `${manifest.status} ${manifest.text.slice(0, 80)}`);
});

if (olderJellyfin) console.log(`(Jellyfin ${info.Version} : même contrôle)`);
fs.writeFileSync(`${out}/results.txt`, results.join('\n') + '\n');
const failed = results.filter((r) => r.startsWith('FAIL')).length;
console.log(`${results.length - failed} réussis, ${failed} en échec`);
process.exit(failed ? 1 : 0);
