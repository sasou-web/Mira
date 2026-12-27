using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// The Downloads page (« En images », maquette B chosen by ogsas, 2026-12-24, over the « Régie » of 2026-11-14): at rest the
/// queue in columns only when it has a line (picture, name and quality, bar, share, size, speed, time left, peers), then the
/// series followed as wide pictures (<see cref="FollowCard"/>), then one row of the latest titles placed. During a search the
/// results take the whole page, or its left when something was coming as it started: the queue tight on the right, the series
/// and the titles folded under it, thinner in a small window.
/// Pictures only from Jellyfin: a series followed, a title placed, the series a page asked for; anything else a plain tile.
/// </summary>
public partial class MainWindow
{
    /// <summary>Below this width of the page, the queue's columns fewer, the queue beside a search thinner, the head's buttons as icons.</summary>
    private const double ServerWideFrom = 1150;
    /// <summary>Below this width of the page, the queue beside a search thinner still.</summary>
    private const double ServerThinFrom = 900;
    /// <summary>The width of the queue beside a search: 428, 296 or 264.</summary>
    private double _serverSide = 428;
    /// <summary>The queue beside the results: decided as a search starts, then only by the person (<see cref="ServerSearchQueue_Click"/>).</summary>
    private bool _serverSideShown = true;
    private bool _serverNarrow, _serverSearchShown, _serverPlacedAll, _serverFollowsOpen, _serverPlacedOpen;
    /// <summary>What the page last showed, drawn again when a picture arrives or the width changes.</summary>
    private RelayStatus? _serverStatus;
    /// <summary>The titles of Jellyfin whose poster the page shows, by id (null: Jellyfin has none, or no such title).</summary>
    private readonly Dictionary<string, MediaItem?> _serverPosters = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Titles asked of Jellyfin that it no longer has (removed from the library): left out of « Sorted into your library ».</summary>
    private readonly HashSet<string> _serverGone = new(StringComparer.OrdinalIgnoreCase);
    private bool _serverPostersAsking;
    /// <summary>Jellyfin did not answer the last request for posters: asked again from then on, not before.</summary>
    private DateTime _serverPostersAgain;
    /// <summary>What is left on the disks of this PC's libraries, read at most once a minute.</summary>
    private (DateTime At, long? Bytes) _mediaFree = (DateTime.MinValue, null);

    // ---- Rest and search ----------------------------------------------------------------------------

    /// <summary>A search shown (its results, the queue beside them when something is coming), or the page at rest.</summary>
    /// <param name="launch">A search starts: the page's layout is decided again, then stays (the first « Download » would else move the buttons under the pointer).</param>
    private void ShowServerSearch(bool on, bool launch = false)
    {
        if (on && (launch || !_serverSearchShown)) { _serverSideShown = _serverStatus is { } known && RemoteBoard.Queue(known).Count > 0; LayServerSide(); }
        if (_serverSearchShown == on && (on ? ServerSearchView.Visibility : ServerRestScroll.Visibility) == Visibility.Visible) return;
        _serverSearchShown = on;
        ServerRestScroll.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        ServerSearchView.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (_serverStatus is { } status) RenderServerStatus(status, DateTimeOffset.UtcNow);
    }

    /// <summary>The results' column and the queue's: 428, 296 or 264 wide, or none.</summary>
    private void LayServerSide()
    {
        ServerQueueScroll.Visibility = _serverSideShown ? Visibility.Visible : Visibility.Collapsed;
        ServerSearchView.ColumnDefinitions[1].Width = new GridLength(!_serverSideShown ? 0 : _serverSide switch { 264 => 22, 296 => 28, _ => 36 });
        ServerSearchView.ColumnDefinitions[2].Width = new GridLength(_serverSideShown ? _serverSide : 0);
        ShowServerSearchQueue();
    }
    /// <summary>Over the results when they have the whole page: what is coming since, in a few words.</summary>
    private void ShowServerSearchQueue()
    {
        var summary = _serverSideShown ? "" : ServerQueueSummary.Text;
        ServerSearchQueueText.Text = summary; ServerSearchQueue.Visibility = summary.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(ServerSearchQueue, L($"Voir la file : {summary}", $"Show the queue: {summary}"));
    }
    private void ServerSearchQueue_Click(object sender, RoutedEventArgs e)
    {
        var keys = ServerSearchQueue.IsKeyboardFocused;
        _serverSideShown = true; LayServerSide(); UpdateLayout();
        if (keys) ServerQueueScroll.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    /// <summary>Back to the page at rest: the search is let go (one still running comes to nothing).</summary>
    private void LeaveServerSearch()
    {
        if (!_serverSearchShown) return;
        _serverSearchWaiting = null;
        if (_serverSearching) { ++_serverSearchVersion; _serverSearching = false; ServerSearchButton.Content = L("Chercher", "Search"); ServerSearchButton.IsEnabled = true; }
        ServerResults.Children.Clear(); ServerResults.Opacity = 1; ServerSearchStatus.Text = "";
        ShowServerSearch(false);
    }

    /// <summary>
    /// The series followed and the titles placed sized for the page (<see cref="RemoteBoard.FollowRow"/>); a search keeps the
    /// large window's two columns with a thinner queue (maquette C, 2026-11-14): 296 px, 264 below <see cref="ServerThinFrom"/>.
    /// </summary>
    private void ServerDownloads_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var width = e.NewSize.Width;
        var narrow = width < ServerWideFrom;
        var side = narrow ? width < ServerThinFrom ? 264 : 296 : 428;
        if (narrow == _serverNarrow && side == _serverSide && e.PreviousSize.Width > 0)
        {
            if (_serverSearchShown || _serverStatus is not { } same) return;
            var card = RemoteBoard.FollowRow(width).Width;
            foreach (var follow in ServerFollows.Children.OfType<FollowCard>()) follow.Resize(card);
            RenderServerPlaced(same);
            return;
        }
        _serverNarrow = narrow; _serverSide = side;
        LayServerSide();
        // The summary beside the title; under it in the thinner column, or as soon as both do not hold on one line.
        ServerSideHead.Orientation = narrow ? Orientation.Vertical : Orientation.Horizontal;
        foreach (var (fold, line) in new[] { (ServerFollowsFold, ServerFollowsFoldLine), (ServerPlacedFold, ServerPlacedFoldLine) })
        {
            fold.Height = narrow ? 44 : 52; fold.Padding = new Thickness(narrow ? 14 : 18, 0, narrow ? 12 : 16, 0); fold.Margin = new Thickness(0, narrow ? 8 : 10, 0, 0);
            line.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        }
        NameServerPlacedFold(); ServerFollowsFoldCount.Margin = ServerPlacedFoldCount.Margin = new Thickness(10, 0, narrow ? 0 : 12, 0);
        // The queue's columns change: its rows are made again.
        foreach (var key in _serverRows.Keys.Where(x => x.StartsWith("w:", StringComparison.Ordinal)).ToList()) _serverRows.Remove(key);
        if (_serverStatus is { } status) RenderServerStatus(status, DateTimeOffset.UtcNow);
    }

