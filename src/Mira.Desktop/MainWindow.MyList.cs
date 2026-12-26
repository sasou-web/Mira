using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Core.Discover;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// « My list » in Discover (ogsas, maquette C, 2026-12-22, /mnt/project-files/anilist/vues/C-dans-decouvrir.jpg): a fifth
// choice beside Anime while a list is connected, the account's list arranged by what to do with each title (MyList.Arrange,
// by the server): what comes next in a large picture beside one to get and one that follows, then « Ready to watch », « To
// get », « What comes next », « Finished lately ». The covers come from the list's site through the server; the large
// pictures from the library, or from TMDB as the rest of Discover. TMDB out of reach takes nothing from this page.
public partial class MainWindow
{
    private const string MyListTag = "my-list";
    /// <summary>« My list » is the choice of Discover's selector (<see cref="DiscoverKind"/> has no such value: it is no tab of TMDB's page).</summary>
    private bool _myListOpen;
    private (JellyfinClient Client, AnimePage Page, DateTimeOffset At)? _myList;
    private Exception? _myListError;
    private int _myListVersion;
    private bool _myListBusy;
    private static readonly TimeSpan MyListAge = TimeSpan.FromMinutes(2);

    private bool MyListOffered => AnimeConnected && _animeLists!.Choices.Discover;
    private bool MyListShown => _myListOpen && MyListOffered;
    private string MyListLine => _myList is { } known ? AnimeText.PageLine(known.Page, _animeLists) : _animeLists?.Followed is { } site && _myListError is null ? AnimeText.Loading(site.Site) : "";

    /// <summary>The list read before no longer stands (another list followed, an entry changed): read again when shown. <paramref name="keep"/>: shown meanwhile.</summary>
    private void ForgetMyList(bool keep = false)
    {
        ++_myListVersion; _myListBusy = false; _myListError = null;
        if (keep && _myList is { } known) _myList = known with { At = DateTimeOffset.MinValue }; else _myList = null;
        if (MyListShown && DiscoverOpen && _discoverTitle is null) RenderMyList();
    }

    /// <summary>The fifth choice, with the mark of the list followed: there while a list is connected and « Show my list in Discover » is on.</summary>
    private void ShowMyListChoice()
    {
        if (!_discoverKindsBuilt) return;
        var choices = DiscoverKinds.Children.OfType<RadioButton>().ToList();
        var there = choices.FirstOrDefault(x => Equals(x.Tag, MyListTag));
        if (!MyListOffered)
        {
            if (there is null) return;
            DiscoverKinds.Children.Remove(there);
            if (_myListOpen) choices.First(x => Equals(x.Tag, _discoverKind)).IsChecked = true;
            _myListOpen = false;
            if (_discover is null) DiscoverKindsBox.Visibility = Visibility.Collapsed;
            return;
        }
        var site = _animeLists!.Followed!.Site;
        if (there is null)
        {
            there = new RadioButton { Style = (Style)FindResource("PlayerSpeedChoice"), GroupName = "DiscoverKind", MinWidth = 76, Tag = MyListTag, Padding = new Thickness(12, 0, 12, 0) };
            there.Checked += (_, _) =>
            {
                if (_myListOpen) return;
                _myListOpen = true; _myListError = null;
                if (_discoverTitle is null) { RenderMyList(); SmoothScroll.Jump(DiscoverScroll); }
            };
            DiscoverKinds.Children.Add(there);
        }
        if (there.Content is not StackPanel { Tag: string shown } || shown != site)
        {
            there.Content = new StackPanel { Orientation = Orientation.Horizontal, Tag = site, Children = { new SiteMark(site, 18) { Margin = new Thickness(0, 0, 8, 0) }, new TextBlock { Text = MyList.Tab, VerticalAlignment = VerticalAlignment.Center } } };
            AutomationProperties.SetName(there, MyList.Tab + " · " + AnimeSites.Name(site));
        }
        DiscoverKindsBox.Visibility = Visibility.Visible;
    }

