using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// « Regarder ensemble »: which Mira each one of the group runs (<see cref="GroupVersions"/>, « Sur le prénom »). Asked
/// to Mira's extension as this PC enters the group and as someone comes or goes; beside the names in the player when
/// one is older (<see cref="UpdateGroupChips"/>), everyone's in the menu of the rail's group button, with « Update
/// Mira » there when the older one is here.
/// </summary>
public partial class MainWindow
{
    private List<GroupVersions.App> _groupApps = [];
    private int _groupAppsAsked;

    private List<GroupVersions.Line> GroupLines() => _group is { } group ? GroupVersions.Lines(group.Participants, _client?.Connection.UserName, JellyfinClient.AppVersion, _groupApps) : [];

    private async Task ReadGroupAppsAsync(JellyfinClient client)
    {
        if (_group is not { } group) return;
        var asked = ++_groupAppsAsked;
        try
        {
            var apps = await client.GroupAppsAsync(_connectionLifetime.Token);
            // Someone came or went meanwhile: the answer asked last is the one kept.
            if (asked == _groupAppsAsked && ReferenceEquals(client, _client) && _group is { } now && Together.SameGroup(now.GroupId, group.GroupId)) _groupApps = apps;
        }
        catch (Exception ex) when (IsExpected(ex)) { }
    }

    /// <summary>At the head of the group's menu: its name, a line per person, « Update Mira » when this one is the older.</summary>
    private void AddGroupPeople(ContextMenu menu, Together.Group group)
    {
        menu.MinWidth = 330;
        menu.Items.Add(MenuPlate(new TextBlock { Text = group.GroupName, FontSize = 14, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 10, 12, 6) }, group.GroupName));
        var lines = GroupLines();
        foreach (var line in lines) menu.Items.Add(MenuPlate(PersonLine(line), GroupVersions.Spoken(line)));
        if (!GroupVersions.Behind(lines)) return;
        var update = MenuAction(GroupVersions.Update, "download", () => { UpdateFromGroup(); return Task.CompletedTask; });
        update.Style = (Style)FindResource("MenuPrimary");
        menu.Items.Add(update);
    }

    private static DockPanel PersonLine(GroupVersions.Line line)
    {
        var row = new DockPanel { Height = 42, Margin = new Thickness(12, 0, 12, 0) };
        var face = Face(GroupChips.Initial(line.Name)); DockPanel.SetDock(face, Dock.Left); row.Children.Add(face);
        var says = new TextBlock { Text = line.Says ?? "", FontSize = 13, FontWeight = line.Older ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Palette.Get(line.Older ? "Warning" : "Muted"), Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(says, Dock.Right); row.Children.Add(says);
        var name = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(11, 0, 0, 0), MaxWidth = 200, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        name.Inlines.Add(new Run(line.Name));
        if (line.Me) name.Inlines.Add(new Run("  " + GroupVersions.You) { Foreground = Palette.Get("Muted"), FontWeight = FontWeights.Normal });
        row.Children.Add(name);
        return row;
    }

    /// <summary>Something a menu shows and does not do: neither pressed nor reached by the arrows, as <see cref="MenuHeading"/>.</summary>
    private static Separator MenuPlate(FrameworkElement content, string said)
    {
        var site = new FrameworkElementFactory(typeof(ContentPresenter));
        site.SetBinding(ContentPresenter.ContentProperty, new Binding(nameof(Tag)) { RelativeSource = RelativeSource.TemplatedParent });
        var plate = new Separator { Tag = content, Template = new ControlTemplate(typeof(Separator)) { VisualTree = site } };
        AutomationProperties.SetName(plate, said);
        return plate;
    }

    /// <summary>« Update Mira » in the group's menu: the version already there is put in at once, else Réglages → Général looks for it.</summary>
    private void UpdateFromGroup()
    {
        if (_updater?.State == UpdateState.Ready) { RestartForUpdate(); return; }
        OpenSettingsAt(SettingsList.First);
        if (CheckUpdatesButton.IsEnabled) _ = _updater?.CheckAsync();
    }
}
