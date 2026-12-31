using System.Collections;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mira.Core;

namespace Mira.Jellyfin;

/// <summary>
/// The episode order of each series picked from its files (<see cref="TvdbOrder"/>): once a series' episodes change
/// (added or removed), its files are compared with each of TheTVDB's orders, asked through TheTVDB's own plugin (its
/// key, its cache; nothing without it), and the series' « Display order » set to the one that fits, then the series
/// read again so that its titles follow. An order someone chose in Jellyfin is never changed; neither is a series
/// TheTVDB doesn't know. Looked at every 10 minutes, a few series at a time, never while anyone watches. What it
/// decided is kept beside the plugins' settings (<c>Mira.tvdb-orders.json</c>), so that each series is weighed again
/// only when its files change, or when it is identified (as another series, or at last).
/// </summary>
public sealed class TvdbOrders : IHostedService, IDisposable
{
    private static readonly TimeSpan Tick = CheckTick.Or(TimeSpan.FromMinutes(10));
    private const int PerTick = 5;
    /// <summary>A series is weighed once nothing has been added to it for this long: Jellyfin announces an episode before it is filed under its series.</summary>
    private static readonly TimeSpan Settled = Tick / 10;
    public static string? File { get; set; }

    private readonly ILibraryManager _library;
    private readonly ISessionManager _sessions;
    private readonly IFileSystem _fileSystem;
    private readonly IServiceProvider _services;
    private readonly TitleRefresh _refresh;
    private readonly ILogger<TvdbOrders> _logger;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    /// <summary>The series to weigh, the one whose files changed last first: what was just downloaded shows right soonest.</summary>
    private readonly List<Guid> _dirty = [];
    /// <summary>When each series to weigh changed last.</summary>
    private readonly Dictionary<Guid, long> _changed = [];
    /// <summary>The TheTVDB number each series had when weighed (0: none).</summary>
    private readonly Dictionary<Guid, int> _numbers = [];
    /// <summary>The series removed from the library since the last look: what was decided for them goes.</summary>
    private readonly HashSet<Guid> _gone = [];
    private readonly ReadOnce<Dictionary<string, Decision>> _decisions = new(Load);
    private bool _everything = true;
    private Task? _loop;

    /// <summary>
    /// For a series: how many files it had when weighed, the order Mira set ("" = aired), and whether its order is
    /// someone's own (chosen in Jellyfin before Mira looked, or changed there after): then never touched again.
    /// </summary>
    /// <summary>
    /// <paramref name="Reread"/>: its seasons and episodes forgot the previous order's ids when Mira switched it. Absent:
    /// still to do (switched by 0.9.14, or Jellyfin stopped in between). False: written by 0.9.15 to 0.9.32, which lost
    /// it at the next episode added though it was done: never read again for it.
    /// <paramref name="Number"/>: its TheTVDB number then (0: none). Absent: written by 0.9.35 or before.
    /// </summary>
    public sealed record Decision(int Files, string Order, bool Theirs = false, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Reread = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Number = null);

    public TvdbOrders(ILibraryManager library, ISessionManager sessions, IFileSystem fileSystem, IServiceProvider services, TitleRefresh refresh, ILogger<TvdbOrders> logger)
    {
        _library = library; _sessions = sessions; _fileSystem = fileSystem; _services = services; _refresh = refresh; _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _library.ItemAdded += OnChanged;
        _library.ItemRemoved += OnRemoved;
        _library.ItemUpdated += OnUpdated;
        _loop = Task.Run(() => LoopAsync(_stop.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _library.ItemAdded -= OnChanged;
        _library.ItemRemoved -= OnRemoved;
        _library.ItemUpdated -= OnUpdated;
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null) await Task.WhenAny(_loop, Task.Delay(Timeout.Infinite, cancellationToken)).ConfigureAwait(false);
    }

    public void Dispose() => _stop.Dispose();

    private void OnChanged(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is not Episode { IsVirtualItem: false } episode) return;
        // A new episode is announced before its SeriesId is set (a new series' first scan): found by its folders instead.
        var series = episode.SeriesId != Guid.Empty ? episode.SeriesId : episode.FindSeriesId();
        lock (_gate)
        {
            // Not found either (an episode already removed from its series): every series weighed again, an unchanged one costs nothing.
            if (series == Guid.Empty) _everything = true;
            else First(series);
        }
    }