    /// <summary>The list read: what the server kept at once (when nothing shows yet), then the site's answer.</summary>
    private async Task LoadMyListAsync(JellyfinClient client, bool again = false)
    {
        var version = ++_myListVersion; var ct = _connectionLifetime.Token;
        _myListBusy = true; _myListError = null;
        void Take(AnimePage page, DateTimeOffset at)
        {
            var same = _myList is { } known && Drawn(known.Page) == Drawn(page);
            _myList = (client, page, at);
            if (!MyListShown || !DiscoverOpen || _discoverTitle is not null) return;
            if (same) ShowDiscoverHead(_discover?.Page); else RenderMyList();
        }
        // The same titles read a minute later: the page stays as it is, its pictures and the keyboard with it.
        static string Drawn(AnimePage page) => JsonSerializer.Serialize(page with { Synced = page.Problem == AnimeProblem.None ? null : page.Synced }, AnimeWire.Json);
        try
        {
            if (_myList is null && await client.AnimePageAsync(kept: true, ct: ct) is { } kept && version == _myListVersion && ReferenceEquals(client, _client)) Take(kept, DateTimeOffset.MinValue);
            if (version != _myListVersion) return;
            var page = await client.AnimePageAsync(kept: false, again, ct);
            try { await MayDownloadAsync(client); } catch (Exception ex) when (IsExpected(ex)) { }
            if (version != _myListVersion || !ReferenceEquals(client, _client)) return;
            _myListBusy = false;
            if (page is not null) Take(page, DateTimeOffset.UtcNow);
            // Disconnected on another device meanwhile: what is connected, read again.
            else await ReadAnimeListsAsync();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (version != _myListVersion || !ReferenceEquals(client, _client)) return;
            _myListBusy = false; _myListError = ex;
            if (MyListShown && DiscoverOpen && _discoverTitle is null) RenderMyList();
        }
    }

