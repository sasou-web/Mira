using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Mira.Core;
using Mira.Mac.Services;
using Mira.Mac.Playback;

namespace Mira.Mac.Views;

// « Sync automatically » under « Delay », as on Windows (MainWindow.PlayerSubtitleSync.cs, mockup A, ogsas 2026-12-05):
// the subtitles on screen aligned by Mira's extension on a few minutes of the video around where it is; the answer to
// mpv's sub-delay and sub-speed, said on the picture with « Undo ». What « Sync the season » kept on Jellyfin for a track
// (DetailPage.SeasonSync.cs) is applied the same way as soon as that track shows (ApplyKeptSync).
public sealed partial class PlayerPage
{
    private static (JellyfinClient Client, Task<bool?> Has)? _syncExtension;
    private bool _canSyncSubtitles, _syncing;
    private (int Generation, double Delay, double Speed)? _syncUndo;
    private Action? _statusRun;
    private readonly Button _statusAction = StatusActionButton();

    /// <summary>For the self-check: the line offered for the subtitles on screen.</summary>
    public bool CanSyncSubtitles => _canSyncSubtitles && SyncSource() is not null;

    private static Button StatusActionButton()
    {
        var button = new Button { Classes = { "menuchip", "edged" }, Padding = new Thickness(12, 0), MinHeight = 30, Height = 30, Margin = new Thickness(0, -4, -8, -4), VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
        return button;
    }

    /// <summary>At each title, with the search: whether this server's extension is there (asked once per account).</summary>
    private async Task LoadSubtitleSyncAsync(Session session, int generation)
    {
        _canSyncSubtitles = false;
        if (_syncExtension is not { } known || known.Client != session.Client || known.Has.IsFaulted) _syncExtension = (session.Client, session.Client.HasExtensionAsync(session.Lifetime));
        try { if (await _syncExtension.Value.Has == true && generation == _generation) _canSyncSubtitles = true; }
        catch (Exception ex) when (Errors.Expected(ex)) { _syncExtension = null; }
    }

    /// <summary>What « Sync the season » kept on Jellyfin for the title playing (its generation).</summary>
    private (int Generation, IReadOnlyList<KeptSubtitleSync> Tracks)? _keptSync;
    /// <summary>The track (Jellyfin's index) and the values applied from what was kept, taken back when another track shows.</summary>
    private (int Generation, int Stream, double Delay, double Speed)? _keptApplied;
    /// <summary>Kept arrived, or the file opened again: applied at the next tick.</summary>
    private bool _keptDue;

    /// <summary>At each title: what « Sync the season » kept for it; nothing without it (an older extension, none kept).</summary>
    private async Task LoadKeptSyncAsync(Session session, MediaItem item, int generation)
    {
        _keptApplied = null; _keptDue = false;
        IReadOnlyDictionary<string, IReadOnlyList<KeptSubtitleSync>>? kept;
        try { kept = await session.Client.KeptSubtitleSyncAsync([item.Id], session.Lifetime); }
        catch (Exception ex) when (Errors.Expected(ex)) { return; }
        if (generation != _generation || kept?.GetValueOrDefault(item.Id) is not { Count: > 0 } tracks) return;
        _keptSync = (generation, tracks); _keptDue = true;
    }

    /// <summary>
    /// The subtitles on screen timed as « Sync the season » kept them on Jellyfin (mpv's sub-delay and sub-speed, the Delay
    /// of the menu showing it); another track afterwards goes back to the player's own timing, unless Delay or « Sync
    /// automatically » moved it since. Called by the tick when the track changes, or when kept arrives.
    /// </summary>
    private void ApplyKeptSync(MpvPlayer mpv)
    {
        if (_keptSync is not { } kept || kept.Generation != _generation || !_loaded) return;
        _keptDue = false;
        var index = SyncSource()?.Index;
        if (_keptApplied is { } applied && applied.Generation == _generation)
        {
            if (applied.Stream == index) return;
            if (Math.Abs(mpv.Number("sub-delay") - applied.Delay) < 0.001 && Math.Abs(mpv.Number("sub-speed", 1) - applied.Speed) < 1e-6) { mpv.Set("sub-speed", "1"); mpv.Set("sub-delay", "0"); }
            _keptApplied = null;
        }
        if (index is not { } stream || kept.Tracks.FirstOrDefault(x => x.Stream == stream) is not { } track || !SubtitleSyncText.Moves(track.Answer)) return;
        var (delay, speed) = SubtitleSyncText.Mpv(track.Answer);
        mpv.Set("sub-speed", speed); mpv.Set("sub-delay", delay);
        _keptApplied = (_generation, stream, mpv.Number("sub-delay"), mpv.Number("sub-speed", 1));
    }

    /// <summary>The line under « Delay », for text subtitles on screen.</summary>
    private void AddSubtitleSync(Panel list)
    {
        if (_canSyncSubtitles && _shell.Session is not null && SyncSource() is not null)
            list.Children.Add(MenuAction("wave", SubtitleSyncText.Name, () => _ = SyncSubtitlesAsync()));
    }

    /// <summary>Where Jellyfin serves the file on screen now: another file added or deleted moved its number, and the address mpv read it from is another track's.</summary>
    private Uri? BesideAddress(MpvClient mpv)
    {
        if (_shell.Session is not { } session || _session is not { Item: { } item, Source: { } source }) return null;
        var track = mpv.Get("current-tracks/sub/id");
        if (_converted is { Stream.Burned: null } converted && converted.Shown(track) is { } index && converted.Path(index) is { } own) return session.Client.ServerUri(own);
        return _besideSubtitles.Of(track) is { } path && source.MediaStreams.FirstOrDefault(s => s.IsExternal && s.Path == path) is { } stream ? session.Client.SubtitleUri(item.Id, source.Id, stream) : null;
    }
    /// <summary>A subtitle file deleted from Jellyfin: what « Sync the season » kept, under the numbers the tracks have now.</summary>
    private void RenumberKeptSync(IReadOnlyList<MediaStream> before, IReadOnlyList<MediaStream> now)
    {
        if (_keptSync is { } kept) _keptSync = (kept.Generation, KeptSubtitleSync.Renumbered(kept.Tracks, before, now));
        if (_keptApplied is { } applied) _keptApplied = BesideSubtitles.IndexNow(before, now, applied.Stream) is { } stream ? applied with { Stream = stream } : null;
    }
    /// <summary>
    /// Where the subtitles on screen come from: a file of this Mac, Jellyfin's address mpv was given, or a track of the
    /// video (its index in Jellyfin, from its number in the file); null for none, pictures, or a track inside a conversion.
    /// </summary>
    private SubtitleSyncSource? SyncSource()
    {
        if (_mpv is not { } mpv || mpv.Get("current-tracks/sub/id") is not { Length: > 0 }) return null;
        if (SubtitleSyncText.IsPicture(mpv.Get("current-tracks/sub/codec"))) return null;
        if (mpv.Get("current-tracks/sub/external-filename") is { Length: > 0 } external)
            return Uri.TryCreate(external, UriKind.Absolute, out var address) && address.Scheme is "http" or "https" ? new(null, BesideAddress(mpv) ?? address, null)
                : File.Exists(external) ? new(external, null, null) : null;
        if (_converted is not null) return null;
        return int.TryParse(mpv.Get("current-tracks/sub/ff-index"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) ? SubtitleSyncSource.Embedded(_session.Source, index) : null;
    }

    /// <summary>Also for the self-check.</summary>
    public async Task SyncSubtitlesAsync()
    {
        if (_syncing || _shell.Session is not { } session || _session.Item is not { } item || _mpv is not { } mpv || SyncSource() is not { } source) return;
        var generation = _generation;
        var before = (Delay: mpv.Number("sub-delay"), Speed: mpv.Number("sub-speed", 1));
        _syncing = true; (_tracks.Flyout as Flyout)?.Hide();
        ShowStatus(SubtitleSyncText.Listening);
        try
        {
            var answer = await session.Client.SyncSubtitlesAsync(item.Id, _session.Source?.Id, TimeSpan.FromSeconds(Math.Max(0, mpv.Number("time-pos", _session.Position))), source, mpv.Get("current-tracks/sub/lang"), session.Lifetime);
            if (generation != _generation || _mpv is null) return;
            if (answer is null) { ShowStatus(SubtitleSyncText.NeedsExtension, 8); return; }
            var (said, moved) = SubtitleSyncText.Said(answer, before.Delay, before.Speed);
            if (!moved) { ShowStatus(said, 8); return; }
            var (delay, speed) = SubtitleSyncText.Mpv(answer);
            _mpv.Set("sub-speed", speed); _mpv.Set("sub-delay", delay);
            _syncUndo = (generation, before.Delay, before.Speed);
            ShowStatus(said, 10);
            ShowStatusAction(SubtitleSyncText.Undo, UndoSubtitleSync);
        }
        catch (Exception ex) when (Errors.Expected(ex) || ex is IOException or UnauthorizedAccessException)
        {
            if (generation == _generation) ShowStatus(Errors.Friendly(ex), 8);
        }
        finally { _syncing = false; }
    }

    /// <summary>« Undo »: mpv's sub-delay and sub-speed as they were before (also for the self-check).</summary>
    public void UndoSubtitleSync()
    {
        if (_syncUndo is not { } undo || undo.Generation != _generation || _mpv is null) { ShowStatus(null); return; }
        _syncUndo = null;
        _mpv.Set("sub-speed", undo.Speed.ToString(CultureInfo.InvariantCulture)); _mpv.Set("sub-delay", undo.Delay.ToString(CultureInfo.InvariantCulture));
        ShowStatus(SubtitleSyncText.Undone, 4);
    }

    /// <summary>A button on the line just shown: it takes clicks until the line goes or another replaces it.</summary>
    private void ShowStatusAction(string label, Action run)
    {
        if (_status is null) return;
        _statusRun = run; _statusAction.Content = label; _statusAction.IsVisible = true; _status.IsHitTestVisible = true;
        Avalonia.Automation.AutomationProperties.SetName(_statusAction, label);
        _statusAction.Click -= StatusAction_Click; _statusAction.Click += StatusAction_Click;
    }

    private void StatusAction_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) { var run = _statusRun; ShowStatus(null); run?.Invoke(); }
}
