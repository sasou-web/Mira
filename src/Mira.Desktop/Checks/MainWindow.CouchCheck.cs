using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Mira.Core;
using Mira.Core.Family;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// « Mode canapé » in the public gallery's real window: full screen, the pages zoomed as <see cref="Couch.Zoom"/> says
    /// for the screen (a runner's 1024 × 768 keeps 1), the arrows from the page to the rail and back, then a poster opened
    /// by a controller's A and closed by its B, and the window as before once it is off.
    /// </summary>
    private async Task<string> CheckCouchAsync(string output)
    {
        void Fail(string what) => throw new InvalidOperationException("Couch mode: " + what);
        FrameworkElement? Focused() => Keyboard.FocusedElement as FrameworkElement;
        Rect Where(FrameworkElement control) => control.TransformToAncestor((Visual)Content).TransformBounds(new Rect(control.RenderSize));
        // How far the ring WPF draws is from the control it is around.
        double? RingOffset(FrameworkElement control)
        {
            if (AdornerLayer.GetAdornerLayer(control) is not { } layer || layer.GetAdorners(control)?.FirstOrDefault() is not { } ring) return null;
            // Over a screen without a scroller, the ring is drawn in the window's own layer, outside its content.
            return ((Vector)ring.TransformToVisual(control).Transform(new Point())).Length;
        }
        // The focus shown on its control, as a controller needs it: this check's buttons, like a controller's, are no input for Windows.
        async Task Lit(string where)
        {
            bool Shown() => Focused() switch { MediaCard card => card.HighlightOpacity > .5, { } control => Accessible.GetOwnFocusRing(control) || RingOffset(control) is not null, null => false };
            for (var i = 0; i < 20 && !Shown(); i++) await Task.Delay(50);
            if (!Shown()) Fail($"nothing shows the focus {where}, on {Focused()?.GetType().Name ?? "nothing"} (last input: {InputManager.Current.MostRecentInputDevice?.GetType().Name ?? "none"}).");
        }
        async Task Key(Key key) { Press(key); await Task.Delay(250); }

        SettingsOverlay.Visibility = DetailOverlay.Visibility = LoginOverlay.Visibility = Visibility.Collapsed;
        WindowState = WindowState.Normal;
        ResetFilters(); _catalog.View = "Movie"; RenderDemo(); SmoothScroll.Jump(LibraryScroll);
        await _heroReady;
        SetCouchMode(true);
        await Task.Delay(600);
        var root = (FrameworkElement)Content;
        if (!_couchScreen || _fullscreenWindow is not { Active: true }) Fail("the window is not full screen.");
        if (Math.Abs(_zoom - Couch.Zoom(root.ActualWidth, root.ActualHeight)) > .01) Fail($"zoom {_zoom:0.00} for {root.ActualWidth:0} × {root.ActualHeight:0}.");
        if (MaximizeButton.IsVisible) Fail("the maximize button is still shown.");
        FocusFirst(); await Task.Delay(200);
        if (Focused() is not { } start || !start.IsDescendantOf(LibraryShell)) Fail("no control of the page has the focus at the start: " + Focused()?.GetType().Name);
        await Lit("at the start");
        await CaptureAsync(output, "25-couch");

        // ↓ goes lower; ← reaches the rail, → comes back into the page.
        var top = Where(Focused()!).Top;
        await Key(System.Windows.Input.Key.Down);
        if (Focused() is not { } below || Where(below).Top <= top) Fail("↓ does not move the focus down.");
        for (var i = 0; i < 12 && Focused()?.IsDescendantOf(NavigationRail) != true; i++) await Key(System.Windows.Input.Key.Left);
        if (Focused()?.IsDescendantOf(NavigationRail) != true) Fail("← never reaches the rail.");
        await Key(System.Windows.Input.Key.Right);
        if (Focused()?.IsDescendantOf(LibraryShell) != true) Fail("→ does not come back into the page.");

        // Down to a poster, back up to the banner's button: the page at its very top, the banner's title shown.
        for (var i = 0; i < 10 && Focused() is not MediaCard; i++) { Do(Couch.Action.Down); await Task.Delay(200); }
        if (Focused() is not MediaCard) Fail("↓ never reaches a poster.");
        // Once the page the arrow scrolled is at rest: the poster lost its light there.
        await Task.Delay(700); await Lit("on a poster");
        for (var i = 0; i < 10 && Focused() is MediaCard; i++) { Do(Couch.Action.Up); await Task.Delay(200); }
        await Task.Delay(800);
        if (LibraryScroll.VerticalOffset > 1) Fail($"↑ stops {LibraryScroll.VerticalOffset:0} px short of the page's top.");
        // « What's new » over the page: ↓ reads its list, the ring sits on its button, then the page's control has the focus again.
        var under = Focused();
        ShowWhatsNew(WhatsNew.Recent(new Version(99, 0))); await Task.Delay(700);
        if (Focused() != WhatsNewDone) Fail("« What's new » does not start on its button: " + Focused()?.GetType().Name);
        await Lit("on « What's new »");
        if (RingOffset(WhatsNewDone) is > 1 and var off) Fail($"the ring is {off:0.0} px off its button on « What's new ».");
        Do(Couch.Action.Down); await Task.Delay(900);
        if (WhatsNewScroll.VerticalOffset < 50 || Focused() != WhatsNewDone) Fail($"↓ does not read « What's new »: {WhatsNewScroll.VerticalOffset:0} px, {Focused()?.GetType().Name}");
        Do(Couch.Action.Back); await Task.Delay(700);
        if (Focused() != under) Fail("« What's new » closed, the focus is not back where it was: " + Focused()?.GetType().Name);
        // Outside couch mode too: the keys read the list, the focus never goes to the page behind, and comes back to it at the end.
        _settings.CouchMode = false;
        try
        {
            ShowWhatsNew(WhatsNew.Recent(new Version(99, 0))); await Task.Delay(700);
            await Key(System.Windows.Input.Key.Down); await Task.Delay(500); var line = WhatsNewScroll.VerticalOffset;
            await Key(System.Windows.Input.Key.PageDown); await Task.Delay(700); var page = WhatsNewScroll.VerticalOffset;
            await Key(System.Windows.Input.Key.End); await Task.Delay(900); var end = WhatsNewScroll.VerticalOffset;
            await Key(System.Windows.Input.Key.Down); await Task.Delay(300);
            if (!(line > 40 && page > line + 200 && end > WhatsNewScroll.ScrollableHeight - 2) || Focused() != WhatsNewDone)
                Fail($"the keys do not read « What's new » outside couch mode: {line:0}, {page:0}, {end:0} of {WhatsNewScroll.ScrollableHeight:0}, {Focused()?.GetType().Name}");
            await Key(System.Windows.Input.Key.Home); await Task.Delay(900);
            if (WhatsNewScroll.VerticalOffset > 1) Fail($"Home stops {WhatsNewScroll.VerticalOffset:0} px short of the top of « What's new ».");
            await Key(System.Windows.Input.Key.Escape); await Task.Delay(700);
            if (WhatsNewOverlay.Visibility == Visibility.Visible || Focused() != under) Fail("« What's new » closed outside couch mode, the focus is not back where it was: " + Focused()?.GetType().Name);
        }
        finally { _settings.CouchMode = true; }
        // The sign-in's eye, in its field: ↓ goes to it.
        Motion.Show(LoginOverlay); PasswordBox.Focus(); await Task.Delay(300);
        Do(Couch.Action.Down); await Task.Delay(250);
        if (Focused() is not Button || !new Rect(0, 0, PasswordBox.ActualWidth, PasswordBox.ActualHeight).Contains(Focused()!.TransformToVisual(PasswordBox).Transform(new Point(1, 1)))) Fail("↓ does not reach the password's eye: " + Focused()?.GetType().Name);
        LoginOverlay.Visibility = Visibility.Collapsed; await Task.Delay(300);
        if (Focused() != under) Fail("the sign-in gone, the focus is not back where it was: " + Focused()?.GetType().Name);

        // The title goes back into its card, which a slow machine takes its time to draw.
        async Task Gone() { for (var i = 0; i < 40 && DetailOverlay.Visibility == Visibility.Visible; i++) await Task.Delay(100); await Task.Delay(300); }
        // A poster again, opened by a controller's A, closed by its B.
        for (var i = 0; i < 10 && Focused() is not MediaCard; i++) { Do(Couch.Action.Down); await Task.Delay(200); }
        if (Focused() is not MediaCard card) { Fail("↓ never reaches a poster."); return ""; }
        await CaptureAsync(output, "25b-couch-poster");
        Do(Couch.Action.Select); await Task.Delay(1200);
        if (DetailOverlay.Visibility != Visibility.Visible) Fail("A does not open the title.");
        await CaptureAsync(output, "25c-couch-title");
        Do(Couch.Action.Right); await Task.Delay(200); Do(Couch.Action.Up); await Task.Delay(300);
        if (Focused()?.IsDescendantOf(DetailOverlay) != true) Fail("↑ from the title's buttons leaves its page: " + Focused()?.GetType().Name);
        Do(Couch.Action.Back); await Gone();
        if (DetailOverlay.Visibility == Visibility.Visible) Fail($"B does not close the title: {(_titleOpening is null ? "nothing moves" : $"grown {_titleOpening.Grown:0.00}, closing {_titleOpening.Closing}")}.");
        // Backspace steps back too.
        Do(Couch.Action.Select); await Task.Delay(1200);
        await Key(System.Windows.Input.Key.Back); await Task.Delay(1000);
        if (DetailOverlay.Visibility == Visibility.Visible) Fail("Backspace does not close the title.");

        // A menu opened by the code is outside the window's tree: A chooses in it all the same, B closes it.
        RadioButton Choice(string text) => new() { Style = (Style)FindResource("PlayerSpeedChoice"), GroupName = "couch-check", Content = text };
        var (first, second) = (Choice("Watching"), Choice("Completed")); first.IsChecked = true;
        var menu = OpenAnimePopup(card, 320, new StackPanel { Children = { first, second } });
        await Task.Delay(300); second.Focus();
        if (Focused() != second) Fail("a menu's choice does not take the focus: " + Focused()?.GetType().Name);
        Do(Couch.Action.Select); await Task.Delay(250);
        if (second.IsChecked != true || first.IsChecked == true) Fail("A does not choose in a menu.");
        Do(Couch.Action.Back); await Task.Delay(400);
        if (menu.IsOpen) Fail("B does not close a menu.");
        if (Focused() != card) Fail("the focus does not come back from a menu: " + Focused()?.GetType().Name);

        // « Who's watching? » over a title: the arrows stay on its tiles, B never closes what is behind it.
        Do(Couch.Action.Select); await Task.Delay(1200);
        _home = new HomeMembership { Server = "http://127.0.0.1:9/", Name = "Alex", Token = "couch-check", DeviceId = "mira-home-couch-check", Profiles = [new("1", "Alex", null, false), new("2", "Sam", null, false), new("3", "Lou", null, true)], Current = "1" };
        try
        {
            ShowHall(); await Task.Delay(800);
            var tiles = FamilyTiles.Children.OfType<FrameworkElement>().ToList();
            if (Focused() != tiles[0]) Fail("the hall does not start on this device's profile: " + Focused()?.GetType().Name);
            Do(Couch.Action.Right); await Task.Delay(250);
            if (Focused() != tiles[1]) Fail("→ does not go to the hall's next profile: " + Focused()?.GetType().Name);
            Do(Couch.Action.Down); await Task.Delay(250);
            if (Focused()?.IsDescendantOf(FamilyOverlay) != true || Focused() == tiles[1]) Fail("↓ does not reach the hall's foot: " + Focused()?.GetType().Name);
            await Lit("at the hall's foot");
            await CaptureAsync(output, "25d-couch-hall");
            Do(Couch.Action.Back); await Task.Delay(1000);
            if (DetailOverlay.Visibility != Visibility.Visible) Fail("B on the hall closed the title behind it.");
        }
        finally { FamilyOverlay.Visibility = Visibility.Collapsed; _home = null; }
        await Task.Delay(300);
        if (Focused()?.IsDescendantOf(DetailOverlay) != true) Fail("the hall gone, the title does not have the focus again: " + Focused()?.GetType().Name);
        Do(Couch.Action.Back); await Gone();
        if (DetailOverlay.Visibility == Visibility.Visible) Fail("B does not close the title once the hall is gone.");

        // Settings: → opens a group of the list, goes into it, then to its page; ← comes back to that page's row and closes the group.
        Settings_Click(this, new()); SelectSettingsTab(SettingsList.First); await Task.Delay(700);
        var (_, group, pages) = SettingsGroups.First(x => x.Tag == SettingsList.Apps);
        group.Focus(); await Task.Delay(200);
        Do(Couch.Action.Right); await Task.Delay(300);
        if (Focused() != group || !pages.Children.OfType<Button>().Any(x => x.IsVisible)) Fail("→ does not open a group of Settings: " + Focused()?.GetType().Name);
        Do(Couch.Action.Right); await Task.Delay(300);
        if (Focused()?.IsDescendantOf(pages) != true) Fail("→ does not go into the group opened: " + Focused()?.GetType().Name);
        await Lit("in Settings' list");
        await CaptureAsync(output, "25e-couch-settings");
        Do(Couch.Action.Right); await Task.Delay(300);
        if (Focused()?.IsDescendantOf(SettingsPage) != true) Fail("→ does not go from the list to the page: " + Focused()?.GetType().Name);
        // Lower on the page, where another row of the list is nearer.
        for (var i = 0; i < 4; i++) { Do(Couch.Action.Down); await Task.Delay(200); }
        for (var i = 0; i < 6 && Focused()?.IsDescendantOf(SettingsPage) == true; i++) { Do(Couch.Action.Left); await Task.Delay(250); }
        if (Focused() != LitSettingsRow()) Fail("← from a page of Settings does not come back to its row: " + (Focused()?.Tag ?? Focused()?.GetType().Name));
        Do(Couch.Action.Left); await Task.Delay(300);
        if (Focused() != group) Fail("← does not go from a page's row to its group: " + (Focused()?.Tag ?? Focused()?.GetType().Name));
        Do(Couch.Action.Left); await Task.Delay(300);
        if (Focused() != group || pages.Children.OfType<Button>().Any(x => x.IsVisible)) Fail("← does not close a group of Settings.");
        // Neither the list's last row nor the foot of a long page leads to the rail, behind this window.
        PrivacySettingsNav.Focus(); await Task.Delay(200); Do(Couch.Action.Down); await Task.Delay(250);
        if (Focused() != PrivacySettingsNav) Fail("↓ from the last row of Settings' list leaves it: " + (Focused()?.Tag ?? Focused()?.GetType().Name));
        SelectSettingsTab("playback"); await Task.Delay(500);
        PlaybackSettingsNav.Focus(); await Task.Delay(200); Do(Couch.Action.Right); await Task.Delay(250);
        for (FrameworkElement? was = null; Focused() is { } now && now != was;) { was = now; Do(Couch.Action.Down); await Task.Delay(200); }
        await Task.Delay(400);
        if (Focused()?.IsDescendantOf(SettingsPage) != true || SettingsScroll.ScrollableHeight > 0 && SettingsScroll.VerticalOffset < 1) Fail("↓ does not go down a page of Settings: " + Focused()?.GetType().Name);
        for (var i = 0; i < 6 && Focused()?.IsDescendantOf(SettingsPage) == true; i++) { Do(Couch.Action.Left); await Task.Delay(250); }
        if (Focused() != PlaybackSettingsNav) Fail("← from the foot of a page of Settings does not come back to its row: " + (Focused()?.Tag ?? Focused()?.GetType().Name));
        var edge = SettingsPage.TranslatePoint(new Point(), SettingsScroll);
        if (edge.X < 3 || edge.Y + SettingsScroll.VerticalOffset < 3) Fail("the edge of Settings' page cuts the focus ring.");
        Do(Couch.Action.Back); await Task.Delay(800);
        if (Shown(SettingsOverlay)) Fail("B does not close Settings.");

        var zoom = _zoom;
        SetCouchMode(false);
        await Task.Delay(600);
        if (_couchScreen || _fullscreenWindow is { Active: true } || Math.Abs(_zoom - 1) > .01 || !MaximizeButton.IsVisible) Fail("turned off, the window is not as before.");
        return $"25-couch: zoom {zoom:0.00} at {root.ActualWidth:0} × {root.ActualHeight:0}, arrows, rail, poster {card.Item?.Name ?? "?"}, A, B, Backspace, a menu, hall, Settings";
    }
}
