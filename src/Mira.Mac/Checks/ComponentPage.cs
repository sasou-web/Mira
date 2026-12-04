using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Mira.Core;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

/// <summary>
/// The gallery of components (point 16 of the design-system review), as Windows draws it in « --public-gallery »:
/// each component of the design system in each state on one page of its own window (00-components), then a pixel of
/// each state read and compared with what the tokens give (Core's <see cref="ComponentGallery"/>, the same cells and
/// colours as Windows). Hover, press, focus and typing are the styles' own, through their pseudo-classes; the keyboard's
/// ring is the buttons' own focus adorner.
/// </summary>
internal static class ComponentPage
{
    public static async Task RunAsync(string output, Action<bool, string, string> check)
    {
        var cells = new Dictionary<string, (Control Element, Point At)>();
        TextBlock Caption(string text) => new() { Text = text, FontSize = 12, Foreground = Ui.Muted, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        Control Cell(string? name, Control element, string caption, Point? at = null)
        {
            if (name is not null) cells[name] = (element, at ?? new Point(6, double.NaN));
            return new StackPanel { Margin = new Thickness(0, 0, 28, 24), Children = { element, Caption(caption) } };
        }
        WrapPanel Row(params Control[] items) { var row = new WrapPanel(); foreach (var item in items) row.Children.Add(item); return row; }
        TextBlock Heading(string text) => new() { Text = text, FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Ui.Ink, Margin = new Thickness(0, 8, 0, 14) };
        Button Button(string text, string? kind = null, bool enabled = true)
        {
            var button = new Button { Content = text, IsEnabled = enabled, HorizontalAlignment = HorizontalAlignment.Left };
            if (kind is not null) button.Classes.Add(kind);
            return button;
        }
        static void Force(Control control, string pseudo) => ((IPseudoClasses)control.Classes).Add(pseudo);

        var hover = Button("Hover"); var pressed = Button("Pressed"); var primaryHover = Button("Hover", "primary");
        var focused = Button("Focus");
        var focusCell = new Panel { HorizontalAlignment = HorizontalAlignment.Left, Children = { focused } };
        var field = new TextBox { Text = "Search", Width = 180 };
        cells["field-edge"] = (field, new Point(0, double.NaN));
        var fieldHover = new TextBox { Text = "Hover", Width = 180 }; var fieldTyping = new TextBox { Text = "Typing", Width = 180 };
        var banners = new[] { ("Success", Ui.SuccessSurface, Ui.SuccessLine, Ui.Success), ("Away from home", Ui.WarningSurface, Ui.WarningLine, Ui.WarningText), ("Couldn't reach Jellyfin", Ui.DangerSurface, Ui.DangerLine, Ui.Danger) }
            .Select(x => (Control)new Squircle
            {
                Background = x.Item2, BorderBrush = x.Item3, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusControl, Padding = new Thickness(14, 10), Margin = new Thickness(0, 0, 16, 24),
                Child = new TextBlock { Text = x.Item1 == "Success" ? "Saved on Jellyfin" : x.Item1, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = x.Item4 }
            }).ToArray();
        var resources = Avalonia.Application.Current!.Resources;
        IBrush Token(string key) => resources.TryGetValue(key, out var value) && value is IBrush brush ? brush : Brushes.Magenta;
        var swatches = new[] { "Bg", "Surface", "Field", "Raised", "Raised2", "Line", "FieldEdge", "Text", "TextBody", "TextSecondary", "TextTertiary", "Muted", "Faint", "Dim", "Success", "Warning", "Danger" }
            .Select(x => Cell(null, new Squircle { Width = 64, Height = 40, CornerRadius = Ui.RadiusSmall, Background = x switch { "Text" => Ui.Ink, "TextBody" => Ui.TextBody, "TextSecondary" => Ui.TextSecondary, "TextTertiary" => Ui.TextTertiary, "Success" => Ui.Success, "Warning" => Ui.Warning, "Danger" => Ui.Danger, _ => Token(x) }, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left }, x)).ToArray();
        var radii = new[] { ("Small", Ui.RadiusSmall), ("Control", Ui.RadiusControl), ("Card", Ui.RadiusCard), ("Menu", Ui.RadiusMenu), ("Popover", Ui.RadiusPopover), ("Sheet", Ui.RadiusSheet) }
            .Select(x => Cell(null, new Squircle { Width = 72, Height = 72, CornerRadius = x.Item2, Background = Ui.Raised2, HorizontalAlignment = HorizontalAlignment.Left }, $"{x.Item1} {x.Item2.TopLeft:0}")).ToArray();
        var type = new StackPanel();
        foreach (var size in new[] { 44, 32, 24, 18, 16, 14, 13, 12, 11 })
            type.Children.Add(new TextBlock { Text = $"{size} · Mira, a cinema at home", FontSize = size, FontWeight = size >= 24 ? FontWeight.Bold : size >= 16 ? FontWeight.SemiBold : FontWeight.Normal, Foreground = size >= 14 ? Ui.Ink : Ui.TextBody, Margin = new Thickness(0, 0, 0, 6) });
        // A shadow under a squircle: a plain shape of its own (Avalonia shadows a Border's rectangle, and its capture of a
        // shadowed Border's child is misplaced at ×2).
        Control Shadowed(Control body, CornerRadius radius, BoxShadows shadow) => new Panel { HorizontalAlignment = HorizontalAlignment.Left, Children = { new Border { Background = Ui.Black, CornerRadius = radius, Margin = new Thickness(2), BoxShadow = shadow }, body } };

        var content = new StackPanel
        {
            Margin = new Thickness(48, 32, 48, 32),
            Children =
            {
                new TextBlock { Text = "Components", FontSize = 32, FontWeight = FontWeight.Bold, Foreground = Ui.Ink },
                new TextBlock { Text = "Every component in every state, drawn from the tokens (docs/DESIGN.md).", FontSize = 14, Foreground = Ui.Muted, Margin = new Thickness(0, 6, 0, 20) },
                Heading("Buttons"),
                Row(Cell("button", Button("Button"), "Default"), Cell("button-hover", hover, "Hover"), Cell("button-pressed", pressed, "Pressed"), Cell("focus", focusCell, "Keyboard focus", new Point(-2, double.NaN)), Cell("button-disabled", Button("Disabled", enabled: false), "Disabled")),
                Row(Cell("primary", Button("Play", "primary"), "Primary"), Cell("primary-hover", primaryHover, "Primary, hover"), Cell("quiet", Button("Quiet", "quiet"), "Quiet"), Cell(null, new Button { Content = new Icon("settings", 20), HorizontalAlignment = HorizontalAlignment.Left, Classes = { "icon" } }, "Icon")),
                Heading("Fields and choices"),
                Row(Cell("field", field, "Field"), Cell(null, fieldHover, "Hover"), Cell(null, fieldTyping, "Typing"), Cell(null, new TextBox { Text = "Disabled", Width = 180, IsEnabled = false }, "Disabled"),
                    Cell(null, new ComboBox { Width = 180, ItemsSource = new[] { "Automatic", "1080p", "720p" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Left }, "List")),
                Row(Cell("switch-on", new ToggleSwitch { IsChecked = true, OnContent = null, OffContent = null }, "On", new Point(6, 12)), Cell("switch-off", new ToggleSwitch { IsChecked = false, OnContent = null, OffContent = null }, "Off", new Point(36, 12)),
                    Cell(null, new ToggleSwitch { IsChecked = true, IsEnabled = false, OnContent = null, OffContent = null }, "Disabled"), Cell(null, new Slider { Width = 200, Minimum = 0, Maximum = 100, Value = 40 }, "Slider")),
                Heading("States and layers"),
                Row(banners),
                Row(Cell(null, Shadowed(new Squircle { Background = Ui.Accent, CornerRadius = Ui.RadiusSmall, Padding = new Thickness(8, 4), Child = new TextBlock { Text = "NEW", FontSize = 11, FontWeight = FontWeight.ExtraBold, Foreground = Ui.OnAccent } }, Ui.RadiusSmall, Ui.ShadowPill), "Pill, its shadow"),
                    Cell(null, Shadowed(new Squircle { Width = 220, Height = 72, Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusPopover }, Ui.RadiusPopover, Ui.ShadowPopover), "Popover, its shadow")),
                Heading("Colours"), Row(swatches),
                Heading("Radii"), Row(radii),
                Heading("Type"), type,
            }
        };
        var page = new Border { Background = Ui.Black, Width = 1440, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = content };
        var window = new Window { Title = "Components", Width = 1440, Height = 900, ShowActivated = false, ShowInTaskbar = false, Background = Ui.Black, Content = new ScrollViewer { Content = page } };
        var faults = new List<string>();
        try
        {
            window.Show();
            await Task.Delay(600);
            Force(hover, ":pointerover"); Force(pressed, ":pointerover"); Force(pressed, ":pressed"); Force(primaryHover, ":pointerover");
            Force(fieldHover, ":pointerover"); Force(fieldTyping, ":focus"); Force(fieldTyping, ":focus-within");
            if (focused.FocusAdorner?.Build() is { } ring) { ring.IsHitTestVisible = false; focusCell.Children.Add(ring); }
            else faults.Add("focus: the buttons have no focus adorner");
            await Task.Delay(400);
            int width = (int)Math.Ceiling(page.Bounds.Width), height = (int)Math.Ceiling(page.Bounds.Height);
            using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            bitmap.Render(page);
            bitmap.Save(Path.Combine(output, "00-components.png"));
            var pixels = new byte[width * height * 4];
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { bitmap.CopyPixels(new PixelRect(0, 0, width, height), handle.AddrOfPinnedObject(), pixels.Length, width * 4); }
            finally { handle.Free(); }
            foreach (var probe in ComponentGallery.Probes)
            {
                if (!cells.TryGetValue(probe.Cell, out var cell)) { faults.Add($"{probe.Cell}: not drawn"); continue; }
                var local = new Point(cell.At.X, double.IsNaN(cell.At.Y) ? cell.Element.Bounds.Height / 2 : cell.At.Y);
                if (cell.Element.TranslatePoint(local, page) is not { } at) { faults.Add($"{probe.Cell}: not on the page"); continue; }
                int x = (int)Math.Floor(at.X), y = (int)Math.Floor(at.Y);
                if (x < 0 || y < 0 || x >= width || y >= height) { faults.Add($"{probe.Cell}: outside the page"); continue; }
                var i = (y * width + x) * 4;
                byte b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
                if (!ComponentGallery.Near(r, g, b, probe.Expected, probe.Tolerance)) faults.Add($"{probe.Cell} ({probe.What}): #{r:X2}{g:X2}{b:X2}, {probe.Expected} expected");
            }
        }
        catch (Exception ex) { faults.Add(ex.GetType().Name + ": " + ex.Message); }
        finally { window.Close(); }
        check(faults.Count == 0, "composants : chaque état de chaque composant comme ses jetons le disent (00-components)", faults.Count > 0 ? string.Join("; ", faults) : $"{ComponentGallery.Probes.Count} états lus");
    }
}
