using System.Collections.Specialized;
using System.Net;

namespace Mira.Mac.Checks;

/// <summary>
/// « The Last Mage », for the line of a series' seasons (<c>SelfCheck.SeasonLine.cs</c>): season 1 missing, 2 whole and not
/// watched, 3 under way. Asked by its id alone, never among the library's titles; its marks are kept, as Jellyfin does.
/// </summary>
public sealed partial class MockJellyfin
{
    private const string LineSeries = "line-1";
    private bool _line;
    private readonly HashSet<string> _lineSeen = [];
    /// <summary>What « My list » says of a title comes this late; what the account may do and whether the extension is there, too.</summary>
    public TimeSpan SlowTitle { get; set; }
    public TimeSpan SlowRights { get; set; }

    /// <summary>« The Last Mage » as <c>SelfCheck.SeriesFront.cs</c> looks at it: its name, what is said of it, a trailer on the web. Null: as the line of its seasons does.</summary>
    public (string Name, string Overview, string? Tagline)? LineFront { get; set; }
    /// <summary>« Follow… » on it: the relay's list of series followed has it, or not.</summary>
    public bool LineFollowed { get; set; }

    /// <summary>From here « The Last Mage » is answered, seven episodes of its season 3 watched; not any more with <paramref name="over"/>.</summary>
    public void StartSeasonLine(bool over = false)
    {
        lock (_lineSeen) { _line = !over; _lineSeen.Clear(); for (var i = 1; i < 8; i++) _lineSeen.Add(LineId(3, i)); }
    }
    private static string LineId(int season, int number) => $"{LineSeries}-s{season}e{number}";
    private object LineEpisode(int season, int number)
    {
        bool seen; lock (_lineSeen) seen = _lineSeen.Contains(LineId(season, number));
        return new
        {
            Id = LineId(season, number), Name = $"Part {number}", Type = "Episode", SeriesId = LineSeries, SeriesName = "The Last Mage", SeasonId = $"{LineSeries}-s{season}", ParentIndexNumber = season, IndexNumber = number,
            RunTimeTicks = TimeSpan.FromMinutes(24).Ticks, PremiereDate = new DateTimeOffset(2022 + season, 1, number, 0, 0, 0, TimeSpan.Zero), ImageTags = new Dictionary<string, string> { ["Primary"] = $"pline{season}{number}" },
            UserData = new { PlaybackPositionTicks = 0L, Played = seen, IsFavorite = false }
        };
    }
    private List<object> LineEpisodes() => [.. Enumerable.Range(1, 24).Select(x => LineEpisode(2, x)), .. Enumerable.Range(1, 12).Select(x => LineEpisode(3, x))];

    private async Task<HttpResponseMessage?> SeasonLineAsync(HttpRequestMessage request, string path, NameValueCollection query, CancellationToken ct)
    {
        if (path is "Users/Me" or "Mira/manifest.webmanifest" && SlowRights > TimeSpan.Zero) await Task.Delay(SlowRights, ct);
        if (!_line) return null;
        if (path.StartsWith("UserPlayedItems/" + LineSeries, StringComparison.Ordinal))
        {
            var id = path.Split('/')[1]; var played = request.Method == HttpMethod.Post;
            lock (_lineSeen)
                foreach (var one in new[] { (2, 24), (3, 12) }.SelectMany(x => Enumerable.Range(1, x.Item2).Select(n => LineId(x.Item1, n))).Where(x => x == id || x.StartsWith(id + "e", StringComparison.Ordinal)))
                    if (played) _lineSeen.Add(one); else _lineSeen.Remove(one);
            return Json(new { });
        }
        if (LineFront is not null && path.StartsWith("Mira/torlink/follows", StringComparison.Ordinal))
        {
            if (request.Method != HttpMethod.Get) { LineFollowed = request.Method == HttpMethod.Post; return Json(new { id = "follow-line" }); }
            return Json(LineFollowed ? new object[] { new { id = "follow-line", seriesId = LineSeries, name = "The Last Mage", created = DateTimeOffset.UtcNow, @checked = (DateTimeOffset?)null, next = (DateTimeOffset?)null, checking = false, taken = Array.Empty<object>(), picks = Array.Empty<object>() } } : []);
        }
        if (path == "Items/" + LineSeries)
            return Json(new
            {
                Id = LineSeries, Name = LineFront?.Name ?? "The Last Mage", Type = "Series", ProductionYear = 2023, Status = "Ended", EndDate = new DateTimeOffset(2024, 3, 22, 0, 0, 0, TimeSpan.Zero), CommunityRating = 8.8, OfficialRating = "FR-12", ChildCount = 2, Genres = new[] { "Animation" },
                Taglines = LineFront?.Tagline is { } said ? new[] { said } : [], RemoteTrailers = LineFront is null ? Array.Empty<object>() : new object[] { new { Url = "https://www.youtube.com/watch?v=mira-check", Name = "Trailer" } },
                Overview = LineFront?.Overview ?? "An elf mage outlives the friends she saved the world with, and sets out again on the road they took together, to learn what she missed of them.",
                ImageTags = new Dictionary<string, string> { ["Primary"] = "pline" }, BackdropImageTags = new[] { "bline" }, UserData = new { PlaybackPositionTicks = 0L, Played = false, IsFavorite = false }
            });
        if (path == $"Shows/{LineSeries}/Episodes") return Items(LineEpisodes());
        if (path == "Shows/NextUp" && query["seriesId"] == LineSeries) return Items([LineEpisode(3, 8)]);
        if (path == "Items" && query["locationTypes"] == "Virtual")
            return Items(Enumerable.Range(1, 2).Select(x => (object)new { Id = LineId(1, x), Name = "", Type = "Episode", LocationType = "Virtual", SeriesId = LineSeries, SeriesName = "The Last Mage", ParentIndexNumber = 1, IndexNumber = x, PremiereDate = "2023-01-0" + x + "T00:00:00.0000000Z" }));
        return null;
    }
}
