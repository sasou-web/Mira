using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

/// <summary>
/// « MY LIST » on a title's page, as on Windows (MainWindow.AnimeTitle.cs there): where it is on the lists, for the season
/// shown; a click opens the menu that changes it. In a film's right column under « Your copy », above its buttons on a
/// narrower page; on a series, at the right of its seasons, beside the counter of the one it speaks of (« Droit aux
/// épisodes », ogsas, 2026-12-24, /mnt/project-files/fiche-anime/). Only on an anime: the server says so.
/// </summary>
public sealed partial class DetailPage
{
    /// <summary>A film's line.</summary>
    private StackPanel? _animeLine;
    /// <summary>A series' line, in the <see cref="SeasonBar"/>: one button.</summary>
    private readonly Panel _seasonList = new() { IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
    /// <summary>What the list said of each season shown since the page opened: the one come back to says it at once.</summary>
    private Dictionary<(int? Season, int Episode), (AnimeOnTitle On, DateTimeOffset At)> _animeSeasons = [];
    private static readonly TimeSpan AnimeFresh = TimeSpan.FromSeconds(30);
    private Control? _animeAnchor;
    private (AnimeAsk Ask, DateTimeOffset At)? _animeAsked;
    private AnimeOnTitle? _animeOn;
    private int _animeLineVersion;
    private bool _animeLate;
    /// <summary>For the self-check: what the line says, null without one, and its menu opened.</summary>
    public string? AnimeLineShown => (_animeLine is { IsVisible: true } || _seasonList.IsVisible) && _animeAnchor is { } anchor ? AutomationProperties.GetName(anchor) : null;
    internal Control? AnimeAnchorForCheck => _animeAnchor;
    public void OpenAnimeForCheck() => _animeAnchor?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    private void FollowAnimeLists() => Page.WhileShown(_header, shown =>
    {
        if (shown) { Shell.AnimeChanged += AnimeListsChanged; _ = ShowAnimeLineAsync(again: false); }
        else Shell.AnimeChanged -= AnimeListsChanged;
    });
    private void AnimeListsChanged() => _ = ShowAnimeLineAsync();

    private AnimeAsk? AnimeAsked()
    {
        if (_item.Type == "Movie") return new(_item, null, 1);
        if (_item.Type != "Series" || !_episodesRead || (_seasons.SelectedItem as ComboBoxItem)?.Tag is not EpisodePage { Absent: false } page || ExtrasShown) return null;
        var episodes = EpisodePages.Episodes(_allEpisodes, page);
        var next = _next is { } to && episodes.Any(x => x.Id == to.Id) ? to : episodes.FirstOrDefault();
        return new(_item, page.Season, next?.IndexNumber ?? page.Skip + 1);
    }

    /// <summary>The line for what the page shows now. <paramref name="again"/>: asked to the server even when it just was.</summary>
    private async Task ShowAnimeLineAsync(bool again = true)
    {
        if (!Shell.AnimeConnected || Shell.Session is not { } session || AnimeAsked() is not { } ask) { ++_animeLineVersion; _animeAsked = null; _animeOn = null; if (again) _animeSeasons = []; AwaitSeasonList(false); DrawAnimeLine(); return; }
        var same = _animeAsked is { } last && last.Ask.Season == ask.Season && last.Ask.Episode == ask.Episode;
        if (same && !again && DateTimeOffset.UtcNow - _animeAsked!.Value.At < AnimeFresh) { DrawAnimeLine(); return; }
        if (again) _animeSeasons = [];
        var known = _animeSeasons; var season = (ask.Season, ask.Episode);
        if (!same)
        {
            // Another season, its answer had before: at once, asked again behind when it is no longer fresh.
            if (known.TryGetValue(season, out var kept))
            {
                ++_animeLineVersion; _animeAsked = (ask, kept.At); _animeOn = kept.On; AwaitSeasonList(false); DrawAnimeLine();
                if (DateTimeOffset.UtcNow - kept.At < AnimeFresh) return;
            }
            // Else nothing of the season before: beside this one's counter, it would lie. Its room is kept until the answer.
            else { _animeOn = null; AwaitSeasonList(true); DrawAnimeLine(); }
        }
        // Only now: the page drawn again while the answer is on its way still wants that answer.
        var version = ++_animeLineVersion;
        _animeAsked = (ask, DateTimeOffset.UtcNow);
        try
        {
            var on = await session.Client.AnimeOnTitleAsync(ask.Item.Id, ask.Season, ask.Episode, session.Lifetime);
            if (version != _animeLineVersion || !ReferenceEquals(session, Shell.Session)) return;
            if (on is not null) known[season] = (on, DateTimeOffset.UtcNow);
            var first = !_seasonList.IsVisible; _animeOn = on; AwaitSeasonList(false); DrawAnimeLine();
            if (first && _seasonList.IsVisible) FadeIn(_seasonList);
        }
        // The page says nothing of a list it could not read: the list's own state is in Réglages and « My list ».
        catch (Exception ex) when (Errors.Expected(ex)) { if (version == _animeLineVersion) { _animeAsked = null; AwaitSeasonList(false); } }
    }
    /// <summary>The list of the season before gone, its room kept while this one's is on its way: nothing beside it moves.</summary>
    private void AwaitSeasonList(bool awaited)
    {
        if (!awaited) { SeasonBar.SetAwaited(_seasonList, 0); return; }
        if (_seasonList.IsVisible) SeasonBar.SetAwaited(_seasonList, _seasonList.DesiredSize.Width);
        _seasonList.IsVisible = false;
    }
    private static void FadeIn(Control control)
    {
        if (MacMotion.Reduced) return;
        control.Transitions = null; control.Opacity = 0;
        control.Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Motion.Normal) }];
        Dispatcher.UIThread.Post(() => control.Opacity = 1, DispatcherPriority.Render);
    }

    private void DrawAnimeLine()
    {
        var on = _animeAsked is null ? null : _animeOn;
        var asked = _animeAsked?.Ask;
        var season = asked?.Season is { } number && EpisodePages.SeasonCount(_allEpisodes, number) is var (seen, total) ? MyList.SeasonLine(on, number, seen, total) : null;
        var shown = asked is { Season: null } && on is not null && (on.State == AnimeOnTitle.Unsure || on.State == AnimeOnTitle.None && on.Chosen || on.State == AnimeOnTitle.Linked && on.Main is not null);
        // Its menu open over it: drawn once that one closes, the menu keeps its place.
        if ((shown || season is not null) && AnimeMenu.IsOpen) { _animeLate = true; return; }
        _animeLate = false; _animeAnchor = null;
        DrawSeasonList(season, on, asked);
        if (!shown) { if (_animeLine is { IsVisible: true } gone) { gone.IsVisible = false; PlaceAnimeLine(); } return; }
        var ask = _animeAsked!.Value.Ask;
        var line = _animeLine ??= new StackPanel();
        var held = AnimeUi.Held(line);
        line.Children.Clear(); line.IsVisible = true;
        line.Children.Add(AsideRule());
        line.Children.Add(Ui.Row(8, SiteMark.Row(Shell.AnimeLists!.Connected.Select(x => x.Site), 16), AsideLabel(AnimeText.LineHeading)));
        ((StackPanel)line.Children[1]).Children[1].VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        line.Children.Add(row);
        void Closed() { if (_animeLate) DrawAnimeLine(); }
        if (on!.State != AnimeOnTitle.Linked)
        {
            var unsure = on.State == AnimeOnTitle.Unsure;
            var choose = AnimeUi.Button("", null, AnimeText.Choose, "choose", () => { AnimeMenu.Choose(Shell, _animeAnchor!, ask, on, Closed); return Task.CompletedTask; }, AnimeText.Which(ask.Season));
            choose.Padding = new Thickness(16, 8, 16, 8); _animeAnchor = choose;
            row.Children.Add(AnimeUi.Docked(choose, Dock.Right));
            if (unsure) row.Children.Add(AnimeUi.Docked(new Icon("warning", 16) { Foreground = Ui.Warning, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) }, Dock.Left));
            row.Children.Add(new TextBlock { Text = unsure ? AnimeText.Unsure : AnimeText.NotLinked, FontSize = 13, Foreground = Ui.TextSecondary, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        }
        else
        {
            var main = on.Main!; var said = MyList.Line(main);
            if (main.Entry is null)
            {
                var (anilist, mal) = AnimeEditing.Ids(main.Title);
                var add = AnimeUi.Button("", "plus", AnimeText.Add, "add", () => Shell.ChangeAnimeAsync((client, ct) => client.AnimeChangeAsync(anilist, mal, on.Key, AnimeStatus.Planning, ct: ct)), main.Title.Name);
                add.Padding = new Thickness(16, 8, 16, 8); add.Margin = new Thickness(8, 0, 0, 0);
                row.Children.Add(AnimeUi.Docked(add, Dock.Right));
            }
            var cut = main.Entry is null ? -1 : said.IndexOf(" · ", StringComparison.Ordinal);
            var words = new TextBlock { FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Inlines = [new Run(cut < 0 ? said : said[..cut]) { FontWeight = main.Entry is null ? FontWeight.Normal : FontWeight.SemiBold, Foreground = main.Entry is null ? Ui.TextSecondary : Ui.Ink }] };
            if (cut >= 0) words.Inlines.Add(new Run("  ·  " + said[(cut + 3)..].Replace(" · ", "  ·  ")) { FontWeight = FontWeight.Normal, Foreground = Ui.TextSecondary });
            var open = new Button
            {
                Padding = new Thickness(16, 8, 16, 8), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new DockPanel { Children = { AnimeUi.Docked(new Icon("down", 12) { Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) }, Dock.Right), words } }
            };
            AutomationProperties.SetName(open, MyList.Tab + " · " + said); AutomationProperties.SetAutomationId(open, "line");
            open.Click += (_, _) => AnimeMenu.Open(Shell, open, new(main.Title, main.Entry, main.Format), null, on, ask, Closed);
            row.Children.Add(open); _animeAnchor = open;
        }
        PlaceAnimeLine();
        AnimeUi.Hold(line, held);
    }

    /// <summary>
    /// On a series, beside the counter of the season shown (<see cref="SeasonBar"/>): « Completed · ★ 9 », without a box.
    /// What it says and when is <see cref="MyList.SeasonLine"/>'s; VoiceOver hears all of it, however little is written.
    /// </summary>
    private void DrawSeasonList(AnimeSeasonLine? line, AnimeOnTitle? on, AnimeAsk? ask)
    {
        if (line is null || on is null || ask is null) { _seasonList.Children.Clear(); _seasonList.IsVisible = false; return; }
        var held = AnimeUi.Held(_seasonList);
        Control sign = line.Kind == AnimeSeasonKind.Unsure ? new Icon("warning", 16) { Foreground = Ui.Warning, VerticalAlignment = VerticalAlignment.Center } : SiteMark.Row(Shell.AnimeLists!.Connected.Select(x => x.Site), 16);
        sign.Margin = new Thickness(0, 0, 8, 0);
        var words = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Inlines = [new Run(line.Lead) { FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink }] };
        if (line.Rest.Length > 0) words.Inlines.Add(new Run("  ·  " + line.Rest.Replace(" · ", "  ·  ")));
        var row = new DockPanel { Children = { AnimeUi.Docked(sign, Dock.Left) } };
        if (line.Kind != AnimeSeasonKind.Add) row.Children.Add(AnimeUi.Docked(new Icon("down", 11) { Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) }, Dock.Right));
        row.Children.Add(words);
        var button = new Button { Classes = { "seasonlist" }, Content = row };
        AutomationProperties.SetName(button, line.Said); AutomationProperties.SetAutomationId(button, line.Kind switch { AnimeSeasonKind.Entry => "line", AnimeSeasonKind.Add => "add", _ => "choose" });
        // The anime it would add; else its own words, only where they are cut short.
        if (line.Kind == AnimeSeasonKind.Add) ToolTip.SetTip(button, on.Main!.Title.Name);
        else button.SizeChanged += (_, _) => ToolTip.SetTip(button, _seasonBar.ListCut ? line.Whole : null);
        // Its wash stays while its menu is open.
        void Open(Action show) { button.Classes.Add("held"); show(); }
        void Closed() { button.Classes.Remove("held"); if (_animeLate) DrawAnimeLine(); }
        var adding = false;
        button.Click += async (_, _) =>
        {
            if (line.Kind == AnimeSeasonKind.Entry && on.Main is { } main) Open(() => AnimeMenu.Open(Shell, button, new(main.Title, main.Entry, main.Format), null, on, ask, Closed));
            else if (line.Kind != AnimeSeasonKind.Add) Open(() => AnimeMenu.Choose(Shell, button, ask, on, Closed));
            else if (!adding)
            {
                adding = true;
                try { var (anilist, mal) = AnimeEditing.Ids(on.Main!.Title); await Shell.ChangeAnimeAsync((client, ct) => client.AnimeChangeAsync(anilist, mal, on.Key, AnimeStatus.Planning, ct: ct)); }
                finally { adding = false; }
            }
        };
        _seasonList.Children.Clear(); _seasonList.Children.Add(button); _seasonList.IsVisible = true; _animeAnchor = button;
        AnimeUi.Hold(_seasonList, held);
    }

    /// <summary>Where a film's line sits, for the page and its width.</summary>
    private void PlaceAnimeLine()
    {
        if (_animeLine is not { } line) return;
        Panel parent = _column ? _aside : _top;
        if (!ReferenceEquals(line.Parent, parent) || parent == _aside && _aside.Children[^1] != line)
        {
            (line.Parent as Panel)?.Children.Remove(line);
            if (parent == _top && _line is { } actions && _top.Children.IndexOf(actions) is >= 0 and var at) _top.Children.Insert(at, line); else parent.Children.Add(line);
        }
        line.Width = parent == _top ? 380 : double.NaN;
        line.HorizontalAlignment = parent == _aside ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        line.VerticalAlignment = VerticalAlignment.Top;
        // Its rule only under something of the same column.
        line.Children[0].IsVisible = parent == _aside;
        line.Children[1].Margin = new Thickness(0, parent == _top ? 16 : 0, 0, 0);
    }

    /// <summary>The chooser on a season Mira could not tell (a notice, Réglages): on the line, else on Lecture.</summary>
    public void ChooseAnime(int? season, int episode) => Dispatcher.UIThread.Post(() =>
    {
        if (Shell.Current != this) return;
        var anchor = _animeAnchor is { IsEffectivelyVisible: true } line ? line : _play;
        if (anchor is not null) AnimeMenu.Choose(Shell, anchor, new(_item, season, episode), null, () => { if (_animeLate) DrawAnimeLine(); });
    }, DispatcherPriority.Loaded);
}
