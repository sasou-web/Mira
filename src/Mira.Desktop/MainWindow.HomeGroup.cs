using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// The group open on Jellyfin, offered on Home while this PC is in none (« La pastille », 2026-12-21): the player's chip,
/// top right of the banner, with « Rejoindre » (<see cref="GroupChips.Home"/>). It takes no room: come or gone, the rows stay.
/// </summary>
public partial class MainWindow
{
    private string? _homeGroupKey;
    private bool _homeGroupShown, _homeGroupBusy;
    private readonly KeyHandover _homeGroupKeys = new();

    private void ShowHomeGroup()
    {
        var home = _catalog.IsHome(SearchBox.Text.Trim()) && !_demo && _client is not null && ReferenceEquals(_homeGroups.Client, _client);
        var me = _client?.Connection.UserName;
        var open = home ? Together.HomeGroup(_homeGroups.Groups, _group?.GroupId, me) : null;
        if (open is not null) FillHomeGroup(GroupChips.Home(open, me), open.GroupId);
        PlaceHomeGroup();
        var show = open is not null;
        if (show == _homeGroupShown) return;
        _homeGroupShown = show;
        // The chip goes with the keyboard on it (« Rejoindre », pressed): the banner's first button takes it, not the window.
        if (!show && home && HomeGroupJoin.IsFocused) { _homeGroupKeys.Begin(Environment.TickCount64); if (Hero.IsVisible) HeroPlay.Focus(); else HomeGroupJoin.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); }
        if (show) Motion.Reveal(HomeGroup, Motion.Normal, 6); else _ = Motion.HideAsync(HomeGroup, Motion.Quick);
    }
    private void FillHomeGroup(GroupChips.HomeChip chip, string id)
    {
        HomeGroupJoin.Tag = id;
        var key = string.Join("|", [.. chip.Faces, chip.Text, chip.Name]);
        if (key == _homeGroupKey) return;
        _homeGroupKey = key;
        HomeGroupFaces.Children.Clear();
        foreach (var letter in chip.Faces) HomeGroupFaces.Children.Add(Face(letter, HomeGroupFaces.Children.Count > 0));
        HomeGroupText.Text = chip.Text; HomeGroupJoin.Content = chip.Join; AutomationProperties.SetName(HomeGroupJoin, chip.Name);
    }
    /// <summary>On the banner; on an Accueil without one, a line of its own above the rows.</summary>
    private void PlaceHomeGroup()
    {
        var banner = Hero.Visibility == Visibility.Visible;
        if (ReferenceEquals(HomeGroup.Parent, Hero) == banner) return;
        ((Panel)HomeGroup.Parent).Children.Remove(HomeGroup);
        if (banner) Hero.Children.Add(HomeGroup); else LibraryRows.Children.Insert(0, HomeGroup);
        HomeGroup.HorizontalAlignment = banner ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        HomeGroup.Margin = banner ? new Thickness(0, 44, 46, 0) : new Thickness(0, 0, 0, 32);
    }
}
