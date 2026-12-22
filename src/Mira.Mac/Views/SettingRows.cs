using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>A row the search of Settings reads: what it shows, and the words kept for it, never shown (<see cref="SettingTexts"/>).</summary>
public interface ISettingRow
{
    string Title { get; }
    string About { get; }
    string State { get; }
    string SearchWords { get; }
}

/// <summary>
/// One card of Settings, for settings that go together, as Windows' SettingGroup: its rows one under the other, a hairline
/// between two that show (« Lighter settings », docs/DECISIONS.md). It draws itself, room below it included, and takes
/// none while no row shows: rows come and go by themselves (an administrator's), and a search hides them.
/// </summary>
public sealed class SettingGroup : Control
{
    /// <summary>The room under a card, before the next one.</summary>
    private const double Gap = 12;
    /// <summary>Where the rows' words start: the hairline starts there too.</summary>
    public const double Edge = 20;

    /// <summary>Inside an unfolded row: darker, no card of its own.</summary>
    public bool Inside { get; init; }
    /// <summary>Rows that come and go together inside another card: no card, no colour, only their hairlines.</summary>
    public bool Within { get; init; }
    /// <summary>No hairline above this row: it goes on with the one before it (a note, what a press said).</summary>
    public static readonly AttachedProperty<bool> JoinedProperty = AvaloniaProperty.RegisterAttached<SettingGroup, Control, bool>("Joined");
    public static bool GetJoined(Control row) => row.GetValue(JoinedProperty);
    public static void SetJoined(Control row, bool value) => row.SetValue(JoinedProperty, value);

    // Not a Panel: its Render is sealed, and the card draws its own surface and hairlines.
    [Avalonia.Metadata.Content]
    public Avalonia.Controls.Controls Children { get; } = [];

    public SettingGroup() => Children.CollectionChanged += (_, e) =>
    {
        if (e.OldItems is { } gone) foreach (var row in gone.OfType<Control>()) { VisualChildren.Remove(row); LogicalChildren.Remove(row); }
        if (e.NewItems is { } come) for (var i = 0; i < come.Count; i++) { VisualChildren.Insert(e.NewStartingIndex + i, (Control)come[i]!); LogicalChildren.Insert(e.NewStartingIndex + i, (Control)come[i]!); }
        InvalidateMeasure();
    };

    private TextBlock? _heading;
    private double _cardTop;
    private List<double> _lines = [];
    private bool _shows;

    /// <summary>A few words above the card, gone with it.</summary>
    public string Heading
    {
        get => _heading?.Text ?? "";
        set
        {
            if (_heading is null)
            {
                if (value.Length == 0) return;
                _heading = new TextBlock { FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Ui.Faint, Margin = new Thickness(4, 10, 0, 9), TextTrimming = TextTrimming.CharacterEllipsis };
                AutomationProperties.SetHeadingLevel(_heading, 2);
                Children.Insert(0, _heading);
            }
            _heading.Text = value;
        }
    }
    /// <summary>The rows, without the heading.</summary>
    public IEnumerable<Control> Rows => Children.Where(x => !ReferenceEquals(x, _heading));

    protected override Size MeasureOverride(Size room)
    {
        double height = 0, width = 0;
        foreach (var row in Rows)
        {
            row.Measure(new Size(room.Width, double.PositiveInfinity));
            height += row.DesiredSize.Height; width = Math.Max(width, row.DesiredSize.Width);
        }
        _heading?.Measure(new Size(room.Width, double.PositiveInfinity));
        if (height <= 0) return default;
        return new Size(double.IsInfinity(room.Width) ? width : room.Width, height + (_heading?.DesiredSize.Height ?? 0) + (Inside || Within ? 0 : Gap));
    }
    protected override Size ArrangeOverride(Size size)
    {
        var shows = Rows.Any(x => x.IsVisible && x.DesiredSize.Height > 0);
        var top = shows && _heading is { } heading ? heading.DesiredSize.Height : 0;
        _heading?.Arrange(new Rect(0, 0, shows ? size.Width : 0, top));
        var cardTop = top; var lines = new List<double>(); var first = true;
        foreach (var row in Rows)
        {
            var height = row.IsVisible ? row.DesiredSize.Height : 0;
            row.Arrange(new Rect(0, top, size.Width, height));
            if (height <= 0) continue;
            if (!first && !GetJoined(row)) lines.Add(top);
            first = false; top += height;
        }
        if (shows != _shows || cardTop != _cardTop || !lines.SequenceEqual(_lines)) { _shows = shows; _cardTop = cardTop; _lines = lines; InvalidateVisual(); }
        return size;
    }
    public override void Render(DrawingContext context)
    {
        var card = new Rect(0, _cardTop, Bounds.Width, Math.Max(0, Bounds.Height - _cardTop - (Inside || Within ? 0 : Gap)));
        if (!_shows || card.Width <= 0 || card.Height <= 0) return;
        if (Inside) context.DrawRectangle(Ui.Field, null, card);
        else if (!Within) context.DrawGeometry(Ui.SheetRow, null, Squircle.Geometry(card, Ui.RadiusCard.TopLeft));
        var pixel = 1 / (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        foreach (var y in _lines) context.DrawRectangle(Ui.Line, null, new Rect(Edge, Math.Round(y / pixel) * pixel, Math.Max(0, card.Width - Edge), pixel));
    }
}

/// <summary>
/// One setting on one line, as Windows' SettingLine: its name, a few words when the name is not enough, its state, and at
/// the right the one control that changes it, which takes the line's name for VoiceOver. <see cref="More"/> goes under it.
/// </summary>
public sealed class SettingLine : Border, ISettingRow
{
    private readonly StackPanel _all = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _row = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
    private readonly SettingWords _words = new();
    private Control? _control, _more, _lead;

