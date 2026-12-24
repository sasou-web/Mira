using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// A title's page opened from its card and closed back into it (decision of 2026-12-23, mock-up « The poster opens »; times
// and curves in Core: TitleOpening). The page's own picture and veils move, cut to the rectangle that goes from the card
// to their place; over them, the card as it is drawn and its poster out of focus. Under them, the page's background goes
// to black over the library. Only opacities, transforms and one clip change, from one frame handler: nothing is laid out.
public partial class MainWindow
{
    private TitleOpening? _titleOpening;
    private TaskCompletionSource? _titleDone, _titleLanded;
    private TimeSpan? _titleLast;
    private bool _titleTicking;
    /// <summary>The card the open page came from, to go back to: its title, itself, the row or grid it was in.</summary>
    private (string Id, MediaCard Card, DependencyObject? Place)? _titleFrom;
    /// <summary>The card the rectangle opens from or closes into (its place left empty meanwhile), and where it is on the page's overlay.</summary>
    private MediaCard? _titleCard;
    private Rect _titleCardAt;
    /// <summary>The overlay while it is not black yet: it does not hide the library (<see cref="UpdateLibraryCover"/>).</summary>
    private UIElement? _openingCover;
    private Brush? _titleBackground;
    private SolidColorBrush? _titleDark;
    private readonly RectangleGeometry _titleCut = new();
    private readonly MatrixTransform _titlePictures = new(), _titleVeils = new(), _titleFace = new();
    /// <summary>The page's picture out of focus, ready for its card (<see cref="SoftenBackdropAsync"/>).</summary>
    private BitmapSource? _detailSoft;
    private static readonly ConditionalWeakTable<ImageSource, BitmapSource> SoftPictures = new();

    /// <summary>A new picture for the page before its sharp one shows: it needs no fade of its own, the opening brings it into focus.</summary>
    private bool TitlePictureHidden => _titleOpening is { Card: true, Closing: false, Sharp: 0 };
    /// <summary>Until the picture is in place, what is heavy to lay out under it waits (the episodes, the similar titles).</summary>
    private Task TitleLandedAsync() => _titleLanded?.Task ?? Task.CompletedTask;

    /// <summary>The page, filled, comes over the library: from <paramref name="card"/>'s poster, or at once with its words one after the other.</summary>
    private void OpenTitle(MediaItem item, MediaCard? card)
    {
        _titleFrom = card is null ? null : (item.Id, card, VisualTreeHelper.GetParent(card));
        if (Motion.Reduced) { Motion.Show(DetailOverlay); return; }
        // Laid out before it shows: the rectangle goes to where its picture will be.
        _openingCover = card is null ? null : DetailOverlay;
        Motion.Show(DetailOverlay); DetailOverlay.UpdateLayout();
        var from = card is not null && DetailBackdrop.Source is not null && DetailHero.ActualWidth > 0 ? CardPlace(card) : null;
        if (from is { } at && at.IntersectsWith(new Rect(DetailOverlay.RenderSize))) StartTitle(TitleOpening.FromCard(), card!, at);
        else { _openingCover = null; UpdateLibraryCover(); StartTitle(TitleOpening.AtOnce(), null, default); }
    }

    /// <summary>« Back » on the page: into its card when most of it shows, else gone at once. Ends once the library is there alone.</summary>
    private async Task CloseTitleAsync()
    {
        if (DetailOverlay.Visibility != Visibility.Visible) return;
        DetailOverlay.IsHitTestVisible = false;
        if (_titleOpening is { Card: true, Closing: false } opening)
        {
            opening.Back(); UncoverLibrary(DetailOverlay);
            if (_titleCard is { } left) { if (DetailCardLayer.Children.Count == 0) DressTitle(left); left.Away = true; }
            FloatTitle(); await _titleDone!.Task; return;
        }
        // « Back » twice: at once.
        EndTitle(); if (DetailOverlay.Visibility != Visibility.Visible) return;
        if (!Motion.Reduced && ReturnCard() is var (card, at) && DetailHero.ActualHeight - DetailScroll.VerticalOffset > 80 && DetailBackdrop.Source is not null)
        {
            UncoverLibrary(DetailOverlay); StartTitle(TitleOpening.ToCard(), card, at); await _titleDone!.Task; return;
        }
        // The library drawn first, still hidden by the page: gone before that, its first frame would come late.
        var page = _detailPage;
        UncoverLibrary(DetailOverlay);
        if (!Motion.Reduced) await Motion.DrawnAsync();
        if (page == _detailPage && !DetailOverlay.IsHitTestVisible) Motion.Hide(DetailOverlay);
    }

