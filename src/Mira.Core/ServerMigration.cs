using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mira.Core.Family;
using Mira.Core.TorLink;
using static Mira.Core.Lang;

namespace Mira.Core;

/// <summary>An account to carry: its name, its id on each server (none yet on the new one: made there, locked), what it has.</summary>
public sealed record MoveAccount(string FromId, string Name, string? ToId, IReadOnlyList<(string Id, UserData Data)> Titles)
{
    public int Watched => Titles.Count(x => x.Data.Played);
    public int Resume => Titles.Count(x => !x.Data.Played && x.Data.PlaybackPositionTicks > 0);
    public int Favorites => Titles.Count(x => x.Data.IsFavorite);
}

/// <summary>A collection made by hand on the old server: its name and its titles there.</summary>
public sealed record MoveCollection(string Name, IReadOnlyList<string> Titles);

/// <summary>What « Move to another server » would carry (<see cref="ServerMigration.PreviewAsync"/>).</summary>
public sealed record MovePreview(
    IReadOnlyList<MoveAccount> Accounts, IReadOnlyList<MoveCollection> Collections,
    IReadOnlyDictionary<string, (string To, bool ByName)> Matches,
    IReadOnlyList<string> Missing, IReadOnlyList<string> ByName)
{
    /// <summary>
    /// Accounts asked for on the new server by a carrying cut short: found there by the next one, they are Mira's, locked
    /// by a password nobody knows (« what's done stays done, try again to finish » keeps the same preview).
    /// </summary>
    internal HashSet<string> Made { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>What was carried, account by account, and what could not be.</summary>
public sealed record MoveResult(int Accounts, int Titles, int Collections, IReadOnlyList<string> Created, IReadOnlyList<string> Failed)
{
    /// <summary>Titles left out because the account is not shown them on the new server, by account.</summary>
    public IReadOnlyList<(string Account, int Titles)> Unseen { get; init; } = [];
}

/// <summary>
/// « Move to another server » (idea 8 of 2026-11-18, maquette 8 A, ogsas, 2026-12-04): what each account watched, where it
/// stopped, its favorites, and the collections made by hand, carried from this Jellyfin to another one, both through
/// their API with an administrator of each (Windows and Mac, the same rules). A title is found again by its ids (TMDb,
/// IMDb, TheTVDB; an episode by its series' ids, season and number), else by its name and year (said). It only adds: a
/// title watched on the new server stays watched, a favorite stays, a resume point is taken only when it is newer.
/// Nothing changes on the old server. Accounts missing on the new one are made there with a password nobody knows
/// (locked, set one in Security); disabled accounts and party guests stay behind.
/// </summary>
public static class ServerMigration
{
    /// <summary>The accounts of Users (an administrator's answer) worth carrying: not disabled, not a party guest's.</summary>
    public static List<(string Id, string Name)> Accounts(JsonElement users)
    {
        var list = new List<(string, string)>();
        if (users.ValueKind != JsonValueKind.Array) return list;
        foreach (var user in users.EnumerateArray())
        {
            var policy = user.TryGetProperty("Policy", out var p) ? p : default;
            bool Flag(string name) => policy.ValueKind == JsonValueKind.Object && policy.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
            var guest = policy.ValueKind == JsonValueKind.Object && policy.TryGetProperty("BlockedTags", out var tags) && tags.ValueKind == JsonValueKind.Array
                && tags.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.String && x.GetString() == "mira-guest");
            if (Flag("IsDisabled") || guest) continue;
            if (user.TryGetProperty("Id", out var id) && user.TryGetProperty("Name", out var name) && id.GetString() is { Length: > 0 } i && name.GetString() is { Length: > 0 } n) list.Add((i, n));
        }
        return list;
    }

    private static IEnumerable<string> IdKeys(string kind, Dictionary<string, string>? ids)
    {
        foreach (var provider in new[] { "Tmdb", "Imdb", "Tvdb" })
            if (ids?.FirstOrDefault(x => string.Equals(x.Key, provider, StringComparison.OrdinalIgnoreCase)).Value is { Length: > 0 } value) yield return $"{kind}:{provider.ToLowerInvariant()}:{value.ToLowerInvariant()}";
    }

    /// <summary>A title's keys, its ids first, its name last (<c>name:</c>).</summary>
    public static List<string> Keys(MediaItem item, IReadOnlyDictionary<string, MediaItem> series)
    {
        var keys = new List<string>();
        switch (item.Type)
        {
            case "Movie":
                keys.AddRange(IdKeys("movie", item.ProviderIds));
                keys.Add($"name:movie:{ReleaseName.Key(item.Name)}:{item.ProductionYear}");
                break;
            case "Series":
                keys.AddRange(IdKeys("series", item.ProviderIds));
                keys.Add($"name:series:{ReleaseName.Key(item.Name)}:{item.ProductionYear}");
                break;
            case "Episode" when item.ParentIndexNumber is { } season && item.IndexNumber is { } number:
                var show = item.SeriesId is { } id ? series.GetValueOrDefault(id) : null;
                keys.AddRange(IdKeys("series", show?.ProviderIds).Select(x => $"{x}:s{season}e{number}"));
                keys.Add($"name:episode:{ReleaseName.Key(item.SeriesName ?? show?.Name ?? "")}:s{season}e{number}");
                break;
        }
        return keys;
    }

    /// <summary>Each title of the old server found on the new one: its id there, and whether by its name only.</summary>
    public static Dictionary<string, (string To, bool ByName)> Match(IReadOnlyList<MediaItem> from, IReadOnlyList<MediaItem> to)
    {
        static Dictionary<string, MediaItem> Shows(IEnumerable<MediaItem> items) => items.Where(x => x.Type == "Series").GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.First());
        var there = new Dictionary<string, string>(StringComparer.Ordinal);
        var toShows = Shows(to);
        foreach (var item in to) foreach (var key in Keys(item, toShows)) there.TryAdd(key, item.Id);
        var fromShows = Shows(from);
        var matches = new Dictionary<string, (string, bool)>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in from)
            foreach (var key in Keys(item, fromShows))
                if (there.TryGetValue(key, out var id)) { matches[item.Id] = (id, key.StartsWith("name:", StringComparison.Ordinal)); break; }
        return matches;
    }

    /// <summary>
    /// What to send for one title (Jellyfin's UpdateUserItemDataDto), or null when the new server already has it all:
    /// watched and favorite only added, the resume point taken when newer and the title not watched there, the play
    /// count and last date the larger.
    /// </summary>
    public static JsonObject? Merge(UserData from, UserData? to)
    {
        var change = new JsonObject();
        var played = to?.Played == true || from.Played;
        if (from.Played && to?.Played != true) change["Played"] = true;
        if (from.IsFavorite && to?.IsFavorite != true) change["IsFavorite"] = true;
        if (!played && from.PlaybackPositionTicks > 0 && (to is null || to.PlaybackPositionTicks == 0 || (from.LastPlayedDate ?? DateTimeOffset.MinValue) > (to.LastPlayedDate ?? DateTimeOffset.MinValue)))
            if (from.PlaybackPositionTicks != to?.PlaybackPositionTicks) change["PlaybackPositionTicks"] = from.PlaybackPositionTicks;
        if (from.PlayCount > (to?.PlayCount ?? 0)) change["PlayCount"] = from.PlayCount;
        if (from.LastPlayedDate is { } last && (to?.LastPlayedDate is not { } there || last > there) && change.Count > 0) change["LastPlayedDate"] = last.UtcDateTime;
        return change.Count == 0 ? null : change;
    }

    /// <summary>A collection made by hand: Jellyfin's sagas carry a TMDb collection id, and the new server makes its own.</summary>
    public static bool HandMade(MediaItem box) => box.Type == "BoxSet" && box.ProviderIds?.Keys.Any(x => x.StartsWith("Tmdb", StringComparison.OrdinalIgnoreCase)) != true;

    /// <summary>What would be carried: read on both servers, nothing changed.</summary>
    public static async Task<MovePreview> PreviewAsync(JellyfinClient from, JellyfinClient to, CancellationToken ct = default)
    {
        var fromTitles = await from.MoveTitlesAsync(null, ct);
        var toTitles = await to.MoveTitlesAsync(null, ct);
        var matches = Match(fromTitles, toTitles);
        var names = fromTitles.ToDictionary(x => x.Id, x => x.Type == "Episode" ? TitleUpgrade.Title(x) : x.ProductionYear is { } year && !x.Name.Contains(year.ToString(Culture), StringComparison.Ordinal) ? $"{x.Name} ({year})" : x.Name);
        var toAccounts = Accounts(await to.GetAsync<JsonElement>("Users", ct));
        var accounts = new List<MoveAccount>();
        foreach (var (id, name) in Accounts(await from.GetAsync<JsonElement>("Users", ct)))
        {
            var titles = (await from.MoveTitlesAsync(id, ct)).Where(x => x.UserData.Played || x.UserData.IsFavorite || x.UserData.PlaybackPositionTicks > 0).Select(x => (x.Id, x.UserData)).ToList();
            var there = toAccounts.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            accounts.Add(new(id, name, there.Id, titles));
        }
        var collections = new List<MoveCollection>();
        foreach (var box in (await from.GetAsync<ItemsResult>($"Items?userId={from.Connection.UserId}&recursive=true&includeItemTypes=BoxSet&fields=ProviderIds&enableImages=false", ct)).Items.Where(HandMade))
            collections.Add(new(box.Name, (await from.GetAsync<ItemsResult>($"Items?userId={from.Connection.UserId}&parentId={Uri.EscapeDataString(box.Id)}&enableImages=false", ct)).Items.Select(x => x.Id).ToList()));
        var used = accounts.SelectMany(x => x.Titles.Select(t => t.Id)).Concat(collections.SelectMany(x => x.Titles)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = used.Where(x => !matches.ContainsKey(x) && names.ContainsKey(x)).Select(x => names[x]).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        var byName = used.Where(x => matches.TryGetValue(x, out var m) && m.ByName && names.ContainsKey(x)).Select(x => names[x]).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        return new(accounts, collections, matches, missing, byName);
    }

    /// <summary>
    /// Carries <paramref name="preview"/> to <paramref name="to"/>: each account (made when missing), title by title, then
    /// the collections (one of the same name there: what it lacks added). <paramref name="progress"/>: the account and
    /// its titles done, of all. Cut short, it is started again with the same preview: the accounts are read again, those
    /// the first time made are taken up. A title the account is not shown there (a library closed to it) is left out and
    /// counted: Jellyfin answers 404 to it, which stopped everything at the same place each time.
    /// </summary>
    public static async Task<MoveResult> CarryAsync(JellyfinClient to, MovePreview preview, IProgress<(string Account, int Done, int Total)>? progress = null, CancellationToken ct = default)
    {
        var created = new List<string>(); var failed = new List<string>();
        var unseen = new List<(string, int)>();
        var titles = 0; var accounts = 0;
        var known = preview.Accounts.Any(x => x.ToId is null) ? Accounts(await to.GetAsync<JsonElement>("Users", ct)) : [];
        foreach (var account in preview.Accounts)
        {
            ct.ThrowIfCancellationRequested();
            var userId = account.ToId ?? known.FirstOrDefault(x => string.Equals(x.Name, account.Name, StringComparison.OrdinalIgnoreCase)).Id;
            if (userId is null)
            {
                // Before the answer: a connection cut there may have left the account made.
                preview.Made.Add(account.Name);
                try { userId = await to.CreateLockedUserAsync(account.Name, ct); }
                // Refused, not a server that stopped answering: that one ends the carrying, to be tried again.
                catch (Exception ex) when (ex is UserInputException or JellyfinRefusedException or HttpRequestException { StatusCode: < HttpStatusCode.InternalServerError })
                { preview.Made.Remove(account.Name); failed.Add(account.Name); continue; }
            }
            if (account.ToId is null && preview.Made.Contains(account.Name)) created.Add(account.Name);
            var there = (await to.MoveTitlesAsync(userId, ct)).ToDictionary(x => x.Id, x => x.UserData, StringComparer.OrdinalIgnoreCase);
            var done = 0; var hidden = 0;
            progress?.Report((account.Name, 0, account.Titles.Count));
            foreach (var (id, data) in account.Titles)
            {
                ct.ThrowIfCancellationRequested();
                if (preview.Matches.TryGetValue(id, out var match))
                {
                    if (!there.TryGetValue(match.To, out var now)) hidden++;
                    else if (Merge(data, now) is { } change)
                    {
                        // Gone since it was read: as one it is not shown.
                        try { await to.SetUserDataAsync(userId, match.To, change, ct); titles++; }
                        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound) { hidden++; }
                    }
                }
                if (++done % 20 == 0 || done == account.Titles.Count) progress?.Report((account.Name, done, account.Titles.Count));
            }
            accounts++;
            if (hidden > 0) unseen.Add((account.Name, hidden));
        }
        var collections = 0;
        if (preview.Collections.Count > 0)
        {
            var existing = await to.CollectionsAsync(ct: ct);
            foreach (var collection in preview.Collections)
            {
                var ids = collection.Titles.Where(preview.Matches.ContainsKey).Select(x => preview.Matches[x].To).Distinct().ToList();
                if (ids.Count == 0) continue;
                if (existing.FirstOrDefault(x => string.Equals(x.Name, collection.Name, StringComparison.CurrentCultureIgnoreCase)) is { } same) await to.SetInCollectionAsync(same.Id, ids, inside: true, ct);
                else await to.CreateCollectionAsync(collection.Name, ids, ct);
                collections++;
            }
        }
        return new(accounts, titles, collections, created, failed) { Unseen = unseen };
    }

    /// <summary>What the end says of the titles left out (<see cref="MoveResult.Unseen"/>), null when there is none.</summary>
    public static string? UnseenLine(MoveResult result, string toName) => result.Unseen.Count == 0 ? null
        : L($"Laissés de côté, parce que ces comptes ne les voient pas sur {toName} : {string.Join(", ", result.Unseen.Select(x => $"{x.Account} ({Count(x.Titles, "titre", "titres", "title", "titles")})"))}. Ouvre-leur la bibliothèque dans Jellyfin, puis recommence.",
            $"Left out, because these accounts can’t see them on {toName}: {string.Join(", ", result.Unseen.Select(x => $"{x.Account} ({Count(x.Titles, "titre", "titres", "title", "titles")})"))}. Give them access to that library in Jellyfin, then do this again.");

    /// <summary>« 612 watched · 9 to resume · 48 favorites ».</summary>
    public static string Line(MoveAccount account) => string.Join(" · ", new[]
    {
        L($"{account.Watched} vus", $"{account.Watched} watched"), Count(account.Resume, "à reprendre", "à reprendre", "to resume", "to resume"), Count(account.Favorites, "favori", "favoris", "favorite", "favorites"),
    });
}

