namespace Mira.Core;

/// <summary>
/// « Image » of Mira for Windows and Mac (Réglages → Lecture & sous-titres): how mpv draws the video. « Standard » is mpv's own; « Cinéma »
/// (default) times each frame to the screen (a 24 images/s film on a 60 Hz screen without judder) and smooths banding,
/// cheap enough for a laptop's integrated graphics; « Maximale » adds mpv's high-quality scaling (its
/// <c>high-quality</c> profile), for a graphics card. Applied when a playback starts: <c>interpolation</c> sizes the
/// hardware decoder's frames when it opens. A PC that cannot keep up (<see cref="PictureWatch"/>) gets the level below.
/// </summary>
public static class PictureQuality
{
    public const string Standard = "standard", Cinema = "cinema", Best = "max";
    public static IReadOnlyList<(string Key, string Label, string Details)> Choices =>
    [
        (Standard, L("Standard", "Standard"), L("Le rendu d’origine de mpv, le plus léger", "mpv’s own rendering, the lightest")),
        (Cinema, L("Cinéma", "Cinema"), L("Mouvements fluides sur tout écran, sans bandes dans les dégradés", "Smooth motion on any screen, no banding in gradients")),
        (Best, L("Maximale", "Maximum"), L("Cinéma, avec la mise à l’échelle la plus fine : pour une vraie carte graphique", "Cinema, with the finest scaling: for a dedicated graphics card")),
    ];
    /// <summary>
    /// The same levels on a Mac (<see cref="Options"/> without <c>displaySync</c>): mpv draws into Mira's own view there,
    /// without knowing the screen's refresh, so « Cinéma » keeps the frames' own timing.
    /// </summary>
    public static IReadOnlyList<(string Key, string Label, string Details)> MacChoices =>
    [
        (Standard, L("Standard", "Standard"), L("Le rendu d’origine de mpv, le plus léger", "mpv’s own rendering, the lightest")),
        (Cinema, L("Cinéma", "Cinema"), L("Le rendu de mpv ; le lissage des dégradés reste coupé sur Mac pour l’instant", "mpv’s rendering; gradient smoothing stays off on Mac for now")),
        (Best, L("Maximale", "Maximum"), L("Avec la mise à l’échelle la plus fine", "With the finest scaling")),
    ];
    /// <summary>A saved choice Mira knows, else « Cinéma ».</summary>
    public static string Known(string? choice) => Choices.Any(x => x.Key == choice) ? choice! : Cinema;
    public static string Label(string? choice) => Choices.First(x => x.Key == Known(choice)).Label;
    /// <summary>The level under this one; null under « Standard ».</summary>
    public static string? Lower(string? choice) => Known(choice) switch { Best => Cinema, Cinema => Standard, _ => null };

    /// <summary>
    /// mpv's options for a level, each option any level sets: its value there, or null for mpv's own default (so going
    /// down a level while a video plays puts each one back). Without <paramref name="displaySync"/> (a Mac: mpv's render
    /// API does not know the screen's refresh, and would fall back to the audio's timing with a warning), frames keep
    /// their own timing, without interpolation.
    /// </summary>
    public static IReadOnlyList<(string Name, string? Value)> Options(string? choice, bool displaySync = true, bool deband = true)
    {
        var level = Known(choice);
        bool cinema = level != Standard, best = level == Best, timed = cinema && displaySync;
        return
        [
            // Frames timed to the screen's refresh, the audio resampled by at most 1 % to follow: no frame shown twice
            // as long as the next (24 on 60 Hz). Interpolation blends only the frames that fall between two refreshes.
            ("video-sync", timed ? "display-resample" : null),
            ("interpolation", timed ? "yes" : null),
            ("tscale", timed ? "oversample" : null),
            // Not on a Mac (deband false): the grey picture of a MacBook (M2, 0.8.7 to 0.9.1) came back with the screen's
            // ICC profile and deband both off, and the two were never told apart on a real Mac.
            ("deband", cinema && deband ? "yes" : null),
            // mpv's high-quality profile (etc/builtin.conf).
            ("scale", best ? "ewa_lanczossharp" : null),
            ("scale-antiring", best ? "0.6" : null),
            ("hdr-peak-percentile", best ? "99.995" : null),
            ("hdr-contrast-recovery", best ? "0.30" : null),
        ];
    }
}

