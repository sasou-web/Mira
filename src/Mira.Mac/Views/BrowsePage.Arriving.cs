using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// The titles still downloading to the server PC, first in Films or Séries as on Windows (MainWindow.DownloadPlay.cs
/// there; maquette D « Dans la grille, une pression », ogsas, 2026-12-19): a film plays while it comes in one press; seasons
/// and episodes are in their series, one card each, which opens its page (« Dans les pastilles », ogsas, 2026-12-24:
/// <see cref="ArrivingShows"/>). Only the accounts that see Downloads see these cards (before Jellyfin has the title its age
/// rating is unknown).
/// </summary>
public sealed partial class BrowsePage
{
    private List<MediaItem> _arriving = [];
    private DispatcherTimer? _arrivingTimer;
    private DateTime _arrivingRead = DateTime.MinValue;
    private bool _arrivingReading;

    /// <summary>Films and Séries as they open, without a filter, a person or a search: where the cards of titles still coming go.</summary>
    private bool ShowsArriving => _kind is BrowseKind.Movies or BrowseKind.Series && _person is null && _saga is null && _studio is null && !_collections
        && (_search.Text ?? "").Trim().Length == 0 && !_favoritesOnly && FilterCount == 0;

    /// <summary>The grid's titles with those still coming: the films first; the series, each once, with what comes for it.</summary>
    private IEnumerable<MediaItem> WithArriving(IEnumerable<MediaItem> titles) => !ShowsArriving ? titles
        : _kind == BrowseKind.Series ? Shell.Arrivals.Shows is { Count: > 0 } shows ? ArrivingShows.Place([.. titles], shows, Query.Sort is "" or "recent") : titles
        : Shell.CanPlayDownloads && _arriving.Count > 0 ? [.. _arriving, .. titles] : titles;

    /// <summary>The next page's titles, those of a series still coming saying it too.</summary>
    private List<MediaItem> WithComing(List<MediaItem> titles) => _kind == BrowseKind.Series && ShowsArriving ? ArrivingShows.Place(titles, [.. Shell.Arrivals.Shows.Where(x => x.Series is not null)], false) : titles;

    /// <summary>« 42 titles · 1 arriving », « 21 titles · 2 seasons arriving »: the count line says what isn't Jellyfin's yet.</summary>
    private string ArrivingCount => _kind == BrowseKind.Series && ShowsArriving ? ArrivingShows.CountLine(Shell.Arrivals.Shows)
        : _items.Count(x => x.Arriving is not null) is var shown and > 0 ? L($" · {shown} en route", $" · {shown} arriving") : "";

    /// <summary>A card still coming: one press plays it (a pack asks which episode first); its menu, Play or see it in Downloads.</summary>
    private Control ArrivingCard(MediaItem item, RelayDownload download)
    {
        Button? card = null;
        var play = DownloadPlays.Of(download);
        var session = Shell.Session;
        // Its poster, found on TMDB by the extension from its name and year (ogsas, 2026-12-20); its type stays when there is none.
        async Task<Bitmap?> Poster() => session is not null && play is not null && await DownloadPosters.FileAsync(session.Client, play) is { } file ? await session.Images.TmdbAsync(file, CardGrid.Pixels) : null;
        card = Cards.Poster(item, null, x => { _ = Shell.PlayDownloadAsync(download, card!); }, x => Shell.ArrivingMenu(download, card!), CardGrid.Pixels,
            line: play is not null ? DownloadPlays.Under(download, play) : null, artwork: Poster);
        return card;
    }

    /// <summary>A series the library doesn't have yet: its card opens its page, with TMDB's poster.</summary>
    private Control UnseenCard(MediaItem item, ArrivingShow show)
    {
        var session = Shell.Session;
        async Task<Bitmap?> Poster() => session is not null && await DownloadPosters.FileAsync(session.Client, show.Parts[0].Play) is { } file ? await session.Images.TmdbAsync(file, CardGrid.Pixels) : null;
        return Cards.Poster(item, null, OpenFound, Shell.Menu, CardGrid.Pixels, artwork: Poster);
    }

