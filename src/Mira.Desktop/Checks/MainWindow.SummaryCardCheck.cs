using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// « Read more » on the page open (« Le carton », 2026-12-25): its words go, its picture and everything's place stay; the
    /// logo and the whole summary on the page's own margin, in the middle, never on the back arrow nor past the page's end; a
    /// text too long scrolls alone, its end within reach. One step back closes the card, not its page, and the keyboard is on
    /// « Read more » again, the page as it was.
    /// </summary>
    /// <param name="scrolls">Too long for its place even at the least size.</param>
    /// <param name="capture">Drawn under this name; null: not drawn.</param>
    private async Task CheckSummaryCardAsync(string page, bool scrolls, List<string> wrong, Func<string, Task> draw, string? capture)
    {
        void Wrong(bool bad, string what) { if (bad) wrong.Add($"the whole summary of {page} at {Width:0} × {Height:0}: {what}."); }
        Rect At(FrameworkElement element) => element.TransformToAncestor(DetailOverlay).TransformBounds(new Rect(element.RenderSize));
        async Task Until(Func<bool> there) { for (var i = 0; i < 100 && !there(); i++) await Task.Delay(20); await AtRestAsync(); }
        (string Part, Rect At)[] Page() => [("name", At(DetailNamePlace)), ("buttons", At(DetailActions)), ("picture", At(DetailHero)), ("rest", At(DetailBody)), ("scroll", new(0, DetailScroll.VerticalOffset, 1, 1))];
        IInputElement? More() => SeriesMore is { } link ? link : DetailAsideMore.IsVisible ? DetailAsideMore : DetailOverviewMore.IsVisible ? DetailOverviewMore : null;
        bool On(IInputElement? element) => ReferenceEquals(Keyboard.FocusedElement, element) || ReferenceEquals(FocusManager.GetFocusedElement(this), element);
        string Moved((string Part, Rect At)[] before) => string.Join(", ", Page().Zip(before).Where(x => Math.Abs(x.First.At.X - x.Second.At.X) + Math.Abs(x.First.At.Y - x.Second.At.Y) + Math.Abs(x.First.At.Width - x.Second.At.Width) + Math.Abs(x.First.At.Height - x.Second.At.Height) >= .6).Select(x => $"its {x.First.Part} from {x.Second.At} to {x.First.At}"));

        await AtRestAsync();
        if (More() is not { } more) { Wrong(true, "no « Read more »"); return; }
        Wrong((SeriesPage || !DetailAsideMore.IsVisible ? DetailOverview : DetailAsideOverview).Cursor != Cursors.Hand, "a cut summary does not look clickable");
        var before = Page(); more.Focus();
        if (more is Hyperlink words) words.DoClick(); else ((Button)more).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Until(() => SummaryLayer.Opacity >= 1 && DetailBody.Opacity <= 0);
        Wrong(!SummaryOpen, "« Read more » does not open it"); if (!SummaryOpen) return;
        Wrong(Moved(before) is { Length: > 0 }, $"the page moved as it opened, {Moved(before)}");
        Wrong(new FrameworkElement[] { DetailHeroText, DetailAside, DetailBody }.Any(x => x.Opacity > 0) || DetailPictures.Opacity < 1 || SummaryVeil.Opacity != SummaryCard.Veil, "the page's words are still there, or its picture is not");
        Wrong(!On(SummaryBack) || AutomationProperties.GetHelpText(SummaryBack) != _overview, $"the keyboard is on {FocusManager.GetFocusedElement(this)}");
        var lines = SummaryText.Children.Cast<TextBlock>().ToList(); FrameworkElement head = SummaryLogo.IsVisible ? SummaryLogo : SummaryTitle;
        Rect name = At(head), text = At(SummaryText), place = At(SummaryScroll); var left = DetailHeroText.Margin.Left;
        Wrong(!lines.Select(x => x.Text).SequenceEqual(SummaryCard.Paragraphs(_overview)) || lines.Any(x => x.ActualWidth > SummaryCard.TextWidth(DetailPageWidth) + .5), "its paragraphs are not the summary's");
        Wrong(Math.Abs(name.Left - left) > 1 || Math.Abs(text.Left - left) > 1, $"the name is at {name.Left:0.#} and the text at {text.Left:0.#} for {left:0.#}");
        Wrong(name.Top < SummaryCard.Top - .6 || place.Top < name.Bottom + 20 || place.Bottom > DetailPageHeight - SummaryCard.Bottom + 1.6, $"the name goes from {name.Top:0.#} to {name.Bottom:0.#}, the text from {place.Top:0.#} to {place.Bottom:0.#} on a page of {DetailPageHeight:0}");
        Wrong(!scrolls && name.Top > SummaryCard.Top + 1 && Math.Abs(name.Top + place.Bottom - DetailPageHeight) > 2, $"it is not in the middle: {name.Top:0.#} above, {DetailPageHeight - place.Bottom:0.#} below");
        Wrong(!scrolls && Math.Abs(text.Height - place.Height) > 1.5 || SummaryScroll.ScrollableHeight > 1 != scrolls || SummaryBar.IsVisible != scrolls || SummaryScroll.OpacityMask is null == scrolls || scrolls && lines[0].FontSize != SummaryCard.Scrolled.Font, $"a text of {text.Height:0} in {place.Height:0} scrolls by {SummaryScroll.ScrollableHeight:0}, in letters of {lines[0].FontSize:0}, its bar {SummaryBar.Visibility}");
        if (capture is not null) await draw(capture);
        if (scrolls)
        {
            SmoothScroll.Jump(SummaryScroll, SummaryScroll.ScrollableHeight); await AtRestAsync();
            Wrong(At(lines[^1]).Bottom > place.Bottom + 1 || Math.Abs(SummaryBar.Value - SummaryBar.Maximum) > 1 || SummaryScroll.OpacityMask is not LinearGradientBrush { GradientStops: [{ Color.A: 0 }, .., { Color.A: 255 }] }, $"at its end, its last line is at {At(lines[^1]).Bottom:0.#} for {place.Bottom:0.#}, its bar at {SummaryBar.Value:0} of {SummaryBar.Maximum:0}");
        }
        Wrong(!GoBack(), "one step back does nothing");
        await Until(() => SummaryLayer.Visibility != Visibility.Visible && DetailBody.Opacity >= 1 && DetailBack.Opacity >= 1);
        Wrong(SummaryLayer.Visibility == Visibility.Visible || !Shown(DetailOverlay), "one step back does not close it alone");
        Wrong(new FrameworkElement[] { DetailHeroText, DetailAside, DetailBody, DetailBack }.Any(x => x.Opacity < 1) || Moved(before) is { Length: > 0 }, $"the page is not as it was once it is closed: {Moved(before)}");
        Wrong(!On(More()), $"once it is closed the keyboard is on {FocusManager.GetFocusedElement(this)}");
        // The mouse: a click on the cut text opens it, the second press of a double click changes nothing, a click beside the text closes it.
        void Click(FrameworkElement on, int clicks)
        {
            foreach (var routed in SummaryPressedTwice(clicks) ? new[] { MouseLeftButtonUpEvent } : [MouseLeftButtonDownEvent, MouseLeftButtonUpEvent])
                on.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = routed });
        }
        DetailPlay.Focus(); Click(SeriesPage || !DetailAsideMore.IsVisible ? DetailOverview : DetailAsideOverview, 1); var opened = SummaryOpen;
        Click(SummaryLayer, 2); Wrong(!opened || !SummaryOpen, $"a click on the text opens it: {opened}, still there after a double click: {SummaryOpen}");
        Click(SummaryLayer, 1); Wrong(SummaryOpen, "a click beside the text does not close it"); Wrong(!SummaryPressedTwice(2) || SummaryPressedTwice(1), "the second press of a double click that closes it presses the page");
        await Until(() => SummaryLayer.Visibility != Visibility.Visible && DetailBody.Opacity >= 1);
        Wrong(!On(More()), $"opened by a click on the text then closed, the keyboard is on {FocusManager.GetFocusedElement(this)}");
    }
}
