namespace Mira.Core;

/// <summary>
/// A playback opening on Windows and the Mac (decision of 2026-12-23, mock-up « The lights go down »,
/// /mnt/project-files/fluidite-agrement): the words and buttons leave, the title's picture stays, fills the window and goes
/// down as a cinema's lights do; its name is written while the video is waited for, and a small light runs under it when the
/// wait is long. The first picture of the video then rises from black (<see cref="Out"/>, <see cref="Rise"/>).
/// Times in milliseconds of the movement's own clock (<see cref="Advance"/>).
/// </summary>
/// <remarks>From bottom to top: black (<see cref="Black"/>), the picture (<see cref="Light"/>), the page left, its veils (<see cref="Veils"/>) and words (<see cref="Words"/>), then the name and its line.</remarks>
public sealed class HouseLights
{
    /// <summary>What the person was looking at: the title's own page, another page, or the player (the next episode), black by then.</summary>
    public enum From { Page, Library, Player }

    /// <summary>How bright the picture stays while the video is waited for.</summary>
    public const double Dimmed = .42;
    /// <summary>The page left no longer shows then: the player may take its place under the picture.</summary>
    public const int Left = 180;
    /// <summary>The picture fills the window, its lights down.</summary>
    public const int Down = 420;
    /// <summary>The player before goes to black, and so does the picture once the video is there, which rises from it.</summary>
    public const int Out = 150, Rise = 320;
    /// <summary>The name comes then; later when the last video took less than <see cref="Quick"/> to come, so that it never flashes by.</summary>
    public const int Name = 120, Quick = 500;
    /// <summary>The running light: only for a wait that lasts. Its track and itself, in units.</summary>
    public const int Wait = 700, Track = 140, Runner = 44;
    /// <summary>Given up: the page back as it was.</summary>
    public const int Return = 240;

    private readonly From _from;
    private readonly bool _quick;
    private FrameClock _clock;
    private double? _picture, _turned;

    /// <param name="picture">Its picture is there already.</param>
    /// <param name="quick">The last video of this session came in less than <see cref="Quick"/>.</param>
    public HouseLights(From from, bool picture, bool quick) { _from = from; _quick = quick; if (picture) _picture = 0; }

    /// <summary>
    /// Whether <paramref name="page"/>'s own page shows the picture of what plays: the title itself, an episode of the series,
    /// or what only a page starts (a trailer, an extra). A similar title started from its card there is another film.
    /// </summary>
    public static bool Owns(MediaItem page, MediaItem title) => title.Id == page.Id || title.SeriesId is { Length: > 0 } series && (series == page.Id || series == page.SeriesId) || title.Type is not ("Movie" or "Series" or "Episode" or "Video");

    public From Start => _from;
    public double Elapsed => _clock.At;
    /// <summary>The next frame, <paramref name="gap"/> ms after the last (<see cref="FrameClock"/>).</summary>
    public void Advance(double gap) => _clock.Advance(gap);
    /// <summary>The picture has come (from Jellyfin or the disk): it rises from black now.</summary>
    public void PictureCame() => _picture ??= _clock.At;
    /// <summary>Given up before the player came: each layer goes back from what it shows.</summary>
    public void Back() { if (Closing) return; _turned = _clock.At; _clock.Restart(); }

    public bool Closing => _turned is not null;
    /// <summary>Given up, and the page is back as it was.</summary>
    public bool Done => Closing && _clock.At >= Return;
    /// <summary>Nothing of the page left shows any more.</summary>
    public bool Alone => !Closing && (_from == From.Player || _clock.At >= Left);

    /// <summary>The picture's place: 0 where the page shows it, 1 the whole window.</summary>
    public double Grown => Value(at => _from == From.Page ? Glide(FrameClock.Part(at, 0, Down)) : 1, _from == From.Page ? 0 : 1);
    /// <summary>The picture's own size when no page showed it: a little larger, then at rest.</summary>
    public double Zoom => _from == From.Page || _picture is not { } since ? 1 : Value(at => 1.03 - .03 * PageCrossing.EaseOut(FrameClock.Part(at, since, 900)), 1);
    /// <summary>
    /// How bright the picture is, over black. From its page, most of it at once: the veils on it leave meanwhile
    /// (<see cref="Veils"/>), and with a slow start the whole grew lighter before it went down (Dell, 2026-12-24).
    /// </summary>
    public double Light => Value(LightAt, _from == From.Page ? 1 : 0);
    private double LightAt(double at) => _from == From.Page ? 1 - (1 - Dimmed) * PageCrossing.EaseOut(FrameClock.Part(at, 0, Down))
        // After the page left has gone to black: never the two at once.
        : _picture is { } since ? Dimmed * FrameClock.Soft(FrameClock.Part(at, Math.Max(since, _from == From.Library ? Left : 0), 260)) : 0;
    /// <summary>The black over the page left; under the picture of the title's own page, at once.</summary>
    public double Black => _from == From.Library ? Value(at => FrameClock.Soft(FrameClock.Part(at, 0, Left)), 0) : 1;
    /// <summary>The page's words and buttons.</summary>
    public double Words => Value(at => 1 - FrameClock.Soft(FrameClock.Part(at, 0, 140)), 1);
    /// <summary>The veils that carried them.</summary>
    public double Veils => Value(at => 1 - FrameClock.Part(at, 0, Left), 1);
    /// <summary>The window's frame: the rail, the arrow, the window's buttons.</summary>
    public double Frame => Value(at => 1 - FrameClock.Part(at, 0, 120), 1);

    private double NameAt => _quick ? Quick : Name;
    /// <summary>The title's name.</summary>
    public double Told => Value(at => FrameClock.Soft(FrameClock.Part(at, NameAt, 260)), 0);
    /// <summary>How far below its place it is.</summary>
    public double Lowered => 10 * (1 - PageCrossing.EaseOut(FrameClock.Part(_turned ?? _clock.At, NameAt, 300)));
    /// <summary>The line under it, and where its light is along it.</summary>
    public double Line => Value(at => FrameClock.Part(at, Math.Max(Wait, NameAt + 260), 200), 0);
    public double Runs => _clock.At * .15 % (Track + Runner) - Runner;

    /// <summary>A layer's value now; given up, from what it showed back to <paramref name="rest"/>.</summary>
    private double Value(Func<double, double> at, double rest) => _turned is { } from ? at(from) + (rest - at(from)) * Glide(FrameClock.Part(_clock.At, 0, Return)) : at(_clock.At);
    /// <summary>A soft start and a soft end.</summary>
    private static double Glide(double p) => p < .5 ? 4 * p * p * p : 1 - Math.Pow(2 - 2 * p, 3) / 2;
}
