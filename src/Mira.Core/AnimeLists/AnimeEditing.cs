namespace Mira.Core.AnimeLists;

/// <summary>
/// An entry being changed in the popover of « My list »: what it shows at once, and what is left to send. The presses of −
/// and + come in a row: the apps wait a moment after the last one, then send them together (<see cref="Take"/>), as the
/// extension would work them out from the list itself (<see cref="AnimeRules.Edit"/>).
/// </summary>
public sealed class AnimeEditing(AnimeTitle title, AnimeEntry? entry, string? format)
{
    public AnimeTitle Title { get; } = title;
    public string? Format { get; } = format;
    /// <summary>The entry as it will be; null while the anime is on no list and nothing was chosen.</summary>
    public AnimeEntry? Now { get; private set; } = entry;
    /// <summary>Changed since the last <see cref="Take"/>.</summary>
    public bool Changed => _status is not null || _progress is not null || _score is not null;
    private AnimeStatus? _status;
    private int? _progress, _score;

    public void Choose(AnimeStatus status)
    {
        if (Now?.Status == status) return;
        _status = status; Now = AnimeRules.Edit(Now, status, null, null, Title.Episodes);
    }
    public void Episodes(bool up)
    {
        var from = Now?.Progress ?? 0;
        var to = Math.Max(0, Title.Episodes is > 0 and var all ? Math.Min(all, from + (up ? 1 : -1)) : from + (up ? 1 : -1));
        if (to == from) return;
        _progress = to; Now = AnimeRules.Edit(Now, null, to, null, Title.Episodes);
        // A status chosen before the episodes were: it is the episodes' now, said with them.
        if (_status is not null) _status = Now.Status;
    }
    public void Score(bool up)
    {
        var from = Now?.Score ?? 0; var to = AnimeRules.Step(from, up, Format);
        if (to == from) return;
        _score = to; Now = AnimeRules.Edit(Now, null, null, to, Title.Episodes);
    }
    /// <summary>What to send now, once.</summary>
    public (AnimeStatus? Status, int? Progress, int? Score) Take()
    {
        var change = (_status, _progress, _score);
        _status = null; _progress = null; _score = null;
        return change;
    }
    /// <summary>The ids a change goes to: this site's, and the other one's when known (the extension finds it otherwise).</summary>
    public static (int? AniList, int? Mal) Ids(AnimeTitle title) => title.Site == AnimeSites.Mal ? (title.Other, title.Id) : (title.Id, title.Other);
}
