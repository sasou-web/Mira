using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// « Ta party » (Réglages → Famille & amis → Amis): this account's one link to watch together (JellyfinClient.PartyAsync),
// made anew when it went too far (the old one stops, its guests go); for an administrator, the guests it let in, each
// taken back on its own (GuestLinks, JellyfinClient.GuestLinksAsync; the extension makes each guest's account and
// deletes it with them), the links of one device made before party links, and the address on the Internet the links
// start with: the one Tailscale Funnel gives the PC of Jellyfin, which Mira turns on itself there
// (TailscaleCli.OpenFunnel), after saying what it means.
public partial class MainWindow
{
    private bool _guestBusy;
    private Task _guestShowing = Task.CompletedTask;
    /// <summary>The page where Funnel is allowed on the tailnet, when Tailscale asked for it.</summary>
    private string? _funnelPage;
    /// <summary>The address is being changed: its form shows although one is set.</summary>
    private bool _guestAddressEditing;

    /// <summary>The row, for an account whose Jellyfin's extension makes party links (an administrator also sees its guests).</summary>
    /// <summary>What the last reading could not get, said under the link: taken away by the next one that gets through.</summary>
    private string _guestFailure = "";
    private async Task ShowGuestLinksAsync()
    {
        if (_guestBusy) return;
        if (_demo || _client is not { } client) { GuestRow.Visibility = Visibility.Collapsed; HideGuestAdmin(); return; }
        GuestRules.Text = L("Un seul lien pour regarder ensemble, le même à chaque fois : envoie-le à qui tu veux. Qui l’ouvre te rejoint, sans compte ni rien à régler.",
            "One link to watch together, always the same: send it to whoever you like. Whoever opens it joins you, with no account and nothing to set up.");
        PartyLink? party = null;
        GuestLinkList? list = null;
        try
        {
            party = await client.PartyAsync(ct: _connectionLifetime.Token);
            if (await client.IsAdministratorAsync() == true) list = await client.GuestLinksAsync(_connectionLifetime.Token);
        }
        catch (RelayRefusedException) { list = null; }
        catch (Exception ex) when (IsExpected(ex)) { if (GuestRow.Visibility == Visibility.Visible) GuestStatus.Text = _guestFailure = ServerError(ex); return; }
        if (_guestFailure.Length > 0 && GuestStatus.Text == _guestFailure) GuestStatus.Text = "";
        _guestFailure = "";
        if (!ReferenceEquals(client, _client) || _guestBusy) return;
        if (party is null && list is null) { GuestRow.Visibility = Visibility.Collapsed; HideGuestAdmin(); return; }
        ShowParty(party);
        if (list is null) { HideGuestAdmin(); GuestList.Children.Clear(); }
        else await RenderGuestLinksAsync(client, list);
        GuestRow.Visibility = Visibility.Visible;
    }

