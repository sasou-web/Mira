using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Mira.Core;
using Mira.Core.AnimeLists;

namespace Mira.Jellyfin;

/// <summary>
/// What was watched, as Jellyfin has it: a season's episode, or a film (<paramref name="Season"/> null).
/// <paramref name="Direct"/>: the film's own number on AniList, when Jellyfin has it. <paramref name="Anime"/>: known to
/// be one; a season of anything else is never asked about.
/// </summary>
public sealed record AnimeSeen(string Key, string ItemId, string Name, int? Season, int Episode, string[] Sources, int? Direct = null, bool Anime = true)
{
    /// <summary>An episode of a series, by what Jellyfin knows of it: its ids, its order, whether it says it is an anime.</summary>
    public static AnimeSeen OfSeries(AnimeWork series, int season, int episode, AnimeMap? map)
    {
        var known = map?.Knows(series.Tvdb, series.Tmdb) == true;
        // In another order than the aired one, the table would link the wrong season without a doubt: nothing to look up.
        List<string> sources = [];
        if (AnimeKey.Aired(series.Order))
        {
            if (series.Tvdb is { } tvdb) sources.Add(AnimeMap.Tvdb(tvdb, season));
            if (series.Tmdb is { } tmdb) sources.Add(AnimeMap.Tmdb(tmdb, season));
        }
        return new(AnimeKey.Of(series.Tvdb, series.Tmdb, series.Id, series.Order, season), series.Id, series.Name, season, episode, [.. sources], Anime: known || series.Anime);
    }

    public static AnimeSeen OfFilm(AnimeWork film, AnimeMap? map)
    {
        List<string> sources = [];
        if (film.Tmdb is { } tmdb) sources.Add(AnimeMap.TmdbFilm(tmdb));
        if (film.Imdb is { } imdb) sources.Add(AnimeMap.ImdbFilm(imdb));
        return new(AnimeKey.Film(film.Tmdb, film.Id), film.Id, film.Name, null, 1, [.. sources], film.AniList, film.Anime || film.AniList is not null || (map is not null && AnimeSites.All.Any(x => map.Film(x, sources) is not null)));
    }
}

