using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Core.Family;
using Mira.Mac.Services;
using static Mira.Core.Lang;
using static Mira.Mac.Views.SettingUi;

namespace Mira.Mac.Views;

// Réglages and Aide, one window over Mira, as on Windows (choice of ogsas, 2026-11-12): on the left, Réglages | Aide, a
// search and the list (SettingsPage.List.cs); on the right, the page open, the one last seen opened again. Behind it, a still and blurred picture of the app (MainWindow.Sheet.cs).
public sealed partial class SettingsPage
{
    /// <summary>Aide's topics: the shortcuts and « Inviter un ami », shown in the window; the others open what they name.</summary>
    private static IReadOnlyList<(string Key, string Title, string Icon, bool Outside)> HelpTopics =>
    [
        ("keys", L("Raccourcis clavier", "Keyboard shortcuts"), "keyboard", false),
        ("friend", FriendReach.HelpTitle, "users", false),
        ("settings", SettingTexts.HelpTitle, "sliders", false),
        ("whatsnew", L("Nouveautés de Mira", "What’s new in Mira"), "sparkle", false),
        ("online", L("Guide en ligne", "Online guide"), "globe", true),
        ("report", L("Exporter un rapport…", "Export a report…"), "warning", false),
    ];
    private static string _lastTab = SettingsList.First;
    /// <summary>What the next Réglages opens on, once: a page, or a section that became a part of one (<see cref="OpenAt"/>).</summary>
    private static string? _wanted;
    private readonly Dictionary<string, Button> _helpButtons = [];
    private readonly StackPanel _helpList = new() { Spacing = 2 };
    private readonly ScrollViewer _tabScroll = new();
    /// <summary>For the self-check: the page that scrolls beside the list.</summary>
    public ScrollViewer PageScroll => _tabScroll;
    private readonly ContentControl _tabBody = new();
    private readonly TextBlock _tabTitle = new() { FontSize = 24, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _tabAbout = new() { FontSize = 14, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBox _search = new() { FontSize = 13, Padding = new Thickness(9, 10, 12, 10) };
    private readonly Button _toSettings = new(), _toHelp = new();
    /// <summary>Réglages | Aide: its pill slides from one to the other (<see cref="Segmented"/>).</summary>
    private readonly Segmented _turn;
    /// <summary>Réglages | Aide, for the self-check.</summary>
    public Segmented Turn => _turn;
    private readonly TextBlock _foot = new() { FontSize = 11, Foreground = Ui.Faint, TextWrapping = TextWrapping.Wrap };
    private readonly Border _window = new();
    /// <summary>Aide's shortcuts, one line each, found by its search: the line, then its group's label and card.</summary>
    private readonly List<(Control Line, string Words, Control Group)> _keyLines = [];
    private readonly StackPanel _keys = new() { Spacing = 10 };

    /// <summary>The page shown, by its tag (<see cref="SettingsList.Pages"/>).</summary>
    public string CurrentTab { get; private set; } = _lastTab;
    /// <summary>Aide's topic shown (« keys », « friend », « settings »), or null on Réglages.</summary>
    public string? HelpTopic { get; private set; }
    /// <summary>What the search holds (for the self-check).</summary>
    public string Search => _search.Text ?? "";
    /// <summary>The settings the search found, by page (for the self-check).</summary>
    public IReadOnlyDictionary<string, int> Found => _found;
    private readonly Dictionary<string, int> _found = [];

    private Control Layout(MainWindow shell, string? help)
    {
        // —— The list: Réglages | Aide, the search, the pages ——
        BuildList();
        // Away from home's state, and the home's profiles, beside their names (SettingsPage.Away.cs).
        MarkPeople(); FollowAnime();
        // « Sécurité »: an administrator's, its dot amber while something is to fix (SettingsPage.Security.cs).
        _tabButtons["security"].IsVisible = false; SecuritySection();
        var moreLabel = new TextBlock { Text = L("Plus", "More"), FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Ui.Faint, Margin = new Thickness(14, 16, 0, 4) };
        foreach (var (key, title, icon, outside) in HelpTopics)
        {
            if (key == "whatsnew") _helpList.Children.Add(moreLabel);
            var button = NavButton(title, icon, outside);
            button.Click += (_, _) => { if (!Again(key is "keys" or "friend" or "settings" && HelpTopic == key)) OpenTopic(key); };
            _helpButtons[key] = button; _helpList.Children.Add(button);
        }
        // The family, friends, « Loin de chez toi », « Soin de la bibliothèque » and « Jellyfin » are listed while one of their
        // sections shows. « Jellyfin » for any administrator: who watches what is asked only while it shows. A server that
        // stopped answering takes nothing out of the list: its pages say so (ShowPage).
        string[] kept = ["family", "sharing", "away", "care", "jellyfin"];
        void Listed()
        {
            // A search puts lines away, never the sections: read once it is over (EndSearch).
            if (_searching) return;
            foreach (var key in kept)
            {
                var any = _tabs[key].Children.Any(Holds) || key == "jellyfin" && _jellyfinAdmin;
                if (any || !Shell.NotAnswering) _tabButtons[key].IsVisible = any;
            }
            var titles = Fix.Section.IsVisible ? Fix.Count : 0;
            Mark("care", titles > 0 ? titles.ToString(Lang.Culture) : null, null, titles > 0 ? Lang.Count(titles, "titre à corriger", "titres à corriger", "title to fix", "titles to fix") : null);
        }
        _listed = Listed;
        foreach (var key in kept)
            foreach (var section in _tabs[key].Children.SelectMany(x => x is SettingGroup group ? group.Rows.Prepend(x) : [x])) section.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) Listed(); };
        Listed();

        // Each with its glyph, as on Windows (SheetSwitch): the cog and the question mark, in the part's ink.
        foreach (var (button, words, glyph) in new[] { (_toSettings, L("Réglages", "Settings"), "settings"), (_toHelp, L("Aide", "Help"), "help") })
        {
            button.Tag = words;
            button.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Icon(glyph, 16) { Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = words, VerticalAlignment = VerticalAlignment.Center } } }; button.HorizontalAlignment = HorizontalAlignment.Stretch; button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Padding = new Thickness(10, 7); button.FontSize = 13; button.FontWeight = FontWeight.SemiBold; button.CornerRadius = new CornerRadius(9);
            button.BorderThickness = new Thickness(1);
        }
        _toSettings.Click += (_, _) => { if (HelpTopic is not null) ShowSettingsSide(); };
        _toHelp.Click += (_, _) => { if (HelpTopic is null) ShowHelp("keys"); };
        var switcher = new Squircle { Background = Ui.Brush("#161616"), CornerRadius = Ui.RadiusCard, Padding = new Thickness(3), Child = _turn, Margin = new Thickness(0, 0, 0, 12) };

        _search.TextChanged += (_, _) => Searched();
        _search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; OpenFirstFound(); }
            else if (e.Key == Key.Down && HelpTopic is null) { e.Handled = true; FirstFocusable(_tabBody)?.Focus(NavigationMethod.Directional); }
        };
        // The magnifier inside the field, as on Windows: a glyph, never text (Dim).
        _search.InnerLeftContent = new Icon("search", 16) { Foreground = Ui.Dim, Margin = new Thickness(13, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        var keycap = Keycap("⌘F");
        keycap.HorizontalAlignment = HorizontalAlignment.Right; keycap.Margin = new Thickness(0, 0, 9, 0); keycap.IsHitTestVisible = false;
        _search.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty || e.Property == IsFocusedProperty) keycap.IsVisible = string.IsNullOrEmpty(_search.Text) && !_search.IsFocused; };
        var searchBox = new Grid { Margin = new Thickness(0, 0, 0, 12), Children = { _search, keycap } };

        // Mira's version, under Aide only: Réglages has it in « Général ».
        var foot = _foot; foot.Margin = new Thickness(6, 12, 0, 0);
        var lists = new Panel { Children = { _settingsList, _helpList } };
        var side = new DockPanel { Margin = new Thickness(14, 18, 14, 16) }; _side = side;
        DockPanel.SetDock(switcher, Dock.Top); side.Children.Add(switcher);
        DockPanel.SetDock(searchBox, Dock.Top); side.Children.Add(searchBox);
        DockPanel.SetDock(foot, Dock.Bottom); side.Children.Add(foot);
        var sections = new ScrollViewer { Content = lists };
        side.Children.Add(sections);
        // The foot goes while the sections do not fit above it, so that the last ones show without scrolling in a short window.
        var room = 0d;
        sections.ScrollChanged += (_, e) =>
        {
            if (HelpTopic is null || e.ExtentDelta.Y == 0 && e.ViewportDelta.Y == 0) return;
            if (foot.IsVisible && foot.Bounds.Height > 0) room = foot.Bounds.Height + foot.Margin.Top + foot.Margin.Bottom;
            var keep = SheetWindow.FootShown(foot.IsVisible, sections.Extent.Height, sections.Viewport.Height, room);
            if (keep != foot.IsVisible) foot.IsVisible = keep;
        };
        var sideBack = new Border { Background = Ui.SheetSide, BorderBrush = Ui.Brush("#1F1F1F"), BorderThickness = new Thickness(0, 0, 1, 0), Child = side };
        // Its own left corners, those of the window inside its edge: otherwise its fill may cover the window's edge there.
        sideBack.CornerRadius = new CornerRadius(19, 0, 0, 19);

        // —— The section open: its title and line, Échap and the cross, then its settings ——
        Avalonia.Automation.AutomationProperties.SetHeadingLevel(_tabTitle, 1);
        var close = Ui.IconButton("close", L("Fermer · Échap", "Close · Esc"), shell.CloseSettingsWindow, size: 17, name: L("Fermer", "Close"));
        close.Width = close.Height = 36; close.CornerRadius = new CornerRadius(18); close.Background = Ui.Raised;
        var corner = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Top, Children = { Keycap(L("Échap", "Esc")), close } };
        corner.Children[0].VerticalAlignment = VerticalAlignment.Center;
        var head = new DockPanel { Margin = new Thickness(38, 30, 22, 0) };
        DockPanel.SetDock(corner, Dock.Right); head.Children.Add(corner);
        _action.Classes.Add("primary"); _action.Padding = new Thickness(16, 8); _action.FontSize = 13; _action.VerticalAlignment = VerticalAlignment.Top; _action.Margin = new Thickness(0, 1, 18, 0);
        DockPanel.SetDock(_action, Dock.Right); head.Children.Add(_action);
        head.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 20, 0), Children = { _tabTitle, _tabAbout } });
        // Its lines at most 940 wide, as on Windows: a description across a whole screen is hard to follow.
        var page = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 14, 26), Children = { _tabBody } };
        _tabScroll.Content = page;
        EdgeFade.KeepClear(page, new Thickness(0, 12));
        _tabScroll.Margin = new Thickness(38, 22, 8, 0);
        _tabScroll.SizeChanged += (_, e) => page.Width = Math.Max(0, Math.Min(940, e.NewSize.Width - 14));
        var body = new DockPanel();
        DockPanel.SetDock(head, Dock.Top); body.Children.Add(head);
        body.Children.Add(_tabScroll);

        var inside = new Grid { ColumnDefinitions = new ColumnDefinitions("262,*") };
        inside.Children.Add(sideBack);
        Grid.SetColumn(body, 1); inside.Children.Add(body);
        _window.Child = inside;
        _window.Background = Ui.Surface; _window.BorderBrush = Ui.Line; _window.BorderThickness = new Thickness(1);
        _window.CornerRadius = Ui.RadiusSheet; _window.ClipToBounds = true;
        _window.MaxWidth = 1180; _window.MaxHeight = 840;
        _window.Margin = new Thickness(44, Math.Max(52, shell.TitleBarInset + 22), 44, 36);

        // —— Behind it: the app as it was, blurred and dimmed; a click there closes the window ——
        var scrim = new Border { Background = Ui.Brush(shell.SheetBackdrop is null ? "#F2000000" : "#80000000") };
        var pressed = false;
        scrim.PointerPressed += (_, e) => { pressed = true; e.Handled = true; };
        scrim.PointerReleased += (_, e) => { if (!pressed) return; pressed = false; e.Handled = true; shell.CloseSettingsWindow(); };
        var root = new Grid();
        if (shell.SheetBackdrop is { } picture) root.Children.Add(new Image { Source = picture, Stretch = Stretch.Fill, IsHitTestVisible = false });
        root.Children.Add(scrim);
        root.Children.Add(_window);
        KeyboardNavigation.SetTabNavigation(_window, KeyboardNavigationMode.Cycle);

        BuildKeys();
        if (help is not null) ShowHelp(help);
        else ShowSettingsSide();
        return root;
    }

    /// <summary>Something to set shows there: a card is there for its rows, never for what the last press said.</summary>
    private static bool Holds(Control part) => part.IsVisible && part switch
    {
        SettingGroup group => group.Rows.Any(x => !SettingGroup.GetJoined(x) && Holds(x)),
        ISettingRow => true,
        Decorator { Child: SettingGroup within } => Holds(within),
        _ => true,
    };

    /// <summary>A button of the window's list: its icon, its name, room on the right for what the search found there.</summary>
    private static Button NavButton(string title, string icon, bool outside)
    {
        var row = new DockPanel();
        var count = new Squircle { Background = Ui.Raised2, CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1, 7, 2), VerticalAlignment = VerticalAlignment.Center, IsVisible = false, Child = new TextBlock { FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Ui.TextTertiary } };
        DockPanel.SetDock(count, Dock.Right); row.Children.Add(count);
        if (outside) { var arrow = new Icon("external", 14) { VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(arrow, Dock.Right); row.Children.Add(arrow); }
        var glyph = new Icon(icon, 18) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        DockPanel.SetDock(glyph, Dock.Left); row.Children.Add(glyph);
        row.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var button = new Button
        {
            Content = row, Classes = { "quiet" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(14, 10), FontWeight = FontWeight.Normal, FontSize = 14, Tag = title,
        };
        Avalonia.Automation.AutomationProperties.SetName(button, title);
        return button;
    }
    private static void ShowCount(Button button, int count)
    {
        if (button.Content is not DockPanel { Children: [Decorator { Child: TextBlock text } badge, ..] }) return;
        badge.IsVisible = count > 0; text.Text = count.ToString(Lang.Culture);
    }
    /// <summary>The list: the page shown lit (as the rail's), the others quiet.</summary>
    private static void Light(Dictionary<string, Button> buttons, string? shown)
    {
        foreach (var (name, button) in buttons)
        {
            var on = name == shown;
            button.Classes.Set("on", on); button.Classes.Set("quiet", !on);
            NameNav(button);
        }
    }
    private static void NameNav(Button button)
    {
        var words = (string)button.Tag!;
        Avalonia.Automation.AutomationProperties.SetName(button, button.Classes.Contains("on") ? L($"{words}, affiché", $"{words}, shown") : words);
    }
    /// <summary>A key as a cap (« ⌘F », « Esc »): ⌘ drawn by Mira, centred on the letter's height beside it.</summary>
    private static Border Keycap(string text)
    {
        var label = new TextBlock { Text = text.TrimStart('⌘'), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Ui.Faint, VerticalAlignment = VerticalAlignment.Center };
        Control content = label;
        if (text.StartsWith('⌘'))
        {
            // The ⌘'s ink (16.5 of its 24) as tall as a capital of Nunito at this size (0.705 em), on the capitals' middle.
            var command = new Icon("command", 11.5) { Foreground = Ui.Faint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 1, 0) };
            content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, Children = { command, label } };
        }
        content.HorizontalAlignment = HorizontalAlignment.Center; content.VerticalAlignment = VerticalAlignment.Center;
        Avalonia.Automation.AutomationProperties.SetName(content, text);
        return new()
        {
            MinWidth = 26, Height = 24, Padding = new Thickness(7, 0), CornerRadius = Ui.RadiusSmall, VerticalAlignment = VerticalAlignment.Center,
            Background = Ui.Raised, BorderBrush = Ui.TrackPill, BorderThickness = new Thickness(1), Child = content,
        };
    }
    /// <summary>Réglages | Aide: the side shown, its switch lit.</summary>
    private void Side(bool help)
    {
        _settingsList.IsVisible = !help; _helpList.IsVisible = help;
        _turn.Select(help ? 1 : 0);
        foreach (var (button, on) in new[] { (_toSettings, !help), (_toHelp, help) })
            Avalonia.Automation.AutomationProperties.SetName(button, on ? L($"{button.Tag}, affiché", $"{button.Tag}, shown") : (string)button.Tag!);
        _search.Watermark = help ? L("Rechercher dans l’aide", "Search help") : L("Rechercher un réglage", "Search settings");
        Avalonia.Automation.AutomationProperties.SetName(_search, _search.Watermark);
        _foot.IsVisible = help;
        _foot.Text = L($"Mira {Updates.Current} · Jellyfin + mpv · l’aide s’ouvre aussi par ⌘/.", $"Mira {Updates.Current} · Jellyfin + mpv · help also opens with ⌘/.");
    }

    /// <summary>Réglages, on the section last seen (or the one a notice asked for, <see cref="OpenAt"/>).</summary>
    public void ShowSettingsSide()
    {
        var was = HelpTopic is not null;
        HelpTopic = null;
        if (was) _search.Text = ""; _searched = "";
        Side(false);
        var tab = _wanted ?? _lastTab; _wanted = null;
        Show(Has(SettingsList.Page(tab)) ? tab : SettingsList.First);
    }
    /// <summary>
    /// A section or topic chosen again while it shows, nothing searched: back to its top, nothing drawn again, as the rail's
    /// page chosen again (ogsas, 2026-11-13: each click on the tab shown made it again).
    /// </summary>
    private bool Again(bool shown)
    {
        if (!shown || !string.IsNullOrEmpty(_search.Text)) return false;
        Glide.ToTop(_tabScroll); return true;
    }
    /// <summary>Pages drawn so far, for the self-check.</summary>
    internal int Drawn { get; private set; }
    /// <summary>The section open before the page was made again, or on its top again.</summary>
    public override void ShowAgain() { if (HelpTopic is not null || _lastTab != CurrentTab) ShowSettingsSide(); else Glide.ToTop(_tabScroll); }
    /// <summary>The page the next Réglages opens on (a notice that names a setting).</summary>
    public static void OpenAt(string key) => _wanted = key;
    /// <param name="key">A page, or a section of before (<see cref="SettingsList.Page"/>): its page, where its settings went.</param>
    public void Show(string key)
    {
        var page = SettingsList.Page(key);
        if (!_tabs.ContainsKey(page)) return;
        if (HelpTopic is not null) { HelpTopic = null; _search.Text = ""; _searched = ""; Side(false); }
        EndSearch();
        _groupFolded = false;
        CurrentTab = _lastTab = page; Drawn++;
        _tabTitle.Text = SettingsList.Place(page).Name;
        // Its name says it all, but for what Mira promises about privacy.
        Describe(page == "privacy" ? Privacy.Summary : "");
        // Drawn each time it opens: a switch changed in another page shows as it is (SettingsPage.Privacy.cs).
        if (page == "privacy") DrawPrivacy();
        ShowPage(); ShowList();
        _tabScroll.Offset = default;
        BringNavIntoView(page);
        // A section that became a part of a page: that part in view.
        if (key == "report" && _recap.IsVisible) { _recap.IsExpanded = true; ShowPart(_recap); }
        if (key is "audio" or "subtitles") ShowPart(_languages);
        void ShowPart(Control part) => Dispatcher.UIThread.Post(() => { if (part.IsEffectivelyVisible) part.BringIntoView(new Rect(0, 0, part.Bounds.Width, Math.Max(part.Bounds.Height, _tabScroll.Viewport.Height))); }, DispatcherPriority.Loaded);
    }

    /// <summary>The window comes in over the picture of the app: the picture fades in, the window rises a little (MainWindow.OpenSheet).</summary>
    public void Enter()
    {
        Opacity = 0;
        _window.RenderTransform = TransformOperations.Parse("translateY(14px)");
        Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Motion.Normal) }];
        _window.Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(Motion.Slow), Easing = new Avalonia.Animation.Easings.CubicEaseOut() }];
        Dispatcher.UIThread.Post(() => { Opacity = 1; _window.RenderTransform = TransformOperations.Parse("translateY(0px)"); }, DispatcherPriority.Loaded);
    }

    // —— Aide ——
    /// <summary>Aide on <paramref name="key"/>: the shortcuts or « Inviter un ami » in the window; the others open what they name, the window staying.</summary>
    public void ShowHelp(string key)
    {
        if (HelpTopic is null) { EndSearch(); _search.Text = ""; _searched = ""; Side(true); }
        if (key is not ("keys" or "friend" or "settings")) { HelpTopic ??= "keys"; ShowKeys(); OpenTopic(key); return; }
        OpenTopic(key);
    }
    /// <summary>
    /// « Inviter un ami » (ogsas, 2026-11-18: « toujours à portée de main »): the guide of « Amis » for « ton ami »,
    /// made again each time; its buttons turn the window over to « Amis ».
    /// </summary>
    private void ShowFriendHelp()
    {
        HelpTopic = "friend";
        Light(_helpButtons, "friend");
        _tabTitle.Text = FriendReach.HelpTitle;
        Describe(FriendReach.HelpAbout);
        _tabBody.Content = Friend.HelpGuide(device =>
        {
            Show("sharing");
            var target = device ? _devices : Friend.Section;
            if (device) _devices.IsExpanded = true; else Friend.Open();
            if (target is { IsVisible: true }) Dispatcher.UIThread.Post(() => { target.BringIntoView(); FirstFocusable(target)?.Focus(NavigationMethod.Directional); }, DispatcherPriority.Loaded);
        });
        _tabScroll.Offset = default;
    }
    /// <summary>« Les réglages expliqués »: under each setting's name, what its line has no room for (<see cref="SettingTexts.Explained"/>).</summary>
    private void ShowSettingsHelp()
    {
        HelpTopic = "settings";
        Light(_helpButtons, "settings");
        _tabTitle.Text = SettingTexts.HelpTitle;
        Describe(SettingTexts.HelpAbout);
        _tabBody.Content = SettingCard("", SettingTexts.Explained(mac: true).Select(x =>
        {
            var name = new TextBlock { Text = x.Name, FontSize = 14, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
            Avalonia.Automation.AutomationProperties.SetHeadingLevel(name, 2);
            return SettingBody(name, SettingNote(x.Text, top: 4));
        }));
        _tabScroll.Offset = default;
    }
    private void ShowKeys()
    {
        HelpTopic = "keys";
        Light(_helpButtons, "keys");
        _tabTitle.Text = L("Raccourcis clavier", "Keyboard shortcuts");
        Describe(L("Les touches que Mira lit sur un Mac, partout puis pendant la lecture.", "The keys Mira reads on a Mac, everywhere and then while playing."));
        _tabBody.Content = _keys;
        _tabScroll.Offset = default;
    }
    private void OpenTopic(string key)
    {
        switch (key)
        {
            case "keys": ShowKeys(); break;
            case "friend": ShowFriendHelp(); break;
            case "settings": ShowSettingsHelp(); break;
            case "whatsnew": Shell.ShowWhatsNew(WhatsNew.Recent(Updates.Current)); break;
            case "online": Updates.Open(MainWindow.Guide); break;
            case "report": _ = Shell.ExportReportAsync(); break;
        }
    }
    /// <summary>Two even columns, each row as tall as its own lines: one on two lines (a small window) does not spread the others.</summary>
    private sealed class KeyLines : Panel
    {
        private IEnumerable<Control[]> Rows => Children.Where(x => x.IsVisible).Chunk(2);
        protected override Size MeasureOverride(Size availableSize)
        {
            var (half, wide, high) = (new Size(availableSize.Width / 2, double.PositiveInfinity), 0d, 0d);
            foreach (var row in Rows)
            {
                foreach (var line in row) { line.Measure(half); wide = Math.Max(wide, line.DesiredSize.Width); }
                high += row.Max(x => x.DesiredSize.Height);
            }
            return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : 2 * wide, high);
        }
        protected override Size ArrangeOverride(Size finalSize)
        {
            var (half, top) = (finalSize.Width / 2, 0d);
            foreach (var row in Rows)
            {
                var high = row.Max(x => x.DesiredSize.Height);
                for (var i = 0; i < row.Length; i++) row[i].Arrange(new Rect(i * half, top, half, high));
                top += high;
            }
            return finalSize;
        }
    }
    /// <summary>The shortcuts by group, each on its card, two columns of keycaps; each line found by the search.</summary>
    private void BuildKeys()
    {
        foreach (var (group, lines) in MainWindow.Shortcuts)
        {
            var label = new TextBlock { Text = group, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Ui.Faint, Margin = new Thickness(4, 6, 0, 0) };
            Avalonia.Automation.AutomationProperties.SetHeadingLevel(label, 2);
            var grid = new KeyLines();
            var card = Card(grid); card.Classes.Add("setting");
            var holder = Ui.Column(10, label, card);
            foreach (var (keys, text) in lines)
            {
                var line = MainWindow.ShortcutLine(keys, text);
                grid.Children.Add(line);
                _keyLines.Add((line, string.Join(" ", keys) + " " + text + " " + group, holder));
            }
            _keys.Children.Add(holder);
        }
    }

    // —— The search: every page's lines that answer, kept where they are (their switches and lists work there), each page
    // under where it is (« Server › Security », which opens it); a page whole only when its own name was typed and none of
    // its lines answers. Sections Mira shows or hides by itself (an administrator's) keep doing so: only the lines are hidden ——
    private readonly Dictionary<Control, bool> _hidden = [];
    private readonly Dictionary<SettingFold, bool> _searchOpened = [];
    private readonly StackPanel _results = new() { Spacing = 10 };
    private bool _searching;

    /// <summary>For the self-check: <paramref name="text"/> typed in the search.</summary>
    public void SearchFor(string text) { _search.Text = text; Searched(); }
    /// <summary>For the self-check: Entrée in the search.</summary>
    public void OpenFoundForCheck() => OpenFirstFound();
    /// <summary>For the self-check: the shortcuts Aide shows.</summary>
    public int KeysShown => _keyLines.Count(x => x.Line.IsVisible && x.Group.IsVisible);
    /// <summary>⌘F in the window: its own search, not the library's.</summary>
    public void FocusSearch() { _search.Focus(); _search.SelectAll(); }
    /// <summary>Échap with something typed in the search: the search goes first, then the window.</summary>
    public bool ClearSearch()
    {
        if (string.IsNullOrEmpty(_search.Text)) return false;
        _search.Text = ""; _search.Focus();
        // Avalonia says TextChanged later: the window is as it should be now, for the Échap that may follow at once.
        Searched();
        return true;
    }
    private string? _searched;
    private void Searched()
    {
        var query = (_search.Text ?? "").Trim();
        // Said again by TextChanged after a change already shown.
        if (query == _searched) return;
        _searched = query;
        if (HelpTopic is not null) { SearchKeys(query); return; }
        if (query.Length == 0) { EndSearch(); Show(CurrentTab); ServerChanged(); return; }
        // Drawn when shown: found there too, without having been opened first, as on Windows.
        if (!_searching && _tabs["privacy"].Children.Count == 0) DrawPrivacy();
        _searching = true; ShowList(); ShowAction();
        foreach (var (fold, open) in _searchOpened) fold.IsExpanded = open;
        _searchOpened.Clear();
        foreach (var (element, shown) in _hidden) element.IsVisible = shown;
        _hidden.Clear(); _found.Clear();
        _tabBody.Content = null; _results.Children.Clear();
        var total = 0;
        foreach (var place in Places)
        {
            var tab = _tabs[place.Tag];
            // What the server keeps cannot be changed while it doesn't answer: not found either.
            var count = 0;
            if (Has(place.Tag) && !(Shell.NotAnswering && SettingsList.NeedsServer(place.Tag)))
            {
                var before = _hidden.Keys.ToHashSet();
                foreach (var part in tab.Children.ToList()) count += SearchRow(part, query);
                if (count == 0 && SettingsList.Names(place.Tag, query))
                {
                    foreach (var part in _hidden.Keys.Where(x => !before.Contains(x)).ToList()) { part.IsVisible = _hidden[part]; _hidden.Remove(part); }
                    count = tab.Children.Sum(Lines);
                }
            }
            _found[place.Tag] = count;
            if (count == 0) continue;
            _results.Children.Add(Crumb(place.Tag, first: total == 0));
            _results.Children.Add(tab);
            total += count;
        }
        _tabTitle.Text = total == 0 ? L("Aucun résultat", "No results") : Lang.Count(total, "résultat", "résultats", "result", "results");
        Describe("");
        if (total == 0) _results.Children.Add(NothingFound(query));
        _tabBody.Content = _results;
        _tabScroll.Offset = default;
    }
    /// <summary>The lines a row holds, itself counted once when it is one.</summary>
    private static int Lines(Control row) => !row.IsVisible ? 0 : row is SettingGroup group ? group.Rows.Sum(Lines) : row is Decorator { Child: SettingGroup within } ? Lines(within) : SettingGroup.GetJoined(row) ? 0 : 1;
    /// <summary>Where the lines under it are, « Server › Security »: a press opens that page.</summary>
    private Button Crumb(string tag, bool first)
    {
        var path = SettingsList.Path(tag, Has);
        var crumb = new Button
        {
            Classes = { "quiet" }, Padding = new Thickness(10, 4, 8, 4), Margin = new Thickness(-8, first ? 0 : 12, 0, -4), HorizontalAlignment = HorizontalAlignment.Left,
            Content = Ui.Row(6, new TextBlock { Text = path, FontSize = 13, FontWeight = FontWeight.SemiBold }, new Icon("down", 11) { Margin = new Thickness(0, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = RelativePoint.Center, RenderTransform = new RotateTransform(-90) }),
        };
        Avalonia.Automation.AutomationProperties.SetName(crumb, path); Avalonia.Automation.AutomationProperties.SetHeadingLevel(crumb, 2);
        crumb.Click += (_, _) => { _search.Text = ""; _searched = ""; Show(tag); };
        return crumb;
    }
    private static StackPanel NothingFound(string query) => new()
    {
        Margin = new Thickness(0, 72, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
        Children =
        {
            new Icon("search", 28) { Foreground = Ui.TextSecondary, HorizontalAlignment = HorizontalAlignment.Center },
            new TextBlock { Text = SettingsList.Nothing(query), FontSize = 16, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 4) },
            new TextBlock { Text = SettingsList.NothingAbout, FontSize = 13, Foreground = Ui.Muted, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap },
        },
    };
    /// <summary>Back to the page open before the search, everything as it was.</summary>
    private void EndSearch()
    {
        if (!_searching) return;
        _searching = false;
        foreach (var (element, shown) in _hidden) element.IsVisible = shown;
        _hidden.Clear(); _found.Clear();
        foreach (var (fold, open) in _searchOpened) fold.IsExpanded = open;
        _searchOpened.Clear();
        _tabBody.Content = null; _results.Children.Clear();
        _listed?.Invoke();
    }
    private void Hide(Control element) { if (!_hidden.ContainsKey(element)) _hidden[element] = element.IsVisible; element.IsVisible = false; }
    /// <summary>
    /// The rows of <paramref name="row"/> that speak of it kept, the others put away, as on Windows: a line found by its
    /// name or its words, one that unfolds whole when its own name is found, else opened on those found inside it, else
    /// found by its other words.
    /// </summary>
    private int SearchRow(Control row, string query, bool inside = false)
    {
        if (!row.IsVisible) return 0;
        if (row is SettingGroup group)
        {
            var count = 0; var shown = false;
            foreach (var line in group.Rows.ToList())
            {
                // What a press said stays with the line above it, never found on its own.
                if (SettingGroup.GetJoined(line) && line is not ISettingRow) { if (!shown) Hide(line); continue; }
                var here = SearchRow(line, query, inside); shown = here > 0; count += here;
            }
            return count;
        }
        if (row is SettingFold fold)
        {
            if (SheetWindow.Matches(fold.Title, query)) return 1;
            var before = _hidden.Keys.ToHashSet();
            var found = fold.Content is { } content ? SearchRow(content, query, inside: true) : 0;
            if (SettingsList.FoundWhole(false, found, () => Found(Words(fold), query)))
            {
                // Found as itself: whole again inside, and closed.
                foreach (var part in _hidden.Keys.Where(x => !before.Contains(x)).ToList()) { part.IsVisible = _hidden[part]; _hidden.Remove(part); }
                return 1;
            }
            if (found == 0) { Hide(fold); return 0; }
            _searchOpened.TryAdd(fold, fold.IsExpanded); fold.IsExpanded = true;
            return found;
        }
        // A button on its own at a page's end is one: « Sign out ».
        if (row is SettingLine or Button || row.Classes.Contains("setting"))
        {
            // A note inside a fold is no setting, as on Windows: only what one can press or fill there is found.
            if (Found(Words(row, controls: inside && row is not ISettingRow), query)) return 1;
            Hide(row); return 0;
        }
        // A row held by another that shows or hides it (the friends' lines, « Family and friends » of « Away from home »).
        if (row is Decorator { Child: SettingGroup or SettingLine or SettingFold } holder)
        {
            var held = SearchRow((Control)holder.Child, query, inside);
            if (held == 0) Hide(row);
            return held;
        }
        Hide(row); return 0;
        static bool Found((string Name, string Details) words, string query) => SheetWindow.Matches(words.Name, words.Details, query);
    }
    /// <summary>
    /// Everything a card says, its name (its first text, the names of its controls) apart from its details (its other
    /// lines, what its lists show), for <see cref="SheetWindow.Matches(string, string, string)"/>: « mini » never finds a
    /// « …even minimized » in an explanation.
    /// </summary>
    /// <param name="controls">Only its controls are read, never its texts.</param>
    private static (string Name, string Details) Words(Control root, bool controls = false)
    {
        if (root is ISettingRow setting)
            return (setting.Title + " " + setting.SearchWords, string.Join(" ", new[] { setting.About, setting.State }.Concat(
                root is SettingLine { Control: ComboBox list } ? list.Items.OfType<ComboBoxItem>().Select(x => x.Content as string ?? "") : [])));
        List<string> name = [], details = [];
        var titled = false;
        foreach (var part in root.GetLogicalDescendants())
        {
            if (controls && part is TextBlock && part.FindLogicalAncestorOfType<Button>() is null) continue;
            if (part is TextBlock { Text: { Length: > 0 } text }) { (titled ? details : name).Add(text); titled = true; }
            else if (part is Control control && Avalonia.Automation.AutomationProperties.GetName(control) is { Length: > 0 } said) name.Add(said);
        }
        return (string.Join(" ", name), string.Join(" ", details));
    }
    /// <summary>Entrée: the first setting found, in its own section.</summary>
    private void OpenFirstFound()
    {
        if (HelpTopic is not null) return;
        var first = Places.FirstOrDefault(x => _found.GetValueOrDefault(x.Tag) > 0)?.Tag;
        if (first is null) return;
        // The first line found, or the first inside the one opened for it, which stays open.
        // A line that only says something (« MyAnimeList », nothing to connect yet) is passed over: nothing to press there.
        var cards = _tabs[first].GetLogicalDescendants().OfType<Control>().Where(x => x is ISettingRow && x.IsEffectivelyVisible && (x is not SettingFold fold || !_searchOpened.ContainsKey(fold))).ToList();
        var card = cards.FirstOrDefault(x => FirstFocusable(x) is not null) ?? cards.FirstOrDefault();
        var opened = _searchOpened.Keys.Where(x => card is not null && x.IsLogicalAncestorOf(card)).ToList();
        _search.Text = ""; _searched = "";
        Show(first);
        // A page drawn again as it opens (« Anime lists ») has other lines by now: the same ones, by their names.
        Control Now(Control row) => !_tabs[first].IsLogicalAncestorOf(row) && row is ISettingRow { Title: { Length: > 0 } title }
            ? _tabs[first].GetLogicalDescendants().OfType<Control>().FirstOrDefault(x => x is ISettingRow there && there.Title == title) ?? row : row;
        void Unfold() { foreach (var fold in opened) if (Now(fold) is SettingFold there) there.IsExpanded = true; }
        Unfold();
        // Looked for again then: Jellyfin's answer may have drawn the page once more meanwhile (as on Windows).
        if (card is not null) Dispatcher.UIThread.Post(() => { Unfold(); var row = Now(card); row.BringIntoView(); FirstFocusable(row)?.Focus(NavigationMethod.Directional); }, DispatcherPriority.Loaded);
    }
    private static Control? FirstFocusable(Control root) => root.GetLogicalDescendants().OfType<Control>().FirstOrDefault(x => x.Focusable && x.IsEffectivelyVisible && x.IsEffectivelyEnabled && x is not TextBlock);
    /// <summary>Aide's search: the shortcuts that say what is typed, their groups with them.</summary>
    private void SearchKeys(string query)
    {
        // Nothing typed on « Inviter un ami »: it stays (the search only looks through the shortcuts).
        if (query.Length == 0 && HelpTopic is ("friend" or "settings")) return;
        var groups = new Dictionary<Control, int>();
        foreach (var (line, words, group) in _keyLines)
        {
            var found = SheetWindow.Matches(words, query);
            line.IsVisible = found;
            groups[group] = groups.GetValueOrDefault(group) + (found ? 1 : 0);
        }
        foreach (var (group, count) in groups) group.IsVisible = count > 0;
        var total = query.Length == 0 ? 0 : groups.Values.Sum();
        ShowCount(_helpButtons["keys"], total);
        if (HelpTopic != "keys") ShowKeys();
        _tabTitle.Text = query.Length == 0 ? L("Raccourcis clavier", "Keyboard shortcuts") : total == 0 ? L("Aucun résultat", "No results") : Lang.Count(total, "raccourci", "raccourcis", "shortcut", "shortcuts");
        Describe(query.Length == 0 ? L("Les touches que Mira lit sur un Mac, partout puis pendant la lecture.", "The keys Mira reads on a Mac, everywhere and then while playing.")
            : total == 0 ? L($"Aucun raccourci ne correspond à « {query} ».", $"No shortcut matches “{query}”.") : L($"Pour « {query} ».", $"For “{query}”."));
    }
}
