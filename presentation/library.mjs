// The presentation video's Jellyfin: presentation/media.sh's library in English with its TMDb artwork, an "owner"
// administrator and four accounts with a picture; Alex (not an administrator: no Downloads, no Fix) has a viewer's
// traces, so that Home looks lived in.
//   node presentation/library.mjs <server> <media folder as the server sees it> <titles expected>
import { readFileSync } from 'node:fs';
const [base, media, expected] = process.argv.slice(2);
const auth = (t) => `MediaBrowser Client="Mira video", Device="CI", DeviceId="mira-video-setup", Version="1.0"${t ? `, Token="${t}"` : ''}`;
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function call(method, path, { body, token } = {}) {
  for (let i = 0; ; i++) {
    let r; try { r = await fetch(`${base}/${path}`, { method, headers: { Authorization: auth(token), 'Content-Type': 'application/json' }, body: body === undefined ? undefined : JSON.stringify(body) }); } catch (e) { if (i < 150) { await sleep(2000); continue; } throw e; }
    if ((r.status === 503 || /text\/html/.test(r.headers.get('content-type') ?? '')) && i < 150) { await sleep(2000); continue; }
    if (!r.ok) throw new Error(`${method} ${path}: ${r.status} ${(await r.text()).slice(0, 300)}`);
    const t = await r.text(); return t ? JSON.parse(t) : null;
  }
}
const OWNER = { Username: 'owner', Pw: 'owner-pass-x' };
const info = await call('GET', 'System/Info/Public');
if (!info.StartupWizardCompleted) {
  await call('POST', 'Startup/Configuration', { body: { UICulture: 'en-US', MetadataCountryCode: 'US', PreferredMetadataLanguage: 'en' } });
  await call('GET', 'Startup/User');
  await call('POST', 'Startup/User', { body: { Name: OWNER.Username, Password: OWNER.Pw } });
  await call('POST', 'Startup/RemoteAccess', { body: { EnableRemoteAccess: true, EnableAutomaticPortMapping: false } });
  await call('POST', 'Startup/Complete');
}
const admin = (await call('POST', 'Users/AuthenticateByName', { body: OWNER })).AccessToken;
const config = await call('GET', 'System/Configuration', { token: admin });
await call('POST', 'System/Configuration', { token: admin, body: { ...config, ServerName: 'Home Cinema', TrickplayOptions: { ...config.TrickplayOptions, Interval: 2000, WidthResolutions: [640] } } });
const folders = await call('GET', 'Library/VirtualFolders', { token: admin });
const slash = media.includes('\\') ? '\\' : '/';
for (const [name, type, folder, trickplay] of [['Movies', 'movies', 'Films', false], ['Shows', 'tvshows', 'Séries', false], ['Shorts', 'movies', 'Shorts', true]]) {
  if (folders.some((f) => f.Name === name)) continue;
  await call('POST', `Library/VirtualFolders?name=${name}&collectionType=${type}&paths=${encodeURIComponent(media + slash + folder)}&refreshLibrary=true`,
    { token: admin, body: { LibraryOptions: { AutomaticallyAddToCollection: name === 'Movies', PreferredMetadataLanguage: 'en', MetadataCountryCode: 'US', EnableTrickplayImageExtraction: trickplay, ExtractTrickplayImagesDuringLibraryScan: trickplay } } });
}
const users = await call('GET', 'Users', { token: admin });
const PASSWORD = 'mira-demo';
for (const [name, picture] of [['Alex', 'san'], ['Lina', 'arcane'], ['Sam', 'bebop'], ['Noa', 'totoro']]) {
  const user = users.find((u) => u.Name === name) ?? await call('POST', 'Users/New', { token: admin, body: { Name: name, Password: PASSWORD } });
  if (name === 'Alex') await call('POST', `Users/${user.Id}/Policy`, { token: admin, body: { ...user.Policy, IsAdministrator: true } });
  const sent = await fetch(`${base}/Users/${user.Id}/Images/Primary`, { method: 'POST', headers: { Authorization: auth(admin), 'Content-Type': 'image/jpeg' }, body: readFileSync(new URL(`avatars/av-${picture}.jpg`, import.meta.url)).toString('base64') });
  console.log(`${name}: picture ${sent.status}`);
}
const s = await call('POST', 'Users/AuthenticateByName', { body: { Username: 'Alex', Pw: PASSWORD } });
const token = s.AccessToken, uid = s.User.Id;
const q = `Items?userId=${uid}&recursive=true&includeItemTypes=Movie,Series,Episode&fields=Path,Trickplay,ProviderIds`;
let items = [], best = -1, since = 0;
for (let i = 0; i < 160; i++) {
  items = (await call('GET', q, { token })).Items.filter((x) => x.LocationType !== 'Virtual');
  const titles = items.filter((x) => x.Type !== 'Episode'), done = titles.filter((x) => x.ImageTags?.Primary && x.BackdropImageTags?.length);
  const stills = items.filter((x) => x.Type === 'Episode' && x.ImageTags?.Primary).length, score = items.length + done.length + stills;
  if (score > best) { best = score; since = i; }
  if (i % 4 === 0) console.log(`items ${items.length}/${expected}, artwork ${done.length}/${titles.length}, stills ${stills}`);
  if (items.length >= Number(expected) && done.length === titles.length && i - since > 6) break;
  if (items.length >= Number(expected) && i - since > 24) { console.log('no artwork for: ' + titles.filter((x) => !done.includes(x)).map((x) => x.Name).join(', ')); break; }
  if (i % 15 === 3) await call('POST', 'Library/Refresh', { token: admin });
  await sleep(5000);
}
for (const x of items.filter((x) => x.Type !== 'Episode')) console.log(`${x.Type} ${x.Name} (${x.ProductionYear}) tmdb ${x.ProviderIds?.Tmdb}`);
const file = (name) => items.find((x) => x.Path?.replace(/\\/g, '/').split('/').pop()?.startsWith(name));
const hour = 3_600_000;
const T = [
  ['Akira (1988)', { share: 0.46, favorite: true, ago: 2 }], ['Cyberpunk Edgerunners S01E01', { played: true, ago: 30 }], ['Cyberpunk Edgerunners S01E02', { played: true, ago: 29 }], ['Cyberpunk Edgerunners S01E03', { share: 0.4, ago: 4 }],
  ['Blade Runner 2049 (2017)', { share: 0.55, ago: 8 }], ['Arcane S01E01', { played: true, ago: 40 }], ['Arcane S01E02', { played: true, ago: 39 }], ['Arcane S01E03', { share: 0.32, ago: 12 }],
  ['Spider-Man Across the Spider-Verse (2023)', { share: 0.41, favorite: true, ago: 20 }], ['Cowboy Bebop S01E01', { played: true, ago: 60 }], ['Cowboy Bebop S01E02', { played: true, ago: 59 }], ['Cowboy Bebop S01E03', { share: 0.3, ago: 26 }],
  ['Ghost in the Shell (1995)', { share: 0.2, favorite: true, ago: 40 }], ['Drive (2011)', { share: 0.64, favorite: true, ago: 52 }], ['Kill Bill Vol. 1 (2003)', { share: 0.24, ago: 64 }],
  ['Blade Runner (1982)', { played: true, favorite: true, ago: 90 }], ['Your Name. (2016)', { played: true, ago: 150 }], ['Spider-Man Into the Spider-Verse (2018)', { played: true, favorite: true, ago: 170 }],
  ['Django Unchained (2012)', { played: true, favorite: true, ago: 180 }], ['Princess Mononoke (1997)', { played: true, favorite: true, ago: 200 }], ['Perfect Blue (1997)', { favorite: true }], ['Paprika (2006)', { favorite: true }],
];
for (const [name, t] of T) {
  const item = file(name); if (!item) { console.log(`::warning::No item for ${name}`); continue; }
  const data = { IsFavorite: !!t.favorite };
  if (t.share) Object.assign(data, { PlaybackPositionTicks: Math.round((item.RunTimeTicks ?? 0) * t.share), Played: false });
  if (t.played) Object.assign(data, { Played: true, PlaybackPositionTicks: 0 });
  if (t.ago) data.LastPlayedDate = new Date(Date.now() - t.ago * hour).toISOString();
  await call('POST', `UserItems/${item.Id}/UserData?userId=${uid}`, { token, body: data });
}
for (let i = 0; i < 24; i++) {
  const film = (await call('GET', q, { token })).Items.find((x) => x.Path?.includes('Charge (2022)'));
  if (film?.Trickplay && Object.keys(film.Trickplay).length) { console.log(`${film.Name}: trickplay ready`); break; }
  if (i === 0) await call('POST', `ScheduledTasks/Running/${(await call('GET', 'ScheduledTasks', { token: admin })).find((t) => t.Key === 'RefreshTrickplayImages')?.Id}`, { token: admin }).catch((e) => console.log(String(e)));
  await sleep(5000);
}
console.log('ready');
