namespace Mira.Core;

/// <summary>
/// The clock of a movement drawn frame by frame, in milliseconds. A frame moves it by at most <see cref="PageCrossing.Step"/>
/// for the first few, so that a long first frame never eats the movement; then by at most <see cref="Late"/>, so that a slow
/// PC skips a little instead of taking two seconds.
/// </summary>
internal struct FrameClock
{
    private const int First = 3, Late = 100;
    private int _frames;
    public double At { get; private set; }
    public void Advance(double gap) => At += Math.Clamp(gap, 0, _frames++ < First ? PageCrossing.Step : Late);
    public void Restart() { At = 0; _frames = 0; }

    /// <summary>How much of a part that starts at <paramref name="start"/> and lasts <paramref name="ms"/> is done at <paramref name="at"/>, from 0 to 1.</summary>
    public static double Part(double at, double start, double ms) => double.IsPositiveInfinity(at) ? 1 : Math.Clamp((at - start) / ms, 0, 1);
    /// <summary>Fast then slow: a line or a picture that comes.</summary>
    public static double Soft(double p) => 1 - (1 - p) * (1 - p);
}
