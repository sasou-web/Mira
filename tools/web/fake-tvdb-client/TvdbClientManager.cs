using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.Tvdb;

/// <summary>Registered as the real plugin registers its own: one for Jellyfin, which Mira asks Jellyfin's services for.</summary>
public sealed class Registrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost) =>
        serviceCollection.AddSingleton<TvdbClientManager>();
}

/// <summary>One episode as TheTVDB's SDK gives it: the properties Mira reads.</summary>
public sealed record EpisodeBaseRecord(int? SeasonNumber, int? Number);

/// <summary>A series' episodes in one order, as the SDK's « extended » episodes page.</summary>
public sealed record SeriesEpisodes(IReadOnlyList<EpisodeBaseRecord> Episodes);

/// <summary>A refusal of TheTVDB as its SDK throws it: the HTTP status in <see cref="StatusCode"/>.</summary>
public sealed class SeriesException(int statusCode) : Exception($"TheTVDB answered {statusCode}")
{
    public int StatusCode { get; } = statusCode;
}

/// <summary>TheTVDB, as the real plugin's client asks it, for the test series only.</summary>
public sealed class TvdbClientManager
{
    /// <summary>« Ordre Test »: its folder says so (tools/web/media.sh).</summary>
    public const int OrdreTest = 424242;

    private static readonly Dictionary<string, (int Season, int Episode)[]> Orders = new(StringComparer.Ordinal)
    {
        // Its files are S01E01, S01E02 and S02E01: only two of three in the aired order, all of them on the DVDs. S02E06 has
        // just aired: TheTVDB has not numbered it on the DVDs yet.
        ["official"] = [(1, 1), (2, 1), (2, 2), (2, 3), (2, 4), (2, 5), (2, 6)],
        ["dvd"] = [(1, 1), (1, 2), (1, 3), (1, 4), (1, 5), (2, 1), (2, 2), (2, 3), (2, 4), (2, 5)],
    };

    /// <summary>
    /// Written by tools/extension/check.mjs beside the test media (web.yml mounts them there) while TheTVDB is meant to
    /// fail on every order but the aired one: « error » (it answers nothing) or « timeout ».
    /// </summary>
    private const string Down = "/media/tvdb-down.txt";

    /// <summary>Asked by Mira (TvdbOrders) once for each order; an order TheTVDB lacks for the series: none of its episodes, or a 404 (« alttwo »).</summary>
    public async Task<SeriesEpisodes> GetSeriesEpisodesAsync(int tvdbId, string language, string seasonType, CancellationToken cancellationToken)
    {
        // As the real one, its failures come from the awaited answer.
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        if (seasonType == "alttwo") throw new SeriesException(404);
        if (seasonType != "official" && File.Exists(Down))
            throw File.ReadAllText(Down).Trim() == "timeout" ? new TaskCanceledException("The request timed out.") : new HttpRequestException("TheTVDB is down.");
        var episodes = tvdbId == OrdreTest && Orders.TryGetValue(seasonType, out var list) ? list.Select(x => new EpisodeBaseRecord(x.Season, x.Episode)).ToList() : [];
        return new SeriesEpisodes(episodes);
    }
}
