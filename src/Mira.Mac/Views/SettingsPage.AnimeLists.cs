using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Mac.Services;
using static Mira.Core.Lang;
using static Mira.Mac.Views.SettingUi;

namespace Mira.Mac.Views;

/// <summary>
/// Réglages → Anime lists, as on Windows (MainWindow.AnimeLists.cs there): the whole page in <see cref="DrawAnime"/>, drawn
/// again each time the server says something else of the lists (<see cref="MainWindow.AnimeChanged"/>).
/// </summary>
public sealed partial class SettingsPage
{
    private bool _animeAllSent;
    /// <summary>For the self-check: the ids of the buttons and switches the page shows.</summary>
    public IReadOnlyList<string> AnimeControlsForCheck => [.. Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(_tabs["anime"]).OfType<Control>().Select(x => AutomationProperties.GetAutomationId(x) ?? "").Where(x => x.Length > 0)];

    /// <summary>Once, with the window: the page follows the lists while it is there, its dot too.</summary>
    private void FollowAnime()
    {
        var tab = _tabs["anime"];
        Page.WhileShown(tab, shown =>
        {
            if (shown) { Shell.AnimeChanged += DrawAnime; DrawAnime(); if (!_searching) _ = Shell.ReadAnimeListsAsync(); }
            else Shell.AnimeChanged -= DrawAnime;
        });
        DrawAnime();
        Page.WhileShown(_settingsList, shown => { if (shown) { Shell.AnimeChanged += TellAnime; TellAnime(); } else Shell.AnimeChanged -= TellAnime; });
    }
    /// <summary>Beside its name: green while a list is kept, amber when one asks something, its group closed too.</summary>
    private void TellAnime()
    {
        var asks = Shell.AnimeConnected && Shell.AnimeLists!.Asks;
        Mark("anime", null, !Shell.AnimeConnected ? null : asks ? Ui.Warning : Ui.Success, !Shell.AnimeConnected ? null : asks ? L("Une liste demande quelque chose", "A list needs you") : L("Connecté", "Connected"), rises: asks);
    }

    /// <summary>For the self-check: the page drawn again, as an answer of Jellyfin's draws it.</summary>
    internal void ShowAnimeForCheck() => DrawAnime();
    /// <summary>The page from what is known; the keyboard stays on the control it was on.</summary>
    private void DrawAnime()
    {
        // A search of Réglages has hidden what it did not find: drawn again once it ends.
        if (_searching) return;
        var tab = _tabs["anime"]; var held = AnimeUi.Held(tab);
        IEnumerable<SettingFold> Folds() => tab.Children.OfType<SettingGroup>().SelectMany(x => x.Rows).OfType<SettingFold>();
        var open = Folds().Where(x => x.IsExpanded).Select(x => x.Title).ToHashSet();
        tab.Children.Clear();
        FillAnime(tab);
        foreach (var fold in Folds()) if (open.Contains(fold.Title)) fold.IsExpanded = true;
        AnimeUi.Hold(tab, held);
    }

