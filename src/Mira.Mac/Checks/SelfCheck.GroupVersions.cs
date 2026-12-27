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
        // Made by a Mira in the other language: named in this one's.
        var (made, shown) = (Lang.L("Alex's group", "Groupe de Alex"), Lang.L("Groupe d’Alex", "Alex’s group"));
        foreach (var (sams, name, said) in new[] { ("0.0.1", "26-group-menu", $"{shown} / {mine}, {GroupVersions.You}, Mira {my} / Sam, Mira 0.0.1, {olderWord} / Léa, Jellyfin Web"),
            ("99.0.0", "26-group-menu-older", $"{shown} / {mine}, {GroupVersions.You}, Mira {my}, {olderWord} / Sam, Mira 99.0.0 / Léa, Jellyfin Web") })
        {
            mock.GroupApps = [new(mine, "Mira", my), new("Sam", "Mira", sams), new("Léa", "Jellyfin Web", "10.11.0")];
            Group(JsonSerializer.Serialize(new { Type = "GroupJoined", Data = new { GroupId = "versions-group", GroupName = made, Participants = new[] { "Sam", mine, "Léa" }, State = "Idle" } }));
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

    /// <summary>
    /// « Sam joined the group », top center of the player, with chips as wide as they get, top right (« Your Mira is older »,
    /// three long names): one never over the other in the smallest window (Dell, 2026-12-24), on one row in a wide one.
    /// </summary>
    private static async Task GroupPillAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check)
    {
        var (width, height) = (window.Width, window.Height); var mine = window.Session!.Connection.UserName;
        window.Go("Movie");
        if (!await Until(() => window.Current is BrowsePage { IsShowing: true, Items.Count: > 2 }, 15) || window.Current is not BrowsePage films) { check(false, "lecteur, à plusieurs : des films", ""); return; }
        await window.PlayAsync(films.Items.First(x => x.Id == "movie-1"), fromStart: true); var player = window.Player!;
        await Until(() => player is { IsFileLoaded: true, LightsShown: null, RisesFromBlack: false }, 20);
        void Group(object message) { using var told = JsonDocument.Parse(JsonSerializer.Serialize(message)); window.Group.Message(window.Session!, "SyncPlayGroupUpdate", told.RootElement.Clone()); }
        string[] people = [mine, "Sam", "Maximilienne-Alexandrine", "Bartholomew Featherstonehaugh", "Léa", "Noa"];
        mock.GroupApps = [new(mine, "Mira", JellyfinClient.AppVersion), new("Sam", "Mira", "99.0.0")];
        Group(new { Type = "GroupJoined", Data = new { GroupId = "pill-group", GroupName = "Alex's group", Participants = people, State = "Playing" } });
        await Until(() => window.Group.AppsKnown, 5);
        foreach (var (wide, high, below) in new[] { (960d, 600d, true), (1900d, 1000d, false) })
        {
            window.Width = wide; window.Height = high; await Task.Delay(700);
            window.Remote(window.Session!, new RemoteCommand(RemoteAction.Message) { Text = "Sam a rejoint le groupe" }); player.ShowControlsForCheck(); await Task.Delay(500);
            var (pill, chips, room) = player.GroupRowForCheck;
            check(pill.Width > 100 && chips.Width > 300 && !pill.Intersects(chips) && chips.X >= 0 && (pill.Y > chips.Bottom) == below, $"lecteur, à plusieurs : « Sam a rejoint le groupe » à côté des prénoms ou dessous, jamais caché ({wide:0} de large)", $"message {pill}, prénoms {chips}, lecteur {room}");
            CaptureVisual(window, output, $"26-group-row-{wide:0}");
        }
        // The « ⋯ » menu: the group's name and how many are in it, each whole beside « Copy link » and « Leave ».
        var menu = (Flyout)player.MoreButton.Flyout!; menu.ShowAt(player.MoreButton); await Until(() => menu.IsOpen, 3); await Task.Delay(500);
        var said = ((Control)menu.Content!).GetVisualDescendants().OfType<TextBlock>().Where(x => x.IsEffectivelyVisible && x.Text is { Length: > 0 }).ToList();
        var name = said.FirstOrDefault(x => x.Text!.Contains("Alex", StringComparison.Ordinal)); var count = said.FirstOrDefault(x => x.Text!.Contains(Together.People(people.Length), StringComparison.Ordinal));
        check(name is not null && count is not null && !new[] { name, count }.Any(x => x.TextLayout.TextLines.Any(line => line.HasCollapsed)), "menu du lecteur : le nom du groupe et combien vous y êtes, en entier", $"« {name?.Text} », « {count?.Text} », {name?.Bounds.Width:0} px");
        if (menu.Content is Control open) CaptureVisual(open, output, "26-group-more-menu");
        menu.Hide(); await Task.Delay(200);
        Group(new { Type = "GroupLeft", Data = "pill-group" }); mock.GroupApps = [];
        await window.StopPlaybackAsync(); window.Width = width; window.Height = height; await Task.Delay(500);
    }
}
