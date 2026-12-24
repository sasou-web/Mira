using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// The choices of « Aspect des sous-titres », as on Windows (Views/SubtitleLookChoices.cs of Mira.Desktop; maquette A,
/// ogsas, 2026-12-24), the same in the player's menu and in Settings: the six looks, each a small picture of itself, and
/// the font, colour, outline and background one by one. A choice goes into the settings at once, then
/// <paramref name="changed"/> puts it on the film and keeps it; nothing is built anew, the keyboard stays where it was.
/// </summary>
/// <param name="group">Where these are, for the names of the tracks.</param>
internal sealed class SubtitleLookChoices(string group, PlayerSettings settings, Action changed)
{
    private readonly List<Action> _show = [];
    private readonly List<Image> _pictures = [];
    /// <summary>The words of a preview, and of a look's small picture.</summary>
    public static string Sample => L("Encore un épisode ?", "One more episode?");
    private static string Word => L("Bonjour", "Hello");
    /// <summary>A bright scene, where a white subtitle is hardest to read: behind a preview without a film.</summary>
    public static LinearGradientBrush Scene() => new() { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new GradientStop(Color.Parse("#DCE3EA"), 0), new GradientStop(Color.Parse("#A9B4C0"), .62), new GradientStop(Color.Parse("#545B64"), 1) } };

    /// <summary>What the settings hold, on every choice made here.</summary>
    public void Show() { foreach (var show in _show) show(); }
    /// <summary>Behind the looks: the film's own picture; without one, the bright scene.</summary>
    public void Behind(IImage? picture) { foreach (var image in _pictures) { image.Source = picture; ((Panel)image.Parent!).Background = picture is null ? Scene() : Ui.Raised2; } }

    private Button Choice(Button button, string name, Func<bool> chosen, Action choose, Action<bool>? mark = null)
    {
        button.Click += (_, _) => { choose(); Show(); changed(); };
        void Now() { var on = chosen(); button.Classes.Set("on", on); AutomationProperties.SetName(button, on ? name + L(", choisi", ", selected") : name); mark?.Invoke(on); }
        _show.Add(Now); Now();
        return button;
    }

    /// <summary>The six looks, <paramref name="columns"/> to a row, their pictures <paramref name="height"/> high.</summary>
    public UniformGrid Looks(int columns, double height)
    {
        var grid = new UniformGrid { Columns = columns };
        foreach (var look in SubtitleLook.All)
        {
            var picture = new Image { Stretch = Stretch.UniformToFill, Opacity = .62 }; _pictures.Add(picture);
            var sample = new SubtitleSample { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0) };
            // At 40, whatever the size chosen: six looks to compare, not six sizes.
            sample.Show(SubtitleStyle.Drawn(look.Settings(SubtitleStyle.DefaultSize)), Word, height / 118);
            var edge = new Border { BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Padding = new Thickness(2), CornerRadius = Ui.RadiusMenu, Child = new Border { Height = height, CornerRadius = Ui.RadiusControl, ClipToBounds = true, Child = new Panel { Background = Scene(), Children = { picture, sample } } } };
            var words = new TextBlock { Text = look.Label, FontSize = 12, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 2, 2, 6) };
            var button = new Button { Classes = { "sublook" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = Ui.Column(0, edge, words) };
            var on = false;
            void Paint() { edge.BorderBrush = on ? Ui.Ink : button.IsPointerOver ? Ui.LineStrong : Brushes.Transparent; words.Foreground = on || button.IsPointerOver ? Ui.Ink : Ui.Muted; words.FontWeight = on ? FontWeight.Bold : FontWeight.SemiBold; }
            button.PointerEntered += (_, _) => Paint(); button.PointerExited += (_, _) => Paint();
            grid.Children.Add(Choice(button, look.Label, () => SubtitleLook.Of(settings) == look, () => look.Apply(settings), chosen => { on = chosen; Paint(); }));
        }
        return grid;
    }
    /// <summary>The fonts, each written in itself.</summary>
    public UniformGrid Fonts()
    {
        var grid = new UniformGrid { Columns = 3 };
        foreach (var font in SubtitleFont.All)
            grid.Children.Add(Choice(new Button { Classes = { "subpick" }, Height = 34, Margin = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Stretch, FontFamily = SubtitleSample.Family(font), Content = font.Label },
                font.Label, () => SubtitleFont.Of(settings.SubtitleFont) == font, () => settings.SubtitleFont = font.Name));
        return grid;
    }
    public StackPanel Colors()
    {
        var row = Ui.Row(2);
        foreach (var (name, color, label) in SubtitleStyle.Colors)
        {
            var dot = new Button { Classes = { "subpick", "dot" }, Width = 32, Height = 32, Content = new Ellipse { Width = 17, Height = 17, Fill = Ui.Brush(color) } };
            ToolTip.SetTip(dot, label);
            row.Children.Add(Choice(dot, label, () => SubtitleStyle.ColorName(settings) == name, () => settings.SubtitleColor = name));
        }
        return row;
    }
    /// <summary>« Contour », greyed out on a background, where neither outline nor shadow is drawn.</summary>
    public Control Outlines()
    {
        var track = Track("outline", SubtitleStyle.Outlines, SubtitleStyle.Outline, (to, name) => to.SubtitleOutline = name);
        void Now() => track.IsEnabled = SubtitleStyle.OutlineDrawn(settings);
        _show.Add(Now); Now();
        return track;
    }
    public Control Backgrounds() => Track("background", SubtitleStyle.Backgrounds, SubtitleStyle.Background, SubtitleStyle.SetBackground);
    private Squircle Track(string name, IReadOnlyList<(string Name, string Label)> choices, Func<PlayerSettings, string> read, Action<PlayerSettings, string> write)
    {
        var track = new ChoiceTrack(0, $"subtitles.{group}.{name}");
        foreach (var (value, label) in choices)
        {
            var index = track.Count;
            track.Add(Choice(new Button { Content = label, Classes = { "menuchip" } }, label, () => read(settings) == value, () => write(settings, value), on => { if (on && track.Count > index && track.Selected != index) track.Select(index); }), read(settings) == value);
        }
        return new Squircle { Background = Ui.Inset, BorderBrush = Ui.Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), Padding = new Thickness(3), VerticalAlignment = VerticalAlignment.Center, Child = track };
    }
}
