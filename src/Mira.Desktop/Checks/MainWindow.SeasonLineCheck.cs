using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Windows holds a window within its screen (1024 × 768 on GitHub's runners): any size meanwhile, for a page to be
    /// checked at the size it has on a real one.
    /// </summary>
    private async Task AtAnySizeAsync(Func<Task> check)
    {
        static IntPtr Free(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            // WM_GETMINMAXINFO: the greatest size a window may be given (ptMaxTrackSize).
            if (message == 0x24) { Marshal.WriteInt32(l, 32, 8000); Marshal.WriteInt32(l, 36, 8000); }
            return IntPtr.Zero;
        }
        var source = (HwndSource)PresentationSource.FromVisual(this)!; source.AddHook(Free);
        try { await check(); } finally { source.RemoveHook(Free); }
    }
    /// <summary>Everything drawn, and neither the season's episodes (<see cref="Season_Changed"/>) nor a page opened from another (<see cref="ShowDetailsAsync"/>) still rising: their places can be read.</summary>
    private async Task AtRestAsync()
    {
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); UpdateLayout();
        for (var i = 0; i < 100 && new[] { EpisodesPanel, (FrameworkElement)DetailScroll }.Any(x => x.RenderTransform is TranslateTransform { Y: > .05 or < -.05 }); i++) await Task.Delay(20);
    }

    /// <summary>
    /// The line of a series' seasons (« Droit aux épisodes », 2026-12-24) with an anime's list on it, at ogsas's window and at
    /// Mira's smallest: each part at its place and none over another, the ▶ on the season to go on with; nothing moves as
    /// the list and the rights come late, as another season is shown or as the counter is pressed; the list of a season
    /// never stays beside another; its « ⋮ »; the keyboard along it; a season the library lacks, a single season.
    /// </summary>
    private async Task CheckSeasonLineAsync(AnimeStand stand, MediaItem series, AnimeOnTitle linked, List<string> wrong, Func<string, Task> draw)
    {
        MediaItem Episode(int season, int number, bool seen, bool here = true) => new()
        {
            Id = $"line-{season}-{number}", Type = "Episode", SeriesId = series.Id, SeriesName = series.Name, Name = $"Part {number}", ParentIndexNumber = season, IndexNumber = number,
            RunTimeTicks = TimeSpan.FromMinutes(24).Ticks, LocationType = here ? "FileSystem" : "Virtual", PremiereDate = new DateTimeOffset(2025, season, number, 0, 0, 0, TimeSpan.Zero), UserData = new() { Played = seen }
        };
        AnimeOnTitle On(AnimeStatus status, int progress, int score) => linked with { Sites = [linked.Sites![0] with { Title = linked.Sites[0].Title with { Episodes = 24 }, Entry = new(status, progress, score) }] };
        var second = Enumerable.Range(1, 24).Select(x => Episode(2, x, false)).ToList(); var third = Enumerable.Range(1, 12).Select(x => Episode(3, x, x < 8)).ToList();
        async Task Open(List<MediaItem> episodes, MediaItem? next, List<MediaItem> absent)
        {
            _demo = true; await ShowDetailsAsync(series); _demo = false; _subtitleRight = null; _syncExtension = null; _seasonTools = default;
            (_titleMore, _titleMoreKnown) = ((series.Id, false, false, false), series.Id);
            _episodes = episodes; _detailNext = next; _seriesVirtuals = absent; _episodesRead = true; _seasonBusy = true; SeasonSelector.Items.Clear(); _seasonBusy = false;
            FillSeasons(); RenderEpisodes(); await Settled();
        }
        async Task Settled() { await AtRestAsync(); }
        async Task Come(Func<bool> there, string what) { for (var i = 0; i < 100 && !there(); i++) await Task.Delay(20); await Settled(); if (!there()) wrong.Add($"the seasons' line: {what}."); }
        Rect At(FrameworkElement element) => element.TransformToAncestor(EpisodesHead).TransformBounds(new Rect(element.RenderSize));
        Button Pill(int season) => SeasonPills.Children.OfType<Button>().First(x => x.Tag is EpisodePage page && page.Season == season);
        Button? List() => SeasonList.Children.OfType<Button>().FirstOrDefault();
        string Said() => List() is { } list ? AutomationProperties.GetName(list) : "nothing";
        void Wrong(bool bad, string what) { if (bad) wrong.Add($"the seasons' line at {Width:0} × {Height:0}: {what}."); }
        void Placed(string when)
        {
            var (list, counter, more) = (At(List()!), At(SeasonMarkButton), At(SeasonMoreButton)); var edge = EpisodesHead.ActualWidth; var room = SeasonBar.GetRoom(SeasonMarkButton);
            Wrong(Math.Abs(EpisodesHead.ActualHeight - SeasonLine.Height) > .5, $"{EpisodesHead.ActualHeight:0} high {when}");
            Wrong(Math.Abs(more.Right - 11 - edge) > 1, $"« ⋮ » ends at {more.Right:0}, the tiles at {edge:0} {when}");
            // Its dots' margin is 8 at its left.
            Wrong(Math.Abs(more.Left + 8 - SeasonLine.Gap - counter.Right) > 1, $"the counter ends at {counter.Right:0}, « ⋮ » starts at {more.Left:0} {when}");
            Wrong(room < counter.Width - .5, $"the counter is {counter.Width:0} wide in a room of {room:0} {when}");
            // The list's wash goes 10 past its words, on both sides.
            Wrong(Math.Abs(counter.Right - room - SeasonLine.Gap - (list.Right - 10)) > 1, $"the list ends at {list.Right - 10:0}, the counter's room starts at {counter.Right - room:0} {when}");
            Wrong(SeasonStrip.IsVisible && At(SeasonStrip).Right > list.Left + 10 - SeasonLine.Gap + 1, $"the seasons end at {At(SeasonStrip).Right:0}, the list starts at {list.Left + 10:0} {when}");
        }
        (Rect, Rect, Rect) Right() => (At(SeasonList), At(SeasonMarkButton), At(SeasonMoreButton));
        bool Same(Rect a, Rect b) => Math.Abs(a.Right - b.Right) < .6 && Math.Abs(a.Top - b.Top) < .6;

        foreach (var (width, height, name) in new[] { (1347d, 851d, "his"), (960d, 600d, "small") })
        {
            Width = width; Height = height; UpdateLayout(); Wrong(Math.Abs(ActualWidth - width) > 1 || Math.Abs(ActualHeight - height) > 1, $"the window is {ActualWidth:0} × {ActualHeight:0}");
            // The list and the rights late: the counter stays where it is, « ⋮ » has its room from the start.
            var rights = new TaskCompletionSource(); var answer = new TaskCompletionSource();
            stand.RightsLater = rights.Task; stand.TitleLater = answer.Task; stand.Title = On(AnimeStatus.Watching, 5, 0);
            await Open([.. second, .. third], third[7], [Episode(1, 1, false, false), Episode(1, 2, false, false)]);
            Wrong(SeasonMoreButton.Visibility != Visibility.Hidden, $"« ⋮ » is {SeasonMoreButton.Visibility} before Jellyfin said what this account may do");
            var counter = At(SeasonMarkButton); var row = _tiles[0].Picture.TransformToAncestor(DetailBody).Transform(new Point()).Y;
            answer.SetResult(); await Come(() => SeasonList.IsVisible, "the list does not come"); rights.SetResult(); await Come(() => SeasonMoreButton.IsVisible && _seasonTools is { Known: true, Sync: true }, "« ⋮ » does not come");
            Wrong(!Same(counter, At(SeasonMarkButton)) || Math.Abs(_tiles[0].Picture.TransformToAncestor(DetailBody).Transform(new Point()).Y - row) > .5, "the counter or the episodes moved as the list and the rights came");
            Placed("on the season to go on with");
            Wrong(Said() != MyList.Tab + " · " + MyList.Line(stand.Title.Main!), $"a screen reader hears « {Said()} »");
            Wrong(!SeasonPills.Children.OfType<Button>().Where(x => AutomationProperties.GetName(x).EndsWith(EpisodeTiles.PillSaid("", true), StringComparison.Ordinal)).SequenceEqual([Pill(3)]), "the ▶ is not on season 3 alone");
            var shown = Pill(3); var strip = shown.TransformToAncestor(SeasonStrip).TransformBounds(new Rect(shown.RenderSize));
            Wrong(strip.Left < -.5 || strip.Right > SeasonStrip.ActualWidth + .5, $"the season shown is cut: {strip} in {SeasonStrip.ActualWidth:0}");
            SmoothScroll.Jump(DetailScroll, Math.Max(0, EpisodesHead.TranslatePoint(new Point(0, 0), DetailScroll).Y + DetailScroll.VerticalOffset - height * .45)); await draw("title-line-" + name);

            // Another season: the list of this one goes at once, its room stays; the other's comes; back, it is there at once.
            var before = Right(); answer = new(); stand.TitleLater = answer.Task; stand.Title = On(AnimeStatus.Completed, 24, 90);
            Pill(2).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Settled();
            Wrong(SeasonList.Visibility != Visibility.Hidden, $"the list of season 3 stays beside season 2 ({SeasonList.Visibility}: {Said()})");
            answer.SetResult(); await Come(() => SeasonList.IsVisible && Said().Contains(AnimeRules.Name(AnimeStatus.Completed), StringComparison.Ordinal), "the list of season 2 does not come");
            Placed("on a season not watched here"); await draw("title-line-" + name + "-other");
            stand.Asked.Clear(); Pill(3).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Settled();
            Wrong(!SeasonList.IsVisible || !Said().Contains(AnimeRules.Name(AnimeStatus.Watching), StringComparison.Ordinal) || stand.Asked.Any(x => x.Contains("/lists/title/", StringComparison.Ordinal)), $"season 3 shown again says « {Said()} », asked {stand.Asked.Count} times");
            Wrong(!Same(before.Item2, At(SeasonMarkButton)) || !Same(before.Item3, At(SeasonMoreButton)), "the counter or « ⋮ » moved from a season to another");
            Pill(2).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Settled();

            // The counter pressed: « 24 episodes », then « All 24 watched », and nothing beside it moves.
            before = Right(); foreach (var episode in second) episode.UserData.Played = true; RenderEpisodes(); await Settled();
            Wrong(!Same(before.Item1, At(SeasonList)) || !Same(before.Item2, At(SeasonMarkButton)) || !Same(before.Item3, At(SeasonMoreButton)), $"a press on the counter moves the line: {before} then {Right()}");
            foreach (var episode in second) episode.UserData.Played = false; RenderEpisodes(); await Settled();

            // Along it by the keyboard: the season, the list, the counter, « ⋮ », then the episodes; ↓ to those under it.
            Control[] stops = [Pill(2), List()!, SeasonMarkButton, SeasonMoreButton]; stops[0].Focus();
            for (var i = 0; i < stops.Length; i++)
            {
                Wrong(!ReferenceEquals(FocusManager.GetFocusedElement(this), stops[i]), $"Tab, press {i}: the keyboard is on {FocusManager.GetFocusedElement(this)}");
                (FocusManager.GetFocusedElement(this) as UIElement)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            }
            var tiles = _tiles.Select(x => x.Tile).ToList();
            Wrong(!ReferenceEquals(FocusManager.GetFocusedElement(this), tiles[0]), $"Tab from « ⋮ » does not go to the first episode: {FocusManager.GetFocusedElement(this)}");
            foreach (var (from, to) in new[] { (stops[0], tiles[0]), (stops[2], tiles[EpisodeTiles.Columns(EpisodesPanel.ActualWidth) - 1]) })
            {
                from.Focus(); from.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this)!, 0, Key.Down) { RoutedEvent = PreviewKeyDownEvent });
                Wrong(!ReferenceEquals(FocusManager.GetFocusedElement(this), to), $"↓ from {AutomationProperties.GetName(from)} goes to {FocusManager.GetFocusedElement(this)}");
            }
            // On the couch: from a season to the next, then the list; from the list, back to the season shown.
            foreach (var (from, way, to) in new (Control, CardGrid.Direction, Control)[] { (Pill(2), CardGrid.Direction.Left, Pill(1)), (Pill(2), CardGrid.Direction.Right, Pill(3)), (Pill(3), CardGrid.Direction.Right, List()!), (List()!, CardGrid.Direction.Left, Pill(2)) })
            {
                from.Focus(); from.BringIntoView(); await Settled();
                // Its outline, 3 px outside it, whole in the line, which cuts what it scrolls.
                if (from is Button { Tag: EpisodePage } pill && Descendants<ScrollViewer>(SeasonStrip).First() is var line && pill.TransformToAncestor(line).TransformBounds(new Rect(pill.RenderSize)) is var ringed)
                    Wrong(ringed.Top < 3 || ringed.Bottom > line.ActualHeight - 3 || ringed.Left < 3 || ringed.Right > line.ActualWidth - 3, $"the outline of {AutomationProperties.GetName(pill)} is cut: {ringed} in {line.ActualWidth:0} × {line.ActualHeight:0}");
                Move(way);
                Wrong(!ReferenceEquals(FocusManager.GetFocusedElement(this), to), $"on the couch, {way} from {AutomationProperties.GetName(from)} goes to {(FocusManager.GetFocusedElement(this) is DependencyObject on ? AutomationProperties.GetName(on) : "nothing")}");
            }
            Keyboard.ClearFocus();
        }

        // Its « ⋮ »: what it is about, its sync, its subtitles.
        Width = 1347; Height = 851; UpdateLayout();
        var said = SeasonMenu()?.Items.Cast<Control>().Select(x => x is MenuItem item ? item.Header as string : AutomationProperties.GetName(x)).ToList() ?? [];
        if (!said.SequenceEqual([EpisodeTiles.SeasonFacts(_episodes, SeasonOnPage!, null), SeasonSubtitleSync.Heading(2), SeasonSubtitles.ButtonName(2)])) wrong.Add("the season's « ⋮ » holds " + string.Join(" | ", said));
        // The words too long for the smallest window are cut, whole in their bubble; never the counter.
        Width = 960; Height = 600; stand.Title = linked with { State = AnimeOnTitle.Unsure, Sites = null }; stand.TitleLater = Task.CompletedTask;
        await ShowAnimeLineAsync(); await Come(() => Said() == AnimeText.Which(2), "the season Mira cannot tell does not ask"); Placed("on a season Mira cannot tell"); await draw("title-line-unsure");
        // Not on the list: added from here.
        stand.Title = linked with { Sites = [linked.Sites![0] with { Entry = null }] }; await ShowAnimeLineAsync(); await Come(() => Said().StartsWith(AnimeText.AddToMyList, StringComparison.Ordinal), "an anime on no list does not offer to add it");
        Placed("on an anime to add"); await draw("title-line-add");

        // A season the library lacks: nothing of a season at the right.
        Pill(1).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Settled();
        Wrong(SeasonList.IsVisible || SeasonMarkButton.IsVisible || SeasonMoreButton.IsVisible, "a season the library lacks has a list, a counter or a « ⋮ »"); await draw("title-line-absent");
        // A single season: its title in place of the pills.
        stand.Title = On(AnimeStatus.Watching, 7, 80); await Open(third, third[7], []); await Come(() => SeasonList.IsVisible, "the list of a single season does not come");
        Wrong(SeasonStrip.IsVisible || !EpisodeHeading.IsVisible || EpisodeHeading.Text != EpisodeTiles.Heading(7, 12), $"a single season's title is « {EpisodeHeading.Text} »"); Placed("on a single season"); await draw("title-line-single");
        Width = 1440; Height = 900;
    }
}
