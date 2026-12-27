using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// A title still downloading to the server PC, played while it comes (maquette D « Dans la grille, une pression », chosen by
/// ogsas on 2026-12-19): its card first in Films or Séries, a « Play » on its row in Downloads. One press plays it as
/// « Watch now » does (the curtain, then the player with what has arrived on its bar): the PC of Jellyfin hands it from
/// TorLink to qBittorrent in order (<see cref="LiveAgent"/>, <see cref="LiveWork.Download"/>). Only the accounts that see
/// Downloads see these cards: before Jellyfin has the title its age rating is unknown. Seasons and episodes go into their
/// series, one card each, which opens its page (« Dans les pastilles », ogsas, 2026-12-24: <see cref="ArrivingShows"/>,
/// MainWindow.ArrivingSeasons.cs).
/// </summary>
public partial class MainWindow
{
    /// <summary>The server PC's downloads as the relay last said, for the library's cards; when it said it.</summary>
    private List<RelayDownload> _arriving = [];
    /// <summary>The series they are of, for Séries and for each one's page.</summary>
    private readonly ArrivingReader _arrivals = new();
    /// <summary>What was read is this account's: another one, on the same PC, may not see the downloads.</summary>
    private bool ArrivingIsOurs => _arrivingClient is not null && ReferenceEquals(_arrivingClient, _client);
    private DateTime _arrivingRead = DateTime.MinValue;
    private bool _arrivingReading;
    private JellyfinClient? _arrivingClient;
    private readonly DispatcherTimer _arrivingTimer = new() { Interval = TimeSpan.FromSeconds(20) };
    private Popup? _episodePopup;

    /// <summary>« Play » on a download still coming: an agent on the PC of Jellyfin that hands one over (this PC's, or through the relay).</summary>
    /// <summary>For the captures: « Play » and « Watch now » shown in the demo, as beside a server PC that plays.</summary>
    private bool _playsForCheck = false;
    private bool CanPlayDownloads => _playsForCheck || !_demo && OwnClient is { } own && (LiveAgentHere || own.ServerAgent is { Online: true, Live: true, Handover: true });

    /// <summary>TorLink's downloads and qBittorrent's, one line each: a download handed over to qBittorrent is its line only.</summary>
    private async Task<List<RelayDownload>> AllDownloadsAsync(CancellationToken ct)
    {
        var torlink = await RemoteDownloadsAsync(ct);
        var qbittorrent = await QBittorrentDownloadsAsync(ct);
        var theirs = qbittorrent.Select(x => x.Id).ToHashSet();
        var (state, own) = (_torlinkState, torlink.Where(x => !theirs.Contains(x.Id)).ToList());
        return [.. await Task.Run(() => _torlinkEpisodes.Add(state, own), ct), .. qbittorrent];
    }
    /// <summary>The episodes of the seasons in TorLink: « Which episode? » offers those, not a guess.</summary>
    private readonly ListedEpisodes _torlinkEpisodes = new();

    // ───────── the library's cards

    /// <summary>Films and Séries as they open, without a filter, a person or a search: where the cards of titles still coming go.</summary>
    private bool ShowsArriving => _catalog.View is "Movie" or "Series" && _catalog.Person is null && _catalog.Studio is null && _catalog.Saga is null
        && SearchBox.Text.Trim().Length == 0 && !_catalog.Favorites && _catalog.FilterCount(CurrentQuery()) == 0;

    /// <summary>The grid's titles with those still coming: the films first, newest first; the series, each once, with what comes for it.</summary>
    private List<MediaItem> WithArriving(List<MediaItem> items)
    {
        if (!ShowsArriving || !ArrivingIsOurs) return items;
        if (_catalog.View == "Series") return _arrivals.Shows.Count == 0 ? items : ArrivingShows.Place(items, _arrivals.Shows, CurrentQuery().Sort is "" or "recent");
        if (!CanPlayDownloads || _arriving.Count == 0) return items;
        var coming = new List<MediaItem>();
        foreach (var download in _arriving)
        {
            if (!DownloadPlays.Playable(download) || DownloadPlays.Of(download) is not { Series: false } play) continue;
            coming.Add(new MediaItem { Id = "arriving-" + download.Id, Name = play.Title, Type = "Movie", ProductionYear = play.Year, Arriving = download });
        }
        return coming.Count == 0 ? items : [.. coming, .. items];
    }

