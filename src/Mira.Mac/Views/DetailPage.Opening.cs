using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Mira.Core;

namespace Mira.Mac.Views;

/// <summary>
/// The page's part of its opening from a card (MainWindow.TitleOpening.cs), as on Windows: its picture and veils, cut to
/// the rectangle that goes from the card to their place; over them, the card as it is drawn and its poster out of focus.
/// Only opacities, transforms and one clip change: nothing is laid out.
/// </summary>
public sealed partial class DetailPage
{
    private readonly Grid _art = new(), _pictures = new() { RenderTransformOrigin = RelativePoint.TopLeft }, _veils = new() { RenderTransformOrigin = RelativePoint.TopLeft };
    /// <summary>The page's picture out of focus, over the sharp one while the page opens or closes.</summary>
    private readonly Image _soft = new() { Stretch = Stretch.UniformToFill, IsVisible = false };
    private readonly Canvas _cards = new() { IsVisible = false, IsHitTestVisible = false };
    private Control _back = null!;
    /// <summary>The card the page came from, for « Back » to close it there.</summary>
    internal TitleCard? From { get; init; }
    private TitleOpening? _opening;
    /// <summary>The card it opens from or closes into, its place left empty meanwhile.</summary>
    internal CardFace? Card { get; private set; }
    private Rect _cardAt;
    private Bitmap? _softBackdrop;
    private readonly List<Control> _moved = [];

    internal bool HasPicture => (_backdrop.Source ?? _blur.Source) is not null && _header.Bounds.Width > 0;
    /// <summary>How much of the picture's height the scroll leaves in the window.</summary>
    internal double PictureLeft => _header.Bounds.Height - Scroll.Offset.Y;
    /// <summary>A new picture before the sharp one shows needs no fade of its own.</summary>
    private bool PictureHidden => _opening is { Card: true, Closing: false, Sharp: 0 };

    /// <summary>The page's picture free of its place, <paramref name="card"/>'s over it.</summary>
    internal void Float(CardFace card, double scale)
    {
        if (_cards.Children.Count == 0 || !ReferenceEquals(Card, card))
        {
            var size = card.Art.Bounds.Size;
            card.Away = false;
            Image Layer(IImage? picture) => new() { Source = picture, Width = size.Width, Height = size.Height, Stretch = Stretch.UniformToFill, RenderTransformOrigin = RelativePoint.TopLeft };
            var soft = card.Image is { Source: Bitmap poster, Opacity: > 0 } ? SoftImages.Of(poster, SoftPicture.Poster) : (card.Placeholder as Image)?.Source;
            _cards.Children.Clear();
            _cards.Children.Add(Layer(Drawn(card.Art, scale))); _cards.Children.Add(Layer(soft));
        }
        Card = card; card.Away = true;
        _header.ClipToBounds = false; _soft.Source = _softBackdrop ?? _blur.Source ?? _backdrop.Source; _soft.IsVisible = _cards.IsVisible = true;
    }
    /// <summary>The picture back in its place in the page.</summary>
    internal void Settle()
    {
        if (Card is null || !_cards.IsVisible) return;
        _header.ClipToBounds = true; _art.Clip = null; _pictures.RenderTransform = _veils.RenderTransform = null; _pictures.Opacity = _veils.Opacity = 1;
        _soft.IsVisible = _cards.IsVisible = false; _soft.Source = null; _cards.Children.Clear();
        Card.Away = false;
    }
    internal void EndOpening()
    {
        _opening = null; Settle(); Card = null;
        foreach (var line in _moved) { line.ClearValue(OpacityProperty); line.RenderTransform = null; }
        _moved.Clear(); _back.ClearValue(OpacityProperty);
    }

    /// <summary>The page's picture, for the player to wait on (PlayerPage.HouseLights.cs), and where it is in the window.</summary>
    internal IImage? LitPicture => _backdrop.Source ?? _blur.Source;
    internal Rect? LitPlace(Visual over) => HasPicture && PictureLeft > 160 && _header.TranslatePoint(default, over) is { } at ? new Rect(at, _header.Bounds.Size) : null;
    internal bool Holds(MediaItem title) => HouseLights.Owns(_item, title);
    /// <summary>The picture given to the player, under the page: what stays of it is its words and their veils, which leave.</summary>
    /// <param name="place">Where the picture is now, from the page's own place for it: the veils stay on it.</param>
    internal void Lend(HouseLights lights, Rect place)
    {
        _header.ClipToBounds = false; _veils.RenderTransform = new MatrixTransform(Veiling(place));
        _pictures.Opacity = 0; _veils.Opacity = lights.Veils; _back.Opacity = lights.Frame;
        foreach (var words in new Control?[] { _top, _aside, _body, _animeLine })
        {
            if (words is null || ReferenceEquals(words, _animeLine) && !ReferenceEquals(words.Parent, _header)) continue;
            if (!_moved.Contains(words)) _moved.Add(words);
            words.Opacity = lights.Words;
        }
    }
    /// <summary>The page as it was.</summary>
    internal void TakeBack() { EndOpening(); _header.ClipToBounds = true; _veils.RenderTransform = null; _pictures.Opacity = _veils.Opacity = 1; }

