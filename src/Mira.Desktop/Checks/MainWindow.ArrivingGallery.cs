using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>The PC of Jellyfin and Jellyfin itself for the seasons still coming, made here: no server, no download.</summary>
    private sealed class ArrivingStand : HttpMessageHandler
    {
        /// <summary>What TMDB's pictures are here: an evening sky, drawn on the window's thread.</summary>
        private readonly byte[] Picture = Sky();
        private static byte[] Sky()
        {
            var drawing = new DrawingVisual();
            using (var context = drawing.RenderOpen()) context.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x2B, 0x3A, 0x67), Color.FromRgb(0xE0, 0x8E, 0x5A), 90), null, new Rect(0, 0, 1280, 720));
            var bitmap = new RenderTargetBitmap(1280, 720, 96, 96, PixelFormats.Pbgra32); bitmap.Render(drawing);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); using var stream = new MemoryStream(); png.Save(stream); return stream.ToArray();
        }
        public List<RelayDownload> Downloads = []; public List<MediaItem> Series = [], Episodes = []; public readonly List<string> Asked = [];
        /// <summary>The episodes answered only once told to, as Jellyfin's come after the relay's answer.</summary>
        public TaskCompletionSource Reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private static string Listed(IEnumerable<MediaItem> episodes) => JsonSerializer.Serialize(new { Items = episodes.Select(x => new { x.Id, x.Name, x.Type, x.SeriesId, x.SeriesName, x.ParentIndexNumber, x.IndexNumber, x.RunTimeTicks, x.LocationType, x.PremiereDate, UserData = new { x.UserData.Played } }), TotalRecordCount = episodes.Count() });
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = Uri.UnescapeDataString(request.RequestUri!.PathAndQuery);
            Asked.Add(request.Method + " " + path + (request.Content is null ? "" : " " + await request.Content.ReadAsStringAsync(ct)));
            static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (path.EndsWith("/Users/Me", StringComparison.Ordinal)) return Json("""{"Id":"gallery","Name":"Alex","Policy":{"IsAdministrator":true}}""");
            if (path.EndsWith("/Mira/torlink/control", StringComparison.Ordinal)) return Json("""{"id":"c1"}""");
            if (path.EndsWith("/Mira/torlink", StringComparison.Ordinal)) return Json(JsonSerializer.Serialize(new RelayStatus(new RelayAgent("SERVER", true, DateTimeOffset.UtcNow, true, null, Live: true, Handover: true), [], [], Downloads, []), RemoteProtocol.Json));
            if (path.Contains("/Episodes?", StringComparison.Ordinal)) { await Reading.Task.WaitAsync(ct); return Json(Listed(Episodes.Where(x => x.LocationType != "Virtual"))); }
            if (path.Contains("locationTypes=Virtual", StringComparison.Ordinal)) return Json(Listed(Episodes.Where(x => x.LocationType == "Virtual")));
            if (path.StartsWith("/Shows/NextUp", StringComparison.Ordinal)) return Json("""{"Items":[],"TotalRecordCount":0}""");
            if (Series.FirstOrDefault(x => path.StartsWith($"/Items/{x.Id}?", StringComparison.Ordinal)) is { } one) return Json(JsonSerializer.Serialize(new { one.Id, one.Name, one.Type, one.ProductionYear }));
            if (path.Contains("includeItemTypes=Series", StringComparison.Ordinal) || path.Contains("&ids=", StringComparison.Ordinal)) return Json(JsonSerializer.Serialize(new { Items = Series.Select(x => new { x.Id, x.Name, x.Type, x.ProductionYear }), TotalRecordCount = Series.Count }));
            if (path.Contains("/3/search/tv", StringComparison.Ordinal)) return Json("""{"results":[{"id":5,"name":"Harbour Lights","first_air_date":"2023-04-01","vote_average":8.76,"poster_path":"/harbour.jpg","backdrop_path":"/harbour-wide.jpg","overview":"Every evening, the keeper of a small harbour lights a lamp for a ship that has not come back. One night, another lamp answers from the sea, and the whole town learns why he waited for so long."}]}""");
            if (path.Contains("/Mira/discover/image", StringComparison.Ordinal)) return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Picture) { Headers = { ContentType = new("image/png") } } };
            return new(HttpStatusCode.NotFound);
        }
    }

    /// <summary>
    /// The seasons still downloading in their series (32-arriving…, « Dans les pastilles », 2026-12-24) from fictional
    /// downloads: one card a series in Séries; on its page, the pills, the line and the tiles in every state, at ogsas's window
    /// and at Mira's smallest; the series the library doesn't have; the keyboard. Checks what each says, that more of a
    /// download makes no tile again, and that « Resume » asks for what it says.
    /// </summary>
    private async Task<string> CheckArrivingGalleryAsync(string output)
    {
        const string S2 = "a1", S3 = "a2", New = "a3";
        var stand = new ArrivingStand(); using var client = new JellyfinClient(new Connection("http://127.0.0.1:9/", "gallery", "Alex", "", "gallery"), stand) { MeKept = TimeSpan.Zero };
        var (was, demo, lifetime, images, metadata) = (_client, _demo, _connectionLifetime, _images, _metadata); var drawn = 0; var wrong = new List<string>();
        void Wrong(bool bad, string what) { if (bad) wrong.Add(what + "."); }
        async Task Draw(string name) { await CaptureAsync(output, "32-arriving-" + name); drawn++; }
        static string Said(TextBlock text) => new System.Windows.Documents.TextRange(text.ContentStart, text.ContentEnd).Text;
        // Descendants walks the last child first: turned round, the words come in the order they are read.
        string Words(DependencyObject root) => string.Join(" | ", Descendants<TextBlock>(root).Where(x => x.IsVisible).Select(Said).Reverse());
        var series = _demoItems!.First(x => x.Type == "Series"); var release = series.Name.Replace(' ', '.').Replace(",", "", StringComparison.Ordinal);
        List<RelayEpisode> Files(int season, int count, int ready, int going) => [.. Enumerable.Range(1, count).Select(x => new RelayEpisode(season, x, x <= ready ? 100 : x == ready + 1 ? going : 0))];
        RelayDownload Second(string status, int progress) => new(S2, $"{release}.S02.1080p.BluRay.x265-MIRA", status, progress, status == "downloading" ? 7_000_000 : 0, 12, 82_700_000_000, 0, status == "downloading" ? 10_200 : null, status == "failed" ? "no one is sharing it" : null, Files(2, 23, 3, 40));
        RelayDownload Third(int progress, int going) => new(S3, $"{release}.S03.1080p.WEB-DL.x265-MIRA", "downloading", progress, 24_000_000, 30, 53_200_000_000, 0, 900, null, Files(3, 12, 4, going));
        MediaItem Episode(int season, int number, bool here) => new()
        {
            Id = $"arr-{season}-{number}", Type = "Episode", SeriesId = series.Id, SeriesName = series.Name, Name = $"Part {number}", ParentIndexNumber = season, IndexNumber = number,
            RunTimeTicks = TimeSpan.FromMinutes(24).Ticks, LocationType = here ? "FileSystem" : "Virtual", PremiereDate = new DateTimeOffset(2023 + season, 1, number, 0, 0, 0, TimeSpan.Zero), UserData = new() { Played = here && number == 1 }
        };
        Button Pill(int season) => SeasonPills.Children.OfType<Button>().First(x => x.Tag is EpisodePage page && page.Season == season);
        async Task Tell(params RelayDownload[] downloads) { stand.Downloads = [.. downloads]; await LookAtMissingAsync(); await AtRestAsync(); }
        async Task Open(MediaItem item)
        {
            _demo = true; await ShowDetailsAsync(item); _demo = false;
            _episodes = [.. Enumerable.Range(1, 24).Select(x => Episode(1, x, true))]; _detailNext = _episodes[1]; _seriesVirtuals = [.. Enumerable.Range(1, 23).Select(x => Episode(2, x, false)), .. Enumerable.Range(1, 12).Select(x => Episode(3, x, false))];
            _episodesRead = true; _seasonBusy = true; SeasonSelector.Items.Clear(); _seasonBusy = false; FillSeasons(); RenderEpisodes(); UpdateDetailPlayLabel();
            _missingFor = null; await ShowMissingDownloadsAsync(item); await AtRestAsync();
        }
        try
        {
            _client = client; _demo = false; _connectionLifetime = new(); _adminOf = null; _downloaderOf = null; stand.Series = [series with { Coming = null }];
            Width = 1440; Height = 900; DetailOverlay.Visibility = Visibility.Collapsed;

            // Films: one still coming, its quality in whole words on the smallest poster (cut at 960 × 600: Dell, 2026-12-27).
            await AtAnySizeAsync(async () =>
            {
                Width = 960; Height = 600; UpdateLayout();
                stand.Downloads = [new RelayDownload("a4", "Harbour.Lights.2024.1080p.WEB-DL.x265-MIRA", "downloading", 42, 19_000_000, 20, 8_000_000_000, 0, 1_860)];
                _demo = true; ResetFilters(); _catalog.View = "Movie"; RenderDemo(); SmoothScroll.Jump(LibraryScroll); _demo = false; _arrivingClient = null; await ReadArrivingAsync(); await AtRestAsync();
                var film = PosterCards.Children.OfType<MediaCard>().FirstOrDefault(x => x.Item.Arriving is not null);
                var quality = film is null ? null : Descendants<WholeParts>(film).FirstOrDefault();
                Wrong(quality is null, "Films has no card for the film still coming");
                if (quality is { Child: TextBlock line })
                {
                    var whole = new TextBlock { Text = quality.Said, FontSize = line.FontSize, FontFamily = line.FontFamily, FontWeight = line.FontWeight }; whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    Wrong(!quality.Said.StartsWith("1080p", StringComparison.Ordinal) || line.ActualWidth + .5 < whole.DesiredSize.Width, $"its quality « {quality.Said} » is cut: {line.ActualWidth:0.#} px for {whole.DesiredSize.Width:0.#}");
                }
                await Draw("film-small");
            });

            // Séries: one card for its two seasons, and one for the series the library doesn't have.
            var unseen = new RelayDownload(New, "Harbour.Lights.S01.1080p.WEB-DL.x265-MIRA", "downloading", 12, 19_000_000, 20, 41_000_000_000, 0, 1_860, null, Files(1, 28, 3, 62));
            stand.Downloads = [Second("downloading", 11), Third(37, 27), unseen];
            _demo = true; ResetFilters(); _catalog.View = "Series"; RenderDemo(); SmoothScroll.Jump(LibraryScroll); _demo = false; _arrivingClient = null; await ReadArrivingAsync(); UpdateLayout();
            var cards = PosterCards.Children.OfType<MediaCard>().ToList();
            Wrong(cards.Count(x => x.Item.Id == series.Id) != 1, $"{cards.Count(x => x.Item.Id == series.Id)} cards of {series.Name} in Séries");
            Wrong(cards.FirstOrDefault(x => x.Item.Id == series.Id) is not { } card || !Words(card).Contains(_arrivals.Shows[0].Pill, StringComparison.Ordinal) || !Words(card).Contains(_arrivals.Shows[0].Line, StringComparison.Ordinal), $"its card doesn't say what comes: {string.Join(" / ", cards.Select(Words))}");
            Wrong(cards.Count(x => x.Item.Coming is { Series: null }) != 1, "the series the library doesn't have has no card");
            Wrong(!ItemCount.Text.EndsWith(ArrivingShows.CountLine(_arrivals.Shows), StringComparison.Ordinal), $"the count says « {ItemCount.Text} »");
            await Draw("grid");

            await AtAnySizeAsync(async () =>
            {
                foreach (var (width, height, name) in new[] { (1347d, 851d, "his"), (960d, 600d, "small") })
                {
                    Width = width; Height = height; UpdateLayout();
                    stand.Downloads = [Second("downloading", 11), Third(37, 27)]; await Open(series);
                    Wrong(!SeasonPills.Children.OfType<Button>().Select(x => ((EpisodePage)x.Tag).Season).SequenceEqual([1, 2, 3]), $"{name}: the seasons are {Words(SeasonPills)}");
                    Wrong(!Words(Pill(2)).EndsWith(_coming[2].Pill, StringComparison.Ordinal) || !Words(Pill(3)).EndsWith(_coming[3].Pill, StringComparison.Ordinal) || Words(Pill(1)).Contains('%'), $"{name}: the pills say {Words(SeasonPills)}");
                    Wrong(SeasonComing.IsVisible || !SeasonMarkButton.IsVisible, $"{name}: season 1 has lost its counter"); await Draw(name + "-open");
                    Pill(3).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await AtRestAsync();
                    Wrong(_tiles.Count != 12 || SeasonMarkButton.IsVisible || !SeasonMoreButton.IsVisible || Words(SeasonComing) != string.Concat(_coming[3].Words.Main, "  ·  ", _coming[3].Words.More), $"{name}: season 3 has {_tiles.Count} tiles and says « {Words(SeasonComing)} »");
                    var (line, more) = (SeasonComing.TransformToAncestor(EpisodesHead).TransformBounds(new Rect(SeasonComing.RenderSize)), SeasonMoreButton.TransformToAncestor(EpisodesHead).TransformBounds(new Rect(SeasonMoreButton.RenderSize)));
                    var strip = SeasonStrip.TransformToAncestor(EpisodesHead).TransformBounds(new Rect(SeasonStrip.RenderSize));
                    Wrong(line.Left < strip.Right || line.Right > more.Left + 9 || Math.Abs(more.Right - 11 - EpisodesHead.ActualWidth) > 1, $"{name}: the line goes over another part: {strip} {line} {more} in {EpisodesHead.ActualWidth:0}");
                    Wrong(Math.Abs(EpisodesHead.ActualHeight - SeasonLine.Height) > .5, $"{name}: the line is {EpisodesHead.ActualHeight:0} high");
                    SmoothScroll.Jump(DetailScroll, name == "his" ? 260 : 330); await Draw(name + "-season");

                    // More of it came: the same tiles, only their words.
                    var tiles = _tiles.Select(x => x.Tile).ToList(); await Tell(Second("downloading", 12), Third(41, 90));
                    Wrong(!tiles.SequenceEqual(_tiles.Select(x => x.Tile)) || !Words(tiles[4]).Contains(L("90 %", "90%"), StringComparison.Ordinal), $"{name}: more of season 3 makes its tiles again, or says {Words(tiles[4])}");
                    // All of it came: the share checked and the time the check still needs, on the same tiles.
                    await Tell(Second("downloading", 12), Third(100, 60) with { Speed = 0, Checked = 30 }); var check = _coming[3].Words;
                    Wrong(!tiles.SequenceEqual(_tiles.Select(x => x.Tile)) || !Words(Pill(3)).EndsWith(L("30 %", "30%"), StringComparison.Ordinal) || Words(SeasonComing) != string.Concat(check.Main, "  ·  ", check.More) || !check.More.StartsWith(L("vérification, ", "checking, "), StringComparison.Ordinal), $"{name}: its check says « {Words(SeasonComing)} », its pill « {Words(Pill(3))} »");
                    await Draw(name + "-checking"); await Tell(Second("downloading", 12), Third(41, 90));
                    // From a pill, ↓ goes to its first tile.
                    Pill(3).Focus(); Pill(3).RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(this)!, 0, System.Windows.Input.Key.Down) { RoutedEvent = PreviewKeyDownEvent });
                    Wrong(!ReferenceEquals(System.Windows.Input.FocusManager.GetFocusedElement(this), tiles[0]), $"{name}: ↓ from season 3 goes to {System.Windows.Input.FocusManager.GetFocusedElement(this)}");
                    System.Windows.Input.Keyboard.ClearFocus();

                    // Every state of season 2.
                    Pill(2).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await AtRestAsync();
                    foreach (var status in new[] { "queued", "paused", "failed" })
                    {
                        await Tell(Second(status, 11), Third(41, 90)); var said = _coming[2];
                        Wrong(!Words(SeasonComing).StartsWith(said.Words.Main, StringComparison.Ordinal) || !Words(Pill(2)).EndsWith(said.Pill, StringComparison.Ordinal), $"{name}: {status} says « {Words(SeasonComing)} », its pill « {Words(Pill(2))} »");
                        Wrong(Descendants<Button>(SeasonComing).Any() != status is "paused" or "failed", $"{name}: {status} has a button where it should not, or none");
                        await Draw($"{name}-{status}");
                    }
                    if (name != "his") continue;
                    await Tell(Second("paused", 11), Third(41, 90)); stand.Asked.Clear();
                    Descendants<Button>(SeasonComing).First().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await AtRestAsync();
                    Wrong(!stand.Asked.Any(x => x.StartsWith("POST", StringComparison.Ordinal) && x.Contains("\"resume\"", StringComparison.Ordinal) && x.Contains(S2, StringComparison.Ordinal)), "« Resume » asks " + string.Join(" ; ", stand.Asked));
                    Wrong(_coming[2].Stage != ArrivingStage.Downloading, "« Resume » is not said at once");
                    var menu = SeasonMenu()?.Items.Cast<Control>().Select(x => x is MenuItem item ? item.Header as string : AutomationProperties.GetName(x)).ToList() ?? [];
                    Wrong(!menu.SequenceEqual([_coming[2].Facts, _coming[2].Control!.Value.Label, L("Voir dans Téléchargements", "Show in Downloads")]), "the « ⋮ » of a season on its way holds " + string.Join(" | ", menu));
                }
            });

            // The whole page of a series the library doesn't have, on TMDB's picture.
            _images = new ImageCache(client, _profile.DirectoryPath);
            Width = 1347; Height = 851; stand.Downloads = [unseen]; _missingFor = null; await _arrivals.ReadAsync(client, await client.TorLinkStatusAsync(), CancellationToken.None);
            await ShowDetailsAsync(ArrivingShows.Card(_arrivals.Shows[0])); await AtRestAsync();
            for (var i = 0; i < 100 && DetailTitle.Text != "Harbour Lights"; i++) await Task.Delay(20);
            for (var i = 0; i < 100 && !stand.Asked.Any(x => x.Contains("harbour-wide", StringComparison.Ordinal)); i++) await Task.Delay(20);
            await Task.Delay(600); await AtRestAsync(); await Draw("unseen");
            Wrong(!Words(DetailPlay).Contains("S01 E01", StringComparison.Ordinal) || !DetailPlay.IsEnabled, $"its « Watch » says « {Words(DetailPlay)} »");
            Wrong(FavoriteButton.IsVisible || WatchedButton.IsVisible || TogetherButton.IsVisible || !FilesButton.IsVisible, "a series the library doesn't have can be marked");
            Wrong(EpisodeHeading.Text != _coming[1].Heading || _tiles.Count != 28 || !DetailMeta.Text.Contains("2023", StringComparison.Ordinal), $"it says « {EpisodeHeading.Text} », « {DetailMeta.Text} », with {_tiles.Count} tiles");
            Wrong(stand.Asked.Any(x => x.Contains("arriving-", StringComparison.Ordinal)), "Jellyfin is asked about a title it doesn't have: " + string.Join(" ; ", stand.Asked.Where(x => x.Contains("arriving-", StringComparison.Ordinal))));
            // Opened as a person opens it: the relay answers before Jellyfin gives the episodes, and what comes is followed all the
            // same (Dell, 2026-12-25: 15 pages out of 17 kept the percent of their opening).
            stand.Episodes = [.. Enumerable.Range(1, 24).Select(x => Episode(1, x, true)), .. Enumerable.Range(1, 23).Select(x => Episode(2, x, false)), .. Enumerable.Range(1, 12).Select(x => Episode(3, x, false))];
            stand.Downloads = [Second("downloading", 11), Third(37, 27)]; _metadata = new MetadataCache(client); _virtualEpisodes = null; stand.Asked.Clear();
            var opening = ShowDetailsAsync(stand.Series[0]);
            for (var i = 0; i < 250 && !stand.Asked.Any(x => x.EndsWith("/Mira/torlink", StringComparison.Ordinal)); i++) await Task.Delay(20);
            await Task.Delay(800); var early = _episodesRead; stand.Reading.TrySetResult(); await opening; await AtRestAsync();
            Wrong(early || !_episodesRead || _coming.GetValueOrDefault(3)?.Percent != 37, $"opened, season 3 is at {_coming.GetValueOrDefault(3)?.Percent} %, the episodes read {(early ? "too early" : _episodesRead ? "after the relay" : "never")}");
            stand.Downloads = [Second("downloading", 12), Third(41, 90)];
            for (var i = 0; i < 400 && _coming.GetValueOrDefault(3)?.Percent != 41; i++) await Task.Delay(20);
            Wrong(_coming.GetValueOrDefault(3)?.Percent != 41 || !Words(Pill(3)).EndsWith(L("41 %", "41%"), StringComparison.Ordinal), $"8 s later the page still says « {Words(SeasonPills)} », the server PC 41%");
            // Under the player nothing is asked; back on the page, nothing read again (the player shrunk), it is followed again.
            DetailOverlay.Visibility = Visibility.Collapsed;
            for (var i = 0; i < 250 && _missingTimer is not null; i++) await Task.Delay(20);
            var stopped = _missingTimer is null; DetailOverlay.Visibility = Visibility.Visible; stand.Downloads = [Second("downloading", 12), Third(44, 90)];
            for (var i = 0; i < 400 && _coming.GetValueOrDefault(3)?.Percent != 44; i++) await Task.Delay(20);
            Wrong(!stopped || _coming.GetValueOrDefault(3)?.Percent != 44, $"back from the player the page says « {Words(SeasonPills)} », the server PC 44%{(stopped ? "" : "; it went on asking under the player")}");
            _metadata = metadata;
            // A series of the library after it: its buttons are back.
            (_demo, _images) = (true, images); await ShowDetailsAsync(series); Wrong(!FavoriteButton.IsVisible || !WatchedButton.IsVisible || SeasonComing.IsVisible, "the next page lacks its buttons, or keeps the line of the one before");
            if (wrong.Count > 0) throw new InvalidOperationException("Seasons on their way: " + string.Join(Environment.NewLine, wrong));
            return $"32-arriving: {drawn} views of Séries and a series' page";
        }
        catch (Exception ex) when (wrong.Count > 0 && ex is not InvalidOperationException { Message: ['S', 'e', 'a', 's', ..] }) { throw new InvalidOperationException("Seasons on their way: " + string.Join(Environment.NewLine, wrong), ex); }
        finally
        {
            StopMissingTimer(); _arrivingTimer.Stop(); _arrivals.Clear(); _coming = []; (_arrivingClient, _missingStatus, _missingFor, _adminOf, _downloaderOf) = (null, null, null, null, null);
            _connectionLifetime.Dispose(); _connectionLifetime = lifetime; (_client, _demo, _images, _metadata, _virtualEpisodes) = (was, demo, images, metadata, null);
            DetailOverlay.Visibility = Visibility.Collapsed; _detail = null; Width = 1440; Height = 900;
        }
    }
}
