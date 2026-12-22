using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using Mira.Core;

namespace Mira.Desktop.Views;

/// <summary>A row the search of Settings reads: what it shows, and the words kept for it, never shown (<see cref="SettingTexts"/>).</summary>
public interface ISettingRow
{
    string Title { get; }
    string About { get; }
    string State { get; }
    string SearchWords { get; }
}

/// <summary>
/// One card of Settings, for settings that go together: its rows one under the other, a hairline between two that show
/// (« Lighter settings », docs/DECISIONS.md). It draws itself, room below it included, and takes none while no row
/// shows: rows come and go by themselves (an administrator's), and a search folds them.
/// </summary>
public sealed class SettingGroup : Panel
{
    /// <summary>The room under a card, before the next one.</summary>
    private const double Gap = 12;
    /// <summary>Where the rows' words start: the hairline starts there too.</summary>
    public const double Edge = 20;

    /// <summary>Inside an unfolded row: darker, set in, no card of its own.</summary>
    public static readonly DependencyProperty InsideProperty = DependencyProperty.Register(nameof(Inside), typeof(bool), typeof(SettingGroup), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public bool Inside { get => (bool)GetValue(InsideProperty); set => SetValue(InsideProperty, value); }
    /// <summary>Rows that come and go together inside another card: no card, no colour, only their hairlines.</summary>
    public bool Within { get; set; }
    /// <summary>A few words above the card, gone with it.</summary>
    public static readonly DependencyProperty HeadingProperty = DependencyProperty.Register(nameof(Heading), typeof(string), typeof(SettingGroup), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure, (d, _) => ((SettingGroup)d).ShowHeading()));
    public string Heading { get => (string)GetValue(HeadingProperty); set => SetValue(HeadingProperty, value); }
    /// <summary>No hairline above this row: it goes on with the one before it (a note, a list under its title).</summary>
    public static readonly DependencyProperty JoinedProperty = DependencyProperty.RegisterAttached("Joined", typeof(bool), typeof(SettingGroup), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentArrange));
    public static bool GetJoined(DependencyObject element) => (bool)element.GetValue(JoinedProperty);
    public static void SetJoined(DependencyObject element, bool value) => element.SetValue(JoinedProperty, value);

    private TextBlock? _heading;
    private double _cardTop;
    private List<double> _lines = [];
    private bool _shows;

    /// <summary>The rows, without the heading.</summary>
    public IEnumerable<FrameworkElement> Rows => InternalChildren.OfType<FrameworkElement>().Where(x => !ReferenceEquals(x, _heading));

    /// <summary>A page's own small title: never a setting, gone with its card.</summary>
    public static bool IsHeading(FrameworkElement element) => element is TextBlock { Parent: SettingGroup group } && ReferenceEquals(element, group._heading);
    private void ShowHeading()
    {
        if (_heading is null)
        {
            _heading = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 10, 0, 9), TextTrimming = TextTrimming.CharacterEllipsis };
            _heading.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
            AutomationProperties.SetHeadingLevel(_heading, AutomationHeadingLevel.Level2);
            InternalChildren.Insert(0, _heading);
        }
        _heading.Text = Heading;
    }

    protected override Size MeasureOverride(Size room)
    {
        double height = 0, width = 0;
        foreach (var row in Rows)
        {
            row.Measure(new Size(room.Width, double.PositiveInfinity));
            height += row.DesiredSize.Height; width = Math.Max(width, row.DesiredSize.Width);
        }
        _heading?.Measure(new Size(room.Width, double.PositiveInfinity));
        if (height <= 0) return new Size(0, 0);
        return new Size(double.IsInfinity(room.Width) ? width : room.Width, height + (Heading.Length > 0 && _heading is not null ? _heading.DesiredSize.Height : 0) + (Inside || Within ? 0 : Gap));
    }
    protected override Size ArrangeOverride(Size size)
    {
        var shows = Rows.Any(x => x.DesiredSize.Height > 0);
        var top = shows && _heading is { } heading && Heading.Length > 0 ? heading.DesiredSize.Height : 0;
        _heading?.Arrange(new Rect(0, 0, shows ? size.Width : 0, top));
        var cardTop = top; var lines = new List<double>(); var first = true;
        foreach (var row in Rows)
        {
            var height = row.DesiredSize.Height;
            row.Arrange(new Rect(0, top, size.Width, height));
            if (height <= 0) continue;
            if (!first && !GetJoined(row)) lines.Add(top);
            first = false; top += height;
        }
        // An unfolded row at the end is cut to the card's corners, as the wash of its header is.
        if (!Inside && !Within && shows) Clip = new CombinedGeometry(GeometryCombineMode.Union, new RectangleGeometry(new Rect(0, 0, size.Width, cardTop)), Squircle.Geometry(new Rect(0, cardTop, size.Width, Math.Max(0, top - cardTop)), Palette.Card.TopLeft));
        else Clip = null;
        if (shows != _shows || cardTop != _cardTop || !lines.SequenceEqual(_lines)) { _shows = shows; _cardTop = cardTop; _lines = lines; InvalidateVisual(); }
        return size;
    }
    protected override void OnRender(DrawingContext dc)
    {
        var card = new Rect(0, _cardTop, RenderSize.Width, Math.Max(0, RenderSize.Height - _cardTop - (Inside || Within ? 0 : Gap)));
        if (!_shows || card.Width <= 0 || card.Height <= 0) return;
        if (Inside) dc.DrawRectangle(Palette.Get("Field"), null, card);
        else if (!Within) dc.DrawGeometry(Palette.Get("SheetRow"), null, Squircle.Geometry(card, Palette.Card.TopLeft));
        // One device pixel, on the pixel grid, under the row before it.
        var pixel = 1 / VisualTreeHelper.GetDpi(this).DpiScaleY;
        var guides = new GuidelineSet(); foreach (var y in _lines) guides.GuidelinesY.Add(y);
        dc.PushGuidelineSet(guides);
        foreach (var y in _lines) dc.DrawRectangle(Palette.Get("Line"), null, new Rect(Edge, y, Math.Max(0, card.Width - Edge), pixel));
        dc.Pop();
    }
}

