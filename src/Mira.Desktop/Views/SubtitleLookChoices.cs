using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using Mira.Core;

namespace Mira.Desktop.Views;

/// <summary>
/// The choices of « Aspect des sous-titres » (maquette A, ogsas, 2026-12-24), the same in the player's menu and in
/// Réglages: the six looks, each a small picture of itself, and the font, colour, outline and background one by one. A
/// choice goes into the settings at once, then <paramref name="changed"/> puts it on the film and keeps it.
/// </summary>
/// <param name="group">Where these are, for the groups of radio buttons.</param>
internal sealed class SubtitleLookChoices(string group, Func<PlayerSettings> settings, Action changed)
{
    private readonly List<Action> _show = [];
    private readonly List<Image> _pictures = [];
    private bool _showing;
    /// <summary>The words of a preview, and of a look's small picture.</summary>
    public static string Sample => L("Encore un épisode ?", "One more episode?");
    private static string Word => L("Bonjour", "Hello");

    /// <summary>What the settings hold, on every choice made here.</summary>
    public void Show() { _showing = true; try { foreach (var show in _show) show(); } finally { _showing = false; } }
    /// <summary>Behind the looks: the film's own picture, or Home's.</summary>
    public void Behind(ImageSource? picture) { foreach (var image in _pictures) image.Source = picture; }

    private T Choice<T>(T button, string name, Func<bool> chosen, Action choose) where T : ToggleButton
    {
        AutomationProperties.SetName(button, name);
        button.Checked += (_, _) => { if (_showing) return; choose(); changed(); };
        _show.Add(() => button.IsChecked = chosen());
        return button;
    }
    private static Style Look(string key) => (Style)Application.Current.FindResource(key);

    /// <summary>The six looks, <paramref name="columns"/> to a row, their pictures <paramref name="height"/> high.</summary>
    public UniformGrid Looks(int columns, double height)
    {
        var grid = new UniformGrid { Columns = columns };
        foreach (var look in SubtitleLook.All)
        {
            var picture = new Image { Stretch = Stretch.UniformToFill, Opacity = .62 }; _pictures.Add(picture);
            var sample = new SubtitleSample { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
            // At 40, whatever the size chosen: six looks to compare, not six sizes.
            sample.Show(SubtitleStyle.Drawn(look.Settings(SubtitleStyle.DefaultSize)), Word, height / 118);
            var card = new Squircle { Height = height, CornerRadius = Palette.Control, Background = Palette.Get("Raised2"), ClipContent = true, Child = new Grid { Children = { picture, sample } } };
            grid.Children.Add(Choice(new ChoiceButton { Style = Look("SubtitleLookChoice"), GroupName = group + "-look", Content = card, Tag = look.Label }, look.Label, () => SubtitleLook.Of(settings()) == look, () => look.Apply(settings())));
        }
        return grid;
    }
    /// <summary>The look chosen, for the keyboard to start on; the first when the settings are any other mix.</summary>
    public static Control? Chosen(UniformGrid looks) => looks.Children.OfType<RadioButton>().FirstOrDefault(x => x.IsChecked == true) ?? looks.Children.OfType<RadioButton>().FirstOrDefault();

    /// <summary>The fonts, each written in itself.</summary>
    public UniformGrid Fonts()
    {
        var grid = new UniformGrid { Columns = 3 };
        foreach (var font in SubtitleFont.All)
            grid.Children.Add(Choice(new ChoiceButton { Style = Look("SubtitleFontChoice"), GroupName = group + "-font", FontFamily = SubtitleSample.Family(font), Content = font.Label },
                font.Label, () => SubtitleFont.Of(settings().SubtitleFont) == font, () => settings().SubtitleFont = font.Name));
        return grid;
    }
    public StackPanel Colors()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (name, color, label) in SubtitleStyle.Colors)
            row.Children.Add(Choice(new ChoiceButton { Style = Look("SubtitleColorChoice"), GroupName = group + "-color", Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)), ToolTip = label },
                label, () => SubtitleStyle.ColorName(settings()) == name, () => settings().SubtitleColor = name));
        return row;
    }
    /// <summary>« Contour », greyed out on a background, where neither outline nor shadow is drawn.</summary>
    public Border Outlines()
    {
        var track = Track("outline", SubtitleStyle.Outlines, SubtitleStyle.Outline, (to, name) => to.SubtitleOutline = name);
        _show.Add(() => { var drawn = SubtitleStyle.OutlineDrawn(settings()); track.IsEnabled = drawn; track.Opacity = drawn ? 1 : .4; });
        return track;
    }
    public Border Backgrounds() => Track("background", SubtitleStyle.Backgrounds, SubtitleStyle.Background, SubtitleStyle.SetBackground);
    private Border Track(string name, IReadOnlyList<(string Name, string Label)> choices, Func<PlayerSettings, string> read, Action<PlayerSettings, string> write)
    {
        var track = new ChoiceTrack();
        foreach (var (value, label) in choices)
            track.Children.Add(Choice(new ChoiceButton { Style = Look("PlayerSpeedChoice"), GroupName = group + "-" + name, Content = label }, label, () => read(settings()) == value, () => write(settings(), value)));
        return new Border { Style = Look("PlayerSlider"), Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, Child = track };
    }
}
