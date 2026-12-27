using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;
using static Mira.Mac.Views.SettingUi;

namespace Mira.Mac.Views;

/// <summary>
/// Réglages and Aide: the account, playback, languages and subtitles, the version of Mira and its updates; the keyboard's
/// shortcuts and where to find help. A window over the page shown (SettingsPage.Tabs.cs, MainWindow.Sheet.cs).
/// </summary>
public sealed partial class SettingsPage : Page
{
    public override string Rail => "settings";
    // Built with the page: the language is set once Mira opens. This Mac's language first, then by name (TrackLanguages).
    private static (string Label, string Value)[] TrackChoices => [.. TrackLanguages.Choices().Select(x => (x.Name, x.Two))];
    /// <summary>What the languages' lists show of an order: its language, else the order itself (« Personnalisé : … »).</summary>
    private static string Shown(string order) => TrackLanguages.FirstOf(order) ?? order;
    /// <summary>A language chosen in a list, as its order; the custom entry keeps its order as it is.</summary>
    private static string Order(string chosen, Func<string, string> compose) => TrackLanguages.Known.Any(x => x.Two == chosen) ? compose(chosen) : chosen;

    /// <param name="help">Opened on Aide, on this topic (« keys »); null: on Réglages.</param>
    public SettingsPage(MainWindow shell, string? help = null) : base(shell, underRail: true)
    {
        var settings = shell.Settings;
        StackPanel Tab(string key) => _tabs[key];
        foreach (var place in Places) _tabs[place.Tag] = new StackPanel();

        // —— Lecture & sous-titres: what matters while watching, the languages, the subtitles' look; the picture, the decoding and the output unfold under « Picture and sound » ——
        Tab("playback").Children.Add(SettingCard("",
            Choice("quality", [.. StreamQuality.Choices.Select(x => (x.Label, x.Key))], StreamQuality.Known(settings.Quality), v => settings.Quality = v),
            Choice("resume", ResumeChoices, ResumeShown(settings), v =>
            {
                // « Non, depuis le début » turns resuming off; any distance turns it on, that far back.
                settings.RememberPosition = v != ResumeOff;
                if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var back)) settings.ResumeBack = back;
            }),
            Toggle("auto-next", settings.AutoNext, v => settings.AutoNext = v),
            Toggle("still-watching", settings.StillWatching, v => settings.StillWatching = v),
            Toggle("auto-skip", settings.AutoSkip, v => settings.AutoSkip = v),
            Toggle("trailer-first", settings.TrailerFirst, v => settings.TrailerFirst = v)));
        // The languages, then the subtitles' look and the picture and sound, folded.
        _languages = SettingCard(L("Langues", "Languages"),
            Choice("audio-language", TrackChoices, Shown(settings.AudioLanguage),
                v => settings.AudioLanguage = Order(v, x => TrackLanguages.Audio(x, TrackLanguages.JapaneseFirst(settings.AudioLanguage))), L("Langue audio préférée", "Preferred audio language")),
            Choice("subtitle-language", TrackChoices, Shown(settings.SubtitleLanguage), v => settings.SubtitleLanguage = Order(v, TrackLanguages.Subtitles), L("Langue des sous-titres", "Subtitle language")),
            Toggle("japanese-first", TrackLanguages.JapaneseFirst(settings.AudioLanguage),
                v => { if (TrackLanguages.FirstOf(settings.AudioLanguage) is { } first) settings.AudioLanguage = TrackLanguages.Audio(first, v); }));
        Tab("playback").Children.Add(_languages);
        SettingFold picture = null!;
        string Picture() => PictureQuality.MacChoices.First(x => x.Key == PictureQuality.Known(settings.Picture)).Label;
        Tab("playback").Children.Add(SettingCard("", SubtitleLook(settings), picture = new SettingFold
        {
            Key = "picture-sound", State = Picture(), Content = SettingInside((Control[])[
            Choice("picture", [.. PictureQuality.MacChoices.Select(x => (x.Label, x.Key))], PictureQuality.Known(settings.Picture), v => { settings.Picture = v; settings.VideoRepair = 0; picture.State = Picture(); }),
            Toggle("hardware", settings.HardwareDecoding, v => { settings.HardwareDecoding = v; Shell.Player?.SetHardwareDecoding(v); }),
            .. AudioRows(settings)])
        }));

        // —— Accueil & bibliothèque: what Home and the pages show, and the titles kept on this Mac ——
        // « Accueil à ta main »: the libraries come from Jellyfin, for their « Nouveau dans … ».
        DrawHome();
        if (shell.Session is { } account) _ = LoadLibrariesAsync(account.Client);
        Tab("library").Children.Add(SettingCard("",
            new SettingFold { Key = "home-rows", Content = SettingInside(_home) },
            // The banner turns by itself, or stays on its title.
            Toggle("hero", settings.HeroAutoPlay, v => settings.HeroAutoPlay = v),
            Toggle("spoilers", settings.HideSpoilers, v => settings.HideSpoilers = Spoilers.On = v),
            Toggle("missing", settings.ShowMissingEpisodes, v => settings.ShowMissingEpisodes = v)));
        // « Sur ce Mac »: where the titles kept to watch offline go, and all of them removed at once.
        Tab("library").Children.Add(SettingCard("", OfflineTitles()));

        // —— Général: Mira's version and its updates, its language, couch mode, what Mira tells you about. The page Réglages opens on ——
        Tab("general").Children.Add(SettingCard("",
            Version(),
            // Switched back on: GitHub is asked now rather than at the next launch, as on Windows.
            Toggle("auto-update", settings.AutoUpdate, v => { var again = v && !settings.AutoUpdate; settings.AutoUpdate = v; if (again) _ = Updates.CheckAsync(Shell); }, out _updatesSwitch),
            SettingOf("project", SettingAction("GitHub", () => Updates.Open(Updates.Project), name: L("Ouvrir GitHub", "Open GitHub")))));
        Tab("general").Children.Add(SettingCard("", AppLanguage(settings),
            // A notification of the Mac (MainWindow.Notifications.cs). Switched back on, the next look only sets the mark
            // again: what came out meanwhile is not news.
            Toggle("episode-notices", settings.EpisodeNotices, v => { if (v && !settings.EpisodeNotices) NewEpisodes.ForgetMarks(settings); settings.EpisodeNotices = v; if (v) shell.EpisodesMayHaveArrived(); }),
            // « Mode canapé »: applied at once, the window full screen (MainWindow.Couch.cs).
            Toggle("couch", settings.CouchMode, shell.SetCouchMode)));

        // —— Discord: the card friends see while Mira plays (SettingsPage.Discord.cs) ——
        DrawDiscord();

        // —— Compte: the account and its photo, its recap, the way to Jellyfin, this Mac's own data ——
        var connection = shell.Session?.Connection;
        // Read when « Se déconnecter » is clicked, never kept: each sign-out asks anew.
        var erase = SettingSwitch(false, name: L("Effacer aussi les données de ce compte sur ce Mac", "Also erase this account’s data on this Mac"));
        var browser = connection is not null && Uri.TryCreate(connection.Server.TrimEnd('/') + "/", UriKind.Absolute, out var server) ? server : null;
        // « Mira sur ton iPhone »: the QR code the iPhone's camera reads, Mira opening there with this server filled in.
        var phoneLink = connection is not null && LocalNetwork.ForOtherDevices(connection.Server, LocalNetwork.ThisPc()) is { } phone && PhoneLink.Link(phone) is { } link
            ? new SettingFold { Key = "phone", Content = SettingInside(SettingBody(PhoneCard(link, phone))) } : null;
        // « Ton bilan »: the month or the year, from Jellyfin's record of what was played to the end; read once it unfolds.
        var report = Report(out var read);
        _recap = new() { Key = "recap", Content = SettingInside(SettingBody(report)), IsVisible = connection is not null };
        _recap.Expanded += open => { if (open) read(); };
        var profile = SettingOf("switch-profile", SettingAction(L("Changer…", "Switch…"), shell.SwitchProfile)); profile.IsVisible = shell.InHome;
        Tab("server").Children.Add(SettingCard("", Account(connection), profile));
        Tab("server").Children.Add(SettingCard("", _recap,
            // Jellyfin's own page, signed in with the same account, on its dashboard (libraries, users, network), as on Windows.
            browser is null ? null : SettingOf("browser", SettingAction(L("Ouvrir", "Open"), () => Updates.Open(new Uri(browser, "web/#/dashboard"), plainHttp: true), name: L("Ouvrir Jellyfin dans le navigateur", "Open Jellyfin in the browser"))),
            phoneLink));
        Tab("server").Children.Add(SettingCard("", SettingOf("erase", erase)));
        _signOut = SignOut(erase); _signOut.HorizontalAlignment = HorizontalAlignment.Left;
        Tab("server").Children.Add(_signOut);
        // —— Loin de chez toi (ogsas, 2026-11-20, maquette A): its state, then the three ways in from elsewhere, said by who
        // they are for: you on this Mac (« Tailscale intégré »), the family and friends by a link (the home's Tailscale,
        // FamilySection), a party's guests (Funnel, GuestLinksSection) ——
        Tab("away").Children.Add(AwaySummary());
        Tailnet = new TailnetSection(shell);

        // —— Famille & amis, then Serveur: what only its owner sees, in Windows' order ——
        // « Foyer »: the home's password, link, profiles and devices, for an administrator of a Jellyfin with the home (as on Windows).
        Family = new FamilySection(shell);
        Tab("family").Children.Add(Family.Section);
        // « Inviter un ami »: an account of their own, as on Windows, for an administrator; a line per friend above it.
        Friend = new FriendsSection(shell);
        Tab("sharing").Children.Add(Friend.Start);
        Tab("sharing").Children.Add(SettingCard("", Friend.Lines, Friend.Said, Friend.Section));
        // « Sans compte »: this account's party link (shown once Jellyfin's extension answers).
        Guests = new GuestLinksSection(shell);
        Tab("sharing").Children.Add(Guests.Section);
        // The three ways in from elsewhere, on one card, said by who they are for.
        Tab("away").Children.Add(SettingCard("", Tailnet.Section, Tailnet.Said, Family.Away, Guests.Funnel));
        // Quick Connect: shown once Jellyfin says it lets devices in by a code.
        _devices = new SettingFold { Key = "allow-device", Content = SettingInside(SettingBody(ApproveDevice())), IsVisible = false };
        Tab("sharing").Children.Add(SettingCard("", _devices));
        if (shell.Session is { } session) _ = ShowWhenEnabledAsync(session.Client, _devices);
        // « Titres à corriger »: what Jellyfin did not recognize, for an administrator, as on Windows; « Sous-titres
        // automatiques »: the extension's search and alignment of subtitles.
        Fix = new FixTitlesSection(shell);
        Tab("care").Children.Add(SettingCard(L("À regarder", "To look at"), Fix.Section));
        Subtitles = new AutoSubtitlesSection(shell);
        Tab("care").Children.Add(SettingCard("", Subtitles.Section));
        // —— Jellyfin: who plays what, and Mira's extension on it ——
        // « En ce moment »: who plays what, as on Windows; asked only while it shows.
        Viewing = new ViewersSection(shell);
        Tab("jellyfin").Children.Add(SettingCard("", Viewing.Section));
        // « Extension Mira sur Jellyfin »: installed from here by an administrator of a Jellyfin without it, as Windows' guide
        // does; « Déménager »: accounts, what they watched and collections to another Jellyfin.
        Extension = new ExtensionSection(shell);
        Tab("jellyfin").Children.Add(SettingCard("", Extension.Section, new MoveSection(shell).Section));

        if (shell.Session is { } own && !shell.InParty) _ = JellyfinAdminAsync(own);
        _turn = new Segmented(_toSettings, _toHelp);
        Content = Layout(shell, help);
    }
    /// <summary>« Tailscale intégré », its node and the way to Jellyfin.</summary>
    public TailnetSection Tailnet { get; }
    public FixTitlesSection Fix { get; }
    public FriendsSection Friend { get; }
    public FamilySection Family { get; }
    private GuestLinksSection Guests { get; }
    internal AutoSubtitlesSection Subtitles { get; }
    /// <summary>« Autoriser un appareil », which Aide's « Inviter un ami » opens.</summary>
    private readonly SettingFold _devices;
    public ViewersSection Viewing { get; }
    public ExtensionSection Extension { get; }
    /// <summary>« Langues » of « Lecture & sous-titres », where « Audio & sous-titres » went; « Ton bilan » of « Compte ».</summary>
    private readonly SettingGroup _languages;
    private readonly SettingFold _recap;
    private void Save() { Shell.Profile.SaveSettings(Shell.Settings); Shell.ChoicesChanged(); }
    private const string ResumeOff = "off";
    /// <summary>« Reprendre là où tu t’es arrêté », one choice as on Windows: how far back, or not at all.</summary>
    private static (string Label, string Value)[] ResumeChoices =>
        [.. PlaybackSession.ResumeBackChoices.Select(x => (x > 0 ? L($"{x} s avant", $"{x} s earlier") : L("Pile au même endroit", "At the exact spot"), x.ToString(CultureInfo.InvariantCulture))),
            (L("Non, depuis le début", "No, from the start"), ResumeOff)];
    /// <summary>The resume choice the saved settings make: off, else a distance the list has (5 s otherwise), as on Windows.</summary>
    private static string ResumeShown(PlayerSettings settings) => !settings.RememberPosition ? ResumeOff
        : (PlaybackSession.ResumeBackChoices.Contains(settings.ResumeBack) ? settings.ResumeBack : 5).ToString(CultureInfo.InvariantCulture);
    /// <summary>The account's line, as Windows': its photo, who is signed in to which Jellyfin, « Choose a photo… », and where the sync stands.</summary>
    private SettingLine Account(Connection? connection)
    {
        // Where the reports of this Mac stand, as on Windows: synced at…, waiting, or offline with what the cache shows.
        var line = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap };
        void ShowLine()
        {
            if (Shell.SyncLine is not { } status) { line.IsVisible = false; return; }
            line.IsVisible = true; line.Text = status.Text; line.Foreground = status.Warning ? Ui.Warning : Ui.Success;
            if (_retry is not null) _retry.IsVisible = Shell.NotAnswering;
        }
        Page.WhileShown(line, shown => { if (shown) { Shell.SyncShown += ShowLine; ShowLine(); } else Shell.SyncShown -= ShowLine; });
        async Task SyncAsync()
        {
            _retry!.IsEnabled = false;
            try { await Shell.SyncNowAsync(); }
            finally { _retry.IsEnabled = true; }
        }
        // The sync is automatic: « Réessayer » only while Jellyfin isn't answering.
        if (connection is not null) { _retry = SettingAction(L("Réessayer", "Retry"), () => _ = SyncAsync(), "primary"); _retry.IsVisible = false; }
        var (face, buttons, said) = Photo();
        return new()
        {
            Title = connection?.UserName ?? "Jellyfin", About = connection?.Server ?? "—", Least = 86, Lead = face, SearchWords = SettingTexts.Of("photo", mac: true).Words + " jellyfin server serveur sync synchronisation",
            Control = connection is null ? null : SettingActions([_retry, .. buttons]), More = new StackPanel { Margin = new Thickness(66, 0, 0, 0), Children = { line, said } },
        };
    }
    /// <summary>
    /// « Mira sur ton iPhone », as the card of Windows' guide: the QR code of mira://connect (<see cref="PhoneLink"/>), in
    /// whole modules of one size (a camera reads them better), dark on light, and the address to type instead.
    /// </summary>
    private static Control PhoneCard(string link, string address)
    {
        var (size, path) = PhoneLink.Qr(link);
        var module = Math.Max(3, Math.Round(136.0 / size));
        var code = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(path), Fill = Ui.Black, Stretch = Stretch.Uniform, Width = module * size, Height = module * size };
        RenderOptions.SetEdgeMode(code, EdgeMode.Aliased);
        var qr = new Squircle { Background = Ui.Ink, CornerRadius = Ui.RadiusControl, Padding = new Thickness(10), Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Top, Child = code };
        Avalonia.Automation.AutomationProperties.SetName(qr, L("QR code à scanner avec l’iPhone", "QR code to scan with the iPhone"));
        var text = Ui.Column(0,
            Description(L("Scanne ce code avec l’appareil photo de l’iPhone : une fois Mira installé, il s’ouvre avec ton serveur déjà rempli, il ne reste que ton compte. Le code ne contient que l’adresse, ni compte ni mot de passe.",
                "Scan this code with the iPhone’s camera: once Mira is installed, it opens with your server filled in, only your account is left. The code holds only the address, no account or password.")),
            Description(L($"Ou tape cette adresse : {address}", $"Or type this address: {address}"), top: 10));
        text.VerticalAlignment = VerticalAlignment.Center;
        var dock = new DockPanel();
        DockPanel.SetDock(qr, Dock.Left); dock.Children.Add(qr);
        dock.Children.Add(text);
        return dock;
    }
    /// <summary>This version, « Rechercher » and « Notes de version », as Windows' line; what the search finds is said by a notice.</summary>
    private SettingLine Version()
    {
        var check = SettingAction(L("Rechercher", "Check now"), () => _ = Updates.CheckAsync(Shell, asked: true), name: L("Rechercher une mise à jour", "Check for an update"));
        // « Notes de version »: « Nouveautés » again, the last versions (MainWindow.WhatsNew.cs).
        var notes = SettingAction(L("Notes de version", "Release notes"), () => Shell.ShowWhatsNew(WhatsNew.Recent(Updates.Current)), "quiet", L("Voir les notes de version", "View release notes"));
        // A version ready: installed now rather than at the next quit, offered here.
        var restart = SettingAction(L("Redémarrer et mettre à jour", "Restart and update"), () => Updates.Restart(Shell), "primary");
        // Where the update stands (a check asked here was only told by a notice before).
        var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 7, 0) };
        var said = new TextBlock { FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap };
        Avalonia.Automation.AutomationProperties.SetLiveSetting(said, Avalonia.Automation.AutomationLiveSetting.Polite);
        void Ready()
        {
            restart.IsVisible = Updates.ReadyVersion is not null; check.IsVisible = !restart.IsVisible; check.IsEnabled = !Updates.Checking;
            (said.Text, dot.Fill) = UpdateLine();
        }
        Page.WhileShown(restart, shown => { if (shown) { Updates.Changed += Ready; Ready(); } else Updates.Changed -= Ready; });
        return new()
        {
            Title = $"Mira {Updates.Current}", SearchWords = "update updates version upgrade mise à jour mises à jour rechercher check release notes notes de version", Least = 78,
            Lead = new Icon("brand", 38) { Foreground = Ui.Ink, VerticalAlignment = VerticalAlignment.Center },
            Control = SettingActions(notes, check, restart), More = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(52, 0, 0, 0), Children = { dot, said } },
        };
    }
    /// <summary>
    /// « Langue de Mira »: the Mac's language, English or French. Mira opens in it next time (its texts are written as it
    /// starts, <see cref="Lang"/>); from Mira.app, « Relancer » opens it again at once. Said in the language chosen.
    /// </summary>
    private Control AppLanguage(PlayerSettings settings)
    {
        var mac = Resolve(null, null, SystemLanguage.Preferred()) == French ? "Français" : "English";
        (string, string)[] options = [(L($"Langue du Mac ({mac})", $"Mac’s language ({mac})"), ""), ("English", English), ("Français", French)];
        return Choice("language", options, Known(settings.Language) ?? "", v =>
        {
            settings.Language = v;
            var chosen = Resolve(v, null, SystemLanguage.Preferred());
            if (chosen == Code) return;
            string Said(string french, string english) => chosen == French ? french : english;
            var text = Said("Mira passera en français à sa prochaine ouverture.", "Mira will be in English the next time it opens.");
            // Opened again once this Mira has quit, which saves the settings and closes the session as any quit does.
            if (SystemLanguage.Bundle() is { } bundle) Shell.Notice(text, Said("Relancer", "Relaunch"), () => { if (Updates.RelaunchAfterInstall() || SystemLanguage.RelaunchAfterExit(bundle)) Shell.Quit(); }, sticky: false);
            else Shell.Notice(text);
        }, L("Langue de Mira", "Mira’s language"));
    }
    private Control Report(out Action read)
    {
        var time = new TextBlock { FontSize = 44, FontWeight = FontWeight.ExtraBold };
        var counts = new TextBlock { FontSize = 14, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap };
        var body = new StackPanel { Spacing = 4 };
        var periods = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var year = false; var version = 0;
        // The same two buttons from one period to the other: made again, they changed size and lost the keyboard.
        Button month = null!, whole = null!;
        month = Ui.Action(L("Ce mois-ci", "This month"), null, "chip on", () => { if (year) { year = false; _ = LoadAsync(); } });
        whole = Ui.Action(L("Cette année", "This year"), null, "chip", () => { if (!year) { year = true; _ = LoadAsync(); } });
        periods.Children.Add(month); periods.Children.Add(whole);
        void Periods() { month.Classes.Set("on", !year); whole.Classes.Set("on", year); }
        async Task LoadAsync()
        {
            var mine = ++version; var period = year ? L("cette année", "this year") : L("ce mois-ci", "this month");
            Periods(); body.Children.Clear(); time.Text = ""; time.IsVisible = false;
            if (Shell.Session is not { } session) return;
            counts.Text = L("Calcul de ton bilan…", "Working out your recap…");
            try
            {
                var from = WatchReport.Start(DateTimeOffset.Now, year);
                var (played, series) = await session.Client.PlayedSinceAsync(from, session.Lifetime);
                if (mine != version) return;
                // A year of titles is sorted out away from the interface's thread, while Réglages comes in.
                var report = await Task.Run(() => WatchReport.Build(played, series, from));
                if (mine != version) return;
                if (report.Empty) { counts.Text = L($"Aucun film ni épisode terminé {period} pour l’instant.", $"No movie or episode finished {period} yet."); return; }
                time.Text = WatchReport.Time(report.Minutes); time.IsVisible = true;
                counts.Text = L($"devant l’écran {period}", $"spent watching {period}") + " · " + string.Join(" · ", new[] { report.Films > 0 ? Count(report.Films, "film", "films", "movie", "movies") : null, report.Episodes > 0 ? Count(report.Episodes, "épisode", "épisodes", "episode", "episodes") : null }.OfType<string>());
                Part(L("SÉRIES LES PLUS REGARDÉES", "MOST WATCHED SHOWS"), report.Series.Select(x => (x.Name, $"{Count(x.Episodes, "épisode", "épisodes", "episode", "episodes")} · {WatchReport.Time(x.Minutes)}")));
                Part(report.Finished.Count > 1 ? L("SÉRIES TERMINÉES", "SHOWS FINISHED") : L("SÉRIE TERMINÉE", "SHOW FINISHED"), report.Finished.Select(x => (x, "")));
                if (report.Genres.Count > 0) Part(L("GENRES PRÉFÉRÉS", "FAVORITE GENRES"), [(string.Join(" · ", report.Genres), "")]);
            }
            catch (Exception ex) when (Errors.Expected(ex)) { if (mine == version) counts.Text = Errors.Friendly(ex); }
        }
        void Part(string title, IEnumerable<(string Name, string Detail)> lines)
        {
            var rows = lines.ToList();
            if (rows.Count == 0) return;
            body.Children.Add(new TextBlock { Text = title, Classes = { "label" }, Margin = new Thickness(0, 14, 0, 4) });
            foreach (var (name, detail) in rows)
            {
                var line = new DockPanel();
                if (detail.Length > 0) { var right = new TextBlock { Text = detail, FontSize = 13, Foreground = Ui.Muted }; DockPanel.SetDock(right, Dock.Right); line.Children.Add(right); }
                line.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 16, 0) });
                body.Children.Add(line);
            }
        }
        read = () => _ = LoadAsync();
        return Ui.Column(12, periods, Ui.Column(2, time, counts), body,
            new TextBlock { Text = L("D’après Jellyfin : chaque film ou épisode vu jusqu’au bout compte une fois, à sa dernière lecture, sur tous tes appareils.", "From Jellyfin: each movie or episode watched to the end counts once, at its last playback, on all your devices."), FontSize = 12, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
    }
    private readonly Border _home = new() { Padding = new Thickness(SettingGroup.Edge, 6, SettingGroup.Edge, 14), Classes = { "setting" } };
    private List<LibrarySection> _libraries = [];
    private async Task LoadLibrariesAsync(JellyfinClient client)
    {
        try { _libraries = await client.LibrariesAsync(); DrawHome(); }
        catch (Exception ex) when (Errors.Expected(ex)) { }
    }
    /// <summary>
    /// « Rangées de l’accueil », one card as on Windows: each row of the home page, two arrows to move it and whether it
    /// shows; the control pressed keeps the focus. « Revenir à l’ordre de Mira » under them.
    /// </summary>
    private void DrawHome(string? focus = null)
    {
        var settings = Shell.Settings;
        var rows = HomeLayout.Rows(settings.HomeRows, _libraries);
        Control? focused = null;
        void Apply(string value, string key, string part) { settings.HomeRows = HomeLayout.KeepUnread(value, settings.HomeRows, _libraries); Save(); DrawHome(key + part); }
        var list = new StackPanel { Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i]; var index = i;
            var shown = new ToggleSwitch { IsChecked = row.Shown, OnContent = null, OffContent = null, MinWidth = 0, Margin = new Thickness(8, 0, 0, 0) };
            Avalonia.Automation.AutomationProperties.SetName(shown, L($"Afficher « {row.Title} »", $"Show “{row.Title}”"));
            shown.IsCheckedChanged += (_, _) => Apply(HomeLayout.Show(settings.HomeRows, _libraries, row.Key, shown.IsChecked == true), row.Key, "shown");
            var up = Ui.IconButton("up", L($"Monter « {row.Title} »", $"Move “{row.Title}” up"), () => Apply(HomeLayout.Move(settings.HomeRows, _libraries, row.Key, -1), row.Key, index == 1 ? "down" : "up"), "icon", 15);
            var down = Ui.IconButton("down", L($"Descendre « {row.Title} »", $"Move “{row.Title}” down"), () => Apply(HomeLayout.Move(settings.HomeRows, _libraries, row.Key, 1), row.Key, index == rows.Count - 2 ? "up" : "down"), "icon", 15);
            up.Width = up.Height = down.Width = down.Height = 34;
            up.IsEnabled = i > 0; down.IsEnabled = i < rows.Count - 1;
            if (focus == row.Key + "shown") focused = shown; else if (focus == row.Key + "up") focused = up; else if (focus == row.Key + "down") focused = down;
            var tools = Ui.Row(2, up, down, shown); tools.VerticalAlignment = VerticalAlignment.Center;
            var line = new DockPanel();
            DockPanel.SetDock(tools, Dock.Right); line.Children.Add(tools);
            line.Children.Add(Ui.Column(2, new TextBlock { Text = row.Title, FontSize = 14, VerticalAlignment = VerticalAlignment.Center }, Description(HomeLayout.Detail(row), 0)));
            list.Children.Add(line);
        }
        var reset = Ui.Action(L("Revenir à l’ordre de Mira", "Back to Mira’s order"), null, "quiet", () => { settings.HomeRows = ""; Save(); DrawHome(); });
        reset.HorizontalAlignment = HorizontalAlignment.Left; reset.Margin = new Thickness(0, 10, 0, 0);
        _home.Child = Ui.Column(0, list, reset);
        focused?.Focus();
    }
    private async Task ShowWhenEnabledAsync(JellyfinClient client, Control section)
    {
        try { section.IsVisible = await client.QuickConnectEnabledAsync(); }
        // Asked of any account as Réglages opens: no answer to it, none to the others either (ReadMissing).
        catch (Exception ex) when (Errors.Expected(ex)) { _wasSilent = true; }
    }
    /// <summary>The code another device shows (Mira web on a phone), approved for this account.</summary>
    private Control ApproveDevice()
    {
        var box = new TextBox { Width = 150, MaxLength = 7, FontSize = 16, Padding = new Thickness(14, 9), Watermark = "000 000" };
        Avalonia.Automation.AutomationProperties.SetName(box, L("Code de l’appareil à autoriser", "Code of the device to allow"));
        var status = new TextBlock { FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap };
        Button? button = null;
        async Task ApproveAsync()
        {
            if (Shell.Session?.Client is not { } client || !button!.IsEnabled) return;
            if (JellyfinClient.QuickConnectCode(box.Text) is not { } code) { status.Text = L("Le code a 6 chiffres.", "The code has 6 digits."); box.Focus(); box.SelectAll(); return; }
            button.IsEnabled = false; status.Text = L("Autorisation…", "Allowing…");
            try
            {
                var approval = await client.ApproveCodeAsync(code);
                status.Text = approval switch
                {
                    CodeApproval.Approved => L("Appareil autorisé : il se connecte à ton compte.", "Device allowed: it’s signing in to your account."),
                    CodeApproval.Unknown => L("Code inconnu ou expiré. Vérifie-le, ou demandes-en un nouveau sur l’appareil.", "Unknown or expired code. Check it, or ask the device for a new one."),
                    _ => L("Quick Connect est désactivé sur ce serveur : active-le dans le tableau de bord de Jellyfin (Général).", "Quick Connect is turned off on this server: turn it on in Jellyfin’s dashboard (General)."),
                };
                if (approval == CodeApproval.Approved) box.Text = ""; else { box.Focus(); box.SelectAll(); }
            }
            catch (Exception ex) when (Errors.Expected(ex)) { status.Text = Errors.Friendly(ex); }
            finally { button.IsEnabled = true; }
        }
        button = Ui.Action(L("Autoriser", "Allow"), null, "", () => _ = ApproveAsync());
        box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; _ = ApproveAsync(); } };
        return Ui.Column(12,
            new TextBlock
            {
                Text = L("Sur ton téléphone, « Se connecter avec un code » affiche 6 chiffres : saisis-les ici pour le connecter à ton compte, sans y taper ton mot de passe. N’autorise qu’un appareil que tu as sous les yeux.",
                    "On your phone, “Sign in with a code” shows 6 digits: type them here to sign it in to your account, without typing your password on it. Only allow a device you can see in front of you."), FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap
            },
            Ui.Row(10, box, button), status);
    }
    private readonly Button _signOut;
    /// <summary>For the self-check: « Se déconnecter » on the screen.</summary>
    internal bool SignOutShown => _signOut.IsEffectivelyVisible && _signOut.Bounds.Height > 0;
    /// <summary>« Se déconnecter »: one click, as telling Jellyfin can take a few seconds.</summary>
    private Button SignOut(ToggleSwitch erase)
    {
        Button? button = null;
        button = Ui.Action(L("Se déconnecter", "Sign out"), "exit", "", () => { button!.IsEnabled = false; _ = Shell.SignOutAsync(erase.IsChecked == true); });
        return button;
    }

    /// <summary>« Titres gardés sur ce Mac », as on Windows: what is kept, and under it the folder for new ones and « Tout retirer… ».</summary>
    private SettingFold OfflineTitles()
    {
        var folder = SettingOf("offline-folder", SettingAction(L("Changer…", "Change…"), () => _ = ChooseOfflineFolderAsync(), name: L("Choisir le dossier des titres gardés sur ce Mac", "Choose the folder for titles kept on this Mac")));
        var clear = SettingOf("offline-clear", SettingAction(L("Tout retirer…", "Remove all…"), Shell.AskForgetAllOffline, name: L("Retirer de ce Mac tous les titres gardés", "Remove every title kept on this Mac")));
        var fold = new SettingFold { Key = "offline", Content = SettingInside(folder, clear) };
        void Show()
        {
            folder.About = Shell.OfflineFolder;
            var done = Shell.OfflineCopiesKept.Where(x => x.Complete).ToList();
            fold.State = done.Count == 0 ? L("Aucun", "None") : $"{Lang.Count(done.Count, "titre", "titres", "title", "titles")} · {OfflineCopies.SizeText(done.Sum(x => x.TotalSize))}";
            clear.IsVisible = Shell.OfflineCopiesKept.Count > 0;
        }
        Show();
        AttachedToVisualTree += (_, _) => Shell.OfflineUpdated += Show;
        DetachedFromVisualTree += (_, _) => Shell.OfflineUpdated -= Show;
        return fold;
    }
    private async Task ChooseOfflineFolderAsync()
    {
        var start = Directory.Exists(Shell.OfflineFolder) ? await Shell.StorageProvider.TryGetFolderFromPathAsync(new Uri(Shell.OfflineFolder)) : null;
        var folders = await Shell.StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions { Title = L("Dossier des titres gardés sur ce Mac", "Folder for titles kept on this Mac"), AllowMultiple = false, SuggestedStartLocation = start });
        if (folders.Count > 0 && Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(folders[0]) is { } path) Shell.ChooseOfflineFolder(path);
    }
    /// <summary>A card of Aide, a shade lighter than the window it sits in, as on Windows.</summary>
    private static Border Card(Control child) => new() { Background = Ui.SheetRow, CornerRadius = Ui.RadiusCard, Padding = new Thickness(22, 21), Child = child };
    /// <summary>What a setting does, as Windows' <c>SettingDescription</c>: one quiet line under its title.</summary>
    private static TextBlock Description(string text, double top = 7) => new() { Text = text, FontSize = 12, LineHeight = 19, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 30, 0), IsVisible = text.Length > 0 };
    /// <summary>For the self-check: every line that unfolds unfolded, for its captures.</summary>
    public void UnfoldAdvanced() { foreach (var fold in _tabs.Values.SelectMany(Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants).OfType<SettingFold>().ToList()) fold.IsExpanded = true; }
    /// <summary>The account's picture, « Choose a photo… » and « Remove », and what Jellyfin answered.</summary>
    private (Control Face, Control[] Buttons, TextBlock Said) Photo()
    {
        var picture = new Avalonia.Controls.Shapes.Ellipse { Width = 52, Height = 52 };
        var letter = new TextBlock { Text = Shell.Session?.Connection.UserName is { Length: > 0 } name ? name[..1].ToUpperInvariant() : "?", FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var face = new Grid { Width = 52, Height = 52, Children = { new Avalonia.Controls.Shapes.Ellipse { Fill = Ui.LineStrong }, letter, picture } };
        var status = SettingSaid();
        Button? choose = null, remove = null;
        async Task Run(Func<Task<string?>> change)
        {
            choose!.IsEnabled = remove!.IsEnabled = false; status.Text = L("Envoi à Jellyfin…", "Sending to Jellyfin…");
            var said = await change();
            choose.IsEnabled = remove.IsEnabled = true; status.Text = said ?? "";
        }
        choose = SettingAction(L("Choisir une photo…", "Choose a photo…"), () => _ = Run(Shell.ChoosePhotoAsync));
        remove = SettingAction(L("Retirer", "Remove"), () => _ = Run(Shell.RemovePhotoAsync), "quiet", L("Retirer ta photo", "Remove your photo"));
        void Show()
        {
            picture.Fill = Shell.Photo is { } photo ? new ImageBrush(photo) { Stretch = Stretch.UniformToFill } : null;
            picture.IsVisible = remove.IsVisible = Shell.Photo is not null;
        }
        Shell.PhotoChanged += Show;
        DetachedFromVisualTree += (_, _) => Shell.PhotoChanged -= Show;
        Show();
        return (face, [remove, choose], status);
    }
    private SettingLine Toggle(string key, bool value, Action<bool> set) => Toggle(key, value, set, out _);
    /// <summary>The line of a setting that is on or off, saved as soon as it changes.</summary>
    private SettingLine Toggle(string key, bool value, Action<bool> set, out ToggleSwitch toggle) => SettingOf(key, toggle = SettingSwitch(value, v => { set(v); Save(); }));
    /// <summary>
    /// « Aspect des sous-titres », as on Windows (<see cref="SubtitleStyle"/>), unfolded in place: a preview over a bright
    /// scene, where a white subtitle is hardest to read, then each setting, saved as soon as it changes.
    /// </summary>
    private SettingFold SubtitleLook(PlayerSettings settings)
    {
        var sample = new SubtitleSample { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
        var scene = new Squircle { Height = 165, CornerRadius = new CornerRadius(4), ClipToBounds = true, Child = sample, Background = SubtitleLookChoices.Scene() };
        var bold = SettingSwitch(settings.SubtitleBold, _ => { });
        void Preview()
        {
            sample.Show(SubtitleStyle.Drawn(settings), SubtitleLookChoices.Sample, .72);
            sample.Margin = new Thickness(16, 0, 16, 18 + (100 - SubtitleStyle.Height(settings.SubtitleHeight)) / 100.0 * 165);
        }
        // A film playing (the mini-player, the small window) shows the change at once, never only the next one.
        var fold = new SettingFold { Key = "subtitle-look" };
        void Changed() { Preview(); Now(); Shell.Player?.StyleSubtitles(); }
        void Now() => fold.State = Mira.Core.SubtitleLook.State(settings);
        var size = new Slider { Minimum = 24, Maximum = 64, Value = settings.SubtitleSize, TickFrequency = 2, IsSnapToTickEnabled = true, Width = 220, VerticalAlignment = VerticalAlignment.Center };
        var sizeLabel = new TextBlock { Text = $"{settings.SubtitleSize}", FontSize = 14, Foreground = Ui.TextBody, VerticalAlignment = VerticalAlignment.Center };
        // Shown at each step, written once the thumb rests, as on Windows: a save waits for the disk itself, and a drag crosses twenty steps.
        var rested = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        void Written() { if (!rested.IsEnabled) return; rested.Stop(); Save(); }
        rested.Tick += (_, _) => Written(); size.DetachedFromVisualTree += (_, _) => Written();
        size.ValueChanged += (_, e) => { settings.SubtitleSize = (int)e.NewValue; sizeLabel.Text = $"{settings.SubtitleSize}"; rested.Stop(); rested.Start(); Changed(); };
        Avalonia.Automation.AutomationProperties.SetName(size, L("Taille des sous-titres", "Subtitle size"));
        Preview(); Now();
        var height = Combo(L("Hauteur des sous-titres à l’écran", "Subtitle height on screen"), [.. SubtitleStyle.Heights.Select(x => (x.Label, x.Position.ToString(CultureInfo.InvariantCulture)))],
            SubtitleStyle.Height(settings.SubtitleHeight).ToString(CultureInfo.InvariantCulture), v => { settings.SubtitleHeight = int.Parse(v, CultureInfo.InvariantCulture); Changed(); });
        // The six looks, then « Customize » (maquette A, ogsas, 2026-12-24): a look also sets the font and the bold shown below it.
        ComboBox? font = null; var showing = false;
        var choices = new SubtitleLookChoices("settings", settings, () => { Shown(); Save(); Changed(); });
        void Shown() { showing = true; bold.IsChecked = settings.SubtitleBold; font!.SelectedItem = font.Items.OfType<ComboBoxItem>().First(x => (string)x.Tag! == SubtitleFont.Of(settings.SubtitleFont).Name); showing = false; }
        font = Combo(L("Police des sous-titres", "Subtitle font"), [.. SubtitleFont.All.Select(x => (x.Label, x.Name))], SubtitleFont.Of(settings.SubtitleFont).Name, v => { if (showing) return; settings.SubtitleFont = v; choices.Show(); Changed(); });
        foreach (var item in font.Items.OfType<ComboBoxItem>()) item.FontFamily = SubtitleSample.Family(SubtitleFont.Of((string)item.Tag!));
        bold.IsCheckedChanged += (_, _) => { if (showing) return; settings.SubtitleBold = bold.IsChecked == true; Save(); choices.Show(); Changed(); };
        var sizeLine = SettingOf("subtitle-size", Ui.Row(12, size, sizeLabel)); SettingGroup.SetJoined(sizeLine, true);
        var looks = new Border { Padding = new Thickness(16, 8, 16, 4), Child = choices.Looks(6, 62) }; SettingGroup.SetJoined(looks, true);
        fold.Content = SettingInside(
            new Border { Padding = new Thickness(SettingGroup.Edge, 14, SettingGroup.Edge, 4), Child = scene },
            looks, sizeLine, SettingOf("subtitle-height", height),
            new SettingFold
            {
                Key = "subtitle-customize", State = L("Police, couleur, contour, fond", "Font, color, outline, background"),
                Content = SettingInside(SettingOf("subtitle-font", font), SettingOf("subtitle-color", choices.Colors()), SettingOf("subtitle-outline", choices.Outlines()),
                    SettingOf("subtitle-background", choices.Backgrounds()), SettingOf("subtitle-bold", bold))
            },
            // Out of the player's menu since panel A (2026-12-10), as on Windows.
            Toggle("subtitle-keep", settings.KeepLoadedSubtitles, v => settings.KeepLoadedSubtitles = v));
        return fold;
    }
    /// <summary>A list to choose from, saved as soon as it changes; a value it does not have shown as « Personnalisé ».</summary>
    private ComboBox Combo(string name, (string Label, string Value)[] options, string current, Action<string> set)
    {
        var box = new ComboBox { MinWidth = 184, MinHeight = 38 };
        foreach (var (label, value) in options) box.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        if (options.All(x => x.Value != current)) box.Items.Add(new ComboBoxItem { Content = L("Personnalisé : ", "Custom: ") + current, Tag = current });
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().First(x => (string)x.Tag! == current);
        Avalonia.Automation.AutomationProperties.SetName(box, name);
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is ComboBoxItem { Tag: string value }) { set(value); Save(); } };
        return box;
    }
    /// <summary>The line of a setting chosen in a list; <paramref name="name"/>: what VoiceOver reads when the line's name is not enough alone.</summary>
    private SettingLine Choice(string key, (string Label, string Value)[] options, string current, Action<string> set, string? name = null) =>
        SettingOf(key, Combo(name ?? SettingTexts.Of(key, mac: true).Name, options, current, set));
}
