namespace Mira.Core;

/// <summary>
/// The mini-player on its way out of the window's edge or back against it (<see cref="MiniDock"/>), on Windows and on the
/// Mac: a spring, a little past its place, back once and still (ogsas, 2026-12-25: « un truc bouncy […] pas un truc sec »).
/// Sent back on the way, it goes on from where it is and as fast as it moves: it turns round, it never stops dead.
/// When the window's thread was held up on the way (a pointer that crossed Home: 0.1 s on the Dell, 2026-12-25), it moves on
/// from where it stopped instead of jumping to where it would have been. Places in the window's units, times in seconds.
/// </summary>
public sealed class MiniSlide
{
    /// <summary>The bounce: the family of the switches' pill (<see cref="JellyPill"/>).</summary>
    public const double Hz = 2.8, Damping = .72;
    /// <summary>
    /// How far past its place, at most: what <see cref="Damping"/> gives from the edge. Let go far across the window after a
    /// drag, the spring is damped more, or it would hide a part of itself in the edge before it rests.
    /// </summary>
    public const double Past = 14.5;
    /// <summary>However far it comes from, it is still by then, unless the thread was held up on the way.</summary>
    public const int LongestMs = 700;
    /// <summary>Close enough and slow enough to be still: what is left is under a pixel, and the controls can come.</summary>
    private const double Near = .6, Slow = 30;

    /// <summary>Longer than this between two looks at it, and than twice the one before: the thread was held up. Not a slow screen, whose frames are all long.</summary>
    private const double Stall = .04;

    private Spring _across, _down;
    private double? _seen;
    private double _usual = 1 / 60d, _held;

    public MiniSlide(double x, double y) { _across = Spring.Still(x); _down = Spring.Still(y); }

    /// <summary>Sent to (<paramref name="x"/>, <paramref name="y"/>) at <paramref name="now"/>.</summary>
    public void Go(double x, double y, double now) { var own = Own(now); _across = Towards(_across, x, own); _down = Towards(_down, y, own); }
    private static Spring Towards(Spring spring, double target, double now)
    {
        var (at, speed) = spring.At(now);
        return new(target, at, speed, now, Hz, DampingFor(Math.Abs(target - at)));
    }
    /// <summary>The damping that takes it <see cref="Past"/> its place at most, from <paramref name="distance"/> away and still.</summary>
    private static double DampingFor(double distance)
    {
        if (distance <= Past) return Damping;
        var share = Math.Log(Past / distance);
        return Math.Max(Damping, -share / Math.Sqrt(Math.PI * Math.PI + share * share));
    }

    /// <summary>Its own time: a stall counts for the frame before it, no more.</summary>
    private double Own(double now)
    {
        if (_seen is { } seen && now > seen)
        {
            var frame = now - seen; var stalled = frame > Stall && frame > 2 * _usual;
            if (stalled) _held += frame - _usual;
            // Long frames one after the other are the screen's own: it goes by the clock again.
            _usual = stalled ? 2 * _usual : frame;
        }
        _seen = Math.Max(_seen ?? now, now);
        return now - _held;
    }

    /// <summary>Where it is at <paramref name="now"/>, looked at frame after frame; there, exactly, once <see cref="Settled"/>.</summary>
    public (double X, double Y) At(double now)
    {
        var own = Own(now);
        return Still(own) ? (_across.Target, _down.Target) : (_across.At(own).At, _down.At(own).At);
    }

    /// <summary>There, and still.</summary>
    public bool Settled(double now) => Still(Own(now));
    private bool Still(double own) => _across.Settled(own, Near, Slow) && _down.Settled(own, Near, Slow);
}
