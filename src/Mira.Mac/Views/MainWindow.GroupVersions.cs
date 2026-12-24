using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

/// <summary>
/// « Regarder ensemble »: which Mira each one of the group runs (<see cref="GroupVersions"/>, « Sur le prénom »), at the
/// head of the menu of the rail's group button, as on Windows (MainWindow.GroupVersions.cs): a line per person, « Update
/// Mira » when the older one is here.
/// </summary>
public sealed partial class MainWindow
{
    private void AddGroupPeople(ContextMenu menu, Together.Group group)
    {
        menu.MinWidth = 330;
        menu.Items.Add(Ui.MenuPlate(() => new TextBlock { Text = group.GroupName, FontSize = 14, FontWeight = FontWeight.Bold, Foreground = Ui.Ink, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 10, 12, 6) }, group.GroupName));
        var lines = Group.Lines;
        foreach (var line in lines) menu.Items.Add(Ui.MenuPlate(() => PersonLine(line), GroupVersions.Spoken(line)));
        if (!GroupVersions.Behind(lines)) return;
        var update = Ui.Entry(GroupVersions.Update, null, UpdateFromGroup);
        update.Classes.Add("primary");
        menu.Items.Add(update);
    }

    private static DockPanel PersonLine(GroupVersions.Line line)
    {
        var row = new DockPanel { Height = 42, Margin = new Thickness(12, 0) };
        var face = PlayerPage.Face(GroupChips.Initial(line.Name)); DockPanel.SetDock(face, Dock.Left); row.Children.Add(face);
        var says = new TextBlock { Text = line.Says ?? "", FontSize = 13, FontWeight = line.Older ? FontWeight.SemiBold : FontWeight.Normal, Foreground = line.Older ? Ui.Warning : Ui.Muted, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(says, Dock.Right); row.Children.Add(says);
        var name = new TextBlock { FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink, Margin = new Thickness(11, 0, 0, 0), MaxWidth = 200, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        name.Inlines!.Add(new Run(line.Name));
        if (line.Me) name.Inlines.Add(new Run("  " + GroupVersions.You) { Foreground = Ui.Muted, FontWeight = FontWeight.Normal });
        row.Children.Add(name);
        return row;
    }

    /// <summary>« Update Mira » in the group's menu: the version already there is put in at once, else Réglages → Général looks for it.</summary>
    private void UpdateFromGroup()
    {
        if (Updates.ReadyVersion is not null) { Updates.Restart(this); return; }
        OpenSettingsAt("general"); _ = Updates.CheckAsync(this, asked: true);
    }
}
