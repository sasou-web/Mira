using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

// The one line over a series' episodes, as on Windows (« Droit aux épisodes », ogsas, 2026-12-24,
// /mnt/project-files/fiche-anime/): the seasons, then an anime's list (DetailPage.AnimeLists.cs), the season's counter and
// its « ⋮ », which holds its sync (DetailPage.SeasonSync.cs) and its subtitles (DetailPage.SeasonSubtitles.cs): they had a
// button each on a line of their own.
public sealed partial class DetailPage
{
    private readonly SeasonBar _seasonBar = new();
    /// <summary>« ⋮ » of the season shown, its dots in line with the tiles' edge.</summary>
    private readonly Button _seasonMore = new() { Classes = { "icon" }, IsVisible = false, Margin = new Thickness(-8, 0, -11, 0), VerticalAlignment = VerticalAlignment.Center, Content = new Grid { Children = { new Icon("more", 18) } } };
    private const double SeasonMoreWidth = 40 - 8 - 11;
    private static string SeasonMoreName => L("Plus d’actions sur la saison", "More for this season");
    /// <summary>What this account may do to the season shown: add subtitles, sync them; known once Jellyfin said so.</summary>
    private (int Season, bool Subtitles, bool Sync, bool Known) _seasonTools;
    private static (JellyfinClient Client, Task<bool?> Allowed)? _subtitleRight;

    /// <summary>The season the page shows and the library has some of; none on « Extras » or one it lacks.</summary>
    private EpisodePage? SeasonOnPage => _item.Type == "Series" && (_seasons.SelectedItem as ComboBoxItem)?.Tag is EpisodePage { Absent: false } page && _allEpisodes.Any(x => EpisodePages.Season(x) == page.Season) ? page : null;

