using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Mira.Core;

namespace Mira.Mac.Playback;

/// <summary>
/// The player's progress bar: played, buffered, cut by chapters. The whole height answers the pointer: a press jumps
/// to the point aimed at and continues as a drag, with the picture following; hovering shows the time and chapter.
/// </summary>
public sealed class Timeline : Control
{
    private double _duration, _position, _buffered, _hover = -1;
    private bool _dragging;
    private IReadOnlyList<ChapterMark> _chapters = [];
    private IReadOnlyList<SkipSegment> _passages = [];
    /// <summary>« Watch now »: the part not downloaded yet, fainter, and the part already here (as on Windows).</summary>
    private static readonly IBrush NotYet = new SolidColorBrush(Color.FromArgb(41, 255, 255, 255)), Arrived = new SolidColorBrush(Color.FromArgb(92, 255, 255, 255));
    private double? _arrived;
    /// <summary>« Watch now »: how far the file has arrived, in seconds (null: a title that is all here).</summary>
    public void SetArrived(double? seconds) { _arrived = seconds is { } s && double.IsFinite(s) ? s : null; InvalidateVisual(); }
    private static readonly IBrush Rest = new SolidColorBrush(Color.FromArgb(72, 255, 255, 255)), Buffer = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)),
        Played = new SolidColorBrush(Color.Parse("#F5F5F5")), Label = new SolidColorBrush(Color.Parse("#E6151515"));
    private static readonly Typeface Face = new(new FontFamily("avares://Mira/Assets/Fonts#Nunito"), FontStyle.Normal, FontWeight.SemiBold);
    /// <summary>A position chosen with the pointer (pressed or dragged), in seconds.</summary>
    public event Action<double>? Seek;
    public bool Dragging => _dragging;
    private Func<double, (Bitmap Picture, Rect Area)?>? _preview;
    private double _previewAspect;
    private (Bitmap Picture, Rect Area)? _previewShown;
    /// <summary>
    /// Jellyfin's trickplay picture above the time while pointing, <paramref name="aspect"/> wide for 1 high; null: the time
    /// alone. <paramref name="at"/> gives the picture and its place in it, or null while it comes (InvalidateVisual then).
    /// </summary>
    public void SetPreview(double? aspect, Func<double, (Bitmap Picture, Rect Area)?>? at)
    {
        _preview = aspect is > 0 ? at : null; _previewAspect = aspect ?? 0; _previewShown = null; InvalidateVisual();
    }
    public Timeline() { Height = 28; Cursor = new Cursor(StandardCursorType.Hand); ClipToBounds = false; }

    public void SetPlayback(double position, double duration, double buffered)
    {
        if (_dragging) return;
        _position = position; _duration = duration; _buffered = buffered; InvalidateVisual();
    }
    public void SetChapters(IReadOnlyList<ChapterMark> chapters) { _chapters = chapters; InvalidateVisual(); }
    /// <summary>The passages Mira can skip: the bar is half as thick over them, and the bubble says them (as on Windows).</summary>
    public void SetPassages(IReadOnlyList<SkipSegment> passages) { _passages = passages; InvalidateVisual(); }
    public void Hold(double position) { _position = position; InvalidateVisual(); }

    private double TimeAt(double x) => _duration <= 0 ? 0 : Math.Clamp(x / Math.Max(1, Bounds.Width), 0, 1) * _duration;
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_duration <= 0 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = true; e.Pointer.Capture(this);
        _position = TimeAt(e.GetPosition(this).X); Seek?.Invoke(_position); InvalidateVisual();
        e.Handled = true;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _hover = e.GetPosition(this).X;
        // The release went elsewhere (⌘Tab, Mission Control, a capture given back by MainWindow.Unstick): the drag ends
        // where it was, rather than the film jumping as soon as the pointer comes back over the bar (M2-3).
        if (_dragging && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { EndDrag(); if (e.Pointer.Captured == this) e.Pointer.Capture(null); }
        if (_dragging) { var target = TimeAt(_hover); if (Math.Abs(target - _position) > 0.25) { _position = target; Seek?.Invoke(target); } }
        InvalidateVisual();
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        _dragging = false; e.Pointer.Capture(null);
        Seek?.Invoke(TimeAt(e.GetPosition(this).X));
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); EndDrag(); }
    /// <summary>A drag that lost its release: over at the place last chosen, which the group then follows.</summary>
    private void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false;
        Seek?.Invoke(_position);
        InvalidateVisual();
    }
    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); _hover = -1; InvalidateVisual(); }

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width; var hot = _hover >= 0 || _dragging;
        // Transparent fill, as on Windows: Avalonia hits only what a control draws, and the bar alone is 4 px high, cut
        // by the gaps between chapters (0.9.7, on a real Mac: « very hard to click »). The whole height answers now.
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        var thickness = hot ? 6 : 4;
        // Chapters split the bar with small gaps; the segment under the pointer thickens.
        var starts = _duration > 0 ? _chapters.Select(c => c.Start).Where(s => s > 0.5 && s < _duration - 0.5).OrderBy(s => s).ToList() : [];
        var edges = new List<double> { 0 }; edges.AddRange(starts.Select(s => s / _duration * width)); edges.Add(width);
        for (var i = 0; i < edges.Count - 1; i++)
        {
            var left = edges[i] + (i == 0 ? 0 : 1.5); var right = edges[i + 1] - (i == edges.Count - 2 ? 0 : 1.5);
            if (right <= left) continue;
            var under = hot && _hover >= edges[i] && _hover < edges[i + 1];
            var full = under ? thickness + 2 : thickness;
            // Over a passage Mira can skip the line is half as thick: cut there, without a gap, the ends of the chapter's
            // segment alone rounded.
            var cuts = new List<double> { left };
            if (_duration > 0)
                foreach (var passage in _passages)
                    foreach (var x in new[] { passage.Start / _duration * width, passage.End / _duration * width })
                        if (x > left + .5 && x < right - .5) cuts.Add(x);
            cuts.Add(right); cuts.Sort();
            for (var k = 0; k + 1 < cuts.Count; k++)
            {
                var from = cuts[k]; var to = cuts[k + 1];
                if (to - from < .01) continue;
                var at = _duration > 0 ? (from + to) / 2 / width * _duration : -1;
                var t = _passages.Any(p => at >= p.Start && at < p.End) ? full / 2 : full; var top = (Bounds.Height - t) / 2;
                using (context.PushClip(new RoundedRect(new Rect(left, top, right - left, t), t / 2)))
                using (context.PushClip(new Rect(from, top, to - from, t)))
                {
                    void Fill(IBrush brush, double end) { var w = Math.Min(to, end) - from; if (w > 0) context.DrawRectangle(brush, null, new Rect(from, top, w, t)); }
                    if (_arrived is { } arrived && _duration > 0) { Fill(NotYet, to); Fill(Arrived, arrived / _duration * width); }
                    else Fill(Rest, to);
                    if (_duration > 0) { Fill(Buffer, _buffered / _duration * width); Fill(Played, _position / _duration * width); }
                }
            }
        }
        if (_duration > 0 && hot)
        {
            var x = _position / _duration * width;
            context.DrawEllipse(Played, null, new Point(x, Bounds.Height / 2), 7, 7);
        }
        if (_hover >= 0 && _duration > 0)
        {
            var time = TimeAt(_hover);
            // Over a passage, the passage and where it ends (« Intro · until 2:35 »); the chapter otherwise.
            var chapter = PlaybackMarkers.BarText(_passages, time, _duration) ?? _chapters.LastOrDefault(c => c.Start <= time).Title;
            var text = new FormattedText(Clock(time) + (string.IsNullOrWhiteSpace(chapter) ? "" : "  ·  " + chapter), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 13, Brushes.White);
            var boxWidth = text.Width + 20; var x = Math.Clamp(_hover - boxWidth / 2, 0, Math.Max(0, width - boxWidth));
            context.DrawRectangle(Label, null, new Rect(x, -34, boxWidth, 26), 6, 6);
            context.DrawText(text, new Point(x + 10, -34 + (26 - text.Height) / 2));
            if (_preview is not null)
            {
                // While the next picture comes, the last one stays rather than a blank.
                if (_preview(time) is { } shown) _previewShown = shown;
                const double previewWidth = 176; var previewHeight = Math.Round(previewWidth / _previewAspect);
                var box = new Rect(Math.Clamp(_hover - previewWidth / 2, 0, Math.Max(0, width - previewWidth)), -34 - 6 - previewHeight, previewWidth, previewHeight);
                context.DrawRectangle(Label, null, box.Inflate(2), 7, 7);
                if (_previewShown is { } picture) using (context.PushClip(new RoundedRect(box, 5))) context.DrawImage(picture.Picture, picture.Area, box);
            }
        }
    }
    public static string Clock(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, double.IsFinite(seconds) ? seconds : 0));
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{(int)time.TotalMinutes}:{time.Seconds:00}";
    }
}

/// <summary>A turning arc, shown until the first picture.</summary>
public sealed class LoadingArc : Control
{
    private double _angle;
    private readonly Avalonia.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    public LoadingArc() { Width = Height = 46; _timer.Tick += (_, _) => { _angle = (_angle + 7) % 360; InvalidateVisual(); }; }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty) { if (IsVisible) _timer.Start(); else _timer.Stop(); }
    }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); if (IsVisible) _timer.Start(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); _timer.Stop(); }
    public override void Render(DrawingContext context)
    {
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2); var radius = Math.Min(Bounds.Width, Bounds.Height) / 2 - 2;
        context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), 3), center, radius, radius);
        var start = _angle * Math.PI / 180; var end = start + Math.PI / 2;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(center.X + radius * Math.Cos(start), center.Y + radius * Math.Sin(start)), false);
            g.ArcTo(new Point(center.X + radius * Math.Cos(end), center.Y + radius * Math.Sin(end)), new Size(radius, radius), 0, false, SweepDirection.Clockwise);
        }
        context.DrawGeometry(null, new Pen(new SolidColorBrush(Color.Parse("#F5F5F5")), 3, lineCap: PenLineCap.Round), geometry);
    }
}
