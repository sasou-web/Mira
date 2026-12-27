using System.IO;
using System.Text.Json;
using Mira.Core;

/// <summary>The first screen of a series' page (« Droit aux épisodes », 2026-12-24): its first row of episodes whole, its words, its veils and the shade under its text.</summary>
internal static class SeriesFrontTests
{
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }

    public static async Task RunAsync(Func<string, Func<Task>, Task> test)
    {
        var repository = TestSupport.Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
        await test("Fiche d’une série : la première rangée entière à l’ouverture (tests/fixtures/series-front.json)", () =>
        {
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "series-front.json")));
            foreach (var one in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                double At(string name) => one.GetProperty(name).GetDouble();
                var place = SeriesFront.Lay(At("grid"), At("height"), At("words"));
                var got = new SeriesFront.Place(place.Still, Math.Round(place.Logo), place.Buttons, place.Line, place.Tiles, place.Hero);
                var wanted = new SeriesFront.Place(At("still"), At("logo"), At("buttons"), At("line"), At("tiles"), At("hero"));
                Assert(got == wanted, $"{one.GetProperty("about").GetString()}: {got}, expected {wanted}");
            }
            // The Mac's bar over the page: the text ends as low, its logo gives way.
            var bar = SeriesFront.Lay(1191, 720, 167, inset: 28); var none = SeriesFront.Lay(1191, 720, 167);
            Assert(bar.Buttons == none.Buttons && bar.Logo == Math.Min(none.Logo, bar.Buttons - 92 - 28 - 167), $"The Mac's bar: {bar}");
            // A tagline goes where the row would no longer be whole.
            Assert(SeriesFront.Fits(1191, 851, 207) && !SeriesFront.Fits(804, 600, 207), "The tagline shows in his window, not in the smallest");
            return Task.CompletedTask;
        });
        await test("Fiche d’une série : le nom à la place du logo, le résumé coupé entre deux mots", () =>
        {
            // 30 of width a letter at 68, as a font would; the room of a logo.
            static (int, double) Name(string name, double size) { var lines = (int)Math.Ceiling(name.Length * .5 * size / 900); return (lines, lines * SeriesFront.NameLine(size)); }
            double Size(string name, double room) => SeriesFront.NameSize(room, size => Name(name, size));
            Assert(Size("The Last Mage", 140) == 68 && Size("The Last Mage", 72) == 68, "One line at its largest, in the smallest window too");
            Assert(Size("The Apothecary Diaries, season by season", 140) == 68 && Size("The Apothecary Diaries, season by season", 72) == 44, "Two lines where they fit, else smaller on one: " + Size("The Apothecary Diaries, season by season", 72));
            Assert(SeriesFront.NameSize(140, size => Name("The Last Mage", size), 48) == 48, "Never larger than asked");
            // A film's column at 1280 px is narrow: 80 letters hold on two lines at 32 (Dell, 2026-12-27).
            Assert(SeriesFront.NameSize(145, size => (size > 33 ? 3 : 2, 2 * SeriesFront.NameLine(size)), 68, SeriesFront.FilmLeast) == 32, "A film's name goes smaller than a series'");
            Assert(Size(new string('x', 400), 140) == 34, "Too long: the least size, cut");
            const string text = "A maid of the palace solves, by herself, what nobody dares to ask. Then the court notices.";
            Assert(SeriesFront.Cut(text, x => x.Length <= 27) == "A maid of the palace solves", "Without the comma it would end on: " + SeriesFront.Cut(text, x => x.Length <= 27));
            Assert(SeriesFront.Cut(text, x => x.Length <= 30) == "A maid of the palace solves" && SeriesFront.Cut(text, x => x.Length <= 31) == "A maid of the palace solves, by", "Between two words");
            Assert(SeriesFront.Cut(text, _ => false) == "A" && SeriesFront.Cut("Word", _ => false) == "Word", "Something is always left");
            // Japanese and Chinese put no space between words: cut between two characters, never the whole text (2026-12-24).
            const string japanese = "魔王を倒した勇者一行のその後を描く物語。　千年以上生きる魔法使いは、仲間との短い旅を思い返しながら、人の心を知るための旅に出る。";
            Assert(SeriesFront.Cut(japanese, x => x.Length <= 30) == japanese[..30] && SeriesFront.Cut(japanese, x => x.Length <= 20) == "魔王を倒した勇者一行のその後を描く物語" && SeriesFront.Cut(japanese, x => x.Length <= 36) == japanese[..36],
                "Japanese: " + SeriesFront.Cut(japanese, x => x.Length <= 30) + " / " + SeriesFront.Cut(japanese, x => x.Length <= 20) + " / " + SeriesFront.Cut(japanese, x => x.Length <= 36));
            Assert(SeriesFront.Cut("e\u0301e\u0301e\u0301e\u0301e\u0301e\u0301", x => x.Length <= 5) == "e\u0301e\u0301" && SeriesFront.Cut("𠮷野家𠮷野家", x => x.Length <= 5) == "𠮷野家", "Never inside a character");
            Assert(SeriesFront.Cut("Frieren 葬送のフリーレン follows a mage", x => x.Length <= 14) == "Frieren 葬送のフリー", "Both kinds: " + SeriesFront.Cut("Frieren 葬送のフリーレン follows a mage", x => x.Length <= 14));
            return Task.CompletedTask;
        });
        await test("Fiche d’une série : ses infos sans ses fichiers, « tes fichiers », la bulle de Lecture", () =>
        {
            var was = Lang.Code;
            try
            {
                var series = new MediaItem { Id = "s", Name = "The Last Mage", Type = "Series", ProductionYear = 2023, Status = "Ended", EndDate = new DateTimeOffset(2024, 3, 22, 0, 0, 0, TimeSpan.Zero), CommunityRating = 8.8f, OfficialRating = "FR-12", ChildCount = 2 };
                var episode = new MediaItem { Id = "e", Name = "The Hero’s Party", Type = "Episode", ParentIndexNumber = 3, IndexNumber = 8, RunTimeTicks = TimeSpan.FromMinutes(24).Ticks, UserData = new() { PlaybackPositionTicks = TimeSpan.FromMinutes(10).Ticks } };
                var now = new DateTime(2026, 12, 24, 22, 22, 0);
                Lang.Use(Lang.English);
                Assert(SeriesFront.Facts(series) == "2023 – 2024  ·  Ended  ·  ★ 8.8  ·  FR-12", SeriesFront.Facts(series));
                Assert(SeriesFront.Copy(series, "1080p", "40 GB") == "2 seasons  ·  1080p  ·  40 GB" && SeriesFront.Copy(series, null, null) == "2 seasons" && SeriesFront.Copy(new MediaItem { Id = "n", Name = "?" }, null, null) is null, "Your copy");
                // One season and its specials: Jellyfin counts them as a season, their pills don't.
                MediaItem Of(int? season) => new() { Id = "x" + season, Name = "", Type = "Episode", ParentIndexNumber = season };
                Assert(SeriesFront.Copy(series, null, null, [Of(1), Of(1), Of(0)]) == "1 season" && SeriesFront.Copy(series, null, null, [Of(null), Of(2), Of(0)]) == "2 seasons", "Specials are no season: " + SeriesFront.Copy(series, null, null, [Of(1), Of(1), Of(0)]));
                Assert(SeriesFront.Copy(series, null, "40 GB", [Of(0)]) == "40 GB" && SeriesFront.Copy(series, null, null, []) == "2 seasons", "Only specials: no season said; not read yet: Jellyfin's own count");
                Assert(SeriesFront.PlayTip(episode, now, false) == "The Hero’s Party · " + MediaQuality.EndsAt(episode, now, false) && SeriesFront.PlayTip(episode, now, true) != SeriesFront.PlayTip(episode, now, false) && SeriesFront.PlayTip(null, now, false) is null, "The bubble: " + SeriesFront.PlayTip(episode, now, false));
                Lang.Use(Lang.French);
                Assert(SeriesFront.Facts(series) == "2023 – 2024  ·  Terminée  ·  ★ 8,8  ·  FR-12", SeriesFront.Facts(series));
                Assert(SeriesFront.PlayTip(episode, now, true) == "The Hero’s Party · Fin à 22 h 36", SeriesFront.PlayTip(episode, now, true) ?? "");
            }
            finally { Lang.Use(was); }
            return Task.CompletedTask;
        });
        await test("Fiche d’une série : voiles en pente douce, l’ombre juste assez forte pour lire sur une image blanche", () =>
        {
            foreach (var veil in new Func<double, double>[] { x => SeriesFront.LeftVeil(x, 1347), x => SeriesFront.LeftVeil(x, 960), SeriesFront.VerticalVeil, SeriesFront.ShadeVeil })
                Assert(FilmFront.Stops(veil).Zip(FilmFront.Stops(veil).Skip(1)).All(x => Math.Abs(x.First.Alpha - x.Second.Alpha) <= .035), "A step too large");
            Assert(Math.Abs(SeriesFront.LeftVeil(0, 1347) - .88) < 1e-9 && SeriesFront.LeftVeil(.67, 1347) == 0 && SeriesFront.LeftVeil(.67, 960) > 0 && SeriesFront.VerticalVeil(1) == 1, "Where the veils end");
            static byte[] Plain(byte grey) { var pixels = new byte[64 * 36 * 4]; for (var i = 0; i < pixels.Length; i += 4) { pixels[i] = pixels[i + 1] = pixels[i + 2] = grey; pixels[i + 3] = 255; } return pixels; }
            double Strength(byte[] pixels, double pageWidth, double grid, double pageHeight, bool middle = false)
            {
                var place = SeriesFront.Lay(grid, pageHeight, 167);
                return SeriesFront.Strength(pixels, 64, 36, pageWidth, place.Hero, 112, place.Buttons - 151, place.Buttons - 68, place.Buttons, middle);
            }
            Assert(Strength(Plain(0), 1347, 1191, 851) == SeriesFront.ShadeLeast, "A dark picture: the least of it");
            var (small, his) = (Strength(Plain(255), 960, 804, 600), Strength(Plain(255), 1347, 1191, 851));
            Assert(small > his && his >= SeriesFront.ShadeLeast && small < 1, $"White: {small} at 960 × 600, {his} at 1347 × 851");
            // The contrast it gives, worked out here: white under the veils and that shade, against #C7C7C7.
            static double Light(double c) { c = Math.Clamp(c, 0, 1); return c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); }
            foreach (var (pageWidth, grid, pageHeight, strength) in new[] { (960d, 804d, 600d, small), (1347d, 1191d, 851d, his) })
            {
                var place = SeriesFront.Lay(grid, pageHeight, 167); var lights = new List<double>();
                for (var y = place.Buttons - 151; y < place.Buttons - 68; y += 3) for (var x = 112d; x < 672; x += 4)
                {
                    double dx = (x - 462) / 560, dy = (y - place.Buttons + 96) / 250;
                    lights.Add(Light((1 - SeriesFront.LeftVeil(x / pageWidth, pageWidth)) * (1 - SeriesFront.VerticalVeil(y / place.Hero)) * (1 - strength * SeriesFront.ShadeVeil(Math.Sqrt(dx * dx + dy * dy)))));
                }
                lights.Sort(); var contrast = (Light(0xC7 / 255d) + .05) / (lights[(int)(.99 * (lights.Count - 1))] + .05);
                Assert(contrast >= 4.5, $"{pageWidth} × {pageHeight}: {contrast:0.0}:1 on white");
            }
            // The picture held by its top left corner (Windows) or its middle (the Mac): the light at its top counts only on Windows.
            var top = Plain(0); for (var i = 0; i < 64 * 12 * 4; i += 4) top[i] = top[i + 1] = top[i + 2] = 255;
            Assert(Strength(top, 2194, 2038, 1234) >= Strength(top, 2194, 2038, 1234, middle: true), "Where the picture is held");
            // One picture for the veils: the grain gone where it is black.
            var veils = SeriesFront.Veils(1000, 600, 1000);
            Assert(veils.Length == 1000 * 600 * 4 && Enumerable.Range(0, 1000).All(x => veils[(595 * 1000 + x) * 4] == 0) && Enumerable.Range(0, 1000).Any(x => veils[(200 * 1000 + x) * 4] > 0), "The grain, none at the bottom");
            return Task.CompletedTask;
        });
    }
}
