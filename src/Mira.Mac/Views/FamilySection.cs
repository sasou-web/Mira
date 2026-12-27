using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Core.Family;
using Mira.Core.Tailscale;
using Mira.Core.TorLink;
using Mira.Mac.Services;
using static Mira.Core.Lang;
using static Mira.Mac.Views.SettingUi;

namespace Mira.Mac.Views;

/// <summary>
/// Réglages → Famille & amis → Famille, as on Windows (MainWindow.FamilySettings.cs there), for the administrator of a Jellyfin with Mira's
/// extension (/Mira/home): the home's password, the home link (away from home: its QR code, when it ends), which accounts
/// are profiles of the home and their PINs, the devices in the home, and the one-time setup of Tailscale (the policy's
/// two lines, the OAuth client, the verdict on the policy as the extension reads it). Drawn from what the extension says
/// each time it is read; hidden for anyone else, and on a Jellyfin whose extension has no home.
/// </summary>
public sealed partial class FamilySection
{
    private readonly MainWindow _shell;
    private readonly StackPanel _body = new();
    private int _draw;
    private HomeLinkMade? _link;
    private JellyfinClient? _client;
    /// <summary>« Send… » pressed, as a click does (the self-check): the dialog with the link and its QR code.</summary>
    public void SendLinkForCheck() { if (_client is { } client) _ = SendLinkAsync(client); }
    /// <summary>A home link shown, with its QR code.</summary>
    public bool LinkShown => _link is not null;

    public Control Section => _body;
    /// <summary>The home's Tailscale and its guide, in « Loin de chez toi » with the other ways in (ogsas, 2026-11-20, maquette A).</summary>
    public Control Away => _away;
    private readonly Border _away = new() { IsVisible = false };
    /// <summary>Nothing set up yet and the guide closed: « Loin de chez toi » shows what it brings and its one button.</summary>
    public bool CanStartGuide => _guide == 0 && _shell.AwayHome is { Connected: false };
    public void StartGuide() => Go(1);
    private bool _awayWanted = true;
    /// <summary>The home's line on « Loin de chez toi », left out while the page's first button stands for it.</summary>
    public void ShowAwayCard(bool shown) { _awayWanted = shown; _away.IsVisible = shown && _away.Child is not null; }
    /// <summary>What the last press on the page said, under its profiles.</summary>
    private TextBlock _told = SettingSaid();
    private void Tell(string text, bool problem = false) { _told.Foreground = problem ? Ui.Danger : Ui.Muted; _told.Text = text; }
    /// <summary>What the cards say, for the self-check: each card's title, then the words of its lines (both pages).</summary>
    public string Said => string.Join(" | ", new Control[] { _body, _away }.SelectMany(Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants).OfType<TextBlock>().Select(x => x.Text).Where(x => !string.IsNullOrEmpty(x)));

    public FamilySection(MainWindow shell)
    {
        _shell = shell;
        _body.IsVisible = false;
        _ = LoadAsync();
    }

