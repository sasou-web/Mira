using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Media;

namespace Mira.Desktop.Views;

/// <summary>
/// A short line in capitals, its letters spaced apart (« A FILM BY MARTIN SCORSESE · 1976 », « STARRING »): WPF's
/// TextBlock has no letter spacing (the Mac's has), so each letter is drawn after the previous one plus
/// <see cref="Spacing"/> em. One line, cut with « … » when it does not fit; the Narrator reads <see cref="Text"/>.
/// </summary>
public sealed class SpacedText : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(SpacedText),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (o, e) => AutomationProperties.SetName(o, (string)e.NewValue)));
    public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(typeof(SpacedText),
        new FrameworkPropertyMetadata(12d, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FontWeightProperty = TextElement.FontWeightProperty.AddOwner(typeof(SpacedText),
        new FrameworkPropertyMetadata(FontWeights.Bold, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(SpacedText),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(nameof(Spacing), typeof(double), typeof(SpacedText),
        new FrameworkPropertyMetadata(.14, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>What it says, written as it is shown (the caller puts it in capitals: <c>ToUpper(Lang.Culture)</c>).</summary>
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public FontWeight FontWeight { get => (FontWeight)GetValue(FontWeightProperty); set => SetValue(FontWeightProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    /// <summary>The room added after each letter, in em (0.14: the page's small capitals).</summary>
    public double Spacing { get => (double)GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    public SpacedText() { SnapsToDevicePixels = true; Focusable = false; }

    private List<FormattedText> Letters(string text)
    {
        var family = (FontFamily)GetValue(TextElement.FontFamilyProperty);
        var face = new Typeface(family, FontStyles.Normal, FontWeight, FontStretches.Normal);
        var dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        return text.Select(x => new FormattedText(x.ToString(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, FontSize, Foreground, dip)).ToList();
    }
    private double Gap => FontSize * Spacing;
    private double LineHeight => Math.Ceiling(FontSize * 1.364);

    protected override Size MeasureOverride(Size available)
    {
        var letters = Letters(Text);
        var width = letters.Sum(x => x.WidthIncludingTrailingWhitespace) + Gap * Math.Max(0, letters.Count - 1);
        return new(Math.Min(Math.Ceiling(width), double.IsInfinity(available.Width) ? width : available.Width), LineHeight);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var letters = Letters(Text);
        var room = ActualWidth;
        var whole = letters.Sum(x => x.WidthIncludingTrailingWhitespace) + Gap * Math.Max(0, letters.Count - 1);
        if (whole > room + .5)
        {
            // Cut: as many letters as fit with « … » after them.
            var ellipsis = Letters("…")[0];
            var used = ellipsis.WidthIncludingTrailingWhitespace; var kept = 0;
            while (kept < letters.Count && used + letters[kept].WidthIncludingTrailingWhitespace + Gap <= room) { used += letters[kept].WidthIncludingTrailingWhitespace + Gap; kept++; }
            letters = letters.Take(kept).Append(ellipsis).ToList();
        }
        var top = (ActualHeight - letters.DefaultIfEmpty().Max(x => x?.Height ?? 0)) / 2;
        var x = 0d;
        foreach (var letter in letters) { dc.DrawText(letter, new Point(x, top)); x += letter.WidthIncludingTrailingWhitespace + Gap; }
    }
}