    /// <summary>Once, with the page: in the order of the screen, which is the keyboard's.</summary>
    private void BuildSeasonBar()
    {
        _seasons.IsVisible = false; _episodeHeading.IsVisible = false;
        SeasonBar.SetPart(_seasonList, SeasonBar.Place.List); SeasonBar.SetPart(_seasonComing, SeasonBar.Place.Kept); SeasonBar.SetPart(_seasonMark, SeasonBar.Place.Kept); SeasonBar.SetPart(_seasonMore, SeasonBar.Place.Kept);
        _seasonBar.Children.AddRange([_seasons, _episodeHeading, Strip, _seasonList, _seasonComing, _seasonMark, _seasonMore]);
        ToolTip.SetTip(_seasonMore, SeasonMoreName); AutomationProperties.SetName(_seasonMore, SeasonMoreName);
        _seasonMore.Click += (_, _) => OpenSeasonMenu();
        // As on Windows: Tab stops on the seasons once, ← and → go from one to the next, ↓ to the episodes under them.
        KeyboardNavigation.SetTabNavigation(_pills, KeyboardNavigationMode.Once);
        _seasonBar.KeyDown += (_, e) => { if (!e.Handled && e.KeyModifiers == KeyModifiers.None && !Shell.InCouchMode && SeasonKey(e.Key)) e.Handled = true; };
    }
    private bool SeasonKey(Key key)
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        var pills = _pills.Children.OfType<Button>().ToList(); var at = focused is Button pill ? pills.IndexOf(pill) : -1;
        if (key is Key.Left or Key.Right)
        {
            if (at < 0) return false;
            if (pills.ElementAtOrDefault(at + (key == Key.Right ? 1 : -1)) is { } beside) { beside.Focus(NavigationMethod.Directional); beside.BringIntoView(); }
            return true;
        }
        if (key != Key.Down || focused is null) return false;
        // From the seasons, the first episode; from the other end of the line, the last of the first row, under it.
        var tiles = _tileGrid?.Children.Select(x => x.FindDescendantOfType<Button>(includeSelf: true)).OfType<Button>().Where(x => x.IsEffectivelyVisible && x.IsEffectivelyEnabled).ToList() ?? [];
        if (tiles.Take(at >= 0 ? 1 : EpisodeTiles.Columns(_episodes.Bounds.Width)).LastOrDefault() is not { } tile) return false;
        tile.Focus(NavigationMethod.Directional);
        return true;
    }

    /// <summary>« Extras », a season the library lacks, its episodes on their way: nothing of a season at the right of its line.</summary>
    private void HideSeasonTools()
    {
        _seasonTools = default; _seasonMark.IsVisible = _seasonMore.IsVisible = false;
        SeasonBar.SetAwaited(_seasonMore, 0);
    }

    /// <summary>
    /// What the season's « ⋮ » offers, on a season the library has: its subtitles once Jellyfin says this account may add
    /// some, its sync once this server's extension is there.
    /// </summary>
    private async Task ShowSeasonToolsAsync(EpisodePage? page)
    {
        if (page is not { Absent: false }) { HideSeasonTools(); return; }
        if (_seasonTools.Season != page.Season || !_seasonTools.Known) _seasonTools = (page.Season, false, false, false);
        ShowSeasonMore();
        if (Shell.Session is not { } session || !SeasonEpisodes(page.Season).Any()) { Know(false, false); return; }
        if (_subtitleRight is not { } known || known.Client != session.Client) _subtitleRight = (session.Client, session.Client.CanManageSubtitlesAsync(session.Lifetime));
        bool? allowed;
        try { allowed = await _subtitleRight.Value.Allowed; }
        catch (Exception ex) when (Errors.Expected(ex)) { _subtitleRight = null; if (session == Shell.Session) Know(false, false); return; }
        if (session != Shell.Session) return;
        if (allowed == false) { Know(false, false); return; }
        var sync = await SyncOfferedAsync(session);
        if (session == Shell.Session) Know(true, sync);

        void Know(bool subtitles, bool sync)
        {
            if (SeasonOnPage?.Season != page.Season) return;
            _seasonTools = (page.Season, subtitles, sync, true); ShowSeasonMore();
        }
    }

    /// <summary>
    /// « ⋮ » with something in it. Its room is kept while Mira does not know yet, for the counter and the list not to move;
    /// with nothing, it goes, and the season's size is in the counter's bubble.
    /// </summary>
    private void ShowSeasonMore()
    {
        if (ComingOnPage is not null) { _seasonMore.IsVisible = true; SeasonBar.SetAwaited(_seasonMore, 0); ShowSeasonSyncProgress(); return; }
        var page = SeasonOnPage;
        var tools = page is not null && _seasonTools.Season == page.Season ? _seasonTools : default;
        _seasonMore.IsVisible = page is not null && (tools.Subtitles || tools.Sync || _coming.ContainsKey(page.Season));
        SeasonBar.SetAwaited(_seasonMore, page is not null && !tools.Known ? SeasonMoreWidth : 0);
        if (_seasonMark.IsVisible)
            ToolTip.SetTip(_seasonMark, AutomationProperties.GetName(_seasonMark) + (page is not null && tools.Known && !_seasonMore.IsVisible && EpisodeTiles.SeasonSize(_allEpisodes, page, _episodeSizes) is { } size ? "  ·  " + size : ""));
        ShowSeasonSyncProgress();
    }

    private ContextMenu? _seasonMenu;
    private void OpenSeasonMenu()
    {
        if (SeasonMenu() is not { } menu) return;
        _seasonMenu = menu;
        _seasonMore.Classes.Add("held"); menu.Closed += (_, _) => _seasonMore.Classes.Remove("held");
        Ui.OpenUnder(menu, _seasonMore, fromEnd: true);
    }
    /// <summary>What it is about, its sync, its subtitles; null with neither.</summary>
    private ContextMenu? SeasonMenu()
    {
        var menu = new ContextMenu();
        if (ComingOnPage is { } coming) { menu.Items.Add(Ui.MenuHeading(coming.Facts)); AddComingActions(menu, coming); return menu; }
        if (SeasonOnPage is not { } page || _seasonTools.Season != page.Season) return null;
        menu.Items.Add(Ui.MenuHeading(EpisodeTiles.SeasonFacts(_allEpisodes, page, _episodeSizes)));
        // Once the menu is closed and the keyboard back on its button, or it would take it from the window opened meanwhile.
        static Action After(Func<Task> act) => () => Dispatcher.UIThread.Post(() => _ = act(), DispatcherPriority.Background);
        if (_seasonTools.Sync) menu.Items.Add(Ui.Entry(SeasonSubtitleSync.Heading(page.Season), "wave", After(OpenSeasonSyncAsync)));
        if (_seasonTools.Subtitles) menu.Items.Add(Ui.Entry(SeasonSubtitles.ButtonName(page.Season), "subtitles", After(PickSeasonSubtitlesAsync)));
        // Some of its episodes are still coming.
        if (_coming.GetValueOrDefault(page.Season) is { } others) { if (menu.Items.Count > 1) menu.Items.Add(new Separator()); AddComingActions(menu, others); }
        return menu.Items.Count < 2 ? null : menu;
    }

    /// <summary>For the self-check: the line and its parts, and what the season's « ⋮ » holds.</summary>
    internal (SeasonBar Bar, SeasonStrip Seasons, TextBlock Title, Control List, Button Counter, Button More) SeasonLineForCheck => (_seasonBar, Strip, _episodeHeading, _seasonList, _seasonMark, _seasonMore);
    internal void CloseSeasonMenuForCheck() => _seasonMenu?.Close();
    internal IReadOnlyDictionary<string, long>? SizesForCheck => _episodeSizes;
    /// <summary>For the self-check: what this account may do is asked again.</summary>
    internal static void ForgetRightsForCheck() { _subtitleRight = null; _syncExtension = null; }
    internal IReadOnlyList<string> SeasonMenuForCheck => SeasonMenu()?.Items.OfType<Control>().Select(x => x is MenuItem item ? item.Header as string ?? "" : AutomationProperties.GetName(x) ?? "").ToList() ?? [];
}
