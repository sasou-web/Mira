using System.Text.Json;
using System.Text.Json.Serialization;
using Mira.Core;
using Mira.Core.AnimeLists;

namespace Mira.Jellyfin;

/// <summary>An account's key on a site, sealed in the file (<see cref="ServerSecrets"/>), never sent to an app nor written in a log.</summary>
public sealed class AnimeSignedIn
{
    [JsonConverter(typeof(ServerSecrets.Sealed))] public string? Token { get; set; }
    [JsonConverter(typeof(ServerSecrets.Sealed))] public string? Refresh { get; set; }
    public DateTimeOffset Issued { get; set; }
    public DateTimeOffset? Ends { get; set; }
    public string Name { get; set; } = "";
    public int Id { get; set; }
    public string? Format { get; set; }
    public AnimeProblem Problem { get; set; }
    public DateTimeOffset? Since { get; set; }
    [JsonIgnore] public AnimeAccount Account => new(Name, Id, Format);
}

/// <summary>An episode finished, still to tick on one site.</summary>
public sealed class AnimePending
{
    public string Site { get; set; } = "";
    public int Anime { get; set; }
    public int Episode { get; set; }
    /// <summary>The season of Jellyfin it comes from (<see cref="AnimeKey"/>).</summary>
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The episode's number in that season, which may not be the anime's.</summary>
    public int Seen { get; set; }
    public DateTimeOffset At { get; set; }
    public DateTimeOffset Next { get; set; }
    public int Tries { get; set; }
}

public sealed record AnimeChange(string Site, int Anime, AnimeEntry? Before, AnimeEntry After);

/// <summary>What Mira wrote on a list, kept 30 days with what was there before: « Undo ».</summary>
public sealed class AnimeWritten
{
    public string Id { get; set; } = "";
    public DateTimeOffset At { get; set; }
    public string Kind { get; set; } = "tick";
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public int From { get; set; }
    public int To { get; set; }
    /// <summary>The last episode ticked by its number in the season: what goes on the right anime when this one was wrong.</summary>
    public int Seen { get; set; }
    public bool Undone { get; set; }
    public List<AnimeChange> Changes { get; set; } = [];
    public AnimeSent Sent() => new(Id, At, Kind, Name, From, To, [.. Changes.Select(x => x.Site).Distinct()], Changes.Count > 0 ? Changes[^1].After.Status : AnimeStatus.Watching, Undone);
}

/// <summary>A season Mira could not tell the anime of, with what to try again once it can.</summary>
public sealed class AnimeDoubt
{
    public string Key { get; set; } = "";
    public string ItemId { get; set; } = "";
    public string Name { get; set; } = "";
    public int? Season { get; set; }
    public int Episode { get; set; }
    public string[] Sources { get; set; } = [];
    public bool Said { get; set; }
    public DateTimeOffset At { get; set; }
}

public sealed class AnimeProfile
{
    public Dictionary<string, AnimeSignedIn> Sites { get; set; } = [];
    public string? Follows { get; set; }
    public bool Tick { get; set; } = true;
    public bool Private { get; set; }
    public bool Discover { get; set; } = true;
    public bool FirstSaid { get; set; }
    public bool DifferSaid { get; set; }
    public List<AnimePending> Pending { get; set; } = [];
    public List<AnimeWritten> Journal { get; set; } = [];
    public List<AnimeDoubt> Unsure { get; set; } = [];
    /// <summary>« Not interested »: anime never offered again as what comes next (« anilist:12345 »).</summary>
    public List<string> Aside { get; set; } = [];
}

/// <summary>
/// The anime a season is, chosen by hand: for everyone on this server, and for both sites. <see cref="From"/>: which of
/// the anime's episodes the season's first one is (a season that goes on in the same anime). <see cref="None"/>: « It's not in this list ».
/// </summary>
public sealed class AnimeChosen
{
    [JsonPropertyName("anilist")] public int? AniList { get; set; }
    public int? Mal { get; set; }
    public int From { get; set; } = 1;
    public int Count { get; set; }
    public bool None { get; set; }
    public int? Of(string site) => site == AnimeSites.Mal ? Mal : AniList;
}

/// <summary>
/// What « Anime lists » keeps on the server: each Jellyfin account's keys, choices, what waits and what was written, and the
/// seasons linked by hand. One file beside the plugins' settings (Mira.lists.json), its account's alone, the keys sealed.
/// Read and changed under its lock (<see cref="Read"/>, <see cref="Change"/>); free of Jellyfin, for the tests.
/// </summary>
public sealed class AnimeStore
{
    private sealed class Kept
    {
        public Dictionary<string, AnimeProfile> Accounts { get; set; } = [];
        public Dictionary<string, AnimeChosen> Links { get; set; } = [];
        [JsonConverter(typeof(ServerSecrets.Sealed))] public string? MalClient { get; set; }
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private readonly string? _file;
    private readonly object _gate = new();
    private readonly Kept _kept;