    /// <summary>The page from what is known, then asked again when nothing is, or it is old: drawn first, the answer draws it again.</summary>
    /// <param name="found">Discover opened again: the list already drawn stays as it is while nothing of it changed.</param>
    private void RenderMyList(bool found = false)
    {
        if (_client is not { } client || _animeLists?.Followed is not { } followed) return;
        if (_myList is { } old && !ReferenceEquals(old.Client, client)) _myList = null;
        if (found && MyListStands) ShowDiscoverHead(_discover?.Page); else DrawMyList(client, followed);
        if (!_myListBusy && _myListError is null && (_myList is not { } known || DateTimeOffset.UtcNow - known.At >= MyListAge)) _ = LoadMyListAsync(client);
    }
    /// <summary>
    /// What the list on screen was drawn from, its first block, and whether every picture of it came: Discover found again
    /// with the same list shows it as it stands, as the rest of the page (<see cref="RenderMagazine"/>).
    /// </summary>
    private (AnimePage Page, AnimeListsState? Lists, DateOnly Day, bool Get, bool Watch, UIElement First)? _myListDrawn;
    private bool _myListPictures;
    private bool MyListStands => _myList is { } known && ReferenceEquals(known.Client, _client) && _myListDrawn is { } drawn && _myListPictures && _myListError is null
        && ReferenceEquals(drawn.Page, known.Page) && known.Page.Problem == AnimeProblem.None && ReferenceEquals(drawn.Lists, _animeLists) && drawn.Day == DiscoverToday
        && drawn.Get == MayDownload && drawn.Watch == WatchNowAvailable && DiscoverRows.Children.Count > 0 && ReferenceEquals(DiscoverRows.Children[0], drawn.First);
    /// <summary>A picture of the list: one that did not come has the page drawn again at the next visit.</summary>
    private async Task MyListPictureAsync(Task<bool> came) { if (!await came) _myListPictures = false; }
    private void DrawMyList(JellyfinClient client, AnimeSiteState followed)
    {
        _myListDrawn = null; _myListPictures = true;
        // Nothing to press while it loads: on « My list » itself, above.
        AnimeHold(DiscoverRows, AnimeHeld(DiscoverRows), () => DiscoverKinds.Children.OfType<RadioButton>().FirstOrDefault(x => x.IsChecked == true));
        DiscoverBack.Visibility = DiscoverHero.Visibility = DiscoverState.Visibility = DiscoverAttribution.Visibility = Visibility.Collapsed; _discoverShown = null;
        DiscoverRows.Children.Clear();
        ShowDiscoverHead(_discover?.Page);
        if (_myList is not { } shown)
        {
            if (_myListError is null) DiscoverRows.Children.Add(MyListSkeleton());
            else DiscoverRows.Children.Add(MyListWords([followed.Site], L("Ta liste n’a pas pu être lue", "Your list couldn’t be read"), AnimeText.Failed(_myListError, followed.Site),
                AnimeButton(null, "refresh", AnimeText.Again, "again", () => { _myListError = null; RenderMyList(); return Task.CompletedTask; })));
            return;
        }
        var page = shown.Page;
        if (AnimeText.PageBanner(page, DateTimeOffset.Now) is { } banner)
        {
            var action = page.Problem == AnimeProblem.SignIn ? AnimeButton("Primary", "external", AnimeText.SignInAgain, "sign-in", () => ConnectAnimeAsync(page.Site))
                : page.Problem == AnimeProblem.Down ? AnimeButton(null, "refresh", AnimeText.Again, "again", () => LoadMyListAsync(client, again: true)) : null;
            var line = AnimeBanner("warning", banner.Lead, banner.Text, action); line.Margin = new Thickness(0, 0, 0, 24);
            DiscoverRows.Children.Add(line);
        }
        if (page.Empty)
        {
            DiscoverRows.Children.Add(MyListWords(_animeLists!.Connected.Select(x => x.Site), AnimeText.EmptyTitle, AnimeText.EmptyText,
                AnimeButton(null, null, AnimeText.BrowseAnime, "browse", () => { DiscoverKinds.Children.OfType<RadioButton>().First(x => Equals(x.Tag, DiscoverKind.Anime)).IsChecked = true; return Task.CompletedTask; })));
        }
        else
        {
            if (MyListLead(page, client) is { } lead) DiscoverRows.Children.Add(lead);
            void Row(string name, string why, IReadOnlyList<AnimeCard> cards, Func<AnimeCard, string> line, Action<AnimePoster> open)
            {
                if (cards.Count > 0) DiscoverRows.Children.Add(MyListRow(name, why, cards, line, open));
            }
            Row(MyList.ReadyTitle, MyList.ReadyWhy, page.Ready, MyList.ReadyLine, x => _ = OpenMyListAsync(x.Card));
            Row(MyList.ToGetTitle, MyList.ToGetWhy(page), page.ToGet, x => AnimeText.CardLine(x.Title), x => _ = OpenMyListAsync(x.Card));
            Row(MyList.NextTitle, MyList.NextWhy, page.Next, x => AnimeText.CardLine(x.Title), x => _ = OpenMyListAsync(x.Card));
            // Finished: its score is what is left to say, in the menu the title's page has (which opens its page there too).
            Row(MyList.FinishedTitle, MyList.FinishedWhy(page), page.Finished, x => AnimeText.FinishedLine(x, page.Format), x => OpenAnimeMenu(x, new(x.Card.Title, x.Card.Entry, page.Format), x.Card));
        }
        if (page.Name.Length > 0)
        {
            var mine = AnimeButton("Quiet", "external", AnimeText.OpenMine(page.Site), "mine", () => { OpenWebPage(AnimeSites.List(page.Site, page.Name)); return Task.CompletedTask; });
            mine.HorizontalAlignment = HorizontalAlignment.Left; mine.Margin = new Thickness(-16, 0, 0, 0);
            DiscoverRows.Children.Add(mine);
        }
        DiscoverAttribution.Text = AnimeText.Attribution(page.Site) + "\n" + Discovery.Attribution; DiscoverAttribution.Visibility = Visibility.Visible;
        if (DiscoverRows.Children.Count > 0) _myListDrawn = (page, _animeLists, DiscoverToday, MayDownload, WatchNowAvailable, DiscoverRows.Children[0]);
    }

