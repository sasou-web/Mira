using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// « Sync the season » (ogsas, 2026-12-18: « so I don't have to press Sync on every episode »): the button beside the
// season's subtitles opens a window under it with each episode and what an earlier run kept for it; « Sync 12
// episodes » asks Mira's extension to sync each of their subtitle tracks and keep the answer on Jellyfin
// (SeasonSubtitleSync of Core), one episode after the other, each line saying how it went; every player then applies it
// (MainWindow.PlayerSubtitleSync.cs). For an account allowed to manage subtitles, on a server whose extension keeps them.
// In the background (ogsas, 2026-12-20, maquette A « Le cercle »): the window closes as any menu while it runs
// (SeasonSyncQueue of Core, one season at a time, the next waiting its turn); a circle turns around the button and at the
// foot of the rail on every page, which brings back to the season and its window; the end said by a notice with « See »
// when its window is closed. « Stop » ends it after nothing more than the track being read.
public partial class MainWindow
{
    private readonly SeasonSyncQueue _seasonSyncs = new();
    private bool _seasonSyncsWired;
    /// <summary>Runs over while their window was closed, until « See » or that window shows their end.</summary>
    private readonly List<SeasonSyncRun> _seasonSyncsDone = [];
    /// <summary>The run the open window follows.</summary>
    private SeasonSyncRun? _seasonSyncShown;

    /// <summary>Beside the season's subtitles (shown already), once this server's extension is there.</summary>
    private async Task ShowSeasonSyncAsync(JellyfinClient client, int season)
    {
        var name = SeasonSubtitleSync.ButtonName(season);
        SeasonSyncButton.ToolTip = name; AutomationProperties.SetName(SeasonSyncButton, name);
        if (_syncExtension is not { } known || known.Client != client || known.Has.IsFaulted) _syncExtension = (client, client.HasExtensionAsync(_connectionLifetime.Token));
        bool? has;
        try { has = await _syncExtension.Value.Has; }
        catch (Exception e) when (IsExpected(e)) { _syncExtension = null; return; }
        if (has == true && client == _client && SeasonSubtitlesButton.Visibility == Visibility.Visible
            && (SeasonSelector.SelectedItem as ComboBoxItem)?.Tag is EpisodePage { Absent: false } shown && shown.Season == season)
            SeasonSyncButton.Visibility = Visibility.Visible;
        ShowSeasonSyncProgress();
    }

