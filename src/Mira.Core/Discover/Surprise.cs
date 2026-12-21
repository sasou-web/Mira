using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mira.Core.Discover;

/// <summary>« Surprise me »: any length, or films under two hours (never a series: Dell, 2026-12-11, « Under 2 hr » drew 15 seasons of one).</summary>
public enum SurpriseLength { Any, Short }

/// <summary>A drawn title and the line that says why it was offered (« Animation, like most of what you watch »).</summary>
public sealed record SurpriseDraw(DiscoverTitle Title, string Why);

/// <summary>
/// « Surprise me » on « Discover »: one title drawn among what the page read (rows, picks, trends, moods), out, with a
/// backdrop and a summary, not in the library and not refused (« Not my kind », kept on Jellyfin for the account under
/// <see cref="Preference"/>). Nothing more is asked of TMDB to draw: only the drawn title's page, as « More info » does.
/// </summary>
public static class Surprise
{
    /// <summary>The account's refusals, beside « mira.choices »' other preferences: a JSON list of <see cref="DiscoverTitle.Key"/>.</summary>
    public const string Preference = "mira.notmykind";
    /// <summary>Refusals kept, the newest; earlier draws shown; draws tried before giving up on « Under 2 hr ».</summary>
    public const int MaxRefused = 500, Earlier = 4, Tries = 6;
    /// <summary>« Under 2 hr », in minutes.</summary>
    public const int ShortMinutes = 120;

    /// <summary>What can be drawn for a tab: each title once, with the first reason the page gave it.</summary>
    public static IReadOnlyList<SurpriseDraw> Pool(DiscoverPage page, DiscoverKind kind, IReadOnlySet<int> refused, DateOnly today, SurpriseLength length = SurpriseLength.Any)
    {
        var pool = new List<SurpriseDraw>();
        var seen = new HashSet<int>();
        void Add(DiscoverTitle title, string why)
        {
            if (!Magazine.Matches(title, kind) || title.Coming(today) || title.Backdrop is null || title.Overview is not { Length: > 0 }) return;
            if (length == SurpriseLength.Short && title.Show) return;
            if (page.Owned.Contains(title.Key) || refused.Contains(title.Key) || !seen.Add(title.Key)) return;
            pool.Add(new SurpriseDraw(title, Why(page, title, why)));
        }
        foreach (var pick in page.Picks) Add(pick.Title, pick.Why);
        foreach (var row in page.Rows)
        {
            if (row.Reason == DiscoverReason.Coming) continue;
            var why = row switch
            {
                { Reason: DiscoverReason.Person, Person: { } person } => Magazine.By(person),
                { Reason: DiscoverReason.Because or DiscoverReason.Collection } => row.Title,
                _ => row.Why,
            };
            foreach (var title in row.Titles) Add(title, why);
        }
        foreach (var title in page.Trending) Add(title, Magazine.TrendingWhy);
        foreach (var mood in page.Moods) foreach (var title in mood.Titles) Add(title, mood.Name);
        return pool;
    }

    /// <summary>
    /// One title from <paramref name="pool"/>, the better rated more often (TMDB's rating weighed by how many rated it, as
    /// the week's pick); never one of <paramref name="recent"/> (the title shown and the earlier draws) while another is left.
    /// </summary>
    public static SurpriseDraw? Draw(IReadOnlyList<SurpriseDraw> pool, IReadOnlyCollection<int> recent, Random random)
    {
        var left = pool.Where(x => !recent.Contains(x.Title.Key)).ToList();
        if (left.Count == 0) left = pool.Where(x => recent.Count == 0 || x.Title.Key != recent.Last()).ToList();
        if (left.Count == 0) return null;
        var weights = left.Select(x => Math.Max(1, x.Title.Rating) * Math.Log10(Math.Max(10, x.Title.Votes))).ToList();
        var roll = random.NextDouble() * weights.Sum();
        for (var i = 0; i < left.Count; i++)
            if ((roll -= weights[i]) < 0) return left[i];
        return left[^1];
    }

    /// <summary>Whether a drawn title's page fits the length asked: under 2 hr, a film whose length TMDB does not know fits, a series never.</summary>
    public static bool Fits(DiscoverDetail? detail, SurpriseLength length) =>
        length == SurpriseLength.Any || detail is null || !detail.Title.Show && detail.Runtime is not > ShortMinutes;

    /// <summary>
    /// The posters on the wall while a title is drawn: under 2 hr, only films « Under 100 minutes » holds when the pool has
    /// some (Dell, 2026-12-11: The Godfather Part II went by under « Under 2 hr »), else the whole pool.
    /// </summary>
    public static IReadOnlyList<SurpriseDraw> Reel(IReadOnlyList<SurpriseDraw> pool, DiscoverPage page, SurpriseLength length)
    {
        if (length == SurpriseLength.Any) return pool;
        var known = KnownShort(page);
        var kept = pool.Where(x => known.Contains(x.Title.Key)).ToList();
        return kept.Count > 0 ? kept : pool;
    }
    /// <summary>The films the page knows to be short, without reading their own page (« Under 100 minutes »).</summary>
    internal static HashSet<int> KnownShort(DiscoverPage page) => page.Moods.Where(x => x.Key == "short").SelectMany(x => x.Titles).Select(x => x.Key).ToHashSet();

