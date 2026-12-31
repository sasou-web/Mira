using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Animation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>Small builders for the interface, written in code like the Windows app's dynamic parts.</summary>
public static class Ui
{
    /// <summary>Mira's radii, the names and values of Windows' Cinema.xaml (tests/fixtures/design-tokens.json): a field or a key,
    /// a button, a card or a poster, a menu, a popover, a sheet or a window. First, so every other field may use them.</summary>
    public static readonly CornerRadius RadiusSmall = new(6), RadiusControl = new(10), RadiusCard = new(12), RadiusMenu = new(14), RadiusPopover = new(16), RadiusSheet = new(20);
    /// <summary>The two shadows of Windows' Cinema.xaml (tests/fixtures/design-tokens.json): a popover's, under what floats over
    /// the page (the filters, the mini player), and a pill's, under a badge over a picture.</summary>
    public static readonly BoxShadows ShadowPopover = BoxShadows.Parse("0 7 28 0 #99000000"), ShadowPill = BoxShadows.Parse("0 1.5 8 0 #73000000");
    /// <summary>Under the letters of text laid over a picture (a film page's right column, 2026-12-10), as Windows' ShadowText: 1 down, 3 of blur, black at 60 %.</summary>
    public static DropShadowEffect ShadowText => new() { OffsetX = 0, OffsetY = 1, BlurRadius = 3, Color = Colors.Black, Opacity = .6 };
    public static readonly IBrush Muted = Brush("#A3A3A3"), Faint = Brush("#8C8C8C"), Ink = Brush("#F5F5F5"), Raised = Brush("#1C1C1C"), TextTertiary = Brush("#B9B9B9");
    /// <summary>Glyphs beside a field (the search magnifier), as Windows' Dim: never text, under 4.5:1.</summary>
    public static readonly IBrush Dim = Brush("#757575");
    /// <summary>The glyph of a poster without artwork, as on Windows (MediaCard): decorative, never text.</summary>
    public static readonly IBrush Glyph = Brush("#505050");
    /// <summary>States, as Windows' palette: a line that went well, one that warns (« Hors connexion »), an error.</summary>
    public static readonly IBrush Success = Brush("#86C6A2"), Warning = Brush("#D5B787"), WarningText = Brush("#E9DCC3"), Danger = Brush("#F3AD99");
    /// <summary>The states' washes and edges, Windows' values (Themes/Cinema.xaml): a badge, a band, a button that sends something away.</summary>
    public static readonly IBrush SuccessSurface = Brush("#1F86C6A2"), SuccessLine = Brush("#5986C6A2"), WarningSurface = Brush("#F21C1A16"), WarningLine = Brush("#4D8C7650"),
        DangerSurface = Brush("#1FF3AD99"), DangerLine = Brush("#59F3AD99");
    public static SolidColorBrush Brush(string color) => new(Color.Parse(color));
    /// <summary>
    /// macOS's « Increase contrast », as Windows' high contrast: secondary text as bright as the rest (Muted #E5E5E5,
    /// Faint #D6D6D6), and the edges of cards and menus at 3:1 on black (#666666, the fields' edge). The rest keeps
    /// Mira's dark palette. Read once, when Mira starts, before the first page takes its colours (the brushes are
    /// shared: App.axaml's and Ui's change together).
    /// </summary>
    public static bool FollowContrast(IResourceDictionary resources)
    {
        if (!Services.MacMotion.IncreasedContrast) return false;
        void Set(string key, IBrush? brush, string color)
        {
            if (resources.TryGetValue(key, out var found) && found is SolidColorBrush shared) shared.Color = Color.Parse(color);
            if (brush is SolidColorBrush own) own.Color = Color.Parse(color);
        }
        Set("Muted", Muted, "#E5E5E5"); Set("Faint", Faint, "#D6D6D6");
        Set("Line", null, "#666666"); Set("MenuLine", MenuLine, "#666666"); Set("Rule", Rule, "#4D4D4D");
        return true;
    }
    /// <summary>
    /// The menus, « Écrin » as on Windows (Themes/Cinema.xaml; mockup A chosen by ogsas on 2026-11-14): their window
    /// (Surface, its edge Line), a row raised (Raised) or pressed (Raised2), the edge of a chosen cell (LineStrong), the lines
    /// between their parts (Rule), the sunk track of a slider of choices or of « − 0.0 s + » (Inset), the body and
    /// secondary inks of their rows.
    /// </summary>
    public static readonly IBrush Surface = Brush("#111111"), MenuLine = Brush("#2A2A2A"), Raised2 = Brush("#242424"), LineStrong = Brush("#3F3F3F"),
        Rule = Brush("#222222"), Black = Brush("#000000"), Inset = Brush("#0A0A0A"), TextBody = Brush("#E0E0E0"), TextSecondary = Brush("#C7C7C7");
    /// <summary>The track of a progress line under its white fill, as on Windows: dark over artwork and video, a light wash on a page.</summary>
    public static readonly IBrush ProgressTrack = Brush("#8C000000"), ProgressTrackPage = Brush("#38FFFFFF");
    /// <summary>
    /// The rest of Windows' palette (Themes/Cinema.xaml, tests/fixtures/design-tokens.json), by the same names: a line, the
    /// accent and its ink, a field, the pill of a segmented switch; the see-through layers (lines and washes of white over
    /// a picture, menus, messages, pills, sheets and their veils).
    /// </summary>
    public static readonly IBrush Line = MenuLine, Accent = Ink, OnAccent = Brush("#121212"), Field = Brush("#121212"), TrackPill = Brush("#363636"),
        Hairline = Brush("#30FFFFFF"), HairlineStrong = Brush("#5CFFFFFF"), Wash = Brush("#24FFFFFF"), Menu = Brush("#F5151515"),
        Pill = Brush("#E0161616"), Sheet = Brush("#F0111111"), Scrim = Brush("#F4000000"), SheetScrim = Brush("#80000000"), SheetSide = Brush("#0C0C0C"), SheetRow = Brush("#181818");
    /// <summary>When the wheel or the trackpad last scrolled (Environment.TickCount64), set by the window for every event, momentum included.</summary>
    public static long ScrolledAt { get; set; } = long.MinValue / 2;
    /// <summary>The page is scrolling under the pointer: what is under it changes without the pointer moving.</summary>
    public static bool Scrolling => Environment.TickCount64 - ScrolledAt < 250;

