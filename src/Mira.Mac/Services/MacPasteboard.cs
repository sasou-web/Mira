using System.Runtime.InteropServices;

namespace Mira.Mac.Services;

/// <summary>
/// A PNG onto macOS's clipboard (NSPasteboard), which Avalonia 11 cannot hold: the picture kept in the player
/// (PictureCapture) pastes into Messages, Discord or Preview. False where it cannot (Linux, where the self-check runs).
/// </summary>
public static partial class MacPasteboard
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial IntPtr objc_getClass(string name);
    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial IntPtr sel_registerName(string name);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial IntPtr Send(IntPtr receiver, IntPtr selector);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial byte SendBool(IntPtr receiver, IntPtr selector, IntPtr first, IntPtr second);

    public static bool CopyPng(string path)
    {
        if (!OperatingSystem.IsMacOS()) return false;
        var file = Marshal.StringToCoTaskMemUTF8(path); var type = Marshal.StringToCoTaskMemUTF8("public.png");
        try
        {
            var strings = objc_getClass("NSString"); var utf8 = sel_registerName("stringWithUTF8String:");
            var data = Send(objc_getClass("NSData"), sel_registerName("dataWithContentsOfFile:"), Send(strings, utf8, file));
            if (data == IntPtr.Zero) return false;
            var board = Send(objc_getClass("NSPasteboard"), sel_registerName("generalPasteboard"));
            if (board == IntPtr.Zero) return false;
            Send(board, sel_registerName("clearContents"));
            return SendBool(board, sel_registerName("setData:forType:"), data, Send(strings, utf8, type)) != 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
        finally { Marshal.FreeCoTaskMem(file); Marshal.FreeCoTaskMem(type); }
    }
}
