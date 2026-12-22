using System.IO;
using System.Reflection;
using System.Text;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mira.Core;
using Mira.Core.AnimeLists;

namespace Mira.Jellyfin;

/// <summary>
/// « Anime lists » in Jellyfin: hears what each account finishes (<see cref="AnimeKeeper"/> decides what to tick), sends
/// what waits, and keeps the table of the seasons, read again once a week. Nothing is asked of anyone, the table
/// included, until an account of this server connects a list.
/// </summary>
public sealed class AnimeListsService : IHostedService, IDisposable
{
    /// <summary>Mira's application on AniList, made by its maintainer: a public number (its secret is not used by this kind of sign-in).</summary>
    public const string AniListClient = "61054";
    private const string TableAddress = "https://github.com/anibridge/anibridge-mappings/releases/download/v3/mappings.min.json";
    private const int MaxTable = 64 * 1024 * 1024;
    private static readonly TimeSpan Tick = CheckTick.Or(TimeSpan.FromMinutes(1));
    private static readonly TimeSpan TableFor = TimeSpan.FromDays(7);
    /// <summary>Several episodes marked at once (a whole season) are sent once, by the last.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(3);

    private readonly IUserDataManager _userData;
    private readonly ILibraryManager _library;
    private readonly IHttpClientFactory _clients;
    private readonly IServiceProvider _services;
    private readonly ILogger<AnimeListsService> _logger;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly SemaphoreSlim _tableGate = new(1, 1);
    private readonly object _gate = new();
    private AnimeKeeper? _keeper;
    private Task? _loop;
    private DateTimeOffset _tableTried, _swept;

    public AnimeListsService(IUserDataManager userData, ILibraryManager library, IHttpClientFactory clients, IServiceProvider services, ILogger<AnimeListsService> logger)
    {
        _userData = userData; _library = library; _clients = clients; _services = services; _logger = logger;
    }

    // For the checks only (web.yml): stand-ins on this machine. Never set anywhere else.
    private static Uri? Stand(string variable) => Uri.TryCreate(Environment.GetEnvironmentVariable(variable), UriKind.Absolute, out var stand) && stand.IsLoopback ? stand : null;

