using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;
using static Mira.Mac.Views.SettingUi;

namespace Mira.Mac.Views;

/// <summary>
/// The list of Réglages (<see cref="SettingsList"/> of Core: 7 entries and the account, ogsas, 2026-12-22), as Windows'
/// MainWindow.SettingsList.cs, and what goes with the page it shows: its title and its own button, and what replaces the
/// server's pages while it does not answer. A page this account does not have is a button hidden; its group's panel hides
/// it while the group is closed, without touching that.
/// </summary>
public sealed partial class SettingsPage
{
    /// <summary>The pages the Mac has, in the order of the list: « Téléchargements » is set on the PC that downloads.</summary>
    private static IReadOnlyList<SettingsPlace> Places => [.. SettingsList.Pages.Where(x => x.Tag != "torlink")];
    private readonly Dictionary<string, StackPanel> _tabs = [];
    /// <summary>Each page's button, the account's too; each group's, and the panel of its pages.</summary>
    private readonly Dictionary<string, Button> _tabButtons = [];
    private readonly Dictionary<string, (Button Nav, StackPanel Pages, Icon Chevron)> _groups = [];
    private readonly StackPanel _settingsList = new() { Spacing = 2 };
    private readonly Button _action = new() { IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private Button? _retry;
    private bool _jellyfinAdmin;
    private Action? _listed;
    /// <summary>The page shown says that the server doesn't answer, rather than its settings.</summary>
    private bool _silent;

    /// <summary>This account has the page: in the list, or under its group.</summary>
    private bool Has(string tag) => _tabButtons.TryGetValue(tag, out var button) && button.IsVisible;
    /// <summary>For the self-check: the list as it shows, a group's pages after it (« Server ▾ », « · Security »).</summary>
    internal IReadOnlyList<string> Listing =>
        [.. SettingsList.Rows(Has, _searching ? "" : CurrentTab, _groupFolded).Select(x => x.Row switch { SettingsRow.Group => x.Name + (x.Open ? " ▾" : " ▸"), SettingsRow.Child => "· " + x.Name, _ => x.Name })];
    /// <summary>For the self-check: a click on a page or a group of the list.</summary>
    internal void ClickTab(string key) => (_groups.TryGetValue(key, out var group) ? group.Nav : _tabButtons[key]).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    /// <summary>For the self-check: a key on a page or a group of the list, and the row that has the keyboard then.</summary>
    internal string? PressOn(string key, Key pressed)
    {
        var nav = _groups.TryGetValue(key, out var group) ? group.Nav : _tabButtons[key];
        nav.Focus(); nav.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = pressed, Source = nav });
        return FocusedRow;
    }
    /// <summary>For the self-check: the row of the list with the keyboard, and one given it.</summary>
    internal string? FocusedRow => Rowed().FirstOrDefault(x => x.Nav.IsFocused).Tag;
    internal void FocusRow(string key) => Rowed().First(x => x.Tag == key).Nav.Focus(NavigationMethod.Directional);
    /// <summary>For the self-check: the row lit.</summary>
    internal string? LitRow => Rowed().FirstOrDefault(x => x.Nav.Classes.Contains("on")).Tag;
    /// <summary>For the self-check: what the page's title has beside it.</summary>
    internal string? ActionShown => _action.IsVisible ? _action.Content as string : null;
    /// <summary>For the self-check: the dot on « Général », a version being ready.</summary>
    internal bool UpdateDotShown => _marks.GetValueOrDefault("general").Dot is not null;

    /// <summary>The list, once: the account, then each page and each group on its pages.</summary>
    private void BuildList()
    {
        foreach (var place in Places)
        {
            Button button;
            if (place.Tag == SettingsList.Account) button = AccountButton();
            else button = NavButton(place.Name, place.Icon, false);
            button.Click += (_, _) => { if (Again(HelpTopic is null && CurrentTab == place.Tag)) return; _search.Text = ""; _searched = ""; Show(place.Tag); };
            _tabButtons[place.Tag] = button;
            if (place.Group.Length == 0) { _settingsList.Children.Add(button); continue; }
            if (!_groups.TryGetValue(place.Group, out var group))
            {
                var named = SettingsList.Groups.First(x => x.Tag == place.Group);
                var nav = NavButton(named.Name, named.Icon, false);
                var chevron = new Icon("down", 13) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Opacity = .7, RenderTransformOrigin = RelativePoint.Center };
                DockPanel.SetDock(chevron, Dock.Right); ((DockPanel)nav.Content!).Children.Insert(0, chevron);
                nav.Click += (_, _) => OpenGroup(place.Group);
                _groups[place.Group] = group = (nav, new StackPanel { Spacing = 2 }, chevron);
                _settingsList.Children.Add(nav); _settingsList.Children.Add(group.Pages);
            }
            group.Pages.Children.Add(button);
        }
        _settingsList.KeyDown += ListKeyDown;
        // An administrator's pages come and go as Jellyfin answers: their group with them.
        foreach (var button in _tabButtons.Values) button.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) ShowList(); };
        SizeChanged += (_, e) => { if (e.HeightChanged) ShowList(); };
        // A version ready to install: a dot on « Général », where it installs.
        Page.WhileShown(_settingsList, shown => { if (shown) { Updates.Changed += MarkUpdate; MarkUpdate(); } else Updates.Changed -= MarkUpdate; });
        void MarkUpdate() { var ready = Updates.ReadyVersion is not null; Mark("general", null, ready ? Ui.Warning : null, ready ? L("Une nouvelle version est prête.", "A new version is ready.") : null); }
        // Jellyfin stops answering, or answers again, while Réglages shows.
        Page.WhileShown(_tabBody, shown => { if (shown) { Shell.SyncShown += ServerChanged; _wasSilent |= Shell.NotAnswering; } else Shell.SyncShown -= ServerChanged; });
        Page.WhileShown(_action, shown => { if (shown) { Shell.AwayChanged += ShowAction; ShowAction(); } else Shell.AwayChanged -= ShowAction; });
        Friend.Changed += ShowAction;
        _action.Click += (_, _) => { if (CurrentTab == "sharing") Friend.Open(); else if (CurrentTab == "family") Family.SendLink(); };
    }

    /// <summary>
    /// A group opens in the list on its first page (during a search, the first one with something found); the one of the page
    /// shown closes and opens again on it, the page staying as it is.
    /// </summary>
    private void OpenGroup(string group)
    {
        var held = Places.Where(x => x.Group == group && Has(x.Tag)).Select(x => x.Tag).ToList();
        if (held.Count == 0) return;
        var searched = !string.IsNullOrEmpty(_search.Text);
        if (!searched && HelpTopic is null && held.Contains(CurrentTab))
        {
            _groupFolded = !_groupFolded; ShowList();
            if (!_groupFolded) BringNavIntoView(CurrentTab);
            return;
        }
        var first = searched ? held.FirstOrDefault(x => _found.GetValueOrDefault(x) > 0, held[0]) : held[0];
        _search.Text = ""; _searched = "";
        Show(first);
    }
    /// <summary>The group of the page shown, closed on it by a second press or by ←: until another page is chosen.</summary>
    private bool _groupFolded;
    /// <summary>The rows of the list that show, from the top.</summary>
    private IEnumerable<(string Tag, Button Nav)> Rowed() =>
        SettingsList.Rows(Has, _searching ? "" : CurrentTab, _groupFolded).Select(x => (x.Tag, _groups.TryGetValue(x.Tag, out var group) ? group.Nav : _tabButtons[x.Tag]));
    /// <summary>↑ and ↓ from row to row; ← and → on the groups and their pages (<see cref="SettingsList.Arrow"/>), as on Windows.</summary>
    private void ListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Up or Key.Down or Key.Left or Key.Right)) return;
        var rows = Rowed().ToList(); var at = rows.FindIndex(x => ReferenceEquals(x.Nav, e.Source));
        if (at < 0) return;
        e.Handled = true;
        if (e.Key is Key.Up or Key.Down) { Go(at + (e.Key == Key.Up ? -1 : 1)); return; }
        GroupArrow(rows[at].Nav, e.Key == Key.Right);
        void Go(int to) { if (to >= 0 && to < rows.Count) rows[to].Nav.Focus(NavigationMethod.Directional); }
    }
    /// <summary>What ← or → does on a row of the list; false when it does nothing there (couch mode then goes on to the page beside).</summary>
    internal bool GroupArrow(Control? nav, bool right)
    {
        var rows = Rowed().ToList(); var at = rows.FindIndex(x => ReferenceEquals(x.Nav, nav));
        if (at < 0) return false;
        var row = SettingsList.Rows(Has, _searching ? "" : CurrentTab, _groupFolded)[at];
        switch (SettingsList.Arrow(right, row.Row, row.Open))
        {
            case SettingsArrow.Open or SettingsArrow.Close: OpenGroup(row.Tag); return true;
            case SettingsArrow.GoIn: rows[at + 1].Nav.Focus(NavigationMethod.Directional); return true;
            case SettingsArrow.GoOut: rows.First(x => x.Tag == SettingsList.Place(row.Tag).Group).Nav.Focus(NavigationMethod.Directional); return true;
            default: return false;
        }
    }
    /// <summary>On the left (the list, Help's topics, the search), not on the page beside it.</summary>
    internal bool Beside(Control control) => _side?.IsVisualAncestorOf(control) == true;
    private Control? _side;
    /// <summary>The row lit in the list: the page shown, or its group while that one is closed on it. None during a search.</summary>
    internal Control? LitNav => HelpTopic is not null ? null : Rowed().FirstOrDefault(x => x.Nav.Classes.Contains("on")).Nav;

    /// <summary>
    /// The list as it is now: the group of the page shown open on its pages, the others closed, the page lit. A search
    /// shows several pages at once: every group closed, none lit.
    /// </summary>
    private void ShowList()
    {
        if (_groups.Count == 0) return;
        var page = _searching || HelpTopic is not null ? "" : CurrentTab;
        var list = SettingsList.Rows(Has, page, _groupFolded); var rows = list.ToDictionary(x => x.Tag); var lit = SettingsList.Lit(list, page);
        var (row, child) = SettingsList.Heights(Bounds.Height > 0 ? Bounds.Height : Shell.Bounds.Height);
        foreach (var (tag, (nav, pages, chevron)) in _groups)
        {
            var group = rows.GetValueOrDefault(tag); var open = group is { Open: true };
            var held = Places.Where(x => x.Group == tag && Has(x.Tag)).Select(x => x.Tag).ToList();
            pages.IsVisible = held.Any(rows.ContainsKey); pages.Margin = new Thickness(0, 0, 0, open ? 4 : 0);
            nav.IsVisible = group is not null; nav.Height = row; nav.Padding = RowPadding;
            nav.Classes.Set("on", lit == tag); nav.Classes.Set("quiet", lit != tag);
            nav.FontWeight = open ? FontWeight.SemiBold : FontWeight.Normal;
            chevron.RenderTransform = open ? null : new RotateTransform(-90);
            // Closed, it says what its pages ask for: a page to look at is one press away.
            var asks = open ? default : held.Select(x => _marks.GetValueOrDefault(x)).FirstOrDefault(x => x.Rises);
            DrawMark(nav, null, asks.Dot);
            AutomationProperties.SetHelpText(nav, string.Join(" · ", new[] { open ? L("Ouvert", "Expanded") : L("Fermé", "Collapsed"), asks.Said }.Where(x => x is { Length: > 0 })));
        }
        foreach (var (tag, nav) in _tabButtons)
        {
            if (tag == SettingsList.Account) continue;
            var inside = rows.GetValueOrDefault(tag) is { Row: SettingsRow.Child };
            nav.Height = inside ? child : row; nav.Padding = RowPadding; nav.FontSize = inside ? 13 : 14;
            // Under its group a page has no icon: its name starts where the group's does.
            foreach (var glyph in ((DockPanel)nav.Content!).Children.OfType<Icon>()) glyph.Opacity = inside ? 0 : 1;
        }
        Light(_tabButtons, lit);
    }
    /// <summary>None above and below: with 10, a row of 32 or 37 cut the foot of the letters on Windows (Dell, 2026-12-22).</summary>
    private static readonly Thickness RowPadding = new(14, 0);

    // —— Beside a name ——
    private readonly Dictionary<string, (string? Count, IBrush? Dot, string? Said, bool Rises)> _marks = [];
    /// <summary>A count or a coloured dot beside a page's name. <paramref name="rises"/>: told by its group too, while it is closed.</summary>
    private void Mark(string tag, string? count, IBrush? dot, string? said, bool rises = false)
    {
        if (!_tabButtons.TryGetValue(tag, out var button)) return;
        var mark = (count, dot, said, rises);
        if (_marks.TryGetValue(tag, out var was) && was == mark) return;
        _marks[tag] = mark;
        DrawMark(button, count, dot);
        AutomationProperties.SetHelpText(button, said);
        ShowList();
    }
    private static void DrawMark(Button nav, string? count, IBrush? dot)
    {
        if (nav.Content is not DockPanel row) return;
        var marks = row.Children.OfType<StackPanel>().FirstOrDefault();
        if (marks is null)
        {
            marks = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Margin = new Thickness(8, 0, 2, 0) };
            // Last but its icon and its name: at the left of a group's chevron.
            DockPanel.SetDock(marks, Dock.Right); row.Children.Insert(row.Children.Count - 2, marks);
        }
        marks.Children.Clear();
        if (count is { Length: > 0 })
        {
            // The button's own ink, a little quieter: white on the quiet list, dark on the lit one.
            var text = new TextBlock { Text = count, FontSize = 12, FontWeight = FontWeight.SemiBold, Opacity = .7, VerticalAlignment = VerticalAlignment.Center };
            text.Bind(TextBlock.ForegroundProperty, nav.GetObservable(Button.ForegroundProperty));
            marks.Children.Add(text);
        }
        if (dot is not null) marks.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = dot, VerticalAlignment = VerticalAlignment.Center });
        marks.IsVisible = marks.Children.Count > 0;
    }

    // —— The account ——
    /// <summary>The server as the person knows it, without its port: « MAISON-PC », « 192.168.1.42 ».</summary>
    private string ServerName => Shell.Session?.Connection.Server is { } address ? Uri.TryCreate(address, UriKind.Absolute, out var server) ? server.Host : address : "Jellyfin";
    /// <summary>The list's first row: who is signed in, on which Jellyfin, and only when it doesn't answer, that.</summary>
    private Button AccountButton()
    {
        var letter = new TextBlock { FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var picture = new Ellipse { Width = 34, Height = 34 };
        var face = new Grid { Width = 34, Height = 34, Margin = new Thickness(0, 0, 12, 0), Children = { new Ellipse { Fill = Ui.LineStrong }, letter, picture } };
        var name = new TextBlock { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var where = new TextBlock { FontSize = 12, Opacity = .75, TextTrimming = TextTrimming.CharacterEllipsis };
        var dot = new Ellipse { Width = 7, Height = 7, Fill = Ui.Warning, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        var line = new DockPanel();
        DockPanel.SetDock(dot, Dock.Left); line.Children.Add(dot); line.Children.Add(where);
        var row = new DockPanel();
        DockPanel.SetDock(face, Dock.Left); row.Children.Add(face);
        row.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, line } });
        var button = new Button
        {
            Content = row, Classes = { "quiet" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(11, 7), Margin = new Thickness(0, 0, 0, 6), FontWeight = FontWeight.Normal, FontSize = 14,
        };
        void Tell()
        {
            var connection = Shell.Session?.Connection; var silent = Shell.NotAnswering;
            name.Text = connection?.UserName ?? L("Pas connecté", "Not signed in");
            letter.Text = connection?.UserName is { Length: > 0 } who ? who[..1].ToUpperInvariant() : "?";
            picture.Fill = Shell.Photo is { } photo ? new ImageBrush(photo) { Stretch = Stretch.UniformToFill } : null; picture.IsVisible = Shell.Photo is not null;
            // A server that answers needs no dot: only its silence is worth one.
            dot.IsVisible = silent;
            where.Text = connection is null ? L("Aucun serveur Jellyfin", "No Jellyfin server") : silent ? L("Ne répond pas", "Not answering") : ServerName;
            button.Tag = SettingsList.Place(SettingsList.Account).Name + " · " + name.Text + " · " + ServerName + " · " + (silent ? L("ne répond pas", "not answering") : L("connecté", "connected"));
            NameNav(button);
        }
        Page.WhileShown(button, shown => { if (shown) { Shell.SyncShown += Tell; Shell.PhotoChanged += Tell; Tell(); } else { Shell.SyncShown -= Tell; Shell.PhotoChanged -= Tell; } });
        Tell();
        return button;
    }

    // —— The page shown ——
    /// <summary>
    /// The page chosen, or, for one that holds only what the server keeps while it does not answer, that and « Try again »;
    /// the button beside its title.
    /// </summary>
    private void ShowPage()
    {
        _silent = Shell.NotAnswering && SettingsList.NeedsServer(CurrentTab);
        _tabBody.Content = _silent ? SettingEmpty("warning", SettingsList.Unanswered(ServerName), SettingsList.UnansweredAbout, L("Réessayer", "Try again"), () => _ = Shell.SyncNowAsync()) : _tabs[CurrentTab];
        ShowAction();
    }
    /// <summary>Jellyfin was not answering the last time Réglages looked (<see cref="ServerChanged"/>), or left what it opens with unread, before Mira even says so.</summary>
    private bool _wasSilent;
    private TextBox? _field;
    /// <summary>
    /// Jellyfin stopped answering or answers again while Réglages shows: the page follows, read again from it, and so does
    /// what it could not say meanwhile on the others. During a search nothing moves: once it is over (Searched).
    /// </summary>
    private void ServerChanged()
    {
        if (_searching) return;
        var back = _wasSilent && !Shell.NotAnswering; _wasSilent = Shell.NotAnswering;
        if (back) ReadMissing();
        if (HelpTopic is not null || !SettingsList.NeedsServer(CurrentTab) || Shell.NotAnswering == _silent) return;
        var focus = TopLevel.GetTopLevel(this)?.FocusManager;
        // The field being typed in: the keyboard goes back there with its page, unless another one was gone to meanwhile.
        if (!_silent) _field = focus?.GetFocusedElement() is TextBox field && _tabs[CurrentTab].IsLogicalAncestorOf(field) ? field : null;
        ShowPage();
        if (_silent) return;
        if (_field is { } typed) Dispatcher.UIThread.Post(() => { if (typed.IsEffectivelyVisible && focus?.GetFocusedElement() is not TextBox) typed.Focus(); }, DispatcherPriority.Loaded);
        _field = null;
        if (CurrentTab == "family") _ = Family.LoadAsync();
        if (CurrentTab == "security") _ = Shell.ReadSecurityAsync(again: true);
    }
    /// <summary>The rows Jellyfin did not answer for when Réglages opened, asked again now that it does, as on Windows (ReadMissingSettings).</summary>
    private void ReadMissing()
    {
        if (Shell.Session is not { } session) return;
        if (!Friend.Offered) _ = Friend.LoadAsync();
        if (!Friend.Lines.IsVisible) _ = Friend.ShowLinesAsync();
        if (!Guests.Shown || Guests.Failed) _ = Guests.LoadAsync();
        if (!_devices.IsVisible) _ = ShowWhenEnabledAsync(session.Client, _devices);
        if (!Fix.Section.IsVisible) _ = Fix.LoadAsync();
        if (!Subtitles.Section.IsVisible) _ = Subtitles.LoadAsync();
        if (!Family.Section.IsVisible || !Has("family")) _ = Family.LoadAsync();
        if (_libraries.Count == 0) _ = LoadLibrariesAsync(session.Client);
        if (!Shell.InParty) _ = JellyfinAdminAsync(session);
        _ = Shell.ReadAwayAsync(again: true); _ = Shell.ReadSecurityAsync(again: true);
    }
    /// <summary>What « Famille » and « Amis » are mostly opened for, beside their title once it can be done.</summary>
    private void ShowAction()
    {
        var text = _searching || _silent || HelpTopic is not null ? null : CurrentTab switch
        {
            "family" when Shell.AwayFamily is { Home: true } && Shell.AwayHome is { Connected: true } => L("Envoyer un lien du foyer", "Send a home link"),
            "sharing" when Friend.CanStart => L("Inviter un ami…", "Invite a friend…"),
            _ => null,
        };
        _action.IsVisible = text is not null;
        if (text is not null) _action.Content = text;
    }
    /// <summary>The line under the title: none for a page whose name says it all.</summary>
    private void Describe(string text) { _tabAbout.Text = text; _tabAbout.IsVisible = text.Length > 0; }

    /// <summary>Where Mira's update stands, in a few words, and the colour of its dot.</summary>
    private (string Text, IBrush Dot) UpdateLine() =>
        Updates.ReadyVersion is { } version ? (L($"Mira {version.ToString(3)} est prête", $"Mira {version.ToString(3)} is ready"), Ui.Ink)
        : Updates.Checking ? (L("Recherche d’une nouvelle version…", "Looking for a new version…"), Ui.Faint)
        : Updates.SearchFailed ? (L("La recherche n’a pas abouti", "The check didn’t go through"), Ui.Warning)
        : Updates.ByHand is { } newer ? (L($"Mira {newer.ToString(3)} est disponible", $"Mira {newer.ToString(3)} is available"), Ui.Ink)
        : Updates.UpToDateAt is { } time ? (L("À jour · vérifiée à ", "Up to date · checked at ") + Time(time), Ui.Success)
        : Shell.Settings.AutoUpdate ? (L("Mises à jour automatiques activées", "Automatic updates on"), Ui.Faint)
        : (L("Mises à jour automatiques coupées", "Automatic updates off"), Ui.Faint);

    /// <summary>« Jellyfin » listed for an administrator: who watches what is asked only while it shows.</summary>
    private async Task JellyfinAdminAsync(Session session)
    {
        try { _jellyfinAdmin = await session.Client.IsAdministratorAsync(session.Lifetime) == true; }
        catch (Exception ex) when (Errors.Expected(ex)) { }
        _listed?.Invoke();
    }

    /// <summary>A button of the list whole in it (a last one stayed half under the list's foot on Windows: interface audit, 2026-11-14), its group's pages first.</summary>
    private void BringNavIntoView(string tag) => Dispatcher.UIThread.Post(() =>
    {
        if (!_tabButtons.TryGetValue(tag, out var button) || !button.IsEffectivelyVisible) return;
        if (_groups.Values.FirstOrDefault(x => x.Pages.Children.Contains(button)).Pages is { } pages) pages.BringIntoView();
        button.BringIntoView(new Rect(0, -10, button.Bounds.Width, button.Bounds.Height + 20));
    }, DispatcherPriority.Loaded);
}
