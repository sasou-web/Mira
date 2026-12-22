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
// search and the sections, what only the server's owner sees under « Ton serveur »; on the right, the section open, said
// in one line, the one last seen opened again. Behind it, a still and blurred picture of the app (MainWindow.Sheet.cs).
public sealed partial class SettingsPage
{
    private static IReadOnlyList<(string Key, string Title, string Icon, string About)> Tabs =>
    [
        ("home", L("L’essentiel", "Essentials"), "home", L("Mira en un coup d’œil, et les réglages qu’on change le plus.", "Mira at a glance, and the settings people change most.")),
        ("server", L("Compte", "Account"), "user", L("Ta photo, ton serveur Jellyfin, tes bibliothèques, et changer de compte.", "Your photo, your Jellyfin server, your libraries, and switching accounts.")),
        ("family", L("Famille & profils", "Family & profiles"), "home", L("Un mot de passe pour ta famille, puis « Qui regarde ? » : ses profils, leurs codes, ses appareils.", "One password for your family, then “Who’s watching?”: its profiles, their PINs, its devices.")),
        ("sharing", L("Amis & invités", "Friends & guests"), "users", L("Un compte pour un ami, un lien pour un invité, un appareil à autoriser.", "An account for a friend, a link for a guest, a device to let in.")),
        ("away", L("Loin de chez toi", "Away from home"), "globe", L("Regarder quand tu n’es pas sur le réseau de la maison : toi, ta famille, tes amis.", "Watching when you’re not on the home network: you, your family, your friends.")),
        ("security", SecurityText.Title, "lock", SecurityText.About),
        ("playback", L("Lecture", "Playback"), "play", L("Ce qui compte pendant que tu regardes.", "What matters while you watch.")),
        ("audio", L("Audio & sous-titres", "Audio & subtitles"), "subtitles", L("Les bonnes langues dès le premier épisode, et des sous-titres lisibles.", "The right languages from the very first episode, and readable subtitles.")),
        ("library", L("Accueil & bibliothèque", "Home & library"), "library", L("Ce que montrent l’accueil et les pages : rangées, spoilers, épisodes manquants, titres gardés sur ce Mac.", "What Home and the pages show: rows, spoilers, missing episodes, titles kept on this Mac.")),
        ("general", L("Général", "General"), "sliders", L("La langue de Mira, le mode canapé et ce que Mira te signale.", "Mira’s language, couch mode and what Mira tells you about.")),
        ("discord", "Discord", "status", L("Ce que tes amis voient sur ton profil Discord pendant que tu regardes.", "What your friends see on your Discord profile while you watch.")),
        ("anime", AnimeText.Title, "list", AnimeText.About),
        ("privacy", L("Confidentialité", "Privacy"), "shield", Privacy.Summary),
        ("updates", L("Mises à jour", "Updates"), "refresh", L("La version de Mira et ses mises à jour.", "Mira’s version and its updates.")),
        ("report", L("Ton bilan", "Your recap"), "clock", L("Ce que tu as regardé, sur tous tes appareils.", "What you’ve watched, on all your devices.")),
        ("care", L("Soin de la bibliothèque", "Library care"), "pencil", L("Ce qui garde ta bibliothèque en forme : titres à corriger, sous-titres.", "What keeps your library in shape: titles to fix, subtitles.")),
        ("jellyfin", L("Serveur Jellyfin", "Jellyfin server"), "server", L("Qui regarde quoi, et l’extension de Mira sur Jellyfin.", "Who is watching what, and Mira’s extension on Jellyfin.")),
    ];
    /// <summary>The sections only the server's owner has something in, listed under « Ton serveur ».</summary>
    private static readonly string[] ServerTools = ["care", "jellyfin"];
    /// <summary>« Toi et tes proches » (ogsas, 2026-11-20, maquette A « En tête de liste »): first, under « L’essentiel »; the family and friends for an administrator.</summary>
    private static readonly string[] PeopleTools = ["family", "sharing"];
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
    private static string _lastTab = "home";
    private readonly Dictionary<string, StackPanel> _tabs = [];
    private readonly Dictionary<string, Button> _tabButtons = [];
    private readonly Dictionary<string, Button> _helpButtons = [];
    private readonly StackPanel _settingsList = new() { Spacing = 2 };
    private readonly StackPanel _helpList = new() { Spacing = 2 };
    private readonly ScrollViewer _tabScroll = new();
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
    /// <summary>Said under the list of Réglages only: the Help has nothing to save.</summary>
    private readonly TextBlock _applies = new() { Text = L("Chaque changement s’applique et s’enregistre tout de suite.", "Each change applies and is saved at once."), FontSize = 11, Foreground = Ui.Faint, TextWrapping = TextWrapping.Wrap };
    private readonly Border _window = new();
    /// <summary>Aide's shortcuts, one line each, found by its search: the line, then its group's label and card.</summary>
    private readonly List<(Control Line, string Words, Control Group)> _keyLines = [];
    private readonly StackPanel _keys = new() { Spacing = 10 };

