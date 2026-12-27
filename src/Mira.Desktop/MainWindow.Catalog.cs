using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    private bool _filterBusy;
    private List<MediaItem> _heroCandidates = [];
    private string? _heroSelectedId;
    private static string Choice(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";
    private CatalogQuery CurrentQuery() => new(Choice(GenreFilter) is { Length: > 0 } genre ? genre : null,
        int.TryParse(Choice(YearFilter), out var year) ? year : null,
        Choice(WatchedFilter) switch { "played" => true, "unplayed" => false, _ => null }, _catalog.Sort(Choice(SortFilter)), _catalog.Person?.Id, _catalog.Studio?.Id,
        Some(QualityFilter), Some(AudioFilter), Some(SubtitleFilter), int.TryParse(Choice(RatingFilter), out var rating) ? rating : null, _catalog.Studio?.Name);
    private static string? Some(ComboBox box) => Choice(box) is { Length: > 0 } key ? key : null;
    /// <summary>The title page a person's titles were chosen from (<see cref="Catalog.Person"/>).</summary>
    private MediaItem? _personFrom;
    /// <summary>Where that page was scrolled, and the pages it was itself reached from (<see cref="TitleTrail"/>): « Retour » gives them back.</summary>
    private (double Offset, List<(MediaItem Item, double Offset)> Trail) _personFromPlace = (0, []);
    /// <summary>The search a person or a saga was found by (« Personnes », « Sagas »): taken back when their titles are left.</summary>
    private string? _personSearch;
    private string _personReturnView = "home";
    /// <summary>
    /// A name clicked on a title page, or found by a search (<paramref name="search"/>; <paramref name="directed"/> is
    /// then unknown): the library with this person's titles, the page or the search kept to come back to.
    /// </summary>
    private async Task ShowPersonAsync(PersonInfo person, bool? directed, string? search = null)
    {
        if (person.Id is not { Length: > 0 } id) return;
        if (search is not null) RememberSearch();
        var from = search is null ? _detail : null; var view = _catalog.View;
        _personFromPlace = from is null ? (0, []) : (DetailScroll.VerticalOffset, [.. _detailTrail.Pages]);
        KeepPage(); ResetFilters();
        (_catalog.Person, _personFrom, _personSearch, _personReturnView, _catalog.View) = ((id, person.Name, directed), from, search, view, "library");
        ShowPersonFilter();
        await NavigateLibraryAsync();
        if (search is not null) KeyboardOntoPage(FirstPoster);
    }
    /// <summary>
    /// A studio clicked on a title page, or found by a search (<paramref name="search"/>): the library with its titles,
    /// newest first, the page or the search kept to come back to, as for a person.
    /// </summary>
    private async Task ShowStudioAsync(string id, string name, string? search = null)
    {
        if (search is not null) RememberSearch();
        var from = search is null ? _detail : null; var view = _catalog.View;
        _personFromPlace = from is null ? (0, []) : (DetailScroll.VerticalOffset, [.. _detailTrail.Pages]);
        KeepPage(); ResetFilters();
        (_catalog.Studio, _personFrom, _personSearch, _personReturnView, _catalog.View) = ((id, name), from, search, view, "library");
        _filterBusy = true; SortFilter.SelectedItem = SortFilter.Items.OfType<ComboBoxItem>().FirstOrDefault(x => x.Tag?.ToString() == "year") ?? SortFilter.SelectedItem; _filterBusy = false;
        ShowPersonFilter();
        await NavigateLibraryAsync();
        if (search is not null) KeyboardOntoPage(FirstPoster);
    }
    /// <summary>A genre clicked on a title page: Films or Séries (as the title is) filtered on it, as Mira web.</summary>
    private async Task ShowGenreAsync(string genre, string type)
    {
        KeepPage(); ResetFilters(); _catalog.View = type == "Series" ? "Series" : "Movie"; ApplySavedSort();
        // Its names in every language Jellyfin knows it by: « Comédie » finds the titles under « Comedy » too.
        var known = GenreFilter.Items.OfType<ComboBoxItem>().SelectMany(x => (x.Tag?.ToString() ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries))
            .Concat(_pageGenres.Values.SelectMany(x => x).SelectMany(x => x.Value.Split('|')));
        var group = GenreGroups.Of(genre, known);
        _filterBusy = true; GenreFilter.SelectedItem = GenreItem(group.Value, group.Label); _filterBusy = false;
        await NavigateLibraryAsync();
    }
    /// <summary>Back from a person's titles: the page they were chosen from, or the search, over the view it was opened from.</summary>
    private async Task BackFromPersonAsync()
    {
        var title = _personFrom; var search = _personSearch; var view = _personReturnView;
        var person = _catalog.Person?.Id; var studio = _catalog.Studio?.Id;
        ResetFilters(); _catalog.View = view;
        // The list the title was found in, scrolled where it was.
        var recalled = _pages.Recall(PageMemory.KeyOf(_catalog));
        if (recalled is not null) Restore(recalled);
        if (search is not null) { _filterBusy = true; SearchBox.Text = search; _filterBusy = false; }
        await NavigateLibraryAsync(recalled);
        if (title is not null) { _detailTrail.Replace(_personFromPlace.Trail); await ShowDetailsAsync(title, returnTo: _personFromPlace.Offset); }
        // Back on the search: the keyboard on the person or the studio it opened, else in the search box.
        else if (search is not null)
            KeyboardOntoPage(() => PeopleCards.Children.OfType<PersonCard>().FirstOrDefault(x => x.Person.Id == person && x.IsVisible)
                ?? StudioButtons.Children.OfType<Button>().FirstOrDefault(x => x.Tag as string == studio && x.IsVisible) ?? (UIElement)SearchBox);
    }
    /// <summary>The first poster of the page shown, else the chip that takes the person's or studio's titles away.</summary>
    private UIElement? FirstPoster() => PosterCards.Children.OfType<MediaCard>().FirstOrDefault(x => x.IsVisible && x.Focusable) ?? (PersonFilter.IsVisible ? PersonFilter : null);
    /// <summary>
    /// The keyboard onto the page just shown, once drawn, when it was left on nothing: the card that had it went with the
    /// search's results (recette W-h, the Dell, 2026-12-19: a person opened from a search, and back, left the keyboard on
    /// the window, the next Tab starting from Home). Never moved from a control the person already reached meanwhile.
    /// </summary>
    private void KeyboardOntoPage(Func<UIElement?> pick)
    {
        _ = Dispatcher.BeginInvoke(() =>
        {
            if (FocusManager.GetFocusedElement(this) is UIElement { IsVisible: true } focused && !ReferenceEquals(focused, this)) return;
            if (pick() is not { } target) return;
            target.Focus(); FocusManager.SetFocusedElement(this, target); (target as FrameworkElement)?.BringIntoView();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }
    private async void PersonFilter_Click(object sender, RoutedEventArgs e)
    {
        if (_personSearch is not null) { await BackFromPersonAsync(); return; }
        _catalog.Person = null; _catalog.Studio = null; _catalog.Saga = null; _catalog.AllCollections = false; _personFrom = null; ShowPersonFilter(); await RefreshAsync();
    }
    /// <summary>The chip of a person's titles, of a studio's, of a saga's or of every collection: a click takes it off.</summary>
    private void ShowPersonFilter()
    {
        PersonFilter.Visibility = _catalog.Person is null && _catalog.Studio is null && _catalog.Saga is null && !_catalog.AllCollections ? Visibility.Collapsed : Visibility.Visible;
        PersonFilterText.Text = _catalog.Person is { } person ? Catalog.PersonText(person.Name, person.Directed) : _catalog.Studio is { } studio ? studio.Name : _catalog.Saga is { } saga ? saga.Name : _catalog.AllCollections ? L("Collections", "Collections") : "";
        // Said by its name, as the other chips are: a studio's was « Remove the person filter » for a screen reader.
        System.Windows.Automation.AutomationProperties.SetName(PersonFilter, L($"Retirer le filtre {PersonFilterText.Text}", $"Remove the {PersonFilterText.Text} filter"));
        // « Random » draws a title, never a collection: not on the page of every collection.
        RandomButton.Visibility = _catalog.AllCollections ? Visibility.Collapsed : Visibility.Visible;
        // A row with no room left says it takes none before and after: the chips would keep the place they had until the window changes.
        CatalogTools.InvalidateMeasure();
    }
    private void InitializeFilters()
    {
        Motion.SetRadius(PersonFilter, Palette.Popover);
        PopulateFilters(new CatalogFilters());
        LibraryFilter.Items.Add(new ComboBoxItem { Content = L("Toutes les bibliothèques", "All libraries"), Tag = "" }); LibraryFilter.SelectedIndex = 0;
    }
    /// <param name="languages">Audio and subtitle languages offered: Jellyfin 12 or later (<see cref="LibraryFilters.LanguagesSupported"/>).</param>
    /// <summary>This account's libraries, genres, years and languages read from Jellyfin (false until it answered them).</summary>
    private bool _choicesLoaded, _choicesLoading;
    /// <summary>The genres, years and server version offered: kept from the last start (KeptHome), then as Jellyfin said them.</summary>
    private LibraryChoices? _choicesKept;
    /// <summary>
    /// The account's libraries, genres, years and languages, read at the first refresh Jellyfin answers: at once, or
    /// only when it comes back (Mira opened at sign-in before Jellyfin, the network still down). Jellyfin silent again:
    /// tried at the next refresh that reaches it, which already says what failed.
    /// </summary>
    private async Task LoadLibraryChoicesAsync(JellyfinClient client)
    {
        if (_choicesLoaded || _choicesLoading || _demo || InParty || !ReferenceEquals(_client, client)) return;
        _choicesLoading = true; var changes = _libraryChanges;
        var ct = _connectionLifetime.Token;
        try
        {
            _ = LearnServerIdAsync(client); _ = LearnNameAsync(client);
            // Already asked for Home's rows (LibrariesAsync): in at once, shown before the filters come.
            var libraries = await LibrariesAsync(client);
            if (!ReferenceEquals(_client, client)) return;
            ShowLibraries(libraries);
            // For the next start: its « New in … » rows and the filter's choices before Jellyfin answers (KeptHome).
            if (_store is { } store) _ = Task.Run(() => TryCache(() => store.SaveLibraries(libraries)));
            // Genres and years, and the server's version (languages offered from 12 on), asked together.
            var filtering = client.FiltersAsync(ct: ct);
            string? version = null;
            try { version = await client.ServerVersionAsync(ct); } catch (Exception ex) when (IsExpected(ex)) { }
            var filters = await filtering;
            if (!ReferenceEquals(_client, client)) return;
            // Its version unread this time: the one kept stays (a server's version does not change in a minute).
            var choices = new LibraryChoices(filters, version ?? _choicesKept?.ServerVersion);
            // The same as those kept from the last start, already offered: nothing redrawn, a genre already chosen stays.
            if (!choices.Same(_choicesKept))
            {
                PopulateFilters(filters, LibraryFilters.LanguagesSupported(choices.ServerVersion), keepChosen: _choicesKept is not null);
                // A genre come or gone while Mira was open: the chips of Films and Séries read again too, at their next drawing.
                if (changes > 0) _pageGenresAsked.Clear();
            }
            // Asked once for every page that offers both kinds (ShowFilterChoicesAsync), even when nothing changed.
            else _filterChoices["Movie,Series"] = Task.FromResult(filters);
            _choicesKept = choices; ShowFileFilters();
            if (_store is { } kept) _ = Task.Run(() => TryCache(() => kept.SaveChoices(choices)));
            // Changed again while they came: the next refresh asks once more.
            _choicesLoaded = changes == _libraryChanges;
            // Films or Séries opened meanwhile keep their own genres and years, not both kinds'.
            _ = ShowFilterChoicesAsync();
            // The libraries TorLink places into, now that Jellyfin says them.
            _ = RefreshTorLinkLibrariesAsync();
        }
        // Silent again, or signed out meanwhile: the next refresh that reaches Jellyfin tries again.
        catch (Exception ex) when (IsExpected(ex) || ex is OperationCanceledException || (!ReferenceEquals(_client, client) && ex is ObjectDisposedException)) { }
        finally { if (ReferenceEquals(_client, client)) _choicesLoading = false; }
    }
    /// <summary>
    /// The account's libraries (UserViews), asked once for Home's rows and for the choices above (twice per start before
    /// 2026-12-06): kept for the connection, asked again only after a failure or once Jellyfin says its library changed
    /// (<see cref="LibraryChanged"/>). Cancelled with the connection; each caller waits with its own token.
    /// </summary>
    private (JellyfinClient Client, Task<List<LibrarySection>> Asked)? _librariesAsked;
    private Task<List<LibrarySection>> LibrariesAsync(JellyfinClient client)
    {
        if (_librariesAsked is { } known && ReferenceEquals(known.Client, client) && !known.Asked.IsFaulted && !known.Asked.IsCanceled) return known.Asked;
        var asked = client.LibrariesAsync(_connectionLifetime.Token);
        // A failure its callers no longer wait for (a refresh cancelled meanwhile) is not a fault to write down.
        _ = asked.ContinueWith(static failed => failed.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        _librariesAsked = (client, asked);
        return asked;
    }
    /// <summary>How many times Jellyfin said its library changed on this connection.</summary>
    private int _libraryChanges;
    /// <summary>
    /// Jellyfin says titles or libraries came, changed or went, or may have while it was not heard: the libraries, genres and
    /// years asked once per connection are asked again at the refresh that follows. A library made, renamed or removed
    /// showed only once Mira was opened again (B1-16).
    /// </summary>
    private void LibraryChanged() { _libraryChanges++; _librariesAsked = null; _choicesLoaded = false; _filterChoices.Clear(); _choicesShown = ""; }
    /// <summary>The libraries listed in Réglages and offered by the Library filter, as last drawn: the same list is not drawn again.</summary>
    private List<LibrarySection>? _librariesShown;
    /// <summary>
    /// The account's libraries: their « New in … » rows on Home, their line in Réglages and in the Library filter. Kept from
    /// the last start (<see cref="KeptHome"/>), then as Jellyfin says them: drawn again only when they changed.
    /// </summary>
    private void ShowLibraries(List<LibrarySection> libraries)
    {
        _homeLibraries = libraries;
        // Films, series and mixed libraries only: Musique, Photos or Vidéos perso would open an empty page.
        var shown = libraries.Where(x => LibrarySection.Browsed(x.CollectionType)).ToList();
        if (_librariesShown is { } known && known.SequenceEqual(shown)) return;
        _librariesShown = shown;
        LibrariesPanel.Children.Clear();
        _filterBusy = true;
        var chosen = Choice(LibraryFilter);
        LibraryFilter.Items.Clear(); LibraryFilter.Items.Add(new ComboBoxItem { Content = L("Toutes les bibliothèques", "All libraries"), Tag = "" }); LibraryFilter.SelectedIndex = 0;
        foreach (var library in shown) AddLibraryButton(library.Name, library.Id);
        LibrariesFold.State = shown.Count.ToString(Lang.Culture);
        if (chosen.Length > 0) LibraryFilter.SelectedItem = LibraryFilter.Items.OfType<ComboBoxItem>().FirstOrDefault(x => x.Tag?.ToString() == chosen) ?? LibraryFilter.Items[0];
        _filterBusy = false;
    }
    /// <summary>Another account opens: nothing of the previous one's libraries, genres, years or languages stays offered.</summary>
    private void ForgetLibraryChoices()
    {
        _choicesLoaded = _choicesLoading = false; _libraryChanges = 0; _homeLibraries = []; _librariesAsked = null; _librariesShown = null; _choicesKept = null;
        _filterBusy = true;
        LibraryFilter.Items.Clear(); LibraryFilter.Items.Add(new ComboBoxItem { Content = L("Toutes les bibliothèques", "All libraries"), Tag = "" }); LibraryFilter.SelectedIndex = 0;
        GenreFilter.SelectedIndex = YearFilter.SelectedIndex = AudioFilter.SelectedIndex = SubtitleFilter.SelectedIndex = 0;
        _filterBusy = false;
        PopulateFilters(new CatalogFilters());
        _filterChoices.Clear(); _choicesShown = "";
    }
    /// <param name="keepChosen">Jellyfin's choices replacing those kept from the last start: a genre or year already chosen stays (FillChoices).</param>
    private void PopulateFilters(CatalogFilters filters, bool languages = false, bool keepChosen = false)
    {
        _filterBusy = true;
        Fill(QualityFilter, LibraryFilters.Qualities()); Fill(RatingFilter, LibraryFilters.Ratings());
        Fill(AudioFilter, languages ? LibraryFilters.Audio() : [LibraryFilters.Audio()[0]]); Fill(SubtitleFilter, LibraryFilters.Subtitles(languages));
        AudioField.Visibility = languages ? Visibility.Visible : Visibility.Collapsed;
        _filterChoices.Clear(); _filterChoices["Movie,Series"] = Task.FromResult(filters); _choicesShown = "";
        FillChoices(filters, "Movie,Series");
        if (!keepChosen) GenreFilter.SelectedIndex = YearFilter.SelectedIndex = 0;
        _filterBusy = false;
    }
    /// <summary>The genres and years Jellyfin lists for each page's kind of title (read once per connection).</summary>
    private readonly Dictionary<string, Task<CatalogFilters>> _filterChoices = [];
    private string _choicesShown = "";
    private string ChoiceTypes => _catalog.View switch { "Movie" => "Movie", "Series" => "Series", _ => "Movie,Series" };
    /// <summary>« Picture » and « Subtitles » where Jellyfin can answer them (<see cref="LibraryFilters.FilesSupported"/>): before 12, on Films alone.</summary>
    private void ShowFileFilters()
    {
        var offered = _demo || LibraryFilters.FilesSupported(_choicesKept?.ServerVersion, ChoiceTypes);
        QualityField.Visibility = SubtitleField.Visibility = offered ? Visibility.Visible : Visibility.Collapsed;
        if (offered || QualityFilter.SelectedIndex <= 0 && SubtitleFilter.SelectedIndex <= 0) return;
        var busy = _filterBusy; _filterBusy = true; QualityFilter.SelectedIndex = SubtitleFilter.SelectedIndex = 0; _filterBusy = busy;
    }
    /// <summary>
    /// Genre and Year offer what the page holds: on Films, the films' genres and years, never a series' one that gave an
    /// empty page (the Dell, 2026-11-14). The choice made stays, added back if this page's list lacks it.
    /// </summary>
    private async Task ShowFilterChoicesAsync()
    {
        var types = ChoiceTypes;
        if (types == _choicesShown || _demo || _client is not { } client) return;
        // Both kinds': LoadLibraryChoicesAsync asks for them at the refresh Jellyfin answers. Home asked too as an account
        // opened, once with the connection before it, already cancelled: three times the same two requests (2026-12-27).
        if (types == "Movie,Series" && !_choicesLoaded && !InParty && !_filterChoices.ContainsKey(types)) return;
        if (!_filterChoices.TryGetValue(types, out var task)) _filterChoices[types] = task = client.FiltersAsync(types, _connectionLifetime.Token);
        CatalogFilters filters;
        try { filters = await task; }
        catch (Exception ex) when (ExpectedErrors.Are(ex)) { _filterChoices.Remove(types); return; }
        if (!ReferenceEquals(_client, client) || ChoiceTypes != types) return;
        _filterBusy = true; FillChoices(filters, types); _filterBusy = false;
    }
    private void FillChoices(CatalogFilters filters, string types)
    {
        _choicesShown = types;
        var genre = GenreFilter.SelectedItem as ComboBoxItem; var year = (YearFilter.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";
        var (genreTag, genreLabel) = (genre?.Tag?.ToString() ?? "", genre?.Content?.ToString() ?? "");
        GenreFilter.Items.Clear(); GenreFilter.Items.Add(new ComboBoxItem { Content = L("Tous", "All"), Tag = "" });
        // One line per label: two groups of the same name (« Comedy » twice on the Dell) are one choice of all their names.
        foreach (var same in GenreGroups.FromNames(filters.Genres).GroupBy(x => x.Label, StringComparer.CurrentCultureIgnoreCase))
            GenreFilter.Items.Add(new ComboBoxItem { Content = same.First().Label, Tag = string.Join('|', same.SelectMany(x => x.Value.Split('|')).Distinct(StringComparer.Ordinal)) });
        YearFilter.Items.Clear(); YearFilter.Items.Add(new ComboBoxItem { Content = L("Toutes", "All"), Tag = "" });
        foreach (var each in filters.Years.OrderDescending()) YearFilter.Items.Add(new ComboBoxItem { Content = each.ToString(), Tag = each.ToString() });
        GenreFilter.SelectedItem = genreTag.Length == 0 ? GenreFilter.Items[0] : GenreItem(genreTag, genreLabel);
        YearFilter.SelectedItem = year.Length == 0 ? YearFilter.Items[0]
            : YearFilter.Items.OfType<ComboBoxItem>().FirstOrDefault(x => x.Tag?.ToString() == year) ?? Added(YearFilter, new ComboBoxItem { Content = year, Tag = year });
        static ComboBoxItem Added(ComboBox box, ComboBoxItem item) { box.Items.Add(item); return item; }
    }
    /// <summary>
    /// The Genre filter's line for these names: the same, or one sharing a name or the label (its names joined), or a new
    /// one; never a second « Comedy » for a genre chosen from a chip or a title page.
    /// </summary>
    private ComboBoxItem GenreItem(string value, string label)
    {
        var lines = GenreFilter.Items.OfType<ComboBoxItem>().Skip(1).ToList();
        if (lines.FirstOrDefault(x => x.Tag?.ToString() == value) is { } same) return same;
        var names = value.Split('|', StringSplitOptions.RemoveEmptyEntries);
        if (lines.FirstOrDefault(x => (x.Tag?.ToString() ?? "").Split('|').Intersect(names, StringComparer.OrdinalIgnoreCase).Any()
            || string.Equals(x.Content?.ToString(), label, StringComparison.CurrentCultureIgnoreCase)) is { } near)
        {
            near.Tag = string.Join('|', (near.Tag?.ToString() ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).Concat(names).Distinct(StringComparer.OrdinalIgnoreCase));
            return near;
        }
        var added = new ComboBoxItem { Content = label, Tag = value }; GenreFilter.Items.Add(added); return added;
    }
    /// <summary>A list of choices of <see cref="LibraryFilters"/>, the one chosen kept when it is still there.</summary>
    private static void Fill(ComboBox box, IEnumerable<FilterChoice> choices)
    {
        var kept = Choice(box); box.Items.Clear();
        foreach (var choice in choices) box.Items.Add(new ComboBoxItem { Content = choice.Label, Tag = choice.Key });
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(x => x.Tag?.ToString() == kept) ?? box.Items.OfType<ComboBoxItem>().FirstOrDefault();
    }
    private void ResetFilters()
    {
        _filterBusy = true; SearchBox.Text = ""; _catalog.ParentId = null; _catalog.Favorites = false; _catalog.Person = null; _catalog.Studio = null; _catalog.Saga = null; _catalog.AllCollections = false; _personFrom = null; _personSearch = null; _seeAllFromHome = false;
        GenreFilter.SelectedIndex = YearFilter.SelectedIndex = WatchedFilter.SelectedIndex = SortFilter.SelectedIndex = LibraryFilter.SelectedIndex = 0;
        QualityFilter.SelectedIndex = RatingFilter.SelectedIndex = AudioFilter.SelectedIndex = SubtitleFilter.SelectedIndex = 0;
        _filterBusy = false; ShowFavoritesFilter(); ShowPersonFilter();
    }
    private async void Favorites_Click(object sender, RoutedEventArgs e) { _catalog.Favorites = !_catalog.Favorites; ShowFavoritesFilter(); await RefreshAsync(); }
    /// <summary>Lit like the rail's current page while only the favourites show; a second click shows everything again.</summary>
    private void ShowFavoritesFilter()
    {
        if (_catalog.Favorites) { FavoritesFilter.Background = Palette.Get("Text"); FavoritesFilter.Foreground = FavoritesIcon.Foreground = Palette.Get("OnAccent"); }
        else { FavoritesFilter.ClearValue(BackgroundProperty); FavoritesFilter.ClearValue(ForegroundProperty); FavoritesIcon.ClearValue(Views.Icon.ForegroundProperty); }
        System.Windows.Automation.AutomationProperties.SetName(FavoritesFilter, _catalog.Favorites ? L("Favoris seulement, activé", "Favorites only, on") : L("Favoris seulement", "Favorites only"));
        FavoritesFilter.ToolTip = _catalog.Favorites ? L("Afficher tous les titres", "Show all titles") : L("Afficher seulement tes favoris", "Show only your favorites");
    }
    /// <summary>The title « Random » opened last, never drawn twice in a row (<see cref="RandomTitle.Pick"/>).</summary>
    private string? _randomLast;
    private bool _randomBusy;
    /// <summary>« Random » (point 19): the page of a title drawn among this page's (its filters, library, favorites), nothing played.</summary>
    private async void Random_Click(object sender, RoutedEventArgs e)
    {
        if (_randomBusy) return;
        _randomBusy = true; RandomButton.IsEnabled = false;
        try
        {
            var search = SearchBox.Text.Trim(); var types = RandomTitle.Types(_catalog.Asked(search));
            List<MediaItem> drawn;
            if (_demo) drawn = [.. (_demoItems ?? []).Where(x => types.Split(',').Contains(x.Type) && (!_catalog.Favorites || x.UserData.IsFavorite)).OrderBy(_ => Random.Shared.Next()).Take(RandomTitle.Drawn)];
            else if (_client is { } client) drawn = await client.RandomAsync(types, _catalog.Parent, _catalog.View != "home" && _catalog.Favorites, CurrentQuery());
            else return;
            if (RandomTitle.Pick(drawn, _randomLast) is not { } pick) { SetNotice(L("Aucun titre à tirer sur cette page.", "No title to draw on this page.")); return; }
            _randomLast = pick.Id;
            await ShowDetailsAsync(pick);
        }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); }
        finally { _randomBusy = false; RandomButton.IsEnabled = _catalog.Items.Count > 0; }
    }
    // « Réinitialiser » puts the sort back too: the page's default from now on.
    private async void ResetFilters_Click(object sender, RoutedEventArgs e) { var page = _catalog.SortPage; ResetFilters(); if (page == _catalog.SortPage) KeepSort(); await RefreshAsync(); }
    /// <summary>The genre, year, progress and library choices, folded behind « Filtrer » until asked for (a genre clicked opens them).</summary>
    private bool _filtersOpen;
    private void FiltersToggle_Click(object sender, RoutedEventArgs e)
    {
        _filtersOpen = !_filtersOpen; ShowFilters();
        // Over the grid at once, no slide (ogsas, 2026-11-12: nothing that moves for a button).
        if (_filtersOpen) GenreFilter.Focus();
    }
    /// <summary>The filters folded: Escape, a click outside them, another page.</summary>
    private void CloseFilters(bool focusToggle = false)
    {
        if (!_filtersOpen) return;
        _filtersOpen = false; ShowFilters();
        if (focusToggle) FiltersToggle.Focus();
    }
    private ComboBox[] FilterBoxes => [GenreFilter, YearFilter, WatchedFilter, LibraryFilter, QualityFilter, RatingFilter, AudioFilter, SubtitleFilter];
    /// <summary>
    /// A press outside the open filters folds them; one on the grid is taken by it (a poster under the pointer is not
    /// opened by the click meant to close). Their own lists drop down in windows of their own: while one is open, the
    /// press only closes that list, as WPF does.
    /// </summary>
    private void FoldFiltersOnPress(MouseButtonEventArgs e)
    {
        if (!_filtersOpen || !CatalogFilters.IsVisible || FilterBoxes.Any(x => x.IsDropDownOpen)) return;
        if (e.OriginalSource is not DependencyObject source || Within(source, CatalogFilters) || Within(source, FiltersToggle)) return;
        CloseFilters();
        if (Within(source, LibraryRows)) e.Handled = true;
    }
    private static bool Within(DependencyObject? node, DependencyObject ancestor)
    {
        for (; node is not null; node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (node == ancestor) return true;
        return false;
    }
    /// <summary>
    /// Each filter that narrows the list, as a chip beside « Trier par »: seen with the filters folded, removed by its ✕.
    /// Genre has its own chips on Films and Séries. The chip of a person's page (<see cref="ShowPersonFilter"/>) stays first.
    /// </summary>
    private void RenderActiveFilters()
    {
        var genreChips = GenreChipsScroll.Visibility == Visibility.Visible;
        var chosen = FilterBoxes.Where(x => x.SelectedIndex > 0 && x.SelectedItem is ComboBoxItem && !(x == GenreFilter && genreChips)).ToList();
        if (ActiveFilters.Children.OfType<Button>().Where(x => x != PersonFilter).Select(x => x.Tag).SequenceEqual(chosen.Select(x => (object)x.SelectedItem))) return;
        ActiveFilters.Children.RemoveRange(1, ActiveFilters.Children.Count - 1);
        foreach (var box in chosen)
        {
            var label = (box.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "";
            // The ✕ first in its room, whatever the length of the name (a library's).
            var content = new DockPanel(); var remove = new Views.Icon { Kind = "close", Width = 11, Height = 11, Margin = new Thickness(9, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Palette.Get("Muted") };
            DockPanel.SetDock(remove, Dock.Right); content.Children.Add(remove);
            content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var chip = new Button { Content = content, Tag = box.SelectedItem, Style = (Style)FindResource("Quiet"), Padding = new Thickness(14, 6, 11, 6), Margin = new Thickness(0, 2, 8, 2), FontSize = 13 };
            Motion.SetRadius(chip, Palette.Popover);
            System.Windows.Automation.AutomationProperties.SetName(chip, L($"Retirer le filtre {label}", $"Remove the {label} filter"));
            chip.Click += (_, _) => box.SelectedIndex = 0;
            ActiveFilters.Children.Add(chip);
        }
    }
    /// <summary>
    /// « Filtrer », or « Filtres · 2 » lit like the favourites while filters narrow the list, folded or not: a list
    /// shorter than expected always says why. Recherche and « Sur ce PC » have none.
    /// </summary>
    private static double TextWidth(TextBlock like, string text)
    {
        var copy = new TextBlock { Text = text, FontFamily = like.FontFamily, FontSize = like.FontSize, FontWeight = like.FontWeight, FontStyle = like.FontStyle, FontStretch = like.FontStretch };
        copy.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return copy.DesiredSize.Width;
    }
    private void ShowFilters()
    {
        var browsing = _catalog.View is not ("search" or "offline");
        CatalogTools.Visibility = browsing ? Visibility.Visible : Visibility.Collapsed;
        CatalogFilters.Visibility = browsing && _filtersOpen ? Visibility.Visible : Visibility.Collapsed;
        FiltersSummary.Text = ItemCount.Text;
        if (browsing) { ShowFileFilters(); _ = ShowFilterChoicesAsync(); }
        // « Dernière lecture » only on Films or Séries (CatalogQuery.Offered); a page that had it goes back to the default.
        if (SortFilter.Items.OfType<ComboBoxItem>().FirstOrDefault(x => x.Tag?.ToString() == "played") is { } played)
        {
            var offered = CatalogQuery.Offered("played", _catalog.Types);
            played.Visibility = offered ? Visibility.Visible : Visibility.Collapsed;
            if (!offered && SortFilter.SelectedItem == played) { _filterBusy = true; SortFilter.SelectedIndex = 0; _filterBusy = false; }
        }
        var count = _catalog.FilterCount(CurrentQuery());
        FiltersText.Text = Catalog.FiltersLabel(count);
        // As wide as « Filtres · 8 » from the start: a filter chosen no longer widens the button and pushes « Trier par ».
        // The width goes on the button, not the label, so that icon and label stay centered like the other buttons' (a wider label left « Filter » against the left edge).
        if (FiltersToggle.MinWidth == 0)
        {
            var label = Math.Ceiling(Math.Max(TextWidth(FiltersText, Catalog.FiltersLabel(0)), TextWidth(FiltersText, Catalog.FiltersLabel(8))));
            FiltersToggle.MinWidth = FiltersToggle.Padding.Left + FiltersToggle.Padding.Right + FiltersToggle.BorderThickness.Left + FiltersToggle.BorderThickness.Right + FiltersIcon.Width + FiltersIcon.Margin.Left + FiltersIcon.Margin.Right + label;
        }
        // « Réinitialiser » only once there is something to reset, as on the Mac.
        FiltersReset.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (count > 0) { FiltersToggle.Background = Palette.Get("Text"); FiltersToggle.Foreground = FiltersIcon.Foreground = Palette.Get("OnAccent"); }
        else { FiltersToggle.ClearValue(BackgroundProperty); FiltersToggle.ClearValue(ForegroundProperty); FiltersIcon.ClearValue(Views.Icon.ForegroundProperty); }
        System.Windows.Automation.AutomationProperties.SetName(FiltersToggle, (count > 0 ? FiltersText.Text : L("Filtrer", "Filter")) + (_filtersOpen ? L(", ouverts", ", open") : ""));
        RenderGenreChips(); RenderActiveFilters();
    }
    private async void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || _filterBusy) return;
        if (sender == SortFilter) KeepSort();
        await RefreshAsync();
    }
    /// <summary>The sort chosen kept for this page from one launch to the next (SavedSorts), never a filter; not that of a search.</summary>
    private void KeepSort()
    {
        if (_catalog.SortPage is not { } page || SearchBox.Text.Trim().Length > 0) return;
        var sorts = SavedSorts.With(_settings.Sorts, page, Choice(SortFilter) is { Length: > 0 } sort ? sort : SavedSorts.Default);
        if (sorts != _settings.Sorts) { _settings.Sorts = sorts; TrySaveSettings(); }
    }
    /// <summary>The sort kept for the page about to show (SavedSorts), chosen without a refresh: the page's own asks Jellyfin.</summary>
    private void ApplySavedSort()
    {
        var sort = SavedSorts.Of(_settings.Sorts, _catalog.SortPage, _catalog.Types);
        _filterBusy = true; SortFilter.SelectedItem = SortFilter.Items.OfType<ComboBoxItem>().FirstOrDefault(x => x.Tag?.ToString() == sort) ?? SortFilter.Items[0]; _filterBusy = false;
    }
    private async void LibraryFilter_Changed(object sender, SelectionChangedEventArgs e)
    { if (_initializing || _filterBusy) return; _catalog.ParentId = Choice(LibraryFilter) is { Length: > 0 } id ? id : null; await RefreshAsync(); }
    /// <summary>Recherche, a page of its own: what was typed there stays (Ctrl+K selects it); filters of another page do not follow.</summary>
    private async void SearchNav_Click(object sender, RoutedEventArgs e)
    {
        // Shown before the page is drawn (it may wait for the cache): the field takes the first letter typed.
        var work = GoToPageAsync("search", keepSearch: _catalog.View == "search");
        CatalogHeader.Visibility = SearchField.Visibility = Visibility.Visible;
        SearchBox.Focus(); SearchBox.SelectAll(); await work;
    }
    private int _navigationVersion;
    /// <param name="recalled">The page as it was left (<see cref="PageMemory"/>): its titles and scroll at once, then refreshed quietly.</param>
    private async Task NavigateLibraryAsync(PageMemory.State? recalled = null)
    {
        if (SettingsOverlay.Visibility == Visibility.Visible) AutoSaveSettings();
        // A full page over the library (Discover, Downloads, a title, a collection) stays until the new page is laid out: gone
        // at once, or fading, it showed the page of the library left under it, most often Home (ogsas, 2026-12-22).
        var over = FullPageShown; HideFullPagesUnder(over);
        // Nothing else over the library as the page changes: the new page's rows rise (MainWindow.Crossing.cs).
        var crossing = CanCrossLibrary(over);
        if (crossing && !FrameProbe.Measuring) FrameProbe.Begin("rail page", 1500);
        ClosePreview(); ++_detailVersion; _returnToDetail = null; ++_shelfVersion; _returnToShelf = false;
        var closing = Task.WhenAll(new FrameworkElement[] { ShelfOverlay, DetailOverlay, SettingsOverlay, TorLinkOverlay, GuideOverlay, DiscoverOverlay }.Where(x => x != over).Select(x => Motion.HideAsync(x)));
        ShelfOverlay.IsHitTestVisible = DetailOverlay.IsHitTestVisible = SettingsOverlay.IsHitTestVisible = TorLinkOverlay.IsHitTestVisible = GuideOverlay.IsHitTestVisible = DiscoverOverlay.IsHitTestVisible = false;
        _catalog.Loading = true; var navigation = ++_navigationVersion;
        var key = _catalog.Key(SearchBox.Text.Trim(), CurrentQuery()); var page = _catalog.View == "home" ? "home" : key;
        // Read off the UI thread: a page of hundreds of titles takes tens of milliseconds to decode.
        var cached = recalled is null && _store is { } store && !_catalog.AwaitsSearch(SearchBox.Text.Trim()) ? await Task.Run(() => TryCache(() => store.Load<ItemsResult>(page))) : null;
        // Another page was chosen meanwhile: it shows instead.
        if (navigation != _navigationVersion) { await closing; return; }
        // Films, Séries, the library: the cached titles grouped as Jellyfin last said, not one by one before the grid shrinks.
        if (recalled is null && cached is not null && !_demo && _client is { } client && _catalog.Groups(SearchBox.Text.Trim(), CurrentQuery()))
        {
            _catalog.Grouping = await KnownGroupingAsync(client);
            if (navigation != _navigationVersion) { await closing; return; }
        }
        if (recalled is null && cached is not null) _catalog.Receive(cached, false, SearchBox.Text.Trim(), CurrentQuery());
        else if (recalled is not null) _catalog.Recall(recalled);
        else { _catalog.Items = []; _catalog.TotalCount = 0; }
        if (recalled is not null || cached is not null || _demo) _catalog.Loading = false;
        // Opened again meanwhile (it takes the pointer again): it stays, the library changes under it.
        if (over is { IsHitTestVisible: true }) over = null;
        crossing = crossing && CanCrossLibrary(over);
        StopCrossing();
        RenderLibrary(recall: recalled?.Offset);
        if (recalled is not null) ScrollBack(recalled.Offset); else SmoothScroll.Jump(LibraryScroll);
        if (over is not null) Motion.Hide(over);
        if (crossing) CrossLibrary(); else RevealLibrary();
        // Back to a page left: every title already loaded is asked again, without the spinner, and it stays where it was.
        UpdateHeroClock(); await RefreshAsync(quiet: recalled is not null);
        await closing; UpdateNavigation(); UpdateHeroClock();
    }
    private Button? _railActive;
    private void UpdateNavigation()
    {
        // Réglages and Aide are windows over the page, never a page: their buttons never take the tile, and the page under
        // them keeps its own (ogsas, 2026-11-13: the tile jumped to Réglages and back for two frames as the window opened).
        var torlink = TorLinkOverlay.IsHitTestVisible && TorLinkOverlay.Visibility == Visibility.Visible;
        var discover = !torlink && DiscoverOpen;
        Button? shown = null;
        foreach (var button in RailButtons)
        {
            var active = button != GuideNav && button != SettingsNav && (torlink ? button == TorLinkNav : discover ? button == DiscoverNav : button.Tag?.ToString() == _catalog.View);
            if (active) shown = button;
            // Contrast themes keep the tile on the button itself: the sliding one is drawn in Mira's colours.
            button.Background = active && HighContrast ? Palette.Get("Text") : Brushes.Transparent;
            button.Foreground = active ? Palette.Get("OnAccent") : Palette.Get("TextTertiary");
        }
        MoveRailIndicator(shown);
    }
    /// <summary>The rail's buttons, top to bottom.</summary>
    private Button[] RailButtons => [HomeNav, SearchNav, MoviesNav, SeriesNav, LibraryNav, DiscoverNav, OfflineNav, TorLinkNav, GuideNav, SettingsNav];
    /// <summary>The rail's button of the page shown (its tile), else null.</summary>
    private Button? ShownRailButton() => _railActive is { IsVisible: true } active && RailButtons.Contains(active) ? active : null;
    private static bool HighContrast => SystemParameters.HighContrast;
    /// <summary>
    /// The page's tile under its rail button, put there at once: it no longer slides from one button to the next, nor fades
    /// (ogsas, 2026-11-12: buttons stay still, only a static hover).
    /// </summary>
    private void MoveRailIndicator(Button? active)
    {
        var move = (TranslateTransform)RailIndicator.RenderTransform;
        _railActive = active;
        RailIndicator.BeginAnimation(OpacityProperty, null);
        if (active is null || !active.IsVisible || HighContrast) { RailIndicator.Opacity = 0; return; }
        RailBody.UpdateLayout();
        var at = active.TranslatePoint(new Point(), RailBody);
        RailIndicator.Width = active.ActualWidth; RailIndicator.Height = active.ActualHeight;
        move.BeginAnimation(TranslateTransform.XProperty, null); move.BeginAnimation(TranslateTransform.YProperty, null);
        move.X = at.X; move.Y = at.Y; RailIndicator.Opacity = 1;
    }
    /// <param name="recall">A page found again, scrolled to this place: the grid's cards for the rows near it (<see cref="ShowGridItems"/>).</param>
    private void RenderLibrary(double? recall = null)
    {
        using var timed = FrameProbe.Time("RenderLibrary"); FrameEvents.Pages++;
        var search = SearchBox.Text.Trim(); var home = _catalog.IsHome(search);
        UpdateNavigation();
        PageTitle.Text = _catalog.PageTitle;
        CatalogDescription.Text = _catalog.Description;
        // Films and Séries: the title, its tools and its genres, without a sentence between them. Recherche: its field
        // says it, and the empty page below too.
        var bare = _catalog.View is "Movie" or "Series" && _catalog.Person is null && _catalog.Studio is null && _catalog.Saga is null || _catalog.View == "search";
        CatalogDescription.Visibility = bare ? Visibility.Collapsed : Visibility.Visible; PageTitle.Margin = new Thickness(0, 0, 0, bare ? 26 : 0);
        Hero.Visibility = home && _catalog.Items.Count + _catalog.Resume.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        CatalogHeader.Visibility = home ? Visibility.Collapsed : Visibility.Visible;
        // « Sur ce PC » lists the copies as they are: no search or filter of Jellyfin's. Recherche has its field alone.
        SearchField.Visibility = _catalog.View == "search" ? Visibility.Visible : Visibility.Collapsed; ShowFilters(); RenderRecentSearches(search);
        if (_catalog.View == "offline") CatalogDescription.Text = OfflineSummary();
        LibraryRows.Margin = new Thickness(110, home && Hero.Visibility == Visibility.Collapsed ? 80 : 0, 40, 42);
        var row = _catalog.ContinueRow();
        ResumeSection.Visibility = home && row.Count > 0 && HomeShows(HomeLayout.Continue) ? Visibility.Visible : Visibility.Collapsed;
        NextUpSection.Visibility = Visibility.Collapsed;
        RenderShelves(home); ShowHomeGroup(); RenderPickUp(search);
        RenderPeople(search); RenderStudios(search); RenderFound(search);
        // « Ajoutés récemment » put away (Réglages → Apparence): the home page ends with its rows. A search that found
        // only people, episodes or sagas shows them alone.
        var grid = !home || HomeShows(HomeLayout.Latest);
        var found = _catalog.FoundBeside(search) && !_catalog.Loading && _catalog.Items.Count == 0;
        GridHeader.Visibility = PosterCards.Visibility = grid && !found && !_catalog.AwaitsSearch(search) ? Visibility.Visible : Visibility.Collapsed;
        GridTitle.Text = _catalog.GridTitle(search);
        ItemCount.Text = _catalog.CountLine;
        if (home)
        {
            var previousCandidates = string.Join('|', _heroCandidates.Select(x => x.Id));
            _heroCandidates = _catalog.HeroCandidates(row);
            // A slide loading: drawn again with this page once it is in (HeroLoads).
            if (_heroLoads.Ask()) ShowHeroCandidate();
            if (previousCandidates != string.Join('|', _heroCandidates.Select(x => x.Id))) BuildHeroDots();
        }
        // Films and Séries: the titles still downloading to the server PC first (MainWindow.DownloadPlay.cs).
        var titles = WithArriving(_catalog.Items);
        AddCards(ResumeCards, row, true); PlaceHomeFront(); ShowGridItems(titles, false, recall);
        ItemCount.Text += ArrivingCount(titles.Count - _catalog.Items.Count);
        WatchArriving();
        ResizePosters();
        // A title still coming is a title: a library that holds nothing else isn't empty (its card had « Nothing to show here » under it).
        var empty = grid && !found && !_catalog.Loading && _catalog.Items.Count == 0 && (_catalog.Silent || titles.Count == 0);
        RandomButton.IsEnabled = !_randomBusy && _catalog.Items.Count > 0;
        // A search that found nothing says so once, in the middle of the page: no « Résultats pour … » and « 0 titre » above it.
        if (empty && _catalog.View == "search" && search.Length > 0) GridHeader.Visibility = Visibility.Collapsed;
        ShowEmptyState(empty, search);
        ShowSkeleton(grid && _catalog.Loading);
        if (_catalog.Loading) ItemCount.Text = L("Chargement…", "Loading…");
        // The panel's count follows the list it filters, never the one before it (ShowFilters ran before this list came).
        FiltersSummary.Text = ItemCount.Text;
        UpdateGridMore();
        UpdateResumeArrows(); UpdateHeroClock();
        if (!_startupComplete && !_catalog.Loading && (_catalog.Items.Count > 0 || _catalog.Resume.Count > 0)) _ = RevealStartupAsync();
    }
    /// <summary>
    /// « Personnes » above a search's titles: the actors and directors whose name matches, as in Mira web. Drawn again
    /// only when they change, so that their photos do not flash at each refresh.
    /// </summary>
    private void RenderPeople(string search)
    {
        var people = _catalog.SearchesPeople(search) ? _catalog.People : [];
        PeopleSection.Visibility = people.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var shown = PeopleCards.Children.OfType<PersonCard>().Select(x => x.Person.Id);
        if (shown.SequenceEqual(people.Select(x => x.Id))) return;
        PeopleCards.Children.Clear();
        foreach (var person in people)
        {
            var card = new PersonCard(person);
            card.Click += async (_, _) => await ShowPersonAsync(new PersonInfo { Id = person.Id, Name = person.Name }, null, SearchBox.Text.Trim());
            PeopleCards.Children.Add(card);
            if (_images is { } images) _ = card.LoadImageAsync(images);
        }
    }
    /// <summary>« Studios » above a search's titles (« Ghibli »), as in Mira web: a click shows the studio's titles.</summary>
    private void RenderStudios(string search)
    {
        var studios = _catalog.SearchesPeople(search) ? _catalog.Studios : [];
        StudioResults.Visibility = studios.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (StudioButtons.Children.OfType<Button>().Select(x => x.Tag as string).SequenceEqual(studios.Select(x => x.Id))) return;
        StudioButtons.Children.Clear();
        foreach (var studio in studios)
        {
            var button = new Button { Content = ActionLabel("film", studio.Name), Tag = studio.Id, Margin = new Thickness(0, 0, 10, 10), ToolTip = L($"Les titres {Elision.De(studio.Name)} dans ta bibliothèque", $"Titles from {studio.Name} in your library") };
            button.Click += async (_, _) => await ShowStudioAsync(studio.Id, studio.Name, SearchBox.Text.Trim());
            StudioButtons.Children.Add(button);
        }
    }
    /// <summary>« Épisodes » and « Sagas » under a search's titles, as in Mira web.</summary>
    private void RenderFound(string search)
    {
        var searching = _catalog.SearchesPeople(search);
        List<MediaItem> episodes = searching ? _catalog.Episodes : [], sagas = searching ? _catalog.Sagas : [];
        EpisodeResults.Visibility = episodes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SagaResults.Visibility = sagas.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        AddCards(EpisodeCards, episodes, true, found: true); AddCards(FoundSagaCards, sagas, false, found: true);
    }
    /// <summary>Placeholders shaped like the real cards (artwork, title, details) so nothing jumps when they arrive.</summary>
    private void ShowSkeleton(bool visible)
    {
        if (!visible) { if (CatalogSkeleton.Visibility == Visibility.Visible) { Motion.Pulse(CatalogSkeleton, false); CatalogSkeleton.Visibility = Visibility.Collapsed; } return; }
        var available = Math.Max(PosterCards.ActualWidth, CatalogSkeleton.ActualWidth); if (available < 200) available = Math.Max(600, LibraryRows.ActualWidth);
        var (columns, width) = PosterLayout(available);
        CatalogSkeleton.Children.Clear();
        for (var i = 0; i < columns * 2; i++)
            CatalogSkeleton.Children.Add(SkeletonCard(width));
        if (CatalogSkeleton.Visibility != Visibility.Visible) { CatalogSkeleton.Visibility = Visibility.Visible; Motion.Pulse(CatalogSkeleton, true, LibraryRevealMs); }
    }
    private static StackPanel SkeletonCard(double width)
    {
        var card = new StackPanel { Width = width, Margin = new Thickness(0, 0, 22, 30) };
        card.Children.Add(new Squircle { Height = width * 1.48, Background = Palette.Get("Surface"), CornerRadius = Palette.Card });
        card.Children.Add(new Border { Height = 12, Width = width * .72, HorizontalAlignment = HorizontalAlignment.Left, Background = Palette.Get("Raised"), CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 16, 0, 0) });
        card.Children.Add(new Border { Height = 9, Width = width * .42, HorizontalAlignment = HorizontalAlignment.Left, Background = Palette.Get("Surface"), CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 12, 0, 20) });
        return card;
    }
    /// <summary>« Nothing to show here », there or gone: with the page, and as the last title still coming leaves it.</summary>
    private void ShowEmptyState(bool empty, string search)
    {
        if (empty) DescribeEmptyState(search);
        if (empty && EmptyState.Visibility != Visibility.Visible) Motion.Reveal(EmptyState, Motion.Slow, 8); else if (!empty) EmptyState.Visibility = Visibility.Collapsed;
    }
    private void DescribeEmptyState(string search)
    {
        var empty = _catalog.Empty(search, CurrentQuery(), _demo);
        (EmptyIcon.Kind, EmptyTitle.Text, EmptyHint.Text) = (empty.Icon, empty.Title, empty.Hint);
        EmptyReset.Visibility = empty.Reset ? Visibility.Visible : Visibility.Collapsed;
        EmptyGuide.Visibility = empty.Guide ? Visibility.Visible : Visibility.Collapsed;
        // Jellyfin stayed silent: the way out is to ask again, white as every exit of an empty page (decision « One empty state »).
        EmptyRefresh.Visibility = _catalog.Silent ? Visibility.Visible : Visibility.Collapsed;
    }
    private void UpdateResumeArrows()
    {
        if (ResumeArrows is null) return;
        // Scroll arrows only when the row actually overflows.
        ResumeArrows.Visibility = ResumeScroll.ScrollableWidth > 1 ? Visibility.Visible : Visibility.Collapsed;
        ResumePreviousButton.IsEnabled = ResumeScroll.HorizontalOffset > 1; ResumeNextButton.IsEnabled = ResumeScroll.HorizontalOffset < ResumeScroll.ScrollableWidth - 1;
    }
    /// <summary>A row's cards (Continuer à regarder, a search's episodes and sagas): every one of them; the grid's are <see cref="ShowGridItems"/>.</summary>
    /// <param name="found">Found by a search: an episode opens its series at it, a saga its titles; neither plays from its card.</param>
    private void AddCards(Panel panel, List<MediaItem> items, bool wide, bool found = false)
    {
        var count = items.Count;
        // One lookup table instead of a scan of every card for every item.
        var existing = new Dictionary<string, MediaCard>(); var made = 0; MediaCard? focused = null; var focusedAt = -1;
        foreach (var known in panel.Children.OfType<MediaCard>())
        {
            existing.TryAdd(known.RenderKey, known);
            if (known.IsKeyboardFocusWithin) (focused, focusedAt) = (known, panel.Children.IndexOf(known));
        }
        for (var i = 0; i < count; i++)
        {
            var item = items[i]; var key = MediaCard.Key(item, _settings);
            if (!existing.Remove(key, out var card))
            {
                card = CardFor(item, key, wide, found, i, ref made);
                panel.Children.Insert(Math.Min(i, panel.Children.Count), card);
                // Page navigation already animates the page. Refreshing progress must not animate it again per card.
            }
            else if (panel.Children.IndexOf(card) != i) { panel.Children.Remove(card); panel.Children.Insert(i, card); }
            card.Item = item;
            // A row's images come at once, also those of a row of Accueil coming back (put away meanwhile: RenderShelves);
            // the grid's wait until they come near the visible part of the page (LoadVisibleArtwork).
            if (!card.ImageRequested) { if (panel == ResumeCards) card.Resize(HomeFront.Cards(HomeWidth - HomeFront.Sides).Width); _ = card.LoadImageAsync(_images, wide); }
        }
        while (panel.Children.Count > items.Count)
        {
            var last = panel.Children[^1]; panel.Children.RemoveAt(panel.Children.Count - 1);
            if (last is MediaCard gone) _cardShelf.Put(gone);
        }
        FocusAgain(focused, panel.Children.OfType<MediaCard>(), focusedAt);
        if (made > 0) FrameProbe.Mark($"{made} new card{(made > 1 ? "s" : "")} in {panel.Name}");
        RefreshHover();
    }
    /// <summary>The card of <paramref name="item"/>: the one of a page shown before (Films, Séries, Films again) as it was left, else a new one.</summary>
    private MediaCard CardFor(MediaItem item, string key, bool wide, bool found, int index, ref int made)
    {
        if (_cardShelf.Take(key, wide, found) is { } kept) return kept;
        var arriving = item.Arriving is { } coming && Core.TorLink.DownloadPlays.Of(coming) is { } play ? Core.TorLink.DownloadPlays.Under(coming, play) : item.Coming?.Line;
        var card = new MediaCard(item, wide, index, _settings, _demo, line: arriving) { Found = found }; ++made;
        if (item.Arriving is { } download && Core.TorLink.DownloadPlays.Of(download) is { } wanted) _ = ArrivingPosterAsync(card, wanted);
        if (item.Coming is { Series: null } unseen) _ = ArrivingPosterAsync(card, unseen.Parts[0].Play);
        card.Click += async (_, _) =>
        {
            ClosePreview(); var item = card.Item;
            if (item.Arriving is not null) await OpenArrivingAsync(card);
            else if (item.Type == "BoxSet") await ShowShelfAsync(item);
            else if (found && item.Type == "Episode") await ShowPageOfAsync(item, item, found: true);
            else if (wide || _catalog.View == "offline") await PlayAsync(item, chosen: true);
            else await ShowDetailsAsync(item);
        };
        card.HoverEntered += CardHoverEntered; card.FocusEntered += CardFocusEntered; card.HoverLeft += CardHoverLeft;
        card.ContextMenu = CardMenu(card, wide && !found);
        return card;
    }
    private bool _artworkScheduled;
    /// <summary>Once the layout is done (positions known), at most once per frame however often the page scrolls.</summary>
    private void ScheduleVisibleArtwork()
    {
        if (_artworkScheduled) return; _artworkScheduled = true;
        Dispatcher.BeginInvoke(() => { _artworkScheduled = false; LoadVisibleArtwork(); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }
    /// <summary>
    /// Asks for the artwork of the posters on screen or within a screen of it, in either direction (<see cref="CardReach.Wanted"/>).
    /// The others wait: a grid of hundreds of titles (pages loaded as it scrolls) would otherwise download and decode them
    /// all at once. A poster that let go of its image far from the screen (<see cref="UpdateCardPictures"/>) is asked for again here.
    /// </summary>
    private void LoadVisibleArtwork()
    {
        if (_images is null || !PosterCards.IsVisible || LibraryScroll.ActualHeight <= 0 || !PosterCards.IsDescendantOf(LibraryScroll)) return;
        var margin = LibraryScroll.ActualHeight; var started = System.Diagnostics.Stopwatch.GetTimestamp();
        // The grid's place found once: the posters far above, which let go of their image, are each looked at again, and
        // a transform of each to the list cost more than the few milliseconds a turn may take.
        var grid = PosterCards.TransformToAncestor(LibraryScroll);
        foreach (var card in PosterCards.Children.OfType<MediaCard>())
        {
            if (card.ImageRequested) continue;
            var top = grid.Transform((Point)VisualTreeHelper.GetOffset(card)).Y;
            // In reading order: once a card is past the margin below, so are all the next ones.
            if (CardReach.Beyond(top, LibraryScroll.ActualHeight, margin)) return;
            if (CardReach.Wanted(top, card.ActualHeight, LibraryScroll.ActualHeight, margin)) _ = card.LoadImageAsync(_images, false);
            // A few milliseconds at a time, the rest after: a page scrolling meanwhile keeps its pace. A page coming in takes
            // more at once, its images mostly kept in memory: each time some are set, its picture is drawn again.
            if (System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds > (Environment.TickCount64 < MediaCard.QuietUntil ? 12 : 3)) { ScheduleVisibleArtwork(); return; }
        }
    }
    /// <summary>
    /// Posters left blurred by a failure (Jellyfin out of reach as they were asked): asked again once it answers, rather
    /// than only when the page is left and come back to (W1-5). Every card of the page, its rows and its grid.
    /// </summary>
    private void RetryMissedArtwork()
    {
        var missed = 0; var pending = new Stack<DependencyObject>(); pending.Push(LibraryScroll);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node is MediaCard card) { if (card.RetryImage()) missed++; continue; }
            for (var i = VisualTreeHelper.GetChildrenCount(node) - 1; i >= 0; i--) pending.Push(VisualTreeHelper.GetChild(node, i));
        }
        if (missed > 0) ScheduleVisibleArtwork();
        RetryMissedStills();
    }
    /// <summary>Right click (or Shift+F10 / menu key) on a card.</summary>
    private ContextMenu CardMenu(MediaCard card, bool wide)
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) =>
        {
            var item = card.Item; menu.Items.Clear(); ClosePreview();
            if (item.Arriving is not null) { FillArrivingMenu(menu, card); return; }
            if (item.Coming is { Series: null }) { menu.Items.Add(MenuAction(L("Voir la fiche", "View details"), "info", () => ShowDetailsAsync(item))); menu.Items.Add(ShowInDownloads()); return; }
            // A collection (a saga or one made by hand) plays nothing by itself: its titles do, from their page.
            if (item.Type == "BoxSet")
            {
                menu.Items.Add(MenuAction(L("Voir la collection", "View collection"), "info", async () => await ShowShelfAsync(item)));
                AddShelfToggle(menu, item);
                menu.Items.Add(MenuAction(item.UserData.IsFavorite ? L("Retirer des favoris", "Remove from favorites") : L("Ajouter aux favoris", "Add to favorites"), item.UserData.IsFavorite ? "minus" : "heart", async () => { await ToggleFavoriteAsync(item); RenderAfterUserDataChange(); }));
                AddCollectionActions(menu, item);
                return;
            }
            var resume = item.Resumable && _settings.RememberPosition;
            menu.Items.Add(MenuAction(resume ? L("Reprendre", "Resume") : L("Regarder", "Watch"), "play", async () => await PlayAsync(item, chosen: true)));
            if (resume) menu.Items.Add(MenuAction(L("Lire depuis le début", "Play from the beginning"), "refresh", async () => await PlayAsync(item, fromStart: true, chosen: true)));
            menu.Items.Add(MenuAction(item.Type == "Episode" ? L("Voir la série", "View show") : L("Voir la fiche", "View details"), "info", () => ShowPageOfAsync(item)));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuAction(item.UserData.Played ? L("Marquer comme non vu", "Mark as unwatched") : item.Type == "Series" ? L("Marquer la série comme vue", "Mark show as watched") : L("Marquer comme vu", "Mark as watched"), item.UserData.Played ? "refresh" : "check", async () => await SetPlayedAsync(item, !item.UserData.Played)));
            menu.Items.Add(FavoriteEntry(menu, item));
            if (wide) menu.Items.Add(MenuAction(L("Retirer de Continuer à regarder", "Remove from Continue watching"), "close", async () => await HideFromResumeAsync(item)));
            AddCollectionEntries(menu, item);
            if (OfflineMenuItem(item) is { } offline) { menu.Items.Add(new Separator()); menu.Items.Add(offline); }
            if (item.Coming is not null) { menu.Items.Add(new Separator()); menu.Items.Add(ShowInDownloads()); }
        };
        menu.Items.Add(new MenuItem { Header = "…" }); // replaced when opened
        return menu;
    }
    /// <summary>
    /// A card's favourite entry. An episode's (Continuer à regarder) goes to its series (<see cref="ContinueWatching.FavoriteGoesToSeries"/>),
    /// and says so; its state is the series', known when the card was hovered (its page warmed), otherwise asked as the
    /// menu opens and the entry corrected when Jellyfin answers.
    /// </summary>
    private MenuItem FavoriteEntry(ContextMenu menu, MediaItem item)
    {
        if (!ContinueWatching.FavoriteGoesToSeries(item))
            return MenuAction(ContinueWatching.FavoriteLabel(false, item.UserData.IsFavorite), item.UserData.IsFavorite ? "minus" : "heart", async () => { await ToggleFavoriteAsync(item); RenderAfterUserDataChange(); });
        var series = PageItemAsync(item);
        bool Favorite() => series.IsCompletedSuccessfully && series.Result.UserData.IsFavorite;
        var entry = MenuAction(ContinueWatching.FavoriteLabel(true, Favorite()), Favorite() ? "minus" : "heart", async () =>
        {
            var show = await series;
            // A series Jellyfin did not send (offline): the gesture goes to its id all the same, as shown.
            await ToggleFavoriteAsync(show); RenderAfterUserDataChange();
        });
        if (!series.IsCompleted) _ = series.ContinueWith(_ =>
        {
            if (!menu.IsOpen) return;
            entry.Header = ContinueWatching.FavoriteLabel(true, Favorite()); entry.Tag = Favorite() ? "minus" : "heart";
        }, TaskScheduler.FromCurrentSynchronizationContext());
        return entry;
    }
    /// <summary>
    /// Takes a film or series out of « Continuer à regarder » until it is played again. A title in progress also loses
    /// its resume point, on Jellyfin too, so that no other device offers it; « Annuler » puts both back.
    /// </summary>
    private async Task HideFromResumeAsync(MediaItem item)
    {
        var group = ContinueWatching.Group(item); var ticks = item.UserData.PlaybackPositionTicks;
        var resumable = item.Resumable;
        var client = _demo ? null : _client; var store = _store;
        var at = DateTimeOffset.UtcNow; _catalog.HiddenResume[group] = at;
        if (resumable) _catalog.RecentPlayback.RemoveAll(x => x.Id == item.Id);
        RenderLibrary();
        SetNotice(L($"« {item.DisplayTitle} » ne sera plus dans Continuer à regarder.", $"“{item.DisplayTitle}” removed from Continue watching."), L("Annuler", "Undo"), () => _ = ShowInResumeAsync(item, group, resumable ? ticks : 0), sticky: false);
        _resumeChange = Save();
        await _resumeChange;
        ChoicesChanged();
        async Task Save()
        {
            try
            {
                if (store is not null) await Task.Run(() => { store.HideFromResume(group, at); if (resumable) store.ForgetProgress(item.Id); });
                if (resumable && client is not null) await client.SetPlaybackPositionAsync(item.Id, 0);
            }
            catch (Exception ex) when (IsExpected(ex)) { SetNotice(Friendly(ex) + L(" Le titre est retiré de Mira seulement.", " The title is removed from Mira only.")); }
        }
    }
    /// <summary>The last removal still being saved: « Annuler » waits for it, so that it cannot land after the undo.</summary>
    private Task _resumeChange = Task.CompletedTask;
    private async Task ShowInResumeAsync(MediaItem item, string group, long ticks)
    {
        await _resumeChange;
        _catalog.HiddenResume.Remove(group);
        var client = _demo ? null : _client; var store = _store;
        try
        {
            if (store is not null) await Task.Run(() => store.HideFromResume(group, null));
            if (ticks > 0 && client is not null) await client.SetPlaybackPositionAsync(item.Id, ticks);
        }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); }
        ChoicesChanged();
        RenderLibrary(); await RefreshAsync(quiet: true);
    }
    private static MenuItem MenuAction(string header, string icon, Func<Task> action)
    {
        var entry = new MenuItem { Header = header, Tag = icon };
        entry.Click += async (_, _) => await action();
        return entry;
    }
    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) { UpdateZoom(); FitPages(); }
    /// <summary>The banner and the posters, sized for the page as it lays out (smaller than the window once zoomed).</summary>
    private void FitPages()
    {
        if (Hero is null) return;
        ClosePreview();
        PlaceHomeFront();
        ResizePosters();
        if (_miniPlayer) Dispatcher.BeginInvoke(KeepMiniInPlace, System.Windows.Threading.DispatcherPriority.Loaded);
    }
    private void ResizePosters()
    {
        // The rows' posters as wide as the grid's, whether it shows or not.
        var (_, shelf) = PosterLayout(HomeWidth - HomeFront.Sides + HomeFront.Gap);
        foreach (var card in _shelves.Values.SelectMany(x => x.Cards.Children.OfType<MediaCard>())) card.Resize(shelf);
        var available = PosterCards.ActualWidth; if (available < 200) return;
        var (_, width) = PosterLayout(available);
        foreach (var card in PosterCards.Children.OfType<MediaCard>()) card.Resize(width);
        foreach (var card in CatalogSkeleton.Children.OfType<StackPanel>().Concat(MoreSkeleton.Children.OfType<StackPanel>()))
        {
            card.Width = width;
            if (card.Children is [Squircle art, Border title, Border detail]) { art.Height = width * 1.48; title.Width = width * .72; detail.Width = width * .42; }
        }
    }
    /// <summary>Columns and card width of a row of posters filling <paramref name="available"/>, at the chosen density.</summary>
    private (int Columns, double Width) PosterLayout(double available)
    {
        var target = _settings.PosterDensity == "Compact" ? 161 : 192;
        var columns = Math.Max(3, (int)Math.Round((available + 22) / (target + 22)));
        return (columns, Math.Floor((available - 1) / columns) - 22);
    }
    private void PosterGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        ResizePosters();
    }
    private void Library_Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (Math.Abs(e.VerticalChange) + Math.Abs(e.HorizontalChange) > 0) NoteScroll();
        UpdateResumeArrows();
        // The page itself (not the resume row inside it) moved or changed size: other posters may now be near the screen.
        if (e.OriginalSource == LibraryScroll) { LibraryTopShade.Opacity = Math.Clamp(LibraryScroll.VerticalOffset / 160, 0, 1); RealizeGrid(); ScheduleVisibleArtwork(); ScheduleMoreCheck(); if (e.VerticalChange != 0 || e.ViewportHeightChange != 0) UpdateHeroClock(); }
    }
    /// <summary>The page to open for an item: an episode opens its series.</summary>
    private async Task<MediaItem> PageItemAsync(MediaItem item)
    {
        if (item.Type != "Episode" || item.SeriesId is not { } seriesId) return item;
        if (_client is { } client && await LoadHeroSeriesAsync(client, seriesId) is { } series) return series;
        return new MediaItem { Id = seriesId, Name = item.SeriesName ?? item.Name, Type = "Series" };
    }
    private int _pageAsked;
    /// <summary>
    /// The page of an item opened (<see cref="PageItemAsync"/>), at <paramref name="atEpisode"/>. A slow Jellyfin answers
    /// seconds later: nothing opens then over another page gone to meanwhile, a title asked after this one, or a film.
    /// </summary>
    private async Task ShowPageOfAsync(MediaItem item, MediaItem? atEpisode = null, bool found = false)
    {
        var asked = ++_pageAsked; var place = Place();
        var page = await PageItemAsync(item);
        if (asked == _pageAsked && place == Place()) await ShowDetailsAsync(page, atEpisode, found: found);
        (JellyfinClient?, string, string?, string?, string?, bool, string, int, string) Place() =>
            (_client, _catalog.View, _catalog.ParentId, _catalog.Person?.Id, _catalog.Studio?.Id, _catalog.AllCollections, SearchBox.Text, _detailPage,
                string.Join(' ', new FrameworkElement[] { DetailOverlay, ShelfOverlay, DiscoverOverlay, TorLinkOverlay, SettingsOverlay, GuideOverlay, LoginOverlay, FamilyOverlay }.Where(Shown).Select(x => x.Name)) + (_playing && !_miniPlayer ? " player" : ""));
    }
    /// <param name="titles">A collection's: Jellyfin marks them with it.</param>
    /// <returns>False when Jellyfin refused it (said by the notice).</returns>
    private async Task<bool> SetPlayedAsync(MediaItem item, bool played, IReadOnlyList<MediaItem>? titles = null)
    {
        try
        {
            if (_client is not null) await _client.SetPlayedAsync(item.Id, played);
            else if (!_demo) return false;
            await MarkHereAsync([item.Id, .. titles?.Select(x => x.Id) ?? []], played);
            _catalog.MarkPlayed(item, played, _episodes, _similar); ForgetGrouping();
            _metadata?.Clear();
            RenderAfterUserDataChange();
            // The list read again behind: the title page's Play (RefreshDetailAsync) does not wait for the whole library.
            if (!_demo) _ = RefreshAsync(quiet: true);
            return true;
        }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); return false; }
    }
    /// <summary>
    /// Titles just marked on Jellyfin: where this PC left them is forgotten, and the copies kept on it follow (their details
    /// date from when they were kept: « On this PC » drew them unmarked again at once, B1-7).
    /// </summary>
    private async Task MarkHereAsync(IReadOnlyList<string> ids, bool played)
    {
        var store = _store; var copies = _offline.ToList();
        await Task.Run(() => { foreach (var id in ids) { store?.ForgetProgress(id); OfflineCopies.Mark(copies, id, played: played); } });
    }
    /// <summary>Redraws whatever shows watched or favourite state after a change made in Mira.</summary>
    private void RenderAfterUserDataChange()
    {
        _libraryStale = false;
        if (_demo) { _catalog.Resume = (_demoItems ?? []).Where(x => x.Progress > 0).ToList(); }
        RenderLibrary();
        // Lecture's new words (« Revoir ») and the buttons' glyphs; nothing moves (_detailSettled).
        if (ShelfOverlay.Visibility == Visibility.Visible) _ = RefreshShelfAsync();
        if (DetailOverlay.Visibility == Visibility.Visible && _detail is { } detail) { RenderDetailText(detail); if (_episodes.Count > 0) RenderEpisodes(); if (_similar.Count > 0 || _saga is not null) RenderSimilar(); }
    }
    private void ResumePrevious_Click(object sender, RoutedEventArgs e) => SmoothScroll.By(ResumeScroll, -_resumeStep, true);
    private void ResumeNext_Click(object sender, RoutedEventArgs e) => SmoothScroll.By(ResumeScroll, _resumeStep, true);
    private async void HeroPlay_Click(object sender, RoutedEventArgs e) { if (_heroNamed is { } hero) await PlayAsync(hero, chosen: true); }
    private async void HeroDetails_Click(object sender, RoutedEventArgs e)
    {
        if (_heroNamed is not { } hero) return;
        await ShowPageOfAsync(hero);
    }
    private async void HeroFavorite_Click(object sender, RoutedEventArgs e)
    {
        // Busy, not disabled: a disabled heart went pale for the request's time (the title page avoids that too).
        if (_heroFavoriteBusy || _heroNamed is not { } hero) return; _heroFavoriteBusy = true;
        // The banner may be another title's, or gone by the answer (signed out, another account): nothing left to redraw then.
        try { var item = hero.SeriesId is { } seriesId && _client is { } client ? await LoadHeroSeriesAsync(client, seriesId) ?? hero : hero; await ToggleFavoriteAsync(item); if (_heroNamed?.Id == hero.Id) RenderHero(hero); }
        finally { _heroFavoriteBusy = false; }
    }
    private bool _heroFavoriteBusy;
    private void Combo_PreviewClick(object sender, MouseButtonEventArgs e) => ((ComboBox)sender).Focus();
}
