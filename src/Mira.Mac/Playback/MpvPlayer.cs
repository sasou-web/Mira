using System.Runtime.InteropServices;
using Mira.Core;
using static Mira.Core.Lang;

namespace Mira.Mac.Playback;

/// <summary>
/// libmpv for the Mac app: the same playback core as the Windows app (<see cref="MpvClient"/>), with the video drawn by
/// Mira itself through mpv's render API (<see cref="VideoView"/>) instead of an embedded window.
/// </summary>
public sealed class MpvPlayer : MpvClient
{
    /// <summary>
    /// libmpv inside Mira.app (Contents/Frameworks), then the usual install places. <paramref name="custom"/> comes first:
    /// the MIRA_LIBMPV variable, for a build of mpv of one's own.
    /// </summary>
    public static string? FindLibrary(string? custom = null)
    {
        var app = AppContext.BaseDirectory;
        var candidates = new[]
        {
            custom, Environment.GetEnvironmentVariable("MIRA_LIBMPV"),
            Path.GetFullPath(Path.Combine(app, "..", "Frameworks", "libmpv.2.dylib")),
            Path.Combine(app, "libmpv.2.dylib"),
            "/opt/homebrew/lib/libmpv.2.dylib", "/usr/local/lib/libmpv.2.dylib",
            "/usr/lib/x86_64-linux-gnu/libmpv.so.2", "/usr/lib/aarch64-linux-gnu/libmpv.so.2", "/usr/lib64/libmpv.so.2", "/usr/lib/libmpv.so.2"
        };
        return candidates.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
    }

    /// <param name="picture">« Image » (<see cref="PictureQuality"/>) of this playback; null for mpv's own rendering (checks).</param>
    public MpvPlayer(PlayerSettings settings, bool silent = false, string? picture = null) : this(settings, silent ? Use.Silent : Use.Video, picture, FindLibrary(settings.MpvPath)) { }
    /// <summary>Sound only, on « Sortie audio »: « Tester » of Réglages.</summary>
    public static MpvPlayer Sound(PlayerSettings settings) => new(settings, Use.Sound, null, FindLibrary(settings.MpvPath));
    /// <summary>Neither picture nor sound: the devices of « Sortie audio » read while nothing plays.</summary>
    public static MpvPlayer Probe(PlayerSettings settings) => new(settings, Use.Silent, null, FindLibrary(settings.MpvPath), video: false);
    /// <summary>As <see cref="Probe"/>, on another network (the self-check's https:// servers, PlayerSafety).</summary>
    public static MpvPlayer Probe(PlayerSettings settings, Core.Tailscale.TailnetNetwork network) => new(settings, Use.Silent, null, FindLibrary(settings.MpvPath), video: false) { Network = network };
    private enum Use { Video, Silent, Sound }
    // The library stays loaded after the playback: unloading a dylib that registered Objective-C classes is unsafe.
    private MpvPlayer(PlayerSettings settings, Use use, string? picture, string? path, bool video = true)
        : base(path ?? "", NativeLibrary.Load(path ?? throw new FileNotFoundException(L("Le moteur de lecture mpv est introuvable dans Mira.app.", "Mira.app’s mpv playback engine can’t be found."))), unload: false)
    {
        try
        {
            // Frames go to Mira's own view through the render API; mpv opens no window.
            Option("vo", video && use != Use.Sound ? "libmpv" : "null");
            Option("input-vo-keyboard", "no");
            // The media keys are Mira's (MacNowPlaying), never a second listener in mpv: off for libmpv already, said anyway.
            TryOption("input-media-keys", "no");
            if (use == Use.Silent) Option("ao", "null");
            // A log of mpv's own messages, when asked for: MIRA_MPV_LOG=/path/to/mpv.log.
            if (Environment.GetEnvironmentVariable("MIRA_MPV_LOG") is { Length: > 0 } log) { Option("log-file", log); Option("msg-level", "all=v"); }
            Option("hwdec", settings.HardwareDecoding ? "auto-safe" : "no");
            // The colours of the screen: the view sets target-prim to Display P3 on a wide-gamut screen
            // (VideoView.ShowColours), never the screen's ICC profile, which turned the picture grey on a MacBook (M2).
            if (picture is not null) PictureOptions(picture, displaySync: false, deband: false);
            PlayerOptions(settings, use == Use.Video ? Fonts?.Ready() : null);
            // Extra mpv options for a diagnosis, MIRA_MPV_OPTIONS="name=value;name=value".
            foreach (var pair in (Environment.GetEnvironmentVariable("MIRA_MPV_OPTIONS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
                if (pair.Split('=', 2) is [var name, var value]) Option(name.Trim(), value.Trim());
            Initialize(L("Échec de l’initialisation de mpv.", "mpv failed to start."));
            if (use != Use.Silent) AudioMissing = !Audio(settings);
        }
        catch { Dispose(); throw; }
    }
    protected override string PlaybackFailure => L("mpv n’a pas pu lire ce média. Vérifie la connexion au serveur Jellyfin.", "mpv couldn’t play this media. Check the connection to the Jellyfin server.");
    protected override bool SoundlessEndIsEnd => true;
    /// <summary>Mira's subtitle fonts, taken out of the app into the profile for mpv; set as Mira starts, once its profile is known.</summary>
    public static SubtitleFonts? Fonts { get; set; }
    /// <summary>The device of « Sortie audio » is unplugged: the sound goes to the Mac's default output.</summary>
    public bool AudioMissing { get; private set; }
    // Core Audio on a Mac; ALSA where the self-check runs under Linux.
    protected override string? AudioDriver => OperatingSystem.IsMacOS() ? "coreaudio" : "alsa";
}