    /// <summary>
    /// A series removed, then put back in the same folder, has the same id in Jellyfin and no order any more: weighed as a new
    /// one. With the decision kept, that missing order passed for someone's own choice, and stayed for good.
    /// </summary>
    private void OnRemoved(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is Series series) lock (_gate) _gone.Add(series.Id);
        OnChanged(sender, e);
    }

    /// <summary>A series identified, or identified as another one: its files may fit another order, though none changed.</summary>
    private void OnUpdated(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is not Series series || NumberOf(series) is not (> 0 and var number)) return;
        lock (_gate) if (_numbers.TryGetValue(series.Id, out var weighed) && weighed != number) First(series.Id);
    }

    private void First(Guid series)
    {
        _dirty.Remove(series);
        _dirty.Insert(0, series);
        _changed[series] = Environment.TickCount64;
    }

    private static int NumberOf(Series series) => int.TryParse(series.GetProviderId(MetadataProvider.Tvdb), out var number) ? number : 0;

    private async Task LoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(Tick);
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                try { await TickAsync(ct).ConfigureAwait(false); }
                catch (Exception ex) when (!ct.IsCancellationRequested) { _logger.LogError(ex, "Mira: TheTVDB episode order"); }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        // While Jellyfin scans, a series may not have its files or its TheTVDB number yet: weighed then, it kept the wrong
        // order until its files changed again.
        if (_library.IsScanRunning || _sessions.Sessions.Any(s => s.NowPlayingItem is not null) || Tvdb() is not { } tvdb) return;
        // Held by another program: thrown before any series is taken, all weighed at a next tick. Taken for empty, each
        // order Mira set would pass for someone's own, and never follow the files again.
        _ = _decisions.Value;
        List<Guid> next;
        lock (_gate)
        {
            // « | »: every one of them goes, not only the first.
            if (_gone.Aggregate(false, (any, id) => _decisions.Value.Remove(id.ToString("N")) | any)) Save();
            _gone.Clear();
            // After a start of Jellyfin, every series once: one that didn't change since it was weighed costs nothing.
            if (_everything)
            {
                // GetItemsResult, not GetItemList: its return type changed in 12.x (MissingMethodException), see Bindings in web.yml.
                // The latest added first (a pack placed the day before the update waits minutes, not hours, behind a big library).
                foreach (var series in _library.GetItemsResult(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.Series], Recursive = true }).Items.OrderByDescending(x => x.DateCreated))
                    if (!_dirty.Contains(series.Id)) _dirty.Add(series.Id);
                _everything = false;
            }
            var now = Environment.TickCount64;
            next = _dirty.Where(x => !_changed.TryGetValue(x, out var at) || now - at >= Settled.TotalMilliseconds).Take(PerTick).ToList();
            foreach (var id in next) { _dirty.Remove(id); _changed.Remove(id); }
        }
        foreach (var id in next)
        {
            ct.ThrowIfCancellationRequested();
            var done = false;
            try { done = _library.GetItemById(id) is not Series series || await WeighAsync(series, tvdb, ct).ConfigureAwait(false); }
            // One series that fails never costs the others their turn, nor its own: tried again after them.
            catch (Exception ex) when (!ct.IsCancellationRequested) { _logger.LogError(ex, "Mira: TheTVDB episode order of {Id}", id); }
            if (!done) lock (_gate) if (!_dirty.Contains(id)) _dirty.Add(id);
        }
    }

    /// <summary>The series weighed and its order set when another fits; false when TheTVDB could not be asked (tried again later).</summary>
    private async Task<bool> WeighAsync(Series series, (object Manager, MethodInfo Episodes) tvdb, CancellationToken ct)
    {
        var key = series.Id.ToString("N");
        var number = NumberOf(series);
        Decision? before;
        lock (_gate) { _decisions.Value.TryGetValue(key, out before); _numbers[series.Id] = number; }
        var current = series.DisplayOrder ?? "";
        var files = _library.GetItemsResult(new InternalItemsQuery { AncestorIds = [series.Id], IncludeItemTypes = [BaseItemKind.Episode], IsVirtualItem = false, Recursive = true }).Items
            .OfType<Episode>().Where(x => x.ParentIndexNumber is >= 1 && x.IndexNumber is >= 1)
            .SelectMany(x => Enumerable.Range(x.IndexNumber!.Value, Math.Max(1, (x.IndexNumberEnd ?? x.IndexNumber!.Value) - x.IndexNumber!.Value + 1)).Select(e => (x.ParentIndexNumber!.Value, e)))
            .Distinct().ToList();
        if (before is { Theirs: true }) return true;
        // Chosen by someone in Jellyfin (or by Mira and then changed there): theirs.
        if (before is null ? current.Length > 0 : current != before.Order) { Remember(key, new Decision(files.Count, current, Theirs: true)); return true; }
        // Switched by Mira, its seasons and episodes not yet made to forget the previous order: their titles stayed.
        if (before is { Theirs: false, Order.Length: > 0, Reread: null })
        {
            await RereadAsync(series, current, ct).ConfigureAwait(false);
            Remember(key, before with { Reread = true });
            return true;
        }
        // Its number is only noted when it wasn't kept yet: the order it had with these files stays.
        if (before is not null && before.Files == files.Count && (before.Number is null || before.Number == number))
        {
            if (before.Number is null) Remember(key, before with { Number = number });
            return true;
        }
        if (files.Count == 0 || number <= 0) { Remember(key, new Decision(files.Count, current, Reread: before?.Reread, Number: number)); return true; }
        var language = series.GetPreferredMetadataLanguage() ?? "en";
        var orders = new Dictionary<string, IReadOnlyCollection<(int Season, int Episode)>>();
        if (await EpisodesAsync(tvdb, number, language, "", ct).ConfigureAwait(false) is not { } aired) return false;
        orders[""] = aired;
        // Every file in the aired order: no need to ask for the others.
        if (!files.All(aired.Contains))
        {
            foreach (var order in TvdbOrder.Orders.Skip(1))
            {
                // Not known for now is not « no such order »: the series would leave the order that fits it.
                if (await EpisodesAsync(tvdb, number, language, order, ct).ConfigureAwait(false) is not { } episodes) return false;
                if (episodes.Count > 0) orders[order] = episodes;
            }
        }
        var chosen = TvdbOrder.Best(files, orders, current) ?? "";
        // Its order already, read again when it was set: not once more for an episode added (what someone wrote by hand would go).
        if (chosen == current) { Remember(key, new Decision(files.Count, chosen, Reread: before?.Reread, Number: number)); return true; }
        series.DisplayOrder = chosen;
        await series.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, ct).ConfigureAwait(false);
        // Kept at once: stopped before the end, the order would pass for someone's own; the rest is done at the next pass.
        Remember(key, new Decision(files.Count, chosen, Number: number));
        await RereadAsync(series, chosen, ct).ConfigureAwait(false);
        Remember(key, new Decision(files.Count, chosen, Reread: true, Number: number));
        _logger.LogInformation("Mira: {Series} shown in TheTVDB's {Order} order, which fits its {Files} files", series.Name, TvdbOrder.SeasonType(chosen), files.Count);
        return true;
    }

    /// <summary>
    /// A series read again in its new order. TheTVDB's plugin reads a season or an episode by the TheTVDB id it already
    /// has, whatever the order (Monogatari on the Dell, 2026-11-19: seasons 2 to 7 kept the aired order's names and
    /// titles, only the seasons the aired order lacks followed). So its seasons and episodes forget their TheTVDB id, and
    /// the episodes « not in your library » of the previous order go: the plugin adds those of the new one once the series
    /// is read again (<see cref="TitleRefresh"/> tells it the refresh ended). Its files are not touched.
    /// </summary>
    private async Task RereadAsync(Series series, string order, CancellationToken ct)
    {
        var tvdb = MetadataProvider.Tvdb.ToString();
        var items = _library.GetItemsResult(new InternalItemsQuery { AncestorIds = [series.Id], IncludeItemTypes = [BaseItemKind.Season, BaseItemKind.Episode], Recursive = true }).Items;
        var gone = 0;
        // Episodes before seasons: a virtual season goes with its episodes already gone.
        foreach (var item in items.OrderBy(x => x is Season))
        {
            ct.ThrowIfCancellationRequested();
            if (item.IsVirtualItem)
            {
                if (_library.GetItemById(item.Id) is null) continue;
                _library.DeleteItem(item, new DeleteOptions { DeleteFileLocation = false });
                gone++;
            }
            else if (item.ProviderIds.Remove(tvdb)) await item.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, ct).ConfigureAwait(false);
        }
        // Without reading its extras again all at once (TitleRefresh): a franchise's textless credits, for one.
        _refresh.Queue(series, new MetadataRefreshOptions(new DirectoryService(_fileSystem))
        {
            MetadataRefreshMode = MetadataRefreshMode.FullRefresh, ImageRefreshMode = MetadataRefreshMode.Default, ReplaceAllMetadata = true, ReplaceAllImages = false,
        }, RefreshPriority.Normal);
        _logger.LogInformation("Mira: {Series} read again in TheTVDB's {Order} order ({Gone} missing episodes of the previous order removed)", series.Name, TvdbOrder.SeasonType(order), gone);
    }

    /// <summary>TheTVDB's plugin as Jellyfin runs it, and its method that lists a series' episodes in an order; null without it.</summary>
    private (object Manager, MethodInfo Episodes)? Tvdb()
    {
        try
        {
            // After Jellyfin restarts through its API (System/Restart), the process keeps the plugin's previous load too, unknown
            // to the new services: the one they resolve, the latest load first.
            foreach (var type in AppDomain.CurrentDomain.GetAssemblies().Where(x => x.GetName().Name == "Jellyfin.Plugin.Tvdb").Reverse()
                .Select(x => x.GetType("Jellyfin.Plugin.Tvdb.TvdbClientManager", false)).OfType<Type>())
            {
                var method = type.GetMethod("GetSeriesEpisodesAsync", [typeof(int), typeof(string), typeof(string), typeof(CancellationToken)]);
                if (method is not null && _services.GetService(type) is { } manager) return (manager, method);
            }
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogDebug(ex, "Mira: TheTVDB's plugin"); return null; }
    }

    /// <summary>
    /// A series' episodes in one of TheTVDB's orders (season, number); empty when TheTVDB has no such order for it (none, or
    /// its refusal of the request: 400, 404), null when it could not be asked (no answer, a time-out, an error of its own).
    /// </summary>
    private async Task<List<(int Season, int Episode)>?> EpisodesAsync((object Manager, MethodInfo Episodes) tvdb, int id, string language, string order, CancellationToken ct)
    {
        try
        {
            var task = (Task)tvdb.Episodes.Invoke(tvdb.Manager, [id, language, TvdbOrder.SeasonType(order), ct])!;
            await task.ConfigureAwait(false);
            var data = task.GetType().GetProperty("Result")?.GetValue(task);
            var list = new List<(int Season, int Episode)>();
            if (data?.GetType().GetProperty("Episodes")?.GetValue(data) is not IEnumerable episodes) return list;
            foreach (var episode in episodes)
            {
                var type = episode?.GetType();
                if (Number(type?.GetProperty("SeasonNumber")?.GetValue(episode)) is { } season && Number(type?.GetProperty("Number")?.GetValue(episode)) is { } number) list.Add((season, number));
            }
            return list;
        }
        // A time-out is a cancellation too, not Jellyfin's stop: let through, it would end the loop.
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "Mira: TheTVDB's {Order} order of {Id}", TvdbOrder.SeasonType(order), id);
            return order.Length > 0 && ex.GetType().GetProperty("StatusCode")?.GetValue(ex) is 400 or 404 ? [] : null;
        }
    }

    private static int? Number(object? value) => value switch { int x => x, long x => (int)x, double x => (int)x, _ => null };

    private static Dictionary<string, Decision> Load()
    {
        try { return ServerFile.Read(File) is { } text ? JsonSerializer.Deserialize<Dictionary<string, Decision>>(text) ?? [] : []; }
        catch (JsonException) { return []; }
    }

    private void Remember(string key, Decision decision)
    {
        lock (_gate)
        {
            _decisions.Value[key] = decision;
            Save();
        }
    }

    private void Save()
    {
        if (File is null) return;
        try
        {
            var temp = File + ".tmp";
            System.IO.File.WriteAllText(temp, JsonSerializer.Serialize(_decisions.Value));
            System.IO.File.Move(temp, File, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _logger.LogWarning(ex, "Mira: TheTVDB episode orders not saved"); }
    }
}
