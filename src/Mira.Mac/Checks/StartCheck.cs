using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using Avalonia.Threading;
using Mira.Checks;
using Mira.Core;
using Mira.Core.Family;
using Mira.Core.Tailscale;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

/// <summary>
/// Mira for Mac opening an account in trouble (--start-check &lt;folder&gt;, with --data), as Windows' --start-check:
/// its Jellyfin slow, its Mira extension silent, refusing, out of reach, or taking the connection and never answering
/// (<see cref="StandInJellyfin"/>), then a friend's server whose node never joins (a helper that starts and says
/// nothing), opened as a real start does (<see cref="MainWindow.OpenAccountAtStartForCheckAsync"/>). For each, the black
/// of the start back over the window, the opening as at the start (<see cref="MainWindow.ShownWithinAsync"/>), and the
/// interface's thread watched every 50 ms from a thread of its own: the black must lift within
/// <see cref="MainWindow.StartupWait"/> and a little, the thread never be held longer than <see cref="HoldLimit"/>, and
/// nothing may end on an error (errors.log). report.txt and summary.md in the folder. Runs on Linux too (xvfb-run).
/// Nothing goes on the network: the friend's server is reached only through its node, which never runs.
/// </summary>
public static class StartCheck
{
    /// <summary>
    /// The longest the interface's thread may be held while an account opens: a real hold (a call waiting on the network,
    /// on a process, on the keychain) lasts seconds; first compilations and a virtual machine's drawing stay well under it.
    /// </summary>
    private static readonly TimeSpan HoldLimit = TimeSpan.FromMilliseconds(1500);

