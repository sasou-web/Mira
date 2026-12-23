namespace Mira.Core;

/// <summary>
/// The keys of a long text that holds no control (« What's new »), read from the button under it, on Windows and Mac: ↑ ↓ a
/// few lines, Page Up and Page Down almost its place, Home and End its two ends.
/// </summary>
public static class Reading
{
    /// <summary>What ↑ and ↓ move it by: about three lines.</summary>
    public const double Line = 66;
    /// <summary>
    /// How far <paramref name="key"/> (named as WPF and Avalonia both do) moves a text of <paramref name="extent"/> in a place
    /// of <paramref name="viewport"/>, down when positive, past its end at most: the scroller stops there. Null: not one of them.
    /// </summary>
    public static double? By(string key, double viewport, double extent) => key switch
    {
        "Down" => Line,
        "Up" => -Line,
        // WPF's own names for Page Down and Page Up are Next and Prior.
        "PageDown" or "Next" => viewport * .9,
        "PageUp" or "Prior" => -viewport * .9,
        "End" => extent,
        "Home" => -extent,
        _ => null,
    };
}
