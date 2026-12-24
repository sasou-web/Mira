using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// « Regarder ensemble » in the player, top right (<see cref="GroupChips"/>, « Les prénoms »): a chip per person of
/// the group with the controls, the group's wait in sight without them (the one it waits for ringed when Mira can
/// tell), this PC catching up, back with the group after a jump (3 s), the group gone (6 s), and who runs an older
/// Mira (<see cref="GroupVersions"/>). Never a message.
/// </summary>
public partial class MainWindow
{
    private DateTimeOffset _groupBackUntil, _groupEndedUntil;
    /// <summary>This PC is leaving the group itself: Jellyfin's GroupLeft that follows is not the group ending.</summary>
    private bool _groupLeaving;
    private string? _groupChipsKey;
    private bool _groupChipsShown;

    private void UpdateGroupChips()
    {
        var now = DateTimeOffset.UtcNow;
        var inPlayer = _playing && !_miniPlayer;
        var chips = !inPlayer ? [] : GroupChips.For(InGroup ? _group : null, _client?.Connection.UserName, !_loaded || _groupReadyPending || _groupStallSince is not null,
            _controlsVisible, catchingUp: _catchupSpeed != 1, back: now < _groupBackUntil, ended: !InGroup && now < _groupEndedUntil, versions: _controlsVisible && InGroup ? GroupLines() : null);
        var key = string.Join("|", chips);
        if (key != _groupChipsKey)
        {
            _groupChipsKey = key;
            GroupChipsPanel.Children.Clear();
            foreach (var chip in chips) GroupChipsPanel.Children.Add(ChipView(chip, GroupChipsPanel.Children.Count > 0));
        }
        var show = chips.Count > 0;
        if (show == _groupChipsShown) return;
        _groupChipsShown = show;
        if (show) Motion.Reveal(GroupChipsPanel, Motion.Normal, 6); else _ = Motion.HideAsync(GroupChipsPanel, Motion.Quick);
    }

    // Measured by WPF, then the pill placed, before anything is drawn.
    private void GroupRow_SizeChanged(object sender, SizeChangedEventArgs e) => PlaceGroupPill(ReferenceEquals(sender, PlayerSurface) && e.WidthChanged);

    /// <summary>
    /// The pill on the chips' row, or under it where they would touch (<see cref="GroupChips.PillBelow"/>). Once under, it
    /// stays there until it goes: the chips leave with the controls, and it would jump back up while it is read.
    /// </summary>
    private void PlaceGroupPill(bool resized = false)
    {
        var shown = GroupPill.Visibility == Visibility.Visible;
        var below = GroupChips.PillBelow(PlayerSurface.ActualWidth, shown ? GroupPill.ActualWidth : 0, GroupChipsPanel.Visibility == Visibility.Visible ? GroupChipsPanel.ActualWidth : 0);
        if (!below && !resized && shown && GroupPill.Margin.Top > GroupPillTop) return;
        GroupPill.Margin = new Thickness(120, GroupPillTop + (below ? GroupChips.PillDrop : 0), 120, 0);
    }
    private const double GroupPillTop = 44;

    private static FrameworkElement ChipView(GroupChips.Chip chip, bool after)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var pill = new Squircle
        {
            Height = 36, CornerRadius = new CornerRadius(18), Background = Palette.Get("Pill"), BorderBrush = Palette.Get("Hairline"), BorderThickness = new Thickness(1),
            Padding = chip.Kind == GroupChips.Kind.More ? new Thickness(12, 0, 12, 0) : new Thickness(4, 0, 16, 0), Margin = new Thickness(after ? 8 : 0, 0, 0, 0), Child = row,
        };
        if (chip.Kind == GroupChips.Kind.More)
        {
            row.Children.Add(new TextBlock { Text = chip.Text, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("TextBody"), VerticalAlignment = VerticalAlignment.Center });
            pill.ToolTip = chip.Names; NameChip(pill, chip.Names ?? chip.Text);
            return pill;
        }
        var avatar = chip.Kind == GroupChips.Kind.Person ? Face(chip.Letter, dim: chip.Ring) : new Grid { Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center };
        if (chip.Kind == GroupChips.Kind.Loading) avatar.Children.Add(Spinner(16, 2));
        else if (chip.Kind != GroupChips.Kind.Person) avatar.Children.Add(new Icon { Kind = chip.Kind switch { GroupChips.Kind.Ended => "user", GroupChips.Kind.Behind => "download", _ => "fast" }, Width = 16, Height = 16, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        // The ring is wider than the 28 initial: inside its slot WPF would clip it flat on every side, so it gets a 34
        // slot of its own that still takes 28 in the row (margins of -3).
        row.Children.Add(chip.Kind == GroupChips.Kind.Person && chip.Ring
            ? new Grid { Width = 34, Height = 34, Margin = new Thickness(-3), VerticalAlignment = VerticalAlignment.Center, Children = { avatar, Spinner(34, 2) } }
            : avatar);
        row.Children.Add(new TextBlock { Text = chip.Text, MaxWidth = GroupChips.WidestText(chip), TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        if (chip.Note is { } note) row.Children.Add(new TextBlock { Text = note, FontSize = 13, Foreground = Palette.Get(chip.Older ? "Warning" : "Muted"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        NameChip(pill, chip.Note is null ? chip.Text : $"{chip.Text}, {chip.Note}");
        return pill;
    }

    /// <summary>A person's initial on its disc; <paramref name="over"/>: laid over the one before, a dark edge between them (Home's chip).</summary>
    private static Grid Face(string? letter, bool over = false, bool dim = false)
    {
        var face = new Grid { Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(over ? -4 : 0, 0, 0, 0) };
        if (over) face.Children.Add(new Ellipse { Width = 32, Height = 32, Margin = new Thickness(-2), Fill = Palette.Get("Surface") });
        face.Children.Add(new Ellipse { Fill = Palette.Get(dim ? "Raised2" : "TrackPill") });
        face.Children.Add(new TextBlock { Text = letter, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Palette.Get(dim ? "Muted" : "Text"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        return face;
    }

    private static void NameChip(FrameworkElement element, string name) => System.Windows.Automation.AutomationProperties.SetName(element, name);

    /// <summary>A turning arc on a faint circle, as the player's loading sign; still when motion is reduced.</summary>
    private static FrameworkElement Spinner(double size, double thickness)
    {
        var radius = (size - thickness) / 2; var middle = size / 2;
        var grid = new Grid { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        grid.Children.Add(new Ellipse { Stroke = Brushes.White, StrokeThickness = thickness, Opacity = .28 });
        var spin = new RotateTransform();
        grid.Children.Add(new Path
        {
            Stroke = Brushes.White, StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, RenderTransformOrigin = new Point(.5, .5), RenderTransform = spin,
            Data = Geometry.Parse(FormattableString.Invariant($"M {middle},{middle - radius} A {radius},{radius} 0 0 1 {middle + radius},{middle}")),
        });
        if (!Motion.Reduced) spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900)) { RepeatBehavior = RepeatBehavior.Forever });
        return grid;
    }
}