    public static TextBlock Text(string text, double size = 14, FontWeight weight = FontWeight.Normal, IBrush? color = null, string? classes = null)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap };
        if (color is not null) block.Foreground = color;
        if (classes is not null) block.Classes.AddRange(classes.Split(' '));
        return block;
    }
    /// <summary>A page's or a section's title, which VoiceOver lists among the headings (level 1 for the page).</summary>
    public static TextBlock Heading(string text, double size, int level, FontWeight weight = FontWeight.Bold)
    {
        var block = Text(text, size, weight);
        Avalonia.Automation.AutomationProperties.SetHeadingLevel(block, level);
        return block;
    }
    /// <summary>A row's or a group's title, as Windows draws them: large, light and quieter than the titles of the cards under it.</summary>
    public static TextBlock SectionTitle(string text)
    {
        var block = new TextBlock { Text = text, FontSize = 24, FontWeight = FontWeight.Normal, Foreground = TextTertiary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Avalonia.Automation.AutomationProperties.SetHeadingLevel(block, 2);
        return block;
    }
    public static StackPanel Stack(Orientation orientation, double spacing, params Control[] children)
    {
        var panel = new StackPanel { Orientation = orientation, Spacing = spacing };
        panel.Children.AddRange(children);
        return panel;
    }
    public static StackPanel Row(double spacing, params Control[] children) => Stack(Orientation.Horizontal, spacing, children);
    public static StackPanel Column(double spacing, params Control[] children) => Stack(Orientation.Vertical, spacing, children);

    /// <summary>A button with an icon and a label (« Lecture », « Plus d’infos »…).</summary>
    /// <summary>
    /// Under a grid whose next titles did not come, as Windows' MoreError: « More titles couldn't be loaded. » and a quiet
    /// « Try again » (reached with Tab), hidden until the grid says so.
    /// </summary>
    public static StackPanel MoreFailed(Action retry)
    {
        var again = new Button { Content = L("Réessayer", "Try again"), Classes = { "quiet" }, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
        again.Click += (_, _) => retry();
        return new StackPanel
        {
            IsVisible = false, Margin = new Thickness(0, 16, 0, 20), HorizontalAlignment = HorizontalAlignment.Center, Classes = { "more-failed" },
            Children = { new TextBlock { Text = L("La suite n’a pas pu être chargée.", "More titles couldn’t be loaded."), Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center }, again }
        };
    }
    public static Button Action(string label, string? icon, string classes, Action click)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 };
        if (icon is not null) content.Children.Add(new Icon(icon, 18) { VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = content };
        button.Classes.AddRange(classes.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        button.Click += (_, _) => click();
        Avalonia.Automation.AutomationProperties.SetName(button, label);
        return button;
    }
    /// <summary>
    /// A button showing only an icon: its tooltip, and the name VoiceOver reads (a tooltip is not read). A shortcut after
    /// « · » in the tooltip (« Rechercher · ⌘F ») becomes the button's help, read after a pause.
    /// </summary>
    public static Button IconButton(string icon, string tip, Action click, string classes = "icon", double size = 22, string? name = null)
    {
        var button = new Button { Content = new Icon(icon, size) };
        button.Classes.AddRange(classes.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        ToolTip.SetTip(button, tip);
        var parts = tip.Split(" · ", 2);
        Avalonia.Automation.AutomationProperties.SetName(button, name ?? parts[0]);
        if (parts.Length > 1) Avalonia.Automation.AutomationProperties.SetHelpText(button, parts[1]);
        button.Click += (_, _) => click();
        return button;
    }
    /// <summary>
    /// A menu's line as on Windows (MenuAction): its glyph (IconPaths, 16 px), then its label; without
    /// <paramref name="action"/>, a line that only says something (greyed).
    /// </summary>
    /// <param name="ticked">On already: a tick at its end.</param>
    public static MenuItem Entry(string label, string? icon, Action? action, bool ticked = false)
    {
        var entry = new MenuItem { Header = label, IsEnabled = action is not null };
        Avalonia.Automation.AutomationProperties.SetName(entry, label);
        if (ticked)
        {
            var tick = new Icon("check", 15) { Foreground = Ink, Margin = new Thickness(20, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(tick, Dock.Right);
            entry.Classes.Add("ticked"); entry.Header = new DockPanel { Children = { tick, new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center } } };
        }
        if (icon is not null) entry.Icon = new Icon(icon, 17) { Foreground = TextSecondary };
        if (action is not null) entry.Click += (_, _) => action();
        return entry;
    }
    /// <summary>What a menu is about, at its head: quieter, neither pressed nor reached by the arrows (a separator with words, to Avalonia).</summary>
    public static Separator MenuHeading(string text) => MenuPlate(() => new TextBlock { Text = text, FontSize = 12, Foreground = Muted, Margin = new Thickness(12, 8, 16, 8) }, text);
    /// <summary>Something a menu shows and does not do, said by VoiceOver as <paramref name="said"/>: neither pressed nor reached by the arrows.</summary>
    public static Separator MenuPlate(Func<Control> content, string said)
    {
        var plate = new Separator { Height = double.NaN, Margin = default, Background = Brushes.Transparent, Template = new Avalonia.Controls.Templates.FuncControlTemplate<Separator>((_, _) => content()) };
        Avalonia.Automation.AutomationProperties.SetName(plate, said);
        return plate;
    }
    /// <summary>
    /// <paramref name="control"/>'s right-click menu, made as it opens: what it offers (rights read after the control was drawn,
    /// a copy on this Mac, a mark changed) is as it is then. No line: no menu.
    /// </summary>
    public static void MenuOn(Control control, Func<ContextMenu?> make)
    {
        var menu = new ContextMenu();
        menu.Opening += (_, e) =>
        {
            menu.Items.Clear();
            if (make() is { } fresh) { var entries = fresh.Items.ToList(); fresh.Items.Clear(); foreach (var entry in entries) menu.Items.Add(entry); }
            e.Cancel = menu.Items.Count == 0;
        };
        control.ContextMenu = menu;
    }
    /// <summary>A button's menu, opened under it from its left edge (not where the pointer happens to be).</summary>
    /// <param name="fromEnd">Its right edge on the button's: a button at the right end of a row (a ⋯) would send it out of the window.</param>
    public static void OpenUnder(ContextMenu menu, Control button, bool fromEnd = false)
    {
        menu.PlacementTarget = button; menu.Placement = fromEnd ? PlacementMode.BottomEdgeAlignedRight : PlacementMode.BottomEdgeAlignedLeft; menu.VerticalOffset = 6;
        menu.Open(button);
    }
    /// <summary>A small rounded tag (« 2025 », « 1 h 58 », « ★ 8.1 »).</summary>
    /// <summary>A fact over the banner (year, episode, length, genre), rounded as the buttons beside it.</summary>
    public static Border Tag(string text) => new()
    {
        // As Windows' (MainWindow.AddPill): a grey wash over the picture, the buttons' radius, 11 SemiBold in TextBody.
        Background = Brush("#3D555555"), CornerRadius = Ui.RadiusControl, Padding = new Thickness(10, 6),
        Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = TextBody }
    };

    /// <summary>
    /// Loads <paramref name="load"/>'s image into <paramref name="image"/> once it first comes into view. Avalonia works out
    /// where each card waiting for it lies at every layout pass (each frame of a scroll): a card listens only until its
    /// image is asked, and only while its page shows (a page kept hidden behind another one waits). An image that did not
    /// come (Jellyfin away a moment, the Mac waking up) is asked once more a few seconds later, then each time Jellyfin
    /// answers a page (<see cref="RetryMissedImages"/>) and each time its own page shows: never in a loop, and never left
    /// blurred until Mira is opened again (M1-2).
    /// </summary>
    public static void LoadWhenVisible(Control host, Image image, Func<Task<Bitmap?>> load)
    {
        var started = false; var listening = false; var shown = false; var retried = false; var missed = false;
        void Seen(object? sender, EffectiveViewportChangedEventArgs e)
        {
            if (started || e.EffectiveViewport.Width <= 0 || e.EffectiveViewport.Height <= 0 || !e.EffectiveViewport.Intersects(new Rect(host.Bounds.Size))) return;
            started = true; Listen(false);
            _ = SetAsync();
        }
        void Listen(bool on)
        {
            if (on && started || on == listening) return;
            listening = on;
            if (on) host.EffectiveViewportChanged += Seen; else host.EffectiveViewportChanged -= Seen;
        }
        async Task SetAsync()
        {
            var loading = load();
            // Already in memory (a page come back to): there at once, as on Windows; fetched: it fades in over its placeholder.
            if (loading.IsCompletedSuccessfully) image.Transitions = null;
            var bitmap = await loading;
            if (bitmap is null)
            {
                // Listened to again when the page shows next; meanwhile one more try, if the card still shows then.
                started = false; Missed(true);
                if (!retried) { retried = true; DispatcherTimer.RunOnce(() => { if (shown && !started) { started = true; Listen(false); _ = SetAsync(); } }, TimeSpan.FromSeconds(5)); }
                return;
            }
            Missed(false);
            image.Source = bitmap; image.Opacity = 1;
        }
        // Waiting for Jellyfin to answer again, only while its page shows (it is asked again anyway as the page comes back).
        void Missed(bool on) { on &= shown; if (on == missed) return; missed = on; if (on) MissedImages += Again; else MissedImages -= Again; }
        void Again() { if (!shown || started) return; started = true; Listen(false); _ = SetAsync(); }
        image.Opacity = 0;
        image.Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(Motion.Normal) }];
        Page.WhileShown(host, on => { shown = on; if (on) retried = false; else Missed(false); Listen(on); });
    }
    /// <summary>
    /// An animation without an end, until <paramref name="until"/>. Avalonia plays it, but hands back a failed task (« Looping
    /// animations must not use the Run method »): read here, or each one is written in errors.log, whose real lines an
    /// exported report then lacks.
    /// </summary>
    public static void Loop(Animation animation, Animatable target, CancellationToken until) =>
        _ = animation.RunAsync(target, until).ContinueWith(run => _ = run.Exception, TaskScheduler.Default);
    private static event Action? MissedImages;
    /// <summary>Jellyfin answers again: the pictures on screen that did not come are asked once more, as Windows' RetryMissedArtwork.</summary>
    public static void RetryMissedImages() => MissedImages?.Invoke();

    /// <summary>
    /// <paramref name="panel"/>'s children made <paramref name="wanted"/>, touching as little as it can: nothing when they
    /// already are, only those that changed when the others keep their places (a title watched, its progress), all of
    /// them otherwise. A child taken out and put back is styled again by Avalonia, as a new one is made.
    /// </summary>
    public static void Place(Panel panel, IReadOnlyList<Control> wanted)
    {
        var children = panel.Children;
        if (children.Count == wanted.Count)
        {
            var inPanel = children.ToHashSet(); var inPlace = true;
            for (var i = 0; i < wanted.Count && inPlace; i++) inPlace = wanted[i] == children[i] || !inPanel.Contains(wanted[i]);
            if (inPlace) { for (var i = 0; i < wanted.Count; i++) if (children[i] != wanted[i]) children[i] = wanted[i]; return; }
        }
        children.Clear(); children.AddRange(wanted);
    }
    /// <summary>The time left, « 1 h 22 restantes », “1 hr 22 min left”: the same words and minute as the title's page.</summary>
    public static string Remaining(MediaItem item) => MediaQuality.Left(item) ?? "";
    public static string Kind(MediaItem item) => item.Type switch { "Series" => L("Série", "Series"), "Episode" => L("Épisode", "Episode"), _ => L("Film", "Movie") };
}

