using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.Discover;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// « Discover » (ogsas, maquette A « La vitrine », 2026-12-04, then « La une », 2026-12-10; DiscoverLoader and Magazine of
// Core): films and series the library lacks, asked to TMDB by Mira's extension on the Jellyfin server (Mira/discover),
// never by this PC. The page itself is a magazine of the week (MainWindow.DiscoverMagazine.cs); a title opens in the same
// place, its picture at the top with « Get », « Watch now », « More info » and the trailer, its row below it. « Get » opens
// Downloads with it searched, for an administrator or an account let download; a title not out yet says when it comes.
public partial class MainWindow
{
    /// <summary>The page as last read, for which account, and when: kept an hour (the server keeps TMDB's answers 12 h).</summary>
    private (JellyfinClient Client, DiscoverPage Page, DateTimeOffset At)? _discover;
    private static readonly TimeSpan DiscoverAge = TimeSpan.FromHours(1);
    private int _discoverVersion;
    /// <summary>The film open (null: the page itself), and where the page was scrolled.</summary>
    private DiscoverTitle? _discoverTitle;
    private double _discoverOffset;
    /// <summary>Which of the page's buttons opened the title shown (<see cref="DiscoverButtons"/>), -1 for none.</summary>
    private int _discoverOpener = -1;
    /// <summary>What the picture at the top shows now, with what its page adds once TMDB answered.</summary>
    private DiscoverTitle? _discoverShown;
    private DiscoverDetail? _discoverDetail;
    private IInputElement? _discoverOrigin;

    private bool DiscoverOpen => DiscoverOverlay.Visibility == Visibility.Visible && DiscoverOverlay.IsHitTestVisible;
    private static DateOnly DiscoverToday => DateOnly.FromDateTime(DateTime.Now);

    /// <summary>In the rail for a signed-in account (never the demo nor a party's guest); an older extension says so on the page.</summary>
    private void ShowDiscoverEntry()
    {
        var offered = !_demo && _client is not null && !InParty;
        DiscoverNav.Visibility = offered ? Visibility.Visible : Visibility.Collapsed;
        if (!offered && DiscoverOverlay.Visibility == Visibility.Visible) { DiscoverOverlay.Visibility = Visibility.Collapsed; UpdateNavigation(); }
    }
    /// <summary>Another account, the demo or none: nothing of this one's page stays.</summary>
    private void ForgetDiscover()
    {
        ++_discoverVersion; _discover = null; _discoverTitle = null; _discoverShown = null; _discoverDetail = null;
        DiscoverOverlay.Visibility = Visibility.Collapsed; ForgetMagazine(); DiscoverRows.Children.Clear(); DiscoverBackdrop.Source = null;
        ++_surpriseVersion; _surpriseRefused = null; _surpriseDetails.Clear(); ClearSurprise(); SurpriseLayer.Visibility = Visibility.Collapsed;
    }

    private async void DiscoverNav_Click(object sender, RoutedEventArgs e)
    {
        // Under a title of the library opened from « My list »: back to the page, where it was.
        if (DiscoverOpen && Covered(DiscoverOverlay)) { if (_discoverTitle is null) _discoverOffset = DiscoverScroll.VerticalOffset; await ShowDiscoverAsync(); return; }
        // Already there: back to the page's top, from a film too.
        if (DiscoverOpen && SurpriseOpen) { await CloseSurpriseAsync(); return; }
        if (DiscoverOpen) { if (_discoverTitle is not null) await BackToDiscoverAsync(); else SmoothScroll.ToTop(DiscoverScroll); return; }
        await ShowDiscoverAsync();
    }