    /// <summary>MyAnimeList's Client ID given when this extension was built; a check gives its own.</summary>
    private static string MalClient => Stand("MIRA_MAL_API") is not null ? "client-of-a-check"
        : typeof(AnimeListsService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(x => x.Key == "MiraMalClient")?.Value?.Trim() ?? "";

    /// <summary>Made the first time it is needed. Throws <see cref="FileHeldException"/> while another program holds its file.</summary>
    public AnimeKeeper Keeper
    {
        get
        {
            lock (_gate)
            {
                return _keeper ??= new AnimeKeeper(Plugin.Lists, Api, Plugin.ListsCache, () => DateTimeOffset.UtcNow)
                {
                    AniListClient = AniListClient, MalClient = MalClient,
                    Said = reason => _logger.LogInformation("Mira: anime lists, {Reason}", reason),
                };
            }
        }
    }

    // Jellyfin's own client for the Internet (its user agent, its proxy settings), as for its metadata.
    private AnimeSiteApi Api(string site) => site == AnimeSites.Mal
        ? new MalApi(_clients.CreateClient(NamedClient.Default), Stand("MIRA_MAL_API"), Stand("MIRA_MAL_API"))
        : new AniListApi(_clients.CreateClient(NamedClient.Default), Stand("MIRA_ANILIST_API"));

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _userData.UserDataSaved += OnUserDataSaved;
        _loop = Task.Run(() => LoopAsync(_stop.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _userData.UserDataSaved -= OnUserDataSaved;
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null) await Task.WhenAny(_loop, Task.Delay(Timeout.Infinite, cancellationToken)).ConfigureAwait(false);
    }

    public void Dispose() { _stop.Dispose(); _wake.Dispose(); _tableGate.Dispose(); }

    /// <summary>Something may be to send: looked at now, not at the next minute.</summary>
    public void Wake()
    {
        try { _wake.Release(); }
        catch (SemaphoreFullException) { }
    }

    // ——— What is finished ———

    /// <summary>
    /// Played to the end, or marked as watched. By the reasons' names: « PlaybackProgress » comes every ten seconds with an
    /// episode already past its end, « Import » is a library's history, neither is someone finishing an episode now.
    /// </summary>
    private void OnUserDataSaved(object? sender, UserDataSaveEventArgs e)
    {
        try
        {
            if (e.UserData is not { Played: true } || e.SaveReason.ToString() is not ("PlaybackFinished" or "TogglePlayed") || e.Item is not (Episode or Movie)) return;
            var user = e.UserId.ToString("N");
            var keeper = Keeper;
            if (!keeper.Store.Accounts.Contains(user)) return;
            if (e.Item is Episode episode)
            {
                if (episode.ParentIndexNumber is not { } season || episode.IndexNumber is not { } number || _library.GetItemById(episode.SeriesId) is not Series series) return;
                if (keeper.Finished(user, AnimeSeen.OfSeries(Work(series, series.DisplayOrder), season, Math.Max(number, episode.IndexNumberEnd ?? 0), keeper.Map))) Wake();
            }
            else if (keeper.Finished(user, AnimeSeen.OfFilm(Work(e.Item, null), keeper.Map))) Wake();
        }
        // The file held by another program: this one is not ticked, the next episode ticks what comes before it.
        catch (FileHeldException ex) { _logger.LogWarning("{Reason}", ex.Message); }
        // Never a failure in Jellyfin's own saving of what was watched.
        catch (Exception ex) when (ex is not OutOfMemoryException) { _logger.LogError(ex, "Mira: anime lists"); }
    }

    private static AnimeWork Work(BaseItem item, string? order) =>
        AnimeWork.Of(item.Id.ToString("N"), item.Name, key => item.ProviderIds?.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value, order, (item.Genres ?? []).Concat(item.Tags ?? []));

    // ——— The loop ———

    private async Task LoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (await _wake.WaitAsync(Tick, ct).ConfigureAwait(false)) await Task.Delay(Settle, ct).ConfigureAwait(false);
                try { await TurnAsync(ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogError(ex, "Mira: anime lists"); }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task TurnAsync(CancellationToken ct)
    {
        var keeper = Keeper;
        if (keeper.Store.Accounts.Count == 0) return;
        Sweep(keeper);
        await TableAsync(ct).ConfigureAwait(false);
        await keeper.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Once an hour: the keys of an account Jellyfin no longer has are forgotten.</summary>
    private void Sweep(AnimeKeeper keeper)
    {
        if (DateTimeOffset.UtcNow - _swept < TimeSpan.FromHours(1)) return;
        _swept = DateTimeOffset.UtcNow;
        // Not read, or none at all: nothing is known, nothing is forgotten.
        if (AccountPasswords.Read(_services.GetService<IUserManager>()) is not { Count: > 0 } accounts) return;
        var known = accounts.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var gone in keeper.Store.Accounts.Where(x => !known.Contains(x)).ToList()) keeper.Forget(gone);
    }

    // ——— The table of the seasons ———

    /// <summary>
    /// The table read from the cache, asked again of GitHub once a week (a public file, nothing about anyone is sent). When
    /// GitHub does not answer, the one kept goes on; without any, what was finished waits for it.
    /// </summary>
    public async Task TableAsync(CancellationToken ct)
    {
        if (Plugin.ListsCache is not { } folder) return;
        await _tableGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var keeper = Keeper;
            var file = Path.Combine(folder, "seasons.txt");
            if (keeper.Map is null && File.Exists(file))
            {
                using var kept = new StreamReader(file);
                Take(keeper, AnimeMap.Read(kept));
            }
            var old = !File.Exists(file) || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TableFor;
            if (keeper.Map is not null && !old || DateTimeOffset.UtcNow - _tableTried < CheckTick.Or(TimeSpan.FromMinutes(30))) return;
            _tableTried = DateTimeOffset.UtcNow;
            using var client = _clients.CreateClient(NamedClient.Default);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromMinutes(3));
            using var response = await client.GetAsync(Stand("MIRA_ANIME_MAP") ?? new Uri(TableAddress), HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxTable) throw new InvalidDataException("Table too long");
            using var body = new MemoryStream();
            await using (var stream = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await stream.ReadAsync(buffer, limit.Token).ConfigureAwait(false)) > 0)
                {
                    if (body.Length + read > MaxTable) throw new InvalidDataException("Table too long");
                    body.Write(buffer, 0, read);
                }
            }
            Directory.CreateDirectory(folder);
            var part = file + ".part";
            await using (var writer = new StreamWriter(part, false, new UTF8Encoding(false)) { NewLine = "\n" }) AnimeMap.Reduce(body.GetBuffer().AsSpan(0, (int)body.Length), writer);
            AnimeMap map;
            using (var reader = new StreamReader(part)) map = AnimeMap.Read(reader);
            // Another shape than the one Mira reads: the table kept goes on.
            if (map.Count == 0) throw new InvalidDataException("Table without a season");
            File.Move(part, file, true);
            Take(keeper, map);
            _logger.LogInformation("Mira: anime lists, {Count} seasons and films known", map.Count);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            _logger.LogInformation("Mira: anime lists, table of the seasons not read ({Reason})", ex.Message);
        }
        finally { _tableGate.Release(); }
    }

    private static void Take(AnimeKeeper keeper, AnimeMap map) { keeper.Map = map; keeper.Again(); }
}