/// <summary>
/// An empty page or list: an icon, what is empty, what to do about it, and the button that does it; the same parts as
/// Mira web's emptyState() and the Windows catalogue's. VoiceOver reads its title when it appears.
/// </summary>
public sealed class EmptyState : StackPanel
{
    // Point 18 C (2026-12-02), the same on Windows: a bare 40 glyph in Muted, a title 18 SemiBold, a text 14 in Muted, one button.
    private readonly Icon _icon = new("library", 40) { Foreground = Ui.Muted };
    private readonly TextBlock _title = new() { FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _text = new() { FontSize = 14, LineHeight = 21, MaxWidth = 440, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _note = new() { FontSize = 13, Foreground = Ui.Faint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _action = new() { Padding = new Thickness(20, 10), Margin = new Thickness(0, 20, 0, 0) };
    private Action? _run;
    public string Title => _title.Text ?? "";
    /// <summary>The button's label, empty without one (the self-check).</summary>
    public string ActionLabel => _action.IsVisible ? _action.Content as string ?? "" : "";

    /// <param name="centered">In the middle of a page; else at the left of a column (Téléchargements).</param>
    public EmptyState(bool centered = true)
    {
        IsVisible = false; MaxWidth = centered ? 460 : 540;
        var align = centered ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        HorizontalAlignment = align;
        _icon.HorizontalAlignment = align; _icon.Margin = new Thickness(0, 0, 0, 16);
        Children.Add(_icon);
        _title.TextAlignment = _text.TextAlignment = _note.TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left;
        _title.HorizontalAlignment = _text.HorizontalAlignment = _note.HorizontalAlignment = _action.HorizontalAlignment = align;
        Avalonia.Automation.AutomationProperties.SetLiveSetting(_title, Avalonia.Automation.AutomationLiveSetting.Polite);
        _action.Click += (_, _) => _run?.Invoke();
        Children.Add(_title); Children.Add(_text); Children.Add(_note); Children.Add(_action);
    }

    /// <param name="note">A last line, quieter (« Ne télécharge que ce que tu as le droit d’obtenir. »).</param>
    /// <param name="undo">The button undoes a choice (« Reset filters », « Clear the search »): grey; else it is the way out: white.</param>
    public void Show(string icon, string title, string text, string? action = null, Action? run = null, string? note = null, bool undo = false)
    {
        _action.Classes.Set("primary", !undo);
        _icon.Kind = icon; _title.Text = title; _text.Text = text; _text.IsVisible = text.Length > 0;
        _note.Text = note; _note.IsVisible = !string.IsNullOrEmpty(note);
        _action.Content = action; _run = run; _action.IsVisible = action is not null && run is not null;
        IsVisible = true;
    }
    public void Hide() => IsVisible = false;
}

/// <summary>
/// Columns of equal width that fill the page, as many as fit: the library grid. Given its titles (<see cref="Show"/>,
/// Films, Séries, a library, a search), it is as tall as all of them and holds the cards of the rows on screen and a
/// screen above and below only (<see cref="GridWindow"/>), as Windows' PosterGrid: a library of 5,000 films made every
/// card a control (2026-12-11, 5.9 GB under Linux at the end of Films). Its other uses add their cards themselves.
/// </summary>
public sealed class CardGrid : Panel
{
    public double MinItemWidth { get; set; } = 168;
    /// <summary>The posters' size chosen with a pinch or ⌘+ / ⌘− (<see cref="Trackpad.Zoom"/>), for every grid.</summary>
    public static double Zoom { get; set; } = 1;
    /// <summary>The width a grid's poster is fetched at: twice its points (Retina), one step up once pinched larger.</summary>
    public static int Pixels => Zoom > 1.05 ? 540 : 360;
    public double Gap { get; set; } = 22;
    public double RowGap { get; set; } = 30;
    /// <summary>A poster's width in a grid <paramref name="width"/> wide at its own size (no pinch), for a row to have the same.</summary>
    public static double ItemWidth(double width, double least, double gap = 22) => Math.Max(1, Math.Floor((width + gap) / (least + gap))) is var columns ? Math.Max(1, (width - gap * (columns - 1)) / columns) : least;
    private int Columns(double width, double? zoom = null) => Math.Max(1, (int)Math.Floor((width + Gap) / (MinItemWidth * (zoom ?? Zoom) + Gap)));
    /// <summary>The posters on a line at its width with <paramref name="zoom"/>: their size changes only with it.</summary>
    public int ColumnsAt(double zoom) => Columns(Bounds.Width > 0 ? Bounds.Width : 1200 - 140, zoom);
    /// <summary>The columns at its width now (a page not laid out yet counts a window of 1200).</summary>
    public int ColumnsShown => Columns(Bounds.Width > 0 ? Bounds.Width : 1200 - 140);
    /// <summary>
    /// <paramref name="rows"/> rows of <see cref="SkeletonCard"/> after the cards there (none: the skeleton taken away),
    /// as on Windows: two rows while a grid first loads, one under it while the next page does.
    /// </summary>
    public void Skeleton(int rows)
    {
        foreach (var shown in Children.OfType<SkeletonCard>().ToList()) Children.Remove(shown);
        for (var i = 0; i < rows * ColumnsShown; i++) Children.Add(new SkeletonCard());
    }
    public int SkeletonCards => Children.OfType<SkeletonCard>().Count();

    /// <summary>The title a card of a grid given its titles stands for: its place.</summary>
    public static readonly AttachedProperty<int> IndexProperty = AvaloniaProperty.RegisterAttached<CardGrid, Control, int>("Index", -1);
    public static int GetIndex(Control card) => card.GetValue(IndexProperty);
    private IReadOnlyList<MediaItem>? _items;
    private string _kind = "";
    private Func<MediaItem, Control>? _make;
    /// <summary>Where the grid lies under its list's window, in its own place (Avalonia tells it at each scroll).</summary>
    private Rect _viewport;
    private (int First, int End, int Count) _range = (-1, -1, -1);
    private bool _realizeAsked;
    /// <summary>From a row's top to the next one's: a card's height and the gap under it, once a card was measured.</summary>
    public double Pitch { get; private set; }
    private int _columns;
    /// <summary>For the checks: the most cards a grid given its titles held at once, since Mira started.</summary>
    public static int MostCards { get; set; }

    public CardGrid() => EffectiveViewportChanged += (_, e) => { _viewport = e.EffectiveViewport; if (_items is not null) Realize(); };

    /// <summary>
    /// The grid shows <paramref name="items"/>: its height for all of them at once, the cards of the rows near the screen
    /// made by <paramref name="make"/> or kept (a card that shows the same, <see cref="Cards.Key"/> with <paramref name="kind"/>,
    /// wherever its title moved), the others let go.
    /// </summary>
    public void Show(IReadOnlyList<MediaItem> items, string kind, Func<MediaItem, Control> make)
    {
        (_items, _kind, _make) = (items, kind, make);
        InvalidateMeasure(); Realize(force: true);
    }

    /// <summary>The cards of the rows within a screen of the list's window (<see cref="GridWindow.Range"/>); the focused one stays wherever the list goes.</summary>
    private void Realize(bool force = false)
    {
        if (_items is not { } items || _make is not { } make) return;
        var range = _viewport.Height > 0 && _columns > 0 && Pitch > 0
            ? GridWindow.Range(items.Count, _columns, Pitch, _viewport.Top, _viewport.Height, _viewport.Height)
            : GridWindow.Range(items.Count, 0, 0, 0, 0, 0);
        if (!force && (range.First, range.End, items.Count) == _range) return;
        _range = (range.First, range.End, items.Count);
        var existing = new Dictionary<string, Control>();
        Control? focused = null;
        foreach (var child in Children)
        {
            if (child is SkeletonCard || child.Tag is not string key) continue;
            existing.TryAdd(key, child);
            if (child.IsKeyboardFocusWithin) focused = child;
        }
        string KeyOf(int index) => _kind + "|" + Cards.Key(items[index]);
        var kept = -1;
        if (focused is not null)
        {
            var index = GetIndex(focused);
            kept = index >= 0 && index < items.Count && KeyOf(index) == (string)focused.Tag! ? index : -1;
        }
        var wanted = new List<Control>(range.End - range.First + 1);
        void Want(int index)
        {
            if (!existing.Remove(KeyOf(index), out var card)) card = Cards.Keyed(make(items[index]), _kind, items[index]);
            else if (Cards.FaceOf(card) is { } face) face.Item = items[index];
            card.SetValue(IndexProperty, index); wanted.Add(card);
        }
        if (kept >= 0 && kept < range.First) Want(kept);
        for (var i = range.First; i < range.End; i++) Want(i);
        if (kept >= range.End) Want(kept);
        foreach (var gone in existing.Values) Children.Remove(gone);
        // In the titles' order (Tab, VoiceOver), the shapes of a page coming after them.
        for (var k = 0; k < wanted.Count; k++)
        {
            if (k < Children.Count && ReferenceEquals(Children[k], wanted[k])) continue;
            var was = Children.IndexOf(wanted[k]);
            if (was >= 0) Children.Move(was, k); else Children.Insert(k, wanted[k]);
        }
        MostCards = Math.Max(MostCards, wanted.Count);
    }
    /// <summary>Asked again once the layout is done: the grid's columns or rows' height changed.</summary>
    private void RealizeLater()
    {
        if (_realizeAsked || _items is null) return; _realizeAsked = true;
        Dispatcher.UIThread.Post(() => { _realizeAsked = false; Realize(); }, DispatcherPriority.Loaded);
    }

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? 1200 : available.Width;
        var columns = Columns(width); var item = (width - Gap * (columns - 1)) / columns;
        if (_items is { } items)
        {
            double tallest = 0;
            foreach (var child in Children) { child.Measure(new Size(item, double.PositiveInfinity)); if (child is not SkeletonCard) tallest = Math.Max(tallest, child.DesiredSize.Height); }
            if (tallest <= 0) tallest = Children.OfType<SkeletonCard>().Select(x => x.DesiredSize.Height).DefaultIfEmpty(0).Max();
            var pitch = tallest > 0 ? tallest + RowGap : Pitch;
            if (columns != _columns || Math.Abs(pitch - Pitch) > .01) { (_columns, Pitch) = (columns, pitch); RealizeLater(); }
            var slots = items.Count + SkeletonCards;
            return new Size(width, Pitch > 0 ? Math.Max(0, GridWindow.Height(slots, columns, Pitch) - RowGap) : tallest);
        }
        double height = 0, row = 0; var index = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(item, double.PositiveInfinity));
            row = Math.Max(row, child.DesiredSize.Height);
            if (++index % columns == 0) { height += row + RowGap; row = 0; }
        }
        if (index % columns != 0) height += row; else if (index > 0) height -= RowGap;
        return new Size(width, Math.Max(0, height));
    }
    protected override Size ArrangeOverride(Size final)
    {
        var columns = Columns(final.Width); var item = (final.Width - Gap * (columns - 1)) / columns;
        if (_items is { } items)
        {
            var shape = items.Count;
            foreach (var child in Children)
            {
                // The shapes of a page coming: after the last title.
                var index = child is SkeletonCard ? shape++ : GetIndex(child);
                if (index < 0) continue;
                child.Arrange(new Rect(index % columns * (item + Gap), index / columns * Pitch, item, child.DesiredSize.Height));
            }
            return final;
        }
        double y = 0;
        for (var start = 0; start < Children.Count; start += columns)
        {
            var row = Children.Skip(start).Take(columns).ToList();
            var height = row.Max(x => x.DesiredSize.Height);
            for (var i = 0; i < row.Count; i++) row[i].Arrange(new Rect(i * (item + Gap), y, item, height));
            y += height + RowGap;
        }
        return final;
    }
}

