using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Mira.Core;
using Mira.Core.Family;
using Mira.Core.Tailscale;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// « Le foyer » on Windows (ogsas, 2026-11-19: maquette A « Le hall », with the quick switch of C): a PC joins a home
/// with the home's password, found on this network or opened from a home link (mira://home#…, whose key brings the
/// home's own Tailscale node in, <see cref="HomeNode"/>), then « Who's watching? » the first time (after that, the last
/// profile opens straight away, <see cref="HomeStart"/>), a profile's PIN checked by the extension, and the profiles
/// again from the rail's picture (Ctrl+P). Each profile is a real Jellyfin session of its account, opened by the
/// extension (/Mira/home). Never an administrator's account.
/// </summary>
public partial class MainWindow
{
    /// <summary>This PC in a home: read at the start, saved as it changes; null in none.</summary>
    private HomeMembership? _home;
    private HomeNode? _homeNode;
    /// <summary>What the join card is joining: the link opened, or the server found on this network.</summary>
    private HomeLink? _homeLink;
    private (string Server, string Name, string? ServerId)? _homeFound;
    /// <summary>The server found on this network has a home, and the person chose their own account instead: not offered again.</summary>
    private bool _homeDeclined;
    private bool _familyBusy;
    private HomeProfile? _pinProfile;
    /// <summary>The PIN asked from the rail's menu, over the library: « Back » goes back to it, not to the hall.</summary>
    private bool _pinFromMenu;
    private Popup? _familyMenu;
    private bool _familyAttached;
    /// <summary>A profile picture by « user id/tag », read once per opening of Mira.</summary>
    private readonly Dictionary<string, ImageBrush?> _familyFaces = [];

    private const string FamilyNodePrefix = HomeStart.DevicePrefix;

    /// <summary>The home's own node of this profile, made at the first need.</summary>
    private HomeNode FamilyNode => _homeNode ??= new HomeNode(new()
    {
        Locate = () => TailnetExecutable.Locate(_profile.DirectoryPath), Directory = _profile.HomeNodeDirectory, StateKey = _profile.HomeNodeKey,
        Forget = _profile.ForgetHomeNode, AppVersion = JellyfinClient.AppVersion, Started = ChildProcesses.BindToMira,
#if MIRA_VALIDATION
        ControlUrl = TailnetControl,
#endif
    });

