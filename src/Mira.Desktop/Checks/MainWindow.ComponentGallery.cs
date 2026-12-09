using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// The gallery of components (point 16 of the design-system review; the Mac draws the same in its self-check): each
    /// component of the design system in each state on one page over the window (30-components), then a pixel of each
    /// state read and compared with what the tokens give (Core's <see cref="ComponentGallery"/>). Hover and press are the
    /// buttons' own wash (<see cref="Motion.Wash"/>); a field under the pointer or typed in takes its template's values,
    /// as WPF cannot fake the pointer or the keyboard on a window in the background.
    /// </summary>
    private async Task<string> CheckComponentGalleryAsync(string output)
    {
        var cells = new Dictionary<string, (FrameworkElement Element, Point At)>();
        TextBlock Caption(string text) => new() { Text = text, FontSize = 12, Foreground = Palette.Get("Muted"), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        FrameworkElement Cell(string? name, FrameworkElement element, string caption, Point? at = null)
        {
            if (name is not null) cells[name] = (element, at ?? new Point(6, double.NaN));
            return new StackPanel { Margin = new Thickness(0, 0, 28, 24), Children = { element, Caption(caption) } };
        }
        WrapPanel Row(params FrameworkElement[] items) { var row = new WrapPanel(); foreach (var item in items) row.Children.Add(item); return row; }
        TextBlock Heading(string text) => new() { Text = text, FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Palette.Get("Text"), Margin = new Thickness(0, 8, 0, 14) };
        Button Button(string text, string? style = null, bool enabled = true)
        {
            var button = new Button { Content = text, IsEnabled = enabled, HorizontalAlignment = HorizontalAlignment.Left };
            if (style is not null) button.Style = (Style)FindResource(style);
            return button;
        }

        var hover = Button("Hover"); var pressed = Button("Pressed"); var primaryHover = Button("Hover", "PrimaryButton");
        var focused = Button("Focus");
        var ring = new Control { Style = (Style)FindResource("KeyboardFocus"), IsHitTestVisible = false, Focusable = false };
        var focusCell = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Children = { focused, ring } };
        var field = new TextBox { Text = "Search", Width = 180 };
        cells["field-edge"] = (field, new Point(0, double.NaN));
        var fieldHover = new TextBox { Text = "Hover", Width = 180 }; var fieldTyping = new TextBox { Text = "Typing", Width = 180 };
        var banners = new[] { ("Success", "Saved on Jellyfin"), ("Warning", "Away from home"), ("Danger", "Couldn't reach Jellyfin") }
            .Select(x => (FrameworkElement)new Squircle
            {
                Background = Palette.Get(x.Item1 + "Surface"), BorderBrush = Palette.Get(x.Item1 + "Line"), BorderThickness = new Thickness(1), CornerRadius = Palette.Control, Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 16, 24),
                Child = new TextBlock { Text = x.Item2, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get(x.Item1 == "Warning" ? "WarningText" : x.Item1) }
            }).ToArray();
        var swatches = new[] { "Bg", "Surface", "Field", "Raised", "Raised2", "Line", "FieldEdge", "Text", "TextBody", "TextSecondary", "TextTertiary", "Muted", "Faint", "Dim", "Success", "Warning", "Danger" }
            .Select(x => Cell(null, new Squircle { Width = 64, Height = 40, CornerRadius = Palette.Small, Background = Palette.Get(x), BorderBrush = Palette.Get("Line"), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left }, x)).ToArray();
        var radii = new[] { ("Small", Palette.Small), ("Control", Palette.Control), ("Card", Palette.Card), ("Menu", Palette.Menu), ("Popover", Palette.Popover), ("Sheet", Palette.Sheet) }
            .Select(x => Cell(null, new Squircle { Width = 72, Height = 72, CornerRadius = x.Item2, Background = Palette.Get("Raised2"), HorizontalAlignment = HorizontalAlignment.Left }, $"{x.Item1} {x.Item2.TopLeft:0}")).ToArray();
        var type = new StackPanel();
        foreach (var size in new[] { 44, 32, 24, 18, 16, 14, 13, 12, 11 })
            type.Children.Add(new TextBlock { Text = $"{size} · Mira, a cinema at home", FontSize = size, FontWeight = size >= 24 ? FontWeights.Bold : size >= 16 ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Palette.Get(size >= 14 ? "Text" : "TextBody"), Margin = new Thickness(0, 0, 0, 6) });

        var content = new StackPanel
        {
            Margin = new Thickness(48, 32, 48, 32),
            Children =
            {
                new TextBlock { Text = "Components", FontSize = 32, FontWeight = FontWeights.Bold, Foreground = Palette.Get("Text") },
                new TextBlock { Text = "Every component in every state, drawn from the tokens (docs/DESIGN.md).", FontSize = 14, Foreground = Palette.Get("Muted"), Margin = new Thickness(0, 6, 0, 20) },
                Heading("Buttons"),
                Row(Cell("button", Button("Button"), "Default"), Cell("button-hover", hover, "Hover"), Cell("button-pressed", pressed, "Pressed"), Cell("focus", focusCell, "Keyboard focus", new Point(-2, double.NaN)), Cell("button-disabled", Button("Disabled", enabled: false), "Disabled")),
                Row(Cell("primary", Button("Play", "PrimaryButton"), "Primary"), Cell("primary-hover", primaryHover, "Primary, hover"), Cell("quiet", Button("Quiet", "QuietButton"), "Quiet"), Cell(null, Button("Move to Recycle Bin", "DangerButton"), "Danger"), Cell(null, new Button { Style = (Style)FindResource("IconButton"), Content = new Icon { Kind = "settings", Width = 20, Height = 20 }, HorizontalAlignment = HorizontalAlignment.Left }, "Icon")),
                Heading("Fields and choices"),
                Row(Cell("field", field, "Field"), Cell(null, fieldHover, "Hover"), Cell(null, fieldTyping, "Typing"), Cell(null, new TextBox { Text = "Disabled", Width = 180, IsEnabled = false }, "Disabled"),
                    Cell(null, new ComboBox { Width = 180, ItemsSource = new[] { "Automatic", "1080p", "720p" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Left }, "List")),
                Row(Cell("switch-on", new CheckBox { IsChecked = true }, "On", new Point(6, 12)), Cell("switch-off", new CheckBox { IsChecked = false }, "Off", new Point(36, 12)), Cell(null, new CheckBox { IsChecked = true, IsEnabled = false }, "Disabled"),
                    Cell(null, new Slider { Width = 200, Minimum = 0, Maximum = 100, Value = 40 }, "Slider")),
                Heading("States and layers"),
                Row(banners),
                Row(Cell(null, new Squircle { Background = Palette.Get("Accent"), CornerRadius = Palette.Small, Padding = new Thickness(8, 4, 8, 4), Effect = Palette.ShadowPill, HorizontalAlignment = HorizontalAlignment.Left, Child = new TextBlock { Text = "NEW", FontSize = 11, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("OnAccent") } }, "Pill, its shadow"),
                    Cell(null, new Grid { Width = 220, Height = 72, HorizontalAlignment = HorizontalAlignment.Left, Children = { new Border { Background = Palette.Get("Bg"), CornerRadius = Palette.Popover, Margin = new Thickness(2), Effect = Palette.ShadowPopover }, new Squircle { Style = (Style)FindResource("PopoverWindow") } } }, "Popover, its shadow")),
                Heading("Colours"), Row(swatches),
                Heading("Radii"), Row(radii),
                Heading("Type"), type,
            }
        };
        var page = new Border { Background = Palette.Get("Bg"), Width = 1440, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = content };
        // Wider than a 1080p-100 window (1297): the scroller lets it be, else its layout cut the picture at 1297 (Dell, 2026-12-09: 142 px left empty).
        var gallery = new ScrollViewer { Content = page, Background = Palette.Get("Bg"), VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden };
        Grid.SetRowSpan(gallery, 2); Panel.SetZIndex(gallery, 10_000);
        var root = (Panel)Content; root.Children.Add(gallery);
        var faults = new List<string>();
        try
        {
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded); UpdateLayout();
            Motion.Wash(hover, ComponentGallery.HoverWash); Motion.Wash(pressed, ComponentGallery.PressWash); Motion.Wash(primaryHover, ComponentGallery.HoverWash);
            foreach (var (shown, typing) in new[] { (fieldHover, false), (fieldTyping, true) })
            {
                shown.ApplyTemplate();
                if (shown.Template.FindName("Chrome", shown) is Squircle chrome)
                {
                    if (typing) { chrome.Background = Palette.Get("Raised"); chrome.BorderBrush = Palette.Get("FieldFocus"); }
                    else chrome.BorderBrush = Palette.Get("Faint");
                }
            }
            UpdateLayout();
            // The whole page, past the runner's small screen: drawn by itself, at its own size (the scroller clips only the window).
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(page.ActualWidth), (int)Math.Ceiling(page.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(page);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
            await using (var file = File.Create(Path.Combine(output, "30-components.png"))) png.Save(file);
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4]; bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            foreach (var probe in ComponentGallery.Probes)
            {
                if (!cells.TryGetValue(probe.Cell, out var cell)) { faults.Add($"{probe.Cell}: not drawn"); continue; }
                var at = cell.Element.TranslatePoint(new Point(cell.At.X, double.IsNaN(cell.At.Y) ? cell.Element.ActualHeight / 2 : cell.At.Y), page);
                int x = (int)Math.Floor(at.X), y = (int)Math.Floor(at.Y);
                if (x < 0 || y < 0 || x >= bitmap.PixelWidth || y >= bitmap.PixelHeight) { faults.Add($"{probe.Cell}: outside the page"); continue; }
                var i = (y * bitmap.PixelWidth + x) * 4;
                byte b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
                if (!ComponentGallery.Near(r, g, b, probe.Expected, probe.Tolerance)) faults.Add($"{probe.Cell} ({probe.What}): #{r:X2}{g:X2}{b:X2}, {probe.Expected} expected");
            }
        }
        finally { root.Children.Remove(gallery); }
        if (faults.Count > 0) throw new InvalidOperationException("Components: " + string.Join("; ", faults));
        return $"30-components: {ComponentGallery.Probes.Count} states read, each as its tokens say";
    }
}
