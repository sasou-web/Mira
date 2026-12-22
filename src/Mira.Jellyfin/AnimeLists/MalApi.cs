using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mira.Core.AnimeLists;

namespace Mira.Jellyfin;

/// <summary>
/// MyAnimeList (https://myanimelist.net/apiconfig/references/api/v2): a code and a PKCE verifier for the sign-in (« plain »
/// is the only method it has), a key of about a month renewed before it ends, whole scores out of 10, no private entry.
/// </summary>
public sealed class MalApi(HttpClient client, Uri? server = null, Uri? authority = null) : AnimeSiteApi(client)
{
    private readonly Uri _server = server ?? new("https://api.myanimelist.net");
    private readonly Uri _authority = authority ?? new("https://myanimelist.net");
    public const string Redirect = "mira://mal";

    private const string Fields = "num_episodes,media_type,start_date,start_season,mean,status,average_episode_duration,alternative_titles,main_picture";

    public override string Site => AnimeSites.Mal;

    // ——— Signing in ———

    /// <summary>A verifier of 128 characters among those PKCE allows (43 at least).</summary>
    public static string Verifier() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(96)).Replace('+', '-').Replace('/', '_');

    public static string SignInAddress(string clientId, string state, string verifier) =>
        $"https://myanimelist.net/v1/oauth2/authorize?response_type=code&client_id={Uri.EscapeDataString(clientId)}&state={Uri.EscapeDataString(state)}&redirect_uri={Uri.EscapeDataString(Redirect)}&code_challenge={Uri.EscapeDataString(verifier)}&code_challenge_method=plain";

    public Task<AnimeGrant> ExchangeAsync(string clientId, string code, string verifier, CancellationToken ct) => KeyAsync(new()
    {
        ["client_id"] = clientId, ["grant_type"] = "authorization_code", ["code"] = code, ["code_verifier"] = verifier, ["redirect_uri"] = Redirect,
    }, ct);

    public Task<AnimeGrant> RenewAsync(string clientId, string refresh, CancellationToken ct) => KeyAsync(new() { ["client_id"] = clientId, ["grant_type"] = "refresh_token", ["refresh_token"] = refresh }, ct);

    private async Task<AnimeGrant> KeyAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var answer = await SendAsync(new HttpRequestMessage(HttpMethod.Post, new Uri(_authority, "/v1/oauth2/token")) { Content = new FormUrlEncodedContent(form) }, null, ct).ConfigureAwait(false);
        var root = answer?.RootElement;
        return Text(root, "access_token") is { } token
            ? new(token, Text(root, "refresh_token"), Int(root, "expires_in") is > 0 and var seconds ? DateTimeOffset.UtcNow.AddSeconds(seconds) : null)
            : throw new AnimeSiteException(AnimeProblem.Down, "mal: no key");
    }

    /// <summary>
    /// « invalid_client »: MyAnimeList no longer accepts this Client ID, which only another one mends. « invalid_grant » or
    /// « invalid_token »: this key is over, signing in again mends it. A 403 is too many requests (its documentation).
    /// </summary>
    protected override AnimeSiteException Refusal(HttpResponseMessage response, byte[] body)
    {
        var text = Encoding.UTF8.GetString(body);
        if (text.Contains("invalid_client", StringComparison.OrdinalIgnoreCase) || text.Contains("unauthorized_client", StringComparison.OrdinalIgnoreCase)) return new(AnimeProblem.Refused, "mal: Client ID refused");
        if ((int)response.StatusCode is 400 or 401 && (text.Contains("invalid_grant", StringComparison.OrdinalIgnoreCase) || text.Contains("invalid_token", StringComparison.OrdinalIgnoreCase))) return new(AnimeProblem.SignIn, "mal: key refused");
        return (int)response.StatusCode == 403 ? new(AnimeProblem.Down, "mal: 403", TimeSpan.FromMinutes(5)) : base.Refusal(response, body);
    }

    // ——— The account ———

    public override async Task<AnimeAccount> WhoAsync(string token, CancellationToken ct)
    {
        using var answer = await SendAsync(Request(HttpMethod.Get, "/v2/users/@me"), token, ct).ConfigureAwait(false);
        return Text(answer?.RootElement, "name") is { } name && Int(answer?.RootElement, "id") is { } id ? new(name, id, AnimeRules.Ten) : throw new AnimeSiteException(AnimeProblem.SignIn, "mal: no user");
    }

    public override async Task<List<AnimeListed>> ListAsync(string token, AnimeAccount account, CancellationToken ct)
    {
        var list = new List<AnimeListed>();
        for (var offset = 0; offset < 20_000; offset += 1000)
        {
            // By offset, never by the « next » address of the answer: the key only goes where Mira sends it.
            using var answer = await SendAsync(Request(HttpMethod.Get, $"/v2/users/@me/animelist?limit=1000&offset={offset}&nsfw=true&fields={Uri.EscapeDataString("list_status{" + ListFields + "}," + Fields)}"), token, ct).ConfigureAwait(false);
            foreach (var x in Each(answer?.RootElement, "data"))
                if (Title(Get(x, "node")) is { } title && ReadEntry(Get(x, "list_status")) is { } entry) list.Add(new(title, entry));
            if (Text(Get(answer?.RootElement, "paging"), "next") is null) break;
        }
        return list;
    }

    private const string ListFields = "status,score,num_episodes_watched,is_rewatching,updated_at,finish_date";

    public override async Task<(AnimeTitle Title, AnimeEntry? Entry)?> GetAsync(string token, int anime, CancellationToken ct)
    {
        using var answer = await SendAsync(Request(HttpMethod.Get, $"/v2/anime/{anime}?fields={Uri.EscapeDataString(Fields + ",my_list_status{" + ListFields + "},related_anime{" + Fields + "}")}"), token, ct).ConfigureAwait(false);
        return Title(answer?.RootElement) is { } title ? (title, ReadEntry(Get(answer!.RootElement, "my_list_status"))) : null;
    }

    public override async Task<AnimeEntry> SaveAsync(string token, int anime, AnimeEntry entry, CancellationToken ct)
    {
        var message = Request(HttpMethod.Patch, $"/v2/anime/{anime}/my_list_status");
        var form = new Dictionary<string, string>
        {
            ["status"] = Word(entry.Status), ["num_watched_episodes"] = entry.Progress.ToString(CultureInfo.InvariantCulture),
            ["score"] = AnimeRules.Whole(entry.Score).ToString(CultureInfo.InvariantCulture), ["is_rewatching"] = entry.Again ? "true" : "false",
        };
        if (entry.Finished is { } end) form["finish_date"] = end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        message.Content = new FormUrlEncodedContent(form);
        using var answer = await SendAsync(message, token, ct).ConfigureAwait(false);
        return ReadEntry(answer?.RootElement) ?? throw new AnimeSiteException(AnimeProblem.Down, "mal: not saved");
    }

    public override async Task RemoveAsync(string token, int anime, AnimeEntry entry, CancellationToken ct)
    {
        // Already gone (404): what was wanted.
        using var answer = await SendAsync(Request(HttpMethod.Delete, $"/v2/anime/{anime}/my_list_status"), token, ct).ConfigureAwait(false);
    }

    public override async Task<List<AnimeTitle>> SearchAsync(string token, string text, CancellationToken ct)
    {
        // Its search refuses fewer than 3 characters and more than 64.
        if (text.Length < 3) return [];
        using var answer = await SendAsync(Request(HttpMethod.Get, $"/v2/anime?limit=12&q={Uri.EscapeDataString(text.Length > 64 ? text[..64] : text)}&fields={Uri.EscapeDataString(Fields)}"), token, ct).ConfigureAwait(false);
        return [.. Each(answer?.RootElement, "data").Select(x => Title(Get(x, "node"))).OfType<AnimeTitle>()];
    }

    private HttpRequestMessage Request(HttpMethod method, string path) => new(method, new Uri(_server, path));

    private static AnimeTitle? Title(JsonElement? x)
    {
        if (Int(x, "id") is not { } id || Text(x, "title") is not { } romaji) return null;
        var name = Text(Get(x, "alternative_titles"), "en") ?? romaji;
        var year = Text(x, "start_date") is { Length: >= 4 } date && int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var y) ? y : Int(Get(x, "start_season"), "year");
        return new AnimeTitle(AnimeSites.Mal, id, name, romaji == name ? null : romaji, Text(x, "media_type"), year, Int(x, "num_episodes") is > 0 and var n ? n : null,
            Text(Get(x, "main_picture"), "large") ?? Text(Get(x, "main_picture"), "medium"), Real(x, "mean"), Int(x, "average_episode_duration") is > 0 and var seconds ? Math.Max(1, seconds / 60) : null,
            Text(x, "status") != "not_yet_aired")
        {
            Next = [.. Each(x, "related_anime").Where(r => Text(r, "relation_type") == "sequel").Select(r => Title(Get(r, "node"))).OfType<AnimeTitle>()],
        };
    }

    private static string Word(AnimeStatus status) => status switch
    {
        AnimeStatus.Watching => "watching",
        AnimeStatus.Completed => "completed",
        AnimeStatus.Paused => "on_hold",
        AnimeStatus.Dropped => "dropped",
        _ => "plan_to_watch",
    };

    private static AnimeEntry? ReadEntry(JsonElement? x)
    {
        AnimeStatus? status = Text(x, "status") switch
        {
            "watching" => AnimeStatus.Watching,
            "plan_to_watch" => AnimeStatus.Planning,
            "completed" => AnimeStatus.Completed,
            "on_hold" => AnimeStatus.Paused,
            "dropped" => AnimeStatus.Dropped,
            _ => null,
        };
        if (status is not { } known) return null;
        var again = Yes(x, "is_rewatching");
        return new AnimeEntry(again ? AnimeStatus.Watching : known, Int(x, "num_episodes_watched") ?? Int(x, "num_watched_episodes") ?? 0, (Int(x, "score") ?? 0) * 10, again, false,
            DateTimeOffset.TryParse(Text(x, "updated_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null,
            DateOnly.TryParseExact(Text(x, "finish_date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) ? end : null);
    }
}
