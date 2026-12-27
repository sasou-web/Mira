using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using Mira.Core;
using Mira.Desktop.Playback;
using Drawing = System.Drawing;

namespace Mira.Desktop;

// Player fixture: the pause and play flash in the middle of the picture as a capture of the window shows it, and the
// presses made while a menu is open, through Windows' own input: they close it and go no further. Then every kind of menu
// and a tooltip opened at the edges of a window smaller than the screen: none leaves it (WindowRoom).
public partial class MainWindow
{
    private async Task RunPlayerMenuChecksAsync(string output, List<string> checks, Action<bool, string> require)
    {
        var mpv = _mpv!; var window = new WindowInteropHelper(this).Handle;
        async Task Keep() { var shown = _controlsVisible; ShowPlayerControls(); _lastPlayerInteraction = DateTimeOffset.UtcNow.AddSeconds(30); if (!shown) await Task.Delay(300); }
        PlayerOptionsPopup.IsOpen = false; HidePlayState();
        mpv.Set("pause", "yes"); await Task.Delay(250); mpv.Poll(); await Keep(); await Task.Delay(200);

        // The flash at its full size (from 70 to 360 ms after the press), over the still picture: the pause, then the play,
        // side by side in player-play-state.png for the log's previews. Judged once the presses below are done.
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        GetWindowRect(window, out var frame);
        var middle = PlayerShell.PointToScreen(new Point(PlayerShell.ActualWidth / 2, PlayerShell.ActualHeight / 2));
        var (cx, cy) = ((int)Math.Round(middle.X) - frame.Left, (int)Math.Round(middle.Y) - frame.Top);
        using var still = CaptureWindow(window);
        using var pause = await FlashCapture(window, true);
        using var play = await FlashCapture(window, false);
        ShowPlayState(true); await Task.Delay(TimeSpan.FromMilliseconds(PlayStateBadge.End + 250));
        using var after = CaptureWindow(window);
        var crop = new Drawing.Size((int)(300 * scale), (int)(200 * scale));
        using (var both = new Drawing.Bitmap(crop.Width * 2 + 8, crop.Height))
        {
            using (var graphics = Drawing.Graphics.FromImage(both))
            {
                graphics.Clear(Drawing.Color.Black);
                var source = new Drawing.Rectangle(cx - crop.Width / 2, cy - crop.Height / 2, crop.Width, crop.Height);
                graphics.DrawImage(pause, new Drawing.Rectangle(0, 0, crop.Width, crop.Height), source, Drawing.GraphicsUnit.Pixel);
                graphics.DrawImage(play, new Drawing.Rectangle(crop.Width + 8, 0, crop.Width, crop.Height), source, Drawing.GraphicsUnit.Pixel);
            }
            both.Save(Path.Combine(output, "player-play-state.png"), Drawing.Imaging.ImageFormat.Png);
        }

        // Real presses, as a mouse gives them, with the window on the screen: they move the pointer, so only on a CI runner.
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true") { await RealMenuPresses(window, checks, require, Keep); await ControllerMenus(checks, require, Keep); await MenusInWindow(window, output, checks, require, Keep); }
        else checks.Add("INFO the menus with real presses: not tried here (they move the pointer: only on a CI runner)");

        // The icon alone: white where it is, the picture around it barely touched by its shadows (the disc it had before
        // took 88 % of the light out of its square), nothing left once gone.
        var half = (int)Math.Round(PlayStateBadge.Glyph / 2 * scale);
        var icon = new Drawing.Rectangle(cx - half, cy - half, half * 2, half * 2);
        static bool Light(int p) => (p >> 16 & 255) >= 230 && (p >> 8 & 255) >= 230 && (p & 255) >= 230;
        static double Luma(int p) => .2126 * (p >> 16 & 255) + .7152 * (p >> 8 & 255) + .0722 * (p & 255);
        foreach (var (shot, name) in new[] { (pause, "pause"), (play, "play") })
        {
            var a = Argb(still, icon); var b = Argb(shot, icon);
            if (a.Length == 0 || a.Length != b.Length) { require(false, $"the {name} flash: its square is in the capture"); return; }
            var drawn = Changed(still, shot, icon);
            var white = (b.Count(Light) - a.Count(Light)) / (double)b.Length;
            // Around the icon, in its square: the light the shadows took from the picture.
            double before = 0, now = 0;
            for (var i = 0; i < b.Length; i++) if (!Light(b[i])) { before += Luma(a[i]); now += Luma(b[i]); }
            var shade = before <= 0 ? 0 : 1 - now / before;
            checks.Add($"INFO the {name} flash: {drawn:P0} of its square changed, {white:P0} of it white, {shade:P0} of the light around the icon taken by its shadows");
            require(drawn > .1 && white > .08 && shade < .35,
                $"the {name} flash is the white icon alone, its shadows barely darkening the picture around it ({drawn:P0} of its square drawn, {white:P0} white; {shade:P0} darker around it)");
        }
        var left = Changed(still, after, icon);
        require(left < .01, $"the flash leaves nothing over the picture once gone ({left:P1} of its square still changed)");
    }
    /// <summary>The window as a capture sees it, a quarter of a second after the flash was asked for.</summary>
    private async Task<Drawing.Bitmap> FlashCapture(IntPtr window, bool paused)
    {
        ShowPlayState(paused); await Task.Delay(250);
        var shot = CaptureWindow(window);
        HidePlayState(); await Task.Delay(150);
        return shot;
    }
    /// <summary>
    /// The audio and subtitles menu opened by a press on its button (Mira comes to the front), then: a press on the
    /// picture closes it and nothing else, never a pause; two quick ones, the first closing it, are a click, never a
    /// double click (full screen); a press on ⋮ opens ⋮'s menu, and ⋮ again closes it.
    /// </summary>
    private async Task RealMenuPresses(IntPtr window, List<string> checks, Action<bool, string> require, Func<Task> keep)
    {
        var mpv = _mpv!; var placed = (Left, Top);
        var work = FullscreenWindow.WorkArea(window);
        var dpi = VisualTreeHelper.GetDpi(this);
        GetWindowRect(window, out var outer);
        // Its bottom right corner on the screen's: the picture and the buttons' row in view, above the taskbar.
        Left = (work.Right - (outer.Right - outer.Left)) / dpi.DpiScaleX; Top = (work.Bottom - (outer.Bottom - outer.Top)) / dpi.DpiScaleY;
        UpdateLayout(); await Task.Delay(500); await keep();
        try
        {
            (int X, int Y) Spot(FrameworkElement element, double x = .5, double y = .5)
            { var point = element.PointToScreen(new Point(element.ActualWidth * x, element.ActualHeight * y)); return ((int)Math.Round(point.X), (int)Math.Round(point.Y)); }
            string Under((int X, int Y) spot)
            {
                var under = WindowFromPoint(new PointerSpot { X = spot.X, Y = spot.Y });
                return under == PlayerOverlayLayer.Handle ? "the controls'" : under == TransportLayer.Handle ? "the buttons' row's" : under == _videoHost?.Handle ? "the video's"
                    : PresentationSource.FromVisual(PlayerOptionsPopup.Child) is HwndSource menu && under == menu.Handle ? "the menu's" : under == window ? "Mira's" : $"0x{under:X}";
            }
            bool OnScreen((int X, int Y) spot) => spot.X >= work.Left && spot.X < work.Right && spot.Y >= work.Top && spot.Y < work.Bottom;
            var tracks = Spot(PlayerTracksButton); var more = Spot(PlayerMoreButton);
            require(PlayerTracksButton.IsVisible && PlayerMoreButton.IsVisible && OnScreen(tracks) && OnScreen(more), $"real presses: the menus' buttons on the screen ({tracks}, {more} in {work})");
            async Task OpenTracks(string step)
            {
                await keep(); await Press(tracks); await Task.Delay(500);
                require(PlayerOptionsPopup.IsOpen && TracksMenu.IsVisible && GetForegroundWindow() == window,
                    $"{step}: a real press on the audio and subtitles button opens its menu, Mira in front (open {PlayerOptionsPopup.IsOpen}; in front {GetForegroundWindow() == window}; under the pointer {Under(tracks)})");
            }
            await OpenTracks("real presses");
            // A spot of the picture away from the menu, which opens above its button on the right.
            var picture = Spot(PlayerShell, .22, .45);
            var menu = PlayerOptionsPopup.Child.PointToScreen(new Point());
            // Maquette A (2026-11-14): the menu's right edge on its button's, its bottom 10 px above the title and time,
            // the button lit with its mark while it is open (unless the window is too small and the menu is kept inside).
            var corner = PlayerMenu.PointToScreen(new Point(PlayerMenu.ActualWidth, PlayerMenu.ActualHeight));
            var edge = PlayerTracksButton.PointToScreen(new Point(PlayerTracksButton.ActualWidth, 0)).X;
            var line = PlayerInfo.PointToScreen(new Point()).Y;
            var kept = PlayerMenu.PointToScreen(new Point()).Y - PlayerShell.PointToScreen(new Point()).Y < 13 * dpi.DpiScaleY;
            require(Equals(PlayerTracksButton.Tag, "open") && (kept || Math.Abs(corner.X - edge) <= 2 && Math.Abs(line - corner.Y - 10 * dpi.DpiScaleY) <= 2),
                $"the menu opens 10 px above the title and time, right-aligned with its button, the button lit (menu's corner {corner.X:0},{corner.Y:0}; button's edge {edge:0}; line {line:0}; tag {PlayerTracksButton.Tag})");
            require(OnScreen(picture) && !InBarBand(PlayerSurface.PointFromScreen(new Point(picture.X, picture.Y))) && picture.X < menu.X && Under(picture) == "the controls'",
                $"real presses: a spot of the picture beside the menu ({picture}, the menu from {menu.X:0}; under it {Under(picture)})");

            var paused = mpv.Flag("pause"); var full = _fullscreen;
            await Press(picture); await Task.Delay(650); mpv.Poll();
            require(!PlayerOptionsPopup.IsOpen && mpv.Flag("pause") == paused && _fullscreen == full,
                $"a real press on the picture while a menu is open closes the menu and goes no further (open {PlayerOptionsPopup.IsOpen}; paused {paused} then {mpv.Flag("pause")}; full screen {_fullscreen})");

            await OpenTracks("two quick presses");
            await Press(picture); await Task.Delay(150); await Press(picture); await Task.Delay(700); mpv.Poll();
            require(!PlayerOptionsPopup.IsOpen && mpv.Flag("pause") != paused && _fullscreen == full,
                $"two quick real presses on the picture, the first closing the menu: the second is a click, never a double click (paused {paused} then {mpv.Flag("pause")}; full screen {_fullscreen})");
            mpv.Set("pause", paused ? "yes" : "no"); await Task.Delay(250); mpv.Poll();

            await OpenTracks("another menu");
            await Press(more); await Task.Delay(500);
            require(PlayerOptionsPopup.IsOpen && MoreMenu.IsVisible && ReferenceEquals(_menuAnchor, PlayerMoreButton) && mpv.Flag("pause") == paused,
                $"with a menu open, a real press on ⋮ opens ⋮'s menu (open {PlayerOptionsPopup.IsOpen}; ⋮'s {MoreMenu.IsVisible}; under the pointer {Under(more)})");
            await Press(more); await Task.Delay(600);
            require(!PlayerOptionsPopup.IsOpen && mpv.Flag("pause") == paused && PlayerMoreButton.Tag is null && PlayerTracksButton.Tag is null, $"a real press on ⋮ again closes its menu, its button no longer lit (open {PlayerOptionsPopup.IsOpen}; tag {PlayerMoreButton.Tag})");
            // Past the double-click time, so that no later press counts these.
            await Task.Delay(400);
        }
        finally
        {
            PlayerOptionsPopup.IsOpen = false;
            (Left, Top) = placed; UpdateLayout(); await Task.Delay(300);
            ShowPlayerControls(); _lastPlayerInteraction = DateTimeOffset.UtcNow.AddSeconds(30);
        }
    }
    /// <summary>
    /// The player's menus with a controller's buttons alone (<see cref="Couch.For"/>, then <see cref="Do"/>, as ReadPad does):
    /// ☰ opens audio and subtitles, the cross goes everywhere in it, A chooses, RB and LB go from menu to menu, B leaves the
    /// menu and not the film, and the bar is let go.
    /// </summary>
    private async Task ControllerMenus(List<string> checks, Action<bool, string> require, Func<Task> keep)
    {
        FrameworkElement? Focused() => System.Windows.Input.Keyboard.FocusedElement as FrameworkElement;
        bool In(FrameworkElement menu) => Focused() is { } control && control.IsDescendantOf(menu);
        string At() => Focused() is { } control ? $"{control.GetType().Name} « {System.Windows.Automation.AutomationProperties.GetName(control)} »" : "nothing";
        async Task Push(Pad button) { if (Couch.For(button, playing: _playing && !_miniPlayer, menu: PlayerOptionsPopup.IsOpen) is { } action) Do(action); await Task.Delay(300); }
        var mpv = _mpv!; var paused = mpv.Flag("pause"); var kept = _settings.CouchMode;
        // The setting alone: the window stays where the other checks want it.
        _settings.CouchMode = true;
        try
        {
            await keep(); PlayerSurface.Focus(); await Task.Delay(100);
            await Push(Pad.Menu);
            require(PlayerOptionsPopup.IsOpen && TracksMenu.IsVisible && In(TracksMenu), $"controller: ☰ opens audio and subtitles, the focus on what plays (open {PlayerOptionsPopup.IsOpen}; on {At()})");
            for (var i = 0; i < 40 && In(AudioTrackList); i++) await Push(Pad.Down);
            require(In(TracksMenu) && !In(AudioTrackList), $"controller: the cross leaves the audio tracks for what is under them (on {At()})");
            for (var i = 0; i < 40 && !In(SubtitleTrackList); i++) await Push(i == 0 ? Pad.Right : Pad.Up);
            require(In(SubtitleTrackList), $"controller: the cross reaches the subtitles beside (on {At()})");
            if (SubtitleTrackList.Children.OfType<RadioButton>().ToList() is { Count: > 1 } choices)
            {
                var before = choices.FirstOrDefault(x => x.IsChecked == true);
                await Push(choices.IndexOf((Focused() as RadioButton)!) > 0 ? Pad.Up : Pad.Down);
                var chosen = Focused() as RadioButton; var on = At(); string? closed = null;
                void Closed(object? sender, EventArgs e) => closed ??= new System.Diagnostics.StackTrace(1).ToString();
                PlayerOptionsPopup.Closed += Closed;
                try { await Push(Pad.A); } finally { PlayerOptionsPopup.Closed -= Closed; }
                require(chosen is not null && PlayerOptionsPopup.IsOpen && In(SubtitleTrackList) && chosen.IsChecked == true, $"controller: A chooses the subtitles it is on, the menu still open (A on {on}, chosen {chosen?.IsChecked}; open {PlayerOptionsPopup.IsOpen}; on {At()}{(closed is null ? "" : "; closed by " + closed)})");
                if (before is not null && !ReferenceEquals(before, chosen)) { before.Focus(); await Push(Pad.A); }
            }
            else checks.Add("INFO controller: no subtitles in this file, nothing chosen");
            for (var i = 0; i < 2 && !MoreMenu.IsVisible; i++) await Push(Pad.RightShoulder);
            require(PlayerOptionsPopup.IsOpen && MoreMenu.IsVisible && In(MoreMenu) && Equals(PlayerMoreButton.Tag, "open") && PlayerTracksButton.Tag is null, $"controller: RB goes on to ⋮'s menu, its button lit (on {At()})");
            for (var i = 0; i < 2 && !TracksMenu.IsVisible; i++) await Push(Pad.LeftShoulder);
            require(PlayerOptionsPopup.IsOpen && In(TracksMenu), $"controller: LB comes back to audio and subtitles (on {At()})");
            await Push(Pad.B); mpv.Poll();
            require(!PlayerOptionsPopup.IsOpen && _playing && ReferenceEquals(Focused(), PlayerSurface) && mpv.Flag("pause") == paused, $"controller: B closes the menu, not the film, and lets go of the bar (on {At()})");
            await Push(Pad.Menu); var open = PlayerOptionsPopup.IsOpen; await Push(Pad.Menu); mpv.Poll();
            require(open && !PlayerOptionsPopup.IsOpen && ReferenceEquals(Focused(), PlayerSurface) && mpv.Flag("pause") == paused, $"controller: ☰ again closes the menu, the film left as it was (on {At()})");
        }
        finally { _settings.CouchMode = kept; PlayerOptionsPopup.IsOpen = false; }
    }
    /// <summary>
    /// The window in the top left corner of the screen, smaller than it: what opens at its right and bottom edges has room on
    /// the screen, where WPF would leave it (ogsas, 2026-12-24: the menu of a card at the bottom of Home, over Discord).
    /// </summary>
    private async Task MenusInWindow(IntPtr window, string output, List<string> checks, Action<bool, string> require, Func<Task> keep)
    {
        var placed = (Left, Top, Width, Height, MinWidth, MinHeight);
        var work = FullscreenWindow.WorkArea(window); var dpi = VisualTreeHelper.GetDpi(this);
        Rect OnScreen(FrameworkElement element) => new(element.PointToScreen(new Point()), element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));
        Rect Mine() => OnScreen((FrameworkElement)Content);
        bool Inside(Rect shown) { var mine = Mine(); return shown.Width > 1 && shown.Left >= mine.Left - 1 && shown.Top >= mine.Top - 1 && shown.Right <= mine.Right + 1 && shown.Bottom <= mine.Bottom + 1; }
        string Say(Rect shown) => $"{shown.Left:0},{shown.Top:0} to {shown.Right:0},{shown.Bottom:0} in {Mine().Left:0},{Mine().Top:0} to {Mine().Right:0},{Mine().Bottom:0}; screen {work.Right:0},{work.Bottom:0}";
        static MenuItem Line(int i) => new() { Header = "Line " + i, Tag = "info" };
        // Its lines come as it opens, as a card's do.
        ContextMenu Made(UIElement target, PlacementMode mode, int lines)
        {
            var menu = new ContextMenu { PlacementTarget = target, Placement = mode, Items = { Line(0) } };
            menu.Opened += (_, _) => { menu.Items.Clear(); for (var i = 0; i < lines; i++) menu.Items.Add(Line(i)); };
            return menu;
        }
        async Task<Rect> Open(ContextMenu menu) { menu.IsOpen = true; await Task.Delay(350); return menu.IsOpen && PresentationSource.FromVisual(menu) is not null ? OnScreen(menu) : Rect.Empty; }
        try
        {
            MinWidth = MinHeight = 0; Width = 640; Height = 420; Left = work.Left / dpi.DpiScaleX; Top = work.Top / dpi.DpiScaleY;
            UpdateLayout(); await Task.Delay(500); await keep();
            var mine = Mine();
            require(work.Right - mine.Right > 260 * dpi.DpiScaleX && work.Bottom - mine.Bottom > 140 * dpi.DpiScaleY, $"menus in the window: room on the screen past its right and bottom edges ({Say(mine)})");

            // A right click near the bottom right corner, twice from the same menu: the second one asks for its place at once.
            var corner = Made(PlayerSurface, PlacementMode.MousePoint, 3);
            foreach (var (dx, dy, turn) in new[] { (30, 24, "first"), (90, 60, "second") })
            {
                var spot = new Point(mine.Right - dx * dpi.DpiScaleX, mine.Bottom - dy * dpi.DpiScaleY);
                SetCursorPos((int)spot.X, (int)spot.Y); await Task.Delay(120);
                var shown = await Open(corner);
                if (turn == "first") using (var picture = CaptureScreen(work)) picture.Save(Path.Combine(output, "player-menu-in-window.png"), Drawing.Imaging.ImageFormat.Png);
                require(Inside(shown) && Math.Abs(shown.Right - spot.X) <= 2 && Math.Abs(shown.Bottom - spot.Y) <= 2,
                    $"a right click's menu at the bottom right corner opens above the pointer, on its left ({turn} opening: {Say(shown)}; pointer {spot.X:0},{spot.Y:0})");
                corner.IsOpen = false; await Task.Delay(250);
            }
            var middle = new Point(mine.Left + 60 * dpi.DpiScaleX, mine.Top + 60 * dpi.DpiScaleY);
            SetCursorPos((int)middle.X, (int)middle.Y); await Task.Delay(120);
            var free = await Open(corner);
            require(Math.Abs(free.Left - middle.X) <= 2 && Math.Abs(free.Top - middle.Y) <= 2, $"with room around it, the menu opens at the pointer as before ({Say(free)}; pointer {middle.X:0},{middle.Y:0})");
            corner.IsOpen = false; await Task.Delay(250);

            // A button's menu at the bottom of the window: over its button, never on it.
            await keep();
            var under = Made(PlayerMoreButton, PlacementMode.Bottom, 3); var button = OnScreen(PlayerMoreButton);
            var above = await Open(under);
            require(Inside(above) && above.Bottom <= button.Top + 1, $"a button's menu at the bottom of the window opens above it ({Say(above)}; the button {button.Left:0},{button.Top:0})");
            under.IsOpen = false; await Task.Delay(250);
            // One that says its own place (a season's « ⋮ »), with all its lines before it opens: over its button too, from its
            // first opening (Dell, 2026-12-24: 13 px under the window).
            var own = new ContextMenu { PlacementTarget = PlayerMoreButton, Placement = PlacementMode.Custom, CustomPopupPlacementCallback = (size, target, _) => [new(new Point(target.Width - size.Width, target.Height), PopupPrimaryAxis.Horizontal)] };
            for (var i = 0; i < 3; i++) own.Items.Add(Line(i));
            var over = await Open(own);
            require(Inside(over) && over.Bottom <= button.Top + 1, $"a menu with its own place, at the bottom of the window, opens above its button ({Say(over)}; the button {button.Left:0},{button.Top:0})");
            own.IsOpen = false; await Task.Delay(250);
            // Too long for either side of its button: beside it, not on it.
            var half = new Button { Width = 44, Height = 44, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(300, 190, 0, 0) };
            var home = (Grid)Content; Grid.SetRowSpan(half, 9); Grid.SetColumnSpan(half, 9); home.Children.Add(half); UpdateLayout();
            try
            {
                var tall = Made(half, PlacementMode.Bottom, 6); (tall.Width, tall.Height) = (220, 300);
                var beside = await Open(tall);
                require(Inside(beside) && !Rect.Inflate(beside, -2, -2).IntersectsWith(OnScreen(half)), $"a menu too long for either side of its button opens beside it ({Say(beside)}; the button {OnScreen(half).Left:0},{OnScreen(half).Top:0})");
                tall.IsOpen = false; await Task.Delay(250);
            }
            finally { home.Children.Remove(half); }

            // More lines than the window is high: it scrolls.
            var longest = Made(PlayerSurface, PlacementMode.MousePoint, 24);
            var whole = await Open(longest);
            var scrolls = Descendants<ScrollViewer>(longest).FirstOrDefault() is { ScrollableHeight: > 0 };
            require(Inside(whole) && scrolls, $"a menu taller than the window scrolls inside it ({Say(whole)}; scrolls {scrolls})");
            longest.IsOpen = false; await Task.Delay(250);

            // The right click on the picture, for real.
            await keep();
            var picked = PlayerShell.PointToScreen(new Point(PlayerShell.ActualWidth * .94, PlayerShell.ActualHeight * .55));
            await Press(((int)picked.X, (int)picked.Y), right: true); await Task.Delay(500);
            var real = PresentationSource.CurrentSources.OfType<HwndSource>().Select(x => x.RootVisual).OfType<FrameworkElement>().SelectMany(Descendants<ContextMenu>).FirstOrDefault(x => x.IsOpen);
            require(real is not null && Inside(OnScreen(real)), $"a real right click on the picture, near the right edge: its menu in the window ({(real is null ? "none" : Say(OnScreen(real)))})");
            if (real is not null) real.IsOpen = false;
            await Task.Delay(250);

            // A tooltip under the pointer, at the bottom right.
            var low = new Point(mine.Right - 24 * dpi.DpiScaleX, mine.Bottom - 10 * dpi.DpiScaleY);
            SetCursorPos((int)low.X, (int)low.Y); await Task.Delay(120);
            var tip = new ToolTip { Content = "What a button does, in a few words", PlacementTarget = PlayerSurface, Placement = PlacementMode.Mouse };
            tip.IsOpen = true; await Task.Delay(350);
            var said = PresentationSource.FromVisual(tip) is null ? Rect.Empty : OnScreen(tip);
            require(Inside(said) && said.Bottom <= low.Y, $"a tooltip at the bottom right corner stays in the window, over the pointer ({Say(said)}; pointer {low.X:0},{low.Y:0})");
            tip.IsOpen = false; await Task.Delay(200);

            // Its control gone while it is open (Enter on a card of Discover, its page over it): it stays where it is, no error (Dell, 2026-12-25).
            var leaving = new Button { Width = 44, Height = 44, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            Grid.SetRowSpan(leaving, 9); Grid.SetColumnSpan(leaving, 9); home.Children.Add(leaving); UpdateLayout();
            Exception? thrown = null;
            void Threw(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e) { thrown ??= e.Exception; e.Handled = true; }
            Dispatcher.UnhandledException += Threw;
            try
            {
                var last = new ToolTip { Content = "The name of a title", PlacementTarget = leaving, Placement = PlacementMode.Mouse };
                last.IsOpen = true; await Task.Delay(350);
                var stood = PresentationSource.FromVisual(last) is null ? Rect.Empty : OnScreen(last);
                home.Children.Remove(leaving); last.Content = "The name of a title, and a second line\nto be placed again"; await Task.Delay(250);
                var stays = PresentationSource.FromVisual(last) is null ? stood : OnScreen(last);
                last.IsOpen = false; await Task.Delay(200);
                require(Inside(stood) && thrown is null && Math.Abs(stays.Left - stood.Left) <= 1 && Math.Abs(stays.Top - stood.Top) <= 1, $"a tooltip whose control goes away stays where it is ({Say(stood)}, then {Say(stays)}; {thrown?.GetType().Name ?? "no error"})");
            }
            finally { Dispatcher.UnhandledException -= Threw; home.Children.Remove(leaving); }

            // The window hanging off the bottom of the screen (Dell, 2026-12-24): a list has the part that shows, not the whole window.
            Height = 560; Top = work.Bottom / dpi.DpiScaleY - 360; UpdateLayout(); await Task.Delay(500); await keep();
            var field = new ComboBox { Width = 200, ItemsSource = Enumerable.Range(1, 30).Select(i => "Choice " + i).ToList(), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(60, 150, 0, 0) };
            var page = (Grid)Content; Grid.SetRowSpan(field, 9); Grid.SetColumnSpan(field, 9); page.Children.Add(field); UpdateLayout();
            try
            {
                field.IsDropDownOpen = true; await Task.Delay(400);
                var list = field.Template.FindName("PART_Popup", field) is Popup { IsOpen: true, Child: FrameworkElement choices } ? OnScreen(choices) : Rect.Empty;
                require(Inside(list) && list.Bottom <= work.Bottom + 1 && !Rect.Inflate(list, -2, -2).IntersectsWith(OnScreen(field)), $"the window hanging off the bottom of the screen, a list stays in the part that shows, beside its field ({Say(list)}; the field {OnScreen(field).Top:0} to {OnScreen(field).Bottom:0})");
                field.IsDropDownOpen = false; await Task.Delay(250);
            }
            finally { page.Children.Remove(field); }
            Left = work.Left / dpi.DpiScaleX; Top = work.Top / dpi.DpiScaleY;

            // The player's own menus in the smallest window Mira can have.
            Width = placed.MinWidth; Height = placed.MinHeight; UpdateLayout(); await Task.Delay(500);
            foreach (var asked in new[] { PlayerTracksButton, PlayerMoreButton }.Where(x => x.IsVisible))
            {
                await keep(); TogglePlayerMenu(asked); await Task.Delay(400);
                require(PlayerOptionsPopup.IsOpen && Inside(OnScreen(PlayerMenu)), $"the menu of {asked.Name} in the smallest window ({Say(OnScreen(PlayerMenu))})");
                PlayerOptionsPopup.IsOpen = false; await Task.Delay(250);
            }

            // Full screen: room under the button on the screen, not above the taskbar, where WPF holds a menu by itself: over
            // its button, not pushed back on it (Dell, 2026-12-24).
            _windowFrame!.SetFullscreen(true); _fullscreenWindow!.Enter(null); UpdateLayout(); await Task.Delay(400); await keep();
            var foot = new Button { Width = 44, Height = 44, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(300, Mine().Height / dpi.DpiScaleY - 12 - 200 - 2 - 44, 0, 0) };
            Grid.SetRowSpan(foot, 9); Grid.SetColumnSpan(foot, 9); page.Children.Add(foot); UpdateLayout();
            try
            {
                var menu = Made(foot, PlacementMode.Bottom, 4); (menu.Width, menu.Height) = (220, 200);
                var held = await Open(menu);
                require(held.Bottom <= work.Bottom + 1 && Inside(held) && !Rect.Inflate(held, -2, -2).IntersectsWith(OnScreen(foot)), $"in full screen, a menu stays off its button and above the hidden taskbar ({Say(held)}; the button {OnScreen(foot).Top:0} to {OnScreen(foot).Bottom:0}; work area to {work.Bottom:0})");
                menu.IsOpen = false; await Task.Delay(250);
            }
            finally { page.Children.Remove(foot); _fullscreenWindow.Exit(); _windowFrame.SetFullscreen(false); UpdateLayout(); await Task.Delay(400); }
        }
        finally
        {
            PlayerOptionsPopup.IsOpen = false;
            (MinWidth, MinHeight) = (placed.MinWidth, placed.MinHeight); (Width, Height) = (placed.Width, placed.Height); (Left, Top) = (placed.Left, placed.Top);
            UpdateLayout(); await Task.Delay(400);
            ShowPlayerControls(); _lastPlayerInteraction = DateTimeOffset.UtcNow.AddSeconds(30);
        }
    }
    private static Drawing.Bitmap CaptureScreen(Rect area)
    {
        var picture = new Drawing.Bitmap((int)area.Width, (int)area.Height);
        using var graphics = Drawing.Graphics.FromImage(picture);
        graphics.CopyFromScreen((int)area.X, (int)area.Y, 0, 0, picture.Size);
        return picture;
    }
    /// <summary>A press at this spot of the screen, held as a finger does, then let go.</summary>
    private static async Task Press((int X, int Y) spot, bool right = false)
    {
        SetCursorPos(spot.X, spot.Y); await Task.Delay(80);
        // MOUSEEVENTF_LEFTDOWN then MOUSEEVENTF_LEFTUP, or the right button's.
        foreach (var flags in right ? new uint[] { 0x0008, 0x0010 } : [0x0002, 0x0004])
        {
            var input = new[] { new PointerInput { Type = 0, Mouse = new PointerEvent { Flags = flags } } };
            if (SendPointer(1, input, System.Runtime.InteropServices.Marshal.SizeOf<PointerInput>()) != 1) throw new InvalidOperationException("Windows refused the press.");
            if (flags is 0x0002 or 0x0008) await Task.Delay(90);
        }
    }
}
