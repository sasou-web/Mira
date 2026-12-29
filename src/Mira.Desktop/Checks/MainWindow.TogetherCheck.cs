using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using Mira.Core;

namespace Mira.Desktop;

/// <summary>
/// « Regarder ensemble » with two Mira for Windows in one group, against a real Jellyfin (--together-check,
/// tools/server-check.ps1): this Mira, the host, signs in as MIRA_CHECK_USER and starts a second Mira.exe on its own
/// profile (MIRA_CHECK_MEMBER_PROFILE) as another account (MIRA_CHECK_MEMBER_USER, _PASSWORD): the member
/// (--together-member). Each one is the app as it is, its player included; the member does what it is asked through a
/// file (ask.txt: one numbered line per request) and writes what it plays a few times a second (state.json), read here.
/// The member arrives while the host plays, then pause, play, seeks from either side, a member a little ahead or behind
/// caught up without the group stopping, its stream opened again, a subtitle file added then deleted while it plays a
/// conversion, the next episode for both, and « Cancel » pressed by the member: nobody goes on. Lines PASS, INFO and FAIL in result.txt, captures beside it.
/// </summary>
public partial class MainWindow
{
    /// <summary>What the member plays, as it last wrote it.</summary>
    private sealed record MemberState(long At, bool Listening, string? Group, string? GroupState, int People, string? Item, string? PlaylistItem, bool Loaded, bool Playing,
        bool Paused, double Position, double Speed, bool Stay, bool Counting, Dictionary<string, int> Sent, Dictionary<string, int> Heard, int Done, string? Error, string? Note = null, bool Seeking = false, bool Cache = false,
        bool Converted = false, int Loads = 0, List<string>? Subtitles = null, string? Shown = null)
    {
        /// <summary>Where the member is now, from where it was when it wrote.</summary>
        public double Now(long now) => Position + (Playing && !Paused ? Math.Max(0, now - At) / 1000.0 * Speed : 0);
        public int SentOf(string what) => Sent.GetValueOrDefault(what);
    }

