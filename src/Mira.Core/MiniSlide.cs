namespace Mira.Core;

/// <summary>
/// The mini-player on its way out of the window's edge or back against it (<see cref="MiniDock"/>), on Windows and on the
/// Mac: a spring, a little past its place, back once and still (ogsas, 2026-12-25: « un truc bouncy […] pas un truc sec »).
/// Sent back on the way, it goes on from where it is and as fast as it moves: it turns round, it never stops dead.
/// Places in the window's units, times in seconds.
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
    /// <summary>However far it comes from, it is still by then.</summary>
    public const int LongestMs = 700;
    /// <summary>Close enough and slow enough to be still: what is left is under a pixel, and the controls can come.</summary>
    private const double Near = .6, Slow = 30;

    private Spring _across, _down;

    public MiniSlide(double x, double y) { _across = Spring.Still(x); _down = Spring.Still(y); }

    /// <summary>Sent to (<paramref name="x"/>, <paramref name="y"/>) at <paramref name="now"/>.</summary>
    public void Go(double x, double y, double now) { _across = Towards(_across, x, now); _down = Towards(_down, y, now); }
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

    /// <summary>Where it is at <paramref name="now"/>; there, exactly, once <see cref="Settled"/>.</summary>
    public (double X, double Y) At(double now) => Settled(now) ? (_across.Target, _down.Target) : (_across.At(now).At, _down.At(now).At);

    /// <summary>There, and still.</summary>
    public bool Settled(double now) => _across.Settled(now, Near, Slow) && _down.Settled(now, Near, Slow);
}
