using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// « Read more », « Le carton » (ogsas, 2026-12-25; sizes and places: Core's <see cref="SummaryCard"/>). The page stays where it
/// is: its picture goes under an even black, its words fade out, and the title's logo and whole summary come in the same fade.
/// Escape, « Back », Enter or a click anywhere closes it. It used to open in place: a film's column grew up under the window's
/// buttons and out of its shade, a series' summary pushed its episodes off the screen.
/// </summary>
public partial class MainWindow
{
    private bool SummaryOpen => Shown(SummaryLayer);
    /// <summary>What of the page the card hid.</summary>
    private FrameworkElement[] _summaryHid = [];
    /// <summary>Opened from the text itself, which has the focus in couch mode, not from the link at its end.</summary>
    private bool _summaryFromText;
    /// <summary>What the mouse was pressed on: a click is a press and its release on the same.</summary>
    private object? _summaryPress;
    /// <summary>The card has come or gone since the last single press.</summary>
    private bool _summaryTurned;
    /// <summary>The second press of the double click that opened or closed the card: it goes nowhere (it closed what « Read more » had just opened, or pressed what the card left).</summary>
    private bool SummaryPressedTwice(int clicks) { if (clicks < 2) _summaryTurned = false; return _summaryTurned; }

    /// <summary>« Read more » at the end of a series' second line.</summary>
    private Hyperlink? SeriesMore => SeriesPage ? DetailOverview.Inlines.OfType<Hyperlink>().FirstOrDefault() : null;
    /// <summary>The page shows only the beginning of its summary: « Read more » is there.</summary>
    private bool SummaryCut => SeriesPage ? SeriesMore is not null : DetailOverviewMore.Visibility == Visibility.Visible || DetailAsideMore.Visibility == Visibility.Visible;
    /// <summary>A cut summary opens by a click on itself too; a series', whose link is a part of its text, takes the focus of couch mode.</summary>
    private void MarkSummary()
    {
        DetailOverview.Cursor = DetailAsideOverview.Cursor = SummaryCut ? Cursors.Hand : null;
        DetailOverview.Focusable = SeriesMore is not null;
    }