/// <summary>A series or a film of the library, the little « Anime lists » reads of it.</summary>
public sealed record AnimeWork(string Id, string Name, int? Tvdb, int? Tmdb, string? Imdb, int? AniList, string? Order, bool Anime)
{
    /// <summary>From Jellyfin's own words: its ids by source, its genres and tags.</summary>
    public static AnimeWork Of(string id, string? name, Func<string, string?> provider, string? order, IEnumerable<string> words)
    {
        int? Number(string key) => int.TryParse(provider(key), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
        var anilist = Number("AniList");
        return new(id, name ?? "", Number("Tvdb"), Number("Tmdb"), provider("Imdb") is { Length: > 2 } imdb ? imdb : null, anilist, order,
            anilist is not null || provider("AniDB") is { Length: > 0 } || words.Any(x => x.Trim().Equals("anime", StringComparison.OrdinalIgnoreCase)));
    }
}

/// <summary>
/// « Anime lists »: signs an account in to AniList or MyAnimeList, ticks there what it finishes on this server (from Mira
/// or any Jellyfin app), keeps its list at hand, writes what is changed by hand, undoes. Each site has its own queue: one
/// that does not answer never holds the other. Free of Jellyfin (<see cref="AnimeListsService"/> brings its events), for the tests.
/// </summary>
public sealed class AnimeKeeper(AnimeStore store, Func<string, AnimeSiteApi> api, string? folder, Func<DateTimeOffset> now)
{
    /// <summary>A list read this long ago is read again when it is asked for.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10);
    /// <summary>How long a sign-in may take in the browser: past it, what comes back is refused.</summary>
    public static readonly TimeSpan SignInFor = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan JournalFor = TimeSpan.FromDays(30);
    /// <summary>Episodes of a season finished within this long are one line of the journal, undone together.</summary>
    public static readonly TimeSpan Together = TimeSpan.FromHours(12);
    private static readonly TimeSpan[] Delays = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1)];

    private sealed record Starting(string Site, string State, string Verifier, DateTimeOffset At);
    public sealed record KeptList(List<AnimeListed> List, DateTimeOffset Synced);

    private readonly ConcurrentDictionary<string, Starting> _starting = new();
    private readonly ConcurrentDictionary<string, KeptList> _lists = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _paused = new();
    private readonly ConcurrentDictionary<int, (DateTimeOffset At, IReadOnlyList<AnimeTitle> Next)> _malNext = new();
    private readonly SemaphoreSlim _flushing = new(1, 1);
    private volatile AnimeMap? _map;

    public AnimeStore Store => store;
    /// <summary>Which anime each season is; null until it was read (nothing is ticked nor doubted without it, it waits).</summary>
    public AnimeMap? Map { get => _map; set => _map = value; }
    public string AniListClient { get; init; } = "";
    /// <summary>MyAnimeList's Client ID built into the extension; empty in a build without it.</summary>
    public string MalClient { get; init; } = "";
    /// <summary>What went wrong, for Jellyfin's log: the site and the reason, never a key nor a title.</summary>
    public Action<string>? Said { get; init; }

    private string Client(string site) => site == AnimeSites.Mal ? store.MalClient is { Length: > 0 } own ? own : MalClient : AniListClient;
    public bool Offered(string site) => Client(site).Length > 0;

    // ——— Signing in ———

    /// <summary>Where the browser goes for this account to approve Mira; null when this server cannot connect the site.</summary>
    public string? Start(string user, string site)
    {
        if (!AnimeSites.Known(site) || !Offered(site)) return null;
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var verifier = MalApi.Verifier();
        _starting[user + "|" + site] = new(site, state, verifier, now());
        return site == AnimeSites.Mal ? MalApi.SignInAddress(Client(site), state, verifier) : AniListApi.SignInAddress(Client(site));
    }

    /// <summary>
    /// What the browser brought back, checked with the site, then kept. Refused when this account asked for no sign-in in
    /// the last ten minutes: a link someone else made would connect their account in place of yours.
    /// </summary>
    public async Task FinishAsync(string user, string site, string? token, int? seconds, string? code, string? state, CancellationToken ct)
    {
        if (!_starting.TryRemove(user + "|" + site, out var started) || now() - started.At > SignInFor) throw new InvalidOperationException("No sign-in asked");
        // To its end from here: what the browser brought works once, and an app that gave up finds the list connected.
        AnimeGrant key;
        if (site == AnimeSites.Mal)
        {
            if (code is null || state != started.State) throw new InvalidOperationException("Not this sign-in");
            key = await ((MalApi)api(site)).ExchangeAsync(Client(site), code, started.Verifier, CancellationToken.None).ConfigureAwait(false);
        }
        else
        {
            if (token is null) throw new InvalidOperationException("No key");
            key = new(token, null, now().AddSeconds(seconds is > 0 and var s ? s : 365 * 86400));
        }
        var who = await api(site).WhoAsync(key.Token, CancellationToken.None).ConfigureAwait(false);
        store.Change(user, p =>
        {
            // Another account of the site than before: what waited was for the first one.
            if (p.Sites.TryGetValue(site, out var before) && before.Id != who.Id) p.Pending.RemoveAll(x => x.Site == site);
            p.Sites[site] = new() { Token = key.Token, Refresh = key.Refresh, Issued = now(), Ends = key.Ends, Name = who.Name, Id = who.Id, Format = who.Format };
            p.Follows ??= site;
            foreach (var x in p.Pending.Where(x => x.Site == site)) x.Next = now();
        });
        Drop(user, site);
        // The list at once, so that the page that follows has it; the sign-in is done even when it does not come.
        await Task.WhenAny(ListAsync(user, site, true, CancellationToken.None), Task.Delay(TimeSpan.FromSeconds(6), ct)).ConfigureAwait(false);
    }

    public void SignOut(string user, string site)
    {
        store.Change(user, p =>
        {
            p.Sites.Remove(site);
            p.Pending.RemoveAll(x => x.Site == site);
            foreach (var x in p.Journal) x.Changes.RemoveAll(c => c.Site == site);
            p.Journal.RemoveAll(x => x.Changes.Count == 0);
            if (p.Follows == site) p.Follows = p.Sites.Keys.FirstOrDefault();
            if (p.Sites.Count == 0) { p.Unsure.Clear(); p.FirstSaid = false; }
            p.DifferSaid = false;
        });
        Drop(user, site);
    }

    /// <summary>An account gone from Jellyfin: its keys and its lists go.</summary>
    public void Forget(string user)
    {
        store.Forget(user);
        foreach (var site in AnimeSites.All) Drop(user, site);
    }

    /// <summary>Another Client ID for MyAnimeList (null: Mira's again). Each key belongs to the one that made it: everyone signs in to MyAnimeList again.</summary>
    public void SetMalClient(string? clientId)
    {
        store.MalClient = clientId;
        foreach (var user in store.Accounts)
            store.Change(user, p => { if (p.Sites.TryGetValue(AnimeSites.Mal, out var site)) { site.Token = site.Refresh = null; site.Problem = AnimeProblem.SignIn; site.Since = now(); } });
    }

    /// <summary>The account's key, renewed when a quarter of its time is over (MyAnimeList: about each week). One renewal at a time.</summary>
    private async Task<(string Token, AnimeAccount Account)> KeyAsync(string user, string site, bool renew, CancellationToken ct)
    {
        var gate = _gates.GetOrAdd(user + "|" + site, _ => new(1, 1));
        var asked = now();
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var (token, refresh, issued, ends, account) = store.Read(user, p => p.Sites.TryGetValue(site, out var s) ? (s.Token, s.Refresh, s.Issued, s.Ends, s.Account) : (null, null, default, null, null!));
            if (account is null) throw new AnimeSiteException(AnimeProblem.SignIn, site + ": not connected");
            if (refresh is not null && site == AnimeSites.Mal && ((renew && issued <= asked) || token is null || (ends is { } end && now() > issued + ((end - issued) / 4))))
            {
                try
                {
                    // To its end, whoever asked and no longer waits: once answered, the pair kept here no longer works.
                    var next = await ((MalApi)api(site)).RenewAsync(Client(site), refresh, CancellationToken.None).ConfigureAwait(false);
                    store.Change(user, p =>
                    {
                        if (!p.Sites.TryGetValue(site, out var s)) return;
                        s.Token = next.Token; s.Refresh = next.Refresh ?? s.Refresh; s.Issued = now(); s.Ends = next.Ends;
                    });
                    token = next.Token;
                }
                // Not renewed this time: the key still works until its end.
                catch (AnimeSiteException ex) when (!renew && token is not null && ex.Problem == AnimeProblem.Down && ends > now()) { }
            }
            else if (token is null || ends < now()) throw new AnimeSiteException(AnimeProblem.SignIn, site + ": key over");
            else if (renew) throw new AnimeSiteException(AnimeProblem.SignIn, site + ": key refused");
            return (token!, account);
        }
        finally { gate.Release(); }
    }

    /// <summary>One request for an account: a key refused is renewed once; what fails is kept as the site's state, and thrown.</summary>
    private async Task<T> AskAsync<T>(string user, string site, Func<AnimeSiteApi, string, AnimeAccount, Task<T>> ask, CancellationToken ct)
    {
        try
        {
            if (_paused.TryGetValue(site, out var until) && until > now()) throw new AnimeSiteException(AnimeProblem.Down, site + ": waiting", until - now());
            var (token, account) = await KeyAsync(user, site, false, ct).ConfigureAwait(false);
            T answer;
            try { answer = await ask(api(site), token, account).ConfigureAwait(false); }
            catch (AnimeSiteException ex) when (ex.Problem == AnimeProblem.SignIn && site == AnimeSites.Mal)
            {
                (token, account) = await KeyAsync(user, site, true, ct).ConfigureAwait(false);
                answer = await ask(api(site), token, account).ConfigureAwait(false);
            }
            if (store.Read(user, p => p.Sites.TryGetValue(site, out var s) && s.Problem != AnimeProblem.None))
                store.Change(user, p => { if (p.Sites.TryGetValue(site, out var s)) { s.Problem = AnimeProblem.None; s.Since = null; } });
            return answer;
        }
        catch (AnimeSiteException ex)
        {
            // Asked to wait, by the site: nobody of this server asks before.
            if (ex.After is { } after && (!_paused.TryGetValue(site, out var set) || set <= now())) _paused[site] = now() + after;
            var fresh = store.Read(user, p => p.Sites.TryGetValue(site, out var s) && s.Problem != ex.Problem);
            if (fresh)
            {
                store.Change(user, p => { if (p.Sites.TryGetValue(site, out var s)) { s.Problem = ex.Problem; s.Since = now(); } });
                Said?.Invoke(ex.Message);
            }
            throw;
        }
    }

    // ——— The list ———

    private string? FileOf(string user, string site) => folder is null || !user.All(char.IsAsciiLetterOrDigit) ? null : Path.Combine(folder, $"{user}-{site}.json");

    private void Drop(string user, string site)
    {
        _lists.TryRemove(user + "|" + site, out _);
        try { if (FileOf(user, site) is { } file) File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void Keep(string user, string site, KeptList list)
    {
        // Disconnected while it was read: nothing of it stays here.
        if (!store.Read(user, p => p.Sites.ContainsKey(site))) return;
        _lists[user + "|" + site] = list;
        try { if (FileOf(user, site) is { } file) ServerSecrets.Write(file, JsonSerializer.Serialize(list, AnimeWire.Json)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The list as last read, from memory or from the server's disk; null when it was never.</summary>
    public KeptList? Kept(string user, string site)
    {
        if (_lists.TryGetValue(user + "|" + site, out var list)) return list;
        try
        {
            if (FileOf(user, site) is { } file && File.Exists(file) && JsonSerializer.Deserialize<KeptList>(File.ReadAllText(file), AnimeWire.Json) is { List: not null } read) return _lists.GetOrAdd(user + "|" + site, read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return null;
    }

    /// <summary>The account's list: the one kept when it is recent, else read again; the last one kept when the site does not answer (null when there is none).</summary>
    public async Task<(KeptList? List, AnimeProblem Problem)> ListAsync(string user, string site, bool again, CancellationToken ct)
    {
        var kept = Kept(user, site);
        if (!again && kept is not null && now() - kept.Synced < Fresh) return (kept, store.Read(user, p => p.Sites.TryGetValue(site, out var s) ? s.Problem : AnimeProblem.None));
        try
        {
            var list = await AskAsync(user, site, (a, token, account) => a.ListAsync(token, account, ct), ct).ConfigureAwait(false);
            kept = new(list, now());
            Keep(user, site, kept);
            return (kept, AnimeProblem.None);
        }
        catch (AnimeSiteException ex) { return (kept, ex.Problem); }
    }

    /// <summary>One entry changed in the list kept, so that the page says it without reading the whole list again.</summary>
    private void Note(string user, string site, AnimeTitle title, AnimeEntry? entry)
    {
        if (Kept(user, site) is not { } kept) return;
        var list = kept.List.ToList();
        var at = list.FindIndex(x => x.Title.Id == title.Id);
        if (entry is null) { if (at >= 0) list.RemoveAt(at); }
        // The title of the list knows what comes next, a single entry's may not.
        else if (at >= 0) list[at] = list[at] with { Entry = entry };
        else list.Add(new(title, entry));
        Keep(user, site, kept with { List = list });
    }

    // ——— What a season is ———

    /// <summary>The episode on a site: linked by hand, else by the table when it leaves no doubt, else through the other site's number.</summary>
    public AnimeEpisode? Resolve(string site, AnimeSeen seen)
    {
        if (store.Link(seen.Key) is { } chosen) return chosen.None || chosen.Of(site) is not { } id ? null : new(id, seen.Episode + store.From(seen.Key, chosen, seen.Sources, Map) - 1);
        if (Map is not { } map) return null;
        if (map.Episode(site, seen.Sources, seen.Episode) is { } sure) return sure;
        var other = site == AnimeSites.Mal ? AnimeSites.AniList : AnimeSites.Mal;
        // Twice sure or not at all: only where this site's table says nothing of the season.
        if (seen.Direct is { } direct && seen.Season is null) return site == AnimeSites.AniList ? new(direct, 1) : map.Other(AnimeSites.AniList, direct) is { } mal ? new(mal, 1) : null;
        return map.Episode(other, seen.Sources, seen.Episode) is { } there && map.Other(other, there.Anime) is { } here && !Says(map, site, seen) ? new(here, there.Episode) : null;
    }

    private static bool Says(AnimeMap map, string site, AnimeSeen seen) => Enumerable.Range(1, Math.Max(1, seen.Episode)).Any(x => map.Episode(site, seen.Sources, x) is not null);

    // ——— Ticking ———

    /// <summary>An episode or a film finished on this server: queued for each list the account keeps, or doubted. Nothing is asked of a site here.</summary>
    /// <returns>Whether something is to send.</returns>
    public bool Finished(string user, AnimeSeen seen)
    {
        var (sites, tick) = store.Read(user, p => (p.Sites.Keys.ToArray(), p.Tick));
        if (sites.Length == 0 || !tick || seen.Episode < 1 || seen.Season == 0) return false;
        // The table not read yet: kept aside, looked at again when it is.
        if (Map is null && store.Link(seen.Key) is null) { if (seen.Anime) Doubt(user, seen); return false; }
        if (store.Link(seen.Key)?.None == true) return false;
        store.Counted(seen.Key, seen.Episode);
        var found = sites.Select(site => (Site: site, At: Resolve(site, seen))).Where(x => x.At is not null).ToList();
        if (found.Count == 0) { if (seen.Anime) Doubt(user, seen); return false; }
        store.Change(user, p =>
        {
            p.Unsure.RemoveAll(x => x.Key == seen.Key && x.Episode <= seen.Episode);
            foreach (var (site, at) in found)
            {
                if (at!.Value.Episode < 1) continue;
                if (p.Pending.FirstOrDefault(x => x.Site == site && x.Anime == at.Value.Anime && x.Key == seen.Key) is { } waiting) { waiting.Episode = Math.Max(waiting.Episode, at.Value.Episode); waiting.Seen = Math.Max(waiting.Seen, seen.Episode); waiting.Next = now(); continue; }
                p.Pending.Add(new() { Site = site, Anime = at.Value.Anime, Episode = at.Value.Episode, Seen = seen.Episode, Key = seen.Key, Name = seen.Name, At = now(), Next = now() });
            }
        });
        return true;
    }

    private void Doubt(string user, AnimeSeen seen) => store.Change(user, p =>
    {
        if (p.Unsure.FirstOrDefault(x => x.Key == seen.Key) is { } known) { known.Episode = Math.Max(known.Episode, seen.Episode); return; }
        p.Unsure.Add(new() { Key = seen.Key, ItemId = seen.ItemId, Name = seen.Name, Season = seen.Season, Episode = seen.Episode, Sources = seen.Sources, At = now() });
        if (p.Unsure.Count > 100) p.Unsure.RemoveAt(0);
    });

    /// <summary>The seasons in doubt looked at again: the table was read anew, or someone linked one.</summary>
    public bool Again()
    {
        var sent = false;
        foreach (var user in store.Accounts)
            foreach (var x in store.Read(user, p => p.Unsure.ToArray()))
                if (AnimeSites.All.Any(site => Resolve(site, Seen(x)) is not null)) sent |= Finished(user, Seen(x));
        return sent;
    }

    private static AnimeSeen Seen(AnimeDoubt x) => new(x.Key, x.ItemId, x.Name, x.Season, x.Episode, x.Sources);

    /// <summary>Sends what waits and whose time has come. One run at a time; true when something is still to send.</summary>
    public async Task<bool> FlushAsync(CancellationToken ct)
    {
        await _flushing.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (var user in store.Accounts)
                foreach (var site in AnimeSites.All)
                    // One anime after another: the first refusal of a site leaves the rest of that account's for later.
                    foreach (var group in store.Read(user, p => p.Pending.Where(x => x.Site == site && x.Next <= now()).GroupBy(x => (x.Anime, x.Key)).Select(g => g.OrderByDescending(x => x.Episode).First()).ToArray()))
                        if (!await SendAsync(user, group, ct).ConfigureAwait(false)) break;
            return store.Accounts.Any(user => store.Read(user, p => p.Pending.Count > 0));
        }
        finally { _flushing.Release(); }
    }

    private async Task<bool> SendAsync(string user, AnimePending tick, CancellationToken ct)
    {
        try
        {
            var keepPrivate = store.Read(user, p => p.Private);
            var written = await AskAsync<(AnimeTitle Title, AnimeEntry? Before, AnimeEntry After)?>(user, tick.Site, async (a, token, _) =>
            {
                // No such anime there any more, or nothing to change: done all the same.
                if (await a.GetAsync(token, tick.Anime, ct).ConfigureAwait(false) is not { } found || AnimeRules.Tick(found.Entry, Placed(tick, found.Title.Episodes), found.Title.Episodes) is not { } next) return null;
                if (found.Entry is null && keepPrivate) next = next with { Private = true };
                if (next.Status == AnimeStatus.Completed) next = next with { Finished = DateOnly.FromDateTime(now().LocalDateTime) };
                return (found.Title, found.Entry, await a.SaveAsync(token, tick.Anime, next, CancellationToken.None).ConfigureAwait(false));
            }, ct).ConfigureAwait(false);
            store.Change(user, p =>
            {
                p.Pending.RemoveAll(x => x.Site == tick.Site && x.Anime == tick.Anime && x.Key == tick.Key && x.Episode <= tick.Episode);
                if (written is { } w) Write(p, "tick", tick.Key, w.Title.Name, (w.Before?.Progress ?? 0) + 1, w.After.Progress, tick.Seen, new AnimeChange(tick.Site, tick.Anime, w.Before, w.After));
            });
            if (written is { } done) Note(user, tick.Site, done.Title, done.After);
            return true;
        }
        catch (AnimeSiteException ex)
        {
            store.Change(user, p =>
            {
                foreach (var x in p.Pending.Where(x => x.Site == tick.Site))
                {
                    var wait = ex.Problem == AnimeProblem.Down ? Delays[Math.Min(x.Tries, Delays.Length - 1)] : TimeSpan.FromHours(6);
                    if (ex.After is { } after && after > wait) wait = after;
                    if (x.Next <= now()) { x.Next = now() + wait; x.Tries++; }
                }
            });
            return false;
        }
    }

    /// <summary>
    /// An anime over before a season linked to it would start is that season alone: the one before was taken for it by
    /// mistake. Counted after it, the first episode would make it Completed.
    /// </summary>
    private int Placed(AnimePending tick, int? episodes) => episodes is > 0 and var last && tick.Seen > 0 && tick.Episode - tick.Seen >= last && store.Link(tick.Key) is not null ? tick.Seen : tick.Episode;

    /// <summary>A line of the journal: the same season ticked lately, or by the other site, goes on with it.</summary>
    private void Write(AnimeProfile p, string kind, string key, string name, int from, int to, int seen, params AnimeChange[] changes)
    {
        var at = now();
        p.Journal.RemoveAll(x => at - x.At > JournalFor);
        var line = p.Journal.FirstOrDefault(x => x.Kind == kind && x.Key == key && !x.Undone && kind == "tick" && at - x.At < Together
            && changes.All(c => x.Changes.All(y => y.Site != c.Site || y.Anime == c.Anime)));
        if (line is null) { p.Journal.Insert(0, line = new() { Id = Guid.NewGuid().ToString("N"), Kind = kind, Key = key, Name = name, From = from, To = to }); if (p.Journal.Count > 500) p.Journal.RemoveAt(500); }
        else { line.From = Math.Min(line.From, from); line.To = Math.Max(line.To, to); }
        line.At = at;
        line.Seen = Math.Max(line.Seen, seen);
        foreach (var change in changes)
        {
            var known = line.Changes.FindIndex(x => x.Site == change.Site);
            // Undone, it goes back to before the first of them.
            if (known >= 0) line.Changes[known] = change with { Before = line.Changes[known].Before };
            else line.Changes.Add(change);
        }
    }

    // ——— By hand ———

    /// <summary>
    /// What someone changes of an anime, on every list they keep: each site's entry changes from what it is there, so two
    /// lists that disagree stay apart for the rest. Fails when none took it; one that did not answer is among <paramref name="failed"/>.
    /// </summary>
    public async Task<IReadOnlyList<string>> EditAsync(string user, int? anilist, int? mal, string key, AnimeStatus? status, int? progress, int? score, CancellationToken ct)
    {
        var failed = new List<string>();
        AnimeSiteException? last = null;
        var changes = new List<(AnimeTitle Title, AnimeChange Change)>();
        var keepPrivate = store.Read(user, p => p.Private);
        foreach (var site in store.Read(user, p => p.Sites.Keys.ToArray()))
        {
            var anime = site == AnimeSites.Mal ? mal ?? (anilist is { } a ? Map?.Other(AnimeSites.AniList, a) : null) : anilist ?? (mal is { } m ? Map?.Other(AnimeSites.Mal, m) : null);
            if (anime is not { } id) continue;
            // One list changed: the other follows to its end, whether the app still waits or not.
            var until = changes.Count > 0 ? CancellationToken.None : ct;
            try
            {
                var done = await AskAsync(user, site, async (a, token, _) =>
                {
                    if (await a.GetAsync(token, id, until).ConfigureAwait(false) is not { } found) return ((AnimeTitle?)null, (AnimeChange?)null);
                    // Written to its end, then noted: a change nobody noted would have no Undo.
                    var next = AnimeRules.Edit(found.Entry, status, progress, score, found.Title.Episodes);
                    if (next.Same(found.Entry)) return (found.Title, null);
                    if (found.Entry is null && keepPrivate) next = next with { Private = true };
                    if (next.Status == AnimeStatus.Completed && found.Entry?.Status != AnimeStatus.Completed) next = next with { Finished = DateOnly.FromDateTime(now().LocalDateTime) };
                    return (found.Title, new AnimeChange(site, id, found.Entry, await a.SaveAsync(token, id, next, CancellationToken.None).ConfigureAwait(false)));
                }, until).ConfigureAwait(false);
                if (done is ({ } title, { } change)) { changes.Add((title, change)); Note(user, site, title, change.After); }
            }
            catch (AnimeSiteException ex) { failed.Add(site); last = ex; }
        }
        if (changes.Count > 0)
            store.Change(user, p => Write(p, changes[0].Change.Before is null ? "add" : "edit", key, changes[0].Title.Name, changes[0].Change.Before?.Progress ?? 0, changes[0].Change.After.Progress, 0, [.. changes.Select(x => x.Change)]));
        else if (last is not null) throw last;
        return failed;
    }

    /// <summary>
    /// Puts each list back as it was before a line of the journal. A list changed since, elsewhere or later in Mira, is left
    /// alone: false then, the others undone all the same.
    /// </summary>
    public async Task<bool> UndoAsync(string user, string id, CancellationToken ct)
    {
        var line = store.Read(user, p => p.Journal.FirstOrDefault(x => x.Id == id && !x.Undone) is { } x ? (x.Key, Changes: x.Changes.ToArray()) : default);
        if (line.Changes is null) return false;
        var whole = true;
        foreach (var change in line.Changes)
        {
            var back = await AskAsync(user, change.Site, async (a, token, _) =>
            {
                if (await a.GetAsync(token, change.Anime, ct).ConfigureAwait(false) is not { } found) return true;
                if (!change.After.Same(found.Entry)) return change.Before is null ? found.Entry is null : change.Before.Same(found.Entry);
                if (change.Before is null) await a.RemoveAsync(token, change.Anime, found.Entry!, CancellationToken.None).ConfigureAwait(false);
                else await a.SaveAsync(token, change.Anime, change.Before, CancellationToken.None).ConfigureAwait(false);
                Note(user, change.Site, found.Title, change.Before);
                return true;
            }, ct).ConfigureAwait(false);
            whole &= back;
        }
        store.Change(user, p =>
        {
            p.Pending.RemoveAll(x => x.Key == line.Key);
            p.FirstSaid = true;
            if (p.Journal.FirstOrDefault(x => x.Id == id) is { } x) x.Undone = true;
        });
        return whole;
    }

    /// <summary>What Mira ticked for this season, still in place: what « Move what Mira ticked? » counts.</summary>
    public int Ticked(string user, string key) => store.Read(user, p => p.Journal.Where(x => x.Kind == "tick" && x.Key == key && !x.Undone).Sum(x => Math.Max(1, x.To - x.From + 1)));

    /// <summary>
    /// Links a season by hand, for everyone on this server. <paramref name="move"/>: what Mira ticked on the wrong anime for
    /// this account is undone there and ticked on the right one.
    /// </summary>
    public async Task LinkAsync(string user, AnimeSeen seen, AnimeChosen chosen, bool move, CancellationToken ct)
    {
        if (!chosen.None)
        {
            chosen.Mal ??= chosen.AniList is { } a ? Map?.Other(AnimeSites.AniList, a) : null;
            chosen.AniList ??= chosen.Mal is { } m ? Map?.Other(AnimeSites.Mal, m) : null;
        }
        var ticked = move ? store.Read(user, p => p.Journal.Where(x => x.Kind == "tick" && x.Key == seen.Key && !x.Undone).Select(x => (x.Id, x.Seen)).ToArray()) : [];
        foreach (var (id, _) in ticked) await UndoAsync(user, id, ct).ConfigureAwait(false);
        store.SetLink(seen.Key, chosen);
        foreach (var other in store.Accounts)
            store.Change(other, p => { p.Pending.RemoveAll(x => x.Key == seen.Key); if (chosen.None) p.Unsure.RemoveAll(x => x.Key == seen.Key); });
        if (!chosen.None)
        {
            if (ticked.Length > 0) Finished(user, seen with { Episode = ticked.Max(x => x.Seen) });
            Again();
        }
    }

    // ——— What the apps show ———

    public AnimeListsState State(string user, bool admin)
    {
        var state = store.Read(user, p => new AnimeListsState(
            [.. AnimeSites.All.Select(site => p.Sites.TryGetValue(site, out var s)
                ? new AnimeSiteState(site, Offered(site), true, s.Name, s.Format, s.Problem == AnimeProblem.None && s.Ends < now() && s.Refresh is null ? AnimeProblem.SignIn : s.Problem, s.Since, p.Pending.Count(x => x.Site == site), Ends: s.Ends)
                : new AnimeSiteState(site, Offered(site), false))],
            new(p.Tick, p.Private, p.Discover, p.Follows),
            [.. p.Journal.Where(x => now() - x.At <= JournalFor).OrderByDescending(x => x.At).Take(60).Select(x => x.Sent())],
            [.. p.Unsure.Select(x => new AnimeUnsure(x.Key, x.ItemId, x.Name, x.Season, x.Episode, x.Said))])
        {
            First = p.FirstSaid ? null : p.Journal.LastOrDefault(x => x.Kind == "tick" && !x.Undone)?.Sent(),
            Admin = admin,
        });
        var sites = state.Sites.Select(x =>
        {
            if (!x.Connected || Kept(user, x.Site) is not { } kept) return x;
            // « Synced »: the last time the site was read whole or took something, the later (first try on real accounts, 2026-12-22).
            var sent = state.Sent.Where(e => e.Sites.Contains(x.Site)).Select(e => e.At).DefaultIfEmpty().Max();
            int Of(AnimeStatus status) => kept.List.Count(e => e.Entry.Status == status);
            return x with { Watching = Of(AnimeStatus.Watching), Planning = Of(AnimeStatus.Planning), Completed = Of(AnimeStatus.Completed), Synced = sent > kept.Synced ? sent : kept.Synced };
        }).ToList();
        var differ = sites.All(x => x.Connected) && !store.Read(user, p => p.DifferSaid) && Kept(user, AnimeSites.AniList) is { } one && Kept(user, AnimeSites.Mal) is { } two
            ? MyList.Differ(one.List, two.List, id => Map?.Other(AnimeSites.AniList, id)) : (int?)null;
        return state with { Sites = sites, Differ = differ, OwnClient = store.MalClient is { Length: > 0 } };
    }

    public void Choose(string user, AnimeChoices choices) => store.Change(user, p =>
    {
        p.Tick = choices.Tick; p.Private = choices.Private; p.Discover = choices.Discover;
        if (choices.Follows is { } site && p.Sites.ContainsKey(site)) p.Follows = site;
        // Off means nothing more is sent, what waited included.
        if (!p.Tick) { p.Pending.Clear(); p.Unsure.Clear(); }
    });

    /// <summary>A notice shown: « first », « differ » or the key of a season in doubt. Never shown again.</summary>
    public void SaidTo(string user, string what) => store.Change(user, p =>
    {
        if (what == "first") p.FirstSaid = true;
        else if (what == "differ") p.DifferSaid = true;
        else if (p.Unsure.FirstOrDefault(x => x.Key == what) is { } x) x.Said = true;
    });

    public void Aside(string user, string site, int anime) => store.Change(user, p =>
    {
        var id = $"{site}:{anime}";
        if (!p.Aside.Contains(id)) p.Aside.Add(id);
        // The same anime on the other list, when the table knows it.
        if (Map?.Other(site, anime) is { } other && $"{(site == AnimeSites.Mal ? AnimeSites.AniList : AnimeSites.Mal)}:{other}" is var same && !p.Aside.Contains(same)) p.Aside.Add(same);
        if (p.Aside.Count > 1000) p.Aside.RemoveRange(0, p.Aside.Count - 1000);
    });

    public HashSet<int> AsideOf(string user, string site) => store.Read(user, p => p.Aside.Where(x => x.StartsWith(site + ":", StringComparison.Ordinal)).Select(x => int.Parse(x.AsSpan(site.Length + 1), System.Globalization.CultureInfo.InvariantCulture)).ToHashSet());

    /// <summary>An anime of the list as it is known here, or asked of the site (its entry then as it is there now).</summary>
    public async Task<(AnimeTitle Title, AnimeEntry? Entry)?> TitleAsync(string user, string site, int anime, CancellationToken ct)
    {
        var (list, _) = await ListAsync(user, site, false, ct).ConfigureAwait(false);
        if (list?.List.FirstOrDefault(x => x.Title.Id == anime) is { } listed) return (listed.Title, listed.Entry);
        var key = $"{site}:{anime}";
        if (_titles.TryGetValue(key, out var known) && now() - known.At < TimeSpan.FromDays(1) && list is not null) return (known.Title, null);
        var found = await AskAsync(user, site, (a, token, _) => a.GetAsync(token, anime, ct), ct).ConfigureAwait(false);
        if (found is { } x)
        {
            if (_titles.Count > 2000) _titles.Clear();
            _titles[key] = (now(), x.Title);
            if (x.Entry is { } entry) Note(user, site, x.Title, entry);
        }
        return found;
    }
    private readonly ConcurrentDictionary<string, (DateTimeOffset At, AnimeTitle Title)> _titles = new();

    public Task<List<AnimeTitle>> SearchAsync(string user, string site, string text, CancellationToken ct) => AskAsync(user, site, (a, token, _) => a.SearchAsync(token, text, ct), ct);

    /// <summary>
    /// What comes next, for MyAnimeList, which only says it title by title: the anime last watched or finished, 25 of them,
    /// each asked once a week. What is known now; <paramref name="missing"/> is asked in the background, for the next time.
    /// </summary>
    public List<AnimeListed> WithNext(string user, List<AnimeListed> list)
    {
        var recent = list.Where(x => x.Entry.Status is AnimeStatus.Watching or AnimeStatus.Completed).OrderByDescending(x => x.Entry.Updated).Take(25).ToList();
        var missing = recent.Where(x => !_malNext.TryGetValue(x.Title.Id, out var k) || now() - k.At > TimeSpan.FromDays(7)).Select(x => x.Title.Id).ToList();
        if (missing.Count > 0 && Interlocked.CompareExchange(ref _nexting, 1, 0) == 0)
            _ = Task.Run(async () =>
            {
                try
                {
                    foreach (var id in missing)
                    {
                        var found = await AskAsync(user, AnimeSites.Mal, (a, token, _) => a.GetAsync(token, id, CancellationToken.None), CancellationToken.None).ConfigureAwait(false);
                        _malNext[id] = (now(), found?.Title.Next ?? []);
                    }
                }
                catch (AnimeSiteException) { }
                finally { Volatile.Write(ref _nexting, 0); }
            });
        return [.. list.Select(x => _malNext.TryGetValue(x.Title.Id, out var k) ? x with { Title = x.Title with { Next = k.Next } } : x)];
    }
    private int _nexting;
}
