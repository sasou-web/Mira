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
/// shown; a click opens the menu that changes it. In a film's right column under « Your copy »; at the same place on a
/// series' wide page; above the buttons on a narrower one. Only on an anime: the server says so.
/// </summary>
public sealed partial class DetailPage
{
    /// <summary>From here a series' page keeps the right column for the line, its name and its summary as wide as before.</summary>
    private const double SeriesListWidth = 1440;
    private StackPanel? _animeLine;
    private Control? _animeAnchor;
    private (AnimeAsk Ask, DateTimeOffset At)? _animeAsked;
    private AnimeOnTitle? _animeOn;
    private int _animeLineVersion;
    private bool _animeLate;
    private bool AnimeAside => _animeLine is { IsVisible: true } && !Film && _header.Bounds.Width >= SeriesListWidth;
    /// <summary>For the self-check: what the line says, null without one, and its menu opened.</summary>
    public string? AnimeLineShown => _animeLine is { IsVisible: true } && _animeAnchor is { } anchor ? AutomationProperties.GetName(anchor) : null;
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
        if (!Shell.AnimeConnected || Shell.Session is not { } session || AnimeAsked() is not { } ask) { ++_animeLineVersion; _animeAsked = null; _animeOn = null; DrawAnimeLine(); return; }
        if (!again && _animeAsked is { } last && last.Ask.Season == ask.Season && last.Ask.Episode == ask.Episode && DateTimeOffset.UtcNow - last.At < TimeSpan.FromSeconds(30)) { DrawAnimeLine(); return; }
        // Only now: the page drawn again while the answer is on its way still wants that answer.
        var version = ++_animeLineVersion;
        _animeAsked = (ask, DateTimeOffset.UtcNow);
        try
        {
            var on = await session.Client.AnimeOnTitleAsync(ask.Item.Id, ask.Season, ask.Episode, session.Lifetime);
            if (version != _animeLineVersion || !ReferenceEquals(session, Shell.Session)) return;
            _animeOn = on; DrawAnimeLine();
        }
        // The page says nothing of a list it could not read: the list's own state is in Réglages and « My list ».
        catch (Exception ex) when (Errors.Expected(ex)) { if (version == _animeLineVersion) _animeAsked = null; }
    }

    private void DrawAnimeLine()
    {
        var on = _animeAsked is null ? null : _animeOn;
        var shown = on is not null && (on.State == AnimeOnTitle.Unsure || on.State == AnimeOnTitle.None && on.Chosen || on.State == AnimeOnTitle.Linked && on.Main is not null);
        // Its menu open over it: drawn once that one closes, the menu keeps its place.
        if (shown && AnimeMenu.IsOpen) { _animeLate = true; return; }
        _animeLate = false;
        if (!shown) { _animeAnchor = null; if (_animeLine is { IsVisible: true } gone) { gone.IsVisible = false; PlaceAnimeLine(); } return; }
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

    /// <summary>Where the line sits, for the page and its width; the words of a wide series' page leave it its column.</summary>
    private void PlaceAnimeLine()
    {
        if (_animeLine is not { } line) return;
        var aside = AnimeAside;
        Panel parent = Film && _column ? _aside : aside ? _header : _top;
        if (!ReferenceEquals(line.Parent, parent) || parent == _aside && _aside.Children[^1] != line)
        {
            (line.Parent as Panel)?.Children.Remove(line);
            if (parent == _top && _line is { } actions && _top.Children.IndexOf(actions) is >= 0 and var at) _top.Children.Insert(at, line); else parent.Children.Add(line);
        }
        line.Width = parent == _top ? 380 : aside ? FilmFront.AsideWidth : double.NaN;
        line.HorizontalAlignment = parent == _aside ? HorizontalAlignment.Stretch : aside ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        line.VerticalAlignment = aside ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        line.Margin = aside ? new Thickness(0, 0, FilmFront.AsideMargin, _top.Margin.Bottom) : default;
        line.Effect = aside ? Ui.ShadowText : null;
        // Its rule only under something of the same column.
        line.Children[0].IsVisible = parent == _aside;
        line.Children[1].Margin = new Thickness(0, parent == _top ? 16 : 0, 0, 0);
        if (!Film)
        {
            var right = aside ? FilmFront.AsideMargin + FilmFront.AsideWidth + 40 : 56;
            if (_top.Margin.Right != right) _top.Margin = new Thickness(_top.Margin.Left, _top.Margin.Top, right, _top.Margin.Bottom);
        }
    }

    /// <summary>The chooser on a season Mira could not tell (a notice, Réglages): on the line, else on Lecture.</summary>
    public void ChooseAnime(int? season, int episode) => Dispatcher.UIThread.Post(() =>
    {
        if (Shell.Current != this) return;
        var anchor = _animeAnchor is { IsEffectivelyVisible: true } line ? line : _play;
        if (anchor is not null) AnimeMenu.Choose(Shell, anchor, new(_item, season, episode), null, () => { if (_animeLate) DrawAnimeLine(); });
    }, DispatcherPriority.Loaded);
}