    private StackPanel MyListRow(string name, string why, IReadOnlyList<AnimeCard> cards, Func<AnimeCard, string> line, Action<AnimePoster> open)
    {
        var row = Shelf();
        row.Title.Inlines.Clear(); row.Title.Inlines.Add(new Run(name)); row.Title.Inlines.Add(new Run("   " + why) { FontSize = 14, Foreground = Palette.Get("Muted") });
        foreach (var card in cards)
        {
            var poster = new AnimePoster(card, line(card));
            poster.Click += (_, _) => open(poster);
            row.Cards.Children.Add(poster);
            if (_images is { } images) _ = MyListPictureAsync(poster.LoadImageAsync(images));
        }
        return row.Section;
    }

    /// <summary>A title of the list opened: its page in the library, its page in Discover, else its page on the list's site.</summary>
    private async Task OpenMyListAsync(AnimeCard card)
    {
        if (_client is not { } client) return;
        try
        {
            if (card.ItemId is { } id) { var item = await client.ItemAsync(id, _connectionLifetime.Token); if (ReferenceEquals(client, _client)) await ShowDetailsAsync(item); return; }
            var detail = card.Tmdb is { } tmdb ? await DiscoverLoader.DetailAsync(client, tmdb, _connectionLifetime.Token, card.TmdbShow) : null;
            if (!ReferenceEquals(client, _client) || !DiscoverOpen) return;
            if (detail is null) OpenWebPage(AnimeSites.Page(card.Title.Site, card.Title.Id));
            else await OpenDiscoveredAsync(detail.Title, MyList.Tab, "", [detail.Title]);
        }
        catch (Exception ex) when (IsExpected(ex)) { if (ReferenceEquals(client, _client)) SetError(Friendly(ex)); }
    }

    // ——— What comes next, one to get, one that follows ———

