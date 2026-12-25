using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// « Read more », « Le carton », as on Windows (MainWindow.SummaryCard.cs; ogsas, 2026-12-25; sizes and places: Core's
/// <see cref="SummaryCard"/>). The page stays where it is: its picture goes under an even black, its words fade out, and the
/// title's logo and whole summary come in the same fade. Escape, « Back », Return, the swipe back or a click anywhere closes it.
/// </summary>
public sealed partial class DetailPage
{
    /// <summary>The page's scroll and, over it, its summary.</summary>
    private readonly Panel _stage = new();
    /// <summary>The summary as the page has it, whole; « No summary… » too.</summary>
    private string _summaryText = "";
    /// <summary>« Read more » of a film or an episode: under its summary, drawn again with it.</summary>
    private Button? _overviewMore;
    private Panel? _summaryLayer;
    private readonly Border _summaryVeil = new() { Background = Ui.Black, Opacity = SummaryCard.Veil };
    private readonly Panel _summaryHead = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly StackPanel _summaryLines = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ScrollViewer _summaryScroll = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    /// <summary>The bar of a summary that scrolls, thin as Windows': only its thumb shows.</summary>
    private readonly Panel _summaryBar = new() { Width = 6, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent, IsVisible = false };
    private readonly Thumb _summaryThumb = new() { VerticalAlignment = VerticalAlignment.Top, Focusable = false, Template = new FuncControlTemplate<Thumb>((_, _) => new Border { Background = Ui.LineStrong, CornerRadius = new CornerRadius(3), Margin = new Thickness(1) }) };
    private Button? _summaryBack;
    private string? _summaryFilled;
    /// <summary>What of the page the card hid.</summary>
    private Control[] _summaryHid = [];
    private int _summaryTurn;
    /// <summary>The card has come or gone since the last single press.</summary>
    private bool _summaryTurned;

    /// <summary>The whole summary is over the page.</summary>
    internal bool SummaryOpen { get; private set; }
    /// <summary>What couch mode's arrows stay on while it is open.</summary>
    internal Panel? SummaryLayer => _summaryLayer;
    private Button? More => Series ? _summaryMore : _overviewMore;

    /// <summary>« Read more » of a film or an episode, shown once its summary is found cut.</summary>
    private Button MoreButton(Thickness margin)
    {
        var more = _overviewMore = new Button { Classes = { "quiet" }, Content = L("Lire la suite", "Read more"), Padding = new Thickness(0, 4), Margin = margin, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Left, IsVisible = false };
        more.Click += (_, _) => OpenSummary();
        return more;
    }
    /// <summary>A cut summary opens by a click on itself too, between its lines as well.</summary>
    private void OpensSummary(TextBlock words)
    {
        words.Background = Brushes.Transparent;
        words.Tapped += (_, e) => { if (More is not { IsVisible: true }) return; OpenSummary(); e.Handled = true; };
    }
    private void MarkSummary(TextBlock words) => words.Cursor = More is { IsVisible: true } ? new Cursor(StandardCursorType.Hand) : null;

    /// <summary>Called once, as the page is built.</summary>
    private void FollowSummaryCard()
    {
        OpensSummary(_summary);
        // The second press of the double click that opened or closed the card goes nowhere: it would press what the card left (« Watch », the page's arrow).
        AddHandler(PointerPressedEvent, (_, e) => { if (e.ClickCount < 2) _summaryTurned = false; else if (_summaryTurned) e.Handled = true; }, RoutingStrategies.Tunnel);
        // Gone with its page (another one, the player over it); a window put away keeps it.
        Showing += shown => { if (!shown && !Shell.Away) EndSummary(); };
        // The page under the card takes the keyboard back late (Lecture, as it opened): it stays on the card.
        Scroll.GotFocus += (_, _) => { if (SummaryOpen) Dispatcher.UIThread.Post(() => { if (SummaryOpen && Scroll.IsKeyboardFocusWithin) _summaryBack?.Focus(); }, DispatcherPriority.Input); };
    }
    private Panel BuildSummaryLayer()
    {
        _summaryBack = Ui.IconButton("back", L("Retour · Échap", "Back · Esc"), CloseSummary, "icon", 24);
        _summaryBack.HorizontalAlignment = HorizontalAlignment.Left; _summaryBack.VerticalAlignment = VerticalAlignment.Top; _summaryBack.Margin = _back.Margin; _summaryBack.Width = _summaryBack.Height = 46;
        _summaryScroll.Content = _summaryLines; _summaryScroll.ScrollChanged += (_, _) => FadeSummary();
        _summaryBar.Children.Add(_summaryThumb); _summaryThumb.DragDelta += (_, e) => DragSummary(e.Vector.Y);
        var layer = new Panel { Background = Brushes.Transparent, IsVisible = false, Children = { _summaryVeil, _summaryHead, _summaryScroll, _summaryBar, _summaryBack } };
        KeyboardNavigation.SetTabNavigation(layer, KeyboardNavigationMode.Cycle);
        layer.Tapped += (_, e) => { if (e.Source is Visual on && (on == _summaryBar || _summaryBar.IsVisualAncestorOf(on))) return; CloseSummary(); e.Handled = true; };
        layer.AddHandler(KeyDownEvent, ReadSummary, RoutingStrategies.Tunnel);
        // Beside the text too, the wheel and the trackpad scroll it.
        layer.PointerWheelChanged += (_, e) =>
        {
            if (e.Handled || !_summaryBar.IsVisible) return;
            if (Trackpad.Notched(MacTrackpad.Precise(e), e.Delta.X, e.Delta.Y)) Glide.By(_summaryScroll, -e.Delta.Y * 50); else ScrollSummary(_summaryScroll.Offset.Y - e.Delta.Y * 50);
            e.Handled = true;
        };
        _stage.Children.Add(layer);
        return layer;
    }

