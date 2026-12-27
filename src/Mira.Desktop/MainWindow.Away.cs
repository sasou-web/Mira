using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Mira.Core;
using Mira.Core.Family;
using Mira.Core.TorLink;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// The connection and the family, easy to find (ogsas, 2026-11-20: « pas intuitif »; maquette A « En tête de liste » with
/// D « Le menu du profil »): one page « Loin de chez toi » for the three ways in from elsewhere, their state in the list,
/// and the rail's picture opening a menu that leads to it and to the family and friends.
/// </summary>
public partial class MainWindow
{
    /// <summary>The home's Tailscale as its extension says it (its administrator only), and the home as read with it.</summary>
    private HomeTailnetState? _awayHome;
    private HomeSettings? _awayFamily;
    private bool _awayKnown;
    private JellyfinClient? _awayRead, _awayReading;
    private int _awayDraw;

    /// <summary>
    /// The home and its Tailscale read again for this account (an administrator's), then told everywhere: the page, the
    /// list's dot. <paramref name="again"/>: even when already read for this client.
    /// </summary>
    private async Task ReadAwayAsync(bool again = false)
    {
        if (_demo || InParty || _client is not { } client) { ++_awayDraw; _awayHome = null; _awayFamily = null; _awayKnown = true; _awayRead = _awayReading = null; ShowAway(); return; }
        // Already read, or being read, for this account: told as it is (a second read would drop the first one's answer).
        if (!again && (ReferenceEquals(client, _awayRead) || ReferenceEquals(client, _awayReading))) { ShowAway(); return; }
        var draw = ++_awayDraw; _awayReading = client;
        if (!ReferenceEquals(client, _awayRead)) { _awayKnown = false; ShowAway(); }
        HomeSettings? family = null; HomeTailnetState? home = null;
        try
        {
            if (await IsAdministratorAsync(client))
            {
                family = await client.HomeSettingsAsync(_connectionLifetime.Token);
                if (family is not null)
                    try { home = await client.HomeTailnetAsync(_connectionLifetime.Token); }
                    catch (RelayRefusedException) { home = null; }
            }
        }
        catch (Exception ex) when (IsExpected(ex) || ex is RelayRefusedException)
        {
            if (draw != _awayDraw || !ReferenceEquals(client, _client)) return;
            // Not read: nothing is said of it (AwayFromHome.For), rather than « Only at home for now » over a home that is set up.
            _awayKnown = false; _awayRead = _awayReading = null; ShowAway(); return;
        }
        if (draw != _awayDraw || !ReferenceEquals(client, _client)) return;
        _awayReading = null;
        _awayFamily = family; _awayHome = home; _awayKnown = true; _awayRead = client;
        ShowAway();
    }

    /// <summary>This PC reaches Jellyfin from anywhere by itself: built-in Tailscale signed in, or the Tailscale app here.</summary>
    private bool YouReachAway => (_tailnet?.Reaches ?? _settings.Tailnet) || _tailscaleAppHere;

    /// <summary>
    /// Jellyfin on this PC, its Tailscale app not connected (or not there): nothing reaches it from elsewhere until it is.
    /// The first thing « Loin de chez toi » asks for, before the home's links.
    /// </summary>
    private bool TailscaleAppMissing => JellyfinHere && _tailscaleAppRead && !_tailscaleAppHere;
    private bool _awayStartInstalls, _awayWatched;

    private AwayState AwayNow => AwayFromHome.For(_awayHome, _awayKnown, YouReachAway, TailscaleAppMissing);

