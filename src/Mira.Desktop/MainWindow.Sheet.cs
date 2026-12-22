using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// Réglages and Aide, one window over Mira (choice of ogsas, 2026-11-12): the app behind stays where it was, a still,
/// blurred picture of it under a wash, the window in the middle with its list on the left. Réglages | Aide at the top
/// of the list turns the window over at once, its pill sliding across (<see cref="Segmented"/>); Échap, the cross or a
/// click beside it closes it, back to the page under it (a title's page stays). Its search finds every setting, changed
/// right where it is found.
/// </summary>
public partial class MainWindow
{
    /// <summary>The side of the window shown: Réglages or Aide, open and not leaving.</summary>
    private bool SheetOpen => Shown(SettingsOverlay) || Shown(GuideOverlay);
    private static bool Shown(FrameworkElement overlay) => overlay.Visibility == Visibility.Visible && overlay.IsHitTestVisible;

    /// <summary>
    /// <paramref name="sheet"/> shown: from the other side at once, on the same picture; otherwise over a new picture of
    /// the app, fading in while the window rises a little. <paramref name="at"/>: there at once (back from the player).
    /// </summary>
    private void ShowSheet(FrameworkElement sheet, bool at = false)
    {
        var other = sheet == SettingsOverlay ? GuideOverlay : SettingsOverlay;
        if (Shown(sheet)) return;
        if (Shown(other))
        {
            // Réglages | Aide at its top: the pill slides over from where the other side's stood (one switch in each).
            var (from, to) = sheet == SettingsOverlay ? (GuideSwitch, SettingsSwitch) : (SettingsSwitch, GuideSwitch);
            var stood = from.Position;
            Motion.Show(sheet); Motion.Hide(other);
            to.SlideFrom(stood);
            return;
        }
        if (other.Visibility == Visibility.Visible) Motion.Hide(other);
        // Opened again while it fades: back on the picture it has, never one of itself fading.
        if (sheet.Visibility == Visibility.Visible && (sheet == SettingsOverlay ? SettingsBackdrop : GuideBackdrop).Source is not null) { Motion.Reveal(sheet, Motion.Normal, 0); return; }
        using (FrameProbe.Time("backdrop")) TakeBackdrop();
        if (at) { Motion.Show(sheet); return; }
        // Once the window is laid out and drawn: filled and measured, its first frame is long, and a fade started before it
        // was nearly over by the next one (interface audit, 2026-11-14).
        var window = sheet == SettingsOverlay ? SettingsSheet : GuideSheet;
        Motion.RevealDrawn(sheet, Motion.Normal, 0, () => RiseSheet(window));
    }
    /// <summary>The window rises into place as one picture: nothing inside it is drawn again meanwhile.</summary>
    private static void RiseSheet(Squircle window)
    {
        if (Motion.Reduced) return;
        var move = window.RenderTransform as TranslateTransform ?? new TranslateTransform(); window.RenderTransform = move;
        window.CacheMode = RenderCache.Picture;
        Motion.Animate(move, TranslateTransform.YProperty, 0, Motion.Slow, 14, Motion.Enter);
        _ = LetGoAsync();
        async Task LetGoAsync() { await Task.Delay(360); if (move.Y == 0) window.ClearValue(UIElement.CacheModeProperty); }
    }
    /// <summary>The window fades out as one picture, back to the page under it.</summary>
    private async Task HideSheetAsync(FrameworkElement overlay, Squircle window)
    {
        if (!Motion.Reduced && overlay.Visibility == Visibility.Visible) window.CacheMode = RenderCache.Picture;
        // The pages under it drawn again first, still hidden by its picture, then it fades: drawn in the fade's first
        // frame, they took it whole (interface audit, 2026-11-14: « Fermer les Réglages », 2 frames).
        await Motion.HideDrawnAsync(overlay, Motion.Quick, () =>
        {
            UncoverLibrary(overlay);
            foreach (var page in new UIElement[] { ShelfOverlay, DetailOverlay, TorLinkOverlay, DiscoverOverlay, PartyOverlay }) if (page.Clip is not null) page.Clip = null;
        });
        if (overlay.Visibility != Visibility.Visible) window.ClearValue(UIElement.CacheModeProperty);
    }
    /// <summary>The picture let go once neither side shows: it holds the library as it was.</summary>
    private void ForgetBackdrop()
    {
        if (SettingsOverlay.Visibility == Visibility.Visible || GuideOverlay.Visibility == Visibility.Visible) return;
        SettingsBackdrop.Source = GuideBackdrop.Source = null;
    }

