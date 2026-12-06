using System.Globalization;

namespace Mira.Core;

/// <summary>
/// Mira for Windows' start, step by step from the moment Windows created its process (smoothness lot 5, 2026-12-06): the
/// window built, its interface laid out, shown, the Home kept from the last time drawn, Jellyfin's drawn, the black
/// lifted. Written to the frame probe's log (MIRA_FRAME_PROBE) and in --start-check's report, to decide with numbers
/// whether ReadyToRun or the library cache's check at the start are worth changing. Each step counts once, its first time.
/// </summary>
public sealed class StartupTimeline(DateTimeOffset processStart)
{
    public const string Constructor = "window built", Interface = "interface laid out", Loaded = "shown", KeptHome = "kept Home drawn",
        JellyfinHome = "Jellyfin's Home drawn", Lifting = "black lifting", Lifted = "black lifted";
    private readonly List<(string Step, TimeSpan At)> _steps = [];
    private readonly Lock _gate = new();
    /// <summary>The step <paramref name="step"/> reached at <paramref name="now"/>; nothing when it was already.</summary>
    public void Mark(string step, DateTimeOffset now)
    {
        lock (_gate) if (_steps.All(x => x.Step != step)) _steps.Add((step, now - processStart));
    }
    /// <summary>How long after the process' creation <paramref name="step"/> came; null before it did.</summary>
    public TimeSpan? At(string step)
    {
        lock (_gate) return _steps.FirstOrDefault(x => x.Step == step) is { Step: not null } found ? found.At : null;
    }
    /// <summary>« start: window built 412 ms, interface laid out 690 ms, … », in the order they came.</summary>
    public override string ToString()
    {
        lock (_gate) return "start: " + (_steps.Count == 0 ? "nothing yet" : string.Join(", ", _steps.OrderBy(x => x.At).Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Step} {x.At.TotalMilliseconds:0} ms"))));
    }
}
