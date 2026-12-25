namespace Mira.Desktop.Services;

/// <summary>
/// Lab only (never merged): parts of the pages turned off one by one, to know what each costs
/// (<c>MIRA_SMOOTH_TRIAL=nocache,norefresh…</c>).
/// </summary>
internal static class Trial
{
    private static readonly HashSet<string> On = [.. (Environment.GetEnvironmentVariable("MIRA_SMOOTH_TRIAL") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    public static string Names => On.Count == 0 ? "-" : string.Join(',', On);
    /// <summary>A page found again is not asked again from Jellyfin.</summary>
    public static readonly bool NoRefresh = On.Contains("norefresh");
    /// <summary>The answer behind a page found again waits for its rows to land.</summary>
    public static readonly bool LateRefresh = On.Contains("laterefresh");
    /// <summary>No picture kept of each card.</summary>
    public static readonly bool NoCache = On.Contains("nocache");
    /// <summary>No shadow under the badges.</summary>
    public static readonly bool NoShadow = On.Contains("noshadow");
    /// <summary>Posters scaled by the graphics card alone.</summary>
    public static readonly bool Linear = On.Contains("linear");
    /// <summary>No poster set on the grid's cards: their BlurHash alone.</summary>
    public static readonly bool NoArt = On.Contains("noart");
    /// <summary>At most two cards put in the grid per frame of a scroll.</summary>
    public static readonly bool Spread = On.Contains("spread");
    /// <summary>WPF's wait for the next vsync ended on time (<see cref="FramePace"/>).</summary>
    public static readonly bool Pace = On.Contains("pace");
    /// <summary>Four times the memory for decoded images.</summary>
    public static readonly bool BigMemory = On.Contains("bigmem");
    /// <summary>The posters asked last are fetched first.</summary>
    public static readonly bool Lifo = On.Contains("lifo");
    /// <summary>The rows do not rise.</summary>
    public static readonly bool NoRise = On.Contains("norise");
}
