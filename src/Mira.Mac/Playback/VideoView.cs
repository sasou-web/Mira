using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Mira.Mac.Playback;

/// <summary>Where mpv draws the video: OpenGL first, software when the window has no OpenGL.</summary>
public interface IVideoSurface
{
    Control View { get; }
    /// <summary>
    /// Connects <paramref name="player"/>'s frames to this view; true once mpv's render context exists. mpv needs it
    /// before a file opens, or it plays without picture.
    /// </summary>
    Task<bool> AttachAsync(MpvPlayer player);
    /// <summary>Frees mpv's render context. Required before <see cref="MpvPlayer.Dispose"/>, which would wait for it forever.</summary>
    void Release();
    /// <summary>Frames drawn so far (checks and diagnostics).</summary>
    long Frames { get; }
}

/// <summary>mpv's render API (libmpv/render.h): the few calls and structures Mira uses.</summary>
internal static unsafe class MpvRender
{
    public const int ParamInvalid = 0, ParamApiType = 1, ParamOpenGlInit = 2, ParamOpenGlFbo = 3, ParamFlipY = 4, ParamIccProfile = 6,
        ParamSwSize = 17, ParamSwFormat = 18, ParamSwStride = 19, ParamSwPointer = 20;
    [StructLayout(LayoutKind.Sequential)] public struct Param { public int Type; public IntPtr Data; }
    // get_proc_address, its context, and the extra_exts field of libmpv 1.x (null, ignored by 2.x).
    [StructLayout(LayoutKind.Sequential)] public struct OpenGlInit { public IntPtr GetProcAddress; public IntPtr Context; public IntPtr ExtraExtensions; }
    [StructLayout(LayoutKind.Sequential)] public struct Fbo { public int Id; public int Width; public int Height; public int InternalFormat; }
    [StructLayout(LayoutKind.Sequential)] public struct ByteArray { public IntPtr Data; public nuint Size; }

    public static IntPtr Create(MpvPlayer player, Param* parameters)
    {
        // An engine already destroyed: mpv would read through no handle (SIGSEGV in mpv_render_context_create).
        if (player.Handle == IntPtr.Zero) throw new InvalidOperationException("mpv n’est plus là pour le rendu vidéo.");
        var create = (delegate* unmanaged[Cdecl]<IntPtr*, IntPtr, Param*, int>)player.Export("mpv_render_context_create");
        IntPtr context;
        var result = create(&context, player.Handle, parameters);
        if (result < 0) throw new InvalidOperationException($"mpv refuse le rendu vidéo ({result}).");
        return context;
    }
    public static void SetUpdateCallback(MpvPlayer player, IntPtr context, delegate* unmanaged[Cdecl]<IntPtr, void> callback, IntPtr state) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, delegate* unmanaged[Cdecl]<IntPtr, void>, IntPtr, void>)player.Export("mpv_render_context_set_update_callback"))(context, callback, state);
    public static int Render(MpvPlayer player, IntPtr context, Param* parameters) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, Param*, int>)player.Export("mpv_render_context_render"))(context, parameters);
    public static void Free(IntPtr library, IntPtr context) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, void>)NativeLibrary.GetExport(library, "mpv_render_context_free"))(context);
}

/// <summary>The video, drawn by mpv with OpenGL into the window's own surface (Avalonia's OpenGL control).</summary>
public sealed unsafe class VideoView : OpenGlControlBase, IVideoSurface
{
    private MpvPlayer? _player;
    private IntPtr _context, _library;
    private GlInterface? _gl;
    private GCHandle _self;
    private long _frames;
    /// <summary>OpenGL failed here: the player switches to <see cref="SoftwareVideoView"/>.</summary>
    public event Action<string>? Failed;
    public Control View => this;
    public long Frames => Interlocked.Read(ref _frames);

