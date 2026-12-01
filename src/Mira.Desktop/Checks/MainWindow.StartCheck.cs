using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Windows.Threading;
using Mira.Checks;
using Mira.Core;
using Mira.Desktop.Services;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Mira opening an account whose Jellyfin is in trouble (--start-check &lt;folder&gt;, with --data): slow, its Mira
    /// extension silent, refusing, out of reach (no network), or taking the connection and never answering. For each, the
    /// account opened as at the start (<see cref="ShownWithinAsync"/>, then the rest behind the window), and the window's
    /// thread watched every 50 ms from a thread of its own: it must never be held longer than <see cref="StartHoldLimit"/>, the window
    /// must show within <see cref="StartupWait"/> and a little, and nothing may end on an error (errors.log). report.txt
    /// and summary.md in the folder. Nothing goes on the network but the WebSocket's name, which does not exist.
    /// </summary>
    private async Task RunStartCheckAsync()
    {
        var output = Path.GetFullPath(_args[Array.IndexOf(_args, "--start-check") + 1]); Directory.CreateDirectory(output);
        var lines = new List<string>(); var failures = new List<string>();
        var c = CultureInfo.InvariantCulture;
        try
        {
            // Never the user's own profile: its cache would take in a made-up library.
            if (Array.IndexOf(_args, "--data") < 0) throw new InvalidOperationException("--start-check needs --data <folder>, a profile of its own.");
            var log = Path.Combine(AppFiles.ProfileDirectory, "errors.log");
            // Slow first: it fills the cache, so that the others start as a person's Mira does, with a library already seen.
            (string Name, Func<HttpMessageHandler> Handler, TimeSpan Watched)[] cases =
            [
                ("Jellyfin slow (4 s per list)", () => new StandInJellyfin { ListDelay = TimeSpan.FromSeconds(4), ImageDelay = TimeSpan.FromSeconds(1) }, TimeSpan.FromSeconds(20)),
                ("Mira extension silent", () => new SilentJellyfin(new StandInJellyfin(), x => x.StartsWith("/Mira", StringComparison.OrdinalIgnoreCase)), TimeSpan.FromSeconds(20)),
                ("Jellyfin refusing (stopped)", () => new UnreachableJellyfin(SocketError.ConnectionRefused), TimeSpan.FromSeconds(10)),
                ("No network", () => new UnreachableJellyfin(SocketError.HostNotFound), TimeSpan.FromSeconds(10)),
                ("Jellyfin never answering", () => new SilentJellyfin(null, _ => true), TimeSpan.FromSeconds(20)),
            ];
            foreach (var (name, handler, watched) in cases)
            {
                var before = File.Exists(log) ? File.ReadAllLines(log).Length : 0;
                ServerHandler = handler();
                using var meter = new HoldMeter(Dispatcher);
                var clock = Stopwatch.StartNew();
                var opening = ActivateConnectionAsync(new Connection(StandInJellyfin.Server, StandInJellyfin.UserId, StandInJellyfin.UserName, StandInJellyfin.Token, _profile.DeviceId));
                var inTime = await ShownWithinAsync(opening);
                var shown = clock.Elapsed;
                // The rest of the opening, watched as the person would use the window meanwhile.
                await Task.WhenAny(opening, Task.Delay(watched));
                var done = opening.IsCompleted ? clock.Elapsed.TotalSeconds.ToString("0.0 s", c) : "still going";
                await Task.Delay(TimeSpan.FromSeconds(2));
                var held = meter.Longest;
                var errors = File.Exists(log) ? File.ReadAllLines(log).Skip(before).ToList() : [];
                lines.Add(string.Create(c, $"{name}: window shown after {shown.TotalSeconds:0.0} s ({(inTime ? "opening done" : "opening went on behind it")}), opening ended: {done}, window's thread held at most {held.TotalMilliseconds:0} ms ({meter.Samples} samples), library {(_catalog.Loading ? "loading" : $"{_catalog.Items.Count} titles")}, notice « {NoticeText.Text} »"));
                foreach (var line in errors) lines.Add("  errors.log: " + line);
                if (shown > StartupWait + TimeSpan.FromSeconds(1)) failures.Add(string.Create(c, $"{name}: the window waited {shown.TotalSeconds:0.0} s for the account."));
                if (held > StartHoldLimit) failures.Add(string.Create(c, $"{name}: the window's thread was held {held.TotalMilliseconds:0} ms (at most {StartHoldLimit.TotalMilliseconds:0})."));
                if (errors.Any(x => x.Contains("Fatal", StringComparison.Ordinal) || !x.StartsWith("Slow start", StringComparison.Ordinal) && !x.StartsWith("Freeze", StringComparison.Ordinal)))
                    failures.Add($"{name}: errors.log took {errors.Count} line(s).");
            }
            await DisconnectServicesAsync();
        }
        catch (Exception ex) { failures.Add("FAIL " + ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace); }
        finally
        {
            var header = $"Mira {JellyfinClient.AppVersion}, {Environment.OSVersion.VersionString}, {Environment.ProcessorCount} logical processors";
            var text = new StringBuilder().AppendLine(header).AppendLine().AppendJoin('\n', lines).AppendLine().AppendLine()
                .AppendLine(failures.Count == 0 ? "Every start held." : "Failed:").AppendJoin('\n', failures).AppendLine();
            await File.WriteAllTextAsync(Path.Combine(output, "report.txt"), text.ToString());
            await File.WriteAllTextAsync(Path.Combine(output, "summary.md"), "- " + string.Join("\n- ", lines.Where(x => !x.StartsWith(' '))) + "\n\n" + (failures.Count == 0 ? "Every start held.\n" : "**Failed:** " + string.Join("; ", failures) + "\n"));
            if (failures.Count > 0) Environment.ExitCode = 1;
            Close();
        }
    }

    /// <summary>
    /// The longest the window's thread may be held while an account opens. A real hold (a call waiting on the network,
    /// a process) lasts seconds; the runner's slow drawing (WARP) and first compilations stay well under this.
    /// </summary>
    private static readonly TimeSpan StartHoldLimit = TimeSpan.FromMilliseconds(1500);

    /// <summary>A call posted to the window's thread every 50 ms, ahead of everything: how long the longest waited.</summary>
    private sealed class HoldMeter : IDisposable
    {
        private readonly Dispatcher _dispatcher;
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _stop = new();
        private long _longest, _samples;
        public HoldMeter(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher;
            _thread = new Thread(Run) { IsBackground = true, Name = "Mira start check", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }
        public TimeSpan Longest => TimeSpan.FromTicks(Interlocked.Read(ref _longest));
        public long Samples => Interlocked.Read(ref _samples);
        private void Run()
        {
            using var answered = new ManualResetEventSlim();
            while (!_stop.Wait(50))
            {
                answered.Reset();
                var posted = Stopwatch.GetTimestamp();
                try { _dispatcher.InvokeAsync(() => answered.Set(), DispatcherPriority.Send); }
                catch (InvalidOperationException) { return; }
                // Waited for here, so that a long hold is measured as it goes, not only once it ends.
                while (!answered.Wait(50) && !_stop.IsSet) Note(Stopwatch.GetElapsedTime(posted));
                if (_stop.IsSet) return;
                Note(Stopwatch.GetElapsedTime(posted)); Interlocked.Increment(ref _samples);
            }
        }
        private void Note(TimeSpan waited)
        {
            for (var known = Interlocked.Read(ref _longest); waited.Ticks > known; known = Interlocked.Read(ref _longest))
                if (Interlocked.CompareExchange(ref _longest, waited.Ticks, known) == known) return;
        }
        public void Dispose() { _stop.Set(); _thread.Join(TimeSpan.FromSeconds(2)); }
    }

    /// <summary>A Jellyfin out of reach: every request fails as the network says (refused, name not found).</summary>
    private sealed class UnreachableJellyfin(SocketError error) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(20, cancellationToken);
            throw new HttpRequestException(HttpRequestError.ConnectionError, error.ToString(), new SocketException((int)error));
        }
    }

    /// <summary>The requests <paramref name="silent"/> picks are taken and never answered (until given up); the others go to <paramref name="inner"/>.</summary>
    private sealed class SilentJellyfin(HttpMessageHandler? inner, Func<string, bool> silent) : DelegatingHandler(inner ?? new UnreachableJellyfin(SocketError.ConnectionRefused))
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (silent(request.RequestUri!.AbsolutePath)) { await Task.Delay(Timeout.Infinite, cancellationToken); throw new OperationCanceledException(cancellationToken); }
            return await base.SendAsync(request, cancellationToken);
        }
    }
}
