using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Mira.Core;

namespace Mira.Mac.Views;

/// <summary>
/// The tint of a banner's picture, as Windows' ArtworkAccent and the iPhone's: the picture shrunk to 64 × 36, its pixels
/// read by Core's ArtworkPalette. Neutral white when there is no picture or it cannot be read.
/// </summary>
public static class ArtworkTint
{
    public static Color Neutral => Color.FromRgb(245, 245, 245);

    public static Color From(Bitmap? picture)
    {
        if (picture is null) return Neutral;
        try
        {
            using var small = picture.CreateScaledBitmap(new PixelSize(64, 36), BitmapInterpolationMode.LowQuality);
            var stride = 64 * 4; var pixels = new byte[stride * 36];
            unsafe { fixed (byte* start = pixels) small.CopyPixels(new PixelRect(0, 0, 64, 36), (nint)start, pixels.Length, stride); }
            // ArtworkPalette reads BGRA: swap red and blue of an RGBA picture.
            if (small.Format is { } format && format == PixelFormat.Rgba8888)
                for (var i = 0; i + 3 < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            var tint = ArtworkPalette.Extract(pixels);
            return Color.FromRgb(tint.R, tint.G, tint.B);
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException) { return Neutral; }
    }
}
