using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Mac.Services;
using Path = Avalonia.Controls.Shapes.Path;

namespace Mira.Mac.Views;

/// <summary>
/// « Regarder ensemble » in the player, top right (<see cref="GroupChips"/>, « Les prénoms »), as on Windows: a chip per
/// person of the group with the controls, the group's wait in sight without them, this Mac catching up, back with the
/// group after a jump (3 s), the group gone (6 s), and who runs an older Mira (<see cref="GroupVersions"/>). Never a message.
/// </summary>
public sealed partial class PlayerPage
{
    private StackPanel? _groupChips;
    private string? _groupChipsKey;
    private DateTimeOffset _groupBackUntil;
    /// <summary>Set by the group when it let this Mac go without its leaving.</summary>
    public DateTimeOffset GroupEndedUntil { get; set; }

    private void ShowGroupChips()
    {
        if (_groupChips is null)
        {
            _groupChips = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 20 + _shell.TitleBarInset, 24, 0), Opacity = 0, IsVisible = false,
                Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(200) }],
            };
            _root.Children.Add(_groupChips);
            // Measured by Avalonia, then the pill placed, before anything is drawn.
            foreach (var part in new Control[] { _groupChips, _groupPill, _root }) part.SizeChanged += (_, e) => PlaceGroupPill(ReferenceEquals(part, _root) && e.WidthChanged);
        }
        var now = DateTimeOffset.UtcNow;
        var chips = _mini || FailureShown || _shell.Session is not { } session ? [] : GroupChips.For(Group.Active ? Group.Group : null, session.Connection.UserName,
            !_loaded || _groupReadyPending || _groupStallSince is not null, _controlsShown, catchingUp: _catchupSpeed != 1, back: now < _groupBackUntil, ended: !Group.Active && now < GroupEndedUntil, versions: _controlsShown && Group.Active ? Group.Lines : null);
        var key = string.Join("|", chips);
        if (key != _groupChipsKey)
        {
            _groupChipsKey = key;
            _groupChips.Children.Clear();
            foreach (var chip in chips) _groupChips.Children.Add(ChipView(chip));
        }
        if (chips.Count > 0) _groupChips.IsVisible = true;
        _groupChips.Opacity = chips.Count > 0 ? 1 : 0;
    }

    /// <summary>
    /// The pill on the chips' row, or under it where they would touch (<see cref="GroupChips.PillBelow"/>). Once under, it
    /// stays there until it goes: the chips leave with the controls, and it would jump back up while it is read.
    /// </summary>
    private void PlaceGroupPill(bool resized = false)
    {
        var shown = _groupPill is { IsVisible: true, Opacity: > 0 };
        var below = GroupChips.PillBelow(_root.Bounds.Width, shown ? _groupPill.Bounds.Width : 0, _groupChips is { IsVisible: true, Opacity: > 0 } chips ? chips.Bounds.Width : 0);
        var row = 20 + _shell.TitleBarInset;
        if (!below && !resized && shown && _groupPill.Margin.Top > row) return;
        _groupPill.Margin = new Thickness(120, row + (below ? GroupChips.PillDrop : 0), 120, 0);
    }

    /// <summary>Where the pill, the chips and the player are, for the self-check.</summary>
    internal (Rect Pill, Rect Chips, Rect Room) GroupRowForCheck => (_groupPill is { IsVisible: true, Opacity: > 0 } ? _groupPill.Bounds : default, _groupChips is { IsVisible: true, Opacity: > 0 } chips ? chips.Bounds : default, _root.Bounds);

    internal static Control ChipView(GroupChips.Chip chip)
    {
        var pill = new Squircle
        {
            Height = 36, CornerRadius = new CornerRadius(18), Background = Ui.Brush("#E0161616"), BorderBrush = Ui.Brush("#30FFFFFF"), BorderThickness = new Thickness(1),
            Padding = chip.Kind == GroupChips.Kind.More ? new Thickness(12, 0) : new Thickness(4, 0, 16, 0),
        };
        if (chip.Kind == GroupChips.Kind.More)
        {
            pill.Child = new TextBlock { Text = chip.Text, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextTertiary, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(pill, chip.Names); AutomationProperties.SetName(pill, chip.Names ?? chip.Text);
            return pill;
        }
        var avatar = chip.Kind == GroupChips.Kind.Person ? Face(chip.Letter, dim: chip.Ring) : new Grid { Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center };
        if (chip.Kind == GroupChips.Kind.Loading) avatar.Children.Add(Spinner(16, 2));
        else if (chip.Kind != GroupChips.Kind.Person) avatar.Children.Add(new Icon(chip.Kind switch { GroupChips.Kind.Ended => "user", GroupChips.Kind.Behind => "download", _ => "fast" }, 16) { Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        // The ring is wider than the 28 initial: a 34 slot of its own that still takes 28 in the row, as on Windows.
        Control face = chip.Kind == GroupChips.Kind.Person && chip.Ring
            ? new Grid { Width = 34, Height = 34, Margin = new Thickness(-3), VerticalAlignment = VerticalAlignment.Center, Children = { avatar, Spinner(34, 2) } }
            : avatar;
        var row = Ui.Row(0, face, new TextBlock { Text = chip.Text, MaxWidth = GroupChips.WidestText(chip), TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        if (chip.Note is { } note) row.Children.Add(new TextBlock { Text = note, FontSize = 13, Foreground = chip.Older ? Ui.Warning : Ui.Muted, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        row.VerticalAlignment = VerticalAlignment.Center;
        pill.Child = row;
        AutomationProperties.SetName(pill, chip.Note is null ? chip.Text : $"{chip.Text}, {chip.Note}");
        return pill;
    }

    /// <summary>A person's initial on its disc; <paramref name="over"/>: laid over the one before, a dark edge between them (Home's chip).</summary>
    internal static Grid Face(string? letter, bool over = false, bool dim = false)
    {
        var face = new Grid { Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(over ? -4 : 0, 0, 0, 0) };
        if (over) face.Children.Add(new Ellipse { Width = 32, Height = 32, Margin = new Thickness(-2), Fill = Ui.Surface });
        face.Children.Add(new Ellipse { Fill = dim ? Ui.Raised2 : Ui.TrackPill });
        face.Children.Add(new TextBlock { Text = letter, FontSize = 12, FontWeight = FontWeight.Bold, Foreground = dim ? Ui.Muted : Ui.Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        return face;
    }

    /// <summary>A turning arc on a faint circle; still when motion is reduced.</summary>
    internal static Control Spinner(double size, double thickness)
    {
        var radius = (size - thickness) / 2; var middle = size / 2;
        var arc = new Path
        {
            Stroke = Brushes.White, StrokeThickness = thickness, StrokeLineCap = PenLineCap.Round, RenderTransform = new RotateTransform(), RenderTransformOrigin = RelativePoint.Center,
            Data = Geometry.Parse(FormattableString.Invariant($"M {middle},{middle - radius} A {radius},{radius} 0 0 1 {middle + radius},{middle}")),
        };
        var grid = new Grid { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        grid.Children.Add(new Ellipse { Stroke = Brushes.White, StrokeThickness = thickness, Opacity = .28 });
        grid.Children.Add(arc);
        if (MacMotion.Reduced) return grid;
        CancellationTokenSource? turning = null;
        arc.AttachedToVisualTree += (_, _) =>
        {
            turning = new();
            Ui.Loop(new Animation
            {
                Duration = TimeSpan.FromMilliseconds(900), IterationCount = IterationCount.Infinite,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Avalonia.Styling.Setter(RotateTransform.AngleProperty, 0d) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Avalonia.Styling.Setter(RotateTransform.AngleProperty, 360d) } },
                }
            }, arc, turning.Token);
        };
        arc.DetachedFromVisualTree += (_, _) => { turning?.Cancel(); turning = null; };
        return grid;
    }
}
