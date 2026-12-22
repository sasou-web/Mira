using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>The lines and cards of Settings, as Windows' MainWindow.SettingRows.cs makes them (<see cref="SettingGroup"/>).</summary>
internal static class SettingUi
{
    public static string SettingOn => L("Activé", "On");
    public static string SettingOff => L("Coupé", "Off");

    public static SettingLine SettingOf(string key, Control? control = null, string state = "") => new() { Key = key, Control = control, State = state };
    public static SettingLine SettingOf(string title, string about, Control? control = null, string state = "", string words = "") =>
        new() { Title = title, About = about, Control = control, State = state, SearchWords = words };

    /// <summary>A card with its rows, those that are null left out; <paramref name="heading"/> above it.</summary>
    public static SettingGroup SettingCard(string heading, params IEnumerable<Control?> rows) => Filled(new SettingGroup { Heading = heading }, rows);
    /// <summary>The rows inside an unfolded line.</summary>
    public static SettingGroup SettingInside(params IEnumerable<Control?> rows) => Filled(new SettingGroup { Inside = true }, rows);
    /// <summary>Rows that come and go together inside another card.</summary>
    public static SettingGroup SettingWithin(params IEnumerable<Control?> rows) => Filled(new SettingGroup { Within = true }, rows);
    private static SettingGroup Filled(SettingGroup card, IEnumerable<Control?> rows)
    {
        foreach (var row in rows) if (row is not null) card.Children.Add(row);
        return card;
    }
    /// <summary>Anything else in a card (prose, a preview, a list), with the card's own margins; the search reads it as one.</summary>
    public static Border SettingBody(params IEnumerable<Control?> parts)
    {
        var body = new StackPanel();
        foreach (var part in parts) if (part is not null) body.Children.Add(part);
        return new Border { Padding = new Thickness(SettingGroup.Edge, 12, SettingGroup.Edge, 14), Child = body, Classes = { "setting" } };
    }
    /// <summary>What the last press said, under the lines it speaks of: no hairline above it, no room while it is empty.</summary>
    public static Border SettingJoined(TextBlock said)
    {
        var row = new Border { Padding = new Thickness(SettingGroup.Edge, 0, SettingGroup.Edge, 12), Child = said, IsVisible = !string.IsNullOrEmpty(said.Text) && said.IsVisible };
        said.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty || e.Property == Visual.IsVisibleProperty) row.IsVisible = !string.IsNullOrEmpty(said.Text) && said.IsVisible; };
        SettingGroup.SetJoined(row, true);
        return row;
    }
    public static TextBlock SettingNote(string text, bool problem = false, double top = 0) =>
        new() { Text = text, FontSize = 13, LineHeight = 19, Foreground = problem ? Ui.Danger : Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
    /// <summary>What a press said: read aloud, no room while it is empty.</summary>
    public static TextBlock SettingSaid()
    {
        var said = SettingNote(""); said.IsVisible = false;
        AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
        said.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) said.IsVisible = !string.IsNullOrEmpty(said.Text); };
        return said;
    }
    /// <summary>The name of a field, above it.</summary>
    public static TextBlock FieldLabel(string text) => new() { Text = text, FontSize = 12, Foreground = Ui.TextSecondary, Margin = new Thickness(0, 12, 0, 6) };
    /// <summary>A button at the end of a line; <paramref name="name"/>: what VoiceOver reads when its words are not enough.</summary>
    public static Button SettingAction(string label, Action act, string classes = "", string? name = null)
    {
        var button = Ui.Action(label, null, classes, act);
        button.Padding = new Thickness(16, 8); button.FontSize = 13; button.VerticalAlignment = VerticalAlignment.Center;
        if (name is not null) AutomationProperties.SetName(button, name);
        return button;
    }
    public static ToggleSwitch SettingSwitch(bool on, Action<bool>? changed = null, string? name = null)
    {
        var box = new ToggleSwitch { IsChecked = on, OnContent = null, OffContent = null, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
        if (name is not null) AutomationProperties.SetName(box, name);
        if (changed is not null) box.IsCheckedChanged += (_, _) => changed(box.IsChecked == true);
        return box;
    }
    /// <summary>Several controls at the end of a line, the last one the furthest right.</summary>
    public static StackPanel SettingActions(params IEnumerable<Control?> controls)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var control in controls) if (control is not null) { control.VerticalAlignment = VerticalAlignment.Center; line.Children.Add(control); }
        return line;
    }
    /// <summary>A line with something to say first: its icon and its words on a card of their own.</summary>
    public static SettingLine SettingBanner(string icon, IBrush tone, string title, string about, Control? control = null)
    {
        var line = SettingOf(title, about, control);
        line.Lead = new Icon(icon, 20) { Foreground = tone, VerticalAlignment = VerticalAlignment.Center };
        line.Least = 69;
        return line;
    }
    /// <summary>A page nobody set up yet: what it brings, and the one button that starts.</summary>
    public static SettingGroup SettingEmpty(string icon, string title, string about, string button, Action start) => SettingEmpty(icon, title, about, SettingAction(button, start, "primary"));
    public static SettingGroup SettingEmpty(string icon, string title, string about, Control go)
    {
        go.HorizontalAlignment = HorizontalAlignment.Center; go.Margin = new Thickness(0, 20, 0, 0);
        var name = new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeight.Bold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) };
        AutomationProperties.SetHeadingLevel(name, 2);
        var note = SettingNote(about, top: 6); note.TextAlignment = TextAlignment.Center; note.HorizontalAlignment = HorizontalAlignment.Center; note.MaxWidth = 460;
        var body = SettingBody(new Icon(icon, 32) { Foreground = Ui.TextSecondary, HorizontalAlignment = HorizontalAlignment.Center }, name, note, go);
        body.Padding = new Thickness(SettingGroup.Edge, 36);
        return SettingCard("", body);
    }

    /// <summary>
    /// A page drawn again after a change, as the person left it: the lines they had unfolded stay open, and the keyboard
    /// goes back to the control of the same name.
    /// </summary>
    public static void Redraw(Control page, Action draw)
    {
        var open = page.GetLogicalDescendants().OfType<SettingFold>().Where(x => x.IsExpanded).Select(x => x.Title).ToHashSet();
        var focused = TopLevel.GetTopLevel(page)?.FocusManager?.GetFocusedElement() is Control element && page.IsLogicalAncestorOf(element) ? AutomationProperties.GetName(element) : null;
        draw();
        foreach (var fold in page.GetLogicalDescendants().OfType<SettingFold>()) if (open.Contains(fold.Title)) fold.IsExpanded = true;
        if (string.IsNullOrEmpty(focused)) return;
        Dispatcher.UIThread.Post(() =>
            page.GetLogicalDescendants().OfType<Control>().FirstOrDefault(x => x.Focusable && x.IsEffectivelyVisible && x.IsEffectivelyEnabled && AutomationProperties.GetName(x) == focused)?.Focus(NavigationMethod.Directional), DispatcherPriority.Loaded);
    }
}