    public SettingLine()
    {
        Padding = new Thickness(SettingGroup.Edge, 8); Least = 57; Classes.Add("setting");
        Grid.SetColumn(_words.Texts, 1); Grid.SetColumn(_words.Now, 2);
        _row.Children.Add(_words.Texts); _row.Children.Add(_words.Now);
        _all.Children.Add(_row); Child = _all;
    }

    public string Title { get => _words.Title; set { _words.Title = value; Speak(); } }
    public string About { get => _words.About; set { _words.About = value; Speak(); } }
    /// <summary>What it is now, before the control: « On », « Yesterday ».</summary>
    public string State { get => _words.State; set => _words.State = value; }
    public IBrush? Dot { get => _words.Dot; set => _words.Dot = value; }
    /// <summary>One word beside the name: « You », « Friend ».</summary>
    public string Badge { get => _words.Badge; set => _words.Badge = value; }
    public string SearchWords { get; set; } = "";
    /// <summary>The line's own height at least (56 and its hairline).</summary>
    public double Least { get => MinHeight; set => MinHeight = value; }

    /// <summary>The setting of <see cref="SettingTexts"/> this line shows.</summary>
    public string Key { init { var text = SettingTexts.Of(value, mac: true); SearchWords = text.Words; Title = text.Name; About = text.About; } }
    public Control? Control
    {
        get => _control;
        set
        {
            if (_control is not null) _row.Children.Remove(_control);
            _control = value; if (value is null) return;
            value.VerticalAlignment = VerticalAlignment.Center; if (value.Margin == default) value.Margin = new Thickness(16, 0, 0, 0);
            Grid.SetColumn(value, 3); _row.Children.Add(value); Speak();
        }
    }
    /// <summary>Under the line: a list, a progress, what the last press said.</summary>
    public Control? More
    {
        get => _more;
        set { if (_more is not null) _all.Children.Remove(_more); _more = value; if (value is not null) _all.Children.Add(value); }
    }
    /// <summary>Before the name: an icon, a photo.</summary>
    public Control? Lead
    {
        get => _lead;
        set
        {
            if (_lead is not null) _row.Children.Remove(_lead);
            _lead = value; if (value is null) return;
            if (value.Margin == default) value.Margin = new Thickness(0, 0, 14, 0);
            _row.Children.Insert(0, value);
        }
    }
    private void Speak() => SettingWords.Give(_control, Title, About);
}

/// <summary>
/// A setting with more under it, unfolded in place, as Windows' SettingFold: the whole line opens and closes it, a control
/// beside its chevron works without unfolding.
/// </summary>
public sealed class SettingFold : Border, ISettingRow
{
    private readonly SettingWords _words = new();
    private readonly Grid _row = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto"), Margin = new Thickness(SettingGroup.Edge, 8) };
    private readonly Icon _chevron = new("down", 16) { Foreground = Ui.Faint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), IsHitTestVisible = false };
    private readonly StackPanel _all = new();
    private readonly Border _body = new() { IsVisible = false };
    private Control? _extra, _lead;

    /// <summary>The line itself, its button for the keyboard and VoiceOver.</summary>
    public Button Header { get; } = new() { Classes = { "fold" }, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };

    public SettingFold()
    {
        Classes.Add("setting");
        // The words over the button never take its clicks; a switch on the line takes its own.
        _words.Texts.IsHitTestVisible = _words.Now.IsHitTestVisible = false;
        Grid.SetColumn(_words.Texts, 1); Grid.SetColumn(_words.Now, 2); Grid.SetColumn(_chevron, 4);
        _row.Children.Add(_words.Texts); _row.Children.Add(_words.Now); _row.Children.Add(_chevron);
        var line = new Panel { MinHeight = 57, Children = { Header, _row } };
        _row.VerticalAlignment = VerticalAlignment.Center;
        _all.Children.Add(line); _all.Children.Add(_body); Child = _all;
        Header.Click += (_, _) => IsExpanded = !IsExpanded;
        Say();
    }

