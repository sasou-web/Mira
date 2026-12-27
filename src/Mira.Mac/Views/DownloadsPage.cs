using System.Net;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// Téléchargements, for the administrators of Jellyfin. TorLink runs on the PC of Jellyfin only (Mira for Windows), where
/// its downloads land next to the library; this page sends it searches and downloads through the relay of the extension
/// (<c>Mira/torlink</c>), as Mira web's « Télécharger sur le PC serveur » and Mira for Windows away from that PC do: the
/// best release of each title or episode first (<see cref="ReleaseRanking"/>), what the PC has under way with its
/// progress and time left (<see cref="RemoteLines"/>), read every 3 s while the page shows, and only then.
/// « Chercher une meilleure version » of a film or an episode opens it for that title: its search made, its results
/// only those better than its file (<see cref="TitleUpgrade"/>), each one asked as its replacement.
/// Laid out as on Windows (« En images », maquette B, 2026-12-24): at rest the queue when it has a line, the series followed
/// as wide pictures (<see cref="FollowCard"/>), one row of the latest titles placed; a search takes the page, the queue
/// beside its results only when something was coming as it started.
/// </summary>
public sealed partial class DownloadsPage : Page
{
    public override string Rail => "downloads";
    public override void ShowAgain() { Glide.ToTop(_restScroll); Glide.ToTop(_resultsScroll); Glide.ToTop(_queueScroll); }
    private static readonly TimeSpan SearchWait = TimeSpan.FromSeconds(90);
    /// <summary>Below this width of the page, the queue's columns fewer and the queue beside a search thinner.</summary>
    private const double WideFrom = 1150;
    /// <summary>Below this width of the page, the queue beside a search thinner still.</summary>
    private const double ThinFrom = 900;
    /// <summary>The width of the queue beside a search: 428, 296 or 264 (maquette C of the small window, 2026-11-14).</summary>
    private double _side = 428;
    /// <summary>The queue beside the results: decided as a search starts, then only by the person (<see cref="ShowQueueBeside"/>).</summary>
    private bool _sideShown = true;
    // The Windows app's states and secondary ink (Themes/Cinema.xaml).
    private static readonly IBrush Success = Ui.Success, Warning = Ui.Warning, WarningText = Ui.WarningText, Danger = Ui.Danger,
        Secondary = Ui.TextSecondary, Line = Ui.Line, Surface = Ui.Field, Accent = Ui.Ink, OnAccent = Ui.OnAccent,
        Body = Ui.TextBody, Rule = Ui.Raised;
    private readonly Session? _session;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    /// <summary>Under the title, a problem's sentence only: the head's right says the rest.</summary>
    private readonly TextBlock _subtitle = new() { FontSize = 14, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), IsVisible = false };
    // One line at the right of « Downloads »: the PC that downloads and where it stands, or what is left on its media disks (sent by its Mira, never elsewhere).
    private readonly Ellipse _placeDot = new() { Width = 8, Height = 8, Fill = Ui.Faint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    private readonly TextBlock _placeName = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 200, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 10, 0) };
    private readonly TextBlock _placeState = new() { FontSize = 13, Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _query = new() { Watermark = L("Un film, une série, un anime…", "A movie, a show, an anime…"), MaxLength = 200 };
    // Shown with something to search only, never greyed without a word (Mira closed there: a press says so). Its width kept while it says « Searching… »: the field beside it never narrows.
    private readonly Button _search = new() { Content = L("Chercher", "Search"), Classes = { "primary" }, Padding = new Thickness(20, 12), MinWidth = 136, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), IsVisible = false };
    /// <summary>A magnet link, behind a « + » at the end of the row.</summary>
    private readonly Button _add;
    private readonly Squircle _magnetPanel;
    private readonly TextBox _magnet = new() { Watermark = "magnet:?xt=urn:btih:…", FontSize = 14, Padding = new Thickness(12, 9) };
    private readonly Button _magnetSend = new() { Content = L("Voir le contenu", "See what’s inside"), Classes = { "primary" }, Padding = new Thickness(18, 9), Margin = new Thickness(10, 0, 0, 0) };
    private readonly TextBlock _magnetError = new() { FontSize = 12, Foreground = WarningText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), IsVisible = false };
    private readonly TextBlock _searchStatus = new() { FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _results = new() { Margin = new Thickness(0, 0, 0, 40) };
    private readonly ScrollViewer _resultsScroll;
    /// <summary>Over the results when they have the whole page: what is coming since, in a few words; a press brings the queue beside them.</summary>
    private readonly Button _searchQueue;
    private readonly TextBlock _searchQueueText = new() { FontSize = 13, Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center };
    // —— At rest: the queue in columns, the series followed, the titles placed ——
    private readonly ScrollViewer _restScroll;
    private readonly EmptyState _resultsEmpty = new(centered: false) { VerticalAlignment = VerticalAlignment.Top };
    private string? _resultsOrder;
    private readonly TextBlock _summary = new() { FontSize = 13, Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 0, 2) };
    private readonly StackPanel _queue = new();
    /// <summary>What the PC says, shown together once it answered.</summary>
    private readonly StackPanel _rest = new() { IsVisible = false };
    private readonly StackPanel _queueSection = new() { IsVisible = false, Margin = new Thickness(0, 32, 0, 0) }, _placedSection = new() { IsVisible = false, Margin = new Thickness(0, 22, 0, 0) };
    private readonly CardRow _follows;
    private readonly TextBlock _followsNext = new() { FontSize = 13, Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
    private readonly WrapPanel _placed = new() { Margin = new Thickness(0, 13, -16, 0) };
    private readonly Button _placedAll = new() { Classes = { "quiet" }, Padding = new Thickness(9, 5), Margin = new Thickness(0, 0, -9, 0), FontSize = 13, Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center };
    // —— During a search: its results, and the queue tight on the right with the series and the titles folded under it ——
    private readonly Grid _searchView = new() { ColumnDefinitions = new ColumnDefinitions("*,36,428"), RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(0, 22, 0, 0), IsVisible = false };
    private readonly DockPanel _resultsColumn = new();
    private readonly ScrollViewer _queueScroll;
    private readonly WrapPanel _sideHead = new();
    private readonly TextBlock _sideSummary = new() { FontSize = 13, Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 1, 0, 2), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _sideTitle = Title18(L("Sur le PC serveur", "On the server PC"));
    private readonly StackPanel _queueCompact = new(), _followsCompact = new();
    private readonly TextBlock _queueCompactEmpty = new() { Text = L("Rien en cours.", "Nothing in progress."), FontSize = 13, Foreground = Ui.Muted, Margin = new Thickness(13, 12) };
    private readonly Button _followsFold, _placedFold;
    private readonly TextBlock _followsFoldCount = FoldCount(), _followsFoldLine = FoldLine(), _placedFoldCount = FoldCount(), _placedFoldLine = FoldLine();
    private readonly Icon _followsChevron = Chevron(), _placedChevron = Chevron();
    private readonly Border _followsCompactCard;
    private readonly WrapPanel _placedCompact = new() { Margin = new Thickness(0, 12, -16, 0), IsVisible = false };
    private readonly Grid _searchRow = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
    private readonly Grid _problem = new() { Background = Ui.Black, IsVisible = false };
    private readonly Icon _problemIcon = new("server", 40) { Foreground = Ui.Faint, Margin = new Thickness(0, 0, 0, 16) };
    private readonly TextBlock _problemTitle = new() { FontSize = 18, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _problemHint = new() { FontSize = 14, Foreground = Ui.Muted, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
    /// <summary>Jellyfin answered once: the page shows the PC, and a hiccup afterwards keeps it on screen.</summary>
    private bool _filled, _ready, _loading, _again, _searching;
    private bool _narrow, _searchShown, _placedAllShown, _followsOpen, _placedOpen;
    private int _searchVersion;
    /// <summary>A search asked while the PC could not run it (not read yet, Mira closed there): run once it can.</summary>
    private string? _searchWaiting;
    private RelayAgent? _agent;
    /// <summary>What the page last showed, drawn again when a picture arrives or the width changes.</summary>
    private RelayStatus? _status;
    /// <summary>The titles of Jellyfin whose poster the page shows, by id (null: Jellyfin has none, or no such title).</summary>
    private readonly Dictionary<string, MediaItem?> _posters = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Titles asked of Jellyfin that it no longer has (removed from the library): left out of « Sorted into your library ».</summary>
    private readonly HashSet<string> _gone = new(StringComparer.OrdinalIgnoreCase);
    private bool _postersAsking;
    /// <summary>Jellyfin did not answer the last request for posters: asked again from then on, not before.</summary>
    private DateTime _postersAgain;
    /// <summary>Results sent from this page (search id / result id): « Envoyé » on their button.</summary>
    private readonly HashSet<string> _sent = [];
    /// <summary>Rows of the page by key, their texts changed in place every 3 s: a button under the pointer stays where it is.</summary>
    private readonly Dictionary<string, QueueRow> _rows = [];
    private readonly HashSet<string> _shownKeys = [];
    private sealed record QueueRow(string Shape, Control View, TextBlock[] Texts, Border? Bar, Control? Rule);
    private sealed record RowData(string Key, string Shape, string Name, string[] Texts, int? Progress, Func<QueueRow> Make);

    /// <summary>What the PC has under way and sent from here, as shown, and the titles it placed (the self-check).</summary>
    public int QueueCount => (_searchShown ? _queueCompact : _queue).Children.Count + (_status is { } shown ? RemoteBoard.Present(shown.Placed, _gone).Count : 0);
    public int ResultGroups => _results.Children.Count;
    /// <summary>For the self-check: the queue beside the results, how wide, the results' width and height, « Search » and « + » shown, what is said over the results of what is coming.</summary>
    public (bool Beside, double Side, double Across, double Results, bool Search, bool Add, string Queue) SearchLayout => (_searchView.IsVisible && _queueScroll is { IsVisible: true, Bounds.Width: > 0 }, _queueScroll.Bounds.Width, _resultsScroll.Bounds.Width, _resultsScroll.Bounds.Height, _search.IsVisible, _add.IsVisible, _searchQueue.IsVisible ? _searchQueueText.Text ?? "" : "");
    /// <summary>For the self-check: the words of the queue cut short on the screen, its summary and what each line says of its state.</summary>
    internal List<string> QueueCutForCheck => [.. (_queueScroll.IsEffectivelyVisible ? [_sideSummary] : new[] { _summary }).Concat(_rows.Values.SelectMany(x => x.Texts))
        .Where(x => x.IsEffectivelyVisible && x.TextLayout.TextLines.Any(line => line.HasCollapsed)).Select(x => x.Text ?? "")];
    /// <summary>For the self-check: the lines of the queue that name an episode or a season, and those where it is cut on the screen.</summary>
    internal (int Lines, List<string> Cut) QueueEpisodesForCheck
    {
        get
        {
            var rows = new[] { _queue, _queueCompact }.SelectMany(x => x.GetVisualDescendants().OfType<NameRow>()).Where(x => x.IsEffectivelyVisible).ToList();
            return (rows.Count, [.. rows.Where(x => x.Part.TextLayout.TextLines.Any(line => line.HasCollapsed)).Select(x => $"{x.Part.Text} ({x.Part.Bounds.Width:0} px)")]);
        }
    }
    public bool Ready => _ready;
    /// <summary>The page at rest shows its series followed and its titles placed (the self-check).</summary>
    public bool AtRest => !_searchShown && _rest.IsVisible && _follows.IsVisible && _placedSection.IsVisible;
    /// <summary>For the self-check: the queue shown at rest, the series followed, the posters and how many rows they take, the head's words, the next search, a problem's line.</summary>
    internal (bool Queue, List<FollowCard> Follows, int Posters, int PosterRows, string Head, string Next, bool Line) RestLayout => (_queueSection.IsVisible, [.. _follows.Cards.Children.OfType<FollowCard>()],
        _placed.Children.Count, _placed.Children.Select(x => Math.Round(x.Bounds.Y)).Distinct().Count(), $"{_placeName.Text} {_placeState.Text}".Trim(), _followsNext.Text ?? "", _subtitle.IsVisible);
    /// <summary>For the self-check: the words of each line of the queue at rest and how far its bar goes (0 to 1).</summary>
    internal List<(string Words, double Bar)> QueueLinesForCheck => [.. _queue.Children.Select(view => _rows.Values.FirstOrDefault(x => ReferenceEquals(x.View, view))).OfType<QueueRow>()
        .Select(x => (string.Join(" | ", x.Texts.Select(t => t.Text ?? "")), (x.Bar?.RenderTransform as ScaleTransform)?.ScaleX ?? -1))];
    /// <summary>For the self-check: only the words of the queue that are on the screen, line by line.</summary>
    internal List<string> QueueSeenForCheck => [.. _queue.Children.Select(view => string.Join(" | ", view.GetVisualDescendants().OfType<TextBlock>().Where(x => x.IsEffectivelyVisible && x.Text?.Length > 0).Select(x => x.Text)))];
    /// <summary>The press on what is coming, over the results; the « Search name… » window of a series (the self-check).</summary>
    public void QueueBesideForCheck() => ShowQueueBeside();
    /// <summary>For the self-check: a title longer than any and <paramref name="count"/> on the closed line of what was sorted; whether the count is whole, left of the chevron, how wide the line is, and whether its own title is whole beside a count of three digits.</summary>
    internal (bool Whole, double Wide, string Title, bool Named) PlacedFoldForCheck(string count)
    {
        var name = PlacedFoldName; var (title, kept) = (name.Text, _placedFoldCount.Text);
        _placedFoldCount.Text = "115"; UpdateLayout(); var named = !name.TextLayout.TextLines.Any(x => x.HasCollapsed);
        name.Text = "Rangés dans ta bibliothèque, sur le PC serveur"; _placedFoldCount.Text = count; UpdateLayout();
        var number = new TextBlock { Text = count, FontSize = 14, FontWeight = FontWeight.SemiBold }; number.Measure(Size.Infinity);
        var end = _placedFoldCount.TranslatePoint(new Point(_placedFoldCount.Bounds.Width, 0), _placedFold)?.X ?? double.MaxValue; var chevron = _placedChevron.TranslatePoint(default, _placedFold)?.X ?? 0;
        var whole = _placedFold.IsVisible && _placedFoldCount.Bounds.Width > number.DesiredSize.Width - .6 && end <= chevron; var wide = _placedFold.Bounds.Width;
        name.Text = title; _placedFoldCount.Text = kept; UpdateLayout();
        return (whole, wide, title ?? "", named);
    }
    public void ClearForCheck() => _query.Text = "";
    internal void SearchNameForCheck(FollowCard card) => EditQuery(card.Card, card.Follow);
    /// <summary>What the page at rest says of the order of its results, and whether it is on screen (the self-check).</summary>
    public (string? Order, bool Shown) ResultsHint => (_resultsOrder, _resultsEmpty.IsVisible);
    /// <summary>Types a search and runs it, as the field and Entrée do (the self-check).</summary>
    public Task SearchAsync(string text) { _query.Text = text; return SearchAsync(); }
    /// <summary>What the search field holds (the self-check: « Get » on Discover).</summary>
    public string QueryText => _query.Text ?? "";
    /// <summary>« Télécharger » on the best release of the first title found (the self-check).</summary>
    public Task SendBestAsync() => _firstBest is var (search, hit, button) ? SendHitAsync(search, hit, button) : Task.CompletedTask;
    private (string Search, RelayHit Hit, Button Button)? _firstBest;
    /// <summary>« Chercher une meilleure version »: the title asked for, then as Jellyfin has it (its file); whether a better version of it was asked.</summary>
    private readonly MediaItem? _upgradeOf;
    private MediaItem? _upgrade;
    private bool _upgradeStarted, _upgradeSent;
    private readonly Squircle _upgradeBanner;
    private readonly TextBlock _upgradeTitle = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _upgradeLine = new() { FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };

    private static TextBlock FoldCount() => new() { FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.Faint, Margin = new Thickness(10, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    private static TextBlock FoldLine() => new() { FontSize = 13, Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    private static Icon Chevron() => new("next", 14) { Foreground = Ui.Faint, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private static TextBlock Title18(string text) => new() { Text = text, FontSize = 18, FontWeight = FontWeight.SemiBold };
    private static Border Card(Control child, double padding = 5) => new() { Background = Surface, CornerRadius = Ui.RadiusPopover, Padding = new Thickness(padding), Child = child };

    /// <summary>A search made at once (« Get » on Discover: the film's original title and year).</summary>
    private string? _searchFor;
    public DownloadsPage(MainWindow shell, MediaItem? upgrade = null, string? search = null) : base(shell)
    {
        _session = shell.Session;
        _upgradeOf = upgrade; _searchFor = search;
        // —— Header: the page, and where the PC stands ——
        AutomationProperties.SetLiveSetting(_placeState, AutomationLiveSetting.Polite);
        var place = Ui.Row(0, _placeDot, _placeName, _placeState);
        place.VerticalAlignment = VerticalAlignment.Top; place.Margin = new Thickness(24, 17, 0, 0);
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 26) };
        DockPanel.SetDock(place, Dock.Right); header.Children.Add(place);
        header.Children.Add(Ui.Column(0, Ui.Heading(L("Téléchargements", "Downloads"), 32, 1, FontWeight.SemiBold), _subtitle));

        // —— The search, a magnet link ——
        _query.InnerLeftContent = new Icon("search", 18) { Foreground = Ui.Muted, Margin = new Thickness(15, 0, 0, 0), IsHitTestVisible = false };
        var clear = Ui.IconButton("close", L("Effacer · Échap", "Clear · Esc"), () => { _query.Text = ""; _query.Focus(); }, "icon", 14);
        clear.Width = clear.Height = 30; clear.Margin = new Thickness(0, 0, 6, 0); clear.IsVisible = false;
        AutomationProperties.SetName(clear, L("Effacer la recherche", "Clear the search"));
        _query.InnerRightContent = clear;
        _query.TextChanged += (_, _) =>
        {
            _search.IsVisible = clear.IsVisible = !string.IsNullOrEmpty(_query.Text);
            // The search emptied: back to the page at rest (the queue in full, the series and the titles).
            if (string.IsNullOrEmpty(_query.Text)) LeaveSearch();
        };
        _query.Padding = new Thickness(10, 13, 4, 13);
        AutomationProperties.SetName(_query, L("Que veux-tu télécharger ?", "What do you want to download?"));
        _query.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; _ = SearchAsync(); }
            // Échap first clears the search, then (a second press) goes back as usual.
            else if (e.Key == Key.Escape && !string.IsNullOrEmpty(_query.Text)) { e.Handled = true; _query.Text = ""; }
        };
        _search.Click += (_, _) => _ = SearchAsync();
        WatchPastes();
        _searchRow.Children.Add(_query);
        Grid.SetColumn(_search, 1); _searchRow.Children.Add(_search);
        _add = Ui.IconButton("plus", L("Coller un lien magnet", "Paste a magnet link"), () => _ = PasteLinkAsync(), "icon", 19);
        _add.Width = _add.Height = 48; _add.Background = Ui.Raised; _add.CornerRadius = Ui.RadiusCard; _add.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(_add, 2); _searchRow.Children.Add(_add);

        AutomationProperties.SetName(_magnet, L("Lien magnet", "Magnet link"));
        _magnet.TextChanged += (_, _) => _magnetError.IsVisible = false;
        _magnet.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; _ = SendMagnetAsync(); }
            else if (e.Key == Key.Escape) { e.Handled = true; CloseMagnet(); _add.Focus(); }
        };
        _magnetSend.Click += (_, _) => _ = SendMagnetAsync();
        var close = new Button { Content = L("Fermer", "Close"), Classes = { "quiet" }, Padding = new Thickness(14, 9), Margin = new Thickness(6, 0, 0, 0) };
        close.Click += (_, _) => { CloseMagnet(); _add.Focus(); };
        var magnetRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(0, 12, 0, 0) };
        magnetRow.Children.Add(_magnet);
        Grid.SetColumn(_magnetSend, 1); magnetRow.Children.Add(_magnetSend);
        Grid.SetColumn(close, 2); magnetRow.Children.Add(close);
        _magnetPanel = new Squircle
        {
            Background = Surface, CornerRadius = Ui.RadiusControl, Padding = new Thickness(16, 14), Margin = new Thickness(0, 12, 0, 0), IsVisible = false,
            Child = Ui.Column(0,
                new TextBlock { Text = L("Coller un lien magnet", "Paste a magnet link"), FontSize = 14, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = L("Le lien d’un site que tu connais : TorLink le télécharge sur le PC serveur, puis Mira le range dans ta bibliothèque.", "A link from a site you know: TorLink downloads it on the server PC, then Mira adds it to your library."), FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) },
                magnetRow, _magnetError)
        };
        // « Chercher une meilleure version »: the title replaced, what its file is now, what happens to it; closed, the page as it is.
        var endUpgrade = Ui.IconButton("close", L("Ne plus chercher de meilleure version", "Stop looking for a better version"), EndUpgrade, "icon", 14);
        endUpgrade.Width = endUpgrade.Height = 30; endUpgrade.VerticalAlignment = VerticalAlignment.Top;
        var upgradeHead = new DockPanel();
        DockPanel.SetDock(endUpgrade, Dock.Right); upgradeHead.Children.Add(endUpgrade);
        upgradeHead.Children.Add(Ui.Row(10, new Icon("sparkle", 18) { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) }, Ui.Column(0, _upgradeTitle, _upgradeLine)));
        _upgradeBanner = new Squircle { Background = Surface, CornerRadius = Ui.RadiusControl, Padding = new Thickness(16, 14, 10, 14), Margin = new Thickness(0, 0, 0, 14), IsVisible = false, Child = upgradeHead };
        var top = Ui.Column(0, _upgradeBanner, _searchRow, _magnetPanel);

        // —— At rest: the queue when it has a line, then the series followed, then one row of the latest titles placed ——
        var queueHead = new DockPanel();
        DockPanel.SetDock(_summary, Dock.Right); queueHead.Children.Add(_summary); queueHead.Children.Add(Title18(L("Sur le PC serveur", "On the server PC")));
        var queueCard = Card(_queue, 0);
        queueCard.Padding = new Thickness(8, 4); queueCard.Margin = new Thickness(0, 12, 0, 0);
        _queueSection.Children.Add(queueHead); _queueSection.Children.Add(queueCard);
        _follows = new CardRow(Title18(L("Séries suivies", "Followed series")), RemoteBoard.FollowGap, _followsNext) { Spacing = 9, Margin = new Thickness(0, 32, 0, 0), IsVisible = false };

        _placedAll.Click += (_, _) => { _placedAllShown = !_placedAllShown; if (_status is { } status) RenderPlaced(status); };
        var placedHead = new DockPanel { Height = 26 };
        DockPanel.SetDock(_placedAll, Dock.Right); placedHead.Children.Add(_placedAll);
        placedHead.Children.Add(Title18(L("Rangés dans ta bibliothèque", "Sorted into your library")));
        _placedSection.Children.Add(placedHead); _placedSection.Children.Add(_placed);
        DescribeResults();
        _resultsEmpty.Margin = new Thickness(2, 36, 0, 0); _resultsEmpty.MaxWidth = 540; _resultsEmpty.HorizontalAlignment = HorizontalAlignment.Left;
        foreach (var part in new Control[] { _queueSection, _follows, _placedSection, _resultsEmpty }) _rest.Children.Add(part);
        _rest.Margin = new Thickness(0, 0, 0, 40);
        _restScroll = new ScrollViewer { Content = _rest };

        // —— During a search: the results over the whole page, or on the left when something was coming, the queue tight on the right ——
        _searchQueue = new Button { Classes = { "quiet" }, Padding = new Thickness(9, 5), Margin = new Thickness(12, -6, -9, -6), VerticalAlignment = VerticalAlignment.Top, IsVisible = false, Content = Ui.Row(7, _searchQueueText, new Icon("next", 12) { Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center }) };
        _searchQueue.Click += (_, _) => ShowQueueBeside();
        var resultsHead = new DockPanel { Margin = new Thickness(2, 0, 0, 14) };
        DockPanel.SetDock(_searchQueue, Dock.Right); resultsHead.Children.Add(_searchQueue); resultsHead.Children.Add(_searchStatus);
        _resultsScroll = new ScrollViewer { Content = _results };
        DockPanel.SetDock(resultsHead, Dock.Top); _resultsColumn.Children.Add(resultsHead); _resultsColumn.Children.Add(_resultsScroll);
        Grid.SetRowSpan(_resultsColumn, 2); _searchView.Children.Add(_resultsColumn);
        // The summary beside the title; under it in the thinner column, or as soon as both do not hold on one line.
        _sideTitle.Margin = new Thickness(0, 0, 12, 0);
        _sideHead.Children.Add(_sideTitle); _sideHead.Children.Add(_sideSummary);
        var compactCard = Card(new Panel { Children = { _queueCompact, _queueCompactEmpty } });
        compactCard.Margin = new Thickness(0, 10, 0, 0);
        _followsFold = Fold("calendar", L("Séries suivies", "Followed series"), _followsFoldCount, _followsFoldLine, _followsChevron, () => { _followsOpen = !_followsOpen; Redraw(); });
        _followsCompactCard = Card(_followsCompact);
        _followsCompactCard.Margin = new Thickness(0, 6, 0, 0); _followsCompactCard.IsVisible = false;
        _placedFold = Fold("library", L("Rangés dans ta bibliothèque", "Sorted into your library"), _placedFoldCount, _placedFoldLine, _placedChevron, () => { _placedOpen = !_placedOpen; Redraw(); });
        var side = Ui.Column(0, _sideHead, compactCard, _followsFold, _followsCompactCard, _placedFold, _placedCompact);
        side.Margin = new Thickness(0, 0, 0, 40);
        _queueScroll = new ScrollViewer { Content = side };
        Grid.SetColumn(_queueScroll, 2); Grid.SetRowSpan(_queueScroll, 2); _searchView.Children.Add(_queueScroll);
        // The lists that pass under the search field fade there rather than end cut short.
        foreach (var scroll in new[] { _restScroll, _resultsScroll, _queueScroll }) ScrollFade.Top(scroll);

        // —— Why the PC cannot be reached, over the whole page ——
        var retry = new Button { Content = L("Réessayer", "Try again"), Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 0), Padding = new Thickness(20, 11) };
        retry.Click += async (_, _) => { _problemHint.Text = L("Lecture du PC serveur…", "Reading the server PC…"); await LoadStatusAsync(); };
        _problemIcon.HorizontalAlignment = HorizontalAlignment.Center;
        _problem.Children.Add(new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 480, Margin = new Thickness(24, 24, 24, 80), Children = { _problemIcon, _problemTitle, _problemHint, retry } });

        var body = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        body.Children.Add(top);
        Grid.SetRow(_restScroll, 1); body.Children.Add(_restScroll);
        Grid.SetRow(_searchView, 1); body.Children.Add(_searchView);
        Grid.SetRowSpan(_problem, 2); body.Children.Add(_problem);
        var page = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(56, 44 + shell.TitleBarInset, 56, 0) };
        page.Children.Add(header);
        Grid.SetRow(body, 1); page.Children.Add(body);
        body.SizeChanged += (_, e) => Fit(e.NewSize.Width);
        Content = page;

        DescribeAgent(DateTimeOffset.UtcNow);
        _timer.Tick += async (_, _) => await TickAsync();
        // Jellyfin is asked only while the page shows: not from the history, behind a title opened by « Voir ».
        Showing += shown =>
        {
            if (!shown) { _timer.Stop(); return; }
            _timer.Start();
            // Not when it comes back from under the player: the keyboard stays where the player left it.
            if (!Shell.Uncovering) Dispatcher.UIThread.Post(() => { if (IsShowing) _query.Focus(); }, DispatcherPriority.Input);
        };
    }

    /// <summary>A folded section beside a search: its icon, its name and count, what is in it in a line, its chevron.</summary>
    private static Button Fold(string icon, string title, TextBlock count, TextBlock line, Icon chevron, Action click)
    {
        var dock = new DockPanel();
        DockPanel.SetDock(chevron, Dock.Right); dock.Children.Add(chevron);
        // The title gives way in a thin queue, never the count (« 15 » read « 1 » on the Dell, 2026-12-24).
        var name = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var start = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), HorizontalAlignment = HorizontalAlignment.Left };
        start.Children.Add(new Icon(icon, 18) { Foreground = Ui.Faint, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(name, 1); start.Children.Add(name); Grid.SetColumn(count, 2); start.Children.Add(count);
        DockPanel.SetDock(start, Dock.Left); dock.Children.Add(start);
        dock.Children.Add(line);
        var button = new Button
        {
            Classes = { "quiet" }, Background = Surface, CornerRadius = Ui.RadiusPopover, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(18, 0, 16, 0), Height = 52, Margin = new Thickness(0, 10, 0, 0), IsVisible = false, Content = dock
        };
        AutomationProperties.SetName(button, title);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>
    /// The series followed and the titles placed sized for the page (<see cref="RemoteBoard.FollowRow"/>); a search with the
    /// queue beside it keeps its two columns with a thinner queue (maquette C, 2026-11-14): 296 px, 264 below <see cref="ThinFrom"/>.
    /// </summary>
    private void Fit(double width)
    {
        var narrow = width < WideFrom; var first = _width == 0; _width = width;
        var side = narrow ? width < ThinFrom ? 264 : 296 : 428;
        if (narrow == _narrow && side == _side && !first)
        {
            if (_searchShown || _status is not { } same) return;
            var card = RemoteBoard.FollowRow(width).Width;
            foreach (var follow in _follows.Cards.Children.OfType<FollowCard>()) follow.Resize(card);
            RenderPlaced(same);
            return;
        }
        _narrow = narrow; _side = side;
        LaySide();
        _sideHead.Orientation = narrow ? Orientation.Vertical : Orientation.Horizontal;
        // Fewer words in the thin column, where « Rangés dans ta bibliothèque » was cut, as on Windows; the line keeps the whole of it for VoiceOver.
        PlacedFoldName.Text = narrow ? L("Dans ta bibliothèque", "In your library") : L("Rangés dans ta bibliothèque", "Sorted into your library");
        foreach (var (fold, line) in new[] { (_followsFold, _followsFoldLine), (_placedFold, _placedFoldLine) })
        {
            fold.Height = narrow ? 44 : 52; fold.Padding = new Thickness(narrow ? 14 : 18, 0, narrow ? 12 : 16, 0); fold.Margin = new Thickness(0, narrow ? 8 : 10, 0, 0);
            line.IsVisible = !narrow;
        }
        // The queue's columns change: its rows are made again.
        foreach (var key in _rows.Keys.Where(x => x.StartsWith("w:", StringComparison.Ordinal)).ToList()) _rows.Remove(key);
        Redraw();
    }
    /// <summary>The title of the closed line of what was sorted.</summary>
    private TextBlock PlacedFoldName => ((Grid)_placedFoldCount.Parent!).Children.OfType<TextBlock>().First();
    /// <summary>The width of the page, 0 before it was laid out.</summary>
    private double _width;

    /// <summary>The results' column and the queue's: 428, 296 or 264 wide, or none.</summary>
    private void LaySide()
    {
        _queueScroll.IsVisible = _sideShown;
        _searchView.ColumnDefinitions = new ColumnDefinitions(_sideShown ? $"*,{(_side switch { 264 => 22, 296 => 28, _ => 36 })},{_side}" : "*,0,0");
        ShowSearchQueue();
    }
    private void ShowSearchQueue()
    {
        var summary = _sideShown ? "" : _summary.Text ?? "";
        _searchQueueText.Text = summary; _searchQueue.IsVisible = summary.Length > 0;
        AutomationProperties.SetName(_searchQueue, L($"Voir la file : {summary}", $"Show the queue: {summary}"));
    }
    private void ShowQueueBeside()
    {
        var keys = _searchQueue.IsKeyboardFocusWithin;
        _sideShown = true; LaySide(); UpdateLayout();
        if (keys) _queueScroll.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.IsEffectivelyVisible && x.Focusable)?.Focus(NavigationMethod.Tab);
    }

    private void Redraw() { if (_status is { } status) Menus.WhenClosed(() => Render(status, DateTimeOffset.UtcNow)); }

    /// <summary>A search shown (its results, the queue beside them when something is coming), or the page at rest.</summary>
    /// <param name="launch">A search starts: the page's layout is decided again, then stays (the first « Download » would else move the buttons under the pointer).</param>
    private void ShowSearch(bool on, bool launch = false)
    {
        if (on && (launch || !_searchShown)) { _sideShown = _status is { } known && RemoteBoard.Queue(known).Count > 0; LaySide(); }
        if (_searchShown == on && (on ? _searchView.IsVisible : _restScroll.IsVisible)) return;
        _searchShown = on;
        _restScroll.IsVisible = !on; _searchView.IsVisible = on;
        Redraw();
    }

    /// <summary>Back to the page at rest: the search is let go (one still running comes to nothing).</summary>
    private void LeaveSearch()
    {
        if (!_searchShown) return;
        _searchWaiting = null;
        if (_searching) { _searchVersion++; _searching = false; _search.Content = L("Chercher", "Search"); _search.IsEnabled = true; }
        _results.Children.Clear(); _results.Opacity = 1; _searchStatus.Text = ""; _firstBest = null;
        ShowSearch(false);
    }

    public override async Task LoadAsync()
    {
        await LoadStatusAsync();
        if (_upgradeOf is { } wanted && !_upgradeStarted) { _upgradeStarted = true; await StartUpgradeAsync(wanted); }
        else if (_searchFor is { } search) { _searchFor = null; await SearchAsync(search); }
    }

    /// <summary>« Chercher une meilleure version »: the title as Jellyfin has it now (its file, its picture), then its search.</summary>
    private async Task StartUpgradeAsync(MediaItem wanted)
    {
        if (_session is not { } session) return;
        MediaItem item;
        try { item = await session.Client.ItemAsync(wanted.Id, session.Lifetime); }
        catch (Exception ex) when (Errors.Expected(ex)) { if (!session.Lifetime.IsCancellationRequested) Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); return; }
        _upgrade = item; _upgradeSent = false;
        _upgradeTitle.Text = L($"Meilleure version de « {TitleUpgrade.Title(item)} »", $"Better version of “{TitleUpgrade.Title(item)}”");
        _upgradeLine.Text = L($"Actuellement : {TitleUpgrade.Line(TitleUpgrade.Current(item))}. Seules les versions meilleures sont montrées. Une fois téléchargée et vérifiée (même durée, lisible par Jellyfin), la nouvelle prend la place de l’ancienne, qui part à la Corbeille du PC serveur.",
            $"Currently: {TitleUpgrade.Line(TitleUpgrade.Current(item))}. Only better versions are shown. Once downloaded and checked (same length, readable by Jellyfin), the new one takes the old one’s place, which goes to the server PC’s Recycle Bin.");
        _upgradeBanner.IsVisible = true;
        AutomationProperties.SetName(_upgradeBanner, _upgradeTitle.Text);
        _query.Text = TitleUpgrade.Query(item);
        await SearchAsync();
    }

    /// <summary>Back to the page as it is: every result, downloaded as a new title.</summary>
    private void EndUpgrade()
    {
        _upgrade = null; _upgradeSent = false; _upgradeBanner.IsVisible = false;
        _query.Text = ""; LeaveSearch(); _query.Focus();
    }
    public override Task RefreshAsync() => LoadStatusAsync();

    private async Task TickAsync()
    {
        // Not under the player, nor while the window is in the Dock or minimized (the timer stops then too: Page.IsShowing).
        if (Shell.Watching || Shell.Away) return;
        DescribeResults();
        await LoadStatusAsync();
    }

    /// <summary>What comes first among the results: read again as the page ticks, the track languages may have changed in Settings meanwhile.</summary>
    private void DescribeResults()
    {
        var best = ReleaseRanking.LanguageOrder(Shell.Settings.PrefersFrench);
        if (best == _resultsOrder) return;
        // Showing the words must not bring them back over a queue that hides them.
        var shown = _resultsOrder is null || _resultsEmpty.IsVisible;
        _resultsOrder = best;
        _resultsEmpty.Show("search", L("Cherche un film, une série ou un anime", "Search for a movie, a show or an anime"),
            L($"TorLink le cherche sur le PC serveur. Mira regroupe les versions par titre et par épisode, et met la meilleure en avant : la qualité de la source d’abord, le 1080p, puis {best}.",
                $"TorLink searches for it on the server PC. Mira groups the versions by title and by episode, and puts the best one first: the quality of the source first, then 1080p, then {best}."),
            note: L("Ne télécharge que ce que tu as le droit d’obtenir.", "Only download what you have the right to get."));
        _resultsEmpty.IsVisible = shown;
    }

    /// <summary>A small quiet button of a row or a tool: its icon, its label, and the name VoiceOver reads.</summary>
    private static Button SmallButton(string label, string icon, Action click, string? name = null)
    {
        var button = new Button
        {
            Classes = { "quiet" }, Padding = new Thickness(10, 6), FontSize = 13,
            Content = Ui.Row(7, new Icon(icon, 15) { VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center })
        };
        button.Click += (_, _) => click();
        AutomationProperties.SetName(button, name ?? label);
        return button;
    }

    // —— What the PC has under way ——

    private async Task LoadStatusAsync()
    {
        if (_session is not { } session) return;
        if (_loading) { _again = true; return; }
        _loading = true; _again = false;
        try
        {
            var status = await session.Client.TorLinkStatusAsync(session.Lifetime);
            _problem.IsVisible = false;
            Render(status, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (Errors.Expected(ex))
        {
            if (session.Lifetime.IsCancellationRequested) return;
            if (ex is RelayRefusedException { StatusCode: HttpStatusCode.Forbidden }) ShowProblem("users", L("Réservé aux administrateurs de Jellyfin", "For Jellyfin administrators only"), ex.Message);
            else if (ex is RelayRefusedException { StatusCode: HttpStatusCode.NotFound }) ShowProblem("refresh", L("L’extension Mira est à mettre à jour", "The Mira extension needs an update"), ex.Message);
            // A page already filled keeps what it shows (a hiccup on Tailscale); an empty one says why.
            else if (_filled) { _subtitle.Text = Errors.Friendly(ex); _subtitle.IsVisible = true; }
            else ShowProblem("server", L("Le PC serveur ne répond pas", "The server PC isn’t answering"), Errors.Friendly(ex));
        }
        finally
        {
            _loading = false;
            if (_again) _ = LoadStatusAsync();
        }
    }

    private void ShowProblem(string icon, string title, string hint)
    {
        _problemIcon.Kind = icon; _problemTitle.Text = title; _problemHint.Text = hint;
        ShowHead(RemoteLines.HeadUnread);
        _problem.IsVisible = true;
    }

    /// <summary>The head's right, the search field's words and a problem's sentence, from where the PC stands.</summary>
    private void DescribeAgent(DateTimeOffset now)
    {
        _ready = _filled && RemoteLines.Agent(_agent, now).Ready;
        ShowHead(RemoteLines.Head(_agent, now, _filled));
    }
    /// <summary>What VoiceOver was last told of the PC.</summary>
    private string? _headSaid;
    private void ShowHead(ServerHead head)
    {
        _placeDot.Fill = head.Tone switch { ServerTone.Ready => Success, ServerTone.Problem => Warning, _ => Ui.Faint };
        _placeName.Text = head.Name; _placeName.IsVisible = head.Name.Length > 0; ToolTip.SetTip(_placeName, head.Name.Length > 0 ? head.Name : null);
        _placeState.Text = head.Text;
        // The outline alone while nothing can be searched, and what to do about it in the field itself.
        _query.Watermark = head.Placeholder; AutomationProperties.SetHelpText(_query, head.Placeholder);
        if (head.Searches) _query.ClearValue(BackgroundProperty); else _query.Background = Brushes.Transparent;
        _subtitle.Text = head.Problem ?? ""; _subtitle.IsVisible = head.Problem is not null;
        // Said when where it stands changes, not at each read of the space left.
        if (_headSaid != head.Said) AutomationProperties.SetName(_placeState, _headSaid = head.Said);
    }

    // —— The whole page from what the PC says ——

    private void Render(RelayStatus status, DateTimeOffset now)
    {
        _filled = true; _agent = status.Agent; _status = status;
        DescribeAgent(now);
        // What it says comes in together once the PC answered; nothing under the search field before.
        if (!_rest.IsVisible) { _rest.IsVisible = true; Motion.Reveal(_rest, Motion.Normal, 0); }
        var queue = RemoteBoard.Queue(status);
        var follows = RemoteBoard.Follows(status, now);
        var placed = RemoteBoard.Present(status.Placed, _gone);
        // Beside a search each row says its speed: said twice, it pushed « 1 waiting » out of the column.
        _summary.Text = RemoteBoard.Summary(queue); _sideSummary.Text = RemoteBoard.Summary(queue, rate: false);
        ShowSearchQueue();
        // The rows of the view shown are kept up to date; those of the other are made when it shows.
        if (_searchShown)
        {
            UpdateRows(_queueCompact, [.. queue.Select(x => CompactLine(x, now))]);
            _queueCompactEmpty.IsVisible = queue.Count == 0;
            _followsFold.IsVisible = follows.Count > 0;
            _followsFoldCount.Text = follows.Count.ToString(Culture); _followsFoldLine.Text = _followsOpen ? "" : RemoteBoard.Coming(status.Follows, now);
            _followsChevron.Kind = _followsOpen ? "down" : "next";
            _followsCompactCard.IsVisible = _followsOpen && follows.Count > 0;
            UpdateRows(_followsCompact, _followsOpen ? [.. follows.Select(FollowLine)] : []);
            _placedFold.IsVisible = placed.Count > 0;
            _placedFoldCount.Text = placed.Count.ToString(Culture); _placedFoldLine.Text = _placedOpen ? "" : RemoteBoard.Latest(placed);
            _placedChevron.Kind = _placedOpen ? "down" : "next";
            _placedCompact.IsVisible = _placedOpen && placed.Count > 0;
            if (_placedOpen) FillPosters(_placedCompact, placed, placed.Count, 89);
        }
        else
        {
            UpdateRows(_queue, [.. queue.Select(x => WideLine(x, now))]);
            _queueSection.IsVisible = queue.Count > 0;
            RenderFollows(status, now);
            RenderPlaced(status);
            _resultsEmpty.IsVisible = queue.Count == 0 && follows.Count == 0 && placed.Count == 0;
        }
        // Rows no longer shown are let go (those of the view hidden too: made again when it shows).
        foreach (var key in _rows.Keys.Except(_shownKeys).ToList()) _rows.Remove(key);
        _shownKeys.Clear();
        _ = FetchPostersAsync(queue.Select(x => x.PosterId).Concat(follows.Select(x => x.Follow.SeriesId)).Concat(placed.Select(x => x.ItemId)));
        ResumeSearch(now);
    }

    private void RenderPlaced(RelayStatus status)
    {
        var placed = RemoteBoard.Present(status.Placed, _gone);
        _placedSection.IsVisible = placed.Count > 0;
        // One row, twice as many as the series followed above; « View all » the rest.
        var (fit, width) = RemoteBoard.PosterRow(_width);
        _placedAll.IsVisible = RemoteBoard.Shelf(placed).Count > fit;
        _placedAll.Content = _placedAllShown ? L("Moins", "Show less") : L("Tout voir", "View all");
        AutomationProperties.SetName(_placedAll, _placedAllShown ? L("Montrer moins de titres rangés", "Show fewer titles sorted") : L("Voir tous les titres rangés", "View all the titles sorted"));
        FillPosters(_placed, placed, _placedAllShown ? placed.Count : fit, width);
    }

    private static string Sentence(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static double Share(int progress) => Math.Clamp(progress, 0, 100) / 100.0;

    // —— Rows kept between reads ——

    private void UpdateRows(Panel panel, List<RowData> rows)
    {
        var next = new List<QueueRow>();
        foreach (var data in rows)
        {
            _shownKeys.Add(data.Key);
            if (!_rows.TryGetValue(data.Key, out var row) || row.Shape != data.Shape)
                _rows[data.Key] = row = data.Make() with { Shape = data.Shape };
            for (var i = 0; i < Math.Min(row.Texts.Length, data.Texts.Length); i++)
            {
                if (row.Texts[i].Text != data.Texts[i]) { row.Texts[i].Text = data.Texts[i]; if (row.Texts[i].Tag is "keep") ToolTip.SetTip(row.Texts[i], data.Texts[i].Length > 0 ? data.Texts[i] : null); }
                // An empty cell takes no room (a time left unknown, a tight row's second line).
                row.Texts[i].IsVisible = data.Texts[i].Length > 0 || row.Texts[i].Tag is "keep";
            }
            if (row.Bar is not null && data.Progress is { } progress) row.Bar.RenderTransform = new ScaleTransform(Share(progress), 1);
            AutomationProperties.SetName(row.View, string.Join(", ", new[] { data.Name }.Concat(data.Texts).Where(x => x.Length > 0)));
            next.Add(row);
        }
        // A hairline between rows, never above the first.
        for (var i = 0; i < next.Count; i++) if (next[i].Rule is { } rule) rule.IsVisible = i > 0;
        if (next.Count == panel.Children.Count && next.Select((x, i) => ReferenceEquals(x.View, panel.Children[i])).All(x => x)) return;
        panel.Children.Clear();
        foreach (var row in next) { if (row.View.Parent is Panel other) other.Children.Remove(row.View); panel.Children.Add(row.View); }
    }

    /// <summary>A row's frame: its content over a hairline at its top, shown from the second row on.</summary>
    private static (Grid Frame, Border Rule) RowFrame(Control content, double height, Thickness padding)
    {
        // The row is where the pointer slides a name cut short.
        var frame = SlidingText.Zone(new Grid { Background = Brushes.Transparent });
        var rule = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, Background = Ui.Raised, Margin = new Thickness(12, 0), IsHitTestVisible = false };
        var body = new Border { Padding = padding, Child = content };
        if (height > 0) body.MinHeight = height;
        frame.Children.Add(body); frame.Children.Add(rule);
        return (frame, rule);
    }

    // —— The queue ——

    private static TextBlock Cell(string text, double size = 13, IBrush? color = null, bool right = false, FontWeight weight = FontWeight.Normal) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? Body, FontWeight = weight, VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = right ? TextAlignment.Right : TextAlignment.Left, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(18, 0, 0, 0), IsVisible = text.Length > 0
    };

    /// <summary>« Suzume (2022) », « Blue Eye Samurai · S01E04 ».</summary>
    private static Control LineName(BoardLine line, double size)
    {
        TextBlock Text() => new() { FontSize = size, FontWeight = FontWeight.Bold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var name = Text();
        name.Inlines!.Add(new Run(line.Title));
        if (line.Year is { } year) name.Inlines.Add(new Run($" ({year})") { Foreground = Ui.Muted, FontWeight = FontWeight.SemiBold });
        // Cut short, it slides to show its end under the pointer; its episode stays, a queue of one series said the same on every line.
        Control said = SlidingText.Wrap(name);
        if (line.Episode.Length > 0) said = new NameRow(said, line.Episode, line.EpisodeShort, Text);
        ToolTip.SetTip(said, line.Full ?? line.Title);
        return said;
    }

    /// <summary>A picture Jellyfin has (a poster), else a plain tile with the kind's icon.</summary>
    private Control Thumb(string? id, bool episodic, double width, double height, double radius = 6)
    {
        var tile = new Squircle { Width = width, Height = height, CornerRadius = new CornerRadius(radius), Background = Ui.Raised, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };
        if (id is not null && _posters.GetValueOrDefault(id) is { } item && _session is { } session)
        {
            var image = new Image { Stretch = Stretch.UniformToFill };
            tile.Child = image;
            _ = SetAsync();
            async Task SetAsync() { if (await session.Images.PosterAsync(item, (int)Math.Ceiling(width * 2)) is { } bitmap) image.Source = bitmap; }
        }
        else
        {
            tile.BorderBrush = Ui.Raised2; tile.BorderThickness = new Thickness(1); tile.Background = Surface;
            var size = Math.Min(18, width / 2);
            tile.Child = new Icon(episodic ? "tv" : "film", size) { Foreground = Ui.Faint, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }
        return tile;
    }
    private string PosterShape(string? id) => id is not null && _posters.GetValueOrDefault(id) is not null ? "img" : "tile";

    private static Button IconAction(string icon, string name, Func<Task> action) => IconAction(icon, name, _ => action());
    private static Button IconAction(string icon, string name, Func<Button, Task> action)
    {
        var button = new Button
        {
            Classes = { "quiet" }, Width = 34, Height = 34, Padding = new Thickness(0), CornerRadius = Ui.RadiusControl, Foreground = Ui.TextSecondary,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Content = new Icon(icon, 16)
        };
        ToolTip.SetTip(button, name);
        AutomationProperties.SetName(button, name);
        button.Click += async (_, _) => await action(button);
        return button;
    }

    /// <summary>« Play » on a download still coming: a grey button (white is kept for what the page is for), « Play… » for a pack (which episode first); its triangle alone in the thin queue beside a search.</summary>
    private Button PlayAction(RelayDownload download, DownloadPlay play, string name, bool thin)
    {
        if (thin) return IconAction("play", L($"Lire « {name} » pendant le téléchargement", $"Play “{name}” while it downloads"), button => Shell.PlayDownloadAsync(download, button));
        var button = new Button
        {
            Classes = { "quiet" }, Height = 34, Padding = new Thickness(11, 0, 14, 0), Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Background = Ui.Raised2, CornerRadius = Ui.RadiusControl,
            Content = Ui.Row(8, new Icon("play", 12) { VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = play.Pack ? DownloadPlays.Play + "…" : DownloadPlays.Play, FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }),
        };
        AutomationProperties.SetName(button, L($"Lire « {name} » pendant le téléchargement", $"Play “{name}” while it downloads"));
        button.Click += (_, _) => _ = Shell.PlayDownloadAsync(download, button);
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
            if (Shell.CanPlayDownloads && DownloadPlays.Playable(download) && DownloadPlays.Of(download) is { } play) buttons.Add(PlayAction(download, play, name, thin));
            if (download.Status != "failed")
                // Not the same triangle as « Play » beside it: it is the download that goes on.
                buttons.Add(RemoteLines.Paused(download) ? IconAction("download", L($"Reprendre « {name} »", $"Resume “{name}”"), () => ControlAsync(download, "resume"))
                    : IconAction("pause", L($"Mettre en pause « {name} »", $"Pause “{name}”"), () => ControlAsync(download, "pause")));
            buttons.Add(IconAction("close", L($"Annuler « {name} »", $"Cancel “{name}”"), () => ConfirmCancelAsync(download, name)));
        }
        else if (line.Request is { State: not "claimed" } request)
        {
            var label = request.State == "waiting" ? L("Annuler", "Cancel") : L("Retirer", "Remove");
            buttons.Add(IconAction("close", L($"{label} « {name} »", $"{label} “{name}”"), () => CancelRequestAsync(request)));
        }
        else if (line.Pick is { State: "waiting" or "failed" } pick)
        {
            var label = pick.State == "waiting" ? L("Annuler", "Cancel") : L("Retirer", "Remove");
            buttons.Add(IconAction("close", L($"{label} « {name} »", $"{label} “{name}”"), () => CancelPickAsync(pick)));
        }
        return buttons;
    }

    /// <summary>« Annuler » deletes what TorLink already has: asked once more.</summary>
    private async Task ConfirmCancelAsync(RelayDownload download, string name)
    {
        if (await Shell.ConfirmAsync(L($"Annuler « {name} » ?", $"Cancel “{name}”?"),
            L("TorLink l’arrête et supprime ce qu’il en a déjà reçu sur le PC serveur.", "TorLink stops it and deletes what it has already received on the server PC."),
            L("Annuler le téléchargement", "Cancel the download"), L("Garder", "Keep")))
            await ControlAsync(download, "delete");
    }

    /// <summary>What makes a line another one, buttons included: whole, its pieces are being checked (<see cref="RemoteLines.Checking"/>).</summary>
    private static string LineShape(BoardLine line, RelayStatus? status) => line.Download is { } d ? $"d{d.Status}{d.Progress >= 100}{status?.Controls.Any(x => x.Target == d.Id)}" : line.Request is { } r ? $"r{r.State}" : $"p{line.Pick?.State}";

    /// <summary>The wide row at rest: picture, name and quality, then the bar and the columns (or what it waits for), then its buttons.</summary>
    private RowData WideLine(BoardLine line, DateTimeOffset now)
    {
        var status = _status;
        var download = line.Download;
        var waiting = RemoteBoard.Waiting(line, now) ?? (download is not null && status?.Controls.FirstOrDefault(x => x.Target == download.Id) is { } pending ? RemoteLines.ActionLine(pending.Action) : null);
        var columns = download is not null && waiting is null ? RemoteBoard.Columns(download) : (Amount: "", Rate: "", Left: "", Peers: "");
        string[] texts = waiting is not null ? [waiting] : [RemoteBoard.Percent(download!), columns.Amount, columns.Rate, columns.Left, columns.Peers];
        var shape = $"{LineShape(line, status)}|{waiting is null}|{PosterShape(line.PosterId)}|{_narrow}|{Shell.CanPlayDownloads}";
        return new("w:" + line.Key, shape, line.Episode.Length > 0 ? $"{line.Title} · {line.Episode}" : line.Title, texts, download is null ? null : RemoteLines.Share(download), () => MakeWideLine(line, waiting is not null, status));
    }

    private QueueRow MakeWideLine(BoardLine line, bool waits, RelayStatus? status)
    {
        var narrow = _narrow;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition(36, GridUnitType.Pixel));
        // The name before the bar, as on Windows: with as much room for each, « Play » in the row cut a series' name before its season (« Season 3 » in English is the longest).
        grid.ColumnDefinitions.Add(new ColumnDefinition(1.7, GridUnitType.Star) { MaxWidth = 290 + 18 });
        // Bar, share (« 100 % » whole, wider in French), size, speed, time left, peers; when narrow, the time left under the speed, the size and the peers left out.
        foreach (var width in narrow ? new double[] { -1, 70, 0, 140, 0, 0 } : [-1, 70, 164, 140, 116, 86])
            grid.ColumnDefinitions.Add(width < 0 ? new ColumnDefinition(1, GridUnitType.Star) : new ColumnDefinition(width, GridUnitType.Pixel));
        // Its buttons; « Play » before them when the server PC plays downloads while they come (every row as wide, the columns aligned).
        grid.ColumnDefinitions.Add(new ColumnDefinition(Shell.CanPlayDownloads ? 182 : 90, GridUnitType.Pixel));
        grid.Children.Add(Thumb(line.PosterId, line.Episodic, 36, 54));
        var text = new StackPanel { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(LineName(line, 16));
        var quality = new ClampedText { WholeParts = true, Text = line.Quality.Length > 0 ? line.Quality : line.Full ?? "", FontSize = 12, Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        if (line.Full is not null) ToolTip.SetTip(quality, line.Full);
        text.Children.Add(quality);
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        TextBlock[] texts; Border? bar = null;
        if (waits)
        {
            var failed = line.Download?.Status == "failed" || line.Request?.State == "failed" || line.Pick?.State == "failed";
            var done = line.Download?.Status is "completed" or "seeding";
            var said = new TextBlock { FontSize = 13, Foreground = failed ? WarningText : Ui.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Tag = "keep" };
            var row = new DockPanel { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var icon = new Icon(failed ? "warning" : done ? "check" : "clock", 16) { Foreground = failed ? Warning : done ? Success : Ui.Faint, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon); row.Children.Add(said);
            Grid.SetColumn(row, 2); Grid.SetColumnSpan(row, 6); grid.Children.Add(row);
            texts = [said];
        }
        else
        {
            var paused = line.Download!.Status != "downloading";
            bar = new Border { Background = paused ? Ui.Faint : Accent, CornerRadius = new CornerRadius(2), RenderTransformOrigin = new RelativePoint(0, 0.5, RelativeUnit.Relative), RenderTransform = new ScaleTransform(Share(RemoteLines.Share(line.Download)), 1) };
            var track = new Border { Height = 4, Margin = new Thickness(18, 0, 0, 0), Background = Line, CornerRadius = new CornerRadius(2), ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center, Child = bar };
            Grid.SetColumn(track, 2); grid.Children.Add(track);
            var cells = new[] { Cell("", 16, Ui.Ink, right: true, FontWeight.Bold), Cell(""), Cell("", right: true), Cell("", right: true), Cell("", right: true) };
            cells[0].Tag = "keep";
            if (paused) cells[2].Foreground = Ui.Muted;
            if (narrow)
            {
                // The size and the peers have no column (their words are in its name for VoiceOver); the time left is under the
                // speed: a small window never said it, not even of a check that lasts an hour. As on Windows.
                cells[3].FontSize = 12; cells[3].Foreground = Ui.Muted; cells[3].Margin = new Thickness(18, 2, 0, 0);
                var going = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { cells[2], cells[3] } };
                Grid.SetColumn(cells[0], 3); grid.Children.Add(cells[0]); Grid.SetColumn(going, 5); grid.Children.Add(going);
                texts = [cells[0], new TextBlock(), cells[2], cells[3], new TextBlock()];
            }
            else
            {
                for (var i = 0; i < cells.Length; i++) { Grid.SetColumn(cells[i], 3 + i); grid.Children.Add(cells[i]); }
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
    private RowData CompactLine(BoardLine line, DateTimeOffset now)
    {
        var status = _status;
        var download = line.Download;
        // Beside a search in a small window: the state without the size and the peers.
        var thin = _side < 428;
        var said = RemoteBoard.Waiting(line, now) ?? (download is not null && status?.Controls.FirstOrDefault(x => x.Target == download.Id) is { } pending ? RemoteLines.ActionLine(pending.Action) : null) ?? (thin ? RemoteLines.Brief(download!) : RemoteLines.Download(download!, column: true));
        var withBar = download is not null && download.Status is "downloading" or "queued" or "paused" or "stopped" or ArrivingShows.Away;
        var shape = $"{LineShape(line, status)}|{withBar}|{PosterShape(line.PosterId)}|{thin}|{Shell.CanPlayDownloads}";
        return new("c:" + line.Key, shape, line.Episode.Length > 0 ? $"{line.Title} · {line.Episode}" : line.Title, [said], withBar ? RemoteLines.Share(download!) : null, () => MakeCompactLine(line, withBar, status, thin));
    }

    private QueueRow MakeCompactLine(BoardLine line, bool withBar, RelayStatus? status, bool thin)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(thin ? "30,*,Auto" : "36,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto") };
        var thumb = thin ? Thumb(line.PosterId, line.Episodic, 30, 45) : Thumb(line.PosterId, line.Episodic, 36, 54);
        Grid.SetRowSpan(thumb, 2); grid.Children.Add(thumb);
        var left = thin ? 11 : 13;
        var text = new StackPanel { Margin = new Thickness(left, 0, thin ? 2 : 6, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(LineName(line, thin ? 13 : 14));
        Border? bar = null;
        if (withBar)
        {
            bar = new Border { Background = line.Download!.Status == "downloading" ? Accent : Ui.Faint, CornerRadius = new CornerRadius(2), RenderTransformOrigin = new RelativePoint(0, 0.5, RelativeUnit.Relative), RenderTransform = new ScaleTransform(Share(RemoteLines.Share(line.Download)), 1) };
            text.Children.Add(new Border { Height = 4, Margin = new Thickness(0, 8, 0, 6), Background = Line, CornerRadius = new CornerRadius(2), ClipToBounds = true, Child = bar });
        }
        var failed = line.Download?.Status == "failed" || line.Request?.State == "failed" || line.Pick?.State == "failed";
        // Under a bar, its state runs under the buttons too, as on Windows: beside them, « 62 % · 11,4 Mo/s · reste 5 min » was
        // cut. Without one (waiting, done, failed), it is a sentence: three lines at most, a failure with as much of its reason as they hold.
        var said = new ClampedText { WholeParts = !failed, FontSize = 12, Foreground = failed ? WarningText : Ui.Muted, TextTrimming = TextTrimming.WordEllipsis, Margin = withBar ? new Thickness(left, 0, 6, 0) : new Thickness(0, 3, 0, 0), Tag = "keep" };
        if (!withBar) { said.TextWrapping = TextWrapping.Wrap; said.MaxLines = 3; }
        if (withBar) { Grid.SetRow(said, 1); Grid.SetColumn(said, 1); Grid.SetColumnSpan(said, 2); grid.Children.Add(said); } else text.Children.Add(said);
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var button in LineActions(line, status, thin)) { if (thin) button.Width = 28; actions.Children.Add(button); }
        Grid.SetColumn(actions, 2); grid.Children.Add(actions);
        if (!withBar) { Grid.SetRowSpan(text, 2); Grid.SetRowSpan(actions, 2); }
        var (frame, rule) = RowFrame(grid, 0, thin ? new Thickness(9, 9, 2, 9) : new Thickness(12, 11, 8, 11));
        return new("", frame, [said], bar, rule);
    }

    // —— The series followed ——

    /// <summary>At rest, one wide picture each, in a row that slides when there are more than the page holds.</summary>
    private void RenderFollows(RelayStatus status, DateTimeOffset now)
    {
        var follows = status.Follows ?? [];
        _follows.IsVisible = follows.Count > 0;
        _followsNext.Text = RemoteBoard.NextSearch(follows, _ready, now);
        var width = RemoteBoard.FollowRow(_width).Width;
        // Kept between reads (a button under the pointer stays put), by follow; the order is the relay's.
        var kept = _follows.Cards.Children.OfType<FollowCard>().ToDictionary(x => x.Follow.Id);
        List<FollowCard> cards = [.. follows.Select(x => kept.GetValueOrDefault(x.Id) ?? MakeFollowCard(x))];
        if (!cards.SequenceEqual(_follows.Cards.Children.OfType<FollowCard>())) { _follows.Cards.Children.Clear(); _follows.Cards.Children.AddRange(cards); }
        for (var i = 0; i < cards.Count; i++) { cards[i].Resize(width); cards[i].Show(follows[i], RemoteBoard.Tile(status, follows[i], now), _posters.GetValueOrDefault(follows[i].SeriesId), _session?.Images); }
    }

    private FollowCard MakeFollowCard(RelayFollow follow)
    {
        var card = new FollowCard(follow);
        card.Card.Click += (_, _) => _ = OpenAsync(card.Follow.SeriesId);
        card.More.Click += (_, _) => { var menu = FollowMenu(card.Follow, card.Card); card.MenuOpen = true; menu.Closed += (_, _) => card.MenuOpen = false; Ui.OpenUnder(menu, card.More, fromEnd: true); };
        // Right-click: the same menu, made for the series as it is then.
        Ui.MenuOn(card.Card, () => FollowMenu(card.Follow, card.Card));
        return card;
    }

    /// <summary>The tight row of a series followed, folded under the queue beside a search.</summary>
    private RowData FollowLine(BoardFollow row)
    {
        var follow = row.Follow;
        string[] texts = [row.Line, string.Join(" · ", new[] { row.NextEpisode, row.Airs, L($"prochaine recherche {row.NextSearch}", $"next search {row.NextSearch}") }.Where(x => x.Length > 0))];
        var shape = $"{follow.Query}|{row.Live}|{row.Warning}|{PosterShape(follow.SeriesId)}";
        return new("c:f:" + follow.Id, shape, follow.Name, texts, null, () => MakeFollowLine(row));
    }

    private QueueRow MakeFollowLine(BoardFollow row)
    {
        var follow = row.Follow;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("45,*,74") };
        var thumb = Thumb(follow.SeriesId, true, 32, 48); thumb.HorizontalAlignment = HorizontalAlignment.Left;
        grid.Children.Add(thumb);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var name = new TextBlock { FontSize = 14, FontWeight = FontWeight.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
        name.Inlines!.Add(new Run(follow.Name));
        if (follow.Query is { Length: > 0 } query) name.Inlines.Add(new Run(L($"   cherchée sous « {query} »", $"   searched as “{query}”")) { FontSize = 12, FontWeight = FontWeight.Normal, Foreground = Ui.Faint });
        ToolTip.SetTip(name, follow.Name);
        text.Children.Add(SlidingText.Wrap(name));
        var line = new TextBlock { FontSize = 12, Foreground = row.Warning ? WarningText : row.Live ? Body : Ui.Muted, FontWeight = row.Live ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0), Tag = "keep" };
        var next = new TextBlock { FontSize = 12, Foreground = Ui.Faint, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0), Tag = "keep" };
        text.Children.Add(line); text.Children.Add(next);
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(IconAction("refresh", L($"Chercher maintenant les nouveaux épisodes de « {follow.Name} »", $"Search now for new episodes of “{follow.Name}”"), () => CheckNowAsync(follow)));
        Button? more = null;
        more = IconAction("more", L($"Plus d’actions pour « {follow.Name} »", $"More for “{follow.Name}”"), () => { Ui.OpenUnder(FollowMenu(follow, more!), more!, fromEnd: true); return Task.CompletedTask; });
        actions.Children.Add(more);
        Grid.SetColumn(actions, 2); grid.Children.Add(actions);
        var (frame, rule) = RowFrame(grid, 0, new Thickness(12, 10, 8, 10));
        return new("", frame, [line, next], null, rule);
    }

    private Task CheckNowAsync(RelayFollow follow) => FollowActionAsync(c => c.TorLinkCheckFollowAsync(follow.Id, _session!.Lifetime),
        L($"Le PC serveur cherche les nouveaux épisodes de « {follow.Name} ».", $"The server PC is looking for new episodes of “{follow.Name}”."));

    /// <summary>What a series followed can do: search now, the name searched (a small window under <paramref name="anchor"/>), its page, stop following.</summary>
    private ContextMenu FollowMenu(RelayFollow follow, Control anchor)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Ui.Entry(L("Chercher maintenant", "Search now"), "refresh", () => _ = CheckNowAsync(follow)));
        menu.Items.Add(Ui.Entry(L("Nom cherché…", "Search name…"), "pencil", () => EditQuery(anchor, follow)));
        menu.Items.Add(Ui.Entry(L("Ouvrir la série", "Open the series"), "tv", () => _ = OpenAsync(follow.SeriesId)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.Entry(L("Ne plus suivre…", "Stop following…"), "close", () => _ = UnfollowAsync(follow)));
        return menu;
    }

    private async Task UnfollowAsync(RelayFollow follow)
    {
        if (await Shell.ConfirmAsync(L($"Ne plus suivre « {follow.Name} » ?", $"Stop following “{follow.Name}”?"),
            L("Le PC serveur ne cherchera plus ses nouveaux épisodes. Ceux déjà dans ta bibliothèque restent.", "The server PC will stop looking for its new episodes. Those already in your library stay."),
            L("Ne plus suivre", "Stop following"), L("Continuer à suivre", "Keep following")))
            await FollowActionAsync(c => c.TorLinkUnfollowAsync(follow.Id, _session!.Lifetime), null);
    }

    /// <summary>The name TorLink searches, changed in a small window under the series: empty for the series' own. Enter keeps it, Escape leaves it.</summary>
    private void EditQuery(Control anchor, RelayFollow follow)
    {
        var box = new TextBox { Text = follow.Query ?? follow.Name, Margin = new Thickness(0, 12, 0, 0), MaxLength = RemoteDownloads.MaxQuery };
        AutomationProperties.SetName(box, L("Nom cherché", "Search name"));
        var buttons = new WrapPanel { Margin = new Thickness(-10, 10, 0, 0) };
        var content = Ui.Column(0, new TextBlock { Text = L("Nom cherché", "Search name"), FontSize = 16, FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = L("Le nom sous lequel ses épisodes sortent, par exemple son nom japonais. Vide : son nom dans Jellyfin.", "The name its episodes come out under, its Japanese name for example. Empty: its name in Jellyfin."), FontSize = 12, LineHeight = 17, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) },
            box, buttons);
        void Close() { AnimeMenu.Close(); if (anchor.IsEffectivelyVisible) anchor.Focus(); }
        void Save()
        {
            var query = SeriesFollowing.ChosenQuery(box.Text, follow.Name);
            Close();
            _ = FollowActionAsync(c => c.TorLinkFollowAsync(follow.SeriesId, follow.Name, query, _session!.Lifetime), L("Nom cherché changé : le PC serveur cherche de nouveau.", "Search name changed: the server PC is searching again."));
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Save(); } };
        buttons.Children.Add(SmallButton(L("Enregistrer", "Save"), "check", Save, L("Enregistrer le nom cherché", "Save the search name")));
        buttons.Children.Add(SmallButton(L("Annuler", "Cancel"), "close", Close, L("Garder le nom cherché", "Keep the search name")));
        // Once the menu it comes from has closed: it would take the focus back.
        Dispatcher.UIThread.Post(() =>
        {
            AnimeMenu.Show(anchor, 340, content, null);
            Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
        }, DispatcherPriority.Background);
    }

    // —— The titles placed ——

    /// <summary>The latest titles placed as posters: a click opens the title Jellyfin has; the one Jellyfin is still adding faded.</summary>
    private void FillPosters(WrapPanel panel, IReadOnlyList<RelayPlaced> titles, int count, double width)
    {
        // The episodes of one series in one poster.
        var placed = RemoteBoard.Shelf(titles);
        // Drawn again only when something changed: every 3 s would flicker the pictures and lose the pointer.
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
            content.Children.Add(new ClampedText { Text = name, FontSize = width > 110 ? 14 : 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 9, 0, 0) });
            if (sub.Length > 0) content.Children.Add(new ClampedText { Text = sub, FontSize = 12, Foreground = title.Ok ? Ui.Muted : WarningText, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) });
            var button = new Button
            {
                Classes = { "quiet" }, Padding = new Thickness(0), Margin = new Thickness(0, 0, RemoteBoard.PosterGap, 16), Content = content, VerticalAlignment = VerticalAlignment.Top,
                CornerRadius = new CornerRadius(radius), Background = Brushes.Transparent, Focusable = title.ItemId is not null, IsHitTestVisible = title.ItemId is not null
            };
            AutomationProperties.SetName(button, string.Join(", ", new[] { title.Title, status }.Where(x => x.Length > 0)));
            if (title.ItemId is { } id) button.Click += async (_, _) => await OpenAsync(id);
            panel.Children.Add(button);
        }
    }

    // —— Pictures from Jellyfin ——

    /// <summary>The titles of Jellyfin the page shows a poster of, asked once each (in one request), then the page drawn again.</summary>
    private async Task FetchPostersAsync(IEnumerable<string?> ids)
    {
        if (_postersAsking || DateTime.UtcNow < _postersAgain || _session is not { } session) return;
        var asked = ids.OfType<string>().Where(RemoteDownloads.IsItemId).Distinct(StringComparer.OrdinalIgnoreCase).Where(x => !_posters.ContainsKey(x)).Take(100).ToList();
        if (asked.Count == 0) return;
        _postersAsking = true;
        try
        {
            var found = await session.Client.PostersAsync(asked, session.Lifetime);
            foreach (var id in asked)
            {
                _posters[id] = found.FirstOrDefault(x => string.Equals(x.Id.Replace("-", ""), id.Replace("-", ""), StringComparison.OrdinalIgnoreCase));
                if (_posters[id] is null) _gone.Add(id);
            }
        }
        catch (Exception ex) when (Errors.Expected(ex)) { _postersAgain = DateTime.UtcNow.AddSeconds(30); }
        finally { _postersAsking = false; }
        if (IsShowing && _status is { } status) Render(status, DateTimeOffset.UtcNow);
    }

    /// <param name="done">Said when the list cannot show it (a search started); null when it does (a series no longer followed leaves it).</param>
    private async Task FollowActionAsync(Func<JellyfinClient, Task> action, string? done)
    {
        if (_session is not { } session) return;
        try { await action(session.Client); if (done is not null) Shell.Notice(done); }
        catch (Exception ex) when (Errors.Expected(ex)) { Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
        await LoadStatusAsync();
    }
    private async Task CancelPickAsync(RelayPick pick)
    {
        if (_session is not { } session) return;
        try
        {
            // Gone from the list, it needs no notice; what the list cannot show is said.
            var said = await session.Client.TorLinkCancelAsync(pick.Id, session.Lifetime) switch
            {
                true => pick.State == "waiting" ? L($"{pick.Episode} annulé : ce fichier ne sera plus pris, un autre de l’épisode pourra l’être.", $"{pick.Episode} canceled: this file won’t be taken again, another one of the episode may be.") : null,
                false => L("Le PC serveur l’a déjà pris : annule-le dans sa liste dès qu’il y apparaît.", "The server PC already took it: cancel it in its list as soon as it shows up there."),
                null => L("Cet épisode n’est plus en attente.", "This episode is no longer waiting.")
            };
            if (said is not null) Shell.Notice(said);
        }
        catch (Exception ex) when (Errors.Expected(ex)) { Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
        await LoadStatusAsync();
    }

    /// <summary>« Voir »: the title's page, as from the library.</summary>
    private async Task OpenAsync(string id)
    {
        if (_session is not { } session) return;
        try { Shell.Open(await session.ItemAsync(id)); }
        catch (Exception ex) when (Errors.Expected(ex)) { Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
    }

    private async Task CancelRequestAsync(RelayRequest request)
    {
        if (_session is not { } session) return;
        try
        {
            // Gone from the list, it needs no notice; what the list cannot show is said.
            var said = await session.Client.TorLinkCancelAsync(request.Id, session.Lifetime) switch
            {
                true => null,
                false => L("Le PC serveur l’a déjà pris : annule-le dans sa liste dès qu’il y apparaît.", "The server PC already took it: cancel it in its list as soon as it shows up there."),
                null => L("Cette demande n’est plus là.", "This request is no longer there.")
            };
            if (said is not null) Shell.Notice(said);
        }
        catch (Exception ex) when (Errors.Expected(ex)) { Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
        await LoadStatusAsync();
    }

    private async Task ControlAsync(RelayDownload download, string action)
    {
        if (_session is not { } session) return;
        try
        {
            await session.Client.TorLinkControlAsync(download.Id, action, session.Lifetime);
            if (action == "delete") Shell.Arrivals.Forget(download.Id);
            if (RemoteLines.ActionLine(action) is { } said) Shell.Notice(said);
        }
        catch (Exception ex) when (Errors.Expected(ex)) { Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
        await LoadStatusAsync();
    }

    // —— Searching ——

    private void DescribeWaitingSearch(DateTimeOffset now) => _searchStatus.Text = !_filled ? L("Lecture du PC serveur…", "Reading the server PC…") : RemoteLines.Agent(_agent, now).Text;
    /// <summary>What the PC just said: the search waiting for it starts (the field still says it), or why it waits.</summary>
    private void ResumeSearch(DateTimeOffset now)
    {
        if (_searchWaiting is not { } query) return;
        if (!_ready) DescribeWaitingSearch(now);
        else if (RemoteDownloads.CleanQuery(_query.Text) == query) _ = SearchAsync();
        // Another title is being typed: Enter starts it.
        else { _searchWaiting = null; _searchStatus.Text = ""; }
    }

    /// <summary>
    /// A search TorLink runs on the PC of Jellyfin, in films, shows and anime at once, followed every second until it
    /// answers (90 s at most).
    /// </summary>
    private async Task SearchAsync()
    {
        if (_session is not { } session) return;
        // A magnet link typed or pasted in the search: its window, as « Paste a magnet link ».
        if ((_query.Text ?? "").Trim() is var typed && typed.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) && RemoteDownloads.InfoHash(typed) is not null) { _query.Text = ""; OpenLinkWindow(typed); return; }
        if (RemoteDownloads.CleanQuery(_query.Text) is not { } query) { _query.Focus(); return; }
        _searchWaiting = null;
        ShowSearch(true, launch: true);
        if (!_ready)
        {
            _searchWaiting = query;
            // The results of the search before are not those of this one.
            if (!_searching) { _results.Children.Clear(); _firstBest = null; }
            DescribeWaitingSearch(DateTimeOffset.UtcNow);
            return;
        }
        var mine = ++_searchVersion; var ct = session.Lifetime;
        _searching = true; _search.IsEnabled = false; _search.Content = L("Recherche…", "Searching…");
        _searchStatus.Text = L($"Recherche de « {query} » dans les films, les séries et les animes sur le PC serveur…", $"Searching for “{query}” in movies, shows and anime on the server PC…");
        _results.Opacity = 0.45;
        void End(string text) { _searchStatus.Text = text; _results.Children.Clear(); }
        try
        {
            var id = await session.Client.TorLinkSearchAsync(query, RemoteDownloads.All, ct);
            var started = DateTime.UtcNow;
            while (true)
            {
                await Task.Delay(1000, ct);
                if (mine != _searchVersion) return;
                if (DateTime.UtcNow - started > SearchWait) { End(L("Le PC serveur n’a pas répondu à temps. Vérifie que Mira y est ouvert, puis relance la recherche.", "The server PC didn’t answer in time. Check that Mira is open there, then search again.")); return; }
                RelaySearch? state;
                // A hiccup on the way: asked again a second later.
                try { state = await session.Client.TorLinkSearchStateAsync(id, ct); }
                catch (Exception ex) when (Errors.Expected(ex) && !ct.IsCancellationRequested && ex is not RelayRefusedException) { continue; }
                if (mine != _searchVersion) return;
                // Forgotten (Jellyfin restarted meanwhile): it will not come back.
                if (state is null) { End(L("Cette recherche a été perdue : relance-la.", "This search was lost: run it again.")); return; }
                if (state.State == "failed") { End(string.IsNullOrEmpty(state.Error) ? L("La recherche n’a pas abouti.", "The search didn’t work.") : state.Error); return; }
                if (state.State == "done") { ShowHits(id, query, state.Results ?? []); return; }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (Errors.Expected(ex)) { if (mine == _searchVersion) End(Errors.Friendly(ex)); }
        finally
        {
            if (mine == _searchVersion) { _searching = false; _search.Content = L("Chercher", "Search"); _search.IsEnabled = true; _results.Opacity = 1; }
        }
    }

    /// <summary>
    /// The results by title and episode (or season, or film), the best release of each first: its quality and source,
    /// its size and sources, its full name; the other releases folded under it.
    /// </summary>
    private void ShowHits(string searchId, string query, IReadOnlyList<RelayHit> hits)
    {
        ShowSearch(true); _results.Children.Clear(); _resultsScroll.Offset = default; _firstBest = null;
        // « Chercher une meilleure version »: only this title, in a better picture than its file.
        if (_upgrade is { } upgrade)
        {
            var better = TitleUpgrade.Candidates(upgrade, hits, Shell.Settings.SpokenLanguages);
            var now = TitleUpgrade.Line(TitleUpgrade.Current(upgrade));
            var count = Count(better.Count, "version meilleure", "versions meilleures", "better version", "better versions");
            _searchStatus.Text = better.Count == 0
                ? L($"Aucune version meilleure que l’actuelle ({now}) parmi les {hits.Count} résultats pour « {query} ». Réessaie plus tard, ou avec un autre nom.",
                    $"No version better than the current one ({now}) among the {hits.Count} results for “{query}”. Try again later, or with another name.")
                : L($"{count} que l’actuelle, la meilleure en premier.", $"{count} than the current one, the best first.");
            foreach (var group in ReleaseRanking.Group(better, Shell.Settings.PrefersFrench, spoken: Shell.Settings.SpokenLanguages)) _results.Children.Add(GroupView(searchId, group));
            return;
        }
        if (hits.Count == 0) { _searchStatus.Text = L($"Aucun résultat pour « {query} » dans les films, les séries et les animes. Essaie un autre titre.", $"No results for “{query}” in movies, shows and anime. Try another title."); return; }
        var groups = ReleaseRanking.Group(hits, Shell.Settings.PrefersFrench, spoken: Shell.Settings.SpokenLanguages);
        var versions = Count(hits.Count, "version", "versions", "version", "versions"); var titles = Count(groups.Count, "titre", "titres", "title", "titles");
        _searchStatus.Text = L($"{versions} pour « {query} », regroupées en {titles}. La meilleure de chacun en premier.", $"{versions} for “{query}”, grouped into {titles}. The best of each first.");
        var views = groups.Select(group => (Group: group, View: GroupView(searchId, group))).ToList();
        foreach (var (_, view) in views) _results.Children.Add(view);
        _ = MarkOwnedAsync(views);
    }

    /// <summary>
    /// « Déjà dans ta bibliothèque » under a title Jellyfin has (OwnedTitles), so that it is not downloaded twice: Jellyfin
    /// asked once per title found, the episodes of a series once, after the results show.
    /// </summary>
    private async Task MarkOwnedAsync(List<(ReleaseGroup Group, Squircle View)> views)
    {
        if (_session is not { } session) return;
        await Task.WhenAll(OwnedTitles.Lookups(views.Select(x => x.Group)).Select(async lookup =>
        {
            var mine = views.Where(x => OwnedTitles.LookupKey(x.Group) == lookup.Key).ToList();
            List<MediaItem> items, episodes = [];
            try
            {
                items = await OwnedTitles.FindAsync(lookup.Title, [.. mine.Select(x => x.Group)], async text => (await session.Client.OwnedAsync(text)).Items);
                if (!lookup.Film && OwnedTitles.Line(mine[0].Group, items)?.ItemId is { } series && mine.Any(x => !x.Group.Release.Absolute))
                    episodes = (await session.Client.OwnedEpisodesAsync(series)).Items;
            }
            catch (Exception ex) when (Errors.Expected(ex)) { return; } // Nothing said rather than a guess.
            foreach (var (group, view) in mine)
            {
                if (!_results.Children.Contains(view) || view.Child is not StackPanel panel || panel.Children[0] is not SpreadRow head || head.Children.Count > 1 || OwnedTitles.Line(group, items, episodes) is not { } line) continue;
                // The wash of the hover around it, its words where the line's are: at the right end, or under the name.
                var button = new Button
                {
                    Classes = { "quiet" }, Padding = new Thickness(6, 2), Margin = new Thickness(-6, -2), VerticalAlignment = VerticalAlignment.Center,
                    Foreground = line.Owned ? Warning : Secondary,
                    Content = Ui.Row(6, new Icon(line.Owned ? "check" : "info", 14) { VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = line.Text, FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                        new Icon("next", 12) { Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center }),
                };
                AutomationProperties.SetName(button, L($"{line.Text} : ouvrir « {group.Title} »", $"{line.Text}: open “{group.Title}”"));
                var id = line.ItemId;
                button.Click += (_, _) => _ = OpenAsync(id);
                head.Children.Add(button);
            }
        }));
    }

    /// <summary>
    /// A title found, tight (maquette C of the small window, 2026-11-14; the same card in a large one, as on Windows): one
    /// line with its name, its episode or season and its kind (« dans ta bibliothèque » at the right end, or under it when
    /// it does not fit), then its best release on two lines, « +N » beside its button for the others.
    /// </summary>
    private Squircle GroupView(string searchId, ReleaseGroup group)
    {
        var panel = new StackPanel();
        // Right-docked from the outside in: the kind, then the episode, then the name that fills what is left (cut short).
        var name = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        if (RemoteLines.KindLabel(group.Category) is { Length: > 0 } kind)
        {
            var tag = new TextBlock { Text = kind, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Ui.Muted, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(tag, Dock.Right); name.Children.Add(tag);
        }
        if (group.Label.Length > 0)
        {
            var episode = new Squircle
            {
                CornerRadius = Ui.RadiusSmall, Background = Ui.Raised, Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = group.Label, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Secondary }
            };
            DockPanel.SetDock(episode, Dock.Right); name.Children.Add(episode);
        }
        var title = new TextBlock { Text = group.Title, FontSize = 16, FontWeight = FontWeight.Bold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(title, group.Title);
        name.Children.Add(SlidingText.Wrap(title));
        var head = new SpreadRow { MinHeight = 22 };
        head.Children.Add(name);
        panel.Children.Add(head);
        Button? toggle = null;
        StackPanel? others = null;
        if (group.Others.Count > 0)
        {
            others = new StackPanel { IsVisible = false };
            foreach (var entry in group.Others) others.Children.Add(ReleaseView(searchId, entry, best: false, more: null));
            var more = Count(group.Others.Count, "autre version", "autres versions", "other version", "other versions");
            var chevron = new Icon("down", 13) { VerticalAlignment = VerticalAlignment.Center };
            string Closed() => L($"{more} {Elision.De(group.Title)}", $"{more} of {group.Title}");
            var button = new Button
            {
                Classes = { "quiet" }, Padding = new Thickness(7, 5), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Secondary,
                Content = Ui.Row(5, new TextBlock { Text = "+" + group.Others.Count.ToString(Lang.Culture), FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }, chevron),
            };
            ToolTip.SetTip(button, more);
            AutomationProperties.SetName(button, Closed());
            var shown = others;
            button.Click += (_, _) =>
            {
                shown.IsVisible = !shown.IsVisible;
                chevron.Kind = shown.IsVisible ? "up" : "down";
                var said = shown.IsVisible ? L("Masquer les autres versions", "Hide the other versions") : more;
                ToolTip.SetTip(button, said);
                AutomationProperties.SetName(button, shown.IsVisible ? said : Closed());
            };
            toggle = button;
        }
        panel.Children.Add(ReleaseView(searchId, group.Best, best: !ReleaseRanking.Dead(group.Best), more: toggle, watch: WatchButton(searchId, group)));
        if (others is not null) panel.Children.Add(others);
        var card = SlidingText.Zone(new Squircle { Background = Surface, CornerRadius = Ui.RadiusCard, Padding = new Thickness(16, 11, 14, 11), Margin = new Thickness(0, 0, 0, 8), Child = panel });
        AutomationProperties.SetName(card, string.Join(" · ", new[] { group.Title, group.Label, RemoteLines.KindLabel(group.Category) }.Where(x => x.Length > 0)));
        return card;
    }

    /// <summary>
    /// A release on two lines: its quality (« Best pick » beside the best), then its size, sources and site before its full
    /// name cut on one line; « +N » (the title's other versions) and its button at the right end.
    /// </summary>
    private Control ReleaseView(string searchId, RankedRelease entry, bool best, Button? more, Button? watch = null)
    {
        var hit = entry.Hit;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), Margin = new Thickness(0, 5, 0, 0) };
        var text = new StackPanel { Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        // « Best pick » goes under the quality rather than cutting it short (the smallest window, the queue beside the results).
        var quality = new WrapPanel();
        Squircle? pick = null;
        if (best)
        {
            pick = new Squircle
            {
                CornerRadius = new CornerRadius(5), Background = Accent, Padding = new Thickness(7, 1, 7, 2), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = L("Meilleur choix", "Best pick"), FontSize = 11, FontWeight = FontWeight.Bold, Foreground = OnAccent }
            };
        }
        var shown = new TextBlock { Margin = new Thickness(0, 0, 10, 0), Text = ReleaseRanking.QualityLine(entry.Release) is { Length: > 0 } line ? line : L("Qualité non précisée", "Quality not given"), FontSize = 14, FontWeight = best ? FontWeight.Bold : FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        // The page's ink for the best (a null brush would draw nothing), a softer one for the others.
        if (!best) shown.Foreground = Secondary;
        quality.Children.Add(shown);
        if (pick is not null) quality.Children.Add(pick);
        text.Children.Add(quality);
        var facts = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
        var said = new TextBlock { Text = RemoteLines.Hit(hit), FontSize = 12, Foreground = Secondary, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(said, Dock.Left); facts.Children.Add(said);
        var name = new TextBlock { Text = hit.Name, FontSize = 11, Foreground = Ui.Faint, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(name, hit.Name);
        facts.Children.Add(name);
        text.Children.Add(facts);
        if (ReleaseRanking.Warning(entry) is { Length: > 0 } caution)
            text.Children.Add(new TextBlock { Text = caution, FontSize = 12, Foreground = WarningText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
        grid.Children.Add(text);
        if (more is not null) { Grid.SetColumn(more, 1); grid.Children.Add(more); }
        var key = searchId + "/" + hit.Id;
        var button = new Button { Padding = new Thickness(14, 0), Height = 36, MinWidth = 118, VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        if (best) _firstBest ??= (searchId, hit, button);
        if (best) button.Classes.Add("primary");
        else { button.Classes.Add("quiet"); button.Background = Ui.Raised; }
        ShowSendState(button, _sent.Contains(key));
        AutomationProperties.SetName(button, _upgrade is null ? L($"Télécharger {hit.Name}", $"Download {hit.Name}") : L($"Remplacer par {hit.Name}", $"Replace with {hit.Name}"));
        button.Click += async (_, _) => await SendHitAsync(searchId, hit, button);
        if (watch is not null)
        {
            Grid.SetColumn(watch, 2); grid.Children.Add(watch);
            // Its triangle alone where the words would cut the quality short.
            grid.SizeChanged += (_, e) => ShortenWatch(watch, e.NewSize.Width < 530);
        }
        Grid.SetColumn(button, 3); grid.Children.Add(button);
        if (best) return grid;
        // The other versions, each under a hairline.
        grid.Margin = new Thickness(0);
        return new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 8, 0, 0), Margin = new Thickness(0, 8, 0, 0), Child = grid };
    }

    /// <summary>
    /// « Watch now » beside « Download » (maquette A, 2026-12-04), as on Windows: a film or one episode that has versions to
    /// try, when Mira with qBittorrent on the PC of Jellyfin takes it; never to replace a title, never a pack.
    /// </summary>
    private Button? WatchButton(string searchId, ReleaseGroup group)
    {
        if (_upgrade is not null || group.Pack || !Shell.WatchNowAvailable || WatchNow.Candidates(group).Count == 0) return null;
        var button = new Button
        {
            Classes = { "quiet" }, Background = Ui.Raised, Padding = new Thickness(14, 0), Height = 36, MinWidth = 118, Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Content = Ui.Row(7, new Icon("play", 14) { VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = WatchNow.Button, FontSize = 13, VerticalAlignment = VerticalAlignment.Center }),
        };
        AutomationProperties.SetName(button, $"{WatchNow.Button} : {group.Title} {group.Label}".Trim());
        button.Click += async (_, _) => await Shell.WatchGroupAsync(searchId, group);
        return button;
    }

    private static void ShortenWatch(Button button, bool thin)
    {
        if (button.Content is not Panel content || content.Children[^1].IsVisible != thin) return;
        content.Children[^1].IsVisible = !thin; button.Padding = new Thickness(thin ? 0 : 14, 0); button.MinWidth = thin ? 36 : 118;
        ToolTip.SetTip(button, thin ? WatchNow.Button : null);
    }

    private void ShowSendState(Button button, bool sent)
    {
        var replace = _upgrade is not null;
        button.Content = Ui.Row(7, new Icon(sent ? "check" : replace ? "sparkle" : "download", 15) { VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = sent ? replace ? L("Demandé", "Requested") : L("Envoyé", "Sent") : replace ? L("Remplacer", "Replace") : L("Télécharger", "Download"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        button.IsEnabled = !sent;
    }

    private async Task SendHitAsync(string searchId, RelayHit hit, Button button)
    {
        if (_session is not { } session) return;
        var replace = _upgrade?.Id;
        // One better version at a time: the second would only replace the first. A Mira of 0.8.5 on the PC would keep both.
        if (replace is not null && _upgradeSent) { Shell.Notice(L("Une meilleure version de ce titre est déjà demandée : elle est dans la file.", "A better version of this title is already requested: it’s in the queue.")); return; }
        if (replace is not null && _agent is { Replaces: false }) { Shell.Notice(L("Mira sur le PC serveur ne sait pas encore remplacer un titre : mets-le à jour.", "Mira on the server PC can’t replace a title yet: update it.")); return; }
        button.IsEnabled = false;
        try
        {
            await session.Client.TorLinkRequestAsync(searchId, hit, session.Lifetime, replace);
            _sent.Add(searchId + "/" + hit.Id); ShowSendState(button, sent: true);
            if (replace is not null) _upgradeSent = true;
            await SentAsync(replace is not null);
        }
        catch (Exception ex) when (Errors.Expected(ex)) { button.IsEnabled = true; Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
    }

    /// <summary>
    /// Its row, with its progress, is at the top of the queue beside the results, where the list goes back to; over the whole
    /// page (nothing was coming as the search started), its button says « Sent » and the queue's summary shows over the
    /// results. A notice only for what neither shows: a better version replacing the old one, a request kept until Mira
    /// opens on the server PC.
    /// </summary>
    private async Task SentAsync(bool replacing = false)
    {
        if (replacing) Shell.Notice(L("Demandé au PC serveur : la nouvelle version prendra la place de l’ancienne une fois téléchargée et vérifiée.", "Requested from the server PC: the new version will take the old one’s place once downloaded and checked."));
        else if (!_ready) Shell.Notice(L("Demande gardée : le PC serveur la fera dès que Mira y sera ouvert.", "Request kept: the server PC will do it as soon as Mira is open there."));
        _queueScroll.Offset = default;
        await LoadStatusAsync();
    }

    // —— A magnet link ——

    private void OpenMagnet()
    {
        _magnetPanel.IsVisible = true; _magnetError.IsVisible = false;
        Dispatcher.UIThread.Post(() => _magnet.Focus(), DispatcherPriority.Input);
    }
    private void CloseMagnet()
    {
        _magnetPanel.IsVisible = _magnetError.IsVisible = false;
        _magnet.Text = ""; _magnetSend.IsEnabled = true;
    }

    /// <summary>The link typed: checked, then its window, which reads it before anything is sent.</summary>
    private Task SendMagnetAsync()
    {
        if (_session is null || !_magnetSend.IsEnabled) return Task.CompletedTask;
        var magnet = (_magnet.Text ?? "").Trim();
        if (RemoteDownloads.InfoHash(magnet) is null || magnet.Length > RemoteDownloads.MaxMagnet) { ShowMagnetError(L("Ce n’est pas un lien magnet (« magnet:?xt=urn:btih:… »).", "That’s not a magnet link (“magnet:?xt=urn:btih:…”).")); _magnet.Focus(); return Task.CompletedTask; }
        OpenLinkWindow(magnet);
        return Task.CompletedTask;
    }
    private void ShowMagnetError(string text) { _magnetError.Text = text; _magnetError.IsVisible = true; }
}