    private static TextBlock Note(string text, bool problem = false, double top = 6) => new()
    {
        Text = text, FontSize = 12, LineHeight = 18, Foreground = problem ? Ui.Danger : Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 30, 0), IsVisible = text.Length > 0,
    };
    private static void Say(TextBlock note, string text, bool problem)
    {
        note.Text = text; note.IsVisible = text.Length > 0; note.Foreground = problem ? Ui.Danger : Ui.Muted;
        Avalonia.Automation.AutomationProperties.SetLiveSetting(note, problem ? Avalonia.Automation.AutomationLiveSetting.Assertive : Avalonia.Automation.AutomationLiveSetting.Polite);
    }
    private static string Words(Exception ex) => ex is RelayRefusedException ? ex.Message : Errors.Friendly(ex);
    private static bool Expected(Exception ex) => Errors.Expected(ex) || ex is RelayRefusedException;

    /// <summary>Shown for an administrator of a Jellyfin whose extension has the home; drawn from what it says now.</summary>
    public async Task LoadAsync()
    {
        var draw = ++_draw;
        if (_shell.Session is not { } session || _shell.InParty) { _body.IsVisible = _away.IsVisible = false; return; }
        HomeSettings? settings; HomeTailnetState? tailnet = null;
        try
        {
            var admin = await session.Client.IsAdministratorAsync(session.Lifetime);
            // Jellyfin does not say: the session may just have ended (this administrator's profile, the home turned off).
            if (admin is null && await _shell.SessionOverAsync(session)) return;
            if (admin != true) { if (draw == _draw) _body.IsVisible = _away.IsVisible = false; return; }
            settings = await session.Client.HomeSettingsAsync(session.Lifetime);
            if (settings is not null)
                try { tailnet = await session.Client.HomeTailnetAsync(session.Lifetime); }
                catch (RelayRefusedException) { tailnet = null; }
        }
        catch (Exception ex) when (Expected(ex))
        {
            // This administrator's profile put out by the change just made (the home turned off, an extension before 0.9.35).
            if (ex is UnauthorizedAccessException && await _shell.SessionOverAsync(session)) return;
            // Shown already (a change that failed to read back): said there, with « Try again »; never shown for it otherwise.
            if (draw != _draw || !_body.IsVisible) return;
            Control Problem()
            {
                var again = SettingAction(L("Réessayer", "Try again"), () => _ = LoadAsync()); again.HorizontalAlignment = HorizontalAlignment.Left; again.Margin = new Thickness(0, 12, 0, 0);
                return SettingCard("", SettingBody(SettingNote(Words(ex), problem: true), again));
            }
            _body.Children.Clear(); _body.Children.Add(Problem());
            // The guide's buttons are on « Away from home »: said there too, or they did nothing.
            if (_guide > 0 || _away.Child is not null) { _away.Child = Problem(); ShowAwayCard(_awayWanted || _guide > 0); }
            return;
        }
        if (draw != _draw || !ReferenceEquals(session, _shell.Session)) return;
        _client = session.Client;
        if (settings is null) { _body.Children.Clear(); _away.Child = null; _body.IsVisible = _away.IsVisible = false; return; }
        // The home's Tailscale (and its guide) in « Loin de chez toi »; here, where it stands and the way there.
        _away.Child = _guide > 0 && tailnet is not null ? Guide(session.Client, tailnet) : TailnetLine(session.Client, tailnet);
        _shell.TellAway(settings, tailnet);
        ShowAwayCard(_awayWanted);
        _told = SettingSaid();
        Redraw(_body, () =>
        {
            _body.Children.Clear();
            foreach (var part in Parts(session.Client, settings, tailnet)) _body.Children.Add(part);
        });
        _body.IsVisible = true;
    }

    private IEnumerable<Control> Parts(JellyfinClient client, HomeSettings settings, HomeTailnetState? tailnet)
    {
        if (!settings.Home)
            yield return SettingEmpty("users", L("Un mot de passe pour toute la famille", "One password for the whole family"), L("Chacun le tape une fois sur son appareil, puis choisit son profil.", "Everyone types it once on their device, then picks their profile."),
                L("Activer le foyer…", "Turn on the home…"), () => _ = AskPasswordAsync(client, settings));
        foreach (var part in Profiles(client, settings)) yield return part;
        if (!settings.Home) yield break;

        var away = _shell.AwayNow;
        var linked = tailnet is { Connected: true };
        // Ready, « Send a home link » is beside the page's title (SettingsPage.List.cs); before, here, what it waits for.
        var link = SettingOf("home-link", SettingAction(L("Régler…", "Set up…"), () => _shell.OpenSettingsAt("away")));
        link.About = L("Règle d’abord « Loin de chez toi », une seule fois", "First set up “Away from home”, once only");
        var reach = SettingOf(L("Loin de chez toi", "Away from home"), AwayFromHome.Short(away.Level).TrimEnd('.'), SettingAction(away.Level == AwayLevel.Ready ? L("Ouvrir", "Open") : L("Régler…", "Set up…"), () => _shell.OpenSettingsAt("away")), away.Word, "tailscale");
        reach.Dot = away.Level switch { AwayLevel.Ready => Ui.Success, AwayLevel.Attention => Ui.Warning, _ => null };
        yield return SettingCard("",
            linked ? null : link,
            new SettingFold { Key = "home-devices", State = settings.Devices.Count.ToString(Lang.Culture), Content = SettingInside(Devices(client, settings)) },
            SettingOf("home-password", SettingAction(L("Changer…", "Change…"), () => _ = AskPasswordAsync(client, settings)), settings.Changed is { } changed ? L($"Depuis le {Date(changed.ToLocalTime())}", $"Since {Date(changed.ToLocalTime())}") : ""),
            reach);
        var off = SettingAction(L("Désactiver le foyer…", "Turn off the home…"), () => _ = TurnOffAsync(client), "quiet");
        off.HorizontalAlignment = HorizontalAlignment.Left;
        yield return off;
    }

    private static Button Button(string label, Action act, string classes = "") => Ui.Action(label, null, classes, act);

    // —— The password ——

    /// <summary>The home turned on with its password, or the password changed: who then types the new one is said (<see cref="HomeText.TypeAgain"/>).</summary>
    private async Task AskPasswordAsync(JellyfinClient client, HomeSettings settings)
    {
        var password = new TextBox { PasswordChar = '•' };
        Avalonia.Automation.AutomationProperties.SetName(password, settings.Home ? L("Nouveau mot de passe du foyer", "New home password") : L("Mot de passe du foyer", "Home password"));
        var status = Note("");
        var body = new StackPanel { Children = { FieldLabel((settings.Home ? L("Nouveau mot de passe", "New password") : L("Mot de passe", "Password")) + " · " + L($"au moins {settings.MinPassword} caractères", $"at least {settings.MinPassword} characters")), password, status } };
        var done = await _shell.CardAsync(settings.Home ? L("Changer le mot de passe du foyer ?", "Change the home password?") : L("Un mot de passe pour toute la famille", "One password for the whole family"),
            settings.Home ? HomeText.TypeAgain(settings.Stays)
                : L("Sur un appareil, il ouvre « Qui regarde ? » avec les profils que tu choisis. Un administrateur n’en fait partie qu’avec un code.", "On a device, it opens “Who’s watching?” with the profiles you pick. An administrator is one of them only with a PIN."),
            body, [(L("Annuler", "Cancel"), null, "quiet", 0), (settings.Home ? L("Changer", "Change") : L("Activer le foyer", "Turn on the home"), null, "primary", 1)], async pressed =>
            {
                if (pressed != 1) return true;
                var typed = password.Text ?? "";
                if (typed.Length < settings.MinPassword) { Say(status, L($"Au moins {settings.MinPassword} caractères.", $"At least {settings.MinPassword} characters."), true); password.Focus(); return false; }
                try { await client.HomeSetPasswordAsync(typed); return true; }
                catch (Exception ex) when (Expected(ex)) { Say(status, Words(ex), true); return false; }
            });
        if (done == 1) await LoadAsync();
    }

    private async Task TurnOffAsync(JellyfinClient client)
    {
        if (!await _shell.ConfirmAsync(L("Désactiver le foyer ?", "Turn off the home?"), L("Tous les appareils sortent du foyer et leurs profils se ferment. Les comptes Jellyfin restent.", "Every device leaves the home and its profiles close. The Jellyfin accounts stay."), L("Désactiver", "Turn off"), L("Annuler", "Cancel"))) return;
        try { await client.HomeSetPasswordAsync(null); _link = null; await LoadAsync(); }
        catch (Exception ex) when (Expected(ex)) { Tell(Words(ex), true); }
    }

    // —— The home link ——

    /// <summary>« Send a home link », beside the page's title.</summary>
    public void SendLink() { if (_client is { } client) _ = SendLinkAsync(client); }
    /// <summary>« Send a home link »: the link made as the dialog opens (or the one still waiting), its QR code, « Copy ».</summary>
    private async Task SendLinkAsync(JellyfinClient client)
    {
        var status = Note("");
        var result = new StackPanel();
        _ = OfferAsync();
        await _shell.CardAsync(L("Lien du foyer", "Home link"),
            L("Pour un appareil loin de chez toi : le lien emmène Mira jusqu’à ton Jellyfin par Tailscale, sans adresse ni compte Tailscale à créer. Il sert une seule fois et finit au bout de 48 heures ; le mot de passe reste demandé.",
                "For a device away from home: the link takes Mira to your Jellyfin through Tailscale, with no address to type and no Tailscale account to make. It works once and ends after 48 hours; the password is still asked."),
            new StackPanel { Children = { result, status } },
            [(L("Nouveau lien", "New link"), null, "quiet", 2), (L("Fermer", "Close"), null, "quiet", 0), (L("Copier le lien", "Copy the link"), null, "primary", 1)], async pressed =>
            {
                if (pressed == 2) { await MakeAsync(); return false; }
                if (pressed != 1) return true;
                if (_link is not { } made) return false;
                if (TopLevel.GetTopLevel(_shell)?.Clipboard is not { } clipboard) { Say(status, L("Copie impossible ici : sélectionne le lien.", "Can’t copy here: select the link."), true); return false; }
                await clipboard.SetTextAsync(made.Link);
                Say(status, L("Copié : envoie-le avec le mot de passe, par deux chemins différents si tu peux.", "Copied: send it with the password, by two different ways if you can."), false);
                return false;
            });

        // The one made before, unless a device came into the home since: it works once.
        async Task OfferAsync()
        {
            if (_link is { } kept)
            {
                _link = null;
                try { if (await client.HomeSettingsAsync() is { } now && kept.Waits(now.Devices, DateTimeOffset.UtcNow) && _link is null) { Show(_link = kept); return; } }
                catch (Exception ex) when (Expected(ex)) { }
                // « New link » clicked meanwhile.
                if (_link is not null) return;
            }
            await MakeAsync();
        }
        async Task MakeAsync()
        {
            Say(status, L("Création du lien…", "Making the link…"), false);
            try { Show(_link = await client.HomeLinkAsync()); Say(status, "", false); }
            catch (HomeLinkRefusedException ex) { Say(status, ex.Policy is { } verdict ? HomeText.Policy(verdict) : ex.Message, true); }
            catch (Exception ex) when (Expected(ex)) { Say(status, Words(ex), true); }
        }
        void Show(HomeLinkMade made)
        {
            result.Children.Clear();
            var box = new TextBox { Text = made.Link, IsReadOnly = true, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxHeight = 96 };
            Avalonia.Automation.AutomationProperties.SetName(box, L("Lien du foyer", "Home link"));
            var text = Ui.Column(0, box, Note(L($"Finit le {Date(made.Expires.ToLocalTime())} à {Time(made.Expires.ToLocalTime())}, ou dès qu’un appareil l’a utilisé.", $"Ends on {Date(made.Expires.ToLocalTime())} at {Time(made.Expires.ToLocalTime())}, or as soon as a device has used it."), top: 10));
            text.VerticalAlignment = VerticalAlignment.Center;
            var line = new DockPanel();
            var qr = Qr(made.Link);
            DockPanel.SetDock(qr, Dock.Left); line.Children.Add(qr); line.Children.Add(text);
            result.Children.Add(line);
        }
    }

    /// <summary>The link's QR code, for a phone that films the screen: whole modules, dark on light, as « Mira sur ton iPhone ».</summary>
    private static Squircle Qr(string link)
    {
        var (size, path) = PhoneLink.Qr(link);
        var module = Math.Max(2, Math.Round(132.0 / size));
        var code = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(path), Fill = Ui.Black, Stretch = Stretch.Uniform, Width = module * size, Height = module * size };
        RenderOptions.SetEdgeMode(code, EdgeMode.Aliased);
        var frame = new Squircle { Background = Ui.Ink, CornerRadius = Ui.RadiusControl, Padding = new Thickness(10), Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Top, Child = code };
        Avalonia.Automation.AutomationProperties.SetName(frame, L("QR code du lien du foyer", "Home link QR code"));
        return frame;
    }

    // —— The profiles ——

    /// <summary>
    /// A profile offered or taken back: the count beside « Famille » (the list) follows at once,
    /// the cards are not drawn again (the switch keeps the keyboard).
    /// </summary>
    private void TellOffered(string id, bool offered)
    {
        if (_shell.AwayFamily is not { } family) return;
        _shell.TellAway(family with { Profiles = [.. family.Profiles.Select(x => x.Id == id ? x with { Offered = offered } : x)] }, _shell.AwayHome);
    }

    /// <summary>The columns at the end of a profile's line: its PIN, « Can download », « In the home ».</summary>
    private static Grid Cells(params Control?[] cells)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("116,108,96") };
        for (var i = 0; i < cells.Length; i++)
        {
            if (cells[i] is not { } cell) continue;
            cell.HorizontalAlignment = HorizontalAlignment.Center; cell.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(cell, i); grid.Children.Add(cell);
        }
        return grid;
    }

    /// <summary>The Jellyfin accounts the home offers, one line each under the names of their columns.</summary>
    private IEnumerable<Control> Profiles(JellyfinClient client, HomeSettings settings)
    {
        static TextBlock Label(string text) => new() { Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Ui.Faint, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        var heading = Label(L("Profils", "Profiles")); heading.FontSize = 13; heading.VerticalAlignment = VerticalAlignment.Bottom;
        Avalonia.Automation.AutomationProperties.SetHeadingLevel(heading, 2);
        var columns = Cells(Label(L("Code", "PIN")), Label(HomeText.CanDownload), Label(HomeText.InHome));
        DockPanel.SetDock(columns, Dock.Right); DockPanel.SetDock(heading, Dock.Left);
        yield return new DockPanel { Margin = new Thickness(4, 10, SettingGroup.Edge, 9), Children = { columns, heading }, LastChildFill = false };

        var accounts = settings.Profiles.Where(x => !x.Disabled).OrderBy(x => x.Admin).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        yield return SettingCard("", accounts.Select(x => (Control)Row(x)).DefaultIfEmpty(SettingBody(SettingNote(HomeText.NoProfiles))).Append(SettingJoined(_told)));

        SettingLine Row(HomeAccount account)
        {
            // An administrator's profile only with a PIN, which it keeps: turned on, the PIN is asked first.
            var offered = SettingSwitch(account.Offered, name: L($"Proposer {account.Name} dans le foyer", $"Offer {account.Name} in the home"));
            var busy = false;
            offered.IsCheckedChanged += async (_, _) =>
            {
                if (busy) return;
                if (account.Admin && !account.Pin && offered.IsChecked == true) { busy = true; offered.IsChecked = false; busy = false; await AskPinAsync(client, account, offer: true); return; }
                try { await client.HomeOfferAsync(account.Id, offered.IsChecked == true); Tell(""); TellOffered(account.Id, offered.IsChecked == true); }
                catch (Exception ex) when (Expected(ex)) { busy = true; offered.IsChecked = !offered.IsChecked; busy = false; Tell(Words(ex), true); }
            };
            // « Can download »: TorLink without administering Jellyfin (an administrator always may: no switch).
            ToggleSwitch? download = null;
            if (!account.Admin)
            {
                download = SettingSwitch(account.Download, name: L($"{account.Name} peut télécharger", $"{account.Name} can download"));
                var changing = false;
                download.IsCheckedChanged += async (_, _) =>
                {
                    if (changing) return;
                    try { await client.HomeSetDownloadAsync(account.Id, download.IsChecked == true); Tell(""); }
                    catch (Exception ex) when (Expected(ex)) { changing = true; download.IsChecked = !download.IsChecked; changing = false; Tell(Words(ex), true); }
                };
            }
            Control pin = account.Admin && !account.Offered ? new TextBlock { Text = L("Obligatoire", "Required"), FontSize = 13, Foreground = Ui.Muted }
                : SettingAction(account.Pin ? L("Changer…", "Change…") : L("Ajouter…", "Add…"), () => _ = AskPinAsync(client, account), name: HomeText.PinOf(account.Name));
            var row = SettingOf(account.Name, account.Admin ? HomeText.AdminNeedsPin : Reach(account), Cells(pin, download, offered), words: "pin code can download children enfants qui regarde who’s watching profil profile");
            row.Lead = new Icon(account.Pin ? "lock" : "user", 16) { Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center };
            return row;
        }
    }

    /// <summary>A profile's 4 digits: added, changed or taken off; <paramref name="offer"/> puts an administrator's profile in the home with them.</summary>
    private async Task AskPinAsync(JellyfinClient client, HomeAccount account, bool offer = false)
    {
        var box = new TextBox { Width = 110, MaxLength = 4, FontSize = 16, HorizontalAlignment = HorizontalAlignment.Left, HorizontalContentAlignment = HorizontalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(box, HomeText.PinOf(account.Name));
        box.AddHandler(Avalonia.Input.InputElement.TextInputEvent, (_, e) => { if (e.Text is { } typed && !typed.All(char.IsAsciiDigit)) e.Handled = true; }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        var status = Note("");
        List<(string, string?, string, int)> buttons = [(L("Annuler", "Cancel"), null, "quiet", 0), (L("Enregistrer le code", "Save PIN"), null, "primary", 1)];
        if (account.Pin && !account.Admin) buttons.Insert(0, (L("Retirer le code", "Remove PIN"), null, "quiet", 2));
        var answer = await _shell.CardAsync(HomeText.PinOf(account.Name),
            offer ? HomeText.AdminPinFirst(account.Name) : L("Un code à 4 chiffres garde un profil des autres ; un administrateur en a toujours un.", "A 4-digit PIN keeps a profile from the others; an administrator always has one."),
            new StackPanel { Children = { box, status } }, buttons, async pressed =>
            {
                if (pressed is not (1 or 2)) return true;
                var pin = pressed == 1 ? box.Text ?? "" : null;
                if (pin is not null && (pin.Length != 4 || !pin.All(char.IsAsciiDigit))) { Say(status, HomeText.PinDigits, true); box.Focus(); return false; }
                try
                {
                    if (offer) await client.HomeOfferAsync(account.Id, true, pin);
                    else await client.HomeSetPinAsync(account.Id, pin);
                    return true;
                }
                catch (Exception ex) when (Expected(ex)) { Say(status, Words(ex), true); return false; }
            });
        if (answer is 1 or 2) await LoadAsync();
    }

    private static string Reach(HomeAccount account) =>
        (account.AllLibraries ? L("Toute la bibliothèque", "The whole library") : L("Une partie de la bibliothèque", "Part of the library"))
        + (account.MaxRating is { Length: > 0 } rating ? L($" · jusqu’à {rating}", $" · up to {rating}") : "");

    // —— The devices ——

    private IEnumerable<Control> Devices(JellyfinClient client, HomeSettings settings)
    {
        if (settings.Devices.Count == 0) yield return SettingBody(SettingNote(L("Aucun appareil pour l’instant.", "No devices yet.")));
        foreach (var device in settings.Devices.OrderByDescending(x => x.Seen))
        {
            var seen = device.Seen.ToLocalTime();
            yield return SettingOf(device.Name, HomeText.Has(device) + " · " + L($"vu le {Date(seen)} à {Time(seen)}", $"seen {Date(seen)} at {Time(seen)}"),
                SettingAction(L("Retirer…", "Remove…"), () => _ = RemoveAsync(device), name: L($"Retirer {device.Name}", $"Remove {device.Name}")), words: SettingTexts.Of("home-devices", mac: true).Name);
        }

        async Task RemoveAsync(HomeDeviceInfo device)
        {
            if (!await _shell.ConfirmAsync(L($"Retirer {device.Name} du foyer ?", $"Remove {device.Name} from the home?"), L("Son profil se ferme. Il lui faudra le mot de passe, et loin de chez toi un nouveau lien, pour revenir.", "Its profile closes. It will need the password, and away from home a new link, to come back."), L("Retirer", "Remove"), L("Annuler", "Cancel"))) return;
            try { await client.HomeRemoveDeviceAsync(device.Id); await LoadAsync(); }
            catch (Exception ex) when (Expected(ex)) { Tell(Words(ex), true); }
        }
    }

    private static Control Step(int number, string text)
    {
        var line = new DockPanel { Margin = new Thickness(0, 16, 30, 0) };
        var badge = new Squircle
        {
            Width = 22, Height = 22, CornerRadius = Ui.RadiusCard, Background = Ui.LineStrong, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = number.ToString(Lang.Culture), FontSize = 11, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        DockPanel.SetDock(badge, Dock.Left); line.Children.Add(badge);
        line.Children.Add(new TextBlock { Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        return line;
    }
}