/// <summary>
/// One setting on one line: its name, a few words when the name is not enough, its state, and at the right the one
/// control that changes it, which takes the line's name for a screen reader. <see cref="More"/> goes under it.
/// </summary>
[ContentProperty(nameof(Control))]
public sealed class SettingLine : Border, ISettingRow
{
    private static DependencyProperty Words(string name) => DependencyProperty.Register(name, typeof(string), typeof(SettingLine), new FrameworkPropertyMetadata("", (d, _) => ((SettingLine)d).Show()));
    public static readonly DependencyProperty TitleProperty = Words(nameof(Title)), AboutProperty = Words(nameof(About)), StateProperty = Words(nameof(State));
    public static readonly DependencyProperty DotProperty = DependencyProperty.Register(nameof(Dot), typeof(Brush), typeof(SettingLine), new FrameworkPropertyMetadata(null, (d, _) => ((SettingLine)d).Show()));
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string About { get => (string)GetValue(AboutProperty); set => SetValue(AboutProperty, value); }
    /// <summary>What it is now, before the control: « On », « Yesterday ».</summary>
    public string State { get => (string)GetValue(StateProperty); set => SetValue(StateProperty, value); }
    public Brush? Dot { get => (Brush?)GetValue(DotProperty); set => SetValue(DotProperty, value); }
    public string SearchWords { get; set; } = "";
    /// <summary>One word beside the name: « You », « Friend ».</summary>
    public string Badge { get => _badgeText.Text; set { _badgeText.Text = value; _badge.Visibility = value.Length > 0 ? Visibility.Visible : Visibility.Collapsed; } }

