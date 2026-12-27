using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Mira.Core;
using Mira.Core.Family;
using Mira.Core.Tailscale;
using Mira.Core.TorLink;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// Réglages → Famille & amis → Famille, for the administrator of a Jellyfin with Mira's extension (/Mira/home): the home's password, the
/// home link (away from home: its QR code, when it ends), which accounts are profiles of the home and their PINs, the
/// devices in the home, and the one-time setup of Tailscale (the tag, the OAuth client, the verdict on the policy as the
/// extension reads it, and its fix in one click). Drawn from what the extension says each time the section opens.
/// </summary>
public partial class MainWindow
{
    /// <summary>The client whose extension was asked whether it has a home: the section listed for its administrator alone.</summary>
    private JellyfinClient? _familyProbed;
    private int _familyDraw;
    private HomeLinkMade? _familyLink;
    /// <summary>The account it was made with: another one's home has its own.</summary>
    private JellyfinClient? _familyLinkOf;

    /// <summary>Réglages opened: « Foyer » listed when this account administers a Jellyfin whose extension has the home.</summary>
    private async Task ProbeFamilySettingsAsync()
    {
        if (_demo || InParty || _client is not { } client) { FamilySettingsNav.Visibility = Visibility.Collapsed; ShowSettingsGroups(); return; }
        if (ReferenceEquals(client, _familyProbed)) return;
        _familyProbed = client;
        bool shown;
        try { shown = await IsAdministratorAsync(client) && await client.HomeSettingsAsync(_connectionLifetime.Token) is not null; }
        catch (Exception ex) when (IsExpected(ex) || ex is RelayRefusedException) { _familyProbed = null; if (NotAnswering) return; shown = false; }
        if (!ReferenceEquals(client, _client)) return;
        FamilySettingsNav.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        ShowSettingsGroups();
        if (shown && _settingsTab == "away") _ = ShowFamilySettingsAsync();
        // Known only once a search had begun (a slow server): looked for there too.
        if (shown && _settingsSearching) _ = FindFamilyAsync();
    }

    /// <param name="away">Asked from « Loin de chez toi »: a failure is said there too, in the place of the home's Tailscale.</param>
    private async Task ShowFamilySettingsAsync(bool away = false)
    {
        var draw = ++_familyDraw;
        if (_client is not { } client) return;
        if (FamilySettings.Children.Count == 0) FamilySettings.Children.Add(FamilyNote(L("Lecture du foyer…", "Reading the home…")));
        HomeSettings? settings; HomeTailnetState? tailnet = null;
        try
        {
            settings = await client.HomeSettingsAsync(_connectionLifetime.Token);
            if (settings is not null)
                try { tailnet = await client.HomeTailnetAsync(_connectionLifetime.Token); }
                catch (RelayRefusedException) { tailnet = null; }
        }
        catch (Exception ex) when (IsExpected(ex) || ex is RelayRefusedException)
        {
            // This administrator's profile put out by the change just made (the home turned off, an extension before 0.9.35).
            if (ex is UnauthorizedAccessException && await ProfileSessionEndedAsync(client)) return;
            if (draw != _familyDraw) return;
            FamilySettings.Children.Clear();
            FamilySettings.Children.Add(FamilyNote(ex is RelayRefusedException ? ex.Message : Friendly(ex), problem: true));
            FamilySettings.Children.Add(FamilyButton(L("Réessayer", "Try again"), () => _ = ShowFamilySettingsAsync(), quiet: true));
            if (away) AwayFamilyCard.Child = SettingCard("", SettingBody(SettingNote(FamilyProblem(ex), problem: true), Spaced(SettingAction(L("Réessayer", "Try again"), () => _ = ShowFamilySettingsAsync(away: true)), 12)));
            return;
        }
        if (draw != _familyDraw || !ReferenceEquals(client, _client)) return;
        if (settings is null) { FamilySettings.Children.Clear(); FamilySettings.Children.Add(FamilyNote(HomeText.NoExtension, problem: true)); return; }
        // The home's Tailscale lives in « Loin de chez toi » with the other ways in (ogsas, 2026-11-20, maquette A);
        // here, only where it stands and the way there. Its guide opens there too.
        AwayFamilyCard.Child = FamilyAwayCard(client, tailnet);
        _awayFamily = settings; _awayHome = tailnet; _awayKnown = true;
        ShowAway();
        _familySaid = SettingSaid(); _familySaid.Margin = new Thickness(0, 0, 0, 12);
        Redraw(FamilySettings, () =>
        {
            FamilySettings.Children.Clear();
            foreach (var part in FamilyParts(client, settings, tailnet)) FamilySettings.Children.Add(part);
        });
    }