/// <summary>
/// Whether the PC keeps up with the « Image » chosen: frames mpv dropped while the video plays steadily. Not counted:
/// a pause, a seek, waiting for data, another speed, the window resized or put in full screen (display-timed frames
/// are skipped then, by design), and the few seconds after each.
/// </summary>
public sealed class PictureWatch
{
    /// <summary>Dropped frames in <see cref="Window"/> of steady playback that mean the PC cannot keep up: about 5 % at 24 images/s.</summary>
    public const int Limit = 12;
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(10), Settle = TimeSpan.FromSeconds(3);
    /// <summary>
    /// How often the players look (Windows MainWindow.Picture.cs, Mac PlayerPage.Picture.cs): once a second, not at each
    /// tick of their timer (ten a second), which only costs mpv's lock. What happened between two looks (a pause, a seek)
    /// is told to the next one as not steady.
    /// </summary>
    public static readonly TimeSpan Look = TimeSpan.FromSeconds(1);
    private readonly Queue<(DateTimeOffset At, long Drops)> _samples = new();
    private DateTimeOffset _settledAt = DateTimeOffset.MinValue;
    /// <summary>
    /// One look at the player; true once the drops since <see cref="Window"/> ago reach <see cref="Limit"/> (then it
    /// starts over, for the level below).
    /// </summary>
    public bool Struggling(DateTimeOffset now, long drops, bool steady)
    {
        if (!steady) { _samples.Clear(); _settledAt = now + Settle; return false; }
        if (now < _settledAt) { _samples.Clear(); return false; }
        // mpv's counter starts again with a new file or a reopened stream.
        if (_samples.Count > 0 && drops < _samples.Last().Drops) _samples.Clear();
        _samples.Enqueue((now, drops));
        while (_samples.Count > 1 && now - _samples.Peek().At > Window) _samples.Dequeue();
        if (drops - _samples.Peek().Drops < Limit) return false;
        Reset(now); return true;
    }
    public void Reset(DateTimeOffset now) { _samples.Clear(); _settledAt = now + Settle; }
}

/// <summary>
/// Whether the frames timed to the screen (« Cinéma », « Maximale »: <c>video-sync=display-resample</c>) keep the film's
/// own pace. On some screens (seen on a 4K 240 Hz one, 2026-12-05) mpv misreads the refresh and the picture runs ahead
/// of the sound: everything faster, the voices out of step, no change of pitch. Two signs over steady playback: the
/// position moving <see cref="Rate"/> faster than the clock over <see cref="Span"/> (slower is a stall, not this), or the picture and the
/// sound <see cref="Apart"/> or more apart (mpv's <c>avsync</c>) at every check for <see cref="ApartFor"/>. Then the player
/// goes back to « Standard », mpv's own timing, which follows the sound. Both are measured in time, whatever the number
/// of checks: until 2026-12-06 the second one counted five checks, made for one a second, while Windows checked ten
/// times a second (half a second apart was enough, and « Standard » was saved for good).
/// </summary>
public sealed class PictureClock
{
    public const double Rate = 0.03, Apart = 0.5;
    /// <summary>How long picture and sound stay apart at every check before it counts: five checks a second apart.</summary>
    public static readonly TimeSpan Span = TimeSpan.FromSeconds(6), ApartFor = TimeSpan.FromSeconds(4);
    private (DateTimeOffset At, double Position)? _start;
    private DateTimeOffset _settledAt = DateTimeOffset.MinValue;
    /// <summary>The first check of the gap going on; null while picture and sound are together.</summary>
    private DateTimeOffset? _apartSince;
    /// <summary>
    /// One look at the player (once a second, <see cref="PictureWatch.Look"/>): <paramref name="position"/> = mpv's <c>time-pos</c>,
    /// <paramref name="avsync"/> = its <c>avsync</c> (null without sound). Steady = playing at speed 1, with data, no seek.
    /// True once the picture has lost the film's pace; then it starts over.
    /// </summary>
    public bool Off(DateTimeOffset now, double position, double? avsync, bool steady)
    {
        if (!steady) { Reset(now); return false; }
        if (now < _settledAt) { _start = null; _apartSince = null; return false; }
        _apartSince = avsync is { } gap && Math.Abs(gap) >= Apart ? _apartSince ?? now : null;
        if (now - _apartSince >= ApartFor) { Reset(now); return true; }
        if (_start is not { } start || position < start.Position) { _start = (now, position); return false; }
        var seconds = (now - start.At).TotalSeconds;
        if (seconds < Span.TotalSeconds) return false;
        var rate = (position - start.Position) / seconds;
        _start = (now, position);
        if (rate - 1 < Rate) return false;
        Reset(now); return true;
    }
    public void Reset(DateTimeOffset now) { _start = null; _apartSince = null; _settledAt = now + PictureWatch.Settle; }
}