    /// <summary>The section shown: « home », « playback », « audio », « library », « general », « server », « privacy », « updates », « report », « sharing », « care » or « jellyfin ».</summary>
    public string CurrentTab { get; private set; } = _lastTab;
    /// <summary>Aide's topic shown (« keys », « friend », « settings »), or null on Réglages.</summary>
    public string? HelpTopic { get; private set; }
    /// <summary>What the search holds (for the self-check).</summary>
    public string Search => _search.Text ?? "";
    /// <summary>The settings the search found, by section (for the self-check).</summary>
    public IReadOnlyDictionary<string, int> Found => _found;
    private readonly Dictionary<string, int> _found = [];

    private Control Layout(MainWindow shell, string? help)
    {
        // —— The list: Réglages | Aide, the search, the sections ——
        var serverLabel = new TextBlock { Text = L("Ton serveur", "Your server"), FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Ui.Faint, Margin = new Thickness(14, 16, 0, 4) };
        Avalonia.Automation.AutomationProperties.SetHeadingLevel(serverLabel, 2);
        var peopleLabel = new TextBlock { Text = L("Toi et tes proches", "You & your people"), FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Ui.Faint, Margin = new Thickness(14, 2, 0, 4) };
        var miraLabel = new TextBlock { Text = "Mira", FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Ui.Faint, Margin = new Thickness(14, 16, 0, 4) };
        foreach (var label in new[] { peopleLabel, miraLabel }) Avalonia.Automation.AutomationProperties.SetHeadingLevel(label, 2);
        foreach (var (key, title, icon, _) in Tabs)
        {
            if (key == ServerTools[0]) _settingsList.Children.Add(serverLabel);
            if (key == "server") _settingsList.Children.Add(peopleLabel);
            if (key == "playback") _settingsList.Children.Add(miraLabel);
            var button = NavButton(title, icon, false);
            button.Click += (_, _) => { if (Again(HelpTopic is null && CurrentTab == key)) return; _search.Text = ""; _searched = ""; Show(key); };
            _tabButtons[key] = button; _settingsList.Children.Add(button);
            // « L’essentiel » apart from the sections, as on Windows.
            if (key == "home") _settingsList.Children.Add(new Border { Height = 1, Background = Ui.Brush("#1F1F1F"), Margin = new Thickness(12, 8, 12, 8) });
        }
        // « Ton bilan » is opened from the account's card of « L’essentiel »; the search still finds it.
        _tabButtons["report"].IsVisible = false;
        UpdateDot(_tabButtons["updates"]);
        // Away from home's state, and the home's profiles, beside their names (SettingsPage.Away.cs).
        MarkNav("away", () => (null, Dot(Shell.AwayNow)));
        MarkNav("family", () => (Shell.AwayFamily is { } family ? family.Profiles.Count(x => x.Offered).ToString(Lang.Culture) : null, null));
        FollowAnime();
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
        // « Foyer », « Amis & invités », « Soin de la bibliothèque » and « Serveur Jellyfin » hold only what an administrator sees:
        // listed while one of their sections shows, and « Ton serveur » with them. « Serveur Jellyfin » for any
        // administrator: who watches what is asked only while it shows.
        void Listed()
        {
            foreach (var key in ServerTools.Concat(PeopleTools).Append("away")) _tabButtons[key].IsVisible = _tabs[key].Children.Any(Holds) || key == "jellyfin" && _jellyfinAdmin;
            serverLabel.IsVisible = ServerTools.Any(x => _tabButtons[x].IsVisible);
        }
        _listed = Listed;
        foreach (var key in ServerTools.Concat(PeopleTools).Append("away"))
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

        var foot = Ui.Column(4, _applies, _foot);
        foot.Margin = new Thickness(6, 12, 0, 0);
        var lists = new Panel { Children = { _settingsList, _helpList } };
        var side = new DockPanel { Margin = new Thickness(14, 18, 14, 16) };
        DockPanel.SetDock(switcher, Dock.Top); side.Children.Add(switcher);
        DockPanel.SetDock(searchBox, Dock.Top); side.Children.Add(searchBox);
        DockPanel.SetDock(foot, Dock.Bottom); side.Children.Add(foot);
        var sections = new ScrollViewer { Content = lists };
        side.Children.Add(sections);
        // The foot goes while the sections do not fit above it, so that the last ones show without scrolling in a short window.
        var room = 0d;
        sections.ScrollChanged += (_, e) =>
        {
            if (e.ExtentDelta.Y == 0 && e.ViewportDelta.Y == 0) return;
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
        head.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 20, 0), Children = { _tabTitle, _tabAbout } });
        // Its lines at most 940 wide, as on Windows: a description across a whole screen is hard to follow.
        var page = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 14, 26), Children = { _tabBody } };
        _tabScroll.Content = page;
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
    /// <summary>The list: the page shown lit (as the rail's), the others quiet; during a search, those with nothing found dimmer.</summary>
    private static void Light(Dictionary<string, Button> buttons, string? shown, Func<string, bool>? found = null)
    {
        foreach (var (name, button) in buttons)
        {
            var on = name == shown;
            button.Classes.Set("on", on); button.Classes.Set("quiet", !on);
            button.Opacity = on || found is null || found(name) ? 1 : .55;
            var words = (string)button.Tag!;
            Avalonia.Automation.AutomationProperties.SetName(button, on ? L($"{words}, affiché", $"{words}, shown") : words);
            // The section shown whole in its list (a last one stayed half under the list's foot on Windows: interface audit, 2026-11-14).
            if (on) Dispatcher.UIThread.Post(() => { if (button.IsEffectivelyVisible) button.BringIntoView(new Rect(0, -10, button.Bounds.Width, button.Bounds.Height + 20)); }, DispatcherPriority.Loaded);
        }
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
        _applies.IsVisible = !help;
        _foot.Text = help ? L($"Mira {Updates.Current} · l’aide s’ouvre aussi par ⌘/.", $"Mira {Updates.Current} · help also opens with ⌘/.") : $"Mira {Updates.Current} · Jellyfin + mpv";
    }

    /// <summary>Réglages, on the section last seen (or the one a notice asked for, <see cref="OpenAt"/>).</summary>
    public void ShowSettingsSide()
    {
        var was = HelpTopic is not null;
        HelpTopic = null;
        if (was) _search.Text = ""; _searched = "";
        Side(false);
        Show(_tabs.ContainsKey(_lastTab) && (_tabButtons[_lastTab].IsVisible || _lastTab == "report") ? _lastTab : "home");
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
    /// <summary>Sections drawn so far, and a click on a section's button, for the self-check.</summary>
    internal int Drawn { get; private set; }
    internal void ClickTab(string key) => _tabButtons[key].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    /// <summary>The section open before the page was made again, or on its top again.</summary>
    public override void ShowAgain() { if (HelpTopic is not null || _lastTab != CurrentTab) ShowSettingsSide(); else Glide.ToTop(_tabScroll); }
    /// <summary>The section the next Réglages opens on (a notice that names a setting).</summary>
    public static void OpenAt(string key) { if (Tabs.Any(x => x.Key == key)) _lastTab = key; }
    public void Show(string key)
    {
        if (!_tabs.TryGetValue(key, out var tab)) return;
        if (HelpTopic is not null) { HelpTopic = null; _search.Text = ""; _searched = ""; Side(false); }
        EndSearch();
        CurrentTab = _lastTab = key; Drawn++;
        var (_, title, _, about) = Tabs.First(x => x.Key == key);
        _tabTitle.Text = title; _tabAbout.Text = about;
        Light(_tabButtons, key);
        // Drawn each time it opens: a switch changed in another section shows as it is (SettingsPage.Privacy.cs).
        if (key == "privacy") DrawPrivacy();
        if (key == "home") ShowEssentials();
        _tabBody.Content = tab;
        _tabScroll.Offset = default;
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
    /// « Inviter un ami » (ogsas, 2026-11-18: « toujours à portée de main »): the guide of Amis et invités for « ton ami »,
    /// made again each time; its buttons turn the window over to Réglages → Amis et invités.
    /// </summary>
    private void ShowFriendHelp()
    {
        HelpTopic = "friend";
        Light(_helpButtons, "friend");
        _tabTitle.Text = FriendReach.HelpTitle;
        _tabAbout.Text = FriendReach.HelpAbout;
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
        _tabAbout.Text = SettingTexts.HelpAbout;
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
        _tabAbout.Text = L("Les touches que Mira lit sur un Mac, partout puis pendant la lecture.", "The keys Mira reads on a Mac, everywhere and then while playing.");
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
    /// <summary>The shortcuts by group, each on its card, two columns of keycaps; each line found by the search.</summary>
    private void BuildKeys()
    {
        foreach (var (group, lines) in MainWindow.Shortcuts)
        {
            var label = new TextBlock { Text = group, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Ui.Faint, Margin = new Thickness(4, 6, 0, 0) };
            Avalonia.Automation.AutomationProperties.SetHeadingLevel(label, 2);
            var grid = new UniformGrid { Columns = 2 };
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

    // —— The search: every section's settings at once, those found kept where they are (their switches and lists work
    // there), the rest put away. Sections Mira shows or hides by itself (an administrator's) keep doing so: only the
    // cards are hidden, never the sections ——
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
        if (query.Length == 0) { EndSearch(); Show(CurrentTab); return; }
        // Drawn when shown: found there too, without having been opened first, as on Windows.
        if (!_searching && _tabs["privacy"].Children.Count == 0) DrawPrivacy();
        _searching = true;
        foreach (var (fold, open) in _searchOpened) fold.IsExpanded = open;
        _searchOpened.Clear();
        foreach (var (element, shown) in _hidden) element.IsVisible = shown;
        _hidden.Clear(); _found.Clear();
        _tabBody.Content = null; _results.Children.Clear();
        var total = 0;
        foreach (var (key, title, _, _) in Tabs)
        {
            // « L’essentiel » only repeats settings of the other sections: found there, in their own place.
            if (key == "home") { _found[key] = 0; continue; }
            var tab = _tabs[key];
            var count = 0;
            if (_tabButtons[key].IsVisible || !ServerTools.Contains(key))
            {
                foreach (var part in tab.Children.ToList()) count += SearchRow(part, query);
            }
            _found[key] = count;
            ShowCount(_tabButtons[key], count);
            if (count == 0) continue;
            total += count;
            var crumb = new TextBlock { Text = title.ToUpper(Lang.Culture), FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 0.6, Foreground = Ui.Faint, Margin = new Thickness(4, _results.Children.Count == 0 ? 0 : 18, 0, 0) };
            _results.Children.Add(crumb);
            _results.Children.Add(tab);
        }
        Light(_tabButtons, null, key => _found.GetValueOrDefault(key) > 0);
        _tabTitle.Text = total == 0 ? L("Aucun résultat", "No results") : Lang.Count(total, "résultat", "résultats", "result", "results");
        _tabAbout.Text = total == 0
            ? L($"Aucun réglage ne correspond à « {query} ».", $"No setting matches “{query}”.")
            : L($"Pour « {query} », dans toutes les sections. Change-les ici même ; Entrée ouvre le premier dans sa section.", $"For “{query}”, in every section. Change them right here; Enter opens the first one in its section.");
        _tabBody.Content = _results;
        _tabScroll.Offset = default;
    }
    /// <summary>Back to the section open before the search, everything as it was.</summary>
    private void EndSearch()
    {
        if (!_searching) return;
        _searching = false;
        foreach (var (element, shown) in _hidden) element.IsVisible = shown;
        _hidden.Clear(); _found.Clear();
        foreach (var (fold, open) in _searchOpened) fold.IsExpanded = open;
        _searchOpened.Clear();
        _tabBody.Content = null; _results.Children.Clear();
        foreach (var button in _tabButtons.Values) ShowCount(button, 0);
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
            if (found == 0)
            {
                if (!Found(Words(fold), query)) { Hide(fold); return 0; }
                // Found by its other words: whole again inside, and closed.
                foreach (var part in _hidden.Keys.Where(x => !before.Contains(x)).ToList()) { part.IsVisible = _hidden[part]; _hidden.Remove(part); }
                return 1;
            }
            _searchOpened.TryAdd(fold, fold.IsExpanded); fold.IsExpanded = true;
            return found;
        }
        if (row is SettingLine || row.Classes.Contains("setting"))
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
        var first = Tabs.FirstOrDefault(x => _found.GetValueOrDefault(x.Key) > 0).Key;
        if (first is null) return;
        // The first line found, or the first inside the one opened for it, which stays open.
        var card = _tabs[first].GetLogicalDescendants().OfType<Control>().FirstOrDefault(x => x is ISettingRow && x.IsEffectivelyVisible && (x is not SettingFold fold || !_searchOpened.ContainsKey(fold)));
        var opened = _searchOpened.Keys.Where(x => card is not null && x.IsLogicalAncestorOf(card)).ToList();
        _search.Text = ""; _searched = "";
        Show(first);
        // A page drawn again as it opens (« Anime lists ») has other lines by now: the same ones, by their names.
        Control Now(Control row) => !_tabs[first].IsLogicalAncestorOf(row) && row is ISettingRow { Title: { Length: > 0 } title }
            ? _tabs[first].GetLogicalDescendants().OfType<Control>().FirstOrDefault(x => x is ISettingRow there && there.Title == title) ?? row : row;
        foreach (var fold in opened) if (Now(fold) is SettingFold there) there.IsExpanded = true;
        if (card is not null) card = Now(card);
        if (card is not null) Dispatcher.UIThread.Post(() => { card.BringIntoView(); FirstFocusable(card)?.Focus(NavigationMethod.Directional); }, DispatcherPriority.Loaded);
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
        _tabAbout.Text = query.Length == 0 ? L("Les touches que Mira lit sur un Mac, partout puis pendant la lecture.", "The keys Mira reads on a Mac, everywhere and then while playing.")
            : total == 0 ? L($"Aucun raccourci ne correspond à « {query} ».", $"No shortcut matches “{query}”.") : L($"Pour « {query} ».", $"For “{query}”.");
    }
}
