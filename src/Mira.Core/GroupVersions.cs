using System.Text.Json;
using static Mira.Core.Lang;

namespace Mira.Core;

/// <summary>
/// « Regarder ensemble »: which Mira each one of the group runs (« Sur le prénom », chosen on 2026-12-24). Each app
/// already says its version to Jellyfin in every request; the extension gives it to the members of the same group only
/// (GET Mira/group). Versions are compared between apps of Mira only, against the newest one of the group: the menu
/// says everyone's, the player only the ones to update. Another app is said by its name; a version that is not known,
/// or an extension older than this, says nothing. The same on the iPhone: tests/fixtures/syncplay.json (versions).
/// </summary>
public static class GroupVersions
{
    /// <summary>One device of the group, as the extension says it: its account, its app, that app's version (empty: not known).</summary>
    public sealed record App(string Name, string Client, string Version);
    /// <summary>One person: <paramref name="Says"/> = their Mira's version, else their app's name, else null; <paramref name="Older"/> than the group's newest Mira.</summary>
    public sealed record Line(string Name, bool Me, string? Says, bool Older);

    /// <summary>The extension's answer; empty for anything else.</summary>
    public static List<App> Parse(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("apps", out var apps) || apps.ValueKind != JsonValueKind.Array) return [];
        return [.. apps.EnumerateArray().Where(x => Text(x, "name").Length > 0).Select(x => new App(Text(x, "name"), Text(x, "client"), Text(x, "version")))];
        static string Text(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";
    }

    /// <summary>
    /// A line per person, this account (<paramref name="me"/>) first with this device's own version (<paramref name="mine"/>),
    /// the others in Jellyfin's order. An account with several devices in the group: its oldest Mira, the one to update.
    /// </summary>
    public static List<Line> Lines(IReadOnlyList<string> people, string? me, string mine, IReadOnlyList<App> apps)
    {
        bool Mine(string name) => me is not null && string.Equals(name, me, StringComparison.OrdinalIgnoreCase);
        var others = people.Where(x => !Mine(x)).Select(name =>
        {
            var theirs = apps.Where(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
            var mira = theirs.Where(IsMira).Select(x => Known(x.Version)).OfType<Version>().Order().FirstOrDefault();
            return (Name: name, Mira: mira, Says: mira?.ToString() ?? theirs.FirstOrDefault(x => !IsMira(x) && !string.IsNullOrWhiteSpace(x.Client))?.Client);
        }).ToList();
        // Nothing said by the extension: this Mira's own version would be alone, with nothing to compare it to.
        var own = apps.Count == 0 ? null : Known(mine);
        var newest = others.Select(x => x.Mira).Append(own).OfType<Version>().DefaultIfEmpty().Max();
        var lines = others.Select(x => new Line(x.Name, false, x.Says, x.Mira is not null && x.Mira < newest)).ToList();
        if (me is not null) lines.Insert(0, new Line(people.FirstOrDefault(Mine) ?? me, true, own?.ToString(), own is not null && own < newest));
        return lines;
    }

    /// <summary>This device's Mira is the older one: « Your Mira is older » in the player, « Update Mira » in the menu.</summary>
    public static bool Behind(IEnumerable<Line> lines) => lines.Any(x => x is { Me: true, Older: true });

    /// <summary>After this account's name in the menu.</summary>
    public static string You => L("toi", "you");
    public static string Update => L("Mettre Mira à jour", "Update Mira");
    /// <summary>A line of the menu as a screen reader says it: « Sam, Mira 0.9.30, older » (the colour is not heard).</summary>
    public static string Spoken(Line line) => string.Join(", ", new[]
    {
        line.Name, line.Me ? You : null, line.Says is { } says && Known(says) is not null ? "Mira " + says : line.Says, line.Older ? L("plus ancienne", "older") : null,
    }.OfType<string>());

    private static bool IsMira(App app) => app.Client.Equals("Mira", StringComparison.OrdinalIgnoreCase);
    /// <summary>x.y.z (or x.y.z.w); null for anything else and for 0.0.0, what an app that does not know its version says.</summary>
    private static Version? Known(string text) =>
        Version.TryParse(text, out var version) && version.Build >= 0 && version > new Version(0, 0, 0, int.MaxValue) ? version : null;
}
