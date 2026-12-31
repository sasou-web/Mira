using static Mira.Core.Lang;

namespace Mira.Core;

/// <summary>
/// Two dates of a title's page (point 20 of the analysis of 2026-12-02). A series' years and whether it goes on, in its
/// line of facts: « 2013 – 2023 · Ended », « Since 2019 · Continuing », from Jellyfin's <c>Status</c> and <c>EndDate</c>
/// (given by a metadata provider or a tvshow.nfo; without them, the year alone as before). And the day a film or an
/// episode was watched, beside its Watched button: « Watched on November 3 ». Cases: tests/fixtures/title-dates.json,
/// shared with the iPhone (Home/TitleDates.swift).
/// </summary>
public static class TitleDates
{
    /// <summary>
    /// The years of a title and its state, each its own piece of the line of facts: a series ended « 2013 – 2023 »
    /// then « Ended » (one year when it ended the year it began), continuing « Since 2019 » then « Continuing »; any
    /// other title, or a series Jellyfin knows no state of, its year alone; nothing when it has neither.
    /// </summary>
    public static IReadOnlyList<string> Years(string? type, int? year, string? status, DateTimeOffset? end)
    {
        var start = year?.ToString(Culture);
        if (type != "Series") return start is null ? [] : [start];
        switch (status)
        {
            case "Ended":
                // The nearest midnight, as EpisodeCalendar.DayOf, but at any minute: many ends a real Jellyfin holds have their
                // month in the minutes (1 October 2023 as 1 January at 00:10 on its clock, 23:10 UTC the year before in Paris).
                var last = end is { Year: > 1 and < 9999 } at ? at.UtcDateTime.AddHours(12).Year : (int?)null;
                var span = start is null ? null : last > year ? $"{start} – {last.Value.ToString(Culture)}" : start;
                return span is null ? [L("Terminée", "Ended")] : [span, L("Terminée", "Ended")];
            case "Continuing":
                return start is null ? [L("En cours", "Continuing")] : [L("Depuis ", "Since ") + start, L("En cours", "Continuing")];
            default:
                return start is null ? [] : [start];
        }
    }

    /// <summary>The years of <paramref name="item"/>, as <see cref="Years(string?, int?, string?, DateTimeOffset?)"/>.</summary>
    public static IReadOnlyList<string> Years(MediaItem item) => Years(item.Type, item.ProductionYear, item.Status, item.EndDate);

    /// <summary>
    /// « Watched on November 3 » (« Vu le 3 novembre »), the year added when it is not this one: a film or an episode
    /// watched, with the day Jellyfin kept. Null otherwise: a series has no day of its own (Jellyfin 10.9 to 12.4).
    /// </summary>
    public static string? WatchedOn(string? type, bool played, DateTimeOffset? last, DateTime now)
    {
        if (!played || type is not ("Movie" or "Episode" or "Video") || last is not { Year: > 1 } at) return null;
        var local = at.ToLocalTime().DateTime;
        return L("Vu le ", "Watched on ") + (local.Year == now.Year ? Day(local) : Date(local));
    }

    /// <summary>The day <paramref name="item"/> was watched, as <see cref="WatchedOn(string?, bool, DateTimeOffset?, DateTime)"/>.</summary>
    public static string? WatchedOn(MediaItem item) => WatchedOn(item.Type, item.UserData.Played, item.UserData.LastPlayedDate, DateTime.Now);
}
