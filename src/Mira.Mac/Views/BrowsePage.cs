using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

public enum BrowseKind { Movies, Series, All, Search }

/// <summary>
/// A grid of the library: films, series, everything, a search, the titles of one actor or director, of a studio, or a
/// saga's, or every collection (Home's « See all »). Filters by genre, year and watched state, sorts, keeps only favourites; more titles load as the grid
/// scrolls. A search also finds people and studios, above its titles, and episodes and sagas, under them.
/// </summary>
public sealed partial class BrowsePage : Page
{
    private readonly BrowseKind _kind;
    private readonly PersonInfo? _person;
    private readonly bool? _director;
    /// <summary>A saga (a Jellyfin collection): its titles in the order they came out, unless another order is chosen.</summary>
    private readonly MediaItem? _saga;
    /// <summary>A studio (« Studio Ghibli »): its titles, newest first unless another order is chosen.</summary>
    private readonly StudioInfo? _studio;
    /// <summary>
    /// Every collection, by name (« See all » of Home's « Collections » row, as Windows' Catalog.AllCollections): their
    /// cards, reached from that row alone.
    /// </summary>
    private readonly bool _collections;
    /// <summary>The library a row of Home's « See all » opened the page on, until Jellyfin's libraries fill the list.</summary>
    private string? _openedLibrary;
    /// <summary>« Studios »: those a search finds (« Ghibli »), as in Mira web: a title's search never looks at them.</summary>
    private readonly WrapPanel _studios = new() { ItemSpacing = 10, LineSpacing = 10 };
    private readonly StackPanel _studiosSection = new() { Spacing = 16, IsVisible = false, Margin = new Thickness(0, 0, 0, 30) };
    private List<MediaItem> _foundStudios = [];
    private readonly CardGrid _grid = new() { MinItemWidth = 180 };
    /// <summary>« Personnes »: the actors and directors a search finds, as in Mira web.</summary>
    private readonly WrapPanel _people = new() { ItemSpacing = 18, LineSpacing = 18 };
    private readonly StackPanel _peopleSection = new() { Spacing = 16, IsVisible = false, Margin = new Thickness(0, 0, 0, 30) };
    private readonly List<MediaItem> _found = [];
    /// <summary>« Épisodes » and « Sagas »: what a search finds beside films and series, under them, as in Mira web.</summary>
    private readonly WrapPanel _episodes = new() { ItemSpacing = 18, LineSpacing = 18 }, _sagas = new() { ItemSpacing = 18, LineSpacing = 18 };
    private readonly StackPanel _episodesSection = new() { Spacing = 16, IsVisible = false, Margin = new Thickness(0, 30, 0, 0) },
        _sagasSection = new() { Spacing = 16, IsVisible = false, Margin = new Thickness(0, 30, 0, 0) };
    private List<MediaItem> _foundEpisodes = [], _foundSagas = [];
    /// <summary>What the cards of the episodes and of the sagas found show (<see cref="Cards.Key"/>), as they were drawn.</summary>
    private string _episodesDrawn = "", _sagasDrawn = "";
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _count = new() { FontSize = 12, Foreground = Ui.Faint, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) };
    /// <summary>The search, as on Windows: 760 wide at most, its magnifier at the left, × to clear it at the right.</summary>
    private readonly TextBox _search = new() { Watermark = L("Un film, une série, un acteur, un studio…", "A movie, a show, an actor, a studio…"), FontSize = 16, Height = 52, Padding = new Thickness(44, 14, 44, 14), VerticalContentAlignment = VerticalAlignment.Center };
    /// <summary>Every name Jellyfin keeps a genre of the list under (« Comédie|Comedy »), by its line in Mira's language (<see cref="GenreGroups"/>).</summary>
    private readonly Dictionary<string, string> _genreNames = new(StringComparer.CurrentCultureIgnoreCase);
    private readonly ComboBox _genre = new(), _year = new(), _state = new(), _sort = new(), _library = new();
    /// <summary>The sort of each line of <see cref="_sort"/> (« » = the page's default).</summary>
    private List<string> _sorts = [];
    /// <summary>Picture, rating, audio and subtitles (<see cref="LibraryFilters"/>): their choices, in the order of their lists.</summary>
    private readonly ComboBox _quality = new(), _rating = new(), _audio = new(), _subtitles = new();
    private readonly Dictionary<ComboBox, IReadOnlyList<FilterChoice>> _choices = [];
    private readonly Control _audioField, _qualityField, _subtitlesField;
    /// <summary>The libraries of this kind (Séries and Animes), when there are several: one at a time, or all of them.</summary>
    private List<LibrarySection> _libraries = [];
    private readonly Button _favorites, _random, _reset, _filtersToggle;
    /// <summary>The title « Random » opened last, never drawn twice in a row (<see cref="RandomTitle.Pick"/>).</summary>
    private string? _randomLast;
    private bool _randomBusy;
    private readonly Panel _filters;
    /// <summary>The filters that narrow the list, as chips beside « Trier par » (removed by their ✕), as on Windows.</summary>
    private readonly StackPanel _active = new() { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _filtersCount = new() { FontSize = 13, Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center };
    private readonly Control _libraryField;
    private readonly TextBlock _gridTitle = Ui.SectionTitle("");
    private bool _filtersOpen;
    private readonly EmptyState _empty = new() { Margin = new Thickness(0, 56, 0, 40) };
    /// <summary>Films and Séries: their genres as chips (the same choice as Genre), and on top the title to pick up, as on Windows.</summary>
    private readonly StackPanel _genreChips = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly ScrollViewer _genreRow;
    private readonly Border _pickUp = new() { IsVisible = false, Height = 210, Margin = new Thickness(0, 0, 0, 34) };
    private MediaItem? _pickUpItem;
    /// <summary>The big card's picture: empty while it comes, or when it did not.</summary>
    private Image? _pickUpImage;
    /// <summary>The title of the big card, for the self-check.</summary>
    internal MediaItem? PickUpForCheck => _pickUp.IsVisible ? _pickUpItem : null;
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(320) };
    private readonly List<MediaItem> _items = [];
    /// <summary>
    /// The list as the library shows it (Catalog.Receive): a grouped collection's titles as its one card (« L'étagère »,
    /// CollectionShelf), on Films, Séries and Bibliothèque only, never a search or a person's, studio's or collection's titles.
    /// <see cref="Catalog.Fetched"/> counts the titles Jellyfin sent, for the next page.
    /// </summary>
    private readonly Catalog _shelving = new();
    private int _total, _version;
    private bool _loading, _filling, _favoritesOnly;
    /// <summary>
    /// The grid's next page did not come (Jellyfin asleep, a tunnel cut for a moment), as Windows' <c>_moreFailed</c>:
    /// « More titles couldn't be loaded » and « Try again » under the grid, and scrolling no longer asks by itself until
    /// that button does or another list is asked for.
    /// </summary>
    private bool _moreFailed;
    private readonly StackPanel _moreError;
    private CancellationTokenSource? _request;
    public override void ShowAgain() { base.ShowAgain(); if (_kind == BrowseKind.Search) SelectSearch(); WatchArriving(); }
    public override string Rail => _person is not null || _saga is not null || _studio is not null || _collections ? "" : _kind switch { BrowseKind.Movies => "Movie", BrowseKind.Series => "Series", BrowseKind.Search => "search", _ => "library" };
    /// <summary>A person's, a studio's or a collection's titles: a list of the library, lit as such, as on Windows.</summary>
    public override string Lit => Rail.Length == 0 ? "library" : Rail;
    public IReadOnlyList<MediaItem> Items => _items;
    /// <summary>The people the search found, shown above its titles.</summary>
    public IReadOnlyList<MediaItem> People => _found;
    /// <summary>The studios the search found, shown above its titles.</summary>
    public IReadOnlyList<MediaItem> Studios => _foundStudios;
    /// <summary>The episodes and the sagas the search found, shown under its titles.</summary>
    public IReadOnlyList<MediaItem> FoundEpisodes => _foundEpisodes;
    public IReadOnlyList<MediaItem> FoundSagas => _foundSagas;
    /// <summary>The collection whose titles are shown; null on another page.</summary>
    public MediaItem? Saga => _saga;
    /// <summary>What the page says when it has nothing to show (the self-check).</summary>
    public EmptyState Empty => _empty;
    /// <summary>Types a search, as the field does (the self-check).</summary>
    public void Search(string text) => _search.Text = text;
    /// <summary>⌘A in the field (the self-check's capture of a selection).</summary>
    public void SelectSearch() { _search.Focus(); _search.SelectAll(); }
    /// <summary>The field itself: the self-check types in it from the menu bar (Édition).</summary>
    public TextBox SearchBox => _search;
    /// <summary>The × of the search, shown with some text: for the self-check.</summary>
    public Button? SearchClear => _searchClear;
    private Button? _searchClear;

    /// <param name="library">A library chosen at once (« See all » of its row on Home).</param>
    /// <param name="favorites">Favorites on at once (« See all » of « Your favorites »).</param>
    /// <param name="collections">Every collection (« See all » of « Collections »).</param>
    public BrowsePage(MainWindow shell, BrowseKind kind, PersonInfo? person = null, bool? director = false, MediaItem? saga = null, StudioInfo? studio = null, string? genre = null,
        string? library = null, bool favorites = false, bool collections = false) : base(shell)
    {
        _kind = kind; _person = person; _director = director; _saga = saga; _studio = studio;
        (_openedLibrary, _favoritesOnly, _collections) = (library, favorites, collections);
        _shelving.View = person is not null || saga is not null || studio is not null ? "titles" : kind switch { BrowseKind.Movies => "Movie", BrowseKind.Series => "Series", BrowseKind.All => "library", _ => "search" };
        _shelving.AllCollections = collections;
        var title = collections ? L("Collections", "Collections") : person is not null ? Catalog.PersonText(person.Name, director) : saga is not null ? saga.Name : studio is not null ? studio.Name
            : kind switch { BrowseKind.Movies => L("Films", "Movies"), BrowseKind.Series => L("Séries", "Shows"), BrowseKind.Search => L("Rechercher", "Search"), _ => L("Bibliothèque", "Library") };
        // As on Windows: the page's title and a line under it, the tools (« Filtrer », « Trier par », Favoris,
        // Actualiser), the filters folded in a card until asked for, then the grid under its own title and count.
        var header = Ui.Column(8, Ui.Heading(title, 32, 1, FontWeight.SemiBold));
        header.Margin = new Thickness(0, 0, 0, 28);
        var description = Description;
        if (description.Length > 0) header.Children.Add(new TextBlock { Text = description, FontSize = 14, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap });

        _favorites = Ui.Action(L("Favoris", "Favorites"), "heart", "quiet", () => { _favoritesOnly = !_favoritesOnly; ShowTools(); _ = ReloadAsync(); });
        ToolTip.SetTip(_favorites, L("Afficher seulement tes favoris", "Show only your favorites"));
        _random = Ui.Action(RandomTitle.Label, "dice", "quiet", () => _ = RandomAsync());
        // « Random » draws a title, never a collection: not on the page of every collection.
        ToolTip.SetTip(_random, RandomTitle.Tip); _random.IsEnabled = false; _random.IsVisible = !collections;
        _reset = Ui.Action(L("Réinitialiser", "Reset"), null, "quiet", Reset);
        _reset.VerticalAlignment = VerticalAlignment.Bottom;
        _filtersToggle = Ui.Action(L("Filtrer", "Filter"), "sliders", "quiet", ToggleFilters);
        ToolTip.SetTip(_filtersToggle, L("Genre, année, progression, bibliothèque, image, note, langues", "Genre, year, progress, library, picture, rating, languages"));
        var refresh = _refresh = Ui.Action(L("Actualiser", "Refresh"), "refresh", "quiet", () => _ = ScanAsync());
        ToolTip.SetTip(refresh, L("Jellyfin cherche les nouveaux fichiers dans tes dossiers, puis la liste se recharge", "Jellyfin looks for new files in your folders, then the list reloads"));
        Avalonia.Automation.AutomationProperties.SetName(refresh, L("Actualiser la bibliothèque", "Refresh the library"));
        Fill(_state, L("Tout", "All"), L("Non vus", "Unwatched"), L("Déjà vus", "Watched"));
        // « Dernière lecture » only on Movies or Shows (CatalogQuery.Offered): the choices by their key, never by position.
        (string Key, string Label)[] sorts = [("", saga is not null ? L("Ordre de sortie", "Release order") : studio is not null ? L("Plus récents", "Newest") : collections ? L("Titre A → Z", "Title A → Z") : L("Ajout récent", "Recently added")),
            collections ? ("recent", L("Ajout récent", "Recently added")) : ("title", L("Titre A → Z", "Title A → Z")), ("year", L("Année", "Year")), ("rating", L("Note", "Rating")), ("played", L("Dernière lecture", "Last played")), ("runtime", L("Plus courts d’abord", "Shortest first"))];
        _sorts = [.. sorts.Where(x => CatalogQuery.Offered(x.Key, Types)).Select(x => x.Key)];
        Fill(_sort, [.. sorts.Where(x => CatalogQuery.Offered(x.Key, Types)).Select(x => x.Label)]);
        _sort.Width = 190;
        // The sort kept for this page from the last launch (SavedSorts), as on Windows.
        if (_sorts.IndexOf(SavedSorts.Of(shell.Settings.Sorts, SortPage, Types)) is > 0 and var kept) _sort.SelectedIndex = kept;
        FillChoices(serverVersion: null);
        // Opened on a genre (a title page's): chosen before anything is asked, so the grid's first request already has it
        // (the genres come with the other choices, together with the grid, and keep it).
        // Until they come, and when Jellyfin never sends them: « All », as the filters beside, not an empty box.
        _genre.Items.Add(L("Tous", "All")); _genre.SelectedIndex = 0; _year.Items.Add(L("Toutes", "All")); _year.SelectedIndex = 0;
        if (genre is not null)
        {
            var opened = GenreGroups.Of(genre, shell.Session?.Genres ?? []); _genreNames[opened.Label] = opened.Value;
            _genre.Items.Add(opened.Label); _genre.SelectedIndex = 1;
        }
        foreach (var (box, name) in new[] { (_library, L("Bibliothèque", "Library")), (_genre, L("Genre", "Genre")), (_year, L("Année", "Year")), (_state, L("Progression", "Progress")), (_sort, L("Trier par", "Sort by")),
            (_quality, L("Image", "Picture")), (_rating, L("Note", "Rating")), (_audio, L("Langue audio", "Audio language")), (_subtitles, L("Sous-titres", "Subtitles")) })
        {
            Avalonia.Automation.AutomationProperties.SetName(box, name);
            box.SelectionChanged += (_, _) => { if (!_filling) { ShowTools(); _ = ReloadAsync(); } };
        }
        _sort.SelectionChanged += (_, _) => { if (!_filling) KeepSort(); };
        // Columns added left to right, so that Tab goes as the eye does: Filter, Sort by, the filters on, Random, Favorites,
        // Refresh (a dock panel docked from the right reversed it, as on Windows: Dell, 2026-12-11).
        var tools = new Grid { Margin = new Thickness(0, 0, 0, 18), ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto") };
        _favorites.Margin = _random.Margin = new Thickness(0, 0, 12, 0);
        var left = Ui.Row(0, _filtersToggle, new TextBlock { Text = L("Trier par", "Sort by"), Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(22, 0, 10, 0) }, _sort, _active);
        Grid.SetColumn(_random, 1); Grid.SetColumn(_favorites, 2); Grid.SetColumn(refresh, 3);
        tools.Children.Add(left); tools.Children.Add(_random); tools.Children.Add(_favorites); tools.Children.Add(refresh);
        Control Labelled(string label, ComboBox box)
        {
            box.HorizontalAlignment = HorizontalAlignment.Stretch;
            var field = Ui.Column(9, new TextBlock { Text = label, FontSize = 13, Margin = new Thickness(1, 0, 0, 0) }, box);
            field.Width = 252;
            return field;
        }
        // As on Windows: two columns, genre and year, progress and library, picture and rating, audio and subtitles
        // (a field hidden leaves no hole: a wrap panel).
        var fields = new WrapPanel { ItemSpacing = 14, LineSpacing = 14 };
        foreach (var cell in new[] { Labelled(L("Genre", "Genre"), _genre), Labelled(L("Année", "Year"), _year), Labelled(L("Progression", "Progress"), _state), _libraryField = Labelled(L("Bibliothèque", "Library"), _library),
            _qualityField = Labelled(L("Image", "Picture"), _quality), Labelled(L("Note", "Rating"), _rating), _audioField = Labelled(L("Langue audio", "Audio language"), _audio), _subtitlesField = Labelled(L("Sous-titres", "Subtitles"), _subtitles) })
            fields.Children.Add(cell);
        _audioField.IsVisible = false; _qualityField.IsVisible = _subtitlesField.IsVisible = LibraryFilters.FilesSupported(null, Types);
        var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0), MinHeight = 34 };
        DockPanel.SetDock(_reset, Dock.Right); _reset.VerticalAlignment = VerticalAlignment.Center;
        footer.Children.Add(_reset); footer.Children.Add(_filtersCount);
        // « Filtrer » opens over the grid, nothing below moves (a canvas of no height, above the page's next rows);
        // a click elsewhere, Escape or another page folds it. No slide: it is there at once.
        // One of the « Écrin » menus, as on Windows: Surface, a Line edge, the popovers' radius and shadow. The shadow is a
        // plain rounded shape of its own, tucked 2 px under the squircle (Avalonia shadows only a Border's rectangle).
        _filters = new Panel
        {
            IsVisible = false, Width = 560,
            Children =
            {
                new Border { Background = Brushes.Black, CornerRadius = Ui.RadiusPopover, Margin = new Thickness(2), BoxShadow = Ui.ShadowPopover, IsHitTestVisible = false },
                new Squircle { Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusPopover, Padding = new Thickness(18, 16, 18, 10), Child = Ui.Column(0, fields, footer) },
            }
        };
        Canvas.SetTop(_filters, -10);
        var filtersLayer = new Canvas { Height = 0, ZIndex = 1, Children = { _filters } };
        AddHandler(PointerPressedEvent, FoldFiltersOnPress, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Showing += shown => { if (!shown) CloseFilters(); };
        var gridHeader = new DockPanel { Margin = new Thickness(0, 0, 6, 22) };
        DockPanel.SetDock(_count, Dock.Right); gridHeader.Children.Add(_count); gridHeader.Children.Add(_gridTitle);

        var page = _stack = new StackPanel { Margin = new Thickness(56, 44 + shell.TitleBarInset, 56, 60) };
        page.Children.Add(header);
        if (kind == BrowseKind.Search)
        {
            // × beside the text, only with some; Échap first clears it, a second goes back (as on Windows).
            var clear = Ui.IconButton("close", L("Effacer · Échap", "Clear · Esc"), () => { _search.Text = ""; _search.Focus(); }, "icon", 14, L("Effacer la recherche", "Clear the search"));
            clear.Width = clear.Height = 32; clear.HorizontalAlignment = HorizontalAlignment.Right; clear.VerticalAlignment = VerticalAlignment.Center;
            clear.Margin = new Thickness(0, 0, 10, 0); clear.Foreground = Ui.Muted; clear.IsVisible = false;
            _searchClear = clear;
            var glass = new Icon("search", 19) { Foreground = Ui.Dim, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(15, 0, 0, 0), IsHitTestVisible = false };
            var field = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star) { MaxWidth = 760 }, new ColumnDefinition(0, GridUnitType.Pixel) }, Margin = new Thickness(0, 0, 0, 22), Children = { _search, glass, clear } };
            // Its Text property, not TextChanged, which Avalonia says later: the × goes with the text cleared by Échap or by itself.
            _search.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) clear.IsVisible = !string.IsNullOrEmpty(_search.Text); };
            _search.TextChanged += (_, _) => { _typing.Stop(); _typing.Start(); };
            _search.AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None && !string.IsNullOrEmpty(_search.Text)) { _search.Text = ""; e.Handled = true; } }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            // Return keeps the search among the recent ones (BrowsePage.Recent.cs).
            _search.AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None) RememberSearch(); }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            _typing.Tick += (_, _) => { _typing.Stop(); _ = ReloadAsync(); };
            Avalonia.Automation.AutomationProperties.SetName(_search, L("Rechercher dans la bibliothèque", "Search the library"));
            page.Children.Add(field); _searchField = field;
            page.Children.Add(RecentRow());
            // Not when it comes back from under the player: the keyboard stays where the player left it.
            Showing += shown => { if (shown && !Shell.Uncovering) Dispatcher.UIThread.Post(() => { if (IsShowing) _search.Focus(); }, DispatcherPriority.Input); };
        }
        else { page.Children.Add(tools); page.Children.Add(filtersLayer); }
        _genreRow = EdgeFade.Across(new ScrollViewer { Content = _genreChips, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Margin = new Thickness(0, 0, 0, 24), IsVisible = false });
        EdgeFade.KeepClear(_genreChips, new Thickness(EdgeFade.Width, 0));
        if (kind is BrowseKind.Movies or BrowseKind.Series && person is null && saga is null && studio is null) { page.Children.Add(_genreRow); page.Children.Add(_pickUp); }
        if (person is not null)
        {
            var chip = Ui.Action(Catalog.PersonText(person.Name, director), "close", "chip on", () => Shell.Back());
            ToolTip.SetTip(chip, L("Retirer ce filtre", "Remove this filter"));
            chip.HorizontalAlignment = HorizontalAlignment.Left; chip.Margin = new Thickness(0, -12, 0, 22);
            page.Children.Add(chip);
        }
        if (studio is not null)
        {
            var chip = Ui.Action(L("Studio", "Studio"), "close", "chip on", () => Shell.Back());
            ToolTip.SetTip(chip, L("Retirer ce filtre", "Remove this filter"));
            chip.HorizontalAlignment = HorizontalAlignment.Left; chip.Margin = new Thickness(0, -12, 0, 22);
            page.Children.Add(chip);
        }
        if (saga is not null)
        {
            var chip = Ui.Action(L("Collection", "Collection"), "close", "chip on", () => Shell.Back());
            ToolTip.SetTip(chip, L("Retirer ce filtre", "Remove this filter"));
            // A collection made by hand or a saga: renamed (an administrator) or deleted here, its titles kept.
            var line = Ui.Row(10, chip);
            if (Shell.CollectionRights.Rename) line.Children.Add(Ui.Action(L("Renommer…", "Rename…"), "pencil", "quiet", () => _ = Shell.RenameCollectionAsync(saga)));
            if (Shell.CollectionRights.Manage) line.Children.Add(Ui.Action(L("Supprimer la collection…", "Delete collection…"), "trash", "quiet", () => Shell.AskDeleteCollection(saga)));
            line.HorizontalAlignment = HorizontalAlignment.Left; line.Margin = new Thickness(0, -12, 0, 22);
            page.Children.Add(line);
        }
        _peopleSection.Children.Add(Ui.SectionTitle(L("Personnes", "People")));
        _peopleSection.Children.Add(_people);
        page.Children.Add(_peopleSection);
        _studiosSection.Children.Add(Ui.SectionTitle(L("Studios", "Studios")));
        _studiosSection.Children.Add(_studios);
        page.Children.Add(_studiosSection);
        if (kind != BrowseKind.Search) page.Children.Add(gridHeader);
        page.Children.Add(_grid);
        // Under the grid's heading, as on Windows: over it, « All titles » stood alone below « Jellyfin didn't send this list ».
        page.Children.Add(_empty);
        // Under the grid, as Windows' MoreError (Ui.MoreFailed, shared with Home's « Recently added »).
        _moreError = Ui.MoreFailed(RetryMore);
        page.Children.Add(_moreError);
        _episodesSection.Children.Add(Ui.SectionTitle(L("Épisodes", "Episodes")));
        _episodesSection.Children.Add(_episodes);
        _sagasSection.Children.Add(Ui.SectionTitle(L("Collections", "Collections")));
        _sagasSection.Children.Add(_sagas);
        page.Children.Add(_episodesSection); page.Children.Add(_sagasSection);
        // The top of the page, which stays still as the page comes from the rail: the rest are its rows (CrossingRows).
        _top = page.Children.IndexOf(_peopleSection);
        _scroll = new ScrollViewer { Content = page };
        _scroll.ScrollChanged += (_, _) => CheckMore();
        Content = _scroll;
    }
    private readonly StackPanel _stack;
    /// <summary>How many of the page's first children make its top: title, field or tools, genres, a filter's chip.</summary>
    private readonly int _top;
    /// <summary>Its rows: the film or episode to pick up, then each part under the top (as Windows' LibraryRows).</summary>
    internal override IEnumerable<Control> CrossingRows() => [.. (_pickUp.IsVisible ? [_pickUp] : Array.Empty<Control>()), .. _stack.Children.Skip(_top).Where(x => x.IsVisible)];
    private static void Fill(ComboBox box, params string[] items) { foreach (var item in items) box.Items.Add(item); box.SelectedIndex = 0; }
    /// <summary>
    /// The lists of <see cref="LibraryFilters"/>, the choice made kept when it is still there; audio and subtitle
    /// languages only when Jellyfin can filter by them (12 or later), picture and subtitles where it looks at the files.
    /// </summary>
    private void FillChoices(string? serverVersion)
    {
        var (languages, files) = (LibraryFilters.LanguagesSupported(serverVersion), LibraryFilters.FilesSupported(serverVersion, Types));
        var filling = _filling; _filling = true;
        foreach (var (box, choices) in new[] { (_quality, LibraryFilters.Qualities()), (_rating, LibraryFilters.Ratings()), (_audio, languages ? LibraryFilters.Audio() : [LibraryFilters.Audio()[0]]), (_subtitles, LibraryFilters.Subtitles(languages)) })
        {
            var kept = Chosen(box);
            _choices[box] = choices; box.Items.Clear();
            foreach (var choice in choices) box.Items.Add(choice.Label);
            box.SelectedIndex = Math.Max(0, choices.ToList().FindIndex(x => x.Key == kept));
        }
        if (!files) _quality.SelectedIndex = _subtitles.SelectedIndex = 0;
        _audioField?.IsVisible = languages; _qualityField?.IsVisible = files; _subtitlesField?.IsVisible = files;
        _filling = filling;
    }
    /// <summary>The key of the choice made in one of those lists, null for « all ».</summary>
    private string? Chosen(ComboBox box) => _choices.TryGetValue(box, out var choices) && box.SelectedIndex > 0 && box.SelectedIndex < choices.Count ? choices[box.SelectedIndex].Key : null;

    private string Types => _collections ? "BoxSet" : _kind switch { BrowseKind.Movies => "Movie", BrowseKind.Series => "Series", _ => "Movie,Series" };
    /// <summary>Whether this list shows a grouped collection as one card (Catalog.Groups): Favorites, a filter or a sort that measures a title lift it.</summary>
    private bool Grouped(string search) { _shelving.Favorites = _favoritesOnly; return _shelving.Groups(search, Query); }
    /// <summary>The types asked (Catalog.Asked): Your library with Favorites has the collections made favourites too.</summary>
    private string Asked(string search) { _shelving.Favorites = _favoritesOnly; return Library is null ? _shelving.Asked(search) : Types; }
    private CatalogQuery Query => new(
        Genre: _genre.SelectedIndex > 0 && _genre.SelectedItem is string genre ? _genreNames.GetValueOrDefault(genre, genre) : null,
        Year: _year.SelectedIndex > 0 && int.TryParse(_year.SelectedItem as string, out var year) ? year : null,
        Played: _state.SelectedIndex switch { 1 => false, 2 => true, _ => null },
        Sort: _sort.SelectedIndex > 0 && _sort.SelectedIndex < _sorts.Count ? _sorts[_sort.SelectedIndex] : _saga is not null ? "saga" : _studio is not null ? "year" : _collections ? "title" : "recent",
        PersonId: _person?.Id, StudioId: _studio?.Id, StudioName: _studio?.Name,
        Quality: Chosen(_quality), Audio: Chosen(_audio), Subtitles: Chosen(_subtitles), MinRating: int.TryParse(Chosen(_rating), out var rating) ? rating : null);
    private string? Library => _saga?.Id ?? (_library.SelectedIndex > 0 && _library.SelectedIndex <= _libraries.Count ? _libraries[_library.SelectedIndex - 1].Id : _openedLibrary);
    private bool Filtered => _library.SelectedIndex > 0 || _genre.SelectedIndex > 0 || _year.SelectedIndex > 0 || _state.SelectedIndex > 0 || _sort.SelectedIndex > 0 || _favoritesOnly || Query.MoreFilters > 0;
    /// <summary>« Filtres · 2 » while two filters narrow the list (Catalog.FilterCount, as on Windows), Favoris and the card's state.</summary>
    private int FilterCount => (_genre.SelectedIndex > 0 ? 1 : 0) + (_year.SelectedIndex > 0 ? 1 : 0) + (_state.SelectedIndex > 0 ? 1 : 0) + (_library.SelectedIndex > 0 ? 1 : 0) + Query.MoreFilters;
    /// <summary>
    /// The line under the title, as on Windows (MainWindow.RenderLibrary): none on Movies and Shows (the title, its tools
    /// and its genres, nothing between them), on Search (its field says it), on a person, a collection or a studio.
    /// </summary>
    private string Description => _collections ? _shelving.Description : _person is not null || _saga is not null || _studio is not null || _kind is BrowseKind.Movies or BrowseKind.Series or BrowseKind.Search ? ""
        : L("Trouve ta prochaine séance dans ta bibliothèque.", "Find your next show in your library.");
    /// <summary>« Filtrer »: the card of filters shown or folded (the self-check).</summary>
    public void ToggleFilters() { _filtersOpen = !_filtersOpen; ShowTools(); if (_filtersOpen) _genre.Focus(); }
    public bool FiltersOpen => _filtersOpen;
    /// <summary>The filters folded: Escape, a click outside them, another page.</summary>
    public void CloseFilters(bool focusToggle = false)
    {
        if (!_filtersOpen) return;
        _filtersOpen = false; ShowTools();
        if (focusToggle) _filtersToggle.Focus();
    }
    private ComboBox[] FilterBoxes => [_genre, _year, _state, _library, _quality, _rating, _audio, _subtitles];
    /// <summary>
    /// A press outside the open filters folds them; one on the grid is taken by it (a poster under the pointer is not
    /// opened by the click meant to close). While one of their lists is dropped down, the press only closes that list.
    /// </summary>
    private void FoldFiltersOnPress(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if (!_filtersOpen || FilterBoxes.Any(x => x.IsDropDownOpen) || e.Source is not Visual source) return;
        if (_filters.IsVisualAncestorOf(source) || _filters == source || _filtersToggle.IsVisualAncestorOf(source) || _filtersToggle == source) return;
        CloseFilters();
        if (_grid.IsVisualAncestorOf(source)) e.Handled = true;
    }
    /// <summary>Each filter that narrows the list as a chip (Genre has its own chips on Films and Séries).</summary>
    private void ShowActiveFilters()
    {
        // A page opened on a genre while its chips are still coming: no chip of its own that would go as they come.
        var chips = _genreRow is { IsVisible: true } || _choicesPending > 0 && _kind is BrowseKind.Movies or BrowseKind.Series;
        var chosen = FilterBoxes.Where(x => x.SelectedIndex > 0 && x.SelectedItem is string && !(x == _genre && chips)).Select(x => (Box: x, Label: (string)x.SelectedItem!)).ToList();
        if (_active.Children.OfType<Button>().Select(x => x.Tag).SequenceEqual(chosen.Select(x => (object)(x.Box.GetHashCode() + ":" + x.Label)))) return;
        _active.Children.Clear();
        foreach (var (box, label) in chosen)
        {
            var chip = Ui.Action(label, "close", "chip", () => box.SelectedIndex = 0);
            chip.Tag = box.GetHashCode() + ":" + label;
            Avalonia.Automation.AutomationProperties.SetName(chip, L($"Retirer le filtre {label}", $"Remove the {label} filter"));
            _active.Children.Add(chip);
        }
    }
    private void ShowTools()
    {
        if (_kind == BrowseKind.Search) return;
        ShowGenreChips(); if (FilterCount > 0 || _favoritesOnly) _pickUp.IsVisible = false; else if (_pickUpItem is not null) _pickUp.IsVisible = true;
        var count = FilterCount;
        if (((StackPanel)_filtersToggle.Content!).Children.OfType<TextBlock>().FirstOrDefault() is { } label) label.Text = Catalog.FiltersLabel(count);
        Avalonia.Automation.AutomationProperties.SetName(_filtersToggle, Catalog.FiltersLabel(count));
        // White while a filter narrows the list, as on Windows: not for the card being open.
        _filtersToggle.Classes.Set("on", count > 0);
        _filters.IsVisible = _filtersOpen;
        ShowActiveFilters();
        _reset.IsVisible = count > 0;
        _favorites.Classes.Set("on", _favoritesOnly);
        if (((StackPanel)_favorites.Content!).Children.OfType<Icon>().FirstOrDefault() is { } heart) heart.Kind = _favoritesOnly ? "heart-filled" : "heart";
        _gridTitle.Text = _collections ? L("Collections", "Collections") : _person is not null ? Catalog.PersonText(_person.Name, _director) : _studio?.Name ?? _saga?.Name ?? (_favoritesOnly ? L("Tes favoris", "Your favorites") : L("Tous les titres", "All titles"));
    }
    /// <summary>
    /// The page whose sort is kept from one launch to the next (SavedSorts): Movies, Shows, Library, a library chosen
    /// there; none on a person's, a studio's or a collection's titles, every collection or Search.
    /// </summary>
    private string? SortPage => _person is not null || _saga is not null || _studio is not null || _collections ? null
        : SavedSorts.Page(_kind switch { BrowseKind.Movies => "Movie", BrowseKind.Series => "Series", BrowseKind.All => "library", _ => "search" }, Library);
    /// <summary>The sort chosen kept for this page (never a filter; not that of a search).</summary>
    private void KeepSort()
    {
        if (SortPage is not { } page || (_search.Text ?? "").Trim().Length > 0) return;
        var chosen = _sort.SelectedIndex > 0 && _sort.SelectedIndex < _sorts.Count ? _sorts[_sort.SelectedIndex] : SavedSorts.Default;
        var sorts = SavedSorts.With(Shell.Settings.Sorts, page, chosen);
        if (sorts == Shell.Settings.Sorts) return;
        Shell.Settings.Sorts = sorts;
        Shell.Profile.SaveSettings(Shell.Settings);
    }
    /// <summary>For the self-check: the sort shown by its key (« » for the page's default), and a choice as a click makes it.</summary>
    public string SortShown => _sort.SelectedIndex > 0 && _sort.SelectedIndex < _sorts.Count ? _sorts[_sort.SelectedIndex] : "";
    public void SortForCheck(string key) => _sort.SelectedIndex = Math.Max(0, _sorts.IndexOf(key));
    private void Reset()
    {
        var page = SortPage;
        _filling = true;
        if (_library.ItemCount > 0) _library.SelectedIndex = 0;
        _genre.SelectedIndex = 0; _year.SelectedIndex = 0; _state.SelectedIndex = 0; _sort.SelectedIndex = 0;
        _quality.SelectedIndex = 0; _rating.SelectedIndex = 0; _audio.SelectedIndex = 0; _subtitles.SelectedIndex = 0;
        _filling = false; _favoritesOnly = false;
        // « Reset » puts the sort back too: the page's default from now on (unless the reset left the library chosen).
        if (page == SortPage) KeepSort();
        ShowTools(); _ = ReloadAsync();
    }

    /// <summary>
    /// The grid, the title to pick up and the filters' choices asked together, as on Windows: the first titles never wait
    /// for the libraries, the genres, the years and Jellyfin's version (2026-12-06: the grid came only after all of them).
    /// What the person chose meanwhile, or the genre the page opened on, stays chosen when the choices come.
    /// </summary>
    public override async Task LoadAsync()
    {
        if (Shell.Session is null) return;
        await Task.WhenAll(LoadChoicesAsync(), ReloadAsync(), LoadPickUpAsync());
    }
    public override async Task RefreshAsync()
    {
        // Opened while Jellyfin was silent (Mira opened at sign-in before it, the network still down): its libraries,
        // genres and languages once it answers again. And again once Jellyfin said its library changed.
        await Task.WhenAll(_choicesLoaded && _choicesAt == Shell.Session?.LibraryChanges ? Task.CompletedTask : LoadChoicesAsync(), ReloadAsync(keep: true), LoadPickUpAsync());
    }
    /// <summary>The libraries, genres, years and languages Jellyfin offers this page (false until it answered them all).</summary>
    private bool _choicesLoaded;
    /// <summary>The library's changes known as they were asked (<see cref="Session.LibraryChanges"/>).</summary>
    private int _choicesAt;
    /// <summary>The choices being asked (a refresh may ask again while the first answer comes).</summary>
    private int _choicesPending;
    /// <summary>For the self-check: the libraries, genres and years still being asked for.</summary>
    public bool ChoicesPending => _choicesPending > 0;
    private async Task LoadChoicesAsync()
    {
        if (Shell.Session is not { } session || _kind == BrowseKind.Search) { _choicesLoaded = true; return; }
        ++_choicesPending;
        try { await LoadChoicesAsync(session); }
        finally { --_choicesPending; ShowActiveFilters(); }
    }
    private async Task LoadChoicesAsync(Session session)
    {
        // Asked together, and with the grid.
        var at = session.LibraryChanges;
        var libraries = session.Client.LibrariesAsync();
        // The genres and years of this page's titles only: a series' genre on Films gave an empty page.
        var options = session.Client.FiltersAsync(_kind switch { BrowseKind.Movies => "Movie", BrowseKind.Series => "Series", _ => "Movie,Series" });
        var version = session.Client.ServerVersionAsync();
        var loaded = true;
        try
        {
            // A mixed library holds both: offered on each page; music, photos or home videos on none.
            var found = (await libraries).Where(x => _kind switch
            {
                BrowseKind.Movies => LibrarySection.Holds(x.CollectionType, series: false),
                BrowseKind.Series => LibrarySection.Holds(x.CollectionType, series: true),
                _ => LibrarySection.Browsed(x.CollectionType)
            }).ToList();
            if (!ReferenceEquals(Shell.Session, session)) return;
            // The library chosen meanwhile stays chosen; gone from Jellyfin, the list goes back to all of them.
            var kept = Library is { } id && _saga is null ? id : null;
            // The same as before: left as it is, its list may be open.
            var same = _library.ItemCount > 0 && _openedLibrary is null && found.Select(x => (x.Id, x.Name)).SequenceEqual(_libraries.Select(x => (x.Id, x.Name)));
            _libraries = found; _openedLibrary = null;
            _filling = true;
            if (!same)
            {
                _library.Items.Clear(); _library.Items.Add(L("Toutes les bibliothèques", "All libraries")); foreach (var library in _libraries) _library.Items.Add(library.Name);
                _library.SelectedIndex = kept is null ? 0 : _libraries.FindIndex(x => x.Id == kept) + 1;
            }
            _libraryField.IsVisible = _person is null && _saga is null && _studio is null && !_collections && _libraries.Count > 1;
            _filling = false;
            if (kept is not null && _library.SelectedIndex == 0) { ShowTools(); _ = ReloadAsync(); }
        }
        catch (Exception ex) when (Errors.Expected(ex)) { _filling = false; loaded = false; }
        try
        {
            var filters = await options;
            if (!ReferenceEquals(Shell.Session, session)) return;
            // The genre and the year chosen (or the genre the page opened on) stay chosen, in the list even if Jellyfin no
            // longer names them: the grid on screen is filtered on them.
            var (genreKept, namesKept) = (_genre.SelectedIndex > 0 ? _genre.SelectedItem as string : null, Query.Genre);
            var yearKept = _year.SelectedIndex > 0 ? _year.SelectedItem as string : null;
            session.Genres.UnionWith(filters.Genres);
            // One line per label, as on Windows: a library read in French and in English has « Comédie » and « Comedy ».
            List<string> genres = [L("Tous", "All")], years = [L("Toutes", "All"), .. filters.Years.OrderDescending().Select(x => x.ToString())];
            _genreNames.Clear();
            foreach (var same in GenreGroups.FromNames(filters.Genres).GroupBy(x => x.Label, StringComparer.CurrentCultureIgnoreCase))
            {
                genres.Add(same.Key); _genreNames[same.Key] = string.Join('|', same.SelectMany(x => x.Value.Split('|')).Distinct(StringComparer.Ordinal));
            }
            if (genreKept is not null && _genreNames.TryAdd(genreKept, namesKept!)) genres.Add(genreKept);
            if (yearKept is not null && !years.Contains(yearKept)) years.Add(yearKept);
            // The same as before: left as they are, their list may be open and a chip under the keyboard.
            if (!_genre.Items.OfType<string>().SequenceEqual(genres) || !_year.Items.OfType<string>().SequenceEqual(years))
            {
                _filling = true;
                _genre.Items.Clear(); _year.Items.Clear();
                foreach (var genre in genres) _genre.Items.Add(genre);
                foreach (var year in years) _year.Items.Add(year);
                _genre.SelectedIndex = genreKept is null ? 0 : Math.Max(0, genres.FindIndex(x => string.Equals(x, genreKept, StringComparison.CurrentCultureIgnoreCase))); _year.SelectedIndex = yearKept is null ? 0 : years.IndexOf(yearKept);
                _filling = false;
                BuildGenreChips();
            }
            // Opened from a title's page under the one name it had: its other names are known now, with the titles under them.
            if (genreKept is not null && Query.Genre != namesKept) _ = ReloadAsync();
        }
        catch (Exception ex) when (Errors.Expected(ex)) { _filling = false; loaded = false; }
        try { var known = await version; if (ReferenceEquals(Shell.Session, session)) FillChoices(known); }
        catch (Exception ex) when (Errors.Expected(ex)) { loaded = false; }
        _choicesLoaded = loaded && ReferenceEquals(Shell.Session, session); _choicesAt = at;
    }

    /// <summary>Chips shown before « Plus de genres », which opens the filters at Genre (ChipGenres on Windows).</summary>
    private const int ChipGenres = 8;
    /// <summary>
    /// « Tous », then the first genres, bare text as on Windows (the chosen one white), and « Plus de genres » when there
    /// are more: a click is the choice of Genre under « Filtrer ». A genre chosen further down keeps a chip of its own.
    /// </summary>
    private void BuildGenreChips()
    {
        _genreChips.Children.Clear();
        var shown = Enumerable.Range(0, Math.Min(_genre.ItemCount, ChipGenres + 1)).ToList();
        if (_genre.SelectedIndex > ChipGenres) shown.Add(_genre.SelectedIndex);
        foreach (var i in shown)
        {
            var index = i; var name = i == 0 ? L("Tous", "All") : _genre.Items[i] as string ?? "";
            var chip = new Button { Content = name, Classes = { "chip", "genre" }, Tag = index };
            chip.Click += (_, _) => _genre.SelectedIndex = index;
            _genreChips.Children.Add(chip);
        }
        if (_genre.ItemCount > ChipGenres + 1)
        {
            var more = new Button { Content = L("Plus de genres", "More genres"), Classes = { "chip", "genre" }, Foreground = Ui.TextSecondary };
            more.Click += (_, _) => { if (!_filtersOpen) ToggleFilters(); Dispatcher.UIThread.Post(() => _genre.IsDropDownOpen = true, DispatcherPriority.Loaded); };
            _genreChips.Children.Add(more);
        }
        _genreRow.IsVisible = _genre.ItemCount > 1 && _kind is BrowseKind.Movies or BrowseKind.Series;
        ShowGenreChips();
    }
    private void ShowGenreChips()
    {
        var chosen = Math.Max(0, _genre.SelectedIndex);
        if (_genreChips.Children.Count > 0 && !_genreChips.Children.OfType<Button>().Any(x => x.Tag is int index && index == chosen)) { BuildGenreChips(); return; }
        foreach (var chip in _genreChips.Children.OfType<Button>())
        {
            if (chip.Tag is not int index) continue;
            var on = index == chosen;
            chip.Classes.Set("on", on);
            Avalonia.Automation.AutomationProperties.SetName(chip, on ? L($"{chip.Content}, affiché", $"{chip.Content}, shown") : chip.Content as string);
        }
    }
    /// <summary>What the account played lately, anywhere; nothing where Jellyfin does not say: the card keeps its own order.</summary>
    private static async Task<List<MediaItem>> PlayedLatelyAsync(Session session)
    {
        try { return await session.Client.HistoryAsync(); }
        catch (Exception ex) when (Errors.Expected(ex)) { return []; }
    }
    /// <summary>The film last started, or the episode a show is at (Catalog.PickUp): on the whole list only, as on Windows.</summary>
    private async Task LoadPickUpAsync()
    {
        if (Shell.Session is not { } session || _kind is not (BrowseKind.Movies or BrowseKind.Series) || _person is not null || _saga is not null || _studio is not null) return;
        MediaItem? item = null;
        if (!_favoritesOnly && Library is null)
        {
            try
            {
                var resuming = session.Client.ResumeAsync(); var next = _kind == BrowseKind.Series ? session.Client.NextUpAsync() : null;
                var played = PlayedLatelyAsync(session);
                var catalog = new Catalog { View = _kind == BrowseKind.Movies ? "Movie" : "Series", Resume = (await resuming).Items, NextUp = next is null ? [] : (await next).Items };
                // The same row as « Continue watching » of Home: what was played lately says which series comes first, what
                // was removed from it stays out. Without them, an episode forgotten for months came before the series
                // finished the evening before, whose next episode has no date of its own (A4-7).
                var lately = await played; var store = session.Store;
                await Task.Run(() =>
                {
                    var here = Errors.TryCache(store.RecentPlayback) ?? [];
                    catalog.Resume = Errors.TryCache(() => store.MergeResume(catalog.Resume, here)) ?? catalog.Resume;
                    catalog.RecentPlayback = ContinueWatching.History(here.Concat(lately)); catalog.HiddenResume = Errors.TryCache(store.HiddenFromResume) ?? [];
                    Errors.TryCache(() => { store.ApplyLocalProgress(catalog.Resume); store.ApplyLocalProgress(catalog.NextUp); });
                });
                item = catalog.PickUp("", Query);
            }
            catch (Exception ex) when (Errors.Expected(ex)) { }
        }
        if (!ReferenceEquals(session, Shell.Session)) return;
        _pickUp.IsVisible = item is not null;
        // The same card stays as it is, its picture asked again if it did not come; another name or picture given on
        // Jellyfin draws it again.
        if (item is null || _pickUpItem is { } known && Cards.Key(item) == Cards.Key(known))
        {
            _pickUpItem = item;
            if (item is not null && _pickUpImage is { Source: null } missed) missed.Source = await session.Images.BackdropAsync(item, 1280);
            return;
        }
        _pickUpItem = item;
        var image = new Image { Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top };
        var gradient = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative) };
        gradient.GradientStops.Add(new GradientStop(Color.Parse("#F2000000"), 0)); gradient.GradientStops.Add(new GradientStop(Color.Parse("#A6000000"), 0.45)); gradient.GradientStops.Add(new GradientStop(Color.Parse("#14000000"), 1));
        // Only the picture is clipped to the rounded card, the shade over it is not: each drawn under the same rounded clip,
        // the picture showed through at their antialiased edges, a bright line around the corners on the dark side (as on
        // Windows before its one clip). Past the corners, the shade is black on the page's black.
        var shade = new Border { Background = gradient };
        var picture = new Squircle { CornerRadius = Ui.RadiusPopover, ClipToBounds = true, Background = Ui.Surface, Child = image };
        var resume = item.Resumable;
        var actions = Ui.Row(12, Ui.Action(resume ? L("Reprendre", "Resume") : L("Regarder", "Watch"), "play", "primary", () => _ = Shell.PlayAsync(item)),
            Ui.IconButton("info", L("Voir la fiche", "See the title page"), () => Shell.Open(item), "icon", 19));
        var body = Ui.Column(6,
            new TextBlock { Text = Catalog.PickUpLabel(item), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody },
            new TextBlock { Text = item.Type == "Episode" ? item.SeriesName ?? item.Name : item.Name, FontSize = 32, FontWeight = FontWeight.Bold, TextTrimming = TextTrimming.CharacterEllipsis },
            new TextBlock { Text = Catalog.PickUpLine(item), Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 12) }, actions);
        body.VerticalAlignment = VerticalAlignment.Center; body.Margin = new Thickness(32, 0); body.MaxWidth = 720; body.HorizontalAlignment = HorizontalAlignment.Left;
        _pickUp.Child = new Grid { Children = { picture, shade, body } };
        Avalonia.Automation.AutomationProperties.SetName(_pickUp, Catalog.PickUpLabel(item));
        _pickUpImage = image;
        image.Source = await session.Images.BackdropAsync(item, 1280);
    }

    private readonly Button _refresh;
    private bool _scanning;
    /// <summary>
    /// « Actualiser », as on Windows: Jellyfin looks through its folders (what a file just added needs), how far it is on
    /// the button, then the list reloads and Mira says what changed. Without administrator rights, only the list is
    /// reloaded, and Mira says why.
    /// </summary>
    public async Task ScanAsync()
    {
        if (_scanning || Shell.Session is not { } session) return;
        _scanning = true; _refresh.IsEnabled = false;
        var label = (_refresh.Content as StackPanel)?.Children.OfType<TextBlock>().FirstOrDefault();
        var before = (_search.Text, Query, _favoritesOnly, Library);
        try
        {
            if (label is not null) label.Text = Catalog.Scanning(null);
            var progress = new Progress<double?>(p => { if (label is not null) label.Text = Catalog.Scanning(p); });
            var scanned = await session.Client.ScanAndWaitAsync(progress, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(20), session.Lifetime);
            if (label is not null) label.Text = L("Chargement…", "Loading…");
            var total = _total;
            await ReloadAsync(keep: true);
            // Counted only on the list it started from: another filter has another total.
            var added = (_search.Text, Query, _favoritesOnly, Library) == before ? Math.Max(0, _total - total) : 0;
            if (ReferenceEquals(session, Shell.Session)) Shell.Notice(Catalog.Scanned(scanned, added));
        }
        catch (OperationCanceledException) when (session.Lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (Errors.Expected(ex)) { Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
        finally { _scanning = false; _refresh.IsEnabled = true; if (label is not null) label.Text = L("Actualiser", "Refresh"); }
    }
    private async Task ReloadAsync(bool keep = false)
    {
        if (Shell.Session is not { } session) return;
        ShowTools();
        var search = _search.Text?.Trim() ?? "";
        // The search cleared while its answer comes: that answer is dropped, never shown under an empty field (M3).
        ShowRecent(_kind == BrowseKind.Search && search.Length == 0);
        if (_kind == BrowseKind.Search && search.Length == 0) { _request?.Cancel(); ++_version; _loading = false; _grid.Skeleton(0); _items.Clear(); _grid.Show(_items, GridKind, _ => new Control()); ShowPeople([]); ShowStudios([]); ShowFound([], []); _count.Text = ""; _listShown = null; _empty.Show("search", L("Que veux-tu regarder ?", "What do you want to watch?"), L("Cherche un film, une série, un épisode, une saga, un acteur ou un studio de ta bibliothèque.", "Find a movie, show, episode, collection, actor or studio in your library.")); return; }
        _request?.Cancel(); _request = new CancellationTokenSource();
        var ct = _request.Token; var version = ++_version;
        // A new list (a filter, a search, a refresh): the grid may go on again.
        ShowMoreFailed(false);
        _loading = true; var shown = false; var asked = ListKey(search);
        // Nothing shown yet: the cards' shapes, as on Windows, until the titles come.
        if (_items.Count == 0) _grid.Skeleton(2);
        try
        {
            // A refresh keeps every page already loaded, so the grid does not shrink back under the reader.
            var limit = keep ? Math.Max(JellyfinClient.PageSize, _shelving.Fetched) : JellyfinClient.PageSize;
            var grouped = Grouped(search);
            var grouping = grouped ? Shell.GroupingAsync(session) : null;
            var others = _kind == BrowseKind.Search && search.Length >= 2;
            var people = others ? session.Client.PersonsAsync(search, ct) : null;
            var studios = others ? session.Client.StudiosAsync(search, ct) : null;
            var episodes = others ? session.Client.SearchOthersAsync("Episode", search, ct) : null;
            var sagas = others ? session.Client.SearchOthersAsync("BoxSet", search, ct) : null;
            var started = DateTimeOffset.UtcNow;
            var result = await session.Client.BrowseAsync(Asked(search), Library, search.Length > 0 ? search : null, 0, _favoritesOnly, ct, Query, limit, everyTitle: _shelving.Place(search));
            Shell.Reached(started);
            // Kept for when Jellyfin does not answer, as on Windows: the list as it last came, whatever its filters.
            var kept = KeptKey(search);
            await Task.Run(() => Errors.TryCache(() => { session.Store.ApplyLocalProgress(result.Items); if (kept is not null) session.Store.Save(kept, result); }), CancellationToken.None);
            // The people, studios, episodes and sagas are a bonus: the titles show even if Jellyfin does not answer for them.
            async Task<List<MediaItem>> Bonus(Task<List<MediaItem>>? asked)
            {
                if (asked is not null) try { return await asked; } catch (Exception ex) when (!ct.IsCancellationRequested && Errors.Expected(ex)) { }
                return [];
            }
            var found = await Bonus(people); var foundStudios = await Bonus(studios); var foundEpisodes = await Bonus(episodes); var foundSagas = await Bonus(sagas);
            if (version != _version) return;
            ShowPeople(found); ShowStudios(foundStudios); ShowFound(foundEpisodes, foundSagas);
            if (grouping is not null) { _shelving.Grouping = await grouping; if (version != _version) return; }
            _shelving.Receive(result, false, search, Query);
            _items.Clear(); _items.AddRange(WithArriving(_shelving.Items)); _total = result.TotalRecordCount;
            var offset = _scroll.Offset;
            // A refresh that brings the same titles (a page come back to) keeps their cards as they are.
            _grid.Show(_items, GridKind, Poster(session));
            if (keep) _scroll.Offset = offset; else _scroll.Offset = default;
            Count();
            if (_items.Count == 0 && _found.Count + _foundStudios.Count + _foundEpisodes.Count + _foundSagas.Count == 0)
                ShowEmpty(search);
            else _empty.Hide();
            shown = true; _listShown = asked;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (UnauthorizedAccessException ex) { if (version == _version) Shell.Say(ex); }
        catch (Exception ex) when (Errors.Expected(ex))
        {
            if (version != _version) return;
            // Jellyfin not answering: said once by the window (« Hors connexion » until it answers), the list it last
            // gave shown rather than an empty page, as on Windows.
            if (!Shell.Unreached(ex)) Shell.Notice(Errors.Friendly(ex), L("Réessayer", "Try again"), () => _ = ReloadAsync());
            await ShowKeptAsync(session, version, asked);
        }
        // Once it is loaded: what comes, answered at once, is not left out of it.
        finally { if (version == _version) { _loading = false; _grid.Skeleton(0); if (shown) WatchArriving(); } }
    }
    /// <summary>Where the list is kept on this Mac: none for a search, which changes with each letter.</summary>
    private string? KeptKey(string search) => search.Length > 0 || _kind == BrowseKind.Search ? null
        : $"browse:{Types}:{(_favoritesOnly ? "favorites" : "")}:{Library}:{Query.CacheKey}";
    /// <summary>
    /// The list asked for: its page, its filters and its search, whatever Jellyfin answers. Compared with the one on
    /// screen (<see cref="_listShown"/>) when no answer comes.
    /// </summary>
    private string ListKey(string search) => $"{Types}|{(_favoritesOnly ? "favorites" : "")}|{Library}|{Query.CacheKey}|{search}";
    /// <summary>The list on screen (<see cref="ListKey"/>); null before the first one.</summary>
    private string? _listShown;
    /// <summary>
    /// Jellyfin did not give the list asked (<paramref name="asked"/>): the one it last gave for it, with what this Mac has
    /// not sent yet. None kept: the page says so, as on Windows, never the cards of the list before under the title and the
    /// filters of another (« Drama » over every film). A refresh of the list on screen leaves it as it is.
    /// </summary>
    private async Task ShowKeptAsync(Session session, int version, string asked)
    {
        if (asked == _listShown) return;
        var search = _search.Text?.Trim() ?? "";
        var kept = KeptKey(search) is not { } key ? null
            : await Task.Run(() => Errors.TryCache(() => { var list = session.Store.Load<ItemsResult>(key); if (list is not null) session.Store.ApplyLocalProgress(list.Items); return list; }));
        if (version != _version) return;
        var silent = kept is null || kept.Items.Count == 0;
        ShowPeople([]); ShowStudios([]); ShowFound([], []);
        _shelving.Favorites = _favoritesOnly; _shelving.Receive(kept ?? new ItemsResult(), false, search, Query); _shelving.Silent = silent;
        _items.Clear(); _items.AddRange(silent ? [] : WithArriving(_shelving.Items)); _total = silent ? 0 : kept!.TotalRecordCount;
        _grid.Show(_items, GridKind, Poster(session));
        _scroll.Offset = default; _listShown = asked;
        Count();
        if (!silent) { _empty.Hide(); return; }
        var empty = _shelving.Empty(search, Query, demo: false);
        _empty.Show(empty.Icon, empty.Title, empty.Hint, L("Réessayer", "Try again"), () => _ = ReloadAsync());
    }
    /// <summary>
    /// The next page, asked for as the grid's end comes within a screen below the window, as on Windows (LoadMoreIfNear):
    /// it is in place before the reader gets there, rather than 700 px from the end.
    /// </summary>
    private void CheckMore() { if (!_moreFailed && _scroll.Offset.Y + _scroll.Viewport.Height * 2 > _scroll.Extent.Height) _ = MoreAsync(); }
    private async Task MoreAsync()
    {
        if (_loading || !_shelving.HasMore || Shell.Session is not { } session) return;
        _loading = true; var version = _version;
        // A row of the cards' shapes under the last one while the next page comes, as on Windows.
        _grid.Skeleton(1);
        try
        {
            var search = _search.Text?.Trim() ?? "";
            var result = await session.Client.BrowseAsync(Asked(search), Library, search.Length > 0 ? search : null, _shelving.Fetched, _favoritesOnly, _request?.Token ?? default, Query, everyTitle: _shelving.Place(search));
            await Task.Run(() => Errors.TryCache(() => session.Store.ApplyLocalProgress(result.Items)));
            if (version != _version) return;
            // A page whose titles all went into cards already shown adds none, and is not the end.
            _shelving.Receive(result, true, search, Query);
            var known = _items.Select(x => x.Id).ToHashSet();
            var fresh = WithComing(_shelving.Items.Where(x => known.Add(x.Id)).ToList());
            _items.AddRange(fresh);
            _total = result.Items.Count == 0 ? _shelving.Fetched : result.TotalRecordCount;
            if (result.Items.Count == 0) _shelving.TotalCount = _shelving.Fetched;
            Count();
            // Its cards come as they near the screen (CardGrid.Show): the grid only gets longer.
            if (fresh.Count > 0) _grid.Show(_items, GridKind, Poster(session));
        }
        // Said under the grid, never by itself again: the reader would believe the library ends there (point 4).
        catch (Exception ex) when (Errors.Expected(ex)) { if (version == _version) ShowMoreFailed(true); }
        finally
        {
            if (version == _version)
            {
                _loading = false; _grid.Skeleton(0);
                // The grid's end is now where it stays: the next page, if the window is near it again.
                Dispatcher.UIThread.Post(CheckMore, DispatcherPriority.Loaded);
            }
        }
    }
    /// <summary>« Try again » under the grid: the same page asked again; a success clears the state, a failure leaves it.</summary>
    private void RetryMore() { ShowMoreFailed(false); _ = MoreAsync(); }
    private void ShowMoreFailed(bool failed) { _moreFailed = failed; _moreError.IsVisible = failed && _shelving.HasMore; }
    /// <summary>For the self-check: the next page failed, its state under the grid shown, and its « Try again ».</summary>
    public bool MoreFailedShown => _moreFailed && _moreError.IsEffectivelyVisible;
    public void RetryMoreForCheck() => RetryMore();
    /// <summary>For the self-check: the end of the grid brought into the window, as a reader scrolling to it.</summary>
    public void ScrollToEnd() => _scroll.Offset = new Vector(0, Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height));
    /// <summary>For the checks: a page of titles still to come (asked for, or on Jellyfin).</summary>
    public bool MoreToCome => _loading || _shelving.HasMore;
    /// <summary>For the checks: the cards in the grid, its shapes left out.</summary>
    public int GridCards => _grid.Children.Count - _grid.SkeletonCards;
    /// <summary>For the checks: the most cards the grid may hold, three screens of rows and a row more, the focused one aside.</summary>
    public int GridBound => ((int)Math.Ceiling(3 * _scroll.Viewport.Height / Math.Max(1, _grid.Pitch)) + 2) * _grid.ColumnsShown + 1;
    /// <summary>For the checks: each card of the grid at its title's place, in order, and no more than <see cref="GridBound"/>.</summary>
    public void CheckGrid(string where)
    {
        var cards = _grid.Children.Where(x => x is not SkeletonCard).ToList();
        var last = -1;
        foreach (var card in cards)
        {
            var index = CardGrid.GetIndex(card);
            if (index <= last || index >= _items.Count || card.Tag is not string key || !key.EndsWith("|" + Cards.Key(_items[index]), StringComparison.Ordinal))
                throw new InvalidOperationException($"{where}: a card stands for title {index} of {_items.Count}, after {last}.");
            last = index;
        }
        if (cards.Count > GridBound) throw new InvalidOperationException($"{where}: {cards.Count} cards in the grid, {GridBound} at most.");
    }
    /// <summary>A poster of the grid for <paramref name="session"/>'s titles.</summary>
    private Func<MediaItem, Control> Poster(Session session) => item => item.Arriving is { } download ? ArrivingCard(item, download) : item.Coming is { Series: null } unseen ? UnseenCard(item, unseen) : Cards.Poster(item, session.Images, OpenFound, Shell.Menu, CardGrid.Pixels);
    /// <summary>The grid's cards, by the size of their picture (a pinch past 105 % fetches larger ones).</summary>
    private static string GridKind => "grid" + CardGrid.Pixels;
    /// <summary>The cards' shapes shown while titles come: for the self-check.</summary>
    public int SkeletonCards => _grid.SkeletonCards;
    /// <summary>« Random » (point 19): the page of a title drawn among this page's (its filters, library, favorites), nothing played.</summary>
    private async Task RandomAsync()
    {
        if (_randomBusy || Shell.Session is not { } session) return;
        _randomBusy = true; _random.IsEnabled = false;
        try
        {
            var drawn = await session.Client.RandomAsync(RandomTitle.Types(Asked((_search.Text ?? "").Trim())), Library, _favoritesOnly, Query);
            if (!ReferenceEquals(session, Shell.Session)) return;
            if (RandomTitle.Pick(drawn, _randomLast) is not { } pick) return;
            _randomLast = pick.Id; Shell.Open(pick);
        }
        catch (Exception ex) when (Errors.Expected(ex)) { Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
        finally { _randomBusy = false; _random.IsEnabled = _items.Count > 0; }
    }
    /// <summary>For the self-check: « Random » shown and usable, and its click.</summary>
    public bool RandomOffered => _random.IsVisible && _random.IsEnabled && _random.IsEffectivelyVisible;
    public Task RandomForCheck() => RandomAsync();
    private void Count()
    {
        _random.IsEnabled = !_randomBusy && _items.Count > 0;
        _count.Text = _filtersCount.Text = (_total == 0 ? "" : _items.Any(x => x.Shelf is not null || x.Type == "BoxSet") ? _shelving.CountLine : Lang.Count(_total, "titre", "titres", "title", "titles")) + ArrivingCount;
    }
    /// <summary>The people found, drawn again only when they change (their photos do not flash at each refresh).</summary>
    private void ShowPeople(List<MediaItem> people)
    {
        _peopleSection.IsVisible = people.Count > 0;
        if (people.Select(x => x.Id).SequenceEqual(_found.Select(x => x.Id))) return;
        _found.Clear(); _found.AddRange(people); _people.Children.Clear();
        foreach (var person in people)
            _people.Children.Add(Cards.Person(person, Shell.Session?.Images, x => { RememberSearch(); Shell.OpenPerson(new PersonInfo { Id = x.Id, Name = x.Name }, null); }));
    }
    /// <summary>The studios found, each one its titles in the library; drawn again only when they change.</summary>
    private void ShowStudios(List<MediaItem> studios)
    {
        _studiosSection.IsVisible = studios.Count > 0;
        if (studios.Select(x => x.Id).SequenceEqual(_foundStudios.Select(x => x.Id))) return;
        _foundStudios = studios; _studios.Children.Clear();
        foreach (var studio in studios)
            _studios.Children.Add(Ui.Action(studio.Name, "film", "chip", () => { RememberSearch(); Shell.OpenStudio(new StudioInfo { Id = studio.Id, Name = studio.Name }); }));
    }
    /// <summary>The episodes (opened at their series' season) and the sagas found, drawn again only when they change.</summary>
    private void ShowFound(List<MediaItem> episodes, List<MediaItem> sagas)
    {
        _episodesSection.IsVisible = episodes.Count > 0; _sagasSection.IsVisible = sagas.Count > 0;
        if (Shell.Session is not { } session) return;
        // By what each card shows (Cards.Key), not its title alone: an episode watched from here, or a collection given
        // another picture, kept the card of the first search. As it was when drawn: a title marked from its card changes here.
        var (keys, sagaKeys) = (string.Join('\n', episodes.Select(Cards.Key)), string.Join('\n', sagas.Select(Cards.Key)));
        (_foundEpisodes, _foundSagas) = (episodes, sagas);
        if (keys == _episodesDrawn) Cards.Give(_episodes, episodes);
        else
        {
            _episodesDrawn = keys; _episodes.Children.Clear();
            foreach (var episode in episodes) _episodes.Children.Add(Cards.Wide(episode, session.Images, OpenFound, menu: Shell.Menu));
        }
        if (sagaKeys == _sagasDrawn) Cards.Give(_sagas, sagas);
        else
        {
            _sagasDrawn = sagaKeys; _sagas.Children.Clear();
            foreach (var saga in sagas) { var card = Cards.Poster(saga, session.Images, OpenFound, Shell.Menu); card.Width = 168; _sagas.Children.Add(card); }
        }
    }
    /// <summary>
    /// Nothing found: what is empty and the way out, in the Windows app's words (<see cref="Catalog.Empty"/>) for a search,
    /// filters, the favourites or a library; a person's, a studio's or a saga's page says whose titles are missing.
    /// </summary>
    private void ShowEmpty(string search)
    {
        if (search.Length == 0 && !Filtered && (_person is not null || _studio is not null || _saga is not null))
        {
            var text = _person is not null ? L("Aucun film ni série de ta bibliothèque ne cite cette personne.", "No movie or show in your library lists this person.")
                : _studio is not null ? L("Aucun film ni série de ta bibliothèque ne vient de ce studio.", "No movie or show in your library comes from this studio.")
                : L("Cette saga n’a aucun film de ta bibliothèque.", "None of this collection’s movies are in your library.");
            _empty.Show(_person is not null ? "user" : "film", L("Aucun titre", "No titles"), text, L("Retour", "Back"), () => Shell.Back());
            return;
        }
        var catalog = new Catalog
        {
            View = _kind switch { BrowseKind.Movies => "Movie", BrowseKind.Series => "Series", BrowseKind.Search => "search", _ => "library" },
            Favorites = _favoritesOnly, ParentId = _saga is null ? Library : null
        };
        var empty = catalog.Empty(search, Query with { PersonId = null, StudioId = null }, demo: false);
        if (search.Length > 0) _empty.Show(empty.Icon, empty.Title, empty.Hint, L("Effacer la recherche", "Clear the search"), () => _search.Text = "", undo: true);
        else if (empty.Reset) _empty.Show(empty.Icon, empty.Title, empty.Hint, L("Réinitialiser les filtres", "Reset filters"), Reset, undo: true);
        else _empty.Show(empty.Icon, empty.Title, empty.Hint, L("Actualiser", "Refresh"), () => _ = ReloadAsync());
    }
}
