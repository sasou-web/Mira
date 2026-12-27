using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// « Sous-titres automatiques » (Réglages → Jellyfin, for an administrator): the extension searches OpenSubtitles, and
// SubDL when set, for each title that arrives, keeps only what fits the file, aligns it on the video, and keeps a
// journal (Mira.Jellyfin Subtitles/, JellyfinClient.AutoSubtitlesAsync). Here as in Mira web (views/auto-subtitles.js):
// turned on or off, the languages, what is kept, the sources and their accounts (never shown back), a try of the
// sources, the titles already there, the journal. Secrets typed here go to the extension only.
public partial class MainWindow
{
    private bool _autoSubtitlesBusy;
    private AutoSubtitleState? _autoSubtitles;
    private string? _autoSubtitlesTried;
    private const int AutoSubtitleJournalShown = 8;

    /// <summary>The row, for an administrator of a Jellyfin whose extension has « Sous-titres automatiques ».</summary>
    private async Task ShowAutoSubtitlesAsync()
    {
        if (_demo || _client is not { } client) { AutoSubtitlesRow.Visibility = Visibility.Collapsed; return; }
        if (_autoSubtitlesBusy) return;
        _autoSubtitlesBusy = true;
        var ct = _connectionLifetime.Token;
        try
        {
            if (!await IsAdministratorAsync(client)) { AutoSubtitlesRow.Visibility = Visibility.Collapsed; return; }
            var state = await client.AutoSubtitlesAsync(ct);
            if (!ReferenceEquals(client, _client)) return;
            _autoSubtitles = state;
            RenderAutoSubtitles();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (RelayRefusedException) { AutoSubtitlesRow.Visibility = Visibility.Collapsed; }
        // Jellyfin out of reach: the rest of the tab says so already; this comes back with it.
        catch (Exception ex) when (IsExpected(ex)) { }
        finally { _autoSubtitlesBusy = false; }
    }

    /// <summary>Sends what changed; the row shows what the extension kept.</summary>
    private async Task ChangeAutoSubtitlesAsync(JsonObject changes, string? said = null)
    {
        if (_client is not { } client || _autoSubtitles is not { } state) return;
        try
        {
            var settings = await client.SetAutoSubtitlesAsync(changes, _connectionLifetime.Token);
            if (!ReferenceEquals(client, _client)) return;
            _autoSubtitles = state with { Settings = settings };
            RenderAutoSubtitles();
            if (said is not null) SayAutoSubtitles(said);
        }
        // Not kept by Jellyfin: the switch goes back to what it still does, with the reason.
        catch (Exception ex) when (IsExpected(ex)) { if (ReferenceEquals(client, _client)) RenderAutoSubtitles(); SayAutoSubtitles(ServerError(ex)); }
    }

    /// <summary>What came of a change, under the rows, brought into view: in a small window the switch went back with its reason below the window's bottom (Dell, 2026-12-27).</summary>
    private void SayAutoSubtitles(string said)
    {
        AutoSubtitlesStatus.Text = said;
        Dispatcher.BeginInvoke(() => { if (AutoSubtitlesStatus.IsVisible) AutoSubtitlesStatus.BringIntoView(); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>A switch of the page: sent as it changes.</summary>
    private CheckBox AutoSwitch(bool on, Func<bool, JsonObject> change)
    {
        var box = new Switch { IsChecked = on };
        box.Click += async (_, _) => await ChangeAutoSubtitlesAsync(change(box.IsChecked == true));
        return box;
    }

    private void RenderAutoSubtitles()
    {
        if (_autoSubtitles is not { Settings: { } s } state) { AutoSubtitlesRow.Visibility = Visibility.Collapsed; return; }
        AutoSubtitlesRow.Visibility = Visibility.Visible;
        AutoSubtitlesRow.State = !s.Enabled ? SettingOff : s.Languages is { Count: > 0 } && state.PausedUntil is null && state.Waiting <= 0 ? SettingOn : AutoSubtitles.Waiting(state).TrimEnd('.');
        AutoSubtitlesRow.Dot = s.Enabled && s.Languages is not { Count: > 0 } ? Palette.Get("Warning") : null;
        Redraw(AutoSubtitlesPanel, () =>
        {
            AutoSubtitlesPanel.Children.Clear();
            foreach (var row in AutoSubtitleRows(s, state)) AutoSubtitlesPanel.Children.Add(row);
        });
    }

    private IEnumerable<UIElement> AutoSubtitleRows(AutoSubtitleSettings s, AutoSubtitleState state)
    {
        const string words = "subtitles sous-titres captions";
        var languages = s.Languages ?? [];
        yield return SettingOf(L("Chercher tout seul", "Search automatically"), "", AutoSwitch(s.Enabled, on =>
        {
            var change = new JsonObject { ["enabled"] = on };
            if (on && languages.Count == 0) change["languages"] = new JsonArray(Lang.IsFrench ? "fre" : "eng");
            return change;
        }), words: words);
        var privacy = SettingBody(SettingNote(AutoSubtitles.Privacy)); privacy.Padding = new Thickness(SettingGroup.Edge, 0, SettingGroup.Edge, 14);
        SettingGroup.SetJoined(privacy, true);
        yield return privacy;

        var chips = new WrapPanel();
        foreach (var code in languages)
        {
            var name = AutoSubtitles.LanguageName(code);
            var chip = new Button { Content = name + "  ×", Style = (Style)FindResource("Quiet"), Margin = new Thickness(0, 4, 8, 4) };
            AutomationProperties.SetName(chip, L($"Retirer {name}", $"Remove {name}"));
            chip.Click += async (_, _) => await ChangeAutoSubtitlesAsync(new JsonObject { ["languages"] = new JsonArray([.. languages.Where(x => x != code).Select(x => (JsonNode)x)]) });
            chips.Children.Add(chip);
        }
        if (languages.Count < AutoSubtitles.MaxLanguages)
        {
            var add = new ComboBox { Width = 200, Margin = new Thickness(0, 4, 0, 4) };
            AutomationProperties.SetName(add, L("Ajouter une langue", "Add a language"));
            add.Items.Add(new ComboBoxItem { Content = L("Ajouter une langue…", "Add a language…"), Tag = "", IsSelected = true });
            foreach (var code in AutoSubtitles.Languages.Where(x => !languages.Contains(x))) add.Items.Add(new ComboBoxItem { Content = AutoSubtitles.LanguageName(code), Tag = code });
            add.PreviewMouseLeftButtonDown += Combo_PreviewClick;
            add.SelectionChanged += async (_, _) =>
            {
                if (Choice(add) is { Length: > 0 } code) await ChangeAutoSubtitlesAsync(new JsonObject { ["languages"] = new JsonArray([.. languages.Append(code).Select(x => (JsonNode)x)]) });
            };
            chips.Children.Add(add);
        }
        yield return new SettingFold { Title = L("Langues des sous-titres", "Subtitle languages"), SearchWords = words, State = languages.Count == 0 ? L("Aucune", "None") : string.Join(", ", languages.Select(AutoSubtitles.LanguageName)), Content = SettingInside(SettingBody(chips)) };

        var hearing = new ComboBox();
        foreach (var (choice, label) in new[] { ("any", L("Indifférent", "Either")), ("prefer", L("De préférence", "Preferred")), ("avoid", L("Les éviter", "Avoid them")) })
            hearing.Items.Add(new ComboBoxItem { Content = label, Tag = choice, IsSelected = choice == (s.Hearing ?? "any") });
        hearing.PreviewMouseLeftButtonDown += Combo_PreviewClick;
        hearing.SelectionChanged += async (_, _) => { if (Choice(hearing) is { Length: > 0 } picked && picked != s.Hearing) await ChangeAutoSubtitlesAsync(new JsonObject { ["hearing"] = picked }); };
        yield return SettingOf(L("Pour sourds et malentendants", "SDH"), L("Avec les bruits et qui parle", "With sounds and who speaks"), hearing, words: words + " deaf hard of hearing");
        yield return SettingOf(L("Accepter les traductions automatiques", "Accept machine translations"), L("Seulement s’il n’y a rien d’autre", "Only when there is nothing else"),
            AutoSwitch(s.MachineTranslated, on => new JsonObject { ["machineTranslated"] = on }), words: words);
        yield return SettingOf(L("Recaler sur la vidéo", "Sync to the video"), "", AutoSwitch(s.Sync, on => new JsonObject { ["sync"] = on }), words: words + " synchro delay décalage");

        var os = s.OpenSubtitles; var sd = s.SubDl;
        var used = new[] { os?.Enabled == true ? "OpenSubtitles" : null, sd is { Ready: true, Enabled: true } ? "SubDL" : null }.Where(x => x is not null).ToList();
        Button test = null!;
        test = SettingAction(L("Essayer", "Test"), () => _ = TryAutoSubtitleSourcesAsync(test));
        var tested = SettingOf(L("Essayer les sources", "Test the sources"), "", test, words: words);
        if (_autoSubtitlesTried is { } tried) tested.More = SettingNote(tried);
        var account = SettingAction(L("Compte…", "Account…"), () => _ = AskSubtitleAccountAsync(os?.Account));
        AutomationProperties.SetName(account, L("Compte OpenSubtitles", "OpenSubtitles account"));
        var key = SettingAction(L("Clé…", "Key…"), () => _ = AskSubDlKeyAsync(sd?.Ready == true));
        AutomationProperties.SetName(key, L("Clé d’API SubDL", "SubDL API key"));
        var openSwitch = AutoSwitch(os?.Enabled == true, on => new JsonObject { ["openSubtitles"] = new JsonObject { ["enabled"] = on } }); AutomationProperties.SetName(openSwitch, "OpenSubtitles");
        CheckBox? subSwitch = sd?.Ready == true ? AutoSwitch(sd.Enabled, on => new JsonObject { ["subDl"] = new JsonObject { ["enabled"] = on } }) : null; if (subSwitch is not null) AutomationProperties.SetName(subSwitch, "SubDL");
        yield return new SettingFold
        {
            Title = L("Sources", "Sources"), SearchWords = words + " opensubtitles subdl", State = used.Count == 0 ? L("Aucune", "None") : string.Join(", ", used),
            Content = SettingInside(
                SettingOf("OpenSubtitles", os?.Account is { } known ? L($"Compte {known}", $"Account {known}") : L("Un compte gratuit donne plus de téléchargements", "A free account gives more downloads"), SettingActions(account, openSwitch), words: words),
                SettingOf("SubDL", sd?.Ready == true ? L("Clé d’API enregistrée", "API key saved") : L("Avec une clé gratuite", "With a free key"), SettingActions(key, subSwitch), words: words),
                tested),
        };

        Button library = null!;
        library = SettingAction(L("Chercher aussi", "Search them too"), () => _ = QueueAutoSubtitleLibraryAsync(library)); library.IsEnabled = s.Enabled && languages.Count > 0;
        yield return SettingOf(L("Titres déjà là", "Titles already there"), L("Quelques-uns par minute, une seule fois", "A few a minute, once"), library, words: words + " library bibliothèque");

        var journal = state.Journal ?? [];
        var log = new StackPanel();
        if (journal.Count == 0) log.Children.Add(SettingNote(L("Rien encore : ce que Mira trouve, recale ou écarte s’inscrit ici.", "Nothing yet: what Mira finds, syncs or sets aside shows here.")));
        foreach (var entry in journal.Take(AutoSubtitleJournalShown))
        {
            var when = entry.When.ToLocalTime();
            var at = when.Date == DateTime.Today ? Lang.Time(when) : Lang.Day(when);
            log.Children.Add(new StackPanel
            {
                Margin = new Thickness(0, log.Children.Count == 0 ? 0 : 10, 0, 0),
                Children =
                {
                    new TextBlock { Text = entry.Name is { Length: > 0 } name ? name : L("Titre", "Title"), Foreground = Palette.Get("TextBody"), TextWrapping = TextWrapping.Wrap },
                    SettingNote(string.Join(" · ", new[] { entry.Language is { } language ? AutoSubtitles.LanguageName(language) : null, AutoSubtitles.Line(entry), at }.Where(x => !string.IsNullOrEmpty(x))), top: 3),
                },
            });
        }
        yield return new SettingFold { Title = L("Journal", "Log"), SearchWords = words, Content = SettingInside(SettingBody(log)) };
    }

    /// <summary>« Account… »: the OpenSubtitles account, and where its password stays, said whole where it is typed.</summary>
    private async Task AskSubtitleAccountAsync(string? known)
    {
        var user = new TextBox { Text = known ?? "" };
        AutomationProperties.SetName(user, L("Nom d’utilisateur OpenSubtitles", "OpenSubtitles username"));
        var password = new PasswordBox { Margin = new Thickness(0, 4, 0, 0) };
        AutomationProperties.SetName(password, L("Mot de passe OpenSubtitles", "OpenSubtitles password"));
        var body = new StackPanel { Children = { FieldLabel(L("Nom d’utilisateur", "Username")), user, FieldLabel(L("Mot de passe", "Password")), password } };
        await CardAsync(L("Compte OpenSubtitles", "OpenSubtitles account"),
            L("Sans compte : quelques téléchargements par jour. Un compte gratuit en donne plus.", "Without an account: a few downloads a day. A free account gives more.") + " "
            + (JellyfinHere ? L("Le mot de passe reste sur ce PC, jamais renvoyé à un appareil. Laisse le nom vide pour effacer le compte.", "The password stays on this PC and is never sent back to a device. Leave the name empty to clear the account.")
                : L("Le mot de passe reste sur le PC serveur, jamais renvoyé à un appareil. Laisse le nom vide pour effacer le compte.", "The password stays on the server PC and is never sent back to a device. Leave the name empty to clear the account.")),
            body, [(L("Annuler", "Cancel"), "Quiet", 0), (L("Enregistrer le compte", "Save the account"), "Primary", 1)], async pressed =>
            {
                if (pressed != 1) return true;
                var change = new JsonObject { ["username"] = user.Text.Trim() };
                if (password.Password.Length > 0 || user.Text.Trim().Length == 0) change["password"] = password.Password;
                await ChangeAutoSubtitlesAsync(new JsonObject { ["openSubtitles"] = change }, L("Compte enregistré.", "Account saved."));
                return true;
            });
    }

    /// <summary>« Key… »: SubDL's free key, where to get it and where it stays.</summary>
    private async Task AskSubDlKeyAsync(bool ready)
    {
        var key = new PasswordBox();
        AutomationProperties.SetName(key, L("Clé d’API SubDL", "SubDL API key"));
        var save = ready ? L("Changer la clé", "Change the key") : L("Enregistrer la clé", "Save the key");
        (object, string, int)[] buttons = ready
            ? [(L("Effacer la clé", "Clear the key"), "Quiet", 2), (L("Annuler", "Cancel"), "Quiet", 0), (save, "Primary", 1)]
            : [(L("Annuler", "Cancel"), "Quiet", 0), (save, "Primary", 1)];
        await CardAsync(L("Clé d’API SubDL", "SubDL API key"),
            L($"Une clé gratuite : crée un compte sur subdl.com, puis copie celle de ton profil. Elle reste sur {(JellyfinHere ? "ce PC" : "le PC serveur")}.", $"A free key: create an account on subdl.com, then copy the one from your profile. It stays on {(JellyfinHere ? "this PC" : "the server PC")}."),
            new StackPanel { Children = { FieldLabel(L("Clé d’API SubDL", "SubDL API key")), key } }, buttons, async pressed =>
            {
                if (pressed == 2) await ChangeAutoSubtitlesAsync(new JsonObject { ["subDl"] = new JsonObject { ["apiKey"] = "", ["enabled"] = false } });
                if (pressed != 1) return true;
                if (key.Password.Trim().Length == 0) { key.Focus(); return false; }
                await ChangeAutoSubtitlesAsync(new JsonObject { ["subDl"] = new JsonObject { ["apiKey"] = key.Password, ["enabled"] = true } }, L("Clé enregistrée.", "Key saved."));
                return true;
            });
    }

    private async Task TryAutoSubtitleSourcesAsync(Button button)
    {
        if (_client is not { } client) return;
        button.IsEnabled = false;
        AutoSubtitlesStatus.Text = L("Essai en cours…", "Testing…");
        try { _autoSubtitlesTried = AutoSubtitles.Tried(await client.TestAutoSubtitlesAsync(_connectionLifetime.Token)); }
        catch (Exception ex) when (IsExpected(ex)) { _autoSubtitlesTried = ServerError(ex); }
        AutoSubtitlesStatus.Text = "";
        if (ReferenceEquals(client, _client)) RenderAutoSubtitles();
    }

    private async Task QueueAutoSubtitleLibraryAsync(Button button)
    {
        if (_client is not { } client || _autoSubtitles is not { } state) return;
        button.IsEnabled = false;
        try
        {
            var (added, waiting) = await client.QueueAutoSubtitlesAsync(_connectionLifetime.Token);
            if (!ReferenceEquals(client, _client)) return;
            _autoSubtitles = state with { Waiting = waiting };
            RenderAutoSubtitles();
            SayAutoSubtitles(added > 0
                ? Lang.Count(added, "recherche ajoutée.", "recherches ajoutées.", "search added.", "searches added.")
                : L("Rien à ajouter : tout est déjà en attente ou fait.", "Nothing to add: everything is already waiting or done."));
        }
        catch (Exception ex) when (IsExpected(ex)) { SayAutoSubtitles(ServerError(ex)); button.IsEnabled = true; }
    }
}
