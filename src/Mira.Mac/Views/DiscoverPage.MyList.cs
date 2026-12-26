using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Core.Discover;
using Mira.Core.TorLink;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

// Discover → « My list », as on Windows (MainWindow.MyList.cs there; design C, ogsas, 2026-12-22): the anime of the
// person's AniList or MyAnimeList, sorted by what can be done with them now. The covers come from the list's site through
// the server; the large pictures from the library, or from TMDB as the rest of Discover. TMDB out of reach takes nothing
// from this page.
public sealed partial class DiscoverPage
{
    /// <summary>« My list » is the choice of the tabs (<see cref="DiscoverKind"/> has no such value: it is no tab of TMDB's page).</summary>
    private bool _listOpen;
    private bool _listBusy;
    private Exception? _listError;
    private int _listVersion;
    private Button? _listChip;
    private string? _listChipSite;
    private static readonly TimeSpan ListAge = TimeSpan.FromMinutes(2);

    private bool ListOffered => Shell.AnimeConnected && Shell.AnimeLists!.Choices.Discover;
    /// <summary>« My list » is what the page shows (the self-check too).</summary>
    public bool ListShown => _listOpen && ListOffered;
    private AnimePage? KnownList => Shell.AnimePageKept is { } kept && ReferenceEquals(kept.Session, Shell.Session) ? kept.Page : null;
    /// <summary>For the self-check: the rows of « My list », its posters, and to choose it.</summary>
    public IReadOnlyList<string> ListRowsShown => ListShown && _film is null ? [.. _rows.Children.OfType<CardRow>().Select(x => x.Name ?? "")] : [];
    public void ListForCheck() => ChooseList();

    private void FollowLists() => Page.WhileShown(_head, shown =>
    {
        if (shown) { Shell.AnimeChanged += ListsChanged; Shell.AnimePageForgotten += ListForgotten; ListsChanged(); }
        else { Shell.AnimeChanged -= ListsChanged; Shell.AnimePageForgotten -= ListForgotten; }
    });
    private void ListsChanged()
    {
        var was = _listOpen;
        ShowListChip();
        if (was && !ListOffered)
        {
            _listOpen = false;
            if (_film is not null) return;
            if (_page is null) _ = ReadAsync(); else Render();
        }
    }
    private void ListForgotten() { ++_listVersion; _listBusy = false; _listError = null; if (ListShown && _film is null) RenderList(); }

    /// <summary>The fifth tab, with the mark of the list followed: there while a list is connected and « Show my list in Discover » is on.</summary>
    private void ShowListChip()
    {
        var site = ListOffered ? Shell.AnimeLists!.Followed!.Site : null;
        if (site == _listChipSite && (site is null || _kinds is not null)) return;
        // A tab comes or goes: the tabs are built again, « Surprise me » stays where it is.
        _listChipSite = site;
        if (_kinds is not null) { _head.Children.Remove(_kinds); _kinds = null; }
        ShowHead(_page);
    }
    private Button ListChip(string site)
    {
        var chip = _listChip = new Button { Classes = { "menuchip" }, Content = Ui.Row(8, new SiteMark(site, 18), new TextBlock { Text = MyList.Tab, VerticalAlignment = VerticalAlignment.Center }) };
        chip.Classes.Set("on", ListShown);
        AutomationProperties.SetName(chip, MyList.Tab + " · " + AnimeSites.Name(site));
        chip.Click += (_, _) => ChooseList();
        return chip;
    }
    private void ChooseList()
    {
        if (_listOpen || !ListOffered) return;
        _listOpen = true; _listError = null;
        LightChips();
        if (_film is null) { RenderList(); _scroll.Offset = default; }
    }
    private string ListLine => KnownList is { } known ? AnimeText.PageLine(known, Shell.AnimeLists) : Shell.AnimeLists?.Followed is { } site && _listError is null ? AnimeText.Loading(site.Site) : "";

