using System.Net.Http;
using System.Text;
using System.Text.Json;
using Mira.Core.AnimeLists;

namespace Mira.Jellyfin;

/// <summary>
/// AniList (GraphQL, https://docs.anilist.co): the key comes from its « implicit » sign-in, a year long, never renewed.
/// Scores are asked and sent out of 100, whatever the account shows.
/// </summary>
public sealed class AniListApi(HttpClient client, Uri? server = null) : AnimeSiteApi(client)
{
    private static readonly Uri Address = new("https://graphql.anilist.co");
    private readonly Uri _server = server ?? Address;

    private const string Media = "id idMal format status episodes duration averageScore startDate{year} title{romaji english} coverImage{large}";
    /// <summary>What follows it: asked with the list and with an anime alone, which may be about to join it.</summary>
    private const string Relations = "relations{edges{relationType(version:2) node{type " + Media + "}}}";
    private const string Entry = "id status score(format:POINT_100) progress private updatedAt completedAt{year month day}";

    public override string Site => AnimeSites.AniList;

    /// <summary>Where the browser goes to approve Mira.</summary>
    public static string SignInAddress(string clientId) => $"https://anilist.co/api/v2/oauth/authorize?client_id={Uri.EscapeDataString(clientId)}&response_type=token";

    public override async Task<AnimeAccount> WhoAsync(string token, CancellationToken ct)
    {
        using var answer = await AskAsync("query{Viewer{id name mediaListOptions{scoreFormat}}}", null, token, ct).ConfigureAwait(false);
        var viewer = Get(Data(answer), "Viewer");
        return Text(viewer, "name") is { } name && Int(viewer, "id") is { } id ? new(name, id, Text(Get(viewer, "mediaListOptions"), "scoreFormat"))
            : throw new AnimeSiteException(AnimeProblem.SignIn, "anilist: no viewer");
    }

    public override async Task<List<AnimeListed>> ListAsync(string token, AnimeAccount account, CancellationToken ct)
    {
        var list = new Dictionary<int, AnimeListed>();
        for (var chunk = 1; chunk <= 40; chunk++)
        {
            using var answer = await AskAsync($$"""
                query($id:Int,$chunk:Int){MediaListCollection(userId:$id,type:ANIME,forceSingleCompletedList:true,chunk:$chunk,perChunk:500){hasNextChunk lists{entries{ {{Entry}} media{ {{Media}} {{Relations}} } } } } }
                """, new { id = account.Id, chunk }, token, ct).ConfigureAwait(false);
            var collection = Get(Data(answer), "MediaListCollection");
            // The same entry is in its own list and in the custom ones: kept once.
            foreach (var x in Each(collection, "lists").SelectMany(l => Each(l, "entries")))
                if (Title(Get(x, "media")) is { } title && ReadEntry(x) is { } entry) list.TryAdd(title.Id, new(title, entry));
            if (!Yes(collection, "hasNextChunk")) break;
        }
        return [.. list.Values];
    }

    public override async Task<(AnimeTitle Title, AnimeEntry? Entry)?> GetAsync(string token, int anime, CancellationToken ct)
    {
        using var answer = await AskAsync($$"""query($id:Int){Media(id:$id,type:ANIME){ {{Media}} {{Relations}} mediaListEntry{ {{Entry}} } } }""", new { id = anime }, token, ct).ConfigureAwait(false);
        var media = Get(Data(answer), "Media");
        return Title(media) is { } title ? (title, Get(media, "mediaListEntry") is { } entry ? ReadEntry(entry) : null) : null;
    }

    public override async Task<AnimeEntry> SaveAsync(string token, int anime, AnimeEntry entry, CancellationToken ct)
    {
        // « private » only when it is on: an entry someone made private there stays as they left it.
        var secret = entry.Private ? ",private:true" : "";
        using var answer = await AskAsync($$"""
            mutation($id:Int,$status:MediaListStatus,$progress:Int,$score:Int,$end:FuzzyDateInput){SaveMediaListEntry(mediaId:$id,status:$status,progress:$progress,scoreRaw:$score,completedAt:$end{{secret}}){ {{Entry}} } }
            """, new
        {
            id = anime, status = Word(entry), progress = entry.Progress, score = entry.Score,
            end = new { year = entry.Finished?.Year, month = entry.Finished?.Month, day = entry.Finished?.Day }
        }, token, ct).ConfigureAwait(false);
        return Get(Data(answer), "SaveMediaListEntry") is { } saved && ReadEntry(saved) is { } read ? read : throw new AnimeSiteException(AnimeProblem.Down, "anilist: not saved");
    }