    /// <summary>What the opening shows at its clock's time.</summary>
    internal void ShowOpening(TitleOpening opening)
    {
        _opening = opening;
        if (_cards.IsVisible) ShowPicture(opening);
        ShowWords(opening);
    }
    private void ShowPicture(TitleOpening opening)
    {
        double width = _header.Bounds.Width, height = _header.Bounds.Height, grown = opening.Grown;
        // Where the card is now, in the picture's own place, which scrolls with the page.
        if (Card is { } card && card.Art.TranslatePoint(default, _header) is { } at && card.Art.TranslatePoint(new Point(card.Art.Bounds.Width, card.Art.Bounds.Height), _header) is { } end) _cardAt = new Rect(at, end);
        double Between(double from, double to) => from + (to - from) * grown;
        var cut = new Rect(Between(_cardAt.X, 0), Between(_cardAt.Y, 0), Between(_cardAt.Width, width), Between(_cardAt.Height, height));
        var radius = Ui.RadiusCard.TopLeft * (1 - grown);
        _art.Clip = new RectangleGeometry(cut, radius, radius);
        // The card hides all that is under it: not drawn, and nothing of it in its corners.
        _pictures.Opacity = _veils.Opacity = opening.Face ? 0 : 1;
        _soft.Opacity = 1 - opening.Sharp;
        _pictures.RenderTransform = new MatrixTransform(Covering(width, height, cut));
        _veils.RenderTransform = new MatrixTransform(Veiling(cut));
        if (_cards.Children is not [Image face, Image haze]) return;
        face.RenderTransform = haze.RenderTransform = new MatrixTransform(Covering(face.Width, face.Height, cut));
        face.Opacity = opening.Face && opening.Haze < 1 ? 1 : 0; haze.Opacity = opening.Haze;
    }
    /// <summary>The veils over <paramref name="cut"/>, and 2 px past it: their edge would show as a bright line along it.</summary>
    private Matrix Veiling(Rect cut) => new((cut.Width + 4) / _header.Bounds.Width, 0, 0, (cut.Height + 4) / _header.Bounds.Height, cut.X - 2, cut.Y - 2);
    /// <summary>Scaled from its middle to cover <paramref name="over"/>, keeping its shape.</summary>
    private static Matrix Covering(double width, double height, Rect over)
    {
        var scale = Math.Max(over.Width / width, over.Height / height);
        return new Matrix(scale, 0, 0, scale, over.X + (over.Width - width * scale) / 2, over.Y + (over.Height - height * scale) / 2);
    }
    /// <summary>The page's lines, one after the other: those over its picture, its right column with the third, all that is below last.</summary>
    private void ShowWords(TitleOpening opening)
    {
        void Show(Control line, int rank)
        {
            if (!_moved.Contains(line)) _moved.Add(line);
            line.Opacity = opening.Line(rank);
            if (line.RenderTransform is not TranslateTransform move) line.RenderTransform = move = new TranslateTransform();
            move.Y = opening.Lowered(rank);
        }
        var rank = 0;
        // Its progress gone keeps its room, unseen.
        foreach (var line in _top.Children) if (line.IsVisible && (!ReferenceEquals(line, _progressLine) || Resumes(_item))) Show(line, rank++);
        Show(_aside, 2);
        Show(_body, 5);
        _back.Opacity = opening.Arrow;
    }

    /// <summary>The page's picture out of focus, made away from the interface's thread, for the card to open or take it back.</summary>
    private async Task SoftenBackdropAsync(Bitmap picture)
    {
        var soft = await Task.Run(() => SoftImages.Of(picture, SoftPicture.Backdrop));
        if (soft is null || !ReferenceEquals(_backdrop.Source, picture)) return;
        _softBackdrop = soft;
        // Never changed while it shows.
        if (_opening is { Card: true } opening && _soft.IsVisible && (opening.Face || opening.Sharp >= 1)) _soft.Source = soft;
    }
    /// <summary>The card as it is drawn, its badges with it (without their shadows: see SelfCheck.CaptureWindow).</summary>
    private static Bitmap? Drawn(Squircle art, double scale)
    {
        var shadowed = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(art).OfType<Border>().Where(x => x.BoxShadow.Count > 0).Select(x => (Border: x, x.BoxShadow)).ToList();
        try
        {
            foreach (var (border, _) in shadowed) border.BoxShadow = default;
            var target = new RenderTargetBitmap(new PixelSize(Math.Max(1, (int)Math.Ceiling(art.Bounds.Width * scale)), Math.Max(1, (int)Math.Ceiling(art.Bounds.Height * scale))), new Vector(96 * scale, 96 * scale));
            target.Render(art); return target;
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException) { return null; }
        finally { foreach (var (border, shadow) in shadowed) border.BoxShadow = shadow; }
    }
}

/// <summary>Pictures out of focus. A class of its own, not the page's: made away from the interface's thread, where the page's brushes cannot be.</summary>
internal static class SoftImages
{
    private static readonly ConditionalWeakTable<Bitmap, Bitmap> Known = new();
    /// <summary>A picture out of focus (<see cref="SoftPicture"/>), kept with it; one already that small (a BlurHash) as it is.</summary>
    public static Bitmap? Of(Bitmap picture, int width)
    {
        try
        {
            if (picture.PixelSize.Width <= width) return picture;
            if (Known.TryGetValue(picture, out var known)) return known;
            var height = SoftPicture.Height(width, picture.PixelSize.Width, picture.PixelSize.Height);
            using var small = picture.CreateScaledBitmap(new PixelSize(width, height), BitmapInterpolationMode.MediumQuality);
            var stride = width * 4; var pixels = new byte[stride * height];
            unsafe { fixed (byte* start = pixels) small.CopyPixels(new PixelRect(0, 0, width, height), (nint)start, pixels.Length, stride); }
            SoftPicture.Soften(pixels, width, height, SoftPicture.Spread(width));
            Bitmap soft;
            unsafe { fixed (byte* start = pixels) soft = new Bitmap(small.Format ?? PixelFormat.Bgra8888, small.AlphaFormat ?? AlphaFormat.Premul, (nint)start, new PixelSize(width, height), new Vector(96, 96), stride); }
            Known.AddOrUpdate(picture, soft); return soft;
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException) { return null; }
    }
}
