using Mira.Core;

namespace Mira.Desktop;

/// <summary>
/// « Automatique » away from home that follows the connection while a title plays (<see cref="SlowConnection"/>): waits
/// for data again and again, the stream is opened again where it is, under a lower bitrate, and said over the video.
/// </summary>
public partial class MainWindow
{
    private readonly SlowConnection _slow = new();
    /// <summary>The highest bitrate this title asks for since the connection weakened; null as long as it did not.</summary>
    private long? _qualityCeiling;
    /// <summary>Said once the stream opened again under a lower bitrate has loaded.</summary>
    private string? _qualityLowered;

    /// <summary>Each tick of a stream from Jellyfin, after <see cref="ShowBuffering"/>.</summary>
    private void WatchSlowConnection()
    {
        if (_mpv is null || _client is not { } client || _stream is not { } stream || !IsStream(_playLocation) || _recovering || _wake != WakeState.None) return;
        var now = DateTimeOffset.UtcNow;
        // A wait after the opening or a seek is not the connection's: only once it played past where it went.
        _slow.Waiting(_starvedSince is not null && _session.Position > _stallFrom + 1, now);
        if (!_slow.Struggling(now)) return;
        _slow.Reset();
        if (!SlowConnection.Applies(_settings.Quality, StreamQuality.AtHome(client.Connection.Server)) || SlowConnection.Lower(SlowConnection.Carried(stream)) is not { } ceiling) return;
        _qualityCeiling = ceiling;
        // Measured again on the way: the connection may allow even less.
        _speed.Forget();
        _ = LowerQualityAsync(_playGeneration);
    }
    private async Task LowerQualityAsync(int generation)
    {
        try { if (await ReopenStreamAsync(always: true) && generation == _playGeneration && _stream is { } stream) _qualityLowered = SlowConnection.LoweredText(SlowConnection.Carried(stream)); }
        catch (Exception ex) when (IsExpected(ex)) { EndReopenLoading(); }
    }
    /// <summary>A new title, or a quality chosen by hand: measured again, no ceiling.</summary>
    private void ResetQualityCeiling() { _qualityCeiling = null; _qualityLowered = null; _slow.Reset(); }
}
