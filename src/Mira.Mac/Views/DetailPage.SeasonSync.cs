using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

// « Sync the season », as on Windows (MainWindow.SeasonSync.cs, ogsas 2026-12-18): the button beside the season's
// subtitles opens a menu under it with each episode and what an earlier run kept for it; « Sync 12 episodes » asks Mira's
// extension to sync each of their subtitle tracks and keep the answer on Jellyfin (SeasonSubtitleSync of Core); every
// player then applies it (PlayerPage.SubtitleSync.cs). In the background (ogsas, 2026-12-20, maquette A « Le cercle »):
// the menu closes as any other while it runs, the run kept by the window (MainWindow.SeasonSync.cs); a circle turns around
// the button while its season syncs.
public sealed partial class DetailPage
{
    private readonly Button _seasonSync = new() { Classes = { "icon" }, IsVisible = false, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, Content = new Grid { Children = { new Icon("wave", 18) } } };
    private static (JellyfinClient Client, Task<bool?> Has)? _syncExtension;
    private bool _syncWired;

    /// <summary>The series shown (the window's « See » and rail come back to it).</summary>
    internal string ItemId => _item.Id;

    /// <summary>Beside the season's subtitles (shown already), once this server's extension is there.</summary>
    private async Task ShowSeasonSyncAsync(Session session, int season)
    {
        if (!_syncWired) { _syncWired = true; _seasonSync.Click += (_, _) => _ = OpenSeasonSyncAsync(); }
        var name = SeasonSubtitleSync.ButtonName(season);
        ToolTip.SetTip(_seasonSync, name); Avalonia.Automation.AutomationProperties.SetName(_seasonSync, name);
        if (_syncExtension is not { } known || known.Client != session.Client || known.Has.IsFaulted) _syncExtension = (session.Client, session.Client.HasExtensionAsync(session.Lifetime));
        bool? has;
        try { has = await _syncExtension.Value.Has; }
        catch (Exception ex) when (Errors.Expected(ex)) { _syncExtension = null; return; }
        if (has == true && Shell.Session == session && _seasonSubtitles.IsVisible && (_seasons.SelectedItem as ComboBoxItem)?.Tag is EpisodePage { Absent: false } shown && shown.Season == season)
            _seasonSync.IsVisible = true;
        ShowSeasonSyncProgress();
    }

    /// <summary>The button turns while the season shown syncs; a still circle while it waits its turn.</summary>
    internal void ShowSeasonSyncProgress()
    {
        var shown = (_seasons.SelectedItem as ComboBoxItem)?.Tag is EpisodePage { Absent: false } page ? Shell.MySeasonSyncs().FirstOrDefault(x => x.Is(_item.Id, page.Season)) : null;
        if (_seasonSync.Content is Grid grid) MainWindow.Turning(grid, shown is null ? null : 36, still: shown is { Running: false });
        var name = ToolTip.GetTip(_seasonSync) as string ?? "";
        Avalonia.Automation.AutomationProperties.SetName(_seasonSync, shown is null ? name
            : name + " · " + (shown.Running ? SeasonSubtitleSync.Running(shown) : Shell.FirstSeasonSync is { } first ? SeasonSubtitleSync.Waiting(first) : ""));
    }

    /// <summary>The run's season shown, then its menu, once its button is there (the rail, the notice's « See »); false: not yet.</summary>
    internal bool ShowSeasonSyncOf(SeasonSyncRun run)
    {
        var item = _seasons.Items.OfType<ComboBoxItem>().FirstOrDefault(x => x.Tag is EpisodePage { Absent: false } page && page.Season == run.Season);
        if (item is null) return false;
        if (!ReferenceEquals(_seasons.SelectedItem, item)) { _seasons.SelectedItem = item; return false; }
        if (!_seasonSync.IsEffectivelyVisible) return false;
        // The button with room under it for its menu.
        _seasonSync.BringIntoView(new Rect(0, 0, _seasonSync.Bounds.Width, 560));
        Avalonia.Threading.Dispatcher.UIThread.Post(() => OpenSeasonSyncMenu(run), Avalonia.Threading.DispatcherPriority.Loaded);
        return true;
    }

