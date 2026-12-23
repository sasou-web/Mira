namespace Mira.Core;

/// <summary>
/// A picture out of focus, for a title's page opening (<see cref="TitleOpening"/>): made very small, softened once and
/// then only enlarged. Never a live blur, which each frame would pay for.
/// </summary>
public static class SoftPicture
{
    /// <summary>How small: a poster's width, a backdrop's.</summary>
    public const int Poster = 48, Backdrop = 96;
    /// <summary>The softening's spread in pixels of the small picture.</summary>
    public static double Spread(int width) => width >= Backdrop ? 3.4 : 2.6;

    /// <summary>The height that keeps the picture's shape at <paramref name="width"/>.</summary>
    public static int Height(int width, int pictureWidth, int pictureHeight) => Math.Max(1, (int)Math.Round(width * (double)pictureHeight / Math.Max(1, pictureWidth)));

    /// <summary>Softened in place: a Gaussian of <paramref name="spread"/>, its edges repeated (no dark rim), 4 bytes a pixel.</summary>
    public static void Soften(byte[] pixels, int width, int height, double spread)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixels.Length, width * height * 4);
        var reach = (int)Math.Ceiling(spread * 3); var weights = new double[2 * reach + 1]; var sum = 0.0;
        for (var i = -reach; i <= reach; i++) sum += weights[i + reach] = Math.Exp(-i * i / (2 * spread * spread));
        for (var i = 0; i < weights.Length; i++) weights[i] /= sum;
        var across = new double[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                for (var i = -reach; i <= reach; i++)
                {
                    var from = (y * width + Math.Clamp(x + i, 0, width - 1)) * 4; var to = (y * width + x) * 4; var weight = weights[i + reach];
                    for (var c = 0; c < 4; c++) across[to + c] += pixels[from + c] * weight;
                }
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                for (var c = 0; c < 4; c++)
                {
                    var value = 0.0;
                    for (var i = -reach; i <= reach; i++) value += across[(Math.Clamp(y + i, 0, height - 1) * width + x) * 4 + c] * weights[i + reach];
                    pixels[(y * width + x) * 4 + c] = (byte)Math.Clamp(Math.Round(value), 0, 255);
                }
    }
}
