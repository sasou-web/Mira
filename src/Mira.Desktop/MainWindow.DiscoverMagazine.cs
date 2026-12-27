using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.Discover;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// « Discover » as a magazine of the week (ogsas, maquette A « La une », 2026-12-10, /mnt/project-files/decouvrir-v2/):
// a heading with the week and its tabs (All, Movies, Shows, Anime), this week's pick in a large picture beside a saga to
// complete and the week's number one, the Top 10 the library lacks with its tall outlined ranks, a person in focus, the
// rows, what comes out across, the moods. Everything comes from Magazine.Issue (Core) for the tab chosen; a title opens
// in the same place as before (MainWindow.Discover.cs), Back returns to the page and its tab.
public partial class MainWindow
{
    private DiscoverKind _discoverKind = DiscoverKind.All;
    private bool _discoverKindsBuilt;
    private const double DiscoverSide = 400, DiscoverGap = 16, DiscoverLead = 440;

    /// <summary>The heading: « Discover », the week and what it was picked from, the tabs (built once, in the language of the time).</summary>
    private void ShowDiscoverHead(DiscoverPage? page)
    {
        DiscoverHead.Visibility = Visibility.Visible;
        DiscoverHeading.Text = Magazine.Title;
        DiscoverSubheading.Text = MyListShown ? MyListLine : page is null ? "" : Magazine.WeekOf(DiscoverToday) + "  ·  " + Magazine.PickedFrom(page.Films, page.Shows);
        // « My list » does not need TMDB: its choice, and the others to come back to, stay when Discover's page is out of reach.
        DiscoverKindsBox.Visibility = page is null && !MyListOffered ? Visibility.Collapsed : Visibility.Visible;
        if (_surpriseOpen is { } surprise) surprise.Visibility = page is null ? Visibility.Collapsed : Visibility.Visible;
        if (_discoverKindsBuilt) return;
        _discoverKindsBuilt = true;
        DiscoverHead.Children.Insert(1, SurpriseButton());
        _surpriseOpen!.Visibility = page is null ? Visibility.Collapsed : Visibility.Visible;
        foreach (var kind in Enum.GetValues<DiscoverKind>())
        {
            var choice = new ChoiceButton { Style = (Style)FindResource("PlayerSpeedChoice"), GroupName = "DiscoverKind", Content = Magazine.Kind(kind), MinWidth = 76, IsChecked = kind == _discoverKind, Tag = kind };
            choice.Checked += (_, _) =>
            {
                if (_discoverKind == kind && !_myListOpen) return;
                _discoverKind = kind; _myListOpen = false;
                if (_discoverTitle is not null) return;
                // From « My list » with Discover's page not read yet, or out of reach: asked now.
                if (_discover is null && _client is { } client) _ = LoadDiscoverAsync(client); else RenderDiscover();
                SmoothScroll.Jump(DiscoverScroll);
            };
            DiscoverKinds.Children.Add(choice);
        }
        ShowMyListChoice();
    }

    // The page is built once, and shown again as it is while what it was made from is the same: built at each visit (a
    // hundred cards, their words laid out, a fade per picture), it held Mira still for 200 ms in CI each time Discover was
    // chosen, twice in a row for who only passes by (2026-12-25).
    /// <summary>What the page kept was made from: what was read, the tab, the day, and whether « Get » and « Watch now » are there.</summary>
    private (DiscoverPage Page, DiscoverKind Kind, DateOnly Day, bool Get, bool Watch)? _magazineOf;
    /// <summary>Its blocks built so far, on screen or not (a title opened takes their place meanwhile), and those left to build.</summary>
    private readonly List<FrameworkElement> _magazine = [];
    private IEnumerator<FrameworkElement>? _magazineRest;
    /// <summary>The pictures that did not come (a server slow to answer, a network gone for a minute): asked again when the page is found again.</summary>
    private readonly List<(FrameworkElement Where, Func<Services.ImageCache, Task<bool>> Load)> _magazineMissing = [];
    /// <summary>The blocks below the first screen being built, one at a time (the harnesses wait for the last).</summary>
    private Task _magazineFilled = Task.CompletedTask;
    private int _magazineTurn;
    /// <summary>How many times the page was built, since Mira started (--smooth-check reads it).</summary>
    internal static int DiscoverPagesBuilt;