public sealed partial class JellyfinClient
{
    /// <summary>
    /// Films, series and episodes with their ids, as <paramref name="userId"/> sees them with its progress (null: this
    /// account), read by pages, for « Move to another server » (<see cref="ServerMigration"/>).
    /// </summary>
    public async Task<List<MediaItem>> MoveTitlesAsync(string? userId, CancellationToken ct = default)
    {
        var all = new List<MediaItem>(); var seen = new HashSet<string>();
        for (var start = 0; ;)
        {
            const int page = 500;
            var result = await GetAsync<ItemsResult>($"Items?userId={Uri.EscapeDataString(userId ?? Connection.UserId)}&recursive=true&includeItemTypes=Movie,Series,Episode&fields=ProviderIds,ProductionYear"
                + $"&isMissing=false&enableImages=false&enableUserData=true&sortBy=SortName&startIndex={start}&limit={page}", ct);
            start += result.Items.Count;
            var fresh = result.Items.Where(x => seen.Add(x.Id)).ToList(); all.AddRange(fresh);
            if (result.Items.Count < page || fresh.Count == 0 || start >= result.TotalRecordCount) return all;
        }
    }

    /// <summary>One title's progress for an account (Jellyfin 10.9 and later: UserItems/{id}/UserData), only what is sent changes.</summary>
    public async Task SetUserDataAsync(string userId, string itemId, JsonObject change, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync($"UserItems/{Uri.EscapeDataString(itemId)}/UserData?userId={Uri.EscapeDataString(userId)}", change, ct);
        await CheckAsync(response);
    }

    /// <summary>An account made for « Move to another server », locked by a password nobody knows (<see cref="AccountSecurity.LockPassword"/>): its id.</summary>
    public async Task<string> CreateLockedUserAsync(string name, CancellationToken ct = default)
    {
        using var created = await _http.PostAsJsonAsync("Users/New", new { Name = name, Password = AccountSecurity.LockPassword() }, ct);
        if (created.StatusCode == HttpStatusCode.BadRequest) throw new UserInputException(L($"Jellyfin refuse le nom « {name} ».", $"Jellyfin refuses the name “{name}”."));
        await CheckAsync(created);
        return (await created.Content.ReadFromJsonAsync<AuthUser>(Json.Options, ct))?.Id ?? throw new IOException(L("Jellyfin n’a pas donné le compte créé.", "Jellyfin didn’t return the account it made."));
    }
}