    private async Task RunTogetherCheckAsync()
    {
        var output = Path.GetFullPath(_args[Array.IndexOf(_args, "--together-check") + 1]); Directory.CreateDirectory(output);
        var checks = new List<string>(); var step = "start";
        void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); checks.Add("PASS " + message); }
        void Info(string message) => checks.Add("INFO " + message);
        MemberState? member = null;
        async Task Until(string what, Func<bool> test, double seconds)
        {
            step = what;
            for (var timer = Stopwatch.StartNew(); !test(); await Task.Delay(100))
            {
                if (timer.Elapsed.TotalSeconds > seconds) throw new TimeoutException($"{what}: not within {seconds} s.");
                // The member writes a few times a second: silent for 15 s, it is stuck or gone, and waiting on is no use.
                if (member is not null && Heard() && Now() - Member().At is > 15_000 and var silent)
                    throw new TimeoutException($"{what}: the member wrote nothing for {silent / 1000} s.");
            }
        }
        var folder = Path.Combine(output, "member"); Directory.CreateDirectory(folder);
        var statePath = Path.Combine(folder, "state.json"); var askPath = Path.Combine(folder, "ask.txt");
        foreach (var path in new[] { statePath, askPath }) if (File.Exists(path)) File.Delete(path);
        var asked = 0;
        MemberState Member()
        {
            try { if (File.Exists(statePath)) member = JsonSerializer.Deserialize<MemberState>(File.ReadAllText(statePath), Json.Options) ?? member; }
            catch (Exception ex) when (ex is IOException or JsonException) { }
            return member ?? throw new InvalidOperationException("The member wrote nothing yet.");
        }
        bool Heard() { try { Member(); return true; } catch (InvalidOperationException) { return false; } }
        // A request to the member, done once its state says so.
        async Task Ask(string what, double seconds = 30)
        {
            var number = ++asked;
            // The member reads the file a few times a second: a write that meets its read is tried again.
            for (var attempt = 0; ; attempt++)
            {
                try { await File.AppendAllTextAsync(askPath, $"{number} {what}\n"); break; }
                catch (IOException) when (attempt < 50) { await Task.Delay(50); }
            }
            await Until($"the member does « {what} »", () => Heard() && Member().Done >= number, seconds);
            if (Member().Error is { } error) throw new InvalidOperationException($"The member failed « {what} »: {error}");
        }
        long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        double Here() => _mpv?.Number("time-pos", _session.Position) ?? _session.Position;
        bool PlaysHere() => _playing && _loaded && _mpv is { } mpv && !mpv.Flag("pause");
        // How far apart the two players are, positive when the member is ahead.
        double Gap() => Member().Now(Now()) - Here();
        int Sent(string what) => _groupSent.GetValueOrDefault(what);
        Process? second = null;
        // Both players every half second, from the member's start (UTC, then seconds): in timeline.txt, its end in a failure's message.
        var timeline = new List<string>(); var sampling = new CancellationTokenSource();
        async Task SampleAsync()
        {
            for (var clock = Stopwatch.StartNew(); !sampling.IsCancellationRequested; await Task.Delay(500))
            {
                if (!Heard()) continue;
                var m = Member(); var now = Now();
                timeline.Add(FormattableString.Invariant($"{DateTime.UtcNow:HH:mm:ss.f} {clock.Elapsed.TotalSeconds,6:0.0} here {Here(),6:0.00} {(_mpv?.Flag("pause") == true ? "paused" : "plays ")} x{_mpv?.Number("speed", 1) ?? 1:0.00}{(_mpv?.Flag("paused-for-cache") == true ? " cache" : "")} {_group?.State ?? "-",-8} | member {m.Now(now),6:0.00} {(m.Paused ? "paused" : "plays ")} x{m.Speed:0.00}{(m.Seeking ? " seeking" : "")}{(m.Cache ? " cache" : "")} {m.GroupState ?? "-",-8} written {now - m.At,4} ms ago | gap {Gap(),6:+0.00;-0.00} | sent here {string.Join(" ", _groupSent.Select(x => x.Key + " " + x.Value))} | there {string.Join(" ", m.Sent.Select(x => x.Key + " " + x.Value))} heard {string.Join(" ", m.Heard.Select(x => x.Key + " " + x.Value))}"));
            }
        }
        try
        {
            var server = Environment.GetEnvironmentVariable("MIRA_CHECK_SERVER"); var user = Environment.GetEnvironmentVariable("MIRA_CHECK_USER");
            var password = Environment.GetEnvironmentVariable("MIRA_CHECK_PASSWORD"); var memberProfile = Environment.GetEnvironmentVariable("MIRA_CHECK_MEMBER_PROFILE");
            if (_demo || string.IsNullOrEmpty(server) || string.IsNullOrEmpty(user) || password is null || !_args.Contains("--data") || string.IsNullOrEmpty(memberProfile)
                || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MIRA_CHECK_MEMBER_USER")))
                throw new InvalidOperationException("The together check needs MIRA_CHECK_SERVER, _USER, _PASSWORD, MIRA_CHECK_MEMBER_PROFILE and _MEMBER_USER, an isolated --data profile and no demo.");
            // An evening together instead of the steps (tools/server-check.ps1 -TogetherMinutes): a 32-minute film with two audio tracks.
            var minutes = int.TryParse(Environment.GetEnvironmentVariable("MIRA_CHECK_TOGETHER_MINUTES"), out var evening) && evening > 0 ? evening : 0;
            var filmFolder = minutes > 0 ? "\\Ensemble Soiree (2025)\\" : "\\Ensemble Film (2025)\\";
            _fallbackRefresh.Stop(); _searchTimer.Stop(); Width = 1280; Height = 800;
            _settings.Volume = 0; _settings.AutoNext = true; _settings.AutoSkip = false; _settings.Quality = StreamQuality.Max;
            // mpv's own rendering: « Cinéma » (display-resample, deband) drawn by WARP played two players at a third of their speed.
            _settings.Picture = PictureQuality.Standard;

            step = "sign-in";
            Connection connection;
            using (var signIn = new JellyfinClient(new(server, "", user, "", _profile.DeviceId))) connection = await signIn.LoginAsync(user, password);
            _profile.SaveConnection(connection);
            await ActivateConnectionAsync(connection);
            WhatsNewOverlay.Visibility = WelcomeOverlay.Visibility = GuideOverlay.Visibility = LoginOverlay.Visibility = Visibility.Collapsed;
            var client = _client ?? throw new InvalidOperationException("No connection after signing in.");
            Info($"Jellyfin {await client.ServerVersionAsync()} at {client.Connection.Server}");

            // The titles, by their folder: a light 4-minute film (640 × 360: two players decode it on one runner), and three 40 s episodes whose chapters name their credits (20-35 s).
            step = "the titles";
            MediaItem? cut = null; List<MediaItem> episodes = [];
            var scanned = false;
            for (var timer = Stopwatch.StartNew(); cut is null || episodes.Count < 3; await Task.Delay(2000))
            {
                if (timer.Elapsed.TotalSeconds > 240) throw new TimeoutException("« Ensemble Film » and the three episodes of « Ensemble Test » are not in the library.");
                try
                {
                    foreach (var film in (await client.BrowseAsync("Movie", limit: 200)).Items)
                        if (await client.ItemAsync(film.Id) is { Path: { } path, RunTimeTicks: > 0 } full && path.Replace('/', '\\').Contains(filmFolder, StringComparison.OrdinalIgnoreCase)) cut = full;
                    foreach (var show in (await client.BrowseAsync("Series", limit: 200)).Items)
                        if (await client.ItemAsync(show.Id) is { Path: { } showPath } full && showPath.Replace('/', '\\').EndsWith("\\Ensemble Test", StringComparison.OrdinalIgnoreCase))
                            episodes = [.. (await client.EpisodesAsync(full.Id)).Items.Where(x => x.RunTimeTicks > 0).OrderBy(x => x.IndexNumber)];
                    if ((cut is null || episodes.Count < 3) && !scanned) scanned = await client.ScanLibrariesAsync();
                }
                catch (Exception ex) when (IsExpected(ex)) { }
            }
            Require(episodes.Select(x => x.IndexNumber).SequenceEqual([1, 2, 3]), $"the film and the three episodes are in the library ({string.Join(", ", episodes.Select(x => x.Name))})");

            // The member: Mira.exe again, or another version's (MIRA_CHECK_MEMBER_EXE, tools/server-check.ps1 -MemberExecutable:
            // a friend who has not updated yet), on its own profile, as another account of this Jellyfin.
            step = "the member starts";
            var memberExe = Environment.GetEnvironmentVariable("MIRA_CHECK_MEMBER_EXE") is { Length: > 0 } otherExe ? otherExe : Environment.ProcessPath!;
            var memberStart = new ProcessStartInfo(memberExe) { ArgumentList = { "--data", memberProfile, "--together-member", folder, "--host", Environment.ProcessId.ToString() }, UseShellExecute = false };
            // A version older than the together lab (0.9.31) knows only MIRA_CHECK_SERVER: its own way to Jellyfin goes there too.
            if (Environment.GetEnvironmentVariable("MIRA_CHECK_MEMBER_SERVER") is { Length: > 0 } memberServer) memberStart.Environment["MIRA_CHECK_SERVER"] = memberServer;
            Info($"the host is Mira {JellyfinClient.AppVersion}, the member Mira {FileVersionInfo.GetVersionInfo(memberExe).ProductVersion ?? "?"}");
            second = Process.Start(memberStart) ?? throw new InvalidOperationException("The member did not start.");
            await Until("the member signs in and listens", () => Heard() && Member().Listening, 120);
            if (Member().Error is { } failed) throw new InvalidOperationException("The member: " + failed);
            Require(true, "a second Mira, another account, signs in to the same Jellyfin");
            var sampler = SampleAsync();

            // Arriving while the host plays: the group made here takes the film where it is, and the member joins it there.
            await PlayAsync(cut, fromStart: true, chosen: true);
            await Until("the film plays here, alone", () => PlaysHere() && _session.Item?.Id == cut.Id && Here() >= 8, 90);
            await EnterGroupAsync(c => c.SyncNewAsync(Together.GroupName(c.Connection.UserName)), invite: false, made: true, quiet: true);
            Require(_group is not null, "« Create a group » makes a SyncPlay group");
            await Until("the film playing here becomes the group's", () => _groupQueue?.ItemId == cut.Id && PlaysHere(), 30);
            var before = Here();
            // Through the host's party link as its guest, without an account (MIRA_CHECK_TOGETHER_GUEST, the together lab), or as an account of this Jellyfin.
            var guestWay = Environment.GetEnvironmentVariable("MIRA_CHECK_TOGETHER_GUEST") == "1";
            if (guestWay) await Ask("party " + ((await client.PartyAsync())?.Code ?? throw new InvalidOperationException("No party link: is the extension in this Jellyfin?")), 120);
            else await Ask("join " + _group!.GroupId);
            await Until("the member plays the group's film", () => Member() is { Playing: true, Paused: false, Loaded: true } m && m.Item == cut.Id && PlaysHere(), 90);
            // Both players at their speed: on a runner too slow for two, the group's clock runs away from both, and every
            // check after this one would blame Mira for it. Measured once the group has settled (a catch-up or a wait just
            // after the arrival is the group's, not the runner's: said apart, below).
            var (joinedFrom, joinedHere) = (Now(), Here());
            await Task.Delay(TimeSpan.FromSeconds(3));
            Info(FormattableString.Invariant($"the first 3 s after the arrival: {(Here() - joinedHere) / ((Now() - joinedFrom) / 1000.0):0.00}× here, speed now x{_mpv?.Number("speed", 1) ?? 1:0.00} here, x{Member().Speed:0.00} there, {Gap():+0.00;-0.00} s apart"));
            var (hereFrom, thereFrom, from) = (Here(), Member().Now(Now()), Now());
            await Task.Delay(TimeSpan.FromSeconds(4));
            var seconds = (Now() - from) / 1000.0;
            var (hereRate, thereRate) = ((Here() - hereFrom) / seconds, (Member().Now(Now()) - thereFrom) / seconds);
            // The together lab (the member on a network of its own) goes on to say what the evening does: said, not required.
            if (Environment.GetEnvironmentVariable("MIRA_CHECK_MEMBER_SERVER") is { Length: > 0 } && !(hereRate > 0.9 && thereRate > 0.9))
                Info($"both players NOT at their speed on this runner ({hereRate:0.00}× here, {thereRate:0.00}× there): the numbers below are the runner's as much as Mira's");
            else Require(hereRate > 0.9 && thereRate > 0.9, $"both players at their speed on this runner ({hereRate:0.00}× here, {thereRate:0.00}× there)");
            Require(Member().People >= 2 && _group!.Participants.Count >= 2, $"both {(guestWay ? "the host and its party's guest" : "accounts")} are in the group ({string.Join(", ", _group!.Participants)})");
            Require(Here() >= before - 1 && Math.Abs(Gap()) < 1, $"the member arrives at the same moment of the film, without it starting over ({Here():0.0} s here, it was at {before:0.0} s; {Gap():+0.00;-0.00} s apart)");
            await CaptureAsync(output, "together-joined");
            if (minutes > 0)
            {
                // An evening together: each minute, what an evening does to a group (a player a little ahead or behind, a
                // seek from either side, a pause there and play here, another audio track, a stream opened again), then
                // 30 s left alone. Alone, nobody tells the group to pause, play or seek, and both play side by side: the
                // pause and play in a loop of 0.9.4 (a seek sent back for each restart of mpv) shows as commands that go on.
                bool BothPlay() => PlaysHere() && Member() is { Playing: true, Paused: false, Loaded: true };
                Task Together(string what) => Until(what, () => BothPlay() && Math.Abs(Gap()) < 1, 45);
                var events = new (string Name, Func<Task> Do)[]
                {
                    ("nothing", () => Task.CompletedTask),
                    ("the member 0.8 s ahead", () => Ask("nudge 0.8")),
                    ("a seek here, 20 s on", () => { SeekTo(Here() + 20); return Together("the member follows the host's seek"); }),
                    ("another audio track there", () => Ask("audio")),
                    ("a pause there, play here 3 s later", async () =>
                    {
                        await Ask("pause");
                        await Until("the host pauses with the member", () => _mpv?.Flag("pause") == true, 15);
                        await Task.Delay(TimeSpan.FromSeconds(3));
                        Pause_Click(PauseButton, new RoutedEventArgs());
                        await Together("both play again");
                    }),
                    ("the member's stream opened again", async () => { await Ask("reopen", 60); await Together("the member plays again with the group"); }),
                    ("the member 4 s behind", () => Ask("nudge -4")),
                    ("a seek there, 30 s on", async () => { await Ask(FormattableString.Invariant($"seek {Member().Now(Now()) + 30:0}")); await Together("the host follows the member's seek"); }),
                };
                int Commands(Dictionary<string, int> counts, params string[] names) => names.Sum(counts.GetValueOrDefault);
                var faults = new List<string>(); var rounds = 0; var gaps = new List<double>(); var waits = new List<(string Name, double Seconds)>();
                for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalMinutes < minutes; rounds++)
                {
                    var (name, act) = events[rounds % events.Length];
                    var minute = clock.Elapsed;
                    step = FormattableString.Invariant($"minute {minute.TotalMinutes:0.0}: {name}");
                    await act();
                    await Until($"after « {name} », both play", BothPlay, 45);
                    // How long the evening stopped or waited for it, from the request to both playing again.
                    var took = (clock.Elapsed - minute).TotalSeconds; waits.Add((name, took));
                    var settle = TimeSpan.FromSeconds(25) - (clock.Elapsed - minute);
                    if (settle > TimeSpan.Zero) await Task.Delay(settle);
                    step = FormattableString.Invariant($"minute {minute.TotalMinutes:0.0}: alone after « {name} »");
                    var m = Member();
                    var (sentHere, sentThere, heardHere, heardThere) = (Commands(_groupSent, "Pause", "Unpause", "Seek"), Commands(m.Sent, "Pause", "Unpause", "Seek"),
                        Commands(_groupHeard, "play", "pause", "seek"), Commands(m.Heard, "play", "pause", "seek"));
                    var (apart, stopped, start) = (0.0, 0, Here());
                    for (var alone = Stopwatch.StartNew(); alone.Elapsed.TotalSeconds < 30; await Task.Delay(500))
                    {
                        var gap = Math.Abs(Gap()); apart = Math.Max(apart, gap); gaps.Add(gap);
                        if (!BothPlay()) stopped++;
                    }
                    m = Member();
                    var commands = (Commands(_groupSent, "Pause", "Unpause", "Seek") - sentHere) + (Commands(m.Sent, "Pause", "Unpause", "Seek") - sentThere)
                        + (Commands(_groupHeard, "play", "pause", "seek") - heardHere) + (Commands(m.Heard, "play", "pause", "seek") - heardThere);
                    var line = FormattableString.Invariant($"minute {minute.TotalMinutes:0.0}, after « {name} » (both playing {took:0.0} s after the request): 30 s alone, {commands} group command(s), at most {apart:0.00} s apart, stopped {stopped / 2.0:0.0} s, {Here() - start:0.0} s played");
                    if (commands > 0 || apart >= 0.6 || stopped > 2 || Here() - start < 25) faults.Add(line);
                    Info(line);
                }
                await CaptureAsync(output, "together-evening");
                // The whole evening in a few numbers: how far apart while left alone (every half second), and how long each kind of event held the group.
                double Quantile(List<double> values, double q) => values.Count == 0 ? 0 : values.Order().ElementAt(Math.Min(values.Count - 1, (int)Math.Floor(q * values.Count)));
                Info(FormattableString.Invariant($"apart while alone, {gaps.Count} readings: median {Quantile(gaps, 0.5):0.000} s, 95 % under {Quantile(gaps, 0.95):0.000} s, at most {gaps.DefaultIfEmpty().Max():0.000} s"));
                Info("both playing again after: " + string.Join("; ", waits.GroupBy(x => x.Name).Select(g => FormattableString.Invariant($"« {g.Key} » {g.Min(x => x.Seconds):0.0}-{g.Max(x => x.Seconds):0.0} s"))));
                Require(faults.Count == 0, FormattableString.Invariant($"{minutes} minutes together, {rounds} rounds: left alone, never a group command, a stop nor more than 0.6 s apart")
                    + (faults.Count > 0 ? " — " + string.Join("; ", faults) : ""));
                Info($"sent by the host: {string.Join(", ", _groupSent.Select(x => $"{x.Key} {x.Value}"))}; by the member: {string.Join(", ", Member().Sent.Select(x => $"{x.Key} {x.Value}"))}");
                return;
            }

            // Playing along: nothing sent back and forth, the two players side by side.
            var (hostSeeks, memberSeeks, hostPauses) = (Sent("Seek"), Member().SentOf("Seek"), Sent("Pause"));
            // Each reading against its neighbours (the middle of three, 1.5 s): one reading alone off by half a second, the
            // readings before and after it close, is the runner holding up one player or this read, not two players apart
            // (0,63 s in one reading while the timeline, read every 0.5 s, never passed 0,19 s, 2026-12-06).
            var readings = new List<double>();
            for (var timer = Stopwatch.StartNew(); timer.Elapsed.TotalSeconds < 12; await Task.Delay(500)) readings.Add(Math.Abs(Gap()));
            var widest = readings.Count < 3 ? readings.DefaultIfEmpty().Max() : Enumerable.Range(1, readings.Count - 2).Max(i => new[] { readings[i - 1], readings[i], readings[i + 1] }.Order().ElementAt(1));
            Require(widest < 0.6, $"12 s together: never more than {widest:0.00} s apart (one reading at most {readings.DefaultIfEmpty().Max():0.00} s)");
            Require(Sent("Seek") == hostSeeks && Member().SentOf("Seek") == memberSeeks && Sent("Pause") == hostPauses, "12 s together: nobody sends the group a seek or a pause");
            // Who else is there, top right (« Les prénoms »): with the controls only while all is well.
            Require(GroupChipsPanel.Children.Count == 0, "all is well and the controls hidden: no chip in the player");
            var memberName = guestWay ? "Léa" : Environment.GetEnvironmentVariable("MIRA_CHECK_MEMBER_USER");
            var chipName = memberName;
            // Which Mira the other one runs, as the extension says it (a guest's own too, through the gateway): beside its
            // name when it is the older one, nothing when both are the same.
            if (Environment.GetEnvironmentVariable("MIRA_CHECK_PARTY") == "1")
            {
                var theirs = FileVersionInfo.GetVersionInfo(memberExe) is var file ? $"{file.FileMajorPart}.{file.FileMinorPart}.{file.FileBuildPart}" : "";
                await Until($"the member's Mira {theirs} known here", () => GroupLines().Any(x => !x.Me && x.Name == memberName && x.Says == theirs), 10);
                var lines = GroupLines();
                Require(lines[0] is { Me: true } mine && mine.Says == JellyfinClient.AppVersion, $"each one's Mira: {string.Join("; ", lines.Select(GroupVersions.Spoken))}");
                if (lines.First(x => x.Name == memberName).Older) chipName = $"{memberName}, Mira {theirs}";
            }
            _controlsVisible = true; UpdateGroupPill();
            Require(GroupChipsPanel.Children.OfType<FrameworkElement>().Count(x => System.Windows.Automation.AutomationProperties.GetName(x) == chipName) == 1,
                $"with the controls, the other one's chip, top right: {chipName}");
            await CaptureAsync(output, "together-chips");
            _controlsVisible = false; UpdateGroupPill();

            // Pause here, play there, a seek there.
            step = "pause from the host";
            Pause_Click(PauseButton, new RoutedEventArgs());
            await Until("the member pauses with the host", () => Member() is { Paused: true } && _mpv?.Flag("pause") == true, 15);
            await Task.Delay(TimeSpan.FromSeconds(1.5));
            Require(Math.Abs(Gap()) < 0.4, $"paused here: paused there, at the same image ({Gap():+0.00;-0.00} s apart)");
            await Ask("play");
            await Until("the host plays with the member", () => PlaysHere() && Member() is { Paused: false, Playing: true }, 20);
            await Task.Delay(TimeSpan.FromSeconds(3));
            Require(Math.Abs(Gap()) < 0.6, $"played on the member: played here ({Gap():+0.00;-0.00} s apart)");
            await Ask("seek 120");
            await Until("the host moves with the member", () => Math.Abs(Here() - 120) < 8 && PlaysHere() && Member() is { Paused: false }, 30);
            await Task.Delay(TimeSpan.FromSeconds(3));
            Require(Math.Abs(Gap()) < 0.6 && Here() > 118, $"moved on the member to 2:00: moved here ({Here():0.0} s, {Gap():+0.00;-0.00} s apart)");

            // A member ahead of the group (a player a little fast, a stall made up): caught up without the group stopping.
            (hostSeeks, memberSeeks, hostPauses) = (Sent("Seek"), Member().SentOf("Seek"), Sent("Pause"));
            await Ask("nudge 1.2");
            var pausedMeanwhile = false;
            step = "the member caught up by its speed";
            for (var timer = Stopwatch.StartNew(); Math.Abs(Gap()) > 0.2; await Task.Delay(250))
            {
                pausedMeanwhile |= _mpv?.Flag("pause") == true;
                if (timer.Elapsed.TotalSeconds > 60) throw new TimeoutException($"the member 1.2 s ahead: still {Gap():+0.00;-0.00} s apart after 60 s.");
            }
            Require(!pausedMeanwhile && Sent("Seek") == hostSeeks && Member().SentOf("Seek") == memberSeeks && Sent("Pause") == hostPauses,
                "the member 1.2 s ahead catches up by its speed: the group neither pauses nor moves");
            await Ask("nudge -5");
            await Until("the member caught up by a jump", () => Math.Abs(Gap()) < 0.6, 30);
            Require(_mpv?.Flag("pause") == false && Member().SentOf("Seek") == memberSeeks, $"the member 5 s behind jumps back to the group, which goes on ({Gap():+0.00;-0.00} s apart)");

            // Its stream opened again (another quality, an audio track): the group waits a moment, never moved by it.
            await Ask("reopen", 60);
            Info("the member's stream: " + (Member().Note ?? "no note"));
            await Until("the member plays again after its stream opened again", () => Member() is { Playing: true, Paused: false, Loaded: true } && PlaysHere(), 60);
            await Task.Delay(TimeSpan.FromSeconds(4));
            Require(Member().SentOf("Seek") == memberSeeks && Sent("Seek") == hostSeeks && Math.Abs(Gap()) < 0.8,
                $"the member's stream opened again: no seek for the group, both on the same image ({Gap():+0.00;-0.00} s apart)");

            // A subtitle file added while both watch, then deleted (NewSubtitles; ogsas, 2026-12-28): the host has the film as
            // it is, the member a conversion, as away from home. The file is in both lists, then in none; nobody's film
            // stops, moves nor opens again. A member of before 1.0 knows nothing of it: its film goes on all the same.
            SeekTo(30);
            await Until("both back at 0:30", () => Here() is > 28 and < 60 && PlaysHere() && Member() is { Playing: true, Paused: false, Loaded: true } && Math.Abs(Gap()) < 0.6, 40);
            var older = Member().Subtitles is null;
            if (!older)
            {
                await Ask("convert", 60);
                await Until("the member plays a conversion with the group", () => Member() is { Converted: true, Playing: true, Paused: false, Loaded: true } && PlaysHere() && Math.Abs(Gap()) < 0.4, 60);
                // Settled: what its new stream still tells the group is not the subtitles', nor a runner too slow for two players
                // while Jellyfin converts, which leaves one of them 3 s behind until it jumps back.
                var calm = Stopwatch.StartNew();
                await Until("both at their own speed for 5 s", () =>
                {
                    if (!PlaysHere() || _mpv?.Number("speed", 1) != 1 || Member() is not { Playing: true, Paused: false, Loaded: true, Speed: 1 } || Math.Abs(Gap()) >= 0.4) calm.Restart();
                    return calm.Elapsed.TotalSeconds >= 5;
                }, 60);
            }
            async Task Undisturbed(string what, Func<Task> act, Func<bool> done)
            {
                step = what;
                int Of(Dictionary<string, int> counts, params string[] names) => names.Sum(counts.GetValueOrDefault);
                int Told() => Of(_groupSent, "Pause", "Unpause", "Seek", "Buffering") + Of(Member().Sent, "Pause", "Unpause", "Seek", "Buffering") + Of(_groupHeard, "play", "pause", "seek") + Of(Member().Heard, "play", "pause", "seek");
                var (told, here, there, was, stopped, gaps) = (Told(), _mpv?.Loads, Member().Loads, Gap(), 0, new List<double>());
                var acting = act(); double? took = null;
                for (var timer = Stopwatch.StartNew(); took is null || timer.Elapsed.TotalSeconds < took + 6; await Task.Delay(250))
                {
                    if (took is null && acting.IsCompleted && done()) took = timer.Elapsed.TotalSeconds;
                    if (took is null && timer.Elapsed.TotalSeconds > 45) throw new TimeoutException($"{what}: not in both lists as expected after 45 s (here {string.Join(", ", BesideHere())}; there {string.Join(", ", Member().Subtitles ?? [])}).");
                    gaps.Add(Math.Abs(Gap()));
                    if (!PlaysHere() || Member() is not { Playing: true, Paused: false, Loaded: true }) stopped++;
                }
                await acting;
                var most = Enumerable.Range(1, gaps.Count - 2).Max(i => new[] { gaps[i - 1], gaps[i], gaps[i + 1] }.Order().ElementAt(1));
                Require(stopped == 0 && _mpv?.Loads == here && Member().Loads == there && Told() == told && most < 0.6,
                    FormattableString.Invariant($"{what}: known to both after {took:0.0} s, nobody's film stops, moves nor opens again ({Told() - told} group command(s), stopped {stopped / 4.0:0.0} s, opened again {_mpv?.Loads - here} here and {Member().Loads - there} there, {was:+0.00;-0.00} s apart before, at most {most:0.00} s since)"));
            }
            List<string> BesideHere() => [.. (_session.Source?.MediaStreams ?? []).Where(x => x is { Type: "Subtitle", IsExternal: true, Path.Length: > 0 }).Select(x => x.Path!)];
            var besides = BesideHere(); var dropped = Path.Combine(output, "Ensemble.fr.srt");
            await File.WriteAllTextAsync(dropped, "1\n00:00:00,000 --> 00:04:00,000\nBonjour\n");
            await Undisturbed("a subtitle file dropped on the host's player", () => LoadSubtitleFileAsync(dropped), () => BesideHere().Except(besides).Any() && (older || Member().Subtitles!.Except(besides).Any()));
            var added = BesideHere().Except(besides).Single();
            if (!older)
            {
                await Undisturbed("« Show » on the member", () => Ask("show"), () => Member().Shown == added);
                await CaptureAsync(output, "together-subtitles");
            }
            await Undisturbed("that file deleted by the host" + (older ? "" : " while the member reads it"), () => DeleteSubtitleAsync(added, new(), new(), new()), () => !BesideHere().Contains(added) && (older || Member() is { Shown: null } m && !m.Subtitles!.Contains(added)));
            File.Delete(dropped);

            // The next episode: the first one asked replaces the film (asked first), then each one goes on by itself.
            step = "the episodes for the group";
            await PlayAsync(episodes[0], fromStart: true, chosen: true);
            await Until("« Replace » offered", () => _replaceOffered is not null, 20);
            await PlayAsync(episodes[0], fromStart: true, chosen: true);
            await Until("the first episode for both", () => _session.Item?.Id == episodes[0].Id && PlaysHere() && Member() is { Playing: true, Paused: false } m && m.Item == episodes[0].Id, 90);
            Require(true, "an episode put on in the group: replaces the film for both, once asked");
            await Until("the next episode for both, by itself", () => _session.Item?.Id == episodes[1].Id && PlaysHere() && Member() is { Playing: true, Paused: false } m && m.Item == episodes[1].Id, 120);
            await Task.Delay(TimeSpan.FromSeconds(3));
            Require(Math.Abs(Gap()) < 1, $"the end of an episode: the next one plays for both, at the same moment ({Gap():+0.00;-0.00} s apart)");
            await CaptureAsync(output, "together-next");

            // « Cancel » on the member's countdown: the host's goes too, and nobody goes on once the episode ends.
            await Ask("cancel", 60);
            await Until("the host stays on the episode", () => _skips.Stay, 10);
            Require(!_skips.Counting && Member().Stay, "« Cancel » on the member: the host's countdown goes too, the group stays on this episode");
            await CaptureAsync(output, "together-stays");
            var end = episodes[1].RunTimeTicks!.Value / 1e7;
            await Until("the episode's end", () => !(_playing && _session.Item?.Id == episodes[1].Id && Here() < end - 0.5), 60);
            await Task.Delay(TimeSpan.FromSeconds(10));
            Require(_session.Item?.Id != episodes[2].Id && Member().Item != episodes[2].Id && _groupQueue?.ItemId != episodes[2].Id,
                "after « Cancel », the episode ends and nobody starts the next one");
            Info($"sent by the host: {string.Join(", ", _groupSent.Select(x => $"{x.Key} {x.Value}"))}; by the member: {string.Join(", ", Member().Sent.Select(x => $"{x.Key} {x.Value}"))}");
        }
        catch (Exception ex)
        {
            var there = member is { } m ? $"member: {m.Item ?? "nothing"} at {m.Position:0.0} s, paused {m.Paused}, group {m.GroupState ?? "none"}, error {m.Error ?? "none"}, {m.Note ?? "no note"}" : "member: nothing heard";
            var state = $"(step: {step}; playing {_playing}, loaded {_loaded}, item {_session.Item?.Name ?? "none"}, group {_group?.State ?? "none"}, mpv " +
                (_mpv is { } mpv ? $"time-pos {mpv.Number("time-pos"):0.0}, pause {mpv.Flag("pause")}" : "none") + $"; {there})";
            checks.Add("FAIL " + ex.GetType().Name + ": " + ex.Message + " " + state + "\n" + ex.StackTrace + "\nLast seconds:\n" + string.Join("\n", timeline.TakeLast(30)));
            // A member that stopped writing: gone, or its threads where they are stuck (dotnet-stack, when the runner has it).
            if (second is not null && member is { } last && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - last.At > 5_000)
                checks.Add("INFO the member " + (second.HasExited ? $"ended ({second.ExitCode})" : $"still runs, responding {second.Responding}:\n" + await StacksAsync(second.Id)));
            if (Environment.GetEnvironmentVariable("MIRA_CHECK_MEMBER_PROFILE") is { Length: > 0 } profile && Path.Combine(profile, "errors.log") is var errors && File.Exists(errors))
                checks.Add("INFO the member's errors.log:\n" + string.Join("\n", File.ReadLines(errors).TakeLast(20)));
            Environment.ExitCode = 1;
        }
        finally
        {
            sampling.Cancel();
            await File.WriteAllLinesAsync(Path.Combine(output, "timeline.txt"), timeline);
            if (second is not null)
            {
                try
                {
                    for (var attempt = 0; attempt < 50; attempt++) { try { await File.AppendAllTextAsync(askPath, $"{asked + 1} quit\n"); break; } catch (IOException) { await Task.Delay(50); } }
                    if (!second.WaitForExit(20_000)) second.Kill();
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
                second.Dispose();
            }
            if (_group is not null) await LeaveGroupAsync();
            await File.WriteAllLinesAsync(Path.Combine(output, "result.txt"), checks);
            Close();
        }
    }

    /// <summary>The managed threads of a process where they are (dotnet-stack report), or why not.</summary>
    private static async Task<string> StacksAsync(int process)
    {
        try
        {
            using var stacks = Process.Start(new ProcessStartInfo("dotnet-stack", $"report -p {process}") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true })
                ?? throw new InvalidOperationException("dotnet-stack did not start");
            var read = stacks.StandardOutput.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await stacks.WaitForExitAsync(timeout.Token);
            return await read + await stacks.StandardError.ReadToEndAsync();
        }
        catch (Exception ex) { return "no stacks: " + ex.Message; }
    }

    /// <summary>
    /// The member of the together check: signed in as MIRA_CHECK_MEMBER_USER, it does what ask.txt says (join a group,
    /// pause or play with its own button, seek with its own bar, move its player without telling the group, open its
    /// stream again, « Cancel » once its countdown shows) and writes where it is in state.json. It ends with « quit »,
    /// or when the host's process is gone.
    /// </summary>
    private async Task RunTogetherMemberAsync()
    {
        var folder = Path.GetFullPath(_args[Array.IndexOf(_args, "--together-member") + 1]);
        var host = int.TryParse(_args.ElementAtOrDefault(Array.IndexOf(_args, "--host") + 1), out var id) ? id : 0;
        var statePath = Path.Combine(folder, "state.json"); var askPath = Path.Combine(folder, "ask.txt");
        var done = 0; string? error = null, note = null; var server = "";
        void Write()
        {
            var mpv = _mpv;
            var state = new MemberState(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), _listening, _group?.GroupId, _group?.State, _group?.Participants.Count ?? 0, _playing ? _session.Item?.Id : null,
                _groupQueue?.PlaylistItemId, _loaded, _playing, mpv?.Flag("pause") ?? true, mpv?.Number("time-pos", _session.Position) ?? _session.Position, mpv?.Number("speed", 1) ?? 1,
                _skips.Stay, _skips.Counting, new(_groupSent), new(_groupHeard), done, error, note, mpv?.Flag("seeking") == true, mpv?.Flag("paused-for-cache") == true,
                _converted is not null, mpv?.Loads ?? 0, [.. (_session.Source?.MediaStreams ?? []).Where(x => x is { Type: "Subtitle", IsExternal: true, Path.Length: > 0 }).Select(x => x.Path!)],
                mpv is null ? null : _besideSubtitles.Shown(mpv.Get("sid"), _converted).Path);
            try { File.WriteAllText(statePath + ".tmp", JsonSerializer.Serialize(state, Json.Options)); File.Move(statePath + ".tmp", statePath, overwrite: true); }
            // The host reading it at that moment: « access denied » on Windows, written again 150 ms later.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        var writer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        writer.Tick += (_, _) => Write(); writer.Start();
        // Whatever the PC's language: the French file added while it plays waits for « Show » here (on a French PC it showed by itself).
        _settings.SubtitleLanguage = "eng";
        try
        {
            // The member's own way to Jellyfin when it has one (the together lab: a slower, uneven network, tools/together/netem.mjs).
            server = Environment.GetEnvironmentVariable("MIRA_CHECK_MEMBER_SERVER") is { Length: > 0 } own ? own
                : Environment.GetEnvironmentVariable("MIRA_CHECK_SERVER") ?? throw new InvalidOperationException("MIRA_CHECK_SERVER is not set.");
            var user = Environment.GetEnvironmentVariable("MIRA_CHECK_MEMBER_USER") ?? throw new InvalidOperationException("MIRA_CHECK_MEMBER_USER is not set.");
            var password = Environment.GetEnvironmentVariable("MIRA_CHECK_MEMBER_PASSWORD") ?? "";
            _fallbackRefresh.Stop(); _searchTimer.Stop(); Width = 1280; Height = 800;
            _settings.Volume = 0; _settings.AutoNext = true; _settings.AutoSkip = false; _settings.Quality = StreamQuality.Max;
            // mpv's own rendering: « Cinéma » (display-resample, deband) drawn by WARP played two players at a third of their speed.
            _settings.Picture = PictureQuality.Standard;
            Connection connection;
            using (var signIn = new JellyfinClient(new(server, "", user, "", _profile.DeviceId))) connection = await signIn.LoginAsync(user, password);
            _profile.SaveConnection(connection);
            await ActivateConnectionAsync(connection);
            WhatsNewOverlay.Visibility = WelcomeOverlay.Visibility = GuideOverlay.Visibility = LoginOverlay.Visibility = Visibility.Collapsed;
            while (true)
            {
                await Task.Delay(150);
                if (host > 0) { try { using var alive = Process.GetProcessById(host); if (alive.HasExited) break; } catch (ArgumentException) { break; } }
                string[] lines;
                try { lines = File.Exists(askPath) ? await File.ReadAllLinesAsync(askPath) : []; }
                catch (IOException) { continue; }
                var next = lines.Select(x => x.Split(' ', 2)).FirstOrDefault(x => int.TryParse(x[0], out var n) && n == done + 1);
                if (next is null) continue;
                var (verb, rest) = (next.ElementAtOrDefault(1)?.Split(' ', 2) is { } words ? (words[0], words.ElementAtOrDefault(1)) : ("", null));
                if (verb == "quit") break;
                try { error = null; await DoAsync(verb, rest); }
                catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; }
                done++; Write();
            }
        }
        catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; Write(); await Task.Delay(TimeSpan.FromSeconds(30)); }
        finally
        {
            writer.Stop();
            if (_group is not null) await LeaveGroupAsync();
            Close();
        }

        async Task DoAsync(string verb, string? rest)
        {
            double Number() => double.Parse(rest ?? "", System.Globalization.CultureInfo.InvariantCulture);
            switch (verb)
            {
                case "join":
                    await EnterGroupAsync(c => c.SyncJoinAsync(rest!), invite: false, quiet: true);
                    if (_group is null) throw new InvalidOperationException("not in the group");
                    break;
                // The host's party link opened, as its guest named Léa: its session goes through the extension's gateway.
                case "party":
                {
                    await AskPartyAsync(server, rest!);
                    PartyNameBox.Text = "Léa";
                    await OpenPartyGuestAsync();
                    for (var timer = Stopwatch.StartNew(); !(_group is not null && _partyStage == PartyStage.In); await Task.Delay(100))
                        if (timer.Elapsed.TotalSeconds > 60) throw new TimeoutException($"not in the host's group as its guest ({_partyStage}{(PartyError.Text is { Length: > 0 } why ? ": " + why : "")})");
                    break;
                }
                // Its own play button, as a press.
                case "pause" or "play":
                    if (_mpv is null || !_loaded) throw new InvalidOperationException("nothing playing");
                    if (_mpv.Flag("pause") != (verb == "pause")) Pause_Click(PauseButton, new RoutedEventArgs());
                    break;
                // Its own bar, released there.
                case "seek": SeekTo(Number()); break;
                // The player moved without the group knowing (a stall made up, a player a little fast or slow).
                // Done once mpv is there: its seek takes a moment, and a state written meanwhile still gave the old place, so
                // the host saw the member back with the group at once and asked the next thing of a member 5 s behind
                // (« the member's stream opened again », 8 failures from 2026-12-05 to 12-10).
                case "nudge":
                {
                    if (_mpv is null || !_loaded) throw new InvalidOperationException("nothing playing");
                    var target = _mpv.Number("time-pos") + Number();
                    _mpv.Set("time-pos", target.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    // There (it plays on from the target), or its seek seen to end (the group may already have moved it on).
                    var sought = false;
                    for (var timer = Stopwatch.StartNew(); ; await Task.Delay(50))
                    {
                        if (_mpv is not { } mpv) throw new InvalidOperationException("nothing playing");
                        var seeking = mpv.Flag("seeking"); sought |= seeking;
                        if (!seeking && (sought || Math.Abs(mpv.Number("time-pos") - target - timer.Elapsed.TotalSeconds) < Math.Min(0.5, Math.Abs(Number()) / 2))) break;
                        if (timer.Elapsed.TotalSeconds > 10) throw new TimeoutException(FormattableString.Invariant($"mpv not at {target:0.00} s after 10 s"));
                    }
                    break;
                }
                // Its next audio track, chosen in its menu.
                case "audio":
                    if (_mpv is null || !_loaded) throw new InvalidOperationException("nothing playing");
                    var audio = _mpv.Tracks().Where(t => t.Type == "audio").ToList();
                    if (audio.Count < 2) throw new InvalidOperationException("one audio track only");
                    ChooseTrack("aid", audio[(audio.FindIndex(t => t.Id == _mpv.Get("aid")) + 1) % audio.Count].Id);
                    break;
                // Another stream, Jellyfin converting the film as for a weak connection.
                case "convert":
                {
                    _qualityCeiling = 500_000;
                    if (!await ReopenStreamAsync(always: true)) throw new InvalidOperationException("the stream did not open again");
                    for (var timer = Stopwatch.StartNew(); !(_loaded && _startChosen) && timer.Elapsed.TotalSeconds < 40; await Task.Delay(50)) { }
                    if (_converted is null) throw new InvalidOperationException("the film is not converted under 0.5 Mb/s");
                    break;
                }
                // « Show » on the line that says the new subtitles (French ones, which its settings do not ask for).
                case "show":
                    for (var timer = Stopwatch.StartNew(); _statusAction is null || !Equals(PlayerStatusAction.Content, NewSubtitles.Show); await Task.Delay(50))
                    {
                        if (timer.Elapsed.TotalSeconds > 10) throw new TimeoutException($"no « {NewSubtitles.Show} » on the video ({PlayerStatusText.Text})");
                    }
                    PlayerStatusAction_Click(PlayerStatusAction, new RoutedEventArgs());
                    break;
                case "reopen":
                {
                    // Where it was, where it asked mpv to start, and where mpv is once loaded: said with a failure.
                    var was = _mpv?.Number("time-pos") ?? 0;
                    if (!await ReopenStreamAsync(always: true)) throw new InvalidOperationException("the stream did not open again");
                    var asked = _session.Position;
                    for (var timer = Stopwatch.StartNew(); !_loaded && timer.Elapsed.TotalSeconds < 20; await Task.Delay(50)) { }
                    note = FormattableString.Invariant($"reopened at {was:0.00} s, loaded from {asked:0.00} s, mpv at {_mpv?.Number("time-pos") ?? 0:0.00} s once loaded");
                    break;
                }
                // « Cancel » on its countdown, once it shows.
                case "cancel":
                    for (var timer = Stopwatch.StartNew(); !_skips.Counting; await Task.Delay(100))
                        if (timer.Elapsed.TotalSeconds > 50) throw new TimeoutException("no countdown");
                    SkipCancel_Click(SkipCancel, new RoutedEventArgs());
                    break;
                default: throw new InvalidOperationException("unknown request " + verb);
            }
        }
    }
}