/// <summary>What a card drawn by <see cref="Cards.Poster"/> or <see cref="Cards.Wide"/> shows, and of which title.</summary>
public sealed record CardFace(Button Card, Squircle Art, Image Image, MediaItem Item)
{
    /// <summary>
    /// Its title as the page knows it now: a card kept (the same <see cref="Cards.Key"/>) is given the page's own, the old
    /// one having changed since for some (marked watched on its page, then not), and its menu offered the opposite.
    /// </summary>
    public MediaItem Item { get; set; } = Item;
}

/// <summary>Posters and wide cards, with their progress and watched marks.</summary>
public static class Cards
{
    /// <param name="pixels">The width the poster is fetched at: <see cref="CardGrid.Pixels"/> in a grid.</param>
    /// <param name="number">On a collection's page (« L'étagère »): its place in the watch order, before its title (« 03 »).</param>
    /// <param name="line">Said under its title instead of its year and kind.</param>
    /// <param name="upNext">The title the collection resumes at: « UP NEXT » and a play disc on its poster, as on Windows.</param>
    /// <param name="isThis">The title of the page the card is on (its collection's row): « THIS TITLE » where « UP NEXT » goes, a card that does not open.</param>
    /// <param name="artwork">Its picture when it is none of Jellyfin's (a title still downloading: TMDB's poster).</param>
    public static Button Poster(MediaItem item, Images? images, Action<MediaItem> open, Func<MediaItem, ContextMenu?>? menu = null, int pixels = 360, string? number = null, string? line = null, bool upNext = false, bool isThis = false, Func<Task<Bitmap?>>? artwork = null)
    {
        // A collection's card: how far its titles are; a series on a collection's page: its episodes watched.
        double? share = item.Shelf is { } titles ? CollectionShelf.Share(titles) : number is not null && item.Type == "Series" ? CollectionShelf.Progress(item) : null;
        var image = new Image { Stretch = Stretch.UniformToFill };
        var frame = new Grid { ClipToBounds = true };
        // A title still downloading (maquette D, 2026-12-19): no poster yet, its name and quality as type, its share on the bar.
        // A series the library doesn't have yet, its seasons on their way: its name in large type until TMDB's poster.
        var placeholder = item.Arriving is { } coming ? ArrivingFace(item, coming) : item.Coming is { Series: null } ? ArrivingFace(item, null) : Placeholder(item, false);
        frame.Children.Add(placeholder);
        frame.Children.Add(image);
        if (item.Arriving is { } arriving) { frame.Children.Add(Progress(Math.Clamp(arriving.Progress, 0, 99) / 100.0, 8)); frame.Children.Add(ArrivingPill(arriving)); frame.Children.Add(ArrivingDisc()); }
        // A series with seasons still downloading (« Dans les pastilles », 2026-12-24): what comes in a pill and on its bar.
        else if (item.Coming is { } seasons) { frame.Children.Add(Progress(Math.Clamp(seasons.Percent, 1, 99) / 100.0, 8)); frame.Children.Add(ComingPill(seasons)); }
        else if (share is > 0 and < 1) frame.Children.Add(Progress(share.Value, 8));
        else if (share is null && item.Resumable) frame.Children.Add(Progress(item.Progress, 8));
        // Watched and begun again: the bar says where it is, not a check beside it (as on Windows).
        if (item.Coming is not null) { }
        else if (item.UserData.Played && !item.Resumable) frame.Children.Add(Watched());
        else if (item.EpisodesToWatchBadge is { } count && number is null) frame.Children.Add(ToWatch(count));
        if (upNext) { frame.Children.Add(UpNextLabel()); frame.Children.Add(PlayDisc()); }
        if (isThis) frame.Children.Add(ThisLabel());
        var ring = Ring(Ui.RadiusCard.TopLeft); frame.Children.Add(ring);
        var art = new Squircle { CornerRadius = Ui.RadiusCard, ClipToBounds = true, Child = frame, Background = Ui.Raised };
        // Windows' poster: 1 : 1.48, RadiusCard.
        var aspect = new AspectBox(1 / 1.48) { Child = art };
        // A collection grouped in the library: its poster on two edges of the ones behind it, a pile.
        Control picture = aspect;
        if (item.Shelf is not null) picture = new Grid { Children = { PileEdge(2), PileEdge(1), aspect } };
        line ??= item.Coming?.Line;
        var caption = Ui.Column(2,
            // Two lines at most, the year and kind right under them; the box keeps two lines' room, so the cards of a grid
            // stay in line without leaving a one-line title's details a line below (as on Windows, 2026-11-14).
            new ClampedText { Text = number is null ? item.DisplayTitle : $"{number}  {item.DisplayTitle}", FontSize = 16, FontWeight = FontWeight.ExtraBold, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2, LineHeight = 22, MaxHeight = 44 },
            new TextBlock { Text = line ?? (item.Shelf is { } shelf ? CollectionShelf.CardLine(shelf.Count) : Caption(item)), FontSize = 12, Margin = new Thickness(0, 5, 0, 0), Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 });
        // Windows' card (MediaCard): the title in 15 ExtraBold on two lines of 21, the details in 12, 7 below it.
        caption.Height = 42 + 2 + 5 + 17;
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(picture); body.Children.Add(caption);
        var button = new Button { Content = body, Classes = { "card" } };
        if (isThis)
        {
            // The page is there already: no hover, no hand, no keyboard stop; VoiceOver still reads it (« 04, Howl's Moving Castle, this title »).
            button.Focusable = false; button.IsTabStop = false; button.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Arrow);
            Avalonia.Automation.AutomationProperties.SetName(button, $"{number}, {item.DisplayTitle}{CollectionRow.ThisSaid}");
            if (images is not null) Ui.LoadWhenVisible(button, image, () => images.PosterAsync(item, pixels));
            return button;
        }
        Hover(button, ring, [placeholder, image]);
        var card = Remember(new(button, art, image, item));
        if (images is not null && item.Type is "Movie" or "Series" && item.Coming is not { Series: null }) WarmOnRest(button, () => Task.WhenAll(images.WarmPageAsync(item), images.WarmDetails?.Invoke(item) ?? Task.CompletedTask));
        button.Click += (_, _) => open(card.Item);
        Menu(button, card, menu);
        Avalonia.Automation.AutomationProperties.SetName(button, string.Join(", ", new[] { number, item.DisplayTitle, line ?? (item.Shelf is { } said ? CollectionShelf.CardLine(said.Count) : Caption(item)), upNext ? L("à suivre", "up next") : null, number is null ? item.EpisodesToWatchText : null }.Where(x => !string.IsNullOrEmpty(x))));
        if (item.Coming is { } its) Avalonia.Automation.AutomationProperties.SetName(button, L($"Ouvrir {item.DisplayTitle}, {its.Line}, {its.Pill}", $"Open {item.DisplayTitle}, {its.Line}, {its.Pill}"));
        if (images is not null) Ui.LoadWhenVisible(button, image, () => images.PosterAsync(item, pixels));
        else if (artwork is not null) Ui.LoadWhenVisible(button, image, artwork);
        return button;
    }
    /// <summary>An edge of the posters under a collection's own, drawn higher and narrower the further back.</summary>
    private static Border PileEdge(int depth) => new()
    {
        Background = depth == 1 ? Ui.Raised2 : Ui.Raised, BorderBrush = Ui.LineStrong, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusCard,
        Margin = new Thickness(7 * depth, 0, 7 * depth, 0), RenderTransform = new TranslateTransform(0, -5 * depth), IsHitTestVisible = false,
    };
    /// <summary>« UP NEXT » over the poster's corner, as on Windows: white, ink letters.</summary>
    private static Control UpNextLabel() => new Border
    {
        Background = Ui.Accent, CornerRadius = Ui.RadiusSmall, BoxShadow = BadgeShadow, Padding = new Thickness(8, 4), Margin = new Thickness(8),
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
        Child = new TextBlock { Text = L("À SUIVRE", "UP NEXT"), FontSize = 11, FontWeight = FontWeight.ExtraBold, Foreground = Ui.OnAccent }
    };
    /// <summary>« THIS TITLE » where « UP NEXT » goes, as on Windows: dark, edged, light letters (the page's own title in its collection's row).</summary>
    private static Control ThisLabel() => new Border
    {
        Background = Ui.Raised2, BorderBrush = Ui.LineStrong, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusSmall, BoxShadow = BadgeShadow, Padding = new Thickness(7, 3), Margin = new Thickness(8),
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
        Child = new TextBlock { Text = CollectionRow.This, FontSize = 11, FontWeight = FontWeight.ExtraBold, Foreground = Ui.Ink }
    };
    /// <summary>The face of a card still downloading, as on Windows (MediaCard): its quality at the top, its title and year at the bottom; a series' (<paramref name="coming"/> null), its name and year alone.</summary>
    private static Control ArrivingFace(MediaItem item, Mira.Core.TorLink.RelayDownload? coming)
    {
        var face = new Grid { Margin = new Thickness(12), IsHitTestVisible = false };
        if (coming is not null) face.Children.Add(new ClampedText { WholeParts = true, Text = Mira.Core.TorLink.ReleaseRanking.QualityLine(Mira.Core.TorLink.ReleaseRanking.Parse(coming.Name)), FontSize = 11, Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 64, 0) });
        var bottom = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = coming is null ? new Thickness(0, 0, 0, 16) : new Thickness(0, 0, 48, 8) };
        bottom.Children.Add(new ClampedText { Text = item.DisplayTitle, FontSize = 18, FontWeight = FontWeight.ExtraBold, Foreground = Ui.Ink, TextWrapping = TextWrapping.Wrap, LineHeight = 22, MaxLines = 4, TextTrimming = TextTrimming.CharacterEllipsis });
        if (item.ProductionYear is { } year) bottom.Children.Add(new TextBlock { Text = year.ToString(Lang.Culture), FontSize = 12, Foreground = Ui.TextSecondary, Margin = new Thickness(0, 4, 0, 0) });
        face.Children.Add(bottom);
        return face;
    }
    /// <summary>Its share (never 100 %: then it is in the library) or « Paused », white over the corner as « UP NEXT ».</summary>
    private static Control ArrivingPill(Mira.Core.TorLink.RelayDownload coming) => new Border
    {
        Background = Ui.Accent, CornerRadius = new CornerRadius(11), Height = 22, Padding = new Thickness(8, 0), BoxShadow = BadgeShadow, Margin = new Thickness(8),
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
        Child = new TextBlock { Text = Mira.Core.TorLink.DownloadPlays.Pill(coming), FontSize = 11, FontWeight = FontWeight.ExtraBold, Foreground = Ui.OnAccent, VerticalAlignment = VerticalAlignment.Center }
    };
    /// <summary>What comes for a series, in the same place: a download's icon, for its poster is one of the library, and how far it is.</summary>
    private static Control ComingPill(Mira.Core.TorLink.ArrivingShow show) => new Border
    {
        Background = Ui.Accent, CornerRadius = new CornerRadius(11), Height = 22, Padding = new Thickness(7, 0, 8, 0), BoxShadow = BadgeShadow, Margin = new Thickness(8),
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
        Child = Ui.Row(4, new Icon("download", 12) { Foreground = Ui.OnAccent, VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = show.Pill, FontSize = 11, FontWeight = FontWeight.ExtraBold, Foreground = Ui.OnAccent, VerticalAlignment = VerticalAlignment.Center })
    };
    /// <summary>One press plays it: the play disc in its lower corner.</summary>
    private static Control ArrivingDisc() => new Border
    {
        Background = Ui.Accent, CornerRadius = new CornerRadius(18), Width = 36, Height = 36, BoxShadow = BadgeShadow, IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 12, 20),
        Child = new Icon("play", 15) { Foreground = Ui.OnAccent, Margin = new Thickness(2, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
    };
    private static Control PlayDisc() => new Border
    {
        Background = Ui.Accent, CornerRadius = new CornerRadius(22), Width = 44, Height = 44, BoxShadow = BadgeShadow, IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        Child = new Icon("play", 18) { Foreground = Ui.OnAccent, Margin = new Thickness(2, 0, 0, 0) }
    };
    public static Button Wide(MediaItem item, Images? images, Action<MediaItem> open, double width = 300, Func<MediaItem, ContextMenu?>? menu = null)
    {
        var image = new Image { Stretch = Stretch.UniformToFill };
        var frame = new Grid { ClipToBounds = true, Height = width * 9 / 16 };
        var placeholder = Placeholder(item, true);
        frame.Children.Add(placeholder);
        frame.Children.Add(image);
        frame.Children.Add(new Border { Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0.55, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new GradientStop(Color.Parse("#00000000"), 0), new GradientStop(Color.Parse("#A0000000"), 1) } } });
        if (item.Resumable) frame.Children.Add(Progress(item.Progress));
        var ring = Ring(Ui.RadiusCard.TopLeft); frame.Children.Add(ring);
        var art = new Squircle { CornerRadius = Ui.RadiusCard, ClipToBounds = true, Child = frame, Background = Ui.Raised };
        var line = item.Type == "Episode" ? string.Join(" — ", new[] { EpisodeCode(item), item.Name }.Where(x => !string.IsNullOrEmpty(x))) : item.Resumable ? Ui.Remaining(item) : Caption(item);
        var caption = Ui.Column(2,
            new TextBlock { Text = item.DisplayTitle, FontSize = 14, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 },
            new TextBlock { Text = line, FontSize = 12, Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 });
        var body = new StackPanel { Spacing = 10, Width = width };
        body.Children.Add(art); body.Children.Add(caption);
        var button = new Button { Content = body, Classes = { "card" } };
        Hover(button, ring, [placeholder, image]);
        var card = Remember(new(button, art, image, item));
        button.Click += (_, _) => open(card.Item);
        Menu(button, card, menu);
        Avalonia.Automation.AutomationProperties.SetName(button, $"{item.DisplayTitle}, {line}");
        if (images is not null) Ui.LoadWhenVisible(button, image, () => images.LandscapeAsync(item, (int)(width * 2)));
        return button;
    }
    /// <summary>A <see cref="Wide"/> card at another width.</summary>
    public static void Resize(Control card, double width)
    {
        if (card is not Button { Content: StackPanel body } || Math.Abs(body.Width - width) < .1) return;
        body.Width = width; if (FaceOf(card)?.Art is Squircle { Child: Grid frame }) frame.Height = width * 9 / 16;
    }
    /// <summary>
    /// The card's right-click menu, made as it opens: what it offers (rights read after the card was drawn, a copy on this
    /// Mac, the collection shown) is as it is then, even on a card kept from an earlier refresh (<see cref="Update"/>).
    /// </summary>
    private static void Menu(Button button, CardFace card, Func<MediaItem, ContextMenu?>? make)
    {
        if (make is not null) Ui.MenuOn(button, () => make(card.Item));
    }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, CardFace> Faces = new();
    private static CardFace Remember(CardFace face) { Faces.Add(face.Card, face); return face; }
    /// <summary>The picture of a card drawn by <see cref="Poster"/> or <see cref="Wide"/>.</summary>
    public static CardFace? FaceOf(Control card) => Faces.TryGetValue(card, out var face) ? face : null;
    /// <summary>What a card shows of <paramref name="item"/>: the same key, the same card (title, line, marks, picture).</summary>
    public static string Key(MediaItem item) => string.Join('|', item.Id, item.Type, item.Name, item.SeriesName, item.ProductionYear, item.ParentIndexNumber, item.IndexNumber, item.RunTimeTicks,
        item.ExtraType, item.UserData.Played, item.UserData.IsFavorite, item.UserData.PlaybackPositionTicks, item.EpisodesToWatchBadge, item.Shelf?.Count, item.UserData.PlayedPercentage, string.Join(',', item.ImageTags.Select(x => x.Key + ":" + x.Value)),
        item.SeriesPrimaryImageTag, item.SeasonThumbImageTag, string.Join(',', item.BackdropImageTags), item.ParentLogoImageTag, Spoilers.On,
        item.Arriving is { } coming ? $"{coming.Status}:{coming.Progress}:{coming.Speed > 0}:{coming.Eta}" : null, item.Coming is { } seasons ? $"{seasons.Pill}:{seasons.Line}:{seasons.Percent}" : null);
    /// <summary>
    /// The cards of <paramref name="panel"/> for <paramref name="items"/>, made by <paramref name="make"/> under
    /// <paramref name="kind"/> (its size, its picture's): a card that would show the same (<see cref="Key"/>) stays as it is,
    /// picture and all, and the panel is left alone when nothing changed. A page come back to was otherwise drawn again
    /// whole at each refresh: 40 to 70 ms of the interface's thread for a grid of a hundred titles (--smooth-check).
    /// </summary>
    public static void Update(Panel panel, IReadOnlyList<MediaItem> items, string kind, Func<MediaItem, Control> make)
    {
        var known = new Dictionary<string, Control>();
        foreach (var card in panel.Children) if (card.Tag is string key) known.TryAdd(key, card);
        var wanted = new List<Control>(items.Count);
        foreach (var item in items) wanted.Add(known.Remove(kind + "|" + Key(item), out var card) ? card : Keyed(make(item), kind, item));
        Ui.Place(panel, wanted); Give(panel, items);
    }
    /// <summary>The cards in <paramref name="kept"/>, a row or a grid left as it is, each given its title as the page knows it now (<see cref="CardFace.Item"/>).</summary>
    public static void Give(Control kept, IReadOnlyList<MediaItem> items)
    {
        foreach (var card in kept.GetLogicalDescendants().OfType<Button>())
            if (FaceOf(card) is { } face && items.FirstOrDefault(x => x.Id == face.Item.Id) is { } item) face.Item = item;
    }
    /// <summary><paramref name="card"/> marked with what it shows, for <see cref="Update"/> to find it again.</summary>
    public static Control Keyed(Control card, string kind, MediaItem item) { card.Tag = kind + "|" + Key(item); return card; }
    private static string Caption(MediaItem item) => item.Type switch
    {
        "Series" => string.Join(" · ", new[] { item.ProductionYear?.ToString(), L("Série", "Series") }.Where(x => x is not null)),
        "Episode" => string.Join(" · ", new[] { EpisodeCode(item), item.Name }.Where(x => !string.IsNullOrEmpty(x))),
        "BoxSet" => L("Collection", "Collection"),
        _ => string.Join(" · ", new[] { item.ExtraType is not null ? PlayerText.ExtraKind(item.ExtraType) : item.ProductionYear?.ToString(), item.DurationLabel }.Where(x => !string.IsNullOrEmpty(x)))
    };
    /// <summary>« S1 · É3 », “S1 · E3”; nothing for an episode without a number, as <see cref="MediaItem.EpisodeCode"/>.</summary>
    public static string EpisodeCode(MediaItem item) => item.IndexNumber is { } number ? $"S{item.ParentIndexNumber ?? 1} · {L("É", "E")}{number}" : "";
    /// <summary>
    /// An actor or director found by a search: their photo in a circle (their initials without one) and their name, and on
    /// a title's page the part they play; a click shows their titles.
    /// </summary>
    /// <param name="size">Smaller on a title's page (72), its cast in one row after the episodes and facts.</param>
    public static Button Person(MediaItem person, Images? images, Action<MediaItem> open, string? role = null, double size = 88)
    {
        var image = new Image { Stretch = Stretch.UniformToFill, Width = size, Height = size };
        var face = new Grid { Children = { new TextBlock { Text = Catalog.Initials(person.Name), FontSize = size * 26 / 88, FontWeight = FontWeight.SemiBold, Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, image } };
        var ring = Ring(size / 2);
        var circle = new Squircle
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), ClipToBounds = true, Background = Ui.Raised, HorizontalAlignment = HorizontalAlignment.Center,
            Child = new Grid { Children = { face, ring } }
        };
        var body = new StackPanel { Spacing = 10, Width = size < 88 ? 104 : 112 };
        body.Children.Add(circle);
        body.Children.Add(new ClampedText { Text = person.Name, FontSize = 13, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
        if (role?.Trim() is { Length: > 0 } part)
            body.Children.Add(new TextBlock { Text = part, FontSize = 12, FontWeight = FontWeight.Normal, Foreground = Ui.Muted, TextAlignment = TextAlignment.Center, MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, -8, 0, 0) });
        // Hung from the top, as on Windows: centred (a button's own), each face stood at another height with its name's lines.
        var button = new Button { Content = body, Classes = { "card" }, VerticalAlignment = VerticalAlignment.Top };
        Hover(button, ring, [face]);
        button.Click += (_, _) => open(person);
        Avalonia.Automation.AutomationProperties.SetName(button, person.Name);
        if (images is not null && person.ImageTags.ContainsKey("Primary")) Ui.LoadWhenVisible(button, image, () => images.PosterAsync(person, 200));
        return button;
    }

    /// <summary>
    /// Behind the artwork while it loads, as on Windows: Jellyfin's BlurHash of that picture (the same pixels as Mira web
    /// and the iPhone), read from what Jellyfin already sent; without one (or without a picture), the title under a film
    /// or play glyph, on the card's quiet tone.
    /// </summary>
    private static Control Placeholder(MediaItem item, bool wide)
    {
        if (Blur(item, wide) is { } blur)
        {
            var soft = new Image { Source = blur, Stretch = Stretch.Fill, IsHitTestVisible = false, Classes = { "blur" } };
            RenderOptions.SetBitmapInterpolationMode(soft, BitmapInterpolationMode.HighQuality);
            return soft;
        }
        return new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20), IsHitTestVisible = false,
            Children =
            {
                new Icon(wide ? "play" : "film", 30) { Foreground = Ui.Glyph, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 15) },
                new ClampedText { Text = item.DisplayTitle, FontSize = 13, Foreground = Ui.Faint, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxLines = 4, TextTrimming = TextTrimming.WordEllipsis }
            }
        };
    }
    /// <summary>Decoded placeholders, kept by hash: the same poster comes back on every page, and each takes a few kilobytes.</summary>
    private static readonly Dictionary<string, Bitmap> Blurs = [];
    private static Bitmap? Blur(MediaItem item, bool wide)
    {
        if (BlurHash.Of(item, wide ? Artwork.Landscape(item) : Artwork.Poster(item)) is not { } hash) return null;
        return Blur(hash, wide ? 16 / 9d : 2 / 3d);
    }
    /// <summary>A BlurHash decoded for a picture of this aspect (width over height), kept with the cards': also the hidden still of an episode (<see cref="Spoilers"/>).</summary>
    public static Bitmap? Blur(string hash, double aspect)
    {
        var (width, height) = BlurHash.Size(aspect);
        var key = $"{hash}|{width}|{height}";
        if (Blurs.TryGetValue(key, out var known)) return known;
        if (BlurHash.Decode(hash, width, height) is not { } pixels) return null;
        var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Opaque);
        using (var buffer = bitmap.Lock())
            for (var y = 0; y < height; y++) System.Runtime.InteropServices.Marshal.Copy(pixels, y * width * 4, buffer.Address + y * buffer.RowBytes, width * 4);
        if (Blurs.Count >= 600) Blurs.Clear();
        return Blurs[key] = bitmap;
    }
    /// <summary>The cards under <paramref name="root"/> showing Jellyfin's BlurHash: for the self-check.</summary>
    public static int Blurred(Visual root) => root.GetVisualDescendants().OfType<Image>().Count(x => x.Classes.Contains("blur") && x.IsEffectivelyVisible);
    /// <summary>A 4 px capsule floating 10 px from a picture's edges, 8 on a poster (point 19 C), as on Windows and the iPhone.</summary>
    private static Control Progress(double share, double inset = 10) => new ProgressLine { Value = share, VerticalAlignment = VerticalAlignment.Bottom, Height = 4, Margin = new Thickness(inset, 0, inset, inset) };
    /// <summary>A soft shadow under the corner badges: they stay legible on a light poster.</summary>
    private static BoxShadows BadgeShadow => Ui.ShadowPill;
    private static Control Watched() => new Border
    {
        Background = Ui.Accent, CornerRadius = Ui.RadiusCard, BoxShadow = BadgeShadow, Width = 24, Height = 24, Margin = new Thickness(8),
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        Child = new Icon("check", 14) { Foreground = Ui.OnAccent }
    };
    /// <summary>Episodes left in a series under way: new ones show from the library.</summary>
    private static Control ToWatch(string count) => new Border
    {
        Background = Ui.Accent, CornerRadius = Ui.RadiusCard, BoxShadow = BadgeShadow, MinWidth = 24, Height = 24, Padding = new Thickness(7, 0), Margin = new Thickness(8),
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        Child = new TextBlock { Text = count, FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Ui.OnAccent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
    };
    private static readonly ITransform Lifted = Avalonia.Media.Transformation.TransformOperations.Parse("scale(1.025)"), Resting = Avalonia.Media.Transformation.TransformOperations.Parse("scale(1)");
    /// <summary>The light ring of a card under the pointer, as on Windows (MediaCard, PersonCard), inside its rounded frame.</summary>
    public static Border Ring(double radius) => new()
    {
        BorderBrush = Ui.Brush("#EBF5F5F5"), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(radius), Opacity = 0, IsHitTestVisible = false,
        Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(Motion.Quick) }]
    };
    /// <summary>
    /// A slight zoom of the picture under the pointer, inside its rounded frame, and the light <paramref name="ring"/> (none:
    /// a frame of its own, the episode up next), as on Windows (MediaCard.HoverZoom): the frame itself zoomed lost its
    /// rounded corners in Avalonia (square ones past the card, seen on a Mac). The pointer's own doing: while the page
    /// scrolls the cards by under a still pointer (<see cref="Ui.Scrolling"/>), none zooms on its way; the one under it
    /// does once the pointer moves. <paramref name="lift"/>: told too (an episode's play button).
    /// </summary>
    /// <summary>
    /// The pointer resting 180 ms on a card (not passing over it): its page's backdrop and logo fetched before the click,
    /// and its details (a series' episodes too), as on Windows, so that the page opens on them.
    /// </summary>
    private static void WarmOnRest(Button button, Func<Task> warm)
    {
        var timer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        var warmed = false;
        timer.Tick += (_, _) => { timer.Stop(); if (warmed) return; warmed = true; _ = warm(); };
        button.PointerEntered += (_, _) => { if (!warmed && !Ui.Scrolling) timer.Start(); };
        button.PointerExited += (_, _) => timer.Stop();
    }
    public static void Hover(Button button, Control? ring, Control[] pictures, Action<bool>? lift = null)
    {
        foreach (var picture in pictures)
        {
            picture.RenderTransform = Resting;
            picture.Transitions = [new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(Motion.Quick) }];
        }
        var lifted = false;
        void Lift(bool up)
        {
            if (up == lifted) return;
            lifted = up;
            // « Reduce motion »: the ring alone says it, the poster stays still (as Windows with its animations off).
            foreach (var picture in pictures) picture.RenderTransform = up && !MacMotion.Reduced ? Lifted : Resting;
            if (ring is not null) ring.Opacity = up ? 1 : 0;
            lift?.Invoke(up);
        }
        button.PointerEntered += (_, _) => { if (!Ui.Scrolling) Lift(true); };
        button.PointerMoved += (_, _) => { if (!lifted && !Ui.Scrolling) Lift(true); };
        button.PointerExited += (_, _) => Lift(false);
    }
}

