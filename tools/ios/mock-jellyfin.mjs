// A stand-in Jellyfin for the tests of Mira for iPhone on the simulator (ios.yml): the answers Mira asks for to sign in
// and to draw Home, about the Blender Foundation's free films and Pioneer One, with pictures drawn here (gradients),
// so the captures need neither a real server nor anything from the Internet; Tears of Steel has a real backdrop and a
// logo (media/backdrop.jpg, media/logo.png), to see a title's page as with a real library. Account « ogsas », password
// « mira ».
// Every film and episode plays media/clip.mp4 (SMPTE bars and a tone, 10 s, H.264 and AAC in MP4) as it is; what the
// player reports is listed at /Mock/Reports for the UI tests. Sintel plays media/film.mp4 instead when ios.yml could
// fetch it (its trailer, © Blender Foundation, CC BY 3.0), at its real length, with chapters and the trickplay
// pictures of media/trickplay (tools/ios/trickplay.sh): the player's captures.
// The tests switch it (POST): /Mock/Slow?ms=… answers the account's requests that much later (pictures and the server's
// public answer stay quick), /Mock/Down cuts every connection but /Mock's (a PC switched off), /Mock/Revoke refuses the
// account's token from then on (its session ended from Jellyfin's dashboard; signing in again gives it back),
// /Mock/Admin makes the account an administrator, /Mock/Extension serves the page of Mira's extension at /Mira/ (as a
// server with it; not its HLS playlists: no player test asks for it), /Mock/Up undoes them all;
// /Mock/Mark?name=… notes when a moment of a filmed test came (/Mock/Marks, read by ios.yml to cut the film).
// « Le foyer » (/Mira/home of the extension): /Mock/Home turns a home on, password « family-home », two profiles: Sam
// (the account's own id, no PIN) and Lina (PIN 2580, 5 tries); /Mock/HomeLog lists what the family's side was asked
// (join, open, leave); POST /Mock/HomeOff has its administrator turn it off. Without it, /Mira/home is Jellyfin's own 404, as on a server without the extension.
// With a home on, this Jellyfin says its address is the next port (18098), where it answers too: POST /Mock/Moved cuts
// the first port but for /Mock's, as when the box gives Jellyfin's PC another address, until /Mock/Up.
// /Mock/Asked, the last 60 requests with their second and port: what a failed test says of them.
// « Keep on this iPhone »: Items/{id}/Download sends the file (ranges), and Cosmos Laundromat's PlaybackInfo, asked with
// no subtitles from its start (as the app asks to keep a title), is a conversion of an MKV: its HLS playlists cut
// media/clip.mp4 into an init segment and segments, put end to end again by the app; its subtitles as WebVTT; where a
// title kept was watched without the mock, told by UserItems/{id}/UserData (listed with the reports, « /UserData »).
// POST /Mock/SubtitleHiccup answers 503 to the next subtitles asked, once (Jellyfin restarting as a copy ends); GET, how
// many were given since.
// As Jellyfin: Home's lists (Resume, NextUp, the latest, the favourites, what was watched) carry a title's files
// (MediaSources) only when `fields` asks for them, and PlaybackInfo reads the tracks asked only for the file named
// (MediaSourceId, 12.1); each ask is listed at /Mock/PlaybackInfo.
// An outage as the player sees it: /Mock/Down?socket=keep cuts everything but the group's socket (a break shorter than
// what closes it); /Mock/Up?whole=1 comes back with every title's file at Sintel's length, so that one whose 10 s clip
// had run out goes on from there. /Mock/Gone?id=… : a title removed from Jellyfin since its card was drawn (404).
// The recette's switches (RecetteTests): /Mock/ShortEpisodes makes Pioneer One's episodes as long as media/clip.mp4,
// from their start (an episode then ends as it should: the countdown and the next one, not a cut); /Mock/SeasonSync has
// Mira's extension answer, for each episode, where « Sync the season » found its French subtitles (0.3 s earlier,
// `GET Mira/subtitles/sync/kept`). The grid's asks keep the filters (is4K, audioLanguages…), and two films are in 4K.
// A subtitle file added to a title while it plays: POST /Mock/Subtitles?id=… puts a Spanish one beside it (its line from
// the start to 10 s) and says so as Mira's extension does (« LibraryChanged »); &gone=1 takes it away; until /Mock/Up.
// « Anime lists » (/Mira/lists of the extension): /Mock/Lists?state=none has the extension with no list connected,
// /Mock/Lists alone AniList and MyAnimeList connected, « My list » about the titles here (Pioneer One followed, Sintel
// planned, Spring finished, Cosmos Laundromat in doubt), with Discover on; an entry changed, a season linked, an « Undo »
// hold until /Mock/Up; /Mock/ListsLog, what was asked to change. No site is asked anything.
// « Watch it while it downloads » (/Mira/torlink and /Mira/live of the extension): /Mock/Arriving has a film and a season
// under way on the server PC, Mira open there; « Play » is ready a moment later, 14 s of the film arrived; POST
// /Mock/Arrived?seconds=… says how far it goes from then on (all of it past its end), and a segment not there yet is
// answered only then, as the extension does; /Mock/ArrivingLog, what was asked. The film is media/live.mp4, made of the
// player's film by tools/ios/live.sh; without it, no stream (422).
// Elephants Dream is in two files, as Jellyfin puts « cd1 » and « cd2 » together: one title (PartCount) and its second
// file, an item of its own hidden from the library (Videos/{id}/AdditionalParts); both play media/clip.mp4 (kept on the
// iPhone, the second is media/film.mp4 when there is one).
//   node tools/ios/mock-jellyfin.mjs [port]   (18097 by default, on 127.0.0.1)
import http from 'node:http';
import { existsSync, readFileSync } from 'node:fs';
import { deflateSync } from 'node:zlib';
import { createHash, randomUUID } from 'node:crypto';

const clip = readFileSync(new URL('media/clip.mp4', import.meta.url));
const filmUrl = new URL('media/film.mp4', import.meta.url), trickplayUrl = new URL('media/trickplay/', import.meta.url);
const filmData = existsSync(filmUrl) ? readFileSync(filmUrl) : null;
const trickplay = filmData && existsSync(new URL('info.json', trickplayUrl)) ? JSON.parse(readFileSync(new URL('info.json', trickplayUrl), 'utf8')) : null;
/** An MP4's length in seconds, from its movie header (mvhd). */
function mp4Seconds(data) {
  const at = data.indexOf('mvhd');
  if (at < 0) return 0;
  const v1 = data[at + 4] === 1;
  const scale = data.readUInt32BE(at + (v1 ? 24 : 16));
  const length = v1 ? Number(data.readBigUInt64BE(at + 28)) : data.readUInt32BE(at + 20);
  return scale ? length / scale : 0;
}
/** The boxes of an MP4 between two offsets: [type, start, end]. */
function* boxes(data, from = 0, to = data.length) {
  for (let at = from; at + 8 <= to;) {
    const size = data.readUInt32BE(at) || to - at;
    yield [data.toString('latin1', at + 4, at + 8), at, at + size];
    at += size;
  }
}
/** media/live.mp4 as the extension cuts it: its header, then segments of 6 s or more, each from a keyframe. */
function liveSegments(data) {
  const parts = [], segments = [];
  let scale = 0, start = 0;
  for (const [type, from, to] of boxes(data)) {
    if (type === 'ftyp' || type === 'moov') parts.push(data.subarray(from, to));
    // The first track is the film's picture: its clock (mdhd, version 0), then each fragment's time on it (tfdt, version 1).
    if (type === 'moov') scale = data.readUInt32BE(data.indexOf('mdhd', from) + 16);
    if (type === 'moof') {
      const time = Number(data.readBigUInt64BE(data.indexOf('tfdt', from) + 8)) / scale;
      if (!segments.length || time - start >= 6) segments.push({ start: start = time, from, to });
    }
    if (segments.length && (type === 'moof' || type === 'mdat')) segments.at(-1).to = to;
  }
  return { init: Buffer.concat(parts), segments };
}
const liveUrl = new URL('media/live.mp4', import.meta.url), liveData = filmData && existsSync(liveUrl) ? readFileSync(liveUrl) : null;
const liveFilm = liveData && { ...liveSegments(liveData), seconds: mp4Seconds(filmData) };
const reports = [];
/** PlaybackInfo's asks: the title, the file named, the tracks asked. */
const asks = [];
// The library grid's asks (start, limit, kinds) that GET /Mock/Grid gives, POST /Mock/Grid empties: read by testScreens
// coming back from a title page, where Movies asks nothing again.
const gridLog = [];
let slow = 0, down = false, revoked = false, administrator = false, extension = false, discoverOn = false, shortEpisodes = false, seasonSync = false, whole = false, gone = null;
// What the app asked of Discover (/Mira/discover…), with the answer given: read by testDiscover when the page is missing.
const discoverLog = [];
// « Anime lists »: null, no such route (an older extension); its answers otherwise (animeLists).
let lists = null;
const listsLog = [];
// POST /Mock/Pages?size=2: a library's grid in pages of that size, the next page after the first answering 503 once
// (the grid's « Try again »); size=0 or /Mock/Up go back to Jellyfin's pages.
let pageSize = 0, pageFails = 0;
let subtitleMisses = 0, subtitlesGiven = 0;
// The downloads under way on the server PC after /Mock/Arriving; the one playing: how much of it has arrived, in seconds.
let arriving = null, live = null;
const arrivingLog = [];
const downloadsUnderWay = () => [
  { id: 'a1'.repeat(20), name: 'The.Daily.Dweebs.2017.2160p.WEB-DL.HEVC-MIRA.mkv', status: 'downloading', progress: 23, speed: 6_500_000, peers: 14, size: 4_800_000_000, downloaded: 1_104_000_000, eta: 568 },
  { id: 'b2'.repeat(20), name: 'Caminandes.S01.1080p.WEB-DL.H.264-MIRA', status: 'paused', progress: 41, speed: 0, peers: 0, size: 2_100_000_000, downloaded: 861_000_000,
    episodes: [1, 2, 3].map((episode) => ({ season: 1, episode, progress: 0 })) },
];
// POST /Mock/LateSeasons?ms=3000: a series' seasons answered that late (after its page); /Mock/Up back to at once.
let lateSeasons = 0;
// « Le foyer »: off until /Mock/Home; its devices by home token.
const ACCOUNT_ID = 'f0e1d2c3b4a5968778695a4b3c2d1e0f', LINA_ID = 'e2d3c4b5a6978877695a4b3c2d1e0f1a';
const homeProfiles = [{ id: ACCOUNT_ID, name: 'Sam', imageTag: null, pin: false }, { id: LINA_ID, name: 'Lina', imageTag: null, pin: true }];
let homeOn = false, homeGone = false, homeTries = 5, moved = false;
const asked = [];
const homeDevices = new Map(), homeLog = [];
const marks = [];

const port = Number(process.argv[2] ?? 18097);
const TOKEN = 'mock-token';
// Whose session that token is: the last account or profile opened. POST /Mock/Rename?name=Alicia: its administrator
// renamed it, its session still good (Users/Me says the new name).
let account = { id: ACCOUNT_ID, name: 'ogsas' };
// A friend's party on this Jellyfin (Mira's extension): its link's code, and the session of the guest it opens. POST
// /Mock/PartyAgain: Sam makes a new link (…0002, …0003), and the party of the one before is over, its guest with it (401);
// /Mock/Up back to the first one.
let partyMade = 1;
const partyCode = () => `samsam-party-link-000${partyMade}`, guestToken = () => `mock-guest-token-${partyMade}`;
const GUEST_ID = 'c0ffee00c0ffee00c0ffee00c0ffee00';
let guestName = '';
const SERVER_ID = 'b6c2f1a0d4e94c0a9f3e2d1c0b9a8f7e';
const tick = 10_000_000;
const minutes = (m) => m * 60 * tick;
const days = (n) => new Date(Date.now() - n * 86_400_000).toISOString().replace('Z', '0000Z');

