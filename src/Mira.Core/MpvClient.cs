using System.Globalization;
using System.Runtime.InteropServices;
using Mira.Core.Tailscale;

namespace Mira.Core;

/// <summary>
/// libmpv's client API as both apps use it: options, properties, commands, events, tracks, chapters and the volume above
/// 100 %. Each app loads the library, sets its own options and draws the video its own way (Playback/MpvEngine on
/// Windows, an embedded window; Playback/MpvPlayer on Mac, mpv's render API).
/// </summary>
public abstract unsafe class MpvClient : IDisposable
{
    private IntPtr _library, _handle;
    private readonly bool _unload;
    private readonly delegate* unmanaged[Cdecl]<IntPtr, int> _initialize;
    private readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, int> _setOption, _setProperty;
    private readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr> _get;
    private readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int> _command;
    private readonly delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, int> _commandAsync;
    private readonly delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, int, int> _getAsync;
    private readonly delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, int, IntPtr, int> _setAsync;
    private readonly delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, int, int> _observe;
    private readonly delegate* unmanaged[Cdecl]<IntPtr, void> _free, _destroy;
    private readonly delegate* unmanaged[Cdecl]<IntPtr, double, IntPtr> _wait;
    private readonly delegate* unmanaged[Cdecl]<int, IntPtr> _errorString;
    /// <summary>mpv's last warnings and errors (MPV_EVENT_LOG_MESSAGE), told with a failure (<see cref="PlayerJournal"/>).</summary>
    private readonly Queue<string> _said = new();
    [StructLayout(LayoutKind.Sequential)] private struct MpvEvent { public int Id; public int Error; public ulong Reply; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)] private struct PropertyEvent { public IntPtr Name; public int Format; public IntPtr Data; }
    /// <summary>mpv_format's MPV_FORMAT_STRING: a property as text, as <see cref="Get"/> and <see cref="Set"/> give and take it.</summary>
    private const int TextFormat = 1;
    [StructLayout(LayoutKind.Sequential)] private struct EndFile { public int Reason; public int Error; }
    [StructLayout(LayoutKind.Sequential)] private struct ClientMessage { public int Count; public IntPtr Args; }
    [StructLayout(LayoutKind.Sequential)] private struct LogMessage { public IntPtr Prefix; public IntPtr Level; public IntPtr Text; public int LogLevel; }
    /// <summary>The volume from 0 to 200, and where the part above 100 stands (see <see cref="SetLevel"/>).</summary>
    private double _level;
    private Boost _boost;
    private enum Boost { None, Installed, Unavailable }
    /// <summary>A file is open, so mpv checks a new audio filter before using it.</summary>
    private bool _open;
    /// <summary>Passthrough is on (<see cref="AudioOutput"/>): no boost filter.</summary>
    private bool _passthrough;
    /// <summary>« Son de nuit » chosen (<see cref="NightSound"/>), and where its filter is in mpv's chain.</summary>
    private bool _night;
    private Boost _nightFilter;
    public event Action? FileLoaded;
    public event Action? PlaybackRestarted;
    /// <summary>A file ended: true when it played to its end.</summary>
    public event Action<bool>? Ended;
    /// <summary>A script-message from mpv's input bindings.</summary>
    public event Action<string>? Message;
    public event Action<string>? Error;
    public string LibraryPath { get; }
    /// <summary>The native handle and library, for the render API (Mac).</summary>
    public IntPtr Handle => _handle;
    public IntPtr Library => _library;

    /// <summary>
    /// Creates mpv from <paramref name="library"/>, already loaded from <paramref name="libraryPath"/>, with the options
    /// both apps share. The app then sets its own and calls <see cref="Initialize"/>; <paramref name="unload"/> frees the
    /// library with mpv (never on Mac: unloading a dylib that registered Objective-C classes is unsafe).
    /// </summary>
    protected MpvClient(string libraryPath, IntPtr library, bool unload)
    {
        LibraryPath = libraryPath; _library = library; _unload = unload;
        try
        {
            var create = (delegate* unmanaged[Cdecl]<IntPtr>)Export("mpv_create");
            _initialize = (delegate* unmanaged[Cdecl]<IntPtr, int>)Export("mpv_initialize");
            _setOption = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, int>)Export("mpv_set_option_string");
            _setProperty = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, int>)Export("mpv_set_property_string");
            _get = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)Export("mpv_get_property_string");
            _command = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int>)Export("mpv_command");
            _commandAsync = (delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, int>)Export("mpv_command_async");
            _getAsync = (delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, int, int>)Export("mpv_get_property_async");
            _setAsync = (delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, int, IntPtr, int>)Export("mpv_set_property_async");
            _observe = (delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, int, int>)Export("mpv_observe_property");
            _free = (delegate* unmanaged[Cdecl]<IntPtr, void>)Export("mpv_free");
            _destroy = (delegate* unmanaged[Cdecl]<IntPtr, void>)Export("mpv_terminate_destroy");
            _wait = (delegate* unmanaged[Cdecl]<IntPtr, double, IntPtr>)Export("mpv_wait_event");
            _handle = create(); if (_handle == IntPtr.Zero) throw new IOException(L("mpv n’a pas pu démarrer.", "mpv couldn’t start."));
            // Its warnings and errors, kept to say why a file failed (« Export a report »); an mpv without them says less.
            if (NativeLibrary.TryGetExport(_library, "mpv_error_string", out var errorString)) _errorString = (delegate* unmanaged[Cdecl]<int, IntPtr>)errorString;
            if (NativeLibrary.TryGetExport(_library, "mpv_request_log_messages", out var requestLog))
                using (var level = new Utf8("warn")) ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int>)requestLog)(_handle, level);
            Option("config", "no"); Option("terminal", "no"); Option("osc", "no"); Option("idle", "yes");
            Option("keep-open", "no"); Option("input-default-bindings", "no");
            // https://: the server's certificate checked before anything is sent, the token first (mpv checks nothing by
            // default). The authorities trusted are those .NET accepted for the server (ServerTrust, set by Load).
            Option("tls-verify", "yes");
            // A stream that fails is Jellyfin's, never a web page for yt-dlp: mpv would run any found in the PATH.
            TryOption("ytdl", "no");
            // In the audio's language, forced subtitles only (signs, a line in another language); mpv 0.37 and older know
            // only yes or no. Only mpv's first guess: Mira chooses the subtitles once the file is loaded
            // (ChooseStartSubtitles), mpv 0.38 and later keeping no full subtitles for audio in any language of slang.
            if (!TryOption("subs-with-matching-audio", "forced")) TryOption("subs-with-matching-audio", "no");
        }
        catch { Dispose(); throw; }
    }
    public IntPtr Export(string name) => NativeLibrary.GetExport(_library, name);
    protected void Option(string name, string value)
    {
        using var n = new Utf8(name); using var v = new Utf8(value);
        if (_setOption(_handle, n, v) < 0) throw new IOException(L($"Option mpv indisponible : {name}.", $"mpv option unavailable: {name}."));
    }
    /// <summary>An option an older mpv, chosen by hand, may not know: left out rather than stopping the playback.</summary>
    protected bool TryOption(string name, string value)
    {
        using var n = new Utf8(name); using var v = new Utf8(value);
        return _setOption(_handle, n, v) >= 0;
    }
    /// <summary>The options set from Réglages: volume, preferred languages, and the subtitles' size and style.</summary>
    /// <param name="fonts">The folder of Mira's subtitle fonts (<see cref="SubtitleFonts.Ready"/>), read once as mpv starts: always given, a font may be chosen during the film.</param>
    protected void PlayerOptions(PlayerSettings settings, string? fonts = null)
    {
        if (fonts is not null) TryOption("sub-fonts-dir", fonts);
        _level = VolumeBoost.Clamp(settings.Volume);
        // Room for mpv's own volume above 100, used only by an mpv without the boost filter.
        Option("volume-max", Format(VolumeBoost.Maximum));
        Option("volume", _volume = Format(VolumeBoost.Split(_level).Volume));
        Option("alang", settings.AudioLanguage); Option("slang", settings.SubtitleLanguage);
        foreach (var (name, value) in SubtitleStyle.Options(settings))
            if (value is not null) TryOption(name, value);
        _subtitleSize = settings.SubtitleSize;
    }
    /// <summary>
    /// The subtitles' size and style changed while a video plays: each option set again, mpv's own default where Mira
    /// sets none (so a box turned off goes away). One this mpv does not know is left out.
    /// </summary>
    public void StyleSubtitles(PlayerSettings settings)
    {
        var bold = Get("sub-ass-style-overrides");
        foreach (var (name, value) in SubtitleStyle.Options(settings))
            if ((value ?? Get($"option-info/{name}/default-value")) is { } text) Set(name, text);
        _subtitleSize = settings.SubtitleSize; ApplySubtitleScale();
        // The bold of an ASS makes mpv start its track afresh, the lines already on screen forgotten (an anime's sign, until
        // a jump). The track chosen again: mpv reads it from before them, the film not disturbed.
        if (Get("sub-ass-style-overrides") != bold && Get("sid") is { } track && int.TryParse(track, out _) && Set("sid", "no")) Set("sid", track);
    }
    /// <summary>The subtitles shown are pictures (PGS, DVD), told by mpv at each change of track (<see cref="Poll"/>).</summary>
    public bool PictureSubtitles { get; private set; }
    private int _subtitleSize = SubtitleStyle.DefaultSize;
    /// <summary>What the window asks (<see cref="ScaleSubtitles"/>), and mpv's sub-scale as last set by Mira, the only one to set it.</summary>
    private double _windowScale = 1, _subtitleScale = 1;
    /// <summary>
    /// The subtitles larger for a small window (<see cref="PictureInPicture.SubtitleScale"/>), 1 in Mira's own: mpv's
    /// sub-scale, which also holds the size chosen in Réglages for subtitles in pictures (<see cref="SubtitleStyle.PictureScale"/>).
    /// </summary>
    public void ScaleSubtitles(double window) { _windowScale = window; ApplySubtitleScale(); }
    private void ApplySubtitleScale()
    {
        var scale = PictureSubtitles ? SubtitleStyle.PictureScale(_subtitleSize, _windowScale) : _windowScale;
        if (scale == _subtitleScale) return;
        // While mpv opens the file (it picks its tracks then), a set would wait for its core.
        if (Opening) { _subtitleScale = scale; _ = SetAsync("sub-scale", Format(scale)); }
        else if (Set("sub-scale", Format(scale))) _subtitleScale = scale;
    }
    /// <summary>« Image » (<see cref="PictureQuality"/>) before the playback starts; an option this mpv does not know is left out.</summary>
    protected void PictureOptions(string? level, bool displaySync = true, bool deband = true)
    {
        foreach (var (name, value) in PictureQuality.Options(level, displaySync, deband))
            if (value is not null) TryOption(name, value);
    }
    /// <summary>
    /// « Image » changed while a video plays (only ever to a lighter level: <see cref="PictureWatch"/>): each option set
    /// again, mpv's own default where the level sets none.
    /// </summary>
    public void Picture(string? level, bool displaySync = true, bool deband = true)
    {
        foreach (var (name, value) in PictureQuality.Options(level, displaySync, deband))
            if ((value ?? Get($"option-info/{name}/default-value")) is { } text) Set(name, text);
    }
    /// <summary>The mpv output whose devices Mira lists (« wasapi » on Windows); none, only the system's default device.</summary>
    protected virtual string? AudioDriver => null;
    /// <summary>The sound devices the system has now (<see cref="AudioOutput.Devices"/>).</summary>
    public IReadOnlyList<(string Name, string Label)> AudioDevices() => AudioDriver is { } driver ? AudioOutput.Devices(Get("audio-device-list"), driver) : [];
    /// <summary>
    /// « Sortie audio » (<see cref="AudioOutput"/>), after <see cref="Initialize"/>: channels, passthrough, and the
    /// device chosen while the system has it, else its default. While a video plays, the device and channels change at
    /// once and passthrough with the next file or audio track (mpv decides it when it opens the decoder). Only what
    /// changed is set: each one reopens the sound. False when the device chosen is not there.
    /// </summary>
    public bool Audio(PlayerSettings settings)
    {
        foreach (var (name, value) in AudioOutput.Options(settings))
            if ((value ?? Get($"option-info/{name}/default-value")) is { } text && Get(name) != text) Set(name, text);
        _passthrough = AudioOutput.Codecs(settings.AudioPassthrough) is not null; ApplyLevel();
        _night = settings.NightSound; ApplyNight();
        // The system's default: no need to list the devices (AudioOutput.Chosen).
        var device = AudioOutput.Chosen(settings.AudioDevice) ? AudioOutput.Device(settings.AudioDevice, AudioDevices()) : AudioOutput.Default;
        if (Get("audio-device") != device) Set("audio-device", device);
        return device == settings.AudioDevice || settings.AudioDevice is "" or AudioOutput.Default;
    }
    /// <summary>
    /// The call into mpv under way, if any (« get track-list », « command loadfile », « destroy »): each of them waits for
    /// mpv's own thread, so a window that stops answering while one is set is held by mpv. Read by the watchdog of the
    /// interface's thread (UiWatchdog on Windows), from its own thread: two plain fields, a torn pair costs only a word.
    /// </summary>
    public static string? NativeCall => s_callKind is { } kind ? kind + (s_callName is { } name ? " " + name : "") : null;
    private static volatile string? s_callKind, s_callName;
    /// <summary>For the checks: each call into mpv, on the thread that made it, with how long it took (ms).</summary>
    public static Action<string, double>? Called { get; set; }
    [ThreadStatic] private static long t_callAt;
    private static void Calling(string? kind, string? name = null)
    {
        if (Called is { } called)
        {
            if (kind is not null) t_callAt = System.Diagnostics.Stopwatch.GetTimestamp();
            else if (NativeCall is { } done) called(done, System.Diagnostics.Stopwatch.GetElapsedTime(t_callAt).TotalMilliseconds);
        }
        s_callName = name; s_callKind = kind;
    }
    protected void Initialize(string failure)
    {
        Calling("initialize");
        try { if (_initialize(_handle) < 0) throw new IOException(failure); } finally { Calling(null); }
        // The format of the subtitles shown, at each change: those in pictures get their size another way (ApplySubtitleScale).
        // An mpv without this property says nothing: they keep their own size.
        using (var codec = new Utf8("current-tracks/sub/codec")) _observe(_handle, 0, codec, TextFormat);
        // As a new engine has them, for the next title in this one (ResetForNextTitle).
        _fresh = [.. TitleOptions.Select(name => (name, Get(name)))];
    }
    /// <summary>
    /// The options a title may leave on mpv, that a new engine would not have (smoothness lot 7): the subtitles' delay and
    /// speed (« Sync automatically »), the speed (a group's catch-up), the loop (checks), the read-ahead, external files
    /// and certificate authorities of the file before (<see cref="Load"/>), the languages (the series' audio first), and
    /// what the checks set (cache, subtitles hidden). Track choices (aid, sid) are mpv's own again at each file since
    /// mpv 0.33, and the external subtitles go with their file.
    /// </summary>
    public static readonly IReadOnlyList<string> TitleOptions = ["sub-delay", "sub-speed", "speed", "loop-file", "demuxer-readahead-secs", "demuxer-max-bytes", "cache-secs",
        "sub-auto", "cover-art-auto", "tls-ca-file", "alang", "slang", "sub-visibility"];
    private (string Name, string? Value)[] _fresh = [];
    /// <summary>
    /// Each of <see cref="TitleOptions"/> back to what it was once mpv started, before the next title goes into this
    /// engine (<see cref="EngineReuse"/>). False when mpv refused one: the next title then gets a new engine.
    /// </summary>
    public bool ResetForNextTitle()
    {
        var done = _handle != IntPtr.Zero;
        foreach (var (name, value) in _fresh)
            if (value is not null && Get(name) != value && !Set(name, value)) done = false;
        return done;
    }
    public bool Set(string name, string value)
    {
        if (_handle == IntPtr.Zero) return false;
        using var n = new Utf8(name); using var v = new Utf8(value);
        Calling("set", name); WhileOpening("set", name);
        try { var done = _setProperty(_handle, n, v) >= 0; if (done) Asked(name, value); return done; } finally { Calling(null); }
    }
    /// <summary>
    /// mpv's pause as Mira last set it (<see cref="Load"/>, a set of « pause »), known without asking mpv. Until the file
    /// of a load has loaded it is mpv's own: mpv pauses by itself only at a file's end (keep-open, off here) or on a frame
    /// step (which Mira asks for only once the file is loaded, after pausing it), and its keys are sent to Mira
    /// (input-default-bindings off). Read where asking mpv would wait for its core (<see cref="Opening"/>).
    /// </summary>
    public bool PauseAsked { get; private set; }
    private void Asked(string name, string value) { if (name == "pause") PauseAsked = value == "yes"; }
    public string? Get(string name)
    {
        if (_handle == IntPtr.Zero) return null;
        using var n = new Utf8(name);
        Calling("get", name); WhileOpening("get", name);
        IntPtr result;
        try { result = _get(_handle, n); } finally { Calling(null); }
        if (result == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUTF8(result); } finally { _free(result); }
    }
    public double Number(string name, double fallback = 0) => double.TryParse(Get(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    public bool Flag(string name) => Get(name) == "yes";
    public void Command(params string[] arguments)
    {
        // A native call on a destroyed handle would end the whole process, not just this playback.
        if (_handle == IntPtr.Zero) throw new IOException(L("La lecture est arrêtée.", "Playback is stopped."));
        if (!Run(arguments)) throw new IOException(L("La commande de lecture a échoué.", "The playback command failed."));
    }
    public bool TryCommand(params string[] arguments) => _handle != IntPtr.Zero && Run(arguments);
    /// <summary>
    /// A command that may wait for the network (« sub-add » of a file on Jellyfin), sent without waiting: mpv runs it on
    /// its own thread and <see cref="Poll"/> reads its reply. With <see cref="Command"/>, the caller's thread waits until
    /// the file is open, up to mpv's network timeout (60 s), and a conversion's text subtitles wait for Jellyfin to extract
    /// them first: minutes for a large film on a hard disk, a window that « doesn't respond » all along while the film plays.
    /// True once mpv did it; false if it failed, or if mpv was destroyed before answering.
    /// </summary>
    public Task<bool> CommandAsync(params string[] arguments)
    {
        if (_handle == IntPtr.Zero) return Task.FromResult(false);
        var id = ++_lastReply;
        var reply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _replies[id] = reply;
        // mpv copies the arguments before it returns.
        if (!Run(arguments, id)) { _replies.Remove(id); reply.TrySetResult(false); }
        return reply.Task;
    }
    /// <summary>Commands sent by <see cref="CommandAsync"/> that mpv has not answered yet, by their reply number.</summary>
    private readonly Dictionary<ulong, TaskCompletionSource<bool>> _replies = [];
    private ulong _lastReply;
    private bool Run(string[] arguments, ulong? reply = null)
    {
        var pointers = arguments.Select(Marshal.StringToCoTaskMemUTF8).ToArray();
        var array = Marshal.AllocHGlobal((pointers.Length + 1) * IntPtr.Size);
        try
        {
            for (var i = 0; i < pointers.Length; i++) Marshal.WriteIntPtr(array, i * IntPtr.Size, pointers[i]);
            Marshal.WriteIntPtr(array, pointers.Length * IntPtr.Size, IntPtr.Zero);
            Calling(reply is null ? "command" : "command-async", arguments.Length > 0 ? arguments[0] : null);
            if (reply is null) WhileOpening("command", arguments.Length > 0 ? arguments[0] : null);
            try { return (reply is { } id ? _commandAsync(_handle, id, array) : _command(_handle, array)) >= 0; } finally { Calling(null); }
        }
        finally { foreach (var p in pointers) Marshal.FreeCoTaskMem(p); Marshal.FreeHGlobal(array); }
    }
    /// <summary>
    /// A property read without waiting (mpv_get_property_async): mpv reads it at the next pause of its core, where a
    /// <see cref="Get"/> would have waited for it, and <see cref="Poll"/> brings the answer. Null for a property mpv does
    /// not have now, or an mpv destroyed before answering. For <see cref="Opening"/>, when each call waits for mpv's core.
    /// </summary>
    public Task<string?> GetAsync(string name)
    {
        if (_handle == IntPtr.Zero) return Task.FromResult<string?>(null);
        var id = ++_lastReply;
        var reply = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _reads[id] = reply;
        using var n = new Utf8(name);
        Calling("get-async", name);
        try { if (_getAsync(_handle, id, n, TextFormat) < 0) { _reads.Remove(id); reply.TrySetResult(null); } } finally { Calling(null); }
        return reply.Task;
    }
    /// <summary>Several properties read without waiting (<see cref="GetAsync"/>), in one pause of mpv's core: their answers in the same order.</summary>
    public Task<string?[]> ReadAsync(params string[] names) => Task.WhenAll(names.Select(GetAsync));
    /// <summary>
    /// A property set without waiting (mpv_set_property_async; mpv copies the value before it returns): done in the order
    /// asked, with the commands of <see cref="CommandAsync"/>, at the next pause of mpv's core. True once mpv set it.
    /// A synchronous call made meanwhile goes before it: whatever reads it back waits for this answer first.
    /// </summary>
    public Task<bool> SetAsync(string name, string value)
    {
        if (_handle == IntPtr.Zero) return Task.FromResult(false);
        var id = ++_lastReply;
        var reply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _sets[id] = reply;
        using var n = new Utf8(name); using var v = new Utf8(value);
        var slot = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(slot, v);
            Calling("set-async", name);
            try { if (_setAsync(_handle, id, n, TextFormat, slot) < 0) { _sets.Remove(id); reply.TrySetResult(false); } else Asked(name, value); } finally { Calling(null); }
        }
        finally { Marshal.FreeHGlobal(slot); }
        return reply.Task;
    }
    /// <summary>Reads and sets mpv has not answered yet (<see cref="GetAsync"/>, <see cref="SetAsync"/>), by their reply number.</summary>
    private readonly Dictionary<ulong, TaskCompletionSource<string?>> _reads = [];
    private readonly Dictionary<ulong, TaskCompletionSource<bool>> _sets = [];
    /// <summary>
    /// mpv opens the file of the last <see cref="Load"/>: from the load to its first picture (its first playback-restart),
    /// its end or the engine's release. Meanwhile its core opens the stream, the decoders and the outputs, decodes up to
    /// the place asked for, and a synchronous call (<see cref="Get"/>, <see cref="Set"/>, <see cref="Command"/>) waits for
    /// it between two steps of its loop: up to a tenth of a second each while it decodes (libmpv 0.37 under Linux, a 4K
    /// HEVC file opened 9.5 s from its keyframe), longer while an output opens. The ten calls Windows made when the file
    /// loaded held its window 0.4 to 0.9 s between two episodes on the Dell (2026-12-07): what is read then goes through
    /// <see cref="GetAsync"/>, the rest waits for <see cref="Opened"/>.
    /// </summary>
    public bool Opening => _opening is { Task.IsCompleted: false };
    /// <summary>Done when the file of the last <see cref="Load"/> showed its first picture, ended, was replaced, or mpv was let go.</summary>
    public Task Opened => _opening?.Task ?? Task.CompletedTask;
    private TaskCompletionSource? _opening;
    /// <summary>Files loaded so far (<see cref="Load"/>): an answer read for one file is not another's.</summary>
    public int Loads { get; private set; }
    /// <summary>
    /// The synchronous calls made while the file of the last <see cref="Load"/> opened (« get time-pos »): each one waited
    /// for mpv's core. The checks require none on Windows' next title; only the first few are named.
    /// </summary>
    public IReadOnlyList<string> CalledWhileOpening => _calledWhileOpening;
    private readonly List<string> _calledWhileOpening = [];
    private void WhileOpening(string kind, string? name)
    {
        if (Opening && _calledWhileOpening.Count < 24) _calledWhileOpening.Add(name is null ? kind : kind + " " + name);
    }
    /// <summary>The way mpv's requests go: Mira's Tailscale node for a device of the tailnet, straight otherwise.</summary>
    public TailnetNetwork Network { get; init; } = TailnetNetwork.Default;
    /// <summary>The node's proxy credentials, sent ahead with each request of the open file (http:// only).</summary>
    private string? _proxyAuthorization;
    /// <param name="paused">Opened paused: « Regarder ensemble » plays it when the group does.</param>
    /// <exception cref="TailnetException">The file is on a device of the tailnet that Mira's node cannot reach now.</exception>
    public void Load(string location, double startSeconds, string? authorization = null, bool paused = false)
    {
        var url = Uri.TryCreate(location, UriKind.Absolute, out var parsed) && parsed.Scheme is "http" or "https" ? parsed : null;
        var node = url is null ? null : Network.ForPlayer(url);
        Set("http-proxy", node?.Proxy ?? "");
        if (url?.Scheme == "https") Set("tls-ca-file", Network.Trust.File());
        _proxyAuthorization = url?.Scheme == "http" ? node?.Authorization : null;
        SetAuthorization(authorization);
        // A file read directly (Jellyfin on this computer, a copy kept, a share; 2026-12-06): mpv's cache is for network
        // streams only, and without it mpv read one second ahead, so a slow disk or a share made the picture stutter. The
        // subtitles and covers beside it are left to Mira, which adds Jellyfin's or the copy's (each was listed twice).
        // A network stream keeps mpv's values, and those a check sets.
        if (url is null) { Set("demuxer-readahead-secs", "20"); Set("sub-auto", "no"); Set("cover-art-auto", "no"); }
        Set("start", Format(startSeconds)); Set("pause", paused ? "yes" : "no");
        _open = false;
        Command("loadfile", location, "replace");
        // Its number in mpv's playlist (mpv 0.33 and later; none before): the events of the file before it are told apart.
        _loadedEntry = long.TryParse(Get("playlist/0/id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var entry) ? entry : -1;
        // Opening until its first picture (Opening); whatever awaited the file before goes on.
        _opening?.TrySetResult(); _opening = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _calledWhileOpening.Clear(); Loads++;
    }
    /// <summary>The playlist entry of the last <see cref="Load"/>, and the one mpv started last (MPV_EVENT_START_FILE); -1: unknown.</summary>
    private long _loadedEntry = -1, _startedEntry = -1;
    /// <summary>
    /// This mpv numbers its files (mpv 0.33 and later): the entry of the last <see cref="Load"/> was read, and mpv said
    /// which file it started. Then <see cref="OfLastLoad"/> is exact.
    /// </summary>
    public bool KnowsFiles => _loadedEntry >= 0 && _startedEntry >= 0;
    /// <summary>
    /// The event being read (in <see cref="Poll"/>) is of the file loaded last: a file replaced by « loadfile … replace »
    /// still sends its end, or a late playback-restart, before the next one starts. Always true with an mpv that does not
    /// number its files.
    /// </summary>
    public bool OfLastLoad => !KnowsFiles || _startedEntry == _loadedEntry;
    /// <summary>
    /// The headers of mpv's requests from now on (subtitles added to the open file too): Jellyfin's token, and the
    /// node's proxy credentials when the file goes through it. Tokens are sent as request headers, never in media URLs,
    /// logs or shell commands.
    /// </summary>
    public void SetAuthorization(string? authorization) => Set("http-header-fields", HeaderFields(authorization));
    /// <summary><see cref="SetAuthorization"/> without waiting (<see cref="SetAsync"/>): before the commands sent after it.</summary>
    public Task<bool> SetAuthorizationAsync(string? authorization) => SetAsync("http-header-fields", HeaderFields(authorization));
    private string HeaderFields(string? authorization)
    {
        // A list separated by commas: those of Jellyfin's header are escaped (Base64 has none).
        var fields = new List<string>(2);
        if (authorization is not null) fields.Add("Authorization: " + authorization.Replace(",", "\\,"));
        if (_proxyAuthorization is not null) fields.Add("Proxy-Authorization: " + _proxyAuthorization);
        return string.Join(",", fields);
    }
    /// <summary>The volume as the slider shows it, from 0 to <see cref="VolumeBoost.Maximum"/>.</summary>
    public double Level => _level;
    /// <summary>
    /// Sets the volume from 0 to 200. Above 100, mpv stays at 100 and the boost filter adds the rest, limited so that
    /// nothing clips. The filter is added while a file is open, when mpv checks it: an mpv without it refuses it and
    /// keeps playing, and Mira then falls back on mpv's own volume above 100.
    /// </summary>
    public void SetLevel(double level) { _level = VolumeBoost.Clamp(level); ApplyLevel(); }
    private void ApplyLevel(bool loading = false)
    {
        if (_handle == IntPtr.Zero) return;
        var (volume, gain) = VolumeBoost.Split(_level);
        // What goes untouched to an amplifier cannot go through a filter: mpv's own volume, which PCM still follows.
        if (_passthrough && _boost == Boost.Installed && TryCommand("af", "remove", "@" + VolumeBoost.Label)) _boost = Boost.None;
        if (_boost == Boost.Unavailable || _passthrough) { SetVolume(Format(_level)); return; }
        SetVolume(Format(volume));
        // Back to 100 or less: a new file starts without the filter; the open one keeps it at gain 1, without a gap.
        if (_boost == Boost.Installed && gain <= 1 && (loading || !_open))
        { if (TryCommand("af", "remove", "@" + VolumeBoost.Label)) _boost = Boost.None; }
        // Live while the audio plays; otherwise the filter's own settings are what the next file starts with.
        else if (_boost == Boost.Installed)
        { if (!TryCommand("af-command", VolumeBoost.Label, "volume", VolumeBoost.Gain(gain), VolumeBoost.Target)) PutBoost(gain); }
        else if (gain > 1 && _open)
        {
            if (PutBoost(gain)) _boost = Boost.Installed;
            else { _boost = Boost.Unavailable; SetVolume(Format(_level)); }
        }
    }
    /// <summary>mpv's volume as last set by Mira, the only one to set it; mpv keeps it from one file to the next.</summary>
    private string? _volume;
    /// <summary>
    /// mpv's volume, set only when it changes. Each file's load set the same volume again, a call that waited for mpv's
    /// core while it opened the file (<see cref="Opening"/>).
    /// </summary>
    private void SetVolume(string value) { if (value != _volume && Set("volume", value)) _volume = value; }
    /// <summary>
    /// The boost at the end of mpv's chain, in place of the one there: « set » would replace the whole chain, « Son de
    /// nuit » with it, and « add » of a label already there is not sure to replace it.
    /// </summary>
    private bool PutBoost(double gain) { TryCommand("af", "remove", "@" + VolumeBoost.Label); return TryCommand("af", "add", VolumeBoost.Filter(gain)); }
    /// <summary>« Son de nuit » chosen and the filter refused by this mpv (one without lavfi's acompressor): the menu says so.</summary>
    public bool NightSoundRefused => _nightFilter == Boost.Unavailable;
    /// <summary>« Son de nuit » chosen or not while a video plays: on or off at once.</summary>
    public void NightSoundChosen(bool on) { _night = on; ApplyNight(); }
    /// <summary>« Son de nuit » playing now: its filter is in mpv's chain.</summary>
    public bool NightSoundOn => _nightFilter == Boost.Installed;
    /// <summary>
    /// « Son de nuit » on or off at once, without a gap. Added at the head of the chain (before the boost) while a file
    /// is open, when mpv checks it, as the boost is; it stays there for the next files. Taken out for passthrough.
    /// </summary>
    private void ApplyNight()
    {
        if (_handle == IntPtr.Zero) return;
        if (!_night || _passthrough)
        {
            if (_nightFilter == Boost.Installed && TryCommand("af", "remove", "@" + NightSound.Label)) _nightFilter = Boost.None;
            // Chosen again later: this mpv is asked again.
            else if (_nightFilter == Boost.Unavailable && !_night) _nightFilter = Boost.None;
            return;
        }
        if (_nightFilter != Boost.None || !_open) return;
        _nightFilter = TryCommand("af", "pre", NightSound.Filter) ? Boost.Installed : Boost.Unavailable;
    }
    private static string Format(double value) => value.ToString(CultureInfo.InvariantCulture);
    /// <summary>What <see cref="Error"/> says when mpv could not play the file.</summary>
    protected abstract string PlaybackFailure { get; }
    /// <summary>
    /// A file that ends because no sound output could open (none plugged in, or AirPlay gone) played its picture to the
    /// end: that is the end of the file, not a failure to play it (Mac).
    /// </summary>
    protected virtual bool SoundlessEndIsEnd => false;
    /// <summary>How mpv's MPV_EVENT_END_FILE ends a file: played to its end, or failed (a reason and an error of libmpv).</summary>
    public static (bool Ended, bool Failed) Ending(int reason, int error, bool soundlessEndIsEnd)
    {
        // MPV_END_FILE_REASON_EOF = 0, MPV_END_FILE_REASON_ERROR = 4; MPV_ERROR_AO_INIT_FAILED = -14.
        var soundless = soundlessEndIsEnd && reason == 4 && error == -14;
        return (reason == 0 || soundless, reason == 4 && !soundless);
    }
    /// <summary>Reads mpv's pending events; called by the player's timer on the UI thread.</summary>
    public void Poll()
    {
        if (_handle == IntPtr.Zero) return;
        for (var i = 0; i < 40 && _handle != IntPtr.Zero; i++)
        {
            var p = _wait(_handle, 0); if (p == IntPtr.Zero) break;
            var ev = Marshal.PtrToStructure<MpvEvent>(p); if (ev.Id == 0) break;
            // MPV_EVENT_COMMAND_REPLY: a command of CommandAsync done (error < 0: it failed).
            if (ev.Id == 5) { if (_replies.Remove(ev.Reply, out var reply)) reply.TrySetResult(ev.Error >= 0); }
            // MPV_EVENT_GET_PROPERTY_REPLY: a read of GetAsync, as text (mpv_event_property); an error, a property mpv has not.
            else if (ev.Id == 3) { if (_reads.Remove(ev.Reply, out var read)) read.TrySetResult(ev.Error >= 0 ? Text(ev.Data) : null); }
            // MPV_EVENT_SET_PROPERTY_REPLY: a set of SetAsync done (error < 0: refused).
            else if (ev.Id == 4) { if (_sets.Remove(ev.Reply, out var set)) set.TrySetResult(ev.Error >= 0); }
            // MPV_EVENT_PROPERTY_CHANGE: the only property observed, the format of the subtitles shown (none: no text).
            else if (ev.Id == 22) { PictureSubtitles = SubtitleSyncText.IsPicture(Text(ev.Data)); ApplySubtitleScale(); }
            // MPV_EVENT_START_FILE: mpv_event_start_file's playlist_entry_id (mpv 0.33 and later; no data before).
            else if (ev.Id == 6) _startedEntry = ev.Data != IntPtr.Zero ? Marshal.ReadInt64(ev.Data) : -1;
            else if (ev.Id == 8) { _open = true; ApplyLevel(loading: true); ApplyNight(); FileLoaded?.Invoke(); }
            // The first picture of the file loaded last: no longer opening; then the handlers, which may call mpv as they like.
            else if (ev.Id == 21) { if (OfLastLoad) _opening?.TrySetResult(); PlaybackRestarted?.Invoke(); }
            else if (ev.Id == 7 && ev.Data != IntPtr.Zero)
            {
                var end = Marshal.PtrToStructure<EndFile>(ev.Data); _open = false;
                if (OfLastLoad) _opening?.TrySetResult();
                var (ended, failed) = Ending(end.Reason, end.Error, SoundlessEndIsEnd);
                if (failed)
                {
                    PlayerJournal.Add(DateTimeOffset.Now, PlayerJournal.Failure(end.Error, _errorString == null ? null : Marshal.PtrToStringUTF8(_errorString(end.Error)), _said));
                    Error?.Invoke(PlaybackFailure);
                }
                _said.Clear();
                Ended?.Invoke(ended);
            }
            // MPV_EVENT_LOG_MESSAGE: « [ffmpeg] tcp: Connection timed out », the newest few kept.
            else if (ev.Id == 2 && ev.Data != IntPtr.Zero)
            {
                var log = Marshal.PtrToStructure<LogMessage>(ev.Data);
                _said.Enqueue($"[{Marshal.PtrToStringUTF8(log.Prefix)}] {Marshal.PtrToStringUTF8(log.Text)?.TrimEnd()}");
                while (_said.Count > PlayerJournal.Said) _said.Dequeue();
            }
            else if (ev.Id == 16 && ev.Data != IntPtr.Zero)
            {
                var message = Marshal.PtrToStructure<ClientMessage>(ev.Data);
                if (message.Count > 0) Message?.Invoke(Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(message.Args)) ?? "");
            }
        }
    }
    /// <summary>The text of a property's answer (mpv_event_property with MPV_FORMAT_STRING: its data points to the text).</summary>
    private static string? Text(IntPtr data)
    {
        if (data == IntPtr.Zero) return null;
        var property = Marshal.PtrToStructure<PropertyEvent>(data);
        return property.Format == TextFormat && property.Data != IntPtr.Zero && Marshal.ReadIntPtr(property.Data) is var text && text != IntPtr.Zero ? Marshal.PtrToStringUTF8(text) : null;
    }
    /// <summary>Audio and subtitle tracks, named for the menu: title or language first, then codec and channels.</summary>
    public List<MpvTrack> Tracks() => MpvLists.Tracks(Get("track-list"));
    /// <summary>Chapters stored in the media file itself (Matroska/MP4 chapter titles and times).</summary>
    public List<ChapterMark> Chapters() => MpvLists.Chapters(Get("chapter-list"));
    /// <summary>
    /// The subtitles a file starts with by the settings' languages, chosen by Mira (<see cref="StartSubtitles"/>) once
    /// Jellyfin's external ones are added: mpv never picks a track added after the file loaded, and its own rule turns off
    /// the full subtitles of a film whose audio's language is anywhere in its slang. False: mpv's choice is left.
    /// </summary>
    public bool ChooseStartSubtitles(string? order, IReadOnlyCollection<string>? forcedFiles = null)
    {
        if (StartSubtitles.ForMpv(Get("track-list"), order, forcedFiles) is not { } sid) return false;
        if (sid != (Get("sid") ?? "no")) Set("sid", sid);
        return true;
    }
    /// <summary>Destroys mpv (on Mac, after the view's render context: VideoView.Release).</summary>
    public void Dispose() => Release()();
    /// <summary>
    /// <see cref="Dispose"/> in two halves. Here, on the thread that uses the engine: mpv is let go, every later call does
    /// nothing and the replies still awaited are false. The action returned destroys it, on any thread, once:
    /// mpv_terminate_destroy waits for mpv's threads and outputs (tens to hundreds of milliseconds), the Mac's player
    /// does it off the interface's thread (PlayerPage.Destroy).
    /// </summary>
    public Action Release()
    {
        foreach (var reply in _replies.Values) reply.TrySetResult(false);
        foreach (var read in _reads.Values) read.TrySetResult(null);
        foreach (var set in _sets.Values) set.TrySetResult(false);
        _replies.Clear(); _reads.Clear(); _sets.Clear(); _opening?.TrySetResult();
        var handle = Interlocked.Exchange(ref _handle, IntPtr.Zero);
        return () =>
        {
            if (handle != IntPtr.Zero && _destroy != null) { Calling("destroy"); try { _destroy(handle); } finally { Calling(null); } handle = IntPtr.Zero; }
            if (_unload && Interlocked.Exchange(ref _library, IntPtr.Zero) is var library && library != IntPtr.Zero) NativeLibrary.Free(library);
            GC.SuppressFinalize(this);
        };
    }

    /// <summary>A UTF-8 copy of a string for one native call.</summary>
    private readonly struct Utf8 : IDisposable
    {
        private readonly IntPtr _pointer;
        public Utf8(string value) => _pointer = Marshal.StringToCoTaskMemUTF8(value);
        public static implicit operator IntPtr(Utf8 value) => value._pointer;
        public void Dispose() => Marshal.FreeCoTaskMem(_pointer);
    }
}