    /// <summary>The list read: what the server kept at once (when nothing shows yet), then the site's answer.</summary>
    private async Task LoadListAsync(Session session, bool again = false)
    {
        var version = ++_listVersion;
        _listBusy = true; _listError = null;
        void Take(AnimePage page, DateTimeOffset at)
        {
            var same = KnownList is { } known && Drawn(known) == Drawn(page) && _rows.Children.Count > 0;
            Shell.AnimePageKept = (session, page, at);
            if (!ListShown || _film is not null) return;
            if (same) ShowHead(_page); else RenderList();
        }
        // The same titles read a minute later: the page stays as it is, its pictures and the keyboard with it.
        static string Drawn(AnimePage page) => JsonSerializer.Serialize(page with { Synced = page.Problem == AnimeProblem.None ? null : page.Synced }, AnimeWire.Json);
        bool Late() => version != _listVersion || !ReferenceEquals(session, Shell.Session);
        try
        {
            if (KnownList is null && await session.Client.AnimePageAsync(kept: true, ct: session.Lifetime) is { } kept && !Late()) Take(kept, DateTimeOffset.MinValue);
            if (Late()) return;
            var page = await session.Client.AnimePageAsync(kept: false, again, session.Lifetime);
            try { _downloader = await session.Client.IsAdministratorAsync(session.Lifetime) == true || await session.Client.CanUseRelayAsync(session.Lifetime) == true; }
            catch (Exception ex) when (Errors.Expected(ex)) { }
            if (Late()) return;
            _listBusy = false;
            if (page is not null) Take(page, DateTimeOffset.UtcNow);
            // Disconnected on another device meanwhile: what is connected, read again.
            else await Shell.ReadAnimeListsAsync();
        }
        catch (Exception ex) when (Errors.Expected(ex))
        {
            if (Late()) return;
            _listBusy = false; _listError = ex;
            if (ListShown && _film is null) RenderList();
        }
    }

