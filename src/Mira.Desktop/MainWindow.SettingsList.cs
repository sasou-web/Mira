using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.Family;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// The list of Réglages (<see cref="SettingsList"/> of Core: 7 entries and the account, ogsas, 2026-12-22) and what goes
/// with the page it shows: its title and its own button, and what replaces the server's pages while it does not answer.
/// A page this account does not have is a button Collapsed (each section sets its own); its group's panel hides it
/// while the group is closed, without touching that.
/// </summary>
public partial class MainWindow
{
    /// <summary>Each page: its tag, what it holds, its button in the list; in the order of the list.</summary>
    private (string Tag, StackPanel Panel, Button Nav)[] SettingsTabs =>
    [
        (SettingsList.Account, ServerSettings, ServerSettingsNav), (SettingsList.First, GeneralSettings, GeneralSettingsNav), ("playback", PlaybackSettings, PlaybackSettingsNav), ("library", LibrarySettings, LibrarySettingsNav),
        ("family", FamilySettings, FamilySettingsNav), ("sharing", SharingSettings, SharingSettingsNav), ("away", AwaySettings, AwaySettingsNav),
        ("discord", DiscordPage, DiscordSettingsNav), ("anime", AnimePage, AnimeSettingsNav),
        ("jellyfin", JellyfinSettings, JellyfinSettingsNav), ("care", CareSettings, CareSettingsNav), ("torlink", TorLinkSettings, TorLinkSettingsNav), ("security", SecuritySettings, SecuritySettingsNav),
        ("privacy", PrivacySettings, PrivacySettingsNav),
    ];
    private (string Tag, Button Nav, StackPanel Pages)[] SettingsGroups => [(SettingsList.People, PeopleGroupNav, PeoplePages), (SettingsList.Apps, AppsGroupNav, AppsPages), (SettingsList.Server, MachineGroupNav, MachinePages)];
    /// <summary>This account has the page: in the list, or under its group.</summary>
    private bool HasSettings(string tag) => SettingsTabs.Any(x => x.Tag == tag && x.Nav.Visibility == Visibility.Visible);

    private bool _settingsNavDrawn;
    /// <summary>Each button of the list with its icon and its name (<see cref="DrawSheetNav"/>), once, and what draws the list again.</summary>
    private void DrawSettingsNavigation()
    {
        if (_settingsNavDrawn) return;
        _settingsNavDrawn = true;
        foreach (var (tag, _, nav) in SettingsTabs)
            if (tag != SettingsList.Account) { var place = SettingsList.Place(tag); nav.Content = place.Name; DrawSheetNav(nav, place.Icon); }
        foreach (var (tag, nav, _) in SettingsGroups)
        {
            var group = SettingsList.Groups.First(x => x.Tag == tag);
            nav.Content = group.Name; DrawSheetNav(nav, group.Icon);
            var chevron = new Icon { Kind = "down", Width = 13, Height = 13, Tag = "chevron", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Opacity = .7, RenderTransformOrigin = new Point(.5, .5) };
            DockPanel.SetDock(chevron, Dock.Right); ((DockPanel)nav.Content).Children.Insert(0, chevron);
        }
        // A page that comes or goes (an administrator's, known once Jellyfin answers) changes its group too.
        var visibility = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(VisibilityProperty, typeof(UIElement));
        foreach (var (_, _, nav) in SettingsTabs) visibility.AddValueChanged(nav, (_, _) => ShowSettingsList());
        // Before the list's own arrows (Accessible.ArrowKeys), which take ← → for the row above and the one below.
        SettingsNavigationScroll.PreviewKeyDown += SettingsGroup_KeyDown;
        SettingsOverlay.SizeChanged += (_, e) => { if (e.HeightChanged) ShowSettingsList(); };
        FriendRow.Collapsed += (_, e) => { if (ReferenceEquals(e.OriginalSource, FriendRow)) ShowFriendsEmpty(); };
        RecapFold.Expanded += (_, e) => { if (ReferenceEquals(e.OriginalSource, RecapFold)) _ = ShowReportAsync(); };
        ShowUpdateDots(); ShowAway(); ShowSecurity(); ShowAnimeDot(); ShowAccount(); ShowSettingsList();
    }

