using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>« Regarder ensemble »: each one's Mira (<see cref="GroupVersions"/>), in the menu of the rail's group button and on the names in the player, as Windows' checks (MainWindow.PlacesCheck.cs, MainWindow.PlayerCheckV044.cs there).</summary>
    private static async Task GroupVersionsAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check)
    {
        // —— The menu of the rail's group: who runs which Mira first (GroupVersions), lines to read, the arrows going straight to what presses ——
        void Group(string text) { using var told = JsonDocument.Parse(text); window.Group.Message(window.Session!, "SyncPlayGroupUpdate", told.RootElement.Clone()); }
        var (mine, my) = (window.Session!.Connection.UserName, JellyfinClient.AppVersion); var olderWord = Lang.L("plus ancienne", "older");
        foreach (var (sams, name, said) in new[] { ("0.0.1", "26-group-menu", $"Alex's group / {mine}, {GroupVersions.You}, Mira {my} / Sam, Mira 0.0.1, {olderWord} / Léa, Jellyfin Web"),
            ("99.0.0", "26-group-menu-older", $"Alex's group / {mine}, {GroupVersions.You}, Mira {my}, {olderWord} / Sam, Mira 99.0.0 / Léa, Jellyfin Web") })
        {
            mock.GroupApps = [new(mine, "Mira", my), new("Sam", "Mira", sams), new("Léa", "Jellyfin Web", "10.11.0")];
            Group(JsonSerializer.Serialize(new { Type = "GroupJoined", Data = new { GroupId = "versions-group", GroupName = "Alex's group", Participants = new[] { "Sam", mine, "Léa" }, State = "Idle" } }));
            await Until(() => window.Group.AppsKnown && window.GroupRail.IsEffectivelyVisible, 5);
            var people = window.GroupMenu(window.Session!, window.Group.Group!, null); people.Open(window.GroupRail); await Until(() => people.IsOpen, 3); await Task.Delay(250);
            var lines = string.Join(" / ", people.Items.OfType<Separator>().Select(x => Avalonia.Automation.AutomationProperties.GetName(x)).Where(x => x is { Length: > 0 }));
            var update = people.Items.OfType<MenuItem>().FirstOrDefault(x => x.Header as string == GroupVersions.Update);
            check(lines == said && update is null == (sams == "0.0.1"), "menu du groupe : chacun avec son Mira, « Update Mira » quand c’est le sien le plus ancien", $"« {lines} », mise à jour {update is not null}");
            check(people.FontFamily.Name == window.FontFamily.Name, "menus : dans la police de Mira, comme la fenêtre", $"{people.FontFamily.Name}, la fenêtre {window.FontFamily.Name}");
            CaptureVisual(people, output, name);
            people.Focus(); Press(window, Avalonia.Input.Key.Down); await Task.Delay(100);
            var first = people.Items.OfType<MenuItem>().First(x => x.IsEnabled);
            check(first.IsSelected && ReferenceEquals(first, update) == (update is not null), "menu du groupe : la première flèche va à ce qui se choisit", $"« {people.Items.OfType<MenuItem>().FirstOrDefault(x => x.IsSelected)?.Header} »");
            people.Close(); Group("""{"Type":"GroupLeft","Data":"versions-group"}"""); await Until(() => !window.GroupRail.IsVisible, 3);
        }
        mock.GroupApps = [];
        // In the player, the same: an older Mira in amber beside the name, « Your Mira is older » first.
        var chips = GroupChips.For(new("g", "Alex's group", [mine, "Sam"], "Playing"), mine, false, controls: true, versions: GroupVersions.Lines([mine, "Sam"], mine, "0.9.33", [new("Sam", "Mira", "0.9.30")]))
            .Concat(GroupChips.For(new("g", "Alex's group", [mine, "Sam"], "Playing"), mine, false, controls: true, versions: GroupVersions.Lines([mine, "Sam"], mine, "0.9.30", [new("Sam", "Mira", "0.9.33")]))).ToList();
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, Margin = new Thickness(12), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        foreach (var chip in chips) row.Children.Add(PlayerPage.ChipView(chip));
        row.Measure(Size.Infinity); row.Arrange(new Rect(row.DesiredSize));
        var note = row.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(x => x.Text == "Mira 0.9.30"); var icons = row.GetVisualDescendants().OfType<Icon>().Select(x => x.Kind).ToList();
        check(note?.Foreground == Ui.Warning && icons is ["download"], "lecteur, à plusieurs : un Mira plus ancien est dit sur le prénom", $"{note?.Text ?? "aucune"}, icônes {string.Join(" ", icons)}");
        CaptureVisual(row, output, "26-group-chips");
    }
}
