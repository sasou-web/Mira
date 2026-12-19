using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// « Sync the season » (ogsas, 2026-12-18: « so I don't have to press Sync on every episode »): the button beside the
// season's subtitles opens a window under it with each episode and what an earlier run kept for it; « Sync 12
// episodes » asks Mira's extension to sync each of their subtitle tracks and keep the answer on Jellyfin
// (SeasonSubtitleSync of Core), one episode after the other, each line saying how it went; every player then applies it
// (MainWindow.PlayerSubtitleSync.cs). « Stop » ends it after nothing more than the track being read. For an account
// allowed to manage subtitles, on a server whose extension keeps them.
public partial class MainWindow
{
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
    }

    private async void SeasonSync_Click(object sender, RoutedEventArgs e)
    {
        if ((SeasonSelector.SelectedItem as ComboBoxItem)?.Tag is not EpisodePage { Absent: false } page || _detail is not { Type: "Series" } series || _client is not { } client) return;
        var episodes = SeasonEpisodes(page.Season).ToList();
        if (episodes.Count == 0) return;
        IReadOnlyDictionary<string, IReadOnlyList<KeptSubtitleSync>>? kept;
        try { kept = await client.KeptSubtitleSyncAsync([.. episodes.Select(x => x.Id)], _connectionLifetime.Token); }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); return; }
        if (kept is null) { SetError(SubtitleSyncText.NeedsExtension); return; }
        if (_detail?.Id != series.Id || client != _client) return;
        OpenSeasonSyncPopup(client, page.Season, episodes, kept);
    }

    private void OpenSeasonSyncPopup(JellyfinClient client, int season, IReadOnlyList<MediaItem> episodes, IReadOnlyDictionary<string, IReadOnlyList<KeptSubtitleSync>> kept)
    {
        var anchor = SeasonSyncButton;
        var body = new Squircle { Style = (Style)FindResource("PopoverWindow"), Width = MissingMenuWidth };
        CancellationTokenSource? running = null;
        var popup = SeasonPopover(anchor, body, () => running is not null);

        // What an earlier run kept: those episodes are left out, unless all of them are (then all again).
        var states = episodes.ToDictionary(x => x.Id, x => SeasonSubtitleSync.FromKept(kept.GetValueOrDefault(x.Id)));
        var todo = episodes.Where(x => states[x.Id] is null).ToList();
        var again = todo.Count == 0;
        if (again) todo = [.. episodes];

        var lead = new TextBlock { Text = SeasonSubtitleSync.Lead(episodes.Count - (again ? 0 : todo.Count)), FontSize = 13, Foreground = Palette.Get("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        var go = new Button { Style = (Style)FindResource("Primary"), Content = SeasonSubtitleSync.Go(again ? 0 : todo.Count), Height = 42, Padding = new Thickness(20, 0, 20, 0) };
        var cancel = new Button { Style = (Style)FindResource("Quiet"), Content = SeasonSubtitles.Cancel, Height = 42, Margin = new Thickness(0, 0, 8, 0) };
        var result = new TextBlock { FontSize = 13, LineHeight = 19, TextWrapping = TextWrapping.Wrap, Foreground = Palette.Get("TextSecondary"), Visibility = Visibility.Collapsed, Margin = new Thickness(16, 12, 16, 0) };
        var bar = new ProgressBar { Height = 4, Minimum = 0, Visibility = Visibility.Collapsed, Margin = new Thickness(16, 12, 16, 0) };

        var root = new StackPanel();
        var head = new StackPanel { Margin = new Thickness(16, 4, 16, 12) };
        head.Children.Add(new TextBlock { Text = SeasonSubtitleSync.Heading(season), FontSize = 16, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis });
        head.Children.Add(lead);
        root.Children.Add(head);
        var list = new StackPanel();
        var said = new Dictionary<string, TextBlock>();
        foreach (var episode in episodes)
        {
            var row = new DockPanel { Margin = new Thickness(16, 0, 16, 0), MinHeight = 36 };
            var code = new TextBlock { Width = 52, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Text = $"E{episode.IndexNumber:00}" };
            DockPanel.SetDock(code, Dock.Left); row.Children.Add(code);
            var state = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            DockPanel.SetDock(state, Dock.Right); row.Children.Add(state);
            row.Children.Add(new TextBlock { Text = episode.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Palette.Get("TextSecondary") });
            said[episode.Id] = state;
            list.Children.Add(row);
            Show(episode, states[episode.Id]);
        }
        void Show(MediaItem episode, EpisodeSyncState? state)
        {
            var text = state is { } known ? SeasonSubtitleSync.State(known) : "";
            said[episode.Id].Text = text; said[episode.Id].Foreground = Palette.Get(state is { } shown ? SeasonSubtitleSync.Tone(shown) : "Muted");
            AutomationProperties.SetName((FrameworkElement)said[episode.Id].Parent, $"E{episode.IndexNumber:00} · {episode.Name}{(text.Length > 0 ? " · " + text : "")}");
        }
        var scroller = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 360, Margin = new Thickness(0, 0, 0, 4) };
        root.Children.Add(scroller);
        root.Children.Add(bar); root.Children.Add(result);
        root.Children.Add(new Border { Style = (Style)FindResource("PlayerMenuRule"), Margin = new Thickness(8, 12, 8, 0) });
        var foot = new DockPanel { Margin = new Thickness(16, 12, 8, 4), LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(buttons, Dock.Right);
        buttons.Children.Add(cancel); buttons.Children.Add(go); foot.Children.Add(buttons);
        var note = new TextBlock { Text = SeasonSubtitleSync.Note, FontSize = 12, Foreground = Palette.Get("Muted"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
        foot.Children.Add(note);
        root.Children.Add(foot);
        body.Child = root;

        cancel.Click += (_, _) => { if (running is { } run) { run.Cancel(); cancel.IsEnabled = false; } else popup.IsOpen = false; };
        go.Click += async (_, _) =>
        {
            if (running is not null) return;
            if (result.Visibility == Visibility.Visible) { popup.IsOpen = false; return; }
            running = CancellationTokenSource.CreateLinkedTokenSource(_connectionLifetime.Token);
            var ct = running.Token;
            go.IsEnabled = false; cancel.Content = SeasonSubtitleSync.Stop;
            bar.Maximum = todo.Count; bar.Value = 0; bar.Visibility = Visibility.Visible;
            var outcome = new Dictionary<string, EpisodeSyncState>();
            string? failure = null; var stopped = false;
            try
            {
                await SeasonSubtitleSync.RunAsync(client, todo, (episode, place, of, again) =>
                {
                    lead.Text = again ? SeasonSubtitleSync.Retrying(place, of) : SeasonSubtitleSync.Working(place, of);
                    bar.Maximum = of; bar.Value = place - 1;
                    Show(episode, EpisodeSyncState.Listening);
                    (said[episode.Id].Parent as FrameworkElement)?.BringIntoView();
                }, (episode, state) =>
                {
                    states[episode.Id] = outcome[episode.Id] = state; bar.Value++;
                    Show(episode, state);
                }, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { stopped = true; }
            catch (Exception ex) when (IsExpected(ex)) { failure = ex is HttpRequestException { StatusCode: HttpStatusCode.Forbidden } ? SubtitleSyncText.Refused : Friendly(ex); }
            // The episode being read when it stopped shows what it showed before, or what this run made of it.
            foreach (var episode in todo) Show(episode, states[episode.Id]);
            result.Text = string.Join("\n", new[] { SeasonSubtitleSync.Result(outcome.Values), stopped ? SeasonSubtitleSync.Stopped : null, failure }.Where(x => !string.IsNullOrEmpty(x)));
            result.Foreground = Palette.Get(failure is null ? "TextSecondary" : "Danger");
            lead.Text = SeasonSubtitleSync.Lead(states.Count(x => x.Value is EpisodeSyncState.Synced or EpisodeSyncState.AlreadyRight));
            running.Dispose(); running = null;
            bar.Visibility = Visibility.Collapsed; result.Visibility = Visibility.Visible; note.Visibility = Visibility.Hidden;
            cancel.Visibility = Visibility.Collapsed; go.Content = SeasonSubtitles.Done; go.IsEnabled = true; go.Focus();
            Accessible.Say(result);
        };
        popup.IsOpen = true;
        Dispatcher.BeginInvoke(() => go.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }
}
