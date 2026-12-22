using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Mac.Services;
using static Mira.Core.Lang;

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
        // Beside its name: green while a list is kept, amber when one asks something.
        MarkNav("anime", () => (null, !Shell.AnimeConnected ? null : Shell.AnimeLists!.Asks ? Ui.Warning : Ui.Success), animeLists: true);
    }

    /// <summary>The page from what is known; the keyboard stays on the control it was on.</summary>
    private void DrawAnime()
    {
        // A search of Réglages has hidden what it did not find: drawn again once it ends.
        if (_searching) return;
        var tab = _tabs["anime"]; var held = AnimeUi.Held(tab);
        tab.Children.Clear();
        FillAnime(tab);
        AnimeUi.Hold(tab, held);
    }

    private void FillAnime(StackPanel tab)
    {
        if (Shell.Session is null) { tab.Children.Add(AnimeWords("user", AnimeText.NoServer)); return; }
        if (Shell.AnimeOld) { tab.Children.Add(AnimeWords("refresh", AnimeText.OldExtension)); return; }
        if (Shell.AnimeLists is not { } state)
        {
            tab.Children.Add(Shell.AnimeError is { } error
                ? AnimeWords("warning", AnimeText.Failed(error), AnimeUi.Button("quiet", "refresh", AnimeText.Again, "retry", Shell.ReadAnimeListsAsync))
                : AnimeWords("list", L("Lecture de tes listes…", "Reading your lists…")));
            return;
        }
        var now = DateTimeOffset.Now; var connected = state.Connected;
        foreach (var site in connected)
            if (AnimeText.Banner(site, state.Sites) is { } banner)
                tab.Children.Add(AnimeUi.Banner(banner.Lead, banner.Text, site.Problem == AnimeProblem.SignIn ? AnimeUi.Button("primary", "external", AnimeText.SignInAgain, "again-" + site.Site, () => Shell.ConnectAnimeAsync(site.Site)) : null));
        if (state.Differ is { } differ && connected.Count > 1) tab.Children.Add(AnimeSecond(state, differ));
        tab.Children.Add(AnimeSitesCard(state, now));
        if (connected.Count == 0) { FillAnimeOffer(tab); FillAnimeClient(tab, state); return; }

        Control Switch(string id, string title, string about, bool on, Func<AnimeChoices, bool, AnimeChoices> change)
        {
            var toggle = new ToggleSwitch { IsChecked = on, OnContent = null, OffContent = null, MinWidth = 0 };
            AutomationProperties.SetName(toggle, title); AutomationProperties.SetAutomationId(toggle, id);
            toggle.IsCheckedChanged += (_, _) => _ = Shell.ChooseAnimeAsync(x => change(x, toggle.IsChecked == true));
            return Row(title, about, toggle);
        }
        var rows = new List<Control> { Switch("tick", AnimeText.TickTitle, AnimeText.TickAbout(connected.Count > 1), state.Choices.Tick, (x, on) => x with { Tick = on }) };
        if (connected.Any(x => x.Site == AnimeSites.AniList)) rows.Add(Switch("private", AnimeText.PrivateTitle, AnimeText.PrivateAbout, state.Choices.Private, (x, on) => x with { Private = on }));
        rows.Add(Switch("discover", AnimeText.DiscoverTitle, AnimeText.DiscoverAbout, state.Choices.Discover, (x, on) => x with { Discover = on }));
        if (connected.Count > 1) rows.Add(Row(AnimeText.FollowsTitle, AnimeText.FollowsAbout, AnimeFollows(state)));
        tab.Children.Add(Section(AnimeText.WhileYouWatch, [.. rows]));

        if (state.Unsure.Count > 0)
        {
            tab.Children.Add(AnimeLabel(AnimeText.UnsureTitle));
            foreach (var season in state.Unsure)
                tab.Children.Add(Card(Row(AnimeText.UnsureLine(season), "", AnimeUi.Button("quiet", null, AnimeText.Choose, "unsure-" + season.Key, () => { Shell.Back(); return Shell.OpenUnsureAsync(season); }, AnimeText.UnsureLine(season)))));
        }
        FillAnimeSent(tab, state, now);
        FillAnimeClient(tab, state);
    }

    private static TextBlock AnimeLabel(string text) => new() { Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Ui.Faint, Margin = new Thickness(4, 16, 0, 0), Classes = { "label" } };

    private Squircle AnimeFollows(AnimeListsState state)
    {
        var track = new ChoiceTrack(0, "anime.follows"); var chips = new List<Button>();
        foreach (var site in state.Connected.Select(x => x.Site))
        {
            var index = track.Count; var on = state.Followed?.Site == site;
            var chip = new Button { Content = AnimeSites.Name(site), Classes = { "menuchip" }, MinWidth = 108 };
            chip.Classes.Set("on", on);
            AutomationProperties.SetName(chip, AnimeText.FollowsTitle + " · " + AnimeSites.Name(site)); AutomationProperties.SetAutomationId(chip, "follows-" + site);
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

    /// <summary>The two sites in one card: connected (its name there, its counts), waiting for the browser, or « Connect ».</summary>
    private Border AnimeSitesCard(AnimeListsState state, DateTimeOffset now)
    {
        var rows = new StackPanel();
        foreach (var site in state.Sites)
        {
            if (rows.Children.Count > 0) rows.Children.Add(new Border { Height = 1, Background = Ui.Hairline, Margin = new Thickness(0, 16, 0, 16) });
            var name = AnimeSites.Name(site.Site); var waiting = Shell.AnimeWaiting == site.Site;
            var title = Ui.Row(8, new TextBlock { Text = site.Connected ? site.Name ?? name : name, FontWeight = FontWeight.SemiBold, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis });
            if (site.Connected) title.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = site.Problem == AnimeProblem.None ? Ui.Success : Ui.Warning, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 0, 0) });
            var line = Description(waiting ? AnimeText.Waiting(site.Site) : site.Connected ? AnimeText.SiteLine(site, now) : !site.Offered ? AnimeText.NotOffered : state.Connected.Count > 0 ? AnimeText.ConnectToo : AnimeText.Password(site.Site), 4);
            AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
            var actions = Ui.Row(8); actions.VerticalAlignment = VerticalAlignment.Center;
            void Add(string classes, string? icon, string text, string id, Func<Task> act) => actions.Children.Add(AnimeUi.Button(classes, icon, text, id + "-" + site.Site, act, name));
            if (waiting)
            {
                Add("quiet", "external", AnimeText.Again, "retry", () => Shell.ConnectAnimeAsync(site.Site));
                Add("", null, AnimeText.Cancel, "cancel", () => { Shell.CancelAnimeSignIn(); return Task.CompletedTask; });
            }
            else if (site.Connected)
            {
                if (site.Problem == AnimeProblem.Down) Add("", "refresh", AnimeText.Again, "refresh", () => Shell.AnimeAsync((client, ct) => client.AnimePageAsync(kept: false, again: true, ct), site.Site));
                if (site.Name is { Length: > 0 } there) Add("quiet", "external", AnimeText.Open, "open", () => { Updates.Open(new Uri(AnimeSites.List(site.Site, there))); return Task.CompletedTask; });
                Add("", null, AnimeText.Disconnect, "out", () => Shell.AnimeAsync((client, ct) => client.AnimeSignOutAsync(site.Site, ct), site.Site));
            }
            else if (site.Offered) Add(state.Connected.Count > 0 ? "" : "primary", "external", AnimeText.Connect, "connect", () => Shell.ConnectAnimeAsync(site.Site));
            var words = Ui.Column(0, title, line); words.VerticalAlignment = VerticalAlignment.Center; words.Margin = new Thickness(0, 0, 16, 0);
            rows.Children.Add(new DockPanel { Children = { AnimeUi.Docked(new SiteMark(site.Site, 40) { Margin = new Thickness(0, 0, 16, 0) }, Dock.Left), AnimeUi.Docked(actions, Dock.Right), words } });
        }
        return Card(rows);
    }

    /// <summary>No list yet: what one brings, what the site learns, for whom.</summary>
    private void FillAnimeOffer(StackPanel tab)
    {
        var enough = Description(AnimeText.OneIsEnough, 0); enough.Margin = new Thickness(4, 0, 4, 0); tab.Children.Add(enough);
        var gains = new UniformGrid { Rows = 1 };
        foreach (var (icon, title, text) in AnimeText.GainLines)
            gains.Children.Add(new DockPanel
            {
                Margin = new Thickness(gains.Children.Count == 0 ? 0 : 12, 0, gains.Children.Count == 2 ? 0 : 12, 0),
                Children = { AnimeUi.Docked(new Icon(icon, 18) { Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 12, 0) }, Dock.Left), Ui.Column(0, CardTitle(title), new TextBlock { Text = text, FontSize = 12, LineHeight = 19, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) }) }
            });
        tab.Children.Add(AnimeLabel(AnimeText.Gains)); tab.Children.Add(Card(gains));
        var learns = Description(" ", 0); learns.Margin = default; learns.Inlines = [];
        foreach (var (lead, text) in new[] { AnimeText.LearnsOnly, AnimeText.LearnsNever })
        {
            if (learns.Inlines.Count > 0) learns.Inlines.Add(new LineBreak());
            learns.Inlines.Add(new Run(lead + " ") { FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody });
            learns.Inlines.Add(new Run(text));
        }
        tab.Children.Add(AnimeLabel(AnimeText.Learns));
        tab.Children.Add(new Border
        {
            BorderBrush = Ui.LineStrong, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusCard, Padding = new Thickness(24, 16, 24, 16), Classes = { "setting" },
            Child = new DockPanel { Children = { AnimeUi.Docked(new Icon("shield", 18) { Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 16, 0) }, Dock.Left), learns } }
        });
        var whom = Description(AnimeText.ForWhom(Shell.Session?.Connection.UserName ?? "") + " " + AnimeText.NotOfficial, 0); whom.Margin = new Thickness(4, 4, 4, 0); tab.Children.Add(whom);
    }

    /// <summary>« MyAnimeList is connected »: once, the two lists being different.</summary>
    private Border AnimeSecond(AnimeListsState state, int differ)
    {
        var site = state.Connected.FirstOrDefault(x => x.Site != state.Followed?.Site)?.Site ?? AnimeSites.Mal;
        var done = AnimeUi.Button("primary", null, AnimeText.Done, "second-done", () => Shell.AnimeAsync((client, ct) => client.AnimeSaidAsync("differ", ct)));
        done.HorizontalAlignment = HorizontalAlignment.Right; done.Margin = new Thickness(0, 16, 0, 0);
        return Card(Ui.Column(0, new TextBlock { Text = AnimeText.SecondTitle(site), FontWeight = FontWeight.SemiBold, FontSize = 16 }, Description(AnimeText.SecondText(differ)), done));
    }

    /// <summary>« Sent lately »: what Mira wrote to the lists, each with its « Undo ».</summary>
    private void FillAnimeSent(StackPanel tab, AnimeListsState state, DateTimeOffset now)
    {
        var kept = new TextBlock { Text = AnimeText.SentKept, FontSize = 12, Foreground = Ui.Faint, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 4, 0) };
        tab.Children.Add(new DockPanel { Children = { AnimeUi.Docked(kept, Dock.Right), AnimeLabel(AnimeText.SentTitle) } });
        if (state.Sent.Count == 0) { tab.Children.Add(Card(Description(AnimeText.SentNone, 0))); return; }
        var rows = new StackPanel { Spacing = 4 };
        foreach (var sent in state.Sent.Take(_animeAllSent ? int.MaxValue : 8))
        {
            var said = sent.Name + " · " + AnimeWire.Said(sent);
            var right = Ui.Row(12, SiteMark.Row(sent.Sites, 20)); right.VerticalAlignment = VerticalAlignment.Center;
            if (!sent.Undone) right.Children.Add(AnimeUi.Button("quiet", "undo", AnimeText.Undo, "undo-" + sent.Id, () => Shell.UndoAnimeAsync(sent.Id), said));
            var words = new TextBlock { Text = said, FontSize = 13, Foreground = sent.Undone ? Ui.Muted : Ui.TextBody, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            ToolTip.SetTip(words, said);
            rows.Children.Add(new DockPanel
            {
                MinHeight = 38,
                Children = { AnimeUi.Docked(new TextBlock { Text = AnimeText.When(sent.At, now), Width = 140, Foreground = Ui.Muted, FontSize = 13, VerticalAlignment = VerticalAlignment.Center }, Dock.Left), AnimeUi.Docked(right, Dock.Right), words }
            });
        }
        if (!_animeAllSent && state.Sent.Count > 8)
        {
            var all = AnimeUi.Button("quiet", null, L("Tout voir", "See all"), "sent-all", () => { _animeAllSent = true; DrawAnime(); return Task.CompletedTask; }, AnimeText.SentTitle);
            all.HorizontalAlignment = HorizontalAlignment.Left; all.Margin = new Thickness(-16, 4, 0, 0); rows.Children.Add(all);
        }
        tab.Children.Add(Card(rows));
    }

    /// <summary>« Use another Client ID » for MyAnimeList: an administrator's, when Mira's is refused, missing or already replaced.</summary>
    private void FillAnimeClient(StackPanel tab, AnimeListsState state)
    {
        var mal = state.Sites.FirstOrDefault(x => x.Site == AnimeSites.Mal);
        if (!state.Admin || mal is null || !(state.OwnClient || !mal.Offered || mal.Problem == AnimeProblem.Refused)) return;
        var box = new TextBox { MaxLength = 64, Margin = new Thickness(0, 0, 12, 0) };
        AutomationProperties.SetName(box, "Client ID"); AutomationProperties.SetAutomationId(box, "client");
        var save = AnimeUi.Button("", null, AnimeText.Save, "client-save", () => Shell.AnimeAsync((client, ct) => client.AnimeMalClientAsync(box.Text?.Trim(), ct), AnimeSites.Mal));
        save.IsEnabled = state.OwnClient;
        box.TextChanged += (_, _) => save.IsEnabled = state.OwnClient || box.Text?.Trim().Length > 0;
        tab.Children.Add(AnimeLabel("MyAnimeList"));
        tab.Children.Add(Card(Ui.Column(0, CardTitle(AnimeText.ClientTitle + "  ·  " + AnimeText.ClientWho), Description(state.OwnClient ? AnimeText.ClientOwn : AnimeText.ClientAbout), new DockPanel { Margin = new Thickness(0, 12, 0, 0), Children = { AnimeUi.Docked(save, Dock.Right), box } })));
    }

    private static Border AnimeWords(string icon, string text, Button? action = null)
    {
        var row = new DockPanel { Children = { AnimeUi.Docked(new Icon(icon, 18) { Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) }, Dock.Left) } };
        if (action is not null) row.Children.Add(AnimeUi.Docked(action, Dock.Right));
        var words = Description(text, 0); words.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(words);
        return Card(row);
    }
}
