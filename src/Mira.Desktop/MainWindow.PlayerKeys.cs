using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// The player's keyboard help (maquette A « La dalle », ogsas, 2026-12-04): the keyboard plugged in, whole, on a panel over
// the dimmed picture; the keys the player reads lit, with what they do. Opened by the keyboard button of the bar and by
// « ? »; closed by « ? », Esc, a click beside it or its ✕. The film goes on; the keys keep working while it shows.
public partial class MainWindow
{
    private Grid? _keysHelp;
    private bool KeysHelpOpen => _keysHelp is { Visibility: Visibility.Visible };

    private void Keys_Click(object sender, RoutedEventArgs e) => ToggleKeysHelp();
    private void ToggleKeysHelp() { if (KeysHelpOpen) CloseKeysHelp(); else OpenKeysHelp(); }
    private void OpenKeysHelp()
    {
        if (!_playing || _miniPlayer || InCouchMode || _pip is not null) return;
        PlayerOptionsPopup.IsOpen = false;
        if (_keysHelp is null)
        {
            // The picture dimmed by Bg at 74 %, as on the maquette; a click there closes, never pauses.
            _keysHelp = new Grid { Background = Brushes.Transparent, Visibility = Visibility.Collapsed };
            _keysHelp.Children.Add(new Border { Background = Palette.Get("Bg"), Opacity = .74 });
            _keysHelp.MouseLeftButtonDown += (_, e) => e.Handled = true;
            _keysHelp.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (e.OriginalSource is DependencyObject source && FindSlab(source) is null) CloseKeysHelp(); };
            _keysHelp.MouseRightButtonUp += (_, e) => e.Handled = true;
            PlayerSurface.Children.Add(_keysHelp);
        }
        // Built again each time: the keyboard or the language may have changed since.
        while (_keysHelp.Children.Count > 1) _keysHelp.Children.RemoveAt(1);
        _keysHelp.Children.Add(new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(24), Child = KeysSlab(CurrentKeyboard()) });
        _keysHelp.Visibility = Visibility.Visible;
        Motion.Fade(_keysHelp, 1, 140, from: 0);
        HidePlayerControls(); PlayerSurface.Cursor = Cursors.Arrow;
    }
    private void CloseKeysHelp()
    {
        if (!KeysHelpOpen) return;
        _keysHelp!.Visibility = Visibility.Collapsed;
        if (_playing && !_miniPlayer) ShowPlayerControls();
    }
    private static Border? FindSlab(DependencyObject? node)
    {
        for (; node is not null; node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (node is Border { Tag: "slab" } slab) return slab;
        return null;
    }
    /// <summary>« ? » typed: Shift and the comma's key on an AZERTY, Shift and the slash's on a QWERTY.</summary>
    private static bool IsHelpKey(KeyEventArgs e) =>
        Keyboard.Modifiers == ModifierKeys.Shift && e.Key == (PlayerKeyboard.IsAzerty(CurrentKeyboard()) ? Key.OemComma : Key.OemQuestion);

    /// <summary>The keyboard of the layout in use (GetKeyboardLayoutName: « 0000040C » for the French AZERTY).</summary>
    private static PlayerKeyboard.Layout CurrentKeyboard()
    {
        var name = new StringBuilder(9);
        return PlayerKeyboard.FromWindowsLayout(GetKeyboardLayoutName(name) ? name.ToString() : null);
    }
    [DllImport("user32.dll", EntryPoint = "GetKeyboardLayoutNameW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKeyboardLayoutName(StringBuilder name);

    /// <summary>The panel: the title, the keys held with another and ✕ on top, the keyboard under them.</summary>
    private Border KeysSlab(PlayerKeyboard.Layout layout)
    {
        var board = new Canvas { Width = PlayerKeyboard.Width(layout), Height = PlayerKeyboard.Height(layout) };
        foreach (var key in PlayerKeyboard.Place(layout))
        {
            var cap = KeyCap(key);
            Canvas.SetLeft(cap, key.X); Canvas.SetTop(cap, key.Y); board.Children.Add(cap);
        }
        var close = new Button { Style = (Style)FindResource("PlayerButton"), Width = 40, Height = 40, Background = Palette.Get("Raised"), Opacity = 1, Margin = new Thickness(0, 0, -6, 0), Content = new Icon { Kind = "close", Width = 18, Height = 18 } };
        Motion.SetRadius(close, new CornerRadius(20));
        System.Windows.Automation.AutomationProperties.SetName(close, PlayerKeyboard.Close); close.ToolTip = PlayerKeyboard.Close + L(" · Échap", " · Esc");
        close.Click += (_, _) => CloseKeysHelp();
        DockPanel.SetDock(close, Dock.Right);
        var combos = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 22, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(combos, Dock.Right);
        foreach (var (keys, text) in PlayerKeyboard.Combos(layout))
        {
            var combo = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(combos.Children.Count == 0 ? 0 : 30, 0, 0, 0) };
            foreach (var key in keys)
            {
                var legend = Legend(key, 13, FontWeights.ExtraBold, Palette.Get("Text"), 13); legend.HorizontalAlignment = HorizontalAlignment.Center; legend.VerticalAlignment = VerticalAlignment.Center;
                if (key == "+") { combo.Children.Add(new TextBlock { Text = "+", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Palette.Get("Faint"), Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center }); continue; }
                combo.Children.Add(new Border
                {
                    MinWidth = 28, Height = 28, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 4, 0), CornerRadius = new CornerRadius(7),
                    Background = Palette.Get("Raised2"), BorderBrush = Palette.Get("LineStrong"), BorderThickness = new Thickness(1),
                    Child = legend
                });
            }
            combo.Children.Add(new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("TextSecondary"), Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            combos.Children.Add(combo);
        }
        var title = new TextBlock { Text = PlayerKeyboard.Title, FontSize = 20, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("Text"), VerticalAlignment = VerticalAlignment.Center };
        var header = new DockPanel { Height = 44, Margin = new Thickness(0, 0, 0, 20), LastChildFill = true };
        header.Children.Add(close); header.Children.Add(combos); header.Children.Add(title);
        var body = new StackPanel(); body.Children.Add(header); body.Children.Add(board);
        return new Border
        {
            Tag = "slab", Background = Palette.Get("Surface"), BorderBrush = Palette.Get("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20),
            Padding = new Thickness(32, 22, 32, 32), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = body
        };
    }

    /// <summary>A key: lit (Raised2, its legend in Text, what it does under it in TextSecondary) or dark (Inset, its legend faint).</summary>
    private static Border KeyCap(PlayerKeyboard.Placed key)
    {
        var on = key.Action is not null;
        var grid = new Grid();
        var small = key.H < 50;
        var space = key.Key.Name == "Space";
        var legend = Legend(key.Key.Legend, on ? space ? 14 : 17 : 12.5, on ? FontWeights.ExtraBold : FontWeights.Bold, Palette.Get(on ? "Text" : "LineStrong"), on ? 17 : 14);
        if (on && key.Key.Second.Length > 0)
            legend.Inlines.Add(new Run("   " + key.Key.Second) { FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Palette.Get("Faint") });
        legend.HorizontalAlignment = small ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        legend.VerticalAlignment = small ? VerticalAlignment.Center : VerticalAlignment.Top;
        legend.Margin = small ? new Thickness(0) : new Thickness(9, 7, 4, 0);
        grid.Children.Add(new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxWidth = Math.Max(1, key.W - (small ? 6 : 13)), HorizontalAlignment = legend.HorizontalAlignment, VerticalAlignment = legend.VerticalAlignment, Margin = legend.Margin, Child = legend });
        legend.Margin = new Thickness(0);
        if (on && !small)
        {
            var action = Legend(key.Action!, space ? 15 : 13, FontWeights.Bold, Palette.Get(space ? "Text" : "TextSecondary"), 13);
            action.LineHeight = 15;
            // A word longer than its key (« Full screen » on F, « Mini player » on I) shrinks to fit, never cut (Dell, 2026-12-09:
            // « Full scree », « Mini playe » once the panel was scaled to the window).
            grid.Children.Add(new Viewbox
            {
                Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxWidth = Math.Max(1, key.W - 12),
                VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(9, 0, 3, 8), Child = action
            });
        }
        else if (on) grid.ToolTip = key.Action!.Replace('\n', ' ');
        return new Border
        {
            Width = key.W, Height = key.H, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
            Background = Palette.Get(on ? "Raised2" : "Inset"), BorderBrush = Palette.Get(on ? "LineStrong" : "Rule"), Child = grid
        };
    }
    /// <summary>Text where ← → ↑ ↓ are Mira's own chevrons: Nunito has no arrows.</summary>
    private static TextBlock Legend(string text, double size, FontWeight weight, Brush brush, double arrow)
    {
        var block = new TextBlock { FontSize = size, FontWeight = weight, Foreground = brush, TextWrapping = TextWrapping.NoWrap };
        var run = new StringBuilder();
        void Flush() { if (run.Length > 0) { block.Inlines.Add(new Run(run.ToString())); run.Clear(); } }
        foreach (var c in text)
        {
            if (c is not ('←' or '→' or '↑' or '↓')) { run.Append(c); continue; }
            Flush();
            var icon = new Icon { Kind = c switch { '←' => "back", '→' => "next", '↑' => "up", _ => "down" }, Width = arrow, Height = arrow, Foreground = brush };
            block.Inlines.Add(new InlineUIContainer(icon) { BaselineAlignment = BaselineAlignment.Center });
        }
        Flush();
        return block;
    }
}
