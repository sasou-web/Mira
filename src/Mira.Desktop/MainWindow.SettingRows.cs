using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>The lines and cards of Settings that are drawn from code: what Jellyfin or the settings hold decides them (<see cref="SettingGroup"/>).</summary>
public partial class MainWindow
{
    private static SettingLine SettingOf(string key, UIElement? control = null, string state = "") => new() { Key = key, Control = control, State = state };
    private static SettingLine SettingOf(string title, string about, UIElement? control = null, string state = "", string words = "") =>
        new() { Title = title, About = about, Control = control, State = state, SearchWords = words };

    /// <summary>
    /// A page drawn again after a change, as the person left it: the lines they had unfolded stay open, and the keyboard
    /// goes back to the control of the same name.
    /// </summary>
    private void Redraw(Panel page, Action draw)
    {
        var open = Folds(page).Where(x => x.IsExpanded).Select(x => x.Title).ToHashSet();
        var focused = page.IsKeyboardFocusWithin && Keyboard.FocusedElement is FrameworkElement element ? AutomationProperties.GetName(element) is { Length: > 0 } name ? name : (element as ContentControl)?.Content as string : null;
        draw();
        foreach (var fold in Folds(page)) if (open.Contains(fold.Title)) fold.IsExpanded = true;
        if (focused is null) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (Keyboard.FocusedElement is FrameworkElement { IsVisible: true } and not Window) return;
            Inside(page).OfType<Control>().FirstOrDefault(x => x is { Focusable: true, IsEnabled: true, IsVisible: true } && (AutomationProperties.GetName(x) == focused || (x as ContentControl)?.Content as string == focused))?.Focus();
        }, System.Windows.Threading.DispatcherPriority.Input);
        static IEnumerable<SettingFold> Folds(DependencyObject root) => Inside(root).OfType<SettingFold>();
        static IEnumerable<DependencyObject> Inside(DependencyObject root) => LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(x => Inside(x).Prepend(x));
    }

    /// <summary>A card with its rows, those that are null left out; <paramref name="heading"/> above it.</summary>
    private static SettingGroup SettingCard(string heading, params IEnumerable<UIElement?> rows)
    {
        var card = new SettingGroup { Heading = heading };
        foreach (var row in rows) if (row is not null) card.Children.Add(row);
        return card;
    }
    /// <summary>The rows inside an unfolded line.</summary>
    private static SettingGroup SettingInside(params IEnumerable<UIElement?> rows)
    {
        var card = SettingCard("", rows); card.Inside = true;
        return card;
    }
    /// <summary>Anything else in a card (prose, a preview, a list), with the card's own margins.</summary>
    private static Border SettingBody(params IEnumerable<UIElement?> parts)
    {
        var body = new StackPanel();
        foreach (var part in parts) if (part is not null) body.Children.Add(part);
        return new Border { Padding = new Thickness(SettingGroup.Edge, 12, SettingGroup.Edge, 14), Child = body };
    }
    private TextBlock SettingNote(string text, bool problem = false, double top = 0)
    {
        var note = new TextBlock { Text = text, Style = (Style)FindResource("SettingDescription"), Margin = new Thickness(0, top, 0, 0) };
        if (problem) note.Foreground = Palette.Get("Danger");
        return note;
    }
    /// <summary>The name of a field of a dialog, above it.</summary>
    private static TextBlock FieldLabel(string text) => new() { Text = text, FontSize = 12, Foreground = Palette.Get("TextSecondary"), Margin = new Thickness(0, 12, 0, 6) };
    /// <summary>What a press said, under the line it was pressed on: read aloud, no room while it is empty.</summary>
    private TextBlock SettingSaid()
    {
        var said = new TextBlock { Style = (Style)FindResource("SettingStatus") };
        AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
        return said;
    }
    private Button SettingAction(string label, Action act, bool primary = false, bool quiet = false)
    {
        var button = new Button { Content = label, Style = (Style)FindResource(primary ? "Primary" : quiet ? "Quiet" : "SettingButton"), Padding = new Thickness(16, 8, 16, 8), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => act();
        return button;
    }
    /// <summary>Several controls at the end of a line, the last one the furthest right.</summary>
    private static StackPanel SettingActions(params IEnumerable<FrameworkElement?> controls)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var control in controls)
        {
            if (control is null) continue;
            if (line.Children.Count > 0) control.Margin = new Thickness(8, 0, 0, 0);
            control.VerticalAlignment = VerticalAlignment.Center; line.Children.Add(control);
        }
        return line;
    }
    /// <summary>A line with something to say first: its icon and its words on a card of their own, amber when it needs attention.</summary>
    private static SettingLine SettingBanner(string icon, string tone, string title, string about, UIElement? control = null)
    {
        var line = SettingOf(title, about, control);
        line.Lead = new Icon { Kind = icon, Width = 20, Height = 20, Foreground = Palette.Get(tone), VerticalAlignment = VerticalAlignment.Center };
        line.Least = 69;
        return line;
    }
    /// <summary>A page nobody set up yet: what it brings, and the one button that starts.</summary>
    private SettingGroup SettingEmpty(string icon, string title, string about, string button, Action start) => SettingEmpty(icon, title, about, SettingAction(button, start, primary: true));
    private SettingGroup SettingEmpty(string icon, string title, string about, FrameworkElement go)
    {
        go.HorizontalAlignment = HorizontalAlignment.Center; go.Margin = new Thickness(0, 20, 0, 0);
        var name = new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) };
        AutomationProperties.SetHeadingLevel(name, AutomationHeadingLevel.Level2);
        var note = SettingNote(about, top: 6); note.TextAlignment = TextAlignment.Center; note.HorizontalAlignment = HorizontalAlignment.Center; note.MaxWidth = 460;
        var body = SettingBody(new Icon { Kind = icon, Width = 32, Height = 32, Foreground = Palette.Get("TextSecondary"), HorizontalAlignment = HorizontalAlignment.Center }, name, note, go);
        body.Padding = new Thickness(SettingGroup.Edge, 36, SettingGroup.Edge, 36);
        return SettingCard("", body);
    }
}
