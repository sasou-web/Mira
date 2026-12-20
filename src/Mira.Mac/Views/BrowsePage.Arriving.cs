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
/// there; maquette D « Dans la grille, une pression », ogsas, 2026-12-19): one press plays it while it comes. Only the
/// accounts that see Downloads see these cards (before Jellyfin has the title its age rating is unknown).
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

    /// <summary>The grid's titles with those still coming first.</summary>
    private IEnumerable<MediaItem> WithArriving(IEnumerable<MediaItem> titles) => ShowsArriving && Shell.CanPlayDownloads && _arriving.Count > 0 ? [.. _arriving, .. titles] : titles;

    /// <summary>« 42 titles · 1 arriving »: the count line says the cards that aren't Jellyfin's.</summary>
    private string ArrivingCount => _items.Count(x => x.Arriving is not null) is var shown and > 0 ? L($" · {shown} en route", $" · {shown} arriving") : "";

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

    private async Task ReadArrivingAsync()
    {
        if (_arrivingReading || Shell.Session is not { } session) return;
        _arrivingReading = true;
        try
        {
            List<MediaItem> coming = [];
            RelayAgent? agent = null;
            if (await session.Client.CanDownloadAsync(session.Lifetime) == true)
            {
                var status = await session.Client.TorLinkStatusAsync(session.Lifetime);
                agent = status.Agent;
                var series = _kind == BrowseKind.Series;
                foreach (var download in status.Downloads)
                {
                    if (!DownloadPlays.Playable(download) || DownloadPlays.Of(download) is not { } play || play.Series != series) continue;
                    coming.Add(new MediaItem { Id = "arriving-" + download.Id, Name = play.Title, Type = series ? "Series" : "Movie", ProductionYear = play.Year, Arriving = download });
                }
            }
            if (!ReferenceEquals(session, Shell.Session)) return;
            _arrivingRead = DateTime.UtcNow;
            if (agent is not null) Shell.LiveAgent = agent;
            var before = Shape(_arriving);
            _arriving = coming;
            // Only when what the cards show changed: never a grid drawn again for nothing every 20 s.
            if (Shape(coming) != before || _items.Any(x => x.Arriving is not null) != (coming.Count > 0 && Shell.CanPlayDownloads)) Redraw(session);
        }
        catch (Exception ex) when (Errors.Expected(ex)) { }
        finally { _arrivingReading = false; }
        static string Shape(List<MediaItem> items) => string.Join(',', items.Select(x => $"{x.Id}:{x.Arriving!.Status}:{x.Arriving.Progress}:{x.Arriving.Speed > 0}"));
    }

    /// <summary>The grid again with the cards still coming as they are now (the library's titles as they were).</summary>
    private void Redraw(Session session)
    {
        if (_loading) return;
        var titles = _items.Where(x => x.Arriving is null).ToList();
        _items.Clear(); _items.AddRange(WithArriving(titles));
        _grid.Show(_items, GridKind, Poster(session));
        Count();
        if (_items.Count > 0) _empty.Hide();
    }
}