    private void FillAnime(StackPanel tab)
    {
        if (Shell.Session is null) { tab.Children.Add(AnimeWords("user", AnimeText.NoServer)); return; }
        if (Shell.AnimeOld) { tab.Children.Add(AnimeWords("refresh", AnimeText.OldExtension)); return; }
        if (Shell.AnimeLists is not { } state)
        {
            tab.Children.Add(Shell.AnimeError is { } error
                ? AnimeWords("warning", AnimeText.Failed(error), AnimeAction("", AnimeText.Again, "retry", Shell.ReadAnimeListsAsync))
                : AnimeWords("list", L("Lecture de tes listes…", "Reading your lists…")));
            return;
        }
        var now = DateTimeOffset.Now; var connected = state.Connected;
        foreach (var site in connected)
            if (AnimeText.Banner(site, state.Sites) is { } banner)
                tab.Children.Add(SettingCard("", SettingBanner("warning", Ui.Warning, banner.Lead, banner.Text, site.Problem == AnimeProblem.SignIn ? AnimeAction("primary", AnimeText.SignInAgain, "again-" + site.Site, () => Shell.ConnectAnimeAsync(site.Site)) : null)));
        if (state.Differ is { } differ && connected.Count > 1) tab.Children.Add(AnimeSecond(state, differ));
        // Nothing connected, nor on its way: what a list brings, and the two buttons.
        if (connected.Count == 0 && Shell.AnimeWaiting is null) { FillAnimeOffer(tab, state); FillAnimeClient(tab, state); return; }
        tab.Children.Add(SettingCard("", state.Sites.Select(site => AnimeSiteLine(state, site, now))));
        if (connected.Count == 0) { FillAnimeLearns(tab); FillAnimeClient(tab, state); return; }

        SettingLine Switch(string key, bool on, Func<AnimeChoices, bool, AnimeChoices> change)
        {
            var toggle = SettingSwitch(on, now => _ = Shell.ChooseAnimeAsync(x => change(x, now)));
            AutomationProperties.SetAutomationId(toggle, key);
            return SettingOf(key, toggle);
        }
        tab.Children.Add(SettingCard(AnimeText.WhileYouWatch,
            Switch("anime-tick", state.Choices.Tick, (x, on) => x with { Tick = on }),
            connected.Any(x => x.Site == AnimeSites.AniList) ? Switch("anime-private", state.Choices.Private, (x, on) => x with { Private = on }) : null,
            Switch("anime-discover", state.Choices.Discover, (x, on) => x with { Discover = on }),
            connected.Count > 1 ? SettingOf("anime-follows", AnimeFollows(state)) : null));

        if (state.Unsure.Count > 0)
            tab.Children.Add(SettingCard(AnimeText.UnsureTitle, state.Unsure.Select(season =>
                SettingOf(AnimeText.UnsureLine(season), "", AnimeAction("", AnimeText.Choose, "unsure-" + season.Key, () => { Shell.Back(); return Shell.OpenUnsureAsync(season); }, AnimeText.UnsureLine(season))))));
        FillAnimeSent(tab, state, now);
        FillAnimeClient(tab, state);
    }

    private Squircle AnimeFollows(AnimeListsState state)
    {
        var track = new ChoiceTrack(0, "anime.follows"); var chips = new List<Button>();
        foreach (var site in state.Connected.Select(x => x.Site))
        {
            var index = track.Count; var on = state.Followed?.Site == site;
            var chip = new Button { Content = AnimeSites.Name(site), Classes = { "menuchip" }, MinWidth = 108 };
            chip.Classes.Set("on", on);
            AutomationProperties.SetName(chip, SettingTexts.Of("anime-follows", mac: true).Name + " · " + AnimeSites.Name(site)); AutomationProperties.SetAutomationId(chip, "follows-" + site);
            chip.Click += (_, _) =>
            {
                if (Shell.AnimeLists?.Followed?.Site == site) return;
                track.Select(index); foreach (var other in chips) other.Classes.Set("on", ReferenceEquals(other, chip));
                _ = Shell.ChooseAnimeAsync(x => x with { Follows = site });
            };
            chips.Add(chip); track.Add(chip, on);
        }
        return new Squircle { Background = Ui.Inset, BorderBrush = Ui.Rule, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusCard, Padding = new Thickness(4), VerticalAlignment = VerticalAlignment.Center, Child = track };
    }

