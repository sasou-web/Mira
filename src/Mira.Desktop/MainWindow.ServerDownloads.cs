using System.Net;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Desktop.TorLink;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// The Downloads page as Mira web's « Télécharger sur le PC serveur » shows it: the best release of each title or episode
/// first (<see cref="ReleaseRanking"/>), what TorLink has under way with its progress and time left
/// (<see cref="RemoteLines"/>), read every 3 s while the page shows, and only then. Away from the PC of Jellyfin, where
/// TorLink runs only (its downloads land next to the library), the page sends it searches and downloads through the relay
/// of the extension (<c>Mira/torlink</c>). On that PC (<see cref="_serverLocal"/>), the same screen runs them with this
/// PC's TorLink: « torlnk search », and TorLink without a window for the downloads (MainWindow.TorLinkRemote.cs); TorLink's
/// own terminal stays one button away (<see cref="PlayerSettings.TorLinkTerminal"/>).
/// </summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _serverTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private static readonly TimeSpan ServerSearchWait = TimeSpan.FromSeconds(90);
    private static string TorLinkPageLine => L("Chaque téléchargement terminé rejoint ta bibliothèque.", "Each finished download joins your library.");
    /// <summary>The page shows the PC of Jellyfin's screen, not TorLink.</summary>
    private bool _serverScreen, _serverFilled, _serverReady, _serverLoading, _serverAgain, _serverSearching;
    private int _serverVersion, _serverSearchVersion;
    /// <summary>A search asked while the PC could not run it (not read yet, Mira closed there): run once it can.</summary>
    private string? _serverSearchWaiting;
    private RelayAgent? _serverAgent;
    /// <summary>The account whose PC the page shows: another one starts afresh.</summary>
    private JellyfinClient? _serverClient;
    /// <summary>Results sent from this page (search id / result id): « Envoyé » on their button.</summary>
    private readonly HashSet<string> _serverSent = [];
    /// <summary>Rows of the page by key, their texts changed in place every 3 s: a button under the mouse stays where it is.</summary>
    private readonly Dictionary<string, ServerRow> _serverRows = [];
    /// <summary>The screen runs searches and downloads with this PC's TorLink (the PC of Jellyfin), not through the relay.</summary>
    private bool _serverLocal;
    /// <summary>Why this PC's TorLink cannot download now, in words; null when it can.</summary>
    private string? _localProblem;
    /// <summary>TorLink's first download on this PC: Windows may ask about Node.js, the page says what it is until then (<see cref="RemoteLines.NodeAsks"/>).</summary>
    private DateTime _nodeAsksUntil = DateTime.MinValue;
    /// <summary>Shown again: what TorLink had under way goes on without a window, as it would have in its terminal.</summary>
    private bool _localResume;
    /// <summary>The magnets of the last search on this PC, by search id / result id: never shown.</summary>
    private readonly Dictionary<string, string> _localMagnets = [];
    /// <summary>Of each result of a search on this PC, what its searches say it is (<see cref="RemoteDownloads.KindOf"/>), as the relay keeps it.</summary>
    private readonly Dictionary<string, string> _localKinds = [];
    private int _localSearches, _serverQueued;

    private void InitializeServerDownloads()
    {
        _serverTimer.Tick += async (_, _) => await ServerTickAsync();
        // On one line (a small window), the line under the title shows only when it says something new.
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock)).AddValueChanged(TorLinkSubtitle, (_, _) => ShowTorLinkSubtitle());
        // The lists that pass under the search field fade there rather than end cut short.
        foreach (var scroll in new[] { ServerRestScroll, ServerResultsScroll, ServerQueueScroll }) ScrollFade.Top(scroll);
        ServerFollowsTools.Children.Add(RowArrows(ServerFollowsScroll));
        ServerDownloadsPanel.PreviewKeyDown += ServerDownloads_PreviewKeyDown;
        // TorLink's own columns under the server's page: drawn over, yet the Narrator and UI Automation still read them (« To
        // Jellyfin »'s rows taken for the queue's on the Dell, 2026-12-09). Hidden while the server's page covers them.
        ServerDownloadsPanel.IsVisibleChanged += (_, _) =>
        {
            foreach (var under in ((Panel)ServerDownloadsPanel.Parent).Children.OfType<UIElement>().Where(x => x != ServerDownloadsPanel))
                if (under.Visibility != Visibility.Collapsed) under.Visibility = ServerDownloadsPanel.IsVisible ? Visibility.Hidden : Visibility.Visible;
        };
    }

    /// <summary>Jellyfin runs on another PC than this one (an account, not the demo): TorLink is not offered here.</summary>
    private async Task<bool> JellyfinElsewhereAsync() => !_demo && _client is { } client && !await JellyfinOnThisPcAsync(client);

    /// <param name="local">On the PC of Jellyfin: this PC's TorLink, not the relay.</param>
    private async Task ShowServerDownloadsAsync(bool local)
    {
        if (!ReferenceEquals(_serverClient, _client) || local != _serverLocal) { ResetServerDownloads(); _serverClient = _client; _serverLocal = local; }
        DescribeServerPlace();
        TorLinkStatusPill.Visibility = Visibility.Collapsed;
        if (!_serverScreen)
        {
            _serverScreen = true;
            // Opened for another account, on this PC's Jellyfin: it would go on downloading here, out of sight.
            if (!local && _torlinkTerminal?.Running == true) await _torlinkTerminal.StopAsync();
        }
        // Looked at again: TorLink may have been closed elsewhere meanwhile.
        _localResume = local; _localProblem = null;
        if (local) _torlinkStartWatch.Stop();
        // TorLink's terminal and the list of downloaders stay out of the way, and out of the keyboard's reach.
        DownloadersPanel.Visibility = TorLinkTerminalHost.Visibility = TorLinkKeysHint.Visibility = Visibility.Collapsed;
        // On this PC, TorLink's folder, its settings and its terminal stay at hand.
        DownloadersButton.Visibility = TorLinkFolderButton.Visibility = TorLinkSettingsButton.Visibility = local ? Visibility.Visible : Visibility.Collapsed;
        DescribeTorLinkView();
        if (ServerDownloadsPanel.Visibility != Visibility.Visible) ShowTorLinkFace(ServerDownloadsPanel);
        if (local) RenderTorLinkImports();
        RenderRescue(); RenderFileChecks();
        DescribeServerAgent(DateTimeOffset.UtcNow);
        _serverTimer.Stop(); _serverTimer.Start();
        if (!ServerDownloadsPanel.IsKeyboardFocusWithin) _ = Dispatcher.BeginInvoke(() => ServerQueryBox.Focus(), DispatcherPriority.Input);
        await LoadServerDownloadsAsync();
    }

    /// <summary>TorLink's own page again (its terminal, or the list of downloaders): an account of this PC's Jellyfin.</summary>
    private void HideServerDownloads()
    {
        if (!_serverScreen) return;
        _serverScreen = _serverLocal = false; _serverTimer.Stop(); EndUpgrade();
        ServerDownloadsPanel.Visibility = Visibility.Collapsed; TorLinkTerminalHost.Visibility = TorLinkSettingsButton.Visibility = TorLinkStatusPill.Visibility = Visibility.Visible;
        TorLinkSubtitle.Text = TorLinkPageLine;
        ResetServerDownloads();
    }

    private void ResetServerDownloads()
    {
        ++_serverVersion; ++_serverSearchVersion; _serverSearchWaiting = null;
        _serverFilled = _serverReady = _serverSearching = false; _serverAgent = null; _serverClient = null;
        _serverSent.Clear(); _serverRows.Clear(); _localMagnets.Clear(); _localKinds.Clear(); _localProblem = null; _serverQueued = 0; _serverStatus = null; _serverPosters.Clear(); _serverGone.Clear();
        _serverPlacedAll = _serverFollowsOpen = _serverPlacedOpen = false;
        ServerQueue.Children.Clear(); ServerFollows.Children.Clear(); ServerPlaced.Children.Clear(); ServerPlacedList.Children.Clear(); ServerResults.Children.Clear();
        ServerQueueCompact.Children.Clear(); ServerFollowsCompact.Children.Clear(); ServerPlacedCompact.Children.Clear();
        ServerRest.Visibility = ServerProblem.Visibility = ServerPlace.Visibility = Visibility.Collapsed; _serverHeadSaid = null;
        ServerQueueSummary.Text = ServerSideSummary.Text = ServerSearchStatus.Text = "";
        _serverSearchShown = true; ShowServerSearch(false);
        ServerSearchButton.Content = L("Chercher", "Search"); ServerResults.Opacity = 1;
        CloseServerMagnet(); CloseLinkWindow();
    }

    /// <summary>The words of the screen: the server PC, or this PC's TorLink.</summary>
    private void DescribeServerPlace()
    {
        var here = _serverLocal;
        ServerQueueTitle.Text = ServerSideTitle.Text = here ? L("Sur ce PC", "On this PC") : L("Sur le PC serveur", "On the server PC");
        DescribeServerResults();
        ServerMagnetHint.Text = here ? QBittorrentInstalled() ? L("Le lien d’un site que tu connais : qBittorrent le télécharge sur ce PC, puis Mira le range dans ta bibliothèque.", "A link from a site you know: qBittorrent downloads it on this PC, then Mira sorts it into your library.")
                : L("Le lien d’un site que tu connais : TorLink le télécharge sur ce PC, puis Mira le range dans ta bibliothèque.", "A link from a site you know: TorLink downloads it on this PC, then Mira sorts it into your library.")
            : L("Le lien d’un site que tu connais : le PC serveur le télécharge, puis Mira le range dans ta bibliothèque.", "A link from a site you know: the server PC downloads it, then Mira sorts it into your library.");
        // The link opens its window first: what it holds, what goes, then Download.
        ServerMagnetSend.Content = L("Voir le contenu", "See what’s inside");
        ServerPlacedTitle.Text = here ? L("Vers Jellyfin", "To Jellyfin") : L("Rangés dans ta bibliothèque", "Sorted into your library");
        NameServerPlacedFold(); DescribeQBittorrent();
    }
    /// <summary>The same words on the fold beside a search, fewer in its thin column, where « Rangés dans ta bibliothèque » was cut (Dell, 2026-12-27).</summary>
    private void NameServerPlacedFold() =>
        ServerPlacedFoldTitle.Text = _serverNarrow && !_serverLocal ? L("Dans ta bibliothèque", "In your library") : ServerPlacedTitle.Text;

    /// <summary>What comes first among the results: read again as the page ticks, the track languages may have changed in Settings over it.</summary>
    private void DescribeServerResults()
    {
        var best = ReleaseRanking.LanguageOrder(_settings.PrefersFrench);
        ServerResultsHint.Text = _serverLocal ? L($"TorLink le cherche depuis ce PC. Mira regroupe les versions par titre et par épisode, et met la meilleure en avant : la qualité de la source d’abord, le 1080p, puis {best}.", $"TorLink searches for it from this PC. Mira groups the versions by title and by episode, and puts the best one first: the source’s quality first, 1080p, then {best}.")
            : L($"TorLink le cherche sur le PC serveur. Mira regroupe les versions par titre et par épisode, et met la meilleure en avant : la qualité de la source d’abord, le 1080p, puis {best}.", $"TorLink searches for it on the server PC. Mira groups the versions by title and by episode, and puts the best one first: the source’s quality first, 1080p, then {best}.");
    }

    private async Task ServerTickAsync()
    {
        if (!_serverScreen || TorLinkOverlay.Visibility != Visibility.Visible || !TorLinkOverlay.IsHitTestVisible) { _serverTimer.Stop(); return; }
        // Jellyfin is not asked for nothing: not while Mira is minimized, nor under the settings or a title.
        if (WindowState == WindowState.Minimized || SettingsOverlay.Visibility == Visibility.Visible || DetailOverlay.Visibility == Visibility.Visible) return;
        // Another account meanwhile: its Jellyfin may be on this PC, where TorLink's own page belongs.
        if (!ReferenceEquals(_serverClient, _client)) { await ShowTorLinkAsync(); return; }
        DescribeServerResults();
        await LoadServerDownloadsAsync();
    }

    // ---- What the PC has under way --------------------------------------------------------------------

    private async Task LoadServerDownloadsAsync()
    {
        var client = _client;
        if (client is null && !_serverLocal) return;
        if (_serverLoading) { _serverAgain = true; return; }
        _serverLoading = true; _serverAgain = false;
        var mine = ++_serverVersion;
        try
        {
            if (_serverLocal) { await LoadLocalDownloadsAsync(mine); return; }
            var status = await client!.TorLinkStatusAsync(_connectionLifetime.Token);
            if (mine != _serverVersion || !ReferenceEquals(client, _client) || !_serverScreen) return;
            ServerProblem.Visibility = Visibility.Collapsed;
            RenderServerStatus(status, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (mine != _serverVersion || !ReferenceEquals(client, _client) || !_serverScreen) return;
            if (ex is RelayRefusedException { StatusCode: HttpStatusCode.Forbidden }) ShowServerProblem("users", L("Réservé aux administrateurs de Jellyfin", "For Jellyfin administrators only"), ex.Message);
            else if (ex is RelayRefusedException { StatusCode: HttpStatusCode.NotFound }) ShowServerProblem("refresh", L("L’extension Mira est à mettre à jour", "The Mira extension needs an update"), ex.Message);
            // A page already filled keeps what it shows (a hiccup on Tailscale); an empty one says why.
            else if (_serverFilled) TorLinkSubtitle.Text = ServerError(ex);
            else ShowServerProblem("server", L("Le PC serveur ne répond pas", "The server PC isn’t answering"), ServerError(ex));
        }
        finally
        {
            _serverLoading = false;
            if (_serverAgain && _serverScreen) _ = LoadServerDownloadsAsync();
        }
    }

    /// <summary>On the PC of Jellyfin: TorLink's downloads, live from TorLink without a window, otherwise from the queue it last saved.</summary>
    private async Task LoadLocalDownloadsAsync(int mine)
    {
        List<RelayDownload> downloads;
        try { downloads = await AllDownloadsAsync(_torlinkLifetime.Token); }
        catch (OperationCanceledException) { return; }
        if (mine != _serverVersion || !_serverScreen || !_serverLocal) return;
        // The series followed are the relay's, on this PC too.
        List<RelayFollow>? follows = null;
        if (_client is { } client)
        {
            try { follows = await client.TorLinkFollowsAsync(_connectionLifetime.Token); }
            catch (Exception ex) when (IsExpected(ex)) { }
            if (mine != _serverVersion || !_serverScreen || !_serverLocal) return;
        }
        if (_localResume)
        {
            _localResume = false;
            // The page's TorLink running, or a queue left under way: it goes on without a window, as it would have in its terminal.
            if (_torlinkHeadless.Client is null && (_torlinkTerminal?.Running == true || downloads.Any(x => x.Status == "stopped"))) _ = ResumeHereAsync();
        }
        RenderServerStatus(new RelayStatus(null, [], [], downloads, [], follows), DateTimeOffset.UtcNow);
    }

    /// <summary>TorLink without a window goes on with its queue: null once it runs, otherwise why not.</summary>
    private async Task<string?> ResumeHereAsync()
    {
        var problem = await StartLocalTorLinkAsync();
        if (_serverScreen && _serverLocal) await LoadServerDownloadsAsync();
        return problem;
    }

    /// <summary>TorLink without a window on this PC, for this screen: null once it runs, otherwise why not, in this PC's words.</summary>
    private async Task<string?> StartLocalTorLinkAsync()
    {
        var installation = _torlinkInstallation = TorLinkInstallation.Locate(_settings.TorLinkPath, _profile.DirectoryPath);
        var problem = await StartHeadlessAsync(installation);
        if (problem is not null && DateTime.UtcNow - _remoteElsewhereAt < TimeSpan.FromSeconds(10))
            problem = L("TorLink est déjà ouvert dans une autre fenêtre. Quitte-le (q ou Ctrl+C), puis réessaie : deux TorLink ne peuvent pas gérer les mêmes téléchargements.", "TorLink is already open in another window. Quit it (q or Ctrl+C), then try again: two TorLinks can’t manage the same downloads.");
        _localProblem = problem;
        if (_serverScreen && _serverLocal) DescribeServerAgent(DateTimeOffset.UtcNow);
        return problem;
    }

    /// <summary>A magnet into this PC's TorLink, without a window: null once TorLink has it (new or already there), otherwise why not.</summary>
    private async Task<string?> DownloadHereAsync(string magnet, MediaKind? hint = null)
    {
        if (await StartLocalTorLinkAsync() is { } refused) return refused;
        // A search result: found among anime, only among films or among shows, the library it goes to once finished.
        if (hint is { } kind && RemoteDownloads.InfoHash(magnet) is { } hash) _torlink?.Importer.Hint(hash, kind);
        if (_torlinkHeadless.Client is not { } serve) return L("TorLink n’a pas répondu.", "TorLink didn’t answer.");
        var ct = _torlinkLifetime.Token;
        try
        {
            var (outcome, error) = await serve.AddAsync(magnet, ct);
            if (outcome is null) return string.IsNullOrEmpty(error) ? L("TorLink a refusé ce téléchargement.", "TorLink refused this download.") : error;
            KeepTorLinkMagnet(magnet);
            _headlessIdleSince = null;
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested) { return L("TorLink n’a pas répondu.", "TorLink didn’t answer."); }
    }

    /// <summary>A pause, a resume or a cancel by this PC's TorLink: null once done, otherwise why not.</summary>
    private async Task<string?> ControlHereAsync(string id, string action)
    {
        // qBittorrent's (a private tracker's): "" once done.
        if (await ControlQBittorrentAsync(id, action) is { } handled) return handled.Length == 0 ? null : handled;
        if (await StartLocalTorLinkAsync() is { } refused) return refused;
        if (_torlinkHeadless.Client is not { } serve) return L("TorLink n’a pas répondu.", "TorLink didn’t answer.");
        var ct = _torlinkLifetime.Token;
        try { return await serve.ControlAsync(id, action, ct) ? null : L("TorLink n’a plus ce téléchargement.", "TorLink no longer has this download."); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested) { return L("TorLink n’a pas répondu.", "TorLink didn’t answer."); }
    }

    private static string ServerError(Exception ex) => ex is RelayRefusedException ? ex.Message : Friendly(ex);

    private void ShowServerProblem(string icon, string title, string hint)
    {
        ServerProblemIcon.Kind = icon; ServerProblemTitle.Text = title; ServerProblemHint.Text = hint;
        if (ServerProblem.Visibility != Visibility.Visible) Motion.Reveal(ServerProblem, Motion.Normal, 0);
        ShowServerHead(RemoteLines.HeadUnread);
    }

    private async void ServerRetry_Click(object sender, RoutedEventArgs e)
    {
        ServerProblemHint.Text = L("Lecture du PC serveur…", "Checking the server PC…");
        await LoadServerDownloadsAsync();
    }

    /// <summary>The head's right, the search field's words and a problem's sentence, from where the PC stands.</summary>
    private void DescribeServerAgent(DateTimeOffset now)
    {
        if (_serverLocal)
        {
            // Searches run on their own (« torlnk search »): only downloads wait for TorLink without a window.
            _serverReady = _torlinkInstallation is { Headless: true };
            ShowServerHead(RemoteLines.HeadHere(Environment.MachineName, _mediaFree.Bytes, _localProblem));
            if (DateTime.UtcNow - _mediaFree.At >= TimeSpan.FromMinutes(1)) _ = AgainAsync();
            return;
        }
        _serverReady = _serverFilled && RemoteLines.Agent(_serverAgent, now).Ready;
        ShowServerHead(ServerProblem.Visibility == Visibility.Visible ? RemoteLines.HeadUnread : RemoteLines.Head(_serverAgent, now, _serverFilled));
        async Task AgainAsync() { await MediaFreeAsync(); if (_serverScreen && _serverLocal) DescribeServerAgent(DateTimeOffset.UtcNow); }
    }

    /// <summary>What a screen reader was last told of the PC.</summary>
    private string? _serverHeadSaid;
    /// <summary>One line at the right of « Downloads » (<see cref="RemoteLines.Head"/>): the PC that downloads and where it stands, or what is left on its media disks (sent by its Mira, never elsewhere).</summary>
    private void ShowServerHead(ServerHead head)
    {
        // On the PC of Jellyfin, its buttons follow it; elsewhere it ends where the page does.
        ServerPlace.Visibility = Visibility.Visible; ServerPlace.Margin = new Thickness(0, 6, _serverLocal ? 12 : 0, 0);
        ServerPlaceDot.Fill = Palette.Get(head.Tone switch { ServerTone.Ready => "Success", ServerTone.Problem => "Warning", _ => "Dim" });
        ServerPlaceName.Text = head.Name; ServerPlaceName.ToolTip = head.Name.Length > 0 ? head.Name : null;
        ServerPlaceName.Visibility = head.Name.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ServerPlaceState.Text = head.Text;
        // The outline alone while nothing can be searched, and what to do about it in the field itself.
        ServerQueryPlaceholder.Text = head.Placeholder; ServerQueryPlaceholder.Foreground = Palette.Get(head.Searches ? "Faint" : "Muted");
        AutomationProperties.SetHelpText(ServerQueryBox, head.Placeholder);
        if (head.Searches) ServerQueryBox.ClearValue(BackgroundProperty); else ServerQueryBox.Background = Brushes.Transparent;
        TorLinkSubtitle.Text = head.Problem ?? (_serverLocal && DateTime.UtcNow < _nodeAsksUntil ? RemoteLines.NodeAsks : ""); ShowTorLinkSubtitle();
        // Said when where it stands changes, not at each read of the space left.
        if (_serverHeadSaid == head.Said) return;
        AutomationProperties.SetName(ServerPlaceState, head.Said);
        if (_serverHeadSaid is not null) Accessible.Say(ServerPlaceState);
        _serverHeadSaid = head.Said;
    }

    private static string Sentence(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>A release called by the title read from its name, the name itself under it (as Mira web).</summary>
    private static (string Title, string? Full) Shown(string name) => ReleaseRanking.Readable(name) is { Title.Length: > 0 } shown ? shown : (name, null);

    private static Button Named(Button button, string name) { AutomationProperties.SetName(button, name); return button; }

    private async Task CancelServerRequestAsync(RelayRequest request)
    {
        if (_client is not { } client) return;
        try
        {
            // Gone from the list, it needs no notice; what the list cannot show is said.
            var said = await client.TorLinkCancelAsync(request.Id, _connectionLifetime.Token) switch
            {
                true => null,
                false => L($"{ServerPcStart} l’a déjà pris : annule-le dans sa liste dès qu’il y apparaît.", $"{ServerPcStart} has already taken it: cancel it in its list as soon as it shows up there."),
                null => L("Cette demande n’est plus là.", "This request is no longer there.")
            };
            if (said is not null) SetNotice(said);
        }
        catch (Exception ex) when (IsExpected(ex)) { SetNotice(ServerError(ex)); }
        await LoadServerDownloadsAsync();
    }

    private async Task ControlServerAsync(RelayDownload download, string action)
    {
        if (_serverLocal)
        {
            // Its row says it at once: only a refusal is a notice.
            if (await ControlHereAsync(download.Id, action) is { } refused) SetNotice(refused);
            else if (action == "delete") _arrivals.Forget(download.Id);
            await LoadServerDownloadsAsync();
            return;
        }
        if (_client is not { } client) return;
        try { await client.TorLinkControlAsync(download.Id, action, _connectionLifetime.Token); if (action == "delete") _arrivals.Forget(download.Id); SetNotice(RemoteLines.ActionLine(action) ?? ""); }
        catch (Exception ex) when (IsExpected(ex)) { SetNotice(ServerError(ex)); }
        await LoadServerDownloadsAsync();
    }

    // ---- Searching ------------------------------------------------------------------------------------

    private void ServerQuery_Changed(object sender, TextChangedEventArgs e)
    {
        ServerQueryPlaceholder.Visibility = ServerQueryBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        // « Search » only with something to search; never greyed without a word (Mira closed there: a press says so).
        ServerSearchButton.Visibility = ServerQueryClear.Visibility = ServerQueryBox.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        // The search emptied: back to the page at rest (the queue in full, the series and the titles).
        if (ServerQueryBox.Text.Length == 0) LeaveServerSearch();
    }
    private async void ServerQuery_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; await SearchServerAsync(); }
        // Escape first clears the search, then (a second press) goes back as usual.
        else if (e.Key == Key.Escape && ServerQueryBox.Text.Length > 0) { e.Handled = true; ServerQueryBox.Clear(); }
    }
    private void ServerQueryClear_Click(object sender, RoutedEventArgs e) { ServerQueryBox.Clear(); ServerQueryBox.Focus(); }
    private async void ServerSearch_Click(object sender, RoutedEventArgs e) => await SearchServerAsync();

    private void DescribeWaitingSearch(DateTimeOffset now) => ServerSearchStatus.Text = _serverLocal ? L("TorLink n’est pas prêt sur ce PC.", "TorLink isn’t ready on this PC.")
        : !_serverFilled ? L("Lecture du PC serveur…", "Checking the server PC…") : RemoteLines.Agent(_serverAgent, now).Text;
    /// <summary>What the PC just said: the search waiting for it starts (the field still says it), or why it waits.</summary>
    private void ResumeServerSearch(DateTimeOffset now)
    {
        if (_serverSearchWaiting is not { } query) return;
        if (!_serverReady) DescribeWaitingSearch(now);
        else if (RemoteDownloads.CleanQuery(ServerQueryBox.Text) == query) _ = SearchServerAsync();
        // Another title is being typed: Enter starts it.
        else { _serverSearchWaiting = null; ServerSearchStatus.Text = ""; }
    }

    /// <summary>
    /// A search TorLink runs on the PC of Jellyfin, in films, shows and anime at once, followed every second until it
    /// answers (90 s at most).
    /// </summary>
    private async Task SearchServerAsync()
    {
        var client = _client;
        if (client is null && !_serverLocal) return;
        // A magnet link pasted in the search field: its window, not a search.
        if (RemoteDownloads.InfoHash(ServerQueryBox.Text.Trim()) is not null && ServerQueryBox.Text.Trim().StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
        { var pasted = ServerQueryBox.Text.Trim(); ServerQueryBox.Clear(); OpenLinkWindow(pasted); return; }
        if (RemoteDownloads.CleanQuery(ServerQueryBox.Text) is not { } query) { ServerQueryBox.Focus(); return; }
        _serverSearchWaiting = null;
        ShowServerSearch(true, launch: true);
        if (!_serverReady)
        {
            _serverSearchWaiting = query;
            // The results of the search before are not those of this one.
            if (!_serverSearching) ServerResults.Children.Clear();
            DescribeWaitingSearch(DateTimeOffset.UtcNow);
            return;
        }
        var mine = ++_serverSearchVersion; var ct = _connectionLifetime.Token;
        _serverSearching = true; ServerSearchButton.IsEnabled = false; ServerSearchButton.Content = L("Recherche…", "Searching…");
        ServerSearchStatus.Text = _serverLocal ? L($"Recherche de « {query} » dans les films, les séries et les animes…", $"Searching for “{query}” in movies, shows and anime…")
            : L($"Recherche de « {query} » dans les films, les séries et les animes sur le PC serveur…", $"Searching for “{query}” in movies, shows and anime on the server PC…");
        ServerResults.Opacity = 0.45;
        void End(string text) { ServerSearchStatus.Text = text; ServerResults.Children.Clear(); }
        try
        {
            if (_serverLocal)
            {
                if (_torlinkInstallation is not { Headless: true } installation) { End(L("TorLink n’est pas prêt sur ce PC.", "TorLink isn’t ready on this PC.")); return; }
                // One search in each category (TorLink and Mira's sites), side by side, mixed as the relay does.
                var parts = await Task.WhenAll(RemoteDownloads.Categories.Select(async kind =>
                {
                    var (hits, error, _) = await SearchTorrentsAsync(installation, query, kind, ct);
                    return (kind, (IReadOnlyList<AgentHit>)hits, error);
                }));
                if (mine != _serverSearchVersion) return;
                var (found, failed) = RemoteDownloads.Combine(parts, x => x.Id);
                if (failed is not null) { End(failed); return; }
                var local = $"here-{++_localSearches}";
                // The magnets stay here, as the relay keeps them: the buttons only name a result.
                _localMagnets.Clear(); _localKinds.Clear();
                foreach (var (_, hit) in found)
                {
                    _localMagnets[local + "/" + hit.Id] = hit.Magnet;
                    if (RemoteDownloads.KindOf(parts.Where(p => p.Item2.Any(x => x.Id == hit.Id)).Select(p => p.kind)) is { } kind) _localKinds[local + "/" + hit.Id] = kind;
                }
                ShowServerHits(local, query, [.. found.Select(x => new RelayHit(x.Hit.Id, x.Hit.Name, x.Hit.Size, x.Hit.Seeders, x.Hit.Leechers, x.Hit.Source, x.Hit.Added, x.Category))]);
                return;
            }
            var id = await client!.TorLinkSearchAsync(query, RemoteDownloads.All, ct);
            var started = DateTime.UtcNow;
            while (true)
            {
                await Task.Delay(1000, ct);
                if (mine != _serverSearchVersion) return;
                if (DateTime.UtcNow - started > ServerSearchWait) { End(L("Le PC serveur n’a pas répondu à temps. Vérifie que Mira y est ouvert, puis relance la recherche.", "The server PC didn’t answer in time. Check that Mira is open there, then search again.")); return; }
                RelaySearch? state;
                // A hiccup on the way: asked again a second later.
                try { state = await client.TorLinkSearchStateAsync(id, ct); }
                catch (Exception ex) when (IsExpected(ex) && !ct.IsCancellationRequested && ex is not RelayRefusedException) { continue; }
                if (mine != _serverSearchVersion) return;
                // Forgotten (Jellyfin restarted meanwhile): it will not come back.
                if (state is null) { End(L("Cette recherche a été perdue : relance-la.", "This search was lost: run it again.")); return; }
                if (state.State == "failed") { End(string.IsNullOrEmpty(state.Error) ? L("La recherche n’a pas abouti.", "The search didn’t go through.") : state.Error); return; }
                if (state.State == "done") { ShowServerHits(id, query, state.Results ?? []); return; }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex)) { if (mine == _serverSearchVersion) End(ServerError(ex)); }
        finally
        {
            if (mine == _serverSearchVersion)
            {
                _serverSearching = false; ServerSearchButton.Content = L("Chercher", "Search"); ServerSearchButton.IsEnabled = true; ServerResults.Opacity = 1;
            }
        }
    }

    /// <summary>
    /// The results by title and episode (or season, or film), the best release of each first: its quality and source,
    /// its size and sources, its full name; the other releases folded under it.
    /// </summary>
    private void ShowServerHits(string searchId, string query, IReadOnlyList<RelayHit> hits)
    {
        ShowServerSearch(true); ServerResults.Children.Clear(); SmoothScroll.Jump(ServerResultsScroll);
        // « Chercher une meilleure version »: only this title, in a better picture than its file.
        if (_upgrade is { } upgrade)
        {
            var better = TitleUpgrade.Candidates(upgrade, hits, _settings.SpokenLanguages);
            ServerSearchStatus.Text = better.Count == 0
                ? L($"Aucune version meilleure que l’actuelle ({TitleUpgrade.Line(TitleUpgrade.Current(upgrade))}) parmi les {hits.Count} résultats pour « {query} ». Réessaie plus tard, ou avec un autre nom.",
                    $"No version better than the current one ({TitleUpgrade.Line(TitleUpgrade.Current(upgrade))}) among the {hits.Count} results for “{query}”. Try again later, or with another name.")
                : L($"{Count(better.Count, "version meilleure", "versions meilleures", "better version", "better versions")} que l’actuelle, la meilleure en premier.", $"{Count(better.Count, "version meilleure", "versions meilleures", "better version", "better versions")} than the current one, the best first.");
            foreach (var group in ReleaseRanking.Group(better, _settings.PrefersFrench, spoken: _settings.SpokenLanguages)) ServerResults.Children.Add(ServerGroupView(searchId, group));
            return;
        }
        if (hits.Count == 0) { ServerSearchStatus.Text = L($"Aucun résultat pour « {query} » dans les films, les séries et les animes. Essaie un autre titre.", $"No results for “{query}” in movies, shows and anime. Try another title."); return; }
        var groups = ReleaseRanking.Group(hits, _settings.PrefersFrench, spoken: _settings.SpokenLanguages);
        var (versions, titles) = (Count(hits.Count, "version", "versions", "version", "versions"), Count(groups.Count, "titre", "titres", "title", "titles"));
        ServerSearchStatus.Text = L($"{versions} pour « {query} », regroupées en {titles}. La meilleure de chacun en premier.", $"{versions} for “{query}”, grouped into {titles}. The best of each comes first.");
        var views = groups.Select(group => (Group: group, View: ServerGroupView(searchId, group))).ToList();
        foreach (var (_, view) in views) ServerResults.Children.Add(view);
        _ = MarkOwnedAsync(views);
    }

    /// <summary>
    /// « Déjà dans ta bibliothèque » under a title Jellyfin has (OwnedTitles), so that it is not downloaded twice: Jellyfin
    /// asked once per title found, the episodes of a series once, after the results show.
    /// </summary>
    private async Task MarkOwnedAsync(List<(ReleaseGroup Group, Border View)> views)
    {
        if (_client is not { } client || _demo) return;
        var ct = _connectionLifetime.Token;
        await Task.WhenAll(OwnedTitles.Lookups(views.Select(x => x.Group)).Select(async lookup =>
        {
            var mine = views.Where(x => OwnedTitles.LookupKey(x.Group) == lookup.Key).ToList();
            List<MediaItem> items, episodes = [];
            try
            {
                // Without what was just sent to the Recycle Bin: Jellyfin lists it until its next scan, and it can be downloaded again.
                items = _catalog.WithoutTrashed(await OwnedTitles.FindAsync(lookup.Title, [.. mine.Select(x => x.Group)], async text => (await client.OwnedAsync(text, ct)).Items));
                if (!lookup.Film && OwnedTitles.Line(mine[0].Group, items)?.ItemId is { } series && mine.Any(x => !x.Group.Release.Absolute))
                    episodes = _catalog.WithoutTrashed((await client.OwnedEpisodesAsync(series, ct)).Items);
            }
            catch (Exception ex) when (IsExpected(ex)) { return; } // Nothing said rather than a guess.
            foreach (var (group, view) in mine)
            {
                if (!ServerResults.Children.Contains(view) || view.Child is not StackPanel panel || panel.Children[0] is not SpreadRow head || head.Children.Count > 1 || OwnedTitles.Line(group, items, episodes) is not { } line) continue;
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                content.Children.Add(new Icon { Kind = line.Owned ? "check" : "info", Width = 14, Height = 14, Margin = new Thickness(0, 0, 6, 0) });
                content.Children.Add(new TextBlock { Text = line.Text, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
                content.Children.Add(new Icon { Kind = "next", Width = 12, Height = 12, Opacity = 0.7, Margin = new Thickness(6, 0, 0, 0) });
                // The wash of the hover around it, its words where the line's are: at the right end, or under the name.
                var button = new Button { Style = (Style)FindResource("Quiet"), Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(-6, -2, -6, -2), Content = content, Foreground = Palette.Get(line.Owned ? "Warning" : "TextSecondary") };
                AutomationProperties.SetName(button, L($"{line.Text} : ouvrir « {group.Title} »", $"{line.Text}: open “{group.Title}”"));
                var id = line.ItemId;
                button.Click += async (_, _) => await OpenTorLinkItemAsync(id);
                head.Children.Add(button);
            }
        }));
    }

    /// <summary>
    /// A title found, tight (maquette C of the small window, 2026-11-14; the same card in a large one): one line with its name,
    /// its episode or season and its kind (« dans ta bibliothèque » at the right end, or under it when it does not fit), then
    /// its best release on two lines, « +N » beside its button for the others.
    /// </summary>
    private Border ServerGroupView(string searchId, ReleaseGroup group)
    {
        var panel = new StackPanel();
        // Right-docked from the outside in: the kind, then the episode, then the name that fills what is left (cut short).
        var name = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        if (RemoteLines.KindLabel(group.Category) is { Length: > 0 } kind)
        {
            var tag = new TextBlock { Text = kind, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("Muted"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(tag, Dock.Right); name.Children.Add(tag);
        }
        if (group.Label.Length > 0)
        {
            var episode = new Border { CornerRadius = Palette.Small, Background = Palette.Get("Raised"), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = group.Label, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("TextBody") } };
            DockPanel.SetDock(episode, Dock.Right); name.Children.Add(episode);
        }
        name.Children.Add(SlidingText.Wrap(new TextBlock { Text = group.Title, FontSize = 16, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = group.Title }));
        var head = new SpreadRow { MinHeight = 22 };
        head.Children.Add(name);
        panel.Children.Add(head);
        Button? toggle = null;
        StackPanel? others = null;
        if (group.Others.Count > 0)
        {
            others = new StackPanel { Visibility = Visibility.Collapsed };
            foreach (var entry in group.Others) others.Children.Add(ServerReleaseView(searchId, entry, best: false, more: null));
            var more = Count(group.Others.Count, "autre version", "autres versions", "other version", "other versions");
            var chevron = new Icon { Kind = "down", Width = 13, Height = 13, Margin = new Thickness(5, 0, 0, 0) };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock { Text = "+" + group.Others.Count.ToString(Lang.Culture), FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            content.Children.Add(chevron);
            string Closed() => L($"{more} {Elision.De(group.Title)}", $"{more} of {group.Title}");
            toggle = new Button { Style = (Style)FindResource("Quiet"), Padding = new Thickness(7, 5, 7, 5), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Content = content, Foreground = Palette.Get("TextBody"), ToolTip = more };
            AutomationProperties.SetName(toggle, Closed());
            var shown = others;
            toggle.Click += (_, _) =>
            {
                var open = shown.Visibility != Visibility.Visible;
                shown.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                chevron.Kind = open ? "up" : "down";
                var said = open ? L("Masquer les autres versions", "Hide the other versions") : more;
                toggle.ToolTip = said;
                AutomationProperties.SetName(toggle, open ? said : Closed());
            };
        }
        panel.Children.Add(ServerReleaseView(searchId, group.Best, best: !ReleaseRanking.Dead(group.Best), more: toggle, watch: WatchButton(searchId, group)));
        if (others is not null) panel.Children.Add(others);
        var card = SlidingText.Zone(new Border { Background = Palette.Get("Surface"), CornerRadius = Palette.Card, Padding = new Thickness(16, 11, 14, 11), Margin = new Thickness(0, 0, 0, 8), Child = panel });
        AutomationProperties.SetName(card, string.Join(" · ", new[] { group.Title, group.Label, RemoteLines.KindLabel(group.Category) }.Where(x => x.Length > 0)));
        return card;
    }

    /// <summary>
    /// A release on two lines: its quality (« Best pick » beside the best), then its size, sources and site before its full
    /// name cut on one line; « +N » (the title's other versions) and its button at the right end.
    /// </summary>
    private FrameworkElement ServerReleaseView(string searchId, RankedRelease entry, bool best, Button? more, Button? watch = null)
    {
        var hit = entry.Hit;
        var grid = new Grid { Margin = new Thickness(0, 5, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        // « Best pick » goes under the quality rather than cutting it short (the smallest window, the queue beside the results).
        var quality = new WrapPanel();
        Border? pick = null;
        if (best)
        {
            pick = new Border { CornerRadius = Palette.Small, Background = Palette.Get("Accent"), Padding = new Thickness(7, 1, 7, 2), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = L("Meilleur choix", "Best pick"), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Palette.Get("OnAccent") } };
        }
        quality.Children.Add(new TextBlock { Margin = new Thickness(0, 0, 10, 0), Text = ReleaseRanking.QualityLine(entry.Release) is { Length: > 0 } line ? line : L("Qualité non précisée", "Quality not given"), FontSize = 14, FontWeight = best ? FontWeights.Bold : FontWeights.SemiBold, Foreground = Palette.Get(best ? "Text" : "TextBody"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        if (pick is not null) quality.Children.Add(pick);
        text.Children.Add(quality);
        var facts = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
        var said = new TextBlock { Text = RemoteLines.Hit(hit), FontSize = 12, Foreground = Palette.Get("TextSecondary"), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(said, Dock.Left); facts.Children.Add(said);
        facts.Children.Add(new TextBlock { Text = hit.Name, FontSize = 11, Foreground = Palette.Get("Faint"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = hit.Name });
        text.Children.Add(facts);
        if (ReleaseRanking.Warning(entry) is { Length: > 0 } caution)
            text.Children.Add(new TextBlock { Text = caution, FontSize = 12, Foreground = Palette.Get("WarningText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
        grid.Children.Add(text);
        if (more is not null) { Grid.SetColumn(more, 1); grid.Children.Add(more); }
        var key = searchId + "/" + hit.Id;
        var button = new Button { Style = (Style)FindResource(best ? "Primary" : "Quiet"), Padding = new Thickness(14, 0, 14, 0), Height = 36, MinWidth = 118, VerticalAlignment = VerticalAlignment.Center };
        if (!best) button.Background = Palette.Get("Raised");
        ShowSendState(button, _serverSent.Contains(key), best);
        AutomationProperties.SetName(button, _upgrade is null ? L($"Télécharger {hit.Name}", $"Download {hit.Name}") : L($"Remplacer par {hit.Name}", $"Replace with {hit.Name}"));
        button.Click += async (_, _) => await SendServerHitAsync(searchId, hit, button, best);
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
        return new Border { BorderBrush = Palette.Get("Line"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 8, 0, 0), Margin = new Thickness(0, 8, 0, 0), Child = grid };
    }

    /// <summary>
    /// « Watch now » beside « Download » (maquette A, 2026-12-04): a film or one episode that has versions to try, when Mira
    /// with qBittorrent on the PC of Jellyfin takes it; never to replace a title, never a pack from a search by name.
    /// </summary>
    private Button? WatchButton(string searchId, ReleaseGroup group)
    {
        if (_upgrade is not null || group.Pack || !WatchNowAvailable || WatchNow.Candidates(group).Count == 0) return null;
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new Icon { Kind = "play", Width = 14, Height = 14, Margin = new Thickness(0, 0, 7, 0), Foreground = Palette.Get("TextBody") });
        content.Children.Add(new TextBlock { Text = WatchNow.Button, FontSize = 13, FontWeight = FontWeights.SemiBold });
        var button = new Button { Style = (Style)FindResource("Quiet"), Padding = new Thickness(14, 0, 14, 0), Height = 36, MinWidth = 118, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Background = Palette.Get("Raised"), Content = content };
        AutomationProperties.SetName(button, $"{WatchNow.Button} : {group.Title} {group.Label}".Trim());
        button.Click += async (_, _) => await WatchGroupAsync(searchId, group);
        return button;
    }

    private static void ShortenWatch(Button button, bool thin)
    {
        if (button.Content is not StackPanel content || content.Children[0] is not Icon icon || content.Children[1] is not TextBlock words || words.Visibility == Visibility.Collapsed == thin) return;
        words.Visibility = thin ? Visibility.Collapsed : Visibility.Visible; icon.Margin = new Thickness(0, 0, thin ? 0 : 7, 0);
        button.Padding = new Thickness(thin ? 0 : 14, 0, thin ? 0 : 14, 0); button.MinWidth = thin ? 36 : 118; button.ToolTip = thin ? WatchNow.Button : null;
    }

    private void ShowSendState(Button button, bool sent, bool best)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        var replace = _upgrade is not null;
        content.Children.Add(new Icon { Kind = sent ? "check" : replace ? "sparkle" : "download", Width = 15, Height = 15, Margin = new Thickness(0, 0, 7, 0), Foreground = Palette.Get(best && !sent ? "OnAccent" : "TextBody") });
        content.Children.Add(new TextBlock { Text = sent ? replace ? L("Demandé", "Requested") : L("Envoyé", "Sent") : replace ? L("Remplacer", "Replace") : L("Télécharger", "Download"), FontSize = 13, FontWeight = FontWeights.SemiBold });
        button.Content = content; button.IsEnabled = !sent;
    }

    private async Task SendServerHitAsync(string searchId, RelayHit hit, Button button, bool best)
    {
        var client = _client;
        if (client is null && !_serverLocal) return;
        // One better version at a time: the second would only replace the first.
        if (_upgrade is not null && _upgradeSent) { SetNotice(L("Une meilleure version de ce titre est déjà demandée : elle est dans la file.", "A better version of this title is already requested: it’s in the queue.")); return; }
        var replace = _upgrade?.Id;
        button.IsEnabled = false;
        try
        {
            if (!_serverLocal) await client!.TorLinkRequestAsync(searchId, hit, _connectionLifetime.Token, replace);
            else if (!_localMagnets.TryGetValue(searchId + "/" + hit.Id, out var magnet)) { button.IsEnabled = true; SetNotice(L("Ce résultat n’est plus là : relance la recherche.", "This result is gone: search again.")); return; }
            else if (replace is not null && (RemoteDownloads.InfoHash(magnet) is not { } hash ? L("Ce n’est pas un lien magnet.", "That’s not a magnet link.") : await ExpectReplacementAsync(hash, replace, _torlinkLifetime.Token)) is { } refusal)
            { button.IsEnabled = true; SetNotice(refusal); return; }
            else if (await DownloadHereAsync(magnet, replace is null ? MediaPlanner.HintOf(_localKinds.GetValueOrDefault(searchId + "/" + hit.Id)) : null) is { } refused) { button.IsEnabled = true; SetNotice(refused); return; }
            _serverSent.Add(searchId + "/" + hit.Id); ShowSendState(button, sent: true, best);
            if (replace is not null) _upgradeSent = true;
            await SentToServerAsync(replace is not null);
        }
        catch (Exception ex) when (IsExpected(ex)) { button.IsEnabled = true; SetNotice(ServerError(ex)); }
    }

    /// <summary>
    /// Its row, with its progress, is at the top of the queue beside the results, where the list goes back to; over the whole
    /// page (nothing was coming as the search started), its button says « Sent » and the queue's summary shows over the
    /// results. A notice only for what neither shows: a better version replacing the old one, a request kept until Mira
    /// opens on the server PC.
    /// </summary>
    private async Task SentToServerAsync(bool replacing = false)
    {
        if (replacing) SetNotice(L("Demandé : la nouvelle version prendra la place de l’ancienne une fois téléchargée et vérifiée.", "Requested: the new version will take the old one’s place once downloaded and checked."));
        else if (!_serverLocal && !_serverReady) SetNotice(L("Demande gardée : le PC serveur la fera dès que Mira y sera ouvert.", "Request kept: the server PC will do it as soon as Mira is open there."));
        SmoothScroll.Jump(_serverSearchShown ? ServerQueueScroll : ServerRestScroll);
        // Jellyfin told of it at once: « Play » on its row was refused until the next visit, up to 8 seconds later.
        if (_serverLocal) VisitRelaySoon();
        await LoadServerDownloadsAsync();
    }

    // ---- A magnet link --------------------------------------------------------------------------------

    private void ServerMagnet_Click(object sender, RoutedEventArgs e)
    {
        // A link on the clipboard: its window at once (« Coller un lien magnet », MainWindow.MagnetLink.cs).
        if (OpenClipboardLink()) return;
        ServerMagnetRow.Visibility = Visibility.Visible; ServerMagnetError.Visibility = Visibility.Collapsed;
        _ = Dispatcher.BeginInvoke(() => ServerMagnetBox.Focus(), DispatcherPriority.Input);
    }
    private void ServerMagnetClose_Click(object sender, RoutedEventArgs e) { CloseServerMagnet(); MagnetReturn().Focus(); }
    private void CloseServerMagnet()
    {
        ServerMagnetRow.Visibility = ServerMagnetError.Visibility = Visibility.Collapsed;
        ServerMagnetBox.Clear(); ServerMagnetSend.IsEnabled = true;
    }
    private void ServerMagnet_Changed(object sender, TextChangedEventArgs e)
    {
        ServerMagnetPlaceholder.Visibility = ServerMagnetBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ServerMagnetError.Visibility = Visibility.Collapsed;
    }
    private void ServerMagnet_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; SendServerMagnet(); }
        else if (e.Key == Key.Escape) { e.Handled = true; CloseServerMagnet(); MagnetReturn().Focus(); }
    }
    private void ServerMagnetSend_Click(object sender, RoutedEventArgs e) => SendServerMagnet();

    private void SendServerMagnet()
    {
        var client = _client;
        if ((client is null && !_serverLocal) || !ServerMagnetSend.IsEnabled) return;
        var magnet = ServerMagnetBox.Text.Trim();
        if (RemoteDownloads.InfoHash(magnet) is null || magnet.Length > RemoteDownloads.MaxMagnet) { ShowMagnetError(MagnetLinks.NotMagnet); ServerMagnetBox.Focus(); return; }
        // Its window says what it holds and what to download of it.
        OpenLinkWindow(magnet);
    }
    private void ShowMagnetError(string text) { ServerMagnetError.Text = text; ServerMagnetError.Visibility = Visibility.Visible; }
}
