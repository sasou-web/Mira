using System.Runtime.InteropServices;
using Mira.Core;

namespace Mira.Mac.Services;

/// <summary>
/// The keyboard in use, for the player's keyboard help (PlayerKeyboard): the current input source's id
/// (« com.apple.keylayout.French », « …ABC »), read through Text Input Sources. A QWERTY where it cannot be read (Linux,
/// where the self-check runs).
/// </summary>
public static partial class MacInputSource
{
    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    [LibraryImport(Carbon)] private static partial IntPtr TISCopyCurrentKeyboardLayoutInputSource();
    [LibraryImport(Carbon)] private static partial IntPtr TISGetInputSourceProperty(IntPtr source, IntPtr key);
    [LibraryImport(CoreFoundation)] private static partial void CFRelease(IntPtr value);
    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial IntPtr sel_registerName(string name);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial IntPtr Send(IntPtr receiver, IntPtr selector);

    private static PlayerKeyboard.Layout? _override;
    public static PlayerKeyboard.Layout Current => _override ?? PlayerKeyboard.FromMacInputSource(InputSourceId());
    /// <summary>The self-check's keyboard (null: the one in use).</summary>
    public static void Override(PlayerKeyboard.Layout? layout) => _override = layout;

    private static string? InputSourceId()
    {
        if (!OperatingSystem.IsMacOS()) return null;
        try
        {
            // kTISPropertyInputSourceID is a CFStringRef exported by the framework: its address holds the key.
            var key = Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(Carbon), "kTISPropertyInputSourceID"));
            var source = TISCopyCurrentKeyboardLayoutInputSource();
            if (source == IntPtr.Zero) return null;
            try
            {
                // A CFString is an NSString: its UTF-8 bytes through -UTF8String.
                var id = TISGetInputSourceProperty(source, key);
                return id == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Send(id, sel_registerName("UTF8String")));
            }
            finally { CFRelease(source); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }
}
