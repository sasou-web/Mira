using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    private const string RoomCheck = "menus dans la fenêtre : ";

    /// <summary>
    /// What opens over Mira stays inside its window (WindowRoom), as Windows' check: the smallest window in the corner of a
    /// larger screen, right clicks on the cards at the bottom of Home, a button's menu, a menu longer than the window, the
    /// account's, a tooltip, the lists of Settings. A menu that fits stays where it always was.
    /// </summary>
    private static async Task MenusInWindowAsync(MainWindow window, HomePage home, string output, Action<bool, string, string> check)
    {
        var (width, height, place) = (window.Width, window.Height, window.Position);
        window.Position = new PixelPoint(40, 40); window.Width = 960; window.Height = 600;
        home.ScrollToEnd(); await Task.Delay(1200);
        try
        {
            var screen = window.Screens.ScreenFromWindow(window)?.WorkingArea;
            // On a small screen (GitHub's Macs: 1024 × 768) the system holds some of the menus by itself: said, the rest still holds.
            Console.WriteLine($"INFO  {RoomCheck}{(screen is { } area && area.Bottom - Frame(window).Bottom > 150 ? "de la place sous la fenêtre, comme sur la capture" : "peu de place sous la fenêtre")} (fenêtre {Frame(window)}, écran {screen})");

            // The points of the page with a card's right-click menu under them, read before each click: a row that comes or
            // goes moves the cards.
            List<Point> Spots()
            {
                var spots = new List<Point>();
                for (var y = 40.0; y < window.ClientSize.Height - 2; y += 6)
                    for (var x = 200.0; x < window.ClientSize.Width - 2; x += 40)
                        if (MenuAt(window, new Point(x, y)) is not null) spots.Add(new Point(x, y));
                return spots;
            }
            Point? Low() => Spots().OrderByDescending(p => p.Y).ThenByDescending(p => p.X).Cast<Point?>().FirstOrDefault();
            for (var turn = 1; turn <= 2; turn++)
            {
                home.ScrollToEnd(); await Task.Delay(300);
                if (Low() is not { } low || low.Y < window.ClientSize.Height - 150) { check(false, RoomCheck + $"une affiche en bas de l’Accueil ({turn})", $"la plus basse : {Low()}"); continue; }
                var box = await MenuFromAsync(window, low);
                if (turn == 1) ScreenColour(Path.Combine(output, "02b2-menu-in-window.png"));
                check(box is { } menu && Fits(window, menu) && menu.Height > 60 && Math.Abs(menu.Bottom - Math.Min(low.Y, window.ClientSize.Height - MenuFit.Margin)) <= 2,
                    RoomCheck + $"clic droit en bas de l’Accueil, le menu monte ({turn})", $"clic {low}, menu {box}, fenêtre {window.ClientSize}");
                await CloseMenusAsync();
            }
            if (Spots().Where(p => p.Y < 260 && p.X < 600).OrderBy(p => p.Y).Cast<Point?>().FirstOrDefault() is { } high)
            {
                var box = await MenuFromAsync(window, high);
                check(box is { } menu && Fits(window, menu) && Math.Abs(menu.X - high.X) <= 2 && Math.Abs(menu.Y - high.Y) <= 2,
                    RoomCheck + "clic droit avec de la place, le menu reste sous le pointeur", $"clic {high}, menu {box}");
                await CloseMenusAsync();
            }
            else check(false, RoomCheck + "une affiche en haut de l’Accueil", "aucune");

            // A tooltip where the lowest card is.
            if (Low() is { } spot && window.InputHitTest(spot) is Control under)
            {
                ToolTip.SetTip(under, "Fin à 23 h 41, et une phrase assez longue pour passer le bord de la fenêtre");
                // The pointer brought there in the same breath: this machine's own may lie over the window.
                under.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, under, new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true), window, spot, (ulong)Environment.TickCount64, new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other), KeyModifiers.None));
                ToolTip.SetIsOpen(under, true); await Task.Delay(300);
                var tip = Opened(window);
                check(tip is { } shown && Fits(window, shown) && shown.Height > 20 && shown.Bottom <= spot.Y, RoomCheck + "une infobulle en bas passe au-dessus du pointeur", $"pointeur {spot}, infobulle {tip}");
                var said = (OpenPopups.Shown.LastOrDefault()?.Host as Visual)?.GetVisualDescendants().OfType<ToolTip>().FirstOrDefault()?.FontFamily.Name;
                check(said == window.FontFamily.Name, RoomCheck + "une infobulle dans la police de Mira, comme la fenêtre", $"{said}, la fenêtre {window.FontFamily.Name}");
                ToolTip.SetIsOpen(under, false); ToolTip.SetTip(under, null); await CloseMenusAsync();
            }

            // A button at the bottom of the window: its own menu over it, then one longer than the window, which scrolls.
            var button = new Button { Content = "…", Width = 60, Height = 36, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 20, 20) };
            var root = (Grid)window.Content!; Grid.SetColumnSpan(button, 9); Grid.SetRowSpan(button, 9);
            root.Children.Add(button); await Task.Delay(150);
            try
            {
                foreach (var lines in new[] { 5, 30 })
                {
                    var menu = new ContextMenu();
                    for (var i = 1; i <= lines; i++) menu.Items.Add(Ui.Entry("Ligne " + i, "check", () => { }));
                    Ui.OpenUnder(menu, button, fromEnd: true); await Task.Delay(400);
                    var box = Opened(window); var top = button.TranslatePoint(default, window)!.Value;
                    if (lines == 5) check(box is { } above && Fits(window, above) && Math.Abs(above.Bottom - (top.Y - 6)) <= 2 && Math.Abs(above.Right - (top.X + button.Bounds.Width)) <= 2,
                        RoomCheck + "le menu d’un bouton du bas s’ouvre au-dessus de lui", $"bouton {top}, menu {box}");
                    else
                    {
                        var scroll = menu.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
                        check(box is { } tall && Fits(window, tall) && scroll is not null && scroll.Extent.Height > scroll.Viewport.Height + 1, RoomCheck + "un menu plus long que la fenêtre défile", $"menu {box}, contenu {scroll?.Extent.Height:0} dans {scroll?.Viewport.Height:0}");
                    }
                    await CloseMenusAsync();
                }
                // In the middle of the window, too long for either side of its button: beside it, not on it.
                button.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center; button.Margin = new Thickness(0, 0, 420, 0); await Task.Delay(150);
                var half = new ContextMenu { Height = 380 };
                for (var i = 1; i <= 6; i++) half.Items.Add(Ui.Entry("Ligne " + i, "check", () => { }));
                Ui.OpenUnder(half, button, fromEnd: true); await Task.Delay(400);
                var beside = Opened(window); var on = new Rect(button.TranslatePoint(default, window)!.Value, button.Bounds.Size);
                check(beside is { } aside && Fits(window, aside) && aside.Height > 300 && !aside.Deflate(2).Intersects(on), RoomCheck + "un menu trop long pour le dessus et le dessous de son bouton se met à côté", $"bouton {on}, menu {beside}");
                await CloseMenusAsync();
            }
            finally { root.Children.Remove(button); }

            // Every list of Settings, wherever its field is when it is reached.
            window.Go("settings"); await Until(() => window.Current is SettingsPage, 5); await Task.Delay(500);
            if (window.Current is SettingsPage settings)
            {
                var lists = 0; var out_ = new List<string>();
                foreach (var tab in new[] { "general", "playback" })
                {
                    settings.Show(tab); await Task.Delay(300);
                    foreach (var list in settings.PageScroll.GetVisualDescendants().OfType<ComboBox>().Where(x => x.IsEffectivelyVisible && x.IsEffectivelyEnabled && x.ItemCount > 1).ToList())
                    {
                        list.BringIntoView(); await Task.Delay(60);
                        list.IsDropDownOpen = true; await Task.Delay(200);
                        var field = new Rect(list.TranslatePoint(default, window) ?? default, list.Bounds.Size); lists++;
                        if (Opened(window) is not { } box || !Fits(window, box) || box.Intersects(field.Deflate(2))) out_.Add($"{AutomationProperties.GetName(list)} {field} → {Opened(window)}");
                        list.IsDropDownOpen = false; await Task.Delay(60);
                    }
                }
                check(lists > 0 && out_.Count == 0, RoomCheck + "les listes des Réglages, sans couvrir leur champ", $"{lists} listes ; dehors : {string.Join(" · ", out_)}");
            }
            else check(false, RoomCheck + "les listes des Réglages, sans couvrir leur champ", window.Current?.GetType().Name ?? "rien");
        }
        finally
        {
            await CloseMenusAsync();
            window.Go("home"); window.Width = width; window.Height = height; window.Position = place;
            home.ScrollToHome(); await Task.Delay(600);
        }
    }

    /// <summary>The menus of the player's bar in the smallest window.</summary>
    private static async Task PlayerMenusInWindowAsync(MainWindow window, PlayerPage player, Action<bool, string, string> check)
    {
        var (width, height) = (window.Width, window.Height);
        window.Width = 960; window.Height = 600; await Task.Delay(500);
        foreach (var button in new[] { player.TracksButton, player.MoreButton })
        {
            button.Flyout!.ShowAt(button); await Task.Delay(500);
            var box = Opened(window); var top = button.TranslatePoint(default, window)?.Y;
            check(box is { } menu && Fits(window, menu) && menu.Bottom <= top, RoomCheck + $"le lecteur à 960 × 600, « {AutomationProperties.GetName(button)} »", $"bouton à {top:0}, menu {box}");
            button.Flyout.Hide(); await Task.Delay(200);
        }
        window.Width = width; window.Height = height; await Task.Delay(500);
    }

    /// <summary>A right click there, and where its menu is once it no longer moves.</summary>
    private static async Task<Rect?> MenuFromAsync(MainWindow window, Point at)
    {
        Click(window, at, right: true);
        await Until(() => OpenPopups.Count > 0, 3); await Task.Delay(300);
        return Opened(window);
    }
    private static async Task CloseMenusAsync() { OpenPopups.CloseAll(); await Task.Delay(150); }
    private static PixelRect Frame(Window window) => new(window.PointToScreen(default), window.PointToScreen(new Point(window.ClientSize.Width, window.ClientSize.Height)));
    private static bool Fits(Window window, Rect box) => new Rect(window.ClientSize).Deflate(MenuFit.Margin - 1.5).Contains(box);
    /// <summary>The last popup opened, in the window's coordinates, read from where it is on the screen.</summary>
    private static Rect? Opened(Window window) => OpenPopups.Shown.LastOrDefault()?.Host is Visual host
        ? new Rect(window.PointToClient(host.PointToScreen(default)), window.PointToClient(host.PointToScreen(new Point(host.Bounds.Width, host.Bounds.Height)))) : null;
    private static ContextMenu? MenuAt(Window window, Point at)
    {
        for (var visual = window.InputHitTest(at) as Visual; visual is not null; visual = visual.GetVisualParent())
            if (visual is Control { ContextMenu: { } menu }) return menu;
        return null;
    }
}
