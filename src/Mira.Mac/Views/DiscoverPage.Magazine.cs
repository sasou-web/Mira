using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Core.Discover;
using Mira.Core.TorLink;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

// « Discover » as a magazine of the week, as on Windows (MainWindow.DiscoverMagazine.cs; ogsas, maquette A « La une »,
// 2026-12-10): a heading with the week and its tabs (All, Movies, Shows, Anime), this week's pick in a large picture beside
// a saga to complete and the week's number one, the Top 10 the library lacks with its tall outlined ranks, a person in
// focus, the rows, what comes out across, the moods. Everything comes from Magazine.Issue (Core) for the tab chosen; a
// title opens at the top of the page as before, Back returns to the page and its tab.
public sealed partial class DiscoverPage
{
    private DiscoverKind _kind = DiscoverKind.All;
    private DiscoverIssue? _issue;
    private const double Side = 400, Gap = 16, Lead = 440, Edge = 56;
    private readonly DockPanel _head = new() { IsVisible = false };
    private readonly TextBlock _heading = new() { FontSize = 32, FontWeight = FontWeight.ExtraBold, Text = Magazine.Title };
    private readonly TextBlock _subheading = new() { FontSize = 13, Foreground = Ui.Muted, Margin = new Thickness(0, 4, 24, 0), TextWrapping = TextWrapping.Wrap };
    private Squircle? _kinds;
    private ChoiceTrack? _track;
    private readonly List<Button> _chips = [];
    private Button? _pickGet, _pickTrailer;
    private string? _pickName;

    /// <summary>For the self-check: the tab shown, and to choose another.</summary>
    public DiscoverKind KindShown => _kind;
    public void KindForCheck(DiscoverKind kind) => Choose(kind);
    /// <summary>For the self-check: the blocks of the page, in order (« pick », « saga », « trending », « top », « focus », « row », « coming », « moods »).</summary>
    public IReadOnlyList<string> BlocksShown { get; private set; } = [];
    /// <summary>For the self-check: the person in focus.</summary>
    public string? FocusShown => _film is null ? _issue?.Focus?.Person.Name : null;

    private void BuildHead(MainWindow shell)
    {
        _head.Margin = new Thickness(Edge + MainWindow.RailWidth, 40 + shell.TitleBarInset, Edge, 24);
        var words = Ui.Column(0, _heading, _subheading);
        words.VerticalAlignment = VerticalAlignment.Bottom;
        _head.Children.Add(words);
        FollowLists();
    }

    /// <summary>The heading: « Discover », the week and what it was picked from, the tabs (built once, in the language of the time).</summary>
    private void ShowHead(Mira.Core.Discover.DiscoverPage? page)
    {
        _head.IsVisible = true;
        _subheading.Text = ListShown ? ListLine : page is null ? "" : Magazine.WeekOf(Today) + "  ·  " + Magazine.PickedFrom(page.Films, page.Shows);
        // « My list » does not need TMDB: its tab, and the others to come back to, stay when Discover's page is out of reach.
        if (_kinds is null && (page is not null || ListOffered))
        {
            _chips.Clear(); _listChip = null; _listChipSite = ListOffered ? Shell.AnimeLists!.Followed!.Site : null;
            var track = _track = new ChoiceTrack(0, "discover.kind");
            foreach (var kind in Enum.GetValues<DiscoverKind>())
            {
                var index = track.Count;
                var chip = new Button { Content = Magazine.Kind(kind), Classes = { "menuchip" }, MinWidth = 76, Tag = kind };
                chip.Classes.Set("on", kind == _kind && !ListShown);
                chip.Click += (_, _) => Choose(kind);
                _chips.Add(chip); track.Add(chip, kind == _kind && !ListShown);
            }
            if (_listChipSite is { } site) track.Add(ListChip(site), ListShown);
            _kinds = new Squircle { Background = Ui.Inset, BorderBrush = Ui.Rule, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusCard, Padding = new Thickness(4), VerticalAlignment = VerticalAlignment.Center, Child = track };
            DockPanel.SetDock(_kinds, Dock.Right);
            _head.Children.Insert(0, _kinds);
            if (_surpriseButton is null) _head.Children.Insert(1, SurpriseButton());
            // « Surprise me » is left of the tabs: first for Tab too (Windows' recette W-c, 2026-12-19).
            KeyboardNavigation.SetTabNavigation(_head, KeyboardNavigationMode.Local); KeyboardNavigation.SetTabNavigation(_kinds, KeyboardNavigationMode.Local);
            KeyboardNavigation.SetTabIndex(_surpriseButton!, 0); KeyboardNavigation.SetTabIndex(_kinds, 1);
        }
        if (_kinds is not null) _kinds.IsVisible = page is not null || ListOffered;
        if (_surpriseButton is not null) _surpriseButton.IsVisible = page is not null;
    }