    private PartyLink? _partyLink;
    private void ShowParty(PartyLink? party)
    {
        PartyPanel.Visibility = PartyButtons.Visibility = party is null ? Visibility.Collapsed : Visibility.Visible;
        // « Link copied. This link only works at home » goes once it no longer does.
        if (_partyLink is { } before && before.Copied() != party?.Copied() && GuestStatus.Text == before.Copied()) GuestStatus.Text = "";
        _partyLink = party; GuestRow.Dot = null; GuestRow.State = "";
        if (party is null) return;
        GuestRow.State = party.Reaches; GuestRow.Dot = party.Reaches.Length == 0 ? null : Palette.Get("Warning");
        PartyLinkBox.Text = party.Link;
        PartyReach.Text = party.Said ?? "";
        PartyReach.Foreground = Palette.Get(party.Reaches.Length == 0 ? "Muted" : "Warning");
        PartyReach.Visibility = string.IsNullOrWhiteSpace(party.Said) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void HideGuestAdmin()
    {
        GuestAddressPanel.Visibility = GuestFunnelPanel.Visibility = GuestAddressLine.Visibility = Visibility.Collapsed;
    }

    private async Task RenderGuestLinksAsync(JellyfinClient client, GuestLinkList list)
    {
        var address = list.Address;
        var asking = address is null || _guestAddressEditing;
        // On Jellyfin's PC, Mira opens Funnel itself: its command and the address by hand only when asked for, or when
        // Tailscale refused (a newcomer met PowerShell there, 2026-12-27).
        var here = asking && await JellyfinOnThisPcAsync(client) && ReferenceEquals(client, _client);
        GuestAddressPanel.Visibility = asking && (!here || _guestAddressEditing) ? Visibility.Visible : Visibility.Collapsed;
        GuestFunnelPanel.Visibility = Visibility.Collapsed;
        GuestCommandBox.Text = GuestLinks.FunnelCommand(client.Connection.Server);
        if (asking)
        {
            if (address is not null && GuestAddressBox.Text.Length == 0) GuestAddressBox.Text = address;
            if (here)
            {
                GuestFunnelText.Text = GuestLinks.FunnelPrivacy;
                GuestEnableButton.Visibility = _funnelPage is null ? Visibility.Collapsed : Visibility.Visible;
                GuestOtherButton.Visibility = _guestAddressEditing ? Visibility.Collapsed : Visibility.Visible;
                GuestFunnelPanel.Visibility = Visibility.Visible;
            }
        }
        GuestAddressLine.Visibility = address is null || asking ? Visibility.Collapsed : Visibility.Visible;
        GuestAddressText.Text = GuestLinks.AddressLine(list) ?? "";

        GuestList.Children.Clear();
        // Only the party's guests: the older one-device links went with Mira web, swept by the extension after 7 days unused.
        var guests = (list.Invites ?? []).Where(x => x.Party).ToList();
        if (guests.Count > 0) GuestRow.State = Lang.Count(guests.Count, "invité", "invités", "guest", "guests");
        if (guests.Count == 0)
            GuestList.Children.Add(SettingBody(SettingNote(L("Personne pour l’instant. Chaque appareil qui ouvre ton lien sans compte ici y apparaît, avec le prénom donné.", "Nobody yet. Each device that opens your link without an account here shows up, with the first name given."))));
        foreach (var invite in guests) GuestList.Children.Add(GuestLine(invite));
    }

    /// <summary>A guest of the party: who, where it is, « Retirer ».</summary>
    private SettingLine GuestLine(GuestLink invite)
    {
        var remove = SettingAction(L("Retirer", "Take back"), () => _ = RemoveGuestLinkAsync(invite));
        AutomationProperties.SetName(remove, L($"Retirer {invite.Name}", $"Remove {invite.Name}"));
        return SettingOf(invite.Name, GuestLinks.State(invite, DateTimeOffset.Now), remove, words: "guest invité");
    }

    private void PartyCopy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(GuestLinks.Message(PartyLinkBox.Text)); GuestStatus.Text = _partyLink?.Copied(GuestRow.IsExpanded) ?? ""; }
        catch (System.Runtime.InteropServices.ExternalException) { GuestStatus.Text = L("Le presse-papiers est occupé : réessaie.", "The clipboard is busy: try again."); }
    }

    /// <summary>« Faire un nouveau lien »: the old one stops, the guests it let in leave the group and lose their account.</summary>
    private async void PartyNew_Click(object sender, RoutedEventArgs e)
    {
        if (_client is not { } client || _guestBusy) return;
        if (!await ConfirmAsync(L("Faire un nouveau lien ?", "Make a new link?"),
            L("L’ancien lien ne marchera plus, et ceux qui sont entrés sans compte sortent du groupe : leur compte est supprimé de Jellyfin. Tes amis qui ont un compte ici ne perdent rien.",
                "The old link will stop working, and those who came in without an account leave the group: their account is deleted from Jellyfin. Your friends with an account here lose nothing."),
            L("Faire un nouveau lien", "Make a new link"), L("Garder celui-ci", "Keep this one"))) return;
        _guestBusy = true; PartyNewButton.IsEnabled = false;
        var ct = _connectionLifetime.Token;
        try
        {
            var party = await client.PartyAsync(fresh: true, ct);
            if (!ReferenceEquals(client, _client)) return;
            ShowParty(party); ForgetDiscordParty();
            GuestStatus.Text = L("Nouveau lien prêt : l’ancien ne marche plus.", "New link ready: the old one no longer works.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        catch (Exception ex) when (IsExpected(ex)) { GuestStatus.Text = ServerError(ex); }
        finally { _guestBusy = false; PartyNewButton.IsEnabled = true; }
        await ShowGuestLinksAsync();
    }

    private async Task RemoveGuestLinkAsync(GuestLink invite)
    {
        if (_client is not { } client || _guestBusy) return;
        var question = L($"{invite.Name} sort du groupe tout de suite. Son compte est supprimé de Jellyfin ; s’il rouvre ton lien, il entre de nouveau.", $"{invite.Name} leaves the group right away. Their account is deleted from Jellyfin; if they open your link again, they come back in.");
        if (!await ConfirmAsync(L($"Retirer {invite.Name} ?", $"Remove {invite.Name}?"), question, L("Retirer", "Take back"), L("Garder", "Keep"))) return;
        _guestBusy = true;
        var ct = _connectionLifetime.Token;
        try
        {
            await client.RemoveGuestLinkAsync(invite.Id, ct);
            GuestStatus.Text = L($"{invite.Name} retiré.", $"{invite.Name} removed.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        catch (Exception ex) when (IsExpected(ex)) { GuestStatus.Text = ServerError(ex); }
        finally { _guestBusy = false; }
        await ShowGuestLinksAsync();
    }

    private void GuestCommandCopy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(GuestCommandBox.Text); GuestFunnelStatus.Text = L("Commande copiée.", "Command copied."); }
        catch (System.Runtime.InteropServices.ExternalException) { GuestFunnelStatus.Text = L("Le presse-papiers est occupé : réessaie.", "The clipboard is busy: try again."); }
    }
    private void GuestAddress_KeyDown(object sender, KeyEventArgs e)
    { if (e.Key == Key.Enter) { e.Handled = true; GuestAddressSave_Click(sender, e); } }
    private async void GuestAddressSave_Click(object sender, RoutedEventArgs e) => await SaveGuestAddressAsync(GuestAddressBox.Text.Trim());
    private async Task SaveGuestAddressAsync(string? address)
    {
        if (_client is not { } client || _guestBusy) return;
        _guestBusy = true; GuestAddressSave.IsEnabled = false; GuestFunnelStatus.Text = "";
        var ct = _connectionLifetime.Token;
        try
        {
            var list = await client.SetGuestAddressAsync(string.IsNullOrEmpty(address) ? null : address, ct);
            if (!ReferenceEquals(client, _client)) return;
            _guestAddressEditing = false; GuestAddressBox.Clear();
            GuestFunnelStatus.Text = list.Address is null ? "" : L("Adresse enregistrée.", "Address saved.");
            await RenderGuestLinksAsync(client, list);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex)) { GuestFunnelStatus.Text = ServerError(ex); }
        finally { _guestBusy = false; GuestAddressSave.IsEnabled = true; }
    }
    private async void GuestAddressChange_Click(object sender, RoutedEventArgs e)
    {
        _guestAddressEditing = true;
        await ShowGuestLinksAsync();
        GuestAddressBox.Focus(); GuestAddressBox.SelectAll();
    }

    /// <summary>
    /// « Ouvrir Mira à Internet »: Funnel turned on for /Mira by Tailscale's command line, in the person's rights, then
    /// its address given to the extension. Tailscale may first want Funnel allowed on the tailnet: its page is offered.
    /// </summary>
    private async void GuestFunnel_Click(object sender, RoutedEventArgs e)
    {
        if (_client is not { } client || _guestBusy) return;
        _guestBusy = true; GuestFunnelButton.IsEnabled = false; GuestFunnelStatus.Text = L("Ouverture de Funnel…", "Opening Funnel…");
        try
        {
            var server = client.Connection.Server;
            if (GuestLinks.FunnelBlocked((await client.GuestLinksAsync(_connectionLifetime.Token)).Guarded, await Task.Run(TailscaleCli.Status)) is { } blocked) { GuestFunnelStatus.Text = blocked; return; }
            var (serves, address, elsewhere) = await Task.Run(() => TailscaleCli.Funnel(server));
            string? page = null;
            if (!serves || await LeadsNowhereAsync(elsewhere, _connectionLifetime.Token)) (serves, address, page) = await Task.Run(() => TailscaleCli.OpenFunnel(server));
            if (!ReferenceEquals(client, _client)) return;
            _funnelPage = page;
            GuestEnableButton.Visibility = page is null ? Visibility.Collapsed : Visibility.Visible;
            if (serves && address is not null)
            {
                _guestBusy = false;
                await SaveGuestAddressAsync(address);
                return;
            }
            var tailscale = page is null ? await Task.Run(TailscaleCli.Read) : null;
            // Refused by Tailscale: its own answer is worth reading, by the command then shown.
            if (tailscale is { Readable: true }) { _guestAddressEditing = true; GuestAddressPanel.Visibility = Visibility.Visible; GuestOtherButton.Visibility = Visibility.Collapsed; }
            GuestFunnelStatus.Text = page is not null
                ? L("Tailscale demande d’abord d’autoriser Funnel : touche « Autoriser Funnel sur Tailscale », accepte sur sa page, puis « Ouvrir Mira à Internet » de nouveau.",
                    "Tailscale first asks to allow Funnel: press “Allow Funnel on Tailscale”, accept on its page, then “Open Mira to the Internet” again.")
                : tailscale is { Readable: true }
                    ? L("Tailscale n’a pas ouvert Funnel. Lance la commande ci-dessous dans PowerShell pour voir ce qu’il répond.", "Tailscale didn’t open Funnel. Run the command below in PowerShell to see what it says.")
                    : tailscale is { Installed: true }
                        ? L("Tailscale ne répond pas sur ce PC : ouvre-le et connecte-toi, puis réessaie.", "Tailscale isn’t answering on this PC: open it and sign in, then try again.")
                        : L("Il faut d’abord l’app Tailscale sur ce PC, gratuite (tailscale.com/download) : installe-la, connecte-toi, puis réessaie.", "This PC needs the Tailscale app first, free (tailscale.com/download): install it, sign in, then try again.");
        }
        catch (OperationCanceledException) when (_connectionLifetime.IsCancellationRequested) { GuestFunnelStatus.Text = ""; }
        catch (Exception ex) when (IsExpected(ex)) { GuestFunnelStatus.Text = ServerError(ex); }
        finally { _guestBusy = false; GuestFunnelButton.IsEnabled = true; }
    }
    private void GuestEnable_Click(object sender, RoutedEventArgs e) { if (_funnelPage is { } page) OpenWebPage(page); }

    /// <summary>« Sans compte ni Tailscale ? » of the invitation: the party's row in Réglages, or Funnel's on « Loin de chez toi » while it is to set.</summary>
    private async void InviteGuestLink_Click(object sender, RoutedEventArgs e)
    {
        await CloseInviteAsync();
        Settings_Click(this, new());
        SelectSettingsTab("sharing");
        await _guestShowing;
        if (GuestRow.Visibility != Visibility.Visible || SettingsOverlay.Visibility != Visibility.Visible) return;
        // Funnel's address, still to set, is on « Loin de chez toi » (ogsas, 2026-11-20): the page that opens to the Internet.
        if (GuestFunnelPanel.Visibility == Visibility.Visible || GuestAddressPanel.Visibility == Visibility.Visible) SelectSettingsTab("away");
        else { GuestRow.BringIntoView(); return; }
        // Tailscale is still to install on this PC: the page says so on top, the row comes after.
        await ReadTailscaleAppAsync();
        if (TailscaleAppMissing || SettingsOverlay.Visibility != Visibility.Visible) return;
        _ = Dispatcher.BeginInvoke(() => { AwayFunnelRow.IsExpanded = true; AwayFunnelRow.BringIntoView(); if (GuestFunnelPanel.Visibility == Visibility.Visible) GuestFunnelButton.Focus(); else GuestAddressBox.Focus(); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Funnel, opened before Jellyfin changed port or base address, sends the party links where no Jellyfin answers any
    /// more: it is opened again, on the right one. One still answered there (a proxy in front of it) stays as it is.
    /// </summary>
    private static async Task<bool> LeadsNowhereAsync(string? elsewhere, CancellationToken ct) =>
        elsewhere is not null && (await JellyfinSetup.ProbeAsync(new Uri(elsewhere + "/guest/"), ct: ct)).Answer is ServerAnswer.Nothing or ServerAnswer.Other;

    /// <summary>Tailscale's page to allow Funnel on the tailnet, offered once per session when it asks for it.</summary>
    private bool _funnelAsked;
    /// <summary>Why the public link was closed or left closed, said once per session.</summary>
    private bool _funnelBlockedSaid;
    /// <summary>
    /// Party links that work everywhere, with nothing to set up: on the PC of Jellyfin, an administrator's account,
    /// Funnel opened for /Mira by itself (at sign-in and when a party is shared) and its address given to the
    /// extension. When Tailscale first wants Funnel allowed on the tailnet (its admin's one-time consent, which no
    /// program may give), its page is offered once, then Funnel opens as soon as it is allowed. True once it serves Mira.
    /// Never without what keeps the rest at home (<see cref="GuestLinks.FunnelBlocked"/>): found open then, it is closed,
    /// its address taken back from the extension, and the reason said.
    /// </summary>
    private async Task<bool> KeepFunnelOpenAsync(JellyfinClient client, CancellationToken ct)
    {
        try
        {
            if (!await JellyfinOnThisPcAsync(client) || await client.IsAdministratorAsync(ct) != true) return false;
            var list = await client.GuestLinksAsync(ct);
            var server = client.Connection.Server;
            var (serves, address, elsewhere) = await Task.Run(() => TailscaleCli.Funnel(server), ct);
            if (GuestLinks.FunnelBlocked(list.Guarded, await Task.Run(TailscaleCli.Status, ct)) is { } blocked)
            {
                if (serves) await Task.Run(TailscaleCli.CloseFunnel, ct);
                if (address is not null && string.Equals(list.Address?.TrimEnd('/'), address, StringComparison.OrdinalIgnoreCase)) await client.SetGuestAddressAsync(null, ct);
                if (ReferenceEquals(client, _client) && !_funnelBlockedSaid) { _funnelBlockedSaid = true; SetError(blocked); }
                return false;
            }
            string? page = null;
            // Read away from the window: `tailscale status` may take its 10 s, twice, when Tailscale is stuck (this runs at every start).
            if (serves ? await LeadsNowhereAsync(elsewhere, ct) : await Task.Run(() => TailscaleCli.Read().Readable, ct)) (serves, address, page) = await Task.Run(() => TailscaleCli.OpenFunnel(server), ct);
            if (!ReferenceEquals(client, _client)) return false;
            if (serves && address is not null)
            {
                if (!string.Equals(list.Address?.TrimEnd('/'), address.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)) await client.SetGuestAddressAsync(address, ct);
                return true;
            }
            if (page is null || _funnelAsked) return false;
            _funnelAsked = true;
            SetNotice(L("Pour que tes liens de party marchent partout, Tailscale demande d’autoriser Funnel une fois sur ton compte.", "For your party links to work everywhere, Tailscale asks you to allow Funnel once on your account."),
                L("Autoriser", "Allow"), () => { OpenWebPage(page); _ = AwaitFunnelAsync(client, ct); });
            return false;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return false; }
        catch (Exception ex) when (IsExpected(ex)) { return false; }
    }
    /// <summary>Funnel allowed on Tailscale's page: opened here as soon as it is (every 5 s, 10 minutes at most).</summary>
    private async Task AwaitFunnelAsync(JellyfinClient client, CancellationToken ct)
    {
        try
        {
            for (var i = 0; i < 120 && ReferenceEquals(client, _client); i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                var (serves, address, _) = await Task.Run(() => TailscaleCli.OpenFunnel(client.Connection.Server), ct);
                if (!serves || address is null) continue;
                await client.SetGuestAddressAsync(address, ct);
                SetDone(L("Funnel est ouvert : tes liens de party marchent partout.", "Funnel is open: your party links work everywhere."));
                if (InviteOverlay.Visibility == Visibility.Visible) await ShowPartyAsync(client, opened: true);
                return;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex)) { }
    }
}
