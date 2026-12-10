using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// One page of the rail replaced by another: « The frame stays » (mock-up C, chosen by ogsas on 2026-12-10; values and
/// curves in <see cref="PageCrossing"/>). Before, the library was emptied and the new page came out of black (opacity 0
/// over the window's #000): a black flash at each change, then the whole page rising as one block.
/// Now the old page stays on screen as a still picture of the window (<see cref="TakeStill"/>) while the new one is laid
/// out and drawn under it, opaque (<see cref="Motion.DrawnAsync"/>); then the picture goes out in 90 ms over a black
/// veil that lifts off the new page, so the screen shows what the mock-up's new page laid over the old one would. The new
/// page itself never fades: WPF draws it as it draws a scroll, without a layer of its own at each frame (an opacity on
/// the library made WPF draw all of it again into a layer, the cost that kept a 4K screen at one image in three).
/// Its rows below the top of the page rise into place, three shared movements for all of them. Films and Séries' tools
/// (Filter, Sort by, Favorites, Refresh) and the « All » chip, where they look the same on both pages, have no veil:
/// the picture and the page hold the same pixels there, which do not move. « Reduce motion »: the page changes at once.
/// </summary>
public partial class MainWindow
{
    private readonly Grid _crossing = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Path _crossingVeil = new();
    private readonly Image _crossingStill = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    /// <summary>Each crossing's turn: a newer one, or a page shown otherwise, stops the one under way.</summary>
    private int _crossingTurn;
    /// <summary>The rows moved, with the transform each had before (its local value, or <see cref="DependencyProperty.UnsetValue"/>).</summary>
    private readonly List<(FrameworkElement Row, object Was)> _crossingRows = [];
    /// <summary>The old page's tools and « All » chip as they looked (<see cref="KeptParts"/>), to compare with the new page's.</summary>
    private KeptLook? _crossingFrom;
    /// <summary>The window's pixels (kept between crossings: 33 MB at 4K, never allocated again at each click).</summary>
    private StillBuffer? _stillBuffer;
    private WriteableBitmap? _stillPicture;
    /// <summary>How long the last still took, its size and whether it was made (the smoothness check reads it).</summary>
    internal static (double Ms, int Width, int Height, bool Made) LastStill;
    /// <summary>The last still's two steps: Windows giving the pixels (<see cref="StillHow"/>), then the picture filled.</summary>
    internal static (double Copy, double Picture) LastStillSteps;
    /// <summary>How the last still's pixels were read: « screen » (Mira in front and whole on its screens) or « window » (PrintWindow).</summary>
    internal static string StillHow = "";
    /// <summary>
    /// The old page kept as a still while the new one is drawn: off unless MIRA_CROSSING_STILL=1 (2026-12-10). Measured on
    /// the Dell (1920×1200 at 150 %), the still cost 25 to 40 ms on the UI thread whether read from the window or the
    /// screen, the first changed frame came 120 to 190 ms later than before, and both pages showed for 1 to 3 frames.
    /// Without it the new page shows at once, opaque, its rows rising: never black either.
    /// </summary>
    private static readonly bool KeepStill = Environment.GetEnvironmentVariable("MIRA_CROSSING_STILL") == "1";