/// <summary>
/// A card's shape while the grid's titles are on their way, as on Windows: the artwork, the title and its line, pulsing
/// softly (but with macOS's « Réduire les animations », where they stay still), so that nothing jumps when the real cards take their place.
/// </summary>
public sealed class SkeletonCard : StackPanel
{
    private static readonly IBrush Surface = Ui.Surface;
    private CancellationTokenSource? _pulse;

    public Control Picture { get; }
    /// <param name="ratio">The artwork's width to its height: a poster, or an episode's still.</param>
    public SkeletonCard(double ratio = 1 / 1.48)
    {
        IsHitTestVisible = false; Focusable = false;
        Children.Add(Picture = new AspectBox(ratio) { Child = new Squircle { CornerRadius = Ui.RadiusCard, Background = Surface } });
        Children.Add(Bar(12, 72, Ui.Raised, new Thickness(0, 16, 0, 0)));
        Children.Add(Bar(9, 42, Surface, new Thickness(0, 12, 0, 20)));
        // Only while its page shows: one kept behind another (MainWindow.Host) would keep the animations' clock going.
        Page.WhileShown(this, Pulse);
    }
    /// <summary>A line <paramref name="share"/> % of the card wide.</summary>
    private static Grid Bar(double height, int share, IBrush brush, Thickness margin)
    {
        var bar = new Border { Height = height, CornerRadius = new CornerRadius(3), Background = brush };
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions($"{share}*,{100 - share}*"), Margin = margin };
        line.Children.Add(bar);
        return line;
    }
    private void Pulse(bool on)
    {
        _pulse?.Cancel(); _pulse = null;
        if (!on || MacMotion.Reduced) return;
        _pulse = new CancellationTokenSource();
        var pulse = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(1800), IterationCount = IterationCount.Infinite, Easing = new Avalonia.Animation.Easings.SineEaseInOut(),
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Avalonia.Styling.Setter(OpacityProperty, 1d) } },
                new KeyFrame { Cue = new Cue(.5), Setters = { new Avalonia.Styling.Setter(OpacityProperty, .55) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Avalonia.Styling.Setter(OpacityProperty, 1d) } },
            }
        };
        Ui.Loop(pulse, this, _pulse.Token);
    }
}

