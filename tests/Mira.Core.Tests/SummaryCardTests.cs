using Mira.Core;

/// <summary>A title's whole summary over its picture (« Le carton », 2026-12-25): the size of its text, its places, what fades as it scrolls.</summary>
internal static class SummaryCardTests
{
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }

    public static async Task RunAsync(Func<string, Func<Task>, Task> test)
    {
        // As a font would: half its size a letter.
        static Func<SummaryCard.Size, double> Text(double width, params int[] letters) => size => letters.Sum(x => Math.Ceiling(x * size.Font * .47 / width) * size.Line) + (letters.Length - 1) * size.Paragraph;
        await test("Le résumé entier d’un titre : la plus grande taille qui tient, au milieu, jamais sur la flèche de retour", () =>
        {
            // The windows of the mock-ups: his (1338 × 821), the smallest (960 × 600).
            var film = SummaryCard.Lay(821, 118, Text(760, 480));
            Assert(film.Text.Font == 22 && !film.Scrolls && film.TextHeight == 7 * 36, "A film's, at the largest: " + film);
            Assert(film.Name == Math.Round((821 - 118 - 32 - film.TextHeight) / 2) && film.TextTop == film.Name + 150, "In the middle of the page: " + film);
            var series = SummaryCard.Lay(821, 118, Text(760, 38, 262, 700));
            Assert(series.Text.Font == 20 && !series.Scrolls && series.Name >= SummaryCard.Top && series.TextTop + series.TextHeight <= 821 - SummaryCard.Bottom + .5, "A longer one, a size below: " + series);
            var small = SummaryCard.Lay(600, SummaryCard.LogoHeight(600), Text(SummaryCard.TextWidth(960), 38, 262, 700));
            Assert(small.Text.Font == 16 && !small.Scrolls && small.Name >= 92 && small.TextTop == small.Name + 68 + 22, "The smallest window: " + small);
            Assert(SummaryCard.TextWidth(960) == 680 && SummaryCard.TextWidth(1338) == 760 && SummaryCard.LogoHeight(821) == 118 && SummaryCard.LogoHeight(700) == 93, "Its widths, its logo");
            // A line more or less never makes a gap: from size to size, the text always fits.
            for (var letters = 20; letters < 4000; letters += 20)
                foreach (var (width, height) in new[] { (1338d, 821d), (960d, 600d), (2194d, 1234d) })
                {
                    var name = SummaryCard.LogoHeight(height); var place = SummaryCard.Lay(height, name, Text(SummaryCard.TextWidth(width), letters));
                    Assert(place.Name >= SummaryCard.Top && place.TextTop + place.TextHeight <= height - SummaryCard.Bottom + .5, $"{letters} letters at {width} × {height}: {place}");
                    Assert(!place.Scrolls || place.Text == SummaryCard.Scrolled && place.Name == SummaryCard.Top, $"{letters} letters scroll at {width} × {height}: {place}");
                }
            // Under the Mac's own bar: lower by as much, when there is no room for the middle.
            var bar = SummaryCard.Lay(600, 68, Text(680, 3000), inset: 28);
            Assert(bar.Scrolls && bar.Name == 120 && bar.TextTop + bar.TextHeight == 560, "The Mac's bar: " + bar);
            return Task.CompletedTask;
        });
        await test("Le résumé entier d’un titre : ses paragraphes, et ce qui s’efface quand il défile", () =>
        {
            Assert(SummaryCard.Paragraphs(OverviewText.Plain("One.<br><br>Two,<br>three. \r\n\r\n")).SequenceEqual(["One.", "Two,", "three."]), string.Join('|', SummaryCard.Paragraphs(OverviewText.Plain("One.<br><br>Two,<br>three. \r\n\r\n"))));
            Assert(SummaryCard.Fades(0, 400) == (0, 72) && SummaryCard.Fades(10, 400) == (10, 72) && SummaryCard.Fades(200, 400) == (32, 72) && SummaryCard.Fades(380, 400) == (32, 20) && SummaryCard.Fades(400, 400) == (32, 0), "Whole at its start, whole at its end");
            // The grey levels of the text (#F2F2F2 or so) over a white picture: the even black leaves plenty.
            static double Light(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
            Assert((Light(242 / 255d) + .05) / (Light(1 - SummaryCard.Veil) + .05) > 10, "Read over a white picture");
            return Task.CompletedTask;
        });
    }
}