    /// <summary>The page from what is known, then asked again when nothing is, or it is old: drawn first, the answer draws it again.</summary>
    private void RenderList()
    {
        if (Shell.Session is not { } session || Shell.AnimeLists?.Followed is not { } followed) return;
        DrawList(session, followed);
        if (!_listBusy && _listError is null && (KnownList is null || DateTimeOffset.UtcNow - Shell.AnimePageKept!.Value.At >= ListAge)) _ = LoadListAsync(session);
    }
    private void DrawList(Session session, AnimeSiteState followed)
    {
        var held = AnimeUi.Held(_rows);
        _back.IsVisible = _hero.IsVisible = _attribution.IsVisible = false; _empty.Hide(); _issue = null; _pickGet = _pickTrailer = null; _pickName = null; BlocksShown = [];
        _rows.Children.Clear();
        ShowHead(_page);
        if (KnownList is not { } page)
        {
            if (_listError is null) _rows.Children.Add(ListSkeleton());
            else _rows.Children.Add(ListWords([followed.Site], L("Ta liste n’a pas pu être lue", "Your list couldn’t be read"), AnimeText.Failed(_listError, followed.Site),
                AnimeUi.Button("", "refresh", AnimeText.Again, "again", () => { _listError = null; RenderList(); return Task.CompletedTask; })));
            return;
        }
        if (AnimeText.PageBanner(page, DateTimeOffset.Now) is { } banner)
        {
            var action = page.Problem == AnimeProblem.SignIn ? AnimeUi.Button("primary", "external", AnimeText.SignInAgain, "sign-in", () => Shell.ConnectAnimeAsync(page.Site))
                : page.Problem == AnimeProblem.Down ? AnimeUi.Button("", "refresh", AnimeText.Again, "again", () => LoadListAsync(session, again: true)) : null;
            var line = AnimeUi.Banner(banner.Lead, banner.Text, action); line.Margin = new Thickness(Edge, 0, Edge, 0);
            _rows.Children.Add(line);
        }
        if (page.Empty)
            _rows.Children.Add(ListWords(Shell.AnimeLists!.Connected.Select(x => x.Site), AnimeText.EmptyTitle, AnimeText.EmptyText,
                AnimeUi.Button("", null, AnimeText.BrowseAnime, "browse", () => { Choose(DiscoverKind.Anime); return Task.CompletedTask; })));
        else
        {
            if (ListLead(page, session) is { } lead) _rows.Children.Add(lead);
            void Go(AnimeCard card) => _ = OpenListedAsync(card);
            void Row(string name, string why, IReadOnlyList<AnimeCard> cards, Func<AnimeCard, string> line, Action<AnimeCard, Button> open)
            {
                if (cards.Count > 0) _rows.Children.Add(new CardRow(name, cards.Select(card => (Control)AnimeUi.Poster(card, line(card), session.Images, button => open(card, button))), place: why.Length > 0 ? why : null) { Name = name });
            }
            Row(MyList.ReadyTitle, MyList.ReadyWhy, page.Ready, MyList.ReadyLine, (card, _) => Go(card));
            Row(MyList.ToGetTitle, MyList.ToGetWhy(page), page.ToGet, x => AnimeText.CardLine(x.Title), (card, _) => Go(card));
            Row(MyList.NextTitle, MyList.NextWhy, page.Next, x => AnimeText.CardLine(x.Title), (card, _) => Go(card));
            // Finished: its score is what is left to say, in the menu the title's page has (which opens its page there too).
            Row(MyList.FinishedTitle, MyList.FinishedWhy(page), page.Finished, x => AnimeText.FinishedLine(x, page.Format), (card, button) => ListMenu(button, card, page));
        }
        if (page.Name.Length > 0)
        {
            var mine = AnimeUi.Button("quiet", "external", AnimeText.OpenMine(page.Site), "mine", () => { Updates.Open(new Uri(AnimeSites.List(page.Site, page.Name))); return Task.CompletedTask; });
            mine.HorizontalAlignment = HorizontalAlignment.Left; mine.Margin = new Thickness(Edge - 16, 0, 0, 0);
            _rows.Children.Add(mine);
        }
        _attribution.Text = AnimeText.Attribution(page.Site) + "\n" + Discovery.Attribution; _attribution.IsVisible = true;
        AnimeUi.Hold(_rows, held);
    }

    private void ListMenu(Control anchor, AnimeCard card, AnimePage page) =>
        AnimeMenu.Open(Shell, anchor, new(card.Title, card.Entry, page.Format), card.ItemId is not null || card.Tmdb is not null ? () => OpenListedAsync(card) : null);

