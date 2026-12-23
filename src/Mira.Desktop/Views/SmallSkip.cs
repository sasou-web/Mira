using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Mira.Core;
using static Mira.Core.Lang;

namespace Mira.Desktop.Views;

/// <summary>
/// « Skip intro » and « Next episode · 8 » in the mini-player and in picture in picture: the player's own pill, small, in the
/// bottom right corner (mock-up A, 2026-12-23), with a cross for « Cancel » while the next episode counts down.
/// </summary>
public sealed class SmallSkip : StackPanel
{
    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _skip, _stay;
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
    private readonly TranslateTransform _shift = new();
    private bool _counted;
    private double _lift;
    public event Action? Skip, Stay;
    /// <summary>The pill over the video, or on its way there.</summary>
    public bool Shown { get; private set; }
    /// <summary>From the video's bottom to just above it.</summary>
    public double Room => _lift + PictureInPicture.SkipInset + PictureInPicture.SkipHeight + 4;
    /// <summary>For the player check: what it says, and whether the countdown can be cancelled.</summary>
    internal string Text => _text.Text;
    internal bool CanStay => _stay.Visibility == Visibility.Visible;
    internal void Press(bool stay) { if (stay) Stay?.Invoke(); else Skip?.Invoke(); }

    public SmallSkip()
    {
        HorizontalAlignment = HorizontalAlignment.Right; VerticalAlignment = VerticalAlignment.Bottom; Margin = new Thickness(PictureInPicture.SkipInset); RenderTransform = _shift;
        Typography.SetNumeralAlignment(_text, FontNumeralAlignment.Tabular);
        _skip = Pill(new StackPanel { Orientation = Orientation.Horizontal, Children = { _text, new Icon { Kind = "skip", Width = 14, Height = 14, Margin = new Thickness(8, 0, 0, 0) } } }, () => Skip?.Invoke());
        _skip.Padding = new Thickness(13, 0, 13, 0);
        _stay = Pill(new Icon { Kind = "close", Width = 13, Height = 13 }, () => Stay?.Invoke());
        _stay.Width = PictureInPicture.SkipHeight; _stay.Padding = default; _stay.Margin = new Thickness(PictureInPicture.SkipGap, 0, 0, 0); _stay.Visibility = Visibility.Collapsed;
        _stay.ToolTip = L("Rester sur cet épisode", "Stay on this episode"); AutomationProperties.SetName(_stay, L("Annuler l’épisode suivant automatique", "Cancel the automatic next episode"));
        _row.Children.Add(_skip); _row.Children.Add(_stay); Children.Add(_row);
    }
    private static Button Pill(object content, Action click)
    {
        var button = new Button { Style = (Style)Application.Current.FindResource("PlayerPill"), Content = content, Height = PictureInPicture.SkipHeight, FontSize = 13, FontWeight = FontWeights.SemiBold };
        button.Click += (_, _) => click();
        return button;
    }
    /// <summary>Each tick of the player. <paramref name="name"/>: what a screen reader says, without the seconds that go by.</summary>
    /// <param name="lift">How far above its corner: over the bar while the controls show.</param>
    public void Update(bool show, string text, string name, bool counting, double lift)
    {
        if (show)
        {
            // Each new text sends the layered window again: only a new one.
            _text.MinWidth = counting && _counted ? Math.Max(_text.MinWidth, _text.ActualWidth) : 0; _counted = counting;
            if (_text.Text != text) _text.Text = text;
            if (AutomationProperties.GetName(_skip) != name) { AutomationProperties.SetName(_skip, name); _skip.ToolTip = name + " · S"; }
            var stay = counting ? Visibility.Visible : Visibility.Collapsed; if (_stay.Visibility != stay) _stay.Visibility = stay;
        }
        if (lift != _lift) { _lift = lift; Motion.Animate(_shift, TranslateTransform.YProperty, -lift, Shown ? 260 : 0, ease: Motion.EaseOut); }
        if (show == Shown) return;
        Shown = show;
        if (show) Motion.Reveal(_row, 220, 6); else _ = Motion.HideAsync(_row, 160);
    }
    /// <summary>Gone at once: another title.</summary>
    public void Clear() { Shown = false; _counted = false; _row.BeginAnimation(OpacityProperty, null); _row.Visibility = Visibility.Collapsed; }
}
