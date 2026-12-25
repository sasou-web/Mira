namespace Mira.Core;

/// <summary>
/// A title's page opened on Windows and the Mac (decision of 2026-12-25, « a simple animation »): the page is there at
/// once, only its words come, one line after the other. « Back »: gone at once. Times in milliseconds of the movement's
/// own clock (<see cref="Advance"/>).
/// </summary>
/// <remarks>It replaced « The poster opens » (2026-12-23), the page's picture growing out of the card, refused on a 4K 240 Hz screen as « The grid moves apart » after it.</remarks>
public sealed class TitleOpening
{
    /// <summary>A line every <see cref="Step"/>, each in <see cref="Word"/>; past <see cref="Lines"/>, as the last.</summary>
    public const int Step = 30, Word = 240, Lines = 8;
    /// <summary>How much lower a line starts.</summary>
    public const double Rise = 10;
    /// <summary>Everything in place.</summary>
    public const int Opened = Lines * Step + Word;

    private FrameClock _clock;

    public bool Done => _clock.At >= Opened;
    /// <summary>The next frame, <paramref name="gap"/> ms after the last (<see cref="FrameClock"/>).</summary>
    public void Advance(double gap) => _clock.Advance(gap);
    /// <summary>« Back »'s arrow.</summary>
    public double Arrow => Line(0);
    /// <summary>How visible the page's line of this rank (from 0) is.</summary>
    public double Line(int rank) => FrameClock.Soft(FrameClock.Part(_clock.At, Step * Math.Clamp(rank, 0, Lines), Word));
    /// <summary>How far below its place it is.</summary>
    public double Lowered(int rank) => Rise * (1 - Line(rank));
}
