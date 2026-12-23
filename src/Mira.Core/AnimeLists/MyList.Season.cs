namespace Mira.Core.AnimeLists;

/// <summary>A series' page: what the list says beside its season. The apps' alone, the extension does not draw it.</summary>
public static partial class MyList
{
    /// <summary>
    /// What the list says of the season shown, on the line of a series' seasons beside its counter: « Completed · ★ 9 ». How
    /// far the list is only when it teaches something: other than what Mira counts (<paramref name="seen"/>), or an anime
    /// that is not as long as the season (a season cut in two). Never once completed, nor for an anime of one episode. Null
    /// when there is nothing to say.
    /// </summary>
    public static AnimeSeasonLine? SeasonLine(AnimeOnTitle? on, int? season, int seen, int total)
    {
        if (on is null) return null;
        if (on.State == AnimeOnTitle.Unsure) return new(AnimeSeasonKind.Unsure, AnimeText.Which(season), "", AnimeText.Which(season));
        if (on.State != AnimeOnTitle.Linked) return on is { State: AnimeOnTitle.None, Chosen: true } ? new(AnimeSeasonKind.NotLinked, AnimeText.NotLinked, "", AnimeText.NotLinked + " · " + AnimeText.Which(season)) : null;
        if (on.Main is not { } main) return null;
        if (main.Entry is not { } entry) return new(AnimeSeasonKind.Add, AnimeText.AddToMyList, "", AnimeText.AddToMyList + " · " + main.Title.Name);
        var length = main.Title.Episodes;
        var rest = new List<string>();
        if (entry.Status != AnimeStatus.Completed && length is not 1 && (entry.Progress > 0 || entry.Status == AnimeStatus.Watching) && (entry.Progress != seen || length is > 0 && length != total))
            rest.Add(Progress(entry.Progress, length));
        if (AnimeRules.Score(entry.Score, main.Format) is { Length: > 0 } score) rest.Add("★ " + score);
        return new(AnimeSeasonKind.Entry, AnimeRules.Name(entry.Status), string.Join(" · ", rest), Tab + " · " + Line(main));
    }
}

/// <summary>What a press on the season's line of the list does: its menu, « Planning », or the anime it is.</summary>
public enum AnimeSeasonKind { Entry, Add, Unsure, NotLinked }

/// <summary>
/// The list on the line of a series' seasons (<see cref="MyList.SeasonLine"/>): the words that carry it, the quieter rest
/// (« 5 of 12 · ★ 9 »), and what a screen reader says, never cut short.
/// </summary>
public sealed record AnimeSeasonLine(AnimeSeasonKind Kind, string Lead, string Rest, string Said)
{
    /// <summary>All of what is written, for the bubble when it does not fit.</summary>
    public string Whole => Rest.Length == 0 ? Lead : Lead + " · " + Rest;
}
