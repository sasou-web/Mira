using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mira.Core;
using Mira.Core.Discover;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// « Discover » as « La une » (24-discover…) in the public gallery: a page made here from fictional titles (no server,
    /// no TMDB: the pictures stay the cards' plain fill), every block of it, a tab, and a title opened. Checks that each block
    /// shows, that a tab keeps only its titles and that the Top 10 has its ranks.
    /// </summary>
    private async Task<string> CheckDiscoverGalleryAsync(string output)
    {
        var today = DiscoverToday;
        var key = 0;
        DiscoverTitle T(string name, int year, double rating = 7.8, bool show = false, bool anime = false, int days = 0) =>
            new(++key, name, null, days > 0 ? today.AddDays(days) : new DateOnly(year, 6, 1), $"{name}: a fictional summary written for the gallery, two lines long at most, as TMDB’s are.",
                "/p.jpg", "/b.jpg", rating, 4000 + key, 100 - key, anime ? [16] : [18], anime ? "ja" : "en", show);
        var pick = T("The Lighthouse Keeper", 2022, 8.1);
        var focusPerson = new DiscoverPerson("Alex Martin", null, 1, 6, true);
        var focus = new[] { T("Northern Lights", 2001, 8.5), T("The Paper Boat", 2023, 7.4), T("Summer Rain", 2013, 7.7), T("A Quiet Harbour", 1995, 7.9), T("The Last Ferry", 2019, 7.2) };
        var top = new[] { T("Wild Machine", 2024, 8.3), T("Flow of Cats", 2024, 8.2), T("Arrival Hall", 2016, 7.6), T("Boots and Wishes", 2022, 8.2), T("Night Drive", 2014, 7.7),
            T("Moon Garden", 2023, 7.8), T("Glass City", 2021, 7.1, show: true), T("Iron Valley", 2020, 7.3), T("The Kite", 2018, 7.0), T("Ember Road", 2022, 7.5) };
        var because = new[] { T("Paper Moon", 2015), T("Old Town", 2012), T("Riverbank", 2019), T("Cloud Atlas Bay", 2010), T("Small Hours", 2021) };
        var anime = new[] { T("Frost Mage", 2023, 8.8, show: true, anime: true), T("Blue Orchestra", 2022, 8.1, show: true, anime: true), T("Spirit Rail", 2021, 8.0, show: true, anime: true), T("Tidal Hearts", 2020, 7.9, show: true, anime: true) };
        var sagaNext = T("Across the Lines", 2023, 8.4);
        var coming = new[] { new DiscoverPick(T("Northern Lights II", 0, days: 8), Magazine.By(focusPerson)), new DiscoverPick(T("Beyond the Lines", 0, days: 30), Magazine.NextIn("Lines")),
            new DiscoverPick(T("Harbour Nights", 0, days: 44), Magazine.InCinemas), new DiscoverPick(T("Wolf Song", 0, days: 64), Magazine.InCinemas) };
        var moods = Magazine.Moods.Select(m => new DiscoverMood(m.Key, m.Name, Enumerable.Range(0, 12).Select(i => T($"{m.Name} {i + 1}", 2010 + i)).ToList())).ToList();
        var rows = new List<DiscoverRow>
        {
            new(DiscoverReason.Person, "person:Alex Martin", Discovery.PersonRow(focusPerson.Name), Discovery.PersonWhy(6, true), focus) { Person = focusPerson },
            new(DiscoverReason.Because, "because:1", Magazine.Because("Night Train"), "", because),
            new(DiscoverReason.Genre, "anime", Magazine.AnimeRow, Magazine.AnimeWhy, anime),
            new(DiscoverReason.Coming, "coming", Magazine.ComingRow, Magazine.ComingWhy, [.. coming.Select(x => x.Title)]),
        };
        var page = new DiscoverPage(pick, Magazine.By(focusPerson), rows, new HashSet<int>())
        {
            Picks = [new(pick, Magazine.By(focusPerson))], Sagas = [new DiscoverSagaCard(1, "The Lines Collection", 2, 3, sagaNext, "/b.jpg")], Trending = top,
            Coming = coming, Moods = moods, Films = 142, Shows = 38, Genre = ("Drama", 18),
        };
        var was = _demo;
        using var stand = new JellyfinClient(new Connection("http://127.0.0.1:9/", "gallery", "Alex", "", "gallery"));
        try
        {
            _demo = false;
            _discover = (stand, page, DateTimeOffset.UtcNow); _discoverTitle = null; _discoverKind = DiscoverKind.All;
            foreach (var choice in DiscoverKinds.Children.OfType<RadioButton>()) choice.IsChecked = Equals(choice.Tag, DiscoverKind.All);
            DiscoverOverlay.Visibility = Visibility.Visible; DiscoverOverlay.Opacity = 1; DiscoverOverlay.IsHitTestVisible = true;
            Width = 1440; Height = 900;
            RenderDiscover(); await _magazineFilled; SmoothScroll.Jump(DiscoverScroll); UpdateLayout();
            await CaptureAsync(output, "24-discover");
            var blocks = DiscoverRows.Children.Count;
            var ranks = Descendants<OutlinedNumber>(DiscoverRows).Count();
            if (blocks < 6 || ranks != 10 || DiscoverHead.Visibility != Visibility.Visible)
                throw new InvalidOperationException($"Discover shows {blocks} blocks and {ranks} ranks (6 and 10 expected), heading {DiscoverHead.Visibility}.");
            // Every button the week's pick can have, on one line where the picture has room for them (Dell, 2026-12-27).
            await AtAnySizeAsync(async () =>
            {
                Width = 1440; Height = 900; await AtRestAsync();
                var row = Descendants<WrapPanel>(DiscoverRows).First(x => x.Children.OfType<Button>().Any(b => Accessible.ContentText(b.Content) == L("Plus d’infos", "More info")));
                row.Children.Insert(0, ActionButton("PlayerPill", "play", L("Regarder maintenant", "Watch now"))); row.Children.Insert(0, ActionButton("Primary", "download", L("Obtenir", "Get")));
                foreach (var button in row.Children.OfType<Button>()) { button.Visibility = Visibility.Visible; button.Margin = new Thickness(0, 0, 12, 8); }
                await CaptureAsync(output, "24-discover-pick"); UpdateLayout();
                if (row.Children.OfType<Button>().Select(x => Math.Round(x.TranslatePoint(new Point(), row).Y)).Distinct().Count() > 1)
                    throw new InvalidOperationException($"The week's pick shows its {row.Children.Count} buttons on more than one line at 1440: {row.ActualWidth:0} px.");
                // The two cards beside the pick no taller than it once their pictures are there (466 px for its 440), and the tabs
                // as far as the cards, 48 px short of them before, and under the window's buttons (ogsas's PC, 2026-12-24).
                var lead = (Grid)DiscoverRows.Children[0]; var sides = Descendants<DiscoverTile>(lead).ToList();
                foreach (var image in sides.SelectMany(x => Descendants<Image>(x))) image.Source = new WriteableBitmap(1280, 720, 96, 96, PixelFormats.Bgr32, null);
                await AtRestAsync();
                Rect In(FrameworkElement x, Visual page) => x.TransformToAncestor(page).TransformBounds(new Rect(x.RenderSize));
                Rect week = In((FrameworkElement)lead.Children[0], lead), beside = sides.Select(x => In(x, lead)).Aggregate(Rect.Union);
                if (sides.Count != 2 || Math.Abs(week.Top - beside.Top) > 1 || Math.Abs(week.Bottom - beside.Bottom) > 1)
                    throw new InvalidOperationException($"The week's pick goes from {week.Top:0.#} to {week.Bottom:0.#}, the {sides.Count} cards beside it from {beside.Top:0.#} to {beside.Bottom:0.#}.");
                Rect tabs = In(DiscoverKindsBox, this), page = In(DiscoverRows, this), buttons = In(MaximizeButton, this);
                if (Math.Abs(tabs.Right - page.Right) > 1 || tabs.Top < buttons.Bottom)
                    throw new InvalidOperationException($"Discover's tabs end at {tabs.Right:0.#} from {tabs.Top:0.#} down, its cards at {page.Right:0.#}, the window's buttons at {buttons.Bottom:0.#}.");
                // The line under a side's name, whole in Mira's smallest window (cut by 2 px in English there).
                Width = 960; Height = 600; await AtRestAsync(); await CaptureAsync(output, "24-discover-small"); UpdateLayout();
                var said = Descendants<TextBlock>(DiscoverRows).First(x => x.Text == Magazine.TrendingSide);
                var all = new TextBlock { Text = said.Text, FontSize = said.FontSize, FontWeight = said.FontWeight, FontFamily = said.FontFamily, LineHeight = said.LineHeight, TextWrapping = said.TextWrapping };
                all.Measure(new Size(said.TextWrapping == TextWrapping.NoWrap ? double.PositiveInfinity : said.ActualWidth, double.PositiveInfinity));
                if (all.DesiredSize.Height > said.ActualHeight + 1 || all.DesiredSize.Width > said.ActualWidth + 1)
                    throw new InvalidOperationException($"« {said.Text} » is cut at 960 × 600: {said.ActualWidth:0.#} × {said.ActualHeight:0.#} px for {all.DesiredSize.Width:0.#} × {all.DesiredSize.Height:0.#}.");
            });
            RenderDiscover(); await _magazineFilled; UpdateLayout();
            DiscoverScroll.UpdateLayout(); SmoothScroll.Jump(DiscoverScroll, 860); UpdateLayout();
            await CaptureAsync(output, "24-discover-more");
            SmoothScroll.Jump(DiscoverScroll, 1720); UpdateLayout();
            await CaptureAsync(output, "24-discover-end");
            // Anime: only its titles (the Top 10 and the moods leave, too thin or films).
            DiscoverKinds.Children.OfType<RadioButton>().First(x => Equals(x.Tag, DiscoverKind.Anime)).IsChecked = true; await _magazineFilled; UpdateLayout();
            await CaptureAsync(output, "24-discover-anime");
            var animeBlocks = DiscoverRows.Children.Count;
            DiscoverKinds.Children.OfType<RadioButton>().First(x => Equals(x.Tag, DiscoverKind.All)).IsChecked = true; await _magazineFilled; UpdateLayout();
            await OpenDiscoveredAsync(top[0], Magazine.TopRow, Magazine.TopWhy, top); UpdateLayout();
            await CaptureAsync(output, "24-discover-title");
            List<string> pale = []; await CheckButtonsShadeAsync(DiscoverHero, "a title of Discover", pale); if (pale.Count > 0) throw new InvalidOperationException(string.Join(" ", pale));
            if (DiscoverHead.Visibility == Visibility.Visible || DiscoverHero.Visibility != Visibility.Visible) throw new InvalidOperationException("A title opened from Discover keeps the page's heading.");
            await BackToDiscoverAsync();
            // « Surprise me »: the draw while it lasts, the title drawn, another one (the earlier draws appear), back to the page.
            _surpriseRefused = [];
            var drawing = OpenSurpriseAsync();
            await Task.Delay(450); UpdateLayout();
            // The wall: each title of the draw once (ogsas, 2026-12-21: a poster twice side by side), one seat kept for the drawn one.
            var seats = _surpriseSeating?.Seats.Select(x => x?.Title.Key).ToList() ?? [];
            if (seats.Count != SurpriseWall.Most || seats.Distinct().Count() != seats.Count || _surpriseWall?.Children.Count != seats.Count)
                throw new InvalidOperationException($"Surprise me's wall shows {_surpriseWall?.Children.Count} posters, {seats.Distinct().Count()} titles of {seats.Count}.");
            await CaptureAsync(output, "24-discover-surprise-draw");
            await drawing; UpdateLayout();
            await Task.Delay(300);
            await CaptureAsync(output, "24-discover-surprise");
            if (_surpriseShown is not { } first || _surpriseResult?.Visibility != Visibility.Visible) throw new InvalidOperationException("Surprise me drew nothing.");
            await DrawSurpriseAsync(); UpdateLayout();
            await Task.Delay(300);
            await CaptureAsync(output, "24-discover-surprise-again");
            if (_surpriseShown?.Title.Key == first.Title.Key || _surpriseEarlier.Count != 2) throw new InvalidOperationException($"Another one drew {_surpriseShown?.Title.Name} after {first.Title.Name}, {_surpriseEarlier.Count} earlier draws.");
            await CloseSurpriseAsync();
            if (SurpriseOpen) throw new InvalidOperationException("Surprise me stays open.");
            var tabs = await CheckTabsHideLibraryAsync(stand, output);
            return $"24-discover: {blocks} blocks, {ranks} ranks; Anime tab {animeBlocks} blocks; a title opened and back; surprise {first.Title.Name} then {_surpriseEarlier[^1].Title.Name}; {tabs}";
        }
        finally
        {
            DiscoverOverlay.Visibility = Visibility.Collapsed; SurpriseLayer.Visibility = Visibility.Collapsed; _discover = null; _discoverTitle = null; _surpriseRefused = null; _demo = was;
        }
    }

    /// <summary>
    /// From Home to Discover, to Downloads, and back to Films: no frame may draw the library's page through a page that
    /// comes or goes over it (« for one frame, we see Home », ogsas, 2026-12-22). The page faded in as before comes first:
    /// the frames counted must see it. The first frame of each, as Mira draws it (24-tabs-…): a proof free of the screen.
    /// </summary>
    private async Task<string> CheckTabsHideLibraryAsync(JellyfinClient stand, string output)
    {
        var through = 0; var frames = 0; RenderTargetBitmap? first = null;
        RenderTargetBitmap Picture()
        {
            var visual = (FrameworkElement)Content; var backdrop = new DrawingVisual();
            using (var context = backdrop.RenderOpen()) context.DrawRectangle(Background, null, new Rect(0, 0, visual.ActualWidth, visual.ActualHeight));
            var bitmap = new RenderTargetBitmap((int)visual.ActualWidth, (int)visual.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(backdrop); bitmap.Render(visual);
            return bitmap;
        }
        void Frame(object? sender, EventArgs e)
        {
            if (++frames == 1) first = Picture();
            if (LibraryShell.Opacity > 0 && FullPages.Any(x => x.IsVisible && x.Opacity < .995)) through++;
        }
        async Task<int> Seen(string name, Func<Task> go)
        {
            through = frames = 0; first = null; CompositionTarget.Rendering += Frame;
            try
            {
                await go(); await Task.Delay(500);
                // The rows' clock moves at most 20 ms a frame: longer than their 390 ms on a runner that draws few frames.
                for (var i = 0; i < 100 && _crossingRows.Count > 0; i++) await Task.Delay(50);
            }
            finally { CompositionTarget.Rendering -= Frame; }
            if (first is null) throw new InvalidOperationException($"No frame drawn: {name}.");
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(first));
            using (var file = File.Create(Path.Combine(output, $"24-tabs-{name}.png"))) png.Save(file);
            return through;
        }
        var (client, demo, reduced) = (_client, _demo, Motion.Chosen);
        try
        {
            _client = stand; Motion.Chosen = false;
            // A first row that moves on its own (the empty page's reveal) is left alone, and the next ones rise from the first rank.
            StopCrossing();
            var rows = Enumerable.Range(0, 3).Select(_ => new Border { Height = 40 }).ToList(); var stack = new StackPanel(); foreach (var row in rows) stack.Children.Add(row);
            stack.Measure(new Size(200, 400)); stack.Arrange(new Rect(0, 0, 200, 400));
            var own = new TranslateTransform(0, 12); rows[0].RenderTransform = own;
            var ranks = LowerRows(rows, stack, 400).Select(x => x.Rank).ToList(); var alone = ReferenceEquals(rows[0].RenderTransform, own); PutRowsBack();
            if (!ranks.SequenceEqual([1, 2]) || !alone || !ReferenceEquals(rows[0].RenderTransform, own)) throw new InvalidOperationException($"A row that moves on its own: the others ranked {string.Join(", ", ranks)}, left alone {alone}.");
            void Home() { foreach (var page in FullPages) Motion.Hide(page); _demo = true; _catalog.View = "home"; RenderLibrary(); UpdateLayout(); }
            Home(); await Task.Delay(200);
            if (await Seen("old-fade", () => { Motion.Reveal(DiscoverOverlay, Motion.Slow, 10); return Task.CompletedTask; }) == 0) throw new InvalidOperationException($"A page faded in over Home is not seen ({frames} frames): the check sees nothing.");
            Home(); await Task.Delay(200);
            _demo = false;
            var open = await Seen("discover", ShowDiscoverAsync);
            if (!DiscoverOpen || DiscoverRows.Children.Count == 0 || _crossingRows.Count > 0)
                throw new InvalidOperationException($"Discover opened from the rail: shown {DiscoverOpen}, {DiscoverRows.Children.Count} blocks, {_crossingRows.Count} rows not back in place ({frames} frames).");
            var downloads = await Seen("downloads", () => { if (ShowFullPage(TorLinkOverlay)) RaiseFullPage(TorLinkOverlay, TorLinkOverlay, [TorLinkBody]); return Task.CompletedTask; });
            if (!TorLinkOverlay.IsVisible || DiscoverOverlay.IsVisible) throw new InvalidOperationException("Downloads does not take Discover's place.");
            _demo = true;
            var films = await Seen("films", () => GoToPageAsync("Movie"));
            if (!LibraryOnScreen || TorLinkOverlay.IsVisible || LibraryShell.Opacity < 1 || LibraryScroll.Opacity < 1) throw new InvalidOperationException("Films does not take Downloads' place.");
            if (open + downloads + films > 0) throw new InvalidOperationException($"The library shows through a page: {open} frames to Discover, {downloads} to Downloads, {films} back to Films.");
            Home();
            return "Discover, Downloads and Films in each other's place, the library never seen through";
        }
        finally { (_client, _demo, Motion.Chosen) = (client, demo, reduced); foreach (var page in FullPages) Motion.Hide(page); }
    }
}
