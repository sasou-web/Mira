using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Mira.Core;
using Mira.Core.Tailscale;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow : Window
{
    private readonly LocalProfile _profile;
    private PlayerSettings _settings;
    private JellyfinClient? _client;
    private LibraryStore? _store;
    private SyncService? _sync;
    private ImageCache? _images;
    private MetadataCache? _metadata;
    /// <summary>The room titles take on the server, kept for the pages (TitleStorage).</summary>
    private TitleSizes? _sizes;
    private bool _keyboardNavigation;
    private CancellationTokenSource _connectionLifetime = new();
    private CancellationTokenSource? _browseCancellation;
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _externalRefresh = new() { Interval = TimeSpan.FromMilliseconds(600) };
    /// <summary>Checks every 45 s whether the page needs a refresh Jellyfin's WebSocket did not ask for (see Cadence.RefreshDue).</summary>
    private readonly DispatcherTimer _fallbackRefresh = new() { Interval = Cadence.RefreshUnheard };
    /// <summary>Jellyfin's WebSocket is open: library changes are heard as they happen.</summary>
    private bool _listening;
    /// <summary>When the last refresh that reached Jellyfin started.</summary>
    private DateTimeOffset _lastRefresh = DateTimeOffset.MinValue;
    /// <summary>When a refresh last failed to reach Jellyfin; null once one reaches it again (see SyncStatus).</summary>
    private DateTimeOffset? _offlineSince;
    /// <summary>The error Jellyfin answered the last refresh with: a background refresh does not say it again.</summary>
    private string? _refreshErrorSaid;
    /// <summary>The list shown and what Jellyfin gave for it, « Continuer à regarder » included.</summary>
    private readonly Catalog _catalog = new();
    private List<MediaItem> _episodes = [];
    private MediaItem? _hero, _detail;
    private bool _demo, _initializing = true;
    private bool _startupComplete;
    private int _viewVersion, _detailVersion;
    private string? _testMedia;
    private readonly string[] _args;
    /// <summary>The Jellyfin answered inside Mira of --smooth-check (<c>StandInJellyfin</c>); null otherwise: the network.</summary>
    private System.Net.Http.HttpMessageHandler? ServerHandler { get; set; }
    private static Brush Brush(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

    public MainWindow(string[] args)
    {
        StartTimes.Mark(StartupTimeline.Constructor, DateTimeOffset.Now);
        _args = args;
        var dataArg = Array.IndexOf(args, "--data");
        _profile = new LocalProfile(dataArg >= 0 && dataArg + 1 < args.Length ? args[dataArg + 1] : null);
        _settings = _profile.LoadSettings(); _settings.Discord.Upgrade();
        Motion.Reduced = _settings.ReduceMotion; Motion.FollowsWindows = !ValidationRun; Spoilers.On = _settings.HideSpoilers;
        SlidingText.Quiet = () => PageScrolling;
        // Before the pages load: they read these colours once.
        FollowHighContrast(); _textScale = TextScale();
        InitializeComponent();
        StartTimes.Mark(StartupTimeline.Interface, DateTimeOffset.Now);
        AddHandler(PreviewMouseDownEvent, new MouseButtonEventHandler(Window_PreviewMouseDownSwallowed), true);
        KeepFootOut(GuideNavigationScroll, GuideFoot);
        LoginOverlay.SizeChanged += LoginOverlay_SizeChanged;
        LoginOverlay.IsVisibleChanged += (_, _) => { if (LoginOverlay.IsVisible) Dispatcher.BeginInvoke(ComposeLoginBackdrop, DispatcherPriority.Loaded); };
        // Nothing is asked for a page under the player: back on it, even with the player shrunk, what comes is followed again.
        DetailOverlay.IsVisibleChanged += (_, _) => { if (DetailOverlay.IsVisible) WatchMissing(); };
        Views.PasswordReveal.Attach(PasswordBox, PasswordBoxPlain, PasswordBoxEye, PasswordBoxEyeIcon, PasswordBoxCaps);
        Views.PasswordReveal.Attach(SetupPasswordBox, SetupPasswordBoxPlain, SetupPasswordBoxEye, SetupPasswordBoxEyeIcon, SetupPasswordBoxCaps);
        // After InitializeComponent: the XAML's 1480 × 930 would otherwise replace the size chosen here.
        FitToScreen();
        InitializeFilters();
        InitializePreview();
        InitializePlayerControls();
#if MIRA_VALIDATION
        InitializePlayerProbe();
#endif
        InitializeWindowsIntegration();
        InitializeTorLink();
        InitializeUpdates();
        InitializePower();
        InitializeHeroClock();
        InitializeSnapLayouts(); InitializeSideways();
        InitializeSmoothness(); InitializeRail();
        InitializeCouch(); WatchReminders();
        // Windows' text size is read again each time Mira comes back to the front: changed in Settings meanwhile.
        Activated += (_, _) =>
        {
            UpdateHeroClock(); _textScale = TextScale(); if (UpdateZoom()) FitPages();
            // Jellyfin did not say whether Downloads can work for this account: asked again, at most once a minute.
            if (_client is { } client && !ReferenceEquals(_downloadsKnownFor, client) && DateTimeOffset.UtcNow - _downloadsAskedAt > TimeSpan.FromMinutes(1)) _ = OfferDownloadsAsync();
        }; Deactivated += (_, _) => { UpdateHeroClock(); ClosePreview(); CloseFamilyMenu(); CloseMissingMenu(); CloseAnimeMenu(); Accessible.SetFocusRingShown(this, false); };
        // Windows' animation effects turned on or off: the banner's rotation follows at once.
        SystemParameters.StaticPropertyChanged += (_, e) => { if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation)) UpdateHeroClock(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Tab) { _keyboardNavigation = true; Accessible.SetFocusRingShown(this, true); } };
        LibraryScroll.PreviewKeyDown += (_, e) => { if (_homeGroupKeys.Ignores(e.Key is Key.Enter or Key.Space, Environment.TickCount64)) e.Handled = true; };
        PreviewMouseDown += (_, e) =>
        {
            _keyboardNavigation = false; Accessible.UseController(false);
            // The banner paused for keyboard focus resumes once the mouse is used again.
            if (Hero.IsKeyboardFocusWithin || ResumeSection.IsKeyboardFocusWithin) UpdateHeroClock();
            // The mouse's "back" side button steps back like Escape.
            if (e.ChangedButton == MouseButton.XButton1 && GoBack()) e.Handled = true;
            else FoldFiltersOnPress(e);
        };
        _noticeTimer.Tick += NoticeTick;
        StateChanged += (_, _) =>
        {
            UpdateMaximizeButtons();
            // Minimized: the artwork kept for reuse goes (what is on the page stays), and comes back from the disk.
            if (WindowState == WindowState.Minimized) _images?.ReleaseMemory();
            ShownAgain();
        };
        IsVisibleChanged += (_, _) => ShownAgain();
        // The grid's shape from its width (PosterLayout), its cards for the rows near the screen once it is laid out.
        PosterCards.Shape = PosterLayout; PosterCards.ShapeChanged += GridShapeChanged;
        PosterCards.IsVisibleChanged += (_, _) => { GridShapeChanged(); ScheduleVisibleArtwork(); };
        DpiChanged += (_, _) => { if (_images is { } cache) FitArtwork(cache); };
        LocationChanged += (_, _) => TrackNormalCorner(); SizeChanged += (_, _) => TrackNormalCorner();
        _searchTimer.Tick += async (_, _) => { _searchTimer.Stop(); await RefreshAsync(); };
        _externalRefresh.Tick += async (_, _) =>
        {
            _externalRefresh.Stop();
            // A library change may be a title TorLink just brought in.
            _ = CheckTorLinkAvailabilityAsync();
            EpisodesMayHaveArrived();
            // Out of sight (in the tray, minimized, started at sign-in): refreshed once, when shown again (HiddenRefresh).
            if (!_playing && !_demo && !InParty && _hiddenRefresh.Changed(OutOfSight)) await RefreshChangedAsync();
        };
        _fallbackRefresh.Tick += async (_, _) =>
        {
            // Offline, the page on screen tries again behind another app too (the Dell's kiosk in front): « Offline » lifts as Jellyfin answers.
            if (!_demo && !_playing && OwnClient is not null && (IsActive || _offlineSince is not null && !OutOfSight) && Cadence.RefreshDue(_listening, _lastRefresh, DateTimeOffset.UtcNow)) await RefreshAsync(quiet: true);
        };
        _playerTimer.Tick += PlayerTick;
        InitializeEpisodeNotices(); InitializeTogether(); InitializeChoices(); WatchSettingChanges();
        VolumeSlider.Value = VolumeBoost.Clamp(_settings.Volume); ShowVolumeLevel();
        var testArg = Array.IndexOf(args, "--test-media");
        if (testArg >= 0 && testArg + 1 < args.Length) _testMedia = args[testArg + 1];
        Loaded += OnLoaded;
        _initializing = false;
    }
    /// <summary>Validation runs set their own sizes, off screen: nothing is remembered from them.</summary>
    private bool ValidationRun => _args.Any(x => x is "--visual-check" or "--player-check" or "--public-gallery" or "--windows-check" or "--torlink-check" or "--server-check" or "--together-check" or "--together-member" or "--tailnet-check" or "--smooth-check" or "--start-check" or "--ui-audit" or "--offscreen");
    /// <summary>
    /// The size the window had when Mira last closed, or the default one (1480 × 930), kept within the screen it opens
    /// on, with that screen's scale: a 1080p screen at 125 % has about 1536 × 826 usable, at 150 % about 1280 × 688 (see
    /// <see cref="ScreenFit"/>). Where it was when that screen is still there, otherwise centred on the screen of the
    /// pointer; maximized only when it was maximized on closing.
    /// </summary>
    private void FitToScreen()
    {
        if (ValidationRun) return;
        var size = _settings.WindowWidth > 0 && _settings.WindowHeight > 0 ? new ScreenFit.Extent(_settings.WindowWidth, _settings.WindowHeight) : new(Width, Height);
        var remembered = _settings.WindowX is { } x && _settings.WindowY is { } y ? (x, y) : ((double X, double Y)?)null;
        if (ScreenFit.Place(size, new(MinWidth, MinHeight), Screens.All(), remembered, Screens.Pointer()) is not { } placement) return;
        var fit = placement.Fit;
        (MinWidth, MinHeight, Width, Height) = (fit.Minimum.Width, fit.Minimum.Height, fit.Size.Width, fit.Size.Height);
        // Placed in device pixels once the window exists, before it shows. Maximized afterwards: WPF applies it on showing,
        // on the screen the window is then on (set before, the window would be created maximized wherever Windows puts it).
        WindowStartupLocation = WindowStartupLocation.Manual;
        // Started at sign-in: by the clock, the window off every screen and out of the taskbar, placed when first shown (MainWindow.SignIn.cs).
        if (AtSignIn) { (_placementLater, ShowActivated, ShowInTaskbar, Left, Top) = (placement, false, false, -30000, -30000); return; }
        SourceInitialized += (_, _) =>
        {
            Screens.Move(new System.Windows.Interop.WindowInteropHelper(this).Handle, placement.Window);
            if (_settings.WindowMaximized) WindowState = WindowState.Maximized;
        };
    }
    /// <summary>Where the window was last seen neither maximized, minimized nor fullscreen (device pixels).</summary>
    private (double X, double Y)? _normalCorner;
    private void TrackNormalCorner()
    {
        if (ValidationRun || _fullscreenWindow is { Active: true } || !IsVisible) return;
        if (Screens.NormalCorner(new System.Windows.Interop.WindowInteropHelper(this).Handle) is { } corner) _normalCorner = corner;
    }
    /// <summary>The window as the person left it; fullscreen and the mini-player are passing states, not a size to reopen at.</summary>
    private void RememberWindow()
    {
        if (ValidationRun || _fullscreen || _couchScreen || _miniPlayer || _placementLater is not null) return;
        var maximized = WindowState == WindowState.Maximized || WindowState == WindowState.Minimized && _lastVisibleState == WindowState.Maximized;
        var bounds = WindowState == WindowState.Normal ? new Size(ActualWidth, ActualHeight) : RestoreBounds.Size;
        // Maximized or minimized, RestoreBounds is the size it returns to.
        if (bounds.IsEmpty || !(bounds.Width > 0 && bounds.Height > 0) || !double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height)) return;
        (_settings.WindowWidth, _settings.WindowHeight, _settings.WindowMaximized) = (Math.Round(bounds.Width), Math.Round(bounds.Height), maximized);
        TrackNormalCorner();
        if (_normalCorner is { } corner) (_settings.WindowX, _settings.WindowY) = corner;
    }
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        StartTimes.Mark(StartupTimeline.Loaded, DateTimeOffset.Now);
        // The saved account's library cache opened and read meanwhile, its Home drawn as soon as its opening comes.
        if (!ValidationRun && !_args.Contains("--demo") && _profile.LoadConnection() is { } saved) OpenStoreAhead(saved);
        // Signed in to « Tailscale intégré » before: its node starts first, Jellyfin may be reached through it.
        await StartTailnetWithMiraAsync();
        if (!ValidationRun) WatchNetwork();
        async Task OpenAccountAsync()
        {
            if (_args.Contains("--demo")) await ShowDemoAsync();
            // In a home: « Who's watching? » before anything of an account (the profile chosen opens its session).
            else if (await OpenHomeAtStartAsync()) { }
            // A friend's invite waiting to be let in, or a friend's session: its node first.
            else if (await OpenFriendAtStartAsync()) { }
            else if (_profile.LoadConnection() is { } connection) await ActivateConnectionAsync(connection);
            else { LoginOverlay.Visibility = Visibility.Visible; _ = RefreshTorLinkLibrariesAsync(); if (_invite is not null) _ = OfferInviteAsync(); else FindServer(); }
        }
        // The checks wait for the whole opening, as they always did; a person never waits on the network for the window.
        var opening = OpenAccountAsync();
        if (ValidationRun) await opening; else await ShownWithinAsync(opening);
        RenderTailnet(); _ = ReadTailscaleAppAsync();
        await RevealStartupAsync();
        StartCouch();
