using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mira.Core;

/// <summary>
/// One source for Mira's look (tests/fixtures/design-tokens.json): Windows' Cinema.xaml, the Mac's App.axaml and Ui.cs and
/// the iPhone's Theme.swift say the same colours and radii, or a test falls the day one of them drifts.
/// </summary>
internal static class DesignTokenTests
{
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }

    /// <summary>Every name an app gives a colour in its palette files, with each value it is given there (a name may be written twice: both must agree).</summary>
    internal static Dictionary<string, List<string>> Palette(string repository, string app)
    {
        var found = new Dictionary<string, List<string>>();
        void Add(string name, string value) { if (!found.TryGetValue(name, out var values)) found[name] = values = []; values.Add(value.ToUpperInvariant()); }
        string Read(string path) => File.ReadAllText(Path.Combine(repository, path));
        switch (app)
        {
            case "windows":
                foreach (Match match in Regex.Matches(Read("src/Mira.Desktop/Themes/Cinema.xaml"), "<SolidColorBrush x:Key=\"(\\w+)\" Color=\"(#[0-9A-Fa-f]{6,8})\""))
                    Add(match.Groups[1].Value, match.Groups[2].Value);
                break;
            case "mac":
                foreach (Match match in Regex.Matches(Read("src/Mira.Mac/App.axaml"), "<SolidColorBrush x:Key=\"(\\w+)\" Color=\"(#[0-9A-Fa-f]{6,8})\""))
                    Add(match.Groups[1].Value, match.Groups[2].Value);
                foreach (Match match in Regex.Matches(Read("src/Mira.Mac/Views/Ui.cs"), "\\b(\\w+) = Brush\\(\"(#[0-9A-Fa-f]{6,8})\"\\)"))
                    Add(match.Groups[1].Value, match.Groups[2].Value);
                break;
            case "ios":
                foreach (Match match in Regex.Matches(Read("src/Mira.iOS/Mira/Design/Theme.swift"), "static let (\\w+) = Color\\(hex: 0x([0-9A-Fa-f]{6})(?:, increased: 0x[0-9A-Fa-f]{6})?\\)"))
                    Add(match.Groups[1].Value, "#" + match.Groups[2].Value);
                break;
        }
        return found;
    }

    public static async Task RunAsync(Func<string, Func<Task>, Task> test)
    {
        await test("Jetons : Windows, Mac et iPhone disent les mêmes couleurs et les mêmes rayons que tests/fixtures/design-tokens.json", () =>
        {
            var repository = TestSupport.Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var tokens = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "design-tokens.json")));
            var faults = new List<string>(); var compared = 0;
            foreach (var app in new[] { "windows", "mac", "ios" })
            {
                var palette = Palette(repository, app);
                Assert(palette.Count >= 10, $"{app}: too few colours read ({palette.Count})");
                var exceptions = tokens.RootElement.GetProperty("exceptions").TryGetProperty(app, out var own) ? own : default;
                foreach (var token in tokens.RootElement.GetProperty("colors").EnumerateObject())
                {
                    if (token.Value.GetProperty(app).GetString() is not { } name) continue;
                    var expected = (exceptions.ValueKind == JsonValueKind.Object && exceptions.TryGetProperty(token.Name, out var exception) ? exception.GetProperty("value") : token.Value.GetProperty("value")).GetString()!.ToUpperInvariant();
                    if (!palette.TryGetValue(name, out var values)) { faults.Add($"{app}: {name} ({token.Name}) missing"); continue; }
                    compared++;
                    foreach (var value in values.Distinct().Where(x => x != expected)) faults.Add($"{app}: {name} = {value}, {token.Name} = {expected}");
                }
            }
            // Each radius where each app writes it: Windows' and the Mac's resources, the Mac's Ui, the iPhone's Radius.
            var radiusFiles = new (string App, string Path, string Pattern)[]
            {
                ("windows", "src/Mira.Desktop/Themes/Cinema.xaml", "<CornerRadius x:Key=\"{0}\">(\\d+)</CornerRadius>"),
                ("mac", "src/Mira.Mac/App.axaml", "<CornerRadius x:Key=\"{0}\">(\\d+)</CornerRadius>"),
                ("mac", "src/Mira.Mac/Views/Ui.cs", "\\b{0} = new\\((\\d+)\\)"),
                ("ios", "src/Mira.iOS/Mira/Design/Theme.swift", "static let {0}: CGFloat = (\\d+)"),
            };
            foreach (var (app, path, pattern) in radiusFiles)
            {
                var text = File.ReadAllText(Path.Combine(repository, path));
                foreach (var radius in tokens.RootElement.GetProperty("radii").EnumerateObject())
                {
                    var key = radius.Value.GetProperty(app).GetString();
                    var match = Regex.Match(text, string.Format(pattern, key));
                    if (!match.Success) faults.Add($"{app}: {key} missing in {path}");
                    else if (int.Parse(match.Groups[1].Value) != radius.Value.GetProperty("value").GetInt32()) faults.Add($"{app}: {key} = {match.Groups[1].Value} in {path}, {radius.Name} = {radius.Value.GetProperty("value").GetInt32()}");
                }
            }
            Assert(compared >= 45, "Too few tokens compared: " + compared);
            Assert(faults.Count == 0, "Tokens that drifted: " + string.Join("; ", faults));
            return Task.CompletedTask;
        });
        await test("Jetons : Windows, Mac et iPhone ont les mêmes quatre durées et la même montée (Quick, Normal, Slow, Banner, Rise)", () =>
        {
            var repository = TestSupport.Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var tokens = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "design-tokens.json")));
            var faults = new List<string>();
            var files = new (string App, string Path, double Scale)[] { ("windows", "src/Mira.Desktop/Views/Motion.cs", 1), ("mac", "src/Mira.Mac/Views/Motion.cs", 1), ("ios", "src/Mira.iOS/Mira/Design/Motion.swift", 1000) };
            foreach (var (app, path, scale) in files)
            {
                var text = File.ReadAllText(Path.Combine(repository, path));
                foreach (var token in tokens.RootElement.GetProperty("motion").EnumerateObject().Where(x => x.Value.ValueKind == JsonValueKind.Number))
                {
                    var name = app == "ios" ? token.Name : char.ToUpperInvariant(token.Name[0]) + token.Name[1..];
                    var match = Regex.Match(text, $@"\b{name}(?::\s*\w+)? = ([0-9.]+)");
                    // The rise is in points on the iPhone, not in seconds.
                    var factor = app == "ios" && token.Name != "rise" ? scale : 1;
                    if (!match.Success) faults.Add($"{app}: {name} missing in {path}");
                    else if (Math.Abs(double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) * factor - token.Value.GetDouble()) > .001) faults.Add($"{app}: {name} = {match.Groups[1].Value}, {token.Name} = {token.Value.GetDouble()}");
                }
            }
            Assert(faults.Count == 0, "Motion that drifted: " + string.Join("; ", faults));
            return Task.CompletedTask;
        });
        await test("Jetons : le code du Mac prend ses couleurs par leur nom (Ui.X), jamais en recopiant la valeur d’un jeton", () =>
        {
            var repository = TestSupport.Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var tokens = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "design-tokens.json")));
            var values = tokens.RootElement.GetProperty("colors").EnumerateObject().Where(x => x.Value.GetProperty("mac").GetString() is not null)
                .GroupBy(x => x.Value.GetProperty("value").GetString()!.ToUpperInvariant()).ToDictionary(x => x.Key, x => string.Join(" or Ui.", x.Select(y => y.Value.GetProperty("mac").GetString())));
            var separator = Path.DirectorySeparatorChar; var copies = new List<string>();
            foreach (var file in Directory.EnumerateFiles(Path.Combine(repository, "src", "Mira.Mac", "Views"), "*.cs", SearchOption.AllDirectories)
                // Ui.cs is where the tokens are written. The player's files are being reworked by another change: next pass.
                .Where(x => !x.EndsWith(separator + "Ui.cs", StringComparison.Ordinal) && !Path.GetFileName(x).StartsWith("PlayerPage", StringComparison.Ordinal) && !x.EndsWith(separator + "PipWindow.cs", StringComparison.Ordinal)))
            {
                var source = File.ReadAllText(file);
                foreach (Match match in Regex.Matches(source, "Ui\\.Brush\\(\"(#[0-9A-Fa-f]{6,8})\"\\)"))
                    if (values.TryGetValue(match.Groups[1].Value.ToUpperInvariant(), out var name))
                        copies.Add($"{Path.GetRelativePath(repository, file)}:{source[..match.Index].Count(x => x == '\n') + 1} {match.Groups[1].Value} = Ui.{name}");
            }
            Assert(copies.Count == 0, "Token values written by hand: " + string.Join(", ", copies));
            return Task.CompletedTask;
        });
        await test("Jetons : chaque encre de texte se lit à 4,5:1 sur chaque fond de Mira, sur les trois apps (Dim jamais pour du texte)", () =>
        {
            var repository = TestSupport.Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var tokens = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "design-tokens.json")));
            var colors = tokens.RootElement.GetProperty("colors");
            string Value(string token) => colors.GetProperty(token).GetProperty("value").GetString()!;
            var faults = new List<string>();
            foreach (var ink in new[] { "text", "textBody", "textSecondary", "textTertiary", "muted", "faint", "accent", "success", "warning", "warningText", "danger" })
                foreach (var ground in new[] { "bg", "surface", "field", "raised", "raised2" })
                    if (Mira.Core.Legibility.Contrast(Value(ink), Value(ground)) < 4.5) faults.Add($"{ink} on {ground}: {Mira.Core.Legibility.Contrast(Value(ink), Value(ground)):0.00}");
            // The iPhone's own red, kept until one alert red is chosen, is text too.
            foreach (var ground in new[] { "bg", "surface", "raised", "raised2" })
                if (Mira.Core.Legibility.Contrast("#FF6B5F", Value(ground)) < 4.5) faults.Add($"iPhone danger on {ground}");
            Assert(Mira.Core.Legibility.Contrast(Value("dim"), Value("surface")) < 4.5, "Dim reads as text now: the rule « never for text » can go");
            Assert(faults.Count == 0, string.Join(", ", faults));
            return Task.CompletedTask;
        });
        await test("Jetons : deux ombres, celle d’un popover et celle d’une pastille, les mêmes sur Windows et le Mac, aucune autre recette", () =>
        {
            var repository = TestSupport.Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var tokens = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "design-tokens.json")));
            var faults = new List<string>(); var invariant = System.Globalization.CultureInfo.InvariantCulture;
            var cinema = File.ReadAllText(Path.Combine(repository, "src/Mira.Desktop/Themes/Cinema.xaml"));
            var ui = File.ReadAllText(Path.Combine(repository, "src/Mira.Mac/Views/Ui.cs"));
            var shadows = tokens.RootElement.GetProperty("shadows").EnumerateObject().Where(x => x.Value.ValueKind == JsonValueKind.Object).ToList();
            Assert(shadows.Count == 2, "Two shadows expected, " + shadows.Count);
            foreach (var shadow in shadows)
            {
                double blur = shadow.Value.GetProperty("blur").GetDouble(), down = shadow.Value.GetProperty("down").GetDouble(), opacity = shadow.Value.GetProperty("opacity").GetDouble();
                var windows = Regex.Match(cinema, $"<DropShadowEffect x:Key=\"{shadow.Value.GetProperty("windows").GetString()}\" BlurRadius=\"([0-9.]+)\" ShadowDepth=\"([0-9.]+)\" Direction=\"270\" Opacity=\"([0-9.]+)\" Color=\"Black\"");
                if (!windows.Success) faults.Add($"windows: {shadow.Name} missing");
                else if (double.Parse(windows.Groups[1].Value, invariant) != blur || double.Parse(windows.Groups[2].Value, invariant) != down || double.Parse(windows.Groups[3].Value, invariant) != opacity) faults.Add($"windows: {shadow.Name} = {windows.Value}");
                var mac = Regex.Match(ui, $"\\b{shadow.Value.GetProperty("mac").GetString()} = BoxShadows\\.Parse\\(\"0 ([0-9.]+) ([0-9.]+) 0 #([0-9A-Fa-f]{{2}})000000\"\\)");
                if (!mac.Success) faults.Add($"mac: {shadow.Name} missing");
                else if (double.Parse(mac.Groups[1].Value, invariant) != down || double.Parse(mac.Groups[2].Value, invariant) != blur || Math.Abs(Convert.ToInt32(mac.Groups[3].Value, 16) / 255d - opacity) > .003) faults.Add($"mac: {shadow.Name} = {mac.Value}");
            }
            // Any other shadow written in the apps' code is a third recipe (the play-state badge's glow excepted: Core's PlayStateBadge).
            var separator = Path.DirectorySeparatorChar;
            foreach (var file in Directory.EnumerateFiles(Path.Combine(repository, "src", "Mira.Desktop"), "*.*", SearchOption.AllDirectories)
                .Where(x => (x.EndsWith(".cs", StringComparison.Ordinal) || x.EndsWith(".xaml", StringComparison.Ordinal)) && !x.Contains(separator + "Checks" + separator, StringComparison.Ordinal) && !x.Contains(separator + "obj" + separator, StringComparison.Ordinal)
                    && !x.EndsWith(separator + "Cinema.xaml", StringComparison.Ordinal) && !x.EndsWith(separator + "MainWindow.PlayState.cs", StringComparison.Ordinal)))
            {
                // A subtitle's sample keeps its outline (the subtitles' style, not a surface's shadow).
                var text = File.ReadAllText(file).Replace("<TextBlock.Effect><DropShadowEffect", "", StringComparison.Ordinal);
                if (text.Contains("DropShadowEffect", StringComparison.Ordinal)) faults.Add("windows: a shadow of its own in " + Path.GetRelativePath(repository, file));
            }
            foreach (var file in Directory.EnumerateFiles(Path.Combine(repository, "src", "Mira.Mac", "Views"), "*.cs", SearchOption.AllDirectories).Where(x => !x.EndsWith(separator + "Ui.cs", StringComparison.Ordinal)))
                if (File.ReadAllText(file).Contains("BoxShadows.Parse", StringComparison.Ordinal)) faults.Add("mac: a shadow of its own in " + Path.GetRelativePath(repository, file));
            Assert(faults.Count == 0, "Shadows: " + string.Join("; ", faults));
            return Task.CompletedTask;
        });
        await test("Forme : le squircle de Windows et du Mac reste dans le rectangle arrondi du même rayon, et finit en demi-cercle sur une capsule", () =>
        {
            foreach (var (width, height, radius) in new[] { (100d, 40d, 10d), (300d, 200d, 12d), (44d, 44d, 12d), (100d, 36d, 18d), (200d, 40d, 20d), (50d, 24d, 12d), (160d, 90d, 20d), (30d, 30d, 15d), (452d, 128d, 16d) })
            {
                var corners = SquircleShape.Outline(0, 0, width, height, radius) ?? throw new Exception("No outline");
                Assert(corners.Length == 4, "Four corners");
                var r = Math.Min(radius, Math.Min(width, height) / 2);
                foreach (var corner in corners)
                    for (var i = 0; i <= 100; i++)
                    {
                        var spot = SquircleShape.Along(corner, i / 100d);
                        Assert(spot.X >= -.01 && spot.X <= width + .01 && spot.Y >= -.01 && spot.Y <= height + .01, $"{width}×{height} r{radius}: ({spot.X:0.00}, {spot.Y:0.00}) outside the bounds");
                        // Inside the arc of a plain rounded corner, where there is one.
                        var cx = spot.X < r ? r : spot.X > width - r ? width - r : spot.X; var cy = spot.Y < r ? r : spot.Y > height - r ? height - r : spot.Y;
                        Assert(Math.Sqrt((spot.X - cx) * (spot.X - cx) + (spot.Y - cy) * (spot.Y - cy)) <= r + .01, $"{width}×{height} r{radius}: ({spot.X:0.00}, {spot.Y:0.00}) outside the rounded rectangle");
                    }
                // A capsule's end is a half circle: the middle of its curve on the circle.
                if (radius * 2 >= Math.Min(width, height))
                {
                    var middle = SquircleShape.Along(corners[0], .5); var cx = width - r; var cy = r;
                    Assert(Math.Abs(Math.Sqrt((middle.X - cx) * (middle.X - cx) + (middle.Y - cy) * (middle.Y - cy)) - r) < .05, $"{width}×{height}: capsule end not round");
                }
            }
            Assert(SquircleShape.Outline(0, 0, 100, 40, 0) is null, "No radius: a plain rectangle");
            return Task.CompletedTask;
        });
        await test("Jetons : chaque taille de texte écrite sur Windows et le Mac est un palier de l’échelle (ou un titre d’affiche au-dessus)", () =>
        {
            var repository = TestSupport.Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var tokens = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "design-tokens.json")));
            var steps = tokens.RootElement.GetProperty("type").GetProperty("steps").EnumerateArray().Select(x => x.GetDouble()).ToHashSet();
            var top = steps.Max(); var separator = Path.DirectorySeparatorChar; var faults = new List<string>();
            // The player's files are left for their own pass (decision « One type scale »); the harnesses are not seen by anyone.
            static bool Player(string name) => name.StartsWith("PlayerPage", StringComparison.Ordinal) || name.StartsWith("MainWindow.Player", StringComparison.Ordinal) || name is "PipWindow.cs" or "MainWindow.MiniPlayer.cs";
            foreach (var app in new[] { "Mira.Desktop", "Mira.Mac" })
                foreach (var file in Directory.EnumerateFiles(Path.Combine(repository, "src", app), "*.*", SearchOption.AllDirectories)
                    .Where(x => x.EndsWith(".cs", StringComparison.Ordinal) || x.EndsWith("xaml", StringComparison.Ordinal))
                    .Where(x => !Player(Path.GetFileName(x)) && !x.Contains(separator + "obj" + separator) && !x.Contains(separator + "bin" + separator) && !x.Contains(separator + "Checks" + separator)))
                {
                    var source = File.ReadAllText(file);
                    foreach (Match match in Regex.Matches(source, "FontSize(?:=\"|\" Value=\"|\\s*=\\s*(?:[^,;{}()\\r\\n?]*\\?\\s*)?)([0-9]*\\.?[0-9]+)\\b"))
                    {
                        var size = double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                        if (!steps.Contains(size) && size <= top) faults.Add($"{Path.GetRelativePath(repository, file)}:{source[..match.Index].Count(x => x == '\n') + 1} {size}");
                    }
                }
            Assert(faults.Count == 0, "Text sizes off the scale: " + string.Join(", ", faults));
            return Task.CompletedTask;
        });
        await test("Jetons : les marges hors de l’échelle d’espacement ne font que diminuer, sur Windows et le Mac", () =>
        {
            var repository = TestSupport.Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var tokens = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "design-tokens.json")));
            var spacing = tokens.RootElement.GetProperty("spacing");
            var allowed = spacing.GetProperty("steps").EnumerateArray().Concat(spacing.GetProperty("hairlines").EnumerateArray()).Select(x => x.GetDouble()).ToHashSet();
            var separator = Path.DirectorySeparatorChar; var faults = new List<string>(); var invariant = System.Globalization.CultureInfo.InvariantCulture;
            // A literal margin or padding: XAML's Margin="…"/Padding="…" (not a binding), code's new Thickness(…) and Thickness.Parse("…").
            var pattern = new Regex("(?:Margin|Padding)=\"([-0-9., ]+)\"|new Thickness\\(([^()]*)\\)|Thickness\\.Parse\\(\"([-0-9., ]+)\"\\)");
            foreach (var (app, key) in new[] { ("Mira.Desktop", "windows"), ("Mira.Mac", "mac") })
            {
                var off = new List<string>();
                foreach (var file in Directory.EnumerateFiles(Path.Combine(repository, "src", app), "*.*", SearchOption.AllDirectories)
                    .Where(x => x.EndsWith(".cs", StringComparison.Ordinal) || x.EndsWith("xaml", StringComparison.Ordinal))
                    .Where(x => !x.Contains(separator + "obj" + separator) && !x.Contains(separator + "bin" + separator) && !x.Contains(separator + "Checks" + separator)))
                {
                    var source = File.ReadAllText(file);
                    foreach (Match match in pattern.Matches(source))
                        foreach (var part in (match.Groups[1].Success ? match.Groups[1] : match.Groups[2].Success ? match.Groups[2] : match.Groups[3]).Value.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries))
                            if (double.TryParse(part, System.Globalization.NumberStyles.Float, invariant, out var value) && !allowed.Contains(Math.Abs(value)))
                                off.Add($"{Path.GetRelativePath(repository, file)}:{source[..match.Index].Count(x => x == '\n') + 1} {part}");
                }
                var ceiling = spacing.GetProperty("ceiling").GetProperty(key).GetInt32();
                Console.WriteLine($"  {key}: {off.Count} margins off the scale (ceiling {ceiling}{(off.Count < ceiling ? $": lower it to {off.Count} in design-tokens.json" : "")})");
                if (off.Count > ceiling) faults.Add($"{key}: {off.Count} margins off the scale, {ceiling} at most: use 4, 8, 12, 16, 20, 24, 32, 40… (latest: {string.Join(", ", off.TakeLast(5))})");
            }
            Assert(faults.Count == 0, string.Join("; ", faults));
            return Task.CompletedTask;
        });
    }
}
