using Mira.Core;
using Mira.Core.TorLink;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// « Watch now » in the player (as on Windows, MainWindow.WatchNow.cs): the file read as it arrives through the extension,
/// with the account's token; the part already here on the bar; a jump past it held at the edge with « Not here yet ».
/// Never reported to Jellyfin, never in the recent lists: the title isn't in the library yet.
/// </summary>
/// <param name="Location">/Mira/live/{id}/file.</param>
public sealed record LiveSource(string Location, string Authorization, double ResumeAt);

public sealed partial class PlayerPage
{
    private LiveState? _liveState;

    private async Task<bool> StartLiveAsync(MediaItem item, LiveSource live, int generation)
    {
        _parts = null;
        var stream = new ServerStream(new MediaSource(), Guid.NewGuid().ToString("N"), live.Location, live.Authorization, false, null, null, 0, []);
        UseStream(stream); _playingCopy = null;
        _session.Begin(item, stream.Source, stream.PlaySessionId, live.ResumeAt, stream.PlayMethod); _started = false;
        _stillWatching.Started(DateTimeOffset.Now, false); _nextByItself = false;
        _skips.Film = null;
        _title.Text = item.DisplayTitle; _subtitle.Text = PlayerText.Subtitle(item);
        TellTitle(item, _title.Text, _subtitle.Text); ShowMiniTitle(item);
        _next.IsEnabled = false;
        await OpenEngineAsync();
        if (generation != _generation) return true;
        if (_mpv is null) return false;
        _groupReadyPending = false; _groupStallSince = null; _groupStalled = false;
        _fileOpen = true;
        if (FailureShown) { HideFailure(); ShowControls(); }
        _mpv.Load(stream.Location, _session.Position, stream.Authorization, paused: false);
        _session.LastReport = DateTimeOffset.Now;
        _tick.Start();
        return true;
    }

    /// <summary>Where it stands, each second from the window: the part already here on the bar (none once all here).</summary>
    public void ShowLive(LiveState state)
    {
        _liveState = state;
        _timeline.SetArrived(state.Phase == LivePhase.Done ? null : LiveEdge(state));
    }

    private double LiveEdge(LiveState state) =>
        state.Phase == LivePhase.Done || state.Size <= 0 || _session.Duration <= 0 ? _session.Duration : _session.Duration * Math.Clamp(state.Edge / (double)state.Size, 0, 1);

    /// <summary>A jump past what has arrived: a few seconds inside the edge, and « Not here yet » says how long until there.</summary>
    private double LiveClamp(double target)
    {
        if (Live is null || _liveState is not { } state || state.Phase == LivePhase.Done) return target;
        var edge = Math.Max(0, LiveEdge(state) - 5);
        if (target <= edge) return target;
        var bytesPerSecond = _session.Duration > 0 ? state.Size / _session.Duration : 0;
        TimeSpan? wait = state.Speed > 0 && bytesPerSecond > 0 ? TimeSpan.FromSeconds((target - edge) * bytesPerSecond / state.Speed) : null;
        var (title, detail) = WatchNow.NotHereYet(wait);
        ShowStatus($"{title} · {detail}", 4);
        return edge;
    }

    /// <summary>The position now, to pick up at the same minute after a switch.</summary>
    public double LivePosition => _session.Position;
}
