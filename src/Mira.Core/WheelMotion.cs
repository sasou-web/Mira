namespace Mira.Core;

/// <summary>What moves a list: where it stands, where it goes, how fast (<see cref="ScrollMotion"/>, <see cref="WheelMotion"/>).</summary>
public interface IScrollMotion
{
    double Position { get; }
    double Target { get; }
    bool Moving { get; }
    void Reset(double position);
    void Add(double delta, double maximum);
    double Step(double seconds, double maximum);
}

/// <summary>
/// The wheel as Chromium moves its pages (Chrome, Edge, Discord and every app built on it: what a hand is used to on
/// Windows), from cc/animation/scroll_offset_animation_curve.cc, read on 2026-12-25, and chosen by ogsas on his own screen that day: a curve that starts gently and lands
/// gently (cubic-bezier .42, 0, .58, 1), 200 ms for a notch down to 100 ms for the four notches of a wheel spun fast. A
/// notch while the list moves aims it further, the new curve starting at the speed the list has. Unlike Chromium's, a wheel
/// turned back moves the list back at once.
/// </summary>
public sealed class WheelMotion : IScrollMotion
{
    /// <summary>A notch, Windows set to three lines (its own default), and what one line makes of it.</summary>
    public const double Notch = 100, Line = Notch / 3;
    /// <summary>
    /// Whole notches of a wheel (Windows' 120 each), not the small steps of a trackpad's two fingers or of a wheel without
    /// notches: those are a motion already, which a gentle start would only hold back.
    /// </summary>
    public static bool Notches(int delta) => delta % 120 == 0;
    /// <summary>A curve lasts <see cref="Longest"/> up to <see cref="Near"/> pixels of the screen to go, <see cref="Shortest"/> from <see cref="Far"/> on.</summary>
    public const double Longest = .2, Shortest = .1, Near = 120, Far = 480;
    private const double X1 = .42, X2 = .58;
    private double _start, _distance, _length, _elapsed, _slope;
    /// <summary>The screen's pixels in a unit (Windows' scale): Chromium counts the way to go in pixels.</summary>
    public double Scale { get; set; } = 1;
    public double Position { get; private set; }
    public double Target { get; private set; }
    public bool Moving => _elapsed < _length && Position != Target;
    /// <summary>The list's speed (units per second, signed) where the last step left it.</summary>
    public double Speed => Moving ? Slope(_elapsed / _length) * _distance / _length : 0;

    public void Reset(double position) { Position = Target = _start = Math.Max(0, position); _distance = _length = _elapsed = _slope = 0; }
    public void Add(double delta, double maximum)
    {
        var moving = Moving; var speed = Speed;
        var target = moving ? Target : Position;
        if (moving && delta * (Target - Position) < 0) { target = Position; speed = 0; }
        target = Math.Clamp(target + delta, 0, Math.Max(0, maximum));
        // At the end of the list, a notch more moves nothing: the glide under way ends as it was going to.
        if (moving && target == Target) return;
        Plan(target, speed);
    }
    public double Step(double seconds, double maximum)
    {
        maximum = Math.Max(0, maximum);
        // The content shrank under the target: towards its new end, from where the list stands, at the speed it has.
        if (Target > maximum) { var speed = Speed; Position = Math.Min(Position, maximum); Plan(maximum, speed); }
        _elapsed = Math.Min(_length, _elapsed + Math.Max(0, seconds));
        // The curve of a list already fast passes its end by a thousandth just before it lands: never past it.
        Position = Math.Clamp(_elapsed >= _length ? Target : _start + _distance * Math.Min(1, At(_elapsed / _length)), 0, maximum);
        return Position;
    }
    private void Plan(double target, double speed)
    {
        Target = target; _start = Position; _distance = target - Position; _elapsed = 0;
        if (_distance == 0) { _length = 0; return; }
        var ramp = Math.Clamp((Math.Abs(_distance) * Scale - Near) / (Far - Near), 0, 1);
        _length = Longest + (Shortest - Longest) * ramp;
        // A list too fast for that comes to rest sooner: the way to go at its speed, and half as long again and once more.
        if (speed * _distance > 0) _length = Math.Min(_length, _distance / speed * 2.5); else speed = 0;
        _slope = speed * _length / _distance;
    }
    // The curve: x(t) and y(t), its first point raised by the speed the list has.
    private static double Bezier(double t, double a, double b) => 3 * (1 - t) * (1 - t) * t * a + 3 * (1 - t) * t * t * b + t * t * t;
    private static double Along(double t, double a, double b) => 3 * (1 - t) * (1 - t) * a + 6 * (1 - t) * t * (b - a) + 3 * t * t * (1 - b);
    private static double Solve(double x)
    {
        double low = 0, high = 1;
        for (var i = 0; i < 40; i++) { var t = (low + high) / 2; if (Bezier(t, X1, X2) < x) low = t; else high = t; }
        return (low + high) / 2;
    }
    private double At(double u) => Bezier(Solve(u), X1 * _slope, 1);
    private double Slope(double u) { var t = Solve(u); return Along(t, X1 * _slope, 1) / Along(t, X1, X2); }
}
