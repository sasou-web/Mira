using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// « Move to another server » (Réglages → Serveur Jellyfin), for an administrator, as Windows' MainWindow.Move.cs: a guide
/// in four steps on Mira's card (where, what, carrying, done) on top of <see cref="ServerMigration"/>. Nothing changes on
/// this server; the other one only gains.
/// </summary>
public sealed class MoveSection
{
    private readonly MainWindow _shell;
    private bool _busy;

    public Control Section { get; }

    public MoveSection(MainWindow shell, Func<string?, Control[], Control> section)
    {
        _shell = shell;
        var button = Ui.Action(L("Déménager…", "Move…"), null, "quiet", () => _ = MoveAsync());
        Avalonia.Automation.AutomationProperties.SetName(button, L("Déménager vers un autre serveur", "Move to another server"));
        var row = new DockPanel();
        DockPanel.SetDock(button, Dock.Right); button.VerticalAlignment = VerticalAlignment.Top; button.Margin = new Thickness(18, 0, 0, 0);
        row.Children.Add(button);
        row.Children.Add(Ui.Column(6,
            new TextBlock { Text = L("Déménager vers un autre serveur", "Move to another server"), FontSize = 14, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = L("Un nouveau PC, un NAS : Mira emporte les comptes, ce que chacun a vu, sa progression, ses favoris et tes collections vers l’autre Jellyfin. Rien ne change sur celui-ci.", "A new PC, a NAS: Mira carries the accounts, what each one watched, their progress, their favorites and your collections to the other Jellyfin. Nothing changes on this one."), FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap }));
        Section = section(null, [row]);
        Section.IsVisible = false;
        Page.WhileShown(Section, shown => { if (shown) _ = LoadAsync(); });
    }

    private async Task LoadAsync()
    {
        if (_shell.Session is not { } session || _shell.InParty) { Section.IsVisible = false; return; }
        try { Section.IsVisible = await session.Client.IsAdministratorAsync(session.Lifetime) == true; }
        catch (Exception ex) when (Errors.Expected(ex)) { }
    }