    private async Task ShowDiscoverAsync()
    {
        if (_demo || _client is not { } client || InParty) return;
        if (SettingsOverlay.Visibility == Visibility.Visible) { AutoSaveSettings(); _ = Motion.HideAsync(SettingsOverlay); }
        ClosePreview(); ++_detailVersion; _returnToDetail = null; _ = Motion.HideAsync(GuideOverlay);
        ++_shelfVersion; _returnToShelf = false;
        _discoverOrigin = Keyboard.FocusedElement;
        _discoverTitle = null;
        if (SurpriseOpen) { ++_surpriseVersion; ClearSurprise(); SurpriseLayer.Visibility = Visibility.Collapsed; }
        // At once, never faded in over the library's page (MainWindow.Crossing.cs).
        var comes = ShowFullPage(DiscoverOverlay);
        UpdateNavigation(); UpdateHeroClock();
        var load = Task.CompletedTask;
        // What is known of it at once, read again behind when it is old: never the film left open there last time.
        var read = _discover is { } known && ReferenceEquals(known.Client, client) ? known.At : (DateTimeOffset?)null;
        if (MyListShown || read is not null) RenderDiscover();
        if (read is not { } at || DateTimeOffset.UtcNow - at >= DiscoverAge) load = LoadDiscoverAsync(client);
        if (comes) RaiseFullPage(DiscoverOverlay, DiscoverScroll, DiscoverRows.Children.OfType<FrameworkElement>().Append(DiscoverState).Where(x => x.Visibility == Visibility.Visible));
        await load;
    }