    private void Choose(DiscoverKind kind)
    {
        if (_kind == kind && !_listOpen) return;
        _kind = kind; _listOpen = false;
        LightChips();
        if (_film is not null) return;
        // From « My list » with Discover's page not read yet, or out of reach: asked now.
        if (_page is null) { _rows.Children.Clear(); _ = ReadAsync(); } else Render();
        _scroll.Offset = default;
    }
    private void LightChips()
    {
        var index = ListShown ? _chips.Count : _chips.FindIndex(x => x.Tag is DiscoverKind k && k == _kind);
        if (index >= 0) _track?.Select(index);
        foreach (var chip in _chips) chip.Classes.Set("on", chip.Tag is DiscoverKind k && k == _kind && !ListShown);
        _listChip?.Classes.Set("on", ListShown);
    }

    /// <summary>The page for the tab chosen: each block only when it has enough to stand.</summary>
    private void RenderMagazine(Mira.Core.Discover.DiscoverPage page)
    {
        var issue = _issue = Magazine.Issue(page, _kind, Today);
        var blocks = new List<string>();
        _rows.Children.Clear(); _pickGet = _pickTrailer = null; _pickName = null;
        if (issue.Empty)
        {
            _empty.Show("compass", L("Rien ici pour l’instant", "Nothing here yet"),
                L("Les autres onglets ont des titres pour toi. Celui-ci se remplit avec ce que tu regardes.", "The other tabs have titles for you. This one fills up with what you watch."));
            _empty.Margin = new Thickness(Edge + MainWindow.RailWidth, 40, Edge, 40);
            BlocksShown = blocks;
            return;
        }
        _empty.Hide();
        if (LeadBlock(issue, blocks) is { } lead) _rows.Children.Add(lead);
        if (issue.Top.Count > 0) { _rows.Children.Add(TopTen(issue.Top)); blocks.Add("top"); }
        if (issue.Focus is { } focus) { _rows.Children.Add(Focus(focus)); blocks.Add("focus"); }
        foreach (var row in issue.Rows) { _rows.Children.Add(Row(row.Title, row.Why, row.Titles, row.Titles)); blocks.Add("row"); }
        if (issue.Coming.Count > 0) { _rows.Children.Add(ComingSoon(issue.Coming)); blocks.Add("coming"); }
        if (issue.Moods.Count > 0) { _rows.Children.Add(MoodRow(issue.Moods)); blocks.Add("moods"); }
        BlocksShown = blocks;
    }

    private void OpenFrom(DiscoverTitle title, string name, string why, IReadOnlyList<DiscoverTitle> titles) =>
        Open(title, new DiscoverRow(DiscoverReason.Person, name, name, why, titles));

    // ——— This week's pick, a saga to complete, the week's number one ———