    private async void SeasonSync_Click(object sender, RoutedEventArgs e)
    {
        if ((SeasonSelector.SelectedItem as ComboBoxItem)?.Tag is not EpisodePage { Absent: false } page || _detail is not { Type: "Series" } series || _client is not { } client) return;
        // Going, waiting or just over: its window as it is now.
        if (KnownSeasonSync(client, series.Id, page.Season) is { } known) { OpenSeasonSyncPopup(known); return; }
        var episodes = SeasonEpisodes(page.Season).ToList();
        if (episodes.Count == 0) return;
        IReadOnlyDictionary<string, IReadOnlyList<KeptSubtitleSync>>? kept;
        try { kept = await client.KeptSubtitleSyncAsync([.. episodes.Select(x => x.Id)], _connectionLifetime.Token); }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); return; }
        if (kept is null) { SetError(SubtitleSyncText.NeedsExtension); return; }
        if (_detail?.Id != series.Id || client != _client) return;
        // Started meanwhile (the rail, another click): that one.
        if (KnownSeasonSync(client, series.Id, page.Season) is { } started) { OpenSeasonSyncPopup(started); return; }
        // What an earlier run kept: those episodes are left out, unless all of them are (then all again).
        var states = episodes.ToDictionary(x => x.Id, x => SeasonSubtitleSync.FromKept(kept.GetValueOrDefault(x.Id)));
        var todo = episodes.Where(x => states[x.Id] is null).ToList();
        if (todo.Count == 0) todo = [.. episodes];
        OpenSeasonSyncPopup(new SeasonSyncRun(client, series, page.Season, episodes, states, todo));
    }

    private SeasonSyncRun? KnownSeasonSync(JellyfinClient client, string seriesId, int season) =>
        _seasonSyncs.Find(seriesId, season) is { } run && ReferenceEquals(run.Client, client) ? run
        : _seasonSyncsDone.LastOrDefault(x => x.Is(seriesId, season) && ReferenceEquals(x.Client, client));

    private void OpenSeasonSyncPopup(SeasonSyncRun run)
    {
        var anchor = SeasonSyncButton;
        var body = new Squircle { Style = (Style)FindResource("PopoverWindow"), Width = MissingMenuWidth };
        var popup = SeasonPopover(anchor, body, () => false);
        var queued = _seasonSyncs.Runs.Contains(run);

        var lead = new TextBlock { FontSize = 13, Foreground = Palette.Get("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        var keeps = new TextBlock { Text = SeasonSubtitleSync.Background, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("TextBody"), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var go = new Button { Style = (Style)FindResource("Primary"), Height = 42, Padding = new Thickness(20, 0, 20, 0) };
        var cancel = new Button { Style = (Style)FindResource("Quiet"), Content = SeasonSubtitles.Cancel, Height = 42, Margin = new Thickness(0, 0, 8, 0) };
        var result = new TextBlock { FontSize = 13, LineHeight = 19, TextWrapping = TextWrapping.Wrap, Foreground = Palette.Get("TextSecondary"), Visibility = Visibility.Collapsed, Margin = new Thickness(16, 12, 16, 0) };
        var bar = new ProgressBar { Height = 4, Minimum = 0, Visibility = Visibility.Collapsed, Margin = new Thickness(16, 12, 16, 0) };

        // The list takes what is left: the foot (Stop, Close, Done) always shows, however short the room under the button
        // (Dell, 2026-12-20: opened from the rail, 380 px, the list ended at E08 and the buttons were cut off).
        var root = new DockPanel { LastChildFill = true };
        var head = new StackPanel { Margin = new Thickness(16, 4, 16, 12) };
        head.Children.Add(new TextBlock { Text = SeasonSubtitleSync.Heading(run.Season), FontSize = 16, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis });
        head.Children.Add(lead); head.Children.Add(keeps);
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
        var list = new StackPanel();
        var said = new Dictionary<string, (DockPanel Row, StackPanel Box, TextBlock Text)>();
        foreach (var episode in run.Episodes)
        {
            var row = new DockPanel { Margin = new Thickness(16, 0, 16, 0), MinHeight = 36 };
            var code = new TextBlock { Width = 52, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Text = $"E{episode.IndexNumber:00}" };
            DockPanel.SetDock(code, Dock.Left); row.Children.Add(code);
            var box = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            var state = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            box.Children.Add(state);
            DockPanel.SetDock(box, Dock.Right); row.Children.Add(box);
            row.Children.Add(new TextBlock { Text = episode.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Palette.Get("TextSecondary") });
            said[episode.Id] = (row, box, state);
            list.Children.Add(row);
        }
        void Show(MediaItem episode, EpisodeSyncState? state)
        {
            var (row, box, line) = said[episode.Id];
            var text = state is { } known ? SeasonSubtitleSync.State(known) : "";
            line.Text = text; line.Foreground = Palette.Get(state is { } shown ? SeasonSubtitleSync.Tone(shown) : "Muted");
            // The episode read now: its own small circle before « Listening… ».
            var listening = state == EpisodeSyncState.Listening;
            if (listening != box.Children.Count > 1)
            {
                if (listening) box.Children.Insert(0, new Border { Width = 14, Height = 14, Margin = new Thickness(0, 0, 8, 0), Child = Spinner(14, 1.6) });
                else box.Children.RemoveAt(0);
            }
            AutomationProperties.SetName(row, $"E{episode.IndexNumber:00} · {episode.Name}{(text.Length > 0 ? " · " + text : "")}");
        }
        var scroller = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 360, Margin = new Thickness(0, 0, 0, 4) };
        var rule = new Border { Style = (Style)FindResource("PlayerMenuRule"), Margin = new Thickness(8, 12, 8, 0) };
        var foot = new DockPanel { Margin = new Thickness(16, 12, 8, 4), LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(buttons, Dock.Right);
        buttons.Children.Add(cancel); buttons.Children.Add(go); foot.Children.Add(buttons);
        var note = new TextBlock { Text = SeasonSubtitleSync.Note, FontSize = 12, Foreground = Palette.Get("Muted"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
        foot.Children.Add(note);
        foreach (var below in new FrameworkElement[] { foot, rule, result, bar }) { DockPanel.SetDock(below, Dock.Bottom); root.Children.Add(below); }
        root.Children.Add(scroller);
        body.Child = root;

        var stopping = false; MediaItem? followed = null; var ended = false;
        void Render()
        {
            foreach (var episode in run.Episodes) Show(episode, run.States.GetValueOrDefault(episode.Id));
            if (run.Finished)
            {
                lead.Text = SeasonSubtitleSync.Lead(run.States.Count(x => x.Value is EpisodeSyncState.Synced or EpisodeSyncState.AlreadyRight));
                var failure = run.Error is { } error ? SeasonSyncFailure(error) : null;
                result.Text = string.Join("\n", new[] { SeasonSubtitleSync.Result(run.Outcome), run.Stopped ? SeasonSubtitleSync.Stopped : null, failure }.Where(x => !string.IsNullOrEmpty(x)));
                result.Foreground = Palette.Get(failure is null ? "TextSecondary" : "Danger");
                keeps.Visibility = bar.Visibility = Visibility.Collapsed; result.Visibility = Visibility.Visible; note.Visibility = Visibility.Hidden;
                cancel.Visibility = Visibility.Collapsed; go.Content = SeasonSubtitles.Done; go.IsEnabled = true;
                // Its end shown here: no notice, nothing left to see.
                run.Seen = true; _seasonSyncsDone.Remove(run);
                if (!ended) { ended = true; if (go.IsKeyboardFocusWithin || cancel.IsKeyboardFocusWithin || popup.IsKeyboardFocusWithin) go.Focus(); Accessible.Say(result); }
                return;
            }
            if (!queued)
            {
                // Every episode kept already: all of them again.
                var again = run.Todo.Count == run.Episodes.Count && run.Episodes.All(x => run.States.GetValueOrDefault(x.Id) is not null);
                lead.Text = SeasonSubtitleSync.Lead(again ? run.Episodes.Count : run.Episodes.Count - run.Todo.Count); go.Content = SeasonSubtitleSync.Go(again ? 0 : run.Todo.Count);
                return;
            }
            lead.Text = run.Running && run.Of > 0 ? run.Again ? SeasonSubtitleSync.Retrying(run.Place, run.Of) : SeasonSubtitleSync.Working(run.Place, run.Of)
                : _seasonSyncs.Runs.FirstOrDefault() is { } first && !ReferenceEquals(first, run) ? SeasonSubtitleSync.Waiting(first) : "";
            keeps.Visibility = Visibility.Visible;
            go.Content = SeasonSubtitleSync.Close; cancel.Content = SeasonSubtitleSync.Stop; cancel.IsEnabled = !stopping;
            bar.Visibility = run.Running ? Visibility.Visible : Visibility.Collapsed;
            if (run.Running) { bar.Maximum = Math.Max(1, run.Of); bar.Value = run.Current is null ? run.Place : run.Place - 1; }
            if (run.Current is { } now && !ReferenceEquals(now, followed)) { followed = now; said[now.Id].Row.BringIntoView(); }
        }
        void Changed(SeasonSyncRun _) => Render();
        run.Changed += Changed; _seasonSyncShown = run;
        popup.Closed += (_, _) => { run.Changed -= Changed; if (ReferenceEquals(_seasonSyncShown, run)) _seasonSyncShown = null; };

        cancel.Click += (_, _) =>
        {
            if (!queued) { popup.IsOpen = false; return; }
            stopping = true; cancel.IsEnabled = false; run.Stop();
        };
        go.Click += (_, _) =>
        {
            if (queued || run.Finished) { popup.IsOpen = false; anchor.Focus(); return; }
            queued = true;
            StartSeasonSync(run);
            Render();
        };
        Render();
        popup.IsOpen = true;
        Dispatcher.BeginInvoke(() => go.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void StartSeasonSync(SeasonSyncRun run)
    {
        if (!_seasonSyncsWired)
        {
            _seasonSyncsWired = true;
            _seasonSyncs.Changed += _ => ShowSeasonSyncProgress();
            _seasonSyncs.Ended += SeasonSyncEnded;
        }
        _seasonSyncsDone.RemoveAll(x => x.Is(run.Series.Id, run.Season));
        _seasonSyncs.Add(run, _connectionLifetime.Token);
    }

    private void SeasonSyncEnded(SeasonSyncRun run)
    {
        ShowSeasonSyncProgress();
        // Its window open, or another account now, or stopped on purpose: nothing more to say.
        if (run.Seen || ReferenceEquals(_seasonSyncShown, run) || !ReferenceEquals(run.Client, _client) || run.Stopped && run.Error is null) return;
        if (run.Error is { } error) { SetError(SeasonSubtitleSync.Where(run.Series.Name, run.Season) + L(" : ", ": ") + SeasonSyncFailure(error)); return; }
        _seasonSyncsDone.Add(run);
        SetNotice(SeasonSubtitleSync.Finished(run), SeasonSubtitleSync.See, () => _ = SeeSeasonSyncAsync(run), sticky: false, tone: SeasonSubtitleSync.WentWell(run.Outcome) ? NoticeTone.Done : NoticeTone.Info);
    }

    private string SeasonSyncFailure(Exception error) => error is HttpRequestException { StatusCode: HttpStatusCode.Forbidden } ? SubtitleSyncText.Refused : Friendly(error);

    /// <summary>Another account, signed out: every run stopped (what is done stays kept on Jellyfin).</summary>
    private void StopSeasonSyncs() { _seasonSyncs.StopAll(); _seasonSyncsDone.Clear(); ShowSeasonSyncProgress(); }

    /// <summary>The circle at the foot of the rail and around the season's button, while a run of this account goes or waits.</summary>
    private void ShowSeasonSyncProgress()
    {
        var mine = _seasonSyncs.Runs.Where(x => ReferenceEquals(x.Client, _client)).ToList();
        var going = mine.FirstOrDefault(x => x.Running) ?? mine.FirstOrDefault();
        if (going is null) { SeasonSyncNav.Visibility = Visibility.Collapsed; Turning(SeasonSyncNavBody, null); }
        else
        {
            var text = SeasonSubtitleSync.Running(going);
            SeasonSyncNav.ToolTip = text; AutomationProperties.SetName(SeasonSyncNav, text);
            SeasonSyncNav.Visibility = Visibility.Visible; Turning(SeasonSyncNavBody, 40);
        }
        // The button turns for the season shown, if it syncs; a still circle while it waits its turn.
        var shown = _detail is { Type: "Series" } series && (SeasonSelector.SelectedItem as ComboBoxItem)?.Tag is EpisodePage { Absent: false } page
            ? mine.FirstOrDefault(x => x.Is(series.Id, page.Season)) : null;
        if (SeasonSyncButton.Content is not Grid grid) { var icon = (UIElement)SeasonSyncButton.Content; SeasonSyncButton.Content = null; SeasonSyncButton.Content = grid = new Grid { Children = { icon } }; }
        Turning(grid, shown is null ? null : 36, still: shown is { Running: false });
        var name = (SeasonSyncButton.ToolTip as string) ?? "";
        AutomationProperties.SetName(SeasonSyncButton, shown is null ? name : name + " · " + (shown.Running ? SeasonSubtitleSync.Running(shown) : SeasonSubtitleSync.Waiting(mine[0])));
    }

    /// <summary>A turning circle (or a still one) around an icon's grid; null takes it away.</summary>
    private static void Turning(Grid grid, double? size, bool still = false)
    {
        var current = grid.Children.Count > 1 ? grid.Children[1] as FrameworkElement : null;
        var wanted = size is null ? null : (still ? "still" : "turning") + size;
        if ((string?)current?.Tag == wanted) return;
        if (current is not null) grid.Children.Remove(current);
        if (size is not { } diameter) return;
        FrameworkElement circle = still ? new Ellipse { Width = diameter, Height = diameter, Stroke = Brushes.White, StrokeThickness = 2, StrokeDashArray = [1.5, 2], Opacity = .45, IsHitTestVisible = false } : Spinner(diameter, 2);
        // Around the icon, without making the button any bigger.
        var icon = (grid.Children[0] as FrameworkElement)?.Width is > 0 and var width ? width : 18;
        circle.Tag = wanted; circle.Margin = new Thickness(-(diameter - icon) / 2);
        grid.Children.Add(circle);
    }

    private void SeasonSyncNav_Click(object sender, RoutedEventArgs e)
    {
        var mine = _seasonSyncs.Runs.Where(x => ReferenceEquals(x.Client, _client)).ToList();
        if ((mine.FirstOrDefault(x => x.Running) ?? mine.FirstOrDefault()) is { } run) _ = SeeSeasonSyncAsync(run);
    }

    /// <summary>The run's series, its season, then its window (the rail's circle, the notice's « See »).</summary>
    private async Task SeeSeasonSyncAsync(SeasonSyncRun run)
    {
        if (!ReferenceEquals(run.Client, _client)) return;
        if (_playing && !_miniPlayer) return;
        if (!(DetailOverlay.Visibility == Visibility.Visible && _detail?.Id == run.Series.Id)) await ShowDetailsAsync(run.Series, run.Episodes.FirstOrDefault());
        // The season's page, then its button (shown once Jellyfin said this account may manage subtitles).
        for (var waited = 0; waited < 100 && _detail?.Id == run.Series.Id; waited++)
        {
            var item = SeasonSelector.Items.OfType<ComboBoxItem>().FirstOrDefault(x => x.Tag is EpisodePage { Absent: false } page && page.Season == run.Season);
            if (item is not null && !ReferenceEquals(SeasonSelector.SelectedItem, item)) SeasonSelector.SelectedItem = item;
            if (item is not null && ReferenceEquals(SeasonSelector.SelectedItem, item) && SeasonSyncButton.IsVisible) break;
            await Task.Delay(50);
        }
        if (_detail?.Id != run.Series.Id || !SeasonSyncButton.IsVisible) return;
        // The button with room under it for its window.
        SeasonSyncButton.BringIntoView(new Rect(0, 0, SeasonSyncButton.ActualWidth, 560));
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
        OpenSeasonSyncPopup(run);
    }
}
