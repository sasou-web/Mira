using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// « Skip intro » and « Next episode · 8 » in the mini-player and in picture in picture, as on Windows (SmallSkip there): the
/// player's own pill, small, in the bottom right corner (mock-up A, 2026-12-23), with a cross for « Cancel » while the next
/// episode counts down.
/// </summary>
public sealed class SmallSkip : StackPanel
{
    private readonly TextBlock _text = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, FontFeatures = new FontFeatureCollection { FontFeature.Parse("tnum") } };
    private readonly Button _skip, _stay;
    private bool _counted;
    public event Action? Skip, Stay;
    public bool Shown => IsVisible;
    /// <summary>From the mini-player's bottom to just above it, in its corner.</summary>
    public const double Room = PictureInPicture.SkipInset + PictureInPicture.SkipHeight + 4;
    /// <summary>For the self-check: what it says, and whether the countdown can be cancelled.</summary>
    internal string Text => _text.Text ?? "";
    internal bool CanStay => _stay.IsVisible;
    internal void Press(bool stay) { if (stay) Stay?.Invoke(); else Skip?.Invoke(); }

    public SmallSkip()
    {
        Orientation = Orientation.Horizontal; HorizontalAlignment = HorizontalAlignment.Right; VerticalAlignment = VerticalAlignment.Bottom; Margin = new Thickness(PictureInPicture.SkipInset); IsVisible = false;
        Transitions = [new ThicknessTransition { Property = MarginProperty, Duration = TimeSpan.FromMilliseconds(260), Easing = new CubicEaseOut() }];
        _skip = Pill(Ui.Row(8, _text, new Icon("skip", 14) { VerticalAlignment = VerticalAlignment.Center }), () => Skip?.Invoke());
        _skip.Padding = new Thickness(13, 0);
        _stay = Pill(new Icon("close", 13), () => Stay?.Invoke());
        _stay.Width = PictureInPicture.SkipHeight; _stay.Padding = default; _stay.HorizontalContentAlignment = HorizontalAlignment.Center; _stay.Margin = new Thickness(PictureInPicture.SkipGap, 0, 0, 0); _stay.IsVisible = false;
        ToolTip.SetTip(_stay, L("Rester sur cet épisode", "Stay on this episode")); AutomationProperties.SetName(_stay, L("Annuler l’épisode suivant automatique", "Cancel the automatic next episode"));
        Children.Add(_skip); Children.Add(_stay);
    }
    private static Button Pill(object content, Action click)
    {
        var button = new Button { Classes = { "pill" }, Content = content, Height = PictureInPicture.SkipHeight, FontSize = 13, CornerRadius = Ui.RadiusControl, VerticalContentAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => click();
        return button;
    }
    /// <summary>Each tick of the player. <paramref name="name"/>: what VoiceOver says, without the seconds that go by.</summary>
    /// <param name="lift">How far above its corner: over the bar while the controls show.</param>
    public void Update(bool show, string text, string name, bool counting, double lift = 0)
    {
        if (show)
        {
            _text.MinWidth = counting && _counted ? Math.Max(_text.MinWidth, _text.Bounds.Width) : 0; _counted = counting;
            _text.Text = text; _stay.IsVisible = counting;
            if (AutomationProperties.GetName(_skip) != name) { AutomationProperties.SetName(_skip, name); ToolTip.SetTip(_skip, name + " · S"); }
        }
        const double inset = PictureInPicture.SkipInset;
        Margin = new Thickness(inset, inset, inset, inset + lift);
        IsVisible = show;
    }
}
