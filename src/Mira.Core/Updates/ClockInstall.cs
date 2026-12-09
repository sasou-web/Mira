namespace Mira.Core.Updates;

/// <summary>
/// Mira for Windows kept by the clock (the PC of Jellyfin, a download, a copy being kept): the cross never closes it, so a
/// version waiting « for Mira to close » never came in (Dell, 2026-12-09: 0.9.27 downloaded on 12-07, still waiting two
/// days later). Like the Mac's Dock (<see cref="MacInstall.InstallsFromDock"/>): once its window has stayed hidden a while
/// with nothing that quitting would cut, the new version is installed and Mira opens again hidden, by the clock.
/// </summary>
public static class ClockInstall
{
    /// <summary>The argument of a Mira opened again by its update while it was by the clock: hidden, as at sign-in.</summary>
    public const string Argument = "--by-the-clock";
    /// <summary>How long the window stays hidden, nothing going on, before a new version waiting is installed.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMinutes(3);
    /// <summary>
    /// Whether the new version waiting is installed now: the window hidden for <see cref="Quiet"/> at least, automatic
    /// updates on, and nothing that a restart would cut (a playback, a group, a party, a « Watch now », TorLink, a copy).
    /// </summary>
    public static bool Installs(TimeSpan hidden, bool waiting, bool automatic, bool busy) => waiting && automatic && !busy && hidden >= Quiet;
}
