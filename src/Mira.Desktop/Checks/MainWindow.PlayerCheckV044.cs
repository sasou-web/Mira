using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mira.Core;
using Mira.Desktop.Playback;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// Player fixture additions for 0.4.4: icons, shortcuts, timeline, passages, idle pause and the mini-player.
public partial class MainWindow
{
    private async Task RunPlayerV044ChecksAsync(string output, List<string> checks, Action<bool, string> require)
    {
        var mpv = _mpv!;
        // Windows only plays its open, close and minimize animations for windows with a caption style;
        // the custom chrome must still cover that caption completely.
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        GetWindowRect(hwnd, out var outer); GetClientRect(hwnd, out var inner);
        require((GetWindowLong(hwnd, -16) & 0x00C00000) == 0x00C00000 && inner.Right - inner.Left == outer.Right - outer.Left && inner.Bottom - inner.Top == outer.Bottom - outer.Top,
            "window keeps the caption style for Windows animations, with no native title bar visible");
        foreach (var button in new Button[] { PlayerBackButton, PauseButton, MuteButton, PlayerMoreButton, PlayerTracksButton, MiniPlayerButton, FullscreenButton })
        {
            var icon = FindVisual<Icon>(button);
            if (icon is null || LayoutInformation.GetLayoutClip(icon) is not null) throw new InvalidOperationException($"{button.Name} icon is cropped");
            var centre = icon.TranslatePoint(new Point(icon.ActualWidth / 2, icon.ActualHeight / 2), button);
            if (Math.Abs(centre.X - button.ActualWidth / 2) > .75 || Math.Abs(centre.Y - button.ActualHeight / 2) > .75) throw new InvalidOperationException($"{button.Name} icon is off-centre: {centre}");
        }
        checks.Add("PASS player icons are laid out uncropped and centred in their buttons");
        // Watching together, the ring of the one the group waits for is wider than the initial it circles: whole, never cut by its slot.
        var waiting = ChipView(new GroupChips.Chip(GroupChips.Kind.Person, "Sam", "S", Ring: true), false);
        waiting.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); waiting.Arrange(new Rect(waiting.DesiredSize));
        if (Descendants<FrameworkElement>(waiting).FirstOrDefault(x => LayoutInformation.GetLayoutClip(x) is not null) is { } cut)
            throw new InvalidOperationException($"the waiting ring of a group chip is cut ({cut.GetType().Name} {cut.ActualWidth}×{cut.ActualHeight})");
        checks.Add("PASS the waiting ring of a group chip is whole");
        // An older Mira in the group: its version in amber beside the name, « Your Mira is older » with its arrow when it is this one.
        var older = Descendants<TextBlock>(ChipView(new GroupChips.Chip(GroupChips.Kind.Person, "Sam", "S", false, "Mira 0.9.30", Older: true), false)).ToList();
        var behind = Descendants<Icon>(ChipView(new GroupChips.Chip(GroupChips.Kind.Behind, "Your Mira is older", null, false), false)).ToList();
        if (older.FirstOrDefault(x => x.Text == "Mira 0.9.30")?.Foreground != Palette.Get("Warning") || behind is not [{ Kind: "download" }])
            throw new InvalidOperationException($"an older Mira is not said by the group's chips ({string.Join(" ", older.Select(x => x.Text))}; {string.Join(" ", behind.Select(x => x.Kind))})");
        checks.Add("PASS an older Mira is said by the group's chips");
        // « Sam joined the group », top center, never under the chips, top right, as wide as they get (Dell, 2026-12-24): under their row in the smallest window, on it in a wide player.
        var room = PlayerSurface.Width;
        List<string> people = ["mira", "Sam", "Maximilienne-Alexandrine", "Bartholomew Featherstonehaugh", "Léa", "Noa"];
        foreach (var chip in GroupChips.For(new("g", "Groupe de mira", people, "Playing"), "mira", false, controls: true, versions: [new("mira", true, "0.9.30", true), new("Sam", false, "99.0.0", false)])) GroupChipsPanel.Children.Add(ChipView(chip, GroupChipsPanel.Children.Count > 0));
        GroupPillText.Text = "Sam a rejoint le groupe"; GroupPill.Visibility = GroupChipsPanel.Visibility = Visibility.Visible;
        var rows = new List<string>();
        foreach (var (wide, below) in new[] { (960d, true), (1900d, false) })
        {
            PlayerSurface.Width = wide; PlayerSurface.UpdateLayout();
            Rect Place(FrameworkElement part) => new(part.TranslatePoint(new Point(), PlayerSurface), new Size(part.ActualWidth, part.ActualHeight));
            var (pill, names) = (Place(GroupPill), Place(GroupChipsPanel));
            if (pill.IntersectsWith(names) || names.Left < 0 || pill.Top > names.Bottom != below) throw new InvalidOperationException($"the group's message and its chips in a player {wide:0} wide: message {pill}, chips {names}");
            rows.Add($"{wide:0}: message at {pill.Top:0}, chips {names.Width:0} wide");
        }
        PlayerSurface.Width = room; GroupPill.Visibility = GroupChipsPanel.Visibility = Visibility.Collapsed; GroupChipsPanel.Children.Clear(); PlaceGroupPill(); PlayerSurface.UpdateLayout();
        checks.Add($"PASS the group's message is never hidden by its chips ({string.Join("; ", rows)})");
        if (_args.Contains("--perf-probe"))
        {
            mpv.Set("pause", "yes"); ShowPlayerControls(); _lastPlayerInteraction = DateTimeOffset.UtcNow.AddSeconds(30); await Task.Delay(400);
            var probe = new Border { Width = 40, Height = 40, Background = Brushes.Gray, Opacity = .5 };
            ((Panel)Root).Children.Add(probe);
            var mainTarget = ((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(this)).CompositionTarget;
            var overlayTarget = ((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(PlayerSurface)).CompositionTarget;
            checks.Add($"INFO render tier {RenderCapability.Tier >> 16}; main {mainTarget.RenderMode}; overlay {overlayTarget.RenderMode}; overlay layered {((GetWindowLong(PlayerOverlayLayer.Handle, -20) & 0x80000) != 0)}");
            checks.Add($"INFO main window animation {await MeasureFpsAsync(probe)}");
            ((Panel)Root).Children.Remove(probe);
            checks.Add($"INFO controls' window animation {PlayerSurface.ActualWidth:0}x{PlayerSurface.ActualHeight:0} DIP: {await MeasureFpsAsync((UIElement)PlayerBackButton.Template.FindName("Hover", PlayerBackButton))}");
            checks.Add($"INFO buttons' row animation {PlayerTransport.ActualWidth:0}x{PlayerTransport.ActualHeight:0} DIP: {await MeasureFpsAsync((UIElement)PauseButton.Template.FindName("Hover", PauseButton))}");
            // Mouse moves arrive at 125–1000 Hz; each one calls ShowPlayerControls.
            var moves = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(4) };
            var moved = 0; moves.Tick += (_, _) => { ++moved; ShowPlayerControls(); }; moves.Start();
            var withMoves = await MeasureFpsAsync((UIElement)PauseButton.Template.FindName("Hover", PauseButton));
            moves.Stop(); _lastPlayerInteraction = DateTimeOffset.UtcNow.AddSeconds(30);
            checks.Add($"INFO buttons' row animation while the pointer moves ({moved} moves): {withMoves}");
            var sw = System.Diagnostics.Stopwatch.StartNew(); for (var i = 0; i < 200; i++) mpv.Number("time-pos"); var poll = sw.Elapsed.TotalMilliseconds / 200;
            mpv.Set("pause", "no"); await Task.Delay(300);
            var worst = 0d; sw.Restart(); for (var i = 0; i < 200; i++) { var one = System.Diagnostics.Stopwatch.StartNew(); mpv.Number("time-pos"); worst = Math.Max(worst, one.Elapsed.TotalMilliseconds); await Task.Yield(); }
            mpv.Set("pause", "yes");
            checks.Add($"INFO mpv synchronous property read: paused {poll:0.000} ms, playing worst {worst:0.00} ms");
        }

        // With frames timed to the screen, mpv starts moving a little after a resume, and the bar waits for it:
        // sample once mpv has moved (3 s at most on a loaded runner).
        var resumedAt = mpv.Number("time-pos"); mpv.Set("pause", "no"); await Task.Delay(350);
        for (var waited = 0; waited < 3000 && mpv.Number("time-pos") - resumedAt < .1; waited += 50) await Task.Delay(50);
        await Task.Delay(150);
        // A poll landing behind the bar holds it still until mpv catches up (no going back): sample after that.
        for (var waited = 0; waited < 1000 && SeekBar.WaitingForPlayer; waited += 15) await Task.Delay(15);
        var first = SeekBar.DisplayedPosition; await Task.Delay(45); var second = SeekBar.DisplayedPosition;
        require(second > first && Math.Abs(second - mpv.Number("time-pos")) < .4, $"timeline advances between mpv polls ({first:0.000} -> {second:0.000} s)");

        ShowPlayerControls(); await Task.Delay(60);
        var before = mpv.Number("time-pos"); var wasPaused = mpv.Flag("pause");
        var space = Press(PlayerTracksButton, Key.Space); await Task.Delay(150); mpv.Poll();
        require(space && mpv.Flag("pause") != wasPaused && Math.Abs(mpv.Number("time-pos") - before) < 2 && !PlayerOptionsPopup.IsOpen, "Space toggles pause even when the event targets the subtitles button");
        {
            var shown = PlayStateLayer.Handle != IntPtr.Zero && GetWindowRect(PlayStateLayer.Handle, out var flash) ? flash : default;
            GetWindowRect(PlayerOverlayLayer.Handle, out var controls);
            var small = shown.Right - shown.Left > 0 && shown.Right - shown.Left < (controls.Right - controls.Left) / 4;
            var centred = Math.Abs((shown.Left + shown.Right) / 2.0 - (controls.Left + controls.Right) / 2.0) <= 2 && Math.Abs((shown.Top + shown.Bottom) / 2.0 - (controls.Top + controls.Bottom) / 2.0) <= 2;
            require(PlayStateFlash.IsVisible && PlayStateIcon.Kind == (mpv.Flag("pause") ? "pause" : "play") && small && centred && (GetWindowLong(PlayStateLayer.Handle, -20) & 0x20) != 0,
                $"pause or play pressed: its icon flashes in the middle, in a click-through window of its own size ({shown.Right - shown.Left} px wide)");
            await Task.Delay(900);
            require(!PlayStateFlash.IsVisible && !PlayStateLayer.IsOpen, "the pause and play flash fades out and closes its window");
        }
        mpv.Set("pause", "yes"); await Task.Delay(120); mpv.Poll();
        var start = mpv.Number("time-pos"); _session.Position = start;
        var right = Press(PauseButton, Key.Right); await Task.Delay(400); mpv.Poll();
        var expected = Math.Min(start + 10, _session.Duration - .5);
        require(right && Math.Abs(mpv.Number("time-pos") - expected) < .6, $"Right arrow seeks 10 s from any control ({start:0.0} -> {mpv.Number("time-pos"):0.0} s)");

        ShowPlayerControls(); _session.Paused = true; _lastPlayerInteraction = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(5); UpdatePlayerControls();
        require(!_controlsVisible && PlayerSurface.Cursor == Cursors.None, "paused controls and cursor leave after idling, for clean screenshots");
        ShowPlayerControls(); await Task.Delay(250);

        if (SeekBar.Chapters.Count > 0)
        {
            checks.Add("INFO chapters " + string.Join(", ", SeekBar.Chapters.Select(c => $"{c.Start:0.#} s {c.Title}")) + "; passages " + string.Join(", ", _skips.Segments.Select(s => $"{s.Kind} {s.Start:0.#}-{s.End:0.#} s")));
            require(_skips.Segments.Any(s => s.Kind == SkipKind.Intro) && _skips.Segments.Any(s => s.Kind == SkipKind.Outro), "named file chapters become opening and ending passages");
            var intro = _skips.Segments.First(s => s.Kind == SkipKind.Intro);
            TryCommand("seek", (intro.Start + 1).ToString(CultureInfo.InvariantCulture), "absolute+exact"); HoldPosition(intro.Start + 1);
            await Task.Delay(350); ShowPlayerControls(); UpdateSkip(); await Task.Delay(300);
            require(_skipShown && SkipButton.IsVisible && SkipText.Text.StartsWith("Passer", StringComparison.Ordinal), $"skip button offers « {SkipText.Text} » during the opening");
            CaptureElement(output, "player-controls", PlayerSurface);
            Skip_Click(this, new()); await Task.Delay(450); mpv.Poll();
            require(Math.Abs(mpv.Number("time-pos") - intro.End) < .6 && !_skipShown, $"skip jumps to the end of the opening ({mpv.Number("time-pos"):0.0} s)");
            // « Passer les intros et les récaps »: jumped over by itself once, then played, with its button, when gone back into.
            var autoSkip = _settings.AutoSkip; _settings.AutoSkip = true; _skips.Active = null;
            TryCommand("seek", (intro.Start + 1).ToString(CultureInfo.InvariantCulture), "absolute+exact"); HoldPosition(intro.Start + 1);
            await Task.Delay(350); UpdateSkip(); await Task.Delay(450); mpv.Poll();
            require(Math.Abs(mpv.Number("time-pos") - intro.End) < .6 && _skips.AutoSkipped.Contains(intro), $"the opening is jumped over by itself ({mpv.Number("time-pos"):0.0} s)");
            TryCommand("seek", (intro.Start + 1).ToString(CultureInfo.InvariantCulture), "absolute+exact"); HoldPosition(intro.Start + 1);
            await Task.Delay(350); ShowPlayerControls(); UpdateSkip(); await Task.Delay(300); mpv.Poll();
            require(mpv.Number("time-pos") < intro.End - 1 && _skipShown, $"going back into a skipped opening plays it ({mpv.Number("time-pos"):0.0} s)");
            _settings.AutoSkip = autoSkip; _skips.AutoSkipped.Clear(); _skips.Active = null;
            // Credits with a following episode: a countdown that the viewer can cancel.
            var outro = _skips.Segments.First(s => s.Kind == SkipKind.Outro);
            var autoNext = _settings.AutoNext; _settings.AutoNext = true; _skips.Next = DemoLibrary.Items()[1]; _skips.Active = null;
            TryCommand("seek", (outro.Start + .5).ToString(CultureInfo.InvariantCulture), "absolute+exact"); HoldPosition(outro.Start + .5);
            await Task.Delay(350); ShowPlayerControls(); UpdateSkip(); await Task.Delay(260);
            // Maquette A (2026-11-14): the next episode's card in place of the pills. Its title is runs (a TextBlock's Text
            // does not show them); the ring is empty at the countdown's start (the position is held) and drawn once it goes.
            var nextTitle = string.Concat(NextCardTitle.Inlines.OfType<System.Windows.Documents.Run>().Select(run => run.Text));
            DrawNextRing(_skips.CountdownDone(_session.Position + 2.5));
            require(NextCard.IsVisible && !SkipButton.IsVisible && !SkipCancel.IsVisible && NextCardCount.Text.StartsWith("Épisode suivant dans", StringComparison.Ordinal)
                && nextTitle.Contains(_skips.Next.Name, StringComparison.Ordinal) && NextCardRing.Data is not null,
                $"credits show the next episode's card (« {NextCardCount.Text} », « {nextTitle} », ring {NextCardRing.Data is not null}, pills {SkipButton.IsVisible}/{SkipCancel.IsVisible})");
            var cancel = NextCardCancel.TransformToAncestor(NextCard).Transform(new Point(NextCardCancel.ActualWidth, 0)).X;
            require(cancel <= NextCard.ActualWidth - NextCard.Padding.Right, $"the card holds both its buttons (« Annuler » ends at {cancel:0.#} of {NextCard.ActualWidth:0})");
            CaptureElement(output, "next-episode-card", PlayerSurface);
            SkipCancel_Click(this, new()); UpdateSkip(); await Task.Delay(260);
            require(_skips.Stay && SkipText.Text == "Épisode suivant" && _skips.CountdownEnd is null && SkipButton.IsVisible && !NextCard.IsHitTestVisible, "cancelling keeps the episode and stops the countdown: the pill alone");
            _settings.AutoNext = autoNext; _skips.Next = null; _skips.Active = null; _skips.Stay = false;
            TryCommand("seek", "2", "absolute+exact"); HoldPosition(2); await Task.Delay(300); UpdateSkip();
        }
        else { checks.Add("INFO test clip has no chapters: passages not exercised"); CaptureElement(output, "player-controls", PlayerSurface); }
    }
    private async Task RunMiniPlayerChecksAsync(string output, List<string> checks, Action<bool, string> require, MpvEngine? engine)
    {
        require(Near(PlayerShell.Margin, MiniPoint(true)) && Math.Abs(PlayerShell.Margin.Left + MiniWidth + MiniDock.Gap - Root.ActualWidth) < 1 && MiniFrame.IsVisible && PlayerShell.Clip is not null, "mini-player rests rounded and shadowed against the right edge, at the bottom");
        CaptureElement(output, "mini-player", PlayerSurface);
        await CheckMiniCornersAsync(output, checks, require);
        if (_args.Contains("--perf-probe")) { ShowPlayerControls(); _lastPlayerInteraction = DateTimeOffset.UtcNow.AddSeconds(30); await Task.Delay(300); }
        if (_args.Contains("--perf-probe")) checks.Add($"INFO mini buttons' row animation {PlayerTransport.ActualWidth:0}x{PlayerTransport.ActualHeight:0} DIP: {await MeasureFpsAsync((UIElement)PauseButton.Template.FindName("Hover", PauseButton))}");
        // By itself, with the pointer elsewhere: tucked away against the edge, a sliver of the video showing, still playing.
        var pointerOn = false; _miniPointerForCheck = () => pointerOn;
        // Past its usual time, still given up to 8 s: when the window's thread stalls (a busy runner), a delay that has run
        // out goes on before the dock's own timer, of a lower priority, has looked at the pointer once.
        static async Task<bool> Settles(Func<bool> there)
        {
            for (var timer = System.Diagnostics.Stopwatch.StartNew(); !there(); await Task.Delay(50)) if (timer.Elapsed.TotalSeconds > 8) return false;
            return true;
        }
        string Dock() => $"tucked {_miniTucked}, sliding {_miniSliding}, margin {PlayerShell.Margin.Left:0} of {Root.ActualWidth:0}, controls {PlayerOverlayLayer.IsOpen}, playing {_playing}, morphing {_morphing}";
        try
        {
            _dock.Arrive(_dockClock.Elapsed); StartDock();
            await Task.Delay(MiniDock.FirstRest + TimeSpan.FromMilliseconds(MiniSlide.LongestMs + 400));
            var video = _videoHost!; var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            require(await Settles(() => _miniTucked && !_miniSliding && !video.Moving && Near(PlayerShell.Margin, MiniPoint(false)) && !PlayerOverlayLayer.IsOpen) && ReferenceEquals(engine, _mpv),
                $"left alone, the mini-player tucks itself away against the right edge and keeps playing ({Dock()})");
            GetWindowRect(video.Handle, out var tucked); var edge = Root.PointToScreen(new Point(Root.ActualWidth, 0)).X;
            require(Math.Abs(edge - tucked.Left - MiniDock.Peek * scale) < 2 && tucked.Right > edge, $"its video's own window slid with it, {MiniDock.Peek} showing ({tucked.Left} to {tucked.Right}, window to {edge:0})");
            ShowPlayerControls();
            require(!PlayerOverlayLayer.IsOpen, "a tucked mini-player keeps its controls closed");
            // The pointer resting on the sliver: out; gone from it: back after a moment.
            pointerOn = true; await Task.Delay(MiniDock.Dwell + TimeSpan.FromMilliseconds(MiniSlide.LongestMs + 400));
            NativeRect shown = default;
            require(await Settles(() => !_miniTucked && !_miniSliding && Near(PlayerShell.Margin, MiniPoint(true)) && PlayerOverlayLayer.IsOpen && GetWindowRect(video.Handle, out shown) && shown.Right < edge),
                $"the pointer on the sliver brings the mini-player out, its controls with it ({Dock()}, video to {shown.Right}, window to {edge:0})");
            pointerOn = false; await Task.Delay(MiniDock.Linger + TimeSpan.FromMilliseconds(MiniSlide.LongestMs + 400));
            require(await Settles(() => _miniTucked && !_miniSliding && Near(PlayerShell.Margin, MiniPoint(false))), $"once the pointer has left, it goes back against the edge ({Dock()})");
            // Changing its mind on the way: out again from where it is.
            pointerOn = true; await Task.Delay(MiniDock.Dwell + TimeSpan.FromMilliseconds(120));
            pointerOn = false; await Task.Delay(MiniDock.Linger + TimeSpan.FromMilliseconds(MiniSlide.LongestMs + 500));
            require(await Settles(() => _miniTucked && !_miniSliding && !video.Moving && Near(PlayerShell.Margin, MiniPoint(false))) && ReferenceEquals(engine, _mpv), $"a slide turned back halfway lands where it should ({Dock()})");
            // Dragged up and let go: against the right edge again, at that height, out until the pointer leaves it.
            pointerOn = true; await Task.Delay(MiniDock.Dwell + TimeSpan.FromMilliseconds(MiniSlide.LongestMs + 300));
            PlaceMini(new Point(RailWidth + 60, MiniTop + 20)); _miniDragging = true; EndMiniDrag(); await Task.Delay(MiniSlide.LongestMs + 300);
            require(await Settles(() => !_miniTucked && !_miniSliding && Near(PlayerShell.Margin, MiniPoint(true))) && _miniShare < .1 && Math.Abs(PlayerShell.Margin.Top - MiniTop - 20) < 1 && ReferenceEquals(engine, _mpv), $"let go up the window, it rests against the right edge at that height ({PlayerShell.Margin.Left:0}, {PlayerShell.Margin.Top:0})");
            // Pressed on its way out, where layout has the page and not the player: the whole player all the same.
            pointerOn = false; var tuckedAgain = await Settles(() => _miniTucked && !_miniSliding);
            pointerOn = true; for (var timer = System.Diagnostics.Stopwatch.StartNew(); !_miniSliding && timer.Elapsed.TotalSeconds < 4; await Task.Delay(5)) { }
            var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = PreviewMouseDownEvent }; var onTheWay = _miniSliding; Root.RaiseEvent(press);
            require(tuckedAgain && onTheWay && press.Handled && await Settles(() => !_miniPlayer && !_morphing) && ReferenceEquals(engine, _mpv), $"a press on the mini-player on its way out brings the whole player back (sliding {onTheWay}, taken {press.Handled}, {Dock()})");
            SetMiniPlayerSmoothly(true);
            require(await Settles(() => _miniPlayer && !_morphing), $"then reduced again ({Dock()})");
        }
        finally { pointerOn = true; _miniPointerForCheck = null; _dockTimer?.Stop(); }
        _miniShare = 1; _miniTucked = false; KeepMiniInPlace(); await Task.Delay(150);
        checks.Add("INFO mini-player tucked away, brought out by the pointer and dragged with the native video kept alive");
    }
    [System.Runtime.InteropServices.DllImport("user32")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.DllImport("user32")] private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);
    private bool HasCaptionStyle() => (GetWindowLong(new System.Windows.Interop.WindowInteropHelper(this).Handle, -16) & 0x00C00000) == 0x00C00000;
    /// <summary>Distinct composition frames per second while a small element animates continuously.</summary>
    private static async Task<string> MeasureFpsAsync(UIElement animated)
    {
        var frames = new HashSet<TimeSpan>();
        EventHandler tick = (_, e) => frames.Add(((RenderingEventArgs)e).RenderingTime);
        CompositionTarget.Rendering += tick;
        animated.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(.1, .9, TimeSpan.FromMilliseconds(250)) { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
        await Task.Delay(300); frames.Clear();
        var process = System.Diagnostics.Process.GetCurrentProcess(); process.Refresh(); var cpu = process.TotalProcessorTime;
        await Task.Delay(1500);
        process.Refresh(); var used = (process.TotalProcessorTime - cpu).TotalMilliseconds / 1500 * 100;
        var fps = frames.Count / 1.5;
        CompositionTarget.Rendering -= tick; animated.BeginAnimation(UIElement.OpacityProperty, null);
        return $"{fps:0} fps, CPU {used:0} % d’un cœur";
    }
    private static bool Near(Thickness margin, Point point) => Math.Abs(margin.Left - point.X) < 1 && Math.Abs(margin.Top - point.Y) < 1;
    private static bool Press(UIElement target, Key key)
    {
        var source = PresentationSource.FromVisual(target) ?? throw new InvalidOperationException("The control is not displayed.");
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(args);
        return args.Handled;
    }
    private static T? FindVisual<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            if (FindVisual<T>(child) is { } nested) return nested;
        }
        return null;
    }
    /// <summary>Renders overlay controls for review, over a neutral grey or over a video frame letterboxed like mpv
    /// does (the native video is not part of WPF).</summary>
    private void CaptureElement(string directory, string name, FrameworkElement element, BitmapSource? background = null)
    {
        var dpi = VisualTreeHelper.GetDpi(element); var size = new Size(element.ActualWidth, element.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(background is null ? new SolidColorBrush(Color.FromRgb(62, 66, 74)) : Brushes.Black, null, new Rect(size));
            if (background is { PixelWidth: > 0, PixelHeight: > 0 })
            {
                var scale = Math.Min(size.Width / background.PixelWidth, size.Height / background.PixelHeight);
                var frame = new Size(background.PixelWidth * scale, background.PixelHeight * scale);
                dc.DrawImage(background, new Rect(new Point((size.Width - frame.Width) / 2, (size.Height - frame.Height) / 2), frame));
            }
            dc.DrawRectangle(new VisualBrush(element), null, new Rect(size));
            // The buttons' row lives in a window of its own, over its slot in the surface.
            if (ReferenceEquals(element, PlayerSurface) && PlayerTransport.IsVisible)
                dc.DrawRectangle(new VisualBrush(PlayerTransport), null, new Rect(InSurface(PlayerTransport, new Point()), PlayerTransport.RenderSize));
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width * dpi.DpiScaleX), (int)Math.Ceiling(size.Height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(directory, name + ".png")); encoder.Save(file);
    }
}