    /// <summary>Its poster, found on TMDB by the extension from its name and year (ogsas, 2026-12-20); its type stays when there is none.</summary>
    private async Task ArrivingPosterAsync(MediaCard card, DownloadPlay play)
    {
        if (_demo || OwnClient is not { } client || _images is not { } images) return;
        try
        {
            if (await DownloadPosters.FileAsync(client, play) is not { } file) return;
            if (await images.TmdbAsync(file, images.Pixels(card.Width)) is { } poster && ReferenceEquals(client, OwnClient)) card.ShowArrivingPoster(poster);
        }
        catch (Exception ex) when (IsExpected(ex)) { }
    }

    /// <summary>« 42 titles · 1 arriving », « 21 titles · 2 seasons arriving »: the count line says what isn't Jellyfin's yet.</summary>
    private string ArrivingCount(int shown) => ShowsArriving && ArrivingIsOurs && _catalog.View == "Series" ? ArrivingShows.CountLine(_arrivals.Shows)
        : shown == 0 ? "" : L($" · {shown} en route", $" · {shown} arriving");

    /// <summary>The downloads read again when Films or Séries shows (at most every 20 s), then every 20 s while it does.</summary>
    private void WatchArriving()
    {
        if (!ShowsArriving || _demo) { _arrivingTimer.Stop(); return; }
        if (!_arrivingTimer.IsEnabled)
        {
            _arrivingTimer.Tick -= ArrivingTick; _arrivingTimer.Tick += ArrivingTick;
            _arrivingTimer.Start();
        }
        if (DateTime.UtcNow - _arrivingRead >= _arrivingTimer.Interval) _ = ReadArrivingAsync();
    }

    private void ArrivingTick(object? sender, EventArgs e)
    {
        if (!ShowsArriving || !LibraryShell.IsVisible) { _arrivingTimer.Stop(); return; }
        _ = ReadArrivingAsync();
    }

    private async Task ReadArrivingAsync()
    {
        if (_arrivingReading || OwnClient is not { } client) return;
        _arrivingReading = true;
        try
        {
            if (!ReferenceEquals(client, _arrivingClient)) { _arrivingClient = client; _arriving = []; _arrivals.Clear(); }
            if (!await MayDownloadAsync(client)) { _arriving = []; _arrivals.Clear(); return; }
            var before = Shape();
            var status = await client.TorLinkStatusAsync(_connectionLifetime.Token);
            if (!ReferenceEquals(client, _client)) return;
            _arrivingRead = DateTime.UtcNow;
            _arriving = status.Downloads.Where(DownloadPlays.Playable).ToList();
            if (_catalog.View == "Series") await _arrivals.ReadAsync(client, status, _connectionLifetime.Token);
            if (!ReferenceEquals(client, _client)) return;
            Redraw();
            // A name no title of the library has: TMDB says which series it is, or that it is a new one.
            before = Shape();
            if (_catalog.View == "Series" && await _arrivals.NameAsync(client, _connectionLifetime.Token) && ReferenceEquals(client, _client)) Redraw();

            void Redraw()
            {
                // Only when what the cards show changed: never a grid drawn again for nothing every 20 s.
                if (Shape() == before || !ShowsArriving || _catalog.Loading) return;
                var titles = WithArriving(_catalog.Items);
                ItemCount.Text = FiltersSummary.Text = _catalog.CountLine + ArrivingCount(titles.Count - _catalog.Items.Count);
                ShowGridItems(titles, false);
                ShowEmptyState(_catalog.Items.Count == 0 && (_catalog.Silent || titles.Count == 0), SearchBox.Text.Trim());
            }
        }
        catch (Exception ex) when (IsExpected(ex)) { }
        finally { _arrivingReading = false; }
        string Shape() => $"{CanPlayDownloads}|{string.Join(',', _arriving.Select(x => $"{x.Id}:{x.Status}:{x.Progress}:{x.Speed > 0}"))}|{string.Join(',', _arrivals.Shows.Select(x => $"{x.Series?.Id}:{x.Name}:{x.Pill}:{x.Percent}:{x.Line}"))}";
    }

    /// <summary>A card still coming, pressed: it plays (an episode of a pack: chosen first, beside the card).</summary>
    private Task OpenArrivingAsync(MediaCard card) => card.Item.Arriving is { } download ? PlayDownloadAsync(download, card) : Task.CompletedTask;

    /// <summary>A card still coming: play it, or see it in Downloads. Nothing of Jellyfin's (it has no title for it yet).</summary>
    private void FillArrivingMenu(ContextMenu menu, MediaCard card)
    {
        if (card.Item.Arriving is not { } download) return;
        menu.Items.Add(MenuAction(DownloadPlays.Play, "play", () => PlayDownloadAsync(download, card)));
        menu.Items.Add(ShowInDownloads());
    }
    /// <summary>« Show in Downloads », in the menu of what still comes.</summary>
    private MenuItem ShowInDownloads() => MenuAction(L("Voir dans Téléchargements", "Show in Downloads"), "download", async () => { EndUpgrade(); await ShowTorLinkAsync(); });

