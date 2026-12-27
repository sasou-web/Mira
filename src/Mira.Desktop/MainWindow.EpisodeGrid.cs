using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// A series' episodes as a grid of stills (EpisodeTiles, mock-up B chosen by ogsas on 2026-11-12): four a row at the usual
// width, the seasons as pills, the one Lecture plays framed in white with its tag, a watched one with a check on its
// picture; those the library lacks (EpisodeShelf) are hollow tiles at their place, a run of them one tile that opens.
public partial class MainWindow
{
    // The tiles of the page, and their picture, sized again when the page's width changes.
    private readonly List<(FrameworkElement Tile, FrameworkElement Picture)> _tiles = [];
    private double _tileWidth;
    // A tile's template: its content alone (no button wash: the picture says the hover).
    private static readonly ControlTemplate TileTemplate = MakeTileTemplate();
    private static ControlTemplate MakeTileTemplate()
    {
        var template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        template.Seal(); return template;
    }

    /// <summary>The ring of a tile under the pointer: the posters' (MediaCard).</summary>
    private static readonly SolidColorBrush HoverRing = Frozen(new SolidColorBrush(Color.FromArgb(235, 245, 245, 245)));
    /// <summary>Under a watched tile's check and a tile's play button: made once, frozen (one brush each for every tile).</summary>
    private static readonly SolidColorBrush CheckShade = Frozen(new SolidColorBrush(Color.FromArgb(0xA0, 0, 0, 0))), PlayShade = Frozen(new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)));
    private static T Frozen<T>(T value) where T : Freezable { value.Freeze(); return value; }

    // The tiles' panel: as wide as the page plus one gap, each tile followed by its gap.
    private static WrapPanel TileGrid() => new() { Margin = new Thickness(0, 0, -EpisodeTiles.Gap, 0) };

    /// <summary>
    /// The shapes of two rows of tiles until Jellyfin gives the episodes, as the library's cards (<see cref="ShowSkeleton"/>):
    /// the page is its size already, and the real ones take their place. They breathe only while they show.
    /// </summary>
    private void ShowEpisodeShapes()
    {
        _tiles.Clear(); EpisodesPanel.Children.Clear();
        // Its line stays empty until then: the seasons, or the title of a single one.
        EpisodeHeading.Visibility = Visibility.Collapsed;
        var width = EpisodesPanel.ActualWidth > 200 ? EpisodesPanel.ActualWidth : Math.Max(600, LibraryShell.ActualWidth - 156);
        var shapes = TileGrid(); shapes.IsHitTestVisible = false; _tileWidth = EpisodeTiles.Width(width);
        for (var i = 0; i < EpisodeTiles.Columns(width) * 2; i++)
        {
            var tile = new StackPanel(); var picture = new Border { Background = Palette.Get("Surface") };
            tile.Children.Add(picture);
            tile.Children.Add(Line(12, .62, "Raised", 14)); tile.Children.Add(Line(9, .34, "Surface", 10));
            shapes.Children.Add(Tile(tile, picture));
        }
        shapes.IsVisibleChanged += (_, e) => Motion.Pulse(shapes, e.NewValue is true, LibraryRevealMs);
        EpisodesPanel.Children.Add(shapes);

        Border Line(double height, double share, string ink, double above) => new()
        {
            Height = height, Width = Math.Round(_tileWidth * share), HorizontalAlignment = HorizontalAlignment.Left,
            Background = Palette.Get(ink), CornerRadius = new CornerRadius(3), Margin = new Thickness(0, above, 0, 0)
        };
    }

    /// <summary>
    /// The episodes' grid, its arrows card by card as the library's grid (<see cref="Accessible.SetArrowKeys"/>: → at a
    /// row's end goes on to the next row's first episode), staying on the first and the last episode; ↑ from the first row
    /// goes back to the season's pill. Left to WPF, → on a row's last tile went to the rail's « Getting started », then ←
    /// to a card of the library hidden under the page (recette W-f, the Dell, 2026-12-19).
    /// </summary>
    private WrapPanel KeyedTileGrid()
    {
        var grid = TileGrid(); Accessible.SetArrowKeys(grid, true);
        grid.PreviewKeyDown += (_, e) =>
        {
            if (e.Handled || Keyboard.Modifiers != ModifierKeys.None) return;
            if (e.Key is Key.Left or Key.Right) e.Handled = true;
            else if (e.Key == Key.Up && ShownSeasonPill() is { } pill) { pill.Focus(); e.Handled = true; }
        };
        return grid;
    }
    /// <summary>The pill of the season shown, when the season line is there.</summary>
    private Button? ShownSeasonPill() =>
        SeasonStrip.IsVisible ? SeasonPills.Children.OfType<Button>().FirstOrDefault(x => AutomationProperties.GetItemStatus(x).Length > 0 && x.IsVisible) : null;
    /// <summary>
    /// ↓ from a season's pill: the first tile of its episodes (WPF found none below the line of pills: recette W-e, the Dell,
    /// 2026-12-19); from the list, the counter or « ⋮ », at the other end of the line, the last tile of the first row, under
    /// them. ← and → stay among the pills (<see cref="Accessible.SetArrowKeys"/>), Tab stops on them once.
    /// </summary>
    private void SeasonLine_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.Down || Keyboard.Modifiers != ModifierKeys.None) return;
        var tiles = _episodeGrid?.Children.OfType<FrameworkElement>().Where(x => x.IsVisible && x.Focusable && x.IsEnabled).ToList() ?? [];
        var row = e.OriginalSource is DependencyObject from && SeasonStrip.IsAncestorOf(from) ? 1 : EpisodeTiles.Columns(EpisodesPanel.ActualWidth);
        if (tiles.Take(row).LastOrDefault() is not { } tile) return;
        tile.Focus(); tile.BringIntoView(); e.Handled = true;
    }

    /// <summary>An episode's tile and what is written again on it when it is kept (<see cref="EpisodeTiles.Key"/>).</summary>
    private sealed record EpisodeTileParts(Button Button, Grid Picture, TextBlock Meta, TextBlock? Copy, Image Still)
    {
        /// <summary>The width, in pixels, its still was last asked at (<see cref="AskStill"/>); none yet, or never for a still « Cacher les spoilers » hides.</summary>
        public int StillPixels { get; set; }
        /// <summary>Its still did not come (Jellyfin out of reach, too slow): asked again once Jellyfin answers (<see cref="RetryMissedStills"/>).</summary>
        public bool StillMissed { get; set; }
    }
    // The episodes' tiles of the grid drawn last, by key: the next drawing keeps those whose key is the same (smoothness
    // lot 6: the grid was made again two to four times while a series' page opened, each still asked for again).
    private Dictionary<string, EpisodeTileParts> _episodeTilePool = [];
    private WrapPanel? _episodeGrid;
    private ImageCache? _episodeTileImages;
    /// <summary>Episode tiles made, grids drawn, those drawn with nothing to change (left as they were), stills asked: --smooth-check counts them.</summary>
    internal static int EpisodeTilesMade, EpisodeGridsDrawn, EpisodeGridsKept, EpisodeStillsAsked;

    private void AddTiles(List<FrameworkElement> tiles, ShelfLine line, DateOnly today, Dictionary<string, EpisodeTileParts> kept)
    {
        switch (line.Kind)
        {
            case ShelfKind.Episode: tiles.Add(EpisodeTile(line.First, kept)); break;
            case ShelfKind.Arriving: tiles.Add(ArrivingEpisodeTile(line.First, line.First.ParentIndexNumber ?? 1, today)); break;
            case ShelfKind.Coming: tiles.Add(HollowTile(line.First, today)); break;
            default:
                tiles.Add(GapTile(line, today));
                if (_shelfOpen.Contains(line.First.Id)) foreach (var episode in line.Episodes) tiles.Add(HollowTile(episode, today));
                break;
        }
    }

    /// <summary>
    /// The season's grid with these tiles. The grid drawn last stays, and the tiles it already holds where they are: the same
    /// tiles in the same order, nothing is measured or drawn again.
    /// </summary>
    private void PlaceEpisodeGrid(List<FrameworkElement> tiles)
    {
        var grid = _episodeGrid ??= KeyedTileGrid(); EpisodeGridsDrawn++;
        var panel = EpisodesPanel.Children;
        if (!panel.Contains(grid)) { panel.Clear(); panel.Add(grid); }
        else for (var i = panel.Count - 1; i >= 0; i--) if (!ReferenceEquals(panel[i], grid)) panel.RemoveAt(i);
        if (PlaceTiles(grid.Children, tiles)) EpisodeGridsKept++;
    }
    /// <summary>
    /// <paramref name="children"/> made <paramref name="tiles"/>, in their order: those no longer shown leave, the others
    /// move only when out of place. True when nothing had to change.
    /// </summary>
    private static bool PlaceTiles(UIElementCollection children, List<FrameworkElement> tiles)
    {
        var same = true; var wanted = new HashSet<UIElement>(tiles);
        for (var i = 0; i < tiles.Count; i++)
        {
            while (i < children.Count && !ReferenceEquals(children[i], tiles[i]) && !wanted.Contains(children[i])) { children.RemoveAt(i); same = false; }
            if (i < children.Count && ReferenceEquals(children[i], tiles[i])) continue;
            if (tiles[i].Parent is Panel parent) parent.Children.Remove(tiles[i]);
            children.Insert(i, tiles[i]); same = false;
        }
        if (children.Count > tiles.Count) { children.RemoveRange(tiles.Count, children.Count - tiles.Count); same = false; }
        return same;
    }
    /// <summary>No grid of episodes on the page (a film, another series, the bonus, a season the library lacks): its tiles and their stills go.</summary>
    private void ForgetEpisodeTiles()
    {
        _episodeTilePool = [];
        _episodeGrid?.Children.Clear(); _episodeGrid = null;
    }

    /// <summary>The tiles at the page's width: <see cref="EpisodeTiles.Columns"/> a row, pictures in 16:9.</summary>
    private void LayoutTiles()
    {
        var width = EpisodesPanel.ActualWidth;
        if (width <= 0 || _tiles.Count == 0) return;
        _tileWidth = EpisodeTiles.Width(width);
        foreach (var (tile, picture) in _tiles) SizeTile(tile, picture);
        ScheduleStills();
    }

    private bool _stillsScheduled;
    /// <summary>Once laid out, at most once a frame however often the page scrolls (as the grid's posters, ScheduleVisibleArtwork).</summary>
    private void ScheduleStills()
    {
        if (_stillsScheduled) return; _stillsScheduled = true;
        Dispatcher.BeginInvoke(() => { _stillsScheduled = false; LoadVisibleStills(); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }
    /// <summary>
    /// The stills of the tiles on screen or within a screen of it, in either direction (<see cref="CardReach.Wanted"/>), at
    /// their tile's width (smoothness lot 6, 2026-12-06): a season of a hundred episodes no longer asks and decodes a hundred
    /// stills as its page opens, nor at 420 units each whatever its tiles' width. The tiles further down ask for theirs as
    /// the page scrolls to them; a tile grown wider (the window) asks again for a sharper one when it comes near.
    /// </summary>
    private void LoadVisibleStills()
    {
        if (_images is null || _episodeGrid is not { IsVisible: true } grid || DetailScroll.ActualHeight <= 0 || !grid.IsDescendantOf(DetailScroll)) return;
        var place = grid.TransformToAncestor(DetailScroll); var height = DetailScroll.ActualHeight;
        foreach (var parts in _episodeTilePool.Values)
        {
            if (!ReferenceEquals(parts.Button.Parent, grid)) continue;
            var top = place.Transform((Point)VisualTreeHelper.GetOffset(parts.Button)).Y;
            if (CardReach.Wanted(top, parts.Button.ActualHeight, height, height)) AskStill(parts);
        }
    }
    /// <summary>
    /// A tile's still at the width its tile has now, never wider than the one size all were asked at before (<see
    /// cref="ImageCache.EpisodeTileWidth"/>): asked again only when that takes more pixels than it holds, set without a fade
    /// over the one it shows. The first fades in when it comes from Jellyfin, as before.
    /// </summary>
    private void AskStill(EpisodeTileParts parts)
    {
        if (_images is not { } cache || parts.Button.Tag is not MediaItem episode) return;
        var width = Math.Min(_tileWidth > 0 ? _tileWidth : ImageCache.EpisodeTileWidth, ImageCache.EpisodeTileWidth); var pixels = cache.Pixels(width);
        if (pixels <= parts.StillPixels) return;
        parts.StillPixels = pixels; EpisodeStillsAsked++;
        var request = cache.EpisodeAsync(episode, width); var cached = request.IsCompletedSuccessfully; var first = parts.Still.Source is null;
        _ = SetAsync();
        async Task SetAsync()
        {
            var still = await request;
            // A sharper one asked meanwhile sets itself.
            if (parts.StillPixels != pixels) return;
            if (still is null) { parts.StillMissed = true; return; }
            parts.Still.Source = still;
            if (first && !cached) Motion.Fade(parts.Still, 1, Motion.Slow, 0, Motion.Soft);
        }
    }
    /// <summary>
    /// The stills that did not come, asked again now that Jellyfin answers, as the posters of the page behind
    /// (<see cref="RetryMissedArtwork"/>): their tiles stayed grey until the season or the page was left.
    /// </summary>
    private void RetryMissedStills()
    {
        var missed = false;
        foreach (var parts in _episodeTilePool.Values.Where(x => x.StillMissed)) { parts.StillMissed = false; parts.StillPixels = 0; missed = true; }
        if (missed) ScheduleStills();
    }
    private void SizeTile(FrameworkElement tile, FrameworkElement picture)
    {
        var width = _tileWidth > 0 ? _tileWidth : 300; var height = Math.Round(width * 9 / 16);
        // A kept tile already at this size: its clip stays (a new one would draw it again).
        if (tile.Width == width && picture.Width == width && picture.Height == height && picture.Clip is not null) return;
        tile.Width = width; picture.Width = width; picture.Height = height;
        picture.Clip = new RectangleGeometry(new Rect(0, 0, width, height), 10, 10);
    }
    private void EpisodesPanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // The bonus show a row of each kind: another count of columns draws them again.
        if (e.WidthChanged && ExtrasShown && EpisodeTiles.Columns(e.NewSize.Width) != _extrasColumns) { RenderEpisodes(); return; }
        if (e.WidthChanged && _tiles.Count > 0 && EpisodeTiles.Width(e.NewSize.Width) != _tileWidth) LayoutTiles();
    }
    private T Tile<T>(T tile, FrameworkElement picture) where T : FrameworkElement
    {
        tile.Margin = new Thickness(0, 0, EpisodeTiles.Gap, EpisodeTiles.RowGap); tile.VerticalAlignment = VerticalAlignment.Top;
        _tiles.Add((tile, picture)); SizeTile(tile, picture);
        return tile;
    }

    private Button EpisodeTile(MediaItem episode, Dictionary<string, EpisodeTileParts> kept)
    {
        var isNext = _detailNext?.Id == episode.Id; var opened = _detailEpisode?.Id == episode.Id; var wanted = opened && _detailEpisodeFound;
        // « Cacher les spoilers »: an episode not started shows Jellyfin's BlurHash of its still, the still never fetched.
        var hidden = Spoilers.Hides(episode, _settings.HideSpoilers);
        var key = EpisodeTiles.Key(episode, isNext, wanted, hidden);
        // Drawn already as it would be now: kept, its episode (the one Jellyfin just gave), its line and its copy written again.
        if (kept.Remove(key, out var parts))
        {
            parts.Button.Tag = episode; NameTile(parts.Button, episode, isNext, wanted);
            long? bytes = _episodeSizes is { } all && all.TryGetValue(episode.Id, out var read) ? read : null;
            parts.Meta.Text = EpisodeTiles.Meta(episode, EpisodeCalendar.Today(), bytes); _episodeMeta[episode.Id] = (parts.Meta, episode);
            if (parts.Copy is { } copied) { copied.Text = CopyState(episode.Id) ?? ""; _episodeCopyLabels[episode.Id] = copied; }
            _episodeTilePool[key] = parts; _tiles.Add((parts.Button, parts.Picture)); SizeTile(parts.Button, parts.Picture);
            return parts.Button;
        }
        EpisodeTilesMade++;
        var button = SlidingText.Zone(new Button { Style = (Style)FindResource("Quiet"), Template = TileTemplate, Background = Brushes.Transparent, Padding = new Thickness(0), BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch, Tag = episode });
        var root = new StackPanel { Background = Brushes.Transparent };
        var picture = new Grid { Background = Palette.Get("Raised2") };
        // Under the pointer, as a poster (MediaCard): the still zooms gently inside its rounded frame.
        var zoom = new ScaleTransform(1, 1);
        var image = new Image { Stretch = Stretch.UniformToFill, RenderTransformOrigin = new Point(.5, .5), RenderTransform = zoom }; picture.Children.Add(image);
        if (hidden) image.Source = BlurHash.Of(episode, Spoilers.Still(episode)) is { } hash ? MediaCard.Blur(hash, 16 / 9d) : null;
        var progress = EpisodeTiles.Progress(episode);
        if (progress > 0)
        {
            picture.Children.Add(MediaCard.ProgressCapsule(progress, 10));
        }
        if (episode.UserData.Played)
            picture.Children.Add(new Border { Width = 22, Height = 22, CornerRadius = Palette.Card, Background = CheckShade, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 8, 0), Child = new Icon { Kind = "check", Width = 13, Height = 13, Foreground = Brushes.White } });
        // Play: always on the one to watch, white as the page's Resume; on the others, dark, under the pointer or the keyboard.
        var play = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Background = isNext ? Palette.Get("Text") : PlayShade, Child = new Icon { Kind = "play", Width = 20, Height = 20, Foreground = isNext ? Palette.Get("OnAccent") : Brushes.White, Margin = new Thickness(3, 0, 0, 0) }, Visibility = isNext ? Visibility.Visible : Visibility.Hidden };
        picture.Children.Add(play);
        // « UP NEXT », then « YOUR SEARCH » on the episode a search found (point 10, mock-up B): white tags side by side.
        if (EpisodeTiles.Tags(isNext, wanted) is { Count: > 0 } tags)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10, 10, 0, 0) };
            foreach (var tag in tags) row.Children.Add(TileTagView(tag, row.Children.Count > 0));
            picture.Children.Add(row);
        }
        // The poster's light ring, under the pointer or the keyboard, the one to watch included: no frame of its own, so the two never look alike.
        var quiet = Hover(button, picture, zoom, play, isNext);
        root.Children.Add(picture);
        // Its name and its date take 49 whatever font draws them, which a series' first screen counts on (SeriesFront.Names).
        var title = new TextBlock { FontSize = 14, LineHeight = 19, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 11, 0, 0) };
        if (EpisodeTiles.Number(episode) is { Length: > 0 } number) title.Inlines.Add(new Run(number + "  ") { FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("Muted") });
        title.Inlines.Add(new Run(episode.Name));
        root.Children.Add(SlidingText.Wrap(title));
        long? size = _episodeSizes is { } sizes && sizes.TryGetValue(episode.Id, out var known) ? known : null;
        var meta = new TextBlock { Text = EpisodeTiles.Meta(episode, EpisodeCalendar.Today(), size), FontSize = 12, LineHeight = 16, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, FontWeight = FontWeights.Normal, Foreground = Palette.Get("Muted"), Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        root.Children.Add(meta); _episodeMeta[episode.Id] = (meta, episode);
        var overview = hidden ? Spoilers.HiddenSummary : OverviewText.Plain(episode.Overview, flat: true);
        if (overview.Length > 0)
            root.Children.Add(new TextBlock { Text = overview, FontSize = 12, FontWeight = FontWeights.Normal, FontStyle = hidden ? FontStyles.Italic : FontStyles.Normal, Foreground = Palette.Get("Faint"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 34, LineHeight = 17, Margin = new Thickness(0, 6, 0, 0) });
        TextBlock? copyLabel = null;
        if (CanKeep(episode)) { copyLabel = EpisodeCopyLabel(episode); copyLabel.HorizontalAlignment = HorizontalAlignment.Left; copyLabel.Margin = new Thickness(0, 6, 0, 0); root.Children.Add(copyLabel); }
        button.Content = root;
        NameTile(button, episode, isNext, wanted);
        // The episode of the tile's last drawing (a kept tile gets the one Jellyfin just gave): played, and its menu made from it when it opens.
        button.Click += async (_, _) => { if (button.Tag is MediaItem shown) await PlayAsync(shown, chosen: true); };
        button.ContextMenu = EpisodeMenu(button);
        // Its still asked once it comes within a screen of the page's view, at its tile's width (LoadVisibleStills).
        _episodeTilePool[key] = new EpisodeTileParts(button, picture, meta, copyLabel, image) { StillPixels = hidden ? int.MaxValue : 0 };
        // The episode the page opens at comes into view the first time its season shows, and takes the keyboard from
        // « Resume » (Enter plays the one searched for) unless it went elsewhere meanwhile; the tile is not lit for that.
        if (opened && !_detailEpisodeShown) { _detailEpisodeShown = true; HoldFoundEpisode(button, quiet); }
        return Tile(button, picture);
    }

    /// <summary>How long the episode a search found is kept in view while the page around it settles.</summary>
    private const int FoundEpisodeHoldMs = 3000;
    /// <summary>
    /// The episode a search found brought into view with the keyboard on it, and kept there while the page settles: its
    /// picture growing to the window's height, the logo, the summary and the cast move it after it was first brought in.
    /// Done once, at the first layout where its tile shows, the tile then brought back each time the page moves it away,
    /// for <see cref="FoundEpisodeHoldMs"/>, unless the person scrolls or takes the keyboard elsewhere meanwhile. Done
    /// once before, at a single moment: with the episodes already known, it ran before the page's own first focus
    /// (DispatcherPriority.Loaded comes before Input), which then put the keyboard back on « Resume · S01 E01 » and the
    /// page back at its top (recette W-l, the Dell, 2026-12-19): Enter played the first episode, not the one searched for.
    /// </summary>
    private void HoldFoundEpisode(Button button, Action<bool> quiet)
    {
        var version = _detailVersion; var until = Environment.TickCount64 + FoundEpisodeHoldMs; var steps = SmoothScroll.Steps; var taken = false;
        void Hold(object? sender, EventArgs e)
        {
            if (version != _detailVersion || Environment.TickCount64 > until || SmoothScroll.Steps != steps || DetailOverlay.Visibility != Visibility.Visible) { Stop(); return; }
            if (!button.IsVisible || button.ActualHeight <= 0 || !button.IsDescendantOf(DetailScroll)) return;
            // The keyboard: taken from « Resume » (or from nowhere: the page's first focus not given yet), never from
            // where the person put it since.
            var focused = FocusManager.GetFocusedElement(this);
            if (!taken)
            {
                if (focused is not null && !ReferenceEquals(focused, DetailPlay) && !ReferenceEquals(focused, button) && DetailOverlay.IsKeyboardFocusWithin) { Stop(); return; }
                quiet(true); button.Focus(); FocusManager.SetFocusedElement(this, button); quiet(false); taken = true; _detailFocusTaken = version;
            }
            else if (!ReferenceEquals(focused, button)) { Stop(); return; }
            var place = button.TransformToAncestor(DetailScroll).TransformBounds(new Rect(button.RenderSize));
            if (place.Top < 0 || place.Bottom > DetailScroll.ViewportHeight) button.BringIntoView();
        }
        void Stop() => DetailScroll.LayoutUpdated -= Hold;
        DetailScroll.LayoutUpdated += Hold;
        // The page may already be laid out: looked at once now too.
        _ = Dispatcher.BeginInvoke(() => Hold(null, EventArgs.Empty), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>What a screen reader says of a tile: its number, name, length, watched or up next, its copy on this PC, found by a search.</summary>
    private void NameTile(Button button, MediaItem episode, bool isNext, bool wanted)
    {
        var keptText = CopyState(episode.Id) is { } copy ? ", " + copy.ToLowerInvariant() : "";
        AutomationProperties.SetName(button, L($"Épisode {episode.IndexNumber?.ToString() ?? ""} : {episode.Name}, {episode.DurationLabel}{(episode.UserData.Played ? ", vu" : isNext ? ", à suivre" : "")}{keptText}",
            $"Episode {episode.IndexNumber?.ToString() ?? ""}: {episode.Name}, {episode.DurationLabel}{(episode.UserData.Played ? ", watched" : isNext ? ", up next" : "")}{keptText}") + (wanted ? EpisodeTiles.FoundSaid : ""));
    }

    /// <summary>A white tag on a tile's picture: « UP NEXT », or « YOUR SEARCH » after a magnifier (its left inset 1 px less, so the glass does not float).</summary>
    private static Border TileTagView(TileTag tag, bool after)
    {
        var words = new TextBlock { Text = EpisodeTiles.Text(tag), FontSize = 11, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("OnAccent"), VerticalAlignment = VerticalAlignment.Center };
        // The words go in once: a TextBlock already a Border's child cannot join the line (WPF throws, the whole grid is lost).
        UIElement content = words;
        if (tag == TileTag.Found)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(new Icon { Kind = "search-tag", Width = 11, Height = 11, Foreground = Palette.Get("OnAccent"), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
            line.Children.Add(words); content = line;
        }
        return new Border { CornerRadius = Palette.Small, Background = Palette.Get("Text"), Padding = new Thickness(tag == TileTag.Found ? 8 : 9, 3, 9, 3), Margin = new Thickness(after ? 6 : 0, 0, 0, 0), Child = content };
    }

    /// <summary>A tile under the pointer or the keyboard: its picture zooms gently, the poster's ring lights, its play button shows (always on the one to watch).</summary>
    /// <returns>Set while the page itself puts the keyboard on the tile (the episode found by a search): it stays unlit.</returns>
    private Action<bool> Hover(Button button, Grid picture, ScaleTransform zoom, Border play, bool always)
    {
        var quiet = false;
        var ring = new Border { BorderBrush = HoverRing, BorderThickness = new Thickness(2), CornerRadius = Palette.Control, IsHitTestVisible = false, Opacity = 0 };
        picture.Children.Add(ring);
        var lifted = false;
        void Lift(bool up)
        {
            if (up == lifted) return;
            lifted = up;
            if (!always) play.Visibility = up ? Visibility.Visible : Visibility.Hidden;
            var scale = up && !Motion.Reduced ? MediaCard.HoverZoom : 1; var opacity = up ? 1d : 0d;
            if (Motion.Reduced)
            {
                zoom.BeginAnimation(ScaleTransform.ScaleXProperty, null); zoom.BeginAnimation(ScaleTransform.ScaleYProperty, null); zoom.ScaleX = zoom.ScaleY = scale;
                ring.BeginAnimation(OpacityProperty, null); ring.Opacity = opacity;
                return;
            }
            var time = TimeSpan.FromMilliseconds(160);
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(scale, time) { EasingFunction = Motion.Soft });
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(scale, time) { EasingFunction = Motion.Soft });
            ring.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, time) { EasingFunction = Motion.Soft });
        }
        // The pointer's own doing, as on the posters: tiles going by under a still pointer while the page scrolls stay quiet.
        button.MouseEnter += (_, _) => { if (!PageScrolling) Lift(true); };
        button.MouseMove += (_, _) => { if (!lifted && !PageScrolling) Lift(true); };
        button.MouseLeave += (_, _) => { if (!button.IsKeyboardFocused) Lift(false); };
        // The keyboard lights it only when its ring is in use, as the posters (MediaCard, PersonCard): never the page's own doing.
        button.GotKeyboardFocus += (_, _) => { if (!quiet && Accessible.ByKeys && Accessible.GetFocusRingShown(button)) Lift(true); };
        button.LostKeyboardFocus += (_, _) => { if (!button.IsMouseOver) Lift(false); };
        return on => quiet = on;
    }

    // An episode the library lacks: no picture to play, its name and its day (the next to come out, or one of an opened run).
    private StackPanel HollowTile(MediaItem episode, DateOnly today)
    {
        var tile = SlidingText.Zone(new StackPanel { Background = Brushes.Transparent });
        var picture = new Border { CornerRadius = Palette.Control, Background = Palette.Get("Bg"), BorderBrush = Palette.Get("Raised2"), BorderThickness = new Thickness(1), Child = new Icon { Kind = "calendar", Width = 26, Height = 26, Foreground = Palette.Get("Faint") } };
        tile.Children.Add(picture);
        var (_, when) = EpisodeShelf.Entry(episode, today);
        var title = new TextBlock { FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Palette.Get("TextTertiary"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 11, 0, 0) };
        if (EpisodeTiles.Number(episode) is { Length: > 0 } number) title.Inlines.Add(new Run(number + "  ") { FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("Muted") });
        title.Inlines.Add(new Run(EpisodeShelf.Name(episode)));
        tile.Children.Add(SlidingText.Wrap(title));
        tile.Children.Add(new TextBlock { Text = when, FontSize = 12, Foreground = Palette.Get("Muted"), Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        AutomationProperties.SetName(tile, $"{EpisodeShelf.Code([episode])} {EpisodeShelf.Name(episode)}, {when}");
        return Tile(tile, picture);
    }

    // « É5 · Pas dans ta bibliothèque · Sorti le 8 nov. » or « É8–12 · À venir », the size of a picture; it opens its episodes.
    private Button GapTile(ShelfLine line, DateOnly today)
    {
        var key = line.First.Id; var open = _shelfOpen.Contains(key);
        var button = new Button { Style = (Style)FindResource("Quiet"), Template = TileTemplate, Background = Brushes.Transparent, Padding = new Thickness(0), BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top };
        var picture = new Border { CornerRadius = Palette.Control, Background = Brushes.Transparent, BorderBrush = Palette.Get("Raised2"), BorderThickness = new Thickness(1) };
        var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 20, 0) };
        var (first, second) = EpisodeTiles.GapLines(line, today);
        copy.Children.Add(new TextBlock { Text = EpisodeShelf.Heading(line.Episodes), FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Palette.Get("TextTertiary"), TextTrimming = TextTrimming.CharacterEllipsis });
        copy.Children.Add(new TextBlock { Text = first, FontSize = 12, Foreground = Palette.Get("Muted"), Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        copy.Children.Add(new TextBlock { Text = second, FontSize = 12, Foreground = Palette.Get("Muted"), TextTrimming = TextTrimming.CharacterEllipsis });
        var show = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        show.Children.Add(new TextBlock { Text = EpisodeShelf.Show(line.Episodes.Count, open), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("TextSecondary") });
        show.Children.Add(new Icon { Kind = open ? "up" : "down", Width = 12, Height = 12, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Palette.Get("TextSecondary") });
        // A single episode: its name is on the tile already, nothing to open.
        if (EpisodeShelf.Opens(line.Episodes)) copy.Children.Add(show);
        var inside = new Grid(); inside.Children.Add(copy);
        // « Télécharger É6–9 » (MainWindow.MissingDownloads.cs): under the lines, the bar of what comes along the foot.
        if (MissingTilePart(line) is var (part, bar)) { show.Margin = new Thickness(0, 8, 0, 0); if (copy.Children.Contains(show)) copy.Children.Insert(copy.Children.IndexOf(show), part); else copy.Children.Add(part); inside.Children.Add(bar); }
        picture.Child = inside; button.Content = picture;
        var text = line.Kind == ShelfKind.Later ? EpisodeShelf.LaterText(line.Episodes, today) : EpisodeShelf.MissingText(line.Episodes, today);
        // A single episode: its name is said too, as it shows on the tile.
        if (!EpisodeShelf.Opens(line.Episodes) && line.First.Name.Length > 0) text += " · " + line.First.Name;
        AutomationProperties.SetName(button, text);
        if (EpisodeShelf.Opens(line.Episodes)) { AutomationProperties.SetHelpText(button, EpisodeShelf.Show(line.Episodes.Count, open)); button.Click += (_, _) => Toggle(key); }
        return Tile(button, picture);
    }

    /// <summary>
    /// The seasons as pills, each by its whole name; a click shows that one (the hidden list stays the source). One line that
    /// stops short of the season's list and counter and fades, scrolling (<see cref="SeasonStrip"/>, maquette A « Le fondu »,
    /// ogsas 2026-11-19: the names, as on the iPhone, past ten seasons too, instead of « Les numéros »). The row
    /// (<see cref="SeasonRow"/>) draws the white pill under the one shown and sends it as a jelly to the next. A ▶ before the
    /// name of the season to go on with (<see cref="UpdateSeasonPills"/>), which took a line of its own over the episodes.
    /// </summary>
    private void FillSeasonPills(IReadOnlyList<EpisodePage> pages, bool extras = false)
    {
        SeasonPills.Children.Clear(); _missingViews.RemoveAll(x => x.Pill); _comingPills.Clear();
        SeasonStrip.Visibility = pages.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SeasonStrip.Reset();
        SeasonPills.Compact = false;
        foreach (var page in pages)
        {
            var (name, note) = EpisodeTiles.Pill(page);
            var coming = MissingPillNote(page);
            // No background of its own: the row's white pill is the body of the one shown.
            var pill = new Button { Style = (Style)FindResource("Quiet"), Padding = new Thickness(16, 8, 16, 8), Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Tag = page };
            Motion.SetRadius(pill, new CornerRadius(18));
            var label = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            // In the pill's own ink, which the row tints as its white pill comes and goes: an icon does not inherit it.
            var next = new Icon { Kind = "play", Width = 11, Height = 11, Margin = new Thickness(-3, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            next.SetBinding(Views.Icon.ForegroundProperty, new System.Windows.Data.Binding(nameof(Foreground)) { Source = pill });
            label.Children.Add(next);
            label.Children.Add(new TextBlock { Text = name, FontSize = 13, FontWeight = FontWeights.SemiBold });
            if (note is not null) label.Children.Add(new TextBlock { Text = note, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = 0.62 });
            if (coming is not null) label.Children.Add(coming);
            label.Children.Add(ComingPillNote(page, pill, !pages.Any(x => x.Season == page.Season && x.Skip > page.Skip)));
            pill.Content = label;
            pill.Click += (_, _) => SeasonSelector.SelectedItem = SeasonSelector.Items.OfType<ComboBoxItem>().FirstOrDefault(x => ReferenceEquals(x.Tag, page)) ?? SeasonSelector.SelectedItem;
            SeasonPills.Children.Add(pill);
        }
        // « Extras » after the last season (SeriesExtras), also after a single one.
        if (extras && pages.Count > 0) AddExtrasPill();
    }
    private void UpdateSeasonPills(object? shown)
    {
        var index = -1;
        var goesOn = EpisodePages.Holding(SeasonPages(), _episodes, _detailNext ?? EpisodePages.Start(_episodes));
        foreach (var pill in SeasonPills.Children.OfType<Button>())
        {
            var on = ReferenceEquals(pill.Tag, shown);
            if (on) index = SeasonPills.Children.IndexOf(pill);
            AutomationProperties.SetItemStatus(pill, on ? L("affichée", "shown") : "");
            if (pill is { Tag: EpisodePage season, Content: StackPanel { Children: [Icon play, ..] } })
            {
                var next = ReferenceEquals(season, goesOn);
                play.Visibility = next ? Visibility.Visible : Visibility.Collapsed; AutomationProperties.SetName(pill, EpisodeTiles.PillSaid(season.Label, next));
            }
            if (pill.Tag is not EpisodePage page || pill.Content is not SeasonRow.Face) continue;
            // A cut pill: its number quieter for a season watched to its end or one the library lacks, and its bubble.
            SeasonRow.SetQuiet(pill, page.Absent || EpisodeTiles.Watched(page, _episodes));
            var (name, note) = EpisodeTiles.Tip(page, _episodes);
            var tip = new StackPanel { Orientation = Orientation.Horizontal };
            tip.Children.Add(new TextBlock { Text = name });
            if (note.Length > 0) tip.Children.Add(new TextBlock { Text = note, Margin = new Thickness(8, 0, 0, 0), Foreground = Palette.Get("Muted") });
            pill.ToolTip = on ? null : tip;
            AutomationProperties.SetHelpText(pill, note);
        }
        // The row's white pill goes there as a jelly (at once the first time, and without motion), the line brought to it.
        // One stop of Tab for the whole line, at the season shown (~20 stops on Monogatari: recette W-e, 2026-12-19); the arrows go along it.
        foreach (var pill in SeasonPills.Children.OfType<Button>()) KeyboardNavigation.SetIsTabStop(pill, index < 0 || SeasonPills.Children.IndexOf(pill) == index);
        SeasonPills.Show(index, animate: true);
        SeasonStrip.Reveal(index);
        // The ▶ gone to another season: two pills have another width.
        EpisodesHead.InvalidateMeasure();
    }
}