    private static TextBlock Note(string text, bool problem = false, double top = 10) => new() { Text = text, FontSize = 12, LineHeight = 18, Foreground = problem ? Ui.Danger : Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0), IsVisible = text.Length > 0 };
    private static TextBlock Caption(string text, double top = 0) => new() { Text = text, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextSecondary, Margin = new Thickness(0, top, 0, 8) };
    private static void Say(TextBlock note, string text, bool problem) { note.Text = text; note.Foreground = problem ? Ui.Danger : Ui.Muted; note.IsVisible = text.Length > 0; }
    private static string List(IReadOnlyList<string> names) => string.Join(", ", names.Take(5)) + (names.Count > 5 ? L($" et {names.Count - 5} autres", $" and {names.Count - 5} more") : "");

    private async Task MoveAsync()
    {
        if (_busy || _shell.Session is not { } session) return;
        _busy = true;
        try { await MoveAsync(session.Client, session.Lifetime); }
        finally { _busy = false; }
    }

    private async Task MoveAsync(JellyfinClient from, CancellationToken ct)
    {
        string? ownId = null;
        try { ownId = await from.LearnServerIdAsync(ct); } catch (Exception ex) when (Errors.Expected(ex)) { }
        IReadOnlyList<ServerSearch.Found> found = [];
        try { found = (await ServerSearch.FindAsync([])).Where(x => x.Id != ownId).ToList(); }
        catch (Exception ex) when (Errors.Expected(ex) || ex is System.Net.Sockets.SocketException) { }

        // Step 1: where, and an administrator there.
        var body = new StackPanel();
        body.Children.Add(Caption(L("TROUVÉS SUR TON RÉSEAU", "FOUND ON YOUR NETWORK")));
        var choices = new List<(RadioButton Choice, string? Address)>();
        foreach (var server in found.Take(4))
            choices.Add((new RadioButton { GroupName = "move-server", Content = ServerSearch.Choice(server), Margin = new Thickness(0, 0, 0, 6) }, server.Address));
        choices.Add((new RadioButton { GroupName = "move-server", Content = L("Une autre adresse", "Another address"), Margin = new Thickness(0, 0, 0, 6) }, null));
        foreach (var (choice, _) in choices) body.Children.Add(choice);
        var address = new TextBox { Width = 320, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(28, 0, 0, 12), Watermark = "http://192.168.1.42:8096", IsVisible = found.Count == 0 };
        Avalonia.Automation.AutomationProperties.SetName(address, L("Adresse du serveur", "Server address"));
        body.Children.Add(address);
        foreach (var (choice, at) in choices) choice.IsCheckedChanged += (_, _) => { if (choice.IsChecked == true) address.IsVisible = at is null; };
        choices[0].Choice.IsChecked = true;
        body.Children.Add(Caption(L("UN ADMINISTRATEUR DE CE SERVEUR", "AN ADMINISTRATOR OF THAT SERVER"), 6));
        var user = new TextBox { Width = 180, FontSize = 14, Text = from.Connection.UserName };
        Avalonia.Automation.AutomationProperties.SetName(user, L("Nom d’utilisateur", "Username"));
        var password = new TextBox { Width = 180, FontSize = 14, PasswordChar = '•', Margin = new Thickness(10, 0, 0, 0) };
        Avalonia.Automation.AutomationProperties.SetName(password, L("Mot de passe", "Password"));
        body.Children.Add(Ui.Stack(Orientation.Horizontal, 0, user, password));
        body.Children.Add(Note(L("Utilisé pour ce déménagement seulement : Mira ne le garde pas.", "Used for this move only: Mira doesn’t keep it."), top: 8));
        var status = Note(""); body.Children.Add(status);
        JellyfinClient? to = null; MovePreview? preview = null; var toName = "";
        var first = await _shell.CardAsync(L("Vers où déménages-tu ?", "Where are you moving to?"), "", body,
            [(L("Annuler", "Cancel"), null, "quiet", 0), (L("Continuer", "Continue"), null, "primary", 1)], async pressed =>
            {
                if (pressed != 1) return true;
                var target = choices.First(x => x.Choice.IsChecked == true).Address ?? (address.Text ?? "").Trim();
                if (target.Length == 0) { Say(status, L("Tape l’adresse du serveur.", "Type the server’s address."), true); address.Focus(); return false; }
                to?.Dispose();
                try
                {
                    to = new JellyfinClient(new(target, "", "", "", _shell.Profile.DeviceId));
                    Say(status, L("Connexion…", "Signing in…"), false);
                    await to.LoginAsync((user.Text ?? "").Trim(), password.Text ?? "", ct);
                    if (await to.LearnServerIdAsync(ct) is { } id && id == ownId) { Say(status, L("C’est ce serveur-ci : choisis-en un autre.", "That’s this server: choose another one."), true); return false; }
                    if (await to.IsAdministratorAsync(ct) != true) { Say(status, L("Ce compte n’est pas administrateur de ce serveur.", "This account isn’t an administrator of that server."), true); return false; }
                    toName = await to.ServerNameAsync(ct) ?? target;
                    Say(status, L("Mira lit les deux serveurs…", "Mira is reading both servers…"), false);
                    preview = await ServerMigration.PreviewAsync(from, to, ct);
                    return true;
                }
                catch (Exception ex) when (Errors.Expected(ex) || ex is UnauthorizedAccessException or UriFormatException or ArgumentException)
                { Say(status, ex is UnauthorizedAccessException ? ex.Message : Errors.Friendly(ex), true); return false; }
            }, L("Étape 1 sur 4", "Step 1 of 4"), 0.25, width: 560);
        if (first != 1 || to is null || preview is null) { to?.Dispose(); return; }

        // Step 2: what goes, then the carrying on the same card.
        var what = new StackPanel();
        var table = new Grid { ColumnDefinitions = new ColumnDefinitions("1.6*,1.6*,*") };
        void Cell(string text, int column, int line, bool head = false)
        {
            var cell = head ? Caption(text) : new TextBlock { Text = text, FontSize = 13, Margin = new Thickness(0, 0, 10, 8), TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(cell, column); Grid.SetRow(cell, line); table.Children.Add(cell);
        }
        table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Cell(L("COMPTE", "ACCOUNT"), 0, 0, true); Cell(L("LÀ-BAS", "THERE"), 1, 0, true); Cell(L("CE QUI PART", "WHAT GOES"), 2, 0, true);
        var line = 1;
        foreach (var account in preview.Accounts)
        {
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Cell(account.Name, 0, line);
            Cell(account.ToId is null ? L("Créé, verrouillé", "Made, locked") : L("Même compte là-bas", "Same account there"), 1, line);
            Cell(ServerMigration.Line(account), 2, line); line++;
        }
        what.Children.Add(table);
        if (preview.Collections.Count > 0)
            what.Children.Add(Note($"{Count(preview.Collections.Count, "collection faite par toi", "collections faites par toi", "collection you made", "collections you made")}{L(" : ", ": ")}{string.Join(", ", preview.Collections.Select(x => x.Name).Take(4))}", top: 6));
        if (preview.Missing.Count > 0)
            what.Children.Add(Note(L($"Sans équivalent là-bas, rien n’est emporté pour {Count(preview.Missing.Count, "titre", "titres", "title", "titles")} : {List(preview.Missing)}",
                $"Not on {toName}, nothing is carried for {Count(preview.Missing.Count, "title", "titles", "title", "titles")}: {List(preview.Missing)}")));
        if (preview.ByName.Count > 0)
            what.Children.Add(Note(L($"Retrouvés par leur nom et leur année seulement, à vérifier : {List(preview.ByName)}", $"Found by name and year only, worth a look: {List(preview.ByName)}")));
        var carrying = Note(L($"Le déménagement ne fait qu’ajouter : rien de ce qui est déjà vu sur {toName} n’est retiré, rien ne change sur ce serveur.", $"The move only adds: nothing already watched on {toName} is taken away, and nothing changes on this server."), top: 12);
        what.Children.Add(carrying);
        MoveResult? result = null;
        var second = await _shell.CardAsync(L($"Ce qui part sur {toName}", $"What goes to {toName}"), "", what,
            [(L("Annuler", "Cancel"), null, "quiet", 0), (L("Emporter", "Carry over"), null, "primary", 1)], async pressed =>
            {
                if (pressed != 1) return true;
                try
                {
                    result = await ServerMigration.CarryAsync(to, preview, new Progress<(string Account, int Done, int Total)>(p =>
                        Say(carrying, L($"{p.Account} · {p.Done} sur {p.Total}", $"{p.Account} · {p.Done} of {p.Total}"), false)), ct);
                    return true;
                }
                catch (Exception ex) when (Errors.Expected(ex))
                { Say(carrying, L($"{toName} ne répond plus : ce qui est fait reste fait, réessaie pour finir.", $"{toName} stopped answering: what’s done stays done, try again to finish.") + " " + Errors.Friendly(ex), true); return false; }
            }, L("Étape 2 sur 4", "Step 2 of 4"), 0.5, width: 640);
        to.Dispose();
        if (second != 1 || result is null) return;

        // Step 4: the end.
        var end = new StackPanel();
        if (result.Created.Count > 0)
            end.Children.Add(Note(L($"Créés sans mot de passe connu : {string.Join(", ", result.Created)}. Donne-leur un mot de passe dans Sécurité, une fois connecté à {toName}.", $"Made with a password nobody knows: {string.Join(", ", result.Created)}. Give them one in Security, once signed in to {toName}."), top: 0));
        if (result.Failed.Count > 0)
            end.Children.Add(Note(L($"Pas emportés : {string.Join(", ", result.Failed)} ({toName} a refusé de créer ces comptes).", $"Not carried: {string.Join(", ", result.Failed)} ({toName} refused to make these accounts)."), problem: true, top: 8));
        await _shell.CardAsync(L($"Tout est sur {toName}", $"Everything is on {toName}"),
            L($"{Count(result.Accounts, "compte", "comptes", "account", "accounts")}, {Count(result.Titles, "titre mis à jour", "titres mis à jour", "title updated", "titles updated")}, {Count(result.Collections, "collection", "collections", "collection", "collections")}. Ce serveur n’a pas changé.",
              $"{Count(result.Accounts, "compte", "comptes", "account", "accounts")}, {Count(result.Titles, "titre mis à jour", "titres mis à jour", "title updated", "titles updated")}, {Count(result.Collections, "collection", "collections", "collection", "collections")}. This server is unchanged."),
            end.Children.Count > 0 ? end : null, [(L("Terminé", "Done"), null, "primary", 0)], null, L("Étape 4 sur 4", "Step 4 of 4"), 1, width: 560);
    }
}