    /// <summary>Where away from home stands, told on its page, and beside its name in the list.</summary>
    private void ShowAway()
    {
        var away = AwayNow;
        var dot = away.Level switch { AwayLevel.Ready => "Success", AwayLevel.Attention or AwayLevel.Off => "Warning", _ => null };
        // Nothing set up yet by the person who can: what it brings and one button, instead of a line of state.
        var installs = TailscaleAppMissing;
        var start = away.Level == AwayLevel.Off && (installs || _awayHome is { Connected: false }) && _familyGuide == 0;
        if (start && installs && (AwayStart.Child is null || !_awayStartInstalls))
        {
            AwayStart.Child = SettingEmpty("globe", AwayFromHome.InstallTitle, AwayFromHome.InstallText, AwayFromHome.Install, () => OpenWebPage(TailscaleNode.Download));
            // Back from installing it, the page goes on by itself.
            if (!_awayWatched) { _awayWatched = true; Activated += (_, _) => { if (TailscaleAppMissing && AwaySettings.IsVisible) _ = ReadTailscaleAppAsync(); }; }
        }
        else if (start && !installs && (AwayStart.Child is null || _awayStartInstalls))
            AwayStart.Child = SettingEmpty("globe", L("Regarder quand tu n’es pas chez toi", "Watch when you’re not at home"), L("Mira te guide, une seule fois. Il faut un compte Tailscale gratuit.", "Mira guides you, once. You need a free Tailscale account."), HomeGuide.SetUp, () => FamilyGuideGo(1));
        if (start) _awayStartInstalls = installs;
        AwayStart.Visibility = start ? Visibility.Visible : Visibility.Collapsed;
        AwaySummary.Visibility = away.Level == AwayLevel.Unknown || start ? Visibility.Collapsed : Visibility.Visible;
        AwaySummary.Title = away.Title; AwaySummary.About = away.Text;
        AwaySummaryIcon.Kind = away.Level == AwayLevel.Ready ? "check" : "info";
        AwaySummaryIcon.Foreground = Palette.Get(dot ?? "Muted");
        // The home's way in: for the administrator of a Jellyfin whose extension has the home.
        AwayFamilyCard.Visibility = !start && AwayFamilyCard.Child is not null && _awayFamily is not null ? Visibility.Visible : Visibility.Collapsed;
        AwayFunnelRow.Visibility = new FrameworkElement[] { GuestFunnelPanel, GuestAddressPanel, GuestAddressLine }.Any(x => x.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
        var funnel = GuestAddressLine.Visibility == Visibility.Visible;
        AwayFunnelRow.State = funnel ? SettingOn : SettingOff; AwayFunnelRow.Dot = funnel ? Palette.Get("Success") : null;
        var any = start || new FrameworkElement[] { TailnetRow, AwayFamilyCard, AwayFunnelRow }.Any(x => x.Visibility == Visibility.Visible);
        SayEmpty(AwayEmpty, !any && away.Level == AwayLevel.Unknown);
        // Listed for whoever has a way in to set: built-in Tailscale on this PC, or a home's or a party's.
        AwaySettingsNav.Visibility = any || away.Level != AwayLevel.Unknown ? Visibility.Visible : Visibility.Collapsed;
        MarkSettingsNav(AwaySettingsNav, null, dot, away.Word);
        ShowSettingsAction();
    }

    private void AwayCheck_Click(object sender, RoutedEventArgs e)
    {
        _ = ReadAwayAsync(again: true); _ = ReadTailscaleAppAsync();
        if (FamilySettingsNav.Visibility == Visibility.Visible) _ = ShowFamilySettingsAsync();
    }

    /// <summary>Réglages opened on a section, from outside them (the profile menu).</summary>
    private void OpenSettingsAt(string tab)
    {
        if (SettingsOverlay.Visibility != Visibility.Visible) Settings_Click(this, new());
        SelectSettingsTab(tab);
    }

    // ---- The rail's picture: who watches, and the way to the family, friends and away from home (D « Le menu du profil ») ----

    /// <summary>The rail's picture (or Ctrl+P in a home): the profile menu. False when there is nobody to show it for.</summary>
    private bool OpenProfileMenu()
    {
        if (_demo || (_client is null && _home is null)) return false;
        if (_familyMenu is { IsOpen: true }) { CloseFamilyMenu(); return true; }
        _ = ShowProfileMenuAsync();
        return true;
    }

    /// <summary>How long the profile menu waits to learn whether the account administers Jellyfin.</summary>
    private static readonly TimeSpan AdminWait = TimeSpan.FromMilliseconds(800);

    private async Task ShowProfileMenuAsync()
    {
        // Who may see the family and friends: known once, kept for the session. Waited for a moment only: with Jellyfin
        // silent (away from home, Tailscale off), the menu opens at once, as for an account that is not an administrator,
        // never after the request runs out of time (Daft, 2026-12-05).
        if (_client is { } client)
        {
            var asked = IsAdministratorAsync(client);
            if (await Task.WhenAny(asked, Task.Delay(AdminWait)) == asked)
                try { await asked; }
                catch (Exception ex) when (IsExpected(ex)) { }
            else _ = asked.ContinueWith(x => _ = x.Exception, TaskScheduler.Default);
        }
        if (_familyMenu is { IsOpen: true }) return;
        var (accountName, _, accountState, accountDot) = AccountNow();
        var admin = Administers;
        var body = new Squircle { Style = (Style)FindResource("PopoverWindow"), Width = 320, Padding = new Thickness(8) };
        TextElement.SetFontFamily(body, (FontFamily)FindResource("AppFont")); TextElement.SetForeground(body, Palette.Get("Text"));
        var list = new StackPanel();

        // Who: the picture (its camera changes it), the name, the server and whether it answers.
        var head = new DockPanel { Margin = new Thickness(10, 8, 10, 10) };
        var face = new Grid { Width = 48, Height = 48, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        face.Children.Add(new Ellipse { Width = 44, Height = 44, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Fill = Palette.Get("LineStrong") });
        face.Children.Add(new TextBlock { Text = AvatarLetter.Text, Width = 44, Padding = new Thickness(0, 11, 0, 0), TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("TextBody") });
        if (AccountNavPhoto.Visibility == Visibility.Visible) face.Children.Add(new Ellipse { Width = 44, Height = 44, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Fill = AccountNavPhoto.Fill });
        if (_client is not null)
        {
            var camera = new Button { Style = (Style)FindResource("IconButton"), Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Background = Palette.Get("Raised2"), BorderBrush = Palette.Get("Bg"), BorderThickness = new Thickness(2), Content = new Icon { Kind = "camera", Width = 12, Height = 12 }, ToolTip = L("Changer ta photo", "Change your photo") };
            Motion.SetRadius(camera, Palette.Card);
            AutomationProperties.SetName(camera, L("Changer ta photo", "Change your photo"));
            camera.Click += (_, _) => { CloseFamilyMenu(); ChoosePhoto_Click(this, new()); };
            face.Children.Add(camera);
        }
        DockPanel.SetDock(face, Dock.Left); head.Children.Add(face);
        var who = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        who.Children.Add(new TextBlock { Text = accountName, FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var state = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var stateDot = new Ellipse { Width = 7, Height = 7, Fill = Palette.Get(accountDot), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(stateDot, Dock.Left); state.Children.Add(stateDot);
        state.Children.Add(new TextBlock { Text = accountState, FontSize = 12, Foreground = Palette.Get("Muted"), TextTrimming = TextTrimming.CharacterEllipsis });
        who.Children.Add(state);
        head.Children.Add(who);
        list.Children.Add(head);

        // In a home: the other profiles, one click each, and « Qui regarde ? » whole.
        if (_home is { } home && home.Profiles.Count > 0)
        {
            var label = new DockPanel { Margin = new Thickness(12, 4, 12, 8) };
            var keys = new TextBlock { Text = "Ctrl + P", FontSize = 11, Foreground = Palette.Get("Faint") };
            DockPanel.SetDock(keys, Dock.Right); label.Children.Add(keys);
            label.Children.Add(new TextBlock { Text = HomeText.WhoIsWatching.ToUpper(Lang.Culture), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("TextSecondary") });
            list.Children.Add(label);
            var faces = new WrapPanel { Margin = new Thickness(10, 0, 10, 6) };
            foreach (var profile in home.Profiles)
            {
                var current = profile.Id == home.Current && _client?.Connection.UserId == profile.Id;
                if (current) continue;
                var picture = ProfileFace(home, profile, 40, 16);
                var button = new Button { Content = picture, Tag = profile, Padding = new Thickness(0), Margin = new Thickness(0, 0, 8, 8), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = Cursors.Hand, ToolTip = profile.Name, Template = BareButton() };
                AutomationProperties.SetName(button, profile.Pin ? L($"{profile.Name}, avec un code", $"{profile.Name}, with a PIN") : profile.Name);
                button.Click += (_, _) => _ = ChooseProfileAsync(profile);
                faces.Children.Add(button);
            }
            var all = new Button { Style = (Style)FindResource("IconButton"), Width = 40, Height = 40, Margin = new Thickness(0, 0, 8, 8), Content = new Icon { Kind = "swap", Width = 16, Height = 16 }, ToolTip = HomeText.WhoIsWatching };
            Motion.SetRadius(all, Palette.Card);
            AutomationProperties.SetName(all, HomeText.WhoIsWatching);
            all.Click += (_, _) => { CloseFamilyMenu(); ShowHall(); _ = RefreshHallAsync(); };
            faces.Children.Add(all);
            list.Children.Add(faces);
        }

        // The family, friends and away from home: their pages of Réglages, for whom they are.
        var ways = new List<Button>();
        if (admin && FamilySettingsNav.Visibility == Visibility.Visible)
            ways.Add(MenuRow(MenuLine("home", SettingsList.Place("family").Name, _awayFamily is { } family ? Count(family.Profiles.Count(x => x.Offered), "profil", "profils", "profile", "profiles") : null), SettingsList.Place("family").Name, () => { CloseFamilyMenu(); OpenSettingsAt("family"); }));
        if (admin && SharingSettingsNav.Visibility == Visibility.Visible)
            ways.Add(MenuRow(MenuLine("users", L("Inviter un ami…", "Invite a friend…")), L("Inviter un ami…", "Invite a friend…"), () => { CloseFamilyMenu(); InviteAddFriend_Click(this, new()); }));
        if (AwaySettingsNav.Visibility == Visibility.Visible)
            ways.Add(MenuRow(MenuLine("globe", SettingsList.Place("away").Name, AwayNow.Word), SettingsList.Place("away").Name, () => { CloseFamilyMenu(); OpenSettingsAt("away"); }));
        if (ways.Count > 0)
        {
            list.Children.Add(new Border { Height = 1, Background = Palette.Get("Line"), Margin = new Thickness(8, 4, 8, 4) });
            foreach (var way in ways) list.Children.Add(way);
        }

        // The account, and the way out.
        list.Children.Add(new Border { Height = 1, Background = Palette.Get("Line"), Margin = new Thickness(8, 4, 8, 4) });
        if (_client is not null)
            list.Children.Add(MenuRow(MenuLine("user", L("Compte", "Account")), L("Compte", "Account"), () => { CloseFamilyMenu(); OpenSettingsAt("server"); }));
        if (_home is not null)
        {
            list.Children.Add(MenuRow(MenuLine("user", HomeText.OwnAccount), HomeText.OwnAccount, () => { CloseFamilyMenu(); Account_Click(this, new()); }));
            list.Children.Add(MenuRow(MenuLine("exit", HomeText.Leave), HomeText.Leave, () => _ = LeaveHomeAsync()));
        }
        else list.Children.Add(MenuRow(MenuLine("exit", L("Se déconnecter…", "Sign out…")), L("Se déconnecter…", "Sign out…"), () => { CloseFamilyMenu(); Account_Click(this, new()); }));

        // A home with many profiles, in a short window: the menu scrolls rather than leave it.
        // Three pixels more on each side, taken from the menu's own padding: the rows' focus ring is not cut.
        list.Margin = new Thickness(3);
        body.Child = new ScrollViewer { Content = list, Margin = new Thickness(-3), Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        if (Content is FrameworkElement { ActualHeight: > 0 } room) body.MaxHeight = MenuFit.Tallest(room.ActualHeight);
        var popup = _familyMenu = new Popup { PlacementTarget = AccountButton, Placement = PlacementMode.Custom, StaysOpen = false, AllowsTransparency = true, Child = body, PopupAnimation = PopupAnimation.None };
        popup.CustomPopupPlacementCallback = (size, target, offset) => WindowRoom.At(AccountButton, size, new Point(target.Width + 10, target.Height - size.Height), offset);
        body.KeyDown += (_, e) => { if (e.Key == Key.Escape) { CloseFamilyMenu(); AccountButton.Focus(); e.Handled = true; } };
        popup.Closed += (_, _) => { if (ReferenceEquals(_familyMenu, popup)) _familyMenu = null; };
        popup.IsOpen = true;
        _ = Dispatcher.BeginInvoke(() => list.Children.OfType<Button>().FirstOrDefault()?.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
        if (_home is not null) _ = RefreshHallAsync();
        _ = ReadAwayAsync();
    }
}
