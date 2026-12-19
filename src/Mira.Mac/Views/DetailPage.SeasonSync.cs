using System.Net;
using System.Net.Http;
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
// player then applies it (PlayerPage.SubtitleSync.cs).
public sealed partial class DetailPage
{
    private readonly Button _seasonSync = new() { Classes = { "icon" }, IsVisible = false, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, Content = new Icon("wave", 18) };
    private static (JellyfinClient Client, Task<bool?> Has)? _syncExtension;
    private bool _syncWired;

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
    }

    private async Task OpenSeasonSyncAsync()
    {
        if ((_seasons.SelectedItem as ComboBoxItem)?.Tag is not EpisodePage { Absent: false } page || Shell.Session is not { } session) return;
        var episodes = SeasonEpisodes(page.Season).ToList();
        if (episodes.Count == 0) return;
        IReadOnlyDictionary<string, IReadOnlyList<KeptSubtitleSync>>? kept;
        try { kept = await session.Client.KeptSubtitleSyncAsync([.. episodes.Select(x => x.Id)], session.Lifetime); }
        catch (Exception ex) when (Errors.Expected(ex)) { Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); return; }
        if (kept is null) { Shell.Notice(SubtitleSyncText.NeedsExtension, tone: NoticeTone.Error); return; }
        if (Shell.Session != session || (_seasons.SelectedItem as ComboBoxItem)?.Tag is not EpisodePage { } still || still.Season != page.Season) return;
        OpenSeasonSyncMenu(session, page.Season, episodes, kept);
    }

    private void OpenSeasonSyncMenu(Session session, int season, IReadOnlyList<MediaItem> episodes, IReadOnlyDictionary<string, IReadOnlyList<KeptSubtitleSync>> kept)
    {
        _packFlyout?.Close();
        var anchor = _seasonSync;
        var body = new Border { Width = MissingMenuWidth };
        var flyout = new Flyout { Placement = PlacementMode.Custom, ShowMode = FlyoutShowMode.Standard, Content = body };
        flyout.CustomPopupPlacementCallback = placement => PlaceMissingMenu(anchor, placement);
        FitMissingMenu(anchor, body);
        CancellationTokenSource? running = null;
        body.KeyDown += (_, e) => { if (e.Key == Key.Escape && running is null) { flyout.Hide(); e.Handled = true; anchor.Focus(); } };
        // A click beside it while syncing keeps it; Mira gone while syncing parks it (FlyoutPark), the work going on.
        FlyoutPark? park = null;
        park = new FlyoutPark(flyout, anchor, keep: () => running is not null, hold: () => running is not null, ended: () => { if (ReferenceEquals(_packFlyout, park)) _packFlyout = null; });

        // What an earlier run kept: those episodes are left out, unless all of them are (then all again).
        var states = episodes.ToDictionary(x => x.Id, x => SeasonSubtitleSync.FromKept(kept.GetValueOrDefault(x.Id)));
        var todo = episodes.Where(x => states[x.Id] is null).ToList();
        var again = todo.Count == 0;
        if (again) todo = [.. episodes];

        var lead = new TextBlock { Text = SeasonSubtitleSync.Lead(episodes.Count - (again ? 0 : todo.Count)), FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        var goLabel = new TextBlock { Text = SeasonSubtitleSync.Go(again ? 0 : todo.Count), FontSize = 14, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
        var go = new Button { Classes = { "primary" }, Height = 42, Padding = new Thickness(20, 0), CornerRadius = new CornerRadius(21), VerticalContentAlignment = VerticalAlignment.Center, Content = goLabel };
        var cancel = new Button { Classes = { "quiet" }, Content = SeasonSubtitles.Cancel, Height = 42, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
        var result = new TextBlock { FontSize = 13, LineHeight = 19, TextWrapping = TextWrapping.Wrap, Foreground = Ui.TextSecondary, IsVisible = false, Margin = new Thickness(16, 12, 16, 0) };
        var bar = new ProgressBar { Height = 4, MinHeight = 4, Minimum = 0, IsVisible = false, Margin = new Thickness(16, 12, 16, 0) };

        var list = new StackPanel();
        var said = new Dictionary<string, (DockPanel Row, TextBlock State)>();
        foreach (var episode in episodes)
        {
            var code = new TextBlock { Width = 52, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Ink, Text = $"E{episode.IndexNumber:00}" };
            var state = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            var name = new TextBlock { Text = episode.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Ui.TextSecondary };
            DockPanel.SetDock(code, Dock.Left); DockPanel.SetDock(state, Dock.Right);
            var row = new DockPanel { Margin = new Thickness(16, 0, 16, 0), MinHeight = 36, Children = { code, state, name } };
            said[episode.Id] = (row, state);
            list.Children.Add(row);
            Show(episode, states[episode.Id]);
        }
        void Show(MediaItem episode, EpisodeSyncState? state)
        {
            var (row, line) = said[episode.Id];
            var text = state is { } known ? SeasonSubtitleSync.State(known) : "";
            line.Text = text;
            line.Foreground = state is { } shown ? SeasonSubtitleSync.Tone(shown) switch { "Success" => Ui.Success, "Warning" => Ui.Warning, "Text" => Ui.Ink, _ => Ui.Muted } : Ui.Muted;
            Avalonia.Automation.AutomationProperties.SetName(row, $"E{episode.IndexNumber:00} · {episode.Name}{(text.Length > 0 ? " · " + text : "")}");
        }
        var note = new TextBlock { Text = SeasonSubtitleSync.Note, FontSize = 12, Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
        var buttons = Ui.Row(0, cancel, go); DockPanel.SetDock(buttons, Dock.Right);
        var foot = new DockPanel { Margin = new Thickness(16, 12, 8, 4), Children = { buttons, note } };
        body.Child = new StackPanel
        {
            Children =
            {
                new StackPanel { Margin = new Thickness(16, 4, 16, 12), Children = { new TextBlock { Text = SeasonSubtitleSync.Heading(season), FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Ui.Ink, TextTrimming = TextTrimming.CharacterEllipsis }, lead } },
                new ScrollViewer { Content = list, MaxHeight = 360, Margin = new Thickness(0, 0, 0, 4) },
                bar, result,
                new Border { Height = 1, Background = Ui.MenuLine, Margin = new Thickness(8, 12, 8, 0) },
                foot,
            },
        };

        cancel.Click += (_, _) => { if (running is { } run) { run.Cancel(); cancel.IsEnabled = false; } else flyout.Hide(); };
        go.Click += async (_, _) =>
        {
            if (running is not null) return;
            if (result.IsVisible) { flyout.Hide(); return; }
            running = CancellationTokenSource.CreateLinkedTokenSource(session.Lifetime);
            var ct = running.Token;
            go.IsEnabled = false; cancel.Content = SeasonSubtitleSync.Stop;
            bar.Maximum = todo.Count; bar.Value = 0; bar.IsVisible = true;
            var outcome = new Dictionary<string, EpisodeSyncState>();
            string? failure = null; var stopped = false;
            try
            {
                await SeasonSubtitleSync.RunAsync(session.Client, todo, (episode, place, of, again) =>
                {
                    lead.Text = again ? SeasonSubtitleSync.Retrying(place, of) : SeasonSubtitleSync.Working(place, of);
                    bar.Maximum = of; bar.Value = place - 1;
                    Show(episode, EpisodeSyncState.Listening);
                    said[episode.Id].Row.BringIntoView();
                }, (episode, state) =>
                {
                    states[episode.Id] = outcome[episode.Id] = state; bar.Value++;
                    Show(episode, state);
                }, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { stopped = true; }
            catch (Exception ex) when (Errors.Expected(ex)) { failure = ex is HttpRequestException { StatusCode: HttpStatusCode.Forbidden } ? SubtitleSyncText.Refused : Errors.Friendly(ex); }
            // The episode being read when it stopped shows what it showed before, or what this run made of it.
            foreach (var episode in todo) Show(episode, states[episode.Id]);
            result.Text = string.Join("\n", new[] { SeasonSubtitleSync.Result(outcome.Values), stopped ? SeasonSubtitleSync.Stopped : null, failure }.Where(x => !string.IsNullOrEmpty(x)));
            result.Foreground = failure is null ? Ui.TextSecondary : Ui.Danger;
            lead.Text = SeasonSubtitleSync.Lead(states.Count(x => x.Value is EpisodeSyncState.Synced or EpisodeSyncState.AlreadyRight));
            running.Dispose(); running = null;
            bar.IsVisible = false; result.IsVisible = true; note.Opacity = 0;
            cancel.IsVisible = false; goLabel.Text = SeasonSubtitles.Done; go.IsEnabled = true; go.Focus();
        };
        _packFlyout = park;
        flyout.ShowAt(anchor);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => go.Focus(), Avalonia.Threading.DispatcherPriority.Input);
    }
}
