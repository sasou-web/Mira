namespace Mira.Core;

/// <summary>
/// The time a message has left before leaving on its own (Windows and Mac). It only runs in front of someone: Mira in
/// front, and the mouse moved or a key pressed since the message came. Said while you were in another window or away from the
/// screen, it is still there when you come back (« qu’on les rate pas », ogsas, 2026-12-25). It waits under the pointer and
/// the keyboard focus, and leaves a moment after them.
/// </summary>
public sealed class NoticeClock
{
    /// <summary>How often the window calls <see cref="Beat"/> while the message is in front of someone.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromMilliseconds(250);
    /// <summary>At least this long once the pointer or the focus has left it.</summary>
    public static readonly TimeSpan Released = TimeSpan.FromSeconds(3);

    private TimeSpan _left;
    /// <summary>Someone was there since it came.</summary>
    public bool Seen { get; private set; }

    /// <summary>A message comes, or another one in its place: its whole time ahead (<see cref="Legibility.NoticeDuration"/>).</summary>
    /// <param name="seen">Nobody to wait for: it was just said another way (on the player's line), or a check looks at the window.</param>
    public void Start(string message, bool seen = false) { _left = Legibility.NoticeDuration(message); Seen = seen; }

    /// <summary>The mouse moved or a key was pressed, Mira in front.</summary>
    public void Touched() => Seen = true;

    /// <summary>One <see cref="Every"/> more, Mira in front. True: its time is up.</summary>
    /// <param name="held">The pointer or the keyboard focus is on it.</param>
    public bool Beat(bool held)
    {
        if (held) { Seen = true; if (_left < Released) _left = Released; return false; }
        if (!Seen) return false;
        _left -= Every;
        return _left <= TimeSpan.Zero;
    }
}

/// <summary>Where a message sits (« La capsule », mockup A chosen by ogsas on 2026-12-25): at the top of the window, in the middle.</summary>
public static class NoticePlace
{
    /// <summary>From the window's top: in the strip of the title bar, which nothing else fills there.</summary>
    public const double Top = 10;
    /// <summary>Under that strip, when « Offline » at its left would be covered.</summary>
    public const double UnderBadge = 40;
    /// <summary>Between the badge and the message, at least.</summary>
    public const double Gap = 12;

    /// <param name="window">The window's width.</param>
    /// <param name="notice">The message's width, as drawn.</param>
    /// <param name="badge">The right edge of « Offline », or 0 when it is not shown.</param>
    /// <param name="zoom">The pages' zoom (couch mode, a larger text): the room above it grows with it.</param>
    public static double From(double window, double notice, double badge, double zoom = 1)
        => Math.Max(Top * zoom, badge > 0 && (window - notice) / 2 < badge + Gap ? UnderBadge : 0);
}