/// <summary>How far a title was watched: a thin bar on its artwork.</summary>
public sealed class ProgressLine : Control
{
    public double Value { get; set; }
    /// <summary>Under the fill: Ui.ProgressTrack over a picture, Ui.ProgressTrackPage on a page.</summary>
    public IBrush Track { get; set; } = Ui.ProgressTrack;
    private static readonly IBrush Fill = Ui.Accent;
    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size; var radius = size.Height / 2;
        context.DrawRectangle(Track, null, new Rect(size), radius, radius);
        context.DrawRectangle(Fill, null, new Rect(0, 0, Math.Min(size.Width, Math.Max(4, size.Width * Math.Clamp(Value, 0, 1))), size.Height), radius, radius);
    }
}

/// <summary>Keeps its child at a fixed width-to-height ratio.</summary>
public sealed class AspectBox(double ratio) : Decorator
{
    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? 180 : available.Width;
        var size = new Size(width, width / ratio);
        Child?.Measure(size);
        return size;
    }
    protected override Size ArrangeOverride(Size final)
    {
        Child?.Arrange(new Rect(0, 0, final.Width, final.Width / ratio));
        return new Size(final.Width, final.Width / ratio);
    }
}

/// <summary>
/// A titled horizontal row of cards, scrolled with the trackpad or its arrows: shown only when the row goes past the
/// window, each dimmed at its end, a press gliding about three posters along (as on Windows), never a whole page at once.
/// </summary>
public sealed class CardRow : StackPanel
{
    /// <summary>How far an arrow goes: Windows' step, kept short of the row's width on a small window.</summary>
    public const double Step = 624;
    /// <summary>The same for a row whose cards fill it exactly (Home's first one): every card shown but one.</summary>
    public double Reach { get; set; } = Step;
    private readonly StackPanel _items = new() { Orientation = Orientation.Horizontal, Spacing = 18 };
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _arrows;
    private readonly Button _previous, _next;
    private readonly ScrollMotion _motion = new();
    private bool _running;
    private TimeSpan? _last;
    /// <param name="people">A row of people (a title's cast): its arrows named for them, not for titles.</param>
    /// <param name="all">What the row's name and its « See all » open (a title's collection, its page).</param>
    /// <param name="place">« 4 of 9 » after the name, quieter (a title's place in its collection's row).</param>
    /// <param name="first">The card the row opens at, without motion (the one before a title page's own in its collection).</param>
    /// <param name="allTip">The tip of the row's name when it opens <paramref name="all"/>: « View collection » unless said.</param>
    public CardRow(string title, IEnumerable<Control> cards, double sidePadding = 56, bool people = false, Action? all = null, string? place = null, int first = 0, string? allTip = null)
    {
        _all = all;
        Spacing = 16;
        _items.Children.AddRange(cards);
        _items.Margin = new Thickness(sidePadding, 4, sidePadding, 8);
        _scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _items };
        var header = new DockPanel { Margin = new Thickness(sidePadding, 0, sidePadding - 8, 0) };
        _previous = people ? Ui.IconButton("back", L("Personnes précédentes", "Previous people"), () => Glide(-1), "icon", 17)
            : Ui.IconButton("back", L("Titres précédents", "Previous titles"), () => Glide(-1), "icon", 17, L($"Titres précédents dans « {title} »", $"Previous titles in “{title}”"));
        _next = people ? Ui.IconButton("next", L("Personnes suivantes", "Next people"), () => Glide(1), "icon", 17)
            : Ui.IconButton("next", L("Titres suivants", "Next titles"), () => Glide(1), "icon", 17, L($"Titres suivants dans « {title} »", $"Next titles in “{title}”"));
        _arrows = Ui.Row(2, _previous, _next);
        _arrows.IsVisible = false;
        if (all is not null)
        {
            var seeAll = Ui.Action(L("Tout voir", "See all"), null, "quiet", all);
            Avalonia.Automation.AutomationProperties.SetName(seeAll, L($"Tout voir : {title}", $"See all: {title}"));
            seeAll.Margin = new Thickness(6, 0, 0, 0); seeAll.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(seeAll, Dock.Right); header.Children.Add(seeAll);
        }
        DockPanel.SetDock(_arrows, Dock.Right); header.Children.Add(_arrows);
        var heading = Ui.SectionTitle(title);
        if (!string.IsNullOrEmpty(place))
        {
            heading.Text = null;
            heading.Inlines = [new Avalonia.Controls.Documents.Run(title), new Avalonia.Controls.Documents.Run("  ·  " + place) { Foreground = Ui.Muted }];
            Avalonia.Automation.AutomationProperties.SetName(heading, $"{title}, {place}");
        }
        if (all is not null)
        {
            heading.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
            ToolTip.SetTip(heading, allTip ?? L("Voir la collection", "View collection"));
            heading.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == Avalonia.Input.MouseButton.Left) { e.Handled = true; all(); } };
        }
        header.Children.Add(heading);
        Children.Add(header); Children.Add(_scroll);
        _scroll.ScrollChanged += (_, _) => UpdateArrows();
        _scroll.SizeChanged += (_, _) => UpdateArrows();
        if (first > 0)
        {
            // Once its cards are laid out: that card first, the end of the row never passed.
            void Place(object? sender, EventArgs e)
            {
                if (_items.Children.Count <= first || _items.Children[first].Bounds.Width < 1 || _scroll.Viewport.Width < 1) return;
                _scroll.LayoutUpdated -= Place;
                _scroll.Offset = new Vector(Math.Min(Maximum, _items.Children[first].Bounds.X), 0);
            }
            _scroll.LayoutUpdated += Place;
        }
        // One gesture over a row is the row's or the page's, whole, as in Apple's TV app: a swipe down carries a little
        // sideways (the row took it all and the page stood still), a swipe along the row a little up or down (each event
        // went to the row or the page, by turns: the page shook). The window decides the gesture's way on its first points.
        _scroll.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (e.KeyModifiers == Avalonia.Input.KeyModifiers.Shift) return;
            var axis = TopLevel.GetTopLevel(this) is MainWindow window ? window.GestureAxis : SwipeAxis.Undecided;
            var down = axis == SwipeAxis.Undecided ? Math.Abs(e.Delta.Y) > Math.Abs(e.Delta.X) : axis == SwipeAxis.Vertical;
            e.Handled = true;
            // As Avalonia's own wheel step (ScrollContentPresenter: 50 per unit), the other way left out.
            if (!down) _scroll.Offset = new Vector(Math.Clamp(_scroll.Offset.X - e.Delta.X * 50, 0, Maximum), 0);
            else if (Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<ScrollViewer>(this) is { } page)
                page.Offset = new Vector(page.Offset.X, Math.Clamp(page.Offset.Y - e.Delta.Y * 50, 0, Math.Max(0, page.Extent.Height - page.Viewport.Height)));
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }
    /// <summary>A row of a page's own (the series followed, Downloads): its name as that page writes them, <paramref name="aside"/> before the arrows, its cards put in <see cref="Cards"/>.</summary>
    public CardRow(TextBlock heading, double gap, Control aside) : this(heading.Text ?? "", [], sidePadding: 0)
    {
        _items.Spacing = gap;
        Avalonia.Automation.AutomationProperties.SetHeadingLevel(heading, 2); heading.VerticalAlignment = VerticalAlignment.Center;
        var header = (DockPanel)Children[0]; header.Height = 26; _arrows.Margin = new Thickness(0, -7);
        DockPanel.SetDock(aside, Dock.Right); header.Children.Insert(header.Children.IndexOf(_arrows) + 1, aside);
        header.Children[^1] = heading;
    }
    /// <summary>The row's cards.</summary>
    public StackPanel Cards => _items;
    private double Maximum => Math.Max(0, _scroll.Extent.Width - _scroll.Viewport.Width);
    /// <summary>For the self-check: whether the arrows show, and how far the row has moved.</summary>
    public bool ArrowsShown => _arrows.IsVisible;
    private readonly Action? _all;
    /// <summary>For the self-check: the row's « See all », and its press.</summary>
    public bool SeeAllShown => _all is not null;
    public void SeeAllForCheck() => _all?.Invoke();
    public string Heading => ((Children[0] as DockPanel)?.Children.OfType<TextBlock>().LastOrDefault())?.Text ?? "";
    public double Offset => _scroll.Offset.X;
    /// <summary>The arrows only for a row wider than the window; the one at an end dimmed.</summary>
    private void UpdateArrows()
    {
        _arrows.IsVisible = Maximum > 1;
        _previous.IsEnabled = _scroll.Offset.X > 1; _next.IsEnabled = _scroll.Offset.X < Maximum - 1;
    }
    /// <summary>Eased to the next posters (<see cref="ScrollMotion"/>, the Windows rows'), frame by frame; a press while moving adds to it.</summary>
    public void Glide(int direction)
    {
        if (!_running) _motion.Reset(_scroll.Offset.X);
        _motion.Add(direction * Math.Min(Reach, Math.Max(200, _scroll.Viewport.Width - 160)), Maximum);
        if (_running || !_motion.Moving || TopLevel.GetTopLevel(this) is not { } top) return;
        _running = true; _last = null;
        top.RequestAnimationFrame(Frame);
    }
    private void Frame(TimeSpan now)
    {
        var seconds = _last is { } last ? (now - last).TotalSeconds : 1 / 60d; _last = now;
        _scroll.Offset = new Vector(_motion.Step(Math.Min(.1, seconds), Maximum), 0);
        if (_motion.Moving && TopLevel.GetTopLevel(this) is { } top) top.RequestAnimationFrame(Frame);
        else _running = false;
    }
}

