using System.Globalization;
using System.Windows;
using Mira.Core;

namespace Mira.Desktop;

// « Sync automatically » under « Delay » in the audio and subtitles menu (mockup A, ogsas, 2026-12-05): the subtitles on
// screen sent to Mira's extension, which aligns them on a few minutes of the video around where it is (another text track
// of the file, else its sound, on the server); the answer goes to mpv's sub-delay and sub-speed, said on the picture with
// « Undo ». Shown for text subtitles on a server whose extension is there.
public partial class MainWindow
{
    private (JellyfinClient Client, Task<bool?> Has)? _syncExtension;
    private bool _syncing;
    /// <summary>What « Undo » puts back: mpv's sub-delay and sub-speed before the last sync, for that playback only.</summary>
    private (int Generation, double Delay, double Speed)? _syncUndo;
    private Action? _statusAction;

    /// <summary>The line under « Delay »: text subtitles playing, the title on this server, its extension there.</summary>
    private async Task ShowSubtitleSyncAsync()
    {
        SubtitleSyncButton.Visibility = Visibility.Collapsed;
        if (_demo || _client is not { } client || _session.Item is null || SubtitleSyncSource() is null) return;
        if (_syncExtension is not { } known || known.Client != client || known.Has.IsFaulted) _syncExtension = (client, client.HasExtensionAsync(_connectionLifetime.Token));
        bool? has;
        try { has = await _syncExtension.Value.Has; }
        catch (Exception e) when (IsExpected(e)) { _syncExtension = null; return; }
        if (has == true && client == _client && SubtitleSyncSource() is not null) SubtitleSyncButton.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Where the subtitles on screen come from: a file loaded from this PC, Jellyfin's address mpv was given, or a track of
    /// the video Jellyfin serves (its index in Jellyfin, from its number in the file); null for none, pictures (PGS, DVD) or a track of a conversion.
    /// </summary>
    private SubtitleSyncSource? SubtitleSyncSource()
    {
        if (_mpv is not { } mpv || mpv.Get("current-tracks/sub/id") is not { Length: > 0 }) return null;
        if (mpv.Get("current-tracks/sub/codec") is { } codec && SubtitleSyncText.IsPicture(codec)) return null;
        if (mpv.Get("current-tracks/sub/external-filename") is { Length: > 0 } external)
            return Uri.TryCreate(external, UriKind.Absolute, out var address) && address.Scheme is "http" or "https" ? new(null, address, null)
                : System.IO.File.Exists(external) ? new(external, null, null) : null;
        if (_converted is not null) return null;
        return int.TryParse(mpv.Get("current-tracks/sub/ff-index"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) ? Core.SubtitleSyncSource.Embedded(_session.Source, index) : null;
    }

    private void SubtitleSync_Click(object sender, RoutedEventArgs e) => _ = SyncSubtitlesAsync();

    private async Task SyncSubtitlesAsync()
    {
        if (_syncing || _client is not { } client || _session.Item is not { } item || _mpv is not { } mpv || SubtitleSyncSource() is not { } source) return;
        var generation = _playGeneration; var ct = _connectionLifetime.Token;
        var before = (Delay: mpv.Number("sub-delay"), Speed: mpv.Number("sub-speed", 1));
        _syncing = true; PlayerOptionsPopup.IsOpen = false;
        ShowStatusWithAction(SubtitleSyncText.Listening, 0, null);
        try
        {
            var answer = await client.SyncSubtitlesAsync(item.Id, _session.Source?.Id, TimeSpan.FromSeconds(Math.Max(0, mpv.Number("time-pos", _session.Position))), source, mpv.Get("current-tracks/sub/lang"), ct);
            if (generation != _playGeneration || _mpv is null) return;
            if (answer is null) { ShowStatusWithAction(SubtitleSyncText.NeedsExtension, 8, null); return; }
            var (said, moved) = SubtitleSyncText.Said(answer, before.Delay, before.Speed);
            if (!moved) { ShowStatusWithAction(said, 8, null); return; }
            var (delay, speed) = SubtitleSyncText.Mpv(answer);
            _mpv.Set("sub-speed", speed); _mpv.Set("sub-delay", delay);
            SubtitleDelayReset.Content = DelayLabel(_mpv.Number("sub-delay"));
            _syncUndo = (generation, before.Delay, before.Speed);
            ShowStatusWithAction(said, 10, (SubtitleSyncText.Undo, UndoSubtitleSync));
        }
        catch (Exception e) when (IsExpected(e) || e is System.IO.IOException or UnauthorizedAccessException)
        {
            if (generation == _playGeneration) ShowStatusWithAction(Friendly(e), 8, null);
        }
        finally { _syncing = false; }
    }

    private void UndoSubtitleSync()
    {
        if (_syncUndo is not { } undo || undo.Generation != _playGeneration || _mpv is null) { ShowStatusWithAction(null, 0, null); return; }
        _syncUndo = null;
        _mpv.Set("sub-speed", undo.Speed.ToString(CultureInfo.InvariantCulture)); _mpv.Set("sub-delay", undo.Delay.ToString(CultureInfo.InvariantCulture));
        SubtitleDelayReset.Content = DelayLabel(undo.Delay);
        ShowStatusWithAction(SubtitleSyncText.Undone, 4, null);
    }

    /// <summary>The line on the picture (<see cref="ShowPlayerStatus"/>), with a button when there is something to do from it.</summary>
    private void ShowStatusWithAction(string? text, double seconds, (string Label, Action Run)? action)
    {
        ShowPlayerStatus(text, seconds);
        if (text is null || action is not { } shown) return;
        _statusAction = shown.Run;
        PlayerStatusAction.Content = shown.Label;
        PlayerStatusAction.Visibility = Visibility.Visible;
        PlayerStatus.IsHitTestVisible = true;
    }
    /// <summary>Any other line on the picture, or none: without a button, and the clicks go through it again.</summary>
    private void ClearStatusAction()
    {
        _statusAction = null;
        PlayerStatusAction.Visibility = Visibility.Collapsed;
        PlayerStatus.IsHitTestVisible = false;
    }

    private void PlayerStatusAction_Click(object sender, RoutedEventArgs e) { var run = _statusAction; ShowStatusWithAction(null, 0, null); run?.Invoke(); }
}
