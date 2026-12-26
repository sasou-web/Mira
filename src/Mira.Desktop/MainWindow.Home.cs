using System.Windows;
using System.Windows.Controls;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// « Accueil à ta main » (<see cref="HomeLayout"/>, as on Mac and in Mira web): the home page's rows in the order chosen
/// in Réglages → Apparence, each shown or not. Continuer à regarder, Tes favoris, Collections and « Nouveau dans … » (a
/// library's latest titles) are rows; « Ajoutés récemment » is the grid that goes on as it scrolls, so it stays below them.
/// </summary>
public partial class MainWindow
{
    /// <summary>The account's libraries, for their « Nouveau dans … ».</summary>
    private List<LibrarySection> _homeLibraries = [];
    private readonly Dictionary<string, (StackPanel Section, TextBlock Title, ScrollViewer Scroll, StackPanel Cards, FrameworkElement Arrows, Button SeeAll)> _shelves = [];

    private List<HomeLayout.Row> HomeRows() => HomeLayout.Rows(_settings.HomeRows, _homeLibraries);
    private bool HomeShows(string key) => HomeRows().FirstOrDefault(x => x.Key == key)?.Shown != false;
    /// <summary>The titles a row of Home shows: one more is asked, to know whether « See all » goes beside its title (<see cref="HomeLayout.SeeAll"/>).</summary>
    private const int ShelfShown = 30;

    /// <summary>The rows Jellyfin fills beside Continuer à regarder: the favourites, the collections, a library's latest titles.</summary>
    private async Task<Dictionary<string, List<MediaItem>>> LoadShelvesAsync(JellyfinClient client, CancellationToken ct)
    {
        // The connection's own answer, asked once (LibrariesAsync): those kept from the last start (KeptHome) drew the rows
        // until now, and a library added or gone since changes them here. Jellyfin silent: the ones known stay.
        try { _homeLibraries = await LibrariesAsync(client).WaitAsync(ct); }
        catch (Exception ex) when (IsExpected(ex) && !ct.IsCancellationRequested) { }
        var shown = _catalog.Shelves;
        var rows = HomeRows().Where(x => x.Shown && (x.Key is HomeLayout.Favorites or HomeLayout.Collections || x.LibraryId is not null)).ToList();
        var lists = await Task.WhenAll(rows.Select(async row =>
        {
            try
            {
                if (row.Key == HomeLayout.Collections) return await client.CollectionsAsync(ShelfShown, ct);
                // Only their titles are read, one more than shown: Jellyfin counts nothing for them (counted: false).
                return (await (row.LibraryId is { } library ? client.BrowseAsync(parentId: library, limit: ShelfShown + 1, ct: ct, everyTitle: true, counted: false) : client.BrowseAsync(Catalog.FavoriteTypes, favorites: true, limit: ShelfShown + 1, ct: ct, everyTitle: true, counted: false))).Items;
            }
            // A row that does not come leaves the others, and stays as it was unless Jellyfin refuses it.
            catch (Exception ex) when (IsExpected(ex) && !ct.IsCancellationRequested) { return Catalog.RowAfter(ex, shown.GetValueOrDefault(row.Key)); }
        }));
        var shelves = new Dictionary<string, List<MediaItem>>();
        for (var i = 0; i < rows.Count; i++) if (lists[i] is { } items) shelves[rows[i].Key] = items;
        return shelves;
    }

