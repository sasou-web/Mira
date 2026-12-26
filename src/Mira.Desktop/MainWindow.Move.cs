using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// « Move to another server » (<see cref="ServerMigration"/>, maquette 8 A): a row of Réglages → Serveur → Jellyfin for an
/// administrator, then a guide in four steps on Mira's card: where (a server found on the network or an address, and an
/// administrator of it), what (each account's counts, the collections, what has no equivalent), the carrying, the end.
/// Nothing changes on this server.
/// </summary>
public partial class MainWindow
{
    private bool _moving;

    private void ShowMoveRow() => MoveRow.Visibility = !_demo && !InParty && _jellyfinAdmin ? Visibility.Visible : Visibility.Collapsed;

    private async void Move_Click(object sender, RoutedEventArgs e)
    {
        if (_moving || _client is not { } client) return;
        _moving = true;
        try { await MoveAsync(client); }
        finally { _moving = false; }
    }

    private async Task MoveAsync(JellyfinClient from)
    {
        var ct = _connectionLifetime.Token;
        string? ownId = null;
        try { ownId = await from.LearnServerIdAsync(ct); } catch (Exception ex) when (IsExpected(ex)) { }
        IReadOnlyList<ServerSearch.Found> found = [];
        try { found = (await ServerSearch.FindAsync([])).Where(x => x.Id != ownId).ToList(); }
        catch (Exception ex) when (IsExpected(ex) || ex is System.Net.Sockets.SocketException) { }

        // Step 1: where, and an administrator there.
        var body = new StackPanel();
        // Nothing found: no heading over « Another address » alone (Dell, 2026-12-09).
        if (found.Count > 0) body.Children.Add(new TextBlock { Text = L("TROUVÉS SUR TON RÉSEAU", "FOUND ON YOUR NETWORK"), Style = (Style)FindResource("ServerCaption"), Margin = new Thickness(0, 0, 0, 10) });
        var choices = new List<(RadioButton Choice, string? Address)>();
        foreach (var server in found.Take(4))
        {
            var choice = SecurityChoice(server.Name, ServerSearch.Choice(server), null); choice.GroupName = "move-server";
            choices.Add((choice, server.Address)); body.Children.Add(choice);
        }
        var other = SecurityChoice(L("Une autre adresse", "Another address"), L("Un serveur chez toi ou sur ton Tailscale.", "A server at home or on your Tailscale."), null); other.GroupName = "move-server";
        choices.Add((other, null)); body.Children.Add(other);
        var address = new TextBox { Width = 320, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(30, -4, 0, 12), Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed };
        AutomationProperties.SetName(address, L("Adresse du serveur", "Server address"));
        body.Children.Add(address);
        other.Checked += (_, _) => { address.Visibility = Visibility.Visible; address.Focus(); };
        foreach (var (choice, at) in choices.Where(x => x.Address is not null)) choice.Checked += (_, _) => address.Visibility = Visibility.Collapsed;
        choices[0].Choice.IsChecked = true;
        body.Children.Add(new TextBlock { Text = L("UN ADMINISTRATEUR DE CE SERVEUR", "AN ADMINISTRATOR OF THAT SERVER"), Style = (Style)FindResource("ServerCaption"), Margin = new Thickness(0, 6, 0, 8) });
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var user = new TextBox { Width = 180, Text = from.Connection.UserName }; AutomationProperties.SetName(user, L("Nom d’utilisateur", "Username"));
        var password = new PasswordBox { Width = 180, Margin = new Thickness(10, 0, 0, 0) }; AutomationProperties.SetName(password, L("Mot de passe", "Password"));
        row.Children.Add(user); row.Children.Add(password); body.Children.Add(row);
        body.Children.Add(FamilyNote(L("Utilisé pour ce déménagement seulement : Mira ne le garde pas.", "Used for this move only: Mira doesn’t keep it."), margin: new Thickness(0, 8, 0, 0)));
        var status = FamilyNote(""); body.Children.Add(status);
        JellyfinClient? to = null; MovePreview? preview = null; string toName = "";
        var first = await CardAsync(L("Vers où déménages-tu ?", "Where are you moving to?"), L("Les comptes, les titres vus, la progression, les favoris et tes collections partent. Rien ne change sur ce serveur.", "Accounts, watched titles, progress, favorites and your collections go. Nothing changes on this server."), body,
            [(L("Annuler", "Cancel"), "Quiet", 0), (L("Continuer", "Continue"), "Primary", 1)], async pressed =>
            {
                if (pressed != 1) return true;
                var target = choices.First(x => x.Choice.IsChecked == true).Address ?? address.Text.Trim();
                if (target.Length == 0) { FamilySay(status, L("Tape l’adresse du serveur.", "Type the server’s address."), true); address.Focus(); return false; }
                to?.Dispose();
                try
                {
                    to = new JellyfinClient(new(target, "", "", "", _profile.DeviceId));
                    FamilySay(status, L("Connexion…", "Signing in…"), false);
                    await to.LoginAsync(user.Text.Trim(), password.Password, ct);
                    if (await to.LearnServerIdAsync(ct) is { } id && id == ownId) { FamilySay(status, L("C’est ce serveur-ci : choisis-en un autre.", "That’s this server: choose another one."), true); return false; }
                    if (await to.IsAdministratorAsync(ct) != true) { FamilySay(status, L("Ce compte n’est pas administrateur de ce serveur.", "This account isn’t an administrator of that server."), true); return false; }
                    toName = await to.ServerNameAsync(ct) ?? target;
                    FamilySay(status, L("Mira lit les deux serveurs…", "Mira is reading both servers…"), false);
                    preview = await ServerMigration.PreviewAsync(from, to, ct);
                    return true;
                }
                catch (Exception ex) when (IsExpected(ex) || ex is UnauthorizedAccessException or UriFormatException or ArgumentException) { FamilySay(status, ex is UnauthorizedAccessException ? ex.Message : Friendly(ex), true); return false; }
            }, step: L("Étape 1 sur 4", "Step 1 of 4"), progress: 0.25, width: 560);
        if (first != 1 || to is null || preview is null) { to?.Dispose(); return; }

        // Step 2: what goes, then the carrying on the same card.
        var what = new StackPanel();
        var table = new Grid();
        foreach (var width in new[] { 1.6, 1.6, 1.0 }) table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width, GridUnitType.Star) });
        void Cell(string text, int column, int line, bool head = false)
        {
            var cell = new TextBlock { Text = text, Margin = new Thickness(0, 0, 10, 8), TextTrimming = TextTrimming.CharacterEllipsis, FontSize = head ? 11 : 13 };
            if (head) cell.Style = (Style)FindResource("ServerCaption");
            Grid.SetColumn(cell, column); Grid.SetRow(cell, line); table.Children.Add(cell);
        }
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Cell(L("COMPTE", "ACCOUNT"), 0, 0, true); Cell(L("LÀ-BAS", "THERE"), 1, 0, true); Cell(L("CE QUI PART", "WHAT GOES"), 2, 0, true);
        var line = 1;
        foreach (var account in preview.Accounts)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Cell(account.Name, 0, line);
            Cell(account.ToId is null ? L("Créé, verrouillé", "Made, locked") : L("Même compte là-bas", "Same account there"), 1, line);
            Cell(ServerMigration.Line(account), 2, line); line++;
        }
        what.Children.Add(table);
        if (preview.Collections.Count > 0)
            what.Children.Add(FamilyNote(L($"{Count(preview.Collections.Count, "collection faite par toi", "collections faites par toi", "collection you made", "collections you made")} : {string.Join(", ", preview.Collections.Select(x => x.Name).Take(4))}",
                $"{Count(preview.Collections.Count, "collection you made", "collections you made", "collection you made", "collections you made")}: {string.Join(", ", preview.Collections.Select(x => x.Name).Take(4))}"), margin: new Thickness(0, 6, 0, 0)));
        if (preview.Missing.Count > 0)
            what.Children.Add(FamilyNote(L($"Sans équivalent là-bas, rien n’est emporté pour {Count(preview.Missing.Count, "titre", "titres", "title", "titles")} : {MoveList(preview.Missing)}",
                $"Not on {toName}, nothing is carried for {Count(preview.Missing.Count, "title", "titles", "title", "titles")}: {MoveList(preview.Missing)}"), margin: new Thickness(0, 10, 0, 0)));
        if (preview.ByName.Count > 0)
            what.Children.Add(FamilyNote(L($"Retrouvés par leur nom et leur année seulement, à vérifier : {MoveList(preview.ByName)}", $"Found by name and year only, worth a look: {MoveList(preview.ByName)}"), margin: new Thickness(0, 10, 0, 0)));
        var carrying = FamilyNote(L($"Le déménagement ne fait qu’ajouter : rien de ce qui est déjà vu sur {toName} n’est retiré, rien ne change sur ce serveur.", $"The move only adds: nothing already watched on {toName} is taken away, and nothing changes on this server."), margin: new Thickness(0, 12, 0, 0));
        what.Children.Add(carrying);
        MoveResult? result = null;
        var second = await CardAsync(L($"Ce qui part sur {toName}", $"What goes to {toName}"), "", what,
            [(L("Annuler", "Cancel"), "Quiet", 0), (L("Emporter", "Carry over"), "Primary", 1)], async pressed =>
            {
                if (pressed != 1) return true;
                ConfirmStepText.Text = L("Étape 3 sur 4", "Step 3 of 4");
                try
                {
                    result = await ServerMigration.CarryAsync(to, preview, new Progress<(string Account, int Done, int Total)>(p =>
                        FamilySay(carrying, L($"{p.Account} · {p.Done} sur {p.Total}", $"{p.Account} · {p.Done} of {p.Total}"), false)), ct);
                    return true;
                }
                catch (Exception ex) when (IsExpected(ex)) { FamilySay(carrying, L($"{toName} ne répond plus : ce qui est fait reste fait, réessaie pour finir.", $"{toName} stopped answering: what’s done stays done, try again to finish.") + " " + Friendly(ex), true); return false; }
            }, step: L("Étape 2 sur 4", "Step 2 of 4"), progress: 0.5, width: 640);
        to.Dispose();
        if (second != 1 || result is null) return;

        // Step 4: the end.
        var end = new StackPanel();
        if (result.Created.Count > 0)
            end.Children.Add(FamilyNote(L($"Créés sans mot de passe connu : {string.Join(", ", result.Created)}. Donne-leur un mot de passe dans Sécurité, une fois connecté à {toName}.", $"Made with a password nobody knows: {string.Join(", ", result.Created)}. Give them one in Security, once signed in to {toName}.")));
        if (result.Failed.Count > 0)
            end.Children.Add(FamilyNote(L($"Pas emportés : {string.Join(", ", result.Failed)} ({toName} a refusé de créer ces comptes).", $"Not carried: {string.Join(", ", result.Failed)} ({toName} refused to make these accounts)."), problem: true, margin: new Thickness(0, 8, 0, 0)));
        if (ServerMigration.UnseenLine(result, toName) is { } unseen)
            end.Children.Add(FamilyNote(unseen, margin: new Thickness(0, 8, 0, 0)));
        await CardAsync(L($"Tout est sur {toName}", $"Everything is on {toName}"),
            L($"{Count(result.Accounts, "compte", "comptes", "account", "accounts")}, {Count(result.Titles, "titre mis à jour", "titres mis à jour", "title updated", "titles updated")}, {Count(result.Collections, "collection", "collections", "collection", "collections")}. Ce serveur n’a pas changé.",
              $"{Count(result.Accounts, "account", "accounts", "account", "accounts")}, {Count(result.Titles, "title updated", "titles updated", "title updated", "titles updated")}, {Count(result.Collections, "collection", "collections", "collection", "collections")}. This server is unchanged."),
            end.Children.Count > 0 ? end : null, [(L("Terminé", "Done"), "Primary", 0)], step: L("Étape 4 sur 4", "Step 4 of 4"), progress: 1, width: 560);
    }

    /// <summary>The first names of a list, « and 18 more ».</summary>
    private static string MoveList(IReadOnlyList<string> names) => string.Join(", ", names.Take(5)) + (names.Count > 5 ? L($" et {names.Count - 5} autres", $" and {names.Count - 5} more") : "");
}
