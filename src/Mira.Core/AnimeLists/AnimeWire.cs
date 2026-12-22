using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mira.Core.AnimeLists;

/// <summary>
/// An anime as a site describes it, the few things Mira shows. <paramref name="Out"/>: at least one episode (or the film)
/// is out. <paramref name="Next"/>: the next anime of its story (AniList's and MyAnimeList's « sequel »), when asked.
/// </summary>
public sealed record AnimeTitle(string Site, int Id, string Name, string? Romaji, string? Format, int? Year, int? Episodes, string? Cover,
    double? Rating, int? Minutes, bool Out, int? Other = null)
{
    public IReadOnlyList<AnimeTitle> Next { get; init; } = [];
    /// <summary>« TV · 2023 · 28 episodes »: what tells two anime of the same name apart.</summary>
    [JsonIgnore]
    public string Facts
    {
        get
        {
            var parts = new List<string>();
            if (AnimeRules.Format(Format) is { Length: > 0 } format) parts.Add(format);
            if (Year is { } year) parts.Add(year.ToString(CultureInfo.InvariantCulture));
            if (Episodes is > 1 and var n) parts.Add(Count(n, "épisode", "épisodes", "episode", "episodes"));
            else if (Minutes is > 0 and var minutes) parts.Add(Length(minutes));
            return string.Join(" · ", parts);
        }
    }
    public static string Length(int minutes) => minutes < 60 ? L($"{minutes} min", $"{minutes} min")
        : minutes % 60 == 0 ? L($"{minutes / 60} h 00", $"{minutes / 60} hr") : L($"{minutes / 60} h {minutes % 60:00}", $"{minutes / 60} hr {minutes % 60} min");
}

/// <summary>An anime on someone's list.</summary>
public sealed record AnimeListed(AnimeTitle Title, AnimeEntry Entry);

/// <summary>Why a site does not work for an account: its key ended (sign in again), it does not answer, it refuses Mira's Client ID.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AnimeProblem>))]
public enum AnimeProblem { None, SignIn, Down, Refused }

/// <summary>
/// A site as Settings → Anime lists shows it. <paramref name="Offered"/>: this server can connect it (MyAnimeList needs a
/// Client ID, which only the released extension has). <paramref name="Waiting"/>: episodes finished, not yet ticked there.
/// </summary>
public sealed record AnimeSiteState(string Site, bool Offered, bool Connected, string? Name = null, string? Format = null, AnimeProblem Problem = AnimeProblem.None,
    DateTimeOffset? Since = null, int Waiting = 0, int Watching = 0, int Planning = 0, int Completed = 0, DateTimeOffset? Synced = null, DateTimeOffset? Ends = null);

public sealed record AnimeChoices(bool Tick = true, bool Private = false, bool Discover = true, string? Follows = null);

/// <summary>What Mira wrote lately: one line a title, both sites together. <paramref name="Kind"/>: « tick », « add », « edit », « move ».</summary>
public sealed record AnimeSent(string Id, DateTimeOffset At, string Kind, string Name, int From, int To, IReadOnlyList<string> Sites, AnimeStatus Status, bool Undone = false);

/// <summary>A season Mira could not tell the anime of: nothing is ticked until someone chooses.</summary>
public sealed record AnimeUnsure(string Key, string ItemId, string Name, int? Season, int Episode, bool Said = false);

/// <summary>Everything Settings → Anime lists shows for the account signed in.</summary>
public sealed record AnimeListsState(IReadOnlyList<AnimeSiteState> Sites, AnimeChoices Choices, IReadOnlyList<AnimeSent> Sent, IReadOnlyList<AnimeUnsure> Unsure, int Version = 1)
{
    /// <summary>Both lists connected, and not said yet: how many anime differ from one to the other.</summary>
    public int? Differ { get; init; }
    /// <summary>The first episode ever ticked, not said yet (« Episode 17 ticked », with Undo).</summary>
    public AnimeSent? First { get; init; }
    /// <summary>This account may give the server another MyAnimeList Client ID (an administrator).</summary>
    public bool Admin { get; init; }
    /// <summary>The server uses a Client ID an administrator gave, not Mira's.</summary>
    public bool OwnClient { get; init; }

    [JsonIgnore] public IReadOnlyList<AnimeSiteState> Connected => [.. Sites.Where(x => x.Connected)];
    /// <summary>The list Discover and the titles' pages read.</summary>
    [JsonIgnore] public AnimeSiteState? Followed => Connected.FirstOrDefault(x => x.Site == Choices.Follows) ?? Connected.FirstOrDefault();
    /// <summary>A list asks something of the person (sign in again, or it turned Mira away): the amber dot of « Anime lists ».</summary>
    [JsonIgnore] public bool Asks => Connected.Any(x => x.Problem is AnimeProblem.SignIn or AnimeProblem.Refused);
}