    /// <summary>A site's line: connected (its name there), waiting for the browser, or « Connect ».</summary>
    private SettingLine AnimeSiteLine(AnimeListsState state, AnimeSiteState site, DateTimeOffset now)
    {
        var name = AnimeSites.Name(site.Site); var waiting = Shell.AnimeWaiting == site.Site;
        var actions = new List<Control>();
        void Add(string style, string text, string id, Func<Task> act) => actions.Add(AnimeAction(style, text, id + "-" + site.Site, act, name));
        if (waiting)
        {
            Add("quiet", AnimeText.Again, "retry", () => Shell.ConnectAnimeAsync(site.Site));
            Add("", AnimeText.Cancel, "cancel", () => { Shell.CancelAnimeSignIn(); return Task.CompletedTask; });
        }
        else if (site.Connected)
        {
            if (site.Problem == AnimeProblem.Down) Add("", AnimeText.Again, "refresh", () => Shell.AnimeAsync((client, ct) => client.AnimePageAsync(kept: false, again: true, ct), site.Site));
            if (site.Name is { Length: > 0 } there) Add("quiet", AnimeText.Open, "open", () => { Updates.Open(new Uri(AnimeSites.List(site.Site, there))); return Task.CompletedTask; });
            Add("", AnimeText.Disconnect, "out", () => Shell.AnimeAsync((client, ct) => client.AnimeSignOutAsync(site.Site, ct), site.Site));
        }
        else if (site.Offered) Add("", AnimeText.Connect, "connect", () => Shell.ConnectAnimeAsync(site.Site));
        var line = SettingOf(name, waiting ? AnimeText.Waiting(site.Site) : site.Connected ? AnimeText.SiteAbout(site, now) : !site.Offered ? AnimeText.NotOffered : state.Connected.Count > 0 ? AnimeText.ConnectToo : AnimeText.NotConnected,
            SettingActions(actions), words: "anilist myanimelist mal anime connect connecter sign in se connecter");
        if (site.Connected && site.Problem == AnimeProblem.None && !waiting) { line.State = AnimeText.Connected; line.Dot = Ui.Success; }
        return line;
    }

    /// <summary>No list yet: what one brings, the sites that can be connected, what the one connected learns.</summary>
    private void FillAnimeOffer(StackPanel tab, AnimeListsState state)
    {
        tab.Children.Add(SettingEmpty("check", AnimeText.OfferTitle, AnimeText.OfferAbout,
            SettingActions(state.Sites.Where(x => x.Offered).Select(x => AnimeAction("primary", AnimeText.ConnectTo(x.Site), "connect-" + x.Site, () => Shell.ConnectAnimeAsync(x.Site))))));
        if (state.Sites.Where(x => !x.Offered).ToList() is { Count: > 0 } missing) tab.Children.Add(SettingCard("", missing.Select(x => SettingOf(AnimeSites.Name(x.Site), AnimeText.NotOffered))));
        FillAnimeLearns(tab);
    }
    /// <summary>What the site learns, whole, where it is agreed to.</summary>
    private void FillAnimeLearns(StackPanel tab)
    {
        var learns = SettingNote(""); learns.Inlines = [];
        foreach (var (lead, text) in new[] { AnimeText.LearnsOnly, AnimeText.LearnsNever })
        {
            if (learns.Inlines.Count > 0) learns.Inlines.Add(new LineBreak());
            learns.Inlines.Add(new Run(lead + " ") { FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody });
            learns.Inlines.Add(new Run(text));
        }
        tab.Children.Add(SettingCard(AnimeText.Learns, SettingBody(learns, SettingNote(AnimeText.ForWhom(Shell.Session?.Connection.UserName ?? "") + " " + AnimeText.NotOfficial, top: 10))));
    }

    /// <summary>« MyAnimeList is connected »: once, the two lists being different.</summary>
    private SettingGroup AnimeSecond(AnimeListsState state, int differ)
    {
        var site = state.Connected.FirstOrDefault(x => x.Site != state.Followed?.Site)?.Site ?? AnimeSites.Mal;
        return SettingCard("", SettingBanner("check", Ui.Success, AnimeText.SecondTitle(site), AnimeText.SecondText(differ),
            AnimeAction("primary", AnimeText.Done, "second-done", () => Shell.AnimeAsync((client, ct) => client.AnimeSaidAsync("differ", ct)))));
    }