    /// <summary>The earlier draws after a new one: the newest last, <see cref="Earlier"/> at most, each once.</summary>
    public static IReadOnlyList<SurpriseDraw> Remember(IReadOnlyList<SurpriseDraw> earlier, SurpriseDraw shown) =>
        earlier.Where(x => x.Title.Key != shown.Title.Key).Append(shown).TakeLast(Earlier).ToList();

    // ——— Refusals kept on Jellyfin ———

    /// <summary>The refusals kept (the preference's text); anything unreadable counts as nothing.</summary>
    public static List<int> Read(JsonNode? node)
    {
        if (node is JsonValue text && text.GetValueKind() == JsonValueKind.String)
            try { node = JsonNode.Parse(text.GetValue<string>()); } catch (JsonException) { return []; }
        if (node is not JsonArray all) return [];
        return all.OfType<JsonValue>().Where(x => x.GetValueKind() == JsonValueKind.Number && x.TryGetValue<int>(out var key) && key != 0)
            .Select(x => x.GetValue<int>()).Distinct().ToList();
    }

    /// <summary>The preference's text once <paramref name="key"/> is refused: the newest last, <see cref="MaxRefused"/> at most.</summary>
    public static string Refuse(IReadOnlyList<int> refused, int key) => Write(refused.Where(x => x != key).Append(key));
    /// <summary>The preference's text once « Undo » took <paramref name="key"/> back.</summary>
    public static string Forgive(IReadOnlyList<int> refused, int key) => Write(refused.Where(x => x != key));
    private static string Write(IEnumerable<int> keys) => new JsonArray(keys.TakeLast(MaxRefused).Select(x => (JsonNode)x).ToArray()).ToJsonString();

    // ——— Words ———

    /// <summary>Why a title was drawn: the library's genre when it has it, else the reason the page gave it.</summary>
    public static string Why(DiscoverPage page, DiscoverTitle title, string reason) =>
        page.Genre is { } genre && title.Genres.Contains(genre.Id) ? L($"{genre.Name}, comme la plupart de ce que tu regardes", $"{genre.Name}, like most of what you watch") : reason;

    public static string Button => L("Surprends-moi", "Surprise me");
    public static string Kicker => L("TA SURPRISE", "YOUR SURPRISE");
    public static string Picking => L("On t’en choisit un…", "Picking one for you…");
    /// <summary>Under « Picking one for you… »: how many titles the draw is among.</summary>
    public static string Among(int count, DiscoverKind kind) => kind switch
    {
        DiscoverKind.Movies => L($"Parmi {Count(count, "film", "films", "film", "films")} que tu n’as pas, proches de ce que tu regardes", $"Among {Count(count, "film", "films", "film", "films")} you don’t have, close to what you watch"),
        DiscoverKind.Shows => L($"Parmi {Count(count, "série", "séries", "show", "shows")} que tu n’as pas, proches de ce que tu regardes", $"Among {Count(count, "série", "séries", "show", "shows")} you don’t have, close to what you watch"),
        DiscoverKind.Anime => L($"Parmi {Count(count, "anime", "anime", "anime", "anime")} que tu n’as pas, proches de ce que tu regardes", $"Among {Count(count, "anime", "anime", "anime", "anime")} you don’t have, close to what you watch"),
        _ => L($"Parmi {Count(count, "titre", "titres", "title", "titles")} que tu n’as pas, proches de ce que tu regardes", $"Among {Count(count, "titre", "titres", "title", "titles")} you don’t have, close to what you watch"),
    };
    public static string Anything => L("Tout", "Anything");
    public static string Kind(DiscoverKind kind) => kind == DiscoverKind.All ? Anything : Magazine.Kind(kind);
    public static string Length(SurpriseLength length) => length == SurpriseLength.Any ? L("Toute durée", "Any length") : L("Moins de 2 h", "Under 2 hr");
    public static string Another => L("Un autre", "Another one");
    public static string NotMyKind => L("Pas mon genre", "Not my kind");
    public static string EarlierDraws => L("Tirés avant", "Earlier draws");
    /// <summary>
    /// Nothing left to draw with these filters. « Shows » with « Under 2 hr » is always empty (never a series under two
    /// hours, decision of 2026-12-11): said as such, not « come back next week », which would change nothing.
    /// </summary>
    public static (string Title, string Text) Nothing(DiscoverKind kind, SurpriseLength length) => kind == DiscoverKind.Shows && length == SurpriseLength.Short
        ? (L("Aucune série en moins de 2 h", "No series under 2 hr"), L("« Moins de 2 h » ne tire que des films : enlève-le pour tirer une série.", "“Under 2 hr” only draws films: take it off to draw a series."))
        : (L("Plus rien à tirer", "Nothing left to draw"), L("Essaie un autre filtre, ou reviens la semaine prochaine : Découvrir aura changé.", "Try another filter, or come back next week: Discover will have changed."));
    /// <summary>The notice after « Not my kind » (the title goes from the screen; where the refusal is kept is not visible).</summary>
    public static string Refused(string name) => L($"{name} ne sera plus proposé sur ce compte", $"{name} won’t be offered to this account again");
    public static string Undo => L("Annuler", "Undo");
}
