namespace Mira.Core;

/// <summary>
/// A damped spring towards <paramref name="Target"/>, solved exactly from <paramref name="Start"/>, moving at
/// <paramref name="Speed"/>, at <paramref name="Since"/>: the same curve at 60 Hz or 240 Hz, and another one can go on from
/// where it is and as fast as it moves (<see cref="JellyPill"/>, <see cref="MiniSlide"/>). Damping under 1: it goes a little
/// past its target and comes back. Times in seconds.
/// </summary>
public readonly record struct Spring(double Target, double Start, double Speed, double Since, double Hz, double Damping)
{
    public static Spring Still(double at) => new(at, at, 0, 0, 1, .5);

    public (double At, double Speed) At(double now)
    {
        var y0 = Start - Target;
        if (y0 == 0 && Speed == 0) return (Target, 0);
        var t = Math.Max(0, now - Since);
        var w = 2 * Math.PI * Hz; var a = Damping * w; var wd = w * Math.Sqrt(1 - Damping * Damping);
        var b = (Speed + a * y0) / wd;
        var e = Math.Exp(-a * t); var c = Math.Cos(wd * t); var s = Math.Sin(wd * t);
        return (Target + e * (y0 * c + b * s), e * ((wd * b - a * y0) * c + (-a * b - wd * y0) * s));
    }

    /// <summary>Closer than <paramref name="near"/> to its target, and slower than <paramref name="slow"/>: still.</summary>
    public bool Settled(double now, double near, double slow)
    {
        var (at, speed) = At(now);
        return Math.Abs(at - Target) < near && Math.Abs(speed) < slow;
    }
}