    private void AttachFamily()
    {
        if (_familyAttached) return;
        _familyAttached = true;
        PasswordReveal.Attach(FamilyPassword, FamilyPasswordPlain, FamilyPasswordEye, FamilyPasswordEyeIcon, FamilyPasswordCaps);
        FamilyHallHeading.Text = HomeText.WhoIsWatching;
        FamilyLeaveText.Text = HomeText.Leave;
        FamilyOwnAccount.Content = FamilyOwnAccountHallText.Text = HomeText.OwnAccount;
        FamilyAskText.Text = HomeText.AskEveryOpening;
        FamilyPinNote.Text = HomeText.PinNote;
        FamilyJoinNote.Text = HomeText.Next;
        FamilyPinBoxes.Children.Clear();
        for (var i = 0; i < 4; i++)
            FamilyPinBoxes.Children.Add(new Squircle { Width = 54, Height = 62, Margin = new Thickness(i == 0 ? 0 : 12, 0, 0, 0), CornerRadius = Palette.Menu, Background = Palette.Get("Field"), BorderThickness = new Thickness(1.5), BorderBrush = Palette.Get("FieldEdge"), Child = new TextBlock { FontSize = 24, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
    }

    // ---- Opening Mira, and the hall ----

    /// <summary>
    /// At Mira's start, in a home (<see cref="HomeStart"/>, « Tout droit sur le dernier profil », ogsas 2026-12-10): the
    /// profile open last time goes on with its session, straight to its Home, the home's profiles read again behind it;
    /// « Who's watching? » the first time, when that profile cannot go on, or at every start once « Ask every time Mira
    /// opens » is on. Signed in last time with an account of its own (« I have my own account »): that account opens,
    /// as it would without a home, and the hall stays in the rail's menu (false: the saved connection opens).
    /// </summary>
    private async Task<bool> OpenHomeAtStartAsync()
    {
        HomeMembership? home;
        try { home = _profile.LoadHome(); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { home = null; }
        if (home is null) return false;
        _home = home;
        var saved = _profile.LoadConnection();
        // Jellyfin moved while only the session followed it (Mira before 0.9.35): the home is put right by itself.
        if (saved is not null) { FollowHome(saved); home = _home ?? home; }
        switch (HomeStart.At(home, saved))
        {
            case HomeOpening.OwnAccount:
                // Its account on the home's Jellyfin, away from home: reached through the home's node, as a profile would be.
                if (saved!.Server == home.Server) await ReachHomeAsync(home, null);
                return false;
            case HomeOpening.LastProfile:
                // Away from home, the profile's Jellyfin is only reached through the home's node: the hall says why when it cannot.
                if (!await ReachHomeAsync(home, null, hallOnFailure: true)) return true;
                await ActivateConnectionAsync(saved!);
                // Its session over meanwhile: the home was asked already.
                if (_client is not null) _ = RefreshHallAsync();
                return true;
            default:
                ShowHall();
                // Opened by a new link of this home, before the home was read: its card again if this PC is no longer in it.
                _ = RefreshHallAsync(_homeLink?.Of(home) == true ? _homeLink : null);
                return true;
        }
    }

    /// <summary>The rail's picture: the profile menu (D « Le menu du profil », MainWindow.Away.cs); signed out, the account page as always.</summary>
    private void AccountButton_Click(object sender, RoutedEventArgs e)
    {
        if (!OpenProfileMenu()) Account_Click(sender, e);
    }

    /// <summary>Ctrl+P: the profiles of the home, from anywhere the rail can be reached.</summary>
    private bool FamilyShortcut()
    {
        if (_home is null || FamilyOverlay.Visibility == Visibility.Visible || LoginOverlay.Visibility == Visibility.Visible || ConfirmOverlay.Visibility == Visibility.Visible) return false;
        return OpenProfileMenu();
    }

    private void ShowFamilyPage(FrameworkElement page)
    {
        AttachFamily();
        foreach (var other in new FrameworkElement[] { FamilyJoin, FamilyHall, FamilyPin, FamilyFriend }) other.Visibility = other == page ? Visibility.Visible : Visibility.Collapsed;
        FamilyHallFoot.Visibility = FamilyHall.Visibility;
        if (FamilyOverlay.Visibility != Visibility.Visible) { FamilyOverlay.Visibility = Visibility.Visible; Motion.Reveal(FamilyOverlay, Motion.Normal, 0); }
        else Motion.Reveal(page, Motion.Normal, 6);
    }

    private void ShowHall(string? said = null)
    {
        if (_home is not { } home) return;
        _pinProfile = null;
        FamilyHallHome.Text = HomeText.HomeOf(home.Name);
        FamilyHallStatus.Text = said ?? (home.Profiles.Count == 0 ? HomeText.NoProfiles : "");
        FamilyAsk.IsChecked = home.AskEveryOpening;
        RenderTiles(home);
        ShowFamilyPage(FamilyHall);
        Dispatcher.BeginInvoke(() => (FamilyTile(home.Current) ?? FamilyTiles.Children.OfType<Button>().FirstOrDefault())?.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The tiles drawn afresh (the home read again under the person's hand too): the keyboard stays on the profile it was on.</summary>
    private void RenderTiles(HomeMembership home)
    {
        var held = FamilyTiles.Children.OfType<Button>().FirstOrDefault(x => x.IsFocused)?.Tag as HomeProfile;
        FamilyTiles.Children.Clear();
        foreach (var profile in home.Profiles) FamilyTiles.Children.Add(ProfileTile(home, profile));
        if (held is not null && FamilyTiles.IsVisible) (FamilyTile(held.Id) ?? FamilyTile(home.Current) ?? FamilyTiles.Children.OfType<Button>().FirstOrDefault())?.Focus();
    }
    private Button? FamilyTile(string? id) => FamilyTiles.Children.OfType<Button>().FirstOrDefault(x => (x.Tag as HomeProfile)?.Id == id);

    /// <summary>The hall's tile, ring included (A « Le hall, retouché », 2026-12-10), and the gap between two tiles.</summary>
    internal const double HallTile = 176, HallGap = 20;

    /// <summary>
    /// A profile's tile: its picture or its monogram, its name, a lock when it has a PIN; a ring while focused, so on the
    /// profile of this device at the hall's opening (its focus): no « On this device » line under it any more.
    /// </summary>
    private Button ProfileTile(HomeMembership home, HomeProfile profile)
    {
        const double ring = 3, inset = 4;
        var face = ProfileFace(home, profile, HallTile - 2 * (ring + inset), 64, monogram: true);
        var frame = new Squircle { Width = HallTile, Height = HallTile, CornerRadius = new CornerRadius(HallTile * .26), BorderThickness = new Thickness(ring), BorderBrush = Brushes.Transparent, Padding = new Thickness(inset), Child = face };
        var name = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
        name.Children.Add(new TextBlock { Text = profile.Name, FontSize = 18, FontWeight = FontWeights.SemiBold, MaxWidth = HallTile, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Palette.Get("TextBody") });
        if (profile.Pin) name.Children.Add(new Icon { Kind = "lock", Width = 15, Height = 15, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Palette.Get("TextSecondary") });
        var stack = new StackPanel { Width = HallTile };
        stack.Children.Add(frame); stack.Children.Add(name);
        var button = new Button { Content = stack, Tag = profile, Padding = new Thickness(0), Margin = new Thickness(HallGap / 2, 0, HallGap / 2, 12), Background = Brushes.Transparent, BorderThickness = new Thickness(0), FocusVisualStyle = null, Cursor = Cursors.Hand };
        button.Template = BareButton();
        Accessible.SetOwnFocusRing(button, true);
        AutomationProperties.SetName(button, profile.Pin ? L($"{profile.Name}, avec un code", $"{profile.Name}, with a PIN") : profile.Name);
        if (profile.Id == home.Current) AutomationProperties.SetHelpText(button, HomeText.ThisDevice);
        void Lit() { var on = button.IsKeyboardFocused || button.IsMouseOver; frame.BorderBrush = on ? Palette.Get("Text") : Brushes.Transparent; ((TextBlock)name.Children[0]).Foreground = Palette.Get(on ? "Text" : "TextBody"); }
        button.GotKeyboardFocus += (_, _) => Lit(); button.LostKeyboardFocus += (_, _) => Lit(); button.MouseEnter += (_, _) => Lit(); button.MouseLeave += (_, _) => Lit();
        button.Click += (_, _) => _ = ChooseProfileAsync(profile);
        return button;
    }

    private static ControlTemplate? _bareButton;
    /// <summary>A button drawn by its content alone (the tiles' ring says focus and hover).</summary>
    private static ControlTemplate BareButton()
    {
        if (_bareButton is not null) return _bareButton;
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        var root = new FrameworkElementFactory(typeof(Border));
        root.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        root.AppendChild(presenter);
        _bareButton = new ControlTemplate(typeof(Button)) { VisualTree = root };
        _bareButton.Seal();
        return _bareButton;
    }

    /// <summary>
    /// A profile's face: its Jellyfin picture when it has one (read without a session), else its letter. On the hall
    /// (<paramref name="monogram"/>), the letter is a monogram (A « Le hall, retouché »): large, in a quiet grey, set in
    /// the bottom left corner and cut by the tile; decoration only, the name under the tile says whose it is.
    /// </summary>
    private Squircle ProfileFace(HomeMembership home, HomeProfile profile, double size, double letter, bool monogram = false)
    {
        var face = new Squircle { Width = size, Height = size, CornerRadius = new CornerRadius(size * .24), Background = Palette.Get("Raised2"), IsHitTestVisible = false };
        var initial = profile.Name.Length > 0 ? profile.Name[..1].ToUpper(Lang.Culture) : "?";
        FrameworkElement text;
        if (monogram)
        {
            // Nunito's baseline sits 0.35 of its size above the line's bottom, its capitals 0.70 tall: the letter's
            // baseline just under the tile, its top at about 40 % of the tile.
            var mark = new TextBlock { Text = initial, FontSize = size * .95, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("LineStrong") };
            Canvas.SetLeft(mark, size * .12); Canvas.SetBottom(mark, -size * .42);
            text = new Canvas { Children = { mark } };
            face.Background = Palette.Get("Raised"); face.BorderBrush = Palette.Get("Line"); face.BorderThickness = new Thickness(1); face.ClipContent = true;
        }
        else text = new TextBlock { Text = initial, FontSize = letter, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("Text"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        face.Child = text;
        void Show(ImageBrush picture) { face.Background = picture; face.BorderThickness = new Thickness(0); text.Visibility = Visibility.Collapsed; }
        if (profile.ImageTag is { Length: > 0 } tag)
        {
            var key = profile.Id + "/" + tag;
            if (_familyFaces.TryGetValue(key, out var known)) { if (known is not null) Show(known); }
            else _ = LoadFaceAsync();
            async Task LoadFaceAsync()
            {
                byte[]? bytes;
                using (var client = new JellyfinClient(new(HomeAt(home), "", "", "", _profile.DeviceId))) bytes = await client.ProfilePictureAsync(profile.Id, tag, 320);
                ImageBrush? brush = null;
                if (bytes is { Length: > 0 })
                    try { brush = new ImageBrush(PictureBytes.Decode(bytes, 320)) { Stretch = Stretch.UniformToFill }; brush.Freeze(); }
                    catch (Exception ex) when (ex is NotSupportedException or System.IO.FileFormatException or System.IO.IOException or InvalidOperationException) { brush = null; }
                // A picture that did not come (the home's node not up yet at Mira's start, the network) is asked again
                // the next time the tiles are drawn, once the hall has reached the home: kept, it left letters for good.
                if (brush is null) return;
                _familyFaces[key] = brush;
                Show(brush);
            }
        }
        return face;
    }

    /// <summary>
    /// The home's profiles as it says now; the hall says why not when it cannot (the home's node, the network, out of the home).
    /// <paramref name="opened"/>: the new link of this home just opened, which brings this PC back when it is no longer in it.
    /// The profile's session that ended or was closed (<see cref="_hallKept"/>), if the hall says it, is still said once the profiles are there.
    /// </summary>
    private async Task RefreshHallAsync(HomeLink? opened = null)
    {
        if (_home is not { } home) return;
        FamilyRetry.Visibility = Visibility.Collapsed;
        if (!await ReachHomeAsync(home, null, opened: opened)) return;
        try
        {
            // Behind a library, its session looks for a Jellyfin that moved (FindMovedServerAsync), and the home follows it.
            var (now, there) = await AskHomeAsync(home, client => client.HomeProfilesAsync(home.Token), search: FamilyHall.Visibility == Visibility.Visible && FamilyOverlay.Visibility == Visibility.Visible);
            if (!ReferenceEquals(_home, there)) return;
            _home = there with { Profiles = now.Profiles, Current = now.Current, DeviceId = now.DeviceId };
            SaveHome();
            if (FamilyHall.Visibility == Visibility.Visible && FamilyOverlay.Visibility == Visibility.Visible) { RenderTiles(_home); FamilyHallStatus.Text = _home.Profiles.Count == 0 ? HomeText.NoProfiles : FamilyHallStatus.Text == _hallKept ? _hallKept : ""; }
        }
        catch (HomeRefusedException ex) when (ex.Kind is HomeRefusal.OutOfHome)
        {
            if (opened?.Expired(DateTimeOffset.UtcNow) == false) AskHomePassword(opened with { Name = home.Name });
            else await OutOfHomeAsync(home, ex);
        }
        catch (HomeRefusedException ex) when (ex.Kind is HomeRefusal.NoHome) { HallSays(ex.Message, retry: false); }
        catch (Exception ex) when (IsExpected(ex)) { HallSays(HomeText.Unreachable(home.Name), retry: true); }
    }

    private void HallSays(string text, bool retry)
    {
        if (FamilyHall.Visibility != Visibility.Visible) return;
        FamilyHallStatus.Text = text; FamilyRetry.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void FamilyRetry_Click(object sender, RoutedEventArgs e) => await RefreshHallAsync();

    /// <summary>What the hall says of the session just closed (over on Jellyfin, or signed out here): still said once the home's profiles are read again.</summary>
    private string? _hallKept;

    private bool _profileEnding;
    /// <summary>
    /// The session refused, by whatever was asked (<see cref="JellyfinClient.SessionRefused"/>): looked into a moment later
    /// (<see cref="SessionRefusedAsync"/>), once for the requests of one click, the page's own refresh first.
    /// </summary>
    private readonly System.Windows.Threading.DispatcherTimer _sessionRefused = new() { Interval = TimeSpan.FromMilliseconds(300) };
    /// <summary>It is being looked into: what that asks is refused too, and must not have it looked into again.</summary>
    private bool _sessionLooked;
    /// <summary>
    /// Whether the session of <paramref name="client"/> is over, and what then follows at once: « Who's watching? » for a
    /// home's profile; for an account of one's own, the page's refresh, which shows the sign-in form. That form came up to a
    /// minute after a click whose message asked to sign in again (Dell, 2026-12-25).
    /// </summary>
    private async Task SessionRefusedAsync(JellyfinClient client)
    {
        if (_sessionLooked) return;
        _sessionLooked = true;
        try
        {
            if (_home is not null && HomeStart.IsProfileSession(client.Connection)) { await ProfileSessionEndedAsync(client); return; }
            if (LoginOverlay.Visibility == Visibility.Visible || InParty || !await SessionOverAsync(client)) return;
            if (ReferenceEquals(client, _client) && !_playing && !_playBusy && LoginOverlay.Visibility != Visibility.Visible) await RefreshAsync(quiet: true);
        }
        finally { _sessionLooked = false; }
    }
    /// <summary>The session of the profile being opened (<see cref="OpenProfileAsync"/>), its token.</summary>
    private string? _familyOpened;
    /// <summary>
    /// Jellyfin refuses <paramref name="client"/>: once it says that the session is over (its 401; a 403 may be the
    /// account's hours), and it is the one of a home's profile (the home's password changed, this PC or the profile taken
    /// out of it, signed out from its dashboard), « Who's watching? » says so and the home is asked, whose card asks for
    /// its own password when this PC is out of it. The Jellyfin sign-in form came instead, with a password the family does
    /// not have, and no way back to the home before Mira was opened again (Dell, 2026-12-25). False for any other session,
    /// and when Jellyfin does not say that this one is over.
    /// </summary>
    private async Task<bool> ProfileSessionEndedAsync(JellyfinClient client)
    {
        if (_home is null || !HomeStart.IsProfileSession(client.Connection)) return false;
        // Another profile opening on this PC ends the session of the one before: nothing to say of it. The one being
        // opened is heard: outside its allowed hours, its page went on loading without a word.
        bool Replaced() => _familyBusy && client.Connection.Token != _familyOpened;
        if (Replaced() || _profileEnding) return true;
        _profileEnding = true;
        try
        {
            var over = await SessionOverAsync(client);
            if (!ReferenceEquals(client, _client) || over && Replaced()) return true;
            if (!over) return false;
            CloseSheets();
            try { _profile.ClearConnection(); } catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
            await DisconnectServicesAsync();
            await CloseCardsAsync();
            // « Can't play this » stays over everything: closed with nothing to go back to under it.
            LeavePlayerError();
            // Its card already asks for the home's password (read at Mira's start, beside the library), a friend's page, or
            // another profile's PIN being typed: left as it is.
            if (FamilyOverlay.Visibility == Visibility.Visible && (FamilyJoin.Visibility == Visibility.Visible || FamilyFriend.Visibility == Visibility.Visible
                || FamilyPin.Visibility == Visibility.Visible && _pinProfile is not null)) return true;
            // Said by what was clicked too, over the hall that says it.
            WithdrawNotice(HomeText.ProfileEnded);
            ShowHall(_hallKept = HomeText.ProfileEnded);
            await RefreshHallAsync();
            return true;
        }
        finally { _profileEnding = false; }
    }

    /// <summary>Whether Jellyfin says that the session of <paramref name="client"/> is over. Asked now; false when it does not answer.</summary>
    private async Task<bool> SessionOverAsync(JellyfinClient client)
    {
        try { return !await client.SessionValidAsync(_connectionLifetime.Token); }
        catch (Exception ex) when (IsExpected(ex) || ex is ObjectDisposedException) { return false; }
    }

    /// <summary>The cards over the page (a question, « Watch together », « Identify… », a collection), of the account that was open: closed with it, over « Who's watching? » otherwise. « What's new » is nobody's.</summary>
    private async Task CloseCardsAsync()
    {
        bool Open(UIElement card) => card.Visibility == Visibility.Visible && card.IsHitTestVisible;
        if (Open(ConfirmOverlay)) Answer(false);
        if (Open(InviteOverlay)) await CloseInviteAsync();
        if (Open(IdentifyOverlay)) await CloseIdentifyAsync();
        if (Open(CollectionOverlay)) await CloseCollectionsAsync();
    }

    /// <summary>« Ask every time Mira opens », of this PC: kept with the home, read at the next start (<see cref="HomeStart"/>).</summary>
    private void FamilyAsk_Click(object sender, RoutedEventArgs e)
    {
        if (_home is not { } home || FamilyAsk.IsChecked == home.AskEveryOpening) return;
        _home = home with { AskEveryOpening = FamilyAsk.IsChecked == true };
        SaveHome();
    }

    /// <summary>Its words, clicked, turn the switch as the switch itself does.</summary>
    private void FamilyAskText_Click(object sender, MouseButtonEventArgs e)
    {
        FamilyAsk.IsChecked = FamilyAsk.IsChecked != true;
        FamilyAsk_Click(FamilyAsk, new());
        FamilyAsk.Focus();
    }

    /// <summary>
    /// The home's Jellyfin reachable: through the home's node when it was joined from a link (its key on the first time,
    /// then its saved state). False, said on the page shown, when the node cannot take this PC there; with
    /// <paramref name="hallOnFailure"/> (the last profile opened at Mira's start), said on the hall, shown for it. Signed
    /// out while <paramref name="opened"/>, a new link of this home, was opened: that link's card instead, its key to use.
    /// </summary>
    private async Task<bool> ReachHomeAsync(HomeMembership home, HomeLink? link, bool hallOnFailure = false, HomeLink? opened = null)
    {
        if (!home.ThroughTailnet && link is null) return true;
        if (!Uri.TryCreate(home.Server, UriKind.Absolute, out var address)) return false;
        if (FamilyNode.Node is null) Busy(HomeText.Reaching(home.Name));
        string? code;
        try { code = await FamilyNode.StartAsync(address.Host, link?.Key); }
        finally { Busy(null); }
        if (code is null) return true;
        if (opened?.BringsBack(code, DateTimeOffset.UtcNow) == true && home.SameHome(_home) && FamilyOverlay.Visibility == Visibility.Visible && FamilyFriend.Visibility != Visibility.Visible) { AskHomePassword(opened with { Name = home.Name }); return false; }
        // Without a key, signed out means the home's administrator took this device off their network.
        var said = code == TailnetCodes.NeedsLogin && link is null ? HomeText.Removed(home.Name) : HomeText.Node(code, home.Name);
        // The card of a link opened meanwhile (Mira started by it) keeps its own words.
        if (FamilyJoin.Visibility == Visibility.Visible) { if (ReferenceEquals(link, _homeLink)) FamilyJoinError.Text = said; }
        else
        {
            if (hallOnFailure && (FamilyOverlay.Visibility != Visibility.Visible || FamilyHall.Visibility != Visibility.Visible)) ShowHall(said);
            HallSays(said, retry: code != TailnetCodes.NeedsLogin);
        }
        return false;
    }

    // ---- The home's Jellyfin at another address (HomeMove) ----

    /// <summary>Where this PC reaches the home's Jellyfin: its address, or Tailscale's while the session goes through it.</summary>
    private string HomeAt(HomeMembership home) => HomeMove.Address(home, _client?.Connection ?? _profile.LoadConnection());

    /// <summary>The session of this PC found Jellyfin at another address: the home goes there too (<see cref="HomeMove.Follow"/>).</summary>
    private void FollowHome(Connection session, Connection? before = null) { if (_home is { } home) MoveHome(HomeMove.Follow(home, session, before)); }
    /// <summary>The home at its Jellyfin's address now, kept; the one it leaves goes on naming its profiles' data on this PC.</summary>
    private void MoveHome(HomeMembership moved)
    {
        if (_home is not { } home || moved.Server == home.Server) return;
        _profile.RememberProfiles(home with { ServerId = moved.ServerId });
        _home = moved;
        SaveHome();
    }

    /// <summary>
    /// The home's Jellyfin asked something, where this PC reaches it; silent there, and with <paramref name="search"/>,
    /// asked again where it is found (<see cref="FindHomeAsync"/>) before its silence is said; always, when another Jellyfin
    /// has taken its address. With the answer, the home as it is then.
    /// </summary>
    private async Task<(T Answer, HomeMembership Home)> AskHomeAsync<T>(HomeMembership home, Func<JellyfinClient, Task<T>> ask, bool search = true)
    {
        var at = HomeAt(home);
        Exception silence;
        using (var client = HomeClient(at))
        {
            try { return (await ask(client), home); }
            catch (Exception ex) when (search && Unanswered(ex)) { silence = ex; }
            catch (HomeRefusedException ex)
            {
                if (!await HomeMove.RefusedElsewhereAsync(home, ex, client)) throw;
                silence = new HttpRequestException(ex.Message);
            }
        }
        if (await FindHomeAsync(home, at) is not { } found) throw silence;
        using var there = HomeClient(found.At);
        return (await ask(there), found.Home);
    }

    /// <summary>
    /// The home's Jellyfin looked for elsewhere, as an open session's is (<see cref="HomeMove.FindAsync"/>): at another
    /// address of the home network, the session kept and the home go there; through Tailscale, for now only. Null when it
    /// is nowhere, or this PC left the home meanwhile.
    /// </summary>
    private async Task<(HomeMembership Home, string At)?> FindHomeAsync(HomeMembership home, string asked)
    {
        if (_demo || InParty || !HomeMove.Searchable(home)) return null;
        // Found meanwhile, by the open session or by another question of the hall.
        if (_home is { } known && known.SameHome(home) && known.Server != home.Server) return (known, known.Server);
        var found = await HomeMove.FindAsync(home, asked, [_client?.Connection, _profile.LoadConnection(), .. _profile.LoadAccounts()], ServerHandler, tailnet: await TailnetDevicesAsync());
        if (found is null || _home is not { } now || !now.SameHome(home)) return null;
        if (found.ThroughTailnet) return (now, found.Address);
        // The session first: read again before the home, it knows the way (FollowHome at the start).
        if (_profile.LoadConnection() is { } saved && HomeMove.Moved(now, saved, found.Address) is var moved && moved != saved)
            try { _profile.SaveConnection(moved); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { }
        MoveHome(now with { Server = found.Address });
        return (_home!, found.Address);
    }

    private JellyfinClient HomeClient(string server) => new(new(server, "", "", "", _profile.DeviceId), ServerHandler);

    private void SaveHome()
    {
        if (_home is null) return;
        try { _profile.SaveHome(_home); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { AddNotice(SettingsNotSaved); }
    }

    private void Busy(string? text)
    {
        FamilyBusyText.Text = text ?? "";
        FamilyBusy.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---- A profile chosen ----

    /// <summary>
    /// A tile, or a profile of the rail's menu: the profile open on this PC goes on with its session; another one asks
    /// for its PIN when it has one, then the extension opens its session.
    /// </summary>
    private async Task ChooseProfileAsync(HomeProfile profile)
    {
        if (_familyBusy || _home is not { } home) return;
        CloseFamilyMenu();
        if (_profile.LoadConnection() is { } saved && HomeStart.Resumes(home, saved, profile.Id))
        {
            // Away from home, the profile's Jellyfin is only reached through the home's node.
            if (_client is null && !await ReachHomeAsync(home, null)) return;
            await HideFamilyAsync();
            if (_client?.Connection.UserId != saved.UserId || _client?.Connection.Server != saved.Server) await ActivateConnectionAsync(saved);
            return;
        }
        if (profile.Pin) { _pinFromMenu = FamilyOverlay.Visibility != Visibility.Visible && _client is not null; AskPin(profile); return; }
        await OpenProfileAsync(profile, null);
    }

    private async Task OpenProfileAsync(HomeProfile profile, string? pin)
    {
        if (_home is not { } home || _familyBusy) return;
        _familyBusy = true; FamilyPinError.Text = "";
        Busy(L($"Ouverture du profil {profile.Name}…", $"Opening {profile.Name}’s profile…"));
        try
        {
            if (!await ReachHomeAsync(home, null)) { if (FamilyOverlay.Visibility != Visibility.Visible) { ShowHall(); await RefreshHallAsync(); } return; }
            var (opened, _) = await AskHomeAsync(home, client => client.HomeOpenAsync(home.Token, profile.Id, pin));
            // The hall may have read the profiles again meanwhile (a new membership, the same home): the profile is open, keep it.
            if (_home is not { } now || !now.SameHome(home)) return;
            // Its data on this PC under the name it has, wherever Jellyfin is since.
            var connection = _profile.Continue(HomeMove.Opened(now, opened));
            _home = now with { Current = profile.Id, DeviceId = connection.DeviceId };
            SaveHome();
            var previous = _profile.LoadConnection();
            _profile.SaveConnection(connection);
            await HideFamilyAsync();
            _familyOpened = connection.Token;
            await ActivateConnectionAsync(connection);
            // Signed in with an account of its own before: that session ends on its Jellyfin, nothing here could revoke it later.
            if (previous is not null && !previous.DeviceId.StartsWith(FamilyNodePrefix, StringComparison.Ordinal) && (previous.Server != connection.Server || previous.UserId != connection.UserId)) _ = EndReplacedSessionAsync(previous);
        }
        catch (HomeRefusedException ex)
        {
            switch (ex.Kind)
            {
                case HomeRefusal.PinAsked: AskPin(profile); break;
                case HomeRefusal.PinWrong: AskPin(profile, HomeText.PinLeft(ex.Left ?? 0)); break;
                case HomeRefusal.PinWait: AskPin(profile, HomeText.PinWait(ex.Wait ?? 300)); break;
                case HomeRefusal.OutOfHome: await OutOfHomeAsync(home, ex); break;
                default: FamilyFailed(ex.Message); await RefreshHallAsync(); break;
            }
        }
        catch (Exception ex) when (IsExpected(ex)) { FamilyFailed(HomeText.Unreachable(home.Name)); }
        finally { _familyBusy = false; _familyOpened = null; Busy(null); }
    }

    /// <summary>A failure said where the person is: on the PIN page, the hall, or as a notice from the rail's menu.</summary>
    private void FamilyFailed(string text)
    {
        if (FamilyOverlay.Visibility != Visibility.Visible) { SetNotice(text); return; }
        if (FamilyPin.Visibility == Visibility.Visible) { FamilyPinError.Text = text; FamilyPinBox.Clear(); return; }
        HallSays(text, retry: true);
    }

    private async Task HideFamilyAsync()
    {
        if (FamilyOverlay.Visibility != Visibility.Visible) return;
        await Motion.HideAsync(FamilyOverlay);
        FamilyPassword.Clear(); FamilyPinBox.Clear();
    }

    // ---- The PIN ----

    private void AskPin(HomeProfile profile, string? error = null)
    {
        if (_home is not { } home) return;
        _pinProfile = profile;
        FamilyPinFace.Children.Clear();
        FamilyPinFace.Children.Add(ProfileFace(home, profile, 96, 42));
        FamilyPinHeading.Text = HomeText.PinOf(profile.Name);
        FamilyPinForgot.Text = L($"Oublié ? Demande à l’administrateur de {home.Name}.", $"Forgot it? Ask {home.Name}’s administrator.");
        FamilyPinError.Text = error ?? "";
        FamilyPinBox.Clear(); RenderPin();
        if (FamilyPin.Visibility != Visibility.Visible || FamilyOverlay.Visibility != Visibility.Visible) ShowFamilyPage(FamilyPin);
        Dispatcher.BeginInvoke(() => FamilyPinBox.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void FamilyPin_PreviewTextInput(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsAsciiDigit);

    /// <summary>A pasted PIN goes through <see cref="FamilyPin_TextChanged"/>, which keeps its four digits; cut and copy have nothing to show.</summary>
    private void FamilyPin_PreviewExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Command == ApplicationCommands.Copy || e.Command == ApplicationCommands.Cut) e.Handled = true;
    }

    private void FamilyPin_TextChanged(object sender, TextChangedEventArgs e)
    {
        var digits = new string(FamilyPinBox.Text.Where(char.IsAsciiDigit).Take(4).ToArray());
        if (digits != FamilyPinBox.Text) { FamilyPinBox.Text = digits; FamilyPinBox.CaretIndex = digits.Length; return; }
        RenderPin();
        if (digits.Length == 4 && _pinProfile is { } profile) _ = OpenProfileAsync(profile, digits);
    }

    private void RenderPin()
    {
        var typed = FamilyPinBox.Text.Length;
        for (var i = 0; i < FamilyPinBoxes.Children.Count; i++)
            if (FamilyPinBoxes.Children[i] is Squircle { Child: TextBlock dot } box)
            {
                dot.Text = i < typed ? "•" : "";
                box.BorderBrush = Palette.Get(i == Math.Min(typed, 3) && FamilyPinBox.IsKeyboardFocused ? "FieldFocus" : "FieldEdge");
            }
    }

    private void FamilyPinBack_Click(object sender, RoutedEventArgs e) => PinBack();
    private void PinBack()
    {
        _pinProfile = null; FamilyPinBox.Clear();
        // Opened from the rail's menu, over the library: back to it.
        if (_pinFromMenu && _client is not null) { _pinFromMenu = false; _ = HideFamilyAsync(); return; }
        ShowHall();
    }

    private void FamilyOverlay_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && FamilyBack()) e.Handled = true;
    }

    /// <summary>One step back on the home's pages (Escape, the mouse's back button, Backspace and B in couch mode); false: nowhere to go (the hall at Mira's start).</summary>
    private bool FamilyBack()
    {
        if (FamilyFriend.Visibility == Visibility.Visible) { _ = LeaveFriendPageAsync(); return true; }
        if (FamilyPin.Visibility == Visibility.Visible) { PinBack(); return true; }
        // The hall over the library (opened from the rail): back to what was playing.
        if (FamilyHall.Visibility == Visibility.Visible && _client is not null) { _ = HideFamilyAsync(); return true; }
        if (FamilyJoin.Visibility == Visibility.Visible) { FamilyOwnAccount_Click(this, new()); return true; }
        return false;
    }

    // ---- Joining ----

    /// <summary>A home link opened in Mira (mira://home#…, from its page): the home's card, its password asked.</summary>
    private void OpenHomeLink(string text)
    {
        if (HomeLink.Read(text) is not { } link) { SetNotice(HomeText.LinkBroken); return; }
        if (link.Friend) { OpenFriendLink(link); return; }
        RestoreFromWindows();
        // A link opened on a new install: the home's card, never the welcome over it.
        WelcomeOverlay.Visibility = Visibility.Collapsed;
        // Already in this home: its hall, and this link's card once it says this PC is no longer in it.
        if (_home is { } home && link.Of(home)) { ShowHall(); _ = RefreshHallAsync(link); return; }
        // In another home by a link: said before a password is asked for nothing.
        if (!link.Expired(DateTimeOffset.UtcNow) && link.Blocked(_home)) { ShowFriend(null, HomeText.Join(link.Name), ended: true, HomeText.InHomeAlready); return; }
        AskHomePassword(link);
    }

    /// <summary>A home link's card: the home's password, then its key brings this PC in.</summary>
    private void AskHomePassword(HomeLink link)
    {
        var expired = link.Expired(DateTimeOffset.UtcNow);
        _homeLink = link; _homeFound = null;
        ShowJoin(HomeText.Join(link.Name), "link", HomeText.FromLink(link.Name), HomeText.FromLinkNote, expired ? HomeText.LinkExpired(link.Name) : null);
    }

    /// <summary>
    /// The sign-in found a server on this network that has a home, for a PC with no account yet: its password, no
    /// address to type (« Use an address or my own account » goes back to the form).
    /// </summary>
    private async Task OfferHomeAsync(ServerSearch.Found found)
    {
        if (_homeDeclined || _home is not null || _homeLink is not null || _friendLink is not null || _friendWaiting is not null || _client is not null || _demo || _profile.LoadConnection() is not null) return;
        bool? on;
        using (var client = HomeClient(found.Address))
            try { on = await client.HomeOnAsync(); }
            catch (Exception ex) when (IsExpected(ex)) { on = null; }
        if (on != true || LoginOverlay.Visibility != Visibility.Visible || _client is not null || ServerBox.Text != found.Address) return;
        _homeFound = (found.Address, found.Name, found.Id);
        // On a new install the welcome is still up, under the home's pages: it would be there again once a profile is open.
        WelcomeOverlay.Visibility = Visibility.Collapsed;
        ShowJoin(L("Se connecter", "Sign in"), "wifi", HomeText.HomeOf(found.Name), HomeText.FoundHere, null, ownAccount: L("Une adresse ou mon propre compte", "Use an address or my own account"));
    }

    private void ShowJoin(string heading, string icon, string source, string note, string? error, string? ownAccount = null)
    {
        AttachFamily();
        FamilyJoinHeading.Text = heading;
        FamilySourceIcon.Kind = icon; FamilySourceTitle.Text = source; FamilySourceNote.Text = note;
        FamilyJoinError.Text = error ?? "";
        FamilyJoinText.Text = L("Continuer", "Continue");
        FamilyOwnAccount.Content = ownAccount ?? HomeText.OwnAccount;
        FamilyJoinButton.IsEnabled = error is null || _homeLink is null || !_homeLink.Expired(DateTimeOffset.UtcNow);
        FamilyPassword.Clear();
        ShowFamilyPage(FamilyJoin);
        Dispatcher.BeginInvoke(() => FamilyPassword.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The home no longer knows this PC: turned off, it is forgotten here; otherwise its card asks for the password again.</summary>
    private async Task OutOfHomeAsync(HomeMembership home, HomeRefusedException refusal)
    {
        // Where it was just heard: away from home, its own address is silent, and the new password was asked for there.
        var at = refusal.At is { } heard && !HomeStart.SameServer(heard, home.Server) ? heard : home.Server;
        if (!await HomeTurnedOffAsync(home, at) && (_home is not { } now || now.SameHome(home))) AskHomePasswordAgain(_home ?? home, refusal.Message, at);
    }

    /// <summary>
    /// The home turned off by its administrator, once its Jellyfin says it has none (the extension answers a device's
    /// token as after a new password: its card asked for the password of a home that no longer exists, at each start):
    /// forgotten on this PC, whose way in is an account of its own. False when it does not say so.
    /// </summary>
    private async Task<bool> HomeTurnedOffAsync(HomeMembership home, string at)
    {
        using (var client = HomeClient(at)) if (!await HomeMove.TurnedOffAsync(home, client)) return false;
        // Left, or joined again, meanwhile: nothing to say of the one before.
        if (_home is not { } known || !known.SameHome(home)) return true;
        await ForgetHomeAsync(known);
        FamilyOverlay.Visibility = Visibility.Collapsed;
        if (_client is not null) { SetNotice(HomeText.TurnedOff(known.Name)); return true; }
        if (LoginOverlay.Visibility != Visibility.Visible) Motion.Reveal(LoginOverlay);
        ShowSignedOutForm();
        // Joined from a link: that address was only reached through the home's node, just gone.
        ServerBox.Text = known.ThroughTailnet ? "" : at; UsernameBox.Text = known.Profiles.FirstOrDefault(x => x.Id == known.Current)?.Name ?? "";
        LoginSignedIn.Text = HomeText.TurnedOffSignIn(known.Name); LoginSignedIn.Visibility = Visibility.Visible;
        FocusLogin();
        return true;
    }

    /// <summary>Out of the home (removed, its password changed): the password again, where it was.</summary>
    private void AskHomePasswordAgain(HomeMembership home, string said, string at)
    {
        // Asked twice (at Mira's start, by the hall and by the profile's session that ended): what is being typed stays.
        if (_homeLink is null && _homeFound is { } asked && (asked.Server == at || asked.Server == home.Server) && FamilyOverlay.Visibility == Visibility.Visible && FamilyJoin.Visibility == Visibility.Visible) return;
        _homeLink = null;
        _homeFound = (at, home.Name, home.ServerId);
        ShowJoin(HomeText.Join(home.Name), home.ThroughTailnet ? "link" : "wifi", HomeText.HomeOf(home.Name), home.ThroughTailnet ? HomeText.FromLinkNote : HomeText.FoundHere, said);
    }

    private void FamilyPassword_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !FamilyJoinButton.IsEnabled) return;
        e.Handled = true; FamilyJoin_Click(FamilyJoinButton, new());
    }

    private async void FamilyJoin_Click(object sender, RoutedEventArgs e)
    {
        if (_familyBusy) return;
        var password = FamilyPassword.Password;
        if (password.Length == 0) { FamilyJoinError.Text = L("Tape le mot de passe du foyer.", "Type the home’s password."); return; }
        var link = _homeLink;
        var (server, name, serverId) = link is not null ? (link.Address, link.Name, link.ServerId) : _homeFound ?? default;
        if (server is null) return;
        if (link?.Expired(DateTimeOffset.UtcNow) == true && _home?.ThroughTailnet != true) { FamilyJoinError.Text = HomeText.LinkExpired(link.Name); return; }
        _familyBusy = true; FamilyJoinButton.IsEnabled = false; FamilyJoinError.Text = "";
        FamilyJoinText.Text = L("Connexion…", "Signing in…");
        try
        {
            var through = link is not null || _home?.ThroughTailnet == true && _home.Server == server;
            var trial = new HomeMembership { Server = server, Name = name, Token = "", DeviceId = "", ServerId = serverId, ThroughTailnet = through };
            if (through && !await ReachHomeAsync(trial, link)) return;
            using var client = HomeClient(server);
            // The Jellyfin the link names, and no other: its own id first.
            var id = await client.LearnServerIdAsync();
            if (serverId is { Length: > 0 } && !string.Equals(id?.Replace("-", ""), serverId.Replace("-", ""), StringComparison.OrdinalIgnoreCase)) { FamilyJoinError.Text = HomeText.NotThisServer(name); return; }
            // A short home link has no name: the server's own.
            var learned = serverId is { Length: > 0 } ? null : await client.ServerNameAsync();
            var joined = await client.HomeJoinAsync(password, _profile.DeviceId, HomeText.DeviceName("Mira", Environment.MachineName));
            _home = HomeMove.Rejoined(trial with { Server = client.Connection.Server, ServerId = id ?? serverId, Name = learned ?? name, Token = joined.Token, DeviceId = joined.DeviceId, Profiles = joined.Profiles, Current = null }, _home).WithChoicesOf(_home);
            _homeLink = null; _homeFound = null;
            SaveHome();
            if (LoginOverlay.Visibility == Visibility.Visible) LoginOverlay.Visibility = Visibility.Collapsed;
            ShowHall();
        }
        catch (HomeRefusedException ex) { FamilyJoinError.Text = ex.Message; }
        catch (Exception ex) when (IsExpected(ex)) { FamilyJoinError.Text = HomeText.Unreachable(name); }
        finally { _familyBusy = false; FamilyJoinButton.IsEnabled = true; FamilyJoinText.Text = L("Continuer", "Continue"); }
    }

    /// <summary>« I have my own account »: the usual sign-in, the home left aside (a home of this PC stays).</summary>
    private void FamilyOwnAccount_Click(object sender, RoutedEventArgs e)
    {
        _homeDeclined = true; _homeLink = null;
        FamilyOverlay.Visibility = Visibility.Collapsed;
        if (_client is not null) { Account_Click(this, new()); return; }
        // The home's Jellyfin, most likely the one of this account: written in, still free to change.
        if (_home is { } home && ServerBox.Text.Trim().Length == 0) ServerBox.Text = home.Server;
        if (LoginOverlay.Visibility != Visibility.Visible) Motion.Reveal(LoginOverlay);
        ShowSignedOutForm(); FocusLogin();
    }

    // ---- Leaving ----

    private async void FamilyLeave_Click(object sender, RoutedEventArgs e) => await LeaveHomeAsync();

    /// <summary>
    /// « Leave this home »: asked first (coming back takes the password, and a new link away from home); the extension
    /// told, the home's node off the tailnet and its state gone, the profile's session closed here.
    /// </summary>
    private async Task LeaveHomeAsync()
    {
        if (_home is not { } home || _familyBusy) return;
        CloseFamilyMenu();
        if (!await ConfirmAsync(HomeText.LeaveAsked, home.ThroughTailnet
                ? L($"Pour revenir, il faudra le mot de passe du foyer et un nouveau lien de {home.Name}.", $"To come back, you’ll need the home’s password and a new link from {home.Name}.")
                : L("Pour revenir, il faudra le mot de passe du foyer.", "To come back, you’ll need the home’s password."), HomeText.Leave, L("Annuler", "Cancel"))) return;
        _familyBusy = true;
        try
        {
            var told = false;
            if (await ReachHomeAsync(home, null).WaitAsync(TimeSpan.FromSeconds(20)).ContinueWith(t => t.IsCompletedSuccessfully && t.Result))
                using (var client = HomeClient(HomeAt(home))) told = await client.HomeLeaveAsync(home.Token);
            await ForgetHomeAsync(home);
            FamilyOverlay.Visibility = Visibility.Collapsed;
            if (_client is null) { LoginOverlay.Visibility = Visibility.Visible; ShowSignedOutForm(); FocusLogin(); }
            SetNotice(told ? HomeText.Left(home.Name) : HomeText.LeftHere(home.Name));
        }
        finally { _familyBusy = false; }
    }

    /// <summary>This PC out of the home, on its side: the home's node off the tailnet, what is kept of the home gone, and its profile's session closed.</summary>
    private async Task ForgetHomeAsync(HomeMembership home)
    {
        if (home.ThroughTailnet) await FamilyNode.LeaveAsync();
        _home = null; _familyFaces.Clear();
        // Joined again once Jellyfin has another address, each profile finds its data on this PC.
        _profile.RememberProfiles(home);
        try { _profile.ClearHome(); } catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
        // The profile's session was the home's: it ended with the device on the server.
        if (_profile.LoadConnection() is not { } saved || !saved.DeviceId.StartsWith(FamilyNodePrefix, StringComparison.Ordinal)) return;
        try { _profile.ClearConnection(); } catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
        await DisconnectServicesAsync();
    }

    // ---- The rail's picture: its menu is built by MainWindow.Away.cs (D « Le menu du profil »), with these pieces ----

    private static DockPanel MenuLine(string icon, string label, string? detail = null)
    {
        var line = new DockPanel();
        if (detail is { Length: > 0 }) { var said = new TextBlock { Text = detail, FontSize = 12, Foreground = Palette.Get("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) }; DockPanel.SetDock(said, Dock.Right); line.Children.Add(said); }
        var glyph = new Icon { Kind = icon, Width = 16, Height = 16, Margin = new Thickness(9, 0, 21, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(glyph, Dock.Left); line.Children.Add(glyph);
        line.Children.Add(new TextBlock { Text = label, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        return line;
    }

    private Button MenuRow(FrameworkElement content, string name, Action act)
    {
        var button = new Button { Content = content, Style = (Style)FindResource("Quiet"), HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 8, 12, 8), Margin = new Thickness(0, 1, 0, 1) };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => act();
        return button;
    }

    /// <summary>Also as Mira goes behind another app: a popup is drawn above every window, Mira's or not.</summary>
    private void CloseFamilyMenu() { if (_familyMenu is { IsOpen: true } menu) menu.IsOpen = false; }
}
