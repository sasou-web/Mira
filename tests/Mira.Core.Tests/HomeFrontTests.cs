using Mira.Core;

/// <summary>Home's first screen (« The picture down to the bottom », 2026-12-24): « Continue watching » whole on the banner's picture, the line of facts, the veils and the shade under them.</summary>
internal static class HomeFrontTests
{
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    /// <summary>The row as Windows draws it: its title's line (40), 16, a picture, two lines of text (59).</summary>
    private static double Row(double width) => 40 + 16 + HomeFront.Cards(width - HomeFront.Sides).Width * 9 / 16 + 59;
    private static HomeFront.Place Lay(double width, double height, bool row = true) => HomeFront.Lay(width, height, row ? Row(width) : 0, 490, 800);

    public static async Task RunAsync(Func<string, Func<Task>, Task> test)
    {
        await test("Accueil : « Continuer à regarder » entière sur l’image, un nombre entier de cartes", () =>
        {
            foreach (var (width, columns) in new[] { (960d, 3), (1097d, 3), (1347d, 4), (1480d, 4), (1920d, 5), (2194d, 6), (3840d, 11) })
            {
                var (count, card) = HomeFront.Cards(width - HomeFront.Sides); var row = count * card + (count - 1) * HomeFront.Gap;
                Assert(count == columns && row <= width - HomeFront.Sides && row > width - HomeFront.Sides - count, $"{width}: {count} cards of {card}, {row}");
            }
            foreach (var (width, height) in new[] { (960d, 600d), (1347d, 851d), (1480d, 930d), (1920d, 1080d), (2194d, 1234d) })
            {
                var place = Lay(width, height);
                Assert(place.Row && place.Height == height && Math.Abs(place.RowTop + Row(width) - (height - HomeFront.RowFoot)) < 1, $"{width} × {height}: the row ends 18 over the window's edge: {place}");
                Assert(place.Foot == height - place.RowTop + HomeFront.OverRow && place.FactsTop - HomeFront.UnderName - place.Logo >= HomeFront.Top, $"{width} × {height}: the buttons 30 over the row, the logo under the window's buttons: {place}");
                Assert(place.Logo == (width < HomeFront.Narrow ? HomeFront.LogoNarrow : HomeFront.LogoMost), $"{width} × {height}: the logo at its size: {place.Logo}");
            }
            return Task.CompletedTask;
        });
        await test("Accueil : sans la rangée, ou dans une fenêtre trop basse, le bandeau garde sa hauteur", () =>
        {
            var other = Lay(1347, 851, row: false);
            Assert(!other.Row && Math.Abs(other.Height - 595.7) < .01 && other.Foot == HomeFront.PlainFoot && other.Logo == HomeFront.LogoMost, "Another row first: " + other);
            Assert(Lay(1347, 3000, row: false).Height == 800 && Lay(1347, 500, row: false).Height == 490, "Between its two heights");
            // The logo gives way first, down to 60; then the row leaves the picture.
            var row = Row(1347); double least = HomeFront.Top + 111 + HomeFront.OverRow + HomeFront.RowFoot + row + HomeFront.LogoLeast + 1;
            var low = Lay(1347, least); var lower = Lay(1347, least - 2);
            Assert(low.Row && low.Logo is >= 60 and < 62 && !lower.Row && lower.Height < least, $"Low windows: {low}, {lower}");
            Assert(Math.Abs(HomeFront.StillAfter(851, 490, 800) - 387.2) < .1, "The banner holds still as far down as before");
            return Task.CompletedTask;
        });
        await test("Accueil : une ligne d’infos, un genre de moins plutôt qu’une ligne coupée", () =>
        {
            var was = Lang.Code;
            try
            {
                Lang.Use(Lang.English);
                static string Line(IReadOnlyList<string> facts) => string.Join(" · ", facts);
                var film = new MediaItem { Id = "f", Name = "Howl", Type = "Movie", ProductionYear = 2004, RunTimeTicks = TimeSpan.FromMinutes(119).Ticks, Genres = ["Fantasy", "Animation", "Adventure", "Family"], CommunityRating = 8.4f };
                var show = new MediaItem { Id = "s", Name = "Severance", Type = "Series", ProductionYear = 2022, ChildCount = 2, Genres = ["Drama", "Mystery"], CommunityRating = 8.4f };
                var episode = new MediaItem { Id = "e", Name = "In Perpetuity", Type = "Episode", SeriesId = "s", ProductionYear = 2022, ParentIndexNumber = 1, IndexNumber = 3, RunTimeTicks = TimeSpan.FromMinutes(55).Ticks, CommunityRating = 7.9f };
                Assert(Line(HomeFront.Facts(film)) == $"2004 · {film.DurationLabel} · Fantasy, Animation, Adventure · ★ 8.4", Line(HomeFront.Facts(film)));
                Assert(Line(HomeFront.Facts(show)) == "2022 · 2 seasons · Drama, Mystery · ★ 8.4", Line(HomeFront.Facts(show)));
                Assert(Line(HomeFront.Facts(show, show with { ChildCount = 1 })) == "2022 · 1 season · Drama, Mystery · ★ 8.4", "Its seasons counted without the specials: " + Line(HomeFront.Facts(show, show with { ChildCount = 1 })));
                Assert(Line(HomeFront.Facts(episode, show)) == $"S01 · E03 · {episode.DurationLabel} · Drama, Mystery", "No rating: " + Line(HomeFront.Facts(episode, show)));
                Assert(HomeFront.Facts(new MediaItem { Id = "n", Name = "?", Type = "Movie" }).Count == 0, "Nothing known, nothing said");
                Assert(Line(HomeFront.Facts(episode with { IndexNumber = null }, show)) == $"{episode.DurationLabel} · Drama, Mystery", "No number, none made up: " + Line(HomeFront.Facts(episode with { IndexNumber = null }, show)));
                Assert(Line(HomeFront.Facts(film, null, x => Line(x).Length <= 48)) == $"2004 · {film.DurationLabel} · Fantasy, Animation · ★ 8.4", "A genre less: " + Line(HomeFront.Facts(film, null, x => Line(x).Length <= 48)));
                Assert(Line(HomeFront.Facts(film, null, _ => false)) == $"2004 · {film.DurationLabel} · ★ 8.4", "No genre at all, the rest whole");
                Lang.Use(Lang.French);
                Assert(Line(HomeFront.Facts(show)) == "2022 · 2 saisons · Drama, Mystery · ★ 8,4", Line(HomeFront.Facts(show)));
            }
            finally { Lang.Use(was); }
            return Task.CompletedTask;
        });
        await test("Accueil : voiles en pente douce, noirs avant la fin de l’image, l’ombre juste assez forte sur une image blanche", () =>
        {
            foreach (var (width, height, row) in new[] { (960d, 600d, true), (1347d, 851d, true), (2194d, 1234d, true), (1347d, 851d, false) })
            {
                var place = Lay(width, height, row);
                foreach (var veil in new Func<double, double>[] { x => HomeFront.LeftVeil(x, width), y => HomeFront.VerticalVeil(y * place.Height, place.Height, place.RowTop) })
                    Assert(FilmFront.Stops(veil).Zip(FilmFront.Stops(veil).Skip(1)).All(x => Math.Abs(x.First.Alpha - x.Second.Alpha) <= .045), $"{width}: a step too large");
                Assert(HomeFront.VerticalVeil(place.Height - 5, place.Height, place.RowTop) == 1, $"{width}: black before the picture's end");
                static byte[] Plain(byte grey) { var pixels = new byte[64 * 36 * 4]; for (var i = 0; i < pixels.Length; i += 4) { pixels[i] = pixels[i + 1] = pixels[i + 2] = grey; pixels[i + 3] = 255; } return pixels; }
                Assert(HomeFront.Strength(Plain(0), 64, 36, width, place, 110) == 0, $"{width}: a dark picture needs none");
                var strength = HomeFront.Strength(Plain(255), 64, 36, width, place, 110);
                // The end of the line of facts, on white, in Mira's lightest text but one (#C7C7C7).
                double x = 110 + HomeFront.FactsWidth, y = place.FactsTop + 1;
                double dx = (x - 110 - HomeFront.ShadeRight) / HomeFront.ShadeAcross, dy = (y - place.FactsTop - HomeFront.FactsLine / 2) / HomeFront.ShadeDown;
                var left = (1 - HomeFront.LeftVeil(x / width, width)) * (1 - HomeFront.VerticalVeil(y, place.Height, place.RowTop)) * (1 - strength * HomeFront.ShadeVeil(Math.Sqrt(dx * dx + dy * dy)));
                static double Linear(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
                var contrast = (Linear(0xC7 / 255d) + .05) / (Linear(left) + .05);
                Assert(strength < 1 && (strength > 0 || width > 2000 || !row) && contrast >= 4.5, $"{width} × {height}: {contrast:0.00}:1 at {strength:0.00}");
            }
            return Task.CompletedTask;
        });
    }
}