    /// <summary>
    /// The list as it is now: the group of the page shown open on its pages, the others closed, the page lit. A search
    /// shows several pages at once: every group closed, none lit.
    /// </summary>
    /// <remarks>Its rows have no padding above and below: with the 10 px of the style, a row of 32 or 37 cut the foot of the letters (Dell, 2026-12-22).</remarks>
    private void ShowSettingsList()
    {
        if (!_settingsNavDrawn) return;
        var page = _settingsSearching ? "" : _settingsTab;
        var list = SettingsList.Rows(HasSettings, page, _groupFolded); var rows = list.ToDictionary(x => x.Tag);
        var (row, child) = SettingsList.Heights(SettingsOverlay.ActualHeight > 0 ? SettingsOverlay.ActualHeight : ActualHeight);
        foreach (var (tag, nav, pages) in SettingsGroups)
        {
            var group = rows.GetValueOrDefault(tag); var open = group is { Open: true };
            pages.Visibility = pages.Children.OfType<Button>().Any(x => rows.ContainsKey(x.Tag?.ToString() ?? "")) ? Visibility.Visible : Visibility.Collapsed;
            pages.Margin = new Thickness(0, 0, 0, open ? 4 : 0);
            nav.Visibility = group is null ? Visibility.Collapsed : Visibility.Visible;
            nav.Height = row; nav.Padding = RowPadding; nav.FontWeight = open ? FontWeights.SemiBold : FontWeights.Normal;
            if (((DockPanel)nav.Content).Children[0] is Icon chevron) chevron.RenderTransform = open ? Transform.Identity : new RotateTransform(-90);
            // Closed, it says what its pages ask for: a page to look at is one press away.
            var asks = open ? default : SettingsTabs.Where(x => pages.Children.Contains(x.Nav) && x.Nav.Visibility == Visibility.Visible).Select(x => _navMarks.GetValueOrDefault(x.Nav)).FirstOrDefault(x => x.Rises);
            DrawNavMark(nav, null, asks.Dot);
            AutomationProperties.SetHelpText(nav, string.Join(" · ", new[] { open ? L("Ouvert", "Expanded") : L("Fermé", "Collapsed"), asks.Said }.Where(x => x is { Length: > 0 })));
        }
        foreach (var (tag, _, nav) in SettingsTabs)
        {
            if (tag == SettingsList.Account) continue;
            var inside = rows.GetValueOrDefault(tag) is { Row: SettingsRow.Child };
            nav.Height = inside ? child : row; nav.Padding = RowPadding; nav.FontSize = inside ? 13 : 14;
            // Under its group a page has no icon: its name starts where the group's does.
            foreach (var glyph in ((DockPanel)nav.Content).Children.OfType<Icon>()) glyph.Visibility = inside ? Visibility.Hidden : Visibility.Visible;
        }
        LightSheetNav([.. SettingsTabs.Select(x => x.Nav), .. SettingsGroups.Select(x => x.Nav)], SettingsList.Lit(list, page));
        foreach (var (tag, nav, _) in SettingsGroups) if (rows.GetValueOrDefault(tag) is { Open: true }) nav.Foreground = Palette.Get("Text");
    }
    private static readonly Thickness RowPadding = new(14, 0, 14, 0);
    /// <summary>The group of the page shown, closed on it by a second press or by ←: until another page is chosen.</summary>
    private bool _groupFolded;