    private TaskCompletionSource<bool>? _ready;
    public Task<bool> AttachAsync(MpvPlayer player)
    {
        _player = player; _library = player.Library;
        _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RequestNextFrameRendering();
        return _ready.Task;
    }
    public void Release()
    {
        // Normally done by OnOpenGlDeinit when the view leaves the window; this covers a view still attached.
        _player = null;
        // Given up before its first frame: no longer waited for.
        _ready?.TrySetResult(false);
        if (_context != IntPtr.Zero) Failed?.Invoke("Le rendu vidéo n’a pas été libéré à temps.");
    }
    protected override void OnOpenGlInit(GlInterface gl) { _gl = gl; Initialized = true; }
    /// <summary>OpenGL started for this view (Avalonia called OnOpenGlInit).</summary>
    public new bool Initialized { get; private set; }
    /// <summary>Why mpv could not draw here, when it could not.</summary>
    public string? Problem { get; private set; }
    protected override void OnOpenGlDeinit(GlInterface gl) => FreeContext();
    /// <summary>mpv's render context is there: freed once the view left the window (OnOpenGlDeinit).</summary>
    public bool Drawing => _context != IntPtr.Zero;
    /// <summary>
    /// The screen's colour profile no longer handed to mpv, the one it has taken back: one of the repairs of a grey
    /// picture (PlayerPage.Picture.cs).
    /// </summary>
    public void DropColours() => _noColours = true;
    private volatile bool _noColours;
    private void FreeContext()
    {
        if (_context != IntPtr.Zero) { MpvRender.Free(_library, _context); _context = IntPtr.Zero; }
        if (_self.IsAllocated) _self.Free();
    }
    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var (width, height) = ((int)Math.Max(1, Bounds.Width * scaling), (int)Math.Max(1, Bounds.Height * scaling));
        gl.Viewport(0, 0, width, height);
        if (_player is not { Handle: not 0 } player)
        {
            gl.ClearColor(0, 0, 0, 1); gl.Clear(GlConsts.GL_COLOR_BUFFER_BIT);
            return;
        }
        if (_context == IntPtr.Zero && !CreateContext(player)) { gl.ClearColor(0, 0, 0, 1); gl.Clear(GlConsts.GL_COLOR_BUFFER_BIT); return; }
        ShowColours(player);
        var fbo = new MpvRender.Fbo { Id = fb, Width = width, Height = height };
        var flip = 1;
        var parameters = stackalloc MpvRender.Param[3];
        parameters[0] = new() { Type = MpvRender.ParamOpenGlFbo, Data = (IntPtr)(&fbo) };
        parameters[1] = new() { Type = MpvRender.ParamFlipY, Data = (IntPtr)(&flip) };
        parameters[2] = new() { Type = MpvRender.ParamInvalid };
        if (MpvRender.Render(player, _context, parameters) >= 0) Interlocked.Increment(ref _frames);
        // mpv unbinds the framebuffer when it is done; Avalonia shows the one bound on return (black otherwise).
        gl.BindFramebuffer(GlConsts.GL_FRAMEBUFFER, fb);
        if (_lookWanted) { _lookWanted = false; Look(gl, width, height); }
    }
    private volatile bool _lookWanted;
    private IntPtr _readPixels;
    /// <summary>Asks for a look at the next frame mpv draws (<see cref="Flat"/>).</summary>
    public void LookNextFrame() => _lookWanted = true;
    /// <summary>
    /// The last frame looked at was a single colour other than black (its middle: rows from a fifth to two thirds of the
    /// height, above the subtitles, and the three fifths across, clear of the black bars beside a film narrower than the
    /// screen), and how many looks so far: what a Mac whose OpenGL lost the picture shows, grey.
    /// </summary>
    public (bool Flat, int Looks) Flat => (_flat, Volatile.Read(ref _looks));
    private volatile bool _flat;
    /// <summary>The last frame looked at had more than one colour: OpenGL draws the film (a black one says nothing either way).</summary>
    public bool Varied => LastLook == VariedLook;
    private const string VariedLook = "~";
    private int _looks;
    /// <summary>
    /// What the last look found, for « Informations »: the grey on the screen is in mpv's frame (repairable here) or
    /// only on the screen (macOS composing the window). Empty before the first look.
    /// </summary>
    public string LastLook { get; private set; } = "";
    private void Look(GlInterface gl, int width, int height)
    {
        if (_readPixels == IntPtr.Zero) _readPixels = gl.GetProcAddress("glReadPixels");
        if (_readPixels == IntPtr.Zero || width < 16 || height < 16) { LastLook = "no glReadPixels"; return; }
        var read = (delegate* unmanaged[Cdecl]<int, int, int, int, int, int, void*, void>)_readPixels;
        var (left, across) = (width / 5, width * 3 / 5);
        var row = new byte[across * 4];
        Span<int> low = [255, 255, 255], high = [0, 0, 0];
        fixed (byte* pixels = row)
            for (var line = 0; line < 6; line++)
            {
                // OpenGL counts rows from the bottom: a third to four fifths from there.
                read(left, height / 3 + line * (height * 7 / 15) / 5, across, 1, GlRgba, GlUnsignedByte, pixels);
                for (var x = 0; x < row.Length; x += 4)
                    for (var c = 0; c < 3; c++) { low[c] = Math.Min(low[c], row[x + c]); high[c] = Math.Max(high[c], row[x + c]); }
            }
        var single = high[0] - low[0] <= 6 && high[1] - low[1] <= 6 && high[2] - low[2] <= 6;
        _flat = single && high[0] + high[1] + high[2] > 3 * 40;
        LastLook = single ? $"#{high[0]:X2}{high[1]:X2}{high[2]:X2}" : VariedLook;
        Interlocked.Increment(ref _looks);
    }
    private const int GlRgba = 0x1908, GlUnsignedByte = 0x1401;
    /// <summary>The screen whose colours mpv has (0: none yet), and when the view last looked.</summary>
    private uint _profileDisplay; private long _profileCheckedAt = long.MinValue / 2;
    /// <summary>The name of the wide-gamut screen mpv converts the colours to (« Informations »); empty when it does not.</summary>
    public string ColourProfile { get; private set; } = "";
    /// <summary>
    /// The colours of the screen showing the view: on a wide-gamut screen (P3, every recent Mac), mpv converts the video
    /// to Display P3 (target-prim), since macOS shows mpv's frames untouched and would stretch a film's BT.709 over P3.
    /// At the first frame, then when the window goes to another screen (looked at every 2 s). Not on Linux, where the
    /// checks run. Never the screen's ICC profile (icc-profile-auto): with it, a friend's MacBook (M2, 0.8.7 to 0.9.1)
    /// showed a grey picture with the sound and time going on, and turning it off brought the film back.
    /// </summary>
    private void ShowColours(MpvPlayer player)
    {
        if (_noColours)
        {
            if (ColourProfile.Length > 0) { player.Set("target-prim", "auto"); ColourProfile = ""; }
            return;
        }
        if (!OperatingSystem.IsMacOS() || Environment.TickCount64 - _profileCheckedAt < 2000) return;
        _profileCheckedAt = Environment.TickCount64;
        var display = DisplayProfile.DisplayOf(this);
        if (display == _profileDisplay) return;
        _profileDisplay = display;
        var wide = DisplayProfile.WideGamut(display);
        player.Set("target-prim", wide is null ? "auto" : "display-p3");
        ColourProfile = wide ?? "";
    }
    /// <summary>The OpenGL renderer, as the driver names it (diagnostics, self-check).</summary>
    public string Renderer { get; private set; } = "";
    private bool CreateContext(MpvPlayer player)
    {
        try
        {
            Renderer = _gl?.GetString(GlConsts.GL_RENDERER) ?? "";
            // A software OpenGL (Mesa's llvmpipe, a Mac without graphics acceleration) draws mpv's half-float
            // intermediate buffers black, and slowly: plain 8-bit buffers and mpv's simple path work there.
            if (Renderer.Contains("llvmpipe", StringComparison.OrdinalIgnoreCase) || Renderer.Contains("softpipe", StringComparison.OrdinalIgnoreCase) || Renderer.Contains("Software", StringComparison.OrdinalIgnoreCase))
            { player.Set("fbo-format", "rgba8"); player.Set("gpu-dumb-mode", "yes"); }
            _self = GCHandle.Alloc(this);
            var api = Marshal.StringToCoTaskMemUTF8("opengl");
            try
            {
                var init = new MpvRender.OpenGlInit { GetProcAddress = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)&GetProcAddress, Context = GCHandle.ToIntPtr(_self) };
                var parameters = stackalloc MpvRender.Param[3];
                parameters[0] = new() { Type = MpvRender.ParamApiType, Data = api };
                parameters[1] = new() { Type = MpvRender.ParamOpenGlInit, Data = (IntPtr)(&init) };
                parameters[2] = new() { Type = MpvRender.ParamInvalid };
                _context = MpvRender.Create(player, parameters);
            }
            finally { Marshal.FreeCoTaskMem(api); }
            MpvRender.SetUpdateCallback(player, _context, &OnUpdate, GCHandle.ToIntPtr(_self));
            _ready?.TrySetResult(true);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or EntryPointNotFoundException)
        {
            if (_self.IsAllocated) _self.Free();
            _player = null;
            Problem = ex.Message + (Renderer.Length > 0 ? $" ({Renderer})" : "");
            _ready?.TrySetResult(false);
            Dispatcher.UIThread.Post(() => Failed?.Invoke(ex.Message));
            return false;
        }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static IntPtr GetProcAddress(IntPtr state, IntPtr name)
    {
        if (GCHandle.FromIntPtr(state).Target is not VideoView { _gl: { } gl }) return IntPtr.Zero;
        return gl.GetProcAddress(Marshal.PtrToStringUTF8(name) ?? "");
    }
    /// <summary>mpv has a new frame (called on one of its threads): draw it at the next composition.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void OnUpdate(IntPtr state)
    {
        if (GCHandle.FromIntPtr(state).Target is VideoView view) Dispatcher.UIThread.Post(view.RequestNextFrameRendering, DispatcherPriority.Render);
    }
}