    private (DiscoverPage Page, DiscoverKind Kind, DateOnly Day, bool Get, bool Watch) MagazineOf(DiscoverPage page)
    {
        var get = _torlinkEnabled && _downloadsOffered && MayDownload;
        return (page, _discoverKind, DiscoverToday, get, get && WatchNowAvailable);
    }
    /// <summary>The page kept still says what it would if it were built now.</summary>
    private bool MagazineStands(DiscoverPage page) => _magazine.Count > 0 && _magazineOf is { } of && ReferenceEquals(of.Page, page) && of == MagazineOf(page);
    private void ForgetMagazine() { ++_magazineTurn; _magazineOf = null; _magazine.Clear(); _magazineRest = null; _magazineMissing.Clear(); }

    /// <summary>
    /// The page for the tab chosen: each block only when it has enough to stand. What the screen shows is built at once,
    /// the rest a block at a time once its rows have landed; all of it when the page comes back lower than its top.
    /// </summary>
    private void RenderMagazine(DiscoverPage page)
    {
        if (!MagazineStands(page))
        {
            ForgetMagazine(); DiscoverRows.Children.Clear();
            var issue = Magazine.Issue(page, _discoverKind, DiscoverToday);
            if (issue.Empty) { ShowEmptyTab(); return; }
            _magazineOf = MagazineOf(page); _magazineRest = Blocks(issue).GetEnumerator(); DiscoverPagesBuilt++;
        }
        DiscoverState.Visibility = Visibility.Collapsed;
        if (!DiscoverRows.Children.Cast<FrameworkElement>().SequenceEqual(_magazine))
        {
            DiscoverRows.Children.Clear();
            foreach (var block in _magazine) DiscoverRows.Children.Add(block);
        }
        var missing = _magazineMissing.ToArray(); _magazineMissing.Clear();
        foreach (var (where, load) in missing) _ = DiscoverPictureAsync(where, load);
        // This week's pick (480 with its margin) and the Top 10 (370) under the heading; a tall window shows the person in focus too.
        var first = _discoverOffset > 0 ? int.MaxValue : ActualHeight > 960 ? 3 : 2;
        while (_magazine.Count < first && BuildBlock()) { }
        _magazineFilled = FillMagazineAsync();
    }
    /// <summary>The next block of the page, at its bottom; false when there is none left.</summary>
    private bool BuildBlock()
    {
        if (_magazineRest is not { } rest) return false;
        using var timed = Services.FrameProbe.Time("Discover: a block");
        if (!rest.MoveNext()) { _magazineRest = null; return false; }
        _magazine.Add(rest.Current); DiscoverRows.Children.Add(rest.Current);
        return true;
    }
    /// <summary>The blocks below the first screen, stopped where they are when the page is left, and taken up again there.</summary>
    private async Task FillMagazineAsync()
    {
        var turn = ++_magazineTurn;
        if (_magazineRest is null) return;
        await Task.Delay(Motion.Reduced ? 1 : PageCrossing.Landed);
        // After the keys, the wheel and the frame waiting, each time.
        while (true)
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            if (turn != _magazineTurn || !DiscoverOpen || _discoverTitle is not null || MyListShown || !BuildBlock()) return;
            await Task.Delay(25);
        }
    }
    /// <summary>A picture of the page asked for (<paramref name="load"/> says whether it came).</summary>
    private async Task DiscoverPictureAsync(FrameworkElement where, Func<Services.ImageCache, Task<bool>> load)
    {
        if (_images is not { } images || await load(images)) return;
        if (ReferenceEquals(images, _images) && _magazine.Any(x => x.IsAncestorOf(where))) _magazineMissing.Add((where, load));
    }

    private void ShowEmptyTab()
    {
        DiscoverStateIcon.Kind = "compass";
        DiscoverStateTitle.Text = L("Rien ici pour l’instant", "Nothing here yet");
        DiscoverStateHint.Text = L("Les autres onglets ont des titres pour toi. Celui-ci se remplit avec ce que tu regardes.", "The other tabs have titles for you. This one fills up with what you watch.");
        DiscoverRetry.Visibility = Visibility.Collapsed; DiscoverState.Visibility = Visibility.Visible; DiscoverState.Margin = new Thickness(0, 64, 0, 40);
    }

    /// <summary>The page's blocks from its top, each built only when it is asked for.</summary>
    private IEnumerable<FrameworkElement> Blocks(DiscoverIssue issue)
    {
        if (Lead(issue) is { } lead) yield return lead;
        if (issue.Top.Count > 0) yield return TopTen(issue.Top);
        if (issue.Focus is { } focus) yield return Focus(focus);
        foreach (var row in issue.Rows) yield return DiscoverRowView(row.Title, row.Why, row.Titles);
        if (issue.Coming.Count > 0) yield return ComingSoon(issue.Coming);
        if (issue.Moods.Count > 0) yield return MoodRow(issue.Moods);
    }

    // ——— This week's pick, a saga to complete, the week's number one ———

    private FrameworkElement? Lead(DiscoverIssue issue)
    {
        var sides = new List<DiscoverTile>();
        if (issue.Saga is { } saga)
        {
            var tile = new DiscoverTile(saga.Backdrop, Magazine.SagaKicker, saga.Name, Magazine.SagaLine(saga), DiscoverSide);
            tile.Words.Children.Add(Progress(saga.Owned, saga.Out));
            tile.Click += (_, _) => _ = OpenSagaAsync(saga);
            sides.Add(tile);
        }
        if (issue.Trending is { } trending)
        {
            var tile = new DiscoverTile(trending.Title.Backdrop, Magazine.TrendingKicker, trending.Title.Name, trending.Why, DiscoverSide);
            tile.Click += (_, _) => _ = OpenDiscoveredAsync(trending.Title, Magazine.TopRow, Magazine.TopWhy, issue.Top.Count > 0 ? issue.Top : [trending.Title]);
            sides.Add(tile);
        }
        if (issue.Pick is null && sides.Count == 0) return null;
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 40) };
        if (issue.Pick is not { } pick)
        {
            // No pick: the two cards side by side, as tall as one.
            for (var i = 0; i < sides.Count; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                sides[i].Height = (DiscoverLead - DiscoverGap) / 2; sides[i].Margin = new Thickness(i == 0 ? 0 : DiscoverGap / 2, 0, i == sides.Count - 1 ? 0 : DiscoverGap / 2, 0);
                Grid.SetColumn(sides[i], i); grid.Children.Add(sides[i]);
            }
            Load(sides);
            return grid;
        }
        // As tall as the pick: the two cards' pictures (16:9) asked for more, and went over it by 13 px on each side.
        grid.Height = DiscoverLead;
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        var feature = Feature(pick);
        grid.Children.Add(feature);
        if (sides.Count > 0)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MaxWidth = DiscoverSide + DiscoverGap });
            var column = new Grid { Margin = new Thickness(DiscoverGap, 0, 0, 0) };
            for (var i = 0; i < sides.Count; i++)
            {
                column.RowDefinitions.Add(new RowDefinition());
                sides[i].Margin = new Thickness(0, i == 0 ? 0 : DiscoverGap / 2, 0, i == sides.Count - 1 ? 0 : DiscoverGap / 2);
                Grid.SetRow(sides[i], i); column.Children.Add(sides[i]);
            }
            Grid.SetColumn(column, 1); grid.Children.Add(column);
        }
        Load(sides);
        return grid;
    }

    private void Load(IEnumerable<DiscoverTile> tiles) { foreach (var tile in tiles) _ = DiscoverPictureAsync(tile, tile.LoadImageAsync); }

    /// <summary>The pieces of a saga: those the library has lit, the others dim.</summary>
    private static FrameworkElement Progress(int owned, int total)
    {
        var bar = new UniformGrid { Rows = 1, Width = Math.Min(10, total) * 50, Height = 4, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        for (var i = 0; i < Math.Min(10, total); i++)
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 4, 0), Background = i < owned ? Palette.Get("Text") : Palette.Get("HairlineStrong") });
        return bar;
    }

    /// <summary>
    /// This week's pick: its backdrop large, why it was chosen, its name, its facts and summary, « Get », « Watch now », the
    /// trailer and « More info »; its length, genres and trailer once TMDB answered.
    /// </summary>
    private FrameworkElement Feature(DiscoverPick pick)
    {
        var title = pick.Title;
        var radius = (CornerRadius)FindResource("RadiusCard");
        radius = new CornerRadius(radius.TopLeft + 6);
        var image = new Image { Stretch = Stretch.UniformToFill, Opacity = 0, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var picture = new Grid();
        picture.Children.Add(image); picture.Children.Add(DiscoverTile.Shade());
        var root = new Grid { Height = DiscoverLead };
        root.Children.Add(new Squircle { CornerRadius = radius, Background = Palette.Get("Raised") });
        root.Children.Add(new Squircle { CornerRadius = radius, ClipContent = true, Child = picture });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(32, 0, 32, 32) };
        var kicker = new StackPanel { Orientation = Orientation.Horizontal };
        kicker.Children.Add(new Icon { Kind = "compass", Width = 15, Height = 15, Foreground = Palette.Get("TextSecondary"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        kicker.Children.Add(DiscoverTile.Kicker(Magazine.PickKicker + "  ·  " + pick.Why));
        words.Children.Add(kicker);
        words.Children.Add(new TextBlock { Text = title.Name, FontSize = 56, LineHeight = 60, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("Text"), TextWrapping = TextWrapping.Wrap, MaxHeight = 124, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 12, 0, 12) });
        var facts = new TextBlock { Text = Discovery.Facts(title, null, DiscoverToday), FontSize = 14, Foreground = Palette.Get("TextSecondary"), TextTrimming = TextTrimming.CharacterEllipsis };
        words.Children.Add(facts);
        if (title.Overview is { Length: > 0 } overview)
            words.Children.Add(new TextBlock { Text = overview, FontSize = 16, LineHeight = 24, Foreground = Palette.Get("TextBody"), TextWrapping = TextWrapping.Wrap, MaxHeight = 48, TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(0, 12, 0, 0), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left });
        // The words in a column easy to read; the buttons have the whole picture (in French, « Plus d’infos » alone went on a
        // second line, even at 1440: Dell, 2026-12-27).
        foreach (var line in words.Children.OfType<FrameworkElement>()) { line.MaxWidth = Math.Min(line.MaxWidth, 640); line.HorizontalAlignment = HorizontalAlignment.Left; }
        // On a narrow window the buttons go on a second line instead of « More info » cut at the picture's edge (recette W-a,
        // the Dell, 2026-12-19: cut at 1,000 units wide and less).
        var actions = new WrapPanel { Margin = new Thickness(0, 24, 0, -8) };
        DiscoverDetail? detail = null;
        var downloads = _torlinkEnabled && _downloadsOffered && MayDownload;
        if (downloads)
        {
            var get = ActionButton("Primary", "download", L("Obtenir", "Get"));
            get.Click += async (_, _) => await GetDiscoveredAsync(title);
            actions.Children.Add(get);
            if (WatchNowAvailable && !title.Show)
            {
                var watch = ActionButton("PlayerPill", "play", L("Regarder maintenant", "Watch now"));
                watch.ToolTip = L("Lu pendant qu’il arrive sur le PC de Jellyfin", "Plays while it arrives on Jellyfin’s PC");
                watch.Click += async (_, _) => { if (MayDownload && WatchNowAvailable) await WatchNowAsync(Discovery.WatchTarget(title, detail)); };
                actions.Children.Add(watch);
            }
        }
        var trailer = ActionButton("PlayerPill", "trailer", L("Bande-annonce", "Trailer"));
        trailer.ToolTip = L("S’ouvre sur YouTube, dans ton navigateur", "Opens YouTube in your browser");
        trailer.Visibility = Visibility.Collapsed;
        trailer.Click += (_, _) => { if (Discovery.TrailerLink(detail?.Trailer) is { } link) OpenWebPage(link.AbsoluteUri); };
        actions.Children.Add(trailer);
        var more = ActionButton("PlayerPill", "info", L("Plus d’infos", "More info"));
        more.Click += (_, _) =>
        {
            var row = _discover?.Page.Rows.FirstOrDefault(r => r.Titles.Any(x => x.Key == title.Key));
            _ = OpenDiscoveredAsync(title, row?.Title ?? pick.Why, row?.Why ?? "", row?.Titles ?? [title]);
        };
        actions.Children.Add(more);
        foreach (var button in actions.Children.OfType<Button>()) button.Margin = new Thickness(0, 0, 12, 8);
        words.Children.Add(actions);
        root.Children.Add(words);
        _ = DiscoverPictureAsync(root, images => LoadPictureAsync(images, image, title.Backdrop, 1280));
        if (_client is { } client) _ = LoadAsync(client);
        return root;

        async Task LoadAsync(JellyfinClient client)
        {
            try { detail = await DiscoverLoader.DetailAsync(client, title.Id, _connectionLifetime.Token, title.Show); }
            catch (Exception ex) when (ex is OperationCanceledException || IsExpected(ex) || ex is System.Text.Json.JsonException) { return; }
            if (!ReferenceEquals(client, _client)) return;
            facts.Text = Discovery.Facts(title, detail, DiscoverToday);
            trailer.Visibility = Discovery.TrailerLink(detail?.Trailer) is null ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private static async Task<bool> LoadPictureAsync(Services.ImageCache images, Image image, string? file, int width)
    {
        var bitmap = await images.TmdbAsync(file, width, first: true);
        if (bitmap is null) return file is not { Length: > 0 };
        image.Source = bitmap; Motion.Arrive(image);
        return true;
    }

    /// <summary>A button of a picture's actions: « Get » solid, the others glass over the picture.</summary>
    private Button ActionButton(string style, string icon, string text)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new Icon { Kind = icon, Width = 17, Height = 17, Margin = new Thickness(0, 0, 8, 0) });
        content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return new Button { Style = (Style)FindResource(style), Padding = new Thickness(style == "Primary" ? 24 : 20, 12, style == "Primary" ? 24 : 20, 12), Margin = new Thickness(0, 0, 12, 0), Content = content };
    }

    // ——— The Top 10 ———

    /// <summary>« Top 10 you don’t have »: each poster after its rank, tall and outlined, which it covers a little.</summary>
    private FrameworkElement TopTen(IReadOnlyList<DiscoverTitle> top)
    {
        var row = Shelf();
        row.Title.Inlines.Clear();
        row.Title.Inlines.Add(new Run(Magazine.TopRow));
        row.Title.Inlines.Add(new Run("   " + Magazine.TopWhy) { FontSize = 14, Foreground = Palette.Get("Muted") });
        var today = DiscoverToday;
        for (var i = 0; i < top.Count; i++)
        {
            var title = top[i];
            var rank = new OutlinedNumber(i + 1) { Height = DiscoverCard.Width2 * 1.5 - 8, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(i == 0 ? 0 : 8, 0, -16, 0) };
            var card = new DiscoverCard(title, Magazine.CardLine(title, today));
            card.Click += (_, _) => _ = OpenDiscoveredAsync(title, Magazine.TopRow, Magazine.TopWhy, top);
            var pair = new StackPanel { Orientation = Orientation.Horizontal };
            pair.Children.Add(rank); pair.Children.Add(card);
            row.Cards.Children.Add(pair);
            _ = DiscoverPictureAsync(card, card.LoadImageAsync);
        }
        return row.Section;
    }

    // ——— The person in focus ———

    /// <summary>The person the library has most films of: their face (Jellyfin's picture, else their initials), their films it lacks.</summary>
    private FrameworkElement Focus(DiscoverFocus focus)
    {
        var person = focus.Person;
        var panel = new Grid();
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        panel.ColumnDefinitions.Add(new ColumnDefinition());
        var frame = new Squircle { CornerRadius = new CornerRadius(22), Background = Palette.Get("Inset"), BorderBrush = Palette.Get("Line"), BorderThickness = new Thickness(1), Padding = new Thickness(32, 32, 20, 32), Margin = new Thickness(0, 0, 0, 40), Child = panel };
        var about = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 32, 0) };
        var face = new Grid { Width = 104, Height = 104, HorizontalAlignment = HorizontalAlignment.Left };
        face.Children.Add(new System.Windows.Shapes.Ellipse { Fill = Palette.Get("Raised"), Stroke = Palette.Get("Line"), StrokeThickness = 1 });
        face.Children.Add(new TextBlock { Text = Catalog.Initials(person.Name), FontSize = 32, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("Muted"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        var photo = new System.Windows.Shapes.Ellipse { Opacity = 0 };
        face.Children.Add(photo);
        about.Children.Add(face);
        var kicker = DiscoverTile.Kicker(Magazine.FocusKicker(person), 12); kicker.Margin = new Thickness(0, 20, 0, 0);
        about.Children.Add(kicker);
        about.Children.Add(new TextBlock { Text = person.Name, FontSize = 32, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("Text"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
        about.Children.Add(new TextBlock { Text = Magazine.FocusLine(focus), FontSize = 14, LineHeight = 20, Foreground = Palette.Get("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(about);
        var cards = new StackPanel { Orientation = Orientation.Horizontal };
        Accessible.SetArrowKeys(cards, true);
        var scroll = new ScrollViewer { Style = (Style)FindResource(typeof(ScrollViewer)), HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = cards, VerticalAlignment = VerticalAlignment.Center };
        var today = DiscoverToday;
        var row = Discovery.PersonRow(person.Name); var why = Discovery.PersonWhy(person.Owned, person.Director);
        foreach (var title in focus.Titles)
        {
            var card = new DiscoverCard(title, Magazine.CardLine(title, today));
            card.Click += (_, _) => _ = OpenDiscoveredAsync(title, row, why, focus.Titles);
            cards.Children.Add(card);
            _ = DiscoverPictureAsync(card, card.LoadImageAsync);
        }
        Grid.SetColumn(scroll, 1); panel.Children.Add(scroll);
        if (person is { JellyfinId: { Length: > 0 } id, Photo: { Length: > 0 } tag }) _ = DiscoverPictureAsync(frame, images => LoadFaceAsync(images, photo, id, tag));
        return frame;
    }

    private static async Task<bool> LoadFaceAsync(Services.ImageCache images, System.Windows.Shapes.Ellipse photo, string id, string tag)
    {
        var bitmap = await images.GetAsync(new MediaItem { Id = id, Type = "Person", ImageTags = new() { ["Primary"] = tag } }, false, images.Pixels(104));
        if (bitmap is null) return false;
        photo.Fill = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
        Motion.Arrive(photo);
        return true;
    }

    // ——— What comes out, the moods ———

    /// <summary>« Coming soon »: pictures across with their date in a badge, why under each.</summary>
    private FrameworkElement ComingSoon(IReadOnlyList<DiscoverPick> coming)
    {
        var row = Shelf();
        row.Title.Inlines.Clear();
        row.Title.Inlines.Add(new Run(Magazine.ComingRow));
        row.Title.Inlines.Add(new Run("   " + Magazine.ComingWhy) { FontSize = 14, Foreground = Palette.Get("Muted") });
        const double width = 400;
        var titles = coming.Select(x => x.Title).ToList();
        foreach (var pick in coming)
        {
            var tile = new DiscoverTile(pick.Title.Backdrop, "", "", null, width) { Width = width, Height = 225 };
            tile.Words.Children.Clear();
            var badge = new Border
            {
                Background = Palette.Get("Text"), CornerRadius = new CornerRadius(7), Padding = new Thickness(8, 4, 8, 4), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12),
                Child = new TextBlock { Text = Magazine.Badge(pick.Title), FontSize = 12, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("OnAccent") }
            };
            ((Grid)tile.Content).Children.Add(badge);
            var item = new StackPanel { Width = width, Margin = new Thickness(0, 0, 16, 4) };
            item.Children.Add(tile);
            item.Children.Add(new TextBlock { Text = pick.Title.Name, FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Palette.Get("Text"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 12, 0, 0) });
            item.Children.Add(new TextBlock { Text = pick.Why, FontSize = 12, Foreground = Palette.Get("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0) });
            System.Windows.Automation.AutomationProperties.SetName(tile, $"{pick.Title.Name}, {Discovery.Coming(pick.Title)}, {pick.Why}");
            tile.Click += (_, _) => _ = OpenDiscoveredAsync(pick.Title, Magazine.ComingRow, Magazine.ComingWhy, titles);
            row.Cards.Children.Add(item);
            _ = DiscoverPictureAsync(tile, tile.LoadImageAsync);
        }
        return row.Section;
    }

    /// <summary>« Pick a mood »: a picture of each mood (one the page above does not show), its name and how many titles; a click opens its films.</summary>
    private FrameworkElement MoodRow(IReadOnlyList<DiscoverMood> moods)
    {
        var row = Shelf();
        row.Title.Text = Magazine.MoodRow;
        const double width = 300;
        foreach (var mood in moods)
        {
            var first = mood.Cover ?? mood.Titles.FirstOrDefault(x => x.Backdrop is not null) ?? mood.Titles[0];
            var tile = new DiscoverTile(first.Backdrop, "", mood.Name, Magazine.MoodCount(mood), width, nameSize: 18) { Width = width, Height = 150, Margin = new Thickness(0, 0, 16, 4) };
            tile.Click += (_, _) => _ = OpenDiscoveredAsync(first, mood.Name, Magazine.MoodCount(mood), mood.Titles);
            row.Cards.Children.Add(tile);
            _ = DiscoverPictureAsync(tile, tile.LoadImageAsync);
        }
        return row.Section;
    }

    /// <summary>A saga's card: its first missing part, the other parts the library lacks as its row.</summary>
    private Task OpenSagaAsync(DiscoverSagaCard saga)
    {
        var row = _discover?.Page.Rows.FirstOrDefault(x => x.Key == "sagas");
        var titles = row?.Titles.Any(x => x.Key == saga.Next.Key) == true ? row.Titles : [saga.Next];
        return OpenDiscoveredAsync(saga.Next, Magazine.NextIn(saga.Name), Magazine.SagaLine(saga), titles);
    }
}
