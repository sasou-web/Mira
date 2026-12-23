using Avalonia;
using Avalonia.Controls;
using Mira.Core;

namespace Mira.Mac.Views;

/// <summary>
/// The one line over a series' episodes, as on Windows (Views/SeasonBar.cs of Mira.Desktop, « Droit aux épisodes », chosen
/// by ogsas on 2026-12-24): on the left the seasons, or « Episodes · 12 » for a single one; on the right, against the
/// tiles' edge, an anime's list, the season's counter and its « ⋮ ». Too narrow, the seasons give way first (they scroll),
/// then the list's words, never the counter: the shares are <see cref="SeasonLine"/>'s.
/// </summary>
public sealed class SeasonBar : Panel
{
    public enum Place { Seasons, List, Kept }
    public static readonly AttachedProperty<Place> PartProperty = AvaloniaProperty.RegisterAttached<SeasonBar, Control, Place>("Part");
    public static Place GetPart(Control child) => child.GetValue(PartProperty);
    public static void SetPart(Control child, Place value) => child.SetValue(PartProperty, value);
    /// <summary>The least room a kept part takes, itself against its right: the counter's widest words, so that a click on it moves nothing.</summary>
    public static readonly AttachedProperty<double> RoomProperty = AvaloniaProperty.RegisterAttached<SeasonBar, Control, double>("Room");
    public static double GetRoom(Control child) => child.GetValue(RoomProperty);
    public static void SetRoom(Control child, double value) => child.SetValue(RoomProperty, value);
    /// <summary>The room a part keeps while it does not show: what it holds is not known yet, and the others must not move once it is (Windows' <c>Hidden</c>).</summary>
    public static readonly AttachedProperty<double> AwaitedProperty = AvaloniaProperty.RegisterAttached<SeasonBar, Control, double>("Awaited");
    public static double GetAwaited(Control child) => child.GetValue(AwaitedProperty);
    public static void SetAwaited(Control child, double value) => child.SetValue(AwaitedProperty, value);

    static SeasonBar() => AffectsParentMeasure<SeasonBar>(PartProperty, RoomProperty, AwaitedProperty);

    private double _seasons, _list;
    /// <summary>The list's words are cut short: its bubble says them whole.</summary>
    public bool ListCut { get; private set; }

    private static bool Takes(Control child) => child.IsVisible || GetAwaited(child) > 0;
    private static double Wide(Control child) => child.IsVisible ? Math.Max(child.DesiredSize.Width, GetRoom(child)) : GetAwaited(child);
    private IEnumerable<Control> Taking(Place part) => Children.Where(x => Takes(x) && GetPart(x) == part);

    protected override Size MeasureOverride(Size available)
    {
        var whole = new Size(double.PositiveInfinity, SeasonLine.Height);
        double seasons = 0, list = 0, kept = 0;
        foreach (var child in Children)
        {
            // The seasons' own width without their scrolling line, which would forget where it stands.
            if (child is SeasonStrip { IsVisible: true } strip) { seasons = Math.Max(seasons, strip.Whole); continue; }
            child.Measure(whole);
            if (!Takes(child)) continue;
            switch (GetPart(child))
            {
                case Place.Seasons: seasons = Math.Max(seasons, Wide(child)); break;
                case Place.List: list = Math.Max(list, Wide(child)); break;
                default: kept += (kept > 0 ? SeasonLine.Gap : 0) + Wide(child); break;
            }
        }
        if (double.IsInfinity(available.Width)) (_seasons, _list) = (seasons, list);
        else (_seasons, _list) = SeasonLine.Share(available.Width, seasons, list, kept);
        ListCut = _list < list - .5;
        foreach (var child in Taking(Place.Seasons)) child.Measure(new Size(_seasons, SeasonLine.Height));
        if (ListCut) foreach (var child in Taking(Place.List)) child.Measure(new Size(_list, SeasonLine.Height));
        return new Size(double.IsInfinity(available.Width) ? _seasons + _list + kept + 2 * SeasonLine.Gap : available.Width, SeasonLine.Height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        foreach (var child in Taking(Place.Seasons)) child.Arrange(new Rect(0, 0, _seasons, size.Height));
        var right = size.Width;
        foreach (var child in Taking(Place.Kept).Reverse())
        {
            var width = child.IsVisible ? child.DesiredSize.Width : 0;
            child.Arrange(new Rect(right - width, 0, width, size.Height));
            right -= Wide(child) + SeasonLine.Gap;
        }
        foreach (var child in Taking(Place.List)) child.Arrange(new Rect(Math.Max(0, right - _list), 0, _list, size.Height));
        return size;
    }
}
