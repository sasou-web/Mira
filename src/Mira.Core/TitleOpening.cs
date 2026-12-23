namespace Mira.Core;

/// <summary>
/// A title's page opened from its card and closed back into it on Windows and the Mac (decision of 2026-12-23, mock-up
/// « The poster opens », /mnt/project-files/fluidite-agrement): one rectangle goes from the card's poster to the page's
/// picture. Inside it the poster loses its focus, its colours become the picture's, then the picture comes into focus:
/// only soft pictures (<see cref="SoftPicture"/>) cross each other, never two sharp ones. The library goes to black
/// around it, and the page's words follow once the picture is nearly in place. <see cref="Back"/> at any time: each
/// layer goes on from what it shows.
/// Times in milliseconds of the movement's own clock (<see cref="Advance"/>).
/// </summary>
/// <remarks>From bottom to top: the sharp picture, its soft one (1 - <see cref="Sharp"/>), the page's veils, the card's face (<see cref="Face"/>), its soft poster (<see cref="Haze"/>).</remarks>
public sealed class TitleOpening
{
    /// <summary>The rectangle opens, and closes after <see cref="CloseWait"/>.</summary>
    public const int Open = 480, Close = 400, CloseWait = 20;
    /// <summary>The words: the first one then, one every <see cref="Step"/>, each in <see cref="Word"/>, from <see cref="Rise"/> lower; past <see cref="Lines"/>, as the last.</summary>
    public const int Words = 290, Step = 30, Word = 240, Lines = 8;
    public const double Rise = 12;
    /// <summary>Everything in place, then everything put back.</summary>
    public const int Opened = Words + Lines * Step + Word, Closed = CloseWait + Close;
    /// <summary>The words and « Back » leave.</summary>
    private const int Leave = 90;

    private readonly bool _card;
    private double _at;
    /// <summary>The opening's time where « Back » took it (infinite: the page was at rest); null while it opens.</summary>
    private double? _turned;

    private TitleOpening(bool card, double? turned = null) { _card = card; _turned = turned; }
    /// <summary>From a card.</summary>
    public static TitleOpening FromCard() => new(true);
    /// <summary>From elsewhere (a search, a link, a notification), or a title without a picture: the page is there at once, its words one after the other.</summary>
    public static TitleOpening AtOnce() => new(false);
    /// <summary>A page at rest going back into its card.</summary>
    public static TitleOpening ToCard() => new(true, double.PositiveInfinity);

    /// <summary>It opens from or goes back to a card.</summary>
    public bool Card => _card;
    public bool Closing => _turned is not null;
    public bool Done => Closing ? _at >= Closed : _at >= (_card ? Opened : Opened - Words);
    /// <summary>The picture is in place: what is heavy to lay out may come under it.</summary>
    public bool Landed => !Closing && (!_card || _at >= Open);

    /// <summary>
    /// The next frame, <paramref name="gap"/> ms after the last: at most <see cref="PageCrossing.Step"/> for the first few,
    /// so that a long first frame never eats the movement; then at most <see cref="Late"/>, so that a slow PC skips a little
    /// instead of taking two seconds.
    /// </summary>
    public void Advance(double gap) => _at += Math.Clamp(gap, 0, _frames++ < First ? PageCrossing.Step : Late);
    private const int First = 3, Late = 60;
    private int _frames;
    /// <summary>« Back », Esc: from what each layer shows now.</summary>
    public void Back() { if (Closing) return; _turned = _at; _at = 0; _frames = 0; }

