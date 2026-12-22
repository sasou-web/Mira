using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
        ("discord", DiscordPage, DiscordSettingsNav),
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
        SettingsOverlay.SizeChanged += (_, e) => { if (e.HeightChanged) ShowSettingsList(); };
        FriendRow.Collapsed += (_, e) => { if (ReferenceEquals(e.OriginalSource, FriendRow)) ShowFriendsEmpty(); };
        RecapFold.Expanded += (_, e) => { if (ReferenceEquals(e.OriginalSource, RecapFold)) _ = ShowReportAsync(); };
        ShowUpdateDots(); ShowAway(); ShowSecurity(); ShowAccount(); ShowSettingsList();
    }

    /// <summary>
    /// The list as it is now: the group of the page shown open on its pages, the others closed, the page lit. A search
    /// shows several pages at once: every group closed, none lit.
    /// </summary>
    private void ShowSettingsList()
    {
        if (!_settingsNavDrawn) return;
        var page = _settingsSearching ? "" : _settingsTab;
        var rows = SettingsList.Rows(HasSettings, page).ToDictionary(x => x.Tag);
        var (row, child) = SettingsList.Heights(SettingsOverlay.ActualHeight > 0 ? SettingsOverlay.ActualHeight : ActualHeight);
        foreach (var (tag, nav, pages) in SettingsGroups)
        {
            var group = rows.GetValueOrDefault(tag); var open = group is { Open: true };
            pages.Visibility = pages.Children.OfType<Button>().Any(x => rows.ContainsKey(x.Tag?.ToString() ?? "")) ? Visibility.Visible : Visibility.Collapsed;
            pages.Margin = new Thickness(0, 0, 0, open ? 4 : 0);
            nav.Visibility = group is null ? Visibility.Collapsed : Visibility.Visible;
            nav.Height = row; nav.FontWeight = open ? FontWeights.SemiBold : FontWeights.Normal; nav.Foreground = Palette.Get(open ? "Text" : "TextBody");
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
            nav.Height = inside ? child : row; nav.FontSize = inside ? 13 : 14;
            // Under its group a page has no icon: its name starts where the group's does.
            foreach (var glyph in ((DockPanel)nav.Content).Children.OfType<Icon>()) glyph.Visibility = inside ? Visibility.Hidden : Visibility.Visible;
        }
        LightSheetNav(SettingsTabs.Select(x => x.Nav), page);
    }

    /// <summary>A group opens in the list on its first page (during a search, the first one with something found).</summary>
    private void SettingsGroup_Click(object sender, RoutedEventArgs e)
    {
        var pages = SettingsGroups.First(x => ReferenceEquals(x.Nav, sender)).Pages;
        var held = SettingsTabs.Where(x => pages.Children.Contains(x.Nav) && x.Nav.Visibility == Visibility.Visible).ToList();
        if (held.Count == 0) return;
        var first = _settingsSearching ? held.FirstOrDefault(x => x.Panel.Visibility == Visibility.Visible, held[0]) : held[0];
        if (!_settingsSearching && first.Tag == _settingsTab) SmoothScroll.ToTop(SettingsScroll); else SelectSettingsTab(first.Tag);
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
    /// <summary>Jellyfin stopped answering or answers again while Réglages shows: the page follows, read again from it.</summary>
    private void SettingsServerChanged()
    {
        ShowAccount();
        if (_settingsSearching || !SettingsList.NeedsServer(_settingsTab) || NotAnswering == (SettingsUnanswered.Visibility == Visibility.Visible)) return;
        if (NotAnswering) ShowSettingsPage(); else SelectSettingsTab(_settingsTab, animate: false);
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