    /// <summary>« Sent lately », folded: what Mira wrote to the lists, each with its « Undo ».</summary>
    private void FillAnimeSent(StackPanel tab, AnimeListsState state, DateTimeOffset now)
    {
        var rows = new List<Control>();
        foreach (var sent in state.Sent.Take(_animeAllSent ? int.MaxValue : 8))
            rows.Add(SettingOf(sent.Name, AnimeText.SentLine(sent, now), SettingActions(SiteMark.Row(sent.Sites, 20),
                sent.Undone ? null : AnimeAction("", AnimeText.Undo, "undo-" + sent.Id, () => Shell.UndoAnimeAsync(sent.Id), sent.Name + " · " + AnimeWire.Said(sent)))));
        if (rows.Count == 0) rows.Add(SettingBody(SettingNote(AnimeText.SentNone)));
        if (rows.Count < state.Sent.Count)
        {
            var all = AnimeAction("quiet", L("Tout voir", "See all"), "sent-all", () => { _animeAllSent = true; DrawAnime(); return Task.CompletedTask; }, SettingTexts.Of("anime-sent", mac: true).Name);
            all.HorizontalAlignment = HorizontalAlignment.Left; all.Margin = new Thickness(-16, 0, 0, 0); rows.Add(SettingBody(all));
        }
        tab.Children.Add(SettingCard("", new SettingFold { Key = "anime-sent", State = AnimeText.SentState(state.Sent.Count), Content = SettingInside(rows) }));
    }

    /// <summary>« Use another Client ID » for MyAnimeList: an administrator's, when Mira's is refused, missing or already replaced.</summary>
    private void FillAnimeClient(StackPanel tab, AnimeListsState state)
    {
        var mal = state.Sites.FirstOrDefault(x => x.Site == AnimeSites.Mal);
        if (!state.Admin || mal is null || !(state.OwnClient || !mal.Offered || mal.Problem == AnimeProblem.Refused)) return;
        var box = new TextBox { MaxLength = 64, Margin = new Thickness(0, 0, 12, 0) };
        AutomationProperties.SetName(box, "Client ID"); AutomationProperties.SetAutomationId(box, "client");
        var save = AnimeAction("", AnimeText.Save, "client-save", () => Shell.AnimeAsync((client, ct) => client.AnimeMalClientAsync(box.Text?.Trim(), ct), AnimeSites.Mal));
        save.IsEnabled = state.OwnClient;
        box.TextChanged += (_, _) => save.IsEnabled = state.OwnClient || box.Text?.Trim().Length > 0;
        box.KeyDown += (_, e) => { if (e.Key != Key.Enter || !save.IsEnabled) return; e.Handled = true; save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); };
        // The box first, then its button: Tab goes in this order.
        var row = new Grid { Margin = new Thickness(0, 12, 0, 0), ColumnDefinitions = new("*,Auto"), Children = { box, save } };
        Grid.SetColumn(save, 1);
        tab.Children.Add(SettingCard("", new SettingFold
        {
            Key = "anime-client", Content = SettingInside(SettingBody(SettingNote(state.OwnClient ? AnimeText.ClientOwn : AnimeText.ClientAbout), row))
        }));
    }

    /// <summary>A page with nothing to change yet: why, and what to do about it.</summary>
    private static SettingGroup AnimeWords(string icon, string text, Button? action = null) => SettingCard("", SettingBanner(icon, Ui.TextSecondary, "", text, action));
    /// <summary>A button of the page, at the end of its line.</summary>
    private static Button AnimeAction(string classes, string text, string id, Func<Task> act, string? of = null)
    {
        var button = AnimeUi.Button(classes, null, text, id, act, of);
        button.Padding = new Thickness(16, 8); button.FontSize = 13;
        return button;
    }
}