    private void DetailOverviewMore_Click(object sender, RoutedEventArgs e) => OpenSummary();
    private void DetailOverview_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && !e.IsRepeat && SummaryCut) { OpenSummary(); e.Handled = true; } }
    private void SummaryBack_Click(object sender, RoutedEventArgs e) => CloseSummary();
    private void Summary_MouseDown(object sender, MouseButtonEventArgs e) => _summaryPress = sender;
    private void Summary_MouseUp(object sender, MouseButtonEventArgs e)
    {
        var pressed = _summaryPress; _summaryPress = null;
        if (!ReferenceEquals(pressed, sender)) return;
        if (ReferenceEquals(sender, SummaryLayer)) CloseSummary(); else if (SummaryCut) OpenSummary(); else return;
        e.Handled = true;
    }

    private void OpenSummary()
    {
        if (SummaryOpen || !Shown(DetailOverlay)) return;
        EndTitle(); FrameProbe.Begin("summary opening", 600);
        _summaryFromText = DetailOverview.IsFocused; _summaryTurned = true;
        // The page's arrow is under the card's own, at the same place, unless the page has scrolled.
        _summaryHid = DetailScroll.VerticalOffset > 0 ? [DetailHeroText, DetailAside, DetailBody, DetailBack] : [DetailHeroText, DetailAside, DetailBody];
        SummaryLayer.Visibility = Visibility.Visible; SmoothScroll.Jump(SummaryScroll); LaySummary();
        foreach (var part in _summaryHid) Motion.Fade(part, 0, Motion.Normal, ease: Motion.Enter);
        Motion.Reveal(SummaryLayer, Motion.Normal, 0);
        SummaryBack.Focus();
    }

    private void CloseSummary()
    {
        if (!SummaryOpen) return;
        _summaryTurned = true;
        _ = Motion.HideAsync(SummaryLayer, Motion.Normal); BringPageBack(Motion.Normal);
        // The keyboard on « Read more », a click on the text having opened it too: a series' may have been drawn again meanwhile (the window's size).
        IInputElement more = SeriesMore is { } link ? link : DetailAsideMore.IsVisible ? DetailAsideMore : DetailOverviewMore.IsVisible ? DetailOverviewMore : DetailPlay;
        if (!_summaryFromText || !DetailOverview.Focus()) more.Focus();
    }
    /// <summary>Gone at once with its page (another title, a playback, the library), the page whole again under it.</summary>
    private void EndSummary()
    {
        if (SummaryLayer.Visibility != Visibility.Visible) return;
        BringPageBack(0); Motion.Hide(SummaryLayer);
    }
    /// <summary>The page's words come back; nothing keeps holding their opacity, which the page's opening and a playback set too.</summary>
    private void BringPageBack(int ms)
    {
        foreach (var part in _summaryHid)
            part.BeginAnimation(OpacityProperty, ms == 0 || Motion.Reduced ? null : new DoubleAnimation(1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Motion.Exit, FillBehavior = FillBehavior.Stop });
        _summaryHid = [];
    }
    /// <summary>The page under the card takes the keyboard back late (« Watch » as it opened): it stays on the card.</summary>
    private void HoldSummaryFocus()
    {
        if (DetailScroll.IsKeyboardFocusWithin && SummaryOpen) _ = Dispatcher.BeginInvoke(() => { if (SummaryOpen && DetailScroll.IsKeyboardFocusWithin) SummaryBack.Focus(); }, DispatcherPriority.Input);
    }

    /// <summary>The logo and the text at their places, for the size of the page and the words it has now.</summary>
    private void LaySummary()
    {
        if (SummaryLayer.Visibility != Visibility.Visible || _plainFront is not { Text: var plain }) return;
        double height = DetailPageHeight, wide = SummaryCard.TextWidth(DetailPageWidth), head;
        SummaryVeil.Opacity = SummaryCard.Veil;
        var logo = DetailLogo.Visibility == Visibility.Visible ? DetailLogo.Source : null;
        SummaryLogo.Source = logo; SummaryLogo.Visibility = logo is null ? Visibility.Collapsed : Visibility.Visible; SummaryTitle.Visibility = logo is null ? Visibility.Visible : Visibility.Collapsed;
        if (logo is not null)
        {
            var scale = Math.Min(SummaryCard.LogoHeight(height) / logo.Height, SeriesFront.LogoWidth / logo.Width);
            SummaryLogo.Width = logo.Width * scale; SummaryLogo.Height = head = logo.Height * scale;
            AutomationProperties.SetName(SummaryLogo, DetailTitle.Text);
        }
        else
        {
            SummaryTitle.Text = DetailTitle.Text; SummaryTitle.MaxWidth = wide; SizeName(SummaryTitle, SummaryCard.LogoHeight(height), wide, SummaryCard.NameMost);
            SummaryTitle.Measure(new Size(wide, double.PositiveInfinity)); head = SummaryTitle.DesiredSize.Height;
        }
        FillSummary(); SummaryText.Width = wide;
        var place = SummaryCard.Lay(height, head, Tall);
        Tall(place.Text);
        SummaryHead.Margin = new Thickness(plain.Left, place.Name, 0, 0);
        SummaryScroll.Margin = new Thickness(plain.Left, place.TextTop, 0, 0); SummaryScroll.Height = Math.Ceiling(place.TextHeight);
        SummaryBar.Margin = new Thickness(plain.Left + wide + SummaryCard.BarGap, place.TextTop, 0, 0); SummaryBar.Height = Math.Ceiling(place.TextHeight);
        SummaryBar.Visibility = place.Scrolls ? Visibility.Visible : Visibility.Collapsed;
        FadeSummary();

        double Tall(SummaryCard.Size size)
        {
            var first = true;
            foreach (var paragraph in SummaryText.Children.Cast<TextBlock>())
            {
                paragraph.FontSize = size.Font; paragraph.LineHeight = size.Line; paragraph.Margin = new Thickness(0, first ? 0 : size.Paragraph, 0, 0); first = false;
            }
            // Its paragraphs changed, not itself: without this it would answer the height it had at the size before.
            SummaryText.InvalidateMeasure(); SummaryText.Measure(new Size(wide, double.PositiveInfinity)); return SummaryText.DesiredSize.Height;
        }
    }
    private void FillSummary()
    {
        if (SummaryText.Tag as string == _overview) return;
        SummaryText.Tag = _overview; SummaryText.Children.Clear();
        foreach (var paragraph in SummaryCard.Paragraphs(_overview)) SummaryText.Children.Add(new TextBlock { Text = paragraph, TextWrapping = TextWrapping.Wrap, Foreground = Palette.Get("Text") });
        // The keyboard is on « Back »: a screen reader says the summary after it.
        AutomationProperties.SetHelpText(SummaryBack, _overview);
    }

    /// <summary>A summary longer than its place fades out where more of it waits; its bar follows.</summary>
    private void FadeSummary()
    {
        double height = SummaryScroll.Height, scrollable = SummaryScroll.ScrollableHeight;
        if (SummaryBar.Visibility != Visibility.Visible || !(height > 0)) { SummaryScroll.ClearValue(OpacityMaskProperty); return; }
        SummaryBar.Maximum = scrollable; SummaryBar.ViewportSize = SummaryBar.LargeChange = height; SummaryBar.SmallChange = Reading.Line; SummaryBar.Value = SummaryScroll.VerticalOffset;
        var (top, bottom) = SummaryCard.Fades(SummaryScroll.VerticalOffset, scrollable);
        var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        mask.GradientStops.Add(new GradientStop(top > 0 ? Colors.Transparent : Colors.Black, 0)); mask.GradientStops.Add(new GradientStop(Colors.Black, top / height));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 1 - bottom / height)); mask.GradientStops.Add(new GradientStop(bottom > 0 ? Colors.Transparent : Colors.Black, 1));
        mask.Freeze(); SummaryScroll.OpacityMask = mask;
    }
    private void SummaryScroll_ScrollChanged(object sender, ScrollChangedEventArgs e) => FadeSummary();
    private void SummaryBar_Scroll(object sender, ScrollEventArgs e) => SmoothScroll.Jump(SummaryScroll, e.NewValue);
    /// <summary>Beside the text too, the wheel scrolls it.</summary>
    private void SummaryLayer_MouseWheel(object sender, MouseWheelEventArgs e) { if (e.Handled || SummaryBar.Visibility != Visibility.Visible) return; SmoothScroll.Turn(SummaryScroll, e.Delta); e.Handled = true; }
    /// <summary>The keys that read scroll the text, the keyboard staying on « Back »; in couch mode the arrows are its own (<see cref="Move"/>).</summary>
    private void SummaryLayer_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Enter held on « Read more » opens it, and does not close it again as it repeats.
        if (e.IsRepeat && e.Key is Key.Enter or Key.Space) { e.Handled = true; return; }
        if (Keyboard.Modifiers != ModifierKeys.None || InCouchMode && e.Key is Key.Up or Key.Down) return;
        if (Reading.By(e.Key.ToString(), SummaryScroll.ViewportHeight, SummaryScroll.ExtentHeight) is not { } by) return;
        SmoothScroll.By(SummaryScroll, by); e.Handled = true;
    }
}