    /// <summary>The page read again from the server: its rows kept on screen meanwhile when they are this account's.</summary>
    private async Task LoadDiscoverAsync(JellyfinClient client)
    {
        var version = ++_discoverVersion; var ct = _connectionLifetime.Token;
        var kept = _discover is { } shown && ReferenceEquals(shown.Client, client);
        if (!kept) ShowDiscoverLoading();
        try
        {
            var page = await DiscoverLoader.LoadAsync(client, DiscoverToday, ct);
            // Who may download: « Get » shows only for them.
            try { await MayDownloadAsync(client); } catch (Exception ex) when (IsExpected(ex)) { }
            if (version != _discoverVersion || !ReferenceEquals(client, _client)) return;
            _discover = (client, page, DateTimeOffset.UtcNow);
            // Left meanwhile: built when it is opened again, never behind the page looked at (ogsas, 2026-12-25: « I go to
            // Discover and change tab at once, a small hitch »; its hundred cards held the next tab still, 266 ms in CI).
            if (_discoverTitle is null && DiscoverOpen)
            {
                if (MyListShown) ShowDiscoverHead(page);
                // Read again behind the page looked at: it stays where it was scrolled to.
                else { if (kept) _discoverOffset = DiscoverScroll.VerticalOffset; RenderDiscover(); }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        // The page on screen stays when it could not be read again (as on the Mac), a film opened from it too: TMDB or
        // Jellyfin is asked again at the next visit. Only an extension too old takes its place.
        catch (Exception ex) when (kept && (ex is DiscoverException { Problem: not DiscoverProblem.OldExtension } || IsExpected(ex))) { }
        catch (DiscoverException ex)
        {
            if (version != _discoverVersion || _discoverTitle is not null) return;
            var (title, text) = DiscoverLoader.Words(ex.Problem);
            ShowDiscoverState(ex.Problem == DiscoverProblem.OldExtension ? "refresh" : "warning", title, text, retry: ex.Problem == DiscoverProblem.Unreachable);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (version != _discoverVersion) return;
            ShowDiscoverState("warning", L("Jellyfin ne répond pas", "Jellyfin isn’t answering"), Friendly(ex), retry: true);
        }
    }

    private void ShowDiscoverLoading()
    {
        if (MyListShown) return;
        DiscoverRows.Children.Clear(); DiscoverHero.Visibility = Visibility.Collapsed; DiscoverAttribution.Visibility = Visibility.Collapsed; ShowDiscoverHead(null);
        DiscoverStateIcon.Kind = "compass";
        DiscoverStateTitle.Text = L("Recherche de titres pour toi…", "Finding titles for you…");
        DiscoverStateHint.Text = L("Ton serveur Jellyfin demande à TMDB les films de tes réalisateurs et de tes sagas, ce qui suit ce que tu as regardé, et les tendances de la semaine.", "Your Jellyfin server asks TMDB for the films of your directors and sagas, what follows what you watched, and this week’s trends.");
        DiscoverRetry.Visibility = Visibility.Collapsed; DiscoverState.Visibility = Visibility.Visible; DiscoverState.Margin = new Thickness(0, 64, 0, 40);
    }
    private void ShowDiscoverState(string icon, string title, string hint, bool retry)
    {
        if (MyListShown) return;
        DiscoverRows.Children.Clear(); DiscoverHero.Visibility = Visibility.Collapsed; ShowDiscoverHead(null);
        DiscoverStateIcon.Kind = icon; DiscoverStateTitle.Text = title; DiscoverStateHint.Text = hint;
        DiscoverRetry.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        DiscoverState.Visibility = Visibility.Visible; DiscoverState.Margin = new Thickness(0, 64, 0, 40);
        DiscoverAttribution.Visibility = Visibility.Collapsed;
    }
    private async void DiscoverRetry_Click(object sender, RoutedEventArgs e) { if (_client is { } client) await LoadDiscoverAsync(client); }

    /// <summary>The page: its heading and tabs, the magazine of the tab chosen (MainWindow.DiscoverMagazine.cs), TMDB's words at the bottom.</summary>
    private void RenderDiscover()
    {
        // It failed the last time: asked again, never left there until Mira is restarted.
        if (MyListShown) { _myListError = null; RenderMyList(found: true); SmoothScroll.Jump(DiscoverScroll, _discoverOffset); _discoverOffset = 0; return; }
        if (_discover is not { } known) return;
        var page = known.Page;
        DiscoverBack.Visibility = Visibility.Collapsed; DiscoverHero.Visibility = Visibility.Collapsed; _discoverShown = null;
        // The page shown last holds something: nothing to look through again.
        if (!MagazineStands(page) && Magazine.Issue(page, DiscoverKind.All, DiscoverToday).Empty) { var (title, text) = DiscoverLoader.Empty; ShowDiscoverState("compass", title, text, retry: false); return; }
        ShowDiscoverHead(page);
        RenderMagazine(page);
        ShowDiscoverAttribution();
        SmoothScroll.Jump(DiscoverScroll, _discoverOffset); _discoverOffset = 0;
    }
    private void ShowDiscoverAttribution() { DiscoverAttribution.Text = Discovery.Attribution; DiscoverAttribution.Visibility = Visibility.Visible; }

    /// <summary>A row as Home's: its name, why in a softer ink beside it, its arrows when it goes past the window.</summary>
    /// <param name="all">The whole row, opened below a film from it (<paramref name="titles"/> leaves that film out).</param>
    private StackPanel DiscoverRowView(string name, string why, IReadOnlyList<DiscoverTitle> titles, IReadOnlyList<DiscoverTitle>? all = null)
    {
        var row = Shelf();
        row.Title.Inlines.Clear();
        row.Title.Inlines.Add(new Run(name));
        if (why.Length > 0) row.Title.Inlines.Add(new Run("   " + why) { FontSize = 14, Foreground = Palette.Get("Muted") });
        var today = DiscoverToday;
        foreach (var title in titles)
        {
            var card = new DiscoverCard(title, Magazine.CardLine(title, today));
            card.Click += (_, _) => _ = OpenDiscoveredAsync(title, name, why, all ?? titles);
            row.Cards.Children.Add(card);
            _ = DiscoverPictureAsync(card, card.LoadImageAsync);
        }
        return row.Section;
    }

    /// <summary>
    /// The picture at the top for a film: its backdrop through the server, « Not in your library » and why, its facts and
    /// summary; what its page adds (length, genres, trailer, who directed it) comes once TMDB answers.
    /// </summary>
    private void ShowDiscoverHero(DiscoverTitle title, string? why, bool more)
    {
        var changed = _discoverShown?.Id != title.Id;
        _discoverShown = title; if (changed) _discoverDetail = null;
        DiscoverHero.Visibility = Visibility.Visible;
        DiscoverEyebrow.Text = why is { Length: > 0 } ? Discovery.NotOwned + "  ·  " + why.ToUpper(Lang.Culture) : Discovery.NotOwned;
        DiscoverName.Text = title.Name;
        DiscoverOverview.Text = title.Overview ?? "";
        DiscoverOverview.MaxHeight = more ? 72 : 120;
        DiscoverMore.Visibility = more ? Visibility.Visible : Visibility.Collapsed;
        ShowDiscoverDetail();
        if (changed)
        {
            DiscoverBackdrop.Source = null; ShadeButtons(DiscoverHero);
            if (_images is { } images) _ = LoadDiscoverBackdropAsync(images, title);
            if (_client is { } client) _ = LoadDiscoverDetailAsync(client, title);
        }
    }
    private async Task LoadDiscoverBackdropAsync(Services.ImageCache images, DiscoverTitle title)
    {
        var bitmap = await images.TmdbAsync(title.Backdrop ?? title.Poster, 1280, first: true);
        if (_discoverShown?.Id != title.Id || bitmap is null) return;
        DiscoverBackdrop.Source = bitmap; Motion.Fade(DiscoverBackdrop, 1, Motion.Normal, 0, Motion.Soft); ShadeButtons(DiscoverHero, Motion.Normal);
    }
    private async Task LoadDiscoverDetailAsync(JellyfinClient client, DiscoverTitle title)
    {
        DiscoverDetail? detail;
        // Without it the film still shows: its year, summary and « Get ».
        try { detail = await DiscoverLoader.DetailAsync(client, title.Id, _connectionLifetime.Token, title.Show); }
        catch (Exception ex) when (ex is OperationCanceledException || IsExpected(ex) || ex is System.Text.Json.JsonException) { return; }
        if (_discoverShown?.Id != title.Id || !ReferenceEquals(client, _client)) return;
        _discoverDetail = detail; ShowDiscoverDetail();
    }
    /// <summary>The facts, the tagline, who directed it, the trailer and « Get » of the film at the top, as known now.</summary>
    private void ShowDiscoverDetail()
    {
        if (_discoverShown is not { } title) return;
        var detail = _discoverDetail; var today = DiscoverToday; var page = _discoverTitle is not null;
        DiscoverFacts.Text = Discovery.Facts(title, detail, today);
        DiscoverTagline.Text = detail?.Tagline ?? ""; DiscoverTagline.Visibility = page && detail?.Tagline is { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        DiscoverDirected.Text = Discovery.DirectedBy(detail) ?? ""; DiscoverDirected.Visibility = page && DiscoverDirected.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (detail is { Title.Overview: { Length: > 0 } overview } && string.IsNullOrEmpty(DiscoverOverview.Text)) DiscoverOverview.Text = overview;
        DiscoverTrailer.Visibility = Discovery.TrailerLink(detail?.Trailer) is null ? Visibility.Collapsed : Visibility.Visible;
        var coming = title.Coming(today);
        var downloads = _torlinkEnabled && _downloadsOffered;
        DiscoverGet.Visibility = !coming && downloads && MayDownload ? Visibility.Visible : Visibility.Collapsed;
        DiscoverWatch.Visibility = !coming && !title.Show && downloads && MayDownload && WatchNowAvailable ? Visibility.Visible : Visibility.Collapsed;
        DiscoverNote.Text = coming ? L("Pas encore sorti : « Obtenir » viendra avec sa sortie.", "Not out yet: “Get” comes once it’s released.")
            : downloads && !MayDownload ? L("Pour l’obtenir, demande à l’administrateur de Jellyfin de cocher « Peut télécharger » pour ton compte.", "To get it, ask your Jellyfin administrator to turn on “Can download” for your account.")
            : "";
        DiscoverNote.Visibility = DiscoverNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A film opened from a row: at the top in place of the page's picture, its row below it.</summary>
    private async Task OpenDiscoveredAsync(DiscoverTitle title, string row, string why, IReadOnlyList<DiscoverTitle> titles)
    {
        // Opened from the page: where it was, and which of its buttons (a tile, a mood) Escape brings the focus back to.
        if (_discoverTitle is null) { _discoverOffset = DiscoverScroll.VerticalOffset; _discoverOpener = Keyboard.FocusedElement is ButtonBase focused ? DiscoverButtons().IndexOf(focused) : -1; }
        _discoverTitle = title;
        DiscoverBack.Visibility = Visibility.Visible; DiscoverState.Visibility = Visibility.Collapsed; DiscoverHead.Visibility = Visibility.Collapsed;
        ShowDiscoverHero(title, row, more: false);
        DiscoverRows.Children.Clear();
        var others = titles.Where(x => x.Key != title.Key).ToList();
        if (others.Count > 0) DiscoverRows.Children.Add(DiscoverRowView(row, why, others, titles));
        ShowDiscoverAttribution();
        SmoothScroll.Jump(DiscoverScroll);
        Motion.Reveal(DiscoverHeroText, Motion.Normal, 10);
        await Dispatcher.InvokeAsync(() => (DiscoverGet.IsVisible ? DiscoverGet : (UIElement)DiscoverBack).Focus(), DispatcherPriority.Input);
    }
    private async void DiscoverBack_Click(object sender, RoutedEventArgs e) => await BackToDiscoverAsync();
    /// <summary>The shade under the window's buttons: none at the top of the page, whole once it has gone 160 px down (as a title page's).</summary>
    private void DiscoverScroll_ScrollChanged(object sender, ScrollChangedEventArgs e) => DiscoverTopShade.Opacity = Math.Clamp(DiscoverScroll.VerticalOffset / 160, 0, 1);
    /// <summary>From a film back to the page, where it was.</summary>
    private async Task BackToDiscoverAsync()
    {
        _discoverTitle = null;
        if (_discover is null && !MyListShown) { if (_client is { } client) await LoadDiscoverAsync(client); return; }
        RenderDiscover();
        Motion.Reveal(DiscoverHeroText, Motion.Normal, 10);
        // The page is made again: the focus goes back to the same tile, never to the scrolling area with no name (Dell,
        // 2026-12-11: Escape from a mood left it there).
        var opener = _discoverOpener; _discoverOpener = -1;
        await Dispatcher.InvokeAsync(() =>
        {
            var buttons = DiscoverButtons();
            if (opener >= 0 && opener < buttons.Count) buttons[opener].Focus();
            else if (DiscoverOverlay.IsKeyboardFocusWithin && Keyboard.FocusedElement is not ButtonBase) (buttons.FirstOrDefault() ?? (UIElement)DiscoverNav).Focus();
        }, DispatcherPriority.Loaded);
    }
    /// <summary>The page's buttons (tiles, moods, tabs of rows) in the order Tab reaches them.</summary>
    private List<ButtonBase> DiscoverButtons()
    {
        var found = new List<ButtonBase>();
        void Walk(DependencyObject parent)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is ButtonBase { IsVisible: true, Focusable: true } button) found.Add(button);
                else Walk(child);
            }
        }
        Walk(DiscoverRows);
        return found;
    }
    /// <summary>Escape: from a film to the page, from the page to the library.</summary>
    private async Task BackFromDiscoverAsync()
    {
        if (SurpriseOpen) { await CloseSurpriseAsync(); return; }
        if (_discoverTitle is not null) { await BackToDiscoverAsync(); return; }
        if (DiscoverOverlay.IsKeyboardFocusWithin) DiscoverNav.Focus();
        await Motion.HideAsync(DiscoverOverlay, Motion.Normal);
        UpdateNavigation(); UpdateHeroClock();
    }

    private async void DiscoverMore_Click(object sender, RoutedEventArgs e)
    {
        if (_discoverShown is not { } title || _discover is not { } known) return;
        var row = known.Page.Rows.FirstOrDefault(r => r.Titles.Any(x => x.Key == title.Key));
        await OpenDiscoveredAsync(title, row?.Title ?? "", row?.Why ?? "", row?.Titles ?? [title]);
    }
    private void DiscoverTrailer_Click(object sender, RoutedEventArgs e)
    {
        if (Discovery.TrailerLink(_discoverDetail?.Trailer) is { } link) OpenWebPage(link.AbsoluteUri);
    }

    /// <summary>« Watch now »: played while qBittorrent on the PC of Jellyfin brings it in order (MainWindow.WatchNow.cs).</summary>
    private async void DiscoverWatch_Click(object sender, RoutedEventArgs e)
    {
        if (_discoverShown is not { } title || title.Show || !MayDownload || !WatchNowAvailable) return;
        await WatchNowAsync(Discovery.WatchTarget(title, _discoverDetail));
    }
    /// <summary>
    /// « Get »: Downloads opens with the film searched (its original title in Latin letters, its year), as « Find a
    /// better version » does; the release is chosen there, sent to the PC of Jellyfin, and placed in the library.
    /// </summary>
    private async void DiscoverGet_Click(object sender, RoutedEventArgs e) { if (_discoverShown is { } title) await GetDiscoveredAsync(title); }
    private async Task GetDiscoveredAsync(DiscoverTitle title)
    {
        if (!MayDownload) return;
        EndUpgrade();
        await ShowTorLinkAsync();
        if (!_serverScreen)
        {
            SetNotice(title.Show ? L("Choisis l’écran de Mira dans Téléchargements pour y chercher cette série.", "Choose Mira’s screen in Downloads to search for this show there.")
                : L("Choisis l’écran de Mira dans Téléchargements pour y chercher ce film.", "Choose Mira’s screen in Downloads to search for this film there."));
            return;
        }
        ServerQueryBox.Text = Discovery.Query(title);
        await SearchServerAsync();
    }
}
