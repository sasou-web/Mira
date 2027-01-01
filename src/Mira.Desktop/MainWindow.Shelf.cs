using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// « L'étagère » (ogsas, maquette A, 2026-11-16; CollectionShelf of Core): a grouped collection is one card in Films,
// Séries and Ta bibliothèque, in place of its titles; a click opens its page, built like a title's: its name and facts,
// « Reprendre » across the whole collection, Favori, Vu, « … », a bar with one notch per title, then its titles numbered
// in their watch order (or by release date), each one opening its own page. Home and the search keep the titles.
public partial class MainWindow
{
    /// <summary>
    /// The collections grouped for the account of a client, its choices, when Jellyfin said them in this session (null: kept
    /// in its library cache by an earlier start) and whether a change made in Mira since waits for Jellyfin's next answer.
    /// </summary>
    private (JellyfinClient Client, CollectionShelf.Index Index, Dictionary<string, CollectionShelf.Choice> Choices, DateTimeOffset? Answered, bool Forgotten)? _grouping;
    private static readonly TimeSpan GroupingAge = TimeSpan.FromMinutes(10);
    /// <summary>Read again at the next refresh, which waits for it (a title watched: the cards' progress), kept meanwhile should Jellyfin not answer.</summary>
    private void ForgetGrouping() { ++_groupingTurn; if (_grouping is { } known) _grouping = known with { Forgotten = true }; }
    /// <summary>Jellyfin asked for the grouping, once at a time (a page's refresh and the prefetch share it), at a turn of <see cref="ForgetGrouping"/>.</summary>
    private (JellyfinClient Client, int Turn, Task<CollectionShelf.Index> Asked)? _groupingAsked;
    private int _groupingTurn;
    /// <summary>The collection whose page is open, its titles (in no order), and the order shown.</summary>
    private MediaItem? _shelfBox;
    private List<MediaItem> _shelfTitles = [];
    private IReadOnlyList<string>? _shelfOrder;
    private bool _shelfByRelease, _shelfEditing, _shelfOrderBusy, _returnToShelf;
    private int _shelfVersion;
    /// <summary>What « Reprendre » plays: an episode of the series under way, or a film.</summary>
    private MediaItem? _shelfTarget;
    private IInputElement? _shelfOrigin;

