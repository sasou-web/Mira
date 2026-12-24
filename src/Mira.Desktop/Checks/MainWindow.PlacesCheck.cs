using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// The keyboard's place, and the reminders', in the public gallery's real window (seen lost on the Dell, 2026-12-23): the
    /// chip of a genre reached whole, a reminder never over « What's new » nor a film, « Watch now » written again without
    /// losing its button, the menu of the rail's group saying each one's Mira, an invitation giving the focus back to its button.
    /// </summary>
    private async Task<string> CheckKeyboardPlacesAsync(string output)
    {
        void Fail(string what) => throw new InvalidOperationException("Keyboard's place: " + what);
        FrameworkElement? Focused() => Keyboard.FocusedElement as FrameworkElement;
        string On() => Focused() is { } control ? $"{control.GetType().Name} {(control as ContentControl)?.Content as string ?? control.Name}" : "nothing";
        async Task Until(Func<bool> there, string what) { for (var i = 0; i < 60 && !there(); i++) await Task.Delay(50); if (!there()) Fail($"{what} (focus on {On()}, notice {(NoticeShown ? NoticeText.Text : "none")})."); }

        Width = 960; Height = 600; ResetFilters(); _catalog.View = "Movie";
        _pageGenresAsked.Add("Movie"); _pageGenres["Movie"] = GenreGroups.FromTitles([.. Enumerable.Range(0, 40).Select(i => new[] { $"Science fiction {i % 9}", $"Documentary {i % 7}" })]);
        RenderDemo(); SmoothScroll.Jump(LibraryScroll); await _heroReady; UpdateLayout();

        // A genre reached: its outline (3 px outside it) whole inside the row, and clear of the fade while more chips wait there.
        var chips = GenreChips.Children.OfType<Button>().ToList();
        if (chips.Count < 6 || GenreChipsScroll.ScrollableWidth < 100) Fail($"{chips.Count} genres, {GenreChipsScroll.ScrollableWidth:0} px to scroll: nothing to check.");
        foreach (var chip in chips)
        {
            chip.Focus(); await Task.Delay(350);
            var at = chip.TransformToAncestor(GenreChipsScroll).TransformBounds(new Rect(chip.RenderSize));
            var (left, right) = (GenreChipsScroll.HorizontalOffset > 1 ? EdgeFade.Width - 1 : 3, GenreChipsScroll.HorizontalOffset < GenreChipsScroll.ScrollableWidth - 1 ? EdgeFade.Width - 1 : 0);
            if (at.Top < 3 || at.Bottom > GenreChipsScroll.ActualHeight - 3 || at.Left < left || at.Right > GenreChipsScroll.ActualWidth - right)
                Fail($"the genre « {chip.Content} » is cut: {at} in {GenreChipsScroll.ActualWidth:0} × {GenreChipsScroll.ActualHeight:0}, at {GenreChipsScroll.HorizontalOffset:0} of {GenreChipsScroll.ScrollableWidth:0}.");
        }
        await CaptureAsync(output, "24b-genre-focused");
        GenreChipsScroll.ScrollToHorizontalOffset(0);

        // A reminder: gone while « What's new » or the player is there, said again after, and not once it is closed.
        const string reminder = "Mira’s rule in Windows’ firewall needs an update.";
        SetReminder(reminder, "Update", () => { });
        await Until(() => NoticeShown && NoticeText.Text == reminder, "the reminder is not shown over the library");
        ShowWhatsNew(WhatsNew.Recent(new Version(99, 0))); await Until(() => WhatsNewOverlay.IsVisible, "« What's new » does not open");
        if (NoticeShown) Fail("the reminder stays over « What's new ».");
        SetNotice("Copied."); await Task.Delay(100); if (!NoticeShown) Fail("a notice asked for does not show over « What's new »."); HideNotice();
        if (NoticeShown) Fail("the reminder comes back over « What's new » once another notice is closed.");
        await Task.Delay(600); await CaptureAsync(output, "24b-whats-new-alone");
        Press(Key.Escape); await Until(() => NoticeShown && NoticeText.Text == reminder, "the reminder does not come back once « What's new » is closed");
        PlaybackFailed("…", _demoItems!.First(x => x.Type == "Movie"), mini: false, RetryText, () => Task.CompletedTask);
        await Until(() => PlayerShell.IsVisible, "the player does not open"); if (NoticeShown) Fail("the reminder stays over the player.");
        GoBack(); await Until(() => NoticeShown && NoticeText.Text == reminder, "the reminder does not come back once the player is closed");
        HideNotice(); ShowWhatsNew(WhatsNew.Recent(new Version(99, 0))); await Task.Delay(300); Press(Key.Escape); await Until(() => !WhatsNewOverlay.IsVisible, "« What's new » does not close");
        await Task.Delay(300); if (NoticeShown) Fail("a reminder closed is said again.");

        var (was, demo) = (_client, _demo);
        using var stand = new JellyfinClient(new Connection("http://127.0.0.1:9/", "gallery", "Alex", "", "gallery"));
        try
        {
            _client = stand; _demo = false;
            // « Watch now » while the start arrives, written again each second: the keyboard stays on its button.
            var origin = GenreChips.Children.OfType<Button>().First(); origin.Focus();
            var live = _lives.Start(new LiveWatch(new WatchNowTarget("The Last Mage", 2026, false), stand)); ShowCurtain(live);
            var row = WatchNowButtons;
            await Until(() => row.Children.Count == 1 && Focused() == row.Children[0], "« Watch now » does not start on « Cancel »");
            var cancel = Focused(); live.Id = "gallery"; live.Found = new("gallery", []);
            for (var percent = 10; percent < 40; percent += 10) { live.State = new("gallery", LivePhase.Loading, percent, 20, 4_000_000, 12, 9_000_000_000, 1_000_000, null, "1080p", 1, 1, null); RenderCurtain(live); await Task.Delay(120); }
            if (Focused() != cancel || row.Children.Count != 2) Fail($"« Watch now » written again: the focus is on {On()}, {row.Children.Count} buttons.");
            // Tab, as Windows moves it: a key raised by the window moves nothing.
            cancel?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); await Task.Delay(100); var download = Focused();
            if (download != row.Children[1]) Fail($"Tab does not go to « {WatchNow.JustDownload} »: {On()}.");
            live.State = live.State! with { Percent = 60 }; RenderCurtain(live); await Task.Delay(120);
            if (Focused() != download) Fail($"« {WatchNow.JustDownload} » loses the focus when the text changes: {On()}.");
            await CaptureAsync(output, "24b-watch-now-focused");
            live.Failure = WatchNow.NothingFound; RenderCurtain(live); await Task.Delay(120);
            if (row.Children.Count != 1 || Focused() != row.Children[0]) Fail($"« Watch now » failed: the focus is not on « Back »: {On()}.");
            Press(Key.Escape); await Until(() => !WatchNowOverlay.IsVisible && Focused() == origin, "« Watch now » closed, the focus is not back where it was");

            // « Invite someone… » chosen in the menu of the rail's group: Escape, and the keyboard is on that button again.
            // Its menu says who runs which Mira first (GroupVersions): lines to read, the arrows going straight to what presses.
            ContextMenu? Open() => PresentationSource.CurrentSources.OfType<HwndSource>().SelectMany(x => x.RootVisual is { } root ? Descendants<ContextMenu>(root) : []).FirstOrDefault(x => x.IsOpen);
            string Said() => string.Join(" / ", Open()!.Items.OfType<Separator>().Select(System.Windows.Automation.AutomationProperties.GetName).Where(x => x.Length > 0));
            _group = new("gallery", "Alex's group", ["Sam", "Alex", "Léa"], "Idle"); ShowGroupNav(); UpdateLayout(); GroupNav.Focus();
            foreach (var (sams, said) in new[] { ("0.0.1", $"Alex's group / Alex, {GroupVersions.You}, Mira {JellyfinClient.AppVersion} / Sam, Mira 0.0.1, {L("plus ancienne", "older")} / Léa, Jellyfin Web"),
                ("99.0.0", $"Alex's group / Alex, {GroupVersions.You}, Mira {JellyfinClient.AppVersion}, {L("plus ancienne", "older")} / Sam, Mira 99.0.0 / Léa, Jellyfin Web") })
            {
                _groupApps = [new("Alex", "Mira", JellyfinClient.AppVersion), new("Sam", "Mira", sams), new("Léa", "Jellyfin Web", "10.11.0")];
                GroupNav_Click(this, new()); await Until(() => Open() is not null, "the group's menu does not open"); await Task.Delay(250);
                if (Said() != said) Fail($"the group's menu says « {Said()} » instead of « {said} ».");
                var update = Open()!.Items.OfType<MenuItem>().FirstOrDefault(x => x.Header as string == GroupVersions.Update);
                if (update is null != (sams == "0.0.1")) Fail($"« {GroupVersions.Update} » in the group's menu, Sam's Mira being {sams}: {update is not null}.");
                await CaptureAsync(output, sams == "0.0.1" ? "24b-group-menu" : "24b-group-menu-older", popup: (Open()!, GroupNav.TranslatePoint(new Point(GroupNav.ActualWidth + 8, -200), this)));
                Press(Key.Down); await Task.Delay(100);
                if (Focused() is not MenuItem first || first.Tag as string != (update is null ? "link" : "download")) Fail($"the first arrow in the group's menu goes to {On()}.");
                Press(Key.Escape); await Until(() => Open() is null, "Escape leaves the group's menu open");
            }
            // By the arrows, past « Update Mira », in the menu that is open: the one just closed may still be on its way out.
            GroupNav.Focus(); GroupNav_Click(this, new()); await Until(() => Open() is not null, "the group's menu does not open"); await Task.Delay(250);
            for (var i = 0; i < 4 && (Focused() as MenuItem)?.Tag as string != "link"; i++) { Press(Key.Down); await Task.Delay(100); }
            if ((Focused() as MenuItem)?.Tag as string != "link") Fail($"the arrows do not reach « Invite someone… »: {On()}.");
            Press(Key.Enter);
            await Until(() => InviteOverlay.IsVisible && Focused()?.IsDescendantOf(InviteOverlay) == true, "« Invite someone… » does not open");
            await Task.Delay(500); Press(Key.Escape);
            await Until(() => !InviteOverlay.IsVisible && Focused() == GroupNav, "« Invite someone » closed, the focus is not back on the group's button");
        }
        finally
        {
            _lives.Current?.Lifetime.Cancel(); if (_lives.Current is { } left) _lives.Forget(left);
            WatchNowOverlay.Visibility = InviteOverlay.Visibility = Visibility.Collapsed; _group = null; _groupApps = []; (_client, _demo) = (was, demo); ShowGroupNav();
            _pageGenres.Remove("Movie"); _pageGenresAsked.Remove("Movie"); HideNotice(); RenderDemo(); Width = 1440; Height = 900;
        }
        return $"24b: {chips.Count} genres whole, a reminder never over a screen, « Watch now » and an invitation keep the keyboard's place";
    }
}