    private void OpenSummary()
    {
        if (SummaryOpen || !IsShowing) return;
        Shell.EndTitle(); ++_summaryTurn; SummaryOpen = _summaryTurned = true;
        var layer = _summaryLayer ??= BuildSummaryLayer();
        // The page's arrow is under the card's own, at the same place, unless the page has scrolled.
        _summaryHid = Scroll.Offset.Y > 0 ? [_top, _aside, _body, _back] : [_top, _aside, _body];
        layer.IsVisible = layer.IsHitTestVisible = true; _summaryScroll.Offset = default; LaySummary();
        foreach (var part in _summaryHid) Fade(part, 0);
        Motion.Reveal(layer, Motion.Normal, 0);
        _summaryBack!.Focus(KeysMethod);
    }
    internal void CloseSummary()
    {
        if (!SummaryOpen) return;
        SummaryOpen = false; _summaryTurned = true; var turn = ++_summaryTurn; var layer = _summaryLayer!; layer.IsHitTestVisible = false;
        Fade(layer, 0); foreach (var part in _summaryHid) Fade(part, 1);
        // The keyboard on « Read more », a click on the text having opened it too: it may have been drawn again meanwhile with what the page read.
        (More is { IsVisible: true } more ? more : _play)?.Focus(KeysMethod);
        if (MacMotion.Reduced) RestSummary(); else DispatcherTimer.RunOnce(() => { if (turn == _summaryTurn) RestSummary(); }, TimeSpan.FromMilliseconds(Motion.Normal + 40));
    }
    /// <summary>Gone at once with its page (another title, a playback), the page whole again under it.</summary>
    internal void EndSummary() { SummaryOpen = false; ++_summaryTurn; RestSummary(); }
    /// <summary>Nothing keeps holding the opacity of the page's words, which its opening and a playback set too.</summary>
    private void RestSummary()
    {
        if (_summaryLayer is not { IsVisible: true } layer) return;
        layer.IsVisible = false; layer.Transitions = null;
        foreach (var part in _summaryHid) { part.ClearValue(TransitionsProperty); part.ClearValue(OpacityProperty); }
        _summaryHid = [];
    }
    private static void Fade(Control part, double to)
    {
        part.Transitions = MacMotion.Reduced ? null : [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Motion.Normal), Easing = to > 0 ? Motion.Exit : Motion.Enter }];
        part.Opacity = to;
    }
    /// <summary>The focus ring only after keys, as everywhere.</summary>
    private NavigationMethod KeysMethod => Shell.KeysLast ? NavigationMethod.Tab : NavigationMethod.Unspecified;

    /// <summary>The logo and the text at their places, for the size of the page and the words it has now.</summary>
    private void LaySummary()
    {
        if (_summaryLayer is not { IsVisible: true }) return;
        double height = PageHeight, wide = SummaryCard.TextWidth(PageWidth), left = _top.Margin.Left, head;
        _summaryHead.Children.Clear();
        // The logo as the page shows it (a film's too dark for black is lightened), or the name.
        if ((_titleShown?.Children.FirstOrDefault() as Image)?.Source is { Size: { Width: > 0, Height: > 0 } size } source)
        {
            var scale = Math.Min(SummaryCard.LogoHeight(height) / size.Height, SeriesFront.LogoWidth / size.Width);
            var logo = new Image { Source = source, Stretch = Stretch.Uniform, Width = size.Width * scale, Height = head = size.Height * scale };
            AutomationProperties.SetName(logo, _item.DisplayTitle); _summaryHead.Children.Add(logo);
        }
        else
        {
            var name = new TextBlock { Text = _item.DisplayTitle, FontWeight = FontWeight.ExtraBold, TextWrapping = TextWrapping.Wrap, MaxWidth = wide };
            _summaryHead.Children.Add(name); SizeName(name, SummaryCard.LogoHeight(height), wide, SummaryCard.NameMost);
            name.Measure(new Size(wide, double.PositiveInfinity)); head = name.DesiredSize.Height;
        }
        FillSummary(); _summaryLines.Width = wide;
        var place = SummaryCard.Lay(height, head, Tall, Shell.TitleBarInset);
        Tall(place.Text);
        _summaryHead.Margin = new Thickness(left, place.Name, 0, 0);
        _summaryScroll.Margin = new Thickness(left, place.TextTop, 0, 0); _summaryScroll.Height = Math.Ceiling(place.TextHeight);
        _summaryBar.Margin = new Thickness(left + wide + SummaryCard.BarGap, place.TextTop, 0, 0); _summaryBar.Height = Math.Ceiling(place.TextHeight); _summaryBar.IsVisible = place.Scrolls;
        FadeSummary();

        double Tall(SummaryCard.Size size)
        {
            var first = true;
            foreach (var line in _summaryLines.Children.OfType<TextBlock>())
            {
                line.FontSize = size.Font; line.LineHeight = size.Line; line.Margin = new Thickness(0, first ? 0 : size.Paragraph, 0, 0); first = false;
            }
            // Its paragraphs changed, not itself: without this it would answer the height it had at the size before.
            _summaryLines.InvalidateMeasure(); _summaryLines.Measure(new Size(wide, double.PositiveInfinity)); return _summaryLines.DesiredSize.Height;
        }
    }
    private void FillSummary()
    {
        if (_summaryFilled == _summaryText) return;
        _summaryFilled = _summaryText; _summaryLines.Children.Clear();
        foreach (var paragraph in SummaryCard.Paragraphs(_summaryText)) _summaryLines.Children.Add(new TextBlock { Text = paragraph, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Ink });
        // The keyboard is on « Back »: VoiceOver says the summary after it.
        AutomationProperties.SetHelpText(_summaryBack!, _summaryText);
    }

    /// <summary>A summary longer than its place fades out where more of it waits; its bar follows.</summary>
    private void FadeSummary()
    {
        double height = _summaryScroll.Height, scrollable = _summaryScroll.Extent.Height - _summaryScroll.Viewport.Height;
        if (!_summaryBar.IsVisible || !(height > 0)) { _summaryScroll.OpacityMask = null; return; }
        var at = _summaryScroll.Offset.Y;
        _summaryThumb.Height = ThumbHeight; _summaryThumb.Margin = new Thickness(0, scrollable > 0 ? (height - ThumbHeight) * Math.Clamp(at / scrollable, 0, 1) : 0, 0, 0);
        var (top, bottom) = SummaryCard.Fades(at, scrollable);
        _summaryScroll.OpacityMask = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(top > 0 ? Colors.Transparent : Colors.Black, 0), new GradientStop(Colors.Black, top / height),
                new GradientStop(Colors.Black, 1 - bottom / height), new GradientStop(bottom > 0 ? Colors.Transparent : Colors.Black, 1),
            },
        };
    }
    private double ThumbHeight => _summaryScroll.Extent.Height > 0 ? Math.Clamp(_summaryScroll.Height * _summaryScroll.Viewport.Height / _summaryScroll.Extent.Height, 24, _summaryScroll.Height) : _summaryScroll.Height;
    private void DragSummary(double by)
    {
        if (_summaryScroll.Height - ThumbHeight is > 0 and var room) ScrollSummary(_summaryScroll.Offset.Y + by * (_summaryScroll.Extent.Height - _summaryScroll.Viewport.Height) / room);
    }
    private void ScrollSummary(double to) => _summaryScroll.Offset = new Vector(0, Math.Clamp(to, 0, Math.Max(0, _summaryScroll.Extent.Height - _summaryScroll.Viewport.Height)));
    /// <summary>The keys that read scroll the text, the keyboard staying on « Back »; in couch mode the arrows are its own (<see cref="MainWindow.Move(CoreGrid.Direction)"/>).</summary>
    private void ReadSummary(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || Shell.InCouchMode && e.Key is Key.Up or Key.Down) return;
        if (Reading.By(e.Key.ToString(), _summaryScroll.Viewport.Height, _summaryScroll.Extent.Height) is not { } by) return;
        Glide.By(_summaryScroll, by); e.Handled = true;
    }

    /// <summary>For the self-check: the card's parts, and what opens it.</summary>
    internal (Panel? Layer, Border Veil, Control? Head, ScrollViewer Scroll, IReadOnlyList<TextBlock> Lines, Panel Bar, Thumb Thumb, Button? Back, Button? More, TextBlock? Words) SummaryForCheck =>
        (_summaryLayer, _summaryVeil, _summaryHead.Children.FirstOrDefault(), _summaryScroll, _summaryLines.Children.OfType<TextBlock>().ToList(), _summaryBar, _summaryThumb, _summaryBack, More, Series ? _summary : (More?.Parent as Panel)?.Children.OfType<TextBlock>().LastOrDefault(x => x.Text == _summaryText));
    internal IReadOnlyList<Control> PageWordsForCheck => [_top, _aside, _body, _back];
    internal string SummaryTextForCheck => _summaryText;
}
