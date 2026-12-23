using System.Net;
using System.Text;
using System.Text.Json;
using Mira.Core;
using Mira.Core.AnimeLists;

namespace Mira.Mac.Checks;

/// <summary>« Anime lists » as the extension answers it: made here, no account, neither AniList nor MyAnimeList.</summary>
public sealed partial class MockJellyfin
{
    /// <summary>The lists of the account: none connected until the check says so.</summary>
    public AnimeListsState Lists { get; set; } = new([new(AnimeSites.AniList, true, false), new(AnimeSites.Mal, true, false)], new(), [], []);
    public AnimePage? ListPage { get; set; }
    /// <summary>What « My list » says of a title, by its id.</summary>
    public Dictionary<string, AnimeOnTitle> ListTitles { get; } = [];
    public List<AnimeTitle> ListFound { get; set; } = [];
    /// <summary>The list's site does not answer.</summary>
    public bool ListDown { get; set; }
    /// <summary>« My list » comes this late.</summary>
    public TimeSpan SlowList { get; set; }
    /// <summary>What was asked to change, « PUT entry {…} », in order.</summary>
    public List<string> ListChanges { get; } = [];

    private async Task<HttpResponseMessage> ListsAsync(HttpRequestMessage request, string path, CancellationToken ct)
    {
        static HttpResponseMessage Answer(object? body) => body is null ? new(HttpStatusCode.NoContent) : new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body, AnimeWire.Json), Encoding.UTF8, "application/json") };
        var asked = path["Mira/lists".Length..].TrimStart('/');
        if (request.Method != HttpMethod.Get)
        {
            var body = request.Content is null ? "" : " " + await request.Content.ReadAsStringAsync(ct);
            lock (ListChanges) ListChanges.Add(request.Method + " " + asked + body);
            if (asked == "choices") Lists = Lists with { Choices = JsonSerializer.Deserialize<AnimeChoices>(body, AnimeWire.Json)! };
            return asked == "entry" ? Answer(new { failed = Array.Empty<string>() }) : Answer(null);
        }
        if (asked == "") return Answer(Lists);
        if (asked == "page")
        {
            if (SlowList > TimeSpan.Zero) await Task.Delay(SlowList, ct);
            return ListDown ? new(HttpStatusCode.BadGateway) { Content = new StringContent("{\"problem\":\"Down\"}", Encoding.UTF8, "application/json") } : Answer(ListPage);
        }
        if (asked.StartsWith("title/", StringComparison.Ordinal)) { await Task.Delay(SlowTitle, ct); return Answer(ListTitles.GetValueOrDefault(asked[6..])); }
        return asked == "search" ? Answer(new { found = ListFound }) : new(HttpStatusCode.NotFound);
    }
}
