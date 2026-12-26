using System.Diagnostics;
using Mira.Core.Tailscale;

namespace Mira.Core.Family;

/// <summary>
/// The home's own Tailscale node (« Le foyer » away from home): a second mira-tailscale, apart from « Tailscale intégré »
/// (the person's own Tailscale, if any), in its own folder with its own state key, logged in once by a home link's key on
/// the tailnet of the home's administrator, as a device of the tag:mira-home tag that reaches nothing but that Jellyfin.
/// It reaches only the home's Jellyfin (<see cref="TailnetNetwork.UseHome"/>); the person needs no Tailscale account.
/// Its state stays (the key is single-use, the device keeps its place) until the device leaves the home, or signs out of
/// the friend's server it was for: Tailscale ignores a key while a state is logged in, so another friend's would do nothing.
/// </summary>
public sealed class HomeNode : IAsyncDisposable
{
    public sealed record Options
    {
        /// <summary>The helper's executable, checked; or why it cannot run here. Called off the UI thread.</summary>
        public required Func<(string? Path, string? Problem)> Locate { get; init; }
        /// <summary>Arguments before the helper's own: the checks' stand-in only.</summary>
        public IReadOnlyList<string> Arguments { get; init; } = [];
        /// <summary>The node's folder: its state and its log, apart from « Tailscale intégré »'s.</summary>
        public required string Directory { get; init; }
        /// <summary>The key of its state (DPAPI, the keychain); null when it cannot be read now.</summary>
        public required Func<byte[]?> StateKey { get; init; }
        /// <summary>Erases the key and <see cref="Directory"/> (the device left the home).</summary>
        public required Action Forget { get; init; }
        public required string AppVersion { get; init; }
        /// <summary>The device's name on the administrator's tailnet.</summary>
        public string Hostname { get; init; } = "Mira-" + Environment.MachineName;
        public Action<Process>? Started { get; init; }
        /// <summary>The checks' own coordination server, never otherwise.</summary>
        public string? ControlUrl { get; init; }
        public TailnetNetwork Network { get; init; } = TailnetNetwork.Default;
        /// <summary>How long a key may take to bring the node on the tailnet.</summary>
        public TimeSpan JoinWait { get; init; } = TimeSpan.FromSeconds(45);
    }

    private readonly Options _options;
    public HomeNode(Options options) => _options = options;

    /// <summary>The helper while it runs for the home; null before and once stopped.</summary>
    public TailnetProcess? Node { get; private set; }
    /// <summary>The node changed (on any thread).</summary>
    public event Action? Changed;
    /// <summary>The node's state while its helper runs (<see cref="TailnetStates"/>); null otherwise.</summary>
    public string? State => Node is { Helper: TailnetHelper.Running } node ? node.Status?.State : null;

    /// <summary>
    /// Starts the node for the home's Jellyfin at <paramref name="host"/>, logged in by <paramref name="key"/> when its
    /// state has no login yet (a home link's; null once joined): null once it is on the tailnet, otherwise why not
    /// (<see cref="TailnetCodes"/>: <see cref="TailnetCodes.NeedsLogin"/> for a key spent, taken back or expired, or the
    /// device removed from the tailnet). Already running for this host: its state at once.
    /// </summary>
    public Task<string?> StartAsync(string host, string? key, CancellationToken ct = default) => StartAsync(host, key, _options.JoinWait, afresh: false, ct);