    /// <summary>The rectangle: 0 the card's poster, 1 the page's picture.</summary>
    public double Grown => _turned is { } from ? GrownAt(from) * (1 - Spline(.3, 0, .15, 1, (_at - CloseWait) / Close)) : GrownAt(_at);
    /// <summary>The card's own face, sharp and whole, hides all that is under it.</summary>
    public bool Face => _card && (_turned is { } from ? from < 85 || _at >= 235 : _at < 85);
    /// <summary>The soft poster over all the rest.</summary>
    public double Haze
    {
        get
        {
            if (!_card) return 0;
            if (_turned is not { } from) return HazeAt(_at);
            // Turned back before its face was gone: it only comes back into focus.
            return from < 85 ? HazeAt(from) * (1 - Smooth(0, 120, _at)) : Math.Max(HazeAt(from), Smooth(170, 235, _at)) * (1 - Smooth(235, 330, _at));
        }
    }
    /// <summary>The sharp picture over its soft one.</summary>
    public double Sharp => _turned is { } from ? SharpAt(from) * (1 - Smooth(70, 180, _at)) : SharpAt(_at);
    /// <summary>The black between the library and the picture.</summary>
    public double Dark => _turned is { } from ? DarkAt(from) * (1 - Smooth(0, 1, (_at - 120 * GrownAt(from)) / 260)) : DarkAt(_at);
    /// <summary>« Back »'s arrow.</summary>
    public double Arrow => _turned is { } from ? ArrowAt(from) * (1 - Part(_at, 0, Leave)) : ArrowAt(_at);
    /// <summary>How visible the page's line of this rank (from 0) is.</summary>
    public double Line(int rank) => _turned is { } from ? LineAt(rank, from) * (1 - Part(_at, 0, Leave)) : LineAt(rank, _at);
    /// <summary>How far below its place it is; leaving, it stays where it was.</summary>
    public double Lowered(int rank) => Rise * (1 - PageCrossing.EaseOut(Part(_turned ?? _at, WordAt(rank), Word)));

    private double GrownAt(double at) => _card ? Spline(.3, 0, .1, 1, at / Open) : 1;
    private double SharpAt(double at) => _card ? Smooth(125, 240, at) : 1;
    private static double HazeAt(double at) => Smooth(15, 85, at) * (1 - Smooth(85, 145, at));
    private double DarkAt(double at) => _card ? Soft(Part(at, 0, 220)) : 1;
    private double ArrowAt(double at) => Part(at, _card ? 300 : 0, 160);
    private double LineAt(int rank, double at) => Soft(Part(at, WordAt(rank), Word));
    private double WordAt(int rank) => (_card ? Words : 0) + Math.Clamp(rank, 0, Lines) * Step;

    private static double Part(double at, double start, double ms) => double.IsPositiveInfinity(at) ? 1 : Math.Clamp((at - start) / ms, 0, 1);
    private static double Soft(double p) => 1 - (1 - p) * (1 - p);
    private static double Smooth(double from, double to, double at) { var p = Part(at, from, to - from); return p * p * (3 - 2 * p); }
    /// <summary>A curve between 0 and 1 by its two handles, as WPF's KeySpline and Avalonia's SplineEasing.</summary>
    public static double Spline(double x1, double y1, double x2, double y2, double p)
    {
        if (p >= 1) return 1;
        if (p <= 0) return 0;
        static double At(double a, double b, double s) => 3 * a * s * (1 - s) * (1 - s) + 3 * b * s * s * (1 - s) + s * s * s;
        double low = 0, high = 1;
        for (var turn = 0; turn < 24; turn++) { var middle = (low + high) / 2; if (At(x1, x2, middle) < p) low = middle; else high = middle; }
        return At(y1, y2, (low + high) / 2);
    }

    /// <summary>A card may take its page back only when most of its poster shows in the window.</summary>
    public static bool Shows((double X, double Y, double Width, double Height) card, double width, double height)
    {
        var across = Math.Min(card.X + card.Width, width) - Math.Max(card.X, 0); var down = Math.Min(card.Y + card.Height, height) - Math.Max(card.Y, 0);
        return card.Width > 0 && card.Height > 0 && across > 0 && down > 0 && across * down >= .6 * card.Width * card.Height;
    }
}