    /// <summary>
    /// The still of the app under the window: what the screen shows of Mira, copied small (<see cref="SheetWindow.BackdropScale"/>),
    /// then blurred and dimmed (<see cref="SheetWindow.Soften"/>) and stretched back. Made once: a live blur would be drawn
    /// again at each frame of a scroll in the window. Copied from the screen, as Windows composed it (mpv's picture
    /// included), in a few milliseconds: WPF drawing the whole window again by itself (RenderTargetBitmap) held the
    /// interface 100 ms on a runner. Only while Mira is in front and whole on its screens: otherwise the screen holds
    /// something else there, and WPF draws it (no mpv picture then; a check's window, or one half off its screen).
    /// In high contrast, no picture.
    /// </summary>
    private void TakeBackdrop()
    {
        BitmapSource? picture = null; var how = "none";
        var handle = new WindowInteropHelper(this).Handle;
        if (!SystemParameters.HighContrast && Content is FrameworkElement root && root.ActualWidth >= 1 && root.ActualHeight >= 1
            && handle != IntPtr.Zero && ForegroundWindow() == handle && !IsIconic(handle))
        {
            try
            {
                var scale = SheetWindow.BackdropScale;
                int width = Math.Max(1, (int)Math.Ceiling(root.ActualWidth * scale)), height = Math.Max(1, (int)Math.Ceiling(root.ActualHeight * scale));
                var from = root.PointToScreen(new Point(0, 0)); var to = root.PointToScreen(new Point(root.ActualWidth, root.ActualHeight));
                int left = (int)Math.Round(from.X), top = (int)Math.Round(from.Y), right = (int)Math.Round(to.X), bottom = (int)Math.Round(to.Y);
                int screenLeft = GetSystemMetrics(76), screenTop = GetSystemMetrics(77), screenRight = screenLeft + GetSystemMetrics(78), screenBottom = screenTop + GetSystemMetrics(79);
                if (right > left && bottom > top && left >= screenLeft && top >= screenTop && right <= screenRight && bottom <= screenBottom
                    && CopyScreen(IntPtr.Zero, left, top, right - left, bottom - top, width, height) is { } pixels)
                { picture = Softened(pixels, width, height); how = "screen"; }
            }
            // Without its picture, the window still opens: the wash over the page.
            catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException) { picture = null; }
        }
        // Not in front, or partly off its screens: the window as Windows composed it all the same, asked of Windows.
        if (picture is null && !SystemParameters.HighContrast && handle != IntPtr.Zero && !IsIconic(handle) && ClientArea(handle, out var client)
            && client.Right > 0 && client.Bottom > 0 && Content is FrameworkElement whole && whole.ActualWidth >= 1 && whole.ActualHeight >= 1)
        {
            var scale = SheetWindow.BackdropScale;
            int width = Math.Max(1, (int)Math.Ceiling(whole.ActualWidth * scale)), height = Math.Max(1, (int)Math.Ceiling(whole.ActualHeight * scale));
            if (CopyScreen(handle, 0, 0, client.Right, client.Bottom, width, height) is { } pixels) { picture = Softened(pixels, width, height); how = $"window {client.Right}×{client.Bottom}"; }
        }
        // Last, WPF drawing it all again itself (long: a tenth of a second on a runner).
        if (picture is null && !SystemParameters.HighContrast && Content is FrameworkElement drawn && drawn.ActualWidth >= 1 && drawn.ActualHeight >= 1)
        {
            try
            {
                var scale = SheetWindow.BackdropScale;
                int width = Math.Max(1, (int)Math.Ceiling(drawn.ActualWidth * scale)), height = Math.Max(1, (int)Math.Ceiling(drawn.ActualHeight * scale));
                var target = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                target.Render(drawn);
                var pixels = new byte[width * height * 4];
                target.CopyPixels(pixels, width * 4, 0);
                picture = Softened(pixels, width, height); how = "drawn by WPF";
            }
            catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException) { picture = null; }
        }
        SettingsBackdrop.Source = GuideBackdrop.Source = picture;
        // Which of the three made it, for the frame probe (MIRA_FRAME_PROBE, the smoothness check): the last is long.
        FrameProbe.Mark("backdrop: " + how);
    }
    private static BitmapSource Softened(byte[] pixels, int width, int height)
    {
        SheetWindow.Soften(pixels, width, height);
        var picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        picture.Freeze();
        return picture;
    }
    /// <summary>
    /// The screen's pixels in this rectangle, shrunk to <paramref name="toWidth"/> × <paramref name="toHeight"/> (blue,
    /// green, red, then a byte to ignore). With a <paramref name="window"/>, its client area as Windows composed it
    /// (PrintWindow, whole content), wherever it is and whatever covers it.
    /// </summary>
    private static byte[]? CopyScreen(IntPtr window, int left, int top, int width, int height, int toWidth, int toHeight)
    {
        var screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) return null;
        IntPtr memory = IntPtr.Zero, bitmap = IntPtr.Zero, printed = IntPtr.Zero, printedBitmap = IntPtr.Zero, printedPrevious = IntPtr.Zero;
        try
        {
            var source = screen;
            if (window != IntPtr.Zero)
            {
                printed = CreateCompatibleDC(screen);
                printedBitmap = CreateCompatibleBitmap(screen, width, height);
                if (printed == IntPtr.Zero || printedBitmap == IntPtr.Zero) return null;
                printedPrevious = SelectObject(printed, printedBitmap);
                // PW_CLIENTONLY | PW_RENDERFULLCONTENT: what DWM composed, DirectX content included.
                if (!PrintWholeWindow(window, printed, 3)) return null;
                source = printed;
            }
            memory = CreateCompatibleDC(screen);
            // Top-down rows (a negative height), 32 bits a pixel: the order SheetWindow.Soften reads.
            var header = new BitmapHeader { Size = 40, Width = toWidth, Height = -toHeight, Planes = 1, BitCount = 32 };
            bitmap = CreateDIBSection(screen, ref header, 0, out var bits, IntPtr.Zero, 0);
            if (memory == IntPtr.Zero || bitmap == IntPtr.Zero || bits == IntPtr.Zero) return null;
            var previous = SelectObject(memory, bitmap);
            // Each pixel the mean of those it stands for: no shimmer from the text left out.
            SetStretchBltMode(memory, 4);
            SetBrushOrgEx(memory, 0, 0, IntPtr.Zero);
            var copied = StretchBlt(memory, 0, 0, toWidth, toHeight, source, left, top, width, height, 0x00CC0020);
            GdiFlush();
            SelectObject(memory, previous);
            if (!copied) return null;
            var pixels = new byte[toWidth * toHeight * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            return pixels;
        }
        finally
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memory != IntPtr.Zero) DeleteDC(memory);
            if (printedPrevious != IntPtr.Zero) SelectObject(printed, printedPrevious);
            if (printedBitmap != IntPtr.Zero) DeleteObject(printedBitmap);
            if (printed != IntPtr.Zero) DeleteDC(printed);
            _ = ReleaseDC(IntPtr.Zero, screen);
        }
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPixelsPerMeter, YPixelsPerMeter, ColoursUsed, ColoursImportant; }
    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")] private static extern IntPtr ForegroundWindow();
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    private readonly record struct ClientRect(int Left, int Top, int Right, int Bottom);
    [DllImport("user32.dll", EntryPoint = "GetClientRect")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool ClientArea(IntPtr window, out ClientRect rect);
    [DllImport("user32.dll", EntryPoint = "PrintWindow")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool PrintWholeWindow(IntPtr window, IntPtr context, uint flags);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr context, int width, int height);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr context);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr context);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr context, ref BitmapHeader header, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr context, IntPtr picture);
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(IntPtr picture);
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteDC(IntPtr context);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr context, int mode);
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetBrushOrgEx(IntPtr context, int x, int y, IntPtr previous);
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool StretchBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, int sourceWidth, int sourceHeight, uint operation);
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool GdiFlush();

    /// <summary>
    /// The pages under the window (a title's page, Téléchargements, a party) are no longer drawn while the window covers
    /// them whole with its picture, as the library is not (<see cref="UpdateLibraryCover"/>): a scroll in Réglages would
    /// draw them again at each frame. An empty clip leaves them laid out and as they were; gone as soon as it fades.
    /// </summary>
    private void UpdateSheetCover()
    {
        // A window going away covers no more, even while still nearly opaque (UncoverLibrary).
        var covered = (SettingsOverlay.IsVisible && SettingsOverlay != _leavingCover && SettingsOverlay.Opacity >= .995 && SettingsBackdrop.Source is not null)
            || (GuideOverlay.IsVisible && GuideOverlay != _leavingCover && GuideOverlay.Opacity >= .995 && GuideBackdrop.Source is not null);
        var clip = covered ? Geometry.Empty : null;
        foreach (var page in new UIElement[] { ShelfOverlay, DetailOverlay, TorLinkOverlay, DiscoverOverlay, PartyOverlay })
            if (!ReferenceEquals(page.Clip, clip)) page.Clip = clip;
    }

    // A click beside the window closes it: pressed and let go there (a list closing under the pointer is no close).
    private bool _scrimPressed;
    private void SheetScrim_MouseDown(object sender, MouseButtonEventArgs e) { _scrimPressed = true; e.Handled = true; }
    private void SheetScrim_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_scrimPressed) return;
        _scrimPressed = false; e.Handled = true;
        CloseSheet();
    }
    private void CloseSheet()
    {
        if (Shown(GuideOverlay)) _ = CloseGuideAsync();
        else if (Shown(SettingsOverlay)) _ = CloseSettingsAnimatedAsync();
    }
    private void CloseSettings_Click(object sender, RoutedEventArgs e) => _ = CloseSettingsAnimatedAsync();
    private void SheetToHelp_Click(object sender, RoutedEventArgs e) { if (!Shown(GuideOverlay)) OpenGuide(); }
    private void SheetToSettings_Click(object sender, RoutedEventArgs e)
    {
        if (Shown(SettingsOverlay)) return;
        var tab = _settingsTab;
        Settings_Click(sender, e);
        if (tab != SettingsList.First) SelectSettingsTab(tab, animate: false);
    }
    /// <summary>Ctrl+F in the window: its own search, not the library's.</summary>
    private bool FocusSheetSearch()
    {
        var box = Shown(GuideOverlay) ? GuideSearchBox : Shown(SettingsOverlay) ? SettingsSearchBox : null;
        if (box is null) return false;
        box.Focus(); box.SelectAll(); return true;
    }
    /// <summary>Échap in a search with something typed: the search goes first, then the window.</summary>
    private bool ClearSheetSearch()
    {
        if (Shown(GuideOverlay) && GuideSearchBox.Text.Length > 0) { GuideSearchBox.Clear(); GuideSearchBox.Focus(); return true; }
        if (Shown(SettingsOverlay) && SettingsSearchBox.Text.Length > 0) { SettingsSearchBox.Clear(); SettingsSearchBox.Focus(); return true; }
        return false;
    }
    /// <summary>Entrée opens what was found first; ↓ goes to it.</summary>
    private void SheetSearch_KeyDown(object sender, KeyEventArgs e)
    {
        var settings = sender == SettingsSearchBox;
        if (e.Key == Key.Enter) { e.Handled = true; if (settings) OpenFirstSetting(); else OpenFirstTopic(); }
        else if (e.Key == Key.Down)
        {
            e.Handled = true;
            if (settings) SettingsPage.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            else GuideNavigation.Children.OfType<Button>().FirstOrDefault(x => x.Visibility == Visibility.Visible)?.Focus();
        }
    }

    /// <summary>
    /// A button of the window's list: its icon, its name, and at the right the arrow of a page that opens in the browser.
    /// Read by its name.
    /// </summary>
    private static void DrawSheetNav(Button button, string icon, bool outside = false)
    {
        if (button.Content is not string label) return;
        var row = new DockPanel { LastChildFill = true };
        if (outside) { var arrow = new Icon { Kind = "external", Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(arrow, Dock.Right); row.Children.Add(arrow); }
        var glyph = new Icon { Kind = icon, Width = 18, Height = 18, Margin = new Thickness(0, 0, 12, 0) }; DockPanel.SetDock(glyph, Dock.Left); row.Children.Add(glyph);
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Content = row; AutomationProperties.SetName(button, label);
    }
    /// <summary>The window's list: the page shown lit (as the rail's), the others quiet.</summary>
    private static void LightSheetNav(IEnumerable<Button> list, string? shown)
    {
        foreach (var button in list)
        {
            var active = shown is not null && button.Tag?.ToString() == shown;
            button.Background = active ? Palette.Get("Text") : Brushes.Transparent;
            button.Foreground = Palette.Get(active ? "OnAccent" : "TextBody");
        }
    }
    /// <summary>
    /// The page shown whole in its list, a little room around it: one of the last ones (« Security ») was left half under
    /// the list's foot in a small window (interface audit, 2026-11-14). Once laid out: its row may only just have come.
    /// </summary>
    private static void BringSheetNavIntoView(Button? lit) =>
        lit?.Dispatcher.BeginInvoke(() => { if (lit.IsVisible) lit.BringIntoView(new Rect(0, -10, lit.ActualWidth, lit.ActualHeight + 20)); }, DispatcherPriority.Loaded);
    private void BringNavIntoView() => BringSheetNavIntoView(SettingsTabs.First(x => x.Tag == _settingsTab).Nav);

    // The search of Réglages: every section's settings at once, those found kept where they are (their switches and
    // lists work there), the rest folded away. Rows Mira shows or hides by itself (an administrator's) keep doing so:
    // folding sets their height, never their visibility.
    private string _settingsTab = SettingsList.First;
    private bool _settingsSearching;
    private readonly Dictionary<FrameworkElement, (object Margin, double MaxHeight, KeyboardNavigationMode Tab)> _folded = [];
    private readonly Dictionary<StackPanel, Button> _settingsCrumbs = [];
    private readonly Dictionary<Expander, bool> _searchOpened = [];
    /// <summary>A setting as the search finds it: a line of a card, a fold, or a card on its own; never a heading or a note.</summary>
    private static bool SettingRow(FrameworkElement row) => row is ISettingRow or Border or Squircle;

    private void SettingsSearch_Changed(object sender, TextChangedEventArgs e)
    {
        var query = SettingsSearchBox.Text;
        SettingsSearchPlaceholder.Visibility = SettingsSearchKeys.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        SettingsSearchClear.Visibility = query.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (query.Trim().Length == 0) EndSettingsSearch(); else SearchSettings(query.Trim());
    }
    private void SettingsSearchClear_Click(object sender, RoutedEventArgs e) { SettingsSearchBox.Clear(); SettingsSearchBox.Focus(); }

    /// <summary>
    /// Every page's lines that answer, each page under where it is (« Server › Security », which opens it); a page whole
    /// only when its own name was typed and none of its lines answers.
    /// </summary>
    private void SearchSettings(string query)
    {
        if (!_settingsSearching) { _settingsSearching = true; ShowSettingsList(); if (PrivacySettings.Children.Count == 0) ShowPrivacy(); if (DiscordPage.Children.Count == 0) ShowDiscordSettings(); if (AnimePage.Children.Count == 0) ShowAnimePage(again: false); _ = FindFamilyAsync(); }
        WatchViewers(false);
        SettingsUnanswered.Visibility = Visibility.Collapsed; ShowSettingsAction();
        var total = 0;
        foreach (var (tag, panel, nav) in SettingsTabs)
        {
            var count = 0;
            // What the server keeps cannot be changed while it doesn't answer: not found either.
            if (nav.Visibility == Visibility.Visible && !(NotAnswering && SettingsList.NeedsServer(tag)))
            {
                var rows = panel.Children.OfType<FrameworkElement>().ToList();
                count = rows.Sum(x => SearchRow(x, false, query));
                if (count == 0 && SettingsList.Names(tag, query)) count = rows.Sum(x => SearchRow(x, true, query));
            }
            panel.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            panel.BeginAnimation(OpacityProperty, null); panel.Opacity = 1;
            var crumb = SettingsCrumb(panel, tag);
            crumb.Visibility = panel.Visibility;
            crumb.Margin = new Thickness(-8, total == 0 ? 0 : 12, 0, 6);
            total += count;
        }
        SettingsSectionTitle.Text = total == 0 ? L("Aucun résultat", "No results") : Lang.Count(total, "résultat", "résultats", "result", "results");
        DescribeSettings("");
        SettingsNothing.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (total == 0) { SettingsNothingTitle.Text = SettingsList.Nothing(query); SettingsNothingAbout.Text = SettingsList.NothingAbout; }
        SettingsScroll.ScrollToTop();
    }
    /// <summary>« Famille » is drawn from Jellyfin once opened: read for the search too, which then looks again (« password » found nothing there: Dell, 2026-12-22).</summary>
    private async Task FindFamilyAsync()
    {
        if (NotAnswering || FamilySettings.Children.Count > 0 || FamilySettingsNav.Visibility != Visibility.Visible) return;
        await ShowFamilySettingsAsync();
        if (_settingsSearching && SettingsSearchBox.Text.Trim() is { Length: > 0 } query) SearchSettings(query);
    }
    /// <summary>
    /// The settings found in one row of a page, the rest of it folded: a card's lines one by one, a fold by its own
    /// name, or else opened on the lines inside that match, or else by its other words (« amplifier » opens « Picture and
    /// sound » on that line; « gpu », which none of its lines says, finds it closed).
    /// </summary>
    private int SearchRow(FrameworkElement row, bool whole, string query, bool inside = false)
    {
        if (row.Visibility != Visibility.Visible) return 0;
        if (row is SettingGroup group)
        {
            var count = 0; var shown = false;
            foreach (var line in group.Rows)
            {
                // A note or what a press said stays with the line above it, never found on its own.
                if (SettingGroup.GetJoined(line) && line is not ISettingRow) { Fold(line, !shown); continue; }
                var here = SearchRow(line, whole, query, inside); shown = here > 0; count += here;
            }
            return count;
        }
        // A row held by another that shows or hides it (« Family and friends » of « Away from home », the friends' lines).
        if (row is Border { Child: SettingGroup or ISettingRow } holder)
        {
            var held = SearchRow((FrameworkElement)holder.Child, whole, query, inside);
            Fold(row, held == 0); return held;
        }
        if (row is SettingFold fold)
        {
            var parts = fold.Content is Panel panel ? panel.Children.OfType<FrameworkElement>().Where(x => !SettingGroup.IsHeading(x)).ToList() : [];
            var named = whole || SheetWindow.Matches(fold.Title, query);
            var found = named ? 0 : parts.Sum(x => SearchRow(x, false, query, inside: true));
            if (SettingsList.FoundWhole(named, found, () => Found(Words(fold), query)))
            {
                foreach (var part in parts) Unfold(part);
                if (_searchOpened.Remove(fold, out var open)) fold.IsExpanded = open;
                Fold(fold, false); return 1;
            }
            Fold(fold, found == 0);
            if (found > 0 && !_searchOpened.ContainsKey(fold)) { _searchOpened[fold] = fold.IsExpanded; fold.IsExpanded = true; }
            return found;
        }
        // A note inside a fold is no setting: only what one can press or fill there is found (« password » opened « Connected
        // devices » on its note alone: Dell, 2026-12-22).
        // A button on its own at a page's end is one: « Sign out… ».
        var hit = (SettingRow(row) || row is Button) && (whole || Found(Words(row, controls: inside && row is not ISettingRow), query));
        Fold(row, !hit); return hit ? 1 : 0;
        void Unfold(FrameworkElement part)
        {
            Fold(part, false);
            foreach (var child in part is Border { Child: SettingGroup or ISettingRow } held ? [(FrameworkElement)held.Child] : part is SettingGroup rows ? rows.Rows : part is SettingFold { Content: Panel body } ? body.Children.OfType<FrameworkElement>() : []) Unfold(child);
        }
    }
    /// <summary>The first setting that shows, from the top: a card's lines in their order, inside an open fold too.</summary>
    /// <param name="reached">Only one the keyboard can go on: a line that only says something (« MyAnimeList », nothing to connect yet) is passed over.</param>
    private FrameworkElement? FirstSetting(IEnumerable<FrameworkElement> rows, bool reached)
    {
        foreach (var row in rows.Where(x => x.Visibility == Visibility.Visible && !_folded.ContainsKey(x)))
        {
            if (row is SettingGroup group) { if (FirstSetting(group.Rows, reached) is { } inner) return inner; continue; }
            if (row is Border { Child: SettingGroup or ISettingRow } holder) { if (FirstSetting([(FrameworkElement)holder.Child], reached) is { } held) return held; continue; }
            if (row is SettingFold fold && _searchOpened.ContainsKey(fold) && fold.Content is Panel inside && FirstSetting(inside.Children.OfType<FrameworkElement>(), reached) is { } found) return found;
            if ((SettingRow(row) || row is Button) && (!reached || Reached(row))) return row;
        }
        return null;
        static bool Reached(DependencyObject part) => part is Control { Focusable: true, IsTabStop: true, IsEnabled: true, IsVisible: true }
            || Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(part)).Any(x => Reached(VisualTreeHelper.GetChild(part, x)));
    }
    /// <summary>Back to the section open before the search, everything as it was.</summary>
    private void EndSettingsSearch()
    {
        if (!_settingsSearching) return;
        _settingsSearching = false;
        foreach (var element in _folded.Keys.ToList()) Fold(element, false);
        foreach (var (expander, open) in _searchOpened) expander.IsExpanded = open;
        _searchOpened.Clear();
        foreach (var crumb in _settingsCrumbs.Values) crumb.Visibility = Visibility.Collapsed;
        SettingsNothing.Visibility = Visibility.Collapsed;
        SelectSettingsTab(_settingsTab, animate: false);
        SettingsServerChanged();
    }
    /// <summary>Entrée in the search: the first setting found, in its own section, with the keyboard on it.</summary>
    private void OpenFirstSetting()
    {
        if (!_settingsSearching) { SettingsPage.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); return; }
        SettingsPage.UpdateLayout();
        foreach (var (tag, panel, nav) in SettingsTabs)
        {
            if (panel.Visibility != Visibility.Visible) continue;
            var rows = panel.Children.OfType<FrameworkElement>().ToList();
            var row = FirstSetting(rows, reached: true) ?? FirstSetting(rows, reached: false);
            _settingsTab = tag;
            SettingsSearchBox.Clear();
            if (row is null) return;
            // A line inside a fold: the fold open on it, once the search has put its own back.
            Find();
            _ = Dispatcher.BeginInvoke(() =>
            {
                // Again: Jellyfin's answer may have drawn the page once more meanwhile (a server beside it, on the Dell, 2026-12-22).
                Find(); row.BringIntoView();
                // Nothing to press on the line: on its page in the list, never on another setting, which a second Entrée would press.
                if (!(row is Button button ? button.Focus() : row.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)))) nav.Focus();
            }, DispatcherPriority.Loaded);
            return;
            // A page drawn again as it opens (« Anime lists ») has other lines by now: the same one, by its name.
            void Find()
            {
                if (!Within(row) && row is ISettingRow { Title: { Length: > 0 } title }) row = SettingNamed(panel, title) ?? row;
                for (DependencyObject? up = LogicalTreeHelper.GetParent(row); up is not null; up = LogicalTreeHelper.GetParent(up)) if (up is SettingFold fold) fold.IsExpanded = true;
            }
            bool Within(DependencyObject? at) { for (; at is not null; at = LogicalTreeHelper.GetParent(at)) if (ReferenceEquals(at, panel)) return true; return false; }
        }
    }
    /// <summary>The setting of <paramref name="page"/> named so, inside a fold too, laid out yet or not.</summary>
    private static FrameworkElement? SettingNamed(DependencyObject page, string title)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(page).OfType<FrameworkElement>())
            if ((child is ISettingRow row && row.Title == title ? child : SettingNamed(child, title)) is { } found) return found;
        return null;
    }
    /// <summary>Where a page is, above what the search found in it: made once, it opens the page.</summary>
    private Button SettingsCrumb(StackPanel panel, string tag)
    {
        if (!_settingsCrumbs.TryGetValue(panel, out var crumb))
        {
            crumb = new Button { Style = (Style)FindResource("Quiet"), Padding = new Thickness(10, 4, 8, 4), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
            AutomationProperties.SetHeadingLevel(crumb, AutomationHeadingLevel.Level2);
            crumb.Click += (_, _) => SelectSettingsTab(tag);
            SettingsPage.Children.Insert(SettingsPage.Children.IndexOf(panel), crumb);
            _settingsCrumbs[panel] = crumb;
        }
        var path = SettingsList.Path(tag, HasSettings);
        if (AutomationProperties.GetName(crumb) == path) return crumb;
        AutomationProperties.SetName(crumb, path);
        crumb.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { new TextBlock { Text = path, FontSize = 13, FontWeight = FontWeights.SemiBold }, new Icon { Kind = "down", Width = 11, Height = 11, Margin = new Thickness(6, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(.5, .5), RenderTransform = new RotateTransform(-90) } },
        };
        return crumb;
    }
    /// <summary>Folded away by a search (no height, out of the Tab order), or back as it was.</summary>
    private void Fold(FrameworkElement element, bool fold)
    {
        if (fold)
        {
            if (_folded.ContainsKey(element)) return;
            _folded[element] = (element.ReadLocalValue(MarginProperty), element.MaxHeight, KeyboardNavigation.GetTabNavigation(element));
            element.Margin = new Thickness(0); element.MaxHeight = 0; KeyboardNavigation.SetTabNavigation(element, KeyboardNavigationMode.None);
            return;
        }
        if (!_folded.Remove(element, out var was)) return;
        if (was.Margin == DependencyProperty.UnsetValue) element.ClearValue(MarginProperty); else element.Margin = (Thickness)was.Margin;
        element.MaxHeight = was.MaxHeight; KeyboardNavigation.SetTabNavigation(element, was.Tab);
    }
    /// <summary>
    /// The foot of the window's left column goes while the list of sections above it does not fit, and comes back once
    /// it does (<see cref="SheetWindow.FootShown"/>): « Report a problem » and « Downloads » show without scrolling in a
    /// short window.
    /// </summary>
    private static void KeepFootOut(ScrollViewer list, FrameworkElement foot)
    {
        var room = 0d;
        list.ScrollChanged += (_, e) =>
        {
            if (e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0) return;
            var shown = foot.Visibility == Visibility.Visible;
            if (shown && foot.ActualHeight > 0) room = foot.ActualHeight + foot.Margin.Top + foot.Margin.Bottom;
            var keep = SheetWindow.FootShown(shown, list.ExtentHeight, list.ViewportHeight, room);
            if (keep != shown) foot.Visibility = keep ? Visibility.Visible : Visibility.Collapsed;
        };
    }
    /// <summary>
    /// What a row says, as a screen reader reads it: its name (its first text, headers, the names and words of its
    /// controls) and its details (its other texts, the explanations), told apart for <see cref="SheetWindow.Matches(string, string, string)"/>.
    /// </summary>
    /// <param name="controls">Only its controls are read, never its texts.</param>
    private static (string Name, string Details) Words(DependencyObject root, bool controls = false)
    {
        StringBuilder name = new(), details = new();
        var titled = false;
        void Read(object node, bool texts)
        {
            switch (node)
            {
                // A line tells its own words, its hidden ones too, then those of what it holds; a fold, only its line's.
                case ISettingRow line:
                    name.Append(line.Title).Append(' ').Append(line.SearchWords).Append(' '); details.Append(line.About).Append(' ').Append(line.State).Append(' '); titled = true;
                    if (line is SettingFold { Extra: { } extra }) Read(extra, true);
                    if (line is not SettingLine full) return;
                    if (full.Control is { } control) Read(control, true);
                    if (full.More is { } more) Read(more, true);
                    return;
                case TextBlock when !texts: return;
                case TextBlock block: (titled ? details : name).Append(block.Text).Append(' '); titled = true; return; // Its runs (Run, then the run's text) are its own text again: never read twice, never as the name.
                case string text: name.Append(text).Append(' '); return;
                case HeaderedContentControl { Header: string header }: name.Append(header).Append(' '); break;
            }
            if (node is not DependencyObject element) return;
            if (AutomationProperties.GetName(element) is { Length: > 0 } said) name.Append(said).Append(' ');
            foreach (var child in LogicalTreeHelper.GetChildren(element)) Read(child, texts || element is System.Windows.Controls.Primitives.ButtonBase);
        }
        Read(root, !controls);
        return (name.ToString(), details.ToString());
    }
    private static bool Found((string Name, string Details) words, string query) => SheetWindow.Matches(words.Name, words.Details, query);
}