    private async Task<string?> StartAsync(string host, string? key, TimeSpan wait, bool afresh, CancellationToken ct)
    {
        TailnetProcess? node; bool stopped; var leaves = Volatile.Read(ref _leaves);
        // Two pages asking at once (the hall at Mira's start, a profile chosen): one node, never two helpers.
        await _making.WaitAsync(ct);
        try
        {
            // Signed out of a friend's server, and another's invite at once: once that node is gone, or its state would be
            // erased under this one. Left again meanwhile: nothing starts.
            while (_leaving is { IsCompleted: false } leaving)
            {
                await leaving.WaitAsync(ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
                ct.ThrowIfCancellationRequested();
            }
            (node, stopped) = Volatile.Read(ref _leaves) != leaves ? (null, true) : await MakeAsync(host, key, afresh, ct);
        }
        finally { _making.Release(); }
        if (stopped) return TailnetCodes.Stopped;
        if (node is null) return TailnetCodes.Helper;
        try { await node.StartAsync(ct); }
        catch (TailnetException ex) { return ex.Code; }
        catch (ObjectDisposedException) { return TailnetCodes.Stopped; }
        // Stopped, or replaced by one with a link's key, while its helper was being started.
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return TailnetCodes.Stopped; }
        // On the tailnet, or why not: a node that has no login with a key may say « needs login » a moment before it uses it.
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < wait)
        {
            if (!ReferenceEquals(node, Node)) return TailnetCodes.Stopped;
            if (node.Helper is TailnetHelper.Failed) return node.Failure?.Code ?? TailnetCodes.Helper;
            var state = node.Helper == TailnetHelper.Running ? node.Status?.State : null;
            if (state == TailnetStates.Running && node.Proxy is not null) return null;
            if (state == TailnetStates.MachineAuth) return TailnetCodes.MachineAuth;
            // Without a key, nothing will log it in; with one, Tailscale had its time to take it.
            if (SignedOut(state) && (key is null || waited.Elapsed > TimeSpan.FromSeconds(12))) return state == TailnetStates.Expired ? TailnetCodes.Expired : TailnetCodes.NeedsLogin;
            await Task.Delay(200, ct);
        }
        var last = node.Status?.State;
        // A device taken off the tailnet, its new link's key refused too (used, taken back): Tailscale says nothing of it, the
        // node keeps « starting » for good. Its saved state, without that key, says whether it is signed out (the link was
        // used) or there is no network; the next link then finds a node its own key can log in.
        if (key is not null && last == TailnetStates.Starting && ReferenceEquals(node, Node)) return await StartAsync(host, null, AfterRefusal, afresh: true, ct);
        return last is not null ? TailnetRoute.Failure(last, null) : TailnetCodes.Unreachable;
    }

    /// <summary>How long the saved state may take to say where it stands, after a key that did nothing: under a second when Tailscale answers.</summary>
    private static readonly TimeSpan AfterRefusal = TimeSpan.FromSeconds(10);

    /// <summary>Only a key brings it back on the tailnet: never logged in, removed from it, or its own key expired (the same login).</summary>
    private static bool SignedOut(string? state) => state is TailnetStates.NeedsLogin or TailnetStates.Expired;

    private readonly SemaphoreSlim _making = new(1, 1);
    /// <summary>Counts the stops: a node being made when one came (the device left the home meanwhile) is never started.</summary>
    private int _stops;
    /// <summary>The key <see cref="Node"/> was started with, if any.</summary>
    private string? _key;

    /// <summary>
    /// The node for this host: the one already there, or a new one (with the link's key) in its place, always when
    /// <paramref name="afresh"/> unless it is on the tailnet; null without the helper.
    /// Stopped: <see cref="StopAsync"/> came while it was being made (leaving the home), nothing started, nothing published.
    /// </summary>
    private async Task<(TailnetProcess? Node, bool Stopped)> MakeAsync(string host, string? key, bool afresh, CancellationToken ct)
    {
        // Whether to wait for the node there. Not with a new link's key for a node signed out (the device removed, then a new
        // link), or still starting without that key: a new node, the key used.
        bool Goes(string? state) => state is TailnetStates.Running or TailnetStates.MachineAuth || !afresh && (string.IsNullOrEmpty(key) || key == _key && !SignedOut(state));
        if (Node is { Helper: TailnetHelper.Running or TailnetHelper.Starting } running && _options.Network.HomeHost == TailnetRoute.Clean(host)
            && Goes(running.Status?.State)) return (running, false);
        await StopAsync();
        var stops = Volatile.Read(ref _stops);
        var (path, _) = await Task.Run(() =>
        {
            var found = _options.Locate();
            if (found.Path is null || Volatile.Read(ref _stops) != stops) return found;
            try
            {
                // Logged in on another server's tailnet (left without Mira signing it out, or by one before 1.0, which wrote
                // no name there): a new login, or the key would be ignored.
                if (!string.IsNullOrEmpty(key) && File.Exists(Path.Combine(_options.Directory, StateName)) && Host() != TailnetRoute.Clean(host)) _options.Forget();
                System.IO.Directory.CreateDirectory(_options.Directory);
                if (Host() != TailnetRoute.Clean(host)) File.WriteAllText(HostFile, TailnetRoute.Clean(host));
                return found;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (null, ex.Message); }
        }, ct);
        // Left the home while the helper was looked for: its state is gone, the home's Jellyfin goes nowhere, nothing starts again.
        if (Volatile.Read(ref _stops) != stops) return (null, true);
        if (path is null) return (null, false);
        var node = new TailnetProcess(new()
        {
            Executable = path, Arguments = _options.Arguments, Directory = _options.Directory, Hostname = _options.Hostname, AppVersion = _options.AppVersion,
            LogFile = Path.Combine(_options.Directory, "mira-tailscale.log"), StateKey = _options.StateKey, Started = _options.Started, ControlUrl = _options.ControlUrl,
            AuthKey = string.IsNullOrEmpty(key) ? null : key,
        });
        node.HelperChanged += () => Changed?.Invoke();
        node.StatusChanged += _ => Changed?.Invoke();
        Node = node; _key = key;
        _options.Network.UseHome(node, host);
        Changed?.Invoke();
        return (node, false);
    }

    /// <summary>What mira-tailscale names the node's state in its folder (cmd/mira-tailscale, tailnet).</summary>
    private const string StateName = "state.bin";
    /// <summary>Beside it, the server that state is for.</summary>
    private string HostFile => Path.Combine(_options.Directory, "server.txt");
    private string? Host() => File.Exists(HostFile) ? File.ReadAllText(HostFile).Trim() : null;

    /// <summary>The home's Jellyfin goes nowhere any more, the helper ends; its state stays for the next start.</summary>
    public async Task StopAsync()
    {
        Interlocked.Increment(ref _stops);
        var node = Node;
        Node = null;
        if (node is null) return;
        _options.Network.UseHome(null, null);
        await node.DisposeAsync();
        Changed?.Invoke();
    }

    /// <summary>Counts the leaves, and the last one while it goes on: a node asked for before it never starts, one asked for after waits for its end.</summary>
    private int _leaves;
    private Task? _leaving;
    /// <summary>
    /// The device left the home, or signed out of the friend's server: the node signs out of the tailnet when it can, stops,
    /// and its state leaves this device. May be left to end by itself: a start asked for meanwhile waits for it.
    /// </summary>
    public Task LeaveAsync()
    {
        Interlocked.Increment(ref _leaves);
        return _leaving = LeaveAsync(_leaving);
    }
    private async Task LeaveAsync(Task? before)
    {
        if (before is not null) await before;
        if (Node is { Helper: TailnetHelper.Running } node)
            try { await node.LogoutAsync(); }
            catch (TailnetException) { }
            catch (ObjectDisposedException) { }
        await StopAsync();
        for (var attempt = 1; ; attempt++)
            try { await Task.Run(_options.Forget); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 3) return;
                await Task.Delay(500 * attempt);
            }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
