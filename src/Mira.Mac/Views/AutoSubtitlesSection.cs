using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;
using static Mira.Mac.Views.SettingUi;

namespace Mira.Mac.Views;

/// <summary>
/// « Sous-titres automatiques » of the settings, for an administrator of a Jellyfin whose extension has them: the
/// extension searches OpenSubtitles, and SubDL when set, for each title that arrives, keeps only what fits the file,
/// aligns it on the video and keeps a journal. The same words as Windows and Mira web (<see cref="AutoSubtitles"/>).
/// Secrets typed here go to the extension only, never shown back.
/// </summary>
public sealed class AutoSubtitlesSection
{
    private const int JournalShown = 8;
    private readonly MainWindow _shell;
    private readonly Border _body = new();
    private readonly TextBlock _status = SettingSaid();
    private AutoSubtitleState? _state;
    private string? _tried;
    private bool _busy;

    public SettingFold Section { get; }
    /// <summary>For the self-check: what came of the last change.</summary>
    internal TextBlock Said => _status;

    public AutoSubtitlesSection(MainWindow shell)
    {
        _shell = shell;
        Section = new() { Key = "auto-subtitles", Content = new StackPanel { Children = { _body, SettingInside(SettingJoined(_status)) } }, IsVisible = false };
        _ = LoadAsync();
    }

    internal async Task LoadAsync()
    {
        if (_shell.Session?.Client is not { } client) return;
        try
        {
            if (await client.IsAdministratorAsync() != true) return;
            _state = await client.AutoSubtitlesAsync();
            if (_state is null) return;
            Render();
            Section.IsVisible = true;
        }
        catch (Exception ex) when (Errors.Expected(ex)) { if (Section.IsVisible) _status.Text = Errors.Friendly(ex); }
    }

    /// <summary>Sends what changed; the section shows what the extension kept.</summary>
    private async Task ChangeAsync(JsonObject changes, string? said = null)
    {
        if (_shell.Session?.Client is not { } client || _state is not { } state) return;
        // The one before still on its way: left out, and its switch goes back to what holds.
        if (_busy) { Avalonia.Threading.Dispatcher.UIThread.Post(Render); return; }
        _busy = true;
        try
        {
            _state = state with { Settings = await client.SetAutoSubtitlesAsync(changes) };
            Render();
            Say(said ?? "");
        }
        // Refused: the switch goes back to what Jellyfin keeps, with why.
        catch (Exception ex) when (Errors.Expected(ex)) { Render(); Say(Errors.Friendly(ex)); }
        finally { _busy = false; }
    }

    /// <summary>
    /// What came of a change, under the rows, brought into view, as on Windows: in a small window the switch went back with
    /// its reason below the window's edge. Once laid out: the text just written has no place yet.
    /// </summary>
    private void Say(string said)
    {
        _status.Text = said;
        if (said.Length > 0) Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (_status.IsEffectivelyVisible) _status.BringIntoView(); }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private ToggleSwitch Switch(bool on, Func<bool, JsonObject> change) => SettingSwitch(on, now => _ = ChangeAsync(change(now)));

    private void Render()
    {
        if (_state is not { Settings: { } s } state) return;
        Section.State = !s.Enabled ? SettingOff : s.Languages is { Count: > 0 } && state.PausedUntil is null && state.Waiting <= 0 ? SettingOn : AutoSubtitles.Waiting(state).TrimEnd('.');
        Redraw(_body, () => _body.Child = SettingInside(Rows(s, state)));
    }

