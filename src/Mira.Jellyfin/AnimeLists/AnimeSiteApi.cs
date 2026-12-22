using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Mira.Core.AnimeLists;

namespace Mira.Jellyfin;

/// <summary>A site that did not do what was asked: why, and how long it wants to be left alone.</summary>
public sealed class AnimeSiteException(AnimeProblem problem, string message, TimeSpan? after = null) : IOException(message)
{
    public AnimeProblem Problem { get; } = problem;
    public TimeSpan? After { get; } = after;
}

/// <summary>Who a key belongs to, on the site.</summary>
public sealed record AnimeAccount(string Name, int Id, string? Format);

/// <summary>What a sign-in gave: the key, the one that renews it (MyAnimeList), when it ends.</summary>
public sealed record AnimeGrant(string Token, string? Refresh, DateTimeOffset? Ends);

/// <summary>
/// AniList or MyAnimeList, as the extension asks them for one account: its list, one entry, a search. Only ever asked
/// about anime the person watched, added or looks for (SECURITY.md); free of Jellyfin, for the tests.
/// </summary>
public abstract class AnimeSiteApi(HttpClient client)
{
    private const int MaxAnswer = 24 * 1024 * 1024;
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);
    protected HttpClient Client { get; } = client;

    public abstract string Site { get; }
    public abstract Task<AnimeAccount> WhoAsync(string token, CancellationToken ct);
    public abstract Task<List<AnimeListed>> ListAsync(string token, AnimeAccount account, CancellationToken ct);
    /// <summary>One anime as it is now, with the account's entry when it is on the list; null when the site has no such anime.</summary>
    public abstract Task<(AnimeTitle Title, AnimeEntry? Entry)?> GetAsync(string token, int anime, CancellationToken ct);
    public abstract Task<AnimeEntry> SaveAsync(string token, int anime, AnimeEntry entry, CancellationToken ct);
    public abstract Task RemoveAsync(string token, int anime, AnimeEntry entry, CancellationToken ct);
    public abstract Task<List<AnimeTitle>> SearchAsync(string token, string text, CancellationToken ct);

    /// <summary>One request: its JSON. A refusal, a site down or too many requests become an <see cref="AnimeSiteException"/>; null for a 404.</summary>
    protected async Task<JsonDocument?> SendAsync(HttpRequestMessage message, string? token, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        using (message)
        {
            if (token is not null) message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            message.Headers.Accept.ParseAdd("application/json");
            try
            {
                using var response = await Client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
                var body = await ReadAsync(response, limit.Token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound) return null;
                if (!response.IsSuccessStatusCode) throw Refusal(response, body);
                if (body.Length == 0) return JsonDocument.Parse("{}");
                return JsonDocument.Parse(body);
            }
            catch (HttpRequestException ex) { throw new AnimeSiteException(AnimeProblem.Down, $"{Site}: {ex.HttpRequestError}"); }
            catch (JsonException) { throw new AnimeSiteException(AnimeProblem.Down, $"{Site}: not JSON"); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new AnimeSiteException(AnimeProblem.Down, $"{Site}: no answer"); }
        }
    }

    /// <summary>What an error of the site means. Never its text in the message: it may quote what was sent.</summary>
    protected virtual AnimeSiteException Refusal(HttpResponseMessage response, byte[] body)
    {
        var status = (int)response.StatusCode;
        var after = response.Headers.RetryAfter is { } retry ? retry.Delta ?? (retry.Date is { } date ? date - DateTimeOffset.UtcNow : null) : null;
        if (after is { } a && (a < TimeSpan.FromSeconds(1) || a > TimeSpan.FromHours(1))) after = TimeSpan.FromMinutes(1);
        return status == 401 ? new(AnimeProblem.SignIn, $"{Site}: 401") : new(AnimeProblem.Down, $"{Site}: {status}", after ?? (status == 429 ? TimeSpan.FromMinutes(1) : null));
    }

    private static async Task<byte[]> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var copy = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (copy.Length + read > MaxAnswer) throw new JsonException("Too long");
            copy.Write(buffer, 0, read);
        }
        return copy.ToArray();
    }

    // ——— Reading JSON ———
    protected static JsonElement? Get(JsonElement? x, string name) => x is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v : null;
    protected static string? Text(JsonElement? x, string name) => Get(x, name) is { ValueKind: JsonValueKind.String } v && v.GetString() is { } s && s.Trim().Length > 0 ? s.Trim() : null;
    protected static int? Int(JsonElement? x, string name) => Get(x, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out var n) && Math.Abs(n) < int.MaxValue ? (int)Math.Round(n) : null;
    protected static double? Real(JsonElement? x, string name) => Get(x, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out var n) ? n : null;
    protected static bool Yes(JsonElement? x, string name) => Get(x, name) is { ValueKind: JsonValueKind.True };
    protected static IEnumerable<JsonElement> Each(JsonElement? x, string name) => Get(x, name) is { ValueKind: JsonValueKind.Array } v ? v.EnumerateArray() : [];
}
