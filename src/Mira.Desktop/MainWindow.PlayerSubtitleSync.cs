using System.Globalization;
using System.Windows;
using Mira.Core;

namespace Mira.Desktop;

// « Sync automatically » under « Delay » in the audio and subtitles menu (mockup A, ogsas, 2026-12-05): the subtitles on
// screen sent to Mira's extension, which aligns them on a few minutes of the video around where it is (another text track
// of the file, else its sound, on the server); the answer goes to mpv's sub-delay and sub-speed, said on the picture with
// « Undo ». Shown for text subtitles on a server whose extension is there. What « Sync the season » kept on Jellyfin for
// a track (MainWindow.SeasonSync.cs) is applied the same way as soon as that track shows (ApplyKeptSync).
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
            return Uri.TryCreate(external, UriKind.Absolute, out var address) && address.Scheme is "http" or "https" ? new(null, BesideAddress(mpv) ?? address, null)
                : System.IO.File.Exists(external) ? new(external, null, null) : null;
        if (_converted is not null) return null;
        return int.TryParse(mpv.Get("current-tracks/sub/ff-index"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) ? Core.SubtitleSyncSource.Embedded(_session.Source, index) : null;
    }

    /// <summary>What « Sync the season » kept on Jellyfin for the title playing (its generation): asked when its file opens.</summary>
    private (int Generation, IReadOnlyList<KeptSubtitleSync> Tracks)? _keptSync;
    /// <summary>The track (Jellyfin's index) and the values applied from what was kept, taken back when another track shows.</summary>
    private (int Generation, int Stream, double Delay, double Speed)? _keptApplied;
    /// <summary>Kept arrived while mpv still opened the file (each read would wait for its core): applied by the next tick.</summary>
    private bool _keptDue;

    /// <summary>What « Sync the season » kept for the title playing; nothing without it (an older extension, none kept).</summary>
    private async Task LoadKeptSyncAsync()
    {
        _keptApplied = null; _keptDue = false;
        if (_demo || _client is not { } client || _session.Item is not { } item) return;
        var generation = _playGeneration;
        if (_keptSync is { } known && known.Generation == generation) { _keptDue = true; return; }
        IReadOnlyDictionary<string, IReadOnlyList<KeptSubtitleSync>>? kept;
        try { kept = await client.KeptSubtitleSyncAsync([item.Id], _connectionLifetime.Token); }
        catch (Exception e) when (IsExpected(e)) { return; }
        if (generation != _playGeneration || kept?.GetValueOrDefault(item.Id) is not { Count: > 0 } tracks) return;
        _keptSync = (generation, tracks); _keptDue = true;
        if (_mpv is { Opening: false }) ApplyKeptSync();
    }

    /// <summary>
    /// The subtitles on screen timed as « Sync the season » kept them on Jellyfin (mpv's sub-delay and sub-speed, the Delay
    /// of the menu showing it); another track afterwards goes back to the player's own timing, unless Delay or « Sync
    /// automatically » moved it since. Called when the track changes (<see cref="KeepTracks"/>) and when kept arrives.
    /// </summary>
    private void ApplyKeptSync()
    {
        if (_mpv is not { Opening: false } mpv || _keptSync is not { } kept || kept.Generation != _playGeneration) return;
        _keptDue = false;
        var index = SubtitleSyncSource()?.Index;
        if (_keptApplied is { } applied && applied.Generation == _playGeneration)
        {
            if (applied.Stream == index) return;
            if (Math.Abs(mpv.Number("sub-delay") - applied.Delay) < 0.001 && Math.Abs(mpv.Number("sub-speed", 1) - applied.Speed) < 1e-6) { mpv.Set("sub-speed", "1"); mpv.Set("sub-delay", "0"); }
            _keptApplied = null;
        }
        if (index is { } stream && kept.Tracks.FirstOrDefault(x => x.Stream == stream) is { } track && SubtitleSyncText.Moves(track.Answer))
        {
            var (delay, speed) = SubtitleSyncText.Mpv(track.Answer);
            mpv.Set("sub-speed", speed); mpv.Set("sub-delay", delay);
            _keptApplied = (_playGeneration, stream, mpv.Number("sub-delay"), mpv.Number("sub-speed", 1));
        }
        SubtitleDelayReset.Content = DelayLabel(mpv.Number("sub-delay"));
    }

    /// <summary>Where Jellyfin serves the file on screen now: another file added or deleted moved its number, and the address mpv read it from is another track's.</summary>
    private Uri? BesideAddress(MpvClient mpv)
    {
        if (_client is not { } client || _session is not { Item: { } item, Source: { } source }) return null;
        var track = mpv.Get("current-tracks/sub/id");
        if (_converted is { Stream.Burned: null } converted && converted.Shown(track) is { } index && converted.Path(index) is { } own) return client.ServerUri(own);
        return _besideSubtitles.Of(track) is { } path && source.MediaStreams.FirstOrDefault(s => s.IsExternal && s.Path == path) is { } stream ? client.SubtitleUri(item.Id, source.Id, stream) : null;
    }
    /// <summary>A subtitle file deleted from Jellyfin: what « Sync the season » kept, under the numbers the tracks have now.</summary>
    private void RenumberKeptSync(IReadOnlyList<MediaStream> before, IReadOnlyList<MediaStream> now)
    {
        if (_keptSync is { } kept) _keptSync = (kept.Generation, KeptSubtitleSync.Renumbered(kept.Tracks, before, now));
        if (_keptApplied is { } applied) _keptApplied = BesideSubtitles.IndexNow(before, now, applied.Stream) is { } stream ? applied with { Stream = stream } : null;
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
