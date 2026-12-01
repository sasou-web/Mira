using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;

namespace Mira.Jellyfin;

/// <summary>
/// What « Can download » (<see cref="HomeFamily.CanDownload"/>) carries besides TorLink (<see cref="TorLinkAccessAttribute"/>):
/// Jellyfin's « Manage subtitles », which its subtitle search, « Keep on Jellyfin » and a season's subtitles need (ogsas,
/// 2026-11-28 and 2026-12-01: a profile that may download has every download option, subtitles included).
/// </summary>
internal static class DownloadRights
{
    // When each account was last topped up (TopUpAsync): once every 10 minutes at most, the relay being asked every few seconds.
    private static readonly ConcurrentDictionary<string, DateTime> Tried = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Jellyfin's « Manage subtitles » of an account given with « Can download » (once), or taken back with it when the
    /// extension gave it; its whole policy read and sent back, as Jellyfin's dashboard does.
    /// </summary>
    public static async Task SubtitlesAsync(HttpClient client, IEnumerable<string> roots, IReadOnlyList<(string, string)> session, string userId, JsonObject user, bool download, CancellationToken cancellationToken)
    {
        var home = Plugin.Home;
        if (user["Policy"] is not JsonObject policy || home.SubtitlesGiven(userId) == download)
        {
            return;
        }

        var on = policy["EnableSubtitleManagement"] is JsonValue v && v.TryGetValue<bool>(out var flag) && flag;
        if (on != download)
        {
            policy["EnableSubtitleManagement"] = download;
            var (status, _) = await JellyfinLoopback.CallAsync(client, roots, HttpMethod.Post, $"Users/{userId}/Policy", session, policy.ToJsonString(), cancellationToken).ConfigureAwait(false);
            if (status is not ((int)HttpStatusCode.OK or (int)HttpStatusCode.NoContent))
            {
                return;
            }
        }

        home.SetSubtitlesGiven(userId, download);
    }

    /// <summary>
    /// An account let download that does not have « Manage subtitles » from the extension yet gets it as soon as its Mira
    /// asks for TorLink (GET /Mira/torlink, at each start), with the plugin's API key: no need for the administrator to
    /// open Family &amp; profiles again. Administrators untouched; nothing without the key.
    /// </summary>
    public static async Task TopUpAsync(HttpClient client, IEnumerable<string> roots, string? userId, CancellationToken cancellationToken)
    {
        if (userId is null || !Plugin.Home.CanDownload(userId) || Plugin.Home.SubtitlesGiven(userId) || Plugin.Invites.Key is not { } key)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (Tried.TryGetValue(userId, out var last) && now - last < TimeSpan.FromMinutes(10))
        {
            return;
        }

        Tried[userId] = now;
        var session = GuestAccounts.WithKey(key);
        var id = Uri.EscapeDataString(userId);
        var (status, text) = await JellyfinLoopback.CallAsync(client, roots, HttpMethod.Get, $"Users/{id}", session, null, cancellationToken).ConfigureAwait(false);
        if (status != (int)HttpStatusCode.OK || GuestAccounts.Parse(text) is not JsonObject user
            || (user["Policy"] as JsonObject)?["IsAdministrator"] is JsonValue admin && admin.TryGetValue<bool>(out var isAdmin) && isAdmin)
        {
            return;
        }

        await SubtitlesAsync(client, roots, session, id, user, true, cancellationToken).ConfigureAwait(false);
    }
}