    /// <summary>
    /// A group opens in the list on its first page (during a search, the first one with something found); the one of the page
    /// shown closes and opens again on it, the page staying as it is.
    /// </summary>
    private void SettingsGroup_Click(object sender, RoutedEventArgs e)
    {
        var pages = SettingsGroups.First(x => ReferenceEquals(x.Nav, sender)).Pages;
        var held = SettingsTabs.Where(x => pages.Children.Contains(x.Nav) && x.Nav.Visibility == Visibility.Visible).ToList();
        if (held.Count == 0) return;
        if (_settingsSearching) { SelectSettingsTab(held.FirstOrDefault(x => x.Panel.Visibility == Visibility.Visible, held[0]).Tag); return; }
        if (held.All(x => x.Tag != _settingsTab)) { SelectSettingsTab(held[0].Tag); return; }
        _groupFolded = !_groupFolded; ShowSettingsList();
        if (!_groupFolded) BringNavIntoView();
    }
    /// <summary>← and → on the list's groups and their pages (<see cref="SettingsList.Arrow"/>); ↑ and ↓ stay the list's.</summary>
    private void SettingsGroup_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right) || Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is not Button { Tag: string tag } nav) return;
        if (SettingsList.Rows(HasSettings, _settingsSearching ? "" : _settingsTab, _groupFolded).All(x => x.Tag != tag)) return;
        e.Handled = true;
        GroupArrow(nav, e.Key == Key.Right);
    }
    /// <summary>What ← or → does on a row of the list; false when it does nothing there (couch mode then goes on to the page beside).</summary>
    private bool GroupArrow(Button nav, bool right)
    {
        var tag = nav.Tag as string;
        if (SettingsList.Rows(HasSettings, _settingsSearching ? "" : _settingsTab, _groupFolded).FirstOrDefault(x => x.Tag == tag) is not { } row) return false;
        var next = SettingsList.Arrow(right, row.Row, row.Open) switch
        {
            SettingsArrow.GoIn => SettingsGroups.First(x => x.Tag == tag).Pages.Children.OfType<Button>().FirstOrDefault(x => x.IsVisible),
            SettingsArrow.GoOut => SettingsGroups.First(x => x.Pages.Children.Contains(nav)).Nav,
            SettingsArrow.Open or SettingsArrow.Close => nav,
            _ => null,
        };
        if (ReferenceEquals(next, nav)) SettingsGroup_Click(nav, new());
        else if (next is not null) { next.Focus(); next.BringIntoView(); }
        return next is not null;
    }
    /// <summary>The row lit in the list: the page shown, or its group while that one is closed on it. None during a search.</summary>
    private Button? LitSettingsRow()
    {
        var page = _settingsSearching ? "" : _settingsTab;
        var lit = SettingsList.Lit(SettingsList.Rows(HasSettings, page, _groupFolded), page);
        return SettingsTabs.Select(x => (x.Tag, x.Nav)).Concat(SettingsGroups.Select(x => (x.Tag, x.Nav))).FirstOrDefault(x => x.Tag == lit).Nav;
    }

    // ---- Beside a name ----

    private readonly Dictionary<Button, (string? Count, string? Dot, string? Said, bool Rises)> _navMarks = [];
    /// <summary>A count or a coloured dot beside a page's name. <paramref name="rises"/>: told by its group too, while it is closed.</summary>
    private void MarkSettingsNav(Button nav, string? count, string? dot, string? said, bool rises = false)
    {
        var mark = (count, dot, said, rises);
        if (_navMarks.TryGetValue(nav, out var was) && was == mark) return;
        _navMarks[nav] = mark;
        if (!_settingsNavDrawn) return;
        DrawNavMark(nav, count, dot);
        AutomationProperties.SetHelpText(nav, said ?? "");
        ShowSettingsList();
    }
    private static void DrawNavMark(Button nav, string? count, string? dot)
    {
        if (nav.Content is not DockPanel row) return;
        var marks = row.Children.OfType<StackPanel>().FirstOrDefault();
        if (marks is null)
        {
            marks = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Margin = new Thickness(8, 0, 2, 0) };
            // Last but its icon and its name: at the left of a group's chevron.
            DockPanel.SetDock(marks, Dock.Right); row.Children.Insert(row.Children.Count - 2, marks);
        }
        marks.Children.Clear();
        if (count is { Length: > 0 })
        {
            // The button's own ink, a little quieter: white on the quiet list, dark on the lit one.
            var text = new TextBlock { Text = count, FontSize = 12, FontWeight = FontWeights.SemiBold, Opacity = .7, VerticalAlignment = VerticalAlignment.Center };
            text.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(nameof(Button.Foreground)) { Source = nav });
            marks.Children.Add(text);
        }
        if (dot is not null) marks.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = Palette.Get(dot), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(count is { Length: > 0 } ? 8 : 0, 0, 0, 0) });
        marks.Visibility = marks.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    /// <summary>A version ready to install: a dot on « Général », where it installs, and on the rail's gear, said to a screen reader too.</summary>
    private void ShowUpdateDots()
    {
        var ready = _updater?.State == UpdateState.Ready;
        SettingsNavDot.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetHelpText(SettingsNav, ready ? L("Une nouvelle version de Mira est prête.", "A new version of Mira is ready.") : "");
        MarkSettingsNav(GeneralSettingsNav, null, ready ? "Warning" : null, ready ? L("Une nouvelle version est prête.", "A new version is ready.") : null);
    }

    // ---- The account ----

    /// <summary>Jellyfin does not answer: what the last refresh or report said, until one gets through.</summary>
    private bool NotAnswering => !_demo && _client is not null && _sync is { } sync && SyncStatus.Offline(sync.LastSynced, _offlineSince);
    /// <summary>The server as the person knows it, without its port: « MAISON-PC », « 192.168.1.42 ».</summary>
    private string ServerName => _client is { } client ? Uri.TryCreate(client.Connection.Server, UriKind.Absolute, out var server) ? server.Host : client.Connection.Server : "Jellyfin";
    /// <summary>Who is signed in, on which Jellyfin, and whether it answers: the list's first row and the profile menu.</summary>
    private (string Name, string Server, string State, string Dot) AccountNow() =>
        _demo ? (L("Mode démonstration", "Demo mode"), L("Données fictives", "Made-up data"), L("Données fictives · rien n’est envoyé", "Made-up data · nothing is sent"), "Faint")
        : _client is { } client ? (client.Connection.UserName + (InParty ? " · " + L("invité", "guest") : ""), NotAnswering ? L("Ne répond pas", "Not answering") : ServerName, ServerName + " · " + (NotAnswering ? L("ne répond pas", "not answering") : L("connecté", "connected")), NotAnswering ? "Warning" : "Success")
        : (L("Pas connecté", "Not signed in"), L("Aucun serveur Jellyfin", "No Jellyfin server"), L("Aucun serveur Jellyfin", "No Jellyfin server"), "Faint");

    /// <summary>
    /// The account's row and page. Told again by <see cref="SyncChanged"/> while Réglages shows: Jellyfin answering again
    /// (a refresh behind the window) changes them at once.
    /// </summary>
    private void ShowAccount()
    {
        var (name, server, state, dot) = AccountNow();
        AccountNavLetter.Text = AvatarLetter.Text; AccountNavName.Text = name; AccountNavServer.Text = server;
        // A server that answers needs no dot: only its silence is worth one.
        AccountNavDot.Fill = Palette.Get(dot); AccountNavDot.Visibility = NotAnswering ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(ServerSettingsNav, SettingsList.Place(SettingsList.Account).Name + " · " + name + " · " + state);
        SwitchProfileLine.Visibility = _home is not null && !_demo ? Visibility.Visible : Visibility.Collapsed;
        RecapFold.Visibility = _client is null || _demo || InParty ? Visibility.Collapsed : Visibility.Visible;
        // « Réessayer » only while Jellyfin isn't answering: the sync is automatic.
        SyncRetryButton.Visibility = NotAnswering ? Visibility.Visible : Visibility.Collapsed;
    }
    /// <summary>« Changer de profil »: « Qui regarde ? » of the home.</summary>
    private async void SwitchProfile_Click(object sender, RoutedEventArgs e)
    {
        await CloseSettingsAnimatedAsync();
        ShowHall(); _ = RefreshHallAsync();
    }

    // ---- The page shown ----

    /// <summary>
    /// The page chosen, or, for one that holds only what the server keeps while it does not answer, that and « Try again »;
    /// the button beside its title.
    /// </summary>
    private void ShowSettingsPage()
    {
        if (_settingsSearching) return;
        var silent = NotAnswering && SettingsList.NeedsServer(_settingsTab);
        foreach (var (tag, panel, _) in SettingsTabs) panel.Visibility = tag == _settingsTab && !silent ? Visibility.Visible : Visibility.Collapsed;
        if (silent) SettingsUnanswered.Child = SettingEmpty("warning", SettingsList.Unanswered(ServerName), SettingsList.UnansweredAbout, L("Réessayer", "Try again"), () => _ = RefreshAsync(quiet: true));
        SettingsUnanswered.Visibility = silent ? Visibility.Visible : Visibility.Collapsed;
        ShowSettingsAction();
    }
    /// <summary>Jellyfin was not answering the last time Réglages looked (<see cref="SettingsServerChanged"/>), or left what it opens with unread, before Mira even says so.</summary>
    private bool _settingsSilent;
    /// <summary>
    /// Jellyfin stopped answering or answers again while Réglages shows: the page follows, read again from it, and so does
    /// what it could not say meanwhile on the others. During a search nothing moves: once it is over (EndSettingsSearch).
    /// </summary>
    private void SettingsServerChanged()
    {
        ShowAccount();
        if (_settingsSearching) return;
        var back = _settingsSilent && !NotAnswering; _settingsSilent = NotAnswering;
        ShowSettingsGroups(); ShowAway();
        if (back) ReadMissingSettings();
        if (!SettingsList.NeedsServer(_settingsTab) || NotAnswering == (SettingsUnanswered.Visibility == Visibility.Visible)) return;
        if (NotAnswering)
        {
            _settingsField = Keyboard.FocusedElement is TextBox field && SettingsPage.IsAncestorOf(field) ? field : null;
            ShowSettingsPage(); return;
        }
        var typed = _settingsField; SelectSettingsTab(_settingsTab, animate: false);
        // Back in the field being typed in, unless another one was gone to meanwhile.
        if (typed is not null) _ = Dispatcher.BeginInvoke(() => { if (typed.IsVisible && Keyboard.FocusedElement is not TextBox) typed.Focus(); }, DispatcherPriority.Input);
    }
    /// <summary>The field being typed in when its page gave way to « isn't answering »: the keyboard goes back there with it.</summary>
    private TextBox? _settingsField;
    /// <summary>
    /// The rows Jellyfin did not answer for when Réglages opened, asked again now that it does: without it « Invite a
    /// friend », « Movie collections » or the backup stayed away until Réglages was closed and opened (Dell, 2026-12-22).
    /// A row already there keeps what is being done in it.
    /// </summary>
    private void ReadMissingSettings()
    {
        static bool Missing(UIElement row) => row.Visibility != Visibility.Visible;
        _ = ShowFailuresAsync(); _ = ShowFixAsync(); _ = ShowAutoSubtitlesAsync(); _ = ShowTvdbAsync(); _ = ShowIntroSkipperAsync();
        if (!_friendOffered) _friendShowing = ShowFriendAsync();
        if (Missing(FriendLinesRow)) _ = ShowFriendLinesAsync();
        if (Missing(GuestRow) || _guestFailure.Length > 0) _guestShowing = ShowGuestLinksAsync();
        if (Missing(ApproveDeviceRow)) _approveShowing = ShowApproveDeviceAsync();
        if (Missing(SagasRow)) _ = ShowSagasAsync();
        if (Missing(TrickplayRow)) _ = ShowTrickplaySettingAsync();
        if (Missing(GpuRow)) _ = ShowGpuAsync();
        if (Missing(JellyfinHereRow)) _jellyfinHereShowing = ShowJellyfinHereAsync();
        if (AccountNavPhoto.Fill is null) _ = ShowPhotoAsync();
        _ = ShowJellyfinServerAsync(); _ = ProbeFamilySettingsAsync(); _ = ReadAwayAsync(again: true); _ = ReadSecurityAsync(again: true);
    }
    /// <summary>What « Famille » and « Amis » are mostly opened for, beside their title once it can be done.</summary>
    private void ShowSettingsAction()
    {
        var text = _settingsSearching || SettingsUnanswered.Visibility == Visibility.Visible ? null : _settingsTab switch
        {
            "family" when _awayFamily is { Home: true } && _awayHome is { Connected: true } => L("Envoyer un lien du foyer", "Send a home link"),
            "sharing" when _friendOffered && !FriendRow.IsExpanded && FriendsStart.Visibility != Visibility.Visible => L("Inviter un ami…", "Invite a friend…"),
            _ => null,
        };
        SettingsAction.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        if (text is not null) SettingsAction.Content = text;
    }
    private void SettingsAction_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsTab == "sharing") OpenFriendForm();
        else if (_settingsTab == "family" && _client is { } client) _ = SendHomeLinkAsync(client);
    }
    /// <summary>« Aspect des sous-titres » and « Image et son » closed: what they are set to.</summary>
    private void ShowPlaybackStates()
    {
        var colour = (SubtitleColorChoice.SelectedItem as ComboBoxItem)?.Content as string ?? "";
        SubtitleLookFold.State = (colour.Length > 0 ? colour + ", " : "") + ((int)SubtitleSizeSlider.Value).ToString(Lang.Culture);
        PictureSoundFold.State = EngineFold.Dot is not null ? EngineFold.State : (PictureChoice.SelectedItem as ComboBoxItem)?.Content as string ?? "";
        PictureSoundFold.Dot = EngineFold.Dot;
    }

    /// <summary>The version of Mira, told at the foot of Aide (Réglages has it in « Général »).</summary>
    private static string VersionLine => $"Mira {JellyfinClient.AppVersion} · Jellyfin + mpv";

    /// <summary>« Jellyfin » for an administrator: who watches what is read only while it shows, so it is listed for them alone.</summary>
    private bool _jellyfinAdmin;
    private async Task ShowJellyfinServerAsync()
    {
        if (_demo || InParty || _client is not { } client) { _jellyfinAdmin = false; ShowMoveRow(); ShowSettingsGroups(); return; }
        bool admin;
        try { admin = await IsAdministratorAsync(client); }
        catch (Exception ex) when (IsExpected(ex)) { return; }
        if (!ReferenceEquals(client, _client)) return;
        _jellyfinAdmin = admin; ShowMoveRow(); ShowSettingsGroups();
    }
}