#if MIRA_VALIDATION
        if (await RunRequestedCheckAsync()) return;
#endif
        _fallbackRefresh.Start();
        StartKeepingAwake(); StartPlaybackFirst(); StartLiveAgent(); _ = ReadRemotePlaybackAsync();
        StartGpuRecheck();
        StartJellyfinCare();
        _ = RefreshEngineAsync();
        ShowStartupScreen();
        _ = NoticeStaleRuleAsync();
        _ = NoticeTailscaleExpiryAsync();
        _ = KeepMiraWebCurrentAsync();
        _ = WatchMiraWebAsync();
        // Once, after the first refresh, which would otherwise hide it at once, and beside what the start already said
        // (a cache recreated, an update that failed, Jellyfin offline) rather than in its place.
        if (!ValidationRun && !AtSignIn) { NoteSlowStart(); SayLastTrouble(); }
        if (_profile.SettingsUnreadable) AddNotice(L("Tes réglages étaient illisibles : Mira est reparti des réglages par défaut.", "Your settings couldn’t be read: Mira started over from the default settings.") + (_profile.SettingsCopy is { } copy ? L($" L’ancien fichier est gardé sous le nom {Path.GetFileName(copy)}.", $" The old file is kept as {Path.GetFileName(copy)}.") : ""));
        if (_testMedia is not null && _args.Contains("--autoplay")) await PlayAsync(DemoLibrary.Items()[0]);
    }
    /// <summary>
    /// How long the black of the start waits for the account's first screen. Its Jellyfin, a friend's node or a home's
    /// were awaited before the window showed anything: a Jellyfin that did not answer held the black for its 12 s limit,
    /// a friend's node off the tailnet for up to 45 s more (« Mira takes ages to start », 2026-12-01).
    /// </summary>
    internal static readonly TimeSpan StartupWait = TimeSpan.FromSeconds(3);
    /// <summary>
    /// Waits for <paramref name="opening"/> at most <see cref="StartupWait"/>: past it, the window shows its library
    /// loading and the opening goes on behind it. True when it was done in time.
    /// </summary>
    private async Task<bool> ShownWithinAsync(Task opening)
    {
        if (await Task.WhenAny(opening, Task.Delay(StartupWait)) == opening) { await opening; return true; }
        // Nothing of an account on screen yet (a friend's node still joining): the library's loading state, never an empty page.
        if (_client is null && LoginOverlay.Visibility != Visibility.Visible && FamilyOverlay.Visibility != Visibility.Visible) { _catalog.Loading = true; RenderLibrary(); }
        // Its errors are its own: an unexpected one is written to errors.log, as any task's (App.xaml.cs).
        _ = opening.ContinueWith(done => ErrorLog.Append(AppFiles.ProfileDirectory, done.Exception!.GetBaseException()), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        return false;
    }
    private Task? _startupRevealTask, _detailRehearsed;
    private Task RevealStartupAsync() => _startupRevealTask ??= RevealStartupCoreAsync();
    private async Task RevealStartupCoreAsync()
    {
        // Warm only the first screen. A slow/offline image must never lock navigation.
        await Dispatcher.InvokeAsync(LoadVisibleArtwork, DispatcherPriority.Loaded);
        var artwork = PosterCards.Children.OfType<MediaCard>().Take(8)
            .Concat(ResumeCards.Children.OfType<MediaCard>().Take(5)).Select(x => x.ImageReady).Append(_heroReady);
        try { await Task.WhenAll(artwork).WaitAsync(TimeSpan.FromMilliseconds(900)); }
        catch (TimeoutException) { }
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        // The mark winks where it is as the black lifts (MainWindow.Opening.cs), or the veil fades.
        StartTimes.Mark(StartupTimeline.Lifting, DateTimeOffset.Now);
        await OpenAsync();
        StartTimes.Mark(StartupTimeline.Lifted, DateTimeOffset.Now);
        _detailRehearsed = RehearseDetailAsync();
        _startupComplete = true; FrameProbe.Note($"frame probe on: render tier {System.Windows.Media.RenderCapability.Tier >> 16}, reduced motion {Motion.Reduced}, opening {_openingReport}; {StartTimes}");
    }
    // The fictional catalogue of the checks and of the gallery (--demo): the app itself offers no demo.
    private async Task ShowDemoAsync()
    {
        await DisconnectServicesAsync();
        _demo = true; LoginOverlay.Visibility = Visibility.Collapsed; DemoBadge.Visibility = Visibility.Visible;
        AccountLine.Title = L("Mode démonstration", "Demo mode"); SyncLabel.Text = L("○  Données fictives · rien n’est envoyé", "○  Made-up data · nothing is sent");
        AvatarLetter.Text = "M"; SetPhoto(null);
        LibrariesPanel.Children.Clear(); _librariesShown = null; AddLibraryButton(L("Films & séries", "Movies & shows"), null);
        _catalog.View = "home"; _catalog.ParentId = null; SearchBox.Text = "";
        PopulateFilters(new CatalogFilters { Genres = DemoLibrary.Items().SelectMany(x => x.Genres).Distinct().ToArray(), Years = DemoLibrary.Items().Select(x => x.ProductionYear ?? 0).Where(x => x > 0).Distinct().ToArray() });
        RenderDemo();
        // Without Jellyfin, only folders chosen in Réglages → TorLink receive downloads.
        _ = RefreshTorLinkLibrariesAsync();
    }
    private void Login_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !ConnectButton.IsEnabled) return;
        e.Handled = true; Connect_Click(ConnectButton, new());
    }
    /// <summary>The http:// address on the Internet whose warning was shown: the next click on it signs in anyway.</summary>
    private string? _warnedPlainHttp;
    private void ServerBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ServerTyped();
        // Another address is another question: the warning given for the previous one no longer answers it.
        if (_warnedPlainHttp is null || !ConnectButton.IsEnabled || ServerBox.Text == _warnedPlainHttp) return;
        _warnedPlainHttp = null; ConnectText.Text = L("Se connecter", "Sign in"); LoginError.Text = "";
    }
    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        ConnectButton.IsEnabled = false; ConnectText.Text = L("Connexion…", "Signing in…"); LoginError.Text = "";
        JellyfinClient? client = null;
        try
        {
            if (string.IsNullOrWhiteSpace(UsernameBox.Text)) throw new UserInputException(L("Indique ton nom d’utilisateur Jellyfin.", "Enter your Jellyfin username."));
            // "192.168.1.20", "nas:8096" or the address of Jellyfin's web page: find the server before sending the password.
            ConnectText.Text = L("Recherche du serveur…", "Looking for the server…");
            // No address yet: the one the search is finding.
            if (ServerBox.Text.Trim().Length == 0) await _loginSearch;
            // A server on Tailscale, and nothing here to reach it: said at once, rather than after every address timed out.
            if (OnTailnet(ServerBox.Text) && TailnetOffered)
            {
                await ReadTailscaleAppAsync();
                if (!_tailscaleAppHere && !_settings.Tailnet && _tailnet?.SigningIn != true) { LoginError.Text = L("Ce serveur est sur Tailscale : connecte d’abord Tailscale intégré, juste au-dessus, ou installe l’app Tailscale.", "This server is on Tailscale: first sign in to Built-in Tailscale, just above, or install the Tailscale app."); return; }
            }
            var server = await ServerAddress.DiscoverAsync(ServerBox.Text);
            ServerBox.Text = server.Address;
            if (server.Address != _warnedPlainHttp && await ServerAddress.ExposesPasswordAsync(server.Address)) { _warnedPlainHttp = server.Address; LoginError.Text = ServerAddress.PlainHttpWarning; return; }
            ConnectText.Text = L("Connexion…", "Signing in…");
            client = new JellyfinClient(new(server.Address, "", UsernameBox.Text.Trim(), "", _profile.DeviceId));
            var connection = await client.LoginAsync(UsernameBox.Text.Trim(), PasswordBox.Password);
            // Another account or server replaces the saved session: the old one ends on its Jellyfin too, since nothing
            // here could revoke it afterwards. The same account on the same server is replaced by Jellyfin itself.
            var previous = _profile.LoadConnection();
            _profile.SaveConnection(connection); PasswordBox.Clear(); _warnedPlainHttp = null;
            await ActivateConnectionAsync(connection);
            OfferGuide(L("Connecté. Voici l’essentiel.", "Signed in. Here are the essentials."));
            if (previous is not null && (previous.Server != connection.Server || previous.UserId != connection.UserId)) _ = EndReplacedSessionAsync(previous);
        }
        catch (Exception ex) when (IsExpected(ex)) { LoginError.Text = Friendly(ex); }
        finally { client?.Dispose(); ConnectButton.IsEnabled = true; ConnectText.Text = _warnedPlainHttp == ServerBox.Text ? L("Se connecter quand même", "Sign in anyway") : L("Se connecter", "Sign in"); }
    }
    private async Task EndReplacedSessionAsync(Connection previous)
    {
        bool closed;
        using (var old = new JellyfinClient(previous)) closed = await old.LogoutAsync();
        if (!closed) AddNotice(L($"Ton ancienne session ({previous.UserName}) n’a pas pu être fermée sur son serveur Jellyfin : retire ce PC de ses appareils (Tableau de bord, Appareils).", $"Your previous session ({previous.UserName}) couldn’t be closed on its Jellyfin server: remove this PC from its devices (Dashboard, Devices)."));
    }
    private async Task ActivateConnectionAsync(Connection connection)
    {
        var previous = _client?.Connection;
        await DisconnectServicesAsync();
        _demo = false; DemoBadge.Visibility = Visibility.Collapsed;
        var client = _client = new JellyfinClient(connection, ServerHandler);
        // Another server, or the same from elsewhere: its connection is measured again (« Automatique »).
        _speed.Forget();
        LibraryStore store; SyncService sync; KeptHome? kept;
        // Opened (and checked page by page) off the UI thread: a large cache on a slow disk takes a moment. What its Home
        // draws is read with it; at the start, both were begun beside the node's check (OpenStoreAhead).
        var ahead = TakeStoreAhead(connection); var directory = _profile.DirectoryPath;
        try
        {
            (store, kept, sync) = await Task.Run(async () =>
            {
                var (opened, read) = ahead is not null ? await ahead : OpenStore(directory, connection);
                return (opened, read, new SyncService(client, opened));
            });
        }
        // Even a new cache cannot be written (full disk, data folder read-only): no library without it. A damaged one
        // is replaced by LibraryStore itself.
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            if (!ReferenceEquals(_client, client)) { client.Dispose(); return; }
            _client.Dispose(); _client = null;
            ServerBox.Text = connection.Server; UsernameBox.Text = connection.UserName; LoginError.Text = CacheUnavailable;
            LogoutButton.Visibility = Visibility.Visible; BackToLibrary.Visibility = Visibility.Collapsed; ShowSignInForm();
            SignInHeading(); if (LoginOverlay.Visibility != Visibility.Visible) Motion.Reveal(LoginOverlay);
            FocusLogin(); _ = RefreshTorLinkLibrariesAsync(); return;
        }
        // Another account or the demo took over meanwhile: this one stops here.
        if (!ReferenceEquals(_client, client)) { await sync.DisposeAsync(); client.Dispose(); return; }
        _store = store;
        var damaged = _store.DamagedCopy is not null;
        _catalog.Clear(); _pages.Clear(); _episodes = []; _detail = null; _detailTrail.Clear(); _hero = null; _returnToDetail = null; _seasonThumbs.Clear();
        LibrariesPanel.Children.Clear(); DetailOverlay.Visibility = ShelfOverlay.Visibility = Visibility.Collapsed; _shelfBox = null; _returnToShelf = false; _grouping = null; _groupingAsked = null;
        // Nothing of the previous account in the filters while this one's Jellyfin has not answered yet.
        ForgetLibraryChoices();
        // Never leave the previous account's posters on screen while this one loads.
        _catalog.Loading = true; RenderLibrary(); ForgetKeptCards();
        _images = new ImageCache(_client, _profile.DirectoryPath); FitArtwork(_images); _sync = sync;
        _metadata = new MetadataCache(_client); _sizes = new TitleSizes(_client); _heroLoads.Leave();
        _sync.Changed += SyncChanged;
        _connectionLifetime = new(); _pageGenres.Clear(); _pageGenresAsked.Clear(); _listening = false; _lastRefresh = DateTimeOffset.MinValue; _offlineSince = null;
        // --smooth-check's Jellyfin has no WebSocket, and its new episodes would only add requests to what it measures.
        if (!_args.Contains("--visual-check") && !_args.Contains("--smooth-check") && !_args.Contains("--ui-audit")) _ = ListenSafelyAsync(_client, _connectionLifetime.Token, steered: !_demo);
        if (!_args.Contains("--visual-check") && !_args.Contains("--smooth-check") && !_args.Contains("--ui-audit")) { StartEpisodeNotices(); ChoicesChanged(); }
        // Opened from a mira:// link before this account was: asked now.
        if (_invite is not null) _ = OfferInviteAsync();
        _ = LoadOfflineAsync(client);
        if (!_args.Contains("--visual-check") && !_args.Contains("--ui-audit")) _ = MarkLibraryFoldersAsync(client, _connectionLifetime.Token);
        if (!_args.Any(x => x.EndsWith("-check", StringComparison.Ordinal) || x == "--ui-audit")) _ = KeepFunnelOpenAsync(client, _connectionLifetime.Token);
        _ = OfferDownloadsAsync(); ShowDiscoverEntry(); _ = ReadAnimeListsAsync();
        // Through Tailscale when Mira last closed: home again, maybe (full quality).
        if (connection.Home is not null) _ = ComeHomeAsync();
        AccountLine.Title = connection.UserName; AvatarLetter.Text = connection.UserName[..1].ToUpperInvariant(); SetPhoto(null); _ = ShowPhotoAsync();
        AccountLine.About = connection.Server;
        // Another account (signed in from Réglages): its window, drawn for the previous one (its titles to fix, its guest
        // links, its server), closes rather than act on a session that is no longer this PC's. The same account moved
        // to another address keeps it.
        if (previous is not null && (previous.UserId != connection.UserId || (previous.Origin ?? previous.Server) != (connection.Origin ?? connection.Server))
            && (SettingsOverlay.Visibility == Visibility.Visible || GuideOverlay.Visibility == Visibility.Visible))
        {
            if (SettingsOverlay.Visibility == Visibility.Visible) AutoSaveSettings();
            SettingsOverlay.Visibility = GuideOverlay.Visibility = Visibility.Collapsed; ForgetBackdrop(); UpdateNavigation();
        }
        LoginOverlay.Visibility = Visibility.Collapsed; _catalog.View = "home"; _catalog.ParentId = null; SearchBox.Text = "";
        try
        {
            // Read with the cache (null when it could not be): the Home its last refresh drew, whole (MainWindow.KeptHome.cs).
            if (kept is not null && ReferenceEquals(store, _store)) ShowKeptHome(kept);
            // Its libraries, genres and languages come with the first refresh Jellyfin answers (LoadLibraryChoicesAsync),
            // now or once it is back: Mira started before Jellyfin, at sign-in, or with the network still down.
            await RefreshAsync();
        }
        // A client disposed by a sign-out meanwhile fails its request: nothing to say then.
        catch (Exception ex) when (IsExpected(ex) || (!ReferenceEquals(_client, client) && ex is ObjectDisposedException or OperationCanceledException)) { if (ReferenceEquals(_client, client)) SetError(Friendly(ex)); }
        if (!ReferenceEquals(_client, client)) return;
        SyncChanged();
        // Jellyfin answered: Movies and Shows grouped before their first visit (MainWindow.Shelf.cs). Not in the checks that
        // measure the pages or draw them for pictures.
        if (_lastRefresh != DateTimeOffset.MinValue && !_args.Contains("--visual-check") && !_args.Contains("--smooth-check") && !_args.Contains("--ui-audit")) _ = PrefetchGroupingAsync(client);
        // Said once the first refresh is done, which would otherwise hide it at once.
        if (damaged) SetNotice(L("Le cache local de ce compte était illisible : il a été recréé. Les envois de progression qui n’étaient pas encore partis sont perdus.", "This account’s local cache couldn’t be read: it was rebuilt. Progress reports that hadn’t been sent yet are lost."), null, null, sticky: true);
        _ = RefreshTorLinkLibrariesAsync();
    }
    /// <param name="steered">Jellyfin's remote control: this account's own session, never a party's guest (<see cref="Remote"/>).</param>
    private async Task ListenSafelyAsync(JellyfinClient client, CancellationToken ct, bool steered = false)
    {
        void Changed() { _externalRefresh.Stop(); _externalRefresh.Start(); }
        // Open again after a break: what changed meanwhile went unheard.
        void Listening(bool open) => Dispatcher.BeginInvoke(() =>
        {
            if (ct.IsCancellationRequested) return;
            var reopened = open && !_listening && _lastRefresh != DateTimeOffset.MinValue; _listening = open;
            if (reopened) { Changed(); RejoinGroup(client); }
            // Jellyfin answers again (its socket open): « Offline » goes now, not at the next refresh that reaches it, which
            // could be 5 min away (Dell, 2026-12-09, after Jellyfin restarted). The page follows with the refresh above.
            if (open && _offlineSince is not null) { _offlineSince = null; SyncChanged(); }
            // A party's guest: the host may have taken the link back, which ends its session.
            if (!open && InParty) _ = CheckPartyAsync(client);
        });
        void SyncPlay(string type, JsonElement data) => Dispatcher.BeginInvoke(() => { if (!ct.IsCancellationRequested) GroupMessage(client, type, data); });
        void Steered(RemoteCommand command) => Dispatcher.BeginInvoke(() => { if (!ct.IsCancellationRequested) Remote(client, command); });
        try { await client.ListenAsync(() => Dispatcher.BeginInvoke(Changed), ct, Listening, SyncPlay, steered ? Steered : null); }
        catch (OperationCanceledException) { }
    }
    /// <summary>What Jellyfin said changed while the window was out of sight, refreshed once when it shows again.</summary>
    private readonly HiddenRefresh _hiddenRefresh = new();
    /// <summary>Nobody sees the page: in the tray (hidden), minimized, or started at sign-in and put away.</summary>
    private bool OutOfSight => !IsVisible || WindowState == WindowState.Minimized;
    /// <summary>Shown again (from the tray, or no longer minimized): what changed meanwhile, in one quiet refresh.</summary>
    private async void ShownAgain()
    {
        if (OutOfSight || !_hiddenRefresh.Shown() || _playing || _demo || InParty) return;
        await RefreshChangedAsync();
    }
    /// <summary>Jellyfin said the library or a progress changed: the page asked again, its details and hero no longer as known.</summary>
    private async Task RefreshChangedAsync() { _metadata?.Clear(); _heroSeries.Clear(); await Task.WhenAll(RefreshAsync(quiet: true), RefreshOpenPageAsync()); }
    /// <summary>The least scale artwork is decoded for: 2 for the README's captures, drawn at twice the window's size.</summary>
    private double _artworkScale = 1;
    /// <summary>
    /// Artwork decoded for the sharpest and widest of the screens connected now, and for the pages' zoom; kept for reuse in
    /// proportion of the largest (<see cref="ImageMemory{T}.FitScreen"/>).
    /// </summary>
    private void FitArtwork(ImageCache cache)
    {
        var screens = Screens.All();
        cache.Scale = screens.Select(x => x.Scale).Where(x => double.IsFinite(x) && x > 0).Append(_artworkScale).Max() * _zoom;
        cache.ScreenPixels = (int)Math.Round(screens.Select(x => x.WorkArea.Width).Where(x => double.IsFinite(x) && x > 0).DefaultIfEmpty(1920).Max());
        cache.Memory.FitScreen(screens.Select(x => x.WorkArea.Width * x.WorkArea.Height).DefaultIfEmpty(0).Max());
    }
    private async Task DisconnectServicesAsync()
    {
        if (_playing) { await StopPlaybackAsync(); ReturnToLibrary(); }
        await _stopWrites;
        _heroClock.Stop(); _heroClockAttached = false; _heroCandidates = [];
        _heroSeries.Clear();
        // A slide still loading (from a Jellyfin that is not there, often) is left behind, and never holds the banner: it
        // kept it busy, empty and still for the whole session of the account opened next (server check, 2026-12-06).
        _metadata = null; _sizes = null; ClosePreview(); ++_detailVersion; _heroLoads.Leave(); _hero = null;
        _connectionLifetime.Cancel(); _browseCancellation?.Cancel(); StopEpisodeNotices(); _choicesSoon.Stop(); GroupGone(); StopSeasonSyncs(); ForgetOfflineState();
        if (_sync is not null) { _sync.Changed -= SyncChanged; await _sync.DisposeAsync(); _sync = null; }
        _client?.Dispose(); _client = null; _downloadsKnownFor = null; ShowDownloadsEntry(_torlinkEnabled); ForgetDiscover(); ShowDiscoverEntry(); ForgetAnimeLists(); SetPhoto(null); _images = null; _store = null; _listening = false;
        _catalog.RecentPlayback = []; _catalog.HiddenResume = []; _catalog.Shelves = []; _catalog.Shown = null; _homeLibraries = []; _pages.Clear(); _hiddenRefresh.Forget();
        // Another account, the demo or none: this one's offline state is not theirs.
        _offlineShown = false; OfflineBadge.Visibility = Visibility.Collapsed;
    }
    private void AddLibraryButton(string name, string? id)
    {
        var button = new Button { Content = name, Style = (Style)FindResource("NavButton"), ToolTip = name };
        button.Click += async (_, _) => await GoToPageAsync("library", id);
        LibrariesPanel.Children.Add(button);
        if (id is not null) LibraryFilter.Items.Add(new ComboBoxItem { Content = name, Tag = id });
    }
    private async void Navigate_Click(object sender, RoutedEventArgs e)
    {
        await GoToPageAsync((string)((Button)sender).Tag);
    }
    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (SearchPlaceholder is not null) SearchPlaceholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (SearchClear is not null) SearchClear.Visibility = SearchBox.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_initializing || _filterBusy) return;
        _browseCancellation?.Cancel(); _searchTimer.Stop(); _searchTimer.Start();
    }
    private bool _scanning;
    /// <summary>
    /// « Actualiser » asks Jellyfin to look through its folders (what an added file needs), shows how far it is, then
    /// reloads the list and says what changed. Without administrator rights, only the list is reloaded, and Mira says why.
    /// </summary>
    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_scanning) return;
        _scanning = true; var before = _catalog.TotalCount; var view = (_catalog.View, _catalog.Favorites, _catalog.ParentId, SearchBox.Text); var shown = Task.Delay(700);
        var ct = _connectionLifetime.Token;
        SpinRefresh(true); RefreshLabel.Text = Catalog.Scanning(null);
        try
        {
            var scanned = false;
            if (!_demo && _client is { } client)
            {
                var progress = new Progress<double?>(p => RefreshLabel.Text = Catalog.Scanning(p));
                scanned = await client.ScanAndWaitAsync(progress, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(20), ct);
                RefreshLabel.Text = L("Chargement…", "Loading…");
            }
            await RefreshAsync(quiet: true); await shown;
            // Counted only on the list it started from: another view has another total.
            var added = view == (_catalog.View, _catalog.Favorites, _catalog.ParentId, SearchBox.Text) ? _catalog.TotalCount - before : 0;
            SetNotice(_demo ? L("Démo à jour.", "Demo up to date.") : Catalog.Scanned(scanned, added));
        }
        // Only Mira's own cancellation (another account, closing): HttpClient's 12 s limit is one too, and must be said.
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); }
        finally { _scanning = false; SpinRefresh(false); RefreshLabel.Text = L("Actualiser", "Refresh"); }
    }
    /// <summary>Refreshes behind the page waiting for it to rest (<see cref="RefreshAsync"/>), for the smoothness check.</summary>
    internal int RefreshesHeld { get; private set; }
    /// <returns>True when Jellyfin did not answer (the grid's next page then offers « Réessayer »).</returns>
    private async Task<bool> RefreshAsync(bool more = false, bool quiet = false)
    {
        _searchTimer.Stop();
        // A party's guest has no library: its Jellyfin answers the party only.
        if (InParty) return false;
        // A new list, or the same one asked again: its grid may go on loading as it scrolls.
        if (!more) { ResetGridMore(); _listRefreshing = false; }
        // The demo and « Sur ce PC » ask Jellyfin nothing, but a list asked before them must not land on their page
        // when it answers (Movies' titles drawn on « Sur ce PC »): cancelled, and its version left behind.
        if (_demo || _catalog.View == "offline") { _browseCancellation?.Cancel(); ++_viewVersion; SpinRefresh(false); }
        if (_demo) { RenderDemo(); return false; }
        // « Sur ce PC » asks Jellyfin nothing; a copy waiting for it is tried again.
        if (_catalog.View == "offline") { await ShowOfflinePageAsync(); PumpOffline(); return false; }
        if (_client is null || _store is null) return false;
        // The last writes of a title stopped for the next one, before the store is read (StopPlaybackAsync).
        if (!_stopWrites.IsCompleted) { await _stopWrites; if (_client is null || _store is null) return false; }
        _browseCancellation?.Cancel(); _browseCancellation = new CancellationTokenSource();
        var ct = _browseCancellation.Token; var version = ++_viewVersion;
        var search = SearchBox.Text.Trim(); var home = _catalog.IsHome(search);
        // Recherche before its first letter: nothing to ask Jellyfin.
        if (_catalog.AwaitsSearch(search) && !more)
        {
            _catalog.Receive(new ItemsResult(), false); (_catalog.People, _catalog.Studios, _catalog.Episodes, _catalog.Sagas) = ([], [], [], []);
            _catalog.Loading = false; RenderLibrary(); return false;
        }
        var filters = home ? new CatalogQuery() : CurrentQuery();
        var key = _catalog.Key(search, filters);
        var client = _client; var store = _store;
        // « Regarder ensemble »: a group open on Jellyfin, a line of Home's to join it.
        if (home && !more) _ = LoadHomeGroupsAsync(client);
        // Collections made by hand: what a card's menu offers.
        if (!more) _ = LoadCollectionRightsAsync(client);
        // A whole list asked for (a page, or a quiet refresh of every page loaded): no next page meanwhile, it would cancel it.
        if (!more) _listRefreshing = true;
        var startOffset = LibraryScroll.VerticalOffset; var started = DateTimeOffset.UtcNow;
        if (!quiet && !more) { SyncLabel.Text = L("↻  Actualisation…", "↻  Refreshing…"); SpinRefresh(true); }
        try
        {
            // A background refresh keeps every page already loaded instead of shrinking the grid back to one page.
            var limit = quiet && !more ? Math.Max(JellyfinClient.PageSize, _catalog.Fetched) : JellyfinClient.PageSize;
            // Movies, Shows and Your library: a grouped collection as one card (CollectionShelf), by Mira's rules alone,
            // never the server's own « Group movies into collections ».
            var grouped = !home && _catalog.Groups(search, filters);
            var grouping = grouped ? GroupingAsync(client) : null;
            // « Ajoutés récemment »: every film, even in a collection, on a server that groups them (Films and Séries follow it).
            var browse = client.BrowseAsync(_catalog.Asked(search), _catalog.Parent, search, more ? _catalog.Fetched : 0, !home && _catalog.Favorites, ct, filters, limit, everyTitle: home || _catalog.Place(search));
            var people = !more && _catalog.SearchesPeople(search) ? client.PersonsAsync(search, ct) : null;
            var studios = !more && _catalog.SearchesPeople(search) ? client.StudiosAsync(search, ct) : null;
            var episodes = !more && _catalog.SearchesPeople(search) ? client.SearchOthersAsync("Episode", search, ct) : null;
            var sagas = !more && _catalog.SearchesPeople(search) ? client.SearchOthersAsync("BoxSet", search, ct) : null;
            // Home's rows with its first page only: the next pages of « Ajoutés récemment » ask for nothing else, and never
            // stand for the whole of Home in its cache (GPT-C01).
            var homeRows = home && !more;
            Task<ItemsResult>? resume = homeRows ? client.ResumeAsync(ct) : null;
            Task<ItemsResult>? next = homeRows ? client.NextUpAsync(ct) : null;
            // What this account played lately on any device (the iPhone, a TV…): where each film or series stands in « Continuer à regarder ».
            var played = homeRows ? client.HistoryAsync(ct) : null;
            var shelving = homeRows ? LoadShelvesAsync(client, ct) : null;
            var result = await browse;
            // The people, studios, episodes, sagas and plays elsewhere are a bonus: the titles show even if Jellyfin does not answer for them.
            async Task<List<MediaItem>> Bonus(Task<List<MediaItem>>? asked)
            {
                if (asked is not null) try { return await asked; } catch (Exception ex) when (!ct.IsCancellationRequested && IsExpected(ex)) { }
                return [];
            }
            var found = await Bonus(people); var foundStudios = await Bonus(studios); var foundEpisodes = await Bonus(episodes); var foundSagas = await Bonus(sagas);
            var playedLately = await Bonus(played); var playedKnown = played is { IsCompletedSuccessfully: true };
            // « Continuer à regarder » and « À suivre » too: one of them refused no longer empties the whole of Home (a first
            // start with no cache showed nothing at all, GPT-C09). The row refused keeps what it showed, and is said below.
            Exception? rowRefused = null;
            async Task<List<MediaItem>?> Row(Task<ItemsResult>? asked)
            {
                if (asked is not null) try { return (await asked).Items; } catch (Exception ex) when (!ct.IsCancellationRequested && IsExpected(ex)) { rowRefused ??= ex; }
                return null;
            }
            var resumeAnswer = await Row(resume); var nextAnswer = await Row(next);
            if (homeRows) { await shelving!; await _seasonThumbs.LoadAsync(client, (resumeAnswer ?? []).Concat(nextAnswer ?? []), ct); }
            ct.ThrowIfCancellationRequested(); if (version != _viewVersion) return false;
            var resumeItems = resumeAnswer; var nextItems = homeRows ? nextAnswer ?? [.. _catalog.NextUp] : null;
            var shelves = homeRows ? shelving!.Result : null;
            List<MediaItem>? recent = null; var seasonThumbs = _seasonThumbs.Snapshot();
            // SQLite work stays off the UI thread; the page only redraws when it is done.
            await Task.Run(() => TryCache(() =>
            {
                store.ApplyLocalProgress(result.Items);
                if (homeRows)
                {
                    recent = store.RecentPlayback();
                    if (resumeItems is not null) { resumeItems = store.MergeResume(resumeItems, recent); _seasonThumbs.Apply(resumeItems, seasonThumbs); store.ApplyLocalProgress(resumeItems); }
                    store.ApplyLocalProgress(nextItems!); foreach (var shelf in shelves!.Values) store.ApplyLocalProgress(shelf);
                    // Never a row emptied by a refusal over the one kept: Home is kept whole, or not at all.
                    if (resumeItems is not null && nextAnswer is not null) store.SaveHome(result, resumeItems, nextItems!, playedKnown ? playedLately : null, shelves);
                }
                else if (!more && search.Length == 0) store.Save(key, result);
            }), CancellationToken.None);
            ct.ThrowIfCancellationRequested(); if (version != _viewVersion) return false;
            // Behind the page (every 45 s, back from the player, Jellyfin's « library changed »): drawn once the page rests,
            // never a few frames into a scroll, where drawing every card again is a jolt (smoothness lot 6). A list the
            // reader asks for, or its next page, comes at once.
            if (quiet && !more && PageScrolling)
            {
                RefreshesHeld++;
                try { while (PageScrolling) await Task.Delay(50, ct); }
                finally { RefreshesHeld--; }
                if (version != _viewVersion) return false;
            }
            if (grouping is not null) { var index = await grouping; if (version != _viewVersion) return false; _catalog.Grouping = LatestGrouping(client, index); }
            _catalog.Receive(result, more, search, filters); _catalog.Shown = key;
            if (!more) (_catalog.People, _catalog.Studios, _catalog.Episodes, _catalog.Sagas) = (found, foundStudios, foundEpisodes, foundSagas);
            if (homeRows) { _catalog.Resume = resumeItems ?? _catalog.Resume; _catalog.NextUp = nextItems!; _catalog.Shelves = shelves!; _catalog.RecentPlayback = ContinueWatching.History(_catalog.RecentPlayback.Concat(recent ?? []).Concat(playedLately)); }
            // Jellyfin answers: the posters a failure left blurred are asked for again as the page is drawn.
            RetryMissedArtwork();
            var saidBefore = _refreshErrorSaid;
            _catalog.Loading = false; _lastRefresh = started; _offlineSince = null; _moveFruitless = 0; _refreshErrorSaid = null; RenderLibrary();
            if (homeRows) StartTimes.Mark(StartupTimeline.JellyfinHome, DateTimeOffset.Now);
            // A row Jellyfin refused (a 500): said as any answered error, once and not at each quiet try.
            if (rowRefused is not null && !Unanswered(rowRefused)) { var said = Friendly(rowRefused); if (!quiet || said != saidBefore) SetError(said); _refreshErrorSaid = said; }
            // Jellyfin answers: its libraries, genres and languages, if they could not be read before.
            _ = LoadLibraryChoicesAsync(client);
            // Jellyfin answers: the reports a failure left waiting go now rather than at their next try.
            if (_sync is { PendingCount: > 0 } sync) sync.Wake();
            PumpOffline();
            // Back to the top for a new list, unless the reader has already started scrolling it.
            if (!quiet && !more && Math.Abs(LibraryScroll.VerticalOffset - startOffset) < 1) SmoothScroll.Jump(LibraryScroll, 0);
            if (!quiet) HideNotice(transientOnly: true); SyncChanged();
            // After the notices of the page before go: the first sagas grouped by Mira itself, said once.
            if (grouping is not null) TellGroupedOnce();
        }
        // Only a refresh Mira cancelled: a server silent for 12 s ends the same way, and gets the offline notice below.
        // A background refresh keeps the page on screen instead: Jellyfin is often just slow then (a library scan).
        catch (OperationCanceledException) when (ct.IsCancellationRequested || quiet && !_catalog.Loading) { }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (version != _viewVersion) return false;
            // The session expired: the sign-in form once. Already open, each refresh (every 45 s) leaves what is being typed,
            // the error and the focus as they are.
            if (ex is UnauthorizedAccessException && LoginOverlay.Visibility == Visibility.Visible) return true;
            if (ex is UnauthorizedAccessException)
            {
                ServerBox.Text = client.Connection.Server; UsernameBox.Text = client.Connection.UserName; LoginError.Text = Friendly(ex);
                LogoutButton.Visibility = Visibility.Visible; BackToLibrary.Visibility = Visibility.Collapsed; ShowSignInForm();
                SignInHeading(); if (LoginOverlay.Visibility != Visibility.Visible) Motion.Reveal(LoginOverlay);
                FocusLogin();
            }
            else
            {
                // A quiet refresh of the list on screen keeps it as it is: the cache may hold fewer titles than were
                // scrolled through, and the grid shrank behind the reader (W1-7).
                var cached = more || quiet && _catalog.Shown == key ? null : await Task.Run(() => TryCache(() => { var page = store.Load<ItemsResult>(home ? "home" : key); if (page is not null) TryCache(() => store.ApplyLocalProgress(page.Items)); return page; }));
                if (version != _viewVersion) return false;
                if (cached is not null) { _catalog.Receive(cached, false, home ? "" : search, filters); _catalog.Shown = key; }
                else if (!more && !quiet && _catalog.Shown != key)
                {
                    // Another list asked (a search, a filter, a page) and none came: never its title above the cards of the
                    // one before (« Résultats pour « Alien » » over Dune), nor « Ta bibliothèque est vide ».
                    _catalog.Receive(new ItemsResult(), false, home ? "" : search); (_catalog.People, _catalog.Studios, _catalog.Episodes, _catalog.Sagas) = ([], [], [], []);
                    _catalog.Silent = true; _catalog.Shown = key;
                }
                // Jellyfin answered, with an error (a 500 for one row, a page it could not read): said, but never « Hors
                // connexion » nor « ne répond pas », as on Mac (MainWindow.Unanswered.cs). Said once, not at each try.
                if (!Unanswered(ex))
                {
                    var said = Friendly(ex);
                    if (!quiet || said != _refreshErrorSaid) SetError(said);
                    _refreshErrorSaid = said;
                    _catalog.Loading = false; RenderLibrary();
                    return true;
                }
                _refreshErrorSaid = null;
                // Kept until a refresh, or a report delivered after this failure, reaches Jellyfin again: the sync
                // status no longer replaces it.
                var wasOffline = _sync is { } current && SyncStatus.Offline(current.LastSynced, _offlineSince);
                _offlineSince = DateTimeOffset.Now;
                // Said once as Jellyfin stops answering, not at each try (every 45 s): « Hors connexion » then stays in
                // the title bar until it answers again.
                // The box may have given Jellyfin's PC another address: looked for there before saying anything.
                _ = UnansweredAsync(client, ex, wasOffline);
                SyncChanged();
                _catalog.Loading = false; RenderLibrary();
            }
            return true;
        }
        finally { if (version == _viewVersion) { _listRefreshing = false; SpinRefresh(false); } }
        return false;
    }
    /// <summary>The refresh icon turns while a requested refresh is running.</summary>
    private void SpinRefresh(bool active)
    {
        // A list reload during a scan (Jellyfin reports each addition) leaves the scan's spinner turning.
        if (!active && _scanning) return;
        if (RefreshIcon.RenderTransform is not RotateTransform spin) { spin = new RotateTransform(); RefreshIcon.RenderTransformOrigin = new Point(.5, .5); RefreshIcon.RenderTransform = spin; }
        if (active && !Motion.Reduced) spin.BeginAnimation(RotateTransform.AngleProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
        else { spin.BeginAnimation(RotateTransform.AngleProperty, null); spin.Angle = 0; }
    }
    private void RenderDemo()
    {
        _catalog.ShowDemo(_demoItems ??= DemoLibrary.Items(), SearchBox.Text, CurrentQuery());
        RenderLibrary();
    }
    private List<MediaItem>? _demoItems;
    private static readonly Brush SyncWarning = Palette.Get("Warning"), SyncFine = Palette.Get("Success");
    private static Brush Frozen(string hex) { var brush = Brush(hex); brush.Freeze(); return brush; }
    /// <summary>Offline first: neither a delivered report nor the retry loop replaces it before Jellyfin answers again.</summary>
    private void SyncChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (_sync is null || _demo) return;
        var (text, warning) = SyncStatus.Describe(_sync.PendingCount, _sync.Error, _sync.LastSynced, _offlineSince);
        if (SyncLabel.Text != text) SyncLabel.Text = text;
        var brush = warning ? SyncWarning : SyncFine;
        if (!ReferenceEquals(SyncLabel.Foreground, brush)) SyncLabel.Foreground = brush;
        ShowOffline(SyncStatus.Offline(_sync.LastSynced, _offlineSince), text);
        if (SettingsOverlay.Visibility == Visibility.Visible) SettingsServerChanged();
    });
    private readonly DispatcherTimer _noticeTimer = new();
    private Action? _noticeAction;
    /// <summary>The message on screen stays until closed (see <see cref="SetNotice(string, string?, Action?, bool?)"/>).</summary>
    private bool _noticeSticky;
    private void SetNotice(string message) => SetNotice(message, null, null);
    /// <summary>A failure: the same notice, under a warning in the danger colour.</summary>
    private void SetError(string message) => SetNotice(message, null, null, tone: NoticeTone.Error);
    /// <summary>Something done (a link copied): the same notice, under a check.</summary>
    private void SetDone(string message) => SetNotice(message, null, null, tone: NoticeTone.Done);
    private enum NoticeTone { Info, Done, Error }
    private NoticeTone _noticeTone;
    /// <summary>Said under a message still on screen, which keeps its button, instead of replacing it.</summary>
    private void AddNotice(string message)
    {
        // A reminder waits its turn again instead: what is said now would leave with it when a screen opens.
        if (NoticeShown && _reminders.Shown is null) ShowNotice(NoticeText.Text + "\n" + message, NoticeAction.Content as string, _noticeAction, _noticeSticky, _noticeTone);
        else SetNotice(message);
    }
    /// <summary>
    /// Messages slide in, are said by screen readers, then leave on their own once there was time to read them (see
    /// <see cref="Legibility.NoticeDuration"/>), never while the pointer or the keyboard focus is on them.
    /// <paramref name="action"/> adds a button, such as "Redémarrer" for a downloaded update: such a message stays until
    /// it is used or closed, as does one marked <paramref name="sticky"/> (an error that matters); sticky false lets a
    /// message with a button leave all the same (« Annuler »). Never for what the window already shows (a button that
    /// changed, a row that left): only a failure, what cannot be seen otherwise (the clipboard, work in the background or
    /// on another device, what Jellyfin does later), or a message with a button.
    /// </summary>
    private void SetNotice(string message, string? action, Action? onAction, bool? sticky = null, NoticeTone tone = NoticeTone.Info)
    {
        // While the video fills the window, mpv's window covers the notice (it lives in this window, the player's controls
        // in windows of their own): said on the player's line instead (the timer, a subtitle file refused, a lighter
        // picture, the group). A message with a button, or one that stays, also waits here for the way back to the library.
        if (NoticeOverVideo)
        {
            ShowPlayerStatus(message, Legibility.NoticeDuration(message).TotalSeconds);
            if (onAction is null && sticky != true) return;
        }
        // A message with a button that stays (« Réessayer ») is not lost under the next one: it waits its turn, as a reminder does.
        _parkedNotices.RemoveAll(parked => parked.Message == message);
        if (!_reminders.StepBack() && NoticeShown && _noticeSticky && _noticeAction is not null && NoticeAction.Content is string label && NoticeText.Text != message)
        {
            _parkedNotices.Add(new(NoticeText.Text, label, _noticeAction, _noticeTone));
            if (_parkedNotices.Count > 5) _parkedNotices.RemoveAt(0);
        }
        ShowNotice(message, action, onAction, sticky, tone);
    }
    /// <summary>
    /// Said by Mira on its own, with its button and no hurry (the firewall's rule, an update ready…): never over a screen
    /// that covers the library, Settings, Help or a film, nor in place of another notice. It leaves when one opens and comes back after.
    /// </summary>
    private void SetReminder(string message, string action, Action onAction) { _reminders.Add(new(message, action, onAction)); ShowReminder(); }
    private readonly Reminders _reminders = new();
    /// <summary>Called again whenever something that hides the library comes or goes (<see cref="WatchReminders"/>).</summary>
    private void ShowReminder()
    {
        var free = RemindersFree;
        if (!free && _reminders.StepBack()) { HideNotice(); return; }
        if (_reminders.Next(free && !NoticeShown) is { } next) ShowNotice(next.Text, next.Action, next.Act, true, NoticeTone.Info);
    }
    // The sign-in form is a page one may stay on: an update ready is still said there.
    private bool RemindersFree => !Covers.Any(x => x != LoginOverlay && x.Visibility == Visibility.Visible) && GuideOverlay.Visibility != Visibility.Visible && SettingsOverlay.Visibility != Visibility.Visible
        && (PlayerShell.Visibility != Visibility.Visible || _miniPlayer);
    private void WatchReminders() { foreach (var over in (FrameworkElement[])[.. Covers, GuideOverlay, SettingsOverlay, PlayerShell]) over.IsVisibleChanged += (_, _) => ShowReminder(); }
    private readonly List<ParkedNotice> _parkedNotices = [];
    /// <summary>A playback fills the window: neither the mini player, nor the small window, nor loading the player.</summary>
    private bool NoticeOverVideo => _playing && !_miniPlayer && _pip is null && PlayerShell.Visibility == Visibility.Visible;
    private sealed record ParkedNotice(string Message, string Action, Action OnAction, NoticeTone Tone);
    private void ShowNotice(string message, string? action, Action? onAction, bool? sticky, NoticeTone tone)
    {
        _noticeAction = onAction; NoticeAction.Content = action;
        ShowNoticeTone(_noticeTone = tone);
        NoticeAction.Visibility = onAction is null ? Visibility.Collapsed : Visibility.Visible;
        // Shown before its text changes, so that a screen reader finds it there.
        if (Notice.Visibility != Visibility.Visible || !Notice.IsHitTestVisible) Motion.Reveal(Notice, Motion.Normal, 10);
        NoticeText.Text = message;
        _noticeSticky = sticky ?? onAction is not null;
        _noticeTimer.Stop();
        if (!_noticeSticky) { _noticeTimer.Interval = Legibility.NoticeDuration(message); _noticeTimer.Start(); }
        RunNoticeTime();
        Accessible.Say(NoticeText);
    }
    /// <summary>A message with a button that no longer holds (what it offered happened another way): gone from the screen, and from under the next one.</summary>
    private void WithdrawNotice(string message)
    {
        _reminders.Withdraw(message);
        _parkedNotices.RemoveAll(parked => parked.Message == message);
        if (NoticeShown && NoticeText.Text == message) HideNotice();
    }
    /// <param name="transientOnly">Leaves a message that stays until closed (an update ready, an error with « Réessayer »).</param>
    private void HideNotice(bool transientOnly = false)
    {
        if (transientOnly && _noticeSticky) return;
        _reminders.Close();
        if (_parkedNotices.Count > 0)
        {
            // The message that was waiting under this one comes back, with its button.
            var next = _parkedNotices[^1]; _parkedNotices.RemoveAt(_parkedNotices.Count - 1);
            ShowNotice(next.Message, next.Action, next.OnAction, true, next.Tone);
            return;
        }
        if (_reminders.Next(RemindersFree) is { } reminder) { ShowNotice(reminder.Text, reminder.Action, reminder.Act, true, NoticeTone.Info); return; }
        _noticeTimer.Stop(); _noticeSticky = false; if (Notice.Visibility == Visibility.Visible) _ = Motion.HideAsync(Notice, Motion.Normal);
    }
    private void NoticeAction_Click(object sender, RoutedEventArgs e) { var action = _noticeAction; HideNotice(); action?.Invoke(); }
    // Held under the pointer or the focus: the timer starts again, and so does the line that shows it.
    private void NoticeTick(object? sender, EventArgs e) { if (Notice.IsMouseOver || Notice.IsKeyboardFocusWithin) { RunNoticeTime(); return; } HideNotice(); }
    private void ShowNoticeTone(NoticeTone tone)
    {
        NoticeIcon.Kind = tone switch { NoticeTone.Done => "check", NoticeTone.Error => "warning", _ => "info" };
        NoticeIcon.Foreground = tone switch { NoticeTone.Done => Palette.Get("OnAccent"), NoticeTone.Error => Palette.Get("Danger"), _ => Palette.Get("Text") };
        NoticeTile.Background = tone switch { NoticeTone.Done => Palette.Get("Accent"), NoticeTone.Error => Palette.Tint("Danger", 0x2E), _ => Palette.Get("Hairline") };
    }
    /// <summary>The line under a notice that leaves on its own empties as its time runs out; not drawn with reduced motion.</summary>
    private void RunNoticeTime()
    {
        var scale = (ScaleTransform)NoticeTime.RenderTransform;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        NoticeTime.Visibility = _noticeSticky || Motion.Reduced ? Visibility.Collapsed : Visibility.Visible;
        if (NoticeTime.Visibility == Visibility.Visible) scale.BeginAnimation(ScaleTransform.ScaleXProperty, new System.Windows.Media.Animation.DoubleAnimation(1, 0, _noticeTimer.Interval));
    }
    private static bool IsExpected(Exception e) => ExpectedErrors.Are(e);
    private static string Friendly(Exception ex) => ex switch
    {
        // Mira's own messages are written for you; .NET's (a file refused, a wrong argument) are not, nor in Mira's language.
        UnauthorizedAccessException => FromMira(ex) ? ex.Message : L("Windows refuse à Mira l’accès à l’un de ses fichiers : vérifie que son dossier de données n’est pas en lecture seule.", "Windows denies Mira access to one of its files: check that its data folder isn’t read-only."),
        UserInputException => ex.Message,
        ServerDiscoveryException => ex.Message,
        // Through « Tailscale intégré »: why the node could not reach Jellyfin's PC (MainWindow.Tailnet.cs says it with its device).
        _ when TailnetNetwork.Find(ex) is { } node && TailnetText.Problem(node.Code) is { } said => said,
        OperationCanceledException => L("Jellyfin met trop de temps à répondre.", "Jellyfin is taking too long to answer."),
        HttpRequestException { StatusCode: { } status } => JellyfinClient.StatusMessage(status),
        HttpRequestException => L("Le serveur Jellyfin est momentanément inaccessible.", "The Jellyfin server can’t be reached right now."),
        SqliteException => StorageUnavailable,
        _ => L("L’opération n’a pas abouti. Vérifie la connexion et réessaie.", "That didn’t work. Check the connection and try again.")
    };
    /// <summary>Thrown by Mira's own code, with a message written for the person using it.</summary>
    private static bool FromMira(Exception ex) => ex.TargetSite?.DeclaringType?.Assembly is { } assembly && (assembly == typeof(JellyfinClient).Assembly || assembly == typeof(MainWindow).Assembly);
    private static string CacheUnavailable => L("Mira ne peut pas ouvrir le cache de ce compte dans son dossier de données : disque plein, dossier en lecture seule ou fichier utilisé par un autre programme. Libère de la place si besoin, puis relance Mira : il rouvrira ce compte sans te redemander ton mot de passe.", "Mira can’t open this account’s cache in its data folder: the disk is full, the folder is read-only or a file is in use by another program. Free up some space if needed, then restart Mira: it’ll reopen this account without asking for your password again.");
    private static string StorageUnavailable => L("Le stockage local de Mira est indisponible (disque plein ou fichier occupé) : libère de la place sur le disque, ou relance Mira.", "Mira’s local storage is unavailable (full disk or busy file): free up some space on the disk, or restart Mira.");
    /// <summary>The local cache is a bonus: a full disk, a locked or damaged database leaves Jellyfin's answer, or nothing, on screen.</summary>
    private static T? TryCache<T>(Func<T> read) { try { return read(); } catch (Exception ex) when (IsCacheFailure(ex)) { return default; } }
    private static void TryCache(Action write) { try { write(); } catch (Exception ex) when (IsCacheFailure(ex)) { } }
    private static bool IsCacheFailure(Exception ex) => ex is SqliteException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException;
    private void Account_Click(object sender, RoutedEventArgs e)
    {
        ClosePreview(); UsernameBox.Text = _client?.Connection.UserName ?? "";
        if (_client is not null) ServerBox.Text = _client.Connection.Server; else if (ServerBox.Text.Trim().Length == 0) FindServer();
        RenderTailnetLogin();
        _loginPicture = _demo ? null : LoginPicture(HeroImage.Source); ComposeLoginBackdrop();
        LogoutButton.Visibility = _profile.LoadConnection() is null ? Visibility.Collapsed : Visibility.Visible; EraseAccountData.IsChecked = false;
        BackToLibrary.Visibility = _client is not null || _demo ? Visibility.Visible : Visibility.Collapsed;
        var signedIn = _client is not null && LogoutButton.Visibility == Visibility.Visible;
        LoginHeading.Text = signedIn ? L("Ton compte", "Your account") : L("Se connecter", "Sign in");
        LoginSignedIn.Text = signedIn ? L($"Connecté en tant que {_client!.Connection.UserName} sur ce serveur. Un autre nom et son mot de passe changent de compte.", $"Signed in as {_client!.Connection.UserName} on this server. Another name and its password switch accounts.") : "";
        LoginSignedIn.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
        LoginError.Text = ""; ShowSignInForm(); Motion.Reveal(LoginOverlay); UpdateHeroClock(); FocusLogin();
    }
    /// <summary>
    /// The banner's picture behind the account form, blurred once here: shrunk to 160 px and softened (the blur of
    /// Réglages' window, <see cref="SheetWindow.Soften"/>), enlarged four times smoothly (<see cref="SheetWindow.Enlarge"/>)
    /// and softened once more; <see cref="ComposeLoginBackdrop"/> makes the page's background of it.
    /// </summary>
    private static (byte[] Pixels, int Width, int Height)? LoginPicture(ImageSource? source)
    {
        if (source is not System.Windows.Media.Imaging.BitmapSource picture || picture.PixelWidth <= 0 || picture.PixelHeight <= 0) return null;
        try
        {
            var scale = 160d / picture.PixelWidth;
            var small = new System.Windows.Media.Imaging.FormatConvertedBitmap(new System.Windows.Media.Imaging.TransformedBitmap(picture, new ScaleTransform(scale, scale)), PixelFormats.Bgra32, null, 0);
            int width = small.PixelWidth, height = small.PixelHeight;
            if (width < 8 || height < 8) return null;
            var pixels = new byte[width * height * 4];
            small.CopyPixels(pixels, width * 4, 0);
            SheetWindow.Soften(pixels, width, height, radius: 3, light: 1, colour: 1);
            const int factor = 4;
            var large = SheetWindow.Enlarge(pixels, width, height, factor);
            width *= factor; height *= factor;
            SheetWindow.Soften(large, width, height, radius: 3, light: 1, colour: 1);
            return (large, width, height);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException) { return null; }
    }
    private (byte[] Pixels, int Width, int Height)? _loginPicture;
    private DispatcherTimer? _loginBackdropLater;
    /// <summary>
    /// The account page's whole background as one picture at the page's size (<see cref="SheetWindow.AccountBackdrop"/>):
    /// the banner's picture, the dark vignette and the faint light in the middle, with a little noise, at most 1280 pixels
    /// wide, which WPF only stretches to the screen, linearly. The vignette and the light were two gradients drawn by WPF
    /// over the picture: still arcs of white specks near the logo and right of the form stayed on the Dell whatever was
    /// done to the picture (2026-11-14, 2026-11-15). Made again when the page shows and, a moment after, when it changes size.
    /// </summary>
    private void ComposeLoginBackdrop()
    {
        if (LoginOverlay.Visibility != Visibility.Visible || LoginOverlay.ActualWidth < 1 || LoginOverlay.ActualHeight < 1) return;
        var dip = Math.Min(1, 1280 / LoginOverlay.ActualWidth);
        int width = Math.Max(1, (int)Math.Round(LoginOverlay.ActualWidth * dip)), height = Math.Max(1, (int)Math.Round(LoginOverlay.ActualHeight * dip));
        if (LoginArt.Source is System.Windows.Media.Imaging.BitmapSource shown && shown.PixelWidth == width && shown.PixelHeight == height && ReferenceEquals(LoginArt.Tag, _loginPicture?.Pixels ?? (object)this)) return;
        try
        {
            var picture = _loginPicture;
            var pixels = SheetWindow.AccountBackdrop(picture?.Pixels, picture?.Width ?? 0, picture?.Height ?? 0, width, height, dip);
            var backdrop = System.Windows.Media.Imaging.BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
            backdrop.Freeze();
            LoginArt.Source = backdrop; LoginArt.Tag = picture?.Pixels ?? (object)this;
        }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or InvalidOperationException) { LoginArt.Source = null; }
    }
    private void LoginOverlay_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (LoginOverlay.Visibility != Visibility.Visible) return;
        if (LoginArt.Source is null) { ComposeLoginBackdrop(); return; }
        _loginBackdropLater ??= new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => { _loginBackdropLater!.Stop(); ComposeLoginBackdrop(); }, Dispatcher);
        _loginBackdropLater.Stop(); _loginBackdropLater.Start();
    }
    /// <summary>Signed out (or the session ended): the form says « Se connecter » again.</summary>
    private void SignInHeading() { LoginHeading.Text = L("Se connecter", "Sign in"); LoginSignedIn.Visibility = Visibility.Collapsed; }
    /// <summary>The first empty field gets the caret, so typing can start at once.</summary>
    private void FocusLogin() => Dispatcher.BeginInvoke(() =>
    {
        if (LoginOverlay.Visibility != Visibility.Visible) return;
        if (string.IsNullOrWhiteSpace(UsernameBox.Text)) UsernameBox.Focus(); else PasswordBox.Focus();
    }, DispatcherPriority.Input);
    private async void CloseAccount_Click(object sender, RoutedEventArgs e) { if (_signingOut) return; PasswordBox.Clear(); await Motion.HideAsync(LoginOverlay); UpdateHeroClock(); }
    /// <summary>
    /// « Déconnecter ce compte »: the session ends on this PC and on Jellyfin, and with the switch beside it, this
    /// account's data leaves this PC (other accounts' and the settings stay).
    /// </summary>
    private async void Logout_Click(object sender, RoutedEventArgs e)
    {
        // The saved session: also when the library could not open (no client then), or in the demo.
        var connection = _profile.LoadConnection(); var erase = EraseAccountData.IsChecked == true;
        // Nothing else on this screen until it is done: a sign-in meanwhile would be undone by what follows.
        _signingOut = true; LoginOverlay.IsEnabled = false; LogoutButton.Content = L("Déconnexion…", "Signing out…");
        try
        {
            // Off this PC first, so that closing Mira while Jellyfin is asked leaves no session saved.
            _profile.ClearConnection();
            await DisconnectServicesAsync();
            // After the last progress reports, which still need the session; a few seconds at most, answered or not.
            var closed = false;
            if (connection is not null) using (var client = new JellyfinClient(connection)) closed = await client.LogoutAsync();
            PasswordBox.Clear(); _catalog.Items = []; _catalog.Resume = []; _catalog.NextUp = []; _hero = null; _catalog.TotalCount = 0;
            var erased = erase && connection is not null ? await AccountData.EraseAsync(_profile.DirectoryPath, connection) : (bool?)null;
            // Its titles kept on this PC too, wherever they were put.
            if (erased is not null && connection is not null) { var roots = OfflineRoots; erased &= await Task.Run(() => OfflineCopies.Erase(roots, connection)); }
            RenderLibrary(); _ = RefreshTorLinkLibrariesAsync();
            _loginPicture = null; ComposeLoginBackdrop();
            LogoutButton.Visibility = BackToLibrary.Visibility = Visibility.Collapsed;
            LoginError.Text = connection is null ? L("Session déconnectée sur ce PC.", "Signed out on this PC.") : AccountData.SignedOut(L("ce PC", "this PC"), closed, erased); FocusLogin();
        }
        finally { _signingOut = false; LoginOverlay.IsEnabled = true; LogoutButton.Content = L("Déconnecter ce compte", "Sign out of this account"); EraseAccountData.IsChecked = false; FocusLogin(); }
    }
    private bool _signingOut;
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    /// <summary>The maximize button shows "restore" once the window fills the screen.</summary>
    private void UpdateMaximizeButtons()
    {
        var maximized = WindowState == WindowState.Maximized;
        foreach (var (button, icon) in new[] { (MaximizeButton, MaximizeIcon), (PlayerMaximizeButton, PlayerMaximizeIcon) })
        {
            icon.Kind = maximized ? "restore" : "maximize";
            var label = maximized ? L("Restaurer la fenêtre", "Restore the window") : L("Agrandir la fenêtre", "Maximize the window");
            button.ToolTip = label; System.Windows.Automation.AutomationProperties.SetName(button, label);
        }
    }
    private void Search_KeyDown(object sender, KeyEventArgs e)
    {
        // Escape first clears the search, then (a second press) goes back as usual.
        if (e.Key == Key.Escape && SearchBox.Text.Length > 0) { SearchBox.Clear(); e.Handled = true; }
        // Entrée keeps the search among the recent ones (MainWindow.RecentSearches.cs), then goes on as before.
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) RememberSearch();
        // ↓ or Entrée (never an « else » of the line above: Entrée would stay in the field): to the first result (a person, a title), its ring shown, as a list under a search field does.
        if (e.Key is Key.Down or Key.Enter && Keyboard.Modifiers == ModifierKeys.None && SearchBox.Text.Trim().Length > 0 && FirstResult(LibraryRows) is { } first)
        {
            _keyboardNavigation = true; Accessible.SetFocusRingShown(this, true);
            first.BringIntoView(); Keyboard.Focus(first); e.Handled = true;
        }
    }
    /// <summary>The first card shown in the search's rows, in their order (people, then titles).</summary>
    private static Control? FirstResult(DependencyObject node)
    {
        if (node is UIElement { IsVisible: false }) return null;
        if (node is MediaCard or PersonCard && node is Control { Focusable: true, IsEnabled: true } card) return card;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (FirstResult(VisualTreeHelper.GetChild(node, i)) is { } found) return found;
        return null;
    }
    private void SearchClear_Click(object sender, RoutedEventArgs e) { SearchBox.Clear(); SearchBox.Focus(); }
    private void Close_Click(object sender, RoutedEventArgs e) { _closeFromCross = true; Close(); }
}
