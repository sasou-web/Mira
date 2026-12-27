using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;
using static Mira.Mac.Views.SettingUi;

namespace Mira.Mac.Views;

/// <summary>
/// « Ta party » of the settings, as on Windows: this account's one link to watch together, made anew when it went too
/// far (the old one stops, its guests go); for an administrator, the guests it let in, each taken back on its own, the
/// links of one device made before party links, and the address on the Internet the links start with: the one
/// Tailscale Funnel gives the PC of Jellyfin, typed here once (<see cref="GuestLinks"/>).
/// </summary>
public sealed class GuestLinksSection
{
    private readonly MainWindow _shell;
    /// <summary>What the last press on the party's line said, and on Funnel's: each under its own.</summary>
    private readonly TextBlock _status = SettingSaid(), _funnelStatus = SettingSaid();
    private readonly SettingFold _party = new() { Key = "party", IsVisible = false }, _away = new() { Key = "away-party", IsVisible = false };
    private readonly StackPanel _funnel = new();
    private bool _editing, _busy;

    public Control Section { get; }
    /// <summary>Funnel's address, on « Loin de chez toi » (ogsas, 2026-11-20): the way in from the Internet, for a party's guests.</summary>
    public Control Funnel => _away;

    public GuestLinksSection(MainWindow shell)
    {
        _shell = shell;
        Section = SettingCard(L("Sans compte", "Without an account"), _party, SettingJoined(_status));
        _away.Content = SettingInside(SettingBody(_funnel, _funnelStatus));
        _ = LoadAsync();
    }

    internal bool Shown => _party.IsVisible;
    /// <summary>The last reading did not get through, and says so under the link: the next one that does takes it away.</summary>
    internal bool Failed => _failure.Length > 0;
    private string _failure = "";
    internal async Task LoadAsync()
    {
        if (_shell.Session?.Client is not { } client) return;
        try
        {
            var party = await client.PartyAsync();
            var list = await client.IsAdministratorAsync() == true ? await client.GuestLinksAsync() : null;
            if (Failed && _status.Text == _failure) _status.Text = "";
            _failure = "";
            if (party is null && list is null) { _party.IsVisible = _away.IsVisible = false; return; }
            // « Link copied. This link only works at home » goes once it no longer does.
            if (_link is { } before && before.Copied() != party?.Copied() && _status.Text == before.Copied()) _status.Text = "";
            _link = party;
            Render(list);
            _party.IsVisible = true;
        }
        catch (Exception ex) when (Errors.Expected(ex)) { if (_party.IsVisible) _status.Text = _failure = Errors.Friendly(ex); }
    }

    private PartyLink? _link;

