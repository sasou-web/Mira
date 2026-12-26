using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

// The player's keyboard help, as on Windows (MainWindow.PlayerKeys; maquette A « La dalle », ogsas, 2026-12-04): the Mac's
// keyboard, whole, on a panel over the dimmed picture, the keys the player reads lit with what they do. Opened by the
// keyboard button of the bar and by « ? »; closed by « ? », Esc, a click beside it or its ✕. The film goes on.
public sealed partial class PlayerPage
{
    private Grid? _keysHelp;
    private bool KeysShown => _keysHelp is { IsVisible: true };

    private void ToggleKeysHelp() { if (KeysShown) CloseKeysHelp(); else OpenKeysHelp(); }
    private void OpenKeysHelp()
    {
        if (_mini || _shell.InCouchMode || FailureShown || _pip is not null) return;
        foreach (var button in new[] { _tracks, _more, _episodesButton }) (button.Flyout as Flyout)?.Hide();
        if (_keysHelp is null)
        {
            // The picture dimmed by black at 74 %; a click there closes, never pauses.
            _keysHelp = new Grid { Background = Brushes.Transparent, IsVisible = false };
            _keysHelp.Children.Add(new Border { Background = Ui.Black, Opacity = .74 });
            _keysHelp.PointerPressed += (_, e) => e.Handled = true;
            _keysHelp.PointerReleased += (_, e) =>
            {
                e.Handled = true;
                if (e.InitialPressMouseButton == MouseButton.Left && e.Source is Visual source && !IsInSlab(source)) CloseKeysHelp();
            };
            _root.Children.Add(_keysHelp);
        }
        // Built again each time: the keyboard or the language may have changed since.
        while (_keysHelp.Children.Count > 1) _keysHelp.Children.RemoveAt(1);
        _keysHelp.Children.Add(new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(24, 24 + _shell.TitleBarInset, 24, 24), Child = KeysSlab(MacInputSource.Current) });
        _keysHelp.IsVisible = true;
        _hide.Stop(); SetControls(false);
    }
    private void CloseKeysHelp()
    {
        if (!KeysShown) return;
        _keysHelp!.IsVisible = false;
        ShowControls();
    }
    /// <summary>For the self-check: the help as « ? » opens it.</summary>
    public void ShowKeysHelpForCheck() => OpenKeysHelp();
    public bool KeysHelpShown => KeysShown;
    private static bool IsInSlab(Visual? node)
    {
        for (; node is not null; node = node.GetVisualParent()) if (node is Border { Tag: "slab" }) return true;
        return false;
    }

    private Border KeysSlab(PlayerKeyboard.Layout layout)
    {
        var board = new Canvas { Width = PlayerKeyboard.Width(layout), Height = PlayerKeyboard.Height(layout) };
        foreach (var key in PlayerKeyboard.Place(layout))
        {
            var cap = KeyCap(key);
            Canvas.SetLeft(cap, key.X); Canvas.SetTop(cap, key.Y); board.Children.Add(cap);
        }
        var close = new Button { Classes = { "player" }, Width = 40, Height = 40, Background = Ui.Raised, CornerRadius = new CornerRadius(20), Margin = new Thickness(0, 0, -6, 0), Content = new Icon("close", 18), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(close, PlayerKeyboard.Close); ToolTip.SetTip(close, PlayerKeyboard.Close + " · esc");
        close.Click += (_, _) => CloseKeysHelp();
        DockPanel.SetDock(close, Dock.Right);
        var combos = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 30, Margin = new Thickness(0, 0, 22, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(combos, Dock.Right);
        foreach (var (keys, text) in PlayerKeyboard.Combos(layout))
        {
            var combo = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var key in keys)
            {
                if (key == "+") { combo.Children.Add(new TextBlock { Text = "+", FontSize = 13, FontWeight = FontWeight.Bold, Foreground = Ui.Faint, Margin = new Thickness(5, 0), VerticalAlignment = VerticalAlignment.Center }); continue; }
                var legend = Legend(key, 13, FontWeight.ExtraBold, Ui.Ink, 13);
                legend.VerticalAlignment = VerticalAlignment.Center; legend.HorizontalAlignment = HorizontalAlignment.Center;
                combo.Children.Add(new Border
                {
                    MinWidth = 28, Height = 28, Padding = new Thickness(8, 0), Margin = new Thickness(0, 0, 4, 0), CornerRadius = new CornerRadius(7),
                    Background = Ui.Raised2, BorderBrush = Ui.LineStrong, BorderThickness = new Thickness(1), Child = legend
                });
            }
            combo.Children.Add(new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextSecondary, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            combos.Children.Add(combo);
        }
        var title = new TextBlock { Text = PlayerKeyboard.Title, FontSize = 20, FontWeight = FontWeight.ExtraBold, Foreground = Ui.Ink, VerticalAlignment = VerticalAlignment.Center };
        var header = new DockPanel { Height = 44, Margin = new Thickness(0, 0, 0, 20) };
        header.Children.Add(close); header.Children.Add(combos); header.Children.Add(title);
        return new Border
        {
            Tag = "slab", Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20),
            Padding = new Thickness(32, 22, 32, 32), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Column(0, header, board)
        };
    }
    /// <summary>A key: lit (Raised2, its legend in Ink, what it does under it in TextSecondary) or dark (Inset, its legend faint).</summary>
    private static Border KeyCap(PlayerKeyboard.Placed key)
    {
        var on = key.Action is not null;
        var small = key.H < 50;
        var space = key.Key.Name == "Space";
        var grid = new Grid();
        var legend = Legend(key.Key.Legend, on ? space ? 14 : 17 : 12.5, on ? FontWeight.ExtraBold : FontWeight.Bold, on ? Ui.Ink : Ui.LineStrong, on ? 17 : 14);
        if (on && key.Key.Second.Length > 0) legend.Inlines!.Add(new Run("   " + key.Key.Second) { FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Ui.Faint });
        legend.HorizontalAlignment = small ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        legend.VerticalAlignment = small ? VerticalAlignment.Center : VerticalAlignment.Top;
        legend.Margin = small ? new Thickness(0) : new Thickness(9, 7, 4, 0);
        // A word longer than its key shrinks to fit, never cut (as on Windows: « Full scree » seen on the Dell, 2026-12-09).
        grid.Children.Add(new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxWidth = Math.Max(1, key.W - (small ? 6 : 13)), HorizontalAlignment = legend.HorizontalAlignment, VerticalAlignment = legend.VerticalAlignment, Margin = legend.Margin, Child = legend });
        legend.Margin = new Thickness(0);
        if (on && !small)
        {
            var action = Legend(key.Action!, space ? 15 : 13, FontWeight.Bold, space ? Ui.Ink : Ui.TextSecondary, 13);
            // Nunito's own line is 1.36 times its size: Avalonia cuts what a shorter one leaves out (« Plav / pause »).
            action.LineHeight = space ? 21 : 18;
            grid.Children.Add(new Viewbox
            {
                Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxWidth = Math.Max(1, key.W - 12),
                VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(9, 0, 3, 8), Child = action
            });
        }
        else if (on) ToolTip.SetTip(grid, key.Action!.Replace('\n', ' '));
        return new Border
        {
            Width = key.W, Height = key.H, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
            Background = on ? Ui.Raised2 : Ui.Inset, BorderBrush = on ? Ui.LineStrong : Ui.Rule, Child = grid
        };
    }
    /// <summary>Text where ← → ↑ ↓ are Mira's own chevrons: Nunito has no arrows.</summary>
    private static TextBlock Legend(string text, double size, FontWeight weight, IBrush brush, double arrow)
    {
        var block = new TextBlock { FontSize = size, FontWeight = weight, Foreground = brush, TextWrapping = TextWrapping.NoWrap, Inlines = [] };
        var run = new StringBuilder();
        void Flush() { if (run.Length > 0) { block.Inlines.Add(new Run(run.ToString())); run.Clear(); } }
        foreach (var c in text)
        {
            if (c is not ('←' or '→' or '↑' or '↓')) { run.Append(c); continue; }
            Flush();
            block.Inlines.Add(new InlineUIContainer(new Icon(c switch { '←' => "back", '→' => "next", '↑' => "up", _ => "down" }, arrow) { Foreground = brush }) { BaselineAlignment = BaselineAlignment.Center });
        }
        Flush();
        return block;
    }
}
