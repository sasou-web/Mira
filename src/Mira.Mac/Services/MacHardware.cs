using System.Runtime.InteropServices;
using System.Text;

namespace Mira.Mac.Services;

/// <summary>
/// This Mac's model and chip (« Mac14,2, Apple M2 »), for « Export a report », as Windows gives its graphics cards: on
/// Apple Silicon the chip is the graphics too. Read from macOS (sysctl), never anything of the person's.
/// </summary>
internal static partial class MacHardware
{
    [LibraryImport("/usr/lib/libSystem.B.dylib", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int sysctlbyname(string name, [Out] byte[]? value, ref nuint size, nint newValue, nuint newSize);

    /// <summary>The model and the chip, as macOS names them; null elsewhere than on a Mac, or when macOS says nothing.</summary>
    public static string? Model()
    {
        if (!OperatingSystem.IsMacOS()) return null;
        try
        {
            var parts = new[] { Read("hw.model"), Read("machdep.cpu.brand_string") }.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            return parts.Count > 0 ? string.Join(", ", parts) : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    private static string? Read(string name)
    {
        nuint size = 0;
        if (sysctlbyname(name, null, ref size, 0, 0) != 0 || size is 0 or > 256) return null;
        var value = new byte[size];
        if (sysctlbyname(name, value, ref size, 0, 0) != 0) return null;
        return Encoding.UTF8.GetString(value, 0, (int)Math.Min(size, (nuint)value.Length)).TrimEnd('\0').Trim();
    }
}
