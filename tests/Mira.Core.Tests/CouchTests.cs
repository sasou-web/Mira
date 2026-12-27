using System.IO;
using System.Text.RegularExpressions;
using Mira.Core;

/// <summary>« Mode canapé » of Mira for Windows and Mac: the zoom on a TV, where an arrow goes, and a game controller read as presses.</summary>
internal static class CouchTests
{
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }

    public static async Task RunAsync(Func<string, Func<Task>, Task> test)
    {
        await test("Mode canapé : les pages agrandies comme sur une fenêtre de 1280 × 720", () =>
        {
            Assert(Couch.Zoom(1920, 1080) == 1.5, "A TV at 1080p: " + Couch.Zoom(1920, 1080));
            // 2560 × 1440 (a 4K TV at 150 %): twice; a 21:9 screen follows its height.
            Assert(Couch.Zoom(2560, 1440) == 2 && Couch.Zoom(2560, 1080) == 1.5, "Larger screens: " + Couch.Zoom(2560, 1080));
            Assert(Couch.Zoom(1280, 720) == 1 && Couch.Zoom(1000, 700) == 1, "Never smaller than made");
            Assert(Couch.Zoom(7680, 4320) == 2.5 && Couch.Zoom(0, 1080) == 1 && Couch.Zoom(double.NaN, 1080) == 1, "Capped, and unknown sizes");
            // Rounded down: never past the 1280 × 720 layout.
            Assert(Couch.Zoom(1366, 768) == 1.06, "1366 × 768: " + Couch.Zoom(1366, 768));
            return Task.CompletedTask;
        });
        await test("Mode canapé : les flèches vont au plus proche dans leur direction, rail et rangées compris", () =>
        {
            // A rail of three buttons at the left, a play button, then two rows of posters, the second further down the page.
            var rail = new CardGrid.Box[] { new(10, 100, 48, 48), new(10, 160, 48, 48), new(10, 600, 48, 48) };
            var play = new CardGrid.Box(110, 300, 160, 48);
            var row1 = Enumerable.Range(0, 6).Select(i => new CardGrid.Box(110 + i * 200, 420, 180, 100)).ToArray();
            var row2 = Enumerable.Range(0, 3).Select(i => new CardGrid.Box(110 + i * 200, 580, 180, 270)).ToArray();
            var all = rail.Append(play).Concat(row1).Concat(row2).ToList();
            int Index(CardGrid.Box box) => all.IndexOf(box);
            int? Go(CardGrid.Box from, CardGrid.Direction way) => Couch.Next(all, from, way);
            Assert(Go(play, CardGrid.Direction.Down) == Index(row1[0]), "Play → the first poster below it");
            Assert(Go(row1[0], CardGrid.Direction.Right) == Index(row1[1]) && Go(row1[1], CardGrid.Direction.Left) == Index(row1[0]), "Along a row");
            Assert(Go(row1[2], CardGrid.Direction.Down) == Index(row2[2]) && Go(row2[1], CardGrid.Direction.Up) == Index(row1[1]), "Row to row, same column");
            // Down from the end of a long row: the nearest poster of the shorter row below.
            Assert(Go(row1[5], CardGrid.Direction.Down) == Index(row2[2]), "Down from past the end of the row below");
            // Left from the first poster: the rail, its button nearest in height even outside the row's lane.
            Assert(Go(row1[0], CardGrid.Direction.Left) is { } toRail && rail.Contains(all[toRail]), "First poster ← the rail");
            Assert(Go(row2[0], CardGrid.Direction.Left) == Index(rail[2]), "The rail's button beside the second row: " + Go(row2[0], CardGrid.Direction.Left));
            Assert(Go(rail[0], CardGrid.Direction.Down) == Index(rail[1]) && Go(rail[1], CardGrid.Direction.Up) == Index(rail[0]), "Up and down the rail");
            Assert(Go(rail[1], CardGrid.Direction.Right) == Index(play) || Go(rail[1], CardGrid.Direction.Right) == Index(row1[0]), "The rail → the page");
            // The edges: nothing past the last poster, above the rail, below the last row.
            Assert(Go(row1[5], CardGrid.Direction.Right) is null && Go(rail[0], CardGrid.Direction.Up) is null && Go(row2[1], CardGrid.Direction.Down) is null && Go(rail[0], CardGrid.Direction.Left) is null, "Edges");
            // The control focused may be in the list, or not; a box without a size is never chosen.
            Assert(Couch.Next([new(0, 0, 0, 0), row1[1]], row1[0], CardGrid.Direction.Right) == 1 && Couch.Next([], play, CardGrid.Direction.Up) is null, "Odd lists");
            // A button half over another (a picture's play button) is beside it, never past it.
            Assert(Couch.Next([new(130, 0, 100, 100)], new(100, 0, 100, 100), CardGrid.Direction.Right) is null, "Overlapping by half");
            return Task.CompletedTask;
        });
        await test("Mode canapé : ↑ et ↓ restent dans la page ou sur le rail, le bouton d’un champ s’atteint par ↓", () =>
        {
            // A title's page: « Back » at its top left, Play, « From the beginning » and the heart; the rail beside it.
            var page = new Couch.Target[] { new(new(104, 50, 40, 40)), new(new(112, 500, 160, 48)), new(new(290, 500, 170, 48)), new(new(470, 500, 48, 48)), new(new(10, 420, 48, 48), Beside: true), new(new(10, 480, 48, 48), Beside: true) };
            for (var from = 1; from <= 3; from++) Assert(Couch.Step(page, from, CardGrid.Direction.Up) == 0, $"↑ from {from}: {Couch.Step(page, from, CardGrid.Direction.Up)}");
            Assert(Couch.Step(page, 1, CardGrid.Direction.Left) == 5 && Couch.Step(page, 5, CardGrid.Direction.Up) == 4 && Couch.Step(page, 5, CardGrid.Direction.Down) is null && Couch.Step(page, 5, CardGrid.Direction.Right) == 1, "The rail");
            // The foot of a page of Settings, its list on the left going lower.
            var settings = new Couch.Target[] { new(new(300, 100, 600, 40)), new(new(20, 100, 230, 36), Beside: true), new(new(20, 160, 230, 36), Beside: true) };
            Assert(Couch.Step(settings, 0, CardGrid.Direction.Down) is null && Couch.Step(settings, 0, CardGrid.Direction.Left) == 1 && Couch.Step(settings, 1, CardGrid.Direction.Down) == 2, "The list of Settings");
            // In a field: along the text, then out of it.
            Assert(Couch.LeavesText(CardGrid.Direction.Left, 0, 0, 5) && !Couch.LeavesText(CardGrid.Direction.Left, 2, 0, 5) && Couch.LeavesText(CardGrid.Direction.Right, 5, 0, 5) && !Couch.LeavesText(CardGrid.Direction.Right, 0, 0, 5), "At an end of the text");
            Assert(Couch.LeavesText(CardGrid.Direction.Left, 0, 0, 0) && Couch.LeavesText(CardGrid.Direction.Right, 0, 0, 0) && !Couch.LeavesText(CardGrid.Direction.Left, 0, 5, 5), "Empty, and selected");
            // The sign-in: the name, the password with its eye inside, the button.
            var login = new Couch.Target[] { new(new(100, 100, 300, 42), Field: true), new(new(100, 170, 300, 42), Field: true), new(new(361, 173, 36, 36)), new(new(100, 240, 300, 42)) };
            Assert(Couch.Step(login, 0, CardGrid.Direction.Down) == 1 && Couch.Step(login, 1, CardGrid.Direction.Down) == 2 && Couch.Step(login, 2, CardGrid.Direction.Down) == 3, "Down through the eye");
            Assert(Couch.Step(login, 2, CardGrid.Direction.Left) == 1 && Couch.Step(login, 3, CardGrid.Direction.Up) == 1 && Couch.Step(login, 1, CardGrid.Direction.Up) == 0, "Back from the eye");
            // Two series followed (Downloads), each with its « ⋮ » drawn on it, over a poster.
            var tiles = new Couch.Target[] { new(new(100, 100, 280, 220), Field: true), new(new(348, 272, 32, 32)), new(new(400, 100, 280, 220), Field: true), new(new(648, 272, 32, 32)), new(new(100, 380, 135, 240)) };
            Assert(Couch.Step(tiles, 0, CardGrid.Direction.Right) == 2 && Couch.Step(tiles, 0, CardGrid.Direction.Down) == 1 && Couch.Step(tiles, 1, CardGrid.Direction.Left) == 0 && Couch.Step(tiles, 1, CardGrid.Direction.Right) == 2 && Couch.Step(tiles, 1, CardGrid.Direction.Down) == 4,
                $"A series and its ⋮: {Couch.Step(tiles, 0, CardGrid.Direction.Right)}, {Couch.Step(tiles, 0, CardGrid.Direction.Down)}, {Couch.Step(tiles, 1, CardGrid.Direction.Left)}, {Couch.Step(tiles, 1, CardGrid.Direction.Right)}, {Couch.Step(tiles, 1, CardGrid.Direction.Down)}");
            return Task.CompletedTask;
        });
        await test("Mode canapé : la page revient tout en haut, un long texte se lit aux flèches", () =>
        {
            Assert(Couch.ToTop(CardGrid.Direction.Up, 560, 720) && !Couch.ToTop(CardGrid.Direction.Up, 900, 720) && !Couch.ToTop(CardGrid.Direction.Down, 560, 720), "To the top");
            // A list of 1000 in a place of 500: 300 at a time, then its end, then the focus.
            Assert(Couch.Read(0, 500, 500, CardGrid.Direction.Down) == 300 && Couch.Read(300, 500, 500, CardGrid.Direction.Down) == 500 && Couch.Read(500, 500, 500, CardGrid.Direction.Down) is null, "Down");
            Assert(Couch.Read(500, 500, 500, CardGrid.Direction.Up) == 200 && Couch.Read(0, 500, 500, CardGrid.Direction.Up) is null && Couch.Read(200, 500, 500, CardGrid.Direction.Left) is null, "Up, and across");
            return Task.CompletedTask;
        });
        await test("Nouveautés : les touches font défiler la liste sans quitter son bouton", () =>
        {
            Assert(Reading.By("Down", 500, 2000) == Reading.Line && Reading.By("Up", 500, 2000) == -Reading.Line, "A few lines");
            // Page Down is « Next » for WPF, « PageDown » for Avalonia.
            Assert(Reading.By("PageDown", 500, 2000) == 450 && Reading.By("Next", 500, 2000) == 450 && Reading.By("PageUp", 500, 2000) == -450 && Reading.By("Prior", 500, 2000) == -450, "Almost a place");
            Assert(Reading.By("End", 500, 2000) == 2000 && Reading.By("Home", 500, 2000) == -2000, "Its ends");
            Assert(Reading.By("Tab", 500, 2000) is null && Reading.By("Return", 500, 2000) is null && Reading.By("Space", 500, 2000) is null, "The others keep their use");
            return Task.CompletedTask;
        });
        await test("Mode canapé : le focus part du premier contrôle en haut à gauche", () =>
        {
            var boxes = new CardGrid.Box[] { new(300, 106, 40, 40), new(100, 100, 40, 40), new(10, 400, 40, 40), new(0, 0, 0, 0) };
            Assert(Couch.First(boxes) == 1, "Same row read from the left: " + Couch.First(boxes));
            Assert(Couch.First([new(0, 0, 0, 0)]) is null && Couch.First([]) is null, "Nothing to focus");
            return Task.CompletedTask;
        });
        await test("Mode canapé : la manette appuie une fois par bouton, les directions se répètent", () =>
        {
            var reader = new PadReader();
            TimeSpan At(int ms) => TimeSpan.FromMilliseconds(ms);
            Assert(reader.Read(new(Pad.None), At(0)).Count == 0, "Nothing held");
            Assert(reader.Read(new(Pad.A), At(16)).SequenceEqual([Pad.A]) && reader.Read(new(Pad.A), At(32)).Count == 0, "A held counts once");
            Assert(reader.Read(new(Pad.None), At(48)).Count == 0 && reader.Read(new(Pad.A | Pad.B), At(64)).SequenceEqual([Pad.A, Pad.B]), "Pressed again, with B");
            // The cross held: once, then again after 400 ms, then every 110 ms.
            reader = new PadReader();
            var downs = new List<int>();
            for (var ms = 0; ms <= 700; ms += 10) if (reader.Read(new(Pad.Down), At(ms)).Contains(Pad.Down)) downs.Add(ms);
            Assert(downs.SequenceEqual([0, 400, 510, 620]), "Repeats: " + string.Join(", ", downs));
            // The stick past half way, its larger axis; under half, nothing.
            reader = new PadReader();
            Assert(reader.Read(new(Pad.None, .3, .4), At(0)).Count == 0 && reader.Read(new(Pad.None, .9, -.4), At(10)).SequenceEqual([Pad.Right]), "Stick right");
            Assert(reader.Read(new(Pad.None, .2, -.8), At(20)).SequenceEqual([Pad.Down]), "Stick turned down");
            Assert(reader.Read(new(Pad.Up, .2, -.8), At(30)).SequenceEqual([Pad.Up]), "The cross before the stick");
            // Back from another window with A still held: not pressed again.
            reader.Reset(new(Pad.A | Pad.Up));
            Assert(reader.Read(new(Pad.A | Pad.Up), At(2000)).Count == 0 && reader.Read(new(Pad.Up), At(5000)).Count == 0, "Reset keeps what is held");
            return Task.CompletedTask;
        });
        await test("Mode canapé : chaque bouton de la manette, dans la bibliothèque et dans le lecteur", () =>
        {
            Assert(Couch.For(Pad.A, playing: false) == Couch.Action.Select && Couch.For(Pad.A, playing: true) == Couch.Action.PlayPause, "A");
            Assert(Couch.For(Pad.B, false) == Couch.Action.Back && Couch.For(Pad.View, true) == Couch.Action.Back, "B and ⧉ go back");
            Assert(Couch.For(Pad.Y, false) == Couch.Action.Search && Couch.For(Pad.Y, true) == Couch.Action.Skip, "Y");
            Assert(Couch.For(Pad.X, true) == Couch.Action.Subtitles && Couch.For(Pad.X, false) is null && Couch.For(Pad.Menu, false) is null, "X and ☰");
            Assert(Couch.For(Pad.LeftShoulder, false) == Couch.Action.PreviousPage && Couch.For(Pad.RightShoulder, true) == Couch.Action.JumpForward, "Shoulders");
            Assert(Couch.For(Pad.Left, true) == Couch.Action.Left && Couch.For(Pad.None, false) is null, "Directions");
            // ☰ opens the player's menus; in one, A chooses, the shoulders go from menu to menu, the film is left alone.
            Assert(Couch.For(Pad.Menu, true, menu: false) == Couch.Action.Menus && Couch.For(Pad.Menu, true, menu: true) == Couch.Action.Menus && Couch.For(Pad.Menu, true) == Couch.Action.PlayPause, "☰ in the player");
            Assert(Couch.For(Pad.A, true, menu: true) == Couch.Action.Select && Couch.For(Pad.B, true, menu: true) == Couch.Action.Back && Couch.For(Pad.Up, true, menu: true) == Couch.Action.Up, "A menu open: A, B and the cross");
            Assert(Couch.For(Pad.LeftShoulder, true, menu: true) == Couch.Action.PreviousPage && Couch.For(Pad.RightShoulder, true, menu: true) == Couch.Action.NextPage, "A menu open: the shoulders");
            Assert(Couch.For(Pad.X, true, menu: true) is null && Couch.For(Pad.Y, true, menu: true) is null && Couch.For(Pad.A, true, menu: false) == Couch.Action.PlayPause, "A menu open: neither the subtitles nor the opening");
            Assert(Couch.For(Pad.Menu, false, menu: false) is null, "☰ in the library: nothing");
            // Windows' XInput: A and the cross's left, the stick past its dead zone; within it, still.
            Assert(Couch.FromXInput(0x1004, 0, 0) == new PadState(Pad.A | Pad.Left), "XInput buttons");
            Assert(Couch.FromXInput(0x0030, 32767, -32768) is { Buttons: Pad.Menu | Pad.View, StickX: 1, StickY: -1 } && Couch.FromXInput(0, 7000, -7000) is { StickX: 0, StickY: 0 }, "XInput stick");
            Assert(Couch.Title == "Mode canapé" && Couch.Keys.Contains("Retour arrière"), "French texts");
            return Task.CompletedTask;
        });
        await test("Mode canapé : chaque écran de la fenêtre est connu des flèches, dans l'ordre où il est dessiné (Windows)", () =>
        {
            var desktop = Path.Combine(TestSupport.Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory), "src", "Mira.Desktop");
            var drawn = Regex.Matches(File.ReadAllText(Path.Combine(desktop, "MainWindow.xaml")), "x:Name=\"(\\w+Overlay)\"([^>]*)>")
                .Select((x, at) => (Name: x.Groups[1].Value, Above: Regex.Match(x.Groups[2].Value, "Panel\\.ZIndex=\"(\\d+)\"") is { Success: true } z ? int.Parse(z.Groups[1].Value) : 0, At: at))
                .OrderByDescending(x => x.Above).ThenByDescending(x => x.At).Select(x => x.Name).ToList();
            var code = File.ReadAllText(Path.Combine(desktop, "MainWindow.Couch.cs"));
            List<string> Listed(string name) => [.. Regex.Match(code, $@"FrameworkElement\[\] {name} => \[([^\]]+)\]").Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)];
            var covers = Listed("Covers"); var pages = Listed("Pages");
            Assert(drawn.Count >= 16, "Screens read: " + string.Join(", ", drawn));
            Assert(!drawn.Except(covers.Concat(pages)).Any(), "Unknown to couch mode, whose arrows would go behind it: " + string.Join(", ", drawn.Except(covers.Concat(pages))));
            Assert(covers.SequenceEqual(drawn.Where(covers.Contains)) && pages.SequenceEqual(drawn.Where(pages.Contains)), "The topmost first: " + string.Join(", ", drawn));
            return Task.CompletedTask;
        });
    }
}
