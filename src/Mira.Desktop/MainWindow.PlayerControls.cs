using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Playback;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    private FullscreenWindow? _fullscreenWindow;
    private WindowFrame? _windowFrame;
    private bool _miniPlayer, _controlsVisible;
    private bool _positionQueued, _changingPlayerLayout;
    private Point? _lastSurfacePoint;
    private int _surfaceMotionCount;
    private readonly DispatcherTimer _surfaceClick = new() { Interval = TimeSpan.FromMilliseconds(220) };
    /// <summary>The single click's wait ran out and paused or resumed: the second press of a double click undoes it.</summary>
    private bool _surfaceClickToggled;
    private double _lastAudibleVolume = 75;
    /// <summary>The sound cut (M, the button): kept from one episode to the next, each played by a new mpv, until Mira closes.</summary>
    private bool _muted;
    private DateTimeOffset _lastPlayerInteraction = DateTimeOffset.UtcNow, _lastScrub;
    // Playing: controls leave quickly. Paused: they also leave, so the still frame can be captured cleanly.
    private static readonly TimeSpan PlayingIdle = TimeSpan.FromSeconds(2.6), PausedIdle = TimeSpan.FromSeconds(4), MiniIdle = TimeSpan.FromSeconds(1.4);
    /// <summary>Button whose menu is open (audio and subtitles, or ⋮); the menu opens above it.</summary>
    private Button? _menuAnchor;
    /// <summary>The presses on the picture follow one that closed a menu and went no further (PlayerOptions_PreviewMouseDown).</summary>
    private bool _pressClosedMenu;
    /// <summary>Another menu's button, pressed to close the open menu: its menu opens when it is let go.</summary>
    private Button? _menuOnRelease;
    // Slider width plus its margins, revealed beside the speaker.
    private const double VolumeRevealWidth = 174;
    private readonly DispatcherTimer _volumeHide = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private bool _volumeShown;
    private static LinearGradientBrush ShadeBrush(bool top)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (offset, alpha) in PlayerShades.Stops(top)) brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(alpha * 255), 0, 0, 0), offset));
        brush.Freeze(); return brush;
    }

    private void InitializePlayerControls()
    {
        // The shades behind the bars fade with no line where they end (PlayerShades).
        PlayerHeaderShade.Background = ShadeBrush(top: true); PlayerControlsShade.Background = ShadeBrush(top: false);
        _fullscreenWindow = new(this);
        _windowFrame = new(this);
        InitializePlayState();
        _surfaceClick.Tick += (_, _) => { _surfaceClick.Stop(); if (_playing) { Pause_Click(this, new()); _surfaceClickToggled = true; } };
        _volumeHide.Tick += (_, _) => { _volumeHide.Stop(); if (!KeepVolumeOpen) SetVolumeReveal(false); };
        if (_settings.Volume > 0) _lastAudibleVolume = _settings.Volume;
        SeekBar.SeekStarted += () => { _seeking = true; ShowPlayerControls(); };
        SeekBar.Seeking += Scrub;
        SeekBar.SeekCompleted += SeekTo;
        InitializeTransportLayer();
        MiniSkip.Skip += () => Skip_Click(this, new());
        MiniSkip.Stay += () => { SkipCancel_Click(this, new()); UpdateSkip(); };
        PlayerTransport.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(MenuButton_MouseUp), handledEventsToo: true);
        PlayerOptionsPopup.CustomPopupPlacementCallback = (size, target, _) => [new CustomPopupPlacement(MenuPlacement(size, target), PopupPrimaryAxis.None)];
        LocationChanged += (_, _) => PositionPlayerControls();
        StateChanged += (_, _) => { PositionPlayerControls(); UpdatePlayerControls(); };
        Activated += (_, _) => { _fullscreenWindow.ActiveChanged(); ShowPlayerControls(); };
        // In the background, the controls leave but their surface stays over the video: the click that brings Mira back
        // reaches it, not mpv's own window (MainWindow.PlayerSurface_MouseDown).
        Deactivated += (_, _) => { _fullscreenWindow.ActiveChanged(); LeavePlayerControls(); };
    }
    /// <summary>
    /// Maquette A (2026-11-14): 10 px above the title and time line, the menu's right edge on the right edge of the button
    /// that opened it, never out of the player. The gap is made here: a margin on the menu was not in the size WPF hands
    /// (the menu sat on the line). Measured from the screen, in device pixels as WPF hands them: the buttons live in
    /// another window (TransportLayer) than the popup's target.
    /// </summary>
    private Point MenuPlacement(Size size, Size target)
    {
        var dpi = VisualTreeHelper.GetDpi(PlayerShell);
        var margin = 12 * dpi.DpiScaleX;
        if (PresentationSource.FromVisual(PlayerShell) is null) return new Point(Math.Max(margin, target.Width - size.Width - margin), Math.Max(margin, target.Height - size.Height - 60 * dpi.DpiScaleY));
        var origin = PlayerShell.PointToScreen(new Point());
        var anchor = _menuAnchor ?? PlayerTracksButton;
        var shown = anchor.IsVisible && PresentationSource.FromVisual(anchor) is not null;
        var right = shown ? anchor.PointToScreen(new Point(anchor.ActualWidth, 0)).X - origin.X : target.Width - 16 * dpi.DpiScaleX;
        var bottom = shown ? anchor.PointToScreen(new Point()).Y - origin.Y : target.Height - 60 * dpi.DpiScaleY;
        if (shown && PlayerInfo.IsVisible && PresentationSource.FromVisual(PlayerInfo) is not null && PlayerInfo.PointToScreen(new Point()).Y - origin.Y is var info && info < bottom) bottom = info;
        var x = Math.Clamp(right - size.Width, margin, Math.Max(margin, target.Width - size.Width - margin));
        var y = Math.Max(12 * dpi.DpiScaleY, bottom - size.Height - 10 * dpi.DpiScaleY);
        return new Point(x, y);
    }
    private void Player_SizeChanged(object sender, SizeChangedEventArgs e) => PositionPlayerControls();
    private void PositionPlayerControls()
    {
        if (PlayerSurface is null || _changingPlayerLayout || _positionQueued) return;
        _positionQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            _positionQueued = false;
            var size = new Size(Math.Max(1, PlayerShell.ActualWidth), Math.Max(1, PlayerShell.ActualHeight));
            var radius = _miniPlayer ? MiniRadius : _windowFrame?.Rounded == true ? WindowFrame.CornerRadius : 0;
            // Rebuilding the clip repaints the whole transparent overlay window: only do it when its shape changes.
            if (size != _surfaceSize || radius != _surfaceRadius)
            {
                _surfaceSize = size; _surfaceRadius = radius;
                PlayerSurface.Width = size.Width; PlayerSurface.Height = size.Height;
                var clip = new RectangleGeometry(new Rect(size), radius, radius); clip.Freeze(); PlayerSurface.Clip = clip;
            }
            RepositionPlayerLayers();
            if (PlayerOptionsPopup.IsOpen) { PlayerOptionsPopup.HorizontalOffset = .01; PlayerOptionsPopup.HorizontalOffset = 0; }
        }, DispatcherPriority.Render);
    }
    private Size _surfaceSize;
    private double _surfaceRadius = -1;
    private void ShowPlayerControls()
    {
        _lastPlayerInteraction = DateTimeOffset.UtcNow;
        if (!OpenPlayerSurface() || !PlayerInFront) return;
        PlayerSurface.Cursor = Cursors.Arrow;
        // A title's picture waits for the video: only the way back, once the pointer moves (SetPlayerPanels).
        if (_lights is not null && !_lightsPointer) return;
        // The keyboard help stands for the controls while it shows.
        if (_controlsVisible || KeysHelpOpen) return;
        _controlsVisible = true;
        SetPlayerPanels(true, 160);
    }
    private void HidePlayerControls()
    {
        if (!_controlsVisible) return;
        _controlsVisible = false;
        SetPlayerPanels(false, 240);
        if (!_miniPlayer && !KeysHelpOpen) PlayerSurface.Cursor = Cursors.None;
    }
    private bool PlayerInFront => IsActive || _args.Contains("--player-check");
    /// <summary>
    /// Keeps a hit-testable surface above the native video while something plays in view, Mira in front or not, even
    /// after the controls fade (fully transparent pixels of a layered HWND would let mouse input pass through): a click
    /// on the picture always reaches Mira, never mpv's own window. Closed while the mini-player is dragged, gliding or
    /// tucked away.
    /// </summary>
    private bool OpenPlayerSurface()
    {
        if (!_playing || _morphing || _pip is not null || WindowState == WindowState.Minimized || (_miniPlayer && !MiniSettled)) return false;
        // Called on every mouse move: layout changes position the overlay themselves, so only a new window needs it.
        if (!PlayerOverlayLayer.IsOpen)
        {
            // Showing the controls' windows waits for WPF's drawing thread, busy with the title's picture: that froze it, 0.15 to
            // 0.26 s on the Dell (2026-12-24). Nothing to control yet: made ahead (ReadyPlayerSurface), they show in the black that
            // brings the video (RevealVideo), or once the pointer moves. The tick of the title before, still counting while
            // Jellyfin answers for the next one, asks for them too.
            if (_lights is not null && !_lightsPointer) return false;
            using (FrameProbe.Time("controls' windows shown")) { PositionPlayerControls(); PlayerOverlayLayer.IsOpen = true; TransportLayer.IsOpen = true; }
            // The keyboard was on the controls when they closed (the next title): the player's keys answer again at once.
            var had = PlayerOverlayLayer.TakeFocusBack() | TransportLayer.TakeFocusBack();
            if (had && IsActive && !_miniPlayer) Dispatcher.BeginInvoke(() => { if (PlayerOverlayLayer.IsOpen && IsActive && !PlayerSurface.IsKeyboardFocusWithin && !PlayerTransport.IsKeyboardFocusWithin) PlayerSurface.Focus(); }, DispatcherPriority.Input);
        }
        return true;
    }
    /// <summary>The controls' windows made before the title's picture moves, unseen: only shown later (<see cref="OpenPlayerSurface"/>).</summary>
    private void ReadyPlayerSurface() { using (FrameProbe.Time("controls' windows made")) { PlayerOverlayLayer.Prepare(); TransportLayer.Prepare(); } }
    /// <summary>
    /// Mira in front, playing full size, and its thread with no keyboard at all: the player's controls take it, so K, Space
    /// and the arrows answer without a click. Each tick (100 ms), a single GetFocus when nothing is lost.
    /// </summary>
    private void KeepPlayerKeys()
    {
        if (!IsActive || _miniPlayer || _pip is not null || !PlayerOverlayLayer.IsOpen || !PlayerOverlayLayer.TakeLostKeyboard()) return;
        if (!PlayerSurface.IsKeyboardFocusWithin && !PlayerTransport.IsKeyboardFocusWithin) PlayerSurface.Focus();
    }
    /// <summary>Mira went to the background: its menu closes and the controls fade, the pointer stays visible over it.</summary>
    private void LeavePlayerControls()
    {
        _surfaceClick.Stop(); PlayerOptionsPopup.IsOpen = false;
        if (_controlsVisible) { _controlsVisible = false; SetPlayerPanels(false, 240); }
        PlayerSurface.Cursor = Cursors.Arrow;
    }
    private void SetPlayerPanels(bool visible, int duration)
    {
        foreach (var panel in new UIElement[] { PlayerHeader, PlayerControls, PlayerTransport, PlayerWindowChrome })
        {
            // Nothing to play yet: the title's name is where the bar would be.
            if (visible && _lights is not null && (panel == PlayerControls || panel == PlayerTransport)) continue;
            panel.IsHitTestVisible = visible; Motion.Fade(panel, visible ? 1 : 0, duration);
        }
        if (!visible) { _volumeHide.Stop(); SetVolumeReveal(false); }
        SeekBar.Live = visible; UpdateSkip(); LiftSubtitlesOverBar(); UpdateGroupPill();
    }
    /// <summary>The engine whose subtitles <see cref="_barLift"/> moved, and its own sub-margin-y, put back when the bar goes.</summary>
    private MpvEngine? _barEngine;
    private int _barMargin = 22;
    /// <summary>The sub-pos set while the bottom bar shows; null: the subtitles at their own place.</summary>
    private int? _barLift;
    /// <summary>
    /// While the bottom bar shows, the subtitles go above its title and time, as on video sites and in the small window
    /// (<see cref="PictureInPicture.SubtitleLift"/>): the bar's shade and text would otherwise sit over them each time the
    /// pointer moves. Back to their place once the bar goes. In the mini-player, for the skip pill alone; never while the small window has the
    /// video (its own lift). <paramref name="again"/>: set again after Réglages restyled the subtitles.
    /// </summary>
    private void LiftSubtitlesOverBar(bool again = false)
    {
        if (_mpv is not { } mpv || _pip is not null) return;
        KnowBarEngine(mpv);
        // mpv still opening the file: no subtitle shows yet, and each set would wait for its core (MpvClient.Opening).
        // The tick after the first picture lifts them, _barLift unchanged until then.
        if (mpv.Opening) return;
        int? lift = null;
        if (_controlsVisible && !_miniPlayer && PlayerSurface.ActualHeight > 0 && PlayerControlsBody.IsVisible)
        {
            var top = PlayerControlsBody.TranslatePoint(new Point(), PlayerSurface).Y;
            lift = PictureInPicture.SubtitleLift(PlayerSurface.ActualHeight - top + 8, PlayerSurface.ActualHeight, SubtitleStyle.Height(_settings.SubtitleHeight));
        }
        // In the mini-player only the skip pill moves them: its few seconds in the corner, or as long as it counts down.
        else if (_miniPlayer && MiniSkip.Shown) lift = PictureInPicture.SubtitleLift(MiniSkip.Room, PlayerSurface.ActualHeight, SubtitleStyle.Height(_settings.SubtitleHeight));
        if (lift == _barLift && !again) return;
        if (lift is { } position) { mpv.Set("sub-margin-y", "0"); mpv.Set("sub-pos", position.ToString(CultureInfo.InvariantCulture)); }
        else if (_barLift is not null || again) { mpv.Set("sub-margin-y", _barMargin.ToString(CultureInfo.InvariantCulture)); mpv.Set("sub-pos", SubtitleStyle.Height(_settings.SubtitleHeight).ToString(CultureInfo.InvariantCulture)); }
        _barLift = lift;
    }
    /// <summary>
    /// A new engine's own sub-margin-y, put back when the bar goes: read when it is made, before any file
    /// (<see cref="PrepareEngine"/>), not at the first tick while it opens one.
    /// </summary>
    private void KnowBarEngine(MpvEngine mpv)
    {
        if (ReferenceEquals(mpv, _barEngine)) return;
        _barEngine = mpv; _barLift = null;
        _barMargin = mpv.Number("sub-margin-y", 22) is var margin and >= 0 and <= 600 ? (int)margin : 22;
    }
    /// <param name="keep">The next title takes the player over: the controls' windows are hidden, not destroyed.</param>
    private void ClosePlayerPopups(bool keep = false)
    {
        _surfaceClick.Stop(); _lastSurfacePoint = null;
        // Opened again later, the surface starts as nothing shows it now: controls hidden.
        if (_controlsVisible) { _controlsVisible = false; SetPlayerPanels(false, 0); }
        if (keep) { PlayerOverlayLayer.Rest(); TransportLayer.Rest(); } else PlayerOverlayLayer.IsOpen = TransportLayer.IsOpen = false;
        PlayerOptionsPopup.IsOpen = false; HidePlayState();
        if (_keysHelp is not null) _keysHelp.Visibility = Visibility.Collapsed;
        _volumeHide.Stop(); SetVolumeReveal(false);
        PlayerSurface.Cursor = Cursors.Arrow;
    }
    private void UpdatePlayerControls()
    {
        if (!_playing || WindowState == WindowState.Minimized) { ClosePlayerPopups(); return; }
        // A new engine (the next episode) or a new size: the subtitles follow the bar.
        LiftSubtitlesOverBar();
        if (_morphing || _pip is not null || _miniPlayer && !MiniSettled) { if (PlayerOverlayLayer.IsOpen) ClosePlayerPopups(); return; }
        // Also when playback started with Mira in the background (the next episode, the group).
        OpenPlayerSurface();
        if (!PlayerInFront) { if (_controlsVisible || PlayerOptionsPopup.IsOpen) LeavePlayerControls(); return; }
        if (!_loaded || _seeking || PlayerOptionsPopup.IsOpen || VolumeSlider.IsMouseCaptureWithin || (_keyboardNavigation && (PlayerControls.IsKeyboardFocusWithin || PlayerTransport.IsKeyboardFocusWithin || PlayerHeader.IsKeyboardFocusWithin))) return;
        var idle = DateTimeOffset.UtcNow - _lastPlayerInteraction;
        if (_miniPlayer) { if (!PlayerSurface.IsMouseOver && !PlayerTransport.IsMouseOver && idle > MiniIdle) HidePlayerControls(); return; }
        // While playing, a pointer resting on the controls keeps them. Once paused they leave anyway.
        if (!_session.Paused && _controlsVisible && (PointerOnBars() || SkipButton.IsMouseOver || MiniSkip.IsMouseOver)) return;
        if (idle > (_session.Paused ? PausedIdle : PlayingIdle)) HidePlayerControls();
    }
    private void PlayerSurface_MouseMove(object sender, MouseEventArgs e)
    {
        var point = e.GetPosition(PlayerSurface);
        if (_lastSurfacePoint is { } previous && (point - previous).LengthSquared < 1) return;
        // The surface opened under the pointer (Lights_MouseMove): only its next move counts.
        if (_lights is not null && _lastSurfacePoint is null) { _lastSurfacePoint = point; return; }
        _lastSurfacePoint = point; ++_surfaceMotionCount; if (_lights is not null) _lightsPointer = true;
        if (_miniPlayer && _miniPress is { } press && e.LeftButton == MouseButtonState.Pressed && !_miniDragging && (Mouse.GetPosition(Root) - press).Length > 5) { BeginMiniDrag(); return; }
        ShowPlayerControls();
    }
    private void PlayerSurface_MouseLeave(object sender, MouseEventArgs e) => _lastSurfacePoint = null;
    /// <summary>The pointer rests on the bottom bar (from just above the title) or on the top band.</summary>
    private bool PointerOnBars() => PlayerTransport.IsMouseOver || PlayerSurface.IsMouseOver && InBarBand(Mouse.GetPosition(PlayerSurface));
    /// <summary>
    /// The bands of the top and bottom bars, shown or not: from just above the title to the bottom, from the top to just
    /// under the back button. The shades take no clicks, so the band is measured.
    /// </summary>
    private bool InBarBand(Point point)
    {
        var bottom = PlayerControlsBody.TranslatePoint(new Point(), PlayerSurface).Y - 12;
        var top = PlayerHeaderBody.TranslatePoint(new Point(0, PlayerHeaderBody.ActualHeight), PlayerSurface).Y + 12;
        return point.Y >= bottom || point.Y <= top;
    }
    /// <summary>
    /// A click on the picture pauses or resumes, a double click goes fullscreen. Never in the bands of the bars (a click
    /// that misses the subtitles or the volume), nor the click that brings Mira back to the front: they show the controls.
    /// </summary>
    private void PlayerSurface_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var activating = (ReferenceEquals(sender, PlayerTransport) ? TransportLayer : PlayerOverlayLayer).TakeActivatingClick();
        // The press that closed a menu went no further, but WPF counted it: the presses that quickly follow it at the same
        // spot are counted without it (the next one is a first click, the one after it a double click).
        if (e.ClickCount == 1) _pressClosedMenu = false;
        var clicks = _pressClosedMenu ? e.ClickCount - 1 : e.ClickCount;
        if (SwallowsPress()) { e.Handled = true; return; }
        if (_miniPlayer) { MiniPointerDown(e, activating); return; }
        if (e.OriginalSource != PlayerSurface) return;
        PlayerSurface.Focus(); ShowPlayerControls(); e.Handled = true;
        _surfaceClick.Stop();
        if (activating || InBarBand(e.GetPosition(PlayerSurface))) return;
        if (clicks != 2) { _surfaceClickToggled = false; _surfaceClick.Start(); return; }
        // A slow double click (Windows' interval is 500 ms by default, the wait for a single click 220 ms): its first
        // press already paused or resumed. The double click is fullscreen alone, so that first toggle is undone.
        if (_surfaceClickToggled && _playing) Pause_Click(this, new());
        _surfaceClickToggled = false; ToggleFullscreen();
    }
    private void PlayerSurface_MouseUp(object sender, MouseButtonEventArgs e) { if (_miniPlayer) MiniPointerUp(e); }
    private void PlayerChrome_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource != PlayerWindowChrome || _fullscreen || _couchScreen || _miniPlayer) return;
        if (e.ClickCount == 2) Maximize_Click(sender, e); else DragMove();
        e.Handled = true;
    }
    /// <summary>Player shortcuts are read before any focused control: a clicked button can no longer
    /// replay its action on Space, and a clicked slider no longer swallows the arrows.</summary>
    private void Player_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || !_playing || PlayerOptionsPopup.IsOpen || FromTorLinkTerminal(e)) return;
        // The keyboard help (MainWindow.PlayerKeys): « ? » opens and closes it, Esc closes it; the other keys go on working.
        if (KeysHelpOpen && e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None) { CloseKeysHelp(); e.Handled = true; return; }
        if (IsHelpKey(e) && !_miniPlayer && !IsTyping(e)) { if (!e.IsRepeat) ToggleKeysHelp(); e.Handled = true; return; }
        // Shift + ← / →: a longer jump (one minute). Ctrl and Alt keep their meaning (Ctrl + 1 to 5 are the rail's pages).
        if (Keyboard.Modifiers == ModifierKeys.Shift && e.Key is Key.Left or Key.Right && !IsTyping(e)) { SeekRelative(e.Key == Key.Left ? -LongJump : LongJump, e.IsRepeat); ShowPlayerControls(); e.Handled = true; return; }
        // Ctrl+S: the picture kept (MainWindow.PlayerCapture), not in the mini-player.
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S && !_miniPlayer && !IsTyping(e)) { if (!e.IsRepeat) _ = CapturePictureAsync(); e.Handled = true; return; }
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (IsTyping(e)) return;
        // While browsing with the mini-player, the library keeps its keys unless the player has focus.
        if (_miniPlayer && !ReferenceEquals(sender, PlayerSurface) && !ReferenceEquals(sender, PlayerTransport) && !IsInPlayer(e.OriginalSource as DependencyObject)) return;
        switch (e.Key)
        {
            case Key.Space or Key.K: if (!e.IsRepeat) Pause_Click(this, new()); break;
            // J, K and L as on the Mac (and on video sites).
            case Key.Left or Key.J: SeekRelative(-10, e.IsRepeat); break;
            case Key.Right or Key.L: SeekRelative(10, e.IsRepeat); break;
            case Key.Up: ChangeVolume(5); break;
            case Key.Down: ChangeVolume(-5); break;
            case Key.M: if (!e.IsRepeat) Mute_Click(this, new()); break;
            case Key.F or Key.F11: if (!e.IsRepeat) ToggleFullscreen(); break;
            case Key.C: if (!e.IsRepeat) ToggleSubtitles(); break;
            // 0 to 9 (top row or numeric keypad): jump to 0 to 90 % of the title.
            case >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9: if (!e.IsRepeat) SeekToTenth(e.Key >= Key.NumPad0 ? e.Key - Key.NumPad0 : e.Key - Key.D0); break;
            case Key.S: if (!SkipAvailable) return; if (!e.IsRepeat) Skip_Click(this, new()); e.Handled = true; return;
            // Page Down and Page Up: the next chapter, the start of this one or the one before (PlaybackMarkers.ChapterJump).
            case Key.PageDown or Key.PageUp: if (!_loaded || PlaybackMarkers.ChapterJump(_skips.Chapters, _session.Position, e.Key == Key.PageDown) is not { } chapter) return; if (!e.IsRepeat) SeekTo(chapter); e.Handled = true; return;
            case Key.N: if (!NextButton.IsEnabled) return; if (!e.IsRepeat) Next_Click(this, new()); e.Handled = true; return;
            case Key.P: if (!PreviousButton.IsEnabled || PreviousButton.Visibility != Visibility.Visible) return; if (!e.IsRepeat) Previous_Click(this, new()); e.Handled = true; return;
            // The two keys beside M: a frame back, a frame forward (comma and full stop, or comma and semicolon on an AZERTY).
            case Key.OemComma or Key.OemPeriod: if (!_loaded || _miniPlayer) return; StepFrame(e.Key == Key.OemPeriod); break;
            case Key.E: if (!PlayerEpisodesButton.IsEnabled || PlayerEpisodesButton.Visibility != Visibility.Visible || _miniPlayer) return; if (!e.IsRepeat) Episodes_Click(this, new()); e.Handled = true; return;
            default: return;
        }
        ShowPlayerControls(); e.Handled = true;
    }
    private const double LongJump = 60;
    private static bool IsTyping(KeyEventArgs e) => e.OriginalSource is TextBoxBase or System.Windows.Controls.PasswordBox or ComboBox or ComboBoxItem;
    /// <summary>The wheel over the picture changes the volume, as over the speaker.</summary>
    private void PlayerSurface_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || !_playing || _miniPlayer || PlayerOptionsPopup.IsOpen || e.Delta == 0) return;
        ChangeVolume(e.Delta > 0 ? 5 : -5); ShowPlayerControls(); e.Handled = true;
    }
    /// <summary>0 to 9: jumps to that tenth of the title (0 = the start).</summary>
    private void SeekToTenth(int tenth)
    {
        if (_mpv is null || !_loaded || _session.Duration <= 0) return;
        var target = Math.Min(_session.Duration * tenth / 10, Math.Max(0, _session.Duration - .5));
        if (!TryCommand("seek", target.ToString(CultureInfo.InvariantCulture), "absolute+exact")) return;
        HoldPosition(target); ShowSeekPill($"{tenth * 10} %"); ShowPlayerControls(); SeekedForGroup();
    }
    private string? _subtitlesBeforeOff; private int? _convertedBeforeOff;
    /// <summary>C: subtitles off, and on again with the track that was showing (else the first one).</summary>
    private void ToggleSubtitles()
    {
        if (_mpv is null || !_loaded) return;
        if (_converted is { } converted)
        {
            var sid = _mpv.Get("sid"); var shown = converted.Shown(sid);
            if (shown is not null || converted.Stream.Burned is not null || converted.ShowsOther(sid))
            {
                _convertedBeforeOff = shown; _subtitlesBeforeOff = shown is null && sid is not (null or "no" or "" or "false") ? sid : null;
                if (shown is null && _subtitlesBeforeOff is not null) _mpv.Set("sid", "no"); else _ = ChooseConvertedAsync(text: -1);
                ShowSeekPill(L("Sous-titres désactivés", "Subtitles off"));
                return;
            }
            if (_subtitlesBeforeOff is not null) { _mpv.Set("sid", _subtitlesBeforeOff); ShowSeekPill(L("Sous-titres activés", "Subtitles on")); return; }
            // Pictures drawn in before come back drawn in: as text, nothing showed, and « off » was kept for the series.
            if (converted.Back(_convertedBeforeOff) is not { } again) { ShowSeekPill(L("Aucun sous-titre", "No subtitles")); return; }
            _ = converted.IsPicture(again) ? ChooseConvertedAsync(burn: again) : ChooseConvertedAsync(text: again); ShowSeekPill(L("Sous-titres activés", "Subtitles on"));
            return;
        }
        var current = _mpv.Get("sid") ?? "no";
        if (current is not ("no" or "" or "false")) { _subtitlesBeforeOff = current; _mpv.Set("sid", "no"); ShowSeekPill(L("Sous-titres désactivés", "Subtitles off")); RememberTracks(); return; }
        var back = _subtitlesBeforeOff ?? _mpv.Tracks().FirstOrDefault(t => t.Type == "sub")?.Id;
        if (back is null) { ShowSeekPill(L("Aucun sous-titre", "No subtitles")); return; }
        _mpv.Set("sid", back); ShowSeekPill(L("Sous-titres activés", "Subtitles on")); RememberTracks();
    }
    private DispatcherTimer? _seekPillHide; private double _seekPillTotal;
    /// <summary>A short pill in the middle of the picture: the jump (« +10 s », adding up while the key repeats), the tenth, the subtitles.</summary>
    private void ShowSeekPill(string text)
    {
        if (_miniPlayer) return;
        SeekPillText.Text = text;
        HidePlayState();
        if (SeekPill.Visibility != Visibility.Visible) Motion.Reveal(SeekPill, 160, 4);
        if (_seekPillHide is null) { _seekPillHide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) }; _seekPillHide.Tick += (_, _) => { _seekPillHide.Stop(); _seekPillTotal = 0; SeekPill.Visibility = Visibility.Collapsed; }; }
        _seekPillHide.Stop(); _seekPillHide.Start();
    }
    /// <summary>« ±10 s », the sum of the jumps made within the same second.</summary>
    private void ShowSeekPill(double seconds)
    {
        if (_seekPillHide is not { IsEnabled: true } || Math.Sign(_seekPillTotal) != Math.Sign(seconds)) _seekPillTotal = 0;
        _seekPillTotal += seconds;
        ShowSeekPill((_seekPillTotal < 0 ? "−" : "+") + Math.Abs(_seekPillTotal).ToString("0", CultureInfo.InvariantCulture) + " s");
    }
    private bool IsInPlayer(DependencyObject? node)
    {
        for (; node is not null; node = (node is Visual ? VisualTreeHelper.GetParent(node) : null) ?? LogicalTreeHelper.GetParent(node))
            if (ReferenceEquals(node, PlayerShell) || ReferenceEquals(node, PlayerSurface) || ReferenceEquals(node, PlayerTransport)) return true;
        return false;
    }
    private void ChangeVolume(double delta)
    {
        VolumeSlider.Value = Math.Clamp(VolumeSlider.Value + delta, 0, VolumeBoost.Maximum); UpdateMuteIcon();
        // The level shows for a moment beside the speaker.
        if (!_miniPlayer) { SetVolumeReveal(true); HideVolumeSoon(); }
    }
    private void HandlePlayerMessage(string message)
    {
        if (!_playing) return;
        switch (message)
        {
            case "mira-motion": ShowPlayerControls(); break;
            case "mira-fullscreen": ToggleFullscreen(); break;
            // In couch mode, as on a TV: back stops the film.
            case "mira-back" or "mira-backspace" when InCouchMode && !_miniPlayer: _ = LeavePlayerAsync(); break;
            case "mira-back" when KeysHelpOpen: CloseKeysHelp(); break;
            case "mira-keys" when !_miniPlayer: ToggleKeysHelp(); break;
            case "mira-capture" when !_miniPlayer: _ = CapturePictureAsync(); break;
            case "mira-frame-back" or "mira-frame-forward" when _loaded && !_miniPlayer: StepFrame(message == "mira-frame-forward"); ShowPlayerControls(); break;
            case "mira-back": if (_fullscreen) ToggleFullscreen(); else if (!_miniPlayer) SetMiniPlayerSmoothly(true); break;
            case "mira-mini": SetMiniPlayerSmoothly(!_miniPlayer); break;
            case "mira-pause": Pause_Click(this, new()); break;
            case "mira-seek-back": SeekRelative(-10); ShowPlayerControls(); break;
            case "mira-seek-forward": SeekRelative(10); ShowPlayerControls(); break;
            case "mira-seek-back-long": SeekRelative(-LongJump); ShowPlayerControls(); break;
            case "mira-seek-forward-long": SeekRelative(LongJump); ShowPlayerControls(); break;
            case "mira-subtitles": ToggleSubtitles(); break;
            case var tenth when tenth.StartsWith("mira-tenth-", StringComparison.Ordinal) && tenth.Length == 12 && char.IsAsciiDigit(tenth[^1]): SeekToTenth(tenth[^1] - '0'); break;
            case "mira-volume-up": ShowPlayerControls(); ChangeVolume(5); break;
            case "mira-volume-down": ShowPlayerControls(); ChangeVolume(-5); break;
            case "mira-mute": Mute_Click(this, new()); break;
            case "mira-skip": if (SkipAvailable) Skip_Click(this, new()); break;
            case "mira-next": if (NextButton.IsEnabled) Next_Click(this, new()); break;
            case "mira-previous": if (PreviousButton.IsEnabled && PreviousButton.Visibility == Visibility.Visible) Previous_Click(this, new()); break;
            case "mira-episodes": if (PlayerEpisodesButton.IsEnabled && PlayerEpisodesButton.Visibility == Visibility.Visible && !_miniPlayer) Episodes_Click(this, new()); break;
        }
    }
    private void Scrub(double seconds)
    {
        PositionText.Text = PlayerTime.Position(seconds, _session.Duration, _settings.TimeLeft); UpdateChapterText(seconds); ShowPlayerControls();
        if (_mpv is null || !_loaded || DateTimeOffset.UtcNow - _lastScrub < TimeSpan.FromMilliseconds(90)) return;
        _lastScrub = DateTimeOffset.UtcNow;
        // Keyframe seeks follow the pointer quickly; the release performs the exact seek.
        TryCommand("seek", seconds.ToString(CultureInfo.InvariantCulture), "absolute+keyframes");
    }
    private void SeekTo(double seconds)
    {
        _seeking = false; _lastScrub = DateTimeOffset.MinValue;
        if (_mpv is null || !_loaded) return;
        if (TryCommand("seek", seconds.ToString(CultureInfo.InvariantCulture), "absolute+exact")) { HoldPosition(seconds); SeekedForGroup(); }
        ShowPlayerControls();
    }
    /// <summary>
    /// Above the time (maquette B, 2026-11-14): the chapter being played, then when the title ends at this speed
    /// (« Part A · Ends at 10:41 PM », the end alone without chapters).
    /// </summary>
    /// <remarks>
    /// When the file names its chapters, the chapter's name (« Chapters » over an unnamed one) is a link with a chevron
    /// that opens their list (maquette 3 D, 2026-12-03), the end beside it in plain text.
    /// </remarks>
    private void UpdateChapterText(double seconds)
    {
        // While mpv opens the file (FileLoaded's chapters, Jellyfin's markers), its speed without waiting for its core: a
        // title starts at 1 (MpvClient.TitleOptions, the group's catch-up ended), as Discord's card takes it (MpvClient.Opening).
        var speed = _mpv is { Opening: false } mpv ? mpv.Number("speed", 1) : 1;
        var chapter = SeekBar.ChapterAt(seconds); var ends = PlayerTime.EndsAt(seconds, _session.Duration, speed, DateTime.Now);
        var listed = HasNamedChapters;
        var name = listed ? chapter ?? L("Chapitres", "Chapters") : "";
        var rest = listed ? (string.IsNullOrWhiteSpace(ends) ? "" : " · " + ends) : PlayerTime.Line(chapter, ends);
        if (ChapterName.Text != name) ChapterName.Text = name;
        if (ChapterText.Text != rest) ChapterText.Text = rest;
        var button = listed ? Visibility.Visible : Visibility.Collapsed;
        if (ChapterButton.Visibility != button) ChapterButton.Visibility = button;
        var visibility = listed || rest.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (ChapterLine.Visibility != visibility) ChapterLine.Visibility = visibility;
    }
    /// <summary>The line above the time as it reads (« Part A · Ends at 10:41 PM »): the player checks read it.</summary>
    private string ChapterLineText => ChapterName.Text + ChapterText.Text;
    /// <summary>At least one chapter has a real name: the list is offered (« Chapter 1 »… alone stay on the bar).</summary>
    private bool HasNamedChapters => SeekBar.Chapters.Any(c => !PlaybackMarkers.IsNumbered(c.Title));
    private void Chapters_Click(object sender, RoutedEventArgs e) => TogglePlayerMenu(ChapterButton);
    /// <summary>The chapters, their start on the right, the one playing raised; a click goes there and closes the list.</summary>
    private void BuildChaptersMenu()
    {
        ChapterList.Children.Clear();
        var chapters = SeekBar.Chapters; var at = _session.Position;
        var current = Math.Max(0, chapters.Count(c => c.Start <= at + .01) - 1);
        for (var i = 0; i < chapters.Count; i++)
        {
            var chapter = chapters[i]; var playing = i == current;
            var name = string.IsNullOrWhiteSpace(chapter.Title) ? L($"Chapitre {i + 1}", $"Chapter {i + 1}") : chapter.Title.Trim();
            var row = new DockPanel();
            var start = new TextBlock { Text = Views.Timeline.Label(chapter.Start), FontSize = 12, FontWeight = FontWeights.Normal, Foreground = Palette.Get(playing ? "Text" : "Faint"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Documents.Typography.SetNumeralAlignment(start, FontNumeralAlignment.Tabular);
            DockPanel.SetDock(start, Dock.Right); row.Children.Add(start);
            row.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = playing ? FontWeights.Bold : FontWeights.SemiBold, Foreground = Palette.Get(playing ? "Text" : "TextBody"), VerticalAlignment = VerticalAlignment.Center });
            var item = new Button { Style = (Style)FindResource("PlayerMenuItem"), Content = row, Tag = playing ? "current" : null };
            if (playing) item.Background = Palette.Get("Raised");
            System.Windows.Automation.AutomationProperties.SetName(item, $"{name}, {Views.Timeline.Label(chapter.Start)}");
            var target = chapter.Start;
            item.Click += (_, _) => { PlayerOptionsPopup.IsOpen = false; SeekTo(target); ChapterChosen(); };
            ChapterList.Children.Add(item);
        }
    }
    /// <summary>A chapter chosen by Enter: the keyboard comes back on « Chapters », as Escape does; a click lets the bar go.</summary>
    private void ChapterChosen()
    {
        if (_menuByKeyboard) { _keyboardNavigation = true; Accessible.SetFocusRingShown(this, true); }
        if (_keyboardNavigation) ChapterButton.Focus();
    }
    private Button? CurrentChapterRow() => ChapterList.Children.OfType<Button>().FirstOrDefault(x => Equals(x.Tag, "current"));
    /// <summary>A click on the time: what is left instead of what is played, or back; kept for the next videos.</summary>
    private void PlayerTime_Click(object sender, RoutedEventArgs e)
    {
        _settings.TimeLeft = !_settings.TimeLeft; AutoSaveSettings();
        PositionText.Text = PlayerTime.Position(_session.Position, _session.Duration, _settings.TimeLeft);
        ShowPlayerControls();
    }
    private bool TryCommand(params string[] arguments)
    {
        // Any seek replaces the exact one a held key left to come (SettleSeek); the time mpv reports is the old one for a moment.
        if (arguments is ["seek", ..]) { _seekSettle?.Stop(); _lastSeek = DateTimeOffset.UtcNow; }
        try { _mpv?.Command(ClampLiveSeek(arguments)); return _mpv is not null; }
        catch (IOException) { return false; }
    }
    private void MiniPlayer_Click(object sender, RoutedEventArgs e) => SetMiniPlayerSmoothly(!_miniPlayer);
    private void ExpandPlayer_Click(object sender, RoutedEventArgs e) => SetMiniPlayerSmoothly(false);
    private void SetMiniPlayer(bool mini, bool preserveFullscreen = false)
    {
        if (!_playing) return;
        if (mini) EndLights();
        // Back from « Image dans l’image »: the video into this window again before the player takes it.
        if (!mini) EndPip(show: true);
        if (_fullscreen && !preserveFullscreen) ToggleFullscreen();
        PlayerOptionsPopup.IsOpen = false; ClosePreview();
        var wasMini = _miniPlayer; _miniPlayer = mini;
        _changingPlayerLayout = true;
        if (mini) EnterMiniLayout(keepPlacement: wasMini); else ResetMiniPlacement();
        // The library under the mini-player as the titles played left it (drawn later behind the full player).
        if (mini) RenderIfStale();
        LibraryShell.Visibility = NavigationRail.Visibility = mini ? Visibility.Visible : Visibility.Collapsed;
        if (!mini) { AutoSaveSettings(); if (!_morphing) LeavePagesForPlayer(); }
        TitleBar.Visibility = mini ? Visibility.Visible : Visibility.Collapsed;
        PlayerWindowChrome.Visibility = mini || _fullscreen || _couchScreen ? Visibility.Collapsed : Visibility.Visible;
        // 42 above and 22 below the 44-unit back button: the header must stay at least 108 high.
        PlayerHeader.Height = mini ? 58 : 108; PlayerControls.Height = mini ? 84 : 210;
        PlayerHeaderBody.Margin = mini ? new Thickness(14, 10, 8, 0) : new Thickness(24, _fullscreen || _couchScreen ? 22 : 42, 24, 22);
        PlayerControlsBody.Margin = mini ? new Thickness(14, 0, 14, 8) : new Thickness(24, 0, 24, 14);
        // The mini-player shows its title at the top and keeps only play / pause, centred under the timeline.
        PlayerInfo.Visibility = mini ? Visibility.Collapsed : Visibility.Visible;
        MiniTitle.Visibility = MiniPipButton.Visibility = MiniExpandButton.Visibility = MiniCloseButton.Visibility = mini ? Visibility.Visible : Visibility.Collapsed;
        PlayerTransport.Height = PlayerTransportSlot.Height = mini ? 36 : 44; PlayerTransportSlot.Margin = new Thickness(-8, mini ? 0 : 2, -8, 0);
        Grid.SetColumnSpan(PlayerLeftGroup, mini ? 3 : 1); PlayerLeftGroup.HorizontalAlignment = mini ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        foreach (var control in new FrameworkElement[] { PlayerBackButton, PlayerVolumeGroup, PlayerRightGroup }) control.Visibility = mini ? Visibility.Collapsed : Visibility.Visible;
        // No keyboard help in the mini-player, nor in couch mode (a gamepad, a TV).
        PlayerKeysButton.Visibility = InCouchMode ? Visibility.Collapsed : Visibility.Visible;
        if (mini && _keysHelp is not null) _keysHelp.Visibility = Visibility.Collapsed;
        NextButton.Visibility = PreviousButton.Visibility = PlayerEpisodesButton.Visibility = !mini && !_demo && _session.Item?.Type == "Episode" ? Visibility.Visible : Visibility.Collapsed;
        PauseButton.Width = PauseButton.Height = mini ? 34 : 40; Motion.SetRadius(PauseButton, new CornerRadius(mini ? 17 : 20));
        PauseIcon.Width = PauseIcon.Height = mini ? 19 : 24;
        _changingPlayerLayout = false; PositionPlayerControls();
        // Under the video that shrinks, the page is simply there: a fade would show the library, or black, behind it first.
        if (mini) { if (!_morphing) Motion.Reveal(LibraryScroll, 220, 5); if (!wasMini) RestoreDetailPage(refresh: false, at: _morphing); UpdateNavigation(); }
        // Last: their windows made first left the library showing 0.3 to 0.45 s before the title's page (Dell, 2026-12-24).
        ShowPlayerControls(); UpdateSkip();
        ShowReminder();
        if (mini && !wasMini && _loaded) _ = RefreshMiniResumeAsync();
        // Reduced while the title still opens under the black sheet (Back at once): the sheet goes, the page shows, and the
        // picture arrives in the mini-player (RevealVideo). Before, the sheet covered the page until the first picture.
        if (mini && _videoWaits) { _ = Shade?.LiftAsync(LiftMs); if (!_loaded) SetPlayerLoading(true); }
        // In its own window: the library alone in this one, the mini-player's place left empty.
        if (_pip is not null) HideForPip();
    }
    /// <summary>The player takes the whole window: the page open over the library goes, and comes back with the mini-player or when playback stops.</summary>
    private void LeavePagesForPlayer()
    {
        if (DetailOverlay.Visibility == Visibility.Visible && _detail is not null) _returnToDetail = _detail;
        if (ShelfOverlay.Visibility == Visibility.Visible && _shelfBox is not null) _returnToShelf = true;
        _returnToSettings = SettingsOverlay.Visibility == Visibility.Visible;
        DetailOverlay.Visibility = ShelfOverlay.Visibility = SettingsOverlay.Visibility = LoginOverlay.Visibility = Visibility.Collapsed;
    }
    private async void StopPlayer_Click(object sender, RoutedEventArgs e)
    { await LeavePlayerAsync(); if (!_demo) await RefreshAsync(quiet: true); else RenderDemo(); FrameProbe.Mark("refreshed"); }
    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        if (_mpv is null) return;
        if (_mpv.Flag("mute") || VolumeSlider.Value <= 0)
        {
            if (VolumeSlider.Value <= 0) VolumeSlider.Value = _lastAudibleVolume;
            _mpv.Set("mute", "no");
        }
        else _mpv.Set("mute", "yes");
        _muted = _mpv.Flag("mute");
        UpdateMuteIcon(); ShowPlayerControls();
    }
    private void UpdateMuteIcon()
    {
        var muted = _mpv?.Flag("mute") == true || VolumeSlider.Value <= 0;
        Motion.Swap(VolumeIcon, muted ? "mute" : VolumeSlider.Value < 50 ? "volume-low" : "volume");
        var label = muted ? L("Réactiver le son · M", "Unmute · M") : L("Couper le son · M", "Mute · M");
        if (!Equals(MuteButton.ToolTip, label)) { MuteButton.ToolTip = label; System.Windows.Automation.AutomationProperties.SetName(MuteButton, muted ? L("Réactiver le son", "Unmute") : L("Couper le son", "Mute")); }
    }

    // Volume slider beside the speaker: out while the pointer is on the group, while dragging, or with keyboard focus.
    // A click also focuses the speaker: only focus reached with the keyboard keeps the slider out.
    private bool KeepVolumeOpen => PlayerVolumeGroup.IsMouseOver || VolumeSlider.IsMouseCaptureWithin || MuteButton.IsKeyboardFocused && _keyboardNavigation;
    private void VolumeGroup_MouseEnter(object sender, MouseEventArgs e) { _volumeHide.Stop(); SetVolumeReveal(true); }
    private void VolumeGroup_MouseLeave(object sender, MouseEventArgs e) => HideVolumeSoon();
    private void VolumeGroup_FocusChanged(object sender, KeyboardFocusChangedEventArgs e) { if (MuteButton.IsKeyboardFocused && _keyboardNavigation) { _volumeHide.Stop(); SetVolumeReveal(true); } else HideVolumeSoon(); }
    private void VolumeSlider_LostMouseCapture(object sender, MouseEventArgs e) => HideVolumeSoon();
    // The wheel over the speaker or its slider changes the volume, as the arrow keys do.
    private void VolumeGroup_MouseWheel(object sender, MouseWheelEventArgs e) { ChangeVolume(e.Delta > 0 ? 5 : -5); e.Handled = true; }
    /// <summary>The level beside the slider, brighter above 100 % where the sound is amplified.</summary>
    private void ShowVolumeLevel()
    {
        if (VolumeText is null) return;
        var boosted = VolumeSlider.Value > 100.5;
        VolumeText.Text = VolumeBoost.Text(VolumeSlider.Value);
        VolumeText.Foreground = boosted ? Brushes.White : VolumeQuiet;
        VolumeText.FontWeight = boosted ? FontWeights.SemiBold : FontWeights.Normal;
    }
    private static readonly Brush VolumeQuiet = Palette.Get("TextTertiary");
    private void HideVolumeSoon() { _volumeHide.Stop(); _volumeHide.Start(); }
    private void SetVolumeReveal(bool shown)
    {
        if (shown == _volumeShown) return;
        _volumeShown = shown;
        VolumeReveal.BeginAnimation(WidthProperty, new DoubleAnimation(shown ? VolumeRevealWidth : 0, TimeSpan.FromMilliseconds(Motion.Reduced ? 0 : shown ? 190 : 150)) { EasingFunction = Motion.EaseOut }, HandoffBehavior.SnapshotAndReplace);
    }

    private void Tracks_Click(object sender, RoutedEventArgs e) => TogglePlayerMenu(PlayerTracksButton);
    private void More_Click(object sender, RoutedEventArgs e) => TogglePlayerMenu(PlayerMoreButton);
    /// <summary>Opens the audio and subtitles menu, the episodes, or the ⋮ menu, above its button; the same button closes it.</summary>
    private void TogglePlayerMenu(Button anchor)
    {
        if (_mpv is null) return;
        if (PlayerOptionsPopup.IsOpen) { var same = ReferenceEquals(_menuAnchor, anchor); PlayerOptionsPopup.IsOpen = false; if (same) return; }
        _menuAnchor = anchor; _menuByKeyboard = Accessible.ByKeys;
        anchor.Tag = "open";
        var tracks = ReferenceEquals(anchor, PlayerTracksButton); var episodes = ReferenceEquals(anchor, PlayerEpisodesButton); var chapters = ReferenceEquals(anchor, ChapterButton);
        TracksMenu.Visibility = tracks ? Visibility.Visible : Visibility.Collapsed;
        EpisodesMenu.Visibility = episodes ? Visibility.Visible : Visibility.Collapsed;
        ChaptersMenu.Visibility = chapters ? Visibility.Visible : Visibility.Collapsed;
        SubtitleSearchMenu.Visibility = Visibility.Collapsed; SubtitleLookMenu.Visibility = Visibility.Collapsed;
        MoreMenu.Visibility = tracks || episodes || chapters ? Visibility.Collapsed : Visibility.Visible;
        _menuBuilding = true;
        try { if (tracks) BuildTrackMenu(); else if (episodes) BuildEpisodesMenu(); else if (chapters) BuildChaptersMenu(); else { BuildMoreMenu(); ShowDiscordInMenus(); } } finally { _menuBuilding = false; }
        ShowPlayerControls(); PlayerOptionsPopup.IsOpen = true;
        if (episodes) ShowCurrentEpisodeRow();
        if (chapters) Dispatcher.BeginInvoke(() => CurrentChapterRow()?.BringIntoView(), DispatcherPriority.Loaded);
        // The current choice takes focus: arrows and Enter work at once, and a mouse opening shows no focus ring.
        Dispatcher.BeginInvoke(() => { if (PlayerOptionsPopup.IsOpen) CurrentMenuChoice()?.Focus(); }, DispatcherPriority.Input);
    }
    private bool _menuBuilding;
    /// <summary>The open menu came from a key (its own, or Enter on its button), not a click.</summary>
    private bool _menuByKeyboard;
    private Control? CurrentMenuChoice() => SubtitleLookMenu.Visibility == Visibility.Visible ? SubtitleSizeDown
        : TracksMenu.Visibility == Visibility.Visible
        ? AudioTrackList.Children.OfType<RadioButton>().FirstOrDefault(IsChosen) ?? SubtitleTrackList.Children.OfType<RadioButton>().FirstOrDefault(IsChosen)
        : EpisodesMenu.Visibility == Visibility.Visible ? CurrentEpisodeRow()
        : ChaptersMenu.Visibility == Visibility.Visible ? CurrentChapterRow()
        : QualityList.Children.OfType<RadioButton>().FirstOrDefault(IsChosen) ?? SleepList.Children.OfType<RadioButton>().FirstOrDefault(IsChosen);
    private static bool IsChosen(RadioButton choice) => choice.IsChecked == true;
    private void BuildTrackMenu()
    {
        if (_mpv is null) return;
        AudioTrackList.Children.Clear(); SubtitleTrackList.Children.Clear(); _subtitleBins.Clear(); _subtitleAsk = null; BuildAudioDeviceChoices(); ShowNightSound(); ShowSubtitleLook(); _ = ShowSubtitleSyncAsync();
        SubtitleDelayReset.Content = DelayLabel(_mpv.Number("sub-delay"));
        if (_converted is { } converted) { BuildConvertedTrackMenu(converted); _ = ShowSubtitleSearchAsync(); _ = ShowSubtitleBinsAsync(); return; }
        var tracks = _mpv.Tracks(); var audio = _mpv.Get("aid") ?? ""; var subtitle = _mpv.Get("sid") ?? "no";
        foreach (var track in tracks.Where(t => t.Type == "audio"))
            AudioTrackList.Children.Add(MenuChoice("audio", track.Label, track.Details, track.Id == audio, () => ChooseTrack("aid", track.Id)));
        if (AudioTrackList.Children.Count == 0) AudioTrackList.Children.Add(new TextBlock { Text = L("Aucune piste audio", "No audio track"), Foreground = Palette.Get("Faint"), FontSize = 13, Margin = new Thickness(10, 8, 10, 8) });
        SubtitleTrackList.Children.Add(MenuChoice("subtitles", L("Désactivés", "Off"), "", subtitle is "no" or "" or "false", () => ChooseTrack("sid", "no")));
        foreach (var track in tracks.Where(t => t.Type == "sub"))
            SubtitleTrackList.Children.Add(SubtitleChoice(track, track.Details, track.Id == subtitle, _besideSubtitles.Of(track.Id), () => ChooseTrack("sid", track.Id)));
        _ = ShowSubtitleSearchAsync(); _ = ShowSubtitleBinsAsync();
    }
    /// <summary>The menu stays open, so that the other kind of track can be picked too. The next episodes start with the same.</summary>
    private void ChooseTrack(string property, string id) { _mpv?.Set(property, id); ShowPlayerControls(); RememberTracks(); }
    /// <summary>Keeps the audio and subtitles playing for the next episodes of this series (<see cref="SeriesTracks"/>).</summary>
    private void RememberTracks()
    {
        if (_mpv is null || _store is not { } store || _session.Item?.SeriesId is not { Length: > 0 } series) return;
        if (CurrentTracks() is not { } tracks) return;
        _ = Task.Run(() => TryCache(() => store.RememberTracks(series, tracks)));
        ChoicesChanged();
    }
    /// <summary>
    /// An episode starts with the audio and subtitles last chosen in its series (<see cref="_startTracks"/>, read when it
    /// was asked for), where it has them; otherwise with the subtitles of the settings' languages, Jellyfin's external ones
    /// included (<see cref="StartSubtitles"/>).
    /// </summary>
    private void ChooseSeriesTracks()
    {
        if (_mpv is null) return;
        if ((_startTracks is { } tracks ? ChooseTracks(tracks) : null) is null) _mpv.ChooseStartSubtitles(_settings.SubtitleLanguage, _forcedFiles);
    }
    /// <summary>The series' audio alone, as soon as the file is open: its subtitles wait for Jellyfin's files.</summary>
    private void ChooseSeriesAudio(TrackMemory tracks)
    {
        if (_mpv is not null && SeriesTracks.Choose(_mpv.Get("track-list"), tracks).Audio is { } audio && audio != _mpv.Get("aid")) _mpv.Set("aid", audio);
    }
    /// <returns>The subtitles set; null where none of this file's matches the memory.</returns>
    private string? ChooseTracks(TrackMemory tracks)
    {
        if (_mpv is null) return null;
        var (audio, subtitle) = SeriesTracks.Choose(_mpv.Get("track-list"), tracks);
        // Only a change: mpv opened the file in the series' audio already (alang), and a track set again restarts its decoder.
        if (audio is not null && audio != _mpv.Get("aid")) _mpv.Set("aid", audio);
        if (subtitle is not null && subtitle != _mpv.Get("sid")) _mpv.Set("sid", subtitle);
        return subtitle;
    }
    /// <summary>The external subtitles given to mpv that Jellyfin marks as forced (mpv cannot tell from their address).</summary>
    private readonly List<string> _forcedFiles = [];
    private void BuildMoreMenu()
    {
        if (_mpv is null) return;
        BuildQualityChoices(); BuildSleepChoices(); ShowGroupSection();
        // Short names ("H.264", "AAC"): mpv's long codec descriptions wrap over several lines.
        var width = _mpv.Number("width"); var height = _mpv.Number("height");
        var video = string.Join(" · ", new[] { PlayerText.Codec(_mpv.Get("video-format")), width > 0 && height > 0 ? $"{width:0} × {height:0}" : null, _mpv.Get("video-params/pixelformat") is { Length: > 0 } format && format.Contains("10") ? L("10 bits", "10-bit") : null }.Where(x => x is not null));
        var decoding = _mpv.Get("hwdec-current") is { Length: > 0 } hwdec and not "no" ? L($"matériel ({hwdec})", $"hardware ({hwdec})") : L("logiciel", "software");
        var shown = video.Length > 0 ? video : "—"; var audio = PlayerText.Codec(_mpv.Get("audio-codec-name")) ?? "—"; var dropped = _mpv.Get("frame-drop-count") ?? "0";
        var output = AudioOutputInfo();
        var colours = ColoursInfo();
        ShowPlaybackInfo([(L("Vidéo", "Video"), shown), (L("Décodage", "Decoding"), decoding), (L("Couleurs", "Colors"), colours), (L("Image", "Picture"), PictureInfo),
            ("Audio", audio), (L("Sortie", "Output"), output), (L("Images perdues", "Dropped frames"), dropped)]);
    }
    /// <summary>What ⋮ → Informations says, a line per name (« Video  H.264 · 1920 × 1080 »): the player checks read it.</summary>
    private string PlaybackInfoText { get; set; } = "";
    /// <summary>⋮ → Informations in two columns: the names in the faint ink, what each says beside it.</summary>
    private void ShowPlaybackInfo(IReadOnlyList<(string Name, string Value)> lines)
    {
        PlaybackInfoText = string.Join("\n", lines.Select(x => $"{x.Name}  {x.Value}"));
        PlaybackInfo.Children.Clear(); PlaybackInfo.RowDefinitions.Clear();
        foreach (var (name, value) in lines)
        {
            var row = PlaybackInfo.RowDefinitions.Count; PlaybackInfo.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var top = row == 0 ? 0 : 5;
            var label = new TextBlock { Text = name, FontSize = 12.5, Foreground = Palette.Get("Faint"), Margin = new Thickness(0, top, 18, 0) };
            var said = new TextBlock { Text = value, FontSize = 12.5, Foreground = Palette.Get("TextBody"), Margin = new Thickness(0, top, 0, 0), TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(label, row); Grid.SetRow(said, row); Grid.SetColumn(said, 1);
            PlaybackInfo.Children.Add(label); PlaybackInfo.Children.Add(said);
        }
    }
    /// <summary>
    /// « Couleurs » of ⋮ → Informations: SDR, HDR10, HLG or Dolby Vision, and whether it reaches the screen in HDR (Windows'
    /// HDR on) or tone-mapped to SDR (<see cref="PictureColours"/>).
    /// </summary>
    private string ColoursInfo()
    {
        if (_mpv is not { } mpv) return "—";
        return PictureColours.Line(PictureColours.Source(mpv.Get), PictureColours.HdrOut(mpv.Get));
    }
    /// <summary>
    /// « Minuterie »: off, 15 to 120 minutes, or the end of an episode (<see cref="SleepTimer"/>). The minutes alone on the
    /// chips, « min » beside the heading as Quality's « Mb/s »: « 1 hr 30 min » and « End » did not fit in the row (seen on
    /// the Dell, 2026-12-03).
    /// </summary>
    private void BuildSleepChoices()
    {
        SleepList.Children.Clear();
        var choices = new List<(int? Minutes, string Label, string Name)> { (null, L("Non", "Off"), L("Pas de minuterie", "No sleep timer")) };
        choices.AddRange(SleepTimer.Choices.Select(m => ((int?)m, SleepTimer.Chip(m), L("Pause dans ", "Pause in ") + SleepTimer.Duration(m))));
        if (_session.Item?.Type == "Episode") choices.Add((0, L("Fin", "End"), L("Arrêter à la fin de l’épisode", "Stop at the end of the episode")));
        foreach (var (minutes, label, name) in choices)
        {
            var chip = new ChoiceButton { Style = (Style)FindResource("PlayerSpeedChoice"), GroupName = "sleep", Content = label, ToolTip = name, IsChecked = _sleep.Chosen == minutes };
            System.Windows.Automation.AutomationProperties.SetName(chip, name);
            chip.Checked += (_, _) => { if (!_menuBuilding) ChooseSleep(minutes); };
            SleepList.Children.Add(chip);
        }
        ShowSleepStatus();
    }
    private void ChooseSleep(int? minutes)
    {
        _sleep.Choose(minutes, DateTimeOffset.Now); ShowSleepStatus(); ShowPlayerControls();
        // A countdown to the next episode already running stops, as « Annuler » does.
        if (_sleep.AtEnd && _skips.Counting) StayOnEpisode();
    }
    private void ShowSleepStatus()
    {
        var status = _sleep.Status(DateTimeOffset.Now);
        SleepStatus.Text = status ?? ""; SleepStatus.Visibility = status is null ? Visibility.Collapsed : Visibility.Visible;
    }
    /// <summary>The minutes are over: the film pauses where it is, and says why.</summary>
    private void CheckSleepTimer()
    {
        if (!_sleep.Due(DateTimeOffset.Now)) return;
        if (_mpv is not null && !_mpv.Flag("pause")) { _mpv.Set("pause", "yes"); SetNotice(L("Minuterie : lecture en pause.", "Sleep timer: playback paused.")); }
        if (PlayerOptionsPopup.IsOpen && MoreMenu.Visibility == Visibility.Visible) BuildSleepChoices();
    }
    /// <summary>A track row: a radio button of its group, checked for the current track, with details (codec, channels…) beneath.</summary>
    private RadioButton MenuChoice(string group, string text, string details, bool chosen, Action choose)
    {
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        label.Children.Add(new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis });
        if (details.Length > 0) label.Children.Add(new TextBlock { Text = details, FontSize = 12, FontWeight = FontWeights.Normal, Foreground = Palette.Get("Faint"), Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        var full = details.Length > 0 ? text + " · " + details : text;
        var choice = new ChoiceButton { Style = (Style)FindResource("PlayerMenuChoice"), GroupName = group, Content = label, IsChecked = chosen, ToolTip = full.Length > 34 ? full : null };
        System.Windows.Automation.AutomationProperties.SetName(choice, full);
        choice.Checked += (_, _) => { if (!_menuBuilding) choose(); };
        return choice;
    }
    private static string DelayLabel(double seconds) => PlayerText.Delay(seconds);
    private void PlayerOptions_Opened(object? sender, EventArgs e) { _menuOnRelease = null; ShowPlayerControls(); if (_playing) UpdateSkip(); }
    private void PlayerOptions_Closed(object? sender, EventArgs e)
    {
        _lastPlayerInteraction = DateTimeOffset.UtcNow;
        foreach (var button in new[] { PlayerTracksButton, PlayerMoreButton, PlayerEpisodesButton, ChapterButton }) button.ClearValue(TagProperty);
        if (_playing) UpdateSkip();
    }
    /// <summary>
    /// A press outside the open menu closes it (WPF's popup, just before this handler) and goes no further, as a menu's
    /// does: WPF would give it to what lies under the pointer once the menu let go of the mouse, where it would pause or
    /// play the film, or open again the menu its own button had just closed. On another menu's button, that menu opens
    /// once the button is let go (MenuButton_MouseUp): opened while the button is still down, it would close at once.
    /// </summary>
    private void PlayerOptions_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (PlayerOptionsPopup.IsOpen) return;
        e.Handled = true; _pressClosedMenu = true; _lastPlayerInteraction = DateTimeOffset.UtcNow;
        _menuOnRelease = new[] { PlayerTracksButton, PlayerMoreButton, PlayerEpisodesButton, ChapterButton }.FirstOrDefault(x => !ReferenceEquals(x, _menuAnchor) && x.IsEnabled && PointerOn(x));
    }
    private void MenuButton_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_menuOnRelease is not { } button) return;
        _menuOnRelease = null;
        if (_playing && !PlayerOptionsPopup.IsOpen && button.IsEnabled && PointerOn(button)) TogglePlayerMenu(button);
    }
    /// <summary>The pointer is over this element now, measured (not WPF's idea of what the mouse is over).</summary>
    private static bool PointerOn(FrameworkElement element)
    {
        if (!element.IsVisible || PresentationSource.FromVisual(element) is null) return false;
        var point = Mouse.GetPosition(element);
        return point.X >= 0 && point.Y >= 0 && point.X < element.ActualWidth && point.Y < element.ActualHeight;
    }
    private void PlayerOptions_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        // A page of the audio and subtitles menu (« Size and color », the search) goes back to the menu first.
        if (SubtitleLookMenu.Visibility == Visibility.Visible) { SubtitleLookBack_Click(sender, e); return; }
        if (SubtitleSearchMenu.Visibility == Visibility.Visible) { SubtitleSearchBack_Click(sender, e); return; }
        if (CloseSubtitleAsk()) return;
        PlayerOptionsPopup.IsOpen = false;
        // Back on the button that opened the menu, so the keyboard carries on from there: opened by Tab and Enter, or by
        // its own key (E for the episodes), the ring then shows where it is. A menu opened by a click lets the bar go.
        if (_menuByKeyboard) { _keyboardNavigation = true; Accessible.SetFocusRingShown(this, true); }
        if (_keyboardNavigation) _menuAnchor?.Focus();
    }
    private void LoadSubtitle_Click(object sender, RoutedEventArgs e)
    {
        PlayerOptionsPopup.IsOpen = false;
        var dialog = new OpenFileDialog { Filter = L("Sous-titres|*.srt;*.ass;*.ssa;*.vtt;*.sub|Tous les fichiers|*.*", "Subtitles|*.srt;*.ass;*.ssa;*.vtt;*.sub|All files|*.*") };
        if (dialog.ShowDialog(this) == true)
        {
            if (!TryCommand("sub-add", dialog.FileName, "select")) SetNotice(L("Ce fichier de sous-titres n’a pas pu être chargé.", "This subtitle file couldn’t be loaded."));
            else _ = KeepLoadedSubtitleAsync(dialog.FileName);
        }
        ShowPlayerControls();
    }
    private void SubtitleDelay_Click(object sender, RoutedEventArgs e)
    {
        var delta = double.Parse(((Button)sender).Tag.ToString()!, CultureInfo.InvariantCulture);
        var value = delta == 0 ? 0 : Math.Round((_mpv?.Number("sub-delay") ?? 0) + delta, 1);
        // Back to 0: the speed « Sync automatically » may have set goes back to the file's own too.
        if (delta == 0) _mpv?.Set("sub-speed", "1");
        _mpv?.Set("sub-delay", value.ToString(CultureInfo.InvariantCulture)); SubtitleDelayReset.Content = DelayLabel(value);
        ShowPlayerControls();
    }
    /// <summary>« Taille » under the subtitles of the tracks menu: a step smaller or larger, the value itself back to the default; on the film at once, kept in Réglages.</summary>
    private void SubtitleSizeStep_Click(object sender, RoutedEventArgs e)
    {
        var steps = int.Parse(((Button)sender).Tag.ToString()!, CultureInfo.InvariantCulture);
        _settings.SubtitleSize = SubtitleStyle.Resized(_settings.SubtitleSize, steps);
        SubtitleLookChanged();
    }
    /// <summary>« Couleur » under the subtitles of the tracks menu: white or yellow, on the film at once, kept in Réglages.</summary>
    private void SubtitleColour_Click(object sender, RoutedEventArgs e)
    {
        _settings.SubtitleColor = ((Button)sender).Tag as string == SubtitleStyle.Yellow ? SubtitleStyle.Yellow : SubtitleStyle.White;
        SubtitleLookChanged();
    }
    private void SubtitleLookChanged()
    {
        RestyleSubtitles(); ShowSubtitleLook(); ShowPlayerControls();
        if (!TrySaveSettings()) SetNotice(SettingsNotSaved);
    }
    /// <summary>« Size and color », right of the Subtitles heading: their page in the menu, with a line drawn as mpv will. Focus starts on « − »: Enter on the size itself would reset it, and its tooltip hid Yellow (Dell, 10/12).</summary>
    private void SubtitleLook_Click(object sender, RoutedEventArgs e)
    {
        TracksMenu.Visibility = Visibility.Collapsed; SubtitleLookMenu.Visibility = Visibility.Visible;
        SubtitleLookImage.Source = DetailBackdrop.Source ?? HeroImage.Source;
        ShowSubtitleLook(); ShowPlayerControls();
        Dispatcher.BeginInvoke(() => { if (PlayerOptionsPopup.IsOpen) SubtitleSizeDown.Focus(); }, DispatcherPriority.Input);
    }
    private void SubtitleLookBack_Click(object sender, RoutedEventArgs e)
    {
        SubtitleLookMenu.Visibility = Visibility.Collapsed; TracksMenu.Visibility = Visibility.Visible;
        ShowPlayerControls();
        // Back on the link that opened the page, where the keyboard was.
        Dispatcher.BeginInvoke(() => { if (PlayerOptionsPopup.IsOpen) SubtitleLookButton.Focus(); }, DispatcherPriority.Input);
    }
    /// <summary>The size and the colour chosen, as « Size and color » shows them: the colour chosen raised in full ink, the other one faint; the sample line in both.</summary>
    private void ShowSubtitleLook()
    {
        SubtitleSizeValue.Content = _settings.SubtitleSize.ToString(Lang.Culture);
        var limits = SubtitleStyle.Limits(_mpv?.PictureSubtitles == true, _converted?.Stream.Burned is not null);
        SubtitleLookLimits.Text = limits ?? ""; SubtitleLookLimits.Visibility = limits is null ? Visibility.Collapsed : Visibility.Visible;
        var yellow = _settings.SubtitleColor == SubtitleStyle.Yellow;
        foreach (var (choice, chosen) in new[] { (SubtitleWhiteChoice, !yellow), (SubtitleYellowChoice, yellow) })
        {
            choice.Foreground = (Brush)FindResource(chosen ? "Text" : "Faint"); choice.FontWeight = chosen ? FontWeights.Bold : FontWeights.Normal;
            choice.Background = chosen ? (Brush)FindResource("Raised2") : Brushes.Transparent;
            System.Windows.Automation.AutomationProperties.SetName(choice, (string)choice.Content + (chosen ? L(", choisi", ", selected") : ""));
        }
        // The sample as mpv draws a plain text subtitle (PreviewSubtitles of Réglages), at the page's scale.
        var size = _settings.SubtitleSize * .4; var box = _settings.SubtitleBackground;
        SubtitleLookSample.FontSize = size; SubtitleLookSample.Foreground = Brush(SubtitleStyle.Color(_settings.SubtitleColor));
        SubtitleLookSample.FontWeight = _settings.SubtitleBold ? FontWeights.Bold : FontWeights.SemiBold;
        _subtitleLookOutline ??= SubtitleLookSample.Effect; SubtitleLookSample.Effect = box ? null : _subtitleLookOutline;
        SubtitleLookBox.Background = box ? Brush(SubtitleStyle.Box) : Brushes.Transparent;
        // mpv's box around the words, at the sample's size.
        double side = size * .3, top = size * .08, bottom = size * .12;
        SubtitleLookBox.Padding = box ? new Thickness(side, top, side, bottom) : new Thickness(0);
    }
    private System.Windows.Media.Effects.Effect? _subtitleLookOutline;
    /// <summary>
    /// The subtitles' size and style given again to the playing mpv (Réglages or ⋮ changed them): seen at once, never only
    /// at the next film; the small window's scale and the lift over the bar set again over them.
    /// </summary>
    private void RestyleSubtitles()
    {
        if (_mpv is not { } mpv) return;
        mpv.StyleSubtitles(_settings); SizePipSubtitles(); LiftPipSubtitles(again: true); LiftSubtitlesOverBar(again: true);
    }
}