    /// <summary>A title of the list opened: its page in the library, its page in Discover, else its page on the list's site.</summary>
    private async Task OpenListedAsync(AnimeCard card)
    {
        if (Shell.Session is not { } session) return;
        try
        {
            if (card.ItemId is { } id) { var item = await session.ItemAsync(id); if (ReferenceEquals(session, Shell.Session)) Shell.Open(item); return; }
            var detail = card.Tmdb is { } tmdb ? await DiscoverLoader.DetailAsync(session.Client, tmdb, session.Lifetime, card.TmdbShow) : null;
            if (!ReferenceEquals(session, Shell.Session) || !IsEffectivelyVisible) return;
            if (detail is null) Updates.Open(new Uri(AnimeSites.Page(card.Title.Site, card.Title.Id)));
            else Open(detail.Title, new DiscoverRow(DiscoverReason.Person, MyList.Tab, MyList.Tab, "", [detail.Title]));
        }
        catch (Exception ex) when (Errors.Expected(ex)) { if (ReferenceEquals(session, Shell.Session)) Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
    }

    // ——— What comes next, one to get, one that follows ———

    private Control? ListLead(AnimePage page, Session session)
    {
        var sides = new List<Control>();
        if (page.ToGet.FirstOrDefault() is { } get) sides.Add(ListSide(get, AnimeText.FromPlanning, AnimeText.NotHere(get.Title), session, follows: false));
        if (page.Next.FirstOrDefault() is { } next) sides.Add(ListSide(next, AnimeText.NextOf, AnimeText.NotOnList(next.Title), session, follows: true));
        var first = page.Ready.FirstOrDefault();
        if (first is null && sides.Count == 0) return null;
        var grid = new Grid { Margin = new Thickness(Edge, 0, Edge, 8) };
        if (first is null)
        {
            for (var i = 0; i < sides.Count; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                sides[i].Height = (Lead - Gap) / 2; sides[i].Margin = new Thickness(i == 0 ? 0 : Gap / 2, 0, i == sides.Count - 1 ? 0 : Gap / 2, 0);
                Grid.SetColumn(sides[i], i); grid.Children.Add(sides[i]);
            }
            return grid;
        }
        grid.ColumnDefinitions.Add(new ColumnDefinition(3, GridUnitType.Star));
        grid.Children.Add(ListFeature(first, page, session));
        if (sides.Count == 0) return grid;
        grid.ColumnDefinitions.Add(new ColumnDefinition(2, GridUnitType.Star) { MaxWidth = Side + Gap });
        // As high as the large picture: left to themselves, the two take the height of a cover.
        var column = new Grid { Height = Lead, Margin = new Thickness(Gap, 0, 0, 0) };
        for (var i = 0; i < sides.Count; i++)
        {
            column.RowDefinitions.Add(new RowDefinition(GridLength.Star));
            sides[i].Margin = new Thickness(0, i == 0 ? 0 : Gap / 2, 0, i == sides.Count - 1 ? 0 : Gap / 2);
            Grid.SetRow(sides[i], i); column.Children.Add(sides[i]);
        }
        Grid.SetColumn(column, 1); grid.Children.Add(column);
        return grid;
    }

    /// <summary>A picture with words and buttons over it, as « Discover »'s own, of any height.</summary>
    private static (Grid Root, Image Picture, StackPanel Words) ListTile(Thickness inset)
    {
        var image = new Image { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
        var frame = new Border { CornerRadius = new CornerRadius(Ui.RadiusCard.TopLeft + 6), ClipToBounds = true, Background = Ui.Raised, Child = new Grid { Children = { image, Shade() } } };
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = inset };
        return (new Grid { Children = { frame, words } }, image, words);
    }

    /// <summary>The next episode of what was watched last: « Play episode 18 », its page, its place on the list.</summary>
    private Control ListFeature(AnimeCard card, AnimePage page, Session session)
    {
        var (root, image, words) = ListTile(new Thickness(32, 0, 32, 32));
        root.Height = Lead; words.MaxWidth = 640; words.HorizontalAlignment = HorizontalAlignment.Left;
        words.Children.Add(Ui.Row(8, new Icon("play", 13) { Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center }, Kicker(AnimeText.UpNext(card))));
        words.Children.Add(new ClampedText { Text = card.Title.Name, FontSize = 48, FontWeight = FontWeight.ExtraBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 12, 0, 12) });
        words.Children.Add(new TextBlock { Text = AnimeText.LeadFacts(card, page.Format, DateTimeOffset.Now), FontSize = 14, Foreground = Ui.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis });
        var overview = new ClampedText { FontSize = 16, LineHeight = 24, Foreground = Ui.TextBody, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(0, 12, 0, 0), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left, IsVisible = false };
        words.Children.Add(overview);
        var actions = new WrapPanel { Margin = new Thickness(0, 24, 0, -8) };
        MediaItem? next = null;
        actions.Children.Add(AnimeUi.Button("primary", "play", AnimeText.PlayNext(card), "play", async () =>
        {
            try { next ??= await session.Client.ItemAsync(card.PlayId!, session.Lifetime); if (ReferenceEquals(session, Shell.Session)) await Shell.PlayAsync(next); }
            catch (Exception ex) when (Errors.Expected(ex)) { Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
        }, glyph: 18));
        actions.Children.Add(AnimeUi.Button("", "info", AnimeText.OpenPage, "page", () => OpenListedAsync(card), glyph: 18));
        if (card.Entry is { } entry)
        {
            var place = card.Title.Episodes is 1 || entry.Progress == 0 ? AnimeRules.Name(entry.Status) : MyList.Progress(entry.Progress, card.Title.Episodes);
            var list = new Button { Content = Ui.Row(12, new SiteMark(page.Site, 18), new TextBlock { Text = place, VerticalAlignment = VerticalAlignment.Center }, new Icon("down", 12) { VerticalAlignment = VerticalAlignment.Center }) };
            AutomationProperties.SetName(list, MyList.Tab + " · " + place); AutomationProperties.SetAutomationId(list, "place");
            list.Click += (_, _) => AnimeMenu.Open(Shell, list, new(card.Title, card.Entry, page.Format), () => OpenListedAsync(card));
            actions.Children.Add(list);
        }
        foreach (var button in actions.Children) button.Margin = new Thickness(0, 0, 12, 8);
        words.Children.Add(actions);
        _ = LoadAsync();
        return root;

        async Task LoadAsync()
        {
            try
            {
                var item = card.ItemId is { } id ? await session.ItemAsync(id) : null;
                if (card.PlayId is { } playing) next = playing == card.ItemId ? item : await session.Client.ItemAsync(playing, session.Lifetime);
                if (!ReferenceEquals(session, Shell.Session)) return;
                // An episode not seen yet keeps its story to itself when spoilers are hidden: the series' summary instead.
                var hidden = next is null || next.Type != "Episode" || Spoilers.Hides(next, Shell.Settings.HideSpoilers) || string.IsNullOrWhiteSpace(next.Overview);
                overview.Text = OverviewText.Plain(hidden ? item?.Overview : L($"« {next!.Name} ». {next.Overview}", $"“{next!.Name}.” {next.Overview}"), flat: true);
                overview.IsVisible = overview.Text.Length > 0;
                if (item is not null) Ui.LoadWhenVisible(root, image, () => session.Images.BackdropAsync(item, 1280, ownPage: true));
            }
            catch (Exception ex) when (Errors.Expected(ex)) { }
        }
    }

    /// <summary>One to get (« Get », « Watch now ») or one that follows an anime of the list (« Add to Planning », « Not interested »).</summary>
    private Control ListSide(AnimeCard card, string why, string line, Session session, bool follows)
    {
        var (root, image, words) = ListTile(new Thickness(24, 0, 24, 20));
        words.Children.Add(Kicker(why));
        var name = new TextBlock { Text = card.Title.Name, FontSize = 24, FontWeight = FontWeight.ExtraBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1, Margin = new Thickness(0, 8, 0, 0) };
        ToolTip.SetTip(name, card.Title.Name); words.Children.Add(name);
        words.Children.Add(new TextBlock { Text = line, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1, Margin = new Thickness(0, 4, 0, 0) });
        var actions = new WrapPanel { Margin = new Thickness(0, 16, 0, -8) };
        DiscoverDetail? detail = null;
        void Add(string classes, string? icon, string text, string id, Func<Task> act)
        {
            var button = AnimeUi.Button(classes, icon, text, id, act, card.Title.Name);
            button.Padding = new Thickness(16, 8, 16, 8); button.Margin = new Thickness(0, 0, 12, 8); actions.Children.Add(button);
        }
        if (follows)
        {
            var (anilist, mal) = AnimeEditing.Ids(card.Title);
            Add("", "plus", AnimeText.AddToPlanning, "add", () => Shell.ChangeAnimeAsync((client, ct) => client.AnimeChangeAsync(anilist, mal, null, AnimeStatus.Planning, ct: ct)));
            Add("quiet", null, AnimeText.NotInterested, "aside", async () => { if (await Shell.AnimeAsync((client, ct) => client.AnimeAsideAsync(card.Title, ct), read: false)) Shell.ForgetAnimePage(keep: true); });
        }
        else if (Shell.Offers("downloads") && _downloader)
        {
            var title = MyList.Discovered(card);
            Add("primary", "download", L("Obtenir", "Get"), "get", () => { if (_downloader) Shell.SearchDownloads(Discovery.Query(title)); return Task.CompletedTask; });
            if (Shell.WatchNowAvailable && !title.Show) Add("", "play", WatchNow.Button, "watch", async () => { if (_downloader && Shell.WatchNowAvailable) await Shell.WatchNowAsync(Discovery.WatchTarget(title, detail)); });
        }
        else Add("", "info", L("Plus d’infos", "More info"), "info", () => OpenListedAsync(card));
        words.Children.Add(actions);
        _ = LoadAsync();
        return root;

        async Task LoadAsync()
        {
            try
            {
                if (card.ItemId is { } id) { var item = await session.ItemAsync(id); Ui.LoadWhenVisible(root, image, () => session.Images.BackdropAsync(item, 1280, ownPage: true)); return; }
                if (card.Tmdb is { } tmdb) detail = await DiscoverLoader.DetailAsync(session.Client, tmdb, session.Lifetime, card.TmdbShow);
            }
            catch (Exception ex) when (ex is DiscoverException || Errors.Expected(ex)) { }
            // No picture across known: its cover, cut by the tile.
            Ui.LoadWhenVisible(root, image, () => detail?.Title.Backdrop is { } backdrop ? session.Images.TmdbAsync(backdrop, (int)(Side * 2)) : session.Images.AnimeAsync(card.Title.Cover, (int)(Side * 2)));
        }
    }

    // ——— Loading, empty, not read ———

    /// <summary>The page's own shape in grey while the list comes; the line under « Discover » says what is read.</summary>
    private static Control ListSkeleton()
    {
        static Squircle Grey(double height, Thickness margin, double width = double.NaN) => new() { Height = height, Width = width, HorizontalAlignment = double.IsNaN(width) ? HorizontalAlignment.Stretch : HorizontalAlignment.Left, Margin = margin, CornerRadius = Ui.RadiusMenu, Background = Ui.Surface };
        var lead = new Grid { Margin = new Thickness(Edge, 0, Edge, 40), ColumnDefinitions = { new ColumnDefinition(3, GridUnitType.Star), new ColumnDefinition(2, GridUnitType.Star) { MaxWidth = Side + Gap } } };
        lead.Children.Add(Grey(Lead, default));
        var side = new StackPanel { Margin = new Thickness(Gap, 0, 0, 0), Spacing = Gap, Children = { Grey((Lead - Gap) / 2, default), Grey((Lead - Gap) / 2, default) } };
        Grid.SetColumn(side, 1); lead.Children.Add(side);
        var posters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18, Margin = new Thickness(Edge, 0, 0, 0) };
        for (var i = 0; i < 12; i++) posters.Children.Add(Grey(168 * 1.48, default, 168));
        return new StackPanel { Children = { lead, Grey(24, new Thickness(Edge, 0, 0, 16), 180), new ScrollViewer { Content = posters, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, IsHitTestVisible = false, Focusable = false } } };
    }
    private static StackPanel ListWords(IEnumerable<string> sites, string title, string text, Button action)
    {
        var marks = SiteMark.Row(sites, 40); marks.HorizontalAlignment = HorizontalAlignment.Center;
        action.HorizontalAlignment = HorizontalAlignment.Center; action.Margin = new Thickness(0, 24, 0, 0);
        var heading = new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 20, 0, 0) };
        AutomationProperties.SetLiveSetting(heading, AutomationLiveSetting.Polite);
        return new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 480, Margin = new Thickness(0, 64, 0, 40),
            Children = { marks, heading, new TextBlock { Text = text, FontSize = 14, LineHeight = 21, Foreground = Ui.Muted, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) }, action }
        };
    }
}
