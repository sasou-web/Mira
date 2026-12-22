using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Mira.Core;

namespace Mira.Desktop;

/// <summary>
/// « Image » (Réglages → Lecture & sous-titres, <see cref="PictureQuality"/>): set when a playback starts. While it plays, a PC that
/// drops frames at that level (<see cref="PictureWatch"/>) goes to the level below, said once, and stays there until
/// Mira closes or « Image » is chosen again: the next episode would stutter the same way.
/// </summary>
public partial class MainWindow
{
    private readonly PictureWatch _pictureWatch = new();
    private readonly PictureClock _pictureClock = new();
    /// <summary>The level of the playback, and the lighter one this PC was put on since Mira started.</summary>
    private string _picture = PictureQuality.Cinema;
    private string? _pictureCap;
    private (double Width, double Height) _pictureSize;
    /// <summary>When the picture was last looked at (<see cref="PictureWatch.Look"/>), and whether it was not steady since.</summary>
    private long _pictureLookAt; private bool _pictureUnsteady;
    /// <summary>Réglages → « Sound delay » (Bluetooth headphones): saved, given to each new engine (<see cref="PrepareEngine"/>).</summary>
    private double AudioDelaySeconds => AudioOutput.Delay(_settings.AudioDelay);
    private static int PictureRank(string level) => PictureQuality.Choices.ToList().FindIndex(x => x.Key == PictureQuality.Known(level));
    /// <summary>The level a playback starting now gets: the one chosen, or the lighter one this PC was put on.</summary>
    private string PictureLevel()
    {
        var chosen = PictureQuality.Known(_settings.Picture);
        return _pictureCap is { } cap && PictureRank(cap) < PictureRank(chosen) ? cap : chosen;
    }
    private string PictureForPlayback()
    {
        _picture = PictureLevel();
        _pictureWatch.Reset(DateTimeOffset.UtcNow); _pictureClock.Reset(DateTimeOffset.UtcNow); _pictureSize = default; _pictureUnsteady = true;
        return _picture;
    }
    /// <summary>
    /// Each tick of a loaded playback, a look once a second (<see cref="PictureWatch.Look"/>): the rules count in seconds,
    /// and each look reads eight of mpv’s properties. Steady means playing at normal speed, with data, in a window that kept its size,
    /// with no pause, bar drag or seek since the last look (<see cref="_pictureUnsteady"/>, set by mpv's playback-restart too).
    /// </summary>
    private void WatchPicture(bool paused)
    {
        if (_mpv is null || PictureQuality.Lower(_picture) is not { } lower) return;
        if (paused || _seeking) _pictureUnsteady = true;
        if (Environment.TickCount64 - _pictureLookAt < PictureWatch.Look.TotalMilliseconds) return;
        _pictureLookAt = Environment.TickCount64;
        var unsteady = _pictureUnsteady; _pictureUnsteady = false;
        var size = (_mpv.Number("osd-width"), _mpv.Number("osd-height"));
        var steady = !unsteady && !paused && !_seeking && size == _pictureSize && !_mpv.Flag("seeking") && !_mpv.Flag("paused-for-cache") && Math.Abs(_mpv.Number("speed", 1) - 1) < .001;
        _pictureSize = size;
        if (_picture != PictureQuality.Standard && _pictureClock.Off(DateTimeOffset.UtcNow, _mpv.Number("time-pos", _session.Position), _mpv.Get("avsync") is { } gap && double.TryParse(gap, NumberStyles.Float, CultureInfo.InvariantCulture, out var g) ? g : null, steady))
        {
            // Timed to this screen, the picture runs ahead of the sound: mpv's own timing, kept for the next playbacks too.
            _picture = _pictureCap = _settings.Picture = PictureQuality.Standard; _mpv.Picture(PictureQuality.Standard); TrySaveSettings();
            if (PictureChoice.Items.Count > 0) SelectChoice(PictureChoice, PictureQuality.Standard);
            SetNotice(L("Image passée en « Standard » : sur cet écran, l’image allait plus vite que le son (Réglages → Lecture & sous-titres → Image et son).",
                "Picture set to “Standard”: on this screen, the picture ran ahead of the sound (Settings → Playback & subtitles → Picture and sound)."));
            return;
        }
        if (!_pictureWatch.Struggling(DateTimeOffset.UtcNow, (long)_mpv.Number("frame-drop-count"), steady)) return;
        _picture = _pictureCap = lower; _mpv.Picture(lower);
        SetNotice(L($"Image passée en « {PictureQuality.Label(lower)} » : ce PC perdait des images. Jusqu’à la fermeture de Mira (Réglages → Lecture & sous-titres → Image et son).",
            $"Picture set to “{PictureQuality.Label(lower)}”: this PC was dropping frames. Until Mira closes (Settings → Playback & subtitles → Picture and sound)."));
    }
    private string PictureInfo => PictureQuality.Label(_picture) + (_pictureCap == _picture && _picture != PictureQuality.Known(_settings.Picture) ? L(" (allégée)", " (lightened)") : "");
    /// <summary>The sound's delay set in Réglages: kept, and on the video playing at once.</summary>
    private void SetAudioDelay(double seconds)
    {
        _settings.AudioDelay = AudioOutput.Delay(seconds);
        _mpv?.Set("audio-delay", AudioDelaySeconds.ToString(CultureInfo.InvariantCulture));
    }
}
