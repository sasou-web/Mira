using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Mira.Desktop;

/// <summary>
/// The rail on a short window: its buttons closer together, the mark's room smaller, so that its pages and the group at
/// its foot never overlap. At the window's least height (600 units) « Downloads » went under « Getting started », only a
/// line of it left, still reached by Tab (recette W-j, the Dell, 2026-12-19).
/// </summary>
public partial class MainWindow
{
    private const double RailMarkRoom = 72, RailMarkRoomShort = 52, RailButtonGap = 4;

    private void NavigationRail_SizeChanged(object sender, SizeChangedEventArgs e) => FitRail();
    private void InitializeRail()
    {
        foreach (var button in RailPages.Children.OfType<Button>().Concat(RailFoot.Children.OfType<Button>())) button.IsVisibleChanged += (_, _) => FitRail();
    }

    /// <summary>Also when a page's button comes or goes (Discover, On this PC, the group).</summary>
    private void FitRail()
    {
        var buttons = RailPages.Children.OfType<Button>().Concat(RailFoot.Children.OfType<Button>()).Where(x => x.Visibility == Visibility.Visible).ToList();
        if (buttons.Count == 0 || NavigationRail.ActualHeight <= 0) return;
        var room = NavigationRail.ActualHeight - RailFoot.Margin.Bottom - (DemoBadge.Visibility == Visibility.Visible ? 28 : 0);
        var heights = buttons.Sum(x => double.IsNaN(x.Height) ? 46 : x.Height);
        var full = RailMarkRoom + heights + buttons.Count * 2 * RailButtonGap;
        var mark = full <= room ? RailMarkRoom : RailMarkRoomShort;
        var gap = full <= room ? RailButtonGap : Math.Clamp(Math.Floor((room - mark - heights) / (2 * buttons.Count)), 0, RailButtonGap);
        if (RailMarkBox.Height != mark) RailMarkBox.Height = mark;
        foreach (var button in buttons) if (button.Margin.Top != gap) button.Margin = new Thickness(0, gap, 0, gap);
        // The page's tile follows its button once laid out (it stayed at its old place, over « Downloads » at 600 units:
        // recette W-p, the Dell, 2026-12-19).
        _ = Dispatcher.BeginInvoke(() => MoveRailIndicator(_railActive), DispatcherPriority.Loaded);
    }
}
