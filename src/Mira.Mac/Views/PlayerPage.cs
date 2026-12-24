using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Mira.Core;
using Mira.Mac.Playback;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// The player, over the whole window: mpv's picture, then Mira's controls, hidden after a moment without movement.
/// Reports start, progress and end to Jellyfin through the same queue as the Windows app, so progress is never lost
/// offline, and plays the next episode at the end of one.
/// </summary>
public sealed partial class PlayerPage : UserControl
{
    private readonly MainWindow _shell;
    private readonly Grid _root = new() { Background = Brushes.Black };
    // A background, even transparent, makes the panel itself take the pointer: mpv's OpenGL view draws nothing
    // Avalonia can hit (OpenGlControlBase has no draw list), so a click on the picture went to the black page
    // under it and never paused (0.9.7, on a real Mac). The software view, drawn by Avalonia, hid it on the runner.
    private readonly Panel _videoHost = new() { Background = Brushes.Transparent };
    private readonly Grid _chrome = new();
    private readonly Border _top, _bottom;
    private Grid? _info;
    private readonly TextBlock _title = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _subtitle = new() { FontSize = 12, Foreground = Ui.TextTertiary, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
    private readonly TextBlock _chapter = new() { FontSize = 12, Foreground = Ui.TextTertiary, HorizontalAlignment = HorizontalAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 380, FontFeatures = new FontFeatureCollection { FontFeature.Parse("tnum") } };
    // As on Windows: the position in white, the duration a step down, the bar between them fainter still.
    private readonly TextBlock _position = new() { FontSize = 13, Foreground = Brushes.White, FontFeatures = new FontFeatureCollection { FontFeature.Parse("tnum") } };
    private readonly TextBlock _duration = new() { FontSize = 13, Foreground = Ui.Brush("#C7C7C7"), FontFeatures = new FontFeatureCollection { FontFeature.Parse("tnum") } };
    private readonly Timeline _timeline = new();
    private readonly Icon _pauseIcon = new("pause", 24), _volumeIcon = new("volume", 22), _fullscreenIcon = new("fullscreen", 22);
    // The volume slider slides out of the speaker while the pointer is on it, as on Windows (VolumeRevealWidth).
    private readonly Border _volumeReveal = new() { Width = 0, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _volumeHide = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private readonly Slider _volume = new() { Minimum = 0, Maximum = VolumeBoost.Maximum, SmallChange = 5, LargeChange = 5, Width = 112, Focusable = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _volumeText = new() { FontSize = 12, Width = 40, Foreground = Ui.TextTertiary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _next, _tracks, _more, _skip, _skipCancel;
    private readonly StackPanel _skipHost;
    private readonly TextBlock _skipText = new() { VerticalAlignment = VerticalAlignment.Center, FontFeatures = new FontFeatureCollection { FontFeature.Parse("tnum") } };
    /// <summary>The pill already showed the countdown at the last tick: its width is the countdown's.</summary>
    private bool _skipCounted;
    private double _skipLift = double.NaN;
    private readonly LoadingArc _spinner = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromMilliseconds(2600) };
    private readonly DispatcherTimer _click = new() { Interval = TimeSpan.FromMilliseconds(230) };
    private MpvPlayer? _mpv;
    private IVideoSurface? _surface;
    /// <summary>What plays, where it is and what Jellyfin was told, as on Windows.</summary>
    private readonly PlaybackSession _session = new();
    /// <summary>The title in several files playing (« cd1 », « cd2 »), its parts one after the other; null otherwise.</summary>
    private MovieParts? _parts;
    /// <summary>What plays, as the library knows it: for a part of a title in several files (hidden from the library), its title.</summary>
    private MediaItem? PlayingTitle => _session.Item is { } item && _parts is { } parts && parts.Holds(item.Id) ? parts.Title : _session.Item;
    private bool _loaded, _stopped, _controlsShown = true, _initializing;
    private double _lastAudible = 80;
    /// <summary>mpv began playing this title (its first playback-restart): an end of file before it is a failure.</summary>
    private bool _started;
    private int _generation;
    private readonly SkipPlanner _skips = new();
    private readonly SleepTimer _sleep = new();
    private List<MediaItem> _episodes = [];
    // « Regarder ensemble » (WatchGroup), for this playback.
    // Arrow keys pressed in a row are one seek for the group.
    private readonly DispatcherTimer _groupSeekSoon = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _groupPlaySoon = new();
    private double _groupPlayAt;
    /// <summary>Loaded or moved for the group: Jellyfin hears « ready » once the picture is there.</summary>
    private bool _groupReadyPending;
    private DateTimeOffset? _groupStallSince;
    private bool _groupStalled;
    private readonly Squircle _groupPill;
    private readonly TextBlock _groupText = new() { FontSize = 13, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    /// <summary>« Marc a rejoint le groupe », said by the pill until <see cref="_groupMemberUntil"/>.</summary>
    private string? _groupMember;
    private DateTimeOffset _groupMemberUntil;
    private WatchGroup Group => _shell.Group;
    /// <summary>For the self-check.</summary>
    public MpvPlayer? Engine => _mpv;
    /// <summary>« ⋮ » of the bar, for the self-check (the menu opens above it).</summary>
    public Button MoreButton => _more;
    /// <summary>The title and time line, which the bar's menus open 10 px above (self-check).</summary>
    public Control? InfoLine => _info;
    /// <summary>The time, a click away from what is left (self-check).</summary>
    public Button? TimeButton { get; private set; }
    public string TimeShown => $"{_position.Text} / {_duration.Text}";
    public string ChapterLine => (_chapterButton.IsVisible ? _chapterName.Text : "") + (_chapter.Text ?? "");
    public IVideoSurface? Surface => _surface;
    /// <summary>Why the software view replaced OpenGL, when it did (diagnostics, self-check).</summary>
    public string? VideoFallback { get; private set; }
    public bool IsFileLoaded => _loaded;
    /// <summary>Stopped, its file closed: between two episodes, or before it closes.</summary>
    public bool IsStopped => _stopped;
    public double Position => _session.Position;
    public MediaItem? Item => _session.Item;
    /// <summary>The title and the line under it, as the player shows them.</summary>
    public string HeadingText => $"{_title.Text} · {_subtitle.Text}";
    public MediaItem? NextItem => _skips.Next;
    /// <summary>What mpv opened: Jellyfin's address, or a file of this Mac (a copy kept, Jellyfin on this Mac).</summary>
    public string? Location => _stream?.Location;
    /// <summary>The copy kept on this Mac playing, for its subtitle files.</summary>
    private OfflineCopy? _playingCopy;
    public string Volume => _volumeText.Text ?? "";

    public PlayerPage(MainWindow shell)
    {
        _shell = shell;
        _root.Children.Add(_videoHost);
        _root.Children.Add(_spinner);
        // Over the spinner: the title's picture and its name say it (PlayerPage.HouseLights.cs).
        BuildLights();
        _root.Children.Add(StatusPill());

        // Top: back to the library only; the title sits in the bottom bar, as on Windows.
        // « Revenir à la bibliothèque » keeps the film going in the mini-player, with Windows' chevron down; « Fermer » there stops it.
        var back = Ui.IconButton("down", L("Revenir à la bibliothèque · Échap", "Back to the library · Esc"), () => SetMini(true), "player", 22, L("Revenir à la bibliothèque", "Back to the library"));
        back.HorizontalAlignment = HorizontalAlignment.Left;
        _top = new Border
        {
            VerticalAlignment = VerticalAlignment.Top, Padding = new Thickness(24, 18 + shell.TitleBarInset, 24, 40), Child = back,
            Background = Fade(true)
        };

        _next = Ui.IconButton("next-episode", L("Épisode suivant · N", "Next episode · N"), () => { if (_skips.Next is { } next) _ = PlayNextAsync(next); }, "player", 22);
        BuildEpisodeButtons();
        _tracks = Ui.IconButton("subtitles", L("Audio et sous-titres", "Audio and subtitles"), () => { }, "player", 22);
        _more = Ui.IconButton("more", L("Qualité, sous-titres et minuterie", "Quality, subtitles and sleep timer"), () => { }, "player", 22);
        _tracks.Flyout = new Flyout { Placement = PlacementMode.TopEdgeAlignedRight, ShowMode = FlyoutShowMode.Standard };
        _more.Flyout = new Flyout { Placement = PlacementMode.TopEdgeAlignedRight, ShowMode = FlyoutShowMode.Standard };
        ((Flyout)_tracks.Flyout).Opening += (_, _) => { _subtitleView = false; _lookView = false; _subtitleAsk = null; ((Flyout)_tracks.Flyout).Content = TracksMenu(); AboveBar((Flyout)_tracks.Flyout, _tracks); };
        ((Flyout)_more.Flyout).Opening += (_, _) => { ((Flyout)_more.Flyout).Content = FitAbove(MoreMenu()); AboveBar((Flyout)_more.Flyout, _more); };
        MarkWhileOpen(_tracks); MarkWhileOpen(_more);
        var play = new Button { Content = _pauseIcon, Classes = { "player" } }; play.Click += (_, _) => TogglePause();
        ToolTip.SetTip(play, L("Lecture / pause · Espace", "Play / pause · Space"));
        var mute = new Button { Content = _volumeIcon, Classes = { "player" } }; mute.Click += (_, _) => ToggleMute();
        ToolTip.SetTip(mute, L("Couper le son · M", "Mute · M"));
        // 100 % sits at the middle, marked under the track; to the right, the sound is raised without clipping.
        var volumeTrack = new Grid { Width = 112, Margin = new Thickness(6, 0, 8, 0) };
        volumeTrack.Children.Add(new Border { Width = 2, Height = 10, CornerRadius = new CornerRadius(1), Background = Ui.Brush("#797979"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false });
        volumeTrack.Children.Add(_volume);
        ToolTip.SetTip(_volume, L("Au-delà de 100 %, le son est amplifié sans saturer", "Above 100%, the sound is boosted without clipping"));
        Avalonia.Automation.AutomationProperties.SetName(_volume, L("Volume", "Volume"));
        var revealed = Ui.Row(0, volumeTrack, _volumeText); revealed.HorizontalAlignment = HorizontalAlignment.Left;
        _volumeReveal.Child = revealed;
        _volumeReveal.Transitions = [new DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(190), Easing = new Avalonia.Animation.Easings.CubicEaseOut() }];
        var volumeGroup = Ui.Row(0, mute, _volumeReveal);
        volumeGroup.Background = Brushes.Transparent; volumeGroup.Margin = new Thickness(6, 0, 0, 0);
        volumeGroup.PointerEntered += (_, _) => { _volumeHide.Stop(); RevealVolume(true); };
        volumeGroup.PointerExited += (_, _) => HideVolumeSoon();
        _volumeHide.Tick += (_, _) => { _volumeHide.Stop(); if (!volumeGroup.IsPointerOver) RevealVolume(false); };
        volumeGroup.PointerWheelChanged += (_, e) => { ChangeVolume(e.Delta.Y > 0 ? 5 : -5); e.Handled = true; };
        _volume.ValueChanged += (_, e) => VolumeChanged(e.NewValue);
        var fullscreen = new Button { Content = _fullscreenIcon, Classes = { "player" } }; fullscreen.Click += (_, _) => ToggleFullscreen();
        ToolTip.SetTip(fullscreen, L("Plein écran · F", "Full screen · F"));
        // In couch mode the window is always full screen.
        fullscreen.IsVisible = !_shell.InCouchMode;
        // Their icons say what a click does: VoiceOver reads the same, with the shortcut as help.
        Speak(play, _pauseIcon, kind => kind == "play" ? L("Lecture", "Play") : L("Pause", "Pause"), L("Espace", "Space"));
        Speak(mute, _volumeIcon, kind => kind == "mute" ? L("Rétablir le son", "Unmute") : L("Couper le son", "Mute"), "M");
        Speak(fullscreen, _fullscreenIcon, kind => kind == "collapse" ? L("Quitter le plein écran", "Exit full screen") : L("Plein écran", "Full screen"), "F");

        // Bottom bar, as on Windows: title and episode on the left, chapter and time on the right, the timeline, then
        // play, next episode and volume on the left, the menus and fullscreen on the right.
        var left = Ui.Row(6, play, _previous, _next, volumeGroup);
        var miniButton = Ui.IconButton("mini", L("Mini-lecteur · I", "Mini player · I"), () => SetMini(true), "player", 22);
        // « Image dans l’image », as on Windows: the video in its own window, above the others (PlayerPage.Pip.cs).
        var pipButton = Ui.IconButton("pip", L("Image dans l’image : la vidéo dans sa propre fenêtre, au-dessus des autres", "Picture in picture: the video in its own window, above the others"), () => _ = EnterPipAsync(), "player", 22, L("Image dans l’image", "Picture in picture"));
        // The keyboard help (PlayerPage.KeysHelp), left of the episodes as on Windows; not in couch mode.
        var keysButton = Ui.IconButton("keyboard", PlayerKeyboard.ButtonTip, ToggleKeysHelp, "player", 22, L("Raccourcis clavier", "Keyboard shortcuts"));
        keysButton.IsVisible = !_shell.InCouchMode;
        var right = Ui.Row(6, keysButton, _episodesButton, _more, _tracks, miniButton, pipButton, fullscreen);
        var transport = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(-8, 2, -8, 0), Height = 44 };
        left.VerticalAlignment = right.VerticalAlignment = VerticalAlignment.Center;
        transport.Children.Add(left); Grid.SetColumn(right, 2); transport.Children.Add(right);
        var info = _info = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 5) };
        var heading = Ui.Column(0, Heading(_title, episodeLine: false), Heading(_subtitle, episodeLine: true)); heading.VerticalAlignment = VerticalAlignment.Bottom; heading.Margin = new Thickness(0, 0, 32, 0);
        info.Children.Add(heading);
        var time = Ui.Row(0, _position, new TextBlock { Text = " / ", FontSize = 13, Foreground = Ui.Faint }, _duration);
        // A click on the time shows what is left instead of what is played, kept (maquette B, 2026-11-14, as on Windows).
        var timeButton = new Button { Content = time, Classes = { "timelink" }, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 0, 0) };
        Avalonia.Automation.AutomationProperties.SetName(timeButton, L("Temps écoulé ou restant", "Time played or left"));
        timeButton.Click += (_, _) => { _shell.Settings.TimeLeft = !_shell.Settings.TimeLeft; _shell.Profile.SaveSettings(_shell.Settings); ShowTime(_session.Position); ShowControls(); };
        TimeButton = timeButton;
        BuildChapterLink();
        var chapterLine = Ui.Row(0, _chapterButton, _chapter); chapterLine.HorizontalAlignment = HorizontalAlignment.Right;
        var timeColumn = Ui.Column(0, chapterLine, timeButton); timeColumn.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(timeColumn, 1); info.Children.Add(timeColumn);
        _timeline.Seek += seconds => Scrub(_timeline, seconds);
        var body = Ui.Column(0, info, _timeline, transport);
        _bottom = new Border { VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(24, 110, 24, 14), Child = body, Background = Fade(false) };
        _chrome.Children.Add(_top); _chrome.Children.Add(_bottom);
        foreach (var part in new Control[] { _top, _bottom }) part.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(200) }];
        _root.Children.Add(_chrome);

        _skip = new Button { Classes = { "pill" }, Content = Ui.Row(10, _skipText, new Icon("skip", 16) { VerticalAlignment = VerticalAlignment.Center }), IsVisible = false };
        _skip.Click += (_, _) => Skip();
        _skipText.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) Avalonia.Automation.AutomationProperties.SetName(_skip, _skipText.Text); };
        _skipCancel = new Button { Classes = { "pill" }, Content = L("Annuler", "Cancel"), IsVisible = false, Margin = new Thickness(0, 0, 10, 0) };
        _skipCancel.Click += (_, _) => StayForAll();
        ToolTip.SetTip(_skipCancel, L("Rester sur cet épisode", "Stay on this episode"));
        _miniSkip.Skip += Skip; _miniSkip.Stay += StayForAll;
        _skipHost = Ui.Row(0, MakeNextCard(), _skipCancel, _skip);
        _skipHost.HorizontalAlignment = HorizontalAlignment.Right; _skipHost.VerticalAlignment = VerticalAlignment.Bottom; _skipHost.Margin = new Thickness(0, 0, 36, 36);
        _skipHost.Transitions = [new ThicknessTransition { Property = MarginProperty, Duration = TimeSpan.FromMilliseconds(260), Easing = new Avalonia.Animation.Easings.CubicEaseOut() }];
        _root.Children.Add(_skipHost);
        // « Regarder ensemble »: what the group is doing, top center, on the row of the chevron as on Windows (ShowGroup).
        _groupPill = new Squircle
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(120, 20 + shell.TitleBarInset, 120, 0),
            Padding = new Thickness(13, 8, 16, 8), CornerRadius = new CornerRadius(18), Background = Ui.Brush("#E0161616"), BorderBrush = Ui.Brush("#30FFFFFF"), BorderThickness = new Thickness(1),
            IsHitTestVisible = false, IsVisible = false, Opacity = 0, Child = Ui.Row(9, new Icon("users", 16) { VerticalAlignment = VerticalAlignment.Center }, _groupText),
            Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(200) }]
        };
        AutomationProperties.SetLiveSetting(_groupText, AutomationLiveSetting.Polite);
        _root.Children.Add(_groupPill);
        Content = BuildMini(_root);

        _tick.Tick += (_, _) => Tick();
        _hide.Tick += (_, _) => { _hide.Stop(); SetControls(false); };
        _click.Tick += (_, _) => { _click.Stop(); TogglePause(); _clickToggled = true; };
        _dockTimer.Tick += (_, _) => DockTick();
        AttachedToVisualTree += (_, _) => FollowPointer(true);
        DetachedFromVisualTree += (_, _) => { FollowPointer(false); _dockTimer.Stop(); CloseMenus(); };
        // On a Mac the player's full screen is the window's: its button follows the window (⌃⌘F, the green button), and a
        // window already full screen before the player stays so after it (M2-1).
        _fullScreenBefore = shell.WindowState == WindowState.FullScreen;
        AttachedToVisualTree += (_, _) => { _shell.PropertyChanged += WindowStateChanged; ShowFullScreenState(); };
        DetachedFromVisualTree += (_, _) => _shell.PropertyChanged -= WindowStateChanged;
        _groupSeekSoon.Tick += (_, _) => { _groupSeekSoon.Stop(); if (Group.PlaysFor(this)) Group.Send("Seek", new JsonObject { ["PositionTicks"] = WatchGroup.Ticks(_session.Position) }); };
        _groupPlaySoon.Tick += (_, _) => { _groupPlaySoon.Stop(); if (Group.PlaysFor(this)) { MoveForGroup(_groupPlayAt); QuietPause(false); AnchorGroupPlay(_groupPlayAt); } };
        _videoHost.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(_videoHost).Properties.IsLeftButtonPressed) return;
            if (SwallowsPress()) { e.Handled = true; return; }
            _click.Stop();
            // A double click is two presses on the picture. The press that closed a menu went to Avalonia's dismiss
            // layer, never here, but counts in the click count: the quick press after it is a first click.
            var twice = e.ClickCount >= 2 && _pictureClickAt is { } previous && e.Timestamp - previous <= DoubleClickTime();
            _pictureClickAt = e.Timestamp;
            // The click that brings Mira to the front, or one in the band of a bar while the controls are hidden (the
            // shown bars take their clicks): the controls show, the film never pauses.
            if (Environment.TickCount64 - _shell.ActivatedAt < 400 || !_mini && InBarBand(e.GetPosition(_chrome))) { ShowControls(); return; }
            if (_mini) { MiniPressed(e, twice); return; }
            // A double click toggles fullscreen; a single one, after a short wait, pauses or resumes.
            if (!twice) { _clickToggled = false; _click.Start(); return; }
            // A slow double click (macOS's interval is up to 2 s, the wait for a single click 230 ms): its first press
            // already paused or resumed. The double click is fullscreen alone, so that first toggle is undone.
            if (_clickToggled) TogglePause();
            _clickToggled = false; ToggleFullscreen();
        };
        PointerMoved += (_, e) => { if (_lights is not null) LightsPointerMoved(e.GetPosition(this)); else ShowControls(); };
        _videoHost.PointerMoved += (_, e) => { if (_mini) MiniMoved(e); };
        _videoHost.PointerReleased += (_, e) => { if (_mini) MiniReleased(e); };
        _videoHost.PointerCaptureLost += (_, _) => { if (_mini) MiniLost(); };
        AttachCaptureMenu();
        PointerExited += (_, _) => { if (_mini) ShowMiniControls(false); };
        _initializing = true; _volume.Value = VolumeBoost.Clamp(shell.Settings.Volume); _initializing = false;
        if (_volume.Value > 0) _lastAudible = _volume.Value;
        ShowVolume();
        ListenToTrackpad();
    }
    /// <summary>The places of the top and bottom bars, their shades included, shown or not.</summary>
    /// <summary>The progress bar (self-check: what the pointer hits along it).</summary>
    public Control ProgressBar => _timeline;
    public void ShowControlsForCheck() => ShowControls();
    public void HideControlsForCheck() { _hide.Stop(); SetControls(false); }
    /// <summary>Where the subtitles go while the bottom bar shows (self-check); null where their own place is already above it.</summary>
    public int? BarLift => _barLift;
    public bool InBarBand(Point point) => _top.Bounds.Contains(point) || _bottom.Bounds.Contains(point);
    /// <summary>When the picture was last pressed (Avalonia's timestamp, in ms).</summary>
    private ulong? _pictureClickAt;
    /// <summary>The single click's wait ran out and paused or resumed: the second press of a double click undoes it.</summary>
    private bool _clickToggled;
    /// <summary>macOS's double-click interval (System Settings → Accessibility), 0.5 s where it is not known.</summary>
    private ulong DoubleClickTime() => (ulong)(TopLevel.GetTopLevel(this)?.PlatformSettings?.GetDoubleTapTime(PointerType.Mouse).TotalMilliseconds ?? 500);
    /// <summary>The shade behind a bar, as on Windows: no line where it ends (<see cref="PlayerShades"/>).</summary>
    internal static LinearGradientBrush Fade(bool top)
    {
        var brush = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
        foreach (var (offset, alpha) in PlayerShades.Stops(top)) brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(alpha * 255), 0, 0, 0), offset));
        return brush;
    }

    // —— Start and stop ——
    /// <summary>
    /// Opens <paramref name="item"/> (a series: its next episode); false when there is nothing to show (no account), a
    /// start that fails saying why on its own screen (PlayerPage.Failure.cs). A start overtaken meanwhile (another title
    /// in this player, or the player stopped) gives way and is true: what overtook it shows its own, and the player that
    /// plays it must not be closed for this one. With <paramref name="groupStart"/>, for the group: there, paused until
    /// Jellyfin says when to play.
    /// </summary>
    /// <param name="trailerDone">The film after its trailer (« Bande-annonce avant le film »): never its trailer again.</param>
    /// <summary>« Watch now » (MainWindow.WatchNow.cs): the file read as it arrives, through the extension; null for a title of the library.</summary>
    public LiveSource? Live { get; set; }

    public async Task<bool> StartAsync(MediaItem item, bool fromStart = false, long? groupStart = null, bool trailerDone = false)
    {
        // Closed while its previous title let go (the next episode, the film after its trailer): it stays closed, nothing
        // plays behind the library with no player to stop it.
        if (!ReferenceEquals(_shell.Player, this)) return true;
        if (_shell.Session is not { } session) return false;
        var generation = ++_generation;
        _stopped = false; _loaded = false; _session.Reported = false; _session.Failure = null; ResetMarkers();
        // The title after another in this player; the first one's lights go down as the player opens (MainWindow.PlayAsync).
        if (_begun) DimLights(item);
        _begun = _begun || _lights is null;
        _spinner.IsVisible = true; ShowControls();
        try
        {
            if (Live is { } live) return await StartLiveAsync(item, live, generation);
            if (item.Type == "Series") item = await EpisodeOfAsync(session, item);
            // A title in several files: its parts one after the other, each under its own id; « Lecture » resumes in the
            // part left halfway (MovieParts). Not for a group, whose queue Jellyfin keeps.
            var nextPart = _parts is { } playing && playing.Holds(item.Id) && item.Id != playing.Title.Id;
            if (groupStart is not null) _parts = null;
            else if (MovieParts.Has(item))
            {
                _parts = await PartsAsync(session, item) ?? await _shell.KeptPartsAsync(item);
                if (generation != _generation) return true;
                if (_parts is not null) item = _parts.Start(fromStart);
            }
            else if (_parts?.Holds(item.Id) != true) _parts = null;
            var start = groupStart is { } ticks ? ticks / 1e7 : PlaybackSession.StartAt(item, remember: _shell.Settings.RememberPosition && !fromStart, back: _shell.Settings.ResumeBack);
            // Jellyfin on this same Mac: its file directly; otherwise the file as it is, or Jellyfin's conversion under the
            // quality chosen (PlayerPage.Stream.cs).
            // Kept on this Mac (« Garder sur ce Mac »): its file, with or without Jellyfin; the progress goes as usual.
            // « Bande-annonce avant le film »: its trailer kept on the server first, the film waiting behind the pill.
            MediaItem? film = null;
            if (!trailerDone && groupStart is null && Trailers.PlaysFirst(_shell.Settings.TrailerFirst, item, start, Group.Active, _shell.KeptCopy(item.Id) is not null)
                && await TrailerOfAsync(session, item) is { } trailer)
            {
                if (generation != _generation) return true;
                film = item; item = trailer; start = 0;
            }
            var kept = _shell.KeptCopy(item.Id);
            // The series' tracks, read once: Jellyfin's conversion, mpv's audio order before the file opens, then the tracks.
            var memory = await SeriesMemoryAsync(session, item);
            var stream = kept is not null ? new ServerStream(kept.Source ?? new MediaSource(), Guid.NewGuid().ToString("N"), kept.VideoPath, null, false, null, null, 0, [])
                : await ServerStreams.OpenAsync(session.Client, _shell.Speed, _shell.Settings.Quality, item, new StreamWish(start, Memory: memory), _shell.Settings.AudioLanguage, FileHere);
            if (generation != _generation) return true;
            UseStream(stream); _playingCopy = kept; _startTracks = memory;
            _session.Begin(item, stream.Source, stream.PlaySessionId, start, stream.PlayMethod); _started = false;
            // The next part after the end of one: the same title goes on, not a new start for « Tu regardes toujours ? ».
            if (!nextPart) _stillWatching.Started(DateTimeOffset.Now, _nextByItself);
            _nextByItself = false;
            _skips.Film = film;
            var shown = film ?? _parts?.Title ?? item;
            _title.Text = shown.DisplayTitle; _subtitle.Text = film is not null ? Trailers.Playing : _parts is { } parts ? parts.Subtitle(item.Id) : PlayerText.Subtitle(item);
            TellTitle(shown, _title.Text, _subtitle.Text);
            TellLights(shown, film is not null ? Trailers.Playing : _parts?.Title.Type == "Movie" ? _parts.Label(item.Id) : null);
            _next.IsEnabled = false; ShowEpisodeButtons(_parts?.Title ?? item);

            await OpenEngineAsync();
            if (generation != _generation) return true;
            if (_mpv is null) return false;
            // In a group: loaded paused, « ready » once there (GroupRestarted), played when Jellyfin says.
            _groupReadyPending = groupStart is not null; _groupStallSince = null; _groupStalled = false;
            if (groupStart is not null) { Group.SetAway(false); Group.Report("Buffering", _session.Position, false); }
            _fileOpen = true;
            // Another try from « Lecture impossible »: its screen leaves as the file opens.
            if (FailureShown) { HideFailure(); ShowControls(); }
            // A speed « Sync automatically » found was this title's subtitles' only.
            _mpv.Set("sub-speed", "1");
            // The audio last chosen in the series first: mpv opens the file in it instead of switching once it plays.
            if (!stream.Converted && memory?.Audio is { } language) _mpv.Set("alang", TrackLanguages.Leading(language, _shell.Settings.AudioLanguage));
            _mpv.Load(stream.Location, _session.Position, stream.Authorization, paused: groupStart is not null);
            _session.LastReport = DateTimeOffset.Now;
            _tick.Start();
            _ = LoadMarkersAsync(session, item, generation);
            _ = LoadSubtitleSearchAsync(session, generation); _ = LoadSubtitleDeletionAsync(session, generation);
            _ = LoadSubtitleSyncAsync(session, generation);
            _ = LoadKeptSyncAsync(session, item, generation);
            return true;
        }
        catch (Exception ex) when (Errors.Expected(ex) || ex is InvalidOperationException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            if (generation != _generation) return true;
            var started = L("La lecture n’a pas pu démarrer. ", "Playback couldn’t start. ");
            if (ex is IOException or FileNotFoundException) await FailAsync(started + ex.Message, item);
            // An engine that does not load will not load on another try either.
            else if (ex is InvalidOperationException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
                await FailAsync(L("La lecture n’a pas pu démarrer : le moteur mpv de Mira.app ne s’est pas chargé. Réinstalle Mira depuis son image disque.", "Playback couldn’t start: Mira.app’s mpv engine didn’t load. Reinstall Mira from its disk image."), item, retry: false);
            // Jellyfin not reached: through « Tailscale intégré », why, with what helps.
            else
            {
                _shell.NotAnswered(ex);
                if (_shell.Tailnet.Says(session.Connection.Server, ex) is { } said) await FailAsync(said.Text, item, said.Action, said.Act);
                else await FailAsync(started + Errors.Friendly(ex), item);
            }
            return true;
        }
    }
    /// <summary>
    /// The parts of a title in several files; none when Jellyfin does not give them (out of reach: those kept on this Mac
    /// with it, <see cref="MainWindow.KeptPartsAsync"/>).
    /// </summary>
    private static async Task<MovieParts?> PartsAsync(Session session, MediaItem title)
    {
        try { return new MovieParts(title, await session.Client.AdditionalPartsAsync(title.Id)); }
        catch (Exception ex) when (Errors.Expected(ex)) { return null; }
    }
    /// <summary>
    /// What « Continuer à regarder » and the recent list keep of what stopped: itself, or for a later part of a title in
    /// several files (hidden from the library), its title.
    /// </summary>
    private MediaItem Remembered(MediaItem item) =>
        _parts is { } parts && parts.Holds(item.Id) && item.Id != parts.Title.Id
            ? parts.Title with { UserData = parts.Title.UserData with { LastPlayedDate = item.UserData.LastPlayedDate } }
            : item with { UserData = item.UserData with { } };
    /// <summary>The episode Lecture opens on a series: Jellyfin's next one, else <see cref="EpisodePages.Start"/> (one in progress, the first unwatched, the first: specials last).</summary>
    public static async Task<MediaItem> EpisodeOfAsync(Session session, MediaItem series)
    {
        var next = await session.NextEpisodeAsync(series.Id);
        if (next is null)
        {
            var episodes = (await session.EpisodesAsync(series.Id)).Items;
            await Task.Run(() => Errors.TryCache(() => session.Store.ApplyLocalProgress(episodes)));
            next = EpisodePages.Start(episodes);
        }
        return next ?? throw new IOException(L("Aucun épisode disponible.", "No episode available."));
    }
    /// <summary>mpv and the view it draws into: OpenGL, else (no OpenGL, or MIRA_SOFTWARE_VIDEO set) in software.</summary>
    private async Task OpenEngineAsync()
    {
        var opening = _generation;
        await ReleaseEngineAsync();
        // The engine before, of this player or another title's, ended first (Destroy).
        await s_released;
        // Still over the page left: the video comes once the title's picture covers it all.
        if (_lightsAlone is { } alone) await alone.Task;
        // Stopped, or another title asked for, meanwhile: that start makes its own engine.
        if (opening != _generation) return;
        var player = new MpvPlayer(_shell.Settings, picture: PictureForPlayback());
        _mpv = player;
        // « Décalage de l’audio », kept from one title to the next until Mira quits, as on Windows.
        if (_shell.AudioDelay != 0) player.Set("audio-delay", _shell.AudioDelay.ToString(CultureInfo.InvariantCulture));
        if (_shell.Muted) player.Set("mute", "yes");
        player.FileLoaded += FileLoaded;
        var generation = _generation;
        player.PlaybackRestarted += () => { if (generation == _generation && ReferenceEquals(_mpv, player)) { _started = true; RaiseVideo(); } _session.LastReport = DateTimeOffset.MinValue; _pictureUnsteady = true; GroupRestarted(); };
        player.Ended += eof =>
        {
            // The stream replaced by its reopening (another quality or track, the connection back): not an end.
            if (_skipEnds > 0) { _skipEnds--; return; }
            _fileOpen = false;
            // The stream opened again could not load: an end, never that of the title.
            var ended = eof && !_reloading;
            // The Mac asleep or woken, a stuck stream being opened again: the old connection's end, nothing more.
            var interrupted = _asleep || _waking || _recovering;
            Dispatcher.UIThread.Post(() => _ = EndedAsync(ended, generation, interrupted));
        };
        player.Error += message => _session.Failure = message;
        // A Mac whose OpenGL drew the picture grey before: what brought it back (PlayerPage.Picture.cs).
        var repair = _shell.Settings.VideoRepair;
        IVideoSurface surface = Environment.GetEnvironmentVariable("MIRA_SOFTWARE_VIDEO") is { Length: > 0 } || repair >= 3 ? new SoftwareVideoView() : new VideoView();
        if (repair >= 1) Repair(player, surface, repair);
        _greyFlat = 0;
        var attached = await AttachAsync(surface, player);
        if (await GaveWayAsync(surface, player)) return;
        if (!attached && surface is VideoView gl)
        {
            VideoFallback = gl.Problem ?? (gl.Initialized ? L("contexte de rendu mpv non créé", "mpv render context not created") : L("OpenGL indisponible dans cette fenêtre", "OpenGL unavailable in this window"));
            // This window has no OpenGL: the software view always works.
            await DetachAsync(surface);
            if (await GaveWayAsync(surface, player)) return;
            surface = new SoftwareVideoView();
            if (!await AttachAsync(surface, player)) throw new InvalidOperationException(L("Aucun rendu vidéo disponible.", "No video rendering available."));
        }
        player.SetLevel(_volume.Value);
    }
    /// <summary>
    /// The engine let go while its view waited for its first frame (stopped, or another title asked for): its view goes,
    /// and the engine too if nothing freed it yet. Never handed to another view: mpv, destroyed, has no handle any more.
    /// </summary>
    private async Task<bool> GaveWayAsync(IVideoSurface surface, MpvPlayer player)
    {
        if (ReferenceEquals(_mpv, player)) return false;
        await DetachAsync(surface);
        Destroy(player);
        return true;
    }
    /// <summary>mpv's view into <paramref name="host"/>: by default the player's place, or the small window while it is open (PlayerPage.Pip.cs).</summary>
    private async Task<bool> AttachAsync(IVideoSurface surface, MpvPlayer player, Panel? host = null)
    {
        _surface = surface;
        (host ?? VideoPanel).Children.Add(surface.View);
        try { return await surface.AttachAsync(player).WaitAsync(TimeSpan.FromSeconds(4)); }
        catch (TimeoutException) { return false; }
    }
    private async Task DetachAsync(IVideoSurface surface)
    {
        // Leaving the window frees mpv's render context with OpenGL current (VideoView.OnOpenGlDeinit).
        (surface.View.Parent as Panel)?.Children.Remove(surface.View);
        surface.Release();
        await Task.Yield();
        if (_surface == surface) _surface = null;
    }
    private async Task ReleaseEngineAsync()
    {
        _tick.Stop();
        if (_surface is { } surface) await DetachAsync(surface);
        if (_mpv is { } mpv) { _mpv = null; Destroy(mpv); }
    }
    /// <summary>
    /// The engines let go and still ending. mpv_terminate_destroy waits for mpv's threads and its sound output, tens to
    /// hundreds of milliseconds during which the closing player and the library stood still on the interface's thread
    /// (smoothness, 2026-12-06): it now runs on the thread pool, as on Windows. Static: each title has its own player
    /// page, and the next one's engine waits for these (OpenEngineAsync), as quitting does (StopAsync).
    /// </summary>
    private static Task s_released = Task.CompletedTask;
    /// <summary>
    /// Here, after its view freed the render context (DetachAsync): the engine let go, every later call to it doing
    /// nothing (<see cref="MpvClient.Release"/>); its end off the interface's thread.
    /// </summary>
    private static void Destroy(MpvPlayer mpv)
    {
        var destroy = Task.Run(mpv.Release());
        s_released = s_released.IsCompleted ? destroy : Task.WhenAll(s_released, destroy);
    }

    /// <summary>Stops playback, reporting where it stopped (or that it ended) and remembering it for Continuer à regarder.</summary>
    /// <summary>
    /// The player's menus closed with it: on macOS each is a window of its own, floating above every app, that would
    /// otherwise stay alone on the desktop (« Search for subtitles » still waiting for Jellyfin when the player closed).
    /// </summary>
    private void CloseMenus() { _subtitleView = false; _lookView = false; foreach (var button in new[] { _tracks, _more, _episodesButton, _chapterButton }) button.Flyout?.Hide(); }
    public async Task StopAsync(bool completed = false)
    {
        if (_stopped) return;
        _stopped = true; var generation = ++_generation; ForgetStream(); CloseMenus();
        _tick.Stop(); _hide.Stop(); _click.Stop(); _groupSeekSoon.Stop(); _groupPlaySoon.Stop(); Cursor = Cursor.Default;
        SleepGuard.Set(false);
        var session = _shell.Session;
        if (_loaded && _mpv is not null && !completed) _session.Position = Reported(_mpv.Number("time-pos", _session.Position));
        completed = _session.Completes(_loaded, completed);
        if (_session.Reported && session is not null) { _session.Reported = false; await session.Sync.RecordAsync(completed ? "complete" : "stop", Report()); }
        if (_loaded && Live is null && _session.Item is { } item && session is not null)
        {
            item.UserData.Played = item.UserData.Played || completed;
            item.UserData.PlaybackPositionTicks = completed ? 0 : TimeSpan.FromSeconds(Math.Max(0, _session.Position)).Ticks;
            item.UserData.LastPlayedDate = DateTimeOffset.UtcNow;
            var snapshot = Remembered(item);
            // The engine is released below whatever the cache says: a full disk only loses this row for the next start.
            await Task.Run(() => Errors.TryCache(() => session.Store.RememberPlayback(snapshot)));
        }
        if (_mpv is not null) _shell.Settings.Volume = _mpv.Level;
        _loaded = false;
        // « Now Playing » keeps the title, stopped, until the next one or the player closes.
        TellNowPlaying();
        // To black first (the next title); another one that started meanwhile has let this engine go itself.
        await _darkened;
        if (generation == _generation) await ReleaseEngineAsync();
        // Quitting: mpv ended before the process does.
        if (_shell.IsClosing) await s_released;
    }
    /// <summary>
    /// macOS quits Mira at once (shutting down, restarting, logging out): what <see cref="StopAsync"/> keeps, without
    /// waiting for anything. Paused, so that nothing plays on while the Mac closes; where it was queued for Jellyfin (sent
    /// now if Jellyfin answers in time, otherwise by the next launch) and kept for « Continuer à regarder ». The engine is
    /// left to the process's end.
    /// </summary>
    public void KeepAtQuit()
    {
        if (_stopped) return;
        _stopped = true; ++_generation;
        _tick.Stop(); _hide.Stop(); _click.Stop(); _groupSeekSoon.Stop(); _groupPlaySoon.Stop();
        SleepGuard.Set(false);
        var session = _shell.Session;
        if (_loaded && _mpv is { } mpv) { _session.Position = Reported(mpv.Number("time-pos", _session.Position)); mpv.Set("pause", "yes"); }
        var completed = _session.Completes(_loaded, false);
        // Written to SQLite on a worker thread, waited for here; its sending to Jellyfin is not.
        if (_session.Reported && session is not null) { _session.Reported = false; session.Sync.RecordAsync(completed ? "complete" : "stop", Report()).Wait(TimeSpan.FromSeconds(1.5)); }
        if (_loaded && Live is null && _session.Item is { } item && session is not null)
        {
            item.UserData.Played = item.UserData.Played || completed;
            item.UserData.PlaybackPositionTicks = completed ? 0 : TimeSpan.FromSeconds(Math.Max(0, _session.Position)).Ticks;
            item.UserData.LastPlayedDate = DateTimeOffset.UtcNow;
            var snapshot = Remembered(item);
            Errors.TryCache(() => session.Store.RememberPlayback(snapshot));
        }
        if (_mpv is not null) _shell.Settings.Volume = _mpv.Level;
    }
    private async Task EndedAsync(bool eof, int generation, bool interrupted = false)
    {
        if (generation != _generation || _stopped) return;
        if (interrupted) { _loaded = false; _session.Failure = null; _spinner.IsVisible = true; return; }
        // « Watch now » cut before its end (a piece waited for too long): opened again at the same minute by the window.
        if (Live is not null && eof && _session.Duration > 0 && _session.Position < _session.Duration - 15 && _shell.LiveCut(this, _session.Position)) { _spinner.IsVisible = true; return; }
        // A stream from Jellyfin that stopped before the end of its title: the connection, as on Windows and Mira web.
        if (StreamCut()) { _ = RecoverStreamAsync(generation); return; }
        // An end of file before mpv ever played it (black, at 0:00): the file could not play, never its end. Taken for one
        // on Windows, it was marked watched and the next episode started, which ended the same way: five in a row.
        if (eof && !_started) { eof = false; _session.Failure ??= L("La vidéo s’est arrêtée avant sa première image.", "The video stopped before its first frame."); }
        // A file read here that ends long before its length (incomplete, its drive gone): never its end either.
        var steady = !_session.Paused && !_timeline.Dragging && !_scrubbing && DateTimeOffset.UtcNow - _lastSeek > StreamRecovery.SeekSettled;
        if (StreamRecovery.FileCut(eof, Streaming, Live is not null, steady, _session.Position, _session.Duration)) { eof = false; _session.Failure ??= StreamRecovery.FileCutText; }
        var error = _session.Failure; var next = _skips.Next; var stay = _skips.Stay; var film = _skips.Film;
        if (eof && _session.Duration > 0) _session.Position = _session.Duration;
        // A title in several files: its next part right away, in the same player (« Arrêter à la fin » waits for its last part).
        if (eof && _session.Item is { } played && _parts?.After(played.Id) is { } part) { await PlayNextAsync(part, completed: true); return; }
        // « Arrêter à la fin de l’épisode »: this one was the last.
        var last = eof && _sleep.AtEnd;
        if (last) _sleep.Clear();
        // The trailer over (or unreadable): its film, as at the cinema.
        if (film is not null && (eof || error is not null) && !last) { await PlayFilmAsync(film); return; }
        // The last part of an episode in several files: the episode after its title.
        if (eof && _shell.Settings.AutoNext && !last && !stay && Live is null && PlayingTitle is { Type: "Episode" } title && (next ?? await NextAfterAsync(title)) is { } following)
        {
            // « Tu regardes toujours ? »: three episodes in a row with nothing touched, the next one waits for an answer.
            if (AsksStillWatching()) { await AskStillWatchingAsync(following); return; }
            _nextByItself = true; await PlayNextAsync(following, completed: true); return;
        }
        if (error is not null) { await FailAsync(error, _session.Item); return; }
        await StopAsync(eof);
        await _shell.CloseOverlayPlayerAsync(this);
    }
    private async Task<MediaItem?> NextAfterAsync(MediaItem current)
    {
        if (_shell.Session is not { } session || current.SeriesId is null) return null;
        try { var episodes = (await session.EpisodesAsync(current.SeriesId)).Items; return EpisodePages.After(episodes, current.Id); }
        catch (Exception ex) when (Errors.Expected(ex)) { return OfflineCopies.NextEpisode(_shell.OfflineCopiesKept, current)?.Item; }
    }
    /// <summary>The next episode in this same player: the window stays as it is (fullscreen included).</summary>
    private async Task PlayNextAsync(MediaItem next, bool completed = false)
    {
        var forGroup = Group.PlaysFor(this);
        // Closed meanwhile: the group is not asked for the next title either.
        if (!await StopForNextAsync(completed || _skips.ToNext && _skips.Active is not null)) return;
        if (forGroup)
        {
            // Jellyfin puts it on for the whole group, this Mac included (PlayForGroupAsync); the player waits for it.
            if (await Group.AskAsync(next, fromStart: false)) { WaitForGroupTitle(); return; }
            if (!await StartAsync(next, groupStart: Group.Queue?.StartTicks ?? 0)) await _shell.CloseOverlayPlayerAsync(this);
            return;
        }
        if (!await StartAsync(next)) await _shell.CloseOverlayPlayerAsync(this);
    }
    /// <summary>
    /// The film after its trailer, in this same player: from its first second, as the trailer only plays then
    /// (<see cref="Trailers.PlaysFirst"/>). Without it, « Depuis le début » on a film left halfway played the trailer,
    /// then resumed the film where it was left.
    /// </summary>
    private async Task PlayFilmAsync(MediaItem film)
    {
        if (!await StopForNextAsync()) return;
        if (!await StartAsync(film, fromStart: true, trailerDone: true)) await _shell.CloseOverlayPlayerAsync(this);
    }
    /// <summary>
    /// The trailer kept on the server for <paramref name="film"/>; null when there is none, or Jellyfin did not answer in
    /// time: the film starts as usual, never held up by its trailer.
    /// </summary>
    private static async Task<MediaItem?> TrailerOfAsync(Session session, MediaItem film)
    {
        try { return (await session.Client.LocalTrailersAsync(film.Id, session.Lifetime).WaitAsync(TimeSpan.FromSeconds(4))).FirstOrDefault(); }
        catch (Exception ex) when (Errors.Expected(ex) || ex is TimeoutException) { return null; }
    }
    /// <summary>The group's next title, in this same player.</summary>
    public async Task PlayForGroupAsync(MediaItem item, long start)
    {
        if (!await StopForNextAsync()) return;
        if (!await StartAsync(item, groupStart: start)) await _shell.CloseOverlayPlayerAsync(this);
    }
    /// <summary>Between two titles of the group: the player closes if Jellyfin never sends the next one.</summary>
    private void WaitForGroupTitle()
    {
        _spinner.IsVisible = true; ShowControls();
        var generation = _generation;
        DispatcherTimer.RunOnce(() => { if (_stopped && generation == _generation && ReferenceEquals(_shell.Player, this)) _ = _shell.CloseOverlayPlayerAsync(this); }, TimeSpan.FromSeconds(8));
    }

    private async void FileLoaded()
    {
        if (_mpv is not { } mpv || _session.Item is null || _shell.Session is not { } session) return;
        var generation = _generation;
        var reopened = _reloading; _reloading = false; _recoveryLoad = false; EndGroupCatchup(); _starvedSince = null; _buffering = false; ShowStatus(_qualityLowered, 6); _qualityLowered = null;
        _loaded = true; _spinner.IsVisible = false;
        // A file opened again may be in a new engine: what « Sync the season » kept, applied again.
        _keptApplied = null; _keptDue = true;
        SayAudioMissing();
        _session.Paused = mpv.Flag("pause"); _session.Duration = mpv.Number("duration", _session.Duration); _session.Position = mpv.Number("time-pos", _session.Position);
        _stallFrom = _session.Position;
        _skips.FileChapters = mpv.Chapters(); Rebuild();
        ShowControls();
        // Opened again (another quality, the connection back): the same playback goes on for Jellyfin, told at the next
        // tick under its new session.
        _session.LastReport = reopened ? DateTimeOffset.MinValue : DateTimeOffset.Now;
        // The tracks before the report (2026-12-06): Jellyfin's subtitle files asked for first, so they come while the
        // start is written; the series' audio at once, the subtitles once those files are in (ChooseStartTracksAsync).
        _forcedFiles.Clear(); _besideSubtitles.Opened(null, []);
        var fetched = new List<Task>(); var asked = new List<(string Address, MediaStream Stream)>();
        if (_stream is { } stream)
        {
            // Subtitles fetched from Jellyfin take the token in their header too (its file on this Mac opens without it), and
            // through Built-in Tailscale its proxy's credentials (MpvClient.SetAuthorization keeps them).
            mpv.SetAuthorization(session.Client.AuthorizationHeader);
            // The subtitle files kept beside a copy.
            if (_playingCopy is { } copy && copy.Item.Id == _session.Item.Id)
                foreach (var subtitle in copy.Subtitles)
                {
                    var file = Path.Combine(copy.Folder, subtitle.File);
                    if (mpv.TryCommand("sub-add", file, "auto", subtitle.Title ?? "", subtitle.Language ?? "") && copy.Forced(subtitle)) _forcedFiles.Add(file);
                }
            // External subtitles supplied by Jellyfin; a conversion's come when chosen.
            else if (!stream.Converted)
                foreach (var (track, path) in ServerStreams.Beside(stream.Source, converted: false))
                {
                    // Sent without waiting: a request to Jellyfin, which mpv answers once the file is open (MpvClient.CommandAsync).
                    var url = session.Client.ServerUri(path).AbsoluteUri;
                    if (track.IsForced) _forcedFiles.Add(url);
                    asked.Add((url, track));
                    fetched.Add(mpv.CommandAsync("sub-add", url, "auto", track.AddedTitle, track.Language ?? ""));
                }
            if (!reopened && _converted is null && _startTracks is { } memory && SeriesTracks.Choose(mpv.Get("track-list"), memory).Audio is { } audio && audio != mpv.Get("aid")) mpv.Set("aid", audio);
        }
        // A « Watch now » isn't in Jellyfin yet: nothing to report of it.
        if (!reopened && Live is null) { _session.Reported = true; await session.Sync.RecordAsync("start", Report()); }
        if (generation != _generation || _mpv is null || _stream is null) return;
        // The start tracks are chosen among all of them: mpv never picks one added later.
        if (fetched.Count > 0) { await Task.WhenAll(fetched); if (generation != _generation || _mpv is null) return; }
        // Each file asked, by the number mpv gave its track (« Delete this file? »).
        if (asked.Count > 0) _besideSubtitles.Opened(_mpv.Get("track-list"), asked);
        await ChooseStartTracksAsync(session, reopened, generation);
    }
    private PlaybackReport Report() => _session.Report(_mpv?.Level ?? _volume.Value, _mpv?.Flag("mute") ?? false);

    // —— Every 100 ms ——
    private bool _tickBusy;
    private async void Tick()
    {
        if (_mpv is not { } mpv) return;
        // Before mpv is asked anything, even while the previous tick still awaits its report: only a Mac asleep stops the ticks.
        NoticeSleep();
        if (_tickBusy) return;
        _tickBusy = true;
        try
        {
            mpv.Poll(); ShowGroup();
            // The video on its way to or from the small window, paused for that moment: never a pause for the group.
            if (_mpv is null || !_loaded || _stopped || _pipMoving) return;
            ShowBuffering(mpv); WatchStall(); WatchSlowConnection(); KeepTracks(mpv);
            _session.Position = Reported(mpv.Number("time-pos", _session.Position)); _session.Duration = mpv.Number("duration", _session.Duration);
            _recovery.Played(_session.Position);
            var paused = PictureCapture.PausedThrough(mpv.Flag("pause"), _session.Paused, Environment.TickCount64, _steppingUntil);
            SleepGuard.Set(!paused);
            if (paused != _session.Paused) { _session.Paused = paused; _pauseIcon.Kind = paused ? "play" : "pause"; if (paused) ShowControls(); _session.LastReport = DateTimeOffset.MinValue; GroupPauseChanged(paused); }
            WatchGroupStall(mpv); WatchGroupDrift(mpv); WatchPicture(mpv, paused); WatchGrey(mpv, paused);
            _timeline.SetPlayback(_session.Position, _session.Duration, mpv.Number("demuxer-cache-time", 0));
            ShowTime(_session.Position); MiniProgress(); UpdatePip(); LiftSubtitlesOverBar();
            // Above the time (maquette B, 2026-11-14): the chapter, then when the title ends at this speed.
            ShowChapterLine(_skips.Chapters.LastOrDefault(c => c.Start <= _session.Position + .25).Title, PlayerTime.EndsAt(_session.Position, _session.Duration, mpv.Number("speed", 1), DateTime.Now));
            UpdateSkip();
            TellNowPlaying();
            // « Minuterie »: the minutes are over, the film pauses where it is.
            if (_sleep.Due(DateTimeOffset.Now)) { if (!paused) { mpv.Set("pause", "yes"); _shell.Notice(L("Minuterie : lecture en pause.", "Sleep timer: playback paused.")); } RefreshMenus(); }
            if (_session.Item is not null) _session.Item.UserData.PlaybackPositionTicks = TimeSpan.FromSeconds(Math.Max(0, _session.Position)).Ticks;
            // Every 10 s while it plays, once when it pauses or resumes (MinValue above), never while it stays paused.
            if (_session.Reported && _shell.Session is { } session && Cadence.ProgressDue(false, paused, _session.LastReport, DateTimeOffset.Now))
            { _session.LastReport = DateTimeOffset.Now; await session.Sync.RecordAsync("progress", Report()); }
        }
        catch (Exception ex) when (Errors.Expected(ex)) { }
        finally { _tickBusy = false; }
    }
    /// <summary>mpv may report the pre-seek time for a poll or two; the requested time holds meanwhile.</summary>
    private double Reported(double reported) => _session.Settled(reported, DateTimeOffset.UtcNow);

    // —— Controls ——
    /// <summary>To a keyframe, quick enough to follow the pointer; exact past a passage, else its last seconds play.</summary>
    /// <param name="moving">A bar still dragged (<see cref="Scrub"/>): the group follows once it is let go.</param>
    private void SeekTo(double seconds, bool exact = false, bool moving = false)
    {
        if (_mpv is null || !_loaded) return;
        var target = LiveClamp(Math.Clamp(seconds, 0, _session.Duration > 0 ? Math.Max(0, _session.Duration - .5) : double.MaxValue));
        _seekSettle?.Stop();
        if (!_mpv.TryCommand("seek", target.ToString(CultureInfo.InvariantCulture), exact ? "absolute+exact" : "absolute+keyframes")) return;
        Hold(target);
        // The bar or the trackpad let go (not while they move), « Passer l’intro »: the group follows.
        if (!moving && !_timeline.Dragging && !_scrubbing) SeekedForGroup();
    }
    private long _barSought;
    /// <summary>
    /// A place chosen on a bar, the player's or the small window's (2026-12-06): dragged, the time follows at once and mpv
    /// goes to the nearest keyframe at most every 100 ms (each move started a seek: mpv dropped most of them, the picture
    /// lagged; Windows: 90 ms, the trackpad: 120); let go, one exact seek, which the group follows.
    /// </summary>
    private void Scrub(Timeline bar, double seconds)
    {
        if (!bar.Dragging) { _barSought = 0; SeekTo(seconds, exact: true); return; }
        if (Environment.TickCount64 - _barSought < 100) { ShowTime(seconds); return; }
        _barSought = Environment.TickCount64;
        SeekTo(seconds, moving: true);
    }
    /// <param name="held">The key's repeats, held down (2026-12-06): an exact seek each froze the picture until the key was
    /// let go. Held: to the keyframe, and the exact seek 150 ms after the last repeat (as on Windows); in a group, exact.</param>
    private void SeekBy(double seconds, bool held = false)
    {
        if (_mpv is null || !_loaded) return;
        // From the last requested position: repeated presses add up, and the bar moves at once.
        var target = LiveClamp(Math.Clamp(_session.Position + seconds, 0, _session.Duration > 0 ? Math.Max(0, _session.Duration - .5) : double.MaxValue));
        var quick = held && !Group.PlaysFor(this);
        _seekSettle?.Stop();
        if (!_mpv.TryCommand("seek", target.ToString(CultureInfo.InvariantCulture), quick ? "absolute+keyframes" : "absolute+exact")) return;
        Hold(target); ShowControls(); SeekedForGroup();
        if (!quick) return;
        _settleTo = (target, _generation);
        if (_seekSettle is null) { _seekSettle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) }; _seekSettle.Tick += (_, _) => SettleSeek(); }
        _seekSettle.Start();
    }
    private DispatcherTimer? _seekSettle;
    private (double Target, int Generation) _settleTo;
    /// <summary>The held key let go: the frame aimed at, exactly; any other seek meanwhile stopped it.</summary>
    private void SettleSeek()
    {
        _seekSettle?.Stop();
        if (_mpv is null || !_loaded || _settleTo.Generation != _generation) return;
        if (_mpv.TryCommand("seek", _settleTo.Target.ToString(CultureInfo.InvariantCulture), "absolute+exact")) Hold(_settleTo.Target);
    }
    private void Hold(double target)
    {
        _session.Hold(target, DateTimeOffset.UtcNow); _stallFrom = target;
        _timeline.Hold(target); ShowTime(target);
        // During the next episode's countdown, it starts over from the new place (SkipPlanner.Seeked).
        _skips.Seeked(target); _lastSeek = DateTimeOffset.UtcNow;
    }
    /// <summary>The last seek asked: the time mpv reports is the old one for a moment (StreamRecovery.FileCut).</summary>
    private DateTimeOffset _lastSeek;
    private void TogglePause()
    {
        if (_mpv is null) return;
        _steppingUntil = 0;
        var pause = !_mpv.Flag("pause");
        if (_loaded) ShowPlayState(pause);
        // In a group, play waits for Jellyfin, which starts every device at the same moment.
        if (Group.PlaysFor(this) && _loaded) { if (pause) QuietPause(true); Group.Send(pause ? "Pause" : "Unpause"); ShowControls(); return; }
        _mpv.Set("pause", pause ? "yes" : "no");
        _session.Paused = pause; _pauseIcon.Kind = pause ? "play" : "pause";
        _session.LastReport = DateTimeOffset.MinValue; ShowControls();
    }
    private void VolumeChanged(double value)
    {
        ShowVolume();
        if (_initializing) return;
        _shell.Settings.Volume = value; _mpv?.SetLevel(value);
        if (value > 0) { _lastAudible = value; _mpv?.Set("mute", "no"); _shell.Muted = false; }
        ShowVolume();
    }
    private void ChangeVolume(double delta) { _volume.Value = Math.Clamp(_volume.Value + delta, 0, VolumeBoost.Maximum); ShowControls(); RevealVolume(true); HideVolumeSoon(); }
    private void RevealVolume(bool shown) => _volumeReveal.Width = shown ? 174 : 0;
    private void HideVolumeSoon() { _volumeHide.Stop(); _volumeHide.Start(); }
    private void ShowTime(double position) { _position.Text = PlayerTime.Position(position, _session.Duration, _shell.Settings.TimeLeft); _duration.Text = Timeline.Clock(_session.Duration); }
    private void ToggleMute()
    {
        if (_mpv is null) return;
        if (_mpv.Flag("mute") || _volume.Value <= 0) { if (_volume.Value <= 0) _volume.Value = _lastAudible; _mpv.Set("mute", "no"); }
        else _mpv.Set("mute", "yes");
        _shell.Muted = _mpv.Flag("mute");
        ShowVolume(); ShowControls();
    }
    /// <summary>The level beside the slider, brighter above 100 % where the sound is amplified.</summary>
    private void ShowVolume()
    {
        var muted = _mpv?.Flag("mute") == true || _volume.Value <= 0;
        _volumeIcon.Kind = muted ? "mute" : _volume.Value < 50 ? "volume-low" : "volume";
        var boosted = _volume.Value > 100.5;
        _volumeText.Text = VolumeBoost.Text(_volume.Value);
        _volumeText.Foreground = boosted ? Brushes.White : Ui.TextTertiary;
        _volumeText.FontWeight = boosted ? FontWeight.SemiBold : FontWeight.Normal;
    }
    /// <summary>
    /// The window was already full screen when this player opened: closing it, shrinking it or a failure leaves it so.
    /// Forgotten once the window leaves full screen: from then on, full screen is the player's.
    /// </summary>
    private bool _fullScreenBefore;
    /// <summary>For the self-check: the full screen button's icon (« collapse » says a click leaves full screen).</summary>
    internal string FullScreenIconForCheck => _fullscreenIcon.Kind;
    /// <summary>The window is full screen for this player alone: closing, shrinking or failing takes it out (never in couch mode, the TV's).</summary>
    internal bool LeavesFullScreen => _shell.WindowState == WindowState.FullScreen && !_shell.InCouchMode && !_fullScreenBefore;
    private void WindowStateChanged(object? sender, AvaloniaPropertyChangedEventArgs e) { if (e.Property == Window.WindowStateProperty) ShowFullScreenState(); }
    private void ShowFullScreenState()
    {
        var full = _shell.WindowState == WindowState.FullScreen;
        if (!full) _fullScreenBefore = false;
        _fullscreenIcon.Kind = full || _shell.InCouchMode ? "collapse" : "fullscreen";
    }
    /// <summary>F, ⌘F, ⌃⌘F and the menu bar's « Plein écran ».</summary>
    public void ToggleFullscreen()
    {
        // In couch mode the window stays full screen: it is the TV's.
        if (_shell.InCouchMode) { _fullscreenIcon.Kind = "collapse"; ShowControls(); return; }
        _shell.WindowState = _shell.WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;
        _fullscreenIcon.Kind = _shell.WindowState == WindowState.FullScreen ? "collapse" : "fullscreen";
        ShowControls();
    }

    private void ShowControls()
    {
        // The keyboard help stands for the controls while it shows.
        if (FailureShown || KeysShown) return;
        // A title's picture waits for the video: only the way back, once the pointer moves (LightsPointerMoved).
        if (_lights is not null && !_mini) return;
        SetControls(true);
        _hide.Stop();
        _hide.Interval = TimeSpan.FromMilliseconds(_session.Paused ? 4000 : 2600);
        _hide.Start();
    }
    private void SetControls(bool shown)
    {
        // The mini-player: its own controls while the pointer is on it.
        if (_mini) { ShowMiniControls(shown && IsPointerOver || _session.Paused); _controlsShown = shown; LiftSubtitlesOverBar(); return; }
        // The controls stay while a menu is open or the bar is being dragged, and, as on Windows, while the pointer rests on
        // the top or bottom bar during playback. Once paused they leave anyway: the still frame is seen whole.
        if (!shown && (_timeline.Dragging || _tracks.Flyout?.IsOpen == true || _more.Flyout?.IsOpen == true || _episodesButton.Flyout?.IsOpen == true || _chapterButton.Flyout?.IsOpen == true || !_session.Paused && (_bottom.IsPointerOver || _top.IsPointerOver))) { _hide.Start(); return; }
        _controlsShown = shown;
        _top.Opacity = _bottom.Opacity = shown ? 1 : 0;
        _top.IsHitTestVisible = _bottom.IsHitTestVisible = shown;
        Cursor = shown || KeysShown ? Cursor.Default : new Cursor(StandardCursorType.None);
        UpdateSkip(); ShowGroup(); LiftSubtitlesOverBar();
    }
    /// <summary>The engine whose subtitles <see cref="_barLift"/> moved, and its own sub-margin-y, put back when the bar goes.</summary>
    private MpvPlayer? _barEngine;
    private int _barMargin = 22;
    /// <summary>The sub-pos set while the bottom bar shows; null: the subtitles at their own place.</summary>
    private int? _barLift;
    /// <summary>
    /// The subtitles' size and style given again to the playing mpv (Réglages or ⋮ changed them): seen at once, never only
    /// at the next film. mpv's sub-pos goes back to the height chosen: the lift over the bar or in the small window, and
    /// the small window's scale (it follows the size), set again over it.
    /// </summary>
    public void StyleSubtitles()
    {
        if (_mpv is not { } mpv) return;
        mpv.StyleSubtitles(_shell.Settings);
        if (_pip is not null) { _pipLift = int.MinValue; SizePipSubtitles(); LiftPipSubtitles(); }
        else { _barLift = int.MinValue; LiftSubtitlesOverBar(); }
    }
    /// <summary>
    /// While the bottom bar shows, the subtitles go above its title and time, as on Windows, on video sites and in the small
    /// window (<see cref="PictureInPicture.SubtitleLift"/>); back to their place once the bar goes. In the mini-player,
    /// for the skip pill alone; never while the small window has the video (its own lift).
    /// </summary>
    private void LiftSubtitlesOverBar()
    {
        if (_mpv is not { } mpv || _pip is not null || _pipMoving) return;
        if (!ReferenceEquals(mpv, _barEngine))
        {
            _barEngine = mpv; _barLift = null;
            _barMargin = mpv.Number("sub-margin-y", 22) is var margin and >= 0 and <= 600 ? (int)margin : 22;
        }
        var height = Bounds.Height;
        int? lift = _controlsShown && !_mini && height > 0 && _bottom.Bounds.Height > 0
            ? PictureInPicture.SubtitleLift(height - (_bottom.Bounds.Y + _bottom.Padding.Top) + 8, height, SubtitleStyle.Height(_shell.Settings.SubtitleHeight))
            // In the mini-player only the skip pill moves them: its few seconds in the corner, or as long as it counts down.
            : _mini && _miniSkip is { Shown: true, Parent: Control frame } ? PictureInPicture.SubtitleLift(SmallSkip.Room, frame.Bounds.Height, SubtitleStyle.Height(_shell.Settings.SubtitleHeight)) : null;
        if (lift == _barLift) return;
        if (lift is { } position) { mpv.Set("sub-margin-y", "0"); mpv.Set("sub-pos", position.ToString(CultureInfo.InvariantCulture)); }
        else { mpv.Set("sub-margin-y", _barMargin.ToString(CultureInfo.InvariantCulture)); mpv.Set("sub-pos", SubtitleStyle.Height(_shell.Settings.SubtitleHeight).ToString(CultureInfo.InvariantCulture)); }
        _barLift = lift;
    }

    // —— Menus ——
    private Control TracksMenu()
    {
        if (_subtitleView) return SubtitleSearchMenu();
        if (_lookView) return SubtitleLookMenu();
        if (_converted is { } converted) return ConvertedTracksMenu(converted);
        var tracks = _mpv?.Tracks() ?? [];
        var current = (Audio: _mpv?.Get("aid"), Sub: _mpv?.Get("sid"));
        var audio = TrackColumn("Audio");
        foreach (var track in tracks.Where(x => x.Type == "audio"))
            audio.Children.Add(Entry(track.Label, track.Details, current.Audio == track.Id, () => ChooseTrack("aid", track.Id)));
        var subtitles = SubtitleColumn();
        subtitles.Children.Add(Entry(L("Désactivés", "Off"), null, current.Sub is "no" or null, () => ChooseTrack("sid", "no")));
        foreach (var track in tracks.Where(x => x.Type == "sub"))
            AddSubtitleEntry(subtitles, track, track.Details, current.Sub == track.Id, _besideSubtitles.Of(track.Id), () => ChooseTrack("sid", track.Id));
        return TwoFloors(audio, subtitles);
    }
    /// <summary>A column of audio and subtitles: 260 px, its title in sentence case.</summary>
    private static StackPanel TrackColumn(string title)
    {
        var list = new StackPanel { Spacing = 2, Width = 260 };
        list.Children.Add(MenuHeading(title));
        return list;
    }
    /// <summary>The subtitles' column: its title, and « Size and color » on the right of it, a page of the menu (as on Windows).</summary>
    private StackPanel SubtitleColumn()
    {
        var list = new StackPanel { Spacing = 2, Width = 260 };
        var words = Ui.Row(4, new TextBlock { Text = L("Taille et couleur", "Size and color"), FontSize = 12.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
            new Icon("next", 12) { VerticalAlignment = VerticalAlignment.Center });
        var look = new Button { Content = words, Classes = { "menulink" }, Padding = new Thickness(8, 4), MinHeight = 24, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 0) };
        Avalonia.Automation.AutomationProperties.SetName(look, L("Taille et couleur des sous-titres", "Subtitle size and color"));
        look.Click += (_, _) => OpenSubtitleLook();
        var heading = new DockPanel();
        DockPanel.SetDock(look, Dock.Right); heading.Children.Add(look); heading.Children.Add(MenuHeading(L("Sous-titres", "Subtitles")));
        list.Children.Add(heading);
        return list;
    }
    /// <summary>
    /// « A · Deux étages » (ogsas, 2026-12-10), as on Windows: the tracks above, then « Load a file… » and « Search… » side by
    /// side under the subtitles; one rule; below it, « Night sound » and the output on the left, the subtitles' delay and
    /// « Sync automatically » on the right. « Keep on Jellyfin » and the sound's delay are in Réglages.
    /// </summary>
    private Control TwoFloors(StackPanel audio, StackPanel subtitles)
    {
        var load = PairButton("plus", L("Charger un fichier…", "Load a file…"), L("Charger un fichier de sous-titres", "Load a subtitle file"), () => _ = LoadSubtitleAsync());
        var files = new UniformGrid { Rows = 1, Margin = new Thickness(0, 8, 0, 4) };
        files.Children.Add(load);
        if (_canSearchSubtitles) files.Children.Add(PairButton("search", L("Chercher…", "Search…"), L("Chercher des sous-titres avec Jellyfin", "Search for subtitles with Jellyfin"), OpenSubtitleSearch));
        subtitles.Children.Add(files);
        var sound = new StackPanel { Spacing = 2, Width = 260 }; AddNightSound(sound); AddAudioDevices(sound);
        var timing = new StackPanel { Spacing = 2, Width = 260 }; timing.Children.Add(SubtitleDelayLine()); AddSubtitleSync(timing);
        var rule = MenuRule(); rule.Margin = new Thickness(4, 8);
        return Ui.Column(0, Ui.Row(8, audio, subtitles), rule, Ui.Row(8, sound, timing));
    }
    /// <summary>« Load a file… » or « Search… »: raised, 34 high, its glyph before its words.</summary>
    private static Button PairButton(string icon, string label, string name, Action act)
    {
        var row = Ui.Row(8, new Icon(icon, 15) { Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        row.HorizontalAlignment = HorizontalAlignment.Center;
        var button = new Button { Content = row, Classes = { "menurow", "pair" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(8, 0), Height = 34, MinHeight = 0, Margin = new Thickness(4, 0) };
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        button.Click += (_, _) => act();
        return button;
    }
    /// <summary>« Size and color »: its page in the menu, as the subtitle search (also for the self-check).</summary>
    public void OpenSubtitleLook() { _lookView = true; RefreshMenus(); }
    private bool _lookView;
    /// <summary>The page: back to the tracks, a line drawn as mpv will draw it, then the size and the colour.</summary>
    private Control SubtitleLookMenu()
    {
        var menu = new StackPanel { Width = 300 };
        var back = Ui.IconButton("back", L("Retour aux pistes", "Back to the tracks"), () => { _lookView = false; RefreshMenus(); }, "player", 15);
        back.Width = back.Height = 32;
        var title = new TextBlock { Text = L("Taille et couleur", "Size and color"), FontSize = 14, FontWeight = FontWeight.Bold, Foreground = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 32, 0) };
        var header = new DockPanel { Margin = new Thickness(4, 4, 4, 8) };
        DockPanel.SetDock(back, Dock.Left); header.Children.Add(back); header.Children.Add(title);
        menu.Children.Add(header);
        menu.Children.Add(SubtitleSample());
        menu.Children.AddRange(SubtitleLookLines());
        // Only for subtitles in pictures: what they cannot follow.
        if (SubtitleStyle.Limits(_mpv?.PictureSubtitles == true, _converted?.Stream.Burned is not null) is { } limits)
            menu.Children.Add(new TextBlock { Text = limits, FontSize = 12, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 4, 12, 8) });
        return menu;
    }
    /// <summary>A subtitle line at the chosen size and colour (bold, box as in Réglages), at the page's scale.</summary>
    private Control SubtitleSample()
    {
        var settings = _shell.Settings; var size = settings.SubtitleSize * .4; var box = settings.SubtitleBackground;
        // mpv's box around the words, at the sample's size.
        double side = size * .3, top = size * .08, bottom = size * .12;
        var text = new TextBlock
        {
            Text = L("Encore un épisode ?", "One more episode?"), FontSize = size, FontWeight = settings.SubtitleBold ? FontWeight.Bold : FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse(SubtitleStyle.Color(settings.SubtitleColor))), TextTrimming = TextTrimming.CharacterEllipsis
        };
        if (!box) text.Effect = new DropShadowEffect { Color = Colors.Black, OffsetX = 0, OffsetY = 1, BlurRadius = 4, Opacity = 1 };
        var line = new Border
        {
            Child = text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 12, 12),
            Background = box ? new SolidColorBrush(Color.Parse(SubtitleStyle.Box)) : null, Padding = box ? new Thickness(side, top, side, bottom) : default
        };
        return new Squircle { Height = 92, Margin = new Thickness(4, 4, 4, 8), CornerRadius = new CornerRadius(10), Background = Ui.Raised, BorderBrush = Ui.Rule, BorderThickness = new Thickness(1), Child = line };
    }
    /// <summary>« Décalage » of the subtitles, 0.5 s at a time, for this title only (mpv's sub-delay).</summary>
    private DockPanel SubtitleDelayLine()
    {
        Button? value = null;
        value = Chip(PlayerText.Delay(_mpv?.Number("sub-delay", 0) ?? 0), L("Réinitialiser le décalage des sous-titres", "Reset the subtitle delay"), false, () => Shift(0));
        void Shift(double change)
        {
            if (_mpv is null) return;
            var shifted = change == 0 ? 0 : Math.Round(_mpv.Number("sub-delay", 0) + change, 1);
            // Back to 0: the speed « Sync automatically » may have set goes back to the file's own too.
            if (change == 0) _mpv.Set("sub-speed", "1");
            _mpv.Set("sub-delay", shifted.ToString(CultureInfo.InvariantCulture)); value!.Content = PlayerText.Delay(shifted);
        }
        return DelayLine(L("Décalage", "Delay"), value, Shift, 0.5, L("Sous-titres 0,5 s plus tôt", "Subtitles 0.5 s earlier"), L("Sous-titres 0,5 s plus tard", "Subtitles 0.5 s later"));
    }
    /// <summary>A track chosen in the menu, kept for the next episodes of this series (<see cref="SeriesTracks"/>).</summary>
    private void ChooseTrack(string property, string id)
    {
        if (_mpv is null) return;
        _mpv.Set(property, id);
        RememberTracks();
    }
    /// <summary>
    /// « ⋮ », laid out as Mira for Windows': one column of 348 px, quality and sleep timer as sliders of choices, the
    /// group, Discord's status between two lines, then the information in two columns. The delays are in the audio and
    /// subtitles menu, under their column.
    /// </summary>
    private Control MoreMenu()
    {
        var menu = new StackPanel { Width = 348 };
        // A copy kept on this Mac plays its own file: no quality to choose.
        if (_stream is { } stream && _playingCopy is null)
        {
            var heading = new DockPanel { Margin = new Thickness(12, 10, 12, 8) };
            var unit = new TextBlock { Text = "Mb/s", FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = Ui.Faint };
            DockPanel.SetDock(unit, Dock.Right); heading.Children.Add(unit);
            var title = MenuHeading(L("Qualité", "Quality")); title.Margin = new Thickness(0); heading.Children.Add(title);
            menu.Children.Add(heading); menu.Children.AddRange(QualityChoices(stream));
        }
        // The minutes alone on the chips, « min » beside the heading as Quality's « Mb/s » (as on Windows).
        var sleepHeading = new DockPanel { Margin = new Thickness(12, 16, 12, 8) };
        var minutes = new TextBlock { Text = "min", FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = Ui.Faint };
        DockPanel.SetDock(minutes, Dock.Right); sleepHeading.Children.Add(minutes);
        var sleepTitle = MenuHeading(L("Minuterie", "Sleep timer")); sleepTitle.Margin = new Thickness(0); sleepHeading.Children.Add(sleepTitle);
        menu.Children.Add(sleepHeading);
        void Sleep(int? minutes)
        {
            _sleep.Choose(minutes, DateTimeOffset.Now);
            // A countdown to the next episode already running stops, as « Annuler » does.
            if (_sleep.AtEnd && _skips.Counting) { _skipText.Text = _skips.Cancel(); _skipCancel.IsVisible = false; }
        }
        var sleeps = new List<(string, string, bool, Action)> { (L("Non", "Off"), L("Pas de minuterie", "No sleep timer"), _sleep.Chosen is null, () => Sleep(null)) };
        sleeps.AddRange(SleepTimer.Choices.Select(m => (SleepTimer.Chip(m), L("Pause dans ", "Pause in ") + SleepTimer.Duration(m), _sleep.Chosen == m, (Action)(() => Sleep(m)))));
        if (_session.Item?.Type == "Episode") sleeps.Add((L("Fin", "End"), L("Arrêter à la fin de l’épisode", "Stop at the end of the episode"), _sleep.AtEnd, () => Sleep(0)));
        menu.Children.Add(Chips(sleeps, 0, "sleep"));
        if (_sleep.Status(DateTimeOffset.Now) is { } status) menu.Children.Add(MenuNote(status));
        // In a group: the group, « Copy link » and « Leave »; out of one, « Invite », which makes a group of this title from
        // where it is and copies its link, without leaving the film (as on Windows). A party's guest invites nobody.
        var inGroup = Group.Active && Group.Group is not null;
        if (inGroup || _shell.Session is not null && !_shell.InParty && _playingCopy is null)
        {
            var together = MenuHeading(L("Regarder ensemble", "Watch together")); together.Margin = new Thickness(12, 16, 12, 8);
            menu.Children.Add(together);
            var group = Group.Group;
            var people = new TextBlock { Text = inGroup && group is not null ? Together.GroupText(group) : L("Avec un ami, chacun chez soi", "With a friend, each at home"), FontSize = 13.5, Foreground = Ui.TextBody, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            if (inGroup && group is { Participants.Count: > 0 }) ToolTip.SetTip(people, string.Join(", ", group.Participants));
            var line = new DockPanel { Margin = new Thickness(12, 0) };
            if (inGroup)
            {
                var leave = Chip(L("Quitter", "Leave"), L("Quitter le groupe", "Leave the group"), false, () => { (_more.Flyout as Flyout)?.Hide(); _ = Group.LeaveAsync(); });
                leave.Classes.Add("edged"); leave.Padding = new Thickness(14, 0); leave.Margin = new Thickness(0);
                DockPanel.SetDock(leave, Dock.Right); line.Children.Add(leave);
            }
            if (!_shell.InParty)
            {
                var invite = Chip(inGroup ? L("Copier le lien", "Copy link") : L("Inviter", "Invite"),
                    inGroup ? L("Copier le lien d’invitation", "Copy the invite link") : L("Créer un groupe pour ce titre et copier son lien", "Make a group for this title and copy its link"), false, () => _ = InviteFromPlayerAsync());
                invite.Classes.Add("edged"); invite.Padding = new Thickness(14, 0); invite.Margin = new Thickness(0, 0, inGroup ? 8 : 0, 0);
                DockPanel.SetDock(invite, Dock.Right); line.Children.Add(invite);
            }
            line.Children.Add(people);
            menu.Children.Add(line);
        }
        if (DiscordLine() is { } discord) menu.Children.Add(new Border { BorderBrush = Ui.Rule, BorderThickness = new Thickness(0, 1), Margin = new Thickness(0, 14, 0, 6), Padding = new Thickness(0, 8), Child = discord });
        // Last, as on Windows: what is playing and how.
        if (PlaybackInfo() is { } info)
        {
            var heading = MenuHeading(L("Informations", "Info")); heading.Margin = new Thickness(12, 16, 12, 8);
            menu.Children.Add(heading); menu.Children.Add(info);
            if (GreyRepairLine() is { } grey) menu.Children.Add(grey);
        }
        return menu;
    }
    /// <summary>« Discord status » of ⋮ while the Discord card is on: hidden for now by its switch, as on Windows.</summary>
    private DockPanel? DiscordLine()
    {
        if (!_shell.Settings.Discord.Enabled || _shell.IsCheckRun) return null;
        var shown = !_shell.DiscordHiddenForNow;
        var toggle = new ToggleSwitch { IsChecked = shown, OnContent = null, OffContent = null, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(toggle, L("Statut Discord", "Discord status"));
        toggle.IsCheckedChanged += (_, _) => { if ((toggle.IsChecked == true) != !_shell.DiscordHiddenForNow) { _shell.ToggleDiscordForNow(); RefreshMenus(); } };
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        words.Children.Add(new TextBlock { Text = L("Statut Discord", "Discord status"), FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody });
        words.Children.Add(new TextBlock { Text = shown ? L("Ta carte est sur ton profil.", "Your card is on your profile.") : L("Masqué jusqu’à ce que tu le remettes.", "Hidden until you turn it back on."), FontSize = 12, Foreground = Ui.Faint, TextWrapping = TextWrapping.Wrap });
        var line = new DockPanel { Margin = new Thickness(12, 5) };
        DockPanel.SetDock(toggle, Dock.Right); line.Children.Add(toggle); line.Children.Add(words);
        return line;
    }
    /// <summary>
    /// « Taille » and « Couleur » of « Size and color », as on Windows: a step smaller or larger (the value itself: back to
    /// the default), white or yellow; on the film at once, kept in Réglages.
    /// </summary>
    private Control[] SubtitleLookLines()
    {
        var settings = _shell.Settings;
        void Changed() { StyleSubtitles(); _shell.Profile.SaveSettings(settings); }
        Button? value = null;
        value = Chip(settings.SubtitleSize.ToString(Lang.Culture), L("Taille des sous-titres par défaut", "Default subtitle size"), false, () => Resize(0));
        void Resize(int steps) { settings.SubtitleSize = SubtitleStyle.Resized(settings.SubtitleSize, steps, 24, 64); value!.Content = settings.SubtitleSize.ToString(Lang.Culture); Changed(); }
        var size = DelayLine(L("Taille", "Size"), value, x => Resize((int)x), 1, L("Sous-titres plus petits", "Smaller subtitles"), L("Sous-titres plus grands", "Larger subtitles"));
        var yellow = settings.SubtitleColor == SubtitleStyle.Yellow;
        Button Colour(string label, string colour, bool chosen)
        {
            var chip = Chip(label, label, chosen, () => { settings.SubtitleColor = colour; Changed(); });
            chip.Classes.Add("step"); chip.Classes.Add("value"); chip.Width = 61;
            if (!chosen) { chip.Foreground = Ui.Faint; chip.FontWeight = FontWeight.Normal; }
            return chip;
        }
        var colours = new Squircle
        {
            Background = Ui.Inset, BorderBrush = Ui.Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(2), VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Row(0, Colour(L("Blanc", "White"), SubtitleStyle.White, !yellow), Colour(L("Jaune", "Yellow"), SubtitleStyle.Yellow, yellow))
        };
        var colour = new DockPanel { Margin = new Thickness(12, 5) };
        DockPanel.SetDock(colours, Dock.Right); colour.Children.Add(colours);
        colour.Children.Add(new TextBlock { Text = L("Couleur", "Color"), FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        return [size, colour];
    }
    /// <summary>A delay of ⋮: its name, then « − 0.0 s + » in a sunk capsule, the value in bold between the two steps.</summary>
    private DockPanel DelayLine(string name, Button value, Action<double> shift, double step, string earlier, string later)
    {
        Button Step(string sign, string tip, double change) { var button = Chip(sign, tip, false, () => shift(change)); button.Classes.Add("step"); return button; }
        value.Classes.Add("step"); value.Classes.Add("value");
        var capsule = new Squircle
        {
            Background = Ui.Inset, BorderBrush = Ui.Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(2), VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Row(0, Step("−", earlier, -step), value, Step("+", later, step))
        };
        var line = new DockPanel { Margin = new Thickness(12, 5) };
        DockPanel.SetDock(capsule, Dock.Right); line.Children.Add(capsule);
        line.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        return line;
    }
    /// <summary>Réglages → « Sound delay », as on Windows: kept, and on the video playing at once (also for the self-check).</summary>
    public void SetAudioDelay(double seconds)
    {
        _shell.AudioDelay = seconds;
        _mpv?.Set("audio-delay", _shell.AudioDelay.ToString(CultureInfo.InvariantCulture));
    }
    /// <summary>
    /// Maquette A (2026-11-14), as on Windows: a menu of the bar opens 10 px above the title and time line, its right edge on
    /// its button's. Left 12 px above the button when that line is not right above it.
    /// </summary>
    private void AboveBar(Flyout flyout, Control button)
    {
        var line = _info is { IsVisible: true } ? _info.TranslatePoint(new Point(0, 0), button) : null;
        flyout.VerticalOffset = line is { Y: < 0 and > -160 } at ? at.Y - 10 : -12;
    }
    /// <summary>
    /// « ⋮ » scrolls rather than grow past the top of the window (a group's line, « Invite », the info: taller than a small
    /// window's room above the bar), so it still opens 10 px above the title and time.
    /// </summary>
    private Control FitAbove(Control menu)
    {
        var top = _info is { IsVisible: true } ? _info.TranslatePoint(new Point(0, 0), this)?.Y : null;
        var room = top is { } y ? y - 10 - 40 : double.PositiveInfinity;
        return new ScrollViewer { Content = menu, MaxHeight = Math.Max(room, 240), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }
    /// <summary>Maquette A: a menu's button stays lit while its menu is open, a 2 px mark under its glyph.</summary>
    private void MarkWhileOpen(Button button)
    {
        if (button.Flyout is not Flyout flyout || button.Content is not Control glyph) return;
        var mark = new Border { Height = 2, Width = 16, CornerRadius = new CornerRadius(1), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, -6), IsVisible = false, IsHitTestVisible = false };
        // The glyph leaves the button before it joins the panel: else the button, given its new content, takes the glyph's
        // logical parent away while the panel holds it, and Avalonia throws when the page joins the window.
        button.Content = null;
        button.Content = new Panel { Children = { glyph, mark } };
        // The skip pill and the next episode's card leave the bottom right corner to the menu while it is open (Windows).
        flyout.Opened += (_, _) => { mark.IsVisible = true; button.Classes.Add("open"); if (!_stopped) UpdateSkip(); };
        flyout.Closed += (_, _) => { mark.IsVisible = false; button.Classes.Remove("open"); if (!_stopped) UpdateSkip(); };
    }
    /// <summary>A section's name in a menu, in sentence case as on Windows (« Sleep timer »).</summary>
    private static TextBlock MenuHeading(string text) => new() { Text = text, FontSize = 12.5, FontWeight = FontWeight.Bold, Foreground = Ui.Muted, Margin = new Thickness(12, 10, 12, 8) };
    private static TextBlock MenuNote(string text) => new() { Text = text, FontSize = 12.5, Foreground = Ui.Faint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 8, 12, 2) };
    /// <summary>A line between a menu's parts.</summary>
    private static Border MenuRule() => new() { Height = 1, Background = Ui.Rule, Margin = new Thickness(10, 6) };
    /// <summary>A slider of choices in a sunk track, the chosen cell raised with its edge; <paramref name="columns"/> 0 = one row.</summary>
    /// <summary>
    /// A slider of choices (quality, sleep timer, the language of a subtitle search): a <see cref="ChoiceTrack"/> in a sunk
    /// track, its pill going to a new choice as a jelly. <paramref name="key"/> names it across the menu built anew after
    /// each choice, so its pill goes on moving.
    /// </summary>
    private Control Chips(IEnumerable<(string Label, string Name, bool Chosen, Action Choose)> choices, int columns, string key)
    {
        var track = new ChoiceTrack(columns, "player." + key);
        foreach (var (label, name, chosen, choose) in choices)
        {
            var index = track.Count;
            track.Add(Chip(label, name, chosen, () => { track.Select(index); choose(); }), chosen);
        }
        return new Squircle { Background = Ui.Inset, BorderBrush = Ui.Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), Padding = new Thickness(3), Margin = new Thickness(12, 0), Child = track };
    }
    private Button Chip(string label, string name, bool chosen, Action choose)
    {
        var chip = new Button { Content = label, Classes = { "menuchip" } };
        chip.Classes.Set("on", chosen);
        ToolTip.SetTip(chip, name);
        Avalonia.Automation.AutomationProperties.SetName(chip, chosen ? name + L(", choisi", ", selected") : name);
        // The menu stays open: its marks follow the choice.
        chip.Click += (_, _) => { choose(); RefreshMenus(); };
        return chip;
    }
    /// <summary>The name of a button whose icon changes (« Lecture » or « Pause »), kept with the icon.</summary>
    private static void Speak(Button button, Icon icon, Func<string, string> name, string shortcut)
    {
        Avalonia.Automation.AutomationProperties.SetName(button, name(icon.Kind));
        Avalonia.Automation.AutomationProperties.SetHelpText(button, shortcut);
        icon.PropertyChanged += (_, e) => { if (e.Property == Icon.KindProperty) Avalonia.Automation.AutomationProperties.SetName(button, name(icon.Kind)); };
    }
    /// <summary>A choice of a menu (« Écrin »): its name and details, the one chosen raised and in bold, its check on the right.</summary>
    private Button Entry(string label, string? details, bool selected, Action choose)
    {
        var text = Ui.Column(1, new TextBlock { Text = label, FontSize = 14, FontWeight = selected ? FontWeight.Bold : FontWeight.SemiBold, Foreground = selected ? Ui.Ink : Ui.TextBody, TextTrimming = TextTrimming.CharacterEllipsis });
        if (!string.IsNullOrEmpty(details)) text.Children.Add(new TextBlock { Text = details, FontSize = 12, FontWeight = FontWeight.Normal, Foreground = selected ? Ui.Muted : Ui.Faint, TextTrimming = TextTrimming.CharacterEllipsis });
        text.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel();
        var check = new Icon("check", 16) { Opacity = selected ? 1 : 0, Foreground = Ui.Ink, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(check, Dock.Right); row.Children.Add(check); row.Children.Add(text);
        var button = new Button { Content = row, Classes = { "menurow" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 8), MinHeight = 38 };
        button.Classes.Set("on", selected);
        Avalonia.Automation.AutomationProperties.SetName(button, string.Join(", ", new[] { label, details, selected ? L("choisi", "selected") : null }.Where(x => !string.IsNullOrEmpty(x))));
        // The menu stays open, so the other track can be chosen too; it refreshes its marks.
        button.Click += (_, _) => { choose(); RefreshMenus(); };
        return button;
    }
    /// <summary>An action of a menu (« Load a file… »): its glyph in the secondary ink, then its words.</summary>
    private static Button MenuAction(string icon, string label, Action act)
    {
        var row = Ui.Row(13, new Icon(icon, 17) { Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = label, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = row, Classes = { "menurow" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 0), MinHeight = 38 };
        Avalonia.Automation.AutomationProperties.SetName(button, label);
        button.Click += (_, _) => act();
        return button;
    }
    /// <summary>A choice that is on or off (« Night sound »): its name and line, a switch on the right.</summary>
    private static Button Switch(string label, string? details, bool on, Action toggle)
    {
        var text = Ui.Column(1, new TextBlock { Text = label, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink, TextTrimming = TextTrimming.CharacterEllipsis });
        if (!string.IsNullOrEmpty(details)) text.Children.Add(new TextBlock { Text = details, FontSize = 12, Foreground = Ui.Faint, TextWrapping = TextWrapping.Wrap });
        text.VerticalAlignment = VerticalAlignment.Center;
        var dot = new Squircle { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = on ? Ui.Black : Ui.Muted, HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        var track = new Squircle { Width = 40, Height = 24, CornerRadius = new CornerRadius(12), Padding = new Thickness(3), Background = on ? Ui.Ink : Ui.Raised2, BorderBrush = on ? Ui.Ink : Ui.LineStrong, BorderThickness = new Thickness(1), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = dot };
        var row = new DockPanel();
        DockPanel.SetDock(track, Dock.Right); row.Children.Add(track); row.Children.Add(text);
        var button = new Button { Content = row, Classes = { "menurow" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 8), MinHeight = 38 };
        Avalonia.Automation.AutomationProperties.SetName(button, on ? label + L(", activé", ", on") : label);
        button.Click += (_, _) => toggle();
        return button;
    }
    public void RefreshMenus()
    {
        if (_tracks.Flyout is Flyout { IsOpen: true } tracks) tracks.Content = TracksMenu();
        if (_more.Flyout is Flyout { IsOpen: true } more) more.Content = FitAbove(MoreMenu());
    }
    private async Task LoadSubtitleAsync()
    {
        (_tracks.Flyout as Flyout)?.Hide();
        var files = await _shell.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L("Choisir un fichier de sous-titres", "Choose a subtitle file"), AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(L("Sous-titres", "Subtitles")) { Patterns = ["*.srt", "*.ass", "*.ssa", "*.vtt", "*.sub"] }]
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
        if (_mpv?.TryCommand("sub-add", path, "select") != true) { _shell.Notice(L("Ce fichier de sous-titres n’a pas pu être chargé.", "This subtitle file couldn’t be loaded.")); return; }
        await KeepLoadedSubtitleAsync(path);
    }
    /// <summary>
    /// With « Garder sur Jellyfin » on, as on Windows (MainWindow.PlayerSubtitles.cs): the file sent to Jellyfin at once,
    /// for an account allowed to, its language read from its name (<see cref="JellyfinSubtitles.Guess"/>), then looked
    /// for in Jellyfin's list; each step said on the video. The same file is sent once per title.
    /// </summary>
    private async Task KeepLoadedSubtitleAsync(string file)
    {
        if (!_shell.Settings.KeepLoadedSubtitles || _shell.Session is not { } session || _session.Item is not { } item) return;
        if (JellyfinSubtitles.Guess(Path.GetFileName(file), _shell.Settings.SubtitleLanguage) is not { } guess) return;
        var sent = (item.Id, Path.GetFullPath(file));
        // The track just added, while this stream plays: its row gets its bin once Jellyfin lists the file.
        var mpv = _mpv; var track = mpv?.Get("sid"); var load = mpv?.Loads;
        void Listed(string? path) { if (mpv is not null && ReferenceEquals(mpv, _mpv) && mpv.Loads == load) _besideSubtitles.Added(track, path); }
        if (!_subtitlesSent.TryAdd(sent, null)) { Listed(_subtitlesSent[sent]); return; }
        var generation = _generation; var client = session.Client;
        try
        {
            if (await client.CanManageSubtitlesAsync(session.Lifetime) == false) { _subtitlesSent.Remove(sent); return; }
            var (said, failed, path) = await JellyfinSubtitles.KeepLoadedAsync(client, item.Id, _session.Source?.Id, file, guess,
                step => { if (generation == _generation) SaySubtitle(step, 0); }, TimeSpan.FromSeconds(30), session.Lifetime);
            if (failed) _subtitlesSent.Remove(sent); else { _subtitlesSent[sent] = path; Listed(path); }
            SaySubtitle(said, 8, failed, generation);
        }
        catch (Exception ex) when (Errors.Expected(ex)) { _subtitlesSent.Remove(sent); SaySubtitle(JellyfinSubtitles.NotKeptText + Errors.Friendly(ex), 8, true, generation); }
    }
    /// <summary>Files already kept on Jellyfin, by title, and where on the server (null until it lists them): loaded again, they are not sent twice.</summary>
    private static readonly Dictionary<(string Item, string File), string?> _subtitlesSent = [];
    /// <summary>What became of subtitles sent to Jellyfin: on the video while it plays full size, else as a notice.</summary>
    private void SaySubtitle(string text, double seconds, bool failed = false, int? generation = null)
    {
        if (_session.Item is not null && !_mini && (generation is null || generation == _generation)) { ShowStatus(text, seconds); return; }
        if (seconds > 0) _shell.Notice(text, tone: failed ? NoticeTone.Error : NoticeTone.Info);
    }

    // —— Chapters, skippable passages and the next episode ——
    private void ResetMarkers()
    {
        _skips.Reset(); _episodes = []; _trickplay?.Dispose(); _trickplay = null; _timeline.SetPreview(null, null);
        _skip.IsVisible = false; _skipCancel.IsVisible = false; _nextCard.IsVisible = false; _nextCardFor = null; _timeline.SetChapters([]); _timeline.SetPassages([]); _chapter.Text = ""; _chapterButton.IsVisible = false;
    }
    private async Task LoadMarkersAsync(Session session, MediaItem item, int generation)
    {
        // The three asked together, as on Windows (2026-12-06): one after the other, the next episode's button and the
        // skips waited for three answers of Jellyfin in a row.
        var segments = session.Client.SegmentsAsync(item.Id);
        var timeline = session.Client.TimelineAsync(item.Id, _session.Source?.Id);
        // A part of an episode in several files: the series of its title, and no next episode before its last part.
        var parts = _parts is { } playing && playing.Holds(item.Id) ? playing : null;
        var episode = parts?.Title ?? item;
        var lastPart = parts?.After(item.Id) is null;
        var series = episode.Type == "Episode" && episode.SeriesId is { } id ? session.EpisodesAsync(id) : null;
        try { var result = await segments; if (generation == _generation) _skips.ServerSegments = PlaybackMarkers.FromJellyfin(result); }
        catch (Exception ex) when (Errors.Expected(ex)) { }
        try
        {
            var result = await timeline;
            if (generation == _generation) { _skips.ServerChapters = PlaybackMarkers.FromJellyfin(result.Chapters); ShowTrickplay(session.Client, result.Trickplay); }
        }
        catch (Exception ex) when (Errors.Expected(ex)) { }
        if (series is not null)
        {
            try
            {
                var episodes = (await series).Items;
                if (generation != _generation) return;
                _episodes = episodes;
                _skips.Next = lastPart ? EpisodePages.After(episodes, episode.Id) : null;
                _subtitle.Text = parts?.Subtitle(item.Id, episodes) ?? PlayerText.Subtitle(item, episodes);
            }
            // Without Jellyfin: the next episode kept on this Mac, if there is one.
            catch (Exception ex) when (Errors.Expected(ex)) { if (lastPart) _skips.Next ??= OfflineCopies.NextEpisode(_shell.OfflineCopiesKept, episode)?.Item; }
        }
        if (generation != _generation) return;
        _next.IsEnabled = _skips.Next is not null;
        if (PlayingTitle is { } current) SetEpisodes(current);
        ToolTip.SetTip(_next, _skips.Next is not { } next ? L("Dernier épisode disponible", "Last episode available") : L("Épisode suivant · ", "Next episode · ") + PlayerText.Subtitle(next, _episodes));
        Rebuild();
    }
    private TrickplayTiles<Avalonia.Media.Imaging.Bitmap>? _trickplay;
    /// <summary>Jellyfin's trickplay pictures over the timeline, as on Windows and in Mira web.</summary>
    private void ShowTrickplay(JellyfinClient client, TrickplaySet? set)
    {
        _trickplay?.Dispose(); _trickplay = null;
        if (set is null) { _timeline.SetPreview(null, null); return; }
        // Decoded no larger than the bubble shows on a Retina screen.
        var width = (int)Math.Round(set.TilePixelWidth * Math.Min(1, 2.0 * TrickplaySet.Wanted / set.Info.Width));
        var tiles = _trickplay = new TrickplayTiles<Avalonia.Media.Imaging.Bitmap>(set, (tile, ct) => client.TrickplayTileAsync(set, tile, ct), bytes => DecodeTile(bytes, width));
        tiles.Loaded += _timeline.InvalidateVisual;
        _timeline.SetPreview(set.Info.Width / (double)set.Info.Height, seconds =>
        {
            if (tiles.At(seconds) is not var (picture, cell)) return null;
            var ratio = picture.PixelSize.Width / (double)set.TilePixelWidth;
            var area = new Rect(cell.X * ratio, cell.Y * ratio, cell.Width * ratio, Math.Min(cell.Height * ratio, picture.PixelSize.Height - cell.Y * ratio));
            return area.Height > 0 ? (picture, area) : null;
        });
    }
    private static Avalonia.Media.Imaging.Bitmap? DecodeTile(byte[] bytes, int width)
    {
        try { using var stream = new MemoryStream(bytes); return Avalonia.Media.Imaging.Bitmap.DecodeToWidth(stream, width); }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or NotSupportedException) { return null; }
    }
    /// <summary>File chapters first (the source), Jellyfin's chapter list otherwise; typed server segments win.</summary>
    private void Rebuild()
    {
        _timeline.SetChapters(_skips.Chapters);
        _skips.Rebuild(_session.Duration); _timeline.SetPassages(PlaybackMarkers.OnBar(_skips.Segments));
    }
    private void UpdateSkip()
    {
        // « Passer les intros et les récaps »: the playhead moves past it, and what follows sees it there.
        if (_loaded && !_stopped && !_timeline.Dragging && _skips.AutoSkip(_session.Position, _shell.Settings.AutoSkip && !Group.Active) is { } passage) SeekTo(passage.End, exact: true);
        // Without a credits marker, the next episode during the last seconds.
        if (_skips.Offer(_session.Position, _session.Duration, offering: _loaded && !_stopped, _shell.Settings.AutoNext && !_sleep.AtEnd && !AsksStillWatching()) && _skips.Active is not null)
        {
            _skipText.Text = _skips.Label(_session.Item?.Type == "Episode");
            ToolTip.SetTip(_skip, _skipText.Text + " · S");
        }
        // Playback time drives the countdown, so pausing pauses it too. Not while a bar or the trackpad moves the
        // playhead: it only passes through, and the release starts the countdown over (SkipPlanner.Seeked).
        if (!_timeline.Dragging && !_scrubbing && _skips.Due(_session.Position) is { } next) { _nextByItself = true; _ = PlayNextAsync(next, completed: true); return; }
        // The pill keeps the width of « … 10 s » while it counts down: otherwise « Annuler », beside it, moves at 10 → 9.
        var counting = _skips.Counting;
        _skipText.MinWidth = counting && _skipCounted ? Math.Max(_skipText.MinWidth, _skipText.Bounds.Width) : 0;
        if (_skips.CountdownText(_session.Position) is { } label) _skipText.Text = label;
        _skipCounted = counting;
        // The countdown shows the next episode's card (maquette A); « Annuler » leaves the pill alone.
        var card = counting && _skips.Next is not null && !_mini;
        // A player menu open over the bottom right: the pill and the card leave the corner to it; the countdown goes on.
        var menu = _tracks.Flyout?.IsOpen == true || _more.Flyout?.IsOpen == true || _episodesButton.Flyout?.IsOpen == true || _chapterButton.Flyout?.IsOpen == true;
        UpdateNextCard(card && !menu);
        // The mini-player and the small window: the same pill, small (SmallSkip).
        var episode = _session.Item?.Type == "Episode"; var small = _skips.SmallText(_session.Position, episode);
        _miniSkip.Update(_mini && _pip is null && !_miniTucked && _skips.Shows(_session.Position, _controlsShown, _session.Paused), small, _skips.Label(episode), counting);
        _pip?.SetSkip(_skips.Shows(_session.Position, _pip.ControlsShown, _session.Paused), small, _skips.Label(episode), counting);
        if (_mini) { LiftPipSubtitles(); LiftSubtitlesOverBar(); }
        _skipCancel.IsVisible = counting && !_mini && !card && !menu;
        _skip.IsVisible = !card && !_mini && !menu && _skips.Shows(_session.Position, _controlsShown, _session.Paused);
        // Just above the bar's title and time while they are shown, near the bottom edge otherwise (as on Windows).
        var lift = _controlsShown && _bottom.Bounds.Height > 0 ? Math.Max(36, _bottom.Bounds.Height - _bottom.Padding.Top + 16) : 36;
        if (lift != _skipLift) { _skipLift = lift; _skipHost.Margin = new Thickness(0, 0, 36, lift); }
    }
    private void Skip()
    {
        if (_skips.Active is not { } segment || _mpv is null || !_loaded) return;
        if (_skips.Film is { } film) { _ = PlayFilmAsync(film); return; }
        if (_skips.ToNext && _skips.Next is { } next) { _ = PlayNextAsync(next, completed: true); return; }
        SeekTo(segment.End, exact: true); _skip.IsVisible = false; _miniSkip.IsVisible = false;
    }

    // —— « Regarder ensemble » ——
    /// <summary>
    /// The player's « Invite » (point 10 of the player review): out of a group, one made of this title from where it is
    /// (WatchGroup shares it once Jellyfin says GroupJoined), then its link copied, said over the video.
    /// </summary>
    private async Task InviteFromPlayerAsync()
    {
        if (_shell.InParty) return;
        if (!Group.Active) await Group.EnterAsync((client, ct) => client.SyncNewAsync(Together.GroupName(client.Connection.UserName), ct), made: true, quiet: true);
        if (await Group.InviteLinkAsync() is not { } link) return;
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) { ShowStatus(L("Copie impossible ici.", "Can’t copy here."), 5); return; }
        await clipboard.SetTextAsync(link);
        ShowStatus(L("Lien copié : envoie-le à ton ami.", "Link copied: send it to your friend."), 5);
        RefreshMenus();
    }
    /// <summary>
    /// The pill, top center, as on Windows: someone who came or went, a pause for the group, a message from another
    /// device, in sight whatever the controls do. Who is there and the group's wait are the chips', top right (<see cref="ShowGroupChips"/>).
    /// </summary>
    public void ShowGroup()
    {
        if (FailureShown) return;
        ShowGroupChips();
        var paused = Group.Active && Group.Group is { State: "Paused" } group && _shell.Session is { } session ? Together.GroupStatus(group, session.Connection.UserName).Text : null;
        // A message from another device (Jellyfin's remote control) goes in the same pill, in or out of a group.
        var said = DateTimeOffset.UtcNow < _remoteSaidUntil ? _remoteSaid : Group.Active && DateTimeOffset.UtcNow < _groupMemberUntil ? _groupMember : null;
        var text = said ?? paused;
        if (text is not null) { _groupText.Text = text; _groupPill.IsVisible = true; }
        _groupPill.Opacity = !_mini && text is not null ? 1 : 0;
        PlaceGroupPill();
    }
    /// <summary>
    /// « Annuler »: this episode stays on, and in a group the whole group stays, since every device counts down and the
    /// first one done puts the next episode on for all (Together.StayModes, heard by <see cref="GroupStays"/> on the others).
    /// </summary>
    private void StayForAll()
    {
        _skipText.Text = _skips.Cancel(); _skipCancel.IsVisible = false; UpdateSkip();
        if (Group.PlaysFor(this)) foreach (var mode in Together.StayModes) Group.Send("SetRepeatMode", new JsonObject { ["Mode"] = mode });
    }
    /// <summary>
    /// Someone in the group pressed « Annuler »: this Mac stays on the episode too, its countdown stopped (or never
    /// started: the devices are a moment apart), and the pill says why the card went.
    /// </summary>
    public void GroupStays()
    {
        if (_skips.Stay) return;
        if (_skips.Counting) { _skipText.Text = _skips.Cancel(); _skipCancel.IsVisible = false; UpdateSkip(); }
        else _skips.Stay = true;
        ShowMember(Together.StayText);
    }
    public void ShowMember(string said) { _groupMember = said; _groupMemberUntil = DateTimeOffset.UtcNow.AddSeconds(4); ShowGroup(); }
    /// <summary>A command of the group, for the title playing here only: the Stop sent on joining names none.</summary>
    /// <summary>Where the video is while it plays (loaded, neither paused nor waiting for data); null otherwise.</summary>
    public double? PlayingAt => _mpv is { } mpv && _loaded && !mpv.Flag("pause") && !mpv.Flag("paused-for-cache") ? mpv.Number("time-pos", _session.Position) : null;
    public void GroupCommand(JsonElement data)
    {
        if (_mpv is null || Group.Queue is not { } queue) return;
        if (!data.TryGetProperty("PlaylistItemId", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() != queue.PlaylistItemId) return;
        if (Together.CommandPlan(data, Group.Offset, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) is not { } plan) return;
        GroupJournal.Add(GroupJournal.Heard(plan));
        _groupPlaySoon.Stop();
        switch (plan.Action)
        {
            case "play":
                _groupPlayAt = plan.Position;
                if (plan.Wait > 0) { _groupPlaySoon.Interval = TimeSpan.FromMilliseconds(plan.Wait); _groupPlaySoon.Start(); }
                else { MoveForGroup(plan.Position); QuietPause(false); AnchorGroupPlay(plan.Position); }
                break;
            case "pause": EndGroupCatchup(); QuietPause(true); MoveForGroup(plan.Position, paused: true); break;
            case "seek": WaitForGroup(plan.Position); break;
            case "stop": _ = _shell.StopPlaybackAsync(); break;
        }
    }
    /// <summary>Paused where the group is, « ready » once there.</summary>
    public void WaitForGroup(double seconds)
    {
        EndGroupCatchup(); QuietPause(true);
        if (!MoveForGroup(seconds, ready: true, paused: true)) Group.Report("Ready", seconds, false);
    }
    /// <summary>Paused or played for the group: not a press of this Mac's to send it back.</summary>
    private void QuietPause(bool pause)
    {
        if (_mpv is null) return;
        _mpv.Set("pause", pause ? "yes" : "no"); _session.Paused = pause; _pauseIcon.Kind = pause ? "play" : "pause";
        _session.LastReport = DateTimeOffset.MinValue;
    }
    /// <summary>To where the group is, when it is far enough to be seen; true when it moves.</summary>
    private bool MoveForGroup(double seconds, bool ready = false, bool paused = false)
    {
        if (_mpv is null || !_loaded || !Together.NeedsSeek(_mpv.Number("time-pos", _session.Position), seconds, paused)) return false;
        _seekSettle?.Stop();
        if (!_mpv.TryCommand("seek", seconds.ToString(CultureInfo.InvariantCulture), "absolute+exact")) return false;
        _groupReadyPending |= ready; Hold(seconds);
        return true;
    }
    /// <summary>
    /// mpv played again after a load or a seek: ready for the group when it waits for this Mac. Never a seek to send: mpv
    /// restarts too after a seek the group asked for (late on a slow stream), an audio track changed or the stream opened
    /// again, and each one sent back would pause the whole group, move it, and start it again, in a loop when a device is
    /// slow to seek (as on Windows). The group follows the seeks of this Mac's own controls only (<see cref="SeekedForGroup"/>).
    /// </summary>
    private void GroupRestarted()
    {
        if (!Group.PlaysFor(this) || _mpv is null || !_groupReadyPending) return;
        _groupReadyPending = false;
        var (position, playing) = (_mpv.Number("time-pos", _session.Position), !_mpv.Flag("pause"));
        Group.Report("Ready", position, playing);
        if (playing) AnchorGroupPlay(position);
    }
    /// <summary>Moved here (the bar or the trackpad let go, the arrows, a tenth, « Passer l’intro »): the group follows, once the keys stop.</summary>
    private void SeekedForGroup()
    {
        if (!Group.PlaysFor(this) || !_loaded) return;
        EndGroupCatchup(); _groupSeekSoon.Stop(); _groupSeekSoon.Start();
    }
    /// <summary>The stream opened again (another quality or track, the connection back): the others wait for this Mac on it.</summary>
    private void ReopenedForGroup(double position, bool playing)
    {
        if (!Group.PlaysFor(this)) return;
        _groupReadyPending = true; Group.Report("Buffering", position, playing);
    }
    /// <summary>Where this playback is now, and whether it is paused: a group made meanwhile takes it from there.</summary>
    public (double Position, bool Paused)? Now => _mpv is { } mpv && _loaded && !_stopped ? (mpv.Number("time-pos", _session.Position), mpv.Flag("pause")) : null;
    /// <summary>Paused or played here otherwise than by the button (the timer): the group does it, at the same moment.</summary>
    private void GroupPauseChanged(bool paused)
    {
        if (!Group.PlaysFor(this) || !_loaded) return;
        if (paused) { Group.Send("Pause"); return; }
        QuietPause(true); Group.Send("Unpause");
    }
    /// <summary>
    /// Waiting for data more than a moment while it plays: the others wait too, then all go on together. Not while the
    /// group already waits for this Mac (loaded or moved for it: its Ready comes with the picture), nor paused.
    /// </summary>
    private void WatchGroupStall(MpvPlayer mpv)
    {
        if (!Group.PlaysFor(this)) return;
        // A seek that does not end (a jump to catch up, on a slow stream) waits for data too: mpv says « seeking » then (as on Windows).
        if ((mpv.Flag("paused-for-cache") || mpv.Flag("seeking")) && (_groupStalled || !_groupReadyPending && !mpv.Flag("pause")))
        {
            _groupStallSince ??= DateTimeOffset.UtcNow;
            if (!_groupStalled && DateTimeOffset.UtcNow - _groupStallSince > TimeSpan.FromSeconds(1.5)) { _groupStalled = true; EndGroupCatchup(); Group.Report("Buffering", _session.Position, true); }
            return;
        }
        _groupStallSince = null;
        if (!_groupStalled) return;
        _groupStalled = false;
        var playing = !mpv.Flag("pause");
        Group.Report("Ready", _session.Position, playing);
        // Ready again while it plays: Jellyfin starts the others where this Mac is and tells it nothing, so the group plays
        // from here, now (as on Windows: MainWindow.Together.cs, GroupRecovered).
        if (playing) AnchorGroupPlay(_session.Position);
    }
}