    // ───────── « Play »

    /// <summary>« Play » for a download: a film or an episode at once; a pack asks which episode, under <paramref name="anchor"/>.</summary>
    private async Task PlayDownloadAsync(RelayDownload download, FrameworkElement anchor)
    {
        if (DownloadPlays.Of(download) is not { } play) return;
        if (play.Pack) { OpenEpisodePicker(anchor, download, play); return; }
        await WatchDownloadAsync(download, play, play.Episode);
    }

    private void CloseEpisodePicker() { if (_episodePopup is { IsOpen: true } open) open.IsOpen = false; }

    /// <summary>A pack: its episodes as tiles (« Which episode? »), the one chosen plays.</summary>
    private Squircle OpenEpisodePicker(FrameworkElement anchor, RelayDownload download, DownloadPlay play)
    {
        CloseEpisodePicker();
        var body = new Squircle { Style = (Style)FindResource("PopoverWindow"), Width = 344 };
        TextElement.SetFontFamily(body, (FontFamily)FindResource("AppFont")); TextElement.SetForeground(body, Palette.Get("Text"));
        var panel = new StackPanel { Margin = new Thickness(16, 12, 16, 16) };
        panel.Children.Add(new TextBlock { Text = DownloadPlays.ChooseEpisode, FontSize = 14, FontWeight = FontWeights.Bold });
        panel.Children.Add(new TextBlock { Text = DownloadPlays.Whole(play), FontSize = 12, Foreground = Palette.Get("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 12) });
        // Six tiles of 44 a row; the 3 px around them and the 3 px of the grid leave the focus ring whole inside the scroll.
        var tiles = new UniformGrid { Columns = 6, Margin = new Thickness(3) };
        var popup = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Custom, StaysOpen = false, AllowsTransparency = true, Child = body, PopupAnimation = PopupAnimation.None };
        foreach (var episode in play.Episodes)
        {
            var tile = new Button { Height = 38, Margin = new Thickness(3), Padding = new Thickness(0), Content = episode.ToString(Lang.Culture), FontWeight = FontWeights.SemiBold };
            System.Windows.Automation.AutomationProperties.SetName(tile, DownloadPlays.PlayEpisode(episode));
            tile.Click += async (_, _) => { popup.IsOpen = false; await WatchDownloadAsync(download, play, episode); };
            tiles.Children.Add(tile);
        }
        panel.Children.Add(new ScrollViewer { Content = tiles, Margin = new Thickness(-6), MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        body.Child = panel;
        popup.CustomPopupPlacementCallback = (size, _, _) => [new CustomPopupPlacement(MissingMenuPlace(anchor, size), PopupPrimaryAxis.None)];
        body.KeyDown += (_, e) => { if (e.Key == Key.Escape) { popup.IsOpen = false; e.Handled = true; anchor.Focus(); } };
        popup.Closed += (_, _) => { if (ReferenceEquals(_episodePopup, popup)) _episodePopup = null; };
        _episodePopup = popup;
        popup.IsOpen = true;
        Dispatcher.BeginInvoke(() => tiles.Children.OfType<Button>().FirstOrDefault()?.Focus(), DispatcherPriority.Input);
        return body;
    }

    /// <summary>
    /// Plays a download while it comes: the curtain while the PC of Jellyfin hands it to qBittorrent in order and its start
    /// arrives, then the player, as « Watch now ».
    /// </summary>
    private async Task WatchDownloadAsync(RelayDownload download, DownloadPlay play, int? episode)
    {
        if (OwnClient is not { } client) return;
        var target = new WatchNowTarget(play.Title, play.Year, play.Series, play.Series ? play.Season ?? 1 : null, episode, Anime: play.Anime);
        if (Running(target) is { } running) { ShowAgain(running); return; }
        var live = _lives.Start(new LiveWatch(target, client) { Found = new(null, []), Download = true, Whole = play.Pack ? DownloadPlays.Whole(play) : null });
        ShowCurtain(live);
        try
        {
            live.Id = await client.LiveStartDownloadAsync(download.Id, target.Season, episode, null, live.Lifetime.Token);
            RenderCurtain(live);
            await FollowLiveAsync(live);
        }
        catch (OperationCanceledException) when (live.Lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex)) { live.Failure = (L("Impossible de le lancer", "Couldn’t start it"), ex is IOException ? ex.Message : ServerError(ex)); RenderCurtain(live); }
    }
}