/// <summary>
/// A list eased up or down, frame by frame (<see cref="ScrollMotion"/>, the Windows wheel's): a wheel's notches (the
/// window's <c>EaseWheel</c>), its rail entry chosen again (<see cref="ToTop"/>). One motion per list, which each new
/// input goes on from, at the speed it has; a scroll by other means meanwhile (a trackpad, the scroll bar, the keyboard)
/// stops it. At once when macOS reduces motion.
/// </summary>
public static class Glide
{
    private sealed class State
    {
        public readonly ScrollMotion Motion = new();
        public bool Running;
        public TimeSpan? Last;
        /// <summary>Where the last step put the list: anything else moved it since.</summary>
        public double Set;
    }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScrollViewer, State> States = new();
    public static void By(ScrollViewer scroll, double pixels)
    {
        if (TopLevel.GetTopLevel(scroll) is not { } top) return;
        var state = States.GetValue(scroll, _ => new State());
        if (!state.Running || Math.Abs(scroll.Offset.Y - state.Set) > 1) { state.Running = false; state.Motion.Reset(scroll.Offset.Y); }
        state.Motion.Add(pixels, Maximum(scroll));
        if (MacMotion.Reduced) { state.Running = false; scroll.Offset = new Vector(scroll.Offset.X, state.Motion.Step(10, Maximum(scroll))); return; }
        if (state.Running || !state.Motion.Moving) return;
        state.Running = true; state.Last = null; state.Set = scroll.Offset.Y;
        top.RequestAnimationFrame(now => Frame(scroll, state, top, now));
    }
    /// <summary>Back to the top (its rail entry chosen again); nothing at the top already.</summary>
    public static void ToTop(ScrollViewer scroll) { if (scroll.Offset.Y > .5) By(scroll, -scroll.Offset.Y - scroll.Extent.Height); }
    /// <summary>For the self-check: whether the list is being eased.</summary>
    public static bool Moving(ScrollViewer scroll) => States.TryGetValue(scroll, out var state) && state.Running;
    private static void Frame(ScrollViewer scroll, State state, TopLevel top, TimeSpan now)
    {
        if (!state.Running) return;
        if (Math.Abs(scroll.Offset.Y - state.Set) > 1) { state.Running = false; return; }
        // The first frame: a sixtieth of a second (Avalonia's frames have nothing before them to count from).
        var seconds = state.Last is { } last ? (now - last).TotalSeconds : 1 / 60d; state.Last = now;
        state.Set = state.Motion.Step(Math.Clamp(seconds, 0, .1), Maximum(scroll));
        scroll.Offset = new Vector(scroll.Offset.X, state.Set);
        if (state.Motion.Moving && scroll.IsEffectivelyVisible) top.RequestAnimationFrame(next => Frame(scroll, state, top, next));
        else state.Running = false;
    }
    private static double Maximum(ScrollViewer scroll) => Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
}

