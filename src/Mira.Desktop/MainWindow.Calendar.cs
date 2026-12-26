using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// Missing episodes and coming ones, from TheTVDB's plugin on Jellyfin (TvdbExtension), « à leur place » (EpisodeShelf,
// tests/fixtures/calendar.json): in the season list (a season the library has none of), between a season's episodes
// (hollow tiles of the grid, MainWindow.EpisodeGrid.cs); « Épisodes manquants et sorties » in
// Réglages → Jellyfin installs the plugin, its names and pictures turned off.
public partial class MainWindow
{
    // This series' virtual episodes; the thin lines and absent seasons opened, by their first episode.
    private List<MediaItem> _seriesVirtuals = [];
    private readonly HashSet<string> _shelfOpen = [];
    // Those the library holds under a number from the series' start (« S02E26 » for S02E01) left out: not missing.
    private List<MediaItem> ShelfVirtuals => AbsoluteNumbers.Unheld(_seriesVirtuals, _episodes);
    private bool _episodesRead, _tvdbBusy, _tvdbAgain, _tvdbWorking;
    // The virtual episodes of every series, kept a minute for this connection (one request for the whole library).
    private (JellyfinClient Client, DateTime At, List<MediaItem> Episodes)? _virtualEpisodes;

    private async Task<List<MediaItem>> VirtualEpisodesAsync(JellyfinClient client)
    {
        if (_virtualEpisodes is { } kept && ReferenceEquals(kept.Client, client) && DateTime.UtcNow - kept.At < TimeSpan.FromMinutes(1)) return kept.Episodes;
        var episodes = await client.VirtualEpisodesAsync(_connectionLifetime.Token);
        _virtualEpisodes = (client, DateTime.UtcNow, episodes);
        return episodes;
    }

    /// <summary>This series' episodes from TheTVDB, put in its season list and its episodes once both are read.</summary>
    private async Task LoadCalendarAsync(MediaItem series, int version)
    {
        if (_client is not { } client) return;
        List<MediaItem> found;
        try { found = (await VirtualEpisodesAsync(client)).Where(x => x.SeriesId == series.Id).ToList(); }
        // Optional, as the similar titles: the episodes say it when Jellyfin is out of reach. Failed, those already drawn
        // stay (the first read starts with none): never gone then back at the next refresh.
        catch (Exception ex) when (IsExpected(ex)) { return; }
        if (version != _detailVersion || found.Count == 0 && _seriesVirtuals.Count == 0) return;
        _seriesVirtuals = found;
        if (_episodesRead) { FillSeasons(); RenderEpisodes(); WatchMissing(); }
    }

    /// <summary>
    /// The season list: the library's seasons (slices of a long one), then those it has none of; the one shown before
    /// stays, else that of the episode found by a search, of the next one, of one in progress, of the first unwatched,
    /// of S01E01 (a series watched to its end: not its specials).
    /// </summary>
    private void FillSeasons()
    {
        var previous = (SeasonSelector.SelectedItem as ComboBoxItem)?.Tag as EpisodePage; var extras = ExtrasShown;
        _seasonBusy = true; SeasonSelector.Items.Clear(); ReadComing();
        var own = EpisodePages.From(_episodes);
        // Those still downloading at their place too (MainWindow.ArrivingSeasons.cs).
        var pages = ArrivingShows.Pages(EpisodeShelf.Pages(own, _episodes, ShelfVirtuals, EpisodeCalendar.Today(), _settings.ShowMissingEpisodes), _episodes, ShelfVirtuals, _coming);
        foreach (var page in pages) SeasonSelector.Items.Add(new ComboBoxItem { Content = page.Label, Tag = page });
        if (SeriesExtrasPill) SeasonSelector.Items.Add(new ComboBoxItem { Content = SeriesExtras.Name, Tag = ExtrasPage });
        // Two pages or more: pills; one: the title « Episodes · 12 » in their place. The list itself is never shown: it only
        // holds the choice.
        // With bonus videos (SeriesExtras), pills for a single season too, « Extras » after it.
        FillSeasonPills(SeriesExtras.Pills(pages, SeriesExtrasPill ? _extras.Count : 0) ? pages : [], SeriesExtrasPill);
        EpisodeHeading.Visibility = SeasonStrip.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        // Among the pages shown, not `own`: with a season missing they are made again (EpisodeShelf.Pages), and a series
        // whose first season is missing opened on that one.
        var resume = (previous is null ? null : pages.FirstOrDefault(x => x.Season == previous.Season && x.Skip == previous.Skip && x.Absent == previous.Absent)
            // The season shown came into the library meanwhile: it stays.
            ?? (previous.Absent ? pages.FirstOrDefault(x => x.Season == previous.Season) : null))
            ?? EpisodePages.Holding(pages, _episodes, _episodes.FirstOrDefault(x => x.Id == _detailEpisode?.Id))
            ?? EpisodePages.Holding(pages, _episodes, _detailNext ?? EpisodePages.Start(_episodes));
        var shown = extras && SeriesExtrasPill ? ExtrasPage : resume;
        SeasonSelector.SelectedItem = SeasonSelector.Items.OfType<ComboBoxItem>().FirstOrDefault(x => ReferenceEquals(x.Tag, shown)) ?? SeasonSelector.Items.Cast<object>().FirstOrDefault();
        _seasonBusy = false;
    }