/// <summary>
/// A title of the page « My list ». In the library: <paramref name="ItemId"/> (the film or the series),
/// <paramref name="PlayId"/> what plays next, <paramref name="Season"/> its season there. Not in it: TMDB's id when the
/// table knows it (<paramref name="Tmdb"/>, <paramref name="TmdbShow"/>), for its page in Discover, « Get » and « Watch now ».
/// </summary>
public sealed record AnimeCard(AnimeTitle Title, AnimeEntry? Entry, string? ItemId = null, string? PlayId = null, int? Season = null, int? Episode = null,
    int? Tmdb = null, bool TmdbShow = false, int? TmdbSeason = null);

/// <summary>« My list » in Discover, arranged by what to do with each title, by the server (<see cref="MyList.Arrange"/>).</summary>
public sealed record AnimePage(string Site, string Name, string? Format, IReadOnlyList<AnimeCard> Ready, IReadOnlyList<AnimeCard> ToGet, IReadOnlyList<AnimeCard> Next,
    IReadOnlyList<AnimeCard> Finished, int Watching, int Planning, int Completed, DateTimeOffset? Synced, AnimeProblem Problem = AnimeProblem.None)
{
    [JsonIgnore] public bool Empty => Watching + Planning + Completed == 0 && Ready.Count + ToGet.Count + Next.Count + Finished.Count == 0;
}

/// <summary>What « My list » says on a title's page. <paramref name="State"/>: « linked », « unsure » or « none » (not an anime: no line).</summary>
public sealed record AnimeOnTitle(string State, string? Key = null, int? Season = null, IReadOnlyList<AnimeOnSite>? Sites = null, string? Follows = null, bool Chosen = false)
{
    /// <summary>What Mira ticked there for this season, still in place: what « Move what Mira ticked? » counts.</summary>
    public int Ticked { get; init; }
    public const string Linked = "linked", Unsure = "unsure", None = "none";
    [JsonIgnore] public AnimeOnSite? Main => Sites?.FirstOrDefault(x => x.Site == Follows) ?? (Sites is { Count: > 0 } ? Sites[0] : null);
    /// <summary>Another list that says something else, said under the popover.</summary>
    [JsonIgnore]
    public AnimeOnSite? Different => Main is not { } main ? null : Sites!.FirstOrDefault(x => x.Site != main.Site && x.Problem == AnimeProblem.None
        && (x.Entry?.Progress != main.Entry?.Progress || x.Entry?.Status != main.Entry?.Status));
}

public sealed record AnimeOnSite(string Site, AnimeTitle Title, AnimeEntry? Entry, string? Format, AnimeProblem Problem = AnimeProblem.None);

/// <summary>How the extension and the apps write all of this.</summary>
public static class AnimeWire
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>How many episodes a line of « Sent lately » says: « episode 17 ticked », « episodes 8 to 11 ticked ».</summary>
    public static string Said(AnimeSent sent)
    {
        if (sent.Undone) return L("annulé", "undone");
        if (sent.Kind == "tick")
            return sent.From >= sent.To ? L($"épisode {sent.To} coché", $"episode {sent.To} ticked")
                : sent.To == sent.From + 1 ? L($"épisodes {sent.From} et {sent.To} cochés", $"episodes {sent.From} and {sent.To} ticked")
                : L($"épisodes {sent.From} à {sent.To} cochés", $"episodes {sent.From} to {sent.To} ticked");
        return sent.Kind == "add" ? L($"ajouté à « {AnimeRules.Name(sent.Status)} »", $"added to {AnimeRules.Name(sent.Status)}") : L("modifié dans Mira", "changed in Mira");
    }
}

/// <summary>
/// The address a site sends the browser back to (« mira://anilist#access_token=… », « mira://mal?code=…&amp;state=… »),
/// read by the app and handed at once to the extension, never kept nor written anywhere.
/// </summary>
public sealed record AnimeReturn(string Site, string? Token, int? Seconds, string? Code, string? State, bool Refused)
{
    public static AnimeReturn? Read(string? link)
    {
        if (!Uri.TryCreate(link?.Trim(), UriKind.Absolute, out var uri) || !uri.Scheme.Equals("mira", StringComparison.OrdinalIgnoreCase)) return null;
        var site = uri.Host.ToLowerInvariant();
        if (!AnimeSites.Known(site)) return null;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in (uri.Query.TrimStart('?') + "&" + uri.Fragment.TrimStart('#')).Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equal = pair.IndexOf('=');
            if (equal > 0) values.TryAdd(pair[..equal], Uri.UnescapeDataString(pair[(equal + 1)..].Replace('+', ' ')));
        }
        string? Value(string name, int max) => values.TryGetValue(name, out var v) && v.Length is > 0 && v.Length <= max ? v : null;
        var seconds = int.TryParse(Value("expires_in", 12), NumberStyles.None, CultureInfo.InvariantCulture, out var s) ? s : (int?)null;
        var read = new AnimeReturn(site, site == AnimeSites.AniList ? Value("access_token", 8192) : null, seconds, site == AnimeSites.Mal ? Value("code", 4096) : null, Value("state", 200), values.ContainsKey("error"));
        return read.Token is null && read.Code is null && !read.Refused ? null : read;
    }
}
