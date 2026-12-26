using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Core.Discover;
using Mira.Core.TorLink;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// « Discover », as on Windows (MainWindow.Discover.cs there; DiscoverLoader of Core): titles the library lacks, asked to
/// TMDB by Mira's extension on the Jellyfin server, never by this Mac. The page is the magazine of the week
/// (DiscoverPage.Magazine.cs); a title opens at the top in a picture (« Not in your library · … ») with « Get », the
/// trailer, its row below it, and Back (Échap, ⌘[) returns to the page. « Get » opens Téléchargements with the title searched.
/// </summary>
public sealed partial class DiscoverPage : Page
{
    private Mira.Core.Discover.DiscoverPage? _page;
    private DateTimeOffset _readAt;
    private static readonly TimeSpan Age = TimeSpan.FromHours(1);
    private int _version, _heroVersion;
    /// <summary>The film open (null: the page itself), what the picture at the top shows, and what its page adds.</summary>
    private DiscoverTitle? _film, _shown;
    private DiscoverDetail? _detail;
    private double _offset;
    private bool _downloader;

    private readonly ScrollViewer _scroll;
    private readonly Grid _hero = new() { ClipToBounds = true };
    private readonly Image _backdrop = new() { Stretch = Stretch.UniformToFill, Opacity = 0 };
    private readonly StackPanel _top = new() { VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(56 + MainWindow.RailWidth, 0, 56, 40) };
    private readonly TextBlock _eyebrow = new() { FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Ui.Muted, LetterSpacing = 1.2, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _name = new ClampedText { FontSize = 44, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _tagline = new() { FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), IsVisible = false };
    private readonly TextBlock _facts = new() { FontSize = 14, Foreground = Ui.Muted, Margin = new Thickness(0, 12, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _overview = new ClampedText { FontSize = 14, LineHeight = 21, Foreground = Ui.TextBody, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _directed = new() { FontSize = 13, Foreground = Ui.Muted, Margin = new Thickness(0, 8, 0, 0), IsVisible = false };
    private readonly TextBlock _note = new() { FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), IsVisible = false };
    private readonly Button _get, _watch, _more, _trailer, _back;
    private readonly StackPanel _rows = new() { Spacing = 34, Margin = new Thickness(MainWindow.RailWidth, 12, 0, 0) };
    private readonly EmptyState _empty = new() { Margin = new Thickness(56 + MainWindow.RailWidth, 40, 56, 40) };
    private readonly TextBlock _attribution = new() { FontSize = 12, LineHeight = 18, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(56 + MainWindow.RailWidth, 24, 56, 48), IsVisible = false };

    public override string Rail => "discover";
    /// <summary>A film is open: Back returns to the page (<see cref="MainWindow.Back"/>).</summary>
    public bool ShowsFilm => _film is not null;
    /// <summary>For the self-check: the rows of the tab shown, the title at the top (this week's pick on the page), the state said instead of them.</summary>
    public IReadOnlyList<string> RowsShown => _page is null || _film is not null || _issue is null ? [] : [.. _issue.Rows.Select(x => x.Title)];
    public string? Shown => _film is null ? _pickName : _shown?.Name;
    public bool GetShown => _film is null ? _pickGet?.IsVisible == true : _get.IsVisible;
    public bool WatchShown => _watch.IsVisible;
    public EmptyState State => _empty;
    public bool TrailerShown => _film is null ? _pickTrailer?.IsVisible == true : _trailer.IsVisible;
    public bool NoteShown => _note.IsVisible;
    /// <summary>For the self-check: a film of the page opened, « Get » pressed, the page read again.</summary>
    public void OpenForCheck(int id) { if (_page?.Rows.SelectMany(r => r.Titles).FirstOrDefault(x => x.Id == id && !x.Show) is { } film) Open(film, RowOf(film)); }
    public void GetForCheck() { if (_film is null && _pickGet is not null) { if (_issue?.Pick?.Title is { } pick) Shell.SearchDownloads(Discovery.Query(pick)); } else Get(); }
    public Task ReadForCheckAsync() => ReadAsync();

    public DiscoverPage(MainWindow shell) : base(shell, underRail: true)
    {
        _backdrop.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Motion.Banner) }];
        _hero.Children.Add(new Border { Background = Ui.Raised });
        _hero.Children.Add(_backdrop);
        // Shaded from the left and the bottom, where the text and the buttons sit, as a title's page.
        _hero.Children.Add(new Border { Background = Gradient(0, 0.5, 1, 0.5, ("#F0000000", 0), ("#C4000000", 0.3), ("#40000000", 0.62), ("#00000000", 0.86)) });
        _hero.Children.Add(new Border { Background = Gradient(0.5, 0, 0.5, 1, ("#66000000", 0), ("#00000000", 0.2), ("#00000000", 0.5), ("#A6000000", 0.8), ("#FF000000", 1)) });
        _back = Ui.IconButton("back", L("Retour à Découvrir · Échap", "Back to Discover · Esc"), BackToPage, "icon", 24);
        _back.HorizontalAlignment = HorizontalAlignment.Left; _back.VerticalAlignment = VerticalAlignment.Top; _back.Margin = new Thickness(44 + MainWindow.RailWidth, 30 + shell.TitleBarInset, 0, 0);
        _back.Width = _back.Height = 46; _back.IsVisible = false;
        _get = Ui.Action(L("Obtenir", "Get"), "download", "primary", Get);
        _watch = Ui.Action(WatchNow.Button, "play", "", () => _ = WatchAsync());
        ToolTip.SetTip(_watch, L("Lu pendant qu’il arrive sur le PC de Jellyfin", "Plays while it arrives on Jellyfin’s PC"));
        _more = Ui.Action(L("Plus d’infos", "More info"), "info", "", () => { if (_shown is { } film) Open(film, RowOf(film)); });
        _trailer = Ui.Action(L("Bande-annonce", "Trailer"), "play", "", OpenTrailer);
        ToolTip.SetTip(_trailer, L("S’ouvre sur YouTube, dans ton navigateur", "Opens YouTube in your browser"));
        _top.Children.Add(_eyebrow); _top.Children.Add(_name); _top.Children.Add(_tagline); _top.Children.Add(_facts); _top.Children.Add(_overview); _top.Children.Add(_directed);
        var actions = Ui.Row(12, _get, _watch, _more, _trailer); actions.Margin = new Thickness(0, 22, 0, 0);
        _top.Children.Add(actions); _top.Children.Add(_note);
        _hero.Children.Add(_top); _hero.Children.Add(_back);
        var page = new StackPanel();
        BuildHead(shell);
        page.Children.Add(_head); page.Children.Add(_hero); page.Children.Add(_empty); page.Children.Add(_rows); page.Children.Add(_attribution);
        Content = _scroll = new ScrollViewer { Content = page };
        SizeChanged += (_, e) => _hero.Height = Math.Clamp(e.NewSize.Height * 0.62, 420, 680);
        _hero.IsVisible = false;
    }
    private static LinearGradientBrush Gradient(double x1, double y1, double x2, double y2, params (string Color, double Offset)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = new RelativePoint(x1, y1, RelativeUnit.Relative), EndPoint = new RelativePoint(x2, y2, RelativeUnit.Relative) };
        foreach (var (color, offset) in stops) brush.GradientStops.Add(new GradientStop(Color.Parse(color), offset));
        return brush;
    }
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    public override Task LoadAsync() => ReadAsync();
    /// <summary>Back to it from the rail: read again past an hour (the server keeps TMDB's answers 12 h).</summary>
    public override Task RefreshAsync()
    {
        // What was watched meanwhile moves « My list » on: drawn from what is known, asked again when it is old.
        // It failed the last time: asked again, never left there until Mira is restarted.
        _listError = null;
        if (ListShown && _film is null) RenderList();
        return DateTimeOffset.UtcNow - _readAt > Age ? ReadAsync() : Task.CompletedTask;
    }
    public override void ShowAgain() { if (SurpriseOpen) CloseSurprise(); else if (_film is not null) BackToPage(); else Glide.ToTop(_scroll); }

    private async Task ReadAsync()
    {
        if (Shell.Session is not { } session) return;
        var version = ++_version;
        if (_page is null) ShowHead(null);
        if (_page is null && !ListShown) _empty.Show("compass", L("Recherche de titres pour toi…", "Finding titles for you…"),
            L("Ton serveur Jellyfin demande à TMDB les films de tes réalisateurs, de tes acteurs et de tes sagas.", "Your Jellyfin server asks TMDB for the films of your directors, actors and sagas."));
        try
        {
            var page = await DiscoverLoader.LoadAsync(session.Client, Today, session.Lifetime);
            bool downloader;
            try { downloader = await session.Client.IsAdministratorAsync(session.Lifetime) == true || await session.Client.CanUseRelayAsync(session.Lifetime) == true; }
            catch (Exception ex) when (Errors.Expected(ex)) { downloader = _downloader; }
            if (version != _version || !ReferenceEquals(session, Shell.Session)) return;
            // Read again while the page shows (an hour old as it is come back to): what the reader is at stays under their eyes.
            if (_page is not null && _film is null && !ListShown) _offset = _scroll.Offset.Y;
            _page = page; _readAt = DateTimeOffset.UtcNow; _downloader = downloader; _surpriseRefused = null; _surpriseDetails.Clear();
            if (_film is null) { if (ListShown) ShowHead(page); else Render(); }
        }
        catch (OperationCanceledException) when (session.Lifetime.IsCancellationRequested) { }
        // A magazine already on screen stays when its read again fails (M1-7): TMDB not reached, kept as it was (read again
        // next time); Jellyfin not answering, said by the window as for the other pages (« Hors connexion », once). Only an
        // extension too old still replaces it.
        catch (DiscoverException ex) when (_page is not null && ex.Problem != DiscoverProblem.OldExtension) { }
        catch (Exception ex) when (_page is not null && ex is not DiscoverException && Errors.Expected(ex) && version == _version) { throw; }
        catch (DiscoverException ex)
        {
            if (version != _version) return;
            var (title, text) = DiscoverLoader.Words(ex.Problem);
            Problem(ex.Problem == DiscoverProblem.OldExtension ? "refresh" : "warning", title, text, ex.Problem == DiscoverProblem.Unreachable);
        }
        catch (Exception ex) when (Errors.Expected(ex))
        {
            if (version != _version) return;
            Problem("warning", L("Jellyfin ne répond pas", "Jellyfin isn’t answering"), Errors.Friendly(ex), retry: true);
        }
    }
    private void Problem(string icon, string title, string text, bool retry)
    {
        // « My list » does not come from TMDB: nothing of it goes with Discover's page.
        if (ListShown) return;
        _hero.IsVisible = false; if (_film is null) ShowHead(null); _rows.Children.Clear(); _attribution.IsVisible = false;
        if (retry) _empty.Show(icon, title, text, L("Réessayer", "Try again"), () => _ = ReadAsync()); else _empty.Show(icon, title, text);
    }

    /// <summary>The page: its heading and tabs, the magazine of the tab chosen, TMDB's words at the bottom.</summary>
    private void Render()
    {
        if (ListShown)
        {
            RenderList();
            var back = _offset; _offset = 0;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _scroll.Offset = new Vector(0, back), Avalonia.Threading.DispatcherPriority.Loaded);
            return;
        }
        if (_page is not { } page) return;
        _back.IsVisible = false; _hero.IsVisible = false;
        if (Magazine.Issue(page, DiscoverKind.All, Today).Empty) { ShowHead(null); var (title, text) = DiscoverLoader.Empty; Problem("compass", title, text, retry: false); return; }
        ShowHead(page);
        RenderMagazine(page);
        _attribution.Text = Discovery.Attribution; _attribution.IsVisible = true;
        var offset = _offset; _offset = 0;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _scroll.Offset = new Vector(0, offset), Avalonia.Threading.DispatcherPriority.Loaded);
    }
    private DiscoverRow? RowOf(DiscoverTitle film) => _page?.Rows.FirstOrDefault(r => r.Titles.Any(x => x.Key == film.Key));

    /// <summary>A row as Home's, why it is there in a softer ink after its name.</summary>
    private CardRow Row(string name, string why, IReadOnlyList<DiscoverTitle> titles, IReadOnlyList<DiscoverTitle> all)
    {
        var today = Today; var images = Shell.Session?.Images;
        var cards = titles.Select(title => (Control)Card(title, Magazine.CardLine(title, today), images, () => Open(title, new DiscoverRow(DiscoverReason.Person, name, name, why, all)))).ToList();
        return new CardRow(name, cards, place: why.Length > 0 ? why : null);
    }

    /// <summary>A film the library lacks: its poster through the server, its name and year (or when it comes out) under it.</summary>
    public static Button Card(DiscoverTitle title, string line, Images? images, Action open)
    {
        var image = new Image { Stretch = Stretch.UniformToFill };
        var placeholder = new ClampedText { Text = title.Name, FontSize = 13, Foreground = Ui.Faint, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxLines = 4, TextTrimming = TextTrimming.WordEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16), IsHitTestVisible = false };
        var frame = new Grid { ClipToBounds = true, Children = { placeholder, image } };
        var ring = Cards.Ring(Ui.RadiusCard.TopLeft); frame.Children.Add(ring);
        var art = new Border { CornerRadius = Ui.RadiusCard, ClipToBounds = true, Child = frame, Background = Ui.Raised };
        var caption = Ui.Column(2,
            new TextBlock { Text = title.Name, FontSize = 16, FontWeight = FontWeight.ExtraBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 },
            new TextBlock { Text = line, FontSize = 12, Margin = new Thickness(0, 5, 0, 0), Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 });
        var body = new StackPanel { Spacing = 10, Width = 168 };
        body.Children.Add(new AspectBox(1 / 1.48) { Child = art }); body.Children.Add(caption);
        var button = new Button { Content = body, Classes = { "card" } };
        Cards.Hover(button, ring, [placeholder, image]);
        button.Click += (_, _) => open();
        Avalonia.Automation.AutomationProperties.SetName(button, line.Length > 0 ? $"{title.Name}, {line}" : title.Name);
        ToolTip.SetTip(button, title.Name);
        if (images is not null) Ui.LoadWhenVisible(button, image, () => images.TmdbAsync(title.Poster, 360));
        return button;
    }

    /// <summary>The picture at the top for a film: what TMDB said in the list now, what its page adds once it answers.</summary>
    private void ShowHero(DiscoverTitle title, string? why)
    {
        var changed = _shown?.Key != title.Key;
        _shown = title; if (changed) _detail = null;
        _hero.IsVisible = true;
        _eyebrow.Text = why is { Length: > 0 } ? Discovery.NotOwned + "  ·  " + why.ToUpper(Lang.Culture) : Discovery.NotOwned;
        _name.Text = title.Name;
        _overview.Text = title.Overview ?? ""; _overview.MaxLines = _film is null ? 3 : 5;
        _more.IsVisible = _film is null;
        ShowDetail();
        if (!changed || Shell.Session is not { } session) return;
        var version = ++_heroVersion;
        _backdrop.Opacity = 0;
        _ = LoadArtAsync(session, title, version);
        _ = LoadDetailAsync(session, title, version);
    }
    private async Task LoadArtAsync(Session session, DiscoverTitle title, int version)
    {
        var art = await session.Images.TmdbAsync(title.Backdrop ?? title.Poster, 1280, first: true);
        if (version != _heroVersion || art is null) return;
        _backdrop.Source = art; _backdrop.Opacity = 1;
    }
    private async Task LoadDetailAsync(Session session, DiscoverTitle title, int version)
    {
        DiscoverDetail? detail;
        // Without it the film still shows: its year, its summary and « Get ».
        try { detail = await DiscoverLoader.DetailAsync(session.Client, title.Id, session.Lifetime, title.Show); }
        catch (Exception ex) when (ex is OperationCanceledException || Errors.Expected(ex) || ex is System.Text.Json.JsonException) { return; }
        if (version != _heroVersion) return;
        _detail = detail; ShowDetail();
    }
    private void ShowDetail()
    {
        if (_shown is not { } title) return;
        var detail = _detail; var today = Today; var film = _film is not null;
        _facts.Text = Discovery.Facts(title, detail, today);
        _tagline.Text = detail?.Tagline; _tagline.IsVisible = film && !string.IsNullOrEmpty(detail?.Tagline);
        _directed.Text = Discovery.DirectedBy(detail); _directed.IsVisible = film && _directed.Text is { Length: > 0 };
        if (string.IsNullOrEmpty(_overview.Text) && detail?.Title.Overview is { Length: > 0 } overview) _overview.Text = overview;
        _trailer.IsVisible = Discovery.TrailerLink(detail?.Trailer) is not null;
        var coming = title.Coming(today); var downloads = Shell.Offers("downloads");
        _get.IsVisible = !coming && downloads && _downloader;
        _watch.IsVisible = _get.IsVisible && Shell.WatchNowAvailable && !title.Show;
        _note.Text = coming ? L("Pas encore sorti : « Obtenir » viendra avec sa sortie.", "Not out yet: “Get” comes once it’s released.")
            : !_downloader ? L("Pour l’obtenir, demande à l’administrateur de Jellyfin de cocher « Peut télécharger » pour ton compte.", "To get it, ask your Jellyfin administrator to turn on “Can download” for your account.")
            : "";
        _note.IsVisible = _note.Text.Length > 0;
    }

    /// <summary>A film opened from a row: at the top in place of the page's picture, its row below it.</summary>
    private void Open(DiscoverTitle title, DiscoverRow? from)
    {
        if (_film is null) _offset = _scroll.Offset.Y;
        _film = title; _back.IsVisible = true; _empty.Hide(); _head.IsVisible = false;
        ShowHero(title, from?.Title);
        _rows.Children.Clear();
        if (from is not null && from.Titles.Where(x => x.Key != title.Key).ToList() is { Count: > 0 } others) _rows.Children.Add(Row(from.Title, from.Why, others, from.Titles));
        _attribution.Text = Discovery.Attribution; _attribution.IsVisible = true;
        _scroll.Offset = default;
        Motion.Reveal(_top);
        (_get.IsVisible ? _get : _back).Focus();
    }
    /// <summary>From a film back to the page, where it was.</summary>
    public void BackToPage()
    {
        _film = null;
        if (_page is null && !ListShown) { _ = ReadAsync(); return; }
        Render();
        Motion.Reveal(_top);
    }
    private void OpenTrailer() { if (Discovery.TrailerLink(_detail?.Trailer) is { } link) Updates.Open(link); }
    /// <summary>« Get »: Téléchargements with the film searched (its original title in Latin letters, its year), as « Find a better version ».</summary>
    /// <summary>« Watch now »: played while qBittorrent on the PC of Jellyfin brings it in order (MainWindow.WatchNow.cs).</summary>
    private async Task WatchAsync() { if (_shown is { } title && _downloader && Shell.WatchNowAvailable) await Shell.WatchNowAsync(Discovery.WatchTarget(title, _detail)); }
    private void Get() { if (_shown is { } title && _downloader) Shell.SearchDownloads(Discovery.Query(title)); }
}