/// <summary>Converts a hue to the placeholder tone.</summary>
internal static class HsvColor
{
    public static Color ToRgb(double hue, double saturation, double value) => new Avalonia.Media.HsvColor(1, hue, saturation, value).ToRgb();
}

/// <summary>
/// The right-click menus of the window, as on Windows: a right click on a line chooses it too (macOS's own menus and
/// Windows' do; Avalonia's only take the left button: the menu stayed, the line did nothing), and while one is open, a
/// page that would draw its cards again waits for it to close (<see cref="WhenClosed"/>): the card under the menu
/// taken away closed the menu under the pointer (Avalonia closes a menu whose control leaves the window).
/// </summary>
public static class Menus
{
    private static int _open;
    private static readonly List<Action> Waiting = [];
    /// <summary>A right-click menu shows.</summary>
    public static bool AnyOpen => _open > 0;

    /// <summary>Once, before the window opens.</summary>
    public static void Watch()
    {
        MenuBase.OpenedEvent.AddClassHandler<ContextMenu>((_, _) => _open++);
        MenuBase.ClosedEvent.AddClassHandler<ContextMenu>((_, _) =>
        {
            _open = Math.Max(0, _open - 1);
            if (_open > 0 || Waiting.Count == 0) return;
            // After the menu's own closing, and after the line's action (which may itself ask for a new drawing).
            Dispatcher.UIThread.Post(Flush, DispatcherPriority.Background);
        });
        InputElement.PointerReleasedEvent.AddClassHandler<MenuItem>(RightReleased, handledEventsToo: true);
    }
    /// <summary>
    /// <paramref name="draw"/> now, or once no menu shows: the same method asked three times while a menu is open runs once.
    /// </summary>
    public static void WhenClosed(Action draw)
    {
        if (!AnyOpen) { draw(); return; }
        if (!Waiting.Contains(draw)) Waiting.Add(draw);
    }
    private static void Flush()
    {
        if (AnyOpen) return;
        var due = Waiting.ToList(); Waiting.Clear();
        foreach (var draw in due) draw();
    }
    private static void RightReleased(MenuItem item, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Right || !item.IsEnabled || item.HasSubMenu || !item.IsPointerOver) return;
        e.Handled = true;
        // As a left click does: the menu closes, then the line acts.
        (item.FindLogicalAncestorOfType<ContextMenu>() ?? item.Parent as ContextMenu)?.Close();
        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    }
}