    /// <summary>The rows above the grid, in their order: Continuer à regarder among them.</summary>
    private void RenderShelves(bool home)
    {
        var order = new List<UIElement>();
        var shown = home ? HomeRows().Where(x => x.Shown && x.Key != HomeLayout.Latest).ToList() : [];
        foreach (var row in shown)
        {
            if (row.Key == HomeLayout.Continue) { order.Add(ResumeSection); continue; }
            var received = _catalog.Shelves.GetValueOrDefault(row.Key) ?? [];
            var items = received.Count > ShelfShown ? received.GetRange(0, ShelfShown) : received;
            if (!_shelves.TryGetValue(row.Key, out var shelf)) { _shelves[row.Key] = shelf = Shelf(); var key = row.Key; shelf.SeeAll.Click += async (_, _) => await SeeAllAsync(key); }
            shelf.Title.Text = row.Title;
            shelf.Section.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            // « See all », as « Du même studio » on a title page has it: only where the row does not show everything.
            shelf.SeeAll.Visibility = HomeLayout.SeeAll(row.Key, received.Count, ShelfShown) ? Visibility.Visible : Visibility.Collapsed;
            System.Windows.Automation.AutomationProperties.SetName(shelf.SeeAll, L($"Tout voir : {row.Title}", $"See all: {row.Title}"));
            AddCards(shelf.Cards, items, false);
            var width = PosterLayout(HomeWidth - HomeFront.Sides + HomeFront.Gap).Width;
            foreach (var card in shelf.Cards.Children.OfType<MediaCard>()) card.Resize(width);
            order.Add(shelf.Section);
        }
        if (!order.Contains(ResumeSection)) { ResumeSection.Visibility = Visibility.Collapsed; order.Insert(0, ResumeSection); }
        if (HomeShelves.Children.Cast<UIElement>().SequenceEqual(order)) return;
        HomeShelves.Children.Clear();
        foreach (var part in order) HomeShelves.Children.Add(part);
        // Away from Accueil its rows wait, cards and all, to come back with it at once (without their artwork, which the
        // image cache keeps within its budget: asked again by AddCards); on Accueil, a row hidden goes.
        foreach (var key in _shelves.Keys.Where(key => !order.Contains(_shelves[key].Section)).ToList())
        {
            if (home) _shelves.Remove(key);
            else foreach (var card in _shelves[key].Cards.Children.OfType<MediaCard>()) card.Shelve();
        }
    }
    /// <summary>A row of posters as Continuer à regarder is drawn: its title, « See all » when it does not show everything, its arrows when it goes past the window.</summary>
    private (StackPanel Section, TextBlock Title, ScrollViewer Scroll, StackPanel Cards, FrameworkElement Arrows, Button SeeAll) Shelf()
    {
        // The last card's own margin is not something to scroll to: the arrows would light for it alone.
        var cards = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, -HomeFront.Gap, 0) };
        Accessible.SetArrowKeys(cards, true);
        var scroll = new ScrollViewer { Style = (Style)FindResource(typeof(ScrollViewer)), HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = cards };
        var title = new TextBlock { FontSize = 24, FontWeight = FontWeights.Normal, Foreground = Palette.Get("TextTertiary"), VerticalAlignment = VerticalAlignment.Center };
        var arrows = RowArrows(scroll);
        var seeAll = new Button { Style = (Style)FindResource("Quiet"), Content = L("Tout voir", "See all"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Collapsed };
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        tools.Children.Add(seeAll); tools.Children.Add(arrows);
        DockPanel.SetDock(tools, Dock.Right);
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        header.Children.Add(tools); header.Children.Add(title);
        // 54 to the next row's title, as after « Continue watching »: a poster's card already keeps 30 under it.
        var section = new StackPanel { Margin = new Thickness(0, 0, 0, 5) };
        section.Children.Add(header); section.Children.Add(scroll);
        return (section, title, scroll, cards, arrows, seeAll);
    }

    /// <summary>Home was left by a row's « See all »: one step back (Esc, the mouse's back button) returns to it, where it was.</summary>
    private bool _seeAllFromHome;
    /// <summary>
    /// « See all » of a row of Home (point 16): « Tes favoris » = Your library with Favorites on, a library's row = that
    /// library's page, « Collections » = every collection (<see cref="Catalog.AllCollections"/>), each a page of the
    /// catalogue like a studio's; Home kept as it was left to come back to.
    /// </summary>
    private async Task SeeAllAsync(string key)
    {
        if (HomeRows().FirstOrDefault(x => x.Key == key) is not { } row) return;
        KeepPage(); _filtersOpen = false; ResetFilters();
        _catalog.View = "library"; _catalog.Favorites = key == HomeLayout.Favorites; _catalog.AllCollections = key == HomeLayout.Collections;
        _filterBusy = true; _catalog.ParentId = row.LibraryId;
        LibraryFilter.SelectedItem = LibraryFilter.Items.OfType<ComboBoxItem>().FirstOrDefault(x => x.Tag?.ToString() == (row.LibraryId ?? "")) ?? LibraryFilter.SelectedItem;
        // The collections by name, as their row: the other sorts stay offered.
        if (_catalog.AllCollections) SortFilter.SelectedItem = SortFilter.Items.OfType<ComboBoxItem>().FirstOrDefault(x => x.Tag?.ToString() == "title") ?? SortFilter.SelectedItem;
        _filterBusy = false;
        // A library's page, or Your library with Favorites: the sort kept for it.
        if (!_catalog.AllCollections) ApplySavedSort();
        (_personReturnView, _seeAllFromHome) = ("home", true);
        ShowFavoritesFilter(); ShowPersonFilter();
        await NavigateLibraryAsync();
    }

    /// <summary>
    /// A row's two arrows (Home's rows, a title page's): shown only when the row goes past the window, the one at an end
    /// dimmed; a press glides by about three posters.
    /// </summary>
    private StackPanel RowArrows(ScrollViewer scroll)
    {
        Button Arrow(string kind, string tip, double by)
        {
            var button = new Button { Style = (Style)FindResource("IconButton"), ToolTip = tip, Content = new Icon { Kind = kind, Width = 17, Height = 17 } };
            System.Windows.Automation.AutomationProperties.SetName(button, tip);
            button.Click += (_, _) => SmoothScroll.By(scroll, by, true);
            return button;
        }
        var previous = Arrow("back", L("Titres précédents", "Previous titles"), -624); var next = Arrow("next", L("Titres suivants", "Next titles"), 624);
        var arrows = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
        arrows.Children.Add(previous); arrows.Children.Add(next);
        scroll.ScrollChanged += (_, _) =>
        {
            arrows.Visibility = scroll.ScrollableWidth > 1 ? Visibility.Visible : Visibility.Collapsed;
            previous.IsEnabled = scroll.HorizontalOffset > 1; next.IsEnabled = scroll.HorizontalOffset < scroll.ScrollableWidth - 1;
        };
        return arrows;
    }

    // —— Réglages → Apparence ——
    /// <summary>
    /// Each row with its box and two arrows, applied at once. « Ajoutés récemment » is listed last, as the page puts it:
    /// a move never goes past it, so that each press shows.
    /// </summary>
    private void ShowHomeRowsSetting(string? focus = null)
    {
        var rows = HomeRows();
        var latest = rows.First(x => x.Key == HomeLayout.Latest);
        rows = [.. rows.Where(x => x.Key != HomeLayout.Latest), latest];
        HomeRowsList.Children.Clear();
        UIElement? focused = null;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i]; var grid = row.Key == HomeLayout.Latest;
            var check = new Switch { IsChecked = row.Shown, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(check, L("Afficher « " + RowTitle(row) + " »", "Show “" + RowTitle(row) + "”"));
            check.Click += (_, _) => ApplyHomeRows(HomeLayout.Show(Ordered(rows), _homeLibraries, row.Key, check.IsChecked == true), row.Key + "check");
            var line = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            if (!grid)
            {
                var index = i;
                Button Arrow(string kind, string verb, int step)
                {
                    var button = new Button { Style = (Style)FindResource("IconButton"), Width = 34, Height = 34, ToolTip = L($"{verb} « {row.Title} »", $"{verb} “{row.Title}”"), Content = new Icon { Kind = kind, Width = 15, Height = 15 } };
                    System.Windows.Automation.AutomationProperties.SetName(button, L($"{verb} « {row.Title} »", $"{verb} “{row.Title}”"));
                    // The arrow pressed keeps the focus, or the other one once the row reaches an end.
                    var lands = step < 0 ? (index == 1 ? "down" : "up") : (index == rows.Count - 3 ? "up" : "down");
                    button.Click += (_, _) => ApplyHomeRows(HomeLayout.Move(Ordered(rows), _homeLibraries, row.Key, step), row.Key + lands);
                    button.IsEnabled = step < 0 ? index > 0 : index < rows.Count - 2;
                    if (focus == row.Key + kind) focused = button;
                    return button;
                }
                tools.Children.Add(Arrow("up", L("Monter", "Move up"), -1)); tools.Children.Add(Arrow("down", L("Descendre", "Move down"), 1));
            }
            tools.Children.Add(check);
            if (focus == row.Key + "check") focused = check;
            DockPanel.SetDock(tools, Dock.Right); line.Children.Add(tools);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = RowTitle(row) });
            text.Children.Add(new TextBlock { Text = HomeLayout.Detail(row), Style = (Style)FindResource("SettingDescription"), Margin = new Thickness(0, 2, 0, 0) });
            line.Children.Add(text);
            HomeRowsList.Children.Add(line);
        }
        focused?.Focus();
        static string RowTitle(HomeLayout.Row row) => row.Key == HomeLayout.Latest ? L("Ajoutés récemment", "Recently added") : row.Title;
        static string Ordered(List<HomeLayout.Row> rows) => HomeLayout.Save(rows);
    }
    private void ApplyHomeRows(string value, string? focus = null)
    {
        // Reset ("") stays a reset; otherwise the « New in … » rows are kept while the libraries are unknown.
        _settings.HomeRows = value.Length == 0 ? value : HomeLayout.KeepUnread(value, _settings.HomeRows, _homeLibraries);
        if (!TrySaveSettings()) SetNotice(SettingsNotSaved);
        ShowHomeRowsSetting(focus);
        // A row newly shown comes from Jellyfin; the others move at once.
        RenderLibrary();
        if (_catalog.View == "home" && !_demo) _ = RefreshAsync(quiet: true);
    }
    private void HomeRowsReset_Click(object sender, RoutedEventArgs e) => ApplyHomeRows("");
}
