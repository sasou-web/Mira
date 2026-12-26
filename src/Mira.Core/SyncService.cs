using System.Net;
using Microsoft.Data.Sqlite;

namespace Mira.Core;

public sealed class SyncService : IAsyncDisposable
{
    private readonly JellyfinClient _client;
    private readonly LibraryStore _store;
    private readonly SemaphoreSlim _flush = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _writeGate = new();
    private readonly Task _loop;
    private readonly TimeProvider _time;
    private Task _writes = Task.CompletedTask;
    private int _pending;
    public event Action? Changed;
    /// <summary>Cached after each write or delivery, so reading it never touches SQLite on the UI thread.</summary>
    public int PendingCount => Volatile.Read(ref _pending);
    public string? Error { get; private set; }
    public int Discarded { get; private set; }
    public DateTimeOffset? LastSynced { get; private set; }
    /// <summary>Reports of <paramref name="client"/>'s account kept in <paramref name="store"/>; <paramref name="time"/>: the clock that says how long they waited (another one for tests).</summary>
    public SyncService(JellyfinClient client, LibraryStore store, TimeProvider? time = null)
    {
        _client = client; _store = store; _time = time ?? TimeProvider.System; RefreshPending();
        // The retry loop and its SQLite reads run on the thread pool, never on the caller's UI thread.
        _loop = Task.Run(RetryLoopAsync);
    }
    /// <summary>Durable before it returns, but written off the caller's thread and in call order:
    /// a SQLite transaction on the UI thread every few seconds shows up as a hitch during playback.</summary>
    public Task RecordAsync(string kind, PlaybackReport report)
    {
        Task write;
        lock (_writeGate)
            write = _writes = _writes.ContinueWith(_ => Store(kind, report), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        return AfterWriteAsync(write);
    }
    /// <summary>Shown when the local database cannot be written (full disk, file locked or damaged).</summary>
    public static string StorageError => L("Stockage local indisponible : la progression n’est pas enregistrée", "Local storage unavailable: progress isn’t being saved");
    /// <summary>The player records every few seconds: a storage failure must reach the status line, never the player.</summary>
    private void Store(string kind, PlaybackReport report)
    {
        try { _store.Enqueue(kind, report); }
        catch (Exception ex) when (IsStorage(ex)) { Error = StorageError; }
        RefreshPending();
    }
    private void RefreshPending()
    {
        try { Volatile.Write(ref _pending, _store.PendingCount); }
        catch (Exception ex) when (IsStorage(ex)) { Error = StorageError; }
    }
    private static bool IsStorage(Exception ex) => ex is SqliteException or IOException or UnauthorizedAccessException;
    private async Task AfterWriteAsync(Task write)
    {
        await write.ConfigureAwait(false);
        Changed?.Invoke();
        // The retry loop too, in case this delivery fails.
        Wake();
        _ = FlushAsync();
    }
    /// <summary>
    /// Set by a flush that found another one under way: that one tries once more when it ends. Without it, a wake-up
    /// that came while a failed flush was ending (its error already written, <see cref="_flush"/> not yet released) was
    /// lost, and the report waited 3 to 6 s for the retry loop after Jellyfin answered again.
    /// </summary>
    private int _again;
    public async Task FlushAsync(CancellationToken ct = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        ct = linked.Token;
        while (true)
        {
            if (!await _flush.WaitAsync(0, ct).ConfigureAwait(false))
            {
                // The one under way tries once more when it ends; taken again in case it ended in between.
                Interlocked.Exchange(ref _again, 1);
                if (!await _flush.WaitAsync(0, ct).ConfigureAwait(false)) return;
            }
            // This pass starts after every request made so far: it serves them.
            Interlocked.Exchange(ref _again, 0);
            try { await SendWaitingAsync(ct).ConfigureAwait(false); }
            catch (Exception ex) when (IsStorage(ex)) { Error = StorageError; }
            // Released first: a failing count must not leave every later flush, and the shutdown, waiting for it.
            finally { _flush.Release(); RefreshPending(); Changed?.Invoke(); }
            if (Volatile.Read(ref _again) == 0 || ct.IsCancellationRequested) return;
        }
    }
    private async Task SendWaitingAsync(CancellationToken ct)
    {
        // Each title whose reports waited is looked at once a flush (WatchedElsewhereSinceAsync).
        var looked = new HashSet<string>();
        while (_store.Peek() is { } next)
        {
            try
            {
                // Kept until another sign-in, or until Jellyfin takes this session again.
                _client.RefuseIfOver();
                if (looked.Add(next.Report.ItemId) && await WatchedElsewhereSinceAsync(next.Report.ItemId, ct).ConfigureAwait(false)) continue;
                await _client.ReportAsync(next.Kind, next.Report, ct).ConfigureAwait(false);
                _store.Acknowledge(next.Id); LastSynced = DateTimeOffset.Now; Error = null;
            }
            catch (HttpRequestException ex) when (IsPermanent(ex.StatusCode))
            {
                // Refused for good (deleted item, rejected report): retrying forever would block every later report.
                _store.Acknowledge(next.Id); Discarded++; Error = null;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UnauthorizedAccessException)
            {
                Error = ex is not UnauthorizedAccessException ? L("En attente de Jellyfin", "Waiting for Jellyfin")
                    // A profile of the home has no Jellyfin account to sign in to: refused for now (its hours), or its session over.
                    : !Family.HomeStart.IsProfileSession(_client.Connection) ? L("Reconnecte ton compte", "Sign in to your account again")
                    : ex is JellyfinRefusedException { Status: HttpStatusCode.Forbidden } ? L("Jellyfin refuse ce profil pour l’instant", "Jellyfin won’t let this profile in right now")
                    : L("La session de ce profil a pris fin", "This profile’s session has ended");
                break;
            }
        }
    }
    /// <summary>Reports that waited longer than this (a copy kept here watched without Jellyfin, Jellyfin out of reach) are checked first.</summary>
    public static readonly TimeSpan Late = TimeSpan.FromMinutes(1);
    /// <summary>How much later Jellyfin's last play must be to come from elsewhere: its clock is not this device's.</summary>
    public static readonly TimeSpan ClockMargin = TimeSpan.FromMinutes(5);
    /// <summary>
    /// Whether a title whose reports waited was played on another device since, its reports then dropped. Sent anyway,
    /// they would put the title back where it was left here, in « Continuer à regarder » on every device, after it was
    /// watched to the end elsewhere (Jellyfin 12.1: still watched, position and last play taken from them). Jellyfin's
    /// last play later than this device's: Jellyfin's stays, as the iPhone does for its copies (KeptRules.progressStep).
    /// Not when Jellyfin no longer has the title: the reports go as they would.
    /// </summary>
    private async Task<bool> WatchedElsewhereSinceAsync(string itemId, CancellationToken ct)
    {
        if (_store.Waiting(itemId) is not { } waiting || _time.GetUtcNow() - waiting.RecordedAt < Late) return false;
        DateTimeOffset? last;
        try { last = (await _client.ItemAsync(itemId, ct).ConfigureAwait(false)).UserData.LastPlayedDate; }
        catch (HttpRequestException ex) when (IsPermanent(ex.StatusCode)) { last = null; }
        if (last > waiting.RecordedAt + ClockMargin)
        {
            Discarded += _store.Drop(itemId, waiting.Through); LastSynced = DateTimeOffset.Now; Error = null;
            return true;
        }
        _store.Sending(itemId, _time.GetUtcNow());
        return false;
    }
    private static bool IsPermanent(HttpStatusCode? status) => status is { } code && (int)code is >= 400 and < 500
        && code is not (HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);
    /// <summary>Asks for the reports still waiting to be tried at once (Jellyfin answers again, for instance).</summary>
    public void Wake()
    {
        try { _wake.Release(); }
        // One wake already waits for the loop: it serves this one too.
        catch (SemaphoreFullException) { }
    }
    /// <summary>Kept until the loop takes it: a wake that comes while the loop is busy, even just woken by another, is never lost.</summary>
    private readonly SemaphoreSlim _wake = new(0, 1);
    /// <summary>
    /// Asleep while nothing waits to be sent: no timer, no SQLite query. Reports left after a failed delivery are tried
    /// again after a delay that grows from 3 to 30 s (<see cref="Cadence.RetryDelay"/>); a new report or
    /// <see cref="Wake"/> tries them at once.
    /// </summary>
    private async Task RetryLoopAsync()
    {
        var failures = 0;
        try
        {
            while (true)
            {
                var waiting = PendingCount > 0;
                if (waiting) await _wake.WaitAsync(Cadence.RetryDelay(++failures), _lifetime.Token).ConfigureAwait(false);
                else { failures = 0; await _wake.WaitAsync(_lifetime.Token).ConfigureAwait(false); }
                _lifetime.Token.ThrowIfCancellationRequested();
                // A new report is being delivered by the flush that follows it; this loop only retries what failed.
                if (!waiting || PendingCount == 0) continue;
                try { await FlushAsync(_lifetime.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { throw; }
                // A storage hiccup must not end retries for the rest of the session.
                catch (Exception) { Error = L("Synchronisation interrompue, nouvel essai dans un instant", "Sync interrupted, trying again in a moment"); Changed?.Invoke(); }
                if (PendingCount == 0) failures = 0;
            }
        }
        catch (OperationCanceledException) { }
    }
    public async ValueTask DisposeAsync()
    {
        // Give the last reports (usually "stop") a short chance to arrive before network calls are cancelled.
        try
        {
            await _writes.ConfigureAwait(false);
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (PendingCount > 0 && DateTime.UtcNow < deadline)
            {
                var before = PendingCount; var left = deadline - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) break;
                await FlushAsync().WaitAsync(left).ConfigureAwait(false);
                if (PendingCount == 0 || (Error is not null && PendingCount == before)) break;
                await Task.Delay(40).ConfigureAwait(false);
            }
        }
        catch (Exception) { }
        _lifetime.Cancel();
        await _loop.ConfigureAwait(false);
        await _flush.WaitAsync().ConfigureAwait(false);
        _flush.Release();
        // Any unacknowledged report remains in SQLite for the next launch.
        _lifetime.Dispose();
    }
}