    private IEnumerable<Control> Rows(AutoSubtitleSettings s, AutoSubtitleState state)
    {
        const string words = "subtitles sous-titres captions";
        var languages = s.Languages ?? [];
        yield return SettingOf(L("Chercher tout seul", "Search automatically"), "", Switch(s.Enabled, on =>
        {
            var change = new JsonObject { ["enabled"] = on };
            if (on && languages.Count == 0) change["languages"] = new JsonArray(IsFrench ? "fre" : "eng");
            return change;
        }), words: words);
        var privacy = SettingBody(SettingNote(AutoSubtitles.Privacy)); privacy.Padding = new Thickness(SettingGroup.Edge, 0, SettingGroup.Edge, 14);
        SettingGroup.SetJoined(privacy, true);
        yield return privacy;

        var chips = new WrapPanel();
        foreach (var code in languages)
        {
            var name = AutoSubtitles.LanguageName(code);
            var chip = new Button { Content = name + "  ×", Classes = { "quiet" }, Margin = new Thickness(0, 4, 8, 4) };
            AutomationProperties.SetName(chip, L($"Retirer {name}", $"Remove {name}"));
            chip.Click += async (_, _) => await ChangeAsync(new JsonObject { ["languages"] = new JsonArray([.. languages.Where(x => x != code).Select(x => (JsonNode)x)]) });
            chips.Children.Add(chip);
        }
        if (languages.Count < AutoSubtitles.MaxLanguages)
        {
            var add = new ComboBox { Width = 210, MinHeight = 38, Margin = new Thickness(0, 4), PlaceholderText = L("Ajouter une langue…", "Add a language…") };
            AutomationProperties.SetName(add, L("Ajouter une langue", "Add a language"));
            foreach (var code in AutoSubtitles.Languages.Where(x => !languages.Contains(x))) add.Items.Add(new ComboBoxItem { Content = AutoSubtitles.LanguageName(code), Tag = code });
            add.SelectionChanged += async (_, _) =>
            {
                if (add.SelectedItem is ComboBoxItem { Tag: string code }) await ChangeAsync(new JsonObject { ["languages"] = new JsonArray([.. languages.Append(code).Select(x => (JsonNode)x)]) });
            };
            chips.Children.Add(add);
        }
        yield return new SettingFold { Title = L("Langues des sous-titres", "Subtitle languages"), SearchWords = words, State = languages.Count == 0 ? L("Aucune", "None") : string.Join(", ", languages.Select(AutoSubtitles.LanguageName)), Content = SettingInside(SettingBody(chips)) };

        var hearing = new ComboBox { MinWidth = 184, MinHeight = 38 };
        foreach (var (choice, label) in new[] { ("any", L("Indifférent", "Either")), ("prefer", L("De préférence", "Preferred")), ("avoid", L("Les éviter", "Avoid them")) })
            hearing.Items.Add(new ComboBoxItem { Content = label, Tag = choice });
        hearing.SelectedItem = hearing.Items.OfType<ComboBoxItem>().FirstOrDefault(x => (string)x.Tag! == (s.Hearing ?? "any"));
        hearing.SelectionChanged += async (_, _) => { if (hearing.SelectedItem is ComboBoxItem { Tag: string picked } && picked != s.Hearing) await ChangeAsync(new JsonObject { ["hearing"] = picked }); };
        yield return SettingOf(L("Pour sourds et malentendants", "SDH"), L("Avec les bruits et qui parle", "With sounds and who speaks"), hearing, words: words + " deaf hard of hearing");
        yield return SettingOf(L("Accepter les traductions automatiques", "Accept machine translations"), L("Seulement s’il n’y a rien d’autre", "Only when there is nothing else"),
            Switch(s.MachineTranslated, on => new JsonObject { ["machineTranslated"] = on }), words: words);
        yield return SettingOf(L("Recaler sur la vidéo", "Sync to the video"), "", Switch(s.Sync, on => new JsonObject { ["sync"] = on }), words: words + " synchro delay décalage");

        var os = s.OpenSubtitles; var sd = s.SubDl;
        var used = new[] { os?.Enabled == true ? "OpenSubtitles" : null, sd is { Ready: true, Enabled: true } ? "SubDL" : null }.Where(x => x is not null).ToList();
        Button test = null!;
        test = SettingAction(L("Essayer", "Test"), () => _ = TryAsync(test));
        var tested = SettingOf(L("Essayer les sources", "Test the sources"), "", test, words: words);
        if (_tried is { } tried) tested.More = SettingNote(tried);
        var account = SettingAction(L("Compte…", "Account…"), () => _ = AskSubtitleAccountAsync(os?.Account));
        AutomationProperties.SetName(account, L("Compte OpenSubtitles", "OpenSubtitles account"));
        var key = SettingAction(L("Clé…", "Key…"), () => _ = AskSubDlKeyAsync(sd?.Ready == true));
        AutomationProperties.SetName(key, L("Clé d’API SubDL", "SubDL API key"));
        var openSwitch = Switch(os?.Enabled == true, on => new JsonObject { ["openSubtitles"] = new JsonObject { ["enabled"] = on } }); AutomationProperties.SetName(openSwitch, "OpenSubtitles");
        ToggleSwitch? subSwitch = sd?.Ready == true ? Switch(sd.Enabled, on => new JsonObject { ["subDl"] = new JsonObject { ["enabled"] = on } }) : null; if (subSwitch is not null) AutomationProperties.SetName(subSwitch, "SubDL");
        yield return new SettingFold
        {
            Title = L("Sources", "Sources"), SearchWords = words + " opensubtitles subdl", State = used.Count == 0 ? L("Aucune", "None") : string.Join(", ", used),
            Content = SettingInside(
                SettingOf("OpenSubtitles", os?.Account is { } known ? L($"Compte {known}", $"Account {known}") : L("Un compte gratuit donne plus de téléchargements", "A free account gives more downloads"), SettingActions(account, openSwitch), words: words),
                SettingOf("SubDL", sd?.Ready == true ? L("Clé d’API enregistrée", "API key saved") : L("Avec une clé gratuite", "With a free key"), SettingActions(key, subSwitch), words: words),
                tested),
        };

        Button library = null!;
        library = SettingAction(L("Chercher aussi", "Search them too"), () => _ = QueueAsync(library)); library.IsEnabled = s.Enabled && languages.Count > 0;
        yield return SettingOf(L("Titres déjà là", "Titles already there"), L("Quelques-uns par minute, une seule fois", "A few a minute, once"), library, words: words + " library bibliothèque");

        var journal = state.Journal ?? [];
        var log = new StackPanel();
        if (journal.Count == 0) log.Children.Add(SettingNote(L("Rien encore : ce que Mira trouve, recale ou écarte s’inscrit ici.", "Nothing yet: what Mira finds, syncs or sets aside shows here.")));
        foreach (var entry in journal.Take(JournalShown))
        {
            var when = entry.When.ToLocalTime();
            var at = when.Date == DateTime.Today ? Time(when) : Day(when);
            log.Children.Add(new StackPanel
            {
                Margin = new Thickness(0, log.Children.Count == 0 ? 0 : 10, 0, 0),
                Children =
                {
                    new TextBlock { Text = entry.Name is { Length: > 0 } name ? name : L("Titre", "Title"), Foreground = Ui.TextBody, TextWrapping = TextWrapping.Wrap },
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
        var password = new TextBox { PasswordChar = '•' };
        AutomationProperties.SetName(password, L("Mot de passe OpenSubtitles", "OpenSubtitles password"));
        var body = new StackPanel { Children = { FieldLabel(L("Nom d’utilisateur", "Username")), user, FieldLabel(L("Mot de passe", "Password")), password } };
        await _shell.CardAsync(L("Compte OpenSubtitles", "OpenSubtitles account"),
            L("Sans compte : quelques téléchargements par jour. Un compte gratuit en donne plus.", "Without an account: a few downloads a day. A free account gives more.") + " "
            + L("Le mot de passe reste sur le PC serveur, jamais renvoyé à un appareil. Laisse le nom vide pour effacer le compte.", "The password stays on the server PC and is never sent back to a device. Leave the name empty to clear the account."),
            body, [(L("Annuler", "Cancel"), null, "quiet", 0), (L("Enregistrer le compte", "Save the account"), null, "primary", 1)], async pressed =>
            {
                if (pressed != 1) return true;
                var name = (user.Text ?? "").Trim();
                var change = new JsonObject { ["username"] = name };
                if (!string.IsNullOrEmpty(password.Text) || name.Length == 0) change["password"] = password.Text ?? "";
                await ChangeAsync(new JsonObject { ["openSubtitles"] = change }, L("Compte enregistré.", "Account saved."));
                return true;
            });
    }

    /// <summary>« Key… »: SubDL's free key, where to get it and where it stays.</summary>
    private async Task AskSubDlKeyAsync(bool ready)
    {
        var key = new TextBox { PasswordChar = '•' };
        AutomationProperties.SetName(key, L("Clé d’API SubDL", "SubDL API key"));
        var save = ready ? L("Changer la clé", "Change the key") : L("Enregistrer la clé", "Save the key");
        (string, string?, string, int)[] buttons = ready
            ? [(L("Effacer la clé", "Clear the key"), null, "quiet", 2), (L("Annuler", "Cancel"), null, "quiet", 0), (save, null, "primary", 1)]
            : [(L("Annuler", "Cancel"), null, "quiet", 0), (save, null, "primary", 1)];
        await _shell.CardAsync(L("Clé d’API SubDL", "SubDL API key"),
            L("Une clé gratuite : crée un compte sur subdl.com, puis copie celle de ton profil. Elle reste sur le PC serveur.", "A free key: create an account on subdl.com, then copy the one from your profile. It stays on the server PC."),
            new StackPanel { Children = { FieldLabel(L("Clé d’API SubDL", "SubDL API key")), key } }, buttons, async pressed =>
            {
                if (pressed == 2) await ChangeAsync(new JsonObject { ["subDl"] = new JsonObject { ["apiKey"] = "", ["enabled"] = false } });
                if (pressed != 1) return true;
                if (string.IsNullOrWhiteSpace(key.Text)) { key.Focus(); return false; }
                await ChangeAsync(new JsonObject { ["subDl"] = new JsonObject { ["apiKey"] = key.Text, ["enabled"] = true } }, L("Clé enregistrée.", "Key saved."));
                return true;
            });
    }

    private async Task TryAsync(Button button)
    {
        if (_shell.Session?.Client is not { } client) return;
        button.IsEnabled = false;
        _status.Text = L("Essai en cours…", "Testing…");
        try { _tried = AutoSubtitles.Tried(await client.TestAutoSubtitlesAsync()); }
        catch (Exception ex) when (Errors.Expected(ex)) { _tried = Errors.Friendly(ex); }
        _status.Text = "";
        Render();
    }

    private async Task QueueAsync(Button button)
    {
        if (_shell.Session?.Client is not { } client || _state is not { } state) return;
        button.IsEnabled = false;
        try
        {
            var (added, waiting) = await client.QueueAutoSubtitlesAsync();
            _state = state with { Waiting = waiting };
            Render();
            Say(added > 0
                ? Lang.Count(added, "recherche ajoutée.", "recherches ajoutées.", "search added.", "searches added.")
                : L("Rien à ajouter : tout est déjà en attente ou fait.", "Nothing to add: everything is already waiting or done."));
        }
        catch (Exception ex) when (Errors.Expected(ex)) { Say(Errors.Friendly(ex)); button.IsEnabled = true; }
    }
}