const art = (id, ...types) => Object.fromEntries(types.map((t) => [t, `${t[0].toLowerCase()}-${id}`]));
function film(id, name, year, length, genres, overview, extra = {}) {
  return {
    Id: id, Name: name, Type: 'Movie', ProductionYear: year, RunTimeTicks: minutes(length), Genres: genres, Overview: overview,
    ImageTags: art(id, 'Primary', 'Thumb'), BackdropImageTags: [`b-${id}`], UserData: { Played: false, IsFavorite: false, PlaybackPositionTicks: 0 }, ...extra,
  };
}
const films = [
  film('a1f0c3d2e5b64a7f8c9d0e1f2a3b4c5d', 'Sintel', 2010, 15, ['Animation', 'Fantasy'],
    'A lonely young woman, Sintel, helps and befriends a dragon, whom she calls Scales. When he is kidnapped by an adult dragon, she sets out on a quest to find him.',
    { UserData: { Played: false, IsFavorite: true, PlaybackPositionTicks: minutes(6), LastPlayedDate: days(1) } }),
  film('b2e1d4c3f6a75b8e9d0c1f2e3a4b5c6d', 'Tears of Steel', 2012, 12, ['Science Fiction'],
    'In an attempt to save the world from destructive robots, a group of warriors and scientists stage a dramatic breakup scene in Amsterdam.',
    { ImageTags: { ...art('b2e1d4c3f6a75b8e9d0c1f2e3a4b5c6d', 'Primary', 'Thumb'), Logo: 'l-b2e1d4c3' }, CommunityRating: 6.4, OfficialRating: 'PG-13' }),
  film('c3d2e5f4a7b86c9d0e1f2a3b4c5d6e7f', 'Spring', 2019, 8, ['Animation', 'Fantasy'],
    'The story of a shepherd girl and her dog, who face ancient spirits in order to continue the cycle of life.', { UserData: { Played: true, IsFavorite: true, PlaybackPositionTicks: 0 } }),
  film('d4e3f6a5b8c97d0e1f2a3b4c5d6e7f8a', 'Cosmos Laundromat', 2015, 12, ['Animation', 'Comedy'],
    'On a desolate island, a suicidal sheep named Franck meets his fate in a quirky salesman, who offers him the gift of a lifetime.'),
  film('e5f4a7b6c9d08e1f2a3b4c5d6e7f8a9b', 'Big Buck Bunny', 2008, 10, ['Animation', 'Comedy'],
    'A large and lovable rabbit deals with three tiny bullies, led by a flying squirrel, who are determined to squelch his happiness.'),
  film('f6a5b8c7d0e19f2a3b4c5d6e7f8a9b0c', 'Elephants Dream', 2006, 11, ['Animation', 'Science Fiction'],
    'Two strange characters explore a capricious and seemingly infinite machine.'),
  film('a7b6c9d8e1f20a3b4c5d6e7f8a9b0c1d', 'Agent 327: Operation Barbershop', 2017, 4, ['Animation', 'Action'],
    'Agent 327 is investigating a clue that leads him to a shady barbershop in Amsterdam.', { UserData: { Played: false, IsFavorite: true, PlaybackPositionTicks: 0 } }),
  film('b8c7d0e9f2a31b4c5d6e7f8a9b0c1d2e', 'Sprite Fright', 2021, 10, ['Animation', 'Horror', 'Comédie'],
    'When a group of rowdy teenagers trek into an isolated forest, they discover peaceful mushroom creatures that turn out to be an unexpected force of nature.'),
];
// Cast and crew, as Items/{id} gives them (a person's page: Items?personIds=, Items/{person}, Persons?searchTerm=).
const person = (id, name, extra = {}) => ({ Id: id, Name: name, Type: 'Person', ...extra });
const persons = [
  person('a0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5', 'Derek de Lint', {
    ImageTags: { Primary: 'p-derek' }, PremiereDate: '1950-07-15T00:00:00.0000000Z', ProductionLocations: ['The Hague, Netherlands'],
    Overview: 'Dutch actor, on stage and in films since the 1970s.',
  }),
  person('b1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6', 'Vanja Rukavina'),
  person('c2f3a4b5c6d7e8f9a0b1c2d3e4f5a6b7', 'Sergio Hasselbaink', { ImageTags: { Primary: 'p-sergio' } }),
  person('d3a4b5c6d7e8f9a0b1c2d3e4f5a6b7c8', 'Ian Hubert', { ImageTags: { Primary: 'p-ian' } }),
  person('e4b5c6d7e8f9a0b1c2d3e4f5a6b7c8d9', 'Colin Levy', { ImageTags: { Primary: 'p-colin' } }),
  person('f5c6d7e8f9a0b1c2d3e4f5a6b7c8d9e0', 'Halina Reijn'),
];
// Every film made by the same studio: « More from Blender Studio » on a title's page (Items?studioIds=).
const STUDIO = 'aa11bb22cc33dd44ee55ff6600112233';
for (const x of films) x.Studios = [{ Name: 'Blender Studio', Id: STUDIO }];
// Tears of Steel's bonus video: the row « Extras » of a film's page.
films[1].SpecialFeatureCount = 1;
const filmExtras = [{ Id: 'x4'.padEnd(32, '0'), Name: 'Making of Tears of Steel', Type: 'Video', ExtraType: 'Featurette', RunTimeTicks: minutes(9), UserData: { Played: false } }];
const credit = (index, type, role) => ({ Id: persons[index].Id, Name: persons[index].Name, Type: type, Role: role, PrimaryImageTag: persons[index].ImageTags?.Primary });
films[0].People = [credit(4, 'Director'), credit(5, 'Actor', 'Sintel')];
// TMDB's ids, as Jellyfin keeps them: Discover's saga (Sintel and Spring in one collection) and the films never offered.
films[0].ProviderIds = { Tmdb: '45745', TmdbCollection: '9900' };
films[2].ProviderIds = { Tmdb: '588187', TmdbCollection: '9900' };
films[1].People = [credit(3, 'Director'), credit(0, 'Actor', 'Thom'), credit(1, 'Actor', 'Celia'), credit(2, 'Actor', 'Barley'), credit(0, 'Actor', 'Old Thom')];
const SERIES = 'c9d8e1f0a3b42c5d6e7f8a9b0c1d2e3f';
const SEASON = 'd0e9f2a1b4c53d6e7f8a9b0c1d2e3f40';
// A season announced by TheTVDB that the library has no episode of (virtual).
const MISSING_SEASON = 'd1e0f3a2b5c64d7e8f9a0b1c2d3e4f51';
const MOVIES = 'f1e2d3c4b5a69788796a5b4c3d2e1f00', SHOWS = 'f2e3d4c5b6a7988796a5b4c3d2e1f011';
const series = {
  Id: SERIES, Name: 'Pioneer One', Type: 'Series', ProductionYear: 2010, ChildCount: 1, Genres: ['Drama', 'Science Fiction'],
  // In HTML, as AniList's summaries come through Jellyfin: the app shows it as text, four lines then « More ».
  Overview: 'An object in the sky spreads radiation over North America.<br>\n<br>\nFearing terrorism, U.S. Homeland Security agents are dispatched to investigate. '
    + 'What they find in the wreckage changes the way they see the &laquo;&nbsp;space race&nbsp;&raquo; and the story they were told about it.<br>\n<br>\n'
    + 'They must decide what to tell the world, and how much of it, before somebody else does.<br>\n<br>\n(Source: <i>VODO</i>)<br>',
  ImageTags: art(SERIES, 'Primary', 'Thumb'), BackdropImageTags: [`b-${SERIES}`], UserData: { Played: false, IsFavorite: true, UnplayedItemCount: 4 },
  SpecialFeatureCount: 3,
};
// Its bonus videos, as Jellyfin 12 lists those of an Extras folder (« Unknown ») and a featurette: the chip « Extras » (SeriesExtras).
const seriesExtras = [
  { Id: 'x1'.padEnd(32, '0'), Name: 'Pioneer One - NCOP01', Type: 'Video', ExtraType: 'Unknown', RunTimeTicks: 900000000, UserData: { Played: false } },
  { Id: 'x2'.padEnd(32, '0'), Name: 'Pioneer One - NCED01', Type: 'Video', ExtraType: 'Unknown', RunTimeTicks: 905000000, UserData: { Played: false } },
  { Id: 'x3'.padEnd(32, '0'), Name: 'Behind the capsule', Type: 'Video', ExtraType: 'Featurette', RunTimeTicks: minutes(12), UserData: { Played: false } },
];
function episode(number, name, extra = {}) {
  const id = `e${number}`.padEnd(32, '0');
  return {
    Id: id, Name: name, Type: 'Episode', SeriesId: SERIES, SeasonId: SEASON, SeriesName: 'Pioneer One', ParentIndexNumber: 1, IndexNumber: number,
    RunTimeTicks: minutes(36), ImageTags: art(id, 'Primary'), ParentThumbItemId: SERIES, ParentThumbImageTag: `t-${SERIES}`,
    ParentBackdropItemId: SERIES, ParentBackdropImageTags: [`b-${SERIES}`], SeriesPrimaryImageTag: `p-${SERIES}`,
    Overview: 'Agent Tom Taylor brings a man found in the wreckage of a Soviet capsule in for questioning.',
    UserData: { Played: false, PlaybackPositionTicks: 0 }, ...extra,
  };
}
const episodes = [
  episode(1, 'Earthfall', { UserData: { Played: true, PlaybackPositionTicks: 0, LastPlayedDate: days(3) } }),
  episode(2, 'The Man from Mars', { UserData: { Played: false, PlaybackPositionTicks: minutes(21), LastPlayedDate: days(0) } }),
  episode(3, 'Alone in the Night'),
];
const everything = [...films, series, ...episodes];
// In 4K for the library's filter (is4K): Sintel and Tears of Steel.
const fourK = new Set([films[0].Id, films[1].Id]);
// What TheTVDB's extension adds to a series (virtual episodes with their air day): one aired 5 days ago that the
// library lacks, one coming in 3 days, and a season 2 the library has none of, aired (EpisodeShelf).
const virtualEpisodes = [
  { ...episode(4, 'Triangle', { PremiereDate: days(5) }), LocationType: 'Virtual' },
  { ...episode(5, 'The Sun Never Sets', { PremiereDate: days(-3) }), LocationType: 'Virtual' },
  { ...episode(1, 'Back Home', { PremiereDate: days(40), ParentIndexNumber: 2, SeasonId: MISSING_SEASON, Id: 'e2a1b2c3d4e5f60718293a4b5c6d7e8f' }), LocationType: 'Virtual' },
];
// Collections made by hand: one there from the start, empty. Put back as it was by /Mock/Up (each test's tearDown), so
// that a test run again by xcodebuild's retry finds the collections it started from, not those its failed run left.
// A saga before it, as TMDb's: the collection row of its films' pages (Items/{id}/Collections, then its titles).
const firstBoxSets = () => [
  { Id: 'a9b8c7d6e5f4a3b2c1d0e9f8a7b6c5d4', Name: 'Blender Open Movies', Type: 'BoxSet', Path: '/config/data/collections/Blender Open Movies [boxset]', titles: [films[0].Id, films[1].Id, films[3].Id, films[5].Id] },
  { Id: 'b0c1d2e3f4a5968778695a4b3c2d1e0f', Name: 'Movie nights', Type: 'BoxSet', ChildCount: 0, Path: '/config/data/collections/Movie nights [boxset]', titles: [] },
];
const boxSets = firstBoxSets();
const boxSet = (x) => ({ Id: x.Id, Name: x.Name, Type: x.Type, ChildCount: x.titles.length, Path: x.Path });
// The title kept as Jellyfin's conversion, and the pieces of its stream.
const converted = films[3];
const pieces = [clip.subarray(0, 4096)];
for (let at = 4096, size = Math.ceil((clip.length - 4096) / 4); at < clip.length; at += size) pieces.push(clip.subarray(at, Math.min(clip.length, at + size)));
// Each playable title: one MP4 file, its tracks.
const mediaSource = (item) => ({
  Id: item.Id, Container: 'mov,mp4,m4a', Bitrate: 30_000, RunTimeTicks: item.RunTimeTicks, SupportsDirectPlay: true, SupportsDirectStream: true,
  DefaultAudioStreamIndex: 1, MediaStreams: [
    { Index: 0, Type: 'Video', Codec: 'h264', Width: 640, Height: 360 },
    { Index: 1, Type: 'Audio', Codec: 'aac', Language: 'eng', Channels: 1, IsDefault: true },
    { Index: 2, Type: 'Audio', Codec: 'aac', Language: 'fre', Channels: 1 },
    { Index: 3, Type: 'Subtitle', Codec: 'subrip', Language: 'fre', IsExternal: true, IsTextSubtitleStream: true },
  ],
});
// The subtitle file of /Mock/Subtitles, and a title without it.
const ADDED = { Type: 'Subtitle', Codec: 'subrip', Language: 'spa', IsExternal: true, IsTextSubtitleStream: true, Path: '/media/Films/added.spa.srt' };
const withoutAdded = (item) => { for (const source of item.MediaSources ?? []) source.MediaStreams = source.MediaStreams.filter((x) => x.Path !== ADDED.Path); };
// The film of the player's captures: Sintel at its trailer's length, left at 40 %, with named chapters.
if (filmData) {
  const sintel = films[0], seconds = mp4Seconds(filmData), ticks = Math.round(seconds * tick);
  sintel.RunTimeTicks = ticks;
  sintel.UserData = { ...sintel.UserData, PlaybackPositionTicks: Math.round(ticks * 0.4) };
  sintel.Chapters = [['Prologue', 0], ['Scales', 0.18], ['The search', 0.42], ['The cave', 0.7]]
    .map(([Name, at]) => ({ Name, StartPositionTicks: Math.round(ticks * at) }));
  if (trickplay) sintel.Trickplay = { [sintel.Id]: { [String(trickplay.Width)]: trickplay } };
  console.log(`Sintel plays media/film.mp4 (${seconds.toFixed(1)} s)${trickplay ? ', with trickplay pictures' : ''}`);
}
for (const item of everything) if (item.Type !== 'Series') item.MediaSources = [mediaSource(item)];
// The episodes as they were before /Mock/ShortEpisodes, given back by /Mock/Up.
const episodesAsMade = episodes.map((x) => ({ RunTimeTicks: x.RunTimeTicks, UserData: { ...x.UserData }, MediaSources: x.MediaSources }));
// The film in two files, and its second file: asked by its id (PlaybackInfo, Download, Items/{id}, UserData), never
// listed.
const parted = films[5];
parted.PartCount = 2;
const secondPart = { Id: 'f6a5b8c7d0e19f2a3b4c5d6e7f8a9b0d', Name: parted.Name, Type: 'Video', RunTimeTicks: parted.RunTimeTicks,
  UserData: { Played: false, PlaybackPositionTicks: 0 } };