    /// <summary>
    /// The collections grouped for this account (its choices, then the titles of each one), kept a while: a grid's pages
    /// and its quiet refreshes ask for it each time. Kept from the last start, or older than <see cref="GroupingAge"/>, it
    /// groups the page at once and Jellyfin is asked behind it (<see cref="RegroupAsync"/>); after a change made in Mira,
    /// Jellyfin's answer is waited for. None in the demo, or when Jellyfin never said: the titles then show as they are.
    /// </summary>
    private async Task<CollectionShelf.Index> GroupingAsync(JellyfinClient client)
    {
        if (_demo) return CollectionShelf.Index.None;
        if (_grouping is not { } known || !ReferenceEquals(known.Client, client)) return await AskGroupingAsync(client);
        var freshness = CollectionShelf.Freshness(known.Answered, known.Forgotten, DateTimeOffset.UtcNow, GroupingAge);
        if (freshness == CollectionShelf.Known.AsIs) return known.Index;
        if (freshness == CollectionShelf.Known.ShowThenAsk) { _ = RegroupAsync(client); return known.Index; }
        return await AskGroupingAsync(client);
    }
    /// <summary>
    /// Jellyfin asked for the collections grouped and this account's choices, once at a time: its answer kept, in memory and
    /// in the account's library cache (the next start groups with it at once). Jellyfin silent: the grouping known stays.
    /// </summary>
    private Task<CollectionShelf.Index> AskGroupingAsync(JellyfinClient client)
    {
        if (_groupingAsked is { } asking && ReferenceEquals(asking.Client, client) && asking.Turn == _groupingTurn && !asking.Asked.IsCompleted) return asking.Asked;
        var asked = AskGroupingCoreAsync(client, _groupingTurn);
        _groupingAsked = (client, _groupingTurn, asked);
        return asked;
    }
    private async Task<CollectionShelf.Index> AskGroupingCoreAsync(JellyfinClient client, int turn)
    {
        var store = ReferenceEquals(client, _client) ? _store : null;
        try
        {
            var ct = _connectionLifetime.Token;
            var choices = await client.ShelfChoicesAsync(ct);
            var index = await client.ShelvesAsync(choices, ct);
            // Another account meanwhile, or a change made in Mira since it was asked (its answer may come before it): not kept.
            if (!ReferenceEquals(client, _client) || turn != _groupingTurn) return index;
            _grouping = (client, index, choices, DateTimeOffset.UtcNow, false);
            if (store is not null) _ = Task.Run(() => TryCache(() => store.SaveGrouping(index, choices)));
            return index;
        }
        catch (Exception ex) when (ex is OperationCanceledException || IsExpected(ex))
        {
            return _grouping is { } kept && ReferenceEquals(kept.Client, client) ? kept.Index : CollectionShelf.Index.None;
        }
    }
    /// <summary>
    /// Jellyfin asked behind a grouping shown before its answer (kept from the last start, older than <see cref="GroupingAge"/>):
    /// the page shown is grouped again only when the answer differs from what it shows, by a quiet refresh; a refresh under
    /// way takes it as it draws (<see cref="LatestGrouping"/>).
    /// </summary>
    private async Task RegroupAsync(JellyfinClient client)
    {
        var fresh = await AskGroupingAsync(client);
        if (!ReferenceEquals(client, _client) || _demo || InParty || _catalog.Loading || _listRefreshing) return;
        var search = SearchBox.Text.Trim(); var query = CurrentQuery();
        if (!_catalog.Groups(search, query) || _catalog.Shown != _catalog.Key(search, query) || CollectionShelf.Same(_catalog.Grouping, fresh)) return;
        await RefreshAsync(quiet: true);
    }
    /// <summary>The newest grouping of this client's account as a page draws: Jellyfin may have answered since the refresh asked.</summary>
    private CollectionShelf.Index LatestGrouping(JellyfinClient client, CollectionShelf.Index asked) =>
        _grouping is { } known && ReferenceEquals(known.Client, client) ? known.Index : asked;
    /// <summary>
    /// The collections grouped asked once the account's Home is drawn and the start is quiet (a few seconds, the window
    /// idle): Movies, Shows and Your library then open grouped as they stay, rather than wait for them (<see
    /// cref="KnownGroupingAsync"/>) or be grouped again behind the grouping kept from the last start. Not while a film plays.
    /// </summary>
    private async Task PrefetchGroupingAsync(JellyfinClient client)
    {
        try { await Task.Delay(GroupingPrefetch, _connectionLifetime.Token); }
        catch (OperationCanceledException) { return; }
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        if (!ReferenceEquals(client, _client) || _demo || _playing || InParty) return;
        if (_grouping is { } known && ReferenceEquals(known.Client, client) && CollectionShelf.Freshness(known.Answered, known.Forgotten, DateTimeOffset.UtcNow, GroupingAge) == CollectionShelf.Known.AsIs) return;
        await RegroupAsync(client);
    }
    private static readonly TimeSpan GroupingPrefetch = TimeSpan.FromSeconds(4);
    /// <summary>
    /// The collections grouped as last known, even older than <see cref="GroupingAge"/> or kept from the last start (the
    /// refresh reads them again): a cached page shows at once as it will stay. Never read yet, Jellyfin is waited for a
    /// moment, no longer.
    /// </summary>
    private async Task<CollectionShelf.Index> KnownGroupingAsync(JellyfinClient client)
    {
        if (_grouping is { } known && ReferenceEquals(known.Client, client)) return known.Index;
        var asked = GroupingAsync(client);
        return await Task.WhenAny(asked, Task.Delay(GroupingWait)) == asked ? await asked : _catalog.Grouping;
    }
    private static readonly TimeSpan GroupingWait = TimeSpan.FromMilliseconds(1500);
    /// <summary>
    /// The first time Mira groups sagas on its own (none chosen by this account): how many titles went where, once, with
    /// « Annuler », which leaves them as they were (each one « not grouped » for this account). Said as a grouped page
    /// shows them, never for the grouping asked behind Home.
    /// </summary>
    private void TellGroupedOnce()
    {
        if (_settings.CollectionsGroupedTold || _grouping is not { } known || !ReferenceEquals(known.Client, _client)) return;
        var automatic = _catalog.Grouping.Shelves.Where(x => !known.Choices.ContainsKey(x.Box.Id)).ToList();
        if (automatic.Count == 0) return;
        _settings.CollectionsGroupedTold = true; TrySaveSettings();
        SetNotice(CollectionShelf.AutomaticNotice(automatic.Sum(x => x.Titles.Count), automatic.Count), L("Annuler", "Undo"), () => _ = UngroupAllAsync(automatic.Select(x => x.Box).ToList()), sticky: false);
    }
    private async Task UngroupAllAsync(List<MediaItem> boxes)
    {
        if (_client is not { } client) return;
        try { foreach (var box in boxes) await client.SetShelfChoiceAsync(box.Id, x => x with { Grouped = false }, _connectionLifetime.Token); }
        catch (OperationCanceledException) when (_connectionLifetime.IsCancellationRequested) { return; }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); }
        ForgetGrouping(); await RefreshAsync(quiet: true);
    }
    /// <summary>Whether a collection's titles are one card in the library for this account (its choice, else its kind).</summary>
    private bool IsGrouped(MediaItem box)
    {
        if (_grouping is { } known)
        {
            if (known.Choices.TryGetValue(box.Id, out var choice) && choice.Grouped is { } chosen) return chosen;
            if (known.Index.Shelves.Any(x => x.Box.Id == box.Id)) return true;
        }
        return box.Shelf is not null || CollectionShelf.Automatic(box);
    }
    /// <summary>« Regrouper dans la bibliothèque » in a collection's menu, or « Ne plus regrouper »: this account's choice, kept on Jellyfin.</summary>
    private void AddShelfToggle(ItemsControl menu, MediaItem box)
    {
        if (_demo || _client is null) return;
        var grouped = IsGrouped(box);
        menu.Items.Add(MenuAction(grouped ? L("Ne plus regrouper dans la bibliothèque", "Stop grouping in the library") : L("Regrouper dans la bibliothèque", "Group in the library"),
            grouped ? "minus" : "library", () => SetGroupedAsync(box, !grouped, undoable: true)));
    }
    private async Task SetGroupedAsync(MediaItem box, bool grouped, bool undoable)
    {
        if (_client is not { } client) return;
        try { await client.SetShelfChoiceAsync(box.Id, x => x with { Grouped = grouped }, _connectionLifetime.Token); }
        catch (OperationCanceledException) when (_connectionLifetime.IsCancellationRequested) { return; }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); return; }
        ForgetGrouping();
        await RefreshAsync(quiet: true);
        var titles = _grouping?.Index.Shelves.FirstOrDefault(x => x.Box.Id == box.Id)?.Titles.Count ?? box.Shelf?.Count ?? box.ChildCount ?? 0;
        var said = grouped ? CollectionShelf.GroupedNotice(titles, box.DisplayTitle)
            : L($"Les titres de « {box.DisplayTitle} » sont de nouveau dans la bibliothèque.", $"The titles of “{box.DisplayTitle}” are back in the library.");
        if (undoable) SetNotice(said, L("Annuler", "Undo"), () => _ = SetGroupedAsync(box, !grouped, undoable: false), sticky: false);
        else SetNotice(said);
    }

    // —— The collection's page ——
    /// <summary>The title whose picture is at the top of the collection's page.</summary>
    private string? _shelfPicture;
    private async Task ShowShelfAsync(MediaItem box)
    {
        if (DetailOverlay.Visibility != Visibility.Visible) RememberSearch();
        var version = ++_shelfVersion; ClosePreview();
        if (ShelfOverlay.Visibility != Visibility.Visible) _shelfOrigin = Keyboard.FocusedElement;
        // A title's page over it goes: the collection is what was asked for.
        if (DetailOverlay.Visibility == Visibility.Visible) { ++_detailVersion; _returnToDetail = null; _detailTrail.Clear(); _ = Motion.HideAsync(DetailOverlay); }
        AutoSaveSettings(); _ = Motion.HideAsync(SettingsOverlay); _ = Motion.HideAsync(GuideOverlay);
        _shelfBox = box; _shelfTitles = box.Shelf?.ToList() ?? []; _shelfOrder = null; _shelfTarget = null; _shelfEditing = false;
        SmoothScroll.Jump(ShelfScroll);
        // Never black while its picture comes: the BlurHash of the title it picks up at, then the picture over it.
        var lead = box.Shelf is { Count: > 0 } titles ? CollectionShelf.UpNext(titles) is int at ? titles[at] : titles[0] : null;
        ShelfTitle.Text = box.DisplayTitle; ShelfBackdrop.Source = lead is null ? null : DetailBlur(lead); _shelfPicture = null;
        if (ShelfBackdrop.Source is not null) Motion.Fade(ShelfBackdrop, 1, 0);
        DoseButtons(ShelfHero);
        ShowShelfOrderChoice(byRelease: false);
        ShowFavoriteOf(box);
        RenderShelf(loading: _shelfTitles.Count == 0);
        Motion.Reveal(ShelfOverlay, Motion.Slow, 14); UpdateHeroClock();
        _ = Dispatcher.BeginInvoke(() => { if (version == _shelfVersion) ShelfPlay.Focus(); }, DispatcherPriority.Input);
        await LoadShelfAsync(box, version);
        // Opened from a search, its titles still unknown: « Resume » was not there to take the keyboard, left on the card
        // under the page (recette W-q, the Dell, 2026-12-19). Now that they are drawn, the page takes it, unless the person
        // already put it somewhere that shows.
        if (version == _shelfVersion) _ = Dispatcher.BeginInvoke(() =>
        {
            if (version != _shelfVersion || ShelfOverlay.Visibility != Visibility.Visible || ShelfOverlay.IsKeyboardFocusWithin) return;
            if (FocusManager.GetFocusedElement(this) is UIElement { IsVisible: true } focused && !focused.IsDescendantOf(LibraryShell) && !ReferenceEquals(focused, this)) return;
            if (ShelfPlay.IsVisible) ShelfPlay.Focus(); else ShelfOverlay.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }, DispatcherPriority.Loaded);
    }
    /// <summary>The collection's titles from Jellyfin (nested collections flattened), this account's order, then the page drawn again.</summary>
    private async Task LoadShelfAsync(MediaItem box, int version)
    {
        if (_demo || _client is not { } client) { if (version == _shelfVersion) RenderShelf(loading: false); return; }
        try
        {
            var ct = _connectionLifetime.Token;
            var titles = client.CollectionTitlesAsync(box.Id, ct);
            var choices = client.ShelfChoicesAsync(ct);
            var read = await titles;
            if (_store is { } store) await Task.Run(() => TryCache(() => store.ApplyLocalProgress(read)));
            var chosen = await choices;
            if (version != _shelfVersion) return;
            _shelfTitles = _catalog.WithoutTrashed(read); _shelfOrder = chosen.GetValueOrDefault(box.Id)?.Order;
            if (_grouping is { } known && ReferenceEquals(known.Client, client)) _grouping = known with { Choices = chosen };
            RenderShelf(loading: false);
            await LoadShelfTargetAsync(client, version);
        }
        catch (OperationCanceledException) when (_connectionLifetime.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (version != _shelfVersion) return;
            // The titles of the card, if it had them, still show: only their order and progress may be older.
            if (_shelfTitles.Count > 0) { RenderShelf(loading: false); SetError(Friendly(ex)); }
            else ShowShelfState("warning", L("Jellyfin ne répond pas", "Jellyfin isn’t answering"), Friendly(ex), retry: true);
        }
    }
    /// <summary>After playback or a change in Mira: the titles' marks read again, the page staying where it is.</summary>
    private async Task RefreshShelfAsync()
    {
        if (_shelfBox is not { } box || ShelfOverlay.Visibility != Visibility.Visible) return;
        await LoadShelfAsync(box, ++_shelfVersion);
    }
    /// <summary>The titles in the watch order: this account's, the titles added since after it by release date.</summary>
    private List<MediaItem> ShelfOrdered() => CollectionShelf.InOrder(_shelfTitles, _shelfOrder);
    private void RenderShelf(bool loading)
    {
        var ordered = ShelfOrdered();
        var shown = _shelfByRelease && !_shelfEditing ? CollectionShelf.ByRelease(_shelfTitles) : ordered;
        var up = CollectionShelf.UpNext(ordered) is int at ? ordered[at] : null;
        ShelfFacts.Text = _shelfTitles.Count > 0 ? CollectionShelf.Facts(_shelfTitles) : loading ? L("Chargement…", "Loading…") : "";
        ShelfHeading.Text = CollectionShelf.TitlesHeading(_shelfTitles.Count);
        ShelfHead.Visibility = _shelfTitles.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShelfOrderBox.Visibility = _shelfEditing || _shelfTitles.Count < 2 ? Visibility.Collapsed : Visibility.Visible;
        ShelfOrderDone.Visibility = _shelfEditing ? Visibility.Visible : Visibility.Collapsed;
        ShowWatchedOf(_shelfTitles);
        RenderShelfSteps(ordered);
        ShowShelfPlayLabel(up, ordered);
        ShelfActions.Visibility = Visibility.Visible;
        ShelfCards.Children.Clear();
        if (loading)
        {
            ShelfState.Visibility = Visibility.Collapsed;
            // The shapes of the cards to come, pulsing, as the library's grids show them (no line of words).
            var (columns, shapeWidth) = PosterLayout(ShelfWidth());
            var shapes = new WrapPanel { Width = ShelfWidth() };
            for (var i = 0; i < columns; i++) shapes.Children.Add(SkeletonCard(shapeWidth));
            AutomationProperties.SetName(shapes, L("Chargement des titres…", "Loading titles…"));
            ShelfCards.Children.Add(shapes);
            Motion.Pulse(shapes, true, LibraryRevealMs);
            return;
        }
        if (_shelfTitles.Count == 0)
        {
            ShowShelfState("library", L("Rien dans cette collection", "Nothing in this collection yet"),
                L("Ajoute des films ou des séries depuis leur menu : « Ajouter à une collection… ».", "Add movies or shows from their menu: “Add to collection…”."), retry: false);
            return;
        }
        ShelfState.Visibility = Visibility.Collapsed;
        if (_shelfEditing) { RenderShelfEditing(ordered); return; }
        var (_, width) = PosterLayout(ShelfWidth());
        for (var i = 0; i < shown.Count; i++)
        {
            var title = shown[i];
            // Numbered in the watch order, whichever order the page shows.
            var place = ordered.IndexOf(title);
            var card = new MediaCard(title, false, i, _settings, _demo, CollectionShelf.Number(place), CollectionShelf.TitleLine(title), upNext: ReferenceEquals(title, up));
            card.Resize(width);
            card.Click += async (_, _) => await ShowDetailsAsync(title);
            card.HoverEntered += x => x.SetHover(true); card.FocusEntered += x => x.SetHover(true); card.HoverLeft += x => x.SetHover(false);
            var menu = CardMenu(card, false);
            // In its collection, a title can leave it.
            menu.Opened += (_, _) =>
            {
                if (_shelfBox is not { } box || !CollectionRights.Manage) return;
                menu.Items.Add(MenuAction(L("Retirer de la collection", "Remove from collection"), "minus", () => PutInCollectionAsync(title, box.Id, box.Name, false)));
            };
            card.ContextMenu = menu;
            ShelfCards.Children.Add(card);
            _ = card.LoadImageAsync(_images, false);
        }
    }
    /// <summary>The shade under the window's buttons, as a title page's: what its picture needs at the top, whole 160 px down.</summary>
    private void ShelfScroll_ScrollChanged(object sender, ScrollChangedEventArgs e) => ShowTopShade(ShelfHero);
    private double ShelfWidth() => ShelfCards.ActualWidth > 200 ? ShelfCards.ActualWidth : Math.Max(600, ShelfScroll.ActualWidth - 160);
    private void ShelfCards_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged || _shelfEditing) return;
        var (_, width) = PosterLayout(ShelfWidth());
        foreach (var card in ShelfCards.Children.OfType<MediaCard>()) card.Resize(width);
        foreach (var row in ShelfCards.Children.OfType<FrameworkElement>().Where(x => x is not MediaCard)) row.Width = ShelfCards.ActualWidth;
    }
    /// <summary>One notch per title in the watch order: full once watched, partly while under way.</summary>
    private void RenderShelfSteps(List<MediaItem> ordered)
    {
        ShelfSteps.Children.Clear();
        ShelfSteps.Visibility = ordered.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var title in ordered)
        {
            var share = CollectionShelf.Progress(title);
            var notch = new Grid { Margin = new Thickness(0, 0, 3, 0), ToolTip = title.DisplayTitle };
            notch.Children.Add(new Border { Background = Palette.Get("LineStrong"), CornerRadius = new CornerRadius(2) });
            if (share > 0) notch.Children.Add(new Border { Background = Palette.Get("Text"), CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Tag = share });
            notch.SizeChanged += (_, e) => { foreach (var fill in notch.Children.OfType<Border>().Where(x => x.Tag is double)) fill.Width = e.NewSize.Width * (double)fill.Tag; };
            ShelfSteps.Children.Add(notch);
        }
        AutomationProperties.SetHelpText(ShelfSteps, L($"{ordered.Count(CollectionShelf.Watched)} sur {ordered.Count} vus", $"{ordered.Count(CollectionShelf.Watched)} of {ordered.Count} watched"));
    }
    /// <summary>« Reprendre · Nisemonogatari · S01 E04 », « Regarder · … », or « Revoir » from the first title once all are watched.</summary>
    private void ShowShelfPlayLabel(MediaItem? up, List<MediaItem> ordered)
    {
        ShelfPlay.IsEnabled = ordered.Count > 0;
        if (ordered.Count == 0) { ShelfPlay.Content = ActionLabel("play", L("Regarder", "Watch")); return; }
        var title = up ?? ordered[0];
        var episode = _shelfTarget is { Type: "Episode" } next && next.SeriesId == title.Id ? next : null;
        var playing = episode ?? (title.Type == "Movie" ? title : null);
        var resume = playing is not null && playing.Resumable && _settings.RememberPosition;
        var verb = up is null ? L("Revoir", "Watch again") : resume ? L("Reprendre", "Resume") : L("Regarder", "Watch");
        var code = episode is { EpisodeCode: { Length: > 0 } number } ? "  ·  " + number : "";
        ShelfPlay.Content = ActionLabel("play", $"{verb}  ·  {title.DisplayTitle}{code}", resume ? MediaQuality.Left(playing!) : null);
        AutomationProperties.SetName(ShelfPlay, $"{verb} {title.DisplayTitle}");
    }
    /// <summary>The episode a series of the collection picks up at (Jellyfin's next up), and the picture of the title to resume at the top.</summary>
    private async Task LoadShelfTargetAsync(JellyfinClient client, int version)
    {
        var ordered = ShelfOrdered();
        var title = CollectionShelf.UpNext(ordered) is int at ? ordered[at] : ordered.FirstOrDefault();
        if (title is null) return;
        if (_images is { } cache)
        {
            // The same picture as before (the page read again after Vu, after playing): left as it is, no fade from black.
            if (_shelfPicture != title.Id)
            {
                var picture = await cache.PageBackdropAsync(title);
                if (version != _shelfVersion) return;
                if (picture is not null) { ShelfBackdrop.Source = picture; _shelfPicture = title.Id; Motion.Fade(ShelfBackdrop, 1, Motion.Banner, 0, Motion.Soft); DoseButtons(ShelfHero); }
            }
        }
        if (title.Type != "Series") { _shelfTarget = title; return; }
        var next = await NextEpisodeAsync(client, title.Id);
        if (version != _shelfVersion) return;
        _shelfTarget = next;
        ShowShelfPlayLabel(CollectionShelf.UpNext(ordered) is int i ? ordered[i] : null, ordered);
    }
    private async void ShelfPlay_Click(object sender, RoutedEventArgs e)
    {
        var ordered = ShelfOrdered();
        if (ordered.Count == 0) return;
        var up = CollectionShelf.UpNext(ordered) is int at ? ordered[at] : null;
        var title = up ?? ordered[0];
        if (title.Type == "Movie") { await PlayAsync(title, fromStart: up is null, chosen: true); return; }
        // A series: the episode it picks up at; none known (all watched, or Jellyfin silent), its page, where Lecture says what it plays.
        if (up is not null && _shelfTarget is { Type: "Episode" } episode && episode.SeriesId == title.Id) { await PlayAsync(episode, chosen: true); return; }
        await ShowDetailsAsync(title);
    }
    private void ShowFavoriteOf(MediaItem box) => ShowState(ShelfFavorite, "favorite", box.UserData.IsFavorite, box.UserData.IsFavorite ? L("Favori", "Favorite") : L("Ajouter aux favoris", "Add to favorites"),
        box.UserData.IsFavorite ? L("Dans tes favoris. Clique pour la retirer", "In your favorites. Click to remove it") : L("Ajouter aux favoris", "Add to favorites"));
    private void ShowWatchedOf(List<MediaItem> titles)
    {
        var all = titles.Count > 0 && titles.All(CollectionShelf.Watched);
        ShowState(ShelfWatched, "watched", all, all ? L("Vue", "Watched") : L("Marquer la collection comme vue", "Mark collection as watched"),
            all ? L("Toute la collection est vue. Clique pour la marquer comme non vue", "The whole collection is watched. Click to mark it as unwatched") : L("Marquer chaque titre comme vu", "Mark every title as watched"));
    }
    private async void ShelfFavorite_Click(object sender, RoutedEventArgs e)
    {
        if (_shelfBox is not { } box) return;
        // Its glyph at the click (as a title's page); a refusal puts it back.
        ShowState(ShelfFavorite, "favorite", !box.UserData.IsFavorite, "", "");
        await ToggleFavoriteAsync(box);
        ShowFavoriteOf(box); RenderLibrary();
    }
    private async void ShelfWatched_Click(object sender, RoutedEventArgs e)
    {
        if (_shelfBox is not { } box || _shelfTitles.Count == 0) return;
        var played = !_shelfTitles.All(CollectionShelf.Watched);
        ShowState(ShelfWatched, "watched", played, "", "");
        // One request for all its titles: Jellyfin marks each one of a collection (UserPlayedItems on a BoxSet, checked on 12.1).
        // Done, SetPlayedAsync reads the page again itself (RenderAfterUserDataChange): once, not twice.
        if (!await SetPlayedAsync(box, played, _shelfTitles)) ShowWatchedOf(_shelfTitles);
    }
    private void ShelfMore_Click(object sender, RoutedEventArgs e)
    {
        if (_shelfBox is not { } box) return;
        var menu = new ContextMenu { PlacementTarget = ShelfMore, Placement = PlacementMode.Bottom };
        AddShelfToggle(menu, box);
        if (!_demo && _client is not null && _shelfTitles.Count > 1)
            menu.Items.Add(MenuAction(L("Changer l’ordre de visionnage…", "Change the watch order…"), "sliders", () => { StartShelfEditing(); return Task.CompletedTask; }));
        if (_shelfOrder is not null && !_demo && _client is not null)
            menu.Items.Add(MenuAction(L("Revenir à l’ordre de sortie", "Back to release order"), "refresh", () => SaveShelfOrderAsync(null)));
        AddCollectionActions(menu, box);
        if (menu.Items.Count == 0) return;
        menu.IsOpen = true;
    }

    // —— The watch order: chosen once, by this account, kept on Jellyfin beside its other choices ——
    private void ShowShelfOrderChoice(bool byRelease)
    {
        _shelfOrderBusy = true; _shelfByRelease = byRelease;
        (byRelease ? ShelfReleaseOrder : ShelfWatchOrder).IsChecked = true; ShelfOrder.Selected = byRelease ? 1 : 0;
        _shelfOrderBusy = false;
    }
    private void ShelfOrder_Checked(object sender, RoutedEventArgs e)
    {
        if (_shelfOrderBusy || _shelfBox is null) return;
        _shelfByRelease = ReferenceEquals(sender, ShelfReleaseOrder);
        RenderShelf(loading: false); Motion.Reveal(ShelfCards, Motion.Normal, 7);
    }
    private void StartShelfEditing()
    {
        _shelfEditing = true; ShowShelfOrderChoice(byRelease: false);
        RenderShelf(loading: false);
        ShelfHead.BringIntoView();
    }
    private async void ShelfOrderDone_Click(object sender, RoutedEventArgs e)
    {
        _shelfEditing = false;
        await SaveShelfOrderAsync(ShelfOrdered().Select(x => x.Id).ToList());
    }
    /// <summary>The order kept for this account (null: by release date again), then the page and the library drawn again.</summary>
    private async Task SaveShelfOrderAsync(IReadOnlyList<string>? order)
    {
        if (_shelfBox is not { } box || _client is not { } client) return;
        var was = _shelfOrder; _shelfOrder = order; _shelfEditing = false;
        RenderShelf(loading: false);
        try { await client.SetShelfChoiceAsync(box.Id, x => x with { Order = order }, _connectionLifetime.Token); }
        catch (OperationCanceledException) when (_connectionLifetime.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex)) { _shelfOrder = was; RenderShelf(loading: false); SetError(Friendly(ex)); return; }
        ForgetGrouping();
        await LoadShelfTargetAsync(client, _shelfVersion);
    }
    /// <summary>The titles as rows while their order changes: number, name, year, and a step up or down.</summary>
    private void RenderShelfEditing(List<MediaItem> ordered)
    {
        for (var i = 0; i < ordered.Count; i++)
        {
            var place = i; var title = ordered[i];
            var row = new DockPanel { Width = ShelfWidth(), Margin = new Thickness(0, 0, 0, 6) };
            var up = ShelfStep("up", L($"Monter « {title.DisplayTitle} »", $"Move “{title.DisplayTitle}” up"), place > 0, () => MoveShelfTitle(place, -1));
            var down = ShelfStep("down", L($"Descendre « {title.DisplayTitle} »", $"Move “{title.DisplayTitle}” down"), place < ordered.Count - 1, () => MoveShelfTitle(place, 1));
            DockPanel.SetDock(down, Dock.Right); DockPanel.SetDock(up, Dock.Right);
            // « Move up » first for Tab, as on screen (recette W-d, the Dell, 2026-12-19: « Move down » came first).
            KeyboardNavigation.SetTabNavigation(row, KeyboardNavigationMode.Local); KeyboardNavigation.SetTabIndex(up, 0); KeyboardNavigation.SetTabIndex(down, 1);
            row.Children.Add(down); row.Children.Add(up);
            var text = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = CollectionShelf.Number(place), FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Palette.Get("Muted"), Width = 40 });
            text.Children.Add(new TextBlock { Text = title.DisplayTitle, FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = "   " + CollectionShelf.TitleLine(title), FontSize = 13, Foreground = Palette.Get("Muted") });
            row.Children.Add(new Squircle { Background = Palette.Get("Surface"), BorderBrush = Palette.Get("Line"), BorderThickness = new Thickness(1), CornerRadius = Palette.Control, Padding = new Thickness(16, 10, 10, 10), Child = text });
            // Straight to the top or the bottom (17 titles: the last first in one step, not 16): its right-click menu, or
            // Ctrl+Home and Ctrl+End on its arrows.
            var menu = new ContextMenu();
            if (place > 0) menu.Items.Add(MenuAction(L("En premier", "Move to top"), "up", () => { MoveShelfTitleTo(place, true); return Task.CompletedTask; }));
            if (place < ordered.Count - 1) menu.Items.Add(MenuAction(L("En dernier", "Move to bottom"), "down", () => { MoveShelfTitleTo(place, false); return Task.CompletedTask; }));
            if (menu.Items.Count > 0) row.ContextMenu = menu;
            row.PreviewKeyDown += (_, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.Control || e.Key is not (Key.Home or Key.End)) return;
                var top = e.Key == Key.Home;
                if (top ? place > 0 : place < ordered.Count - 1) MoveShelfTitleTo(place, top);
                e.Handled = true;
            };
            ShelfCards.Children.Add(row);
        }
    }
    private Button ShelfStep(string icon, string name, bool enabled, Action move)
    {
        var button = new Button { Style = (Style)FindResource("IconButton"), Content = new Icon { Kind = icon, Width = 16, Height = 16 }, IsEnabled = enabled, Margin = new Thickness(8, 0, 0, 0), ToolTip = name, Tag = icon };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => move();
        return button;
    }
    private void MoveShelfTitle(int index, int step)
    {
        _shelfOrder = CollectionShelf.Move(ShelfOrdered(), index, step);
        RenderShelf(loading: false);
        // The keyboard follows the title it moved.
        var at = Math.Clamp(index + step, 0, ShelfCards.Children.Count - 1);
        if (ShelfCards.Children[at] is DockPanel row && row.Children.OfType<Button>().FirstOrDefault(x => x.IsEnabled && (string?)x.Tag == (step < 0 ? "up" : "down")) is { } again) again.Focus();
    }

    private void MoveShelfTitleTo(int index, bool top)
    {
        _shelfOrder = CollectionShelf.MoveTo(ShelfOrdered(), index, top);
        RenderShelf(loading: false);
        // The keyboard follows the title, at its new place: the arrow that can still move it.
        var at = top ? 0 : ShelfCards.Children.Count - 1;
        if (at >= 0 && ShelfCards.Children[at] is DockPanel row && row.Children.OfType<Button>().FirstOrDefault(x => x.IsEnabled) is { } step) step.Focus();
    }

    private void ShowShelfState(string icon, string title, string hint, bool retry)
    {
        ShelfCards.Children.Clear(); ShelfHead.Visibility = Visibility.Collapsed; ShelfSteps.Visibility = Visibility.Collapsed;
        ShelfStateIcon.Kind = icon; ShelfStateTitle.Text = title; ShelfStateHint.Text = hint;
        ShelfStateRetry.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        ShelfState.Visibility = Visibility.Visible;
        if (_shelfTitles.Count == 0 && retry) { ShelfFacts.Text = ""; ShelfActions.Visibility = Visibility.Collapsed; }
    }
    private async void ShelfRetry_Click(object sender, RoutedEventArgs e)
    {
        if (_shelfBox is not { } box) return;
        var version = ++_shelfVersion; RenderShelf(loading: true);
        await LoadShelfAsync(box, version);
    }
    private async void CloseShelf_Click(object sender, RoutedEventArgs e) => await CloseShelfAsync();
    private async Task CloseShelfAsync()
    {
        ++_shelfVersion; _returnToShelf = false;
        if (_shelfEditing) { _shelfEditing = false; }
        await Motion.HideDrawnAsync(ShelfOverlay, Motion.Normal, () => UncoverLibrary(ShelfOverlay)); UpdateHeroClock();
        _shelfBox = null;
        if (_shelfOrigin is UIElement { IsVisible: true } origin) origin.Focus();
        _shelfOrigin = null;
    }
}
