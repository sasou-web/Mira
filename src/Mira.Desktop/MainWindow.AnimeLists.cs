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
    /// <summary>Beside « Anime lists » in Réglages: green while a list is kept, amber when one asks something.</summary>
    private void ShowAnimeDot() => MarkSettingsNav(AnimeSettingsNav, null, !AnimeConnected ? null : _animeLists!.Asks ? "Warning" : "Success",
        !AnimeConnected ? null : _animeLists!.Asks ? L("Une liste demande quelque chose", "A list needs you") : L("Connecté", "Connected"));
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
        var held = AnimeHeld(AnimePage);
        AnimePage.Children.Clear();
        FillAnimePage();
        AnimeHold(AnimePage, held);
        // Drawn again during a search of Réglages: searched again, its rows found like any other.
        if (_settingsSearching && !force) SearchSettings(SettingsSearchBox.Text.Trim());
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
            var retry = AnimeButton("Quiet", "refresh", AnimeText.Again, "retry", () => { _animeError = null; DrawAnimePage(); return ReadAnimeListsAsync(); });
            AnimeWords("warning", AnimeText.Failed(_animeError), retry);
            return;
        }
        var now = DateTimeOffset.Now; var connected = state.Connected;
        foreach (var site in connected)
            if (AnimeText.Banner(site, state.Sites) is { } banner)
                AnimePage.Children.Add(AnimeBanner("warning", banner.Lead, banner.Text, site.Problem == AnimeProblem.SignIn ? AnimeButton("Primary", "external", AnimeText.SignInAgain, "again-" + site.Site, () => ConnectAnimeAsync(site.Site)) : null));
        if (state.Differ is { } differ && connected.Count > 1) AnimePage.Children.Add(AnimeSecond(state, differ));
        AnimePage.Children.Add(AnimeSitesCard(state, now));
        if (connected.Count == 0) { FillAnimeOffer(); FillAnimeClient(state); return; }

        AnimePage.Children.Add(DiscordHeading(AnimeText.WhileYouWatch));
        void Switch(string id, string title, string about, bool on, Func<AnimeChoices, bool, AnimeChoices> change)
        {
            var box = PrivacySwitch(title, on, now => _ = ChooseAnimeAsync(x => change(x, now)));
            AutomationProperties.SetAutomationId(box, id);
            AnimePage.Children.Add(DiscordRow(title, about, box));
        }
        Switch("tick", AnimeText.TickTitle, AnimeText.TickAbout(connected.Count > 1), state.Choices.Tick, (x, on) => x with { Tick = on });
        if (connected.Any(x => x.Site == AnimeSites.AniList)) Switch("private", AnimeText.PrivateTitle, AnimeText.PrivateAbout, state.Choices.Private, (x, on) => x with { Private = on });
        Switch("discover", AnimeText.DiscoverTitle, AnimeText.DiscoverAbout, state.Choices.Discover, (x, on) => x with { Discover = on });
        if (connected.Count > 1) AnimePage.Children.Add(DiscordRow(AnimeText.FollowsTitle, AnimeText.FollowsAbout, AnimeFollows(state)));

        if (state.Unsure.Count > 0)
        {
            AnimePage.Children.Add(DiscordHeading(AnimeText.UnsureTitle));
            foreach (var season in state.Unsure)
                AnimePage.Children.Add(DiscordRow(AnimeText.UnsureLine(season), null, AnimeButton("Quiet", null, AnimeText.Choose, "unsure-" + season.Key, () => OpenUnsureAsync(season), AnimeText.UnsureLine(season))));
        }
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
        AutomationProperties.SetName(track, AnimeText.FollowsTitle);
        foreach (var site in state.Connected.Select(x => x.Site))
        {
            var part = new RadioButton { Style = (Style)FindResource("PlayerSpeedChoice"), GroupName = "anime-follows", Content = AnimeSites.Name(site), MinWidth = 108, IsChecked = state.Followed?.Site == site };
            AutomationProperties.SetAutomationId(part, "follows-" + site);
            part.Checked += (_, _) => _ = ChooseAnimeAsync(x => x with { Follows = site });
            track.Children.Add(part);
        }
        return new Border { Style = (Style)FindResource("PlayerSlider"), Margin = new Thickness(0), Child = track };
    }

    /// <summary>The two sites in one card: connected (its name there, its counts), waiting for the browser, or « Connect ».</summary>
    private Border AnimeSitesCard(AnimeListsState state, DateTimeOffset now)
    {
        var rows = new StackPanel();
        foreach (var site in state.Sites)
        {
            if (rows.Children.Count > 0) rows.Children.Add(new Border { Height = 1, Background = Palette.Get("Hairline"), Margin = new Thickness(0, 16, 0, 16) });
            var name = AnimeSites.Name(site.Site); var waiting = _animeWaiting == site.Site;
            var title = new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = site.Connected ? site.Name ?? name : name, FontWeight = FontWeights.SemiBold, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis } } };
            if (site.Connected) title.Children.Add(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = Palette.Get(site.Problem == AnimeProblem.None ? "Success" : "Warning"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 1, 0, 0) });
            var line = new TextBlock
            {
                Style = (Style)FindResource("SettingDescription"),
                Text = waiting ? AnimeText.Waiting(site.Site) : site.Connected ? AnimeText.SiteLine(site, now) : !site.Offered ? AnimeText.NotOffered : state.Connected.Count > 0 ? AnimeText.ConnectToo : AnimeText.Password(site.Site),
            };
            AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            void Add(Button button) { if (actions.Children.Count > 0) button.Margin = new Thickness(8, 0, 0, 0); actions.Children.Add(button); }
            if (waiting)
            {
                Add(AnimeButton("Quiet", "external", AnimeText.Again, "retry-" + site.Site, () => ConnectAnimeAsync(site.Site), name));
                Add(AnimeButton(null, null, AnimeText.Cancel, "cancel-" + site.Site, () => { _animeWaiting = null; DrawAnimePage(); return Task.CompletedTask; }, name));
            }
            else if (site.Connected)
            {
                if (site.Problem == AnimeProblem.Down) Add(AnimeButton(null, "refresh", AnimeText.Again, "refresh-" + site.Site, () => AnimeAsync(client => client.AnimePageAsync(kept: false, again: true, _connectionLifetime.Token), site.Site), name));
                if (site.Name is { Length: > 0 } there) Add(AnimeButton("Quiet", "external", AnimeText.Open, "open-" + site.Site, () => { OpenWebPage(AnimeSites.List(site.Site, there)); return Task.CompletedTask; }, name));
                Add(AnimeButton(null, null, AnimeText.Disconnect, "out-" + site.Site, () => AnimeAsync(client => client.AnimeSignOutAsync(site.Site, _connectionLifetime.Token), site.Site), name));
            }
            else if (site.Offered) Add(AnimeButton(state.Connected.Count > 0 ? null : "Primary", "external", AnimeText.Connect, "connect-" + site.Site, () => ConnectAnimeAsync(site.Site), name));
            rows.Children.Add(new DockPanel
            {
                Children = { DockLeft(new SiteMark(site.Site, 40) { Margin = new Thickness(0, 0, 16, 0) }), DockRight(actions), new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0), Children = { title, line } } }
            });
        }
        return AnimeRow(rows);
    }

    /// <summary>No list yet: what one brings, what the site learns, for whom.</summary>
    private void FillAnimeOffer()
    {
        AnimePage.Children.Add(new TextBlock { Text = AnimeText.OneIsEnough, Style = (Style)FindResource("SettingDescription"), Margin = new Thickness(4, 2, 4, 0) });
        AnimePage.Children.Add(DiscordHeading(AnimeText.Gains));
        var gains = new UniformGrid { Rows = 1 };
        foreach (var (icon, title, text) in AnimeText.GainLines)
        {
            var words = new StackPanel { Children = { new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }, new TextBlock { Text = text, Style = (Style)FindResource("SettingDescription") } } };
            gains.Children.Add(new DockPanel { Margin = new Thickness(gains.Children.Count == 0 ? 0 : 12, 0, gains.Children.Count == 2 ? 0 : 12, 0), Children = { DockLeft(new Icon { Kind = icon, Width = 18, Height = 18, Foreground = Palette.Get("TextSecondary"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 12, 0) }), words } });
        }
        AnimePage.Children.Add(AnimeRow(gains));
        AnimePage.Children.Add(DiscordHeading(AnimeText.Learns));
        var learns = new TextBlock { Style = (Style)FindResource("SettingDescription"), Margin = new Thickness(0) };
        foreach (var (lead, text) in new[] { AnimeText.LearnsOnly, AnimeText.LearnsNever })
        {
            if (learns.Inlines.Count > 0) learns.Inlines.Add(new LineBreak());
            learns.Inlines.Add(new Run(lead + " ") { FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("TextBody") });
            learns.Inlines.Add(new Run(text));
        }
        AnimePage.Children.Add(new Border
        {
            BorderBrush = Palette.Get("LineStrong"), BorderThickness = new Thickness(1), CornerRadius = Palette.Card, Padding = new Thickness(24, 16, 24, 16),
            Child = new DockPanel { Children = { DockLeft(new Icon { Kind = "shield", Width = 18, Height = 18, Foreground = Palette.Get("TextSecondary"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 16, 0) }), learns } }
        });
        AnimePage.Children.Add(new TextBlock { Text = AnimeText.ForWhom(_client?.Connection.UserName ?? "") + " " + AnimeText.NotOfficial, Style = (Style)FindResource("SettingDescription"), Margin = new Thickness(4, 12, 4, 0) });
    }

    /// <summary>« MyAnimeList is connected »: once, the two lists being different.</summary>
    private Border AnimeSecond(AnimeListsState state, int differ)
    {
        var site = state.Connected.FirstOrDefault(x => x.Site != state.Followed?.Site)?.Site ?? AnimeSites.Mal;
        var done = AnimeButton("Primary", null, AnimeText.Done, "second-done", () => AnimeAsync(client => client.AnimeSaidAsync("differ", _connectionLifetime.Token)));
        done.HorizontalAlignment = HorizontalAlignment.Right; done.Margin = new Thickness(0, 16, 0, 0);
        return AnimeRow(new StackPanel
        {
            Children = { new TextBlock { Text = AnimeText.SecondTitle(site), FontWeight = FontWeights.SemiBold, FontSize = 16 }, new TextBlock { Text = AnimeText.SecondText(differ), Style = (Style)FindResource("SettingDescription") }, done }
        });
    }

    /// <summary>« Sent lately »: what Mira wrote to the lists, each with its « Undo ».</summary>
    private void FillAnimeSent(AnimeListsState state, DateTimeOffset now)
    {
        var kept = new TextBlock { Text = AnimeText.SentKept, FontSize = 12, Foreground = Palette.Get("Faint"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 20, 4, 12) };
        AnimePage.Children.Add(new DockPanel { Children = { DockRight(kept), DiscordHeading(AnimeText.SentTitle) } });
        if (state.Sent.Count == 0) { AnimePage.Children.Add(AnimeRow(new TextBlock { Text = AnimeText.SentNone, Style = (Style)FindResource("SettingDescription"), Margin = new Thickness(0) })); return; }
        var rows = new StackPanel();
        foreach (var sent in state.Sent.Take(_animeAllSent ? int.MaxValue : 8))
        {
            var said = sent.Name + " · " + AnimeWire.Said(sent);
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { SiteMark.Row(sent.Sites, 20) } };
            if (!sent.Undone)
            {
                var undo = AnimeButton("Quiet", "undo", AnimeText.Undo, "undo-" + sent.Id, () => UndoAnimeAsync(sent.Id), said);
                undo.Margin = new Thickness(12, 0, 0, 0); right.Children.Add(undo);
            }
            var line = new DockPanel { MinHeight = 38, Margin = new Thickness(0, rows.Children.Count == 0 ? 0 : 4, 0, 0) };
            line.Children.Add(DockLeft(new TextBlock { Text = AnimeText.When(sent.At, now), Width = 140, Foreground = Palette.Get("Muted"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center }));
            line.Children.Add(DockRight(right));
            line.Children.Add(new TextBlock { Text = said, FontSize = 13, Foreground = Palette.Get(sent.Undone ? "Muted" : "TextBody"), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = said, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
            rows.Children.Add(line);
        }
        if (!_animeAllSent && state.Sent.Count > 8)
        {
            var all = AnimeButton("Quiet", null, L("Tout voir", "See all"), "sent-all", () => { _animeAllSent = true; DrawAnimePage(); return Task.CompletedTask; }, AnimeText.SentTitle);
            all.HorizontalAlignment = HorizontalAlignment.Left; all.Margin = new Thickness(-8, 8, 0, 0); rows.Children.Add(all);
        }
        AnimePage.Children.Add(AnimeRow(rows));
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
        var save = AnimeButton(null, null, AnimeText.Save, "client-save", () => AnimeAsync(client => client.AnimeMalClientAsync(box.Text.Trim(), _connectionLifetime.Token), AnimeSites.Mal));
        save.IsEnabled = state.OwnClient;
        box.TextChanged += (_, _) => save.IsEnabled = state.OwnClient || box.Text.Trim().Length > 0;
        AnimePage.Children.Add(DiscordHeading("MyAnimeList"));
        AnimePage.Children.Add(DiscordRow(AnimeText.ClientTitle + "  ·  " + AnimeText.ClientWho, state.OwnClient ? AnimeText.ClientOwn : AnimeText.ClientAbout, null, new DockPanel { Margin = new Thickness(0, 12, 0, 0), Children = { DockRight(save), box } }));
    }

    // ——— The page's pieces ———

    private Border AnimeRow(UIElement child) => new() { Style = (Style)DiscordPage.FindResource("SettingRow"), Child = child };
    private void AnimeWords(string icon, string text, Button? action = null)
    {
        var row = new DockPanel { Children = { DockLeft(new Icon { Kind = icon, Width = 18, Height = 18, Foreground = Palette.Get("TextSecondary"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) }) } };
        if (action is not null) row.Children.Add(DockRight(action));
        row.Children.Add(new TextBlock { Text = text, Style = (Style)FindResource("SettingDescription"), Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center });
        AnimePage.Children.Add(AnimeRow(row));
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
