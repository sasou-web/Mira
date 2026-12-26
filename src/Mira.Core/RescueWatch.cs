namespace Mira.Core;

/// <summary>
/// Which lost drive (<see cref="RescueCatalog.Lost"/>) the rescue guide asks about, and when: after <see cref="After"/>
/// without it, then as its answer said. « Only unplugged »: not before it answered again. « Ask me later », closed, or
/// given up at its second step: a day later. No drive to bring the titles back on: once Mira is opened again, as said.
/// </summary>
public sealed class RescueWatch
{
    public static readonly TimeSpan After = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan Later = TimeSpan.FromDays(1);
    private readonly Dictionary<string, DateTimeOffset> _since = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _untilRestart = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The drives that don't answer now: one that came back is forgotten, asked about again if it stops once more. True when the settings changed.</summary>
    public bool Seen(IReadOnlyCollection<string> lost, PlayerSettings settings, DateTimeOffset now)
    {
        bool Back(string root) => !lost.Contains(root, StringComparer.OrdinalIgnoreCase);
        foreach (var root in _since.Keys.Where(Back).ToList()) _since.Remove(root);
        _untilRestart.RemoveWhere(Back);
        foreach (var root in lost) _since.TryAdd(root, now);
        return settings.RescueUnplugged.RemoveAll(Back) > 0;
    }

    /// <summary>The drive to ask about now, in the order given; null when none.</summary>
    public string? Due(IEnumerable<string> lost, PlayerSettings settings, DateTimeOffset now) => settings.RescueAskLater > now ? null
        : lost.FirstOrDefault(x => _since.TryGetValue(x, out var since) && now - since >= After && !_untilRestart.Contains(x) && !settings.RescueUnplugged.Contains(x, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Drives that held catalogued titles and no longer answer, apart from the one being brought back and those said gone:
    /// Jellyfin lists a dead folder's titles for ever, and the guide asked about a drive already replaced again and again.
    /// </summary>
    public static List<(string Drive, List<RescueTitle> Titles, long Size)> Lost(RescueCatalogFile catalog, RescueList? rescue, PlayerSettings settings, Func<string, bool> answers) =>
        RescueCatalog.Lost(catalog, root => string.Equals(root, rescue?.Drive, StringComparison.OrdinalIgnoreCase) || settings.RescueGone.Contains(root, StringComparer.OrdinalIgnoreCase) || answers(root));

    /// <summary>« It's gone for good » and its titles to bring back: remembered once their list is done, or forgotten.</summary>
    public static void Gone(PlayerSettings settings, string root)
    {
        settings.RescueUnplugged.RemoveAll(x => string.Equals(x, root, StringComparison.OrdinalIgnoreCase));
        if (!settings.RescueGone.Contains(root, StringComparer.OrdinalIgnoreCase)) settings.RescueGone.Add(root);
    }
    /// <summary>One said gone that answers (its letter given to a new drive) is a drive like the others. True when the settings changed.</summary>
    public static bool Answered(PlayerSettings settings, Func<string, bool> answers) => settings.RescueGone.RemoveAll(x => answers(x)) > 0;

    public static void AskLater(PlayerSettings settings, DateTimeOffset now) => settings.RescueAskLater = now + Later;

    /// <summary>« Plug in a drive, then open Mira again: it will ask you again »: not before.</summary>
    public void NoOtherDrive(string root) => _untilRestart.Add(root);
}
