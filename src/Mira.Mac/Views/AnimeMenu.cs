using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>What a title's page asks its lists about: the title and, for a series, the season shown and the episode to come in it.</summary>
public sealed record AnimeAsk(MediaItem Item, int? Season, int Episode);

/// <summary>
/// The two menus of « Anime lists », as on Windows (MainWindow.AnimeTitle.cs there): the entry changed (its status, its
/// episodes, its score), and the chooser of the anime a season is. Under the button that opens them, inside Mira's window.
/// </summary>
public static class AnimeMenu
{
    private const double ListHeight = 252;
    /// <summary>Kept inside what scrolls, which cuts at its edges, for the keyboard's outline.</summary>
    private const double RingRoom = 4;
    /// <summary>On the sides, also for a quiet button whose words, not its edge, are in line with the rest (8 further out).</summary>
    private const double RingSide = 12;
    private static Flyout? _open;
    public static bool IsOpen => _open is { IsOpen: true };
    public static void Close() => _open?.Hide();
    /// <summary>For the self-check: what the menu open holds.</summary>
    internal static Control? ContentForCheck => IsOpen ? _open!.Content as Control : null;

    /// <summary>A menu under <paramref name="anchor"/>, following it; Escape closes it and gives the keyboard back. In a low window <paramref name="list"/> gives way, so that the buttons under it stay in sight.</summary>
    internal static void Show(Control anchor, double width, StackPanel content, Action? closed, ScrollViewer? list = null)
    {
        Close();
        // The presenter keeps 8 around it (App.axaml): 12 more, as Windows' popover.
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = content };
        var body = new Border { Width = width, Padding = new Thickness(12 - RingSide, 8 - RingRoom, 12 - RingSide, 8 - RingRoom), Child = scroll };
        content.Margin = new Thickness(RingSide, RingRoom, RingSide, RingRoom);
        KeyboardNavigation.SetTabNavigation(body, KeyboardNavigationMode.Cycle);
        var flyout = new Flyout { Placement = PlacementMode.Custom, ShowMode = FlyoutShowMode.Standard, Content = body };
        flyout.CustomPopupPlacementCallback = placement => DetailPage.PlaceMissingMenu(anchor, placement);
        void Fit()
        {
            DetailPage.FitMissingMenu(anchor, body, width);
            if (list is null || !content.Children.Contains(list) || !double.IsFinite(body.MaxHeight)) return;
            content.Measure(new Size(Math.Max(0, body.Width - 2 * (12 - RingSide)), double.PositiveInfinity));
            // The menu's own padding, here and in the presenter.
            var rest = content.DesiredSize.Height - list.Height + 2 * (8 - RingRoom) + DetailPage.MissingMenuFrame;
            if (TopLevel.GetTopLevel(anchor) is { } top) body.MaxHeight = MenuFit.WithList(top.Bounds.Height - DetailPage.MissingTitleBar, body.MaxHeight + DetailPage.MissingMenuFrame, rest) - DetailPage.MissingMenuFrame;
            list.Height = MenuFit.List(body.MaxHeight + DetailPage.MissingMenuFrame, rest, ListHeight);
        }
        Fit();
        var window = TopLevel.GetTopLevel(anchor);
        void Refit(object? sender, SizeChangedEventArgs e) { if (flyout.IsOpen) Fit(); }
        if (window is not null) window.SizeChanged += Refit;
        flyout.Closed += (_, _) =>
        {
            if (window is not null) window.SizeChanged -= Refit;
            if (ReferenceEquals(_open, flyout)) _open = null;
            closed?.Invoke();
        };
        // Couch mode: the arrows go from a control of the menu to the next, but ← → in the words being typed.
        body.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Handled || window is not MainWindow { InCouchMode: true } shell || e.KeyModifiers != KeyModifiers.None || e.Source is TextBox && e.Key is Key.Left or Key.Right) return;
            Core.CardGrid.Direction? way = e.Key switch { Key.Left => Core.CardGrid.Direction.Left, Key.Right => Core.CardGrid.Direction.Right, Key.Up => Core.CardGrid.Direction.Up, Key.Down => Core.CardGrid.Direction.Down, _ => null };
            if (way is { } to && shell.MoveIn(body, to)) e.Handled = true;
        }, RoutingStrategies.Bubble);
        body.KeyDown += (_, e) => { if (e.Key == Key.Escape) { flyout.Hide(); e.Handled = true; anchor.Focus(); } };
        _open = flyout;
        flyout.ShowAt(anchor);
    }

    private static TextBlock Label(string text) => new() { Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextSecondary, Margin = new Thickness(0, 0, 0, 8) };
    private static Button Small(Button button, double side = 12) { button.Padding = new Thickness(side, 8, side, 8); button.FontSize = 12; return button; }

    /// <summary>
    /// The entry changed. Each press shows at once and goes to the lists a moment after the last one, or as the menu closes.
    /// From a title's page (<paramref name="on"/>, <paramref name="ask"/>), what the season is linked to, and its correction.
    /// </summary>
    public static void Open(MainWindow shell, Control anchor, AnimeEditing edit, Func<Task>? page, AnimeOnTitle? on = null, AnimeAsk? ask = null, Action? closed = null)
    {
        if (shell.Session is not { } session) return;
        var content = new StackPanel();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        var sending = Task.CompletedTask; var edited = false;
        var both = shell.AnimeLists is { Connected.Count: > 1 };
        if (on is null)
        {
            content.Children.Add(new TextBlock { Text = edit.Title.Name, FontSize = 16, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = edit.Title.Facts, FontSize = 12, Foreground = Ui.Muted, Margin = new Thickness(0, 2, 0, 16) });
        }

        // Its status.
        content.Children.Add(Label(AnimeText.Status));
        var statuses = Enum.GetValues<AnimeStatus>(); var chips = new List<Button>(); var track = new ChoiceTrack();
        // Said before the presses that change them are wired.
        TextBlock episodesText = Shown(), scoreText = Shown();
        foreach (var status in statuses)
        {
            var chip = new Button { Classes = { "menuchip" }, Content = AnimeRules.Name(status), FontSize = 12, Padding = new Thickness(8, 0, 8, 0) };
            AutomationProperties.SetAutomationId(chip, "status-" + status);
            chip.Click += (_, _) => { edit.Choose(status); Changed(); };
            chips.Add(chip); track.Add(chip, edit.Now?.Status == status);
        }
        content.Children.Add(new Squircle { Background = Ui.Inset, BorderBrush = Ui.Rule, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusCard, Padding = new Thickness(4), Child = track });

        // Its episodes and its score, a press at a time (the arrows too).
        var film = edit.Title.Episodes is 1;
        var episodes = Stepper(AnimeText.Watched, "episodes", episodesText, edit.Episodes); var score = Stepper(AnimeText.YourScore, "score", scoreText, edit.Score);
        var steps = new Grid { Margin = new Thickness(0, 16, 0, 0), ColumnDefinitions = new ColumnDefinitions(film ? "*" : "*,12,*") };
        if (!film) { steps.Children.Add(episodes); Grid.SetColumn(score, 2); }
        steps.Children.Add(score);
        content.Children.Add(steps);

        // What it is linked to (a title's page), or where else it is.
        content.Children.Add(new Border { Height = 1, Background = Ui.Hairline, Margin = new Thickness(0, 16, 0, 12) });
        var links = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, -8, 0) };
        if (on is not null && ask is not null) links.Children.Add(Small(AnimeUi.Button("quiet", null, AnimeText.NotThisOne, "wrong", () => { Choose(shell, anchor, ask, on, closed); return Task.CompletedTask; }, edit.Title.Name), 8));
        else if (page is not null) links.Children.Add(Small(AnimeUi.Button("quiet", "info", AnimeText.OpenPage, "page", () => { Close(); return page(); }, edit.Title.Name), 8));
        links.Children.Add(Small(AnimeUi.Button("quiet", "external", AnimeText.Open, "site", () => { Updates.Open(new Uri(AnimeSites.Page(edit.Title.Site, edit.Title.Id))); return Task.CompletedTask; }, AnimeSites.Name(edit.Title.Site)), 8));
        var foot = new DockPanel { Children = { AnimeUi.Docked(links, Dock.Right) } };
        if (on is not null)
            foot.Children.Add(new TextBlock
            {
                FontSize = 12, LineHeight = 18, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
                Inlines = [new Run(AnimeText.LinkedTo), new Run(edit.Title.Name) { FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody }, new LineBreak(), new Run(edit.Title.Facts)]
            });
        else foot.Children.Add(new Border());
        content.Children.Add(foot);
        if (both)
        {
            var marks = SiteMark.Row(shell.AnimeLists!.Connected.Select(x => x.Site), 16); marks.Margin = new Thickness(0, 0, 12, 0);
            content.Children.Add(new DockPanel { Margin = new Thickness(0, 12, 0, 0), Children = { AnimeUi.Docked(marks, Dock.Left), new TextBlock { Text = on is null ? AnimeText.ChangesGoToBoth : AnimeText.Both(on), FontSize = 12, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center } } });
        }

        timer.Tick += (_, _) => { timer.Stop(); _ = SendAsync(); };
        Draw();
        Show(anchor, 440, content, () => { timer.Stop(); _ = SendAsync(closing: true); closed?.Invoke(); });
        Dispatcher.UIThread.Post(() => chips[Math.Max(0, Array.FindIndex(statuses, x => edit.Now?.Status == x))].Focus(), DispatcherPriority.Input);

        void Changed() { Draw(); timer.Stop(); timer.Start(); }
        void Draw()
        {
            var at = Array.FindIndex(statuses, x => edit.Now?.Status == x);
            if (at >= 0 && track.Selected != at) track.Select(at);
            for (var i = 0; i < chips.Count; i++) { chips[i].Classes.Set("on", i == at); AutomationProperties.SetName(chips[i], AnimeText.Status + " · " + AnimeRules.Name(statuses[i])); AutomationProperties.SetItemStatus(chips[i], i == at ? L("choisi", "selected") : ""); }
            episodesText.Text = MyList.Progress(edit.Now?.Progress ?? 0, edit.Title.Episodes);
            scoreText.Text = AnimeRules.Score(edit.Now?.Score ?? 0, edit.Format) is { Length: > 0 } given ? "★ " + given : "–";
        }
        // One at a time, in the order of the presses; the page behind follows once the menu is closed.
        async Task SendAsync(bool closing = false)
        {
            var before = sending; var done = new TaskCompletionSource(); sending = done.Task;
            await before;
            try
            {
                if (edit.Changed)
                {
                    var (status, progress, given) = edit.Take(); var (anilist, mal) = AnimeEditing.Ids(edit.Title);
                    edited = true;
                    var failed = await session.Client.AnimeChangeAsync(anilist, mal, on?.Key, status, progress, given, session.Lifetime);
                    if (failed.Count > 0 && ReferenceEquals(session, shell.Session)) shell.Notice(AnimeText.NotTaken(failed), tone: NoticeTone.Error);
                }
            }
            catch (Exception ex) when (Errors.Expected(ex)) { if (ReferenceEquals(session, shell.Session)) shell.Notice(AnimeText.Failed(ex, edit.Title.Site), tone: NoticeTone.Error); }
            finally { done.SetResult(); }
            if (!closing || !edited || !ReferenceEquals(session, shell.Session)) return;
            edited = false; shell.ForgetAnimePage(keep: true); await shell.ReadAnimeListsAsync();
        }
        static TextBlock Shown()
        {
            var text = new TextBlock { FontSize = 14, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
            return text;
        }
        StackPanel Stepper(string name, string id, TextBlock text, Action<bool> step)
        {
            Button Press(string icon, bool up)
            {
                var button = new Button { Classes = { "menuchip", "step" }, Content = new Icon(icon, 14) };
                AutomationProperties.SetName(button, name + (up ? " +" : " −")); AutomationProperties.SetAutomationId(button, id + (up ? "-up" : "-down"));
                button.Click += (_, _) => { step(up); Changed(); };
                return button;
            }
            var frame = new Squircle
            {
                Background = Ui.Inset, BorderBrush = Ui.Rule, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusCard, Padding = new Thickness(4),
                Child = new DockPanel { Children = { AnimeUi.Docked(Press("minus", false), Dock.Left), AnimeUi.Docked(Press("plus", true), Dock.Right), text } }
            };
            frame.AddHandler(InputElement.KeyDownEvent, (_, e) => { if (e.Key is not (Key.Up or Key.Down) || shell.InCouchMode) return; step(e.Key == Key.Up); Changed(); e.Handled = true; }, RoutingStrategies.Tunnel);
            return Ui.Column(0, Label(name), frame);
        }
    }

    // ——— Which anime a season is ———

    /// <summary>« Which anime is Season 2? »: looked up on the list followed, chosen, linked for everyone on this server.</summary>
    public static void Choose(MainWindow shell, Control anchor, AnimeAsk ask, AnimeOnTitle? on, Action? closed = null)
    {
        if (shell.Session is not { } session) return;
        var content = new StackPanel();
        AnimeTitle? chosen = null; var searches = 0; CancellationTokenSource? wait = null; string? asked = null;
        content.Children.Add(new TextBlock { Text = AnimeText.Which(ask.Season), FontSize = 16, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = AnimeText.WhichAbout, FontSize = 12, LineHeight = 18, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 12) });
        var box = new TextBox { FontSize = 14, MaxLength = 100, Text = ask.Item.Name, InnerLeftContent = new Icon("search", 15) { Foreground = Ui.Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), IsHitTestVisible = false } };
        AutomationProperties.SetName(box, AnimeText.SearchHint); AutomationProperties.SetAutomationId(box, "search");
        content.Children.Add(box);
        var found = new StackPanel { Margin = new Thickness(RingRoom) };
        var list = new ScrollViewer { Height = ListHeight, Margin = new Thickness(-RingRoom, 12 - RingRoom, -RingRoom, 0), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = found };
        content.Children.Add(list);
        content.Children.Add(new Border { Height = 1, Background = Ui.Hairline, Margin = new Thickness(0, 12, 0, 12) });
        var link = Small(AnimeUi.Button("primary", null, AnimeText.LinkIt(ask.Season), "link", () => PickAsync(chosen, auto: false))); link.IsEnabled = false;
        var cancel = Small(AnimeUi.Button("", null, AnimeText.Cancel, "cancel", () => { Close(); anchor.Focus(); return Task.CompletedTask; }));
        var none = Small(AnimeUi.Button("quiet", null, AnimeText.NotInThisList, "none", () => PickAsync(null, auto: false))); none.Margin = new Thickness(-8, 0, 0, 0); none.Padding = new Thickness(8);
        var left = new WrapPanel { Children = { none } };
        // Chosen by hand before: Mira's own answer can come back.
        if (on is { Chosen: true }) left.Children.Add(Small(AnimeUi.Button("quiet", null, AnimeText.LetMiraChoose, "auto", () => PickAsync(null, auto: true))));
        var right = Ui.Row(8, cancel, link); right.VerticalAlignment = VerticalAlignment.Bottom;
        content.Children.Add(new DockPanel { Children = { AnimeUi.Docked(right, Dock.Right), left } });

        box.TextChanged += (_, _) => _ = SearchAsync(TimeSpan.FromMilliseconds(400));
        box.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter) { asked = null; _ = SearchAsync(TimeSpan.Zero); e.Handled = true; }
            else if (e.Key == Key.Down && found.Children.OfType<RadioButton>().FirstOrDefault() is { } first) { first.Focus(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        Show(anchor, 460, content, () => { ++searches; wait?.Cancel(); closed?.Invoke(); }, list);
        Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
        _ = SearchAsync(TimeSpan.Zero);

        void Say(string text, Button? action = null)
        {
            found.Children.Clear();
            var line = new TextBlock { Text = text, FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 16, 4, 12) };
            AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite); found.Children.Add(line);
            if (action is not null) { action.HorizontalAlignment = HorizontalAlignment.Left; found.Children.Add(action); }
        }
        async Task SearchAsync(TimeSpan after)
        {
            var text = box.Text?.Trim() ?? "";
            // Avalonia says TextChanged later, for the name the box opens with too: the same words are not asked twice.
            if (text == asked) return;
            asked = text;
            var search = ++searches;
            wait?.Cancel(); wait = CancellationTokenSource.CreateLinkedTokenSource(session.Lifetime); var ct = wait.Token;
            try
            {
                if (after > TimeSpan.Zero) await Task.Delay(after, ct);
                if (text.Length < 2) { chosen = null; link.IsEnabled = false; found.Children.Clear(); return; }
                if (found.Children.OfType<RadioButton>().FirstOrDefault() is null) Say(L("Recherche…", "Searching…"));
                var titles = await session.Client.AnimeSearchAsync(text, ct);
                if (search != searches) return;
                chosen = null; link.IsEnabled = false; found.Children.Clear();
                if (titles.Count == 0) { Say(AnimeText.NoneFound); return; }
                foreach (var title in titles) found.Children.Add(Choice(title));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception ex) when (Errors.Expected(ex))
            {
                if (search == searches) Say(AnimeText.Failed(ex, shell.AnimeLists?.Followed?.Site), AnimeUi.Button("", "refresh", AnimeText.Again, "again", () => { asked = null; return SearchAsync(TimeSpan.Zero); }));
            }
        }
        RadioButton Choice(AnimeTitle title)
        {
            var cover = new Image { Stretch = Stretch.UniformToFill };
            var picture = new Border { Width = 40, Height = 56, CornerRadius = Ui.RadiusSmall, ClipToBounds = true, Background = Ui.Raised, Child = cover, Margin = new Thickness(0, 0, 12, 0) };
            var words = Ui.Column(2, new TextBlock { Text = title.Name, FontSize = 13, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, new TextBlock { Text = title.Facts, FontSize = 12, FontWeight = FontWeight.Normal, Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis });
            words.VerticalAlignment = VerticalAlignment.Center;
            var choice = new RadioButton { Classes = { "pack" }, GroupName = "anime-choice", Content = new DockPanel { Children = { AnimeUi.Docked(picture, Dock.Left), words } } };
            ToolTip.SetTip(choice, title.Name); AutomationProperties.SetName(choice, title.Name + ", " + title.Facts); AutomationProperties.SetAutomationId(choice, "choice-" + title.Id);
            // Brought whole into view by the arrows, its outline too.
            choice.GotFocus += (_, _) => choice.BringIntoView(new Rect(-RingRoom, -RingRoom, choice.Bounds.Width + 2 * RingRoom, choice.Bounds.Height + 2 * RingRoom));
            choice.IsCheckedChanged += (_, _) => { if (choice.IsChecked == true) { chosen = title; link.IsEnabled = true; } };
            Ui.LoadWhenVisible(choice, cover, () => session.Images.AnimeAsync(title.Cover, 80));
            return choice;
        }
        // Mira ticked episodes on the anime it was linked to: moved with it, or left there.
        async Task PickAsync(AnimeTitle? anime, bool auto)
        {
            if (on is not { Ticked: > 0 } || auto || anime?.Id == on.Main?.Title.Id && anime?.Site == on.Main?.Title.Site) { await LinkAsync(anime, move: false, auto); return; }
            content.Children.Clear();
            content.Children.Add(new TextBlock { Text = AnimeText.MoveTitle, FontSize = 16, FontWeight = FontWeight.Bold });
            content.Children.Add(new TextBlock { Text = AnimeText.MoveText(on.Ticked, shell.AnimeLists is { Connected.Count: > 1 }), FontSize = 13, LineHeight = 19, Foreground = Ui.TextSecondary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 16) });
            var move = AnimeUi.Button("primary", null, AnimeText.Move(on.Ticked), "move", () => LinkAsync(anime, move: true, auto: false));
            var row = Ui.Row(8, AnimeUi.Button("quiet", null, AnimeText.Leave, "leave", () => LinkAsync(anime, move: false, auto: false)), move); row.HorizontalAlignment = HorizontalAlignment.Right;
            content.Children.Add(row);
            Dispatcher.UIThread.Post(() => move.Focus(), DispatcherPriority.Input);
        }
        async Task LinkAsync(AnimeTitle? anime, bool move, bool auto)
        {
            if (!await shell.AnimeAsync((client, ct) => client.AnimeLinkAsync(ask.Item.Id, ask.Season, ask.Episode, anime, move, auto, ct))) return;
            shell.ForgetAnimePage(keep: true); Close(); anchor.Focus();
        }
    }
}