    /// <summary>The « + » beside the search field: a magnet link, a .torrent, qBittorrent when it is offered.</summary>
    private void ServerAdd_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = ServerAddButton, Placement = PlacementMode.Custom };
        // Under the « + », its right edge on the button's: the page ends there.
        menu.CustomPopupPlacementCallback = (size, target, _) => [new CustomPopupPlacement(new Point(target.Width - size.Width, target.Height + 6), PopupPrimaryAxis.Vertical)];
        menu.Items.Add(MenuAction(L("Coller un lien magnet", "Paste a magnet link"), "link", () => { ServerMagnet_Click(ServerAddButton, e); return Task.CompletedTask; }));
        menu.Items.Add(MenuAction(L("Ajouter un .torrent", "Add a .torrent"), "folder", () => { ServerTorrent_Click(ServerAddButton, e); return Task.CompletedTask; }));
        if (QBittorrentInstallButton.Visibility == Visibility.Visible)
            menu.Items.Add(MenuAction(L("Installer qBittorrent", "Install qBittorrent"), "download", () => { QBittorrentInstall_Click(ServerAddButton, e); return Task.CompletedTask; }));
        menu.IsOpen = true;
    }

    /// <summary>Where the keyboard goes back once the magnet link's row or window closes.</summary>
    private Button MagnetReturn() => ServerAddButton;

    // ---- The page's head ---------------------------------------------------------------------------------

    /// <summary>The words of the head's buttons, given back once the page is wide again (their tooltips too).</summary>
    private readonly Dictionary<Button, object?> _headTips = [];
    private bool? _headIcons;

    /// <summary>
    /// Below <see cref="ServerWideFrom"/> the head holds on one line, so that nothing jumps when a search starts: the line
    /// under the title only when it says something other than its usual words (a problem, TorLink's state), the four
    /// buttons as icons with their names in a tooltip.
    /// </summary>
    private void TorLinkHead_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var icons = e.NewSize.Width < ServerWideFrom;
        ShowTorLinkSubtitle();
        if (_headIcons == icons) return;
        _headIcons = icons;
        foreach (var button in new[] { TorLinkViewButton, DownloadersButton, TorLinkFolderButton, TorLinkSettingsButton })
        {
            if (button.Content is not StackPanel { Children.Count: 2 } content || content.Children[0] is not Icon icon || content.Children[1] is not TextBlock words) continue;
            if (!_headTips.ContainsKey(button)) _headTips[button] = button.ReadLocalValue(ToolTipProperty) is var tip && tip != DependencyProperty.UnsetValue ? tip : null;
            words.Visibility = icons ? Visibility.Collapsed : Visibility.Visible;
            icon.Margin = new Thickness(0, 0, icons ? 0 : 8, 0);
            button.Padding = icons ? new Thickness(9) : new Thickness(18, 11, 18, 11);
            if (icons) button.SetBinding(ToolTipProperty, new System.Windows.Data.Binding(nameof(TextBlock.Text)) { Source = words });
            else if (_headTips[button] is { } tip) button.ToolTip = tip; else button.ClearValue(ToolTipProperty);
            button.Margin = new Thickness(0, 0, button == TorLinkSettingsButton ? 0 : icons ? 2 : 6, 0);
        }
    }

    /// <summary>
    /// The line under the title: on the Downloads page, only a problem's sentence (its head says the rest). On TorLink's own
    /// page, hidden when it only says its usual words and the head is on one line or the line would take two, squeezed
    /// between the title and the buttons.
    /// </summary>
    private void ShowTorLinkSubtitle()
    {
        var text = TorLinkSubtitle.Text;
        var usual = text.Length == 0 || text == TorLinkPageLine;
        TorLinkSubtitle.Visibility = text.Length == 0 || usual && (_headIcons == true || !SubtitleFits(text)) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Whether the line under the title holds on one line beside the head's buttons.</summary>
    private bool SubtitleFits(string text)
    {
        if (TorLinkHead.ActualWidth <= 0 || TorLinkHead.Children[0] is not FrameworkElement tools) return true;
        // The buttons as they are now (their words just hidden or shown, the PC's name too), not as last laid out.
        tools.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var room = Math.Min(TorLinkSubtitle.MaxWidth, TorLinkHead.ActualWidth - tools.DesiredSize.Width - 16);
        var words = new FormattedText(text, Lang.Culture, FlowDirection.LeftToRight, new Typeface(TorLinkSubtitle.FontFamily, TorLinkSubtitle.FontStyle, TorLinkSubtitle.FontWeight, TorLinkSubtitle.FontStretch),
            TorLinkSubtitle.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(TorLinkSubtitle).PixelsPerDip);
        return words.WidthIncludingTrailingWhitespace <= room;
    }

    private void ServerPlacedAll_Click(object sender, RoutedEventArgs e)
    {
        _serverPlacedAll = !_serverPlacedAll;
        if (_serverStatus is { } status) RenderServerPlaced(status);
    }
    private void ServerFollowsFold_Click(object sender, RoutedEventArgs e)
    {
        _serverFollowsOpen = !_serverFollowsOpen;
        if (_serverStatus is { } status) RenderServerStatus(status, DateTimeOffset.UtcNow);
    }
    private void ServerPlacedFold_Click(object sender, RoutedEventArgs e)
    {
        _serverPlacedOpen = !_serverPlacedOpen;
        if (_serverStatus is { } status) RenderServerStatus(status, DateTimeOffset.UtcNow);
    }

    // ---- The whole page from what the PC says ------------------------------------------------------------

    private void RenderServerStatus(RelayStatus status, DateTimeOffset now)
    {
        _serverFilled = true; _serverAgent = status.Agent; _serverStatus = status;
        DescribeServerAgent(now);
        // What it says comes in together once the PC answered; nothing under the search field before.
        if (ServerRest.Visibility != Visibility.Visible) Motion.Reveal(ServerRest, Motion.Normal, 0);
        var queue = RemoteBoard.Queue(status);
        var follows = RemoteBoard.Follows(status, now);
        var placed = PlacedOf(status);
        ServerQueueSummary.Text = RemoteBoard.Summary(queue);
        // Beside a search, the speed is on each row: with it, the count of what waits was cut.
        // On two lines, it breaks after a « · »: « 1 failed » whole, never the dot first.
        ServerSideSummary.Text = RemoteBoard.Summary(queue, rate: false).Replace(' ', '\u00a0').Replace("·\u00a0", "· ");
        ShowServerSearchQueue();
        // The rows of the page shown are kept up to date; those of the other are made when it shows.
        if (_serverSearchShown)
        {
            UpdateServerRows(ServerQueueCompact, [.. queue.Select(x => CompactLine(x, now))]);
            ServerQueueCompactEmpty.Visibility = queue.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ServerFollowsFold.Visibility = follows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ServerFollowsFoldCount.Text = follows.Count.ToString(Lang.Culture); ServerFollowsFoldLine.Text = _serverFollowsOpen ? "" : RemoteBoard.Coming(status.Follows, now);
            ServerFollowsChevron.Kind = _serverFollowsOpen ? "down" : "next";
            ServerFollowsCompactCard.Visibility = _serverFollowsOpen && follows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateServerRows(ServerFollowsCompact, _serverFollowsOpen ? [.. follows.Select(FollowLine)] : []);
            ServerPlacedFold.Visibility = placed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ServerPlacedFoldCount.Text = placed.Count.ToString(Lang.Culture); ServerPlacedFoldLine.Text = _serverPlacedOpen ? "" : RemoteBoard.Latest(placed);
            ServerPlacedChevron.Kind = _serverPlacedOpen ? "down" : "next";
            ServerPlacedCompact.Visibility = _serverPlacedOpen && placed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_serverPlacedOpen) FillPosters(ServerPlacedCompact, placed, placed.Count, 89);
        }
        else
        {
            UpdateServerRows(ServerQueue, [.. queue.Select(x => WideLine(x, now))]);
            ServerQueueSection.Visibility = queue.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            RenderFollowCards(status, now);
            RenderServerPlaced(status);
            ServerResultsEmpty.Visibility = queue.Count > 0 || ServerFollowsSection.Visibility == Visibility.Visible || ServerPlacedSection.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        }
        // Rows no longer shown are let go (those of the page hidden too: made again when it shows).
        foreach (var key in _serverRows.Keys.Except(_serverShownKeys).ToList()) _serverRows.Remove(key);
        _serverShownKeys.Clear();
        _serverQueued = queue.Count + follows.Count;
        _ = FetchServerPostersAsync(queue.Select(x => x.PosterId).Concat(follows.Select(x => x.Follow.SeriesId)).Concat(placed.Select(x => x.ItemId)));
        ResumeServerSearch(now);
    }

    /// <summary>The titles placed: the relay's, or on the PC of Jellyfin this PC's own placement journal.</summary>
    private List<RelayPlaced> PlacedOf(RelayStatus status) => RemoteBoard.Present(_serverLocal ? _torlink is { } torlink ? TorLinkRemote.Placed(torlink.Importer.Entries) : [] : status.Placed, _serverGone);

    private void RenderServerPlaced(RelayStatus status)
    {
        var placed = PlacedOf(status);
        ServerPlacedSection.Visibility = placed.Count > 0 || (_serverLocal && ServerPlacedList.Children.Count > 0) ? Visibility.Visible : Visibility.Collapsed;
        // One row, twice as many as the series followed above; « View all » the rest (on the PC of Jellyfin, TorLink's page's list, with its actions).
        var (fit, width) = RemoteBoard.PosterRow(ServerDownloadsPanel.ActualWidth);
        var more = RemoteBoard.Shelf(placed).Count > fit || _serverLocal;
        ServerPlacedAll.Visibility = more ? Visibility.Visible : Visibility.Collapsed;
        ServerPlacedAll.Content = _serverPlacedAll ? L("Moins", "Show less") : L("Tout voir", "View all");
        AutomationProperties.SetName(ServerPlacedAll, _serverPlacedAll ? L("Montrer moins de titres rangés", "Show fewer titles sorted") : L("Voir tous les titres rangés", "View all the titles sorted"));
        var list = _serverLocal && _serverPlacedAll;
        ServerPlaced.Visibility = list ? Visibility.Collapsed : Visibility.Visible;
        ServerPlacedList.Visibility = list ? Visibility.Visible : Visibility.Collapsed;
        if (!list) FillPosters(ServerPlaced, placed, _serverPlacedAll ? placed.Count : fit, width);
    }

    /// <summary>On the PC of Jellyfin, « Tout voir » shows TorLink's page's own list: its folder, a retry, another library.</summary>
    private void RenderLocalPlaced(TorLinkPlacement torlink)
    {
        ServerPlacedList.Children.Clear();
        foreach (var entry in torlink.Importer.Entries.Take(40)) ServerPlacedList.Children.Add(ImportRow(entry));
        foreach (var earlier in torlink.Earlier) ServerPlacedList.Children.Add(EarlierRow(earlier));
        if (_serverStatus is { } status) RenderServerStatus(status, DateTimeOffset.UtcNow);
    }

    // ---- Rows kept between reads ---------------------------------------------------------------------------

    /// <summary>A row of the page: its texts changed in place every 3 s (a button under the mouse stays put); made again when its shape changes.</summary>
    private sealed record ServerRow(string Shape, FrameworkElement View, TextBlock[] Texts, ScaleTransform? Bar, FrameworkElement? Rule);
    private sealed record ServerRowData(string Key, string Shape, string Name, string[] Texts, int? Progress, Func<ServerRow> Make);

    /// <summary>The keys of the rows drawn by this pass of <see cref="RenderServerStatus"/>; the others are let go after it.</summary>
    private readonly HashSet<string> _serverShownKeys = [];

    private void UpdateServerRows(Panel panel, List<ServerRowData> rows)
    {
        var next = new List<ServerRow>();
        foreach (var data in rows)
        {
            _serverShownKeys.Add(data.Key);
            if (!_serverRows.TryGetValue(data.Key, out var row) || row.Shape != data.Shape)
                _serverRows[data.Key] = row = data.Make() with { Shape = data.Shape };
            for (var i = 0; i < Math.Min(row.Texts.Length, data.Texts.Length); i++)
            {
                if (row.Texts[i].Text != data.Texts[i]) { row.Texts[i].Text = data.Texts[i]; if (row.Texts[i].Tag is "keep") row.Texts[i].ToolTip = data.Texts[i].Length > 0 ? data.Texts[i] : null; }
                // An empty cell takes no room (a time left unknown, a tight row's second line).
                row.Texts[i].Visibility = data.Texts[i].Length > 0 || row.Texts[i].Tag is "keep" ? Visibility.Visible : Visibility.Collapsed;
            }
            if (row.Bar is not null && data.Progress is { } progress) row.Bar.ScaleX = Math.Clamp(progress, 0, 100) / 100.0;
            AutomationProperties.SetName(row.View, string.Join(", ", new[] { data.Name }.Concat(data.Texts).Where(x => x.Length > 0)));
            next.Add(row);
        }
        // A hairline between rows, never above the first.
        for (var i = 0; i < next.Count; i++) if (next[i].Rule is { } rule) rule.Visibility = i == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (next.Count == panel.Children.Count && next.Select((x, i) => ReferenceEquals(x.View, panel.Children[i])).All(x => x)) return;
        panel.Children.Clear();
        foreach (var row in next) { if (row.View.Parent is Panel other) other.Children.Remove(row.View); panel.Children.Add(row.View); }
    }

    /// <summary>A row's frame: its content over a hairline at its top, shown from the second row on.</summary>
    private static (Grid Frame, Border Rule) RowFrame(FrameworkElement content, double height, Thickness padding)
    {
        // The row is where the pointer slides a name cut short.
        var frame = SlidingText.Zone(new Grid { Background = Brushes.Transparent });
        var rule = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, Background = Palette.Get("Raised"), Margin = new Thickness(12, 0, 12, 0), IsHitTestVisible = false };
        var body = new Border { Padding = padding, Child = content };
        if (height > 0) body.MinHeight = height;
        frame.Children.Add(body); frame.Children.Add(rule);
        return (frame, rule);
    }

    // ---- The queue -----------------------------------------------------------------------------------------

    private static TextBlock Cell(string text, double size = 13, string color = "TextBody", bool right = false, FontWeight? weight = null) => new()
    {
        Text = text, FontSize = size, Foreground = Palette.Get(color), FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = right ? TextAlignment.Right : TextAlignment.Left, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(18, 0, 0, 0),
        Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed
    };

    /// <summary>« Suzume (2022) », « Blue Eye Samurai · S01E04 ».</summary>
    private static FrameworkElement LineName(BoardLine line, double size)
    {
        TextBlock Text() => new() { FontSize = size, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var name = Text();
        name.Inlines.Add(new Run(line.Title));
        if (line.Year is { } year) name.Inlines.Add(new Run($" ({year})") { Foreground = Palette.Get("Muted"), FontWeight = FontWeights.SemiBold });
        // Cut short, it slides to show its end under the pointer; its episode stays, a queue of one series said the same on every row.
        var sliding = SlidingText.Wrap(name);
        if (line.Episode.Length == 0) { sliding.ToolTip = line.Full ?? line.Title; return sliding; }
        var episode = Text(); var said = new Run(line.Episode);
        episode.Inlines.Add(new Run(" · ") { Foreground = Palette.Get("Faint") }); episode.Inlines.Add(said);
        return new NameRow(sliding, episode, said, line.EpisodeShort) { ToolTip = line.Full ?? line.Title };
    }

    /// <summary>A picture Jellyfin has (a poster), else a plain tile with the kind's icon.</summary>
    private FrameworkElement Thumb(string? id, bool episodic, double width, double height, double radius = 6)
    {
        var tile = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(radius), Background = Palette.Get("Raised"), ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };
        if (id is not null && _serverPosters.GetValueOrDefault(id) is { } item && _images is { } images)
        {
            var image = new Image { Stretch = Stretch.UniformToFill };
            tile.Child = image;
            tile.Clip = new RectangleGeometry(new Rect(0, 0, width, height), radius, radius);
            _ = SetAsync();
            async Task SetAsync() { if (await images.GetAsync(item, false, images.Pixels(width)) is { } bitmap) image.Source = bitmap; }
        }
        else
        {
            tile.BorderBrush = Palette.Get("Raised2"); tile.BorderThickness = new Thickness(1); tile.Background = Palette.Get("Surface");
            tile.Child = new Icon { Kind = episodic ? "tv" : "film", Width = Math.Min(18, width / 2), Height = Math.Min(18, width / 2), Foreground = Palette.Get("Faint"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }
        return tile;
    }
    private string PosterShape(string? id) => id is not null && _serverPosters.GetValueOrDefault(id) is not null ? "img" : "tile";

    private Button IconAction(string icon, string name, Func<Task> action) => IconAction(icon, name, _ => action());
    private Button IconAction(string icon, string name, Func<Button, Task> action)
    {
        var button = new Button { Style = (Style)FindResource("IconButton"), Width = 34, Height = 34, ToolTip = name, Foreground = Palette.Get("TextSecondary"), Content = new Icon { Kind = icon, Width = 16, Height = 16 } };
        Motion.SetRadius(button, Palette.Control);
        AutomationProperties.SetName(button, name);
        button.Click += async (_, _) => await action(button);
        return button;
    }

    /// <summary>« Play » on a download still coming: a grey button (white is kept for what the page is for), « Play… » for a pack (which episode first); its triangle alone in the thin queue beside a search.</summary>
    private Button PlayAction(RelayDownload download, DownloadPlay play, string name, bool thin)
    {
        if (thin) return IconAction("play", L($"Lire « {name} » pendant le téléchargement", $"Play “{name}” while it downloads"), button => PlayDownloadAsync(download, button));
        var label = new StackPanel { Orientation = Orientation.Horizontal };
        label.Children.Add(new Icon { Kind = "play", Width = 12, Height = 12, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        label.Children.Add(new TextBlock { Text = play.Pack ? DownloadPlays.Play + "…" : DownloadPlays.Play, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Style = (Style)FindResource("Quiet"), Background = Palette.Get("Raised2"), Height = 34, MinWidth = 0, Padding = new Thickness(11, 0, 14, 0), Margin = new Thickness(0, 0, 4, 0), Content = label, VerticalAlignment = VerticalAlignment.Center };
        Motion.SetRadius(button, Palette.Control);
        AutomationProperties.SetName(button, L($"Lire « {name} » pendant le téléchargement", $"Play “{name}” while it downloads"));
        button.Click += async (_, _) => await PlayDownloadAsync(download, button);
        return button;
    }

    /// <summary>What a line can do from here: pause or resume, cancel (asked once more), remove a refused one.</summary>
    private List<Button> LineActions(BoardLine line, RelayStatus? status, bool thin = false)
    {
        var name = line.Episode.Length > 0 ? $"{line.Title} · {line.Episode}" : line.Title;
        var buttons = new List<Button>();
        if (line.Download is { } download)
        {
            var pending = status?.Controls.Any(x => x.Target == download.Id) == true;
            if (pending || !RemoteLines.Controllable(download)) return buttons;
            // Played while it comes (maquette D): one press, as its card in the library.
            if (CanPlayDownloads && DownloadPlays.Playable(download) && DownloadPlays.Of(download) is { } play) buttons.Add(PlayAction(download, play, name, thin));
            if (download.Status != "failed")
                // Not the same triangle as « Play » beside it: it is the download that goes on.
                buttons.Add(RemoteLines.Paused(download) ? IconAction("download", L($"Reprendre « {name} »", $"Resume “{name}”"), () => ControlServerAsync(download, "resume"))
                    : IconAction("pause", L($"Mettre en pause « {name} »", $"Pause “{name}”"), () => ControlServerAsync(download, "pause")));
            buttons.Add(IconAction("close", L($"Annuler « {name} »", $"Cancel “{name}”"), () => ConfirmServerCancelAsync(download, name)));
        }
        else if (line.Request is { State: not "claimed" } request)
        {
            var label = request.State == "waiting" ? L("Annuler", "Cancel") : L("Retirer", "Remove");
            buttons.Add(IconAction("close", L($"{label} « {name} »", $"{label} “{name}”"), () => CancelServerRequestAsync(request)));
        }
        else if (line.Pick is { State: "waiting" or "failed" } pick)
        {
            var label = pick.State == "waiting" ? L("Annuler", "Cancel") : L("Retirer", "Remove");
            buttons.Add(IconAction("close", L($"{label} « {name} »", $"{label} “{name}”"), () => CancelPickAsync(pick)));
        }
        return buttons;
    }

    /// <summary>« Annuler » deletes what TorLink already has: asked once more.</summary>
    private async Task ConfirmServerCancelAsync(RelayDownload download, string name)
    {
        if (await ConfirmAsync(L($"Annuler « {name} » ?", $"Cancel “{name}”?"),
            _serverLocal ? L("TorLink l’arrête et supprime ce qu’il en a déjà reçu.", "TorLink stops it and deletes what it has already received.") : L("TorLink l’arrête et supprime ce qu’il en a déjà reçu sur le PC serveur.", "TorLink stops it and deletes what it has already received on the server PC."),
            L("Annuler le téléchargement", "Cancel the download"), L("Garder", "Keep")))
            await ControlServerAsync(download, "delete");
    }

    /// <summary>What makes a line another one, buttons included: whole, its pieces are being checked (<see cref="RemoteLines.Checking"/>).</summary>
    private static string LineShape(BoardLine line, RelayStatus? status) => string.Join("|", line.Download is { } d ? $"d{d.Status}{d.Progress >= 100}{status?.Controls.Any(x => x.Target == d.Id)}" : line.Request is { } r ? $"r{r.State}" : $"p{line.Pick?.State}");

    /// <summary>The wide row at rest: picture, name and quality, then the bar and the columns (or what it waits for), then its buttons.</summary>
    private ServerRowData WideLine(BoardLine line, DateTimeOffset now)
    {
        var status = _serverStatus;
        var download = line.Download;
        var waiting = RemoteBoard.Waiting(line, now) ?? (download is not null && status?.Controls.FirstOrDefault(x => x.Target == download.Id) is { } pending ? RemoteLines.ActionLine(pending.Action) : null);
        var columns = download is not null && waiting is null ? RemoteBoard.Columns(download) : (Amount: "", Rate: "", Left: "", Peers: "");
        string[] texts = waiting is not null ? [waiting] : [RemoteBoard.Percent(download!), columns.Amount, columns.Rate, columns.Left, columns.Peers];
        var shape = $"{LineShape(line, status)}|{waiting is null}|{PosterShape(line.PosterId)}|{_serverNarrow}|{CanPlayDownloads}";
        return new("w:" + line.Key, shape, line.Episode.Length > 0 ? $"{line.Title} · {line.Episode}" : line.Title, texts, download is null ? null : RemoteLines.Share(download), () => MakeWideLine(line, waiting is not null, status));
    }

    private ServerRow MakeWideLine(BoardLine line, bool waits, RelayStatus? status)
    {
        var grid = new Grid();
        void Column(GridLength width) => grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        // The name before the bar: with as much room for each, « Play » in the row cut a series' name before its season.
        Column(new GridLength(36)); Column(new GridLength(1.7, GridUnitType.Star)); grid.ColumnDefinitions[1].MaxWidth = 290 + 18;
        var narrow = _serverNarrow;
        // Bar, share, size, speed, time left, peers; when narrow, the time left under the speed, the size and the peers left out.
        foreach (var width in narrow ? new double[] { -1, 70, 0, 140, 0, 0 } : [-1, 70, 164, 140, 116, 86]) Column(width < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(width));
        // Its buttons; « Play » before them when the server PC plays downloads while they come (every row as wide, the columns aligned).
        Column(new GridLength(CanPlayDownloads ? 182 : 90));
        grid.Children.Add(Thumb(line.PosterId, line.Episodic, 36, 54));
        var text = new StackPanel { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(LineName(line, 16));
        text.Children.Add(new TextBlock { Text = line.Quality.Length > 0 ? line.Quality : line.Full ?? "", FontSize = 12, Foreground = Palette.Get("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0), ToolTip = line.Full });
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        TextBlock[] texts; ScaleTransform? bar = null;
        if (waits)
        {
            var failed = line.Download?.Status == "failed" || line.Request?.State == "failed" || line.Pick?.State == "failed";
            var done = line.Download?.Status is "completed" or "seeding";
            var row = new DockPanel { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new Icon { Kind = failed ? "warning" : done ? "check" : "clock", Width = 16, Height = 16, Foreground = Palette.Get(failed ? "Warning" : done ? "Success" : "Faint"), Margin = new Thickness(0, 0, 9, 0) });
            // A failure is a sentence: on two lines where one is too short, or « no space left on the server PC's disk » lost its end.
            var said = new TextBlock { FontSize = 13, Foreground = Palette.Get(failed ? "WarningText" : "TextSecondary"), TextWrapping = TextWrapping.Wrap, MaxHeight = 40, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Tag = "keep" };
            row.Children.Add(said);
            Grid.SetColumn(row, 2); Grid.SetColumnSpan(row, 6); grid.Children.Add(row);
            texts = [said];
        }
        else
        {
            var paused = line.Download is { } download && download.Status != "downloading";
            bar = new ScaleTransform(RemoteLines.Share(line.Download!) / 100.0, 1);
            var track = new Border
            {
                Height = 4, Margin = new Thickness(18, 0, 0, 0), Background = Palette.Get("Line"), CornerRadius = new CornerRadius(2), ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center,
                Child = new Border { Background = Palette.Get(paused ? "Faint" : "Accent"), CornerRadius = new CornerRadius(2), RenderTransformOrigin = new Point(0, 0.5), RenderTransform = bar }
            };
            Grid.SetColumn(track, 2); grid.Children.Add(track);
            var cells = new[] { Cell("", 16, "Text", right: true, FontWeights.Bold), Cell(""), Cell("", right: true), Cell("", right: true), Cell("", right: true) };
            cells[0].Tag = "keep";
            var at = new[] { 3, 4, 5, 6, 7 };
            if (paused) cells[2].Foreground = Palette.Get("Muted");
            if (narrow)
            {
                // The size and the peers have no column (their words are in its name for a reader); the time left is under the
                // speed: a small screen never said it, not even of a check that lasts an hour (Dell, 2026-12-25).
                cells[3].FontSize = 12; cells[3].Foreground = Palette.Get("Muted"); cells[3].Margin = new Thickness(18, 2, 0, 0);
                var going = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { cells[2], cells[3] } };
                Grid.SetColumn(cells[0], at[0]); grid.Children.Add(cells[0]); Grid.SetColumn(going, at[2]); grid.Children.Add(going);
                texts = [cells[0], new TextBlock(), cells[2], cells[3], new TextBlock()];
            }
            else
            {
                for (var i = 0; i < cells.Length; i++) { Grid.SetColumn(cells[i], at[i]); grid.Children.Add(cells[i]); }
                texts = cells;
            }
        }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        foreach (var button in LineActions(line, status)) actions.Children.Add(button);
        Grid.SetColumn(actions, 8); grid.Children.Add(actions);
        var (frame, rule) = RowFrame(grid, 70, new Thickness(12, 8, 8, 8));
        return new("", frame, texts, bar, rule);
    }

    /// <summary>The tight row beside a search: picture, name, bar and one line of state.</summary>
    private ServerRowData CompactLine(BoardLine line, DateTimeOffset now)
    {
        var status = _serverStatus;
        var download = line.Download;
        // Beside a search in a small window: the state without the size and the peers.
        var thin = _serverSide < 428;
        var said = RemoteBoard.Waiting(line, now) ?? (download is not null && status?.Controls.FirstOrDefault(x => x.Target == download.Id) is { } pending ? RemoteLines.ActionLine(pending.Action) : null) ?? (thin ? RemoteLines.Brief(download!) : RemoteLines.Download(download!, column: true));
        var bar = download is not null && download.Status is "downloading" or "queued" or "paused" or "stopped" or ArrivingShows.Away;
        var shape = $"{LineShape(line, status)}|{bar}|{PosterShape(line.PosterId)}|{thin}|{CanPlayDownloads}";
        return new("c:" + line.Key, shape, line.Episode.Length > 0 ? $"{line.Title} · {line.Episode}" : line.Title, [said], bar ? RemoteLines.Share(download!) : null, () => MakeCompactLine(line, bar, status, thin));
    }

    private ServerRow MakeCompactLine(BoardLine line, bool withBar, RelayStatus? status, bool thin)
    {
        var grid = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto } } };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(thin ? 30 : 36) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var thumb = thin ? Thumb(line.PosterId, line.Episodic, 30, 45) : Thumb(line.PosterId, line.Episodic, 36, 54);
        Grid.SetRowSpan(thumb, 2); grid.Children.Add(thumb);
        var left = thin ? 11 : 13;
        var text = new StackPanel { Margin = new Thickness(left, 0, thin ? 2 : 6, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(LineName(line, thin ? 13 : 14));
        ScaleTransform? bar = null;
        if (withBar)
        {
            bar = new ScaleTransform(RemoteLines.Share(line.Download!) / 100.0, 1);
            text.Children.Add(new Border
            {
                Height = 4, Margin = new Thickness(0, 8, 0, 6), Background = Palette.Get("Line"), CornerRadius = new CornerRadius(2), ClipToBounds = true,
                Child = new Border { Background = Palette.Get(line.Download!.Status == "downloading" ? "Accent" : "Faint"), CornerRadius = new CornerRadius(2), RenderTransformOrigin = new Point(0, 0.5), RenderTransform = bar }
            });
        }
        var failed = line.Download?.Status == "failed" || line.Request?.State == "failed" || line.Pick?.State == "failed";
        var said = new TextBlock { FontSize = 12, Foreground = Palette.Get(failed ? "WarningText" : "Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Tag = "keep" };
        // Under a bar, its state runs under the buttons too: beside them, « 62 % · 11,4 Mo/s · reste 5 min » was cut at 264 px.
        // Without one (waiting, done, failed), it is a sentence: three lines at most.
        if (withBar) { said.Margin = new Thickness(left, 0, 6, 0); Grid.SetRow(said, 1); Grid.SetColumn(said, 1); Grid.SetColumnSpan(said, 2); grid.Children.Add(said); }
        else { said.Margin = new Thickness(0, 3, 0, 0); said.TextWrapping = TextWrapping.Wrap; said.MaxHeight = 54; text.Children.Add(said); }
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var button in LineActions(line, status, thin)) { if (thin) button.Width = 28; actions.Children.Add(button); }
        Grid.SetColumn(actions, 2); grid.Children.Add(actions);
        if (!withBar) { Grid.SetRowSpan(text, 2); Grid.SetRowSpan(actions, 2); }
        var (frame, rule) = RowFrame(grid, 0, thin ? new Thickness(9, 9, 2, 9) : new Thickness(12, 11, 8, 11));
        return new("", frame, [said], bar, rule);
    }

    // ---- The series followed ---------------------------------------------------------------------------------

    /// <summary>At rest, one wide picture each, in a row that slides when there are more than the page holds.</summary>
    private void RenderFollowCards(RelayStatus status, DateTimeOffset now)
    {
        var follows = status.Follows ?? [];
        ServerFollowsSection.Visibility = follows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ServerFollowsNext.Text = RemoteBoard.NextSearch(follows, _serverReady, now);
        var width = RemoteBoard.FollowRow(ServerDownloadsPanel.ActualWidth).Width;
        // Kept between reads (a button under the pointer stays put), by follow; the order is the relay's.
        var kept = ServerFollows.Children.OfType<FollowCard>().ToDictionary(x => x.Follow.Id);
        List<FollowCard> cards = [.. follows.Select(x => kept.GetValueOrDefault(x.Id) ?? MakeFollowCard(x))];
        if (!cards.SequenceEqual(ServerFollows.Children.OfType<FollowCard>()))
        {
            ServerFollows.Children.Clear();
            foreach (var card in cards) ServerFollows.Children.Add(card);
        }
        for (var i = 0; i < cards.Count; i++)
        {
            cards[i].Margin = new Thickness(0, 0, i == cards.Count - 1 ? 0 : RemoteBoard.FollowGap, 0);
            cards[i].Resize(width);
            cards[i].Show(follows[i], RemoteBoard.Tile(status, follows[i], now), _serverPosters.GetValueOrDefault(follows[i].SeriesId), _images);
        }
    }

    private FollowCard MakeFollowCard(RelayFollow follow)
    {
        var card = new FollowCard(follow);
        card.Card.Click += async (_, _) => { if (!_demo) await OpenTorLinkItemAsync(card.Follow.SeriesId); };
        card.More.Click += (_, _) => { var menu = FollowMenu(card.Follow, card.Card); card.MenuOpen = true; menu.Closed += (_, _) => card.MenuOpen = false; OpenUnder(menu, card.More); };
        // Right-click, the menu key and Shift+F10: the same menu, made for the series as it is then.
        card.ContextMenu = new ContextMenu();
        card.ContextMenuOpening += (_, _) => { card.ContextMenu = FollowMenu(card.Follow, card.Card); card.MenuOpen = true; card.ContextMenu.Closed += (_, _) => card.MenuOpen = false; };
        return card;
    }

    /// <summary>The tight row of a series followed, folded under the queue beside a search.</summary>
    private ServerRowData FollowLine(BoardFollow row)
    {
        var follow = row.Follow;
        string[] texts = [row.Line, string.Join(" · ", new[] { row.NextEpisode, row.Airs, L($"prochaine recherche {row.NextSearch}", $"next search {row.NextSearch}") }.Where(x => x.Length > 0))];
        var shape = $"{follow.Query}|{row.Live}|{row.Warning}|{PosterShape(follow.SeriesId)}";
        return new("c:f:" + follow.Id, shape, follow.Name, texts, null, () => MakeFollowLine(row));
    }

    private ServerRow MakeFollowLine(BoardFollow row)
    {
        var follow = row.Follow;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(45) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
        var thumb = Thumb(follow.SeriesId, true, 32, 48); thumb.HorizontalAlignment = HorizontalAlignment.Left;
        grid.Children.Add(thumb);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var name = new TextBlock { FontSize = 14, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
        name.Inlines.Add(new Run(follow.Name));
        if (follow.Query is { Length: > 0 } query) name.Inlines.Add(new Run(L($"   cherchée sous « {query} »", $"   searched as “{query}”")) { FontSize = 12, FontWeight = FontWeights.Normal, Foreground = Palette.Get("Faint") });
        text.Children.Add(SlidingText.Wrap(name));
        var line = new TextBlock { FontSize = 12, Foreground = Palette.Get(row.Warning ? "WarningText" : row.Live ? "TextBody" : "Muted"), FontWeight = row.Live ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0), Tag = "keep" };
        var next = new TextBlock { FontSize = 12, Foreground = Palette.Get("Faint"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0), Tag = "keep" };
        text.Children.Add(line); text.Children.Add(next);
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(IconAction("refresh", L($"Chercher maintenant les nouveaux épisodes de « {follow.Name} »", $"Search now for new episodes of “{follow.Name}”"), () => CheckFollowNowAsync(follow)));
        var more = IconAction("more", L($"Plus d’actions pour « {follow.Name} »", $"More for “{follow.Name}”"), () => Task.CompletedTask);
        more.Click += (_, _) => OpenUnder(FollowMenu(follow, more), more);
        actions.Children.Add(more);
        Grid.SetColumn(actions, 2); grid.Children.Add(actions);
        var (frame, rule) = RowFrame(grid, 0, new Thickness(12, 10, 8, 10));
        return new("", frame, [line, next], null, rule);
    }

    /// <summary>
    /// Under its ⋯, its right edge on the button's: at a row's right end, a menu opening rightwards left the window (Dell,
    /// 2026-11-14). Above it when there is no room below.
    /// </summary>
    private static void OpenUnder(ContextMenu menu, Button anchor)
    {
        menu.PlacementTarget = anchor; menu.Placement = PlacementMode.Custom;
        menu.CustomPopupPlacementCallback = (size, target, _) =>
            [new(new Point(target.Width - size.Width, target.Height + 4), PopupPrimaryAxis.Horizontal), new(new Point(target.Width - size.Width, -size.Height - 4), PopupPrimaryAxis.Horizontal)];
        menu.IsOpen = true;
    }

    /// <summary>What a series followed can do: search now, the name searched (a small window under <paramref name="anchor"/>), its page, stop following.</summary>
    private ContextMenu FollowMenu(RelayFollow follow, FrameworkElement anchor)
    {
        var menu = new ContextMenu();
        menu.Items.Add(MenuAction(L("Chercher maintenant", "Search now"), "refresh", () => CheckFollowNowAsync(follow)));
        menu.Items.Add(MenuAction(L("Nom cherché…", "Search name…"), "pencil", () => { EditFollowQuery(anchor, follow); return Task.CompletedTask; }));
        if (!_demo) menu.Items.Add(MenuAction(L("Ouvrir la série", "Open the series"), "tv", () => OpenTorLinkItemAsync(follow.SeriesId)));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuAction(L("Ne plus suivre…", "Stop following…"), "close", async () =>
        {
            if (await ConfirmAsync(L($"Ne plus suivre « {follow.Name} » ?", $"Stop following “{follow.Name}”?"),
                StopFollowingLine,
                L("Ne plus suivre", "Stop following"), L("Continuer à suivre", "Keep following")))
                await UnfollowAsync(follow);
        }));
        return menu;
    }

    /// <summary>The name TorLink searches, changed in a small window under the series: empty for the series' own. Enter keeps it, Escape leaves it.</summary>
    private Popup EditFollowQuery(FrameworkElement anchor, RelayFollow follow)
    {
        var content = new StackPanel();
        var box = new TextBox { Text = follow.Query ?? follow.Name, Margin = new Thickness(0, 12, 0, 0), MaxLength = RemoteDownloads.MaxQuery };
        AutomationProperties.SetName(box, L("Nom cherché", "Search name"));
        content.Children.Add(new TextBlock { Text = L("Nom cherché", "Search name"), FontSize = 16, FontWeight = FontWeights.SemiBold });
        content.Children.Add(new TextBlock { Text = L("Le nom sous lequel ses épisodes sortent, par exemple son nom japonais. Vide : son nom dans Jellyfin.", "The name its episodes come out under, its Japanese name for example. Empty: its name in Jellyfin."), FontSize = 12, LineHeight = 17, Foreground = Palette.Get("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        content.Children.Add(box);
        var buttons = new WrapPanel { Margin = new Thickness(-6, 10, 0, 0) };
        content.Children.Add(buttons);
        var popup = OpenAnimePopup(anchor, 340, content);
        void Close() { popup.IsOpen = false; if (anchor.IsVisible) anchor.Focus(); }
        Task Save() { var name = SeriesFollowing.ChosenQuery(box.Text, follow.Name); Close(); return RenameFollowAsync(follow, name); }
        box.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await Save(); } };
        buttons.Children.Add(Named(RowButton(L("Enregistrer", "Save"), "check", Save), L("Enregistrer le nom cherché", "Save the search name")));
        buttons.Children.Add(Named(RowButton(L("Annuler", "Cancel"), "close", () => { Close(); return Task.CompletedTask; }), L("Garder le nom cherché", "Keep the search name")));
        _ = Dispatcher.BeginInvoke(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
        return popup;
    }

    // ---- The titles placed ------------------------------------------------------------------------------

    /// <summary>The latest titles placed as posters: a click opens the title Jellyfin has; the one Jellyfin is still adding faded.</summary>
    private void FillPosters(WrapPanel panel, IReadOnlyList<RelayPlaced> titles, int count, double width)
    {
        // The episodes of one series in one poster.
        var placed = RemoteBoard.Shelf(titles);
        // Drawn again only when something changed: every 3 s would flicker the pictures and lose the mouse.
        var (height, radius) = (Math.Round(width * 1.48), width > 100 ? 12 : 9);
        var drawn = width + "\n" + string.Join("\n", placed.Take(count).Select(x => $"{x.Id}|{x.Title}|{x.Status}|{x.ItemId}|{x.Ok}|{PosterShape(x.ItemId)}"));
        if (panel.Tag is string before && before == drawn && panel.Children.Count > 0) return;
        panel.Tag = drawn;
        panel.Children.Clear();
        foreach (var title in placed.Take(count))
        {
            var (name, sub) = title.Title.Split(" · ", 2) is [var first, var rest] ? (first, rest) : (title.Title, "");
            var status = RemoteLines.Placed(title.Status);
            var adding = title.ItemId is null && title.Ok;
            if (!title.Ok || adding) sub = Sentence(status);
            var content = new StackPanel { Width = width };
            var poster = Thumb(title.ItemId, sub.Length > 0 && title.Ok && !adding, width, height, radius);
            if (adding || !title.Ok) poster.Opacity = 0.45;
            content.Children.Add(poster);
            content.Children.Add(new TextBlock { Text = name, FontSize = width > 110 ? 14 : 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxHeight = 38, LineHeight = width > 110 ? 19 : 17, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 9, 0, 0) });
            if (sub.Length > 0) content.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = Palette.Get(title.Ok ? "Muted" : "WarningText"), TextWrapping = TextWrapping.Wrap, LineHeight = 16, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, MaxHeight = 32, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) });
            var button = new Button { Style = (Style)FindResource("Quiet"), Padding = new Thickness(0), BorderThickness = new Thickness(0), Margin = new Thickness(0, 0, RemoteBoard.PosterGap, 16), Content = content, VerticalAlignment = VerticalAlignment.Top, Focusable = title.ItemId is not null && !_demo, IsHitTestVisible = title.ItemId is not null && !_demo };
            Motion.SetRadius(button, new CornerRadius(radius));
            AutomationProperties.SetName(button, string.Join(", ", new[] { title.Title, status }.Where(x => x.Length > 0)));
            if (title.ItemId is { } id) button.Click += async (_, _) => await OpenTorLinkItemAsync(id);
            panel.Children.Add(button);
        }
    }

    // ---- Pictures from Jellyfin ------------------------------------------------------------------------

    /// <summary>The titles of Jellyfin the page shows a poster of, asked once each (in one request), then the page drawn again.</summary>
    private async Task FetchServerPostersAsync(IEnumerable<string?> ids)
    {
        if (_serverPostersAsking || DateTime.UtcNow < _serverPostersAgain || _demo || _client is not { } client) return;
        var asked = ids.OfType<string>().Where(RemoteDownloads.IsItemId).Distinct(StringComparer.OrdinalIgnoreCase).Where(x => !_serverPosters.ContainsKey(x)).Take(100).ToList();
        if (asked.Count == 0) return;
        _serverPostersAsking = true;
        try
        {
            var found = await client.PostersAsync(asked, _connectionLifetime.Token);
            if (!ReferenceEquals(client, _client)) return;
            foreach (var id in asked)
            {
                _serverPosters[id] = found.FirstOrDefault(x => string.Equals(x.Id.Replace("-", ""), id.Replace("-", ""), StringComparison.OrdinalIgnoreCase));
                if (_serverPosters[id] is null) _serverGone.Add(id);
            }
        }
        catch (Exception ex) when (IsExpected(ex)) { _serverPostersAgain = DateTime.UtcNow.AddSeconds(30); }
        finally { _serverPostersAsking = false; }
        if (_serverScreen && _serverStatus is { } status) RenderServerStatus(status, DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// What is left on the disks of this PC's libraries (Réglages → TorLink, else Jellyfin's): each disk once, at most once a
    /// minute; null when none answers. It goes to the relay with the agent's report, nowhere else.
    /// </summary>
    private async Task<long?> MediaFreeAsync()
    {
        if (DateTime.UtcNow - _mediaFree.At < TimeSpan.FromMinutes(1)) return _mediaFree.Bytes;
        _mediaFree = (DateTime.UtcNow, _mediaFree.Bytes);
        if (_torlink is not { } torlink) return null;
        var libraries = torlink.Libraries;
        // The volume of each folder, not its drive letter: a disk mounted in a folder of C: (« C:\Users\Toi\Videos\MEDIAS »)
        // has its own space. Both calls read what the file system keeps in memory: no disk is woken for them.
        var bytes = await Task.Run(() => RemoteBoard.FreeSpace([libraries.Movies, libraries.Series, libraries.Anime], Volumes.Id, Volumes.FreeSpace));
        _mediaFree = (DateTime.UtcNow, bytes);
        return bytes;
    }
}
