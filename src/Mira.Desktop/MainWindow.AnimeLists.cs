using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// « Anime lists » (ogsas, 2026-12-22, /mnt/project-files/anilist/): AniList and MyAnimeList, one or both, kept by Mira's
/// extension on the Jellyfin server (<c>/Mira/lists</c>): this PC never talks to either site, it only opens the browser for
/// the approval and hands what comes back (mira://anilist, mira://mal) to the server at once. Here: what the server says of
/// the lists, Réglages → Anime lists (<see cref="ShowAnimePage"/>, the whole page), the return of the browser, and the two
/// notices after a playback. « My list » in Discover: MainWindow.MyList.cs; a title's line: MainWindow.AnimeTitle.cs.
/// </summary>
public partial class MainWindow
{
    /// <summary>What the server said last; null while nothing is known, or its extension has no lists (<see cref="_animeOld"/>).</summary>
    private AnimeListsState? _animeLists;
    private bool _animeOld;
    private Exception? _animeError;
    private int _animeVersion;
    /// <summary>The site whose approval is open in the browser, and the return that came before an account was open.</summary>
    private string? _animeWaiting;
    private AnimeReturn? _animeBack;

    private bool AnimeConnected => _animeLists is { Connected.Count: > 0 };

    /// <summary>The lists of the account signed in, asked again; what shows them follows.</summary>
    private async Task ReadAnimeListsAsync()
    {
        // Never a guest's at a friend's party, nor the demo's or a check's.
        if (IsCheckRun || _demo || OwnClient is not { } client) return;
        if (_animeBack is { } back) { _animeBack = null; await FinishAnimeSignInAsync(back); return; }
        var version = ++_animeVersion;
        try
        {
            var state = await client.AnimeListsAsync(_connectionLifetime.Token);
            if (version != _animeVersion || !ReferenceEquals(client, _client)) return;
            _animeError = null; TakeAnimeLists(state);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (version != _animeVersion || !ReferenceEquals(client, _client)) return;
            // What was known stays; the page says it only when it has nothing to show.
            _animeError = ex; DrawAnimePage();
        }
    }
    private void TakeAnimeLists(AnimeListsState? state)
    {
        var followed = _animeLists?.Followed?.Site;
        _animeLists = state; _animeOld = state is null;
        if (_animeWaiting is { } site && state?.Connected.Any(x => x.Site == site && x.Problem != AnimeProblem.SignIn) == true) _animeWaiting = null;
        if (state?.Followed?.Site != followed) ForgetMyList();
        ShowAnimeDot(); DrawAnimePage(); ShowMyListChoice();
        if (DetailOverlay.Visibility == Visibility.Visible) _ = ShowAnimeLineAsync();
    }
    /// <summary>Another account, the demo or none: nothing of this one's lists stays.</summary>
    private void ForgetAnimeLists()
    {
        ++_animeVersion; _animeLists = null; _animeOld = false; _animeError = null; _animeWaiting = null;
        ForgetMyList(); CloseAnimeMenu(); ShowAnimeDot(); AnimePage.Children.Clear(); ShowMyListChoice(); _ = ShowAnimeLineAsync();
    }
    /// <summary>Beside « Anime lists » in Réglages: green while a list is kept, amber when one asks something, its group closed too.</summary>
    private void ShowAnimeDot() => MarkSettingsNav(AnimeSettingsNav, null, !AnimeConnected ? null : _animeLists!.Asks ? "Warning" : "Success",
        !AnimeConnected ? null : _animeLists!.Asks ? L("Une liste demande quelque chose", "A list needs you") : L("Connecté", "Connected"), rises: AnimeConnected && _animeLists!.Asks);
    private void OpenAnimeSettings() { Settings_Click(this, new()); SelectSettingsTab("anime"); }

