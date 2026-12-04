using System.Collections.Concurrent;
using System.Net;
using MediaBrowser.Common.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Mira.Core.Discover;

namespace Mira.Jellyfin;

/// <summary>
/// « Discover » (Windows, Mac, iPhone): the titles the library does not have, from TMDB, asked by this server only (ogsas,
/// 2026-12-04: the apps never contact TMDB). Any signed-in account: a closed list of read-only addresses
/// (<see cref="TmdbPaths"/>), Mira's key added here, the answers kept 12 hours in memory, the pictures relayed as they are.
/// TMDB sees this server's address, as when Jellyfin takes its metadata there.
/// </summary>
[ApiController]
[Authorize]
[Route("Mira/discover")]
public sealed class DiscoverController : ControllerBase
{
    /// <summary>
    /// Mira's key for TMDB's API (v3), made by Mira's maintainer for Mira (free, non-commercial use, with TMDB named in the
    /// apps). Public like Jellyfin's own: it opens nothing private, only TMDB's public catalogue.
    /// </summary>
    public const string MiraKey = "7833fa5d4c07e47bb5d1faa755006cf8";

    private const int MaxEntries = 600;
    private const int MaxJson = 4 * 1024 * 1024;
    private const int MaxPicture = 5 * 1024 * 1024;
    private static readonly TimeSpan Keep = TimeSpan.FromHours(12);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);
    private static readonly ConcurrentDictionary<string, (DateTime At, byte[] Body)> Answers = new(StringComparer.Ordinal);
    // A few requests at a time to TMDB, whatever the number of apps asking: well under its limits.
    private static readonly SemaphoreSlim Gate = new(4, 4);
    // Parameters that are Jellyfin's (the request's token), never passed on.
    private static readonly HashSet<string> Ours = new(StringComparer.OrdinalIgnoreCase) { "path", "ApiKey", "api_key" };

    private readonly IHttpClientFactory _clients;
    private readonly ILogger<DiscoverController> _logger;

    public DiscoverController(IHttpClientFactory clients, ILogger<DiscoverController> logger)
    {
        _clients = clients; _logger = logger;
    }

    // For the checks only (web.yml, tests): another key or a stand-in TMDB on this machine. Never set anywhere else.
    private static string Key => Environment.GetEnvironmentVariable("MIRA_TMDB_KEY") is { Length: > 0 } key ? key : MiraKey;

    private static Uri Server(string variable, string fallback) =>
        Uri.TryCreate(Environment.GetEnvironmentVariable(variable), UriKind.Absolute, out var stand) && stand.IsLoopback ? stand : new Uri(fallback);

    /// <summary>That this server has Discover (an app asks before showing its page: 404 = an extension too old).</summary>
    [HttpGet]
    public IActionResult State() => Ok(new { version = 1 });

    /// <summary>One of TMDB's answers, as TMDB gives it.</summary>
    [HttpGet("api")]
    public async Task<IActionResult> Api([FromQuery] string? path, CancellationToken cancellationToken)
    {
        var request = TmdbPaths.Api(path, Request.Query.Where(x => !Ours.Contains(x.Key)).Select(x => new KeyValuePair<string, string>(x.Key, x.Value.ToString())));
        if (request is null)
        {
            return BadRequest();
        }

        if (Answers.TryGetValue(request, out var kept) && DateTime.UtcNow - kept.At < Keep)
        {
            return File(kept.Body, "application/json");
        }

        var address = new Uri(Server("MIRA_TMDB_API", "https://api.themoviedb.org"), request + (request.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "api_key=" + Key);
        var (status, body, _) = await FetchAsync(address, MaxJson, "application/json", cancellationToken).ConfigureAwait(false);
        if (body is null)
        {
            return StatusCode((int)status);
        }

        if (Answers.Count >= MaxEntries)
        {
            foreach (var old in Answers.OrderBy(x => x.Value.At).Take(MaxEntries / 4).ToList())
            {
                Answers.TryRemove(old.Key, out _);
            }
        }

        Answers[request] = (DateTime.UtcNow, body);
        return File(body, "application/json");
    }

    /// <summary>A poster or a backdrop of TMDB (« /t/p/w342/abc.jpg »).</summary>
    [HttpGet("image")]
    public async Task<IActionResult> Image([FromQuery] string? path, CancellationToken cancellationToken)
    {
        if (TmdbPaths.Image(path) is not { } picture)
        {
            return BadRequest();
        }

        var (status, body, type) = await FetchAsync(new Uri(Server("MIRA_TMDB_IMAGES", "https://image.tmdb.org"), picture), MaxPicture, "image/", cancellationToken).ConfigureAwait(false);
        if (body is null)
        {
            return StatusCode((int)status);
        }

        Response.Headers.CacheControl = "private, max-age=604800";
        return File(body, type!);
    }

    private async Task<(HttpStatusCode Status, byte[]? Body, string? Type)> FetchAsync(Uri address, int max, string expected, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Limit);
        try
        {
            await Gate.WaitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (HttpStatusCode.GatewayTimeout, null, null);
        }

        try
        {
            // Jellyfin's own client for the Internet (its user agent, its proxy settings), as for its metadata.
            using var client = _clients.CreateClient(NamedClient.Default);
            using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            var type = response.Content.Headers.ContentType?.MediaType;
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return (HttpStatusCode.NotFound, null, null);
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                _logger.LogWarning("Discover: TMDB refused Mira's key ({Status})", (int)response.StatusCode);
                return (HttpStatusCode.BadGateway, null, null);
            }

            if (!response.IsSuccessStatusCode || type is null || !type.StartsWith(expected, StringComparison.OrdinalIgnoreCase)
                || response.RequestMessage?.RequestUri?.Host != address.Host || response.Content.Headers.ContentLength > max)
            {
                return (HttpStatusCode.BadGateway, null, null);
            }

            var body = await ReadAsync(response, max, limit.Token).ConfigureAwait(false);
            return body is null ? (HttpStatusCode.BadGateway, null, null) : (HttpStatusCode.OK, body, type);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return (HttpStatusCode.GatewayTimeout, null, null);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>The answer, null past <paramref name="max"/> bytes (a length not announced is counted as it comes).</summary>
    private static async Task<byte[]?> ReadAsync(HttpResponseMessage response, int max, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var copy = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (copy.Length + read > max)
            {
                return null;
            }

            copy.Write(buffer, 0, read);
        }

        return copy.ToArray();
    }
}