    private Control? LeadBlock(DiscoverIssue issue, List<string> blocks)
    {
        var sides = new List<Control>();
        if (issue.Saga is { } saga)
        {
            var progress = Progress(saga.Owned, saga.Out);
            sides.Add(Tile(saga.Backdrop, Magazine.SagaKicker, saga.Name, Magazine.SagaLine(saga), Side, 24, () => OpenSaga(saga), progress));
            blocks.Add("saga");
        }
        if (issue.Trending is { } trending)
        {
            sides.Add(Tile(trending.Title.Backdrop, Magazine.TrendingKicker, trending.Title.Name, trending.Why, Side, 24,
                () => OpenFrom(trending.Title, Magazine.TopRow, Magazine.TopWhy, issue.Top.Count > 0 ? issue.Top : [trending.Title])));
            blocks.Add("trending");
        }
        if (issue.Pick is null && sides.Count == 0) return null;
        var grid = new Grid { Margin = new Thickness(Edge, 0, Edge, 8) };
        if (issue.Pick is not { } pick)
        {
            // No pick: the two cards side by side, as tall as one.
            for (var i = 0; i < sides.Count; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                sides[i].Height = (Lead - Gap) / 2; sides[i].Margin = new Thickness(i == 0 ? 0 : Gap / 2, 0, i == sides.Count - 1 ? 0 : Gap / 2, 0);
                Grid.SetColumn(sides[i], i); grid.Children.Add(sides[i]);
            }
            return grid;
        }
        // As tall as the pick: the two cards' pictures (16:9) asked for more, and went over it by 13 px on each side.
        grid.Height = Lead;
        blocks.Insert(0, "pick");
        grid.ColumnDefinitions.Add(new ColumnDefinition(3, GridUnitType.Star));
        grid.Children.Add(Feature(pick));
        if (sides.Count > 0)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(2, GridUnitType.Star) { MaxWidth = Side + Gap });
            var column = new Grid { Margin = new Thickness(Gap, 0, 0, 0) };
            for (var i = 0; i < sides.Count; i++)
            {
                column.RowDefinitions.Add(new RowDefinition(GridLength.Star));
                sides[i].Margin = new Thickness(0, i == 0 ? 0 : Gap / 2, 0, i == sides.Count - 1 ? 0 : Gap / 2);
                Grid.SetRow(sides[i], i); column.Children.Add(sides[i]);
            }
            Grid.SetColumn(column, 1); grid.Children.Add(column);
        }
        return grid;
    }

    /// <summary>The pieces of a saga: those the library has lit, the others dim.</summary>
    private static Control Progress(int owned, int total)
    {
        var count = Math.Min(10, total);
        var bar = new UniformGrid { Rows = 1, Columns = count, Width = count * 50, Height = 4, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        for (var i = 0; i < count; i++)
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 4, 0), Background = i < owned ? Ui.Ink : Ui.HairlineStrong });
        return bar;
    }

    /// <summary>The words' side darkened (left and bottom), the rest of the picture left as it is.</summary>
    private static Control Shade() => new Grid
    {
        IsHitTestVisible = false,
        Children =
        {
            new Border { Background = Gradient(0, 0.5, 1, 0.5, ("#E6000000", 0), ("#8C000000", 0.38), ("#00000000", 0.72)) },
            new Border { Background = Gradient(0.5, 0, 0.5, 1, ("#00000000", 0.5), ("#B3000000", 1)) },
        }
    };

    /// <summary>The small line in capitals over a name (« A SAGA TO COMPLETE »).</summary>
    private static TextBlock Kicker(string text) => new()
    {
        Text = text.ToUpper(Lang.Culture), FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Ui.TextSecondary, LetterSpacing = 0.6, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>
    /// A picture across (a saga, the week's number one, what comes out, a mood): its backdrop through the server in Mira's
    /// rounded frame, darkened where its words sit, the ring of the posters under the pointer. A click opens what it shows.
    /// </summary>
    private Button Tile(string? backdrop, string kicker, string name, string? line, double width, double nameSize, Action open, Control? under = null, Control? badge = null)
    {
        var image = new Image { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
        var picture = new Grid { Children = { image, Shade() } };
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 24, 20), IsHitTestVisible = false };
        if (kicker.Length > 0) words.Children.Add(Kicker(kicker));
        if (name.Length > 0) words.Children.Add(new TextBlock { Text = name, FontSize = nameSize, FontWeight = FontWeight.ExtraBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1, Margin = new Thickness(0, kicker.Length > 0 ? 8 : 0, 0, 0) });
        // On two lines where one is too short (« No. 1 this week among titles you don’t have » in a small window), as on Windows.
        if (line is { Length: > 0 }) words.Children.Add(new ClampedText { Text = line, FontSize = 13, LineHeight = 18, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextSecondary, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, MaxLines = 2, Margin = new Thickness(0, 4, 0, 0) });
        if (under is not null) words.Children.Add(under);
        var radius = Ui.RadiusCard.TopLeft + 6;
        var ring = Cards.Ring(radius);
        var frame = new Border { CornerRadius = new CornerRadius(radius), ClipToBounds = true, Background = Ui.Raised, Child = picture };
        var root = new Grid { Children = { frame, words } };
        if (badge is not null) root.Children.Add(badge);
        root.Children.Add(ring);
        var button = new Button { Content = root, Classes = { "card" }, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        Cards.Hover(button, ring, [picture]);
        button.Click += (_, _) => open();
        Avalonia.Automation.AutomationProperties.SetName(button, line is { Length: > 0 } ? $"{name}, {line}" : name);
        if (Shell.Session?.Images is { } images && backdrop is not null) Ui.LoadWhenVisible(button, image, () => images.TmdbAsync(backdrop, (int)(width * 2)));
        return button;
    }

    /// <summary>
    /// This week's pick: its backdrop large, why it was chosen, its name, its facts and summary, « Get », « Watch now », the
    /// trailer and « More info »; its length, genres and trailer once TMDB answered.
    /// </summary>
    private Control Feature(DiscoverPick pick)
    {
        var title = pick.Title;
        var image = new Image { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
        var radius = new CornerRadius(Ui.RadiusCard.TopLeft + 6);
        var frame = new Border { CornerRadius = radius, ClipToBounds = true, Background = Ui.Raised, Child = new Grid { Children = { image, Shade() } } };
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(32, 0, 32, 32) };
        var kicker = Ui.Row(8, new Icon { Kind = "compass", Width = 15, Height = 15, Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center }, Kicker(Magazine.PickKicker + "  ·  " + pick.Why));
        words.Children.Add(kicker);
        words.Children.Add(new ClampedText { Text = title.Name, FontSize = 56, FontWeight = FontWeight.ExtraBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 12, 0, 12) });
        var facts = new TextBlock { Text = Discovery.Facts(title, null, Today), FontSize = 14, Foreground = Ui.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis };
        words.Children.Add(facts);
        if (title.Overview is { Length: > 0 } overview)
            words.Children.Add(new ClampedText { Text = overview, FontSize = 16, LineHeight = 24, Foreground = Ui.TextBody, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(0, 12, 0, 0), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left });
        DiscoverDetail? detail = null;
        var get = Ui.Action(L("Obtenir", "Get"), "download", "primary", () => { if (_downloader) Shell.SearchDownloads(Discovery.Query(title)); });
        get.IsVisible = !title.Coming(Today) && Shell.Offers("downloads") && _downloader;
        var watch = Ui.Action(WatchNow.Button, "play", "", () => { if (_downloader && Shell.WatchNowAvailable) _ = Shell.WatchNowAsync(Discovery.WatchTarget(title, detail)); });
        ToolTip.SetTip(watch, L("Lu pendant qu’il arrive sur le PC de Jellyfin", "Plays while it arrives on Jellyfin’s PC"));
        watch.IsVisible = get.IsVisible && Shell.WatchNowAvailable && !title.Show;
        var trailer = Ui.Action(L("Bande-annonce", "Trailer"), "play", "", () => { if (Discovery.TrailerLink(detail?.Trailer) is { } link) Updates.Open(link); });
        ToolTip.SetTip(trailer, L("S’ouvre sur YouTube, dans ton navigateur", "Opens YouTube in your browser"));
        trailer.IsVisible = false;
        var more = Ui.Action(L("Plus d’infos", "More info"), "info", "", () =>
        {
            var row = _page?.Rows.FirstOrDefault(r => r.Titles.Any(x => x.Key == title.Key));
            OpenFrom(title, row?.Title ?? pick.Why, row?.Why ?? "", row?.Titles ?? [title]);
        });
        // The words in a column easy to read; the buttons have the whole picture (in French, « Plus d’infos » alone went on a second line, even at 1440).
        foreach (var said in words.Children.OfType<Control>()) { said.MaxWidth = Math.Min(said.MaxWidth, 640); said.HorizontalAlignment = HorizontalAlignment.Left; }
        // On a second line where the card is too narrow for them all, as on Windows: a line of its own overflowed it.
        var actions = new WrapPanel { ItemSpacing = 12, LineSpacing = 12, Margin = new Thickness(0, 24, 0, 0), Children = { get, watch, trailer, more } };
        words.Children.Add(actions);
        _pickGet = get; _pickTrailer = trailer; _pickName = title.Name;
        var root = new Grid { Height = Lead, Children = { frame, words } };
        if (Shell.Session is { } session)
        {
            Ui.LoadWhenVisible(root, image, () => session.Images.TmdbAsync(title.Backdrop ?? title.Poster, 1280, first: true));
            _ = LoadAsync(session);
        }
        return root;

        async Task LoadAsync(Session session)
        {
            try { detail = await DiscoverLoader.DetailAsync(session.Client, title.Id, session.Lifetime, title.Show); }
            catch (Exception ex) when (ex is OperationCanceledException || Errors.Expected(ex) || ex is System.Text.Json.JsonException) { return; }
            facts.Text = Discovery.Facts(title, detail, Today);
            trailer.IsVisible = Discovery.TrailerLink(detail?.Trailer) is not null;
        }
    }

    // ——— The Top 10 ———

    /// <summary>« Top 10 you don’t have »: each poster after its rank, tall and outlined, which it covers a little.</summary>
    private Control TopTen(IReadOnlyList<DiscoverTitle> top)
    {
        var today = Today; var images = Shell.Session?.Images;
        var cards = new List<Control>();
        for (var i = 0; i < top.Count; i++)
        {
            var title = top[i];
            var rank = new OutlinedNumber(i + 1) { Height = 168 * 1.48 - 8, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(i == 0 ? 0 : 8, 0, -16, 0) };
            var card = Card(title, Magazine.CardLine(title, today), images, () => OpenFrom(title, Magazine.TopRow, Magazine.TopWhy, top));
            cards.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { rank, card } });
        }
        return new CardRow(Magazine.TopRow, cards, place: Magazine.TopWhy);
    }

    // ——— The person in focus ———

    /// <summary>The person the library has most films of: their face (Jellyfin's picture, else their initials), their films it lacks.</summary>
    private Control Focus(DiscoverFocus focus)
    {
        var person = focus.Person;
        var panel = new Grid { ColumnDefinitions = new ColumnDefinitions("300,*") };
        var about = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 32, 0) };
        var image = new Image { Stretch = Stretch.UniformToFill, Width = 104, Height = 104 };
        var face = new Squircle
        {
            Width = 104, Height = 104, CornerRadius = new CornerRadius(52), ClipToBounds = true, Background = Ui.Raised, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left,
            Child = new Grid { Children = { new TextBlock { Text = Catalog.Initials(person.Name), FontSize = 32, FontWeight = FontWeight.ExtraBold, Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, image } }
        };
        about.Children.Add(face);
        var kicker = Kicker(Magazine.FocusKicker(person)); kicker.Margin = new Thickness(0, 20, 0, 0);
        about.Children.Add(kicker);
        about.Children.Add(new TextBlock { Text = person.Name, FontSize = 32, FontWeight = FontWeight.ExtraBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
        about.Children.Add(new TextBlock { Text = Magazine.FocusLine(focus), FontSize = 14, LineHeight = 20, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(about);
        var today = Today; var images = Shell.Session?.Images;
        var row = Discovery.PersonRow(person.Name); var why = Discovery.PersonWhy(person.Owned, person.Director);
        var cards = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18 };
        foreach (var title in focus.Titles) cards.Children.Add(Card(title, Magazine.CardLine(title, today), images, () => OpenFrom(title, row, why, focus.Titles)));
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = cards, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(scroll, 1); panel.Children.Add(scroll);
        if (images is not null && person is { JellyfinId: { Length: > 0 } id, Photo: { Length: > 0 } tag })
            Ui.LoadWhenVisible(face, image, () => images.PosterAsync(new MediaItem { Id = id, Name = person.Name, Type = "Person", ImageTags = new() { ["Primary"] = tag } }, 208));
        return new Squircle
        {
            CornerRadius = new CornerRadius(22), Background = Ui.Inset, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), Padding = new Thickness(32, 32, 20, 32), Margin = new Thickness(Edge, 8, Edge, 8), Child = panel
        };
    }

    // ——— What comes out, the moods ———

    /// <summary>« Coming soon »: pictures across with their date in a badge, why under each.</summary>
    private Control ComingSoon(IReadOnlyList<DiscoverPick> coming)
    {
        const double width = 400;
        var titles = coming.Select(x => x.Title).ToList();
        var cards = new List<Control>();
        foreach (var pick in coming)
        {
            var badge = new Border
            {
                Background = Ui.Ink, CornerRadius = new CornerRadius(7), Padding = new Thickness(8, 4), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12), IsHitTestVisible = false,
                Child = new TextBlock { Text = Magazine.Badge(pick.Title), FontSize = 12, FontWeight = FontWeight.ExtraBold, Foreground = Ui.OnAccent }
            };
            var tile = Tile(pick.Title.Backdrop, "", "", null, width, 24, () => OpenFrom(pick.Title, Magazine.ComingRow, Magazine.ComingWhy, titles), badge: badge);
            tile.Width = width; tile.Height = 225;
            Avalonia.Automation.AutomationProperties.SetName(tile, $"{pick.Title.Name}, {Discovery.Coming(pick.Title)}, {pick.Why}");
            var item = new StackPanel { Width = width };
            item.Children.Add(tile);
            item.Children.Add(new TextBlock { Text = pick.Title.Name, FontSize = 16, FontWeight = FontWeight.Bold, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1, Margin = new Thickness(0, 12, 0, 0) });
            item.Children.Add(new TextBlock { Text = pick.Why, FontSize = 12, Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1, Margin = new Thickness(0, 4, 0, 0) });
            cards.Add(item);
        }
        return new CardRow(Magazine.ComingRow, cards, place: Magazine.ComingWhy);
    }

    /// <summary>« Pick a mood »: a picture of each mood (one the page above does not show), its name and how many titles; a click opens its films.</summary>
    private Control MoodRow(IReadOnlyList<DiscoverMood> moods)
    {
        const double width = 300;
        var cards = new List<Control>();
        foreach (var mood in moods)
        {
            var first = mood.Cover ?? mood.Titles.FirstOrDefault(x => x.Backdrop is not null) ?? mood.Titles[0];
            var tile = Tile(first.Backdrop, "", mood.Name, Magazine.MoodCount(mood), width, 18, () => OpenFrom(first, mood.Name, Magazine.MoodCount(mood), mood.Titles));
            tile.Width = width; tile.Height = 150;
            cards.Add(tile);
        }
        return new CardRow(Magazine.MoodRow, cards);
    }

    /// <summary>A saga's card: its first missing part, the other parts the library lacks as its row.</summary>
    private void OpenSaga(DiscoverSagaCard saga)
    {
        var row = _page?.Rows.FirstOrDefault(x => x.Key == "sagas");
        var titles = row?.Titles.Any(x => x.Key == saga.Next.Key) == true ? row.Titles : [saga.Next];
        OpenFrom(saga.Next, Magazine.NextIn(saga.Name), Magazine.SagaLine(saga), titles);
    }
}