    /// <summary>The card the page came from, or the one that took its place (its row drawn again), if most of it shows.</summary>
    private (MediaCard Card, Rect At)? ReturnCard()
    {
        if (_titleFrom is not { } from || _detail?.Id != from.Id) return null;
        var card = MediaCard.Live.Contains(from.Card) && from.Card.IsVisible ? from.Card
            : MediaCard.Live.FirstOrDefault(x => x.IsVisible && x.Item.Id == from.Id && ReferenceEquals(VisualTreeHelper.GetParent(x), from.Place));
        return card is not null && CardPlace(card) is { } at && TitleOpening.Shows((at.X, at.Y, at.Width, at.Height), DetailOverlay.ActualWidth, DetailOverlay.ActualHeight) ? (card, at) : null;
    }
    /// <summary>Where a card's picture is on the page's overlay; null when it is not in the window.</summary>
    private Rect? CardPlace(MediaCard card)
    {
        if (!card.IsVisible || card.FindCommonVisualAncestor(DetailOverlay) is null) return null;
        var at = card.Face.TransformToVisual(DetailOverlay).TransformBounds(new Rect(card.Face.RenderSize));
        return at.Width > 0 && at.Height > 0 ? at : null;
    }

    private void StartTitle(TitleOpening opening, MediaCard? card, Rect at)
    {
        _titleOpening = opening; _titleCard = card; _titleCardAt = at; _titleLast = null;
        _titleDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _titleLanded = opening.Landed || opening.Closing ? null : new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (card is not null) { DressTitle(card); card.Away = true; FloatTitle(); }
        if (!_titleTicking) { _titleTicking = true; CompositionTarget.Rendering += TitleFrame; }
        ShowTitleFrame(opening);
    }