    private async Task OpenSeasonSyncAsync()
    {
        if ((_seasons.SelectedItem as ComboBoxItem)?.Tag is not EpisodePage { Absent: false } page || Shell.Session is not { } session) return;
        // Going, waiting or just over: its menu as it is now.
        if (Shell.KnownSeasonSync(_item.Id, page.Season) is { } known) { OpenSeasonSyncMenu(known); return; }
        var episodes = SeasonEpisodes(page.Season).ToList();
        if (episodes.Count == 0) return;
        IReadOnlyDictionary<string, IReadOnlyList<KeptSubtitleSync>>? kept;
        try { kept = await session.Client.KeptSubtitleSyncAsync([.. episodes.Select(x => x.Id)], session.Lifetime); }
        catch (Exception ex) when (Errors.Expected(ex)) { Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); return; }
        if (kept is null) { Shell.Notice(SubtitleSyncText.NeedsExtension, tone: NoticeTone.Error); return; }
        if (Shell.Session != session || (_seasons.SelectedItem as ComboBoxItem)?.Tag is not EpisodePage { } still || still.Season != page.Season) return;
        if (Shell.KnownSeasonSync(_item.Id, page.Season) is { } started) { OpenSeasonSyncMenu(started); return; }
        // What an earlier run kept: those episodes are left out, unless all of them are (then all again).
        var states = episodes.ToDictionary(x => x.Id, x => Shell.SeasonSyncBefore(x.Id, kept.GetValueOrDefault(x.Id)));
        var todo = episodes.Where(x => states[x.Id] is null).ToList();
        if (todo.Count == 0) todo = [.. episodes];
        OpenSeasonSyncMenu(new SeasonSyncRun(session.Client, _item, page.Season, episodes, states, todo));
    }

    private void OpenSeasonSyncMenu(SeasonSyncRun run)
    {
        if (Shell.Session is not { } session || !ReferenceEquals(session.Client, run.Client)) return;
        _packFlyout?.Close();
        var anchor = _seasonSync;
        var body = new Border { Width = MissingMenuWidth };
        var flyout = new Flyout { Placement = PlacementMode.Custom, ShowMode = FlyoutShowMode.Standard, Content = body };
        flyout.CustomPopupPlacementCallback = placement => PlaceMissingMenu(anchor, placement);
        FitMissingMenu(anchor, body);
        body.KeyDown += (_, e) => { if (e.Key == Key.Escape) { flyout.Hide(); e.Handled = true; anchor.Focus(); } };
        // The run goes on without it: a click beside it or Mira gone closes it, as any menu.
        FlyoutPark? park = null;
        park = new FlyoutPark(flyout, anchor, keep: () => false, hold: () => false, ended: () => { if (ReferenceEquals(_packFlyout, park)) _packFlyout = null; });
        var queued = Shell.SeasonSyncQueued(run);

        var lead = new TextBlock { FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        var keeps = new TextBlock { Text = SeasonSubtitleSync.Background, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var goLabel = new TextBlock { FontSize = 14, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
        var go = new Button { Classes = { "primary" }, Height = 42, Padding = new Thickness(20, 0), CornerRadius = new CornerRadius(21), VerticalContentAlignment = VerticalAlignment.Center, Content = goLabel };
        var cancel = new Button { Classes = { "quiet" }, Content = SeasonSubtitles.Cancel, Height = 42, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
        var result = new TextBlock { FontSize = 13, LineHeight = 19, TextWrapping = TextWrapping.Wrap, Foreground = Ui.TextSecondary, IsVisible = false, Margin = new Thickness(16, 12, 16, 0) };
        var bar = new ProgressBar { Height = 4, MinHeight = 4, Minimum = 0, IsVisible = false, Margin = new Thickness(16, 12, 16, 0) };

        var list = new StackPanel();
        var said = new Dictionary<string, (DockPanel Row, StackPanel Box, TextBlock State)>();
        foreach (var episode in run.Episodes)
        {
            var code = new TextBlock { Width = 52, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Ink, Text = $"E{episode.IndexNumber:00}" };
            var state = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            var box = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Children = { state } };
            var name = new TextBlock { Text = episode.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Ui.TextSecondary };
            DockPanel.SetDock(code, Dock.Left); DockPanel.SetDock(box, Dock.Right);
            var row = new DockPanel { Margin = new Thickness(16, 0, 16, 0), MinHeight = 36, Children = { code, box, name } };
            said[episode.Id] = (row, box, state);
            list.Children.Add(row);
        }
        void Show(MediaItem episode, EpisodeSyncState? state)
        {
            var (row, box, line) = said[episode.Id];
            var text = state is { } known ? SeasonSubtitleSync.State(known) : "";
            line.Text = text;
            line.Foreground = state is { } shown ? SeasonSubtitleSync.Tone(shown) switch { "Success" => Ui.Success, "Warning" => Ui.Warning, "Text" => Ui.Ink, _ => Ui.Muted } : Ui.Muted;
            // The episode read now: its own small circle before « Listening… ».
            var listening = state == EpisodeSyncState.Listening;
            if (listening != box.Children.Count > 1)
            {
                if (listening) box.Children.Insert(0, new Border { Width = 14, Height = 14, Margin = new Thickness(0, 0, 8, 0), Child = PlayerPage.Spinner(14, 1.6) });
                else box.Children.RemoveAt(0);
            }
            Avalonia.Automation.AutomationProperties.SetName(row, $"E{episode.IndexNumber:00} · {episode.Name}{(text.Length > 0 ? " · " + text : "")}");
        }
        var note = new TextBlock { Text = SeasonSubtitleSync.Note, FontSize = 12, Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
        var buttons = Ui.Row(0, cancel, go); DockPanel.SetDock(buttons, Dock.Right);
        var foot = new DockPanel { Margin = new Thickness(16, 12, 8, 4), Children = { buttons, note } };
        // The list takes what is left: the foot (Stop, Close, Done) always shows, however short the room under the button
        // (seen on Windows' Dell, 2026-12-20: opened from the rail, the buttons were cut off).
        var head = new StackPanel { Margin = new Thickness(16, 4, 16, 12), Children = { new TextBlock { Text = SeasonSubtitleSync.Heading(run.Season), FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Ui.Ink, TextTrimming = TextTrimming.CharacterEllipsis }, lead, keeps } };
        var rule = new Border { Height = 1, Background = Ui.MenuLine, Margin = new Thickness(8, 12, 8, 0) };
        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
        foreach (var below in new Control[] { foot, rule, result, bar }) { DockPanel.SetDock(below, Dock.Bottom); root.Children.Add(below); }
        root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 360, Margin = new Thickness(0, 0, 0, 4) });
        body.Child = root;

        var stopping = false; MediaItem? followed = null; var ended = false;
        void Render()
        {
            foreach (var episode in run.Episodes) Show(episode, run.States.GetValueOrDefault(episode.Id));
            if (run.Finished)
            {
                lead.Text = SeasonSubtitleSync.Lead(run.States.Count(x => x.Value is EpisodeSyncState.Synced or EpisodeSyncState.AlreadyRight));
                var failure = run.Error is { } error ? MainWindow.SeasonSyncFailure(error) : null;
                result.Text = string.Join("\n", new[] { SeasonSubtitleSync.Result(run.Outcome), run.Stopped ? SeasonSubtitleSync.Stopped : null, failure }.Where(x => !string.IsNullOrEmpty(x)));
                result.Foreground = failure is null ? Ui.TextSecondary : Ui.Danger;
                keeps.IsVisible = bar.IsVisible = false; result.IsVisible = true; note.Opacity = 0;
                cancel.IsVisible = false; goLabel.Text = SeasonSubtitles.Done; go.IsEnabled = true;
                // Its end shown here: no notice, nothing left to see.
                run.Seen = true; Shell.SeasonSyncSeen(run);
                if (!ended) { ended = true; if (cancel.IsFocused || go.IsFocused) go.Focus(); }
                return;
            }
            if (!queued)
            {
                // Every episode kept already: all of them again.
                var again = run.Todo.Count == run.Episodes.Count && run.Episodes.All(x => run.States.GetValueOrDefault(x.Id) is not null);
                lead.Text = SeasonSubtitleSync.Lead(again ? run.Episodes.Count : run.Episodes.Count - run.Todo.Count); goLabel.Text = SeasonSubtitleSync.Go(again ? 0 : run.Todo.Count);
                return;
            }
            lead.Text = run.Running && run.Of > 0 ? run.Again ? SeasonSubtitleSync.Retrying(run.Place, run.Of) : SeasonSubtitleSync.Working(run.Place, run.Of)
                : Shell.FirstSeasonSync is { } first && !ReferenceEquals(first, run) ? SeasonSubtitleSync.Waiting(first) : "";
            keeps.IsVisible = true;
            goLabel.Text = SeasonSubtitleSync.Close; cancel.Content = SeasonSubtitleSync.Stop; cancel.IsEnabled = !stopping;
            bar.IsVisible = run.Running;
            if (run.Running) { bar.Maximum = Math.Max(1, run.Of); bar.Value = run.Current is null ? run.Place : run.Place - 1; }
            if (run.Current is { } now && !ReferenceEquals(now, followed)) { followed = now; said[now.Id].Row.BringIntoView(); }
        }
        void Changed(SeasonSyncRun _) => Render();
        run.Changed += Changed; Shell.SeasonSyncShown = run;
        flyout.Closed += (_, _) => { run.Changed -= Changed; if (ReferenceEquals(Shell.SeasonSyncShown, run)) Shell.SeasonSyncShown = null; };

        cancel.Click += (_, _) =>
        {
            if (!queued) { flyout.Hide(); return; }
            stopping = true; cancel.IsEnabled = false; run.Stop();
        };
        go.Click += (_, _) =>
        {
            if (queued || run.Finished) { flyout.Hide(); anchor.Focus(); return; }
            queued = true;
            Shell.StartSeasonSync(run, session);
            Render();
        };
        Render();
        _packFlyout = park;
        flyout.ShowAt(anchor);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => go.Focus(), Avalonia.Threading.DispatcherPriority.Input);
    }
}