    public override async Task RemoveAsync(string token, int anime, AnimeEntry entry, CancellationToken ct)
    {
        if (entry.Id is not { } id) return;
        using var answer = await AskAsync("mutation($id:Int){DeleteMediaListEntry(id:$id){deleted}}", new { id }, token, ct).ConfigureAwait(false);
    }

    public override async Task<List<AnimeTitle>> SearchAsync(string token, string text, CancellationToken ct)
    {
        using var answer = await AskAsync($$"""query($text:String){Page(perPage:12){media(search:$text,type:ANIME,isAdult:false){ {{Media}} } } }""", new { text }, token, ct).ConfigureAwait(false);
        return [.. Each(Get(Data(answer), "Page"), "media").Select(x => Title(x)).OfType<AnimeTitle>()];
    }

    private Task<JsonDocument?> AskAsync(string query, object? variables, string token, CancellationToken ct) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, _server) { Content = new StringContent(JsonSerializer.Serialize(new { query, variables }), Encoding.UTF8, "application/json") }, token, ct);

    private static JsonElement? Data(JsonDocument? answer) => answer is null ? null : Get(answer.RootElement, "data");

    /// <summary>AniList says « Invalid token » with a 400, not only a 401; a list query too heavy is a 400 as well, which signing in again would not mend.</summary>
    protected override AnimeSiteException Refusal(HttpResponseMessage response, byte[] body) =>
        (int)response.StatusCode == 400 && Encoding.UTF8.GetString(body).Contains("invalid token", StringComparison.OrdinalIgnoreCase)
            ? new(AnimeProblem.SignIn, "anilist: key refused") : base.Refusal(response, body);

    private static AnimeTitle? Title(JsonElement? x)
    {
        if (Int(x, "id") is not { } id) return null;
        var names = Get(x, "title");
        var romaji = Text(names, "romaji");
        if ((Text(names, "english") ?? romaji) is not { } name) return null;
        return new AnimeTitle(AnimeSites.AniList, id, name, romaji == name ? null : romaji, Text(x, "format"), Int(Get(x, "startDate"), "year"), Int(x, "episodes"), Text(Get(x, "coverImage"), "large"),
            Real(x, "averageScore") is { } score ? score / 10 : null, Int(x, "duration"), Text(x, "status") is not ("NOT_YET_RELEASED" or "CANCELLED"), Int(x, "idMal"))
        {
            Next = [.. Each(Get(x, "relations"), "edges").Where(e => Text(e, "relationType") == "SEQUEL" && Text(Get(e, "node"), "type") == "ANIME").Select(e => Title(Get(e, "node"))).OfType<AnimeTitle>()],
        };
    }

    private static string Word(AnimeEntry entry) => entry.Status switch
    {
        AnimeStatus.Watching => entry.Again ? "REPEATING" : "CURRENT",
        AnimeStatus.Completed => "COMPLETED",
        AnimeStatus.Paused => "PAUSED",
        AnimeStatus.Dropped => "DROPPED",
        _ => "PLANNING",
    };

    private static AnimeEntry? ReadEntry(JsonElement x)
    {
        AnimeStatus? status = Text(x, "status") switch
        {
            "CURRENT" or "REPEATING" => AnimeStatus.Watching,
            "PLANNING" => AnimeStatus.Planning,
            "COMPLETED" => AnimeStatus.Completed,
            "PAUSED" => AnimeStatus.Paused,
            "DROPPED" => AnimeStatus.Dropped,
            _ => null,
        };
        if (status is not { } known) return null;
        var end = Get(x, "completedAt");
        DateOnly? finished = Int(end, "year") is { } y and > 1900 and < 3000 && Int(end, "month") is { } m and >= 1 and <= 12 && Int(end, "day") is { } d && d >= 1 && d <= DateTime.DaysInMonth(y, m) ? new DateOnly(y, m, d) : null;
        return new AnimeEntry(known, Int(x, "progress") ?? 0, Int(x, "score") ?? 0, Text(x, "status") == "REPEATING", Yes(x, "private"),
            Int(x, "updatedAt") is > 0 and var at ? DateTimeOffset.FromUnixTimeSeconds(at) : null, finished, Int(x, "id"));
    }
}