    /// <summary>What moves over the page's picture: the card as it is drawn (its badges with it) and its poster out of focus, at the card's size.</summary>
    private void DressTitle(MediaCard card)
    {
        var size = card.Face.RenderSize;
        var face = new VisualBrush(card.Face) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(size) };
        RenderOptions.SetCachingHint(face, CachingHint.Cache);
        var soft = new Image { Source = card.ImageSource is { } poster ? Soft(poster, SoftPicture.Poster) : card.Placeholder, Width = size.Width, Height = size.Height, Stretch = Stretch.UniformToFill, RenderTransform = _titleFace };
        RenderOptions.SetBitmapScalingMode(soft, BitmapScalingMode.Linear);
        DetailCardLayer.Children.Clear();
        DetailCardLayer.Children.Add(new Rectangle { Width = size.Width, Height = size.Height, Fill = face, RenderTransform = _titleFace });
        DetailCardLayer.Children.Add(soft);
        if (_detailSoft is not null) DetailSoft.Source = _detailSoft;
    }
    /// <summary>The page's picture free of its place, over a background that lets the library show.</summary>
    private void FloatTitle()
    {
        _titleBackground ??= DetailOverlay.Background;
        _titleDark ??= new SolidColorBrush(((SolidColorBrush)_titleBackground).Color);
        DetailOverlay.Background = _titleDark; DetailHero.ClipToBounds = false; DetailArt.Clip = _titleCut;
        DetailPictures.RenderTransform = _titlePictures; DetailVeils.RenderTransform = _titleVeils;
        // Its best scaling makes the picture again at each size: only at rest.
        foreach (var picture in new[] { DetailBackdrop, DetailBackdropPrevious }) RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.Linear);
        DetailCardLayer.Visibility = DetailSoft.Visibility = Visibility.Visible;
    }
    /// <summary>The picture back in its place in the page, which hides the library again.</summary>
    private void SettleTitlePicture()
    {
        if (DetailArt.Clip is null) return;
        if (_titleBackground is not null) DetailOverlay.Background = _titleBackground;
        DetailHero.ClipToBounds = true; DetailArt.Clip = null; DetailPictures.RenderTransform = DetailVeils.RenderTransform = null;
        DetailPictures.Visibility = DetailVeils.Visibility = Visibility.Visible;
        foreach (var picture in new[] { DetailBackdrop, DetailBackdropPrevious }) RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        DetailCardLayer.Visibility = DetailSoft.Visibility = Visibility.Collapsed; DetailCardLayer.Children.Clear(); DetailSoft.Source = null;
        if (_titleCard is { } card) card.Away = false;
        _openingCover = null; UpdateLibraryCover();
    }
    /// <summary>The movement over, wherever it was: the page at rest, or gone if it was closing.</summary>
    private void EndTitle()
    {
        if (_titleOpening is not { } opening) return;
        _titleOpening = null;
        if (_titleTicking) { _titleTicking = false; CompositionTarget.Rendering -= TitleFrame; }
        // Gone before its picture is back in place, which would show for a frame.
        if (opening.Closing) Motion.Hide(DetailOverlay);
        SettleTitlePicture(); _titleCard = null; _openingCover = null;
        foreach (var (line, _) in TitleLines()) { line.ClearValue(OpacityProperty); line.ClearValue(RenderTransformProperty); }
        DetailBack.ClearValue(OpacityProperty); DetailTopShade.Opacity = TopShade;
        if (TitleRing is { } ring) ring.ClearValue(OpacityProperty);
        UpdateLibraryCover();
        _titleLanded?.TrySetResult(); _titleLanded = null; _titleDone?.TrySetResult();
    }

    private void TitleFrame(object? sender, EventArgs e)
    {
        if (_titleOpening is not { } opening) return;
        // Another page took its place, or the player: nothing left to move.
        if (DetailOverlay.Visibility != Visibility.Visible) { EndTitle(); return; }
        // WPF may raise it more than once for one frame.
        if (e is not RenderingEventArgs { RenderingTime: var time } || time == _titleLast) return;
        if (_titleLast is { } last) opening.Advance((time - last).TotalMilliseconds);
        _titleLast = time;
        if (opening.Done) { EndTitle(); return; }
        if (opening.Landed) { SettleTitlePicture(); _titleLanded?.TrySetResult(); }
        ShowTitleFrame(opening);
    }

    /// <summary>What the opening shows at its clock's time.</summary>
    private void ShowTitleFrame(TitleOpening opening)
    {
        if (opening.Card && !opening.Landed) ShowTitlePicture(opening);
        foreach (var (line, rank) in TitleLines())
        {
            // A line still fading in by itself (« My list », come late) holds its own opacity over what is set here.
            if (line.HasAnimatedProperties) line.BeginAnimation(OpacityProperty, null);
            line.Opacity = opening.Line(rank);
            if (line.RenderTransform is not TranslateTransform move || move.IsFrozen) line.RenderTransform = move = new TranslateTransform();
            move.Y = opening.Lowered(rank);
        }
        DetailBack.Opacity = opening.Arrow; DetailTopShade.Opacity = TopShade * opening.Arrow;
        // The keyboard's ring comes with the button it is on.
        if (TitleRing is { } ring) { ring.Opacity = DetailActions.Opacity; if (Accessible.GetFocusRingShown(DetailPlay)) ring.Update(); }
    }
    private void ShowTitlePicture(TitleOpening opening)
    {
        double width = DetailHero.ActualWidth, height = DetailHero.ActualHeight, grown = opening.Grown;
        _titleDark!.Opacity = opening.Dark;
        if (_openingCover is not null && opening.Dark >= 1) { _openingCover = null; UpdateLibraryCover(); }
        // In the picture's own place, which scrolls with the page.
        var card = _titleCardAt; card.Offset(0, DetailScroll.VerticalOffset);
        var cut = Between(card, new Rect(0, 0, width, height), grown);
        _titleCut.Rect = cut; _titleCut.RadiusX = _titleCut.RadiusY = MediaCard.PosterRadius * (1 - grown);
        // The card hides all that is under it: not drawn, and nothing of it in its corners.
        DetailPictures.Visibility = DetailVeils.Visibility = opening.Face ? Visibility.Hidden : Visibility.Visible;
        DetailSoft.Opacity = 1 - opening.Sharp;
        // The page's picture stops 4 px above its place's bottom (its margin), under the veils' black.
        const double margin = 4;
        _titlePictures.Matrix = Covering(width, height - margin, new Rect(cut.X, cut.Y, cut.Width, Math.Max(1, cut.Height - margin * grown)));
        // 2 px past the rectangle: their edge would show as a bright line along it.
        const double past = 2;
        _titleVeils.Matrix = new Matrix((cut.Width + 2 * past) / width, 0, 0, (cut.Height + 2 * past) / height, cut.X - past, cut.Y - past);
        _titleFace.Matrix = Covering(card.Width, card.Height, cut);
        DetailCardLayer.Children[0].Visibility = opening.Face && opening.Haze < 1 ? Visibility.Visible : Visibility.Hidden;
        DetailCardLayer.Children[1].Opacity = opening.Haze;
    }
    /// <summary>Scaled from its middle to cover <paramref name="over"/>, keeping its shape.</summary>
    private static Matrix Covering(double width, double height, Rect over)
    {
        var scale = Math.Max(over.Width / width, over.Height / height);
        return new Matrix(scale, 0, 0, scale, over.X + (over.Width - width * scale) / 2, over.Y + (over.Height - height * scale) / 2);
    }

    /// <summary>The page's lines that come one after the other: those over its picture, its right column with the third, all that is below last.</summary>
    private IEnumerable<(FrameworkElement Line, int Rank)> TitleLines()
    {
        var rank = 0;
        foreach (FrameworkElement line in DetailHeroText.Children) if (line.Visibility == Visibility.Visible) yield return (line, rank++);
        yield return (DetailAside, 2);
        yield return (DetailBody, 5);
    }
    private double TopShade => Math.Clamp(DetailScroll.VerticalOffset / 160, 0, 1);
    private AdornerLayer? TitleRing => AdornerLayer.GetAdornerLayer(DetailPlay);

    /// <summary>The page's new picture out of focus, made away from the window's thread, for the next time its card opens or takes it back.</summary>
    private async Task SoftenBackdropAsync(ImageSource picture)
    {
        var soft = picture is BitmapSource { IsFrozen: true } ? await Task.Run(() => Soft(picture, SoftPicture.Backdrop)) : Soft(picture, SoftPicture.Backdrop);
        if (soft is null || !ReferenceEquals(DetailBackdrop.Source, picture)) return;
        _detailSoft = soft;
        // Never changed while it shows.
        if (_titleOpening is { Card: true } opening && (opening.Face || opening.Sharp >= 1)) DetailSoft.Source = soft;
    }
    /// <summary>A picture out of focus (<see cref="SoftPicture"/>), kept with it; one already that small (a BlurHash) as it is.</summary>
    private static BitmapSource? Soft(ImageSource picture, int width)
    {
        if (picture is BitmapSource { PixelWidth: var pixelWidth } already && pixelWidth <= width) return already;
        if (SoftPictures.TryGetValue(picture, out var known)) return known;
        try
        {
            BitmapSource small;
            if (picture is BitmapSource photo)
            {
                var height = SoftPicture.Height(width, photo.PixelWidth, photo.PixelHeight);
                small = new FormatConvertedBitmap(new TransformedBitmap(photo, new ScaleTransform((double)width / photo.PixelWidth, (double)height / photo.PixelHeight)), PixelFormats.Pbgra32, null, 0);
            }
            else
            {
                // The demo's drawings.
                var height = SoftPicture.Height(width, (int)picture.Width, (int)picture.Height);
                var drawing = new DrawingVisual(); using (var context = drawing.RenderOpen()) context.DrawImage(picture, new Rect(0, 0, width, height));
                var drawn = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); drawn.Render(drawing); small = drawn;
            }
            var pixels = new byte[small.PixelWidth * small.PixelHeight * 4]; small.CopyPixels(pixels, small.PixelWidth * 4, 0);
            SoftPicture.Soften(pixels, small.PixelWidth, small.PixelHeight, SoftPicture.Spread(width));
            var soft = BitmapSource.Create(small.PixelWidth, small.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, pixels, small.PixelWidth * 4); soft.Freeze();
            SoftPictures.AddOrUpdate(picture, soft); return soft;
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException or System.IO.IOException) { return null; }
    }
}
