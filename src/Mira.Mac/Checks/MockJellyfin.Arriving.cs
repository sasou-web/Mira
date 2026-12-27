using System.Collections.Specialized;
using System.Net;
using System.Text.Json;
using Mira.Core.TorLink;

namespace Mira.Mac.Checks;

/// <summary>
/// « Paper Lanterns », for the seasons still downloading in their series (<c>SelfCheck.Arriving.cs</c>): season 1 in the
/// library, 2 and 3 known of TheTVDB; the PC of Jellyfin that downloads them, as the check says; TMDB's word on « Harbour
/// Lights », which the library doesn't have.
/// </summary>
public sealed partial class MockJellyfin
{
    private const string ArrivingSeries = "lanterns-1";
    /// <summary>What the PC of Jellyfin downloads; null: the relay answers as elsewhere.</summary>
    public List<RelayDownload>? Coming { get; set; }
    /// <summary>What was asked of those downloads (« resume a1 »), and every path that names a title Jellyfin doesn't have.</summary>
    public List<string> ComingAsked { get; } = [];
    /// <summary>« Harbour Lights » came into the library.</summary>
    public bool HarbourPlaced { get; set; }

    /// <summary>A library without a single title.</summary>
    public static HttpResponseMessage Nothing() => Json(new { Items = Array.Empty<object>(), TotalRecordCount = 0 });

    private static object LanternEpisode(string series, string name, int season, int number, bool here) => new
    {
        Id = $"{series}-s{season}e{number}", Name = $"Part {number}", Type = "Episode", LocationType = here ? "FileSystem" : "Virtual", SeriesId = series, SeriesName = name, ParentIndexNumber = season, IndexNumber = number,
        RunTimeTicks = TimeSpan.FromMinutes(24).Ticks, PremiereDate = new DateTimeOffset(2021 + season, 1, number, 0, 0, 0, TimeSpan.Zero), ImageTags = here ? new Dictionary<string, string> { ["Primary"] = $"plan{number}" } : [],
        UserData = new { PlaybackPositionTicks = 0L, Played = here && number == 1, IsFavorite = false }
    };
    private static object ArrivingTitle(string id, string name, int year) => new
    {
        Id = id, Name = name, Type = "Series", ProductionYear = year, Status = "Continuing", CommunityRating = 8.6, OfficialRating = "FR-12", ChildCount = 1, Genres = new[] { "Animation" },
        Overview = "A student swallows a paper charm to save his friends, and finds himself sharing his body with the spirit that was folded in it.",
        ImageTags = new Dictionary<string, string> { ["Primary"] = "planterns" }, BackdropImageTags = new[] { "blanterns" }, UserData = new { PlaybackPositionTicks = 0L, Played = false, IsFavorite = false, UnplayedItemCount = 23 }
    };

    private async Task<HttpResponseMessage?> ArrivingAsync(HttpRequestMessage request, string path, NameValueCollection query, CancellationToken ct)
    {
        if (Coming is not { } downloads) return null;
        if (path.Contains("arriving-", StringComparison.Ordinal)) lock (ComingAsked) ComingAsked.Add(path);
        if (path == "Mira/torlink/control")
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            lock (ComingAsked) ComingAsked.Add($"{body.RootElement.GetProperty("action").GetString()} {body.RootElement.GetProperty("id").GetString()}");
            return Json(new { id = "control-1" });
        }
        if (path == "Mira/torlink")
            return new(HttpStatusCode.OK) { Content = System.Net.Http.Json.JsonContent.Create(new RelayStatus(new RelayAgent("SALON-PC", true, DateTimeOffset.UtcNow, true, null, Live: true, Handover: true), [], [], downloads, []), options: RemoteProtocol.Json) };
        if (path == "Mira/discover/api" && query["path"]?.Contains("/search/tv", StringComparison.Ordinal) == true)
            return Json(new { results = new[] { new { id = 5, name = "Harbour Lights", first_air_date = "2023-04-01", vote_average = 8.76, poster_path = "/p5.jpg", backdrop_path = "/b5.jpg", overview = "Every evening, the keeper of a small harbour lights a lamp for a ship that has not come back. One night, another lamp answers from the sea, and the whole town learns why he waited for so long." } } });
        List<(string Id, string Name, int Year)> library = [(ArrivingSeries, "Paper Lanterns", 2020)];
        if (HarbourPlaced) library.Add(("harbour-1", "Harbour Lights", 2023));
        if (path == "Items" && (query["ids"] is { } ids && ids.Split(',').Any(x => library.Any(y => y.Id == x)) || query["fields"] == "ProviderIds,OriginalTitle"))
            return Items(library.Where(x => query["ids"] is not { } wanted || wanted.Split(',').Contains(x.Id)).Select(x => ArrivingTitle(x.Id, x.Name, x.Year)));
        if (path == "Items" && query["locationTypes"] == "Virtual")
            return Items([.. Enumerable.Range(1, 23).Select(x => LanternEpisode(ArrivingSeries, "Paper Lanterns", 2, x, false)), .. Enumerable.Range(1, 12).Select(x => LanternEpisode(ArrivingSeries, "Paper Lanterns", 3, x, false))]);
        foreach (var (id, name, year) in library)
        {
            if (path == "Items/" + id) return Json(ArrivingTitle(id, name, year));
            if (path == $"Shows/{id}/Episodes") return Items(Enumerable.Range(1, id == ArrivingSeries ? 24 : 3).Select(x => LanternEpisode(id, name, 1, x, true)));
            if (path == "Shows/NextUp" && query["seriesId"] == id) return Items([LanternEpisode(id, name, 1, 2, true)]);
        }
        return null;
    }
}
