namespace Mira.Core;

/// <summary>
/// A title's whole summary, « Le carton » (chosen by ogsas on 2026-12-25, /mnt/project-files/description-fiches/): « Read
/// more », and the page's picture stays under an even black, its logo and its text alone on it, on the page's own left
/// margin. A film, a series and an episode alike, on Windows and the Mac. Sizes and places here, from the size of the page
/// and of the text; drawn by each app.
/// </summary>
public static class SummaryCard
{
    /// <summary>The black over the picture: even, for no band to show on an OLED screen; over a white picture the text keeps 11:1.</summary>
    public const double Veil = .8;
    /// <summary>Nothing over this from the page's top (the back arrow is there), nor under <see cref="Bottom"/> from its end.</summary>
    public const double Top = 92, Bottom = 40;
    /// <summary>The text's greatest width, and what a narrow page keeps on both sides of it.</summary>
    public const double Width = 760, Sides = 280;
    /// <summary>The logo's height, from the smallest window to one of <see cref="Roomy"/>.</summary>
    public const double LogoLeast = 68, LogoMost = 118, Roomy = 800;
    /// <summary>The title's name in place of a logo: its largest size.</summary>
    public const double NameMost = 48;
    /// <summary>A text that scrolls: how far it fades out at its bottom, and at its top once it has left its start.</summary>
    public const double FadeBottom = 72, FadeTop = 32;
    /// <summary>From that text to its bar.</summary>
    public const double BarGap = 16;

    /// <param name="Font">The letters' size.</param>
    /// <param name="Line">A line's height.</param>
    /// <param name="Paragraph">The room between two paragraphs.</param>
    public sealed record Size(double Font, double Line, double Paragraph);
    /// <summary>From the largest. A text too long for the last one takes <see cref="Scrolled"/> and scrolls.</summary>
    public static readonly IReadOnlyList<Size> Sizes = [new(22, 36, 18), new(20, 32, 16), new(18, 29, 14), new(16, 25, 10)];
    public static readonly Size Scrolled = Sizes[2];

    /// <summary>Where the card has its parts, from the page's top; <paramref name="Scrolls"/>: the text alone, its logo stays.</summary>
    public sealed record Place(Size Text, double Name, double TextTop, double TextHeight, bool Scrolls);

    public static double TextWidth(double pageWidth) => Math.Clamp(pageWidth - Sides, 1, Width);
    public static double LogoHeight(double pageHeight) => Math.Round(Math.Clamp(LogoLeast + (pageHeight - 600) * (LogoMost - LogoLeast) / (Roomy - 600), LogoLeast, LogoMost));
    /// <summary>From the logo to the text.</summary>
    public static double Gap(double pageHeight) => pageHeight < FilmFront.ShortHeight ? 22 : 32;

    /// <summary>The largest text that fits whole, in the middle of the page's height; none does: it scrolls.</summary>
    /// <param name="height">The page's.</param>
    /// <param name="name">The height of its logo, or of its name, as drawn.</param>
    /// <param name="tall">How high the text is at a size.</param>
    /// <param name="inset">What the window's own bar takes at the top (the Mac's).</param>
    public static Place Lay(double height, double name, Func<Size, double> tall, double inset = 0)
    {
        double top = Top + inset, head = name + Gap(height), room = height - Bottom - top - head;
        foreach (var size in Sizes)
        {
            var text = tall(size);
            if (text > room + .5) continue;
            var at = Math.Round(Math.Max(top, (height - head - text) / 2));
            return new(size, at, at + head, text, false);
        }
        return new(Scrolled, top, top + head, Math.Max(Scrolled.Line, room), true);
    }

    /// <summary>How deep the text fades at its top and bottom: only where more of it waits, less near its ends.</summary>
    public static (double Top, double Bottom) Fades(double offset, double scrollable) => (Math.Clamp(offset, 0, FadeTop), Math.Clamp(scrollable - offset, 0, FadeBottom));

    /// <summary>The summary's paragraphs: a line of <see cref="OverviewText.Plain"/> each.</summary>
    public static IReadOnlyList<string> Paragraphs(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