    /// <summary>A change asked to the server, then what it says of the lists read again; what went wrong is said.</summary>
    private async Task<bool> AnimeAsync(Func<JellyfinClient, Task> act, string? site = null, bool read = true)
    {
        if (OwnClient is not { } client) return false;
        try { await act(client); }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (ReferenceEquals(client, _client)) { SetError(AnimeText.Failed(ex, site)); DrawAnimePage(); }
            return false;
        }
        if (!ReferenceEquals(client, _client)) return false;
        if (read) await ReadAnimeListsAsync();
        return true;
    }

    // ——— Signing in ———

    private Task ConnectAnimeAsync(string site) => AnimeAsync(async client =>
    {
        var address = await client.AnimeSignInAsync(site, _connectionLifetime.Token);
        if (!ReferenceEquals(client, _client)) return;
        _animeWaiting = site; DrawAnimePage();
        OpenWebPage(address);
    }, site, read: false);

    /// <summary>The browser came back: handed to the server, which only takes a sign-in this account asked for lately.</summary>
    private async Task FinishAnimeSignInAsync(AnimeReturn back)
    {
        RestoreFromWindows();
        if (OwnClient is not { } client || _demo)
        {
            // Mira was closed meanwhile: kept in memory until the account is open.
            if (_client is null) _animeBack = back;
            return;
        }
        _animeWaiting = null;
        if (back.Refused) { DrawAnimePage(); SetNotice(AnimeText.Refused(back.Site)); return; }
        var version = ++_animeVersion;
        try
        {
            var state = await client.AnimeSignedInAsync(back, _connectionLifetime.Token);
            if (version != _animeVersion || !ReferenceEquals(client, _client)) return;
            _animeError = null; TakeAnimeLists(state);
            OpenAnimeSettings();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (!ReferenceEquals(client, _client)) return;
            SetError(AnimeText.Failed(ex, back.Site)); await ReadAnimeListsAsync();
        }
    }

    // ——— Réglages → Anime lists ———

    /// <summary>The page: what is known at once, then what the server says now.</summary>
    private void ShowAnimePage(bool again) { DrawAnimePage(force: true); if (again || _animeLists is null) _ = ReadAnimeListsAsync(); }

    /// <summary>The page drawn again from the state; the keyboard stays on the control it was on.</summary>
    private void DrawAnimePage(bool force = false)
    {
        if (!force && AnimePage.Children.Count == 0) return;
        var held = AnimeHeld(AnimePage); var open = Folds().Where(x => x.IsExpanded).Select(x => x.Title).ToHashSet();
        AnimePage.Children.Clear();
        FillAnimePage();
        foreach (var fold in Folds()) if (open.Contains(fold.Title)) fold.IsExpanded = true;
        AnimeHold(AnimePage, held);
        // Drawn again during a search of Réglages: searched again, its rows found like any other.
        if (_settingsSearching && !force) SearchSettings(SettingsSearchBox.Text.Trim());
        IEnumerable<SettingFold> Folds() => AnimePage.Children.OfType<SettingGroup>().SelectMany(x => x.Rows).OfType<SettingFold>();
    }

    /// <summary>Where the keyboard is in <paramref name="root"/>, about to be drawn again; null when it is elsewhere.</summary>
    private static KeyboardPlace? AnimeHeld(FrameworkElement root) =>
        root.IsKeyboardFocusWithin && Keyboard.FocusedElement is Control focused && AnimeControls(root).ToList().IndexOf(focused) is >= 0 and var place
            ? new(AutomationProperties.GetAutomationId(focused), place) : null;
    /// <summary>The keyboard back there once it is drawn (<see cref="KeyboardPlace"/>); nothing to press yet: on <paramref name="otherwise"/>.</summary>
    private void AnimeHold(FrameworkElement root, KeyboardPlace? held, Func<Control?>? otherwise = null)
    {
        if (held is not { } was) return;
        Dispatcher.BeginInvoke(() =>
        {
            var there = AnimeControls(root).ToList();
            var place = was.In([.. there.Select(AutomationProperties.GetAutomationId)]);
            (place >= 0 ? there[place] : otherwise?.Invoke())?.Focus();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>The controls the keyboard reaches in <paramref name="root"/>, in the order they are drawn.</summary>
    private static IEnumerable<Control> AnimeControls(DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is Control { Focusable: true, IsEnabled: true, IsVisible: true } control and (ButtonBase or TextBox)) yield return control;
            else foreach (var inside in AnimeControls(child)) yield return inside;
        }
    }

    private void FillAnimePage()
    {
        if (_demo || OwnClient is null) { AnimeWords("user", AnimeText.NoServer); return; }
        if (_animeOld) { AnimeWords("refresh", AnimeText.OldExtension); return; }
        if (_animeLists is not { } state)
        {
            if (_animeError is null) { AnimeWords("list", L("Lecture de tes listes…", "Reading your lists…")); return; }
            var retry = AnimeAction("SettingButton", AnimeText.Again, "retry", () => { _animeError = null; DrawAnimePage(); return ReadAnimeListsAsync(); });
            AnimeWords("warning", AnimeText.Failed(_animeError), retry);
            return;
        }
        var now = DateTimeOffset.Now; var connected = state.Connected;
        foreach (var site in connected)
            if (AnimeText.Banner(site, state.Sites) is { } banner)
                AnimePage.Children.Add(SettingCard("", SettingBanner("warning", "Warning", banner.Lead, banner.Text, site.Problem == AnimeProblem.SignIn ? AnimeAction("Primary", AnimeText.SignInAgain, "again-" + site.Site, () => ConnectAnimeAsync(site.Site)) : null)));
        if (state.Differ is { } differ && connected.Count > 1) AnimePage.Children.Add(AnimeSecond(state, differ));
        // Nothing connected, nor on its way: what a list brings, and the two buttons.
        if (connected.Count == 0 && _animeWaiting is null) { FillAnimeOffer(state); FillAnimeClient(state); return; }
        AnimePage.Children.Add(SettingCard("", state.Sites.Select(site => AnimeSiteLine(state, site, now))));
        if (connected.Count == 0) { FillAnimeLearns(); FillAnimeClient(state); return; }

        SettingLine Switch(string key, bool on, Func<AnimeChoices, bool, AnimeChoices> change)
        {
            var box = PrivacySwitch(SettingTexts.Of(key).Name, on, now => _ = ChooseAnimeAsync(x => change(x, now)));
            AutomationProperties.SetAutomationId(box, key);
            return SettingOf(key, box);
        }
        AnimePage.Children.Add(SettingCard(AnimeText.WhileYouWatch,
            Switch("anime-tick", state.Choices.Tick, (x, on) => x with { Tick = on }),
            connected.Any(x => x.Site == AnimeSites.AniList) ? Switch("anime-private", state.Choices.Private, (x, on) => x with { Private = on }) : null,
            Switch("anime-discover", state.Choices.Discover, (x, on) => x with { Discover = on }),
            connected.Count > 1 ? SettingOf("anime-follows", AnimeFollows(state)) : null));

        if (state.Unsure.Count > 0)
            AnimePage.Children.Add(SettingCard(AnimeText.UnsureTitle, state.Unsure.Select(season =>
                SettingOf(AnimeText.UnsureLine(season), "", AnimeAction("SettingButton", AnimeText.Choose, "unsure-" + season.Key, () => OpenUnsureAsync(season), AnimeText.UnsureLine(season))))));
        FillAnimeSent(state, now);
        FillAnimeClient(state);
    }

    /// <summary>A choice of the page: shown and followed at once, then told to the server; put back when it did not take it.</summary>
    private async Task ChooseAnimeAsync(Func<AnimeChoices, AnimeChoices> change)
    {
        if (_animeLists is not { } state) return;
        var choices = change(state.Choices);
        var followed = state.Followed?.Site;
        _animeLists = state with { Choices = choices };
        if (_animeLists.Followed?.Site != followed) { ForgetMyList(); _ = ShowAnimeLineAsync(); }
        ShowMyListChoice();
        if (await AnimeAsync(client => client.AnimeChooseAsync(choices, _connectionLifetime.Token), read: false)) return;
        if (_animeLists is null) return;
        _animeLists = state; DrawAnimePage(); ShowMyListChoice(); _ = ShowAnimeLineAsync();
    }

    private Border AnimeFollows(AnimeListsState state)
    {
        var track = new ChoiceTrack();
        AutomationProperties.SetName(track, SettingTexts.Of("anime-follows").Name);
        foreach (var site in state.Connected.Select(x => x.Site))
        {
            var part = new RadioButton { Style = (Style)FindResource("PlayerSpeedChoice"), GroupName = "anime-follows", Content = AnimeSites.Name(site), MinWidth = 108, IsChecked = state.Followed?.Site == site };
            AutomationProperties.SetAutomationId(part, "follows-" + site);
            part.Checked += (_, _) => _ = ChooseAnimeAsync(x => x with { Follows = site });
            track.Children.Add(part);
        }
        return new Border { Style = (Style)FindResource("PlayerSlider"), Margin = new Thickness(0), Child = track };
    }

    /// <summary>A site's line: connected (its name there), waiting for the browser, or « Connect ».</summary>
    private SettingLine AnimeSiteLine(AnimeListsState state, AnimeSiteState site, DateTimeOffset now)
    {
        var name = AnimeSites.Name(site.Site); var waiting = _animeWaiting == site.Site;
        var actions = new List<FrameworkElement>();
        void Add(string style, string text, string id, Func<Task> act) => actions.Add(AnimeAction(style, text, id + "-" + site.Site, act, name));
        if (waiting)
        {
            Add("Quiet", AnimeText.Again, "retry", () => ConnectAnimeAsync(site.Site));
            Add("SettingButton", AnimeText.Cancel, "cancel", () => { _animeWaiting = null; DrawAnimePage(); return Task.CompletedTask; });
        }
        else if (site.Connected)
        {
            if (site.Problem == AnimeProblem.Down) Add("SettingButton", AnimeText.Again, "refresh", () => AnimeAsync(client => client.AnimePageAsync(kept: false, again: true, _connectionLifetime.Token), site.Site));
            if (site.Name is { Length: > 0 } there) Add("Quiet", AnimeText.Open, "open", () => { OpenWebPage(AnimeSites.List(site.Site, there)); return Task.CompletedTask; });
            Add("SettingButton", AnimeText.Disconnect, "out", () => AnimeAsync(client => client.AnimeSignOutAsync(site.Site, _connectionLifetime.Token), site.Site));
        }
        else if (site.Offered) Add("SettingButton", AnimeText.Connect, "connect", () => ConnectAnimeAsync(site.Site));
        var line = SettingOf(name, waiting ? AnimeText.Waiting(site.Site) : site.Connected ? AnimeText.SiteAbout(site, now) : !site.Offered ? AnimeText.NotOffered : state.Connected.Count > 0 ? AnimeText.ConnectToo : AnimeText.NotConnected,
            SettingActions(actions), words: "anilist myanimelist mal anime connect connecter sign in se connecter");
        if (site.Connected && site.Problem == AnimeProblem.None && !waiting) { line.State = AnimeText.Connected; line.Dot = Palette.Get("Success"); }
        return line;
    }

    /// <summary>No list yet: what one brings, the sites that can be connected, what the one connected learns.</summary>
    private void FillAnimeOffer(AnimeListsState state)
    {
        AnimePage.Children.Add(SettingEmpty("check", AnimeText.OfferTitle, AnimeText.OfferAbout,
            SettingActions(state.Sites.Where(x => x.Offered).Select(x => AnimeAction("Primary", AnimeText.ConnectTo(x.Site), "connect-" + x.Site, () => ConnectAnimeAsync(x.Site))))));
        if (state.Sites.Where(x => !x.Offered).ToList() is { Count: > 0 } missing) AnimePage.Children.Add(SettingCard("", missing.Select(x => SettingOf(AnimeSites.Name(x.Site), AnimeText.NotOffered))));
        FillAnimeLearns();
    }
    /// <summary>What the site learns, whole, where it is agreed to.</summary>
    private void FillAnimeLearns()
    {
        var learns = SettingNote("");
        foreach (var (lead, text) in new[] { AnimeText.LearnsOnly, AnimeText.LearnsNever })
        {
            if (learns.Inlines.Count > 0) learns.Inlines.Add(new LineBreak());
            learns.Inlines.Add(new Run(lead + " ") { FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("TextBody") });
            learns.Inlines.Add(new Run(text));
        }
        AnimePage.Children.Add(SettingCard(AnimeText.Learns, SettingBody(learns, SettingNote(AnimeText.ForWhom(_client?.Connection.UserName ?? "") + " " + AnimeText.NotOfficial, top: 10))));
    }

    /// <summary>« MyAnimeList is connected »: once, the two lists being different.</summary>
    private SettingGroup AnimeSecond(AnimeListsState state, int differ)
    {
        var site = state.Connected.FirstOrDefault(x => x.Site != state.Followed?.Site)?.Site ?? AnimeSites.Mal;
        return SettingCard("", SettingBanner("check", "Success", AnimeText.SecondTitle(site), AnimeText.SecondText(differ),
            AnimeAction("Primary", AnimeText.Done, "second-done", () => AnimeAsync(client => client.AnimeSaidAsync("differ", _connectionLifetime.Token)))));
    }

    /// <summary>« Sent lately », folded: what Mira wrote to the lists, each with its « Undo ».</summary>
    private void FillAnimeSent(AnimeListsState state, DateTimeOffset now)
    {
        var rows = new List<UIElement>();
        foreach (var sent in state.Sent.Take(_animeAllSent ? int.MaxValue : 8))
            rows.Add(SettingOf(sent.Name, AnimeText.SentLine(sent, now), SettingActions(SiteMark.Row(sent.Sites, 20),
                sent.Undone ? null : AnimeAction("SettingButton", AnimeText.Undo, "undo-" + sent.Id, () => UndoAnimeAsync(sent.Id), sent.Name + " · " + AnimeWire.Said(sent)))));
        if (rows.Count == 0) rows.Add(SettingBody(SettingNote(AnimeText.SentNone)));
        if (rows.Count < state.Sent.Count)
        {
            var all = AnimeAction("Quiet", L("Tout voir", "See all"), "sent-all", () => { _animeAllSent = true; DrawAnimePage(); return Task.CompletedTask; }, SettingTexts.Of("anime-sent").Name);
            all.HorizontalAlignment = HorizontalAlignment.Left; all.Margin = new Thickness(-16, 0, 0, 0); rows.Add(SettingBody(all));
        }
        AnimePage.Children.Add(SettingCard("", new SettingFold { Key = "anime-sent", State = AnimeText.SentState(state.Sent.Count), Content = SettingInside(rows) }));
    }
    private bool _animeAllSent;
    private async Task UndoAnimeAsync(string id)
    {
        var whole = true;
        if (await AnimeAsync(async client => whole = await client.AnimeUndoAsync(id, _connectionLifetime.Token))) { ForgetMyList(keep: true); if (!whole) SetNotice(AnimeText.UndoneNotWhole); }
    }

    /// <summary>« Use another Client ID » for MyAnimeList: an administrator's, when Mira's is refused, missing or already replaced.</summary>
    private void FillAnimeClient(AnimeListsState state)
    {
        var mal = state.Sites.FirstOrDefault(x => x.Site == AnimeSites.Mal);
        if (!state.Admin || mal is null || !(state.OwnClient || !mal.Offered || mal.Problem == AnimeProblem.Refused)) return;
        var box = new TextBox { Height = 42, MaxLength = 64, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(0, 0, 12, 0) };
        AutomationProperties.SetName(box, "Client ID"); AutomationProperties.SetAutomationId(box, "client");
        var save = AnimeAction("SettingButton", AnimeText.Save, "client-save", () => AnimeAsync(client => client.AnimeMalClientAsync(box.Text.Trim(), _connectionLifetime.Token), AnimeSites.Mal));
        save.IsEnabled = state.OwnClient;
        box.TextChanged += (_, _) => save.IsEnabled = state.OwnClient || box.Text.Trim().Length > 0;
        box.KeyDown += (_, e) => { if (e.Key != Key.Enter || !save.IsEnabled) return; e.Handled = true; save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); };
        // The box first, then its button: Tab goes in this order (a dock wants the box last, and Tab then left the page).
        var row = new Grid { Margin = new Thickness(0, 12, 0, 0), ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } }, Children = { box, save } };
        Grid.SetColumn(save, 1);
        AnimePage.Children.Add(SettingCard("", new SettingFold
        {
            Key = "anime-client", Content = SettingInside(SettingBody(SettingNote(state.OwnClient ? AnimeText.ClientOwn : AnimeText.ClientAbout), row))
        }));
    }

    // ——— The page's pieces ———

    /// <summary>A page with nothing to change yet: why, and what to do about it.</summary>
    private void AnimeWords(string icon, string text, Button? action = null) => AnimePage.Children.Add(SettingCard("", SettingBanner(icon, "TextSecondary", "", text, action)));
    /// <summary>A button of the page, at the end of its line.</summary>
    private Button AnimeAction(string style, string text, string id, Func<Task> act, string? of = null)
    {
        var button = AnimeButton(style, null, text, id, act, of);
        button.Padding = new Thickness(16, 8, 16, 8); button.FontSize = 13;
        return button;
    }
    /// <summary>What a list asks, on the warnings' own surface: its lead in bold, the rest, its button.</summary>
    private Border AnimeBanner(string icon, string lead, string text, Button? action)
    {
        var words = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 19, Foreground = Palette.Get("WarningText"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        words.Inlines.Add(new Run(lead) { FontWeight = FontWeights.Bold }); if (text.Length > 0) words.Inlines.Add(new Run(" " + text));
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        var row = new DockPanel { Children = { DockLeft(new Icon { Kind = icon, Width = 18, Height = 18, Foreground = Palette.Get("Warning"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) }) } };
        if (action is not null) row.Children.Add(DockRight(action));
        row.Children.Add(words);
        return new Border { Background = Palette.Get("WarningSurface"), BorderBrush = Palette.Get("WarningLine"), BorderThickness = new Thickness(1), CornerRadius = Palette.Card, Padding = new Thickness(20, 16, 16, 16), Margin = new Thickness(0, 0, 0, 12), Child = row };
    }
    /// <summary>
    /// A button of these screens: pressed again while what it asked is under way, nothing. Not switched off meanwhile: WPF
    /// takes the keyboard away from a button that is, and Tab then starts again at the top of the page. <paramref name="of"/>: whose it is, for a screen reader (« Undo · Frieren… »).
    /// </summary>
    private Button AnimeButton(string? style, string? icon, string text, string id, Func<Task> act, string? of = null)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        if (icon is not null) content.Children.Add(new Icon { Kind = icon, Width = 15, Height = 15, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = content, VerticalAlignment = VerticalAlignment.Center };
        if (style is not null) button.Style = (Style)FindResource(style);
        AutomationProperties.SetName(button, of is null ? text : text + " · " + of); AutomationProperties.SetAutomationId(button, id);
        var busy = false;
        button.Click += async (_, _) =>
        {
            if (busy) return;
            busy = true;
            try { await act(); } finally { busy = false; }
        };
        return button;
    }

    // ——— After a playback ———

    private int _animeFollow;
    /// <summary>
    /// Back from the player: the server ticks when Jellyfin marks the episode as watched, a moment later. Said twice only:
    /// the first episode ever ticked (« Undo »), and a season Mira cannot tell (« Choose… »), once each season.
    /// </summary>
    private async void FollowAnimeAfterPlayback()
    {
        if (IsCheckRun || !AnimeConnected || !_animeLists!.Choices.Tick || InParty) return;
        var turn = ++_animeFollow; var client = _client;
        foreach (var wait in new[] { 6, 20 })
        {
            await Task.Delay(TimeSpan.FromSeconds(wait));
            if (turn != _animeFollow || _closing || !ReferenceEquals(client, _client)) return;
            var before = _animeLists?.Sent.FirstOrDefault()?.Id;
            await ReadAnimeListsAsync();
            if (turn != _animeFollow || _animeLists is not { } state || !ReferenceEquals(client, _client)) return;
            if (state.Sent.FirstOrDefault()?.Id != before) ForgetMyList(keep: true);
            if (NoticeOverVideo) return;
            if (state.First is { } first)
            {
                SetNotice(AnimeText.FirstTicked(first), AnimeText.Undo, () => _ = UndoAnimeAsync(first.Id));
                await SayAnimeAsync("first");
                return;
            }
            if (state.Unsure.FirstOrDefault(x => !x.Said) is { } season)
            {
                SetNotice(AnimeText.NotTicked(season), AnimeText.Choose, () => _ = OpenUnsureAsync(season));
                await SayAnimeAsync(season.Key);
                return;
            }
        }
    }
    /// <summary>A notice shown: never again, on any device. Not told (the server out of reach): it may show once more.</summary>
    private async Task SayAnimeAsync(string what)
    {
        try { if (OwnClient is { } client) await client.AnimeSaidAsync(what, _connectionLifetime.Token); }
        catch (Exception ex) when (IsExpected(ex)) { }
    }
}