/// <summary>
/// A rank of « Top 10 you don’t have », as on Windows (Views/OutlinedNumber.cs there): a tall figure drawn as its outer
/// outline only, sitting on its baseline at the bottom right of its box, behind the poster that follows it. A thick stroke
/// painted first, the figure filled with the page's black over it (ogsas: never Nunito's own contours, which cross inside
/// « 4 » and « 6 » and showed through).
/// </summary>
public sealed class OutlinedNumber : Control
{
    private static readonly IBrush Stroke = Ui.LineStrong, Fill = Ui.Black;
    private readonly string _text;
    private readonly double _size;
    private Geometry? _figure;

    public OutlinedNumber(int rank, double size = 150)
    {
        _text = rank.ToString(System.Globalization.CultureInfo.InvariantCulture); _size = size;
        IsHitTestVisible = false;
    }

    private Geometry? Figure()
    {
        if (_figure is not null) return _figure;
        var text = new FormattedText(_text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("avares://Mira/Assets/Fonts#Nunito"), FontStyle.Normal, FontWeight.ExtraBold), _size, Brushes.White);
        if (text.BuildGeometry(new Point()) is not { } figure) return null;
        // Its own contours made one: a font's figure may hold overlapping parts.
        return _figure = new CombinedGeometry(GeometryCombineMode.Union, figure, figure);
    }

    protected override Size MeasureOverride(Size available) => new((Figure()?.Bounds.Width ?? 0) + 6, double.IsInfinity(available.Height) ? _size : available.Height);

    public override void Render(DrawingContext context)
    {
        if (Figure() is not { } figure) return;
        var bounds = figure.Bounds;
        // Its bottom on the box's, its right edge on the box's: the poster after it covers a little of it.
        using (context.PushTransform(Matrix.CreateTranslation(Bounds.Width - bounds.Right - 3, Bounds.Height - bounds.Bottom - 2)))
        {
            context.DrawGeometry(null, new Pen(Stroke, 5, lineJoin: PenLineJoin.Round), figure);
            context.DrawGeometry(Fill, null, figure);
        }
    }
}