    private void Render(GuestLinkList? list)
    {
        var rows = new List<Control?>();
        _party.Extra = null; _party.Dot = null; _party.State = "";
        var about = new StackPanel
        {
            Children = { SettingNote(L("Un seul lien pour regarder ensemble, le même à chaque fois : envoie-le à qui tu veux. Qui l’ouvre te rejoint, sans compte ni rien à régler.",
            "One link to watch together, always the same: send it to whoever you like. Whoever opens it joins you, with no account and nothing to set up.")) }
        };
        if (_link is { } party)
        {
            var near = party.Reaches.Length == 0;
            _party.State = party.Reaches; _party.Dot = near ? null : Ui.Warning;
            _party.Extra = SettingActions(SettingAction(L("Nouveau lien…", "New link…"), () => _ = RenewAsync(), "quiet"),
                SettingAction(L("Copier", "Copy"), () => _ = CopyAsync(party), name: L("Copier le lien de ta party", "Copy your party link")));
            var field = new TextBox { Text = party.Link, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 14, MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
            Avalonia.Automation.AutomationProperties.SetName(field, L("Lien de ta party", "Your party link"));
            about.Children.Add(field);
            if (!string.IsNullOrWhiteSpace(party.Said)) { var said = SettingNote(party.Said, top: 8); if (!near) said.Foreground = Ui.WarningText; about.Children.Add(said); }
        }
        rows.Add(SettingBody(about));
        if (list is not null)
        {
            // Only the party's guests: the older one-device links went with Mira web, swept by the extension after 7 days unused.
            var guests = (list.Invites ?? []).Where(x => x.Party).ToList();
            if (guests.Count > 0) _party.State = Lang.Count(guests.Count, "invité", "invités", "guest", "guests");
            if (guests.Count == 0)
                rows.Add(SettingBody(SettingNote(L("Personne pour l’instant. Chaque appareil qui ouvre ton lien sans compte ici y apparaît, avec le prénom donné.", "Nobody yet. Each device that opens your link without an account here shows up, with the first name given."))));
            rows.AddRange(guests.Select(invite => SettingOf(invite.Name, GuestLinks.State(invite, DateTimeOffset.Now),
                SettingAction(L("Retirer", "Take back"), () => _ = RemoveAsync(invite), name: L($"Retirer {invite.Name}", $"Remove {invite.Name}")), words: "guest invité")));
        }
        _party.Content = SettingInside(rows);

        _funnel.Children.Clear();
        _away.IsVisible = list is not null;
        if (list is null) return;
        var open = list.Address is not null;
        _away.State = open ? SettingOn : SettingOff; _away.Dot = open ? Ui.Success : null;
        if (!open || _editing) _funnel.Children.Add(AddressForm(list.Address));
        else if (GuestLinks.AddressLine(list) is { } address)
        {
            var line = new DockPanel();
            var change = SettingAction(L("Changer", "Change"), () => { _editing = true; _ = LoadAsync(); }, "quiet", L("Changer l’adresse des liens", "Change the address of the links"));
            change.VerticalAlignment = VerticalAlignment.Top; change.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(change, Dock.Right); line.Children.Add(change);
            line.Children.Add(SettingNote(address));
            _funnel.Children.Add(line);
        }
    }

    /// <summary>The address of the links: what to run on the PC of Jellyfin, and the field for what it shows.</summary>
    private Control AddressForm(string? current)
    {
        var command = new TextBox { Text = GuestLinks.FunnelCommand(_shell.Session?.Connection.Server), IsReadOnly = true, FontSize = 13, MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left };
        Avalonia.Automation.AutomationProperties.SetName(command, L("Commande de Funnel", "Funnel command"));
        var box = new TextBox { Text = current ?? "", Width = 340, FontSize = 14, Watermark = "https://pc.tailnet.ts.net" };
        Avalonia.Automation.AutomationProperties.SetName(box, L("Adresse publique de Mira", "Mira’s public address"));
        Button? save = null;
        async Task SaveAsync()
        {
            if (_shell.Session?.Client is not { } client || _busy) return;
            _busy = true; save!.IsEnabled = false; _funnelStatus.Text = "";
            try
            {
                var list = await client.SetGuestAddressAsync(string.IsNullOrWhiteSpace(box.Text) ? null : box.Text.Trim());
                _editing = false;
                _funnelStatus.Text = list.Address is null ? "" : L("Adresse enregistrée.", "Address saved.");
                Render(list);
            }
            catch (Exception ex) when (Errors.Expected(ex)) { _funnelStatus.Text = Errors.Friendly(ex); }
            finally { _busy = false; save.IsEnabled = true; }
        }
        save = SettingAction(L("Enregistrer", "Save"), () => _ = SaveAsync(), "primary");
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = SaveAsync(); } };
        return Ui.Column(10,
            SettingNote(L("Pour qu’un lien marche depuis Internet, ouvre Mira au monde par Tailscale Funnel sur le PC de Jellyfin, dans un terminal :", "For a link to work from the Internet, open Mira to the world with Tailscale Funnel on the Jellyfin PC, in a terminal:")),
            command, SettingNote(GuestLinks.FunnelPrivacy),
            SettingNote(L("Écris ici l’adresse qu’il affiche :", "Type the address it shows here:")),
            Ui.Row(10, box, save));
    }

    /// <summary>« Nouveau lien… »: the old one stops, the guests it let in leave the group and lose their account.</summary>
    private async Task RenewAsync()
    {
        if (_shell.Session?.Client is not { } client || _busy) return;
        if (!await _shell.ConfirmAsync(L("Faire un nouveau lien ?", "Make a new link?"),
            L("L’ancien lien ne marchera plus, et ceux qui sont entrés sans compte sortent du groupe : leur compte est supprimé de Jellyfin. Tes amis qui ont un compte ici ne perdent rien.",
                "The old link will stop working, and those who came in without an account leave the group: their account is deleted from Jellyfin. Your friends with an account here lose nothing."),
            L("Faire un nouveau lien", "Make a new link"), L("Garder celui-ci", "Keep this one"))) return;
        _busy = true;
        try
        {
            _link = await client.PartyAsync(fresh: true); _shell.PartyLinkChanged();
            _status.Text = L("Nouveau lien prêt : l’ancien ne marche plus.", "New link ready: the old one no longer works.");
        }
        catch (Exception ex) when (Errors.Expected(ex)) { _status.Text = Errors.Friendly(ex); }
        finally { _busy = false; }
        await LoadAsync();
    }

    private async Task CopyAsync(PartyLink party)
    {
        if (TopLevel.GetTopLevel(_shell)?.Clipboard is not { } clipboard) { _status.Text = L("Copie impossible ici : sélectionne le lien.", "Can’t copy here: select the link."); return; }
        await clipboard.SetTextAsync(GuestLinks.Message(party.Link));
        _status.Text = party.Copied(_party.IsExpanded);
    }

    private async Task RemoveAsync(GuestLink invite)
    {
        if (_shell.Session?.Client is not { } client || _busy) return;
        if (!await _shell.ConfirmAsync(L($"Retirer {invite.Name} ?", $"Remove {invite.Name}?"),
            L($"{invite.Name} sort du groupe tout de suite. Son compte est supprimé de Jellyfin ; s’il rouvre ton lien, il entre de nouveau.", $"{invite.Name} leaves the group right away. Their account is deleted from Jellyfin; if they open your link again, they come back in."),
            L("Retirer", "Take back"), L("Garder", "Keep"))) return;
        _busy = true;
        try
        {
            await client.RemoveGuestLinkAsync(invite.Id);
            _status.Text = L($"{invite.Name} retiré.", $"{invite.Name} removed.");
        }
        catch (Exception ex) when (Errors.Expected(ex)) { _status.Text = Errors.Friendly(ex); }
        finally { _busy = false; }
        await LoadAsync();
    }
}
