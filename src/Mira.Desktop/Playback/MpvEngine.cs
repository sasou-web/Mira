using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Mira.Core;

namespace Mira.Desktop.Playback;

public sealed class MpvEngine : MpvClient
{
    /// <summary>
    /// The library chosen in Réglages (<paramref name="custom"/>), as it is: loading it says what is wrong; otherwise Mira's
    /// own, then the first one found in the known places that is built for x64 (<see cref="PortableExecutable.IsX64"/>):
    /// another program's may be 32-bit, and loading it would fail.
    /// </summary>
    public static string? FindLibrary(string? custom = null)
    {
        if (Chosen(custom) is { } chosen && File.Exists(chosen)) return chosen;
        return KnownPlaces().FirstOrDefault(p => File.Exists(p) && PortableExecutable.IsX64(p));
    }
    /// <summary>Where Mira looks for an engine by itself: its own first, then those of other programs.</summary>
    private static string[] KnownPlaces() => [
        // Installed by Mira (Setup's task, Réglages → Lecture, or by itself when only another program's was found), in the
        // profile that updates never touch.
        MpvInstaller.LibraryPath(Services.AppFiles.ProfileDirectory),
        Path.Combine(AppContext.BaseDirectory, "mpv-2.dll"),
        Path.Combine(AppContext.BaseDirectory, "libmpv-2.dll"),
        Path.Combine(AppContext.BaseDirectory, "native", "mpv-2.dll"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Jellyfin MPV Shim", "_internal", "mpv-2.dll"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Jellyfin MPV Shim", "_internal", "mpv-2.dll"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "mpv.net", "libmpv-2.dll"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "mpv.net", "libmpv-2.dll")];
    /// <summary>
    /// The engine really chosen by hand in Réglages; null for none. A path of one of the known places is not a choice:
    /// Réglages showed the engine found and saved it as it was, which tied Mira to another program's engine for good, even
    /// once its own was installed (« Can't play this » on a friend's PC with an old mpv of another program, 2026-12-05).
    /// </summary>
    public static string? Chosen(string? custom) =>
        string.IsNullOrWhiteSpace(custom) || KnownPlaces().Any(p => string.Equals(Path.GetFullPath(p), SafeFullPath(custom.Trim()), StringComparison.OrdinalIgnoreCase)) ? null : custom.Trim();
    private static string SafeFullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
    }
    /// <summary>The engine in use is another program's (found on this PC, not chosen): Mira installs its own beside it.</summary>
    public static bool UsesAnotherProgram(string? custom) =>
        Chosen(custom) is null && FindLibrary(custom) is { } found && !string.Equals(found, MpvInstaller.LibraryPath(Services.AppFiles.ProfileDirectory), StringComparison.OrdinalIgnoreCase);
    /// <param name="picture">« Image » of this playback (<see cref="PictureQuality"/>): the one chosen, or lighter when this PC could not keep up.</param>
    public MpvEngine(IntPtr window, PlayerSettings settings, bool headless = false, string? picture = null) : this(window, settings, headless ? Use.Headless : Use.Video, FindLibrary(settings.MpvPath), picture ?? settings.Picture) { }
    /// <summary>Sound only, on « Sortie audio »: « Tester » of Réglages.</summary>
    public static MpvEngine Sound(PlayerSettings settings) => new(IntPtr.Zero, settings, Use.Sound, FindLibrary(settings.MpvPath), settings.Picture);
    private enum Use { Video, Headless, Sound }
    private MpvEngine(IntPtr window, PlayerSettings settings, Use use, string? path, string picture) : base(path ?? "", Load(path), unload: true)
    {
        try
        {
            if (use == Use.Video) Option("wid", window.ToInt64().ToString(CultureInfo.InvariantCulture));
            // Keeps the screen on and the PC awake while a video plays (mpv's default, made explicit); paused, it may sleep.
            if (use == Use.Video) Option("stop-screensaver", "yes");
            Option("input-vo-keyboard", "yes");
            Option("input-conf", Services.AppFiles.InputConf);
            Option("vo", use == Use.Video ? "gpu-next,gpu" : "null");
            if (use == Use.Headless) Option("ao", "null");
            Option("hwdec", use == Use.Video && settings.HardwareDecoding ? "auto" : "no");
            PlayerOptions(settings);
            if (use == Use.Video) PictureOptions(picture);
            if (use == Use.Video && ShaderFolder() is { } shaders) TryOption("gpu-shader-cache-dir", shaders);
            // Extra mpv options for a diagnosis, MIRA_MPV_OPTIONS="name=value;name=value" (as on the Mac).
            foreach (var pair in (Environment.GetEnvironmentVariable("MIRA_MPV_OPTIONS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
                if (pair.Split('=', 2) is [var name, var value]) Option(name.Trim(), value.Trim());
            Initialize(L("Échec de l’initialisation du rendu mpv.", "mpv’s video rendering couldn’t start."));
            if (use != Use.Headless) AudioMissing = !Audio(settings);
        }
        catch { Dispose(); throw; }
    }
    /// <summary>
    /// mpv's compiled shaders, kept from one playback to the next: without a folder it compiles them all again each time
    /// (the file's start, then the first time at each size), up to half a second on « Maximale » during which mpv cannot
    /// feed the sound. Null when the folder cannot be made: mpv compiles, as before.
    /// </summary>
    public static string? ShaderFolder()
    {
        try { return Directory.CreateDirectory(Path.Combine(Services.AppFiles.ProfileDirectory, "mpv-shaders")).FullName; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
    /// <summary>The device of « Sortie audio » is unplugged: the sound goes to Windows' default.</summary>
    public bool AudioMissing { get; private set; }
    protected override string? AudioDriver => "wasapi";
    /// <summary>
    /// LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR + DEFAULT_DIRS: dependencies beside the chosen DLL, never the current folder or
    /// the PATH.
    /// </summary>
    private static IntPtr Load(string? path)
    {
        if (path is null) throw new FileNotFoundException(L("Moteur mpv introuvable. Indique le fichier mpv-2.dll dans les réglages.", "mpv engine not found. Choose the mpv-2.dll file in Settings."));
        var library = LoadLibraryEx(path, IntPtr.Zero, 0x100 | 0x1000);
        return library != IntPtr.Zero ? library : throw new IOException(L("Impossible de charger mpv. Vérifie que la bibliothèque est en 64 bits et que ses dépendances sont présentes.", "Couldn’t load mpv. Check that the library is 64-bit and that its dependencies are there."));
    }
    protected override string PlaybackFailure => L("mpv n’a pas pu lire ce média. Vérifie l’accès au fichier et la connexion Jellyfin.", "mpv couldn’t play this media. Check access to the file and the connection to Jellyfin.");
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryEx(string file, IntPtr fileHandle, uint flags);
}
