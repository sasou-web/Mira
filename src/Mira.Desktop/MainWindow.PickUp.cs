using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;
using static Mira.Core.Lang;

namespace Mira.Desktop;

/// <summary>
/// What sets Films and Séries apart from a plain grid: their genres as chips under the tools, and on top the title to
/// pick up (Catalog.PickUp), the film last started or the episode a show is at.
/// </summary>
public partial class MainWindow
{
    private MediaItem? _pickUp;
    private void RenderPickUp(string search)
    {
        var item = _catalog.Loading && _catalog.Items.Count == 0 ? null : _catalog.PickUp(search, CurrentQuery());
        PickUp.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        var before = _pickUp; _pickUp = item; if (item is null) return;
        // Written each time: the same title may have been given another name on Jellyfin since.
        PickUpLabel.Text = Catalog.PickUpLabel(item);
        PickUpTitle.Text = item.Type == "Episode" ? item.SeriesName ?? item.Name : item.Name;
        PickUpLine.Text = Catalog.PickUpLine(item);
        if (item.Id != before?.Id || item.Resumable != before.Resumable) PickUpPlay.Content = ActionLabel("play", item.Resumable ? L("Reprendre", "Resume") : L("Regarder", "Watch"));
        // Another title, or its image that did not come (Jellyfin out of reach as it was asked): asked again with the page.
        if (item.Id != before?.Id) PickUpImage.ImageSource = null;
        if (PickUpImage.ImageSource is null && _pickUpAsked != item.Id) _ = LoadPickUpImageAsync(item);
    }
    /// <summary>The title whose image is being asked for, never twice at once.</summary>
    private string? _pickUpAsked;
    private async Task LoadPickUpImageAsync(MediaItem item)
    {
        if (_images is not { } cache) return;
        _pickUpAsked = item.Id;
        BitmapSource? image;
        try { image = await cache.GetAsync(item, true); }
        finally { if (_pickUpAsked == item.Id) _pickUpAsked = null; }
        if (_pickUp?.Id == item.Id && image is not null) { PickUpImage.ImageSource = image; Motion.Fade(PickUp, 1, Motion.Normal, 0.85, Motion.Soft); }
    }
    private void PickUpBody_SizeChanged(object sender, SizeChangedEventArgs e) => PickUpBody.Clip = new System.Windows.Media.RectangleGeometry(new Rect(e.NewSize), 16, 16);
    private async void PickUpPlay_Click(object sender, RoutedEventArgs e) { if (_pickUp is { } item) await PlayAsync(item, chosen: true); }
    private async void PickUpDetails_Click(object sender, RoutedEventArgs e) { if (_pickUp is { } item) await ShowPageOfAsync(item); }
    /// <summary>
    /// The genres of Films and of Séries, grouped across languages, most frequent first: kept from the last start (KeptHome),
    /// read once per connection behind them.
    /// </summary>
    private readonly Dictionary<string, IReadOnlyList<GenreGroup>> _pageGenres = [];
    private readonly HashSet<string> _pageGenresAsked = [];
    /// <summary>Chips shown before « Plus de genres », which opens the filters with every genre.</summary>
    private const int ChipGenres = 8;
    private async Task LoadPageGenresAsync(string type)
    {
        if (!_pageGenresAsked.Add(type)) return;
        var client = _demo ? null : _client; var store = client is null ? null : _store;
        try
        {
            var titles = client is null ? (_demoItems ?? DemoLibrary.Items()).Where(x => x.Type == type).Select(x => x.Genres).ToList()
                : await client.TitleGenresAsync(type, _connectionLifetime.Token);
            // Another account meanwhile: these are not its genres.
            if (client is not null && !ReferenceEquals(client, _client)) return;
            var genres = _pageGenres[type] = GenreGroups.FromTitles(titles);
            // Shown at once at the next start, then read again behind them.
            if (store is not null) _ = Task.Run(() => TryCache(() => store.SaveGenres(type, genres)));
            RenderGenreChips();
        }
        catch (Exception ex) when (ExpectedErrors.Are(ex)) { _pageGenresAsked.Remove(type); }
    }
    /// <summary>« Tous », then the most frequent genres of the page, the one chosen lit like the rail's page.</summary>
    private void RenderGenreChips()
    {
        var shown = _catalog.View is "Movie" or "Series" && _catalog.Person is null && _catalog.Studio is null && _catalog.Saga is null;
        // Those kept from the last start show at once; Jellyfin is asked once per connection, the chips redrawn only if they changed.
        if (shown && !_pageGenresAsked.Contains(_catalog.View)) _ = LoadPageGenresAsync(_catalog.View);
        if (shown && !_pageGenres.ContainsKey(_catalog.View)) shown = false;
        shown = shown && _pageGenres[_catalog.View].Count > 1;
        GenreChipsScroll.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (!shown) return;
        var chosen = Choice(GenreFilter);
        var all = _pageGenres[_catalog.View];
        // The filter's line may hold more names than the chip (its names joined, GenreItem): the chip sharing one is it.
        var chosenNames = chosen.Split('|', StringSplitOptions.RemoveEmptyEntries);
        if (chosenNames.Length > 0 && all.FirstOrDefault(x => x.Value.Split('|').Intersect(chosenNames, StringComparer.OrdinalIgnoreCase).Any()) is { } match) chosen = match.Value;
        var genres = all.Take(ChipGenres).Select(x => (Tag: x.Value, Name: x.Label)).ToList();
        // A genre chosen further down (filters, a title page) keeps a chip of its own.
        if (chosen.Length > 0 && genres.All(x => x.Tag != chosen) && all.FirstOrDefault(x => x.Value == chosen) is { } picked) genres.Add((picked.Value, picked.Label));
        genres.Insert(0, ("", L("Tous", "All")));
        if (all.Count > genres.Count - 1) genres.Add(("…", L("Plus de genres", "More genres")));
        if (!GenreChips.Children.OfType<Button>().Select(x => x.Tag as string).SequenceEqual(genres.Select(x => x.Tag)))
        {
            GenreChips.Children.Clear();
            foreach (var (tag, name) in genres)
            {
                var chip = new Button { Content = name, Tag = tag, Style = (Style)FindResource("Quiet"), Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 8, 0), FontSize = 13 };
                Motion.SetRadius(chip, Palette.Popover);
                if (tag == "…") { chip.Foreground = Palette.Get("TextSecondary"); chip.Click += (_, _) => OpenGenreFilter(); }
                else chip.Click += (_, _) => ChooseGenre(tag, name);
                GenreChips.Children.Add(chip);
            }
        }
        foreach (var chip in GenreChips.Children.OfType<Button>())
        {
            if ((chip.Tag as string) == "…") continue;
            var on = (chip.Tag as string) == chosen;
            if (on) { chip.Background = Palette.Get("Text"); chip.Foreground = Palette.Get("OnAccent"); } else { chip.ClearValue(BackgroundProperty); chip.ClearValue(ForegroundProperty); }
            System.Windows.Automation.AutomationProperties.SetName(chip, on ? L($"{chip.Content}, affiché", $"{chip.Content}, shown") : chip.Content as string);
        }
    }
    /// <summary>A genre group as the Genre filter's choice (added to it when Jellyfin's filters list it under another name).</summary>
    private void ChooseGenre(string value, string label)
    {
        _filterBusy = true; var item = GenreItem(value, label); _filterBusy = false;
        GenreFilter.SelectedItem = item;
    }
    /// <summary>« Plus de genres »: the filters open, their Genre list dropped down.</summary>
    private void OpenGenreFilter()
    {
        if (!_filtersOpen) FiltersToggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, FiltersToggle));
        Dispatcher.BeginInvoke(() => { GenreFilter.Focus(); GenreFilter.IsDropDownOpen = true; }, System.Windows.Threading.DispatcherPriority.Loaded);
    }
}