/// <summary>
/// The video drawn by mpv in software into a bitmap, on its own thread: for a window without OpenGL. Uses more of
/// the processor than <see cref="VideoView"/>, but always works.
/// </summary>
public sealed unsafe class SoftwareVideoView : Control, IVideoSurface
{
    private MpvPlayer? _player;
    private IntPtr _context, _library;
    private GCHandle _self;
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _gate = new();
    private Thread? _thread;
    private volatile bool _stop;
    private WriteableBitmap? _front, _back;
    private PixelSize _size = new(1, 1);
    private long _frames;
    public Control View => this;
    public long Frames => Interlocked.Read(ref _frames);

    public Task<bool> AttachAsync(MpvPlayer player)
    {
        _player = player; _library = player.Library;
        var api = Marshal.StringToCoTaskMemUTF8("sw");
        try
        {
            var parameters = stackalloc MpvRender.Param[2];
            parameters[0] = new() { Type = MpvRender.ParamApiType, Data = api };
            parameters[1] = new() { Type = MpvRender.ParamInvalid };
            _context = MpvRender.Create(player, parameters);
        }
        finally { Marshal.FreeCoTaskMem(api); }
        _self = GCHandle.Alloc(this);
        MpvRender.SetUpdateCallback(player, _context, &OnUpdate, GCHandle.ToIntPtr(_self));
        _thread = new Thread(RenderLoop) { IsBackground = true, Name = "Mira video" };
        _thread.Start();
        return Task.FromResult(true);
    }
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        lock (_gate) _size = new((int)Math.Max(1, e.NewSize.Width * scaling), (int)Math.Max(1, e.NewSize.Height * scaling));
        _wake.Set();
    }
    private void RenderLoop()
    {
        var dimensions = stackalloc int[2];
        var parameters = stackalloc MpvRender.Param[5];
        var format = Marshal.StringToCoTaskMemUTF8("bgr0");
        try { RenderFrames(dimensions, parameters, format); }
        finally { Marshal.FreeCoTaskMem(format); }
    }
    private void RenderFrames(int* dimensions, MpvRender.Param* parameters, IntPtr format)
    {
        while (true)
        {
            _wake.WaitOne(250);
            if (_stop) return;
            if (_player is not { Handle: not 0 } player || _context == IntPtr.Zero) continue;
            PixelSize size; lock (_gate) size = _size;
            if (_back is null || _back.PixelSize != size) _back = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using (var buffer = _back.Lock())
            {
                dimensions[0] = size.Width; dimensions[1] = size.Height;
                var stride = (nuint)buffer.RowBytes;
                parameters[0] = new() { Type = MpvRender.ParamSwSize, Data = (IntPtr)dimensions };
                parameters[1] = new() { Type = MpvRender.ParamSwFormat, Data = format };
                parameters[2] = new() { Type = MpvRender.ParamSwStride, Data = (IntPtr)(&stride) };
                parameters[3] = new() { Type = MpvRender.ParamSwPointer, Data = buffer.Address };
                parameters[4] = new() { Type = MpvRender.ParamInvalid };
                if (MpvRender.Render(player, _context, parameters) < 0) continue;
            }
            Interlocked.Increment(ref _frames);
            lock (_gate) (_front, _back) = (_back, _front);
            Dispatcher.UIThread.Post(InvalidateVisual, DispatcherPriority.Render);
        }
    }
    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Black, new Rect(Bounds.Size));
        lock (_gate) if (_front is { } frame) context.DrawImage(frame, new Rect(Bounds.Size));
    }
    public void Release()
    {
        _stop = true; _wake.Set(); _thread?.Join(2000); _thread = null;
        if (_context != IntPtr.Zero) { MpvRender.Free(_library, _context); _context = IntPtr.Zero; }
        if (_self.IsAllocated) _self.Free();
        _player = null;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void OnUpdate(IntPtr state)
    {
        if (GCHandle.FromIntPtr(state).Target is SoftwareVideoView view) view._wake.Set();
    }
}