    public static async Task RunAsync(MainWindow window)
    {
        var args = window.Args;
        var output = Path.GetFullPath(Array.IndexOf(args, "--start-check") is var at and >= 0 && at + 1 < args.Length && !args[at + 1].StartsWith("--", StringComparison.Ordinal) ? args[at + 1] : "mira-start");
        Directory.CreateDirectory(output);
        var lines = new List<string>(); var failures = new List<string>();
        var c = CultureInfo.InvariantCulture;
        var log = Path.Combine(window.Profile.DirectoryPath, "errors.log");
        string Shown()
        {
            if (window.StartingText is { } starting) return $"« {starting} »";
            if (window.Current is HomePage home) return home.Loading ? "Home, loading" : $"Home, {home.Continue.Count + home.Latest.Count} titles";
            return window.Current?.GetType().Name ?? (window.Login is not null ? "sign-in" : "nothing");
        }
        // One opening: the black back, the opening as at the start, then watched for a while as the person would use the window.
        async Task OpenAsync(string name, Func<Task> open, TimeSpan watched, Func<string?>? expect = null, string? capture = null)
        {
            var before = File.Exists(log) ? File.ReadAllLines(log).Length : 0;
            window.ShowVeilForCheck();
            using var meter = new HoldMeter();
            var clock = Stopwatch.StartNew();
            var lifted = LiftedAsync(window, clock);
            var opening = open();
            var inTime = await window.ShownWithinAsync(opening);
            var shown = await lifted;
            var said = Shown();
            // What the person sees once the black has gone (its wink or its fade over): start-*.png beside the report.
            if (capture is not null) { await Task.Delay(1200); SelfCheck.CaptureWindow(window, output, capture); }
            await Task.WhenAny(opening, Task.Delay(watched));
            var done = opening.IsCompleted ? clock.Elapsed.TotalSeconds.ToString("0.0 s", c) : "still going";
            await Task.Delay(TimeSpan.FromSeconds(2));
            var held = meter.Longest;
            var errors = File.Exists(log) ? File.ReadAllLines(log).Skip(before).ToList() : [];
            lines.Add(string.Create(c, $"{name}: black lifted after {shown.TotalSeconds:0.0} s ({(inTime ? "opening done" : "opening went on behind it")}) on {said}, opening ended: {done}, then {Shown()}, interface's thread held at most {held.TotalMilliseconds:0} ms ({meter.Samples} samples), notice « {window.NoticeText} »"));
            foreach (var line in errors) lines.Add("  errors.log: " + line);
            if (shown > MainWindow.StartupWait + TimeSpan.FromSeconds(1)) failures.Add(string.Create(c, $"{name}: the black waited {shown.TotalSeconds:0.0} s for the account."));
            if (held > HoldLimit) failures.Add(string.Create(c, $"{name}: the interface's thread was held {held.TotalMilliseconds:0} ms (at most {HoldLimit.TotalMilliseconds:0})."));
            if (errors.Any(x => x.Contains("Fatal", StringComparison.Ordinal) || !x.Contains(" Slow start", StringComparison.Ordinal) && !x.Contains(" Freeze", StringComparison.Ordinal)))
                failures.Add($"{name}: errors.log took {errors.Count} line(s).");
            if (expect?.Invoke() is { } wrong) failures.Add($"{name}: {wrong}");
        }
        try
        {
            // Never the person's own profile: its cache would take in a made-up library, its session would be replaced.
            if (Array.IndexOf(args, "--data") < 0) throw new InvalidOperationException("--start-check needs --data <folder>, a profile of its own.");
            var account = new Connection(StandInJellyfin.Server, StandInJellyfin.UserId, StandInJellyfin.UserName, StandInJellyfin.Token, window.Profile.DeviceId);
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
                await OpenAsync(name, () => window.ActivateAsync(account, handler()), watched, capture: name.StartsWith("Jellyfin slow", StringComparison.Ordinal) ? "start-home-loading" : null);

            // A friend's server, its node started and never joining (a helper that says nothing, as one an antivirus or a
            // stuck network holds): the opening of a real start, from the session saved in the profile. Before, the black
            // waited for the node (20 s here, up to 45 s for a node off the tailnet); now « Reaching your friend's server… »
            // shows, then the account once the node gave up.
            await window.ForgetAccountForCheckAsync();
            var friend = new Connection("http://100.88.12.34:8096/", "friend-user", "Sam", "friend-token", "mira-friend-start-check");
            await Task.Run(() => window.Profile.SaveConnection(friend));
            // Alive, its output open, never a word: Mira gives it 20 s for its first line, then the node gives up (and tries again later).
            window.UseFamilyHelperForCheck("/bin/sh", ["-c", "while read -r _; do :; done", "mira-tailscale"]);
            await OpenAsync("Friend's node never joining", window.OpenAccountAtStartForCheckAsync, TimeSpan.FromSeconds(45),
                () => window.Session?.Connection.Server != friend.Server ? "the friend's account never opened behind the black."
                    // Said in the friend's words: never Tailscale's « your Tailscale network » nor Jellyfin's « taking too long ».
                    : TailnetCodes.All.Cast<string?>().Append(null).Select(FriendText.Unanswered).Contains(window.NoticeText) ? null : $"said « {window.NoticeText} », not in the friend's words.",
                capture: "start-friend-reaching");

            // Signed in to its own Jellyfin, and still waiting at another friend's: the library opens under the page of the
            // wait (it never opened, only the sign-in behind it), and « Close » gives it, the wait kept for the next start.
            await window.ActivateAsync(account, new StandInJellyfin());
            await window.ForgetAccountForCheckAsync();
            await Task.Run(() => { window.Profile.SaveConnection(account); window.Profile.SaveFriendWait(new FriendWait(friend.Server, "start-check-wait")); });
            await OpenAsync("Own library under a friend's wait", window.OpenAccountAtStartForCheckAsync, TimeSpan.FromSeconds(20), () =>
            {
                if (window.Session?.Connection.Server != account.Server || window.Current is not HomePage) return "this Mac's own library never opened: " + Shown() + ".";
                if (window.Family is not { Shown: FamilyView.Stage.Friend } page || page.FriendHeading != Lang.L("Presque prêt", "Almost there")) return "the page of the wait is gone.";
                page.PressForCheck("friend-close");
                return window.Family is null && window.Login is null && window.Profile.LoadFriendWait() is not null ? null : "« Close » does not give the library back, the wait kept.";
            }, capture: "start-friend-waiting");
        }
        catch (Exception ex) { failures.Add("FAIL " + ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace); }
        finally
        {
            var header = $"Mira {JellyfinClient.AppVersion} for Mac, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}, {Environment.ProcessorCount} logical processors";
            var text = new StringBuilder().AppendLine(header).AppendLine().AppendJoin('\n', lines).AppendLine().AppendLine()
                .AppendLine(failures.Count == 0 ? "Every start held." : "Failed:").AppendJoin('\n', failures).AppendLine();
            await File.WriteAllTextAsync(Path.Combine(output, "report.txt"), text.ToString());
            await File.WriteAllTextAsync(Path.Combine(output, "summary.md"), "- " + string.Join("\n- ", lines.Where(x => !x.StartsWith(' '))) + "\n\n" + (failures.Count == 0 ? "Every start held.\n" : "**Failed:** " + string.Join("; ", failures) + "\n"));
            Console.WriteLine(text.ToString());
            if (failures.Count > 0) Environment.ExitCode = 1;
            window.Close();
        }
    }

    /// <summary>When the black stopped taking clicks: the page under it is the window's from then on (its opening, a wink or a fade).</summary>
    private static async Task<TimeSpan> LiftedAsync(MainWindow window, Stopwatch clock)
    {
        while (window.VeilTakesClicks) await Task.Delay(20);
        return clock.Elapsed;
    }

    /// <summary>A call posted to the interface's thread every 50 ms, ahead of everything: how long the longest waited.</summary>
    private sealed class HoldMeter : IDisposable
    {
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _stop = new();
        private long _longest, _samples;
        public HoldMeter()
        {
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
                Dispatcher.UIThread.Post(() => answered.Set(), DispatcherPriority.Send);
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
}
