using System.IO;
using System.Text.Json;
using Mira.Core;

/// <summary>The first screen of a film's page (« La une allégée », 2026-12-10): its line in capitals, its facts, « Your copy », its veils and the shade under its right column.</summary>
internal static class FilmFrontTests
{
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }

    public static async Task RunAsync(Func<string, Func<Task>, Task> test)
    {
        var repository = TestSupport.Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "film-front.json")));
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        await test("Fiche d’un film : le surtitre dit son réalisateur et son année (tests/fixtures/film-front.json)", () =>
        {
            var was = Lang.Code;
            try
            {
                foreach (var kicker in fixture.RootElement.GetProperty("kickers").EnumerateArray())
                {
                    var directors = kicker.GetProperty("directors").EnumerateArray().Select(x => x.GetString() ?? "").ToList();
                    int? year = kicker.GetProperty("year").ValueKind == JsonValueKind.Null ? null : kicker.GetProperty("year").GetInt32();
                    foreach (var (code, key) in new[] { (Lang.English, "en"), (Lang.French, "fr") })
                    {
                        Lang.Use(code);
                        var wanted = kicker.GetProperty(key).GetString(); var got = FilmFront.Kicker(directors, year);
                        Assert(got == wanted, $"{key} {string.Join("|", directors)} {year}: « {got} », expected « {wanted} »");
                    }
                }
            }
            finally { Lang.Use(was); }
            return Task.CompletedTask;
        });
        await test("Fiche d’un film : « Your copy » dit le fichier et les langues de ses pistes, chacune une fois, dans leur ordre", () =>
        {
            var was = Lang.Code; Lang.Use(Lang.English);
            try
            {
                foreach (var copy in fixture.RootElement.GetProperty("copies").EnumerateArray())
                {
                    var streams = copy.GetProperty("streams");
                    var source = streams.ValueKind == JsonValueKind.Null ? null : new MediaSource { Id = "a", MediaStreams = streams.Deserialize<List<MediaStream>>(options)! };
                    var got = FilmFront.Copy(source);
                    string[] Wanted(string name) => copy.GetProperty(name).EnumerateArray().Select(x => x.GetString()!).ToArray();
                    var about = copy.GetProperty("about").GetString();
                    Assert(got.Labels.SequenceEqual(Wanted("labels")), $"{about}: labels {string.Join(", ", got.Labels)}");
                    Assert(got.Audio.SequenceEqual(Wanted("audio")), $"{about}: audio {string.Join(", ", got.Audio)}");
                    Assert(got.Subtitles.SequenceEqual(Wanted("subtitles")), $"{about}: subtitles {string.Join(", ", got.Subtitles)}");
                    Assert(got.Empty == (source is null), about + ": empty");
                }
            }
            finally { Lang.Use(was); }
            return Task.CompletedTask;
        });
        await test("Fiche d’un film : « Your copy » dit cinq langues au plus, sinon quatre et combien d’autres", () =>
        {
            var was = Lang.Code;
            try
            {
                foreach (var row in fixture.RootElement.GetProperty("languages").EnumerateArray())
                {
                    var names = row.GetProperty("names").EnumerateArray().Select(x => x.GetString()!).ToList();
                    foreach (var (code, key) in new[] { (Lang.English, "en"), (Lang.French, "fr") })
                    {
                        Lang.Use(code);
                        var got = FilmFront.Languages(names); var wanted = row.GetProperty(key).GetString();
                        Assert(got == wanted, $"{key} {names.Count}: « {got} », expected « {wanted} »");
                    }
                }
            }
            finally { Lang.Use(was); }
            return Task.CompletedTask;
        });
        await test("Fiche d’un film : les parties presque noires d’un logo trop sombre s’éclaircissent en gardant leur couleur, les autres logos non", () =>
        {
            // A logo of 40 × 10: its letters (alpha 255) in one colour over a transparent box, straight or premultiplied.
            static byte[] Logo(byte r, byte g, byte b, byte alpha, bool premultiplied, double letters = .4)
            {
                var pixels = new byte[40 * 10 * 4];
                for (var i = 0; i < 400; i++)
                {
                    if (i % 10 >= letters * 10) continue;
                    double k = premultiplied ? alpha / 255d : 1;
                    pixels[i * 4] = (byte)Math.Round(b * k); pixels[i * 4 + 1] = (byte)Math.Round(g * k); pixels[i * 4 + 2] = (byte)Math.Round(r * k); pixels[i * 4 + 3] = alpha;
                }
                return pixels;
            }
            foreach (var premultiplied in new[] { false, true })
            {
                Assert(!FilmFront.DarkLogo(Logo(255, 255, 255, 255, premultiplied), 40, 10, premultiplied), "White: kept");
                Assert(!FilmFront.DarkLogo(Logo(255, 255, 255, 200, premultiplied), 40, 10, premultiplied), "White at 78 %: kept");
                Assert(!FilmFront.DarkLogo(Logo(0xE0, 0xB0, 0x30, 255, premultiplied), 40, 10, premultiplied), "Gold: kept");
                Assert(!FilmFront.DarkLogo(Logo(0x80, 0x80, 0x80, 255, premultiplied), 40, 10, premultiplied), "Mid grey (0.22): kept");
                Assert(FilmFront.DarkLogo(Logo(0x10, 0x10, 0x10, 255, premultiplied), 40, 10, premultiplied), "Near black: white");
                Assert(FilmFront.DarkLogo(Logo(0x10, 0x10, 0x10, 200, premultiplied), 40, 10, premultiplied), "Near black at 78 %: white");
            }
            // Real logos measured on the Dell on 2026-12-10: their main colours and shares of opaque pixels.
            static byte[] Mixed(params (int Rgb, int Percent)[] colours)
            {
                var pixels = new byte[100 * 4]; var at = 0;
                foreach (var (rgb, percent) in colours)
                    for (var n = 0; n < percent && at < 100; n++, at++) { pixels[at * 4] = (byte)rgb; pixels[at * 4 + 1] = (byte)(rgb >> 8); pixels[at * 4 + 2] = (byte)(rgb >> 16); pixels[at * 4 + 3] = 255; }
                return pixels;
            }
            static bool Dark(byte[] logo) => FilmFront.DarkLogo(logo, 10, 10, false);
            Assert(Dark(Mixed((0x000000, 90), (0xFF1F00, 10))), "Swing Girls: black, a red G: lightened");
            Assert(Dark(Mixed((0xFEEA01, 34), (0x470203, 23), (0x390101, 17), (0xFEF202, 14), (0x550406, 6), (0xFEEA01, 6))), "Les Bronzés: yellow over bordeaux, « font du Ski » all bordeaux: lightened");
            Assert(!Dark(Mixed((0xBE0100, 89), (0xC30100, 11))), "Taxi Driver: a plain red, kept");
            Assert(!Dark(Mixed((0xF43423, 85), (0x300000, 15))), "Ichi: a bright red, kept");
            Assert(Dark(Mixed((0xB92528, 59), (0x262D85, 21), (0x27327B, 20))), "Dr. Strangelove: « DOCTEUR » in navy: lightened");
            Assert(!Dark(Mixed((0xE7E2E2, 73), (0x382B2D, 16), (0x242121, 10), (0x000000, 1))), "Vivre sa vie: light letters, a dark part, kept");
            Assert(!Dark(Mixed((0xDAD9DC, 79), (0x2A2A29, 18), (0x363636, 3))), "American Psycho: kept");
            Assert(!Dark(Mixed((0xE8A759, 80), (0x4A0101, 20))), "Jack: gold, dark red edges, kept");
            Assert(!FilmFront.DarkLogo(new byte[40 * 10 * 4], 40, 10, false), "Nothing opaque: kept");
            // Only the nearly black pixels are lightened, their colour kept: Les Bronzés' bordeaux, not its yellow; Dr.
            // Strangelove's navy, not its red; Swing Girls' black to an off-white.
            var logo = Mixed((0x470203, 1), (0xFEEA01, 1), (0x262D85, 1), (0xB92528, 1), (0x000000, 1));
            FilmFront.LiftDark(logo, premultiplied: false);
            static double Light(byte[] p, int at) => .2126 * Lin(p[at + 2]) + .7152 * Lin(p[at + 1]) + .0722 * Lin(p[at]);
            static double Lin(byte c) { var v = c / 255d; return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4); }
            Assert(Light(logo, 0) > .2 && logo[2] > logo[1] + 40 && logo[2] > logo[0] + 40 && logo[3] == 255, $"Bordeaux: a light red, not white ({logo[2]}, {logo[1]}, {logo[0]})");
            Assert(logo[4] == 0x01 && logo[5] == 0xEA && logo[6] == 0xFE, "Yellow: as drawn");
            Assert(Light(logo, 8) > .2 && logo[8] > logo[10] + 40 && logo[8] < 255, $"Navy: a light blue ({logo[10]}, {logo[9]}, {logo[8]})");
            Assert(logo[12] == 0x28 && logo[13] == 0x25 && logo[14] == 0xB9, "Red: as drawn");
            Assert(logo[16] == logo[17] && logo[17] == logo[18] && logo[16] is > 205 and < 235, $"Black: an off-white ({logo[16]})");
            Assert(logo[20] == 0 && logo[23] == 0, "Transparent: stays");
            var edge = new byte[] { 0, 0, 0, 100 }; FilmFront.LiftDark(edge, premultiplied: true);
            Assert(edge[0] == edge[2] && edge[0] is > 80 and < 93 && edge[3] == 100, $"Premultiplied edge: lightened at its alpha ({edge[0]})");
            return Task.CompletedTask;
        });
        await test("Fiche d’un film : la ligne d’infos sans l’année ni le fichier (genres, durée, note, âge)", () =>
        {
            var was = Lang.Code; Lang.Use(Lang.English);
            try
            {
                var film = new MediaItem { Id = "t", Name = "Taxi Driver", Genres = ["Crime", "Drama", " ", "Thriller", "Noir"], RunTimeTicks = TimeSpan.FromMinutes(114).Ticks, CommunityRating = 8.14f, OfficialRating = " FR-12 ", ProductionYear = 1976 };
                var facts = FilmFront.Facts(film);
                Assert(facts == new FilmFront.FactLine("Crime, Drama, Thriller", film.DurationLabel, "8.1", "FR-12"), "Facts: " + facts);
                Assert(FilmFront.Facts(new MediaItem { Id = "u", Name = "?" }) == new FilmFront.FactLine(null, null, null, null), "Nothing known: nothing said");
            }
            finally { Lang.Use(was); }
            return Task.CompletedTask;
        });
        await test("Fiche d’un film : voiles en pente douce, sans palier ni bord", () =>
        {
            Assert(FilmFront.Smooth(0, 1, -1) == 0 && FilmFront.Smooth(0, 1, 2) == 1 && Math.Abs(FilmFront.Smooth(0, 1, .5) - .5) < 1e-9, "Smooth");
            Assert(Math.Abs(FilmFront.LeftVeil(0) - .86) < 1e-9 && FilmFront.LeftVeil(.62) == 0 && FilmFront.LeftVeil(1) == 0, "Left veil");
            Assert(Math.Abs(FilmFront.VerticalVeil(0) - .4) < 1e-9 && FilmFront.VerticalVeil(.3) == 0 && FilmFront.VerticalVeil(1) == 1, "Vertical veil");
            Assert(Math.Abs(FilmFront.ShadeVeil(0) - .94) < 1e-9 && FilmFront.ShadeVeil(1) == 0, "Shade");
            // 96 steps: two neighbours never differ by more than 3.5 % of opacity (no step the eye catches), and the slope never turns sharply.
            foreach (var veil in new Func<double, double>[] { FilmFront.LeftVeil, FilmFront.VerticalVeil, FilmFront.ShadeVeil })
            {
                var stops = FilmFront.Stops(veil);
                Assert(stops.Count == 97 && stops[0].Offset == 0 && stops[^1].Offset == 1, "Stops from 0 to 1");
                Assert(stops.Zip(stops.Skip(1)).All(x => Math.Abs(x.First.Alpha - x.Second.Alpha) <= .035), "A step too large");
            }
            return Task.CompletedTask;
        });
        await test("Fiche d’un film : l’ombre sous la colonne de droite, juste assez forte pour lire son texte", () =>
        {
            static byte[] Plain(int width, int height, byte grey) { var pixels = new byte[width * height * 4]; for (var i = 0; i < pixels.Length; i += 4) { pixels[i] = pixels[i + 1] = pixels[i + 2] = grey; pixels[i + 3] = 255; } return pixels; }
            // The page of ogsas's capture: 1447 × 873, the picture 68 px shorter, the column 330 wide, 44 from its edges, 320 tall.
            double Strength(byte[] pixels, int width = 64, int height = 36) => FilmFront.Strength(pixels, width, height, 1447, 805, 1073, 441, 1403, 761);
            Assert(Strength(Plain(64, 36, 0)) == 0, "Black: no shade");
            var white = Strength(Plain(64, 36, 255)); var grey = Strength(Plain(64, 36, 160)); var dark = Strength(Plain(64, 36, 100));
            Assert(white > grey && grey > dark && dark > 0, $"Lighter, stronger: white {white}, grey {grey}, dark {dark}");
            // Light only where the column is not (its left half of the picture): no shade needed.
            var half = Plain(64, 36, 0);
            for (var y = 0; y < 36; y++) for (var x = 0; x < 32; x++) { var at = (y * 64 + x) * 4; half[at] = half[at + 1] = half[at + 2] = 255; }
            Assert(Strength(half) == 0, "Light away from the column: " + Strength(half));
            // The strength found keeps the column readable: the same grey with a lighter speck on 2 % of the area needs more.
            var specks = Plain(64, 36, 100);
            for (var i = 0; i < specks.Length / 4; i += 40) { specks[i * 4] = specks[i * 4 + 1] = specks[i * 4 + 2] = 230; }
            Assert(Strength(specks) > dark, $"A few bright specks count (99th percentile): {Strength(specks)} vs {dark}");
            Assert(FilmFront.Strength([], 0, 0, 1447, 805, 1073, 441, 1403, 761) == FilmFront.DefaultStrength, "No picture: the default");
            return Task.CompletedTask;
        });
        await test("Fiche d’un film étroite : l’ombre sous ses infos et son résumé, à gauche, seulement quand l’image est claire", () =>
        {
            static byte[] Plain(byte grey) { var pixels = new byte[64 * 36 * 4]; Array.Fill(pixels, grey); for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255; return pixels; }
            static double Light(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
            // Mira's smallest window on the Mac (960 × 600), a wider one, and one just under the right column's: the facts, two lines of summary and « Read more » over the buttons.
            foreach (var (wide, high) in new[] { (960d, 532d), (1100d, 632d), (1239d, 732d) })
            {
                const double left = 132; double buttons = high - 44 - 46, bottom = buttons - 24, top = bottom - 116;
                double Strength(byte grey) => FilmLeftShade.Strength(Plain(grey), 64, 36, wide, high, left, top, bottom, buttons);
                // The least contrast of their grey over that picture, the shade at a strength: the facts (a line of 450 at most), then the summary, as wide as it gets.
                double Contrast(byte grey, double strength)
                {
                    var least = double.MaxValue;
                    for (var y = top; y <= bottom; y += 4)
                        for (var x = left; x <= left + (y < top + 32 ? 450 : FilmLeftShade.TextWidth); x += 4)
                        {
                            double dx = (x - FilmLeftShade.Left(left) - FilmLeftShade.Width / 2) / (FilmLeftShade.Width / 2), dy = (y - FilmLeftShade.Top(buttons) - FilmLeftShade.Height / 2) / (FilmLeftShade.Height / 2);
                            var keep = (1 - FilmFront.LeftVeil(x / wide)) * (1 - FilmFront.VerticalVeil(y / high)) * (1 - strength * FilmLeftShade.Veil(Math.Sqrt(dx * dx + dy * dy)));
                            least = Math.Min(least, (Light(0xC7 / 255d) + .05) / (Light(grey / 255d * keep) + .05));
                        }
                    return least;
                }
                var white = Strength(255);
                Assert(Contrast(255, white) >= 4.5, $"{wide} × {high}: white, {Contrast(255, white):0.00}:1 with the shade at {white}, {Contrast(255, 0):0.00}:1 without");
                Assert(white >= Strength(200) && Strength(30) == 0 && Strength(0) == 0, $"{wide} × {high}: white {white}, light grey {Strength(200)}, dark {Strength(30)}");
            }
            Assert(FilmLeftShade.Strength([], 0, 0, 960, 532, 132, 300, 420, 442) == 0, "No picture: none");
            return Task.CompletedTask;
        });
        await test("Fiche d’un film : un grain fin, toujours le même, à 1 % en moyenne", () =>
        {
            var grain = FilmFront.Grain(); var again = FilmFront.Grain();
            Assert(grain.Length == 256 * 256 * 4 && grain.SequenceEqual(again), "Same tile every time");
            double mean = 0; for (var i = 3; i < grain.Length; i += 4) mean += grain[i];
            mean /= 256 * 256 * 255;
            Assert(mean is > .008 and < .012, "Mean opacity: " + mean);
            for (var i = 0; i < grain.Length; i += 4) Assert(grain[i] == grain[i + 1] && grain[i] == grain[i + 2] && (grain[i] == 0 || grain[i] == grain[i + 3]), "Black or white, premultiplied");
            return Task.CompletedTask;
        });
        await test("Fiche d’un film : les voiles et le grain en une seule image, pixel pour pixel", () =>
        {
            const int width = 1000, height = 600;
            var veils = FilmFront.Veils(width, height); var grain = FilmFront.Grain();
            Assert(veils.Length == width * height * 4, "Size");
            int At(int x, int y) => (y * width + x) * 4;
            double Wanted(int x, int y) => 1 - (1 - FilmFront.LeftVeil((x + .5) / width)) * (1 - FilmFront.VerticalVeil((y + .5) / height));
            foreach (var (x, y) in new[] { (0, 0), (10, 300), (500, 50), (950, 200), (999, 599), (300, 580) })
            {
                var alpha = veils[At(x, y) + 3] / 255d; var ink = grain[(y % 256 * 256 + x % 256) * 4 + 3] / 255d;
                Assert(Math.Abs(alpha - (ink + Wanted(x, y) * (1 - ink))) <= .5 / 255 + 1e-9, $"{x},{y}: {alpha} vs {Wanted(x, y)}");
                Assert(veils[At(x, y)] == grain[(y % 256 * 256 + x % 256) * 4], $"{x},{y}: the grain's ink");
            }
            // Where neither veil reaches (right of the left one, between the top and the bottom), the grain alone.
            Assert(veils[At(950, 200) + 3] <= 5, "Grain alone: " + veils[At(950, 200) + 3]);
            Assert(veils[At(0, 599) + 3] >= 250, "The bottom left corner, near black: " + veils[At(0, 599) + 3]);
            return Task.CompletedTask;
        });
        await test("Boutons de la fenêtre : une ombre dosée pour l’image d’une fiche, aucune sur une image sombre", () =>
        {
            const double wide = 1347; var high = 600d;
            static byte[] Picture(Func<int, int, byte> light) { var bytes = new byte[320 * 180 * 4]; for (var y = 0; y < 180; y++) for (var x = 0; x < 320; x++) { var at = (y * 320 + x) * 4; bytes[at] = bytes[at + 1] = bytes[at + 2] = light(x, y); bytes[at + 3] = 255; } return bytes; }
            static double Light(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
            double Strength(Func<int, int, byte> light, Func<double, double> veil) => ButtonsShade.Strength(Picture(light), 320, 180, wide, high, veil);
            // The lightest point under the glyphs, the page's own black and the shade over it.
            double Contrast(byte light, double strength, Func<double, double> veil, double down = 0) => Enumerable.Range((int)ButtonsShade.Top, (int)(ButtonsShade.Bottom - ButtonsShade.Top))
                .Min(y => (Light(0xF5 / 255d) + .05) / (Light(light / 255d * (1 - veil((y + down) / high)) * (1 - ButtonsShade.At(strength, down) * PlayerShades.Top(y / ButtonsShade.Height))) + .05));
            foreach (var veil in new[] { FilmFront.VerticalVeil, SeriesFront.VerticalVeil, ButtonsShade.PlainVeil(.2), ButtonsShade.PlainVeil(.22) })
            {
                Assert(Contrast(255, 0, veil) < 3, "White without the shade: too pale, or this test proves nothing: " + Contrast(255, 0, veil));
                var white = Strength((_, _) => 255, veil); Assert(white is > .3 and < .8, "White: " + white);
                Assert(Contrast(255, white, veil) >= ButtonsShade.AimedContrast - .05, $"White at {white}: {Contrast(255, white, veil)}:1");
                var sky = Strength((_, _) => 200, veil); Assert(sky > 0 && sky < white, $"A light sky needs less: {sky} against {white}");
                Assert(Strength((_, _) => 90, veil) == 0, "A dark picture is left as it is");
                // As the page goes down, the picture's own black leaves (sooner in a small window) and the shade comes: never paler in between.
                foreach (var tall in new[] { 320d, 440, 600, 900 })
                {
                    high = tall; var dose = Strength((_, _) => 255, veil);
                    for (var down = 0; down <= 260; down += 5) Assert(Contrast(255, dose, veil, down) >= 4.5, $"White, a picture {tall} high, {down} px down: {Contrast(255, dose, veil, down)}:1");
                }
                high = 600;
            }
            Assert(ButtonsShade.At(0, 0) == 0 && ButtonsShade.At(0, 80) == .5 && ButtonsShade.At(0, 160) == 1 && ButtonsShade.At(.6, 400) == 1, "Over a dark picture, the shade comes as before");
            // Only what is under the buttons counts: the picture keeps its top left corner, its right edge is cut here or its bottom.
            Assert(Strength((x, _) => (byte)(x < 250 ? 255 : 20), FilmFront.VerticalVeil) == 0, "Light on the left");
            Assert(Strength((_, y) => (byte)(y > 40 ? 255 : 20), FilmFront.VerticalVeil) == 0, "Light lower down");
            Assert(Strength((x, y) => (byte)(x > 290 && y < 10 ? 255 : 20), FilmFront.VerticalVeil) > .3, "Light under the buttons alone");
            Assert(ButtonsShade.Strength([], 0, 0, wide, high, FilmFront.VerticalVeil) == 0 && ButtonsShade.Strength(Picture((_, _) => 255), 320, 180, 0, 0, FilmFront.VerticalVeil) == 0, "No picture, no page yet");
            return Task.CompletedTask;
        });
        await test("Lecteur : les ombres derrière les barres se fondent sans ligne là où elles finissent", () =>
        {
            Assert(Math.Abs(PlayerShades.Top(0) - .65) < 1e-9 && PlayerShades.Top(1) == 0, "Top shade from .65 at the edge to nothing");
            Assert(PlayerShades.Bottom(0) == 0 && Math.Abs(PlayerShades.Bottom(1) - .92) < 1e-9 && Math.Abs(PlayerShades.Bottom(.8) - .92) < 1e-9, "Bottom shade from nothing to .92, full from 80 %");
            foreach (var top in new[] { true, false })
            {
                var stops = PlayerShades.Stops(top);
                Assert(stops[0].Offset == 0 && stops[^1].Offset == 1, "Stops from 0 to 1");
                // Where the shade meets the picture, its slope eases to nothing: the step there is a small part of the largest one.
                var steps = stops.Zip(stops.Skip(1), (a, b) => Math.Abs(b.Alpha - a.Alpha)).ToList();
                var light = top ? steps[^1] : steps[0];
                Assert(light < steps.Max() / 10, $"{(top ? "Top" : "Bottom")} shade ends on a line: {light:0.0000} against {steps.Max():0.0000}");
            }
            return Task.CompletedTask;
        });
    }
}