    private void InitializeCrossing()
    {
        _crossingVeil.Fill = Palette.Get("Bg");
        // One window pixel to one picture pixel: no smoothing that would soften the old page's text.
        RenderOptions.SetBitmapScalingMode(_crossingStill, BitmapScalingMode.NearestNeighbor);
        _crossing.Children.Add(_crossingVeil); _crossing.Children.Add(_crossingStill);
        LibraryShell.Children.Insert(LibraryShell.Children.IndexOf(LibraryScroll) + 1, _crossing);
        // Minimized: the pixels go (memory), made again at the next change of page.
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) ForgetStill(); };
        Closed += (_, _) => ForgetStill();
    }

    /// <summary>
    /// The library alone on screen, after the opening, with motion: the old page can be kept as a still. A title's page, a
    /// sheet, the player over everything or a page fading away still go as they did (<see cref="RevealLibrary"/>).
    /// </summary>
    private bool CanCrossLibrary => !Motion.Reduced && _startupComplete && LibraryOnScreen && !_libraryCovered && WindowState != WindowState.Minimized
        && LibraryShell.IsVisible && LibraryScroll.IsVisible && LibraryScroll.ActualWidth > 0 && _libraryCovers.All(x => !x.IsVisible)
        && !(PlayerShell.IsVisible && !_miniPlayer);

    /// <summary>
    /// The page on screen kept as a still over the library, before the new page is drawn in it (<see cref="CrossLibrary"/>).
    /// A crossing under way stops where it is: what the screen shows then is the still.
    /// </summary>
    private void HoldLibraryPage()
    {
        StopCrossing();
        if (!KeepStill) { _crossingFrom = null; LastStill = default; return; }
        _crossingFrom = KeptParts();
        var started = Stopwatch.GetTimestamp();
        BitmapSource? still = null; Rect place = default;
        using (FrameProbe.Time("crossing: still"))
        {
            try { still = TakeStill(out place); }
            catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException or OutOfMemoryException) { still = null; }
        }
        LastStill = (Stopwatch.GetElapsedTime(started).TotalMilliseconds, _stillPicture?.PixelWidth ?? 0, _stillPicture?.PixelHeight ?? 0, still is not null);
        if (still is null)
        {
            // No picture of the old page: the new one shows at once, its rows still rising; never a black page while it is drawn.
            _crossingFrom = null; return;
        }
        _crossingStill.Source = still; _crossingStill.Margin = new Thickness(place.X, place.Y, 0, 0); _crossingStill.Width = place.Width; _crossingStill.Height = place.Height;
        _crossingStill.BeginAnimation(OpacityProperty, null); _crossingStill.Opacity = 1; _crossingStill.Visibility = Visibility.Visible;
        _crossingVeil.BeginAnimation(OpacityProperty, null); _crossingVeil.Opacity = 1;
        _crossingVeil.Data = new RectangleGeometry(new Rect(LibraryShell.RenderSize));
        _crossing.Visibility = Visibility.Visible;
        // Whatever arrives meanwhile (posters) waits under the still, then comes with the page (MediaCard.QuietUntil).
        MediaCard.QuietUntil = Environment.TickCount64 + 600 + PageCrossing.Landed;
    }

    /// <summary>
    /// The new page, drawn under the still (<see cref="HoldLibraryPage"/>), comes in: its rows lowered now, then, once WPF
    /// has drawn it (<see cref="Motion.DrawnAsync"/>: a page started at once had its first frames eaten by that drawing),
    /// the still and the veil go and the rows rise, all from the same frame.
    /// </summary>
    private async void CrossLibrary()
    {
        var turn = _crossingTurn; var still = _crossing.Visibility == Visibility.Visible;
        // A reveal left from elsewhere (back from the player) stops: the page is opaque and in place.
        Motion.Show(LibraryScroll);
        LibraryShell.UpdateLayout();
        if (still) _crossingVeil.Data = VeilWithHoles();
        var rows = LowerRows();
        MediaCard.QuietUntil = Environment.TickCount64 + 600 + PageCrossing.Landed;
        if (!still) { RaiseRows(turn, rows); return; }
        await Motion.DrawnAsync();
        if (turn != _crossingTurn) return;
        MediaCard.QuietUntil = Environment.TickCount64 + PageCrossing.Landed;
        if (still)
        {
            var fade = Over(PageCrossing.Out, PageCrossing.Old);
            fade.Completed += (_, _) => { if (turn == _crossingTurn) _crossingStill.Visibility = Visibility.Collapsed; };
            var veil = Over(PageCrossing.Crossed, PageCrossing.Veil);
            veil.Completed += (_, _) => { if (turn == _crossingTurn) LetGoOfStill(); };
            _crossingStill.BeginAnimation(OpacityProperty, fade); _crossingVeil.BeginAnimation(OpacityProperty, veil);
        }
        foreach (var (rank, move) in rows)
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(PageCrossing.Distance(rank), 0, TimeSpan.FromMilliseconds(PageCrossing.Duration(rank)))
            { BeginTime = TimeSpan.FromMilliseconds(PageCrossing.Wait), EasingFunction = Motion.EaseOut });
        await Task.Delay(PageCrossing.Landed + 30);
        if (turn == _crossingTurn) PutRowsBack();
    }

    /// <summary>
    /// The rows rising frame by frame, on a clock that moves at most one frame and a bit (20 ms) between two frames: a
    /// clock of the wall ran through the page's first, long frame (147 ms for Films' first opening on the Dell, the rows
    /// showed only their last 4 px), and one started after it (<see cref="Motion.DrawnAsync"/>) held them still for 2 or
    /// 3 frames first. So the first frame shows them lowered and each one after shows a step.
    /// </summary>
    private void RaiseRows(int turn, List<(int Rank, TranslateTransform Move)> rows)
    {
        var at = (double)PageCrossing.Wait; var last = TimeSpan.MinValue; var first = true;
        void Frame(object? sender, EventArgs e)
        {
            if (turn != _crossingTurn) { CompositionTarget.Rendering -= Frame; return; }
            if (e is RenderingEventArgs { RenderingTime: var time }) { if (time == last) return; if (!first) at += Math.Min((time - last).TotalMilliseconds, 20); last = time; }
            first = false;
            foreach (var (rank, move) in rows) move.Y = PageCrossing.Lowered(rank, at);
            if (at < PageCrossing.Landed) return;
            CompositionTarget.Rendering -= Frame; PutRowsBack();
        }
        CompositionTarget.Rendering += Frame;
    }

    /// <summary>The crossing under way, if any, ended where it is: the still and the veil gone, every row in its place.</summary>
    private void StopCrossing()
    {
        ++_crossingTurn;
        LetGoOfStill(); PutRowsBack();
    }
    private void LetGoOfStill()
    {
        _crossingStill.BeginAnimation(OpacityProperty, null); _crossingVeil.BeginAnimation(OpacityProperty, null);
        _crossing.Visibility = Visibility.Collapsed; _crossingStill.Source = null; _crossingVeil.Data = null;
    }
    private void ForgetStill()
    {
        if (_crossing.Visibility == Visibility.Visible) StopCrossing();
        _stillPicture = null; _stillBuffer?.Dispose(); _stillBuffer = null;
    }

    /// <summary>A DoubleAnimation from 0 to 1 whose value at each instant is <paramref name="at"/>(milliseconds).</summary>
    private static DoubleAnimation Over(int ms, Func<double, double> at) =>
        new(0, 1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new Curve(progress => at(progress * ms)) };
    private sealed class Curve(Func<double, double> at) : IEasingFunction { public double Ease(double normalizedTime) => at(normalizedTime); }

    /// <summary>
    /// The rows below the top of the page that show, ranked from 1 from the first on screen (<see cref="PageCrossing.Distance"/>),
    /// each lowered by its rank's movement: one transform per rank, shared by its rows. A row whose own transform moves it
    /// already (the empty page's own reveal) is left alone.
    /// </summary>
    private List<(int Rank, TranslateTransform Move)> LowerRows()
    {
        PutRowsBack();
        var moves = new List<(int Rank, TranslateTransform Move)>();
        var height = LibraryScroll.ViewportHeight > 0 ? LibraryScroll.ViewportHeight : LibraryScroll.ActualHeight;
        var rank = 0;
        foreach (var row in PageRows())
        {
            Rect bounds;
            try { bounds = row.TransformToAncestor(LibraryScroll).TransformBounds(new Rect(row.RenderSize)); }
            catch (InvalidOperationException) { continue; }
            // A row still empty (its titles come with Jellyfin's answer) rises with the others: only a row above the screen is left.
            if (bounds.Bottom <= 0 && bounds.Height > 0) continue;
            if (bounds.Top >= height) break;
            rank = Math.Min(rank + 1, PageCrossing.Rows);
            var local = row.ReadLocalValue(RenderTransformProperty);
            if (local is Transform own && (own.HasAnimatedProperties || !own.Value.IsIdentity)) continue;
            if (moves.Count < rank) moves.Add((rank, new TranslateTransform(0, PageCrossing.Distance(rank))));
            _crossingRows.Add((row, local));
            row.RenderTransform = moves[rank - 1].Move;
        }
        return moves;
    }
    /// <summary>Every row back in its place, with the transform it had.</summary>
    private void PutRowsBack()
    {
        foreach (var (row, was) in _crossingRows)
            if (was == DependencyProperty.UnsetValue) row.ClearValue(RenderTransformProperty); else row.RenderTransform = (Transform)was;
        _crossingRows.Clear();
    }
    /// <summary>The page's rows under its top (Accueil's banner, a list's title, tools and genres): Accueil's shelves one by one.</summary>
    private IEnumerable<FrameworkElement> PageRows()
    {
        foreach (var child in LibraryRows.Children.OfType<FrameworkElement>())
        {
            if (child.Visibility != Visibility.Visible) continue;
            if (child == HomeShelves) { foreach (var shelf in HomeShelves.Children.OfType<FrameworkElement>()) if (shelf.Visibility == Visibility.Visible) yield return shelf; continue; }
            yield return child;
        }
    }

    /// <summary>Films and Séries' tools and « All » chip, where they are and how they look; none on another page.</summary>
    private readonly record struct KeptLook(Rect Tools, string ToolsLook, Rect All, string AllLook);
    private KeptLook? KeptParts()
    {
        if (CatalogHeader.Visibility != Visibility.Visible || CatalogTools.Visibility != Visibility.Visible || !CatalogTools.IsVisible) return null;
        var tools = Snapped(CatalogTools);
        var look = string.Join('|', FiltersText.Text, SortFilter.SelectedIndex, _catalog.Favorites, FavoritesIcon.Kind, PersonFilter.Visibility, PersonFilterText.Text,
            RandomButton.Visibility, RandomButton.IsEnabled, ActiveFilters.Children.Count, RefreshButton.IsEnabled, RefreshLabel.Text, _filtersOpen);
        var all = Rect.Empty; var allLook = "";
        if (GenreChipsScroll.Visibility == Visibility.Visible && GenreChipsScroll.HorizontalOffset < .5 && GenreChips.Children.OfType<Button>().FirstOrDefault() is { Tag: "" } chip)
        { all = Snapped(chip); allLook = chip.ReadLocalValue(BackgroundProperty) == DependencyProperty.UnsetValue ? "off" : "on"; }
        return new KeptLook(tools, look, all, allLook);
    }
    /// <summary>An element's place in the library, on whole pixels of the screen (no grey edge where the veil stops).</summary>
    private Rect Snapped(FrameworkElement part)
    {
        var bounds = part.TransformToAncestor(LibraryShell).TransformBounds(new Rect(part.RenderSize));
        Point Snap(Point point) { var screen = LibraryShell.PointToScreen(point); return LibraryShell.PointFromScreen(new Point(Math.Round(screen.X), Math.Round(screen.Y))); }
        return new Rect(Snap(bounds.TopLeft), Snap(bounds.BottomRight));
    }
    /// <summary>The veil over the whole library, but where the old page's tools and « All » chip stand, the same, on the new one.</summary>
    private Geometry VeilWithHoles()
    {
        var whole = new RectangleGeometry(new Rect(LibraryShell.RenderSize));
        if (_crossingFrom is not { } from || KeptParts() is not { } to) { whole.Freeze(); return whole; }
        var veil = new GeometryGroup { FillRule = FillRule.EvenOdd }; veil.Children.Add(whole);
        static bool Same(Rect a, Rect b) => !a.IsEmpty && !b.IsEmpty && Math.Abs(a.X - b.X) < .5 && Math.Abs(a.Y - b.Y) < .5 && Math.Abs(a.Width - b.Width) < .5 && Math.Abs(a.Height - b.Height) < .5;
        if (Same(from.Tools, to.Tools) && from.ToolsLook == to.ToolsLook) veil.Children.Add(new RectangleGeometry(to.Tools));
        if (Same(from.All, to.All) && from.AllLook == to.AllLook) veil.Children.Add(new RectangleGeometry(to.All));
        veil.Freeze();
        return veil;
    }

    /// <summary>
    /// The library beside the rail as the window shows it now, a picture at the screen's full definition, copied into a
    /// picture kept from one change of page to the next. Mira in front and whole on its screens (a click on the rail): the
    /// screen's pixels there (a tooltip already went with the press); otherwise the window's as Windows composed them
    /// (PrintWindow, whole content), slower: on the Dell (1818 × 1128 px), 23 to 43 ms on the interface's thread at each
    /// change of page (2026-12-10). <paramref name="place"/>: where it stands in the library. Null if Windows could not
    /// give them.
    /// </summary>
    private BitmapSource? TakeStill(out Rect place)
    {
        var started = Stopwatch.GetTimestamp(); var copied = started;
        place = default;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || IsIconic(handle) || !ClientArea(handle, out var client) || client.Right <= 0 || client.Bottom <= 0) return null;
        var origin = new NativePoint();
        if (!ClientToScreen(handle, ref origin)) return null;
        var railRight = NavigationRail.IsVisible ? Math.Max(0, NavigationRail.TranslatePoint(new Point(NavigationRail.ActualWidth, 0), LibraryShell).X) : 0;
        var from = LibraryShell.PointToScreen(new Point(railRight, 0)); var to = LibraryShell.PointToScreen(new Point(LibraryShell.ActualWidth, LibraryShell.ActualHeight));
        int left = Math.Clamp((int)Math.Round(from.X) - origin.X, 0, client.Right), top = Math.Clamp((int)Math.Round(from.Y) - origin.Y, 0, client.Bottom);
        int right = Math.Clamp((int)Math.Round(to.X) - origin.X, 0, client.Right), bottom = Math.Clamp((int)Math.Round(to.Y) - origin.Y, 0, client.Bottom);
        if (right - left < 1 || bottom - top < 1) return null;
        if (_stillBuffer is not { } buffer || buffer.Width != client.Right || buffer.Height != client.Bottom)
        {
            _stillBuffer?.Dispose(); _stillBuffer = null;
            buffer = StillBuffer.Make(client.Right, client.Bottom);
            if (buffer is null) return null;
            _stillBuffer = buffer;
        }
        int width = right - left, height = bottom - top;
        int screenLeft = GetSystemMetrics(76), screenTop = GetSystemMetrics(77), screenRight = screenLeft + GetSystemMetrics(78), screenBottom = screenTop + GetSystemMetrics(79);
        var onScreen = ForegroundWindow() == handle && origin.X + left >= screenLeft && origin.Y + top >= screenTop && origin.X + right <= screenRight && origin.Y + bottom <= screenBottom;
        StillHow = onScreen ? "screen" : "window";
        if (!(onScreen ? buffer.CopyScreen(origin.X + left, origin.Y + top, left, top, width, height) : buffer.Print(handle))) return null;
        copied = Stopwatch.GetTimestamp();
        if (_stillPicture is not { } picture || picture.PixelWidth != width || picture.PixelHeight != height)
            _stillPicture = picture = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
        picture.WritePixels(new Int32Rect(0, 0, width, height), buffer.Bits + top * buffer.Stride + left * 4, buffer.Stride * (height - 1) + width * 4, buffer.Stride);
        var start = LibraryShell.PointFromScreen(new Point(origin.X + left, origin.Y + top)); var end = LibraryShell.PointFromScreen(new Point(origin.X + right, origin.Y + bottom));
        place = new Rect(start, end);
        LastStillSteps = (Stopwatch.GetElapsedTime(started, copied).TotalMilliseconds, Stopwatch.GetElapsedTime(copied).TotalMilliseconds);
        return picture;
    }

    /// <summary>A bitmap of the window's client area that Windows draws into (a DIB section and its device context).</summary>
    private sealed class StillBuffer : IDisposable
    {
        private IntPtr _context, _bitmap, _previous;
        public int Width { get; private init; }
        public int Height { get; private init; }
        public int Stride => Width * 4;
        public IntPtr Bits { get; private init; }
        public static StillBuffer? Make(int width, int height)
        {
            var screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return null;
            try
            {
                var context = CreateCompatibleDC(screen);
                if (context == IntPtr.Zero) return null;
                // Top-down rows (a negative height), 32 bits a pixel: blue, green, red, then a byte WPF ignores (Bgr32).
                var header = new BitmapHeader { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
                var bitmap = CreateDIBSection(screen, ref header, 0, out var bits, IntPtr.Zero, 0);
                if (bitmap == IntPtr.Zero || bits == IntPtr.Zero) { if (bitmap != IntPtr.Zero) DeleteObject(bitmap); DeleteDC(context); return null; }
                return new StillBuffer { _context = context, _bitmap = bitmap, _previous = SelectObject(context, bitmap), Bits = bits, Width = width, Height = height };
            }
            finally { _ = ReleaseDC(IntPtr.Zero, screen); }
        }
        /// <summary>PW_CLIENTONLY | PW_RENDERFULLCONTENT: what DWM composed of the window alone, DirectX content included.</summary>
        public bool Print(IntPtr window) { var printed = PrintWholeWindow(window, _context, 3); GdiFlush(); return printed; }
        /// <summary>The screen's pixels from (<paramref name="fromX"/>, <paramref name="fromY"/>) put at (<paramref name="x"/>, <paramref name="y"/>).</summary>
        public bool CopyScreen(int fromX, int fromY, int x, int y, int width, int height)
        {
            var screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return false;
            try { var copied = BitBlt(_context, x, y, width, height, screen, fromX, fromY, 0x00CC0020); GdiFlush(); return copied; }
            finally { _ = ReleaseDC(IntPtr.Zero, screen); }
        }
        public void Dispose()
        {
            if (_context == IntPtr.Zero) return;
            SelectObject(_context, _previous); DeleteObject(_bitmap); DeleteDC(_context);
            _context = _bitmap = IntPtr.Zero;
        }
    }
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);
}