    private FrameworkElement? MyListLead(AnimePage page, JellyfinClient client)
    {
        var sides = new List<FrameworkElement>();
        if (page.ToGet.FirstOrDefault() is { } get) sides.Add(MyListSide(get, AnimeText.FromPlanning, AnimeText.NotHere(get.Title), client, follows: false));
        if (page.Next.FirstOrDefault() is { } next) sides.Add(MyListSide(next, AnimeText.NextOf, AnimeText.NotOnList(next.Title), client, follows: true));
        var first = page.Ready.FirstOrDefault();
        if (first is null && sides.Count == 0) return null;
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 40) };
        if (first is null)
        {
            for (var i = 0; i < sides.Count; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                sides[i].Height = (DiscoverLead - DiscoverGap) / 2; sides[i].Margin = new Thickness(i == 0 ? 0 : DiscoverGap / 2, 0, i == sides.Count - 1 ? 0 : DiscoverGap / 2, 0);
                Grid.SetColumn(sides[i], i); grid.Children.Add(sides[i]);
            }
            return grid;
        }
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        grid.Children.Add(MyListFeature(first, page, client));
        if (sides.Count == 0) return grid;
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MaxWidth = DiscoverSide + DiscoverGap });
        // As high as the large picture: left to themselves, the two take the height of a cover (600 for 440).
        var column = new Grid { Height = DiscoverLead, Margin = new Thickness(DiscoverGap, 0, 0, 0) };
        for (var i = 0; i < sides.Count; i++)
        {
            column.RowDefinitions.Add(new RowDefinition());
            sides[i].Margin = new Thickness(0, i == 0 ? 0 : DiscoverGap / 2, 0, i == sides.Count - 1 ? 0 : DiscoverGap / 2);
            Grid.SetRow(sides[i], i); column.Children.Add(sides[i]);
        }
        Grid.SetColumn(column, 1); grid.Children.Add(column);
        return grid;
    }

    /// <summary>A picture with words and buttons over it, as « Discover »'s own, of any height.</summary>
    private (Grid Root, Image Picture, StackPanel Words) MyListTile(Thickness inset)
    {
        var radius = (CornerRadius)FindResource("RadiusCard"); radius = new CornerRadius(radius.TopLeft + 6);
        var image = new Image { Stretch = Stretch.UniformToFill, Opacity = 0, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = inset };
        return (new Grid { Children = { new Squircle { CornerRadius = radius, Background = Palette.Get("Raised") }, new Squircle { CornerRadius = radius, ClipContent = true, Child = new Grid { Children = { image, DiscoverTile.Shade() } } }, words } }, image, words);
    }
    private static async Task<bool> ShowPictureAsync(Image image, Task<System.Windows.Media.Imaging.BitmapSource?> picture)
    {
        if (await picture is not { } bitmap) return false;
        image.Source = bitmap; Motion.Arrive(image);
        return true;
    }

    /// <summary>The next episode of what was watched last: « Play episode 18 », its page, its place on the list.</summary>
    private Grid MyListFeature(AnimeCard card, AnimePage page, JellyfinClient client)
    {
        var (root, image, words) = MyListTile(new Thickness(32, 0, 32, 32));
        root.Height = DiscoverLead; words.MaxWidth = 640;
        var kicker = DiscoverTile.Kicker(AnimeText.UpNext(card));
        words.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { new Icon { Kind = "play", Width = 13, Height = 13, Foreground = Palette.Get("TextSecondary"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }, kicker } });
        words.Children.Add(new TextBlock { Text = card.Title.Name, FontSize = 48, LineHeight = 52, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("Text"), TextWrapping = TextWrapping.Wrap, MaxHeight = 108, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(-1, 12, 0, 12) });
        words.Children.Add(new TextBlock { Text = AnimeText.LeadFacts(card, page.Format, DateTimeOffset.Now), FontSize = 14, Foreground = Palette.Get("TextSecondary"), TextTrimming = TextTrimming.CharacterEllipsis });
        var overview = new TextBlock { FontSize = 16, LineHeight = 24, Foreground = Palette.Get("TextBody"), TextWrapping = TextWrapping.Wrap, MaxHeight = 48, TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(0, 12, 0, 0), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        words.Children.Add(overview);
        var actions = new WrapPanel { Margin = new Thickness(0, 24, 0, -8) };
        MediaItem? next = null;
        var play = ActionButton("Primary", "play", AnimeText.PlayNext(card));
        var playing = false;
        play.Click += async (_, _) =>
        {
            if (playing) return;
            playing = true;
            try { next ??= await client.ItemAsync(card.PlayId!, _connectionLifetime.Token); if (ReferenceEquals(client, _client)) await PlayAsync(next); }
            catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); }
            finally { playing = false; }
        };
        var open = ActionButton("PlayerPill", "info", AnimeText.OpenPage); open.Click += (_, _) => _ = OpenMyListAsync(card);
        actions.Children.Add(play); actions.Children.Add(open);
        if (card.Entry is { } entry)
        {
            var place = card.Title.Episodes is 1 || entry.Progress == 0 ? AnimeRules.Name(entry.Status) : MyList.Progress(entry.Progress, card.Title.Episodes);
            var list = new Button
            {
                Style = (Style)FindResource("PlayerPill"), Padding = new Thickness(16, 12, 16, 12),
                Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new SiteMark(page.Site, 18), new TextBlock { Text = place, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) }, new Icon { Kind = "down", Width = 12, Height = 12 } } }
            };
            AutomationProperties.SetName(list, MyList.Tab + " · " + place);
            list.Click += (_, _) => OpenAnimeMenu(list, new(card.Title, card.Entry, page.Format), card);
            actions.Children.Add(list);
        }
        foreach (var button in actions.Children.OfType<Button>()) button.Margin = new Thickness(0, 0, 12, 8);
        words.Children.Add(actions);
        _ = LoadAsync();
        return root;

        async Task LoadAsync()
        {
            try
            {
                var item = card.ItemId is { } id ? await client.ItemAsync(id, _connectionLifetime.Token) : null;
                if (card.PlayId is { } toPlay) next = toPlay == card.ItemId ? item : await client.ItemAsync(toPlay, _connectionLifetime.Token);
                if (!ReferenceEquals(client, _client) || _images is not { } images) return;
                // An episode not seen yet keeps its story to itself when spoilers are hidden: the series' summary instead.
                var hidden = next is null || next.Type != "Episode" || Spoilers.Hides(next, _settings.HideSpoilers) || string.IsNullOrWhiteSpace(next.Overview);
                overview.Text = OverviewText.Plain(hidden ? item?.Overview : L($"« {next!.Name} ». {next.Overview}", $"“{next!.Name}.” {next.Overview}"), flat: true);
                overview.Visibility = overview.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (item is not null) await MyListPictureAsync(ShowPictureAsync(image, images.PageBackdropAsync(item)));
            }
            catch (Exception ex) when (IsExpected(ex)) { }
        }
    }

    /// <summary>One to get (« Get », « Watch now ») or one that follows an anime of the list (« Add to Planning », « Not interested »).</summary>
    private Grid MyListSide(AnimeCard card, string why, string line, JellyfinClient client, bool follows)
    {
        var (root, image, words) = MyListTile(new Thickness(24, 0, 24, 20));
        words.HorizontalAlignment = HorizontalAlignment.Stretch;
        words.Children.Add(DiscoverTile.Kicker(why));
        words.Children.Add(new TextBlock { Text = card.Title.Name, FontSize = 24, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("Text"), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = card.Title.Name, Margin = new Thickness(0, 8, 0, 0) });
        words.Children.Add(new TextBlock { Text = line, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("TextSecondary"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0) });
        var actions = new WrapPanel { Margin = new Thickness(0, 16, 0, -8) };
        DiscoverDetail? detail = null;
        void Add(string style, string? icon, string text, Func<Task> act)
        {
            var button = AnimeButton(style, icon, text, text, act, card.Title.Name);
            button.Padding = new Thickness(16, 8, 16, 8); button.Margin = new Thickness(0, 0, 12, 8); actions.Children.Add(button);
        }
        if (follows)
        {
            var (anilist, mal) = AnimeEditing.Ids(card.Title);
            Add("PlayerPill", "plus", AnimeText.AddToPlanning, () => ChangeMyListAsync(client => client.AnimeChangeAsync(anilist, mal, null, AnimeStatus.Planning, ct: _connectionLifetime.Token)));
            Add("Quiet", null, AnimeText.NotInterested, async () => { if (await AnimeAsync(client => client.AnimeAsideAsync(card.Title, _connectionLifetime.Token), read: false)) ForgetMyList(keep: true); });
        }
        else if (_torlinkEnabled && _downloadsOffered && MayDownload)
        {
            Add("Primary", "download", L("Obtenir", "Get"), () => GetDiscoveredAsync(MyList.Discovered(card)));
            if (WatchNowAvailable && !MyList.Discovered(card).Show) Add("PlayerPill", "play", L("Regarder maintenant", "Watch now"), async () => { if (MayDownload && WatchNowAvailable) await WatchNowAsync(Discovery.WatchTarget(MyList.Discovered(card), detail)); });
        }
        else Add("PlayerPill", "info", L("Plus d’infos", "More info"), () => OpenMyListAsync(card));
        words.Children.Add(actions);
        _ = LoadAsync();
        return root;

        async Task LoadAsync()
        {
            if (_images is not { } images) return;
            try
            {
                if (card.ItemId is { } id) { await MyListPictureAsync(ShowPictureAsync(image, images.PageBackdropAsync(await client.ItemAsync(id, _connectionLifetime.Token)))); return; }
                if (card.Tmdb is { } tmdb) detail = await DiscoverLoader.DetailAsync(client, tmdb, _connectionLifetime.Token, card.TmdbShow);
            }
            catch (Exception ex) when (IsExpected(ex) || ex is DiscoverException) { }
            // No picture across known: its cover, cut by the tile.
            await MyListPictureAsync(ShowPictureAsync(image, detail?.Title.Backdrop is { } backdrop ? images.TmdbAsync(backdrop, images.Pixels(DiscoverSide)) : images.AnimeAsync(card.Title.Cover, images.Pixels(DiscoverSide))));
        }
    }

    /// <summary>An entry changed from this page: told to the lists, what one did not take said, the page read again.</summary>
    private async Task ChangeMyListAsync(Func<JellyfinClient, Task<IReadOnlyList<string>>> change)
    {
        IReadOnlyList<string> failed = [];
        if (!await AnimeAsync(async client => failed = await change(client))) return;
        if (failed.Count > 0) SetError(AnimeText.NotTaken(failed));
        ForgetMyList(keep: true);
    }

    // ——— Loading, empty, not read ———

    /// <summary>The page's own shape in grey while the list comes; the line under « Discover » says what is read.</summary>
    private FrameworkElement MyListSkeleton()
    {
        static Squircle Grey(double? width, double height, Thickness margin) { var x = new Squircle { Height = height, Margin = margin, CornerRadius = new CornerRadius(14), Background = Palette.Get("Surface") }; if (width is { } w) { x.Width = w; x.HorizontalAlignment = HorizontalAlignment.Left; } return x; }
        var lead = new Grid { Margin = new Thickness(0, 0, 0, 40) };
        lead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) }); lead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MaxWidth = DiscoverSide + DiscoverGap });
        lead.Children.Add(Grey(null, DiscoverLead, new Thickness(0)));
        var side = new StackPanel { Margin = new Thickness(DiscoverGap, 0, 0, 0), Children = { Grey(null, (DiscoverLead - DiscoverGap) / 2, new Thickness(0, 0, 0, DiscoverGap)), Grey(null, (DiscoverLead - DiscoverGap) / 2, new Thickness(0)) } };
        Grid.SetColumn(side, 1); lead.Children.Add(side);
        var posters = new StackPanel { Orientation = Orientation.Horizontal };
        for (var i = 0; i < 12; i++) posters.Children.Add(Grey(DiscoverCard.Width2, DiscoverCard.Width2 * 1.5, new Thickness(0, 0, 20, 0)));
        return new StackPanel { Children = { lead, Grey(180, 24, new Thickness(0, 0, 0, 16)), new ScrollViewer { Content = posters, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, IsHitTestVisible = false, Focusable = false } } };
    }
    private static StackPanel MyListWords(IEnumerable<string> sites, string title, string text, Button action)
    {
        var marks = SiteMark.Row(sites, 40); marks.HorizontalAlignment = HorizontalAlignment.Center;
        action.HorizontalAlignment = HorizontalAlignment.Center; action.Margin = new Thickness(0, 24, 0, 0);
        return new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 480, Margin = new Thickness(0, 64, 0, 40),
            Children =
            {
                marks,
                new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 20, 0, 0) },
                new TextBlock { Text = text, FontSize = 14, LineHeight = 21, Foreground = Palette.Get("Muted"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) },
                action,
            }
        };
    }
}
