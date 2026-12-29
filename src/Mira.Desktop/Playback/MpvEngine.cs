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
    private static (string? Custom, string Own, FileStamp OwnStamp, string Found, FileStamp Stamp)? _found;
    /// <summary>
    /// <see cref="FindLibrary"/> for what Réglages shows (read twice at each opening): the last engine found for the same
    /// choice, while Mira's own engine (first in line, the one its installs and updates replace) and the one found are
    /// still the same files. A look at two files instead of every known place and the found library's header. Nothing
    /// found is never kept. Playback, the engine's refresh and the report always look again (<see cref="FindLibrary"/>).
    /// </summary>
    public static string? Found(string? custom)
    {
        var own = MpvInstaller.LibraryPath(Services.AppFiles.ProfileDirectory);
        if (_found is { } last && last.Custom == custom && last.Own == own && last.OwnStamp == FileStamp.Of(own) && last.Stamp == FileStamp.Of(last.Found)) return last.Found;
        var found = FindLibrary(custom);
        _found = found is null ? null : (custom, own, FileStamp.Of(own), found, FileStamp.Of(found));
        return found;
    }
    /// <summary>A file as it is now: there or not, its time and its size.</summary>
    private readonly record struct FileStamp(bool Exists, DateTime Written, long Length)
    {
        public static FileStamp Of(string path)
        {
            try { var file = new FileInfo(path); return file.Exists ? new(true, file.LastWriteTimeUtc, file.Length) : default; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return default; }
        }
    }
    /// <summary>Where Mira looks for an engine by itself: its own first, then those of other programs.</summary>
    private static string[] KnownPlaces() => [
        // Installed by Mira (Setup's task, Réglages → Lecture & sous-titres, or by itself when only another program's was found), in the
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
    private MpvEngine(IntPtr window, PlayerSettings settings, Use use, string? path, string picture) : base(path ?? "", Load(path), unload: path is null || !IsOwn(path))
    {
        try
        {
            if (use == Use.Video) Option("wid", window.ToInt64().ToString(CultureInfo.InvariantCulture));
            // Keeps the screen on and the PC awake while a video plays (mpv's default, made explicit); paused, it may sleep.
            if (use == Use.Video) Option("stop-screensaver", "yes");
            Option("input-vo-keyboard", "yes");
            // What is dropped on the video is Mira's (MainWindow.PlayerNewSubtitles.cs): mpv would play it in the film's place.
            TryOption("drag-and-drop", "no");
            Option("input-conf", Services.AppFiles.InputConf);
            Option("vo", use == Use.Video ? "gpu-next,gpu" : "null");
            if (use == Use.Headless) Option("ao", "null");
            Option("hwdec", use == Use.Video && settings.HardwareDecoding ? "auto" : "no");
            PlayerOptions(settings, use == Use.Sound ? null : FontFolder());
            if (use == Use.Video) PictureOptions(picture);
            if (use == Use.Video && ShaderFolder() is { } shaders) TryOption("gpu-shader-cache-dir", shaders);
            // Extra mpv options for a diagnosis, MIRA_MPV_OPTIONS="name=value;name=value" (as on the Mac).
            foreach (var pair in (Environment.GetEnvironmentVariable("MIRA_MPV_OPTIONS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
                if (pair.Split('=', 2) is [var name, var value]) Option(name.Trim(), value.Trim());
            Initialize(L("Échec de l’initialisation du rendu mpv.", "mpv’s video rendering couldn’t start."));
            if (use != Use.Headless) AudioMissing = !Audio(settings);
            if (use == Use.Video) Made = Signature(path ?? "", window, picture, settings);
        }
        catch { Dispose(); throw; }
    }
    /// <summary>What this engine was made with, for the next title (<see cref="EngineReuse"/>); null for one without a picture.</summary>
    public EngineReuse.Signature? Made { get; }
    /// <summary>
    /// The signature of an engine made now for a playback (<see cref="EngineReuse.Signature"/>): with the options above set
    /// once per engine by Windows' own player, the keys' file and the shaders' folder.
    /// </summary>
    public static EngineReuse.Signature Signature(string library, IntPtr window, string picture, PlayerSettings settings) =>
        EngineReuse.Signature.Of(library, window.ToInt64(), picture, settings, $"vo=gpu-next,gpu;input-conf={Services.AppFiles.InputConf};shaders={ShaderFolder()}");
    /// <summary>« Sortie audio » checked again for the next title in this engine, as a new engine does once it started.</summary>
    public void CheckAudio(PlayerSettings settings) => AudioMissing = !Audio(settings);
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
    /// <summary>Mira's subtitle fonts, taken out of the app into the profile for mpv, beside its shaders.</summary>
    private static string? FontFolder() => (_fonts ??= new(Path.Combine(Services.AppFiles.ProfileDirectory, "subtitle-fonts"), Views.SubtitleSample.Open)).Ready();
    private static SubtitleFonts? _fonts;
    /// <summary>The device of « Sortie audio » is unplugged: the sound goes to Windows' default.</summary>
    public bool AudioMissing { get; private set; }
    protected override string? AudioDriver => "wasapi";
    /// <summary>
    /// LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR + DEFAULT_DIRS: dependencies beside the chosen DLL, never the current folder or
    /// the PATH. Mira's own engine is the one <see cref="Preload"/> loaded, kept for Mira's life.
    /// </summary>
    private static IntPtr Load(string? path)
    {
        if (path is null) throw new FileNotFoundException(L("Moteur mpv introuvable. Indique le fichier mpv-2.dll dans les réglages.", "mpv engine not found. Choose the mpv-2.dll file in Settings."));
        var library = IsOwn(path) ? Own(path).GetAwaiter().GetResult() : LoadLibraryEx(path, IntPtr.Zero, SearchFlags);
        return library != IntPtr.Zero ? library : throw new IOException(L("Impossible de charger mpv. Vérifie que la bibliothèque est en 64 bits et que ses dépendances sont présentes.", "Couldn’t load mpv. Check that the library is 64-bit and that its dependencies are there."));
    }
    private const uint SearchFlags = 0x100 | 0x1000;
    /// <summary>
    /// Mira's own engine (« data\mpv »), loaded in the background as soon as a title is asked for, while Jellyfin answers,
    /// and never freed (smoothness, 2026-12-06): each playback loaded the library again on the interface's thread, after
    /// Jellyfin had answered (about 0.1 s for libmpv and its libraries under Linux). Another program's engine or one
    /// chosen in Settings is loaded with each playback and freed after it, as before: Mira installs its own beside a
    /// foreign one and plays it from the next playback (2026-12-05). Mira's own is never replaced while Mira runs: a newer
    /// build waits in « mpv-next » for the next start (<see cref="MpvInstaller.ActivatePrepared"/>), and Setup closes Mira.
    /// </summary>
    public static Task Preload(string path) => IsOwn(path) ? Own(path) : Task.CompletedTask;
    private static bool IsOwn(string path) => string.Equals(path, MpvInstaller.LibraryPath(Services.AppFiles.ProfileDirectory), StringComparison.OrdinalIgnoreCase);
    private static readonly Lock s_ownLock = new();
    /// <summary>The load of Mira's own library: its handle, or zero when it failed (tried again by the next playback).</summary>
    private static Task<IntPtr>? s_own;
    private static Task<IntPtr> Own(string path)
    {
        lock (s_ownLock)
        {
            if (s_own is not { } load || load.IsFaulted || load.IsCompletedSuccessfully && load.Result == IntPtr.Zero)
                s_own = load = Task.Run(() => LoadLibraryEx(path, IntPtr.Zero, SearchFlags));
            return load;
        }
    }
    protected override string PlaybackFailure => L("mpv n’a pas pu lire ce média. Vérifie l’accès au fichier et la connexion Jellyfin.", "mpv couldn’t play this media. Check access to the file and the connection to Jellyfin.");
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryEx(string file, IntPtr fileHandle, uint flags);
}