    public string Title { get => _words.Title; set { _words.Title = value; Say(); } }
    public string About { get => _words.About; set { _words.About = value; Say(); } }
    public string State { get => _words.State; set { _words.State = value; Say(); } }
    public IBrush? Dot { get => _words.Dot; set => _words.Dot = value; }
    public string SearchWords { get; set; } = "";
    /// <summary>The setting of <see cref="SettingTexts"/> this line shows.</summary>
    public string Key { init { var text = SettingTexts.Of(value, mac: true); SearchWords = text.Words; Title = text.Name; About = text.About; } }
    /// <summary>A switch or a button on the line itself, beside the chevron: it works without unfolding.</summary>
    public Control? Extra
    {
        get => _extra;
        set
        {
            if (_extra is not null) _row.Children.Remove(_extra);
            _extra = value; if (value is null) return;
            value.VerticalAlignment = VerticalAlignment.Center; if (value.Margin == default) value.Margin = new Thickness(16, 0, 0, 0);
            Grid.SetColumn(value, 3); _row.Children.Add(value); Say();
        }
    }
    public Control? Lead
    {
        get => _lead;
        set
        {
            if (_lead is not null) _row.Children.Remove(_lead);
            _lead = value; if (value is null) return;
            value.IsHitTestVisible = false; if (value.Margin == default) value.Margin = new Thickness(0, 0, 14, 0);
            _row.Children.Insert(0, value);
        }
    }
    /// <summary>What unfolds under the line.</summary>
    public Control? Content { get => _body.Child; set => _body.Child = value; }
    public bool IsExpanded
    {
        get => _body.IsVisible;
        set
        {
            if (_body.IsVisible == value) return;
            _body.IsVisible = value; _chevron.Kind = value ? "up" : "down"; Say();
            Expanded?.Invoke(value);
        }
    }
    /// <summary>Opened (true) or closed, by the person or a search.</summary>
    public event Action<bool>? Expanded;
    private void Say()
    {
        AutomationProperties.SetName(Header, Title);
        AutomationProperties.SetHelpText(Header, string.Join(" · ", new[] { IsExpanded ? L("Déplié", "Expanded") : L("Replié", "Collapsed"), State, About }.Where(x => x.Length > 0)));
        SettingWords.Give(_extra, Title, "");
    }
}

/// <summary>What the lines of Settings say, drawn the same for one that unfolds and one that does not.</summary>
internal sealed class SettingWords
{
    private readonly TextBlock _title = new() { FontSize = 14, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _about = new() { FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0), IsVisible = false };
    private readonly TextBlock _state = new() { FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 320 };
    private readonly Ellipse _dot = new() { Width = 7, Height = 7, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly TextBlock _badgeText = new() { FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextSecondary };
    private readonly Border _badge;
    public StackPanel Texts { get; } = new() { VerticalAlignment = VerticalAlignment.Center };
    public StackPanel Now { get; } = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), IsVisible = false };

    public SettingWords()
    {
        _badge = new Border { CornerRadius = new CornerRadius(5), Background = Ui.Raised2, Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsVisible = false, Child = _badgeText };
        var name = new DockPanel { LastChildFill = false, Children = { _title, _badge } };
        Texts.Children.Add(name); Texts.Children.Add(_about);
        Now.Children.Add(_dot); Now.Children.Add(_state);
    }
    public string Title { get => _title.Text ?? ""; set { _title.Text = value; _title.IsVisible = value.Length > 0; } }
    public string About { get => _about.Text ?? ""; set { _about.Text = value; _about.IsVisible = value.Length > 0; } }
    public string State { get => _state.Text ?? ""; set { _state.Text = value; Now.IsVisible = value.Length > 0; } }
    public IBrush? Dot { get => _dot.Fill; set { _dot.Fill = value; _dot.IsVisible = value is not null; } }
    public string Badge { get => _badgeText.Text ?? ""; set { _badgeText.Text = value; _badge.IsVisible = value.Length > 0; } }

    private static readonly AttachedProperty<bool> GivenProperty = AvaloniaProperty.RegisterAttached<SettingWords, Control, bool>("Given");
    /// <summary>A control named for VoiceOver after its setting, unless it was named by hand.</summary>
    public static void Give(Control? control, string title, string about)
    {
        if (control is Button and not Avalonia.Controls.Primitives.ToggleButton) { if (string.IsNullOrEmpty(AutomationProperties.GetHelpText(control))) AutomationProperties.SetHelpText(control, title); return; }
        if (control is not Avalonia.Controls.Primitives.ToggleButton and not ComboBox and not Slider and not TextBox) return;
        if (!control.GetValue(GivenProperty) && !string.IsNullOrEmpty(AutomationProperties.GetName(control))) return;
        control.SetValue(GivenProperty, true);
        AutomationProperties.SetName(control, title); AutomationProperties.SetHelpText(control, about);
    }
}
