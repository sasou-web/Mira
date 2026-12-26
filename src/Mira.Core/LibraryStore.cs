using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Mira.Core;

public sealed class LibraryStore
{
    private readonly string _connectionString, _path;
    private readonly object _gate = new();
    /// <summary>Jellyfin's default "maximum resume percentage".</summary>
    public const double WatchedThreshold = .9;
    public LibraryStore(string directory, string profile)
    {
        Directory.CreateDirectory(directory);
        _path = PathFor(directory, profile);
        _connectionString = ConnectionString(_path);
        // A damaged file (power cut, failing disk) would refuse this account at every start: a damaged header fails at
        // once, a damaged page only in the query that reads it, hence every page checked first. Everything in it but the
        // reports not yet sent comes back from Jellyfin, so a fresh one replaces it and the damaged copy is kept beside.
        try { CreateSchema(); CheckPages(); Prune(DateTimeOffset.UtcNow - CacheLifetime); }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 11 or 26 || Unreadable(ex)) { SetAside(); CreateSchema(); }
    }
    /// <summary>
    /// A part of the file the disk can no longer read (SQLITE_IOERR_READ; SQLITE_IOERR_CORRUPTFS on macOS). quick_check
    /// reports such a page in its text, but not the first one, which every query reads. Not a full disk or a lock: those
    /// leave the file as it is.
    /// </summary>
    private static bool Unreadable(SqliteException ex) => ex.SqliteExtendedErrorCode is 266 or 8458;
    private static string PathFor(string directory, string profile) =>
        Path.Combine(directory, $"library-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profile)))[..24]}.db");
    private static string ConnectionString(string path) => new SqliteConnectionStringBuilder { DataSource = path }.ToString();
    /// <summary>
    /// Deletes the cache of one profile (pages, local progress, reports not sent yet), its journal and the copies set
    /// aside as damaged; nothing of another. Its store must no longer be in use. False when a file stayed (still open).
    /// </summary>
    public static bool Delete(string directory, string profile)
    {
        if (!Directory.Exists(directory)) return true;
        var path = PathFor(directory, profile); var name = Path.GetFileName(path);
        // Connections the pool keeps open would hold the file on Windows.
        using (var pooled = new SqliteConnection(ConnectionString(path))) SqliteConnection.ClearPool(pooled);
        var deleted = true;
        // The database, its journal (-wal, -shm) and its damaged copies (.bad-…) all start with its name.
        foreach (var file in Directory.EnumerateFiles(directory, name + "*").Where(x => Path.GetFileName(x).StartsWith(name, StringComparison.Ordinal)))
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { deleted = false; }
        }
        return deleted;
    }
    /// <summary>Where this opening set aside a database SQLite could not read; null when it was intact.</summary>
    public string? DamagedCopy { get; private set; }
    private void CreateSchema()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS cache (key TEXT PRIMARY KEY, json TEXT NOT NULL, updated TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS progress (item TEXT PRIMARY KEY, ticks INTEGER NOT NULL, updated TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS completed (item TEXT PRIMARY KEY, updated TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS episode (item TEXT PRIMARY KEY, series TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS outbox (id INTEGER PRIMARY KEY AUTOINCREMENT, kind TEXT NOT NULL, session TEXT NOT NULL, item TEXT NOT NULL, json TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS outbox_item ON outbox(item);
            """;
        cmd.ExecuteNonQuery();
    }
    /// <summary>Reads every page once. SQLite describes the damage it finds in the result instead of raising it.</summary>
    private void CheckPages()
    {
        using var db = Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "PRAGMA quick_check(1)";
        if (cmd.ExecuteScalar() is not "ok") throw new SqliteException("The library cache failed its quick check.", 11);
    }
    private void SetAside()
    {
        using (var pooled = new SqliteConnection(_connectionString)) SqliteConnection.ClearPool(pooled);
        DamagedCopy = $"{_path}.bad-{DateTime.UtcNow:yyyyMMddHHmmss}";
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            if (File.Exists(_path + suffix)) File.Move(_path + suffix, DamagedCopy + suffix, overwrite: true);
    }
    /// <summary>Pages kept for an offline start: each filter, library and sort has its own, so unused ones expire.</summary>
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromDays(30);
    /// <summary>
    /// What <see cref="Prune"/> never forgets: the home page and what a start draws with it (<see cref="KeptHome"/>), the
    /// resume row, the playback history, the titles taken out of it, the tracks chosen in each series, the account's choices
    /// (<see cref="AccountChoices"/>), the recent searches.
    /// </summary>
    public static IReadOnlyList<string> Spared { get; } = ["home", "resume", "recent-playback", "resume-hidden", "series-tracks", AccountChoices.Kept, Core.RecentSearches.Key, .. KeptHome.Keys];
    /// <summary>
    /// Forgets cached pages, and local positions already delivered, not updated since <paramref name="before"/>.
    /// What is <see cref="Spared"/> and anything still waiting to be sent stay.
    /// </summary>
    public int Prune(DateTimeOffset before)
    {
        lock (_gate)
        {
            using var db = Open(); using var cmd = db.CreateCommand();
            var spared = string.Join(", ", Spared.Select((_, i) => "$kept" + i));
            cmd.CommandText = $"""
                DELETE FROM cache WHERE updated < $before AND key NOT IN ({spared});
                DELETE FROM progress WHERE updated < $before AND item NOT IN (SELECT item FROM outbox);
                DELETE FROM completed WHERE updated < $before AND item NOT IN (SELECT item FROM outbox);
                DELETE FROM episode WHERE item NOT IN (SELECT item FROM progress UNION SELECT item FROM completed UNION SELECT item FROM outbox);
                """;
            cmd.Parameters.AddWithValue("$before", before.ToUniversalTime().ToString("O"));
            for (var i = 0; i < Spared.Count; i++) cmd.Parameters.AddWithValue("$kept" + i, Spared[i]);
            _known.Clear();
            return cmd.ExecuteNonQuery();
        }
    }
    private SqliteConnection Open() { var db = new SqliteConnection(_connectionString); db.Open(); return db; }
    /// <summary>
    /// What each page holds on disk, as this store last read or wrote it. A background refresh finding the same titles
    /// does not write them again (the home page of a large library is megabytes), except once a day, so that a page
    /// still in use never reaches <see cref="CacheLifetime"/>.
    /// </summary>
    private readonly Dictionary<string, (byte[] Hash, DateTimeOffset Written)> _known = [];
    private static readonly TimeSpan Rewrite = TimeSpan.FromDays(1);
    public void Save<T>(string key, T value)
    {
        // The bytes once (GPT-F06): a page the same as on disk costs no text of megabytes to find it out.
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, Json.Options);
        var hash = SHA256.HashData(bytes); var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            if (_known.TryGetValue(key, out var known) && known.Hash.AsSpan().SequenceEqual(hash) && now - known.Written < Rewrite) return;
            using var db = Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = "INSERT OR REPLACE INTO cache VALUES ($key,$json,$at)";
            cmd.Parameters.AddWithValue("$key", key); cmd.Parameters.AddWithValue("$json", Encoding.UTF8.GetString(bytes));
            cmd.Parameters.AddWithValue("$at", now.ToString("O")); cmd.ExecuteNonQuery();
            _known[key] = (hash, now);
        }
    }
    public T? Load<T>(string key)
    {
        lock (_gate)
        {
            using var db = Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT json, updated FROM cache WHERE key=$key"; cmd.Parameters.AddWithValue("$key", key);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return default;
            var text = reader.GetString(0);
            if (DateTimeOffset.TryParse(reader.GetString(1), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var written))
                _known[key] = (SHA256.HashData(Encoding.UTF8.GetBytes(text)), written);
            return JsonSerializer.Deserialize<T>(text, Json.Options);
        }
    }
    /// <summary>
    /// Forgets these entries of the cache; saved again, each one is written even with the value this store last wrote.
    /// --server-check forgets <see cref="KeptHome.Keys"/> to open an account as a cache written before 2026-12-06 does:
    /// « Recently added » and the resume row only, no libraries nor filters' choices.
    /// </summary>
    public void Forget(IEnumerable<string> keys)
    {
        var forgotten = keys.Distinct(StringComparer.Ordinal).ToList();
        if (forgotten.Count == 0) return;
        lock (_gate)
        {
            using var db = Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = $"DELETE FROM cache WHERE key IN ({string.Join(", ", forgotten.Select((_, i) => "$key" + i))})";
            for (var i = 0; i < forgotten.Count; i++) cmd.Parameters.AddWithValue("$key" + i, forgotten[i]);
            cmd.ExecuteNonQuery();
            foreach (var key in forgotten) _known.Remove(key);
        }
    }
    /// <summary>A report to send, kept until Jellyfin has it; <paramref name="recordedAt"/>: now (another time for tests).</summary>
    public void Enqueue(string kind, PlaybackReport report, DateTimeOffset? recordedAt = null)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction();
            // Replace only the tail progress row. A new id avoids deleting a newer update when an in-flight request completes.
            if (kind == "progress")
            {
                using var coalesce = db.CreateCommand(); coalesce.Transaction = tx;
                coalesce.CommandText = "DELETE FROM outbox WHERE id=(SELECT MAX(id) FROM outbox) AND kind='progress' AND session=$session";
                coalesce.Parameters.AddWithValue("$session", report.PlaySessionId); coalesce.ExecuteNonQuery();
            }
            using var cmd = db.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO outbox(kind,session,item,json) VALUES($kind,$session,$item,$json); INSERT OR REPLACE INTO progress VALUES($item,$ticks,$at)";
            // A completed playback is one durable transaction: stop first, then mark watched.
            // Keep two outbox entries so a failed watched request never replays a successful stop.
            var completed = kind == "complete";
            cmd.Parameters.AddWithValue("$kind", completed ? "stop" : kind); cmd.Parameters.AddWithValue("$session", report.PlaySessionId);
            cmd.Parameters.AddWithValue("$item", report.ItemId); cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(report, Json.Options));
            cmd.Parameters.AddWithValue("$ticks", completed ? 0 : report.PositionTicks); cmd.Parameters.AddWithValue("$at", (recordedAt ?? DateTimeOffset.UtcNow).ToUniversalTime().ToString("O"));
            cmd.ExecuteNonQuery();
            if (completed)
            {
                cmd.CommandText = "INSERT INTO outbox(kind,session,item,json) VALUES('watched',$session,$item,$json); INSERT OR REPLACE INTO completed VALUES($item,$at)";
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }
    public PendingReport? Peek()
    {
        lock (_gate)
        {
            using var db = Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT id,kind,json FROM outbox ORDER BY id LIMIT 1";
            using var reader = cmd.ExecuteReader();
            return reader.Read() ? new PendingReport(reader.GetInt64(0), reader.GetString(1), JsonSerializer.Deserialize<PlaybackReport>(reader.GetString(2), Json.Options)!) : null;
        }
    }
    public void Acknowledge(long id)
    {
        lock (_gate)
        {
            using var db = Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "DELETE FROM outbox WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id); cmd.ExecuteNonQuery();
        }
    }
    /// <summary>
    /// The reports of a title waiting to be sent: when this device last recorded one (where it was left here), and the
    /// last of them in the queue. Null when none waits, or when Mira forgot where it was left (marked watched or not).
    /// </summary>
    public (DateTimeOffset RecordedAt, long Through)? Waiting(string itemId)
    {
        lock (_gate)
        {
            using var db = Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT updated, (SELECT MAX(id) FROM outbox WHERE item=$item) FROM progress WHERE item=$item";
            cmd.Parameters.AddWithValue("$item", itemId);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read() || reader.IsDBNull(1)) return null;
            return (DateTimeOffset.Parse(reader.GetString(0), System.Globalization.CultureInfo.InvariantCulture), reader.GetInt64(1));
        }
    }
    /// <summary>Takes a title's waiting reports out of the queue, up to <paramref name="through"/> (later ones are a new playback): how many.</summary>
    public int Drop(string itemId, long through)
    {
        lock (_gate)
        {
            using var db = Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "DELETE FROM outbox WHERE item=$item AND id<=$through";
            cmd.Parameters.AddWithValue("$item", itemId); cmd.Parameters.AddWithValue("$through", through);
            return cmd.ExecuteNonQuery();
        }
    }
    /// <summary>
    /// A title's waiting reports go to Jellyfin from now on: its last play there becomes theirs, which must not read as
    /// a play elsewhere if the sending stops halfway (<see cref="Waiting"/> is dated <paramref name="now"/>). Its end is
    /// dated with it: left at its old date, it counted as before a new playback, and a film finished offline showed
    /// unwatched on its kept copy (2026-12-21). An end followed by another playback stays before it.
    /// </summary>
    public void Sending(string itemId, DateTimeOffset now)
    {
        lock (_gate)
        {
            using var db = Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "UPDATE completed SET updated=$at WHERE item=$item AND updated >= (SELECT updated FROM progress WHERE item=$item); UPDATE progress SET updated=$at WHERE item=$item";
            cmd.Parameters.AddWithValue("$item", itemId); cmd.Parameters.AddWithValue("$at", now.ToUniversalTime().ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }
    /// <summary>
    /// Drops the local resume point, e.g. after marking a title watched or unwatched from Mira, and a « watched » of an
    /// earlier end still waiting to be sent: sent later, it would undo the « unwatched » just marked (GPT-G02). Its
    /// reports of the playback itself (« stop ») still go. A series takes its episodes with it, whatever
    /// <see cref="RememberPlayback"/> learned of them: marked unwatched, those seen here stayed so on their kept copies,
    /// and one finished offline became watched again (B1-8).
    /// </summary>
    public void ForgetProgress(string itemId)
    {
        lock (_gate)
        {
            using var db = Open();
            // Played before Mira 1.0.0, which did not write down their series: those the playback history still knows.
            foreach (var played in RecentPlayback()) if (played.SeriesId == itemId) RememberSeries(db, played);
            using var cmd = db.CreateCommand();
            const string these = "(item=$item OR item IN (SELECT item FROM episode WHERE series=$item))";
            cmd.CommandText = $"DELETE FROM progress WHERE {these}; DELETE FROM completed WHERE {these}; DELETE FROM outbox WHERE {these} AND kind='watched'";
            cmd.Parameters.AddWithValue("$item", itemId); cmd.ExecuteNonQuery();
            Save("recent-playback", RecentPlayback().Where(x => x.Id != itemId && x.SeriesId != itemId).ToList());
            Save("resume", (Load<List<MediaItem>>("resume") ?? []).Where(x => x.Id != itemId && x.SeriesId != itemId).ToList());
        }
    }
    /// <summary>The series an episode played here belongs to: its reports only name the episode.</summary>
    private static void RememberSeries(SqliteConnection db, MediaItem episode)
    {
        if (episode.SeriesId is not { Length: > 0 } series) return;
        using var cmd = db.CreateCommand(); cmd.CommandText = "INSERT OR REPLACE INTO episode VALUES($item,$series)";
        cmd.Parameters.AddWithValue("$item", episode.Id); cmd.Parameters.AddWithValue("$series", series); cmd.ExecuteNonQuery();
    }
    public List<MediaItem> RecentPlayback() => Load<List<MediaItem>>("recent-playback") ?? [];
    /// <summary>
    /// Home as a refresh that reached Jellyfin draws it, kept for the next start (<see cref="KeptHome"/>): « Recently
    /// added », the resume row, the next episodes, what the account played lately anywhere (<paramref name="playedLately"/>
    /// null: Jellyfin did not say, the last answer stays) and the rows above the grid.
    /// </summary>
    public void SaveHome(ItemsResult home, List<MediaItem> resume, List<MediaItem> nextUp, List<MediaItem>? playedLately, Dictionary<string, List<MediaItem>> shelves)
    {
        Save("home", home); Save("resume", resume); Save(KeptHome.NextUpKey, nextUp); Save(KeptHome.ShelvesKey, shelves);
        if (playedLately is not null) Save(KeptHome.PlayedLatelyKey, playedLately);
    }
    /// <summary>Everything a start draws before Jellyfin answers, read at once (one lock: no refresh writes halfway through).</summary>
    public KeptHome ReadHome()
    {
        lock (_gate)
        {
            var grouping = Load<KeptGrouping>(KeptHome.GroupingKey);
            return new KeptHome
            {
                Home = Load<ItemsResult>("home"), Resume = Load<List<MediaItem>>("resume") ?? [], NextUp = Load<List<MediaItem>>(KeptHome.NextUpKey) ?? [],
                PlayedLately = Load<List<MediaItem>>(KeptHome.PlayedLatelyKey) ?? [], RecentPlayback = RecentPlayback(), HiddenResume = HiddenFromResume(),
                Shelves = Load<Dictionary<string, List<MediaItem>>>(KeptHome.ShelvesKey) ?? [], Libraries = Load<List<LibrarySection>>(KeptHome.LibrariesKey),
                Choices = Load<LibraryChoices>(KeptHome.ChoicesKey) is { Filters: not null } choices ? choices : null,
                Genres = (Load<Dictionary<string, List<GenreGroup>>>(KeptHome.GenresKey) ?? []).ToDictionary(x => x.Key, x => GenreGroups.Kept(x.Value)),
                Grouping = grouping is { Shelves: { } shelves } ? new(new CollectionShelf.Index(shelves), new Dictionary<string, CollectionShelf.Choice>(grouping.Choices ?? [], StringComparer.OrdinalIgnoreCase)) : null,
            };
        }
    }
    /// <summary>The account's libraries as Jellyfin last listed them: their « New in … » rows and the filter's choices at the next start.</summary>
    public void SaveLibraries(IEnumerable<LibrarySection> libraries) => Save(KeptHome.LibrariesKey, libraries.ToList());
    public void SaveChoices(LibraryChoices choices) => Save(KeptHome.ChoicesKey, choices);
    /// <summary>The genre chips of one page (« Movie », « Series »), the other's kept.</summary>
    public void SaveGenres(string type, IEnumerable<GenreGroup> genres)
    {
        lock (_gate)
        {
            var all = Load<Dictionary<string, List<GenreGroup>>>(KeptHome.GenresKey) ?? [];
            all[type] = genres.ToList();
            Save(KeptHome.GenresKey, all);
        }
    }
    /// <summary>The collections grouped in this account's library and its choices, as Jellyfin last said them.</summary>
    public void SaveGrouping(CollectionShelf.Index index, IReadOnlyDictionary<string, CollectionShelf.Choice> choices) =>
        Save(KeptHome.GroupingKey, new KeptGrouping([.. index.Shelves], choices.ToDictionary(x => x.Key, x => x.Value)));
    private sealed record KeptGrouping(List<CollectionShelf.Shelf>? Shelves, Dictionary<string, CollectionShelf.Choice>? Choices);
    /// <summary>This account's last searches on this computer (<see cref="Core.RecentSearches"/>), the newest first.</summary>
    public List<string> RecentSearches() => Load<List<string>>(Core.RecentSearches.Key) ?? [];
    public void SaveRecentSearches(IReadOnlyList<string> searches) => Save(Core.RecentSearches.Key, searches.Take(Core.RecentSearches.Most).ToList());
    /// <summary>Films and series removed from « Continuer à regarder », with when (see <see cref="ContinueWatching.WithoutHidden"/>).</summary>
    public Dictionary<string, DateTimeOffset> HiddenFromResume() => Load<Dictionary<string, DateTimeOffset>>("resume-hidden") ?? [];
    /// <summary>Removes a film or series from the row, or puts it back (<paramref name="at"/> null); the 200 latest are kept.</summary>
    public void HideFromResume(string group, DateTimeOffset? at)
    {
        lock (_gate)
        {
            var hidden = HiddenFromResume();
            if (at is { } when) hidden[group] = when; else hidden.Remove(group);
            Save("resume-hidden", hidden.OrderByDescending(x => x.Value).Take(200).ToDictionary());
        }
    }
    /// <summary>The audio and subtitles last chosen in a series (<see cref="SeriesTracks"/>); null before any choice.</summary>
    public TrackMemory? TracksOf(string series) => Load<List<RememberedTracks>>("series-tracks")?.LastOrDefault(x => x.Series == series)?.Tracks;
    /// <summary>Keeps the tracks chosen in a series; the 100 series chosen in last are kept.</summary>
    public void RememberTracks(string series, TrackMemory tracks)
    {
        lock (_gate)
        {
            var all = Load<List<RememberedTracks>>("series-tracks") ?? [];
            all.RemoveAll(x => x.Series == series); all.Add(new(series, tracks));
            Save("series-tracks", all.TakeLast(100).ToList());
        }
    }
    private sealed record RememberedTracks(string Series, TrackMemory Tracks);
    /// <summary>Every series' tracks, the oldest choice first.</summary>
    public List<(string Series, TrackMemory Tracks)> AllTracks() => (Load<List<RememberedTracks>>("series-tracks") ?? []).Select(x => (x.Series, x.Tracks)).ToList();
    /// <summary>The tracks of every series at once, as Jellyfin brought them (<see cref="AccountChoices"/>); the 100 last are kept.</summary>
    public void ReplaceTracks(IEnumerable<(string Series, TrackMemory Tracks)> all)
    {
        lock (_gate) Save("series-tracks", all.Select(x => new RememberedTracks(x.Series, x.Tracks)).TakeLast(100).ToList());
    }
    /// <summary>The titles removed from « Continuer à regarder » at once, as Jellyfin brought them; the 200 latest are kept.</summary>
    public void ReplaceHidden(IReadOnlyDictionary<string, DateTimeOffset> hidden)
    {
        lock (_gate) Save("resume-hidden", hidden.OrderByDescending(x => x.Value).Take(200).ToDictionary());
    }
    public void RememberPlayback(MediaItem item)
    {
        if (!ContinueWatching.Counts(item)) return;
        lock (_gate)
        {
            using (var db = Open()) RememberSeries(db, item);
            var history = ContinueWatching.History(RecentPlayback().Append(item)); Save("recent-playback", history);
            // Save the local resume immediately, including while offline or before Jellyfin's next refresh.
            var cached = Load<List<MediaItem>>("resume") ?? [];
            var updated = history.First(x => x.Id == item.Id);
            cached.RemoveAll(x => x.Id == item.Id);
            if (updated.Resumable) cached.Insert(0, updated);
            Save("resume", ContinueWatching.Order(cached, [], history));
        }
    }
    /// <summary>Bridge a late server response only while the local playback is recent or not acknowledged.</summary>
    public List<MediaItem> MergeResume(IEnumerable<MediaItem> server, IEnumerable<MediaItem> history)
    {
        lock (_gate)
        {
            var result = server.ToList();
            using var db = Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT DISTINCT item FROM outbox";
            using var reader = cmd.ExecuteReader(); var pending = new HashSet<string>();
            while (reader.Read()) pending.Add(reader.GetString(0));
            foreach (var item in history)
            {
                if (item.UserData.LastPlayedDate is not { } playedAt || playedAt < DateTimeOffset.UtcNow.AddMinutes(-1) && !pending.Contains(item.Id)) continue;
                var known = result.FirstOrDefault(x => x.Id == item.Id);
                if (known?.UserData.LastPlayedDate > item.UserData.LastPlayedDate) continue;
                result.RemoveAll(x => x.Id == item.Id);
                if (item.Resumable) result.Add(item with { UserData = item.UserData with { } });
            }
            return result;
        }
    }
    public int PendingCount
    {
        get { lock (_gate) { using var db = Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT COUNT(*) FROM outbox"; return Convert.ToInt32(cmd.ExecuteScalar()); } }
    }
    /// <summary>
    /// Where this device left each title, over what Jellyfin last said when this device is more recent: a position
    /// recorded in the last minute or still waiting to be sent. <paramref name="kept"/>: titles kept on this device, whose
    /// details were saved when they were kept: every position this device still has counts (GPT-G04: a film watched 20 min
    /// at home, opened later offline, resumes there; an episode watched there shows watched).
    /// </summary>
    public void ApplyLocalProgress(IEnumerable<MediaItem> items, bool kept = false)
    {
        lock (_gate)
        {
            // The few positions that can count, read once (GPT-F04, F05), not one query per title.
            var cutoff = DateTimeOffset.UtcNow.AddMinutes(-1);
            var local = new Dictionary<string, (long Ticks, DateTimeOffset At, bool Completed)>(StringComparer.Ordinal);
            using (var db = Open())
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT p.item, p.ticks, p.updated, c.updated, EXISTS(SELECT 1 FROM outbox o WHERE o.item=p.item AND o.kind='watched')
                    FROM progress p LEFT JOIN completed c ON c.item=p.item
                    WHERE $all OR p.updated > $cutoff OR p.item IN (SELECT item FROM outbox)
                    """;
                cmd.Parameters.AddWithValue("$all", kept ? 1 : 0); cmd.Parameters.AddWithValue("$cutoff", cutoff.ToString("O"));
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    var at = Moment(reader.GetString(2));
                    // An end counts until a later playback of the same title (GPT-G05: watched again from the start, its new position kept).
                    var completed = !reader.IsDBNull(3) && Moment(reader.GetString(3)) is var ended && ended >= at && (kept || ended > cutoff || reader.GetBoolean(4));
                    local[reader.GetString(0)] = (reader.GetInt64(1), at, completed);
                }
            }
            if (local.Count == 0) return;
            foreach (var item in items)
            {
                if (!local.TryGetValue(item.Id, out var here)) continue;
                if (item.UserData.LastPlayedDate > here.At) continue;
                item.UserData.LastPlayedDate = here.At;
                // Like Jellyfin, a stop past 90 % means watched: resuming there would only replay the credits.
                if (here.Completed || item.RunTimeTicks is > 0 && here.Ticks >= item.RunTimeTicks.Value * WatchedThreshold) { item.UserData.PlaybackPositionTicks = 0; item.UserData.Played = true; }
                else item.UserData.PlaybackPositionTicks = here.Ticks;
            }
        }
    }
    private static DateTimeOffset Moment(string value) => DateTimeOffset.Parse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);
}
