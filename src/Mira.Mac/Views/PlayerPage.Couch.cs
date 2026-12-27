using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using static Mira.Core.Lang;
using CoreGrid = Mira.Core.CardGrid;

namespace Mira.Mac.Views;

// The player's menus from the keys, as on Windows: one open has them to itself, the arrows going from choice to choice (they
// did nothing), and a game controller opens them (☰, LB and RB: MainWindow.Couch.cs).
public sealed partial class PlayerPage
{
    /// <summary>The bar's menu open now, by its button; the chapters' too, which only a pointer or Tab opens.</summary>
    private Button? OpenMenu => new[] { _tracks, _episodesButton, _more, _chapterButton }.FirstOrDefault(x => x.Flyout?.IsOpen == true);
    /// <summary>One of the player's menus is open: a controller's buttons act in it (<see cref="Mira.Core.Couch.For"/>).</summary>
    public bool MenuOpen => OpenMenu is not null;
    private static Control? ContentOf(Button menu) => (menu.Flyout as Flyout)?.Content as Control;

    /// <summary>
    /// ☰: the player's menus, audio and subtitles first, or away with the one open; LB and RB then go to the episodes and ⋮
    /// (quality, sleep timer), in Windows' order.
    /// </summary>
    public void StepMenus(int step = 0)
    {
        if (_mini || FailureShown || !_loaded) return;
        var open = OpenMenu;
        if (open is not null && step == 0) { CloseMenus(); return; }
        var menus = new[] { _tracks, _episodesButton, _more }.Where(x => x.IsEffectivelyVisible && x.IsEnabled).ToList();
        if (menus.Count == 0) return;
        var next = menus[Math.Clamp((open is null ? -1 : menus.IndexOf(open)) + step, 0, menus.Count - 1)];
        if (next == open) return;
        CloseMenus(); ShowControls();
        next.Flyout!.ShowAt(next); FocusChoice(next);
    }

    /// <summary>A menu is a window of its own: the keys of its controls never reach Mira's, so they are read there.</summary>
    private void ReadMenuKeys(Button menu)
    {
        if (menu.Flyout is not Flyout flyout) return;
        flyout.Opened += (_, _) =>
        {
            if (ContentOf(menu) is { } content && TopLevel.GetTopLevel(content) is { } window && window != _shell)
                window.AddHandler(KeyDownEvent, (_, e) => { if (!e.Handled && menu.Flyout?.IsOpen == true) ReadMenuKey(menu, e, again: false); }, RoutingStrategies.Bubble);
        };
    }
    /// <summary>A key while a menu is open: Escape closes it, the arrows go from choice to choice; the rest is its control's, never the film's.</summary>
    private void ReadMenuKey(Button menu, KeyEventArgs e, bool again)
    {
        if (e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key is Key.Escape || e.Key == Key.Back && _shell.InCouchMode && e.Source is not TextBox) { if (!again) CloseMenus(); e.Handled = true; return; }
        CoreGrid.Direction? direction = e.Key switch { Key.Left => CoreGrid.Direction.Left, Key.Right => CoreGrid.Direction.Right, Key.Up => CoreGrid.Direction.Up, Key.Down => CoreGrid.Direction.Down, _ => null };
        if (direction is not { } way || ContentOf(menu) is not { } content) return;
        // What reads the arrows itself keeps them: the words being typed, a slider along its axis, an open list.
        var across = way is CoreGrid.Direction.Left or CoreGrid.Direction.Right;
        if (across && e.Source is TextBox || e.Source is ComboBox { IsDropDownOpen: true } or ComboBoxItem || e.Source is Slider slider && (slider.Orientation == Orientation.Horizontal) == across) return;
        _shell.MoveIn(content, way); e.Handled = true;
    }

    /// <summary>The focus on what is chosen in the menu, else on its first control, once it is laid out.</summary>
    private void FocusChoice(Button menu) => Dispatcher.UIThread.Post(() =>
    {
        if (menu.Flyout?.IsOpen == true && ContentOf(menu) is { } content) FocusChoice(content);
    }, DispatcherPriority.Loaded);
    private void FocusChoice(Control content)
    {
        if (MenuControls(content).FirstOrDefault(x => x.Classes.Contains("on")) is { } chosen) { chosen.Focus(NavigationMethod.Directional); chosen.BringIntoView(); }
        else _shell.FocusIn(content);
    }
    private static IEnumerable<Button> MenuControls(Control content) => content.GetVisualDescendants().OfType<Button>().Where(x => x.Focusable && x.IsEffectivelyVisible && x.IsEffectivelyEnabled);

    /// <summary>
    /// A menu built anew under a choice just made: the keys go on from that choice. Its control left with the old menu, and
    /// the next arrow started again from the top.
    /// </summary>
    private void Rebuild(Button menu, Func<Control> build)
    {
        if (menu.Flyout is not Flyout { IsOpen: true } flyout) return;
        var held = flyout.Content is Control before && TopLevel.GetTopLevel(before)?.FocusManager?.GetFocusedElement() is Button focused && before.IsVisualAncestorOf(focused) && focused.Classes.Contains(":focus-visible") ? Said(focused) : null;
        flyout.Content = build();
        if (held is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (menu.Flyout?.IsOpen != true || ContentOf(menu) is not { } content) return;
            if (MenuControls(content).FirstOrDefault(x => Said(x) == held) is { } same) { same.Focus(NavigationMethod.Directional); same.BringIntoView(); }
            else FocusChoice(content);
        }, DispatcherPriority.Loaded);
    }
    /// <summary>What a control of a menu is called, whether it is chosen or not.</summary>
    private static string Said(Button button)
    {
        var name = AutomationProperties.GetName(button) ?? "";
        foreach (var state in new[] { L(", choisi", ", selected"), L(", activé", ", on") }) if (name.EndsWith(state, StringComparison.Ordinal)) name = name[..^state.Length];
        return name;
    }
}