secondPart.MediaSources = [mediaSource(secondPart)];
const known = [...everything, secondPart];
const latest = [films[1], series, films[2], films[3], films[4], films[0], films[5], films[6], films[7]];

function send(res, status, body) {
  res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8' });
  res.end(body === undefined ? '' : JSON.stringify(body));
}
const list = (items) => ({ Items: items, TotalRecordCount: items.length, StartIndex: 0 });
/** A list as Jellyfin sends it: the titles' files only when `fields` asks for them. */
const listed = (items, q) => list((q.get('fields') ?? '').split(',').includes('MediaSources') ? items : items.map(({ MediaSources, ...rest }) => rest));

// Pictures: a gradient of two colours taken from the item's id, at the asked width, as a PNG.
const crcTable = Array.from({ length: 256 }, (_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c >>> 0; });
const crc = (buffer) => { let c = 0xffffffff; for (const byte of buffer) c = crcTable[(c ^ byte) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };
function chunk(type, data) {
  const head = Buffer.alloc(8); head.writeUInt32BE(data.length, 0); head.write(type, 4, 'ascii');
  const tail = Buffer.alloc(4); tail.writeUInt32BE(crc(Buffer.concat([head.subarray(4), data])), 0);
  return Buffer.concat([head, data, tail]);
}
function hue(text, shift) {
  let h = 0; for (const c of text) h = (h * 31 + c.charCodeAt(0)) % 360;
  const a = ((h + shift) % 360) / 60, x = 1 - Math.abs((a % 2) - 1), [r, g, b] = [[1, x, 0], [x, 1, 0], [0, 1, x], [0, x, 1], [x, 0, 1], [1, 0, x]][Math.floor(a) % 6];
  return [r, g, b];
}
function png(id, width, height) {
  const top = hue(id, 0).map((v) => 40 + v * 150), bottom = hue(id, 140).map((v) => 10 + v * 70);
  const rows = [];
  for (let y = 0; y < height; y++) {
    const row = Buffer.alloc(1 + width * 3);
    for (let x = 0; x < width; x++) {
      const t = y / height, glow = Math.max(0, 1 - Math.hypot(x / width - 0.3, y / height - 0.35) * 1.6) * 60;
      for (let c = 0; c < 3; c++) row[1 + x * 3 + c] = Math.min(255, top[c] * (1 - t) + bottom[c] * t + glow);
    }
    rows.push(row);
  }
  const header = Buffer.alloc(13);
  header.writeUInt32BE(width, 0); header.writeUInt32BE(height, 4); header[8] = 8; header[9] = 2;
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', header), chunk('IDAT', deflateSync(Buffer.concat(rows))), chunk('IEND', Buffer.alloc(0))]);
}

// « Watch together »: one group at a time, Jellyfin's messages through its WebSocket (written here by hand: frames of
// text, masked from the app), the requests listed at /Mock/SyncPlay. /Mock/GroupFriends: Alex, Sam (an older Mira) and
// Léa (Jellyfin Web) come into it, ?newer=1 with Alex's Mira newer than the app's. Ready while the group waits plays it 1 s later.
// /Mock/OtherGroup: Alex's group beside it, under a number of its own; joined from the first, Jellyfin says GroupLeft then
// GroupJoined through the same socket. One whose stream stopped (Buffering) and is back (Ready) is answered as Jellyfin's
// WaitingGroupState does, tried on 12.1 and 10.9.11: `place`, where the others are since `since`.
const sockets = new Set();
const syncLog = [];
let group = null, queue = null, friendsNewer = false, other = null, place = 0, since = 0, caughtUp = true;
const OTHER_GROUP = '0a1b2c3d4e5f60718293a4b5c6d7e8f9';
const SAMS_GROUP = "Sam's group";
const jellyfinDate = (ms) => new Date(ms).toISOString().replace('Z', '0000Z');
function frame(text) {
  const data = Buffer.from(text);
  const head = data.length < 126 ? Buffer.from([0x81, data.length]) : Buffer.from([0x81, 126, data.length >> 8, data.length & 255]);
  return Buffer.concat([head, data]);
}
const broadcast = (message) => { for (const socket of sockets) socket.write(frame(JSON.stringify(message))); };
const groupUpdate = (type, data) => broadcast({ MessageType: 'SyncPlayGroupUpdate', Data: { GroupId: group?.GroupId, Type: type, Data: data } });
function command(name, ticks, delay = 0) {
  broadcast({ MessageType: 'SyncPlayCommand', Data: { GroupId: group.GroupId, PlaylistItemId: queue?.PlaylistItemId ?? '', When: jellyfinDate(Date.now() + delay), PositionTicks: ticks, Command: name, EmittedAt: jellyfinDate(Date.now()) } });
}
function play(ticks, delay) { place = ticks; since = Date.now() + delay; caughtUp = true; command('Unpause', ticks, delay); state('Playing'); }
/** The group's title, as Jellyfin gives it to all, or to someone who comes in. */
const playQueue = (ticks) => groupUpdate('PlayQueue', { Reason: 'NewPlaylist', LastUpdate: jellyfinDate(Date.now()), Playlist: [queue], PlayingItemIndex: 0, StartPositionTicks: ticks, IsPlaying: false, ShuffleMode: 'Sorted', RepeatMode: 'RepeatNone' });
function state(name) { group.State = name; groupUpdate('StateUpdate', { State: name, Reason: 'Mock' }); }
function syncPlay(what, body, logged = what) {
  syncLog.push({ what: logged, body });
  switch (what) {
    case 'New':
      group = { GroupId: randomUUID().replaceAll('-', ''), GroupName: body.GroupName, State: 'Idle', Participants: ['ogsas'], LastUpdatedAt: jellyfinDate(Date.now()) };
      queue = null;
      groupUpdate('GroupJoined', group); state('Idle');
      return;
    case 'Join':
      if (other && `${body.GroupId}`.replaceAll('-', '').toLowerCase() === other.GroupId) {
        if (group) groupUpdate('GroupLeft', group.GroupId);
        group = other; other = queue = null;
        group.Participants.push('ogsas');
        groupUpdate('GroupJoined', group);
        return;
      }
      if (!group) { broadcast({ MessageType: 'SyncPlayGroupUpdate', Data: { Type: 'GroupDoesNotExist', Data: '' } }); return; }
      groupUpdate('GroupJoined', group);
      if (queue && group.GroupName === SAMS_GROUP) { playQueue(0); state('Waiting'); }
      return;
    case 'Leave':
      groupUpdate('GroupLeft', group?.GroupId);
      // Sam stays in their own group, whoever leaves it.
      if (group?.GroupName === SAMS_GROUP) { group.Participants = ['Sam']; return; }
      group = null; queue = null;
      return;
    case 'SetNewQueue': {
      if (!group) return;
      queue = { ItemId: body.PlayingQueue[0], PlaylistItemId: randomUUID().replaceAll('-', '') };
      caughtUp = true;
      playQueue(body.StartPositionTicks ?? 0);
      state('Waiting');
      return;
    }
    case 'Buffering':
      if (group?.State === 'Playing') { place += Math.max(0, Date.now() - since) * 10_000; caughtUp = false; state('Waiting'); }
      return;
    case 'Ready': {
      if (group?.State !== 'Waiting') return;
      if (caughtUp) { play(body.PositionTicks ?? 0, 1000); return; }
      const late = (place - (body.PositionTicks ?? 0)) / 10_000;
      // Paused and not where the group is: sent there, its next Ready waited for. Said to be playing: taken at its word, the
      // others alone are told to go on.
      if (!body.IsPlaying && Math.abs(late) > 500) command('Seek', place);
      else if (body.IsPlaying && late > 100) { since = Date.now(); caughtUp = true; state('Playing'); }
      else play(place, 1000);
      return;
    }
    case 'Pause': if (group) { command('Pause', body.PositionTicks ?? 0); state('Paused'); } return;
    case 'Unpause': if (group) play(0, 500); return;
    case 'Seek': if (group) { caughtUp = true; command('Seek', body.PositionTicks ?? 0); state('Waiting'); } return;
    default: return;
  }
}

/** « Watch it while it downloads » as the extension answers it (TorLinkRelay, LiveStreamController). */
async function answerArriving(method, path, q, body, res) {
  if (method !== 'GET') arrivingLog.push({ what: `${method} ${path.replace('/Mira/', '')}`, body });
  if (path === '/Mira/torlink') {
    return send(res, 200, { agent: { name: 'MAISON-PC', online: true, accepting: true, seasons: true, live: true, handover: true }, streams: true, requests: [], controls: [], downloads: arriving, placed: [] });
  }
  if (path === '/Mira/torlink/control' && method === 'POST') {
    const download = arriving.find((x) => x.id === body.id);
    if (download) Object.assign(download, body.action === 'pause' ? { status: 'paused', speed: 0 } : { status: 'downloading', speed: 6_500_000 });
    return send(res, download ? 202 : 404, undefined);
  }
  if (path === '/Mira/live' && method === 'POST') {
    live = { id: 'live1', asked: Date.now(), seconds: 14 };
    return send(res, 200, { id: live.id });
  }
  const [, id, rest = ''] = /^\/Mira\/live\/(\w+)(?:\/(.*))?$/.exec(path) ?? [];
  if (!live || id !== live.id) return send(res, 404, undefined);
  const length = liveFilm?.seconds ?? 52, here = Date.now() - live.asked > 4000, all = live.seconds >= length;
  if (!rest) {
    return send(res, 200, { id, phase: here ? all ? 6 : 4 : 2, percent: here ? 100 : Math.round((Date.now() - live.asked) / 40), eta: here ? null : 5, speed: 6_500_000, peers: 14,
      size: 4_800_000_000, source: 1, sources: 1, edge: Math.round(4_800_000_000 * Math.min(1, live.seconds / length)), seconds: here ? Math.min(live.seconds, length) : null });
  }
  if (method === 'POST' && ['next', 'stop', 'keep', 'delete'].includes(rest)) { if (rest !== 'next') live = null; return send(res, 204, undefined); }
  if (rest === 'stream' && method === 'POST') {
    if (!here) return send(res, 409, undefined);
    if (!liveFilm) return send(res, 422, { error: 'No media/live.mp4' });
    return send(res, 200, { id: 's1', name: 'The Daily Dweebs', container: 'matroska', size: 4_800_000_000, bitrate: 6_000_000, runTimeTicks: Math.round(length * tick), supportsDirectPlay: false,
      supportsDirectStream: true, transcodingUrl: `/Mira/live/${id}/hls/s1/master.m3u8`, transcodingSubProtocol: 'hls', defaultAudioStreamIndex: 1,
      mediaStreams: [{ index: 0, type: 'Video', codec: 'h264', width: 1280, height: 720 }, { index: 1, type: 'Audio', codec: 'aac', language: 'eng', channels: 2, isDefault: true },
        { index: 2, type: 'Subtitle', codec: 'subrip', language: 'fre', isExternal: false, isTextSubtitleStream: true }],
      chapters: [{ startPositionTicks: 0, name: 'Morning' }, { startPositionTicks: Math.round(length / 2 * tick), name: 'The street' }] });
  }
  const file = /^hls\/s1(?:\/(.+))?$/.exec(rest)?.[1];
  if (method === 'DELETE' || !file || !liveFilm) return send(res, method === 'DELETE' ? 204 : 404, undefined);
  const playlist = (text) => { res.writeHead(200, { 'Content-Type': 'application/vnd.apple.mpegurl' }); res.end(text); };
  const end = (n) => liveFilm.segments[n + 1]?.start ?? length, key = `?ApiKey=${q.get('ApiKey') ?? TOKEN}`;
  if (file === 'master.m3u8') {
    // Mira's name for the subtitle track, by which the player finds it (« 2:French »).
    const name = (q.get('MiraNames') ?? '').split('|').map((x) => x.split(':')).find((x) => x[0] === '2')?.[1] ?? 'Subtitles';
    return playlist(`#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-INDEPENDENT-SEGMENTS\n#EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID="subs",NAME="${name}",DEFAULT=NO,AUTOSELECT=NO,FORCED=NO,LANGUAGE="fre",URI="sub2.m3u8${key}"\n`
      + `#EXT-X-STREAM-INF:BANDWIDTH=6000000,CODECS="avc1.64001f,mp4a.40.2",VIDEO-RANGE=SDR,SUBTITLES="subs"\nmain.m3u8${key}\n`);
  }
  if (file === 'main.m3u8' || file === 'sub2.m3u8') {
    const longest = Math.max(...liveFilm.segments.map((x, n) => end(n) - x.start)), sub = file[0] === 's';
    return playlist(`#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-PLAYLIST-TYPE:VOD\n#EXT-X-TARGETDURATION:${Math.ceil(longest)}\n#EXT-X-MEDIA-SEQUENCE:0\n${sub ? '' : `#EXT-X-MAP:URI="init.mp4${key}"\n`}`
      + liveFilm.segments.map((x, n) => `#EXTINF:${(end(n) - x.start).toFixed(6)},\n${sub ? `sub2_${n}.vtt` : `${n}.m4s`}${key}\n`).join('') + '#EXT-X-ENDLIST\n');
  }
  if (file === 'init.mp4') { res.writeHead(200, { 'Content-Type': 'video/mp4' }); return res.end(liveFilm.init); }
  const piece = /^(?:sub2_)?(\d+)\.(m4s|vtt)$/.exec(file), segment = piece && liveFilm.segments[piece[1]];
  if (!segment) return send(res, 404, undefined);
  const mine = live, until = end(Number(piece[1]));
  for (let waited = 0; live === mine && mine.seconds < Math.min(until, length - 0.5); waited++) {
    if (res.destroyed) return;
    if (!waited) console.log('waits', file, 'up to', until.toFixed(1), 's, arrived', mine.seconds);
    await new Promise((done) => setTimeout(done, 200));
  }
  if (live !== mine) return send(res, 404, undefined);
  if (piece[2] === 'm4s') { res.writeHead(200, { 'Content-Type': 'video/iso.segment' }); return res.end(liveData.subarray(segment.from, segment.to)); }
  const time = (x) => new Date(x * 1000).toISOString().slice(11, 23);
  res.writeHead(200, { 'Content-Type': 'text/vtt' });
  res.end(`WEBVTT\n\n${time(segment.start + 1)} --> ${time(segment.start + 4)}\nLigne ${Number(piece[1]) + 1}\n`);
}

/** « Anime lists » as the extension answers it (AnimeWire of Core), made anew by /Mock/Lists. */
function animeLists(connected) {
  const minutesAgo = (n) => new Date(Date.now() - n * 60_000).toISOString();
  const title = (id, name, year, count, extra = {}) => ({ site: 'anilist', id, name, romaji: null, format: count === 1 ? 'MOVIE' : 'TV', year, episodes: count,
    cover: `https://s4.anilist.co/file/anilistcdn/media/anime/cover/large/bx${id}.jpg`, rating: 7.8, minutes: count === 1 ? 15 : 24, out: true, other: id + 1000, ...extra });
  const titles = {
    pioneer: title(101, 'Pioneer One', 2010, 6), second: title(102, 'Pioneer One Season 2', 2012, 6), sintel: title(103, 'Sintel', 2010, 1), spring: title(104, 'Spring', 2019, 1),
    caminandes: title(105, 'Caminandes', 2013, 3), charge: title(106, 'Charge', 2022, 1), hero: title(107, 'Hero', 2018, 1),
    cosmos: title(108, 'Cosmos Laundromat', 2015, 1), wing: title(109, 'Wing It!', 2023, 1),
  };
  const site = (name, there) => ({ site: name, offered: true, connected, name: connected ? there : null, format: 'POINT_10', problem: 'None', since: null, waiting: 0,
    watching: connected ? 1 : 0, planning: connected ? 4 : 0, completed: connected ? 12 : 0, synced: connected ? minutesAgo(2) : null, ends: null });
  const sent = (id, at, name, from, to, extra = {}) => ({ id, at: minutesAgo(at), kind: 'tick', name, from, to, sites: ['anilist', 'mal'], status: 'Watching', undone: false, ...extra });
  return {
    titles, chosen: false,
    entries: { 101: { status: 'Watching', progress: 1, score: 80, again: false }, 103: { status: 'Planning', progress: 0, score: 0, again: false }, 104: { status: 'Completed', progress: 1, score: 90, again: false },
      105: { status: 'Planning', progress: 0, score: 0, again: false }, 106: { status: 'Planning', progress: 0, score: 0, again: false } },
    state: {
      sites: [site('anilist', 'alex_watches'), site('mal', 'alex')], choices: { tick: true, private: false, discover: true, follows: null },
      sent: connected ? [sent('s1', 4, 'Pioneer One', 1, 1), sent('s2', 1500, 'Spring', 1, 1, { status: 'Completed' }), sent('s3', 1600, 'Caminandes', 0, 0, { kind: 'add', status: 'Planning', sites: ['anilist'] })] : [],
      unsure: connected ? [{ key: `film:${films[3].Id}`, itemId: films[3].Id, name: 'Cosmos Laundromat', season: null, episode: 1, said: true }] : [],
      differ: null, first: null, admin: administrator, ownClient: false,
    },
  };
}
function answerLists(method, path, q, body, res) {
  const { state, titles, entries } = lists, all = Object.values(titles);
  const connected = state.sites.filter((x) => x.connected);
  if (method !== 'GET') listsLog.push({ what: `${method} ${path}`, body });
  if (method === 'GET' && path === '') return send(res, 200, state);
  if (method === 'GET' && path === '/image') {
    if (!/^https:\/\/s4\.anilist\.co\/[\w/.-]+$/.test(q.get('url') ?? '')) return send(res, 400, undefined);
    res.writeHead(200, { 'Content-Type': 'image/png', 'Cache-Control': 'public, max-age=31536000' });
    return res.end(png('anime' + q.get('url'), 230, 345));
  }
  if (method === 'PUT' && path === '/choices') { Object.assign(state.choices, body); return send(res, 204, undefined); }
  if (method === 'DELETE') { for (const x of state.sites) if (path === '/' + x.site) x.connected = false; return send(res, 204, undefined); }
  if (method === 'GET' && path === '/page') {
    if (!connected.length) return send(res, 204, undefined);
    const card = (x, more = {}) => ({ title: x, entry: entries[x.id] ?? null, itemId: null, playId: null, season: null, episode: null, tmdb: null, tmdbShow: false, ...more });
    const next = episodes[Math.min(episodes.length - 1, entries[101].progress)];
    return send(res, 200, {
      site: 'anilist', name: 'alex_watches', format: 'POINT_10', watching: 1, planning: 4, completed: 12, synced: state.sites[0].synced, problem: 'None',
      ready: [card(titles.pioneer, { itemId: SERIES, playId: next.Id, season: 1, episode: next.IndexNumber }), card(titles.sintel, { itemId: films[0].Id, playId: films[0].Id })],
      toGet: [card(titles.charge, { tmdb: 9301 }), card(titles.caminandes)],
      next: [titles.second, titles.wing].filter((x) => !entries[x.id]).map((x) => card(x)),
      finished: [card(titles.spring, { itemId: films[2].Id, playId: films[2].Id })],
    });
  }
  const asked = /^\/title\/(\w+)$/.exec(path);
  if (method === 'GET' && asked) {
    const anime = { [SERIES]: titles.pioneer, [films[0].Id]: titles.sintel, [films[2].Id]: titles.spring, [films[3].Id]: lists.chosen || null }[asked[1]];
    if (anime === undefined || !connected.length) return send(res, 200, { state: 'none', key: null, season: null, sites: null, follows: null, chosen: false, ticked: 0 });
    if (!anime) return send(res, 200, { state: 'unsure', key: state.unsure[0]?.key ?? null, season: null, sites: null, follows: null, chosen: false, ticked: 0 });
    return send(res, 200, {
      state: 'linked', key: `k${anime.id}`, season: anime === titles.pioneer ? 1 : null, follows: 'anilist', chosen: anime === lists.chosen, ticked: anime === titles.pioneer ? 1 : 0,
      sites: connected.map((x) => ({ site: x.site, title: x.site === 'mal' ? { ...anime, site: 'mal', id: anime.other, other: anime.id } : anime, entry: entries[anime.id] ?? null, format: 'POINT_10', problem: 'None' })),
    });
  }
  if (method === 'PUT' && path === '/entry') {
    const anime = all.find((x) => x.id === body.anilist), now = entries[anime?.id] ?? { status: 'Planning', progress: 0, score: 0, again: false };
    if (!anime) return send(res, 400, undefined);
    entries[anime.id] = { ...now, status: body.status ?? now.status, progress: body.progress ?? now.progress, score: body.score ?? now.score };
    return send(res, 200, { failed: [] });
  }
  if (method === 'GET' && path === '/search') { const text = (q.get('q') ?? '').toLowerCase(); return send(res, 200, { found: all.filter((x) => x.name.toLowerCase().includes(text)) }); }
  if (method === 'PUT' && path === '/link') {
    lists.chosen = all.find((x) => x.id === body.anilist) ?? false;
    state.unsure = [];
    return send(res, 204, undefined);
  }
  const undone = /^\/journal\/(\w+)\/undo$/.exec(path);
  if (method === 'POST' && undone) { const line = state.sent.find((x) => x.id === undone[1]); if (line) line.undone = true; return send(res, 200, { whole: true }); }
  if (method === 'POST' && ['/said', '/aside'].includes(path)) return send(res, 204, undefined);
  return send(res, 404, undefined);
}

const server = http.createServer(async (req, res) => {
  const url = new URL(req.url, 'http://localhost');
  // The gateway of a friend's party's guests: Jellyfin's paths under /Mira/guest, with the guest's token.
  const guest = url.pathname.startsWith('/Mira/guest/');
  const path = guest ? url.pathname.slice('/Mira/guest'.length) : url.pathname, q = url.searchParams;
  let raw = ''; for await (const part of req) raw += part;
  console.log(req.method, req.url);
  if (!url.pathname.startsWith('/Mock/')) { asked.push(`${new Date().toISOString().slice(17, 23)} :${req.socket.localPort} ${req.method} ${req.url.slice(0, 90)}`); if (asked.length > 60) asked.shift(); }
  if (path === '/Mock/Asked') return send(res, 200, asked);
  if (req.method === 'POST' && ['/Mock/Slow', '/Mock/Down', '/Mock/Revoke', '/Mock/Up'].includes(path)) {
    slow = path === '/Mock/Slow' ? Math.min(60_000, Math.max(0, Number(q.get('ms') ?? 3000))) : 0;
    down = path === '/Mock/Down';
    revoked = path === '/Mock/Revoke';
    if (revoked) for (const socket of sockets) socket.destroy();
    if (down && q.get('socket') !== 'keep') for (const socket of sockets) socket.destroy();
    whole = path === '/Mock/Up' && q.get('whole') === '1';
    if (path === '/Mock/Up') {
      gone = other = null;
      if (group?.GroupName === SAMS_GROUP) group = queue = null;
      administrator = extension = homeOn = homeGone = discoverOn = seasonSync = false; homeTries = 5; arriving = live = null; arrivingLog.length = 0; lists = null; listsLog.length = 0; moved = false;
      if (shortEpisodes) {
        shortEpisodes = false;
        for (const x of episodes.splice(episodesAsMade.length)) for (const all of [everything, known]) all.splice(all.indexOf(x), 1);
        for (const [n, x] of episodes.entries()) Object.assign(x, episodesAsMade[n]);
      }
      homeDevices.clear(); pageSize = pageFails = lateSeasons = subtitleMisses = 0; partyMade = 1;
      boxSets.splice(0, boxSets.length, ...firstBoxSets());
      for (const x of known) withoutAdded(x);
    }
    return send(res, 204, undefined);
  }
  if (req.method === 'POST' && path === '/Mock/Pages') { pageSize = Math.max(0, Number(q.get('size') ?? 2)); pageFails = pageSize ? 1 : 0; return send(res, 204, undefined); }
  if (path === '/Mock/SubtitleHiccup') {
    if (req.method === 'POST') { subtitleMisses = 1; subtitlesGiven = 0; return send(res, 204, undefined); }
    return send(res, 200, { given: subtitlesGiven });
  }
  if (req.method === 'POST' && path === '/Mock/Subtitles') {
    const item = known.find((x) => x.Id === q.get('id'));
    if (!item?.MediaSources) return send(res, 404, undefined);
    if (q.get('gone') === '1') withoutAdded(item); else item.MediaSources[0].MediaStreams.push({ Index: 4, ...ADDED });
    broadcast({ MessageType: 'LibraryChanged', Data: { ItemsUpdated: [item.Id], ItemsAdded: [], ItemsRemoved: [], FoldersAddedTo: [], FoldersRemovedFrom: [], CollectionFolders: [] } });
    return send(res, 204, undefined);
  }
  if (path === '/Mock/Grid') { if (req.method === 'POST') gridLog.length = 0; return send(res, req.method === 'POST' ? 204 : 200, req.method === 'POST' ? undefined : gridLog); }
  if (req.method === 'POST' && path === '/Mock/LateSeasons') { lateSeasons = Math.min(30_000, Math.max(0, Number(q.get('ms') ?? 3000))); return send(res, 204, undefined); }
  if (req.method === 'POST' && path === '/Mock/ShortEpisodes') {
    shortEpisodes = true;
    // ?more=2: that many episodes after the third, for a run long enough for « Are you still watching? ».
    for (let left = Number(q.get('more') ?? 0); left > 0; left--) {
      const number = episodes.length + 1, more = episode(number, `Episode ${number}`, { Id: `f${number}`.padEnd(32, '0') });
      for (const all of [episodes, everything, known]) all.push(more);
    }
    for (const x of episodes) { x.RunTimeTicks = Math.round(mp4Seconds(clip) * tick); x.UserData = { ...x.UserData, Played: false, PlaybackPositionTicks: 0 }; x.MediaSources = [mediaSource(x)]; }
    return send(res, 204, undefined);
  }
  if (req.method === 'POST' && path === '/Mock/Gone') { gone = q.get('id'); return send(res, 204, undefined); }
  if (req.method === 'POST' && path === '/Mock/OtherGroup') {
    other = { GroupId: OTHER_GROUP, GroupName: "Alex's group", State: 'Idle', Participants: ['Alex'], LastUpdatedAt: jellyfinDate(Date.now()) };
    return send(res, 204, undefined);
  }
  if (req.method === 'POST' && path === '/Mock/SeasonSync') { seasonSync = true; return send(res, 204, undefined); }
  if (req.method === 'POST' && path === '/Mock/Admin') { administrator = true; return send(res, 204, undefined); }
  if (req.method === 'POST' && path === '/Mock/Extension') { extension = true; return send(res, 204, undefined); }
  if (req.method === 'POST' && path === '/Mock/Discover') { discoverOn = true; discoverLog.length = 0; return send(res, 204, undefined); }
  if (path === '/Mock/DiscoverLog') return send(res, 200, discoverLog);
  if (req.method === 'POST' && path === '/Mock/Lists') { lists = animeLists(q.get('state') !== 'none'); listsLog.length = 0; discoverOn = true; return send(res, 204, undefined); }
  if (path === '/Mock/ListsLog') return send(res, 200, listsLog);
  if (req.method === 'POST' && path === '/Mock/Arriving') { arriving = downloadsUnderWay(); live = null; arrivingLog.length = 0; discoverOn = extension = true; return send(res, 204, undefined); }
  if (req.method === 'POST' && path === '/Mock/Arrived') { if (live) live.seconds = Number(q.get('seconds') ?? 1e6); return send(res, 204, undefined); }
  if (req.method === 'POST' && path === '/Mock/Rename') { account = { ...account, name: q.get('name') ?? 'Alicia' }; return send(res, 204, undefined); }
  if (path === '/Mock/ArrivingLog') return send(res, 200, arrivingLog);
  if (req.method === 'POST' && path === '/Mock/HomeOff') { homeOn = false; homeGone = true; homeDevices.clear(); return send(res, 204, undefined); }
  if (req.method === 'POST' && path === '/Mock/Home') { homeOn = true; homeGone = false; homeTries = 5; return send(res, 204, undefined); }
  if (req.method === 'POST' && path === '/Mock/Moved') { moved = true; for (const socket of sockets) if (socket.localPort === port) socket.destroy(); return send(res, 204, undefined); }
  if (path === '/Mock/HomeLog') return send(res, 200, homeLog);
  if (path === '/Mock/Mark' && req.method === 'POST') { marks.push({ name: q.get('name') ?? '', at: Date.now() }); return send(res, 204, undefined); }
  if (path === '/Mock/Marks') return send(res, 200, marks);
  if ((down || moved && req.socket.localPort === port) && !path.startsWith('/Mock/')) { req.socket.destroy(); return; }
  // The page of Mira's extension, served to anyone; without the extension, as on most servers, Jellyfin has none (404).
  if (url.pathname === '/Mira/') {
    if (!extension) return send(res, 404, undefined);
    res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' });
    return res.end('<!doctype html><title>Mira</title>');
  }
  // « Discover » (/Mira/discover of the extension, 0.9.20): TMDB's answers as the server relays them, for the saga Sintel
  // and Spring are part of (TmdbCollection 9900), the genre most of the films have (Animation) and what comes out;
  // its pictures drawn here, only for the account's token (as the extension serves them). Without /Mock/Discover,
  // Jellyfin's own 404, as on a server with an older extension.
  if (url.pathname === '/Mira/discover' || url.pathname.startsWith('/Mira/discover/')) {
    const token = (req.headers.authorization ?? '').includes(`Token="${TOKEN}"`);
    discoverLog.push(`${req.method} ${url.pathname}${url.search} ${!discoverOn ? 404 : token ? 200 : 401}`);
    if (!discoverOn) return send(res, 404, undefined);
    if (!token) return send(res, 401, undefined);
    if (url.pathname === '/Mira/discover') return send(res, 200, { version: 1 });
    if (url.pathname === '/Mira/discover/image') {
      const picture = /^\/t\/p\/w(\d+)\/([A-Za-z0-9_-]+)\.(?:jpg|png)$/.exec(q.get('path') ?? '');
      if (!picture) return send(res, 400, undefined);
      const width = Math.min(800, Number(picture[1])), backdrop = picture[2].endsWith('b');
      res.writeHead(200, { 'Content-Type': 'image/png', 'Cache-Control': 'public, max-age=31536000' });
      return res.end(png('tmdb' + picture[2], width, Math.round(backdrop ? width * 9 / 16 : width * 1.5)));
    }
    if (url.pathname !== '/Mira/discover/api') return send(res, 404, undefined);
    const tmdbFilm = (id, title, date, extra = {}) => ({ id, title, release_date: date, poster_path: `/p${id}.jpg`, backdrop_path: `/p${id}b.jpg`, vote_count: 400,
      vote_average: 7.1, popularity: 1000 - id / 10, genre_ids: [16], original_language: 'en', overview: `${title}, an open movie of the Blender Studio.`, ...extra });
    const asked = q.get('path') ?? '';
    if (asked === '/3/collection/9900') {
      return send(res, 200, { id: 9900, name: 'Blender Open Movies', parts: [
        tmdbFilm(45745, 'Sintel', '2010-09-27'), tmdbFilm(9301, 'Charge', '2022-05-10', { vote_count: 4000 }), tmdbFilm(9302, 'Wing It!', '2023-07-05'), tmdbFilm(9303, 'Next Open Movie', '2031-01-15'),
      ] });
    }
    if (asked === '/3/discover/movie') return send(res, 200, { results: [tmdbFilm(9401, 'Coffee Run', '2020-05-29'), tmdbFilm(9402, 'Hero', '2018-04-16'), tmdbFilm(9302, 'Wing It!', '2023-07-05')] });
    // The week's trends (« La une »): the number one beside the pick, the Top 10 under it.
    if (asked === '/3/trending/all/week') {
      return send(res, 200, { results: [9601, 9602, 9603, 9604, 9605, 9606].map((id) => ({ ...tmdbFilm(id, `Trend ${id - 9600}`, '2024-02-0' + (id - 9600)), media_type: 'movie' })) });
    }
    // A download's name and year looked up for its poster (« Watch it while it downloads »).
    if (asked === '/3/search/movie') return send(res, 200, { results: [tmdbFilm(9701, q.get('query') ?? '', '2017-11-15')] });
    if (asked === '/3/search/tv') {
      const { title, release_date, ...show } = tmdbFilm(9702, '', '2013-11-24');
      return send(res, 200, { results: [{ ...show, name: q.get('query') ?? '', first_air_date: release_date }] });
    }
    if (asked === '/3/movie/upcoming') return send(res, 200, { results: [tmdbFilm(9501, 'Gold', '2030-03-01'), tmdbFilm(9401, 'Coffee Run', '2020-05-29')] });
    const movie = /^\/3\/movie\/(\d+)$/.exec(asked);
    if (movie) {
      return send(res, 200, { ...tmdbFilm(Number(movie[1]), movie[1] === '9301' ? 'Charge' : 'Open Movie', '2022-05-10'), runtime: 4, imdb_id: 'tt0000001',
        tagline: 'An old man defends his oil station.', genres: [{ id: 16, name: 'Animation' }, { id: 28, name: 'Action' }],
        videos: { results: [{ site: 'YouTube', type: 'Trailer', key: 'mira-check-1', official: true }] }, release_dates: { results: [] } });
    }
    return send(res, 404, { status_code: 34 });
  }
  // The downloads under way, and the one playing while it comes (/Mock/Arriving). Without it, Jellyfin's own 404.
  if (arriving && (url.pathname === '/Mira/torlink' || url.pathname.startsWith('/Mira/torlink/') || url.pathname.startsWith('/Mira/live'))) {
    if (!`${req.headers.authorization ?? ''}${url.search}`.includes(TOKEN)) return send(res, 401, undefined);
    return answerArriving(req.method, url.pathname, q, raw ? JSON.parse(raw) : {}, res);
  }
  if (url.pathname === '/Mira/lists' || url.pathname.startsWith('/Mira/lists/')) {
    if (!lists) return send(res, 404, undefined);
    if (!(req.headers.authorization ?? '').includes(`Token="${TOKEN}"`)) return send(res, 401, undefined);
    return answerLists(req.method, url.pathname.slice('/Mira/lists'.length), q, raw ? JSON.parse(raw) : {}, res);
  }
  // « Le foyer », the family's side: no Jellyfin session, the home token in X-Mira-Home (HomeController of the extension).
  if (url.pathname === '/Mira/home' || url.pathname.startsWith('/Mira/home/') && !['/Mira/home/settings', '/Mira/home/tailnet'].includes(url.pathname) && !/^\/Mira\/home\/(profiles\/[^/]+|password|devices\/)/.test(url.pathname)) {
    if (!homeOn && !homeGone) { res.writeHead(404, { 'Content-Type': 'text/plain' }); return res.end('Not found'); }
    if (url.pathname === '/Mira/home') return send(res, 200, { home: homeOn });
    const body = JSON.parse(raw || '{}');
    if (url.pathname === '/Mira/home/join' && req.method === 'POST') {
      homeLog.push({ what: 'join', name: body.name ?? '' });
      if (homeGone) return send(res, 404, { error: 'This Jellyfin has no home.' });
      if (body.password !== 'family-home') return send(res, 401, { error: 'That’s not the home’s password.' });
      const token = randomUUID().replaceAll('-', '');
      const deviceId = 'mira-home-' + createHash('sha256').update(body.device ?? '').digest('hex').slice(0, 16);
      homeDevices.set(token, { name: body.name ?? '', deviceId, profile: null });
      return send(res, 200, { token, profiles: homeProfiles, current: null, deviceId });
    }
    const device = homeDevices.get(req.headers['x-mira-home'] ?? '');
    if (!device) return send(res, 401, { error: 'This device is no longer in the home.' });
    if (url.pathname === '/Mira/home/profiles') return send(res, 200, { profiles: homeProfiles, current: device.profile, deviceId: device.deviceId });
    if (url.pathname === '/Mira/home/open' && req.method === 'POST') {
      const profile = homeProfiles.find((x) => x.id === body.profile);
      homeLog.push({ what: 'open', profile: profile?.name ?? '', pin: body.pin ? 'sent' : 'none' });
      if (!profile) return send(res, 404, { error: 'This profile is no longer in the home.' });
      if (profile.pin) {
        if (homeTries <= 0) return send(res, 429, { error: 'Too many tries: wait a few minutes.', pin: true, wait: 300 });
        if (!body.pin) return send(res, 403, { error: 'This profile has a PIN.', pin: true, left: homeTries });
        if (body.pin !== '2580') { homeTries--; return send(res, 403, { error: 'That’s not the right PIN.', pin: true, left: homeTries }); }
        homeTries = 5;
      }
      device.profile = profile.id;
      revoked = false;
      account = { id: profile.id, name: profile.name };
      return send(res, 200, { accessToken: TOKEN, userId: profile.id, userName: profile.name, serverId: SERVER_ID, deviceId: device.deviceId });
    }
    if (url.pathname === '/Mira/home/leave' && req.method === 'POST') {
      homeLog.push({ what: 'leave' });
      homeDevices.delete(req.headers['x-mira-home']);
      return send(res, 204, undefined);
    }
    if (url.pathname === '/Mira/home/close' && req.method === 'POST') { device.profile = null; return send(res, 204, undefined); }
    return send(res, 404, { error: 'Not found.' });
  }
  // Where « Sync the season » put each episode's French subtitles (Jellyfin's index 3): 0.3 s earlier. Without
  // /Mock/SeasonSync, Jellyfin's own 404, as on a server without the extension.
  if (url.pathname === '/Mira/subtitles/sync/kept') {
    if (!seasonSync) return send(res, 404, undefined);
    const ids = (q.get('ids') ?? '').split(',').filter((id) => episodes.some((x) => x.Id === id));
    return send(res, 200, Object.fromEntries(ids.map((id) => [id, [{ stream: 3, shift: -0.3, ratio: 1 }]])));
  }
  if (url.pathname.startsWith('/Mira/party/')) return url.pathname.endsWith(`/${partyCode()}`) ? send(res, 200, { host: 'Sam' }) : send(res, 404, undefined);
  if (url.pathname === '/Mira/guest/open' && req.method === 'POST') {
    const body = JSON.parse(raw || '{}');
    if (body.party !== partyCode() || !/^[A-Za-z0-9_-]{16,64}$/.test(body.device ?? '')) return send(res, 404, { error: 'This party link no longer exists.' });
    guestName = body.guest || 'Guest';
    return send(res, 200, { token: guestToken(), userId: GUEST_ID, userName: guestName, serverId: SERVER_ID, host: 'Sam' });
  }
  if (path === '/Mock/PartyAgain' && req.method === 'POST') { partyMade++; group = queue = null; return send(res, 204, undefined); }
  // The host, Sam, opens their group (the test says when); ?item=…, with that title on.
  if (path === '/Mock/PartyGroup' && req.method === 'POST') {
    group = { GroupId: randomUUID().replaceAll('-', ''), GroupName: SAMS_GROUP, State: 'Idle', Participants: ['Sam'], LastUpdatedAt: jellyfinDate(Date.now()) };
    queue = q.get('item') ? { ItemId: q.get('item'), PlaylistItemId: randomUUID().replaceAll('-', '') } : null;
    return send(res, 204, undefined);
  }
  if (path === '/System/Info/Public') return send(res, 200, { LocalAddress: `http://127.0.0.1:${homeOn ? port + 1 : port}`, ServerName: 'Maison', Version: '12.1.0', ProductName: 'Jellyfin Server', Id: SERVER_ID, StartupWizardCompleted: true });
  if (path === '/Mock/Reports') return send(res, 200, reports);
  if (path === '/Mock/PlaybackInfo') return send(res, 200, asks);
  if (path === '/Mock/SyncPlay') return send(res, 200, { group, queue, requests: syncLog });
  if (path === '/Mock/GroupFriends') {
    if (!group) return send(res, 409, undefined);
    friendsNewer = q.get('newer') === '1';
    group.Participants = [group.Participants[0], 'Alex', 'Sam', 'Léa'];
    groupUpdate('UserJoined', 'Alex');
    return send(res, 204, undefined);
  }
  // The stream needs no header: AVPlayer reads it by its address, the session in it (ApiKey).
  const video = /^\/Videos\/([0-9a-f]+)\/stream\.mp4$/.exec(path);
  if (video) {
    if (q.get('ApiKey') !== (guest ? guestToken() : TOKEN)) return send(res, 401, undefined);
    const data = filmData && (whole || video[1] === films[0].Id) ? filmData : clip;
    const range = /bytes=(\d+)-(\d*)/.exec(req.headers.range ?? '');
    if (!range) {
      res.writeHead(200, { 'Content-Type': 'video/mp4', 'Content-Length': data.length, 'Accept-Ranges': 'bytes' });
      return res.end(req.method === 'HEAD' ? undefined : data);
    }
    const start = Number(range[1]), end = Math.min(data.length - 1, range[2] ? Number(range[2]) : data.length - 1);
    res.writeHead(206, { 'Content-Type': 'video/mp4', 'Content-Length': end - start + 1, 'Content-Range': `bytes ${start}-${end}/${data.length}`, 'Accept-Ranges': 'bytes' });
    return res.end(req.method === 'HEAD' ? undefined : data.subarray(start, end + 1));
  }
  if (path === '/System/Ping') { res.writeHead(200, { 'Content-Type': 'text/plain' }); return res.end('Jellyfin Server'); }
  // Tears of Steel's own pictures, as a title of a real library has.
  const file = path === `/Items/${films[1].Id}/Images/Backdrop/0` ? 'backdrop.jpg' : path === `/Items/${films[1].Id}/Images/Logo` ? 'logo.png' : null;
  if (file) {
    res.writeHead(200, { 'Content-Type': file.endsWith('.png') ? 'image/png' : 'image/jpeg', 'Cache-Control': 'public, max-age=31536000' });
    return res.end(readFileSync(new URL(`media/${file}`, import.meta.url)));
  }
  const tile = /^\/Videos\/([0-9a-f]+)\/Trickplay\/(\d+)\/(\d+)\.jpg$/.exec(path);
  if (tile) {
    if (!(req.headers.authorization ?? '').includes(`Token="${guest ? guestToken() : TOKEN}"`)) return send(res, 401, undefined);
    const file = new URL(`${tile[2]}/${tile[3]}.jpg`, trickplayUrl);
    if (!trickplay || tile[1] !== films[0].Id || !existsSync(file)) return send(res, 404, undefined);
    res.writeHead(200, { 'Content-Type': 'image/jpeg' });
    return res.end(readFileSync(file));
  }
  const image = /^\/Items\/([0-9a-f]+)\/Images\/(Primary|Thumb|Backdrop)(?:\/\d+)?$/.exec(path);
  if (image) {
    const width = Math.min(1200, Math.max(40, Number(q.get('maxWidth') ?? 400)));
    const poster = image[2] === 'Primary' && !episodes.some((x) => x.Id === image[1]);
    const height = Math.round(poster ? width * 1.5 : width * 9 / 16);
    res.writeHead(200, { 'Content-Type': 'image/png', 'Cache-Control': 'public, max-age=31536000' });
    return res.end(png(image[1] + image[2], width, height));
  }
  if (path === '/Users/AuthenticateByName' && req.method === 'POST') {
    const body = JSON.parse(raw || '{}');
    if (body.Pw !== 'mira') return send(res, 401, undefined);
    revoked = false;
    account = { id: ACCOUNT_ID, name: body.Username };
    return send(res, 200, { User: { Id: ACCOUNT_ID, Name: body.Username, ServerId: SERVER_ID }, AccessToken: TOKEN, ServerId: SERVER_ID });
  }
  if ((revoked && !guest) || !(req.headers.authorization ?? '').includes(`Token="${guest ? guestToken() : TOKEN}"`)) return send(res, 401, undefined);
  if (slow) await new Promise((resolve) => setTimeout(resolve, slow));
  if (path === '/Sessions/Logout') { if (guest) syncLog.push({ what: 'GuestLogout', body: {} }); return send(res, 204, undefined); }
  if (path === '/Sessions/Capabilities') return send(res, 204, undefined);
  if (path === '/GetUtcTime') { const now = jellyfinDate(Date.now()); return send(res, 200, { RequestReceptionTime: now, ResponseTransmissionTime: now }); }
  if (path === '/SyncPlay/List') return send(res, 200, [group, other].filter(Boolean));
  // Each one's app and version, to the members of the group (Mira's extension, GET Mira/group).
  if (path === '/Mira/group') {
    const own = /Version="([^"]*)"/.exec(req.headers.authorization ?? '')?.[1] ?? '';
    const friends = { Alex: ['Mira', friendsNewer ? '99.0.0' : own], Sam: ['Mira', '0.0.9'], 'Léa': ['Jellyfin Web', '12.4.0'] };
    return send(res, 200, { apps: (group?.Participants ?? []).map((name) => ({ name, client: friends[name]?.[0] ?? 'Mira', version: friends[name]?.[1] ?? own })) });
  }
  const sync = /^\/SyncPlay\/(\w+)$/.exec(path);
  if (sync && req.method === 'POST') {
    if (guest && sync[1] === 'Join' && group && !group.Participants.includes(guestName)) group.Participants.push(guestName);
    syncPlay(sync[1], JSON.parse(raw || '{}'), guest ? 'Guest' + sync[1] : sync[1]);
    return send(res, 204, undefined);
  }
  // « Le foyer », the administrator's side (with the account's session).
  if (url.pathname === '/Mira/home/settings') {
    if (!administrator) return send(res, 403, undefined);
    const accounts = [{ id: 'a0a0a0a0b1b1b1b1c2c2c2c2d3d3d3d3', name: 'Alex', imageTag: null, admin: true, disabled: false, offered: false, pin: false, allLibraries: true, maxRating: null },
      ...homeProfiles.map((x) => ({ id: x.id, name: x.name, imageTag: null, admin: false, disabled: false, offered: true, pin: x.pin, allLibraries: x.pin, maxRating: x.pin ? null : 'PG-13' }))];
    const devices = [...homeDevices.values()].map((x, i) => ({ id: `device${i}`, name: x.name, joined: new Date().toISOString(), seen: new Date().toISOString(), profile: x.profile,
      profileName: homeProfiles.find((p) => p.id === x.profile)?.name ?? null }));
    return send(res, 200, { home: homeOn, changed: new Date().toISOString(), minPassword: 8, stays: devices.some((x) => x.profile), profiles: accounts, devices });
  }
  if (url.pathname === '/Mira/home/tailnet') {
    return send(res, 200, { connected: false, server: '100.88.12.34', port: 8096, policy: null,
      setup: { tag: 'tag:mira-home', tagOwners: '"tagOwners": { "tag:mira-home": ["autogroup:admin"] }', grant: '{ "src": ["tag:mira-home"], "dst": ["100.88.12.34"], "ip": ["tcp:8096"] }', scopes: ['auth_keys', 'devices:core', 'policy_file'] } });
  }
  if (url.pathname.startsWith('/Mira/home/') && ['PUT', 'DELETE', 'POST'].includes(req.method)) return send(res, administrator ? 204 : 403, undefined);
  // The account's policy: allowed to manage collections, not an administrator (but after /Mock/Admin).
  if (path === '/Users/Me') return send(res, 200, { Id: account.id, Name: account.name, Policy: { IsAdministrator: administrator, EnableCollectionManagement: true } });
  if (path === '/Items' && q.get('locationTypes') === 'Virtual') return send(res, 200, list(virtualEpisodes));
  if (path === '/Items' && q.get('includeItemTypes') === 'BoxSet') {
    // Search (searchTerm) finds them by name, as Jellyfin; Home's row and the sheet list them all.
    const term = (q.get('searchTerm') ?? '').toLowerCase();
    return send(res, 200, list(boxSets.filter((x) => !term || x.Name.toLowerCase().includes(term)).map(boxSet)));
  }
  // A collection's page: the collection itself, then its titles (Items?parentId=).
  const ownBox = /^\/Items\/([0-9a-f]+)$/.exec(path) && boxSets.find((x) => x.Id === path.slice('/Items/'.length));
  if (ownBox) return send(res, 200, boxSet(ownBox));
  const inBox = path === '/Items' && boxSets.find((x) => x.Id === q.get('parentId'));
  if (inBox) return send(res, 200, listed(known.filter((x) => inBox.titles.includes(x.Id)), q));
  const holding = /^\/Items\/([0-9a-f]+)\/Collections$/.exec(path);
  if (holding) return send(res, 200, list(boxSets.filter((x) => x.titles.includes(holding[1])).map(boxSet)));
  if (path === '/Collections' && req.method === 'POST') {
    const made = { Id: randomUUID().replaceAll('-', ''), Name: q.get('name') ?? '', Type: 'BoxSet', Path: `/config/data/collections/${q.get('name')} [boxset]`, titles: (q.get('ids') ?? '').split(',').filter(Boolean) };
    boxSets.push(made);
    return send(res, 200, { Id: made.Id });
  }
  const filling = /^\/Collections\/([0-9a-f]+)\/Items$/.exec(path);
  if (filling) {
    const box = boxSets.find((x) => x.Id === filling[1]);
    if (!box) return send(res, 404, undefined);
    const ids = (q.get('ids') ?? '').split(',').filter(Boolean);
    box.titles = req.method === 'DELETE' ? box.titles.filter((x) => !ids.includes(x)) : [...new Set([...box.titles, ...ids])];
    return send(res, 204, undefined);
  }
  if (path === '/UserItems/Resume') return send(res, 200, listed([episodes[1], films[0]], q));
  if (path === '/Shows/NextUp') return send(res, 200, listed([q.get('seriesId') ? episodes[1] : episodes[2]], q));
  // An account that shows missing episodes (Jellyfin's « Display missing episodes within seasons »): as Jellyfin 12.1,
  // its episodes and seasons come with the virtual ones (and a season of missing episodes only) unless isMissing=false.
  const missingToo = q.get('isMissing') !== 'false';
  if (path === `/Items/${SERIES}/SpecialFeatures`) return send(res, 200, seriesExtras);
  if (path === `/Items/${films[1].Id}/SpecialFeatures`) return send(res, 200, filmExtras);
  // « More like this »: the other films and the series, as Jellyfin finds them close.
  const like = /^\/Items\/([0-9a-f]+)\/Similar$/.exec(path);
  if (like) return send(res, 200, listed([...films, series].filter((x) => x.Id !== like[1]).slice(0, Number(q.get('limit') ?? 12)), q));
  if (path === `/Shows/${SERIES}/Seasons`) {
    if (lateSeasons) await new Promise((resolve) => setTimeout(resolve, lateSeasons));
    return send(res, 200, list([{ Id: SEASON, Name: 'Season 1', Type: 'Season', IndexNumber: 1, SeriesId: SERIES },
      ...(missingToo ? [{ Id: MISSING_SEASON, Name: 'Season 2', Type: 'Season', IndexNumber: 2, SeriesId: SERIES, LocationType: 'Virtual' }] : [])]));
  }
  if (path === `/Shows/${SERIES}/Episodes`) {
    const shown = missingToo ? [...episodes, ...virtualEpisodes] : episodes;
    const from = Math.max(0, shown.findIndex((x) => x.Id === q.get('startItemId')));
    return send(res, 200, list(shown.slice(from, from + Number(q.get('limit') ?? 100))));
  }
  const parts = /^\/Videos\/([0-9a-f]+)\/AdditionalParts$/.exec(path);
  if (parts) return send(res, 200, list(parts[1] === parted.Id ? [secondPart] : []));
  const playback = /^\/Items\/([0-9a-f]+)\/PlaybackInfo$/.exec(path);
  if (playback && req.method === 'POST') {
    const item = known.find((x) => x.Id === playback[1]);
    if (!item?.MediaSources) return send(res, 404, undefined);
    const body = JSON.parse(raw || '{}'), session = `play-${reports.length}`;
    asks.push({ item: item.Id, source: body.MediaSourceId ?? null, audio: body.AudioStreamIndex ?? null, subtitles: body.SubtitleStreamIndex ?? null });
    // The tracks asked, read for the file named only: Jellyfin's own default ones otherwise.
    const named = body.MediaSourceId === item.MediaSources[0].Id;
    if (item === converted && body.SubtitleStreamIndex === -1 && !body.StartTimeTicks) {
      const source = { ...item.MediaSources[0], Container: 'mkv', SupportsDirectPlay: false, SupportsDirectStream: false, TranscodingSubProtocol: 'hls',
        TranscodingUrl: `/videos/${item.Id}/master.m3u8?MediaSourceId=${item.Id}&PlaySessionId=${session}&AudioStreamIndex=${(named ? body.AudioStreamIndex : null) ?? 1}` };
      return send(res, 200, { MediaSources: [source], PlaySessionId: session });
    }
    return send(res, 200, { MediaSources: item.MediaSources, PlaySessionId: session });
  }
  const download = /^\/Items\/([0-9a-f]+)\/Download$/.exec(path);
  if (download) {
    if (!known.some((x) => x.Id === download[1] && x.MediaSources)) return send(res, 404, undefined);
    // The second file lasts longer than the clip: on a slow Mac its 10 s were over before the test had looked at them.
    const file = download[1] === secondPart.Id ? filmData ?? clip : clip;
    const range = /bytes=(\d+)-(\d*)/.exec(req.headers.range ?? '');
    if (!range) {
      res.writeHead(200, { 'Content-Type': 'video/mp4', 'Content-Length': file.length, 'Accept-Ranges': 'bytes' });
      return res.end(file);
    }
    const start = Number(range[1]), end = Math.min(file.length - 1, range[2] ? Number(range[2]) : file.length - 1);
    res.writeHead(206, { 'Content-Type': 'video/mp4', 'Content-Length': end - start + 1, 'Content-Range': `bytes ${start}-${end}/${file.length}`, 'Accept-Ranges': 'bytes' });
    return res.end(file.subarray(start, end + 1));
  }
  if (path === `/videos/${converted.Id}/master.m3u8`) {
    res.writeHead(200, { 'Content-Type': 'application/vnd.apple.mpegurl' });
    return res.end(`#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=300000,CODECS="avc1.64001e,mp4a.40.2"\nmain.m3u8?${q}\n`);
  }
  if (path === `/videos/${converted.Id}/main.m3u8`) {
    const lines = ['#EXTM3U', '#EXT-X-VERSION:7', '#EXT-X-TARGETDURATION:3', '#EXT-X-MEDIA-SEQUENCE:0', '#EXT-X-PLAYLIST-TYPE:VOD',
      `#EXT-X-MAP:URI="hls1/main/-1.mp4?${q}"`];
    for (let n = 0; n < pieces.length - 1; n++) lines.push('#EXTINF:2.5,', `hls1/main/${n}.mp4?${q}`);
    lines.push('#EXT-X-ENDLIST', '');
    res.writeHead(200, { 'Content-Type': 'application/vnd.apple.mpegurl' });
    return res.end(lines.join('\n'));
  }
  const segment = new RegExp(`^/videos/${converted.Id}/hls1/main/(-?\\d+)\\.mp4$`).exec(path);
  if (segment) {
    const piece = pieces[Number(segment[1]) + 1];
    if (!piece) return send(res, 404, undefined);
    res.writeHead(200, { 'Content-Type': 'video/mp4', 'Content-Length': piece.length });
    return res.end(piece);
  }
  if (/^\/Videos\/[0-9a-f]+\/[0-9a-f]+\/Subtitles\/3\/0\/Stream\.vtt$/.test(path)) {
    if (subtitleMisses > 0) { subtitleMisses--; return send(res, 503, undefined); }
    subtitlesGiven++;
    res.writeHead(200, { 'Content-Type': 'text/vtt' });
    return res.end('WEBVTT\n\n00:00:01.000 --> 00:00:04.000\nBonjour, tout le monde.\n\n00:00:05.000 --> 00:00:08.000\nOn regarde sans connexion.\n');
  }
  if (/^\/Videos\/[0-9a-f]+\/[0-9a-f]+\/Subtitles\/4\/0\/Stream\.vtt$/.test(path)) {
    res.writeHead(200, { 'Content-Type': 'text/vtt' });
    return res.end('WEBVTT\n\n00:00:00.000 --> 00:00:10.000\nHola a todos.\n');
  }
  const userData = /^\/UserItems\/([0-9a-f]+)\/UserData$/.exec(path);
  if (userData && req.method === 'POST') {
    const item = known.find((x) => x.Id === userData[1]);
    if (!item) return send(res, 404, undefined);
    const body = JSON.parse(raw || '{}');
    item.UserData = { ...item.UserData, PlaybackPositionTicks: body.PlaybackPositionTicks ?? 0, ...(body.LastPlayedDate ? { LastPlayedDate: body.LastPlayedDate } : {}) };
    reports.push({ kind: '/UserData', item: item.Id, position: body.PlaybackPositionTicks });
    return send(res, 200, item.UserData);
  }
  if (path.startsWith('/Sessions/Playing')) {
    const body = JSON.parse(raw || '{}');
    reports.push({ kind: path.slice('/Sessions/Playing'.length) || '/Start', item: body.ItemId, method: body.PlayMethod, position: body.PositionTicks, paused: body.IsPaused });
    return send(res, 204, undefined);
  }
  // Watched and favorites, kept until the mock stops.
  const mark = /^\/User(Played|Favorite)Items\/([0-9a-f]+)$/.exec(path);
  if (mark) {
    const item = known.find((x) => x.Id === mark[2]);
    if (!item) return send(res, 404, undefined);
    const on = req.method === 'POST';
    item.UserData = { ...item.UserData, ...(mark[1] === 'Played' ? { Played: on, PlaybackPositionTicks: 0 } : { IsFavorite: on }) };
    return send(res, 200, item.UserData);
  }
  const one = /^\/Items\/([0-9a-f]+)$/.exec(path);
  // Each picture with its size, as Jellyfin's Items/{id}/Images: Tears of Steel's own backdrop is 1280 × 720, the
  // series has a thin banner (1900 × 400, as AniList gives an anime) that the banner leaves for the episode's still.
  const pictures = /^\/Items\/([0-9a-f]+)\/Images$/.exec(path);
  if (pictures) {
    const item = known.find((x) => x.Id === pictures[1]);
    if (!item) return send(res, 404, undefined);
    const sizes = { Primary: item.Type === 'Episode' ? [1920, 1080] : [1000, 1500], Thumb: [1280, 720], Logo: [800, 310] };
    const infos = Object.entries(item.ImageTags ?? {}).map(([type, tag]) => ({ ImageType: type, ImageTag: tag, Width: sizes[type]?.[0] ?? 1280, Height: sizes[type]?.[1] ?? 720 }));
    (item.BackdropImageTags ?? []).forEach((tag, index) => {
      const [width, height] = item.Id === SERIES ? [1900, 400] : item.Id === films[1].Id ? [1280, 720] : [1920, 1080];
      infos.push({ ImageType: 'Backdrop', ImageIndex: index, ImageTag: tag, Width: width, Height: height });
    });
    return send(res, 200, infos);
  }
  if (path === '/Persons') {
    const term = (q.get('searchTerm') ?? '').toLowerCase();
    return send(res, 200, list(persons.filter((x) => term && x.Name.toLowerCase().includes(term))));
  }
  if (path === '/Studios') {
    const term = (q.get('searchTerm') ?? '').toLowerCase();
    const studios = [{ Name: 'Blender Studio', Id: STUDIO, Type: 'Studio' }];
    return send(res, 200, list(studios.filter((x) => term && x.Name.toLowerCase().includes(term))));
  }
  if (one) { const item = one[1] === gone ? null : [...known, ...persons].find((x) => x.Id === one[1]); return item ? send(res, 200, item) : send(res, 404, undefined); }
  if (path === '/UserViews') {
    return send(res, 200, list([
      { Id: MOVIES, Name: 'Movies', Type: 'CollectionFolder', CollectionType: 'movies' },
      { Id: SHOWS, Name: 'Shows', Type: 'CollectionFolder', CollectionType: 'tvshows' },
    ]));
  }
  if (path === '/Items/Filters2') {
    const kinds = (q.get('includeItemTypes') ?? '').split(',');
    const genres = [...new Set(everything.filter((x) => kinds.includes(x.Type)).flatMap((x) => x.Genres ?? []))].sort();
    return send(res, 200, { Genres: genres.map((name) => ({ Name: name, Id: name })) });
  }
  if (path === '/Years') {
    const kinds = (q.get('includeItemTypes') ?? '').split(',');
    const years = [...new Set(everything.filter((x) => kinds.includes(x.Type)).map((x) => x.ProductionYear))].sort((a, b) => b - a);
    return send(res, 200, list(years.map((year) => ({ Id: String(year), Name: String(year), Type: 'Year' }))));
  }
  // Titles by their ids (Items?ids=: Home's series of Continue watching, the recap's, the new episodes'), in the order asked.
  if (path === '/Items' && q.has('ids')) {
    const ids = (q.get('ids') ?? '').split(',').filter(Boolean);
    return send(res, 200, listed(ids.map((id) => known.find((x) => x.Id === id)).filter(Boolean), q));
  }
  // « Random » (sortBy=Random): titles of the grid's kinds and favorites, in a random order, as Jellyfin draws them.
  if (path === '/Items' && q.get('sortBy') === 'Random') {
    const kinds = (q.get('includeItemTypes') ?? '').split(',');
    const found = everything.filter((x) => kinds.includes(x.Type) && (q.get('isFavorite') !== 'true' || x.UserData?.IsFavorite))
      .map((x) => [Math.random(), x]).sort((a, b) => a[0] - b[0]).map(([, x]) => x);
    return send(res, 200, { Items: found.slice(0, Number(q.get('limit') ?? 2)), TotalRecordCount: found.length });
  }
  // A library's grid (startIndex) and Search (searchTerm): filtered, sorted and cut as Jellyfin does.
  // Discover's read of the library: every film and series, with its ids, people, genres and what was watched, by pages
  // (startIndex, limit); before the grid's, which would log it and cut it to /Mock/Pages' size.
  if (path === '/Items' && q.get('includeItemTypes') === 'Movie,Series' && q.get('recursive') === 'true' && q.get('fields') === 'ProviderIds,People,Genres') {
    const start = Number(q.get('startIndex') ?? 0), limit = Number(q.get('limit') ?? 100000);
    return send(res, 200, list(everything.filter((x) => x.Type === 'Movie' || x.Type === 'Series').slice(start, start + limit)));
  }
  if (path === '/Items' && (q.has('startIndex') || q.has('searchTerm'))) {
    const kinds = (q.get('includeItemTypes') ?? '').split(',');
    const term = (q.get('searchTerm') ?? '').toLowerCase();
    let found = everything.filter((x) => kinds.includes(x.Type)
      && (!term || x.Name.toLowerCase().includes(term))
      && (!q.get('personIds') || (x.People ?? []).some((p) => p.Id === q.get('personIds')))
      && (!q.get('studioIds') || (x.Studios ?? []).some((p) => p.Id === q.get('studioIds')))
      && (!q.get('genres') || q.get('genres').split('|').some((name) => (x.Genres ?? []).includes(name)))
      && (!q.get('years') || String(x.ProductionYear) === q.get('years'))
      && (q.get('isPlayed') !== 'false' || !x.UserData?.Played)
      && (q.get('isPlayed') !== 'true' || x.UserData?.Played)
      && (q.get('isFavorite') !== 'true' || x.UserData?.IsFavorite)
      && (q.get('is4K') !== 'true' || fourK.has(x.Id))
      && (!q.get('audioLanguages') || (x.MediaSources?.[0]?.MediaStreams ?? []).some((m) => m.Type === 'Audio' && q.get('audioLanguages').split(',').includes(m.Language))));
    // As Jellyfin: each key its own order, the first order for a key given none; a series' play date is its last
    // episode watched to the end (SeriesDatePlayed).
    const keys = (q.get('sortBy') ?? 'SortName').split(','), orders = (q.get('sortOrder') ?? 'Ascending').split(',');
    const pick = { SortName: (x) => x.Name, ProductionYear: (x) => x.ProductionYear, CommunityRating: (x) => x.CommunityRating ?? 0,
      DatePlayed: (x) => x.UserData?.LastPlayedDate ?? '', DateCreated: (x) => everything.length - everything.indexOf(x),
      SeriesDatePlayed: (x) => everything.filter((e) => e.SeriesId === x.Id && e.UserData?.Played).map((e) => e.UserData.LastPlayedDate ?? '').sort().at(-1) ?? '' };
    found = [...found].sort((a, b) => {
      for (const [i, by] of keys.entries()) {
        const key = pick[by] ?? ((x) => x.Name), sign = (orders[i] ?? orders[0]) === 'Descending' ? -1 : 1;
        if (key(a) !== key(b)) return (key(a) < key(b) ? -1 : 1) * sign;
      }
      return 0;
    });
    // /Mock/Pages: Movies' or Shows' grid only (never a collection's titles, the calendar or the report).
    const paged = pageSize && !term && kinds.every((k) => k === 'Movie' || k === 'Series');
    const start = Number(q.get('startIndex') ?? 0), limit = paged ? pageSize : Number(q.get('limit') ?? 60);
    if (!term && kinds.every((k) => k === 'Movie' || k === 'Series')) gridLog.push({ start, limit: Number(q.get('limit') ?? 0), kinds: kinds.join(','),
      ...Object.fromEntries(['is4K', 'isHd', 'audioLanguages', 'subtitleLanguages', 'hasSubtitles'].filter((k) => q.has(k)).map((k) => [k, q.get(k)])) });
    if (paged && start > 0 && pageFails > 0) { pageFails -= 1; return send(res, 503, undefined); }
    return send(res, 200, { Items: found.slice(start, start + limit), TotalRecordCount: found.length, StartIndex: start });
  }
  if (path === '/Items') {
    if (q.get('sortBy') === 'DatePlayed') return send(res, 200, listed(everything.filter((x) => x.UserData?.LastPlayedDate), q));
    if (q.get('isFavorite') === 'true') return send(res, 200, listed(everything.filter((x) => x.UserData?.IsFavorite && x.Type !== 'Episode'), q));
    return send(res, 200, listed(latest.slice(0, Number(q.get('limit') ?? 24)), q));
  }
  return send(res, 404, undefined);
});
server.on('upgrade', (req, socket) => {
  if (down || moved && socket.localPort === port) { socket.destroy(); return; }
  const url = new URL(req.url, 'http://localhost');
  const key = req.headers['sec-websocket-key'];
  const guest = url.pathname === '/Mira/guest/socket';
  if ((url.pathname !== '/socket' && !guest) || !key || (revoked && !guest) || !(req.headers.authorization ?? '').includes(`Token="${guest ? guestToken() : TOKEN}"`)) { socket.end('HTTP/1.1 401 Unauthorized\r\n\r\n'); return; }
  const accept = createHash('sha1').update(`${key}258EAFA5-E914-47DA-95CA-C5AB0DC85B11`).digest('base64');
  socket.write(`HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ${accept}\r\n\r\n`);
  sockets.add(socket);
  console.log('socket open');
  socket.write(frame(JSON.stringify({ MessageType: 'ForceKeepAlive', Data: 60 })));
  let pending = Buffer.alloc(0);
  socket.on('data', (chunk) => {
    pending = Buffer.concat([pending, chunk]);
    while (pending.length >= 2) {
      const opcode = pending[0] & 15, masked = pending[1] & 128;
      let length = pending[1] & 127, at = 2;
      if (length === 126) { length = pending.readUInt16BE(2); at = 4; } else if (length === 127) { length = Number(pending.readBigUInt64BE(2)); at = 10; }
      const total = at + (masked ? 4 : 0) + length;
      if (pending.length < total) return;
      const mask = masked ? pending.subarray(at, at + 4) : null;
      const data = Buffer.from(pending.subarray(at + (masked ? 4 : 0), total));
      if (mask) for (let i = 0; i < data.length; i++) data[i] ^= mask[i % 4];
      pending = pending.subarray(total);
      if (opcode === 8) { socket.end(); return; }
      if (opcode === 9) socket.write(Buffer.concat([Buffer.from([0x8a, data.length]), data]));
    }
  });
  const drop = () => { sockets.delete(socket); console.log('socket closed'); };
  socket.on('close', drop);
  socket.on('error', drop);
});
// Its other address (/Mock/Moved); taken by something else on this computer, only that switch is missing.
http.createServer((req, res) => server.emit('request', req, res)).on('upgrade', (...given) => server.emit('upgrade', ...given))
  .on('error', (error) => console.log(`No second address: ${error.message}`)).listen(port + 1, '127.0.0.1');
server.listen(port, '127.0.0.1', () => console.log(`Mock Jellyfin ready on 127.0.0.1:${port}`));
