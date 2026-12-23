using System.Windows;
using System.Windows.Controls;
using Mira.Core;

namespace Mira.Desktop.Views;

/// <summary>
/// The one line over a series' episodes (« Droit aux épisodes », chosen by ogsas on 2026-12-24): on the left the seasons,
/// or « Episodes · 12 » for a single one; on the right, against the tiles' edge, an anime's list, the season's counter and
/// its « ⋮ ». Too narrow, the seasons give way first (they scroll), then the list's words, never the counter: the shares
/// are <see cref="SeasonLine"/>'s, the Mac's too.
/// </summary>
public sealed class SeasonBar : Panel
{
    public enum Place { Seasons, List, Kept }
    public static readonly DependencyProperty PartProperty = DependencyProperty.RegisterAttached("Part", typeof(Place), typeof(SeasonBar), new FrameworkPropertyMetadata(Place.Seasons, FrameworkPropertyMetadataOptions.AffectsParentMeasure));
    public static Place GetPart(DependencyObject child) => (Place)child.GetValue(PartProperty);
    public static void SetPart(DependencyObject child, Place value) => child.SetValue(PartProperty, value);
    /// <summary>The least room a kept part takes, itself against its right: the counter's widest words, so that a click on it moves nothing.</summary>
    public static readonly DependencyProperty RoomProperty = DependencyProperty.RegisterAttached("Room", typeof(double), typeof(SeasonBar), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsParentMeasure));
    public static double GetRoom(DependencyObject child) => (double)child.GetValue(RoomProperty);
    public static void SetRoom(DependencyObject child, double value) => child.SetValue(RoomProperty, value);

    private double _seasons, _list;
    /// <summary>The list's words are cut short: its bubble says them whole.</summary>
    public bool ListCut { get; private set; }

    private IEnumerable<UIElement> Shown(Place part) => InternalChildren.Cast<UIElement>().Where(x => x.Visibility != Visibility.Collapsed && GetPart(x) == part);
    private static double Wide(UIElement kept) => Math.Max(kept.DesiredSize.Width, GetRoom(kept));

    protected override Size MeasureOverride(Size available)
    {
        var whole = new Size(double.PositiveInfinity, SeasonLine.Height);
        double seasons = 0, list = 0, kept = 0;
        foreach (UIElement child in InternalChildren)
        {
            // The seasons' own width without their scrolling line, which would forget where it stands.
            if (child is SeasonStrip { Visibility: not Visibility.Collapsed } strip) { seasons = Math.Max(seasons, strip.Whole); continue; }
            child.Measure(whole);
            if (child.Visibility == Visibility.Collapsed) continue;
            switch (GetPart(child))
            {
                case Place.Seasons: seasons = Math.Max(seasons, child.DesiredSize.Width); break;
                case Place.List: list = Math.Max(list, child.DesiredSize.Width); break;
                default: kept += (kept > 0 ? SeasonLine.Gap : 0) + Wide(child); break;
            }
        }
        if (double.IsInfinity(available.Width)) (_seasons, _list) = (seasons, list);
        else (_seasons, _list) = SeasonLine.Share(available.Width, seasons, list, kept);
        ListCut = _list < list - .5;
        foreach (var child in Shown(Place.Seasons)) child.Measure(new Size(_seasons, SeasonLine.Height));
        if (ListCut) foreach (var child in Shown(Place.List)) child.Measure(new Size(_list, SeasonLine.Height));
        return new Size(double.IsInfinity(available.Width) ? _seasons + _list + kept + 2 * SeasonLine.Gap : available.Width, SeasonLine.Height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        foreach (var child in Shown(Place.Seasons)) child.Arrange(new Rect(0, 0, _seasons, size.Height));
        var right = size.Width;
        foreach (var child in Shown(Place.Kept).Reverse())
        {
            child.Arrange(new Rect(right - child.DesiredSize.Width, 0, child.DesiredSize.Width, size.Height));
            right -= Wide(child) + SeasonLine.Gap;
        }
        foreach (var child in Shown(Place.List)) child.Arrange(new Rect(Math.Max(0, right - _list), 0, _list, size.Height));
        return size;
    }
}