    /// <summary>What the last press on the page said, under its first card.</summary>
    private TextBlock _familySaid = new();
    private void FamilyTell(string text, bool problem = false)
    {
        _familySaid.Text = text;
        if (problem) _familySaid.Foreground = Palette.Get("Danger"); else _familySaid.ClearValue(TextBlock.ForegroundProperty);
        AutomationProperties.SetLiveSetting(_familySaid, problem ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
    }
    private string FamilyProblem(Exception ex) => ex is RelayRefusedException ? ex.Message : Friendly(ex);

    private IEnumerable<FrameworkElement> FamilyParts(JellyfinClient client, HomeSettings settings, HomeTailnetState? tailnet)
    {
        var said = new Border { Padding = new Thickness(SettingGroup.Edge, 0, SettingGroup.Edge, 0), Child = _familySaid };
        SettingGroup.SetJoined(said, true);
        if (!settings.Home)
            yield return SettingEmpty("users", L("Un mot de passe pour toute la famille", "One password for the whole family"), L("Chacun le tape une fois sur son appareil, puis choisit son profil.", "Everyone types it once on their device, then picks their profile."),
                L("Activer le foyer…", "Turn on the home…"), () => _ = AskHomePasswordAsync(client, settings));
        foreach (var part in FamilyProfiles(client, settings, said)) yield return part;
        if (!settings.Home) yield break;

        var away = AwayNow;
        var linked = tailnet is { Connected: true };
        // Ready, « Send a home link » is beside the page's title (ShowSettingsAction); before, here, what it waits for.
        var link = SettingOf("home-link", SettingAction(L("Régler…", "Set up…"), () => SelectSettingsTab("away")));
        link.About = L("Règle d’abord « Loin de chez toi », une seule fois", "First set up “Away from home”, once only");
        var reach = SettingOf(L("Loin de chez toi", "Away from home"), AwayFromHome.Short(away.Level).TrimEnd('.'), SettingAction(away.Level == AwayLevel.Ready ? L("Ouvrir", "Open") : L("Régler…", "Set up…"), () => SelectSettingsTab("away")), away.Word, "tailscale");
        reach.Dot = away.Level switch { AwayLevel.Ready => Palette.Get("Success"), AwayLevel.Attention => Palette.Get("Warning"), _ => null };
        yield return SettingCard("",
            linked ? null : link,
            new SettingFold { Key = "home-devices", State = settings.Devices.Count.ToString(Lang.Culture), Content = SettingInside(FamilyDevices(client, settings)) },
            SettingOf("home-password", SettingAction(L("Changer…", "Change…"), () => _ = AskHomePasswordAsync(client, settings)), settings.Changed is { } changed ? L($"Depuis le {Date(changed.ToLocalTime())}", $"Since {Date(changed.ToLocalTime())}") : ""),
            reach);
        var off = SettingAction(L("Désactiver le foyer…", "Turn off the home…"), () => _ = TurnHomeOffAsync(client), quiet: true);
        off.HorizontalAlignment = HorizontalAlignment.Left;
        yield return off;
    }

    // ---- The password ----

    /// <summary>The home turned on with its password, or the password changed: who then types the new one is said (<see cref="HomeText.TypeAgain"/>).</summary>
    private async Task AskHomePasswordAsync(JellyfinClient client, HomeSettings settings)
    {
        var password = new PasswordBox();
        AutomationProperties.SetName(password, settings.Home ? L("Nouveau mot de passe du foyer", "New home password") : L("Mot de passe du foyer", "Home password"));
        var status = FamilyNote("");
        var body = new StackPanel { Children = { FieldLabel((settings.Home ? L("Nouveau mot de passe", "New password") : L("Mot de passe", "Password")) + " · " + L($"au moins {settings.MinPassword} caractères", $"at least {settings.MinPassword} characters")), password, status } };
        var done = await CardAsync(settings.Home ? L("Changer le mot de passe du foyer ?", "Change the home password?") : L("Un mot de passe pour toute la famille", "One password for the whole family"),
            settings.Home ? HomeText.TypeAgain(settings.Stays)
                : L("Sur un appareil, il ouvre « Qui regarde ? » avec les profils que tu choisis. Un administrateur n’en fait partie qu’avec un code.", "On a device, it opens “Who’s watching?” with the profiles you pick. An administrator is one of them only with a PIN."),
            body, [(L("Annuler", "Cancel"), "Quiet", 0), (settings.Home ? L("Changer", "Change") : L("Activer le foyer", "Turn on the home"), "Primary", 1)], async pressed =>
            {
                if (pressed != 1) return true;
                if (password.Password.Length < settings.MinPassword) { FamilySay(status, L($"Au moins {settings.MinPassword} caractères.", $"At least {settings.MinPassword} characters."), true); password.Focus(); return false; }
                try { await client.HomeSetPasswordAsync(password.Password, _connectionLifetime.Token); return true; }
                catch (Exception ex) when (IsExpected(ex) || ex is RelayRefusedException) { FamilySay(status, FamilyProblem(ex), true); return false; }
            });
        if (done == 1) await ShowFamilySettingsAsync();
    }

    private async Task TurnHomeOffAsync(JellyfinClient client)
    {
        if (!await ConfirmAsync(L("Désactiver le foyer ?", "Turn off the home?"), L("Tous les appareils sortent du foyer et leurs profils se ferment. Les comptes Jellyfin restent.", "Every device leaves the home and its profiles close. The Jellyfin accounts stay."), L("Désactiver", "Turn off"), L("Annuler", "Cancel"))) return;
        try { await client.HomeSetPasswordAsync(null, _connectionLifetime.Token); _familyLink = null; await ShowFamilySettingsAsync(); }
        catch (Exception ex) when (IsExpected(ex) || ex is RelayRefusedException) { FamilyTell(FamilyProblem(ex), true); }
    }

    // ---- The home link ----

    /// <summary>« Send… »: the link made as the dialog opens (or the one still waiting), its QR code, « Copy ».</summary>
    private async Task SendHomeLinkAsync(JellyfinClient client)
    {
        var status = FamilyNote("");
        var result = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        _ = OfferAsync();
        await CardAsync(L("Lien du foyer", "Home link"),
            L("Pour un appareil loin de chez toi : le lien emmène Mira jusqu’à ton Jellyfin par Tailscale, sans adresse ni compte Tailscale à créer. Il sert une seule fois et finit au bout de 48 heures ; le mot de passe reste demandé.", "For a device away from home: the link takes Mira to your Jellyfin through Tailscale, with no address to type and no Tailscale account to make. It works once and ends after 48 hours; the password is still asked for."),
            new StackPanel { Children = { result, status } },
            [(L("Nouveau lien", "New link"), "Quiet", 2), (L("Fermer", "Close"), "Quiet", 0), (L("Copier le lien", "Copy the link"), "Primary", 1)], async pressed =>
            {
                if (pressed == 2) { await MakeAsync(); return false; }
                if (pressed != 1) return true;
                if (_familyLink is not { } made) return false;
                try { Clipboard.SetText(made.Link); FamilySay(status, L("Copié : envoie-le avec le mot de passe, par deux chemins différents si tu peux.", "Copied: send it with the password, by two different ways if you can."), false); }
                catch (System.Runtime.InteropServices.ExternalException) { FamilySay(status, L("Le presse-papiers est occupé : réessaie.", "The clipboard is busy: try again."), true); }
                return false;
            });

        // The one made before, unless a device came into the home since: it works once.
        async Task OfferAsync()
        {
            var kept = ReferenceEquals(_familyLinkOf, client) ? _familyLink : null; _familyLink = null;
            if (kept is not null)
            {
                try { if (await client.HomeSettingsAsync(_connectionLifetime.Token) is { } now && kept.Waits(now.Devices, DateTimeOffset.UtcNow) && _familyLink is null) { Show(_familyLink = kept); return; } }
                catch (Exception ex) when (IsExpected(ex) || ex is RelayRefusedException) { }
                // « New link » clicked meanwhile.
                if (_familyLink is not null) return;
            }
            await MakeAsync();
        }
        async Task MakeAsync()
        {
            FamilySay(status, L("Création du lien…", "Making the link…"), false);
            try { Show(_familyLink = await client.HomeLinkAsync(_connectionLifetime.Token)); _familyLinkOf = client; FamilySay(status, "", false); }
            catch (HomeLinkRefusedException ex) { FamilySay(status, ex.Policy is { } verdict ? HomeText.Policy(verdict) : ex.Message, true); }
            catch (Exception ex) when (IsExpected(ex) || ex is RelayRefusedException) { FamilySay(status, FamilyProblem(ex), true); }
        }
        void Show(HomeLinkMade made)
        {
            result.Children.Clear();
            var line = new DockPanel();
            var qr = FamilyQr(made.Link);
            DockPanel.SetDock(qr, Dock.Left); line.Children.Add(qr);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var box = new TextBox { Text = made.Link, IsReadOnly = true, FontSize = 12 };
            AutomationProperties.SetName(box, L("Lien du foyer", "Home link"));
            text.Children.Add(box);
            text.Children.Add(FamilyNote(L($"Finit le {Date(made.Expires.ToLocalTime())} à {Time(made.Expires.ToLocalTime())}, ou dès qu’un appareil l’a utilisé.", $"Ends on {Date(made.Expires.ToLocalTime())} at {Time(made.Expires.ToLocalTime())}, or as soon as a device has used it."), margin: new Thickness(0, 10, 0, 0)));
            line.Children.Add(text);
            result.Children.Add(line);
        }
    }

    /// <summary>The link's QR code, for a phone that films the screen; whole modules, as the phone's own (<see cref="ShowPhoneQr"/>).</summary>
    private static Squircle FamilyQr(string link)
    {
        var (size, path) = PhoneLink.Qr(link);
        var module = Math.Max(2, Math.Round(132.0 / size));
        var geometry = Geometry.Parse(path); geometry.Freeze();
        var code = new Path { Data = geometry, Width = module * size, Height = module * size, Stretch = Stretch.Fill, Fill = Palette.Get("OnAccent"), SnapsToDevicePixels = true };
        RenderOptions.SetEdgeMode(code, EdgeMode.Aliased);
        var frame = new Squircle { Background = Palette.Get("Text"), CornerRadius = Palette.Control, Padding = new Thickness(10), Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Top, Child = code };
        AutomationProperties.SetName(frame, L("QR code du lien du foyer", "Home link QR code"));
        return frame;
    }

    // ---- The profiles ----

    /// <summary>The columns at the end of a profile's line: its PIN, « Can download », « In the home ».</summary>
    private static readonly double[] ProfileColumns = [116, 108, 96];
    private static Grid ProfileCells(params FrameworkElement?[] cells)
    {
        var grid = new Grid();
        for (var i = 0; i < ProfileColumns.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ProfileColumns[i]) });
            if (cells[i] is not { } cell) continue;
            cell.HorizontalAlignment = HorizontalAlignment.Center; cell.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(cell, i); grid.Children.Add(cell);
        }
        return grid;
    }

    /// <summary>The Jellyfin accounts the home offers, one line each under the names of their columns.</summary>
    private IEnumerable<FrameworkElement> FamilyProfiles(JellyfinClient client, HomeSettings settings, Border said)
    {
        TextBlock Label(string text) => new() { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("Faint"), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        var heading = Label(L("Profils", "Profiles")); heading.FontSize = 13; heading.VerticalAlignment = VerticalAlignment.Bottom;
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        var columns = ProfileCells(Label(L("Code", "PIN")), Label(HomeText.CanDownload), Label(HomeText.InHome));
        yield return new DockPanel { Margin = new Thickness(4, 10, SettingGroup.Edge, 9), Children = { DockRight(columns), DockLeft(heading) }, LastChildFill = false };

        var accounts = settings.Profiles.Where(x => !x.Disabled).OrderBy(x => x.Admin).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        yield return SettingCard("", accounts.Select(x => (UIElement)Row(x)).DefaultIfEmpty(SettingBody(SettingNote(HomeText.NoProfiles))).Append(said));

        SettingLine Row(HomeAccount account)
        {
            // An administrator's profile only with a PIN, which it keeps: turned on, the PIN is asked first.
            var offered = new Switch { IsChecked = account.Offered };
            AutomationProperties.SetName(offered, L($"Proposer {account.Name} dans le foyer", $"Offer {account.Name} in the home"));
            offered.Click += async (_, _) =>
            {
                if (account.Admin && !account.Pin && offered.IsChecked == true) { offered.IsChecked = false; await AskProfilePinAsync(client, account, offer: true); return; }
                try { await client.HomeOfferAsync(account.Id, offered.IsChecked == true, ct: _connectionLifetime.Token); FamilyTell(""); }
                catch (Exception ex) when (IsExpected(ex) || ex is RelayRefusedException) { offered.IsChecked = !offered.IsChecked; FamilyTell(FamilyProblem(ex), true); }
            };
            // « Can download »: TorLink without administering Jellyfin (an administrator always may: no switch).
            CheckBox? download = null;
            if (!account.Admin)
            {
                download = new Switch { IsChecked = account.Download };
                AutomationProperties.SetName(download, L($"{account.Name} peut télécharger", $"{account.Name} can download"));
                download.Click += async (_, _) =>
                {
                    try { await client.HomeSetDownloadAsync(account.Id, download.IsChecked == true, _connectionLifetime.Token); FamilyTell(""); }
                    catch (Exception ex) when (IsExpected(ex) || ex is RelayRefusedException) { download.IsChecked = !download.IsChecked; FamilyTell(FamilyProblem(ex), true); }
                };
            }
            FrameworkElement pin;
            if (account.Admin && !account.Offered) pin = new TextBlock { Text = L("Obligatoire", "Required"), FontSize = 13, Foreground = Palette.Get("Muted") };
            else
            {
                pin = SettingAction(account.Pin ? L("Changer…", "Change…") : L("Ajouter…", "Add…"), () => _ = AskProfilePinAsync(client, account));
                AutomationProperties.SetName(pin, HomeText.PinOf(account.Name));
            }
            var row = SettingOf(account.Name, account.Admin ? HomeText.AdminNeedsPin : AccountReach(account), ProfileCells(pin, download, offered), words: "pin code can download children enfants qui regarde who’s watching profil profile");
            row.Lead = new Icon { Kind = account.Pin ? "lock" : "user", Width = 16, Height = 16, Foreground = Palette.Get("TextSecondary"), VerticalAlignment = VerticalAlignment.Center };
            return row;
        }
    }

    /// <summary>A profile's 4 digits: added, changed or taken off; <paramref name="offer"/> puts an administrator's profile in the home with them.</summary>
    private async Task AskProfilePinAsync(JellyfinClient client, HomeAccount account, bool offer = false)
    {
        var box = new TextBox { Width = 110, MaxLength = 4, FontSize = 16, HorizontalAlignment = HorizontalAlignment.Left, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
        AutomationProperties.SetName(box, HomeText.PinOf(account.Name));
        box.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsAsciiDigit);
        box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; _ = PickAsync(1); } };
        var status = FamilyNote("");
        List<(object, string, int)> buttons = [(L("Annuler", "Cancel"), "Quiet", 0), (L("Enregistrer le code", "Save PIN"), "Primary", 1)];
        if (account.Pin && !account.Admin) buttons.Insert(0, (L("Retirer le code", "Remove PIN"), "Quiet", 2));
        var answer = await CardAsync(HomeText.PinOf(account.Name),
            offer ? HomeText.AdminPinFirst(account.Name) : L("Un code à 4 chiffres garde un profil des autres ; un administrateur en a toujours un.", "A 4-digit PIN keeps a profile from the others; an administrator always has one."),
            new StackPanel { Children = { box, status } }, buttons, async pressed =>
            {
                if (pressed is not (1 or 2)) return true;
                var pin = pressed == 1 ? box.Text : null;
                if (pin is not null && (pin.Length != 4 || !pin.All(char.IsAsciiDigit))) { FamilySay(status, HomeText.PinDigits, true); box.Focus(); return false; }
                try
                {
                    if (offer) await client.HomeOfferAsync(account.Id, true, pin, _connectionLifetime.Token);
                    else await client.HomeSetPinAsync(account.Id, pin, _connectionLifetime.Token);
                    return true;
                }
                catch (Exception ex) when (IsExpected(ex) || ex is RelayRefusedException) { FamilySay(status, FamilyProblem(ex), true); return false; }
            });
        if (answer is 1 or 2) await ShowFamilySettingsAsync();
    }

    private static string AccountReach(HomeAccount account) =>
        (account.AllLibraries ? L("Toute la bibliothèque", "The whole library") : L("Une partie de la bibliothèque", "Part of the library"))
        + (account.MaxRating is { Length: > 0 } rating ? L($" · jusqu’à {rating}", $" · up to {rating}") : "");

    // ---- The devices ----

    private IEnumerable<UIElement> FamilyDevices(JellyfinClient client, HomeSettings settings)
    {
        if (settings.Devices.Count == 0) yield return SettingBody(SettingNote(L("Aucun appareil pour l’instant.", "No devices yet.")));
        foreach (var device in settings.Devices.OrderByDescending(x => x.Seen))
        {
            var remove = SettingAction(L("Retirer…", "Remove…"), () => _ = RemoveAsync(device));
            AutomationProperties.SetName(remove, L($"Retirer {device.Name}", $"Remove {device.Name}"));
            var seen = device.Seen.ToLocalTime();
            yield return SettingOf(device.Name, HomeText.Has(device) + " · " + L($"vu le {Date(seen)} à {Time(seen)}", $"seen {Date(seen)} at {Time(seen)}"), remove, words: SettingTexts.Of("home-devices").Name);
        }

        async Task RemoveAsync(HomeDeviceInfo device)
        {
            if (!await ConfirmAsync(L($"Retirer {device.Name} du foyer ?", $"Remove {device.Name} from the home?"), L("Son profil se ferme. Il lui faudra le mot de passe, et loin de chez toi un nouveau lien, pour revenir.", "Its profile closes. It will need the password, and away from home a new link, to come back."), L("Retirer", "Remove"), L("Annuler", "Cancel"))) return;
            try { await client.HomeRemoveDeviceAsync(device.Id, _connectionLifetime.Token); await ShowFamilySettingsAsync(); }
            catch (Exception ex) when (IsExpected(ex) || ex is RelayRefusedException) { FamilyTell(FamilyProblem(ex), true); }
        }
    }

    // ---- Pieces ----

    private TextBlock FamilyNote(string text, bool problem = false, Thickness? margin = null)
    {
        var note = new TextBlock { Text = text, Style = (Style)FindResource("SettingDescription"), Margin = margin ?? new Thickness(0, 6, 30, 0), Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed };
        if (problem) note.Foreground = Palette.Get("Danger");
        return note;
    }

    private void FamilySay(TextBlock note, string text, bool problem)
    {
        note.Text = text;
        note.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (problem) note.Foreground = Palette.Get("Danger"); else note.ClearValue(TextBlock.ForegroundProperty);
        if (problem && text.Length > 0) AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Assertive);
    }

    private Button FamilyButton(string label, Action act, bool primary = false, bool quiet = false)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 0, 10, 8) };
        if (primary) button.Style = (Style)FindResource("Primary"); else if (quiet) button.Style = (Style)FindResource("Quiet");
        button.Click += (_, _) => act();
        return button;
    }

    private DockPanel FamilyStep(int number, string text)
    {
        var line = new DockPanel { Margin = new Thickness(0, 16, 30, 0) };
        var badge = new Squircle { Width = 22, Height = 22, CornerRadius = Palette.Card, Background = Palette.Get("LineStrong"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = number.ToString(Lang.Culture), FontSize = 11, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        DockPanel.SetDock(badge, Dock.Left); line.Children.Add(badge);
        line.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        return line;
    }
}