    private readonly TextBlock _badgeText = new() { FontSize = 11, FontWeight = FontWeights.SemiBold };
    private readonly Border _badge = new() { CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly StackPanel _all = new();
    private readonly Grid _row = new();
    private readonly TextBlock _title = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _about = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) };
    private readonly TextBlock _state = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 320 };
    private readonly Ellipse _dot = new() { Width = 7, Height = 7, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _now = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
    private UIElement? _control, _more, _lead;
    private string? _key;

    public SettingLine()
    {
        Padding = new Thickness(SettingGroup.Edge, 8, SettingGroup.Edge, 8);
        _about.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); _state.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) _row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        _badge.Child = _badgeText; _badge.SetResourceReference(BackgroundProperty, "Raised2"); _badgeText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        var name = new DockPanel { LastChildFill = false }; name.Children.Add(_title); name.Children.Add(_badge);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; texts.Children.Add(name); texts.Children.Add(_about);
        _now.Children.Add(_dot); _now.Children.Add(_state);
        Grid.SetColumn(texts, 1); Grid.SetColumn(_now, 2);
        _row.Children.Add(texts); _row.Children.Add(_now);
        _all.Children.Add(_row); Child = _all; _all.VerticalAlignment = VerticalAlignment.Center;
        Show();
    }

    /// <summary>The setting of <see cref="SettingTexts"/> this line shows.</summary>
    public string? Key
    {
        get => _key;
        set
        {
            _key = value; if (value is null) return;
            var text = SettingTexts.Of(value); SearchWords = text.Words; Title = text.Name; About = text.About;
        }
    }
    public UIElement? Control
    {
        get => _control;
        set
        {
            if (_control is not null) _row.Children.Remove(_control);
            _control = value; if (value is null) return;
            if (value is FrameworkElement element) { element.VerticalAlignment = VerticalAlignment.Center; if (element.Margin == default) element.Margin = new Thickness(16, 0, 0, 0); }
            if (value is ComboBox { Width: double.NaN } combo) combo.Width = 184;
            Grid.SetColumn(value, 3); _row.Children.Add(value); Show();
        }
    }
    /// <summary>Under the line: a list, a progress, what the last press said.</summary>
    public UIElement? More
    {
        get => _more;
        set { if (_more is not null) _all.Children.Remove(_more); _more = value; if (value is not null) _all.Children.Add(value); }
    }
    /// <summary>Before the name: an icon, a photo.</summary>
    public UIElement? Lead
    {
        get => _lead;
        set
        {
            if (_lead is not null) _row.Children.Remove(_lead);
            _lead = value; if (value is null) return;
            if (value is FrameworkElement { Margin: var margin } element && margin == default) element.Margin = new Thickness(0, 0, 14, 0);
            _row.Children.Insert(0, value);
        }
    }
    /// <summary>The line's own height at least (56 and its hairline); 0 when a search folds it (its MaxHeight).</summary>
    public double Least { get; set; } = 57;
    protected override Size MeasureOverride(Size room)
    {
        var size = base.MeasureOverride(room);
        return new Size(size.Width, Math.Max(size.Height, Least));
    }

    private void Show()
    {
        _title.Text = Title; _about.Text = About; _state.Text = State;
        _title.Visibility = Title.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _about.Visibility = About.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _dot.Fill = Dot; _dot.Visibility = Dot is null ? Visibility.Collapsed : Visibility.Visible;
        _now.Visibility = State.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SettingNames.Give(_control, Title, About);
    }
}