    public AnimeStore(string? file)
    {
        _file = file;
        ServerSecrets.Plain();
        try { _kept = ServerFile.Read(file) is { } text ? JsonSerializer.Deserialize<Kept>(text, Json) ?? new() : new(); }
        catch (JsonException)
        {
            // Damaged: put aside, everyone signs in again (the lists themselves are on the sites).
            ServerFile.PutAside(file!, DateTimeOffset.UtcNow);
            _kept = new();
        }
        if (ServerSecrets.Plain() && ServerSecrets.Sealing) lock (_gate) Save();
    }

    /// <summary>The accounts with a list connected.</summary>
    public IReadOnlyList<string> Accounts { get { lock (_gate) return [.. _kept.Accounts.Where(x => x.Value.Sites.Count > 0).Select(x => x.Key)]; } }

    public string? MalClient
    {
        get { lock (_gate) return _kept.MalClient; }
        set { lock (_gate) { _kept.MalClient = value; Save(); } }
    }

    /// <summary>Something of an account, read under the lock; <paramref name="read"/> must copy what it returns. An account unknown is an empty one.</summary>
    public T Read<T>(string user, Func<AnimeProfile, T> read)
    {
        lock (_gate) return read(_kept.Accounts.TryGetValue(user, out var profile) ? profile : new());
    }

    /// <summary>Something of an account changed, then written.</summary>
    public T Change<T>(string user, Func<AnimeProfile, T> change)
    {
        lock (_gate)
        {
            if (!_kept.Accounts.TryGetValue(user, out var profile)) _kept.Accounts[user] = profile = new();
            var result = change(profile);
            Save();
            return result;
        }
    }

    public void Change(string user, Action<AnimeProfile> change) => Change(user, p => { change(p); return true; });

    /// <summary>An account gone from Jellyfin: its keys go with it.</summary>
    public void Forget(string user) { lock (_gate) if (_kept.Accounts.Remove(user)) Save(); }

    public AnimeChosen? Link(string key) { lock (_gate) return _kept.Links.GetValueOrDefault(key); }

    /// <summary>The seasons linked by hand to this anime, with their keys (what finds them in the library).</summary>
    public IReadOnlyList<(string Key, AnimeChosen Chosen)> Links(string site, int anime) { lock (_gate) return [.. _kept.Links.Where(x => !x.Value.None && x.Value.Of(site) == anime).Select(x => (x.Key, x.Value))]; }

    /// <summary>
    /// Links a season by hand. In an anime longer than the season, it starts after the seasons of the same series already
    /// linked to it (« Kabukimonogatari » after « Nekomonogatari Shiro », both in « Monogatari Second Season »).
    /// </summary>
    public AnimeChosen SetLink(string key, AnimeChosen chosen)
    {
        lock (_gate)
        {
            if (AnimeKey.Season(key) is { } season && !chosen.None)
                chosen.From = 1 + _kept.Links.Where(x => x.Key != key && AnimeKey.Season(x.Key) is { } other && other < season && AnimeKey.Series(x.Key) == AnimeKey.Series(key) && !x.Value.None
                    && ((chosen.AniList is { } a && x.Value.AniList == a) || (chosen.Mal is { } m && x.Value.Mal == m))).Sum(x => x.Value.Count);
            _kept.Links[key] = chosen;
            Save();
            return chosen;
        }
    }

    public void RemoveLink(string key) { lock (_gate) if (_kept.Links.Remove(key)) Save(); }

    private void Save()
    {
        if (_file is null) return;
        try { ServerSecrets.Write(_file, JsonSerializer.Serialize(_kept, Json)); }
        // A full disk: the change stays in memory, written with the next one.
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>A season of Jellyfin, or a film, named by its ids so that a file moved or a library scanned again keeps its link: « tvdb:102261:alternate:s5 ».</summary>
public static class AnimeKey
{
    public static string Of(int? tvdb, int? tmdb, string itemId, string? order, int season) =>
        Id(tvdb, tmdb, itemId) + (Aired(order) ? "" : ":" + order!.Trim().ToLowerInvariant()) + ":s" + season.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public static string Film(int? tmdb, string itemId) => tmdb is { } id ? $"film:tmdb:{id}" : $"film:item:{itemId}";
    private static string Id(int? tvdb, int? tmdb, string itemId) => tvdb is { } a ? $"tvdb:{a}" : tmdb is { } b ? $"tmdb:{b}" : $"item:{itemId}";

    /// <summary>
    /// Whether the series is numbered as aired: the only order the table knows. In another one (« alternate », Monogatari's
    /// books), the same season number is another season: the table would link the wrong anime without a doubt.
    /// </summary>
    public static bool Aired(string? order) => string.IsNullOrWhiteSpace(order) || order.Trim().ToLowerInvariant() is "aired" or "official" or "default" or "originalairdate" or "original_air_date";

    public static int? Season(string key) => key.LastIndexOf(":s", StringComparison.Ordinal) is > 0 and var at && int.TryParse(key.AsSpan(at + 2), out var season) ? season : null;
    public static string Series(string key) => key.LastIndexOf(":s", StringComparison.Ordinal) is > 0 and var at ? key[..at] : key;
}