    /// <summary>A season the library has none of: a calm card for its aired episodes (their tiles on demand), then those coming.</summary>
    private void RenderAbsentSeason(EpisodePage page)
    {
        EpisodeHeading.Text = EpisodeTiles.Heading(0, 0); HideSeasonTools();
        var today = EpisodeCalendar.Today();
        var grid = TileGrid();
        foreach (var line in EpisodeShelf.Lines([], ShelfVirtuals, page.Season, true, true, today, _settings.ShowMissingEpisodes))
        {
            if (line.Kind != ShelfKind.Missing) { var tiles = new List<FrameworkElement>(); AddTiles(tiles, line, today, []); foreach (var tile in tiles) grid.Children.Add(tile); continue; }
            var key = "season-" + line.First.Id;
            EpisodesPanel.Children.Add(AbsentSeasonCard(page.Season, line.Episodes, today, key));
            if (_shelfOpen.Contains(key)) foreach (var episode in line.Episodes) grid.Children.Add(HollowTile(episode, today));
        }
        if (grid.Children.Count > 0) EpisodesPanel.Children.Add(grid);
        LayoutTiles();
    }

    // « La saison 1 n’est pas dans ta bibliothèque », how many and when, where they come from; its episodes on demand.
    private Border AbsentSeasonCard(int season, IReadOnlyList<MediaItem> run, DateOnly today, string key)
    {
        var open = _shelfOpen.Contains(key);
        var card = new Border { BorderBrush = Palette.Get("Line"), BorderThickness = new Thickness(1), CornerRadius = Palette.Card, Padding = new Thickness(22), Margin = new Thickness(0, 0, 0, EpisodeTiles.RowGap) };
        var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new Icon { Kind = "calendar", Width = 26, Height = 26, Margin = new Thickness(0, 2, 18, 0), VerticalAlignment = VerticalAlignment.Top, Foreground = Palette.Get("Faint") });
        var copy = new StackPanel(); Grid.SetColumn(copy, 1);
        copy.Children.Add(new TextBlock { Text = EpisodeShelf.SeasonTitle(season), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("TextBody"), TextWrapping = TextWrapping.Wrap });
        copy.Children.Add(new TextBlock { Text = EpisodeShelf.SeasonText(run, today), FontSize = 13, Foreground = Palette.Get("Muted"), TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 4, 0, 0) });
        var show = new Button { Style = (Style)FindResource("Quiet"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-12, 8, 0, 0) };
        var label = new StackPanel { Orientation = Orientation.Horizontal };
        label.Children.Add(new TextBlock { Text = EpisodeShelf.ShowSeason(run.Count, open), FontWeight = FontWeights.SemiBold });
        label.Children.Add(new Icon { Kind = open ? "up" : "down", Width = 12, Height = 12, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        show.Content = label; AutomationProperties.SetName(show, ((TextBlock)label.Children[0]).Text);
        show.Click += (_, _) => Toggle(key);
        copy.Children.Add(show);
        grid.Children.Add(copy);
        // « Télécharger la saison 2 » (MainWindow.MissingDownloads.cs), on the right.
        if (MissingSeasonPart(season, run) is { } get) { Grid.SetColumn(get, 2); grid.Children.Add(get); }
        card.Child = grid;
        return card;
    }

    private void Toggle(string key)
    {
        if (!_shelfOpen.Remove(key)) _shelfOpen.Add(key);
        RenderEpisodes();
    }

    /// <summary>« Épisodes manquants et sorties », for an administrator: where TheTVDB's plugin is, and the button that moves it on.</summary>
    /// <param name="said">As for Intro Skipper (<see cref="ShowIntroSkipperAsync"/>): said at once and kept, the row read again.</param>
    private async Task ShowTvdbAsync(string? said = null)
    {
        if (_demo || _client is not { } client) { TvdbRow.Visibility = Visibility.Collapsed; return; }
        if (said is not null) TvdbStatus.Text = said;
        if (_tvdbBusy) { _tvdbAgain |= said is not null; return; }
        _tvdbBusy = true;
        try
        {
            if (!await IsAdministratorAsync(client) || await client.TvdbStateAsync(_connectionLifetime.Token) is not { } state) { TvdbRow.Visibility = Visibility.Collapsed; return; }
            if (!ReferenceEquals(client, _client)) return;
            TvdbRow.Visibility = Visibility.Visible;
            TvdbPrivacy.Text = TvdbExtension.Privacy; TvdbRow.State = ExtensionState(state);
            TvdbButton.Visibility = Visibility.Visible; TvdbButton.IsEnabled = !_tvdbWorking;
            switch (state)
            {
                case TvdbExtension.State.Absent:
                    TvdbState.Text = L("Sur la page d’une série : les épisodes qui manquent à ta bibliothèque et la date des prochains, avec une page « À venir » sur ton téléphone. Jellyfin les prend sur TheTVDB, par son extension officielle.", "On a series’ page: the episodes missing from your library and the date of the next ones, with a “Coming up” page on your phone. Jellyfin gets them from TheTVDB, through its official plugin.");
                    TvdbButton.Content = L("Activer", "Turn on");
                    break;
                case TvdbExtension.State.Restart:
                    TvdbState.Text = L("L’extension TheTVDB est installée : Jellyfin la charge à son redémarrage.", "The TheTVDB plugin is installed: Jellyfin loads it when it restarts.");
                    TvdbButton.Content = L("Redémarrer Jellyfin", "Restart Jellyfin");
                    break;
                case TvdbExtension.State.Active:
                    var episodes = await VirtualEpisodesAsync(client);
                    var (missing, coming) = EpisodeCalendar.Read(episodes, EpisodeCalendar.Today());
                    TvdbState.Text = L("Activé.", "On.") + " " + (missing.Count + coming.Count == 0
                        ? L("Rien ne manque ni n’est annoncé pour l’instant ; Jellyfin relit TheTVDB à chaque analyse de la bibliothèque.", "Nothing missing or announced for now; Jellyfin checks TheTVDB again at each library scan.")
                        : string.Join(", ", new[] { missing.Count > 0 ? Lang.Count(missing.Count, "épisode manquant", "épisodes manquants", "missing episode", "missing episodes") : null, coming.Count > 0 ? Lang.Count(coming.Count, "épisode à venir", "épisodes à venir", "coming episode", "coming episodes") : null }.OfType<string>()) + ".");
                    TvdbButton.Visibility = Visibility.Collapsed;
                    break;
                default:
                    TvdbState.Text = L("L’extension TheTVDB est désactivée dans le tableau de bord de Jellyfin (Extensions) : réactive-la là-bas.", "The TheTVDB plugin is turned off in Jellyfin’s dashboard (Plugins): turn it back on there.");
                    TvdbButton.Visibility = Visibility.Collapsed;
                    break;
            }
        }
        catch (OperationCanceledException) when (_connectionLifetime.IsCancellationRequested) { }
        // Jellyfin out of reach: the rest of the tab says so already; this comes back with it.
        catch (Exception ex) when (IsExpected(ex)) { }
        finally { _tvdbBusy = false; if (_tvdbAgain) { _tvdbAgain = false; _ = ShowTvdbAsync(); } }
    }

    /// <summary>
    /// Installs the plugin (its names and pictures off) when it isn't there, then restarts Jellyfin when nobody is
    /// watching, waits for it, and has it scan the libraries: the missing episodes arrive with the scan.
    /// </summary>
    private async void Tvdb_Click(object sender, RoutedEventArgs e)
    {
        if (_client is not { } client || _tvdbWorking) return;
        _tvdbWorking = true; TvdbButton.IsEnabled = false; TvdbStatus.Text = "";
        try
        {
            if (await client.TvdbStateAsync() == TvdbExtension.State.Absent)
            {
                TvdbStatus.Text = L("Installation de l’extension TheTVDB…", "Installing the TheTVDB plugin…");
                if (!await client.InstallTvdbAsync())
                {
                    TvdbStatus.Text = L("Jellyfin n’a pas pu l’installer : son dépôt d’extensions ne répond peut-être pas. Réessaie plus tard.", "Jellyfin couldn’t install it: its plugin repository may not be answering. Try again later.");
                    return;
                }
            }
            if ((await client.ViewersAsync()).Count > 0)
            {
                await ShowTvdbAsync(L("Quelqu’un regarde sur Jellyfin en ce moment : redémarre-le quand ce sera fini.", "Someone is watching on Jellyfin right now: restart it once they’re done."));
                return;
            }
            TvdbStatus.Text = L("Jellyfin redémarre…", "Jellyfin is restarting…");
            var loaded = await client.RestartToLoadAsync(client.TvdbStateAsync, ct: _connectionLifetime.Token);
            if (!ReferenceEquals(client, _client)) return;
            if (!loaded)
            {
                await ShowTvdbAsync(L("Jellyfin n’a pas encore chargé l’extension : réessaie dans un moment.", "Jellyfin hasn’t loaded the plugin yet: try again in a moment."));
                return;
            }
            await client.ScanLibrariesAsync();
            _virtualEpisodes = null;
            await ShowTvdbAsync(L("Jellyfin analyse ta bibliothèque : les épisodes manquants et les prochaines sorties arrivent d’ici quelques minutes.", "Jellyfin is scanning your library: missing episodes and coming ones show up within a few minutes."));
        }
        catch (OperationCanceledException) when (_connectionLifetime.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex)) { TvdbStatus.Text = ServerError(ex); }
        finally { _tvdbWorking = false; TvdbButton.IsEnabled = true; }
    }
}
