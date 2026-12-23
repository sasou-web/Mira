namespace Mira.Core;

/// <summary>
/// The one line over a series' episodes (« Droit aux épisodes », chosen by ogsas on 2026-12-24,
/// /mnt/project-files/fiche-anime/): the seasons on the left; on the right, against the tiles' edge, the list of an anime,
/// the season's counter, then its « ⋮ ». Windows and Mac lay it out from these rules.
/// </summary>
public static class SeasonLine
{
    public const double Height = 40;
    /// <summary>Between the seasons, the list, the counter and « ⋮ ».</summary>
    public const double Gap = 26;
    /// <summary>The seasons give way first, down to this: they scroll. Then the list, whose words are cut short.</summary>
    public const double SeasonsMin = 360, ListMin = 120;

    /// <summary>
    /// What the seasons and the list get of <paramref name="width"/>, each asked with its own whole width (0: not there).
    /// <paramref name="kept"/>: the counter and « ⋮ », with the gap between them, never cut.
    /// </summary>
    public static (double Seasons, double List) Share(double width, double seasons, double list, double kept)
    {
        var room = Math.Max(0, width - kept - (kept > 0 ? Gap : 0) - (list > 0 ? Gap : 0));
        if (list <= 0) return (room, 0);
        if (room - list >= Math.Min(seasons, SeasonsMin)) return (room - list, list);
        var cut = Math.Clamp(room - Math.Min(seasons, SeasonsMin), Math.Min(list, ListMin), list);
        return (Math.Max(0, room - cut), cut);
    }
}