/// <summary>
/// A setting with more under it, unfolded in place: the whole line opens and closes it (the header is a ToggleButton
/// named HeaderSite: a screen reader hears the setting's name, « collapsed » or « expanded »).
/// </summary>
public sealed class SettingFold : Expander, ISettingRow
{
    public static readonly DependencyProperty AboutProperty = DependencyProperty.Register(nameof(About), typeof(string), typeof(SettingFold), new PropertyMetadata("", (d, _) => ((SettingFold)d).Say()));
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(nameof(State), typeof(string), typeof(SettingFold), new PropertyMetadata("", (d, _) => ((SettingFold)d).Say()));
    public static readonly DependencyProperty DotProperty = DependencyProperty.Register(nameof(Dot), typeof(Brush), typeof(SettingFold));
    public static readonly DependencyProperty ExtraProperty = DependencyProperty.Register(nameof(Extra), typeof(object), typeof(SettingFold), new PropertyMetadata(null, (d, e) => ((SettingFold)d).Keep(e.OldValue, e.NewValue)));
    public static readonly DependencyProperty LeadProperty = DependencyProperty.Register(nameof(Lead), typeof(object), typeof(SettingFold), new PropertyMetadata(null, (d, e) => ((SettingFold)d).Keep(e.OldValue, e.NewValue)));
    public string Title { get => Header as string ?? ""; set { Header = value; Say(); } }
    public string About { get => (string)GetValue(AboutProperty); set => SetValue(AboutProperty, value); }
    public string State { get => (string)GetValue(StateProperty); set => SetValue(StateProperty, value); }
    public Brush? Dot { get => (Brush?)GetValue(DotProperty); set => SetValue(DotProperty, value); }
    /// <summary>A switch or a button on the line itself, beside the chevron: it works without unfolding.</summary>
    public object? Extra { get => GetValue(ExtraProperty); set => SetValue(ExtraProperty, value); }
    /// <summary>Before the name: an icon, a photo.</summary>
    public object? Lead { get => GetValue(LeadProperty); set => SetValue(LeadProperty, value); }
    public string SearchWords { get; set; } = "";
    private string? _key;

    /// <summary>The setting of <see cref="SettingTexts"/> this line shows.</summary>
    public string? Key
    {
        get => _key;
        set
        {
            _key = value; if (value is null) return;
            var text = SettingTexts.Of(value); SearchWords = text.Words; Title = text.Name; About = text.About;
        }
    }
    // The controls of the line belong to it (their bindings by name and the search look there), wherever the template puts them.
    private void Keep(object? before, object? now)
    {
        if (before is not null) RemoveLogicalChild(before);
        if (now is DependencyObject && LogicalTreeHelper.GetParent((DependencyObject)now) is null) AddLogicalChild(now);
        Say();
    }
    protected override System.Collections.IEnumerator LogicalChildren
    {
        get
        {
            var children = new List<object>();
            for (var all = base.LogicalChildren; all?.MoveNext() == true;) children.Add(all.Current);
            if (Extra is not null) children.Add(Extra);
            if (Lead is not null) children.Add(Lead);
            return children.GetEnumerator();
        }
    }
    private void Say()
    {
        AutomationProperties.SetName(this, Title);
        AutomationProperties.SetHelpText(this, string.Join(" · ", new[] { State, About }.Where(x => x.Length > 0)));
        SettingNames.Give(Extra as UIElement, Title, "");
    }
}

/// <summary>A control named for a screen reader after its setting, unless it was named by hand.</summary>
internal static class SettingNames
{
    private static readonly DependencyProperty GivenProperty = DependencyProperty.RegisterAttached("Given", typeof(bool), typeof(SettingNames), new PropertyMetadata(false));
    public static void Give(UIElement? control, string title, string about)
    {
        if (control is Button && control.ReadLocalValue(AutomationProperties.HelpTextProperty) == DependencyProperty.UnsetValue) { AutomationProperties.SetHelpText(control, title); return; }
        if (control is not System.Windows.Controls.Primitives.ToggleButton and not ComboBox and not Slider and not TextBox) return;
        if (!(bool)control.GetValue(GivenProperty) && control.ReadLocalValue(AutomationProperties.NameProperty) != DependencyProperty.UnsetValue) return;
        control.SetValue(GivenProperty, true);
        AutomationProperties.SetName(control, title); AutomationProperties.SetHelpText(control, about);
    }
}
