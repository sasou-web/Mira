using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Mira.Core;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

// « Sync automatically » under « Delay », as on Windows (MainWindow.PlayerSubtitleSync.cs, mockup A, ogsas 2026-12-05):
// the subtitles on screen aligned by Mira's extension on a few minutes of the video around where it is; the answer to
// mpv's sub-delay and sub-speed, said on the picture with « Undo ».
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

    /// <summary>The line under « Delay », for text subtitles on screen.</summary>
    private void AddSubtitleSync(Panel list)
    {
        if (_canSyncSubtitles && _shell.Session is not null && SyncSource() is not null)
            list.Children.Add(MenuAction("wave", SubtitleSyncText.Name, () => _ = SyncSubtitlesAsync()));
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
            return Uri.TryCreate(external, UriKind.Absolute, out var address) && address.Scheme is "http" or "https" ? new(null, address, null)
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