    /// <summary>The downloads read again when Films or Séries shows (at most every 20 s), then every 20 s while it does.</summary>
    private void WatchArriving()
    {
        if (!ShowsArriving) { _arrivingTimer?.Stop(); return; }
        if (_arrivingTimer is null)
        {
            _arrivingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            _arrivingTimer.Tick += (_, _) =>
            {
                if (!ShowsArriving || !ReferenceEquals(Shell.Current, this) || !this.IsAttachedToVisualTree()) { _arrivingTimer.Stop(); return; }
                _ = ReadArrivingAsync();
            };
        }
        _arrivingTimer.Start();
        if (DateTime.UtcNow - _arrivingRead >= _arrivingTimer.Interval) _ = ReadArrivingAsync();
    }

    internal Task ArrivingForCheck() => ReadArrivingAsync();
    private async Task ReadArrivingAsync()
    {
        if (_arrivingReading || Shell.Session is not { } session) return;
        _arrivingReading = true;
        try
        {
            if (await session.Client.CanDownloadAsync(session.Lifetime) != true)
            {
                if (!ReferenceEquals(session, Shell.Session)) return;
                var had = _arriving.Count + Shell.Arrivals.Shows.Count > 0; _arriving = []; Shell.Arrivals.Clear(); _arrivingRead = DateTime.UtcNow;
                if (had) Redraw(session);
                return;
            }
            var status = await session.Client.TorLinkStatusAsync(session.Lifetime);
            if (!ReferenceEquals(session, Shell.Session)) return;
            _arrivingRead = DateTime.UtcNow;
            if (_kind == BrowseKind.Series)
            {
                await Shell.Arrivals.ReadAsync(session.Client, status, session.Lifetime);
                if (!ReferenceEquals(session, Shell.Session)) return;
                RedrawIfChanged();
                // A name no title of the library has: TMDB says which series it is, or that it is a new one.
                if (await Shell.Arrivals.NameAsync(session.Client, session.Lifetime) && ReferenceEquals(session, Shell.Session)) RedrawIfChanged();
                return;
            }
            _arriving = [.. from download in status.Downloads
                            where DownloadPlays.Playable(download)
                            let play = DownloadPlays.Of(download)
                            where play is { Series: false }
                            select new MediaItem { Id = "arriving-" + download.Id, Name = play.Title, Type = "Movie", ProductionYear = play.Year, Arriving = download }];
            RedrawIfChanged();
        }
        catch (Exception ex) when (Errors.Expected(ex)) { }
        finally { _arrivingReading = false; }
        // Only when what the cards show changed: never a grid drawn again for nothing every 20 s.
        void RedrawIfChanged()
        {
            static string Shape(IEnumerable<MediaItem> items) => string.Join(',', items.Where(x => x.Arriving is not null || x.Coming is not null)
                .Select(x => x.Coming is { } show ? $"{x.Id}:{x.Name}:{show.Pill}:{show.Percent}:{show.Line}" : $"{x.Id}:{x.Arriving!.Status}:{x.Arriving.Progress}:{x.Arriving.Speed > 0}"));
            if (Shape(_items) != Shape(WithArriving(OwnTitles()))) Redraw(session);
        }
    }
    /// <summary>The titles shown that are Jellyfin's.</summary>
    private List<MediaItem> OwnTitles() => [.. _shelving.Items];

    /// <summary>The grid again with the cards still coming as they are now (the library's titles as they were).</summary>
    private void Redraw(Session session)
    {
        if (_loading) return;
        var titles = WithArriving(OwnTitles()).ToList();
        _items.Clear(); _items.AddRange(titles);
        _grid.Show(_items, GridKind, Poster(session));
        Count();
        // The last title still coming gone (cancelled, sorted elsewhere): the page is empty again, and says so.
        if (_items.Count > 0) _empty.Hide(); else if (!_shelving.Silent) ShowEmpty(_search.Text?.Trim() ?? "");
    }
}
