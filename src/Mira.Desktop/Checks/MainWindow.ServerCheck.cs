using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Mira.Core;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Mira for Windows against a real Jellyfin (--server-check, tools/server-check.ps1): the one of tools/web/setup.mjs
    /// on this PC, named by MIRA_CHECK_SERVER (at this PC's network address: a stream from Jellyfin, not its file), _USER
    /// and _PASSWORD; MIRA_STOP and MIRA_START stop and start it (commands for cmd.exe). Sign-in and Home, the file of a
    /// Jellyfin on this PC read directly, a film played as it is then converted under a lower quality, Jellyfin stopped
    /// and started again under it, « Garder sur ce PC » played without Jellyfin, « Regarder ensemble » with a second
    /// device of the account (its requests made here), « Mettre à la Corbeille » on a real library folder. Lines PASS,
    /// INFO and FAIL in result.txt, captures beside it.
    /// </summary>
    private async Task RunServerCheckAsync()
    {
        var output = Path.GetFullPath(_args[Array.IndexOf(_args, "--server-check") + 1]); Directory.CreateDirectory(output);
        if (Environment.GetEnvironmentVariable("MIRA_TRIAL") is { Length: > 0 }) { await RunTrialAsync(output); return; }
        var checks = new List<string>(); var step = "start";
        void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); checks.Add("PASS " + message); }
        void Info(string message) => checks.Add("INFO " + message);
        async Task Until(string what, Func<bool> test, double seconds)
        {
            step = what;
            for (var timer = Stopwatch.StartNew(); !test(); await Task.Delay(100))
                if (timer.Elapsed.TotalSeconds > seconds) throw new TimeoutException($"{what}: not within {seconds} s.");
        }
        async Task<T> UntilServer<T>(string what, Func<Task<T?>> test, double seconds) where T : class
        {
            step = what;
            for (var timer = Stopwatch.StartNew(); ; await Task.Delay(1000))
            {
                try { if (await test() is { } value) return value; }
                catch (Exception ex) when (IsExpected(ex)) { }
                if (timer.Elapsed.TotalSeconds > seconds) throw new TimeoutException($"{what}: not within {seconds} s.");
            }
        }
        // The video moves on: two seconds further within 30 s (a runner without a graphics card starts slowly).
        async Task<double> Advancing(string what)
        {
            step = what;
            var before = _mpv?.Number("time-pos") ?? 0; var after = before;
            for (var timer = Stopwatch.StartNew(); after - before < 2; await Task.Delay(250))
            {
                if (timer.Elapsed.TotalSeconds > 30) throw new InvalidOperationException($"{what}: the video does not move on ({before:0.0} s, then {after:0.0} s in 30 s).");
                after = _mpv?.Number("time-pos") ?? 0;
            }
            return after;
        }
        async Task Shot(string name) { await ArtworkAsync(); await CaptureAsync(output, name); }
        Friend? friend = null;
        try
        {
            var server = Environment.GetEnvironmentVariable("MIRA_CHECK_SERVER"); var user = Environment.GetEnvironmentVariable("MIRA_CHECK_USER");
            var password = Environment.GetEnvironmentVariable("MIRA_CHECK_PASSWORD");
            if (_demo || string.IsNullOrEmpty(server) || string.IsNullOrEmpty(user) || password is null || !_args.Contains("--data")
                || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MIRA_STOP")) || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MIRA_START")))
                throw new InvalidOperationException("The server check needs MIRA_CHECK_SERVER, _USER and _PASSWORD, MIRA_STOP and MIRA_START, an isolated --data profile and no demo.");
            _fallbackRefresh.Stop(); _searchTimer.Stop(); Width = 1440; Height = 900;
            _settings.Volume = 0; _settings.AutoNext = false; _settings.AutoSkip = false; _settings.Quality = StreamQuality.Max;

            step = "sign-in";
            Connection connection;
            using (var signIn = new JellyfinClient(new(server, "", user, "", _profile.DeviceId))) connection = await signIn.LoginAsync(user, password);
            _profile.SaveConnection(connection);
            await ActivateConnectionAsync(connection);
            WhatsNewOverlay.Visibility = WelcomeOverlay.Visibility = GuideOverlay.Visibility = LoginOverlay.Visibility = Visibility.Collapsed;
            // Mira opened before Jellyfin (at sign-in, the network still down). The libraries and genres Jellyfin last said
            // are kept with the account's Home and offered at once (KeptHome, 2026-12-06). With none kept (a cache from
            // before), they come once Jellyfin answers, without opening Mira again: before, never in that session (night
            // audit, 2026-11-19).
            step = "opened before Jellyfin";
            await Until("the first page", () => !_catalog.Loading && LibraryFilter.Items.Count > 1 && GenreFilter.Items.Count > 1, 60);
            // Written behind the page: read back from the account's cache, as the next opening reads them.
            var cache = _store ?? throw new InvalidOperationException("No library cache after signing in.");
            await Until("the libraries and genres kept for the next opening",
                () => cache.Load<List<LibrarySection>>(KeptHome.LibrariesKey) is { Count: > 0 } && cache.Load<LibraryChoices>(KeptHome.ChoicesKey) is { Filters.Genres.Length: > 0 }, 30);
            static string[] Offered(ComboBox box) => [.. box.Items.OfType<ComboBoxItem>().Select(x => $"{x.Content} ({x.Tag})")];
            var (libraries, genres, views) = (Offered(LibraryFilter), Offered(GenreFilter), _homeLibraries.Count);
            await RunServerCommandAsync("MIRA_STOP");
            await ActivateConnectionAsync(connection);
            var (keptLibraries, keptGenres) = (Offered(LibraryFilter), Offered(GenreFilter));
            Require(keptLibraries.SequenceEqual(libraries) && keptGenres.SequenceEqual(genres) && _homeLibraries.Count == views,
                $"opened while Jellyfin is stopped: its libraries ({keptLibraries.Length - 1} of {libraries.Length - 1}) and genres ({keptGenres.Length - 1} of {genres.Length - 1}) offered at once, kept as it last said them");
            // Nothing of them kept: the account's cache as Mira wrote it before 2026-12-06, « Recently added » and the resume row only.
            var reopened = _store ?? throw new InvalidOperationException("No library cache with Jellyfin stopped.");
            await Task.Run(() => reopened.Forget(KeptHome.Keys));
            // Opened again while the banner's title loads from the stopped Jellyfin (a sign-in, « Who's watching? », back
            // home from Tailscale): the load left behind holds nothing. It kept the banner busy, empty and still for the whole
            // session (2026-12-06: lot 5's first run of these two openings). Asked here so that one is surely under way.
            ShowHeroCandidate();
            if (!_heroLoads.Busy) throw new InvalidOperationException($"No banner title loading as the account opens again ({_heroCandidates.Count} candidates).");
            await ActivateConnectionAsync(connection);
            Require(LibraryFilter.Items.Count == 1 && GenreFilter.Items.Count == 1 && _homeLibraries.Count == 0, "opened while Jellyfin is stopped, none of them kept: no library nor genre offered yet");
            await RunServerCommandAsync("MIRA_START");
            await UntilServer("the libraries once Jellyfin is back", async () => { await RefreshAsync(quiet: true); return LibraryFilter.Items.Count > 1 && GenreFilter.Items.Count > 1 ? "" : null; }, 180);
            Require(_homeLibraries.Count >= 3, $"Jellyfin back: its libraries ({LibraryFilter.Items.Count - 1}) and genres ({GenreFilter.Items.Count - 1}) offered in the same session");
            var client = _client ?? throw new InvalidOperationException("No connection after signing in.");
            Info($"Jellyfin {await client.ServerVersionAsync()} at {client.Connection.Server}");
            Require(LoginOverlay.Visibility == Visibility.Collapsed && client.Connection.UserName == user, $"signs in to Jellyfin as {user}");
            await Until("Home", () => !_catalog.Loading && _catalog.Items.Count > 0, 30);
            Require(_homeLibraries.Count >= 3 && _catalog.Items.Count >= 4, $"Home shows the server's titles ({_catalog.Items.Count}) and libraries ({string.Join(", ", _homeLibraries.Select(x => x.Name))})");
            await Until("the banner's title once Jellyfin is back", () => _hero is not null && !_heroLoads.Busy, 30);
            Require(true, $"the account opened again while the banner's title loaded from the stopped Jellyfin: once it is back, the banner shows « {_hero!.DisplayTitle} », free to move on");
            await Shot("server-home");
            step = "the home banner"; await CheckCarouselAsync(checks, Require);

            // The test films, by their folder: Jellyfin may name them after what it finds on the Internet.
            async Task<MediaItem?> FindFilm(string folder)
            {
                foreach (var film in (await client.BrowseAsync("Movie", limit: 200)).Items)
                    if (await client.ItemAsync(film.Id) is { Path: { } path } full && path.Replace('/', '\\').Contains('\\' + folder + '\\', StringComparison.OrdinalIgnoreCase)) return full;
                return null;
            }
            var scanned = false;
            var cut = await UntilServer("the film « Coupure Test » in the library", async () =>
            {
                if (await FindFilm("Coupure Test (2025)") is { RunTimeTicks: > 0 } found) return found;
                if (!scanned) scanned = await client.ScanLibrariesAsync();
                return null;
            }, 180);
            var duration = cut.RunTimeTicks!.Value / 1e7;

            // Jellyfin on this PC by its own address (127.0.0.1): the film's file, read by mpv without Jellyfin.
            step = "the file of a Jellyfin on this PC";
            using (var loopback = new JellyfinClient(connection with { Server = new UriBuilder(client.Connection.Server) { Host = "127.0.0.1" }.Uri.AbsoluteUri }))
            {
                var local = await ServerStreams.OpenAsync(loopback, new ConnectionSpeed(), StreamQuality.Max, cut, new StreamWish(0), _settings.AudioLanguage, ReachableFileAsync);
                Require(!local.Converted && local.Authorization is null && File.Exists(local.Location) && string.Equals(local.Location, cut.Path, StringComparison.OrdinalIgnoreCase),
                    "at 127.0.0.1, Jellyfin's file is read from the disk, without a token");
            }

            step = "the film's page";
            await ShowDetailsAsync(cut);
            await Until("the page's « … » (Jellyfin on this PC)", () => FilesButton.Visibility == Visibility.Visible && _titleMore is { Files: true, Admin: true }, 15);
            Require(true, "the page of a film offers its files and « Identifier… » to an administrator on the PC of Jellyfin");
            await Shot("server-film");

            // Played as it is, from Jellyfin's address: the token in the header, never in the address.
            await PlayAsync(cut); await Until("the film plays as it is", () => _loaded, 40);
            Require(_stream is { Converted: false } file && file.Location.StartsWith(client.Connection.Server, StringComparison.OrdinalIgnoreCase)
                && !file.Location.Contains("key=", StringComparison.OrdinalIgnoreCase) && file.Authorization?.Contains("Token=", StringComparison.Ordinal) == true,
                "the film streams as it is from Jellyfin, its token in mpv's header only");
            await Advancing("the film as it is plays");
            var viewer = await UntilServer("Jellyfin sees this playback", async () => (await client.ViewersAsync()).FirstOrDefault(x => x.Own && x.Name == cut.Name), 30);
            Require(viewer.Method == "DirectPlay", $"Jellyfin's dashboard shows this PC playing the file as it is ({viewer.Method})");
            // A small read-ahead from here on: a stream cut shows in seconds, as on a slow line.
            _mpv!.Set("demuxer-max-bytes", "2MiB"); _mpv.Set("demuxer-readahead-secs", "4"); _mpv.Set("cache-secs", "4");

            // A lower quality: Jellyfin's conversion (HLS), from where the film was.
            var before = _mpv.Number("time-pos");
            await ChooseQualityAsync("1500000");
            await Until("the conversion plays", () => _loaded && _stream is { Converted: true }, 60);
            var converted = _stream!;
            Require(converted.Location.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) && !converted.Location.Contains("key=", StringComparison.OrdinalIgnoreCase) && converted.Bitrate == 1_500_000,
                $"1.5 Mb/s: Jellyfin converts ({string.Join(", ", converted.Reasons)}), its address without the token");
            var at = await Advancing("the conversion plays");
            Require(at >= before - 2, $"the conversion goes on where the file was ({before:0.0} s, then {at:0.0} s)");
            viewer = await UntilServer("Jellyfin sees the conversion", async () => (await client.ViewersAsync()).FirstOrDefault(x => x.Own && x.Name == cut.Name && x.Method == "Transcode"), 30);
            Require(viewer.Conversion is not null, $"Jellyfin's dashboard shows the conversion ({viewer.Conversion?.VideoCodec}, {viewer.Conversion?.Bitrate} b/s)");

            // Jellyfin stopped under the conversion, then started again.
            var cutAt = _mpv!.Number("time-pos");
            await RunServerCommandAsync("MIRA_STOP");
            await Until("the player waits for Jellyfin", () => _wake == WakeState.Waiting && PlayerStatus.Visibility == Visibility.Visible && PlayerStatusText.Text == StreamRecovery.LostText, 90);
            Require(_playing && _session.Item?.Id == cut.Id, $"Jellyfin stopped at {cutAt:0.0} s: the player waits for it and says so, never the end of the film");
            await CaptureAsync(output, "server-cut");
            await RunServerCommandAsync("MIRA_START");
            await Until("the film goes on once Jellyfin is back", () => _loaded && !_recovering && _wake == WakeState.None && _stream is { Converted: true }, 180);
            var resumed = await Advancing("the film goes on once Jellyfin is back");
            Require(resumed >= cutAt - 3 && resumed < duration * LibraryStore.WatchedThreshold, $"Jellyfin back: the conversion opened again where it was ({resumed:0.0} s)");
            Require((await client.ItemAsync(cut.Id)).UserData.Played == false, "the film cut short is not counted as watched");
            await StopPlaybackAsync(); ReturnToLibrary();
            await UntilServer("« Continuer à regarder »", async () => { await RefreshAsync(quiet: true); return _catalog.Resume.FirstOrDefault(x => x.Id == cut.Id); }, 30);
            Require(true, "the film stopped halfway is in « Continuer à regarder »");

            // Two titles back to back in the engine playing (smoothness lot 7): the first one's stop reaches Jellyfin, the
            // second one's start after it (Jellyfin shows the second playing), the first one's place kept on the server.
            var later = await FindFilm("Signes Test (2022)") ?? throw new InvalidOperationException("The film « Signes Test » is not in the library.");
            var left = (await client.ItemAsync(cut.Id)).UserData.PlaybackPositionTicks / 1e7;
            await PlayAsync(cut); await Until("the film plays again, for the next title", () => _loaded && _started, 40);
            _mpv!.Command("seek", (left > duration / 2 ? duration * .2 : duration * .6).ToString(CultureInfo.InvariantCulture), "absolute");
            var stoppedAt = await Advancing("the film plays from elsewhere");
            var playing = _mpv; _mpv.Set("sub-delay", "0.7");
            await PlayAsync(later); await Until("the next film plays", () => _loaded && _started && _session.Item?.Id == later.Id, 40);
            if (_engineRefusal is null) Require(ReferenceEquals(playing, _mpv) && Math.Abs(_mpv!.Number("sub-delay")) < .001, "the next film goes into the engine playing, the first one's subtitle timing put back");
            else Info("the next film got a new engine: " + _engineRefusal);
            if (_nextTitleShown is { } shown) Info($"the next film shown {shown.Ms:0} ms after the first one stopped (engine {(shown.Kept ? "kept" : "new")})");
            await Advancing("the next film plays");
            await UntilServer("Jellyfin sees the next film playing", async () => (await client.ViewersAsync()).FirstOrDefault(x => x.Own && x.Name == later.Name), 30);
            Require(true, "Jellyfin sees the next film playing: its start came after the first one's stop");
            var place = await UntilServer("Jellyfin keeps where the first film stopped", async () =>
                (await client.ItemAsync(cut.Id)).UserData.PlaybackPositionTicks / 1e7 is var at && Math.Abs(at - stoppedAt) < 10 ? (object)at : null, 30);
            Require(true, $"the first film's stop reached Jellyfin: its place {place:0} s (stopped near {stoppedAt:0} s, {left:0} s before)");
            await StopPlaybackAsync(); ReturnToLibrary();

            // Left further on from another device of the account while the film's page is open here (B1-5, 2026-12-25): the
            // page follows Jellyfin, and Play goes from there, even from a page Jellyfin told nothing.
            await Until("Jellyfin's WebSocket open before another device's place", () => _listening && _offlineSince is null, 90);
            await ShowDetailsAsync(cut);
            await Until("the film's page read", () => _detail?.Id == cut.Id && _detail.UserData.PlaybackPositionTicks > 0, 20);
            var stale = _detail! with { UserData = _detail.UserData with { } }; var elsewhere = Math.Round(duration * .4);
            SavedUserData Elsewhere(double seconds) => new(client.Connection.UserId, false, 1, TimeSpan.FromSeconds(seconds).Ticks, false, DateTimeOffset.UtcNow, null, null);
            await client.SetUserDataAsync(cut.Id, Elsewhere(elsewhere));
            await Until("the open page at the other device's place", () => _detail is { } open && Math.Abs(open.UserData.PlaybackPositionTicks / 1e7 - elsewhere) < 1, 20);
            Require(true, $"the film left at {elsewhere:0} s on another device: its open page follows (it said {stale.UserData.PlaybackPositionTicks / 1e7:0} s)");
            await PlayAsync(stale); await Until("the film plays from the other device's place", () => _loaded && _started, 40);
            var startedAt = _mpv!.Number("time-pos"); var expected = PlaybackSession.ResumeBack(elsewhere, _settings.ResumeBack);
            Require(startedAt >= expected - 2 && startedAt < expected + 10, $"Play from a page still at the older place goes from the other device's ({startedAt:0.0} s, {expected:0} s expected)");
            await StopPlaybackAsync(); ReturnToLibrary();

            // The next title opening from the player (the next episode by itself, its file just ended), then the player
            // closed while Jellyfin answers: it stays closed. Before, the title started a moment later, the player back.
            await PlayAsync(cut); await Until("the film plays again", () => _loaded, 40);
            await StopPlaybackAsync();
            step = "the player closed while the next title opens";
            var opening = PlayAsync(later);
            await LeavePlayerAsync();
            await opening; await Task.Delay(3000);
            Require(!_playing && _mpv is null && PlayerShell.Visibility != Visibility.Visible && _session.Item?.Id != later.Id,
                $"the player closed while the next title opened: it stays closed (playing {_playing}, {_session.Item?.Name})");

            // « Garder sur ce PC »: the file and its subtitles, then played with Jellyfin stopped.
            _settings.Quality = StreamQuality.Auto;
            var dawn = await FindFilm("Aube Test (2021)") ?? throw new InvalidOperationException("The film « Aube Test » is not in the library.");
            await KeepOfflineAsync([dawn]);
            await Until("the copy is kept on this PC", () => CopyOf(dawn.Id) is { Complete: true }, 120);
            var copy = CopyOf(dawn.Id)!;
            Require(File.Exists(copy.VideoPath) && new FileInfo(copy.VideoPath).Length == copy.Size && copy.Subtitles.Count >= 1 && copy.Subtitles.All(x => File.Exists(Path.Combine(copy.Folder, x.File))),
                $"« Garder sur ce PC » keeps the file ({OfflineCopies.SizeText(copy.Size)}) and its subtitles ({copy.Subtitles.Count})");
            await RunServerCommandAsync("MIRA_STOP");
            await PlayAsync(dawn); await Until("the copy plays without Jellyfin", () => _loaded, 30);
            Require(_stream is null && _playingCopy?.Item.Id == dawn.Id && string.Equals(_playLocation, copy.VideoPath, StringComparison.OrdinalIgnoreCase), "Jellyfin stopped: the copy kept on this PC plays");
            await Advancing("the copy plays without Jellyfin");
            await StopPlaybackAsync(); ReturnToLibrary();
            await RunServerCommandAsync("MIRA_START");
            await UntilServer("Jellyfin back", async () => await client.PingAsync() ? client : null, 180);

            // « Regarder ensemble » with another device of the account: its requests made here, as Mira web makes them.
            await Until("Jellyfin's WebSocket open again", () => _listening, 90);
            // « Sur ce PC », made of the copies' own details: where the film was left on another device (B1-6).
            step = "« Sur ce PC » at another device's place";
            // Once this PC's own stop, made without Jellyfin, has reached it: sent after, it would be the later of the two.
            await Until("the place reached without Jellyfin delivered", () => _offlineSince is null && _store?.Peek() is null, 90);
            var further = Math.Round(dawn.RunTimeTicks!.Value / 1e7 * .5);
            await UntilServer("the other device's place kept by Jellyfin", async () => { await client.SetUserDataAsync(dawn.Id, Elsewhere(further)); return client; }, 60);
            _catalog.View = "offline"; await RefreshAsync();
            var keptAt = _catalog.Items.FirstOrDefault(x => x.Id == dawn.Id)?.UserData.PlaybackPositionTicks / 1e7;
            Require(keptAt is { } known && Math.Abs(known - further) < 1, $"« Sur ce PC » shows where the film was left on another device ({keptAt:0} s, {further:0} s there, {(await client.ItemAsync(dawn.Id)).UserData.PlaybackPositionTicks / 1e7:0} s on Jellyfin, waiting {_store?.Peek()?.Kind ?? "nothing"}, offline {_offlineSince is not null})");
            _catalog.View = "home"; await NavigateLibraryAsync();
            // Jellyfin answers its ping a moment before it signs anyone in (503 « Jellyfin démarre »): asked again until it does.
            friend = await UntilServer("the second device signs in", async () => await Friend.StartAsync(client.Connection.Server, user, password), 60);
            await Until("the second device listens", () => friend.Listening, 30);
            // A title already playing here when the group is made: it becomes the group's, from where it is, so that the
            // device that joins gets it (before, the group stayed empty until it was started again).
            var signs = await FindFilm("Signes Test (2022)") ?? throw new InvalidOperationException("The film « Signes Test » is not in the library.");
            await PlayAsync(signs, chosen: true);
            await Until("the title plays here, alone", () => _playing && _loaded && _session.Item?.Id == signs.Id, 60);
            var alone = await Advancing("the title plays here, alone");
            await EnterGroupAsync(c => c.SyncNewAsync(Together.GroupName(c.Connection.UserName)), invite: false, made: true);
            Require(_group is not null, "« Créer un groupe » makes a SyncPlay group on Jellyfin");
            await friend.JoinAsync(_group!.GroupId);
            await Until("the second device in the group", () => friend.Joined, 20);
            await Until("the title playing here, put on for the group", () => friend.QueuedItem == signs.Id, 20);
            Require(friend.QueuedAt >= alone - 1, $"a group made while a title plays: whoever joins gets that title, where it is ({friend.QueuedAt:0.0} s, it was at {alone:0.0} s)");
            // In sight on every page while in the group: the rail's button, above the Guide.
            await Until("the group's button in the rail", () => GroupNav.Visibility == Visibility.Visible && System.Windows.Automation.AutomationProperties.GetName(GroupNav).Contains(_group!.Label, StringComparison.Ordinal), 20);
            Require(GroupNavCountText.Text == Together.CountText(_group!), "in a group: the rail's button says so, with how many accounts are in it");
            await CaptureAsync(output, "server-group-rail");
            await Until("the group's title loads here", () => PlayingForGroup && _loaded && _session.Item?.Id == signs.Id, 60);
            await Until("the group plays", () => _mpv is { } mpv && !mpv.Flag("pause"), 40);
            Require(friend.Readied > 0, "Lecture in a group: Jellyfin puts the title on for both devices and plays it once both are ready");
            await Advancing("the group's title plays");
            await friend.SendAsync("Pause");
            await Until("paused by the other device", () => _mpv?.Flag("pause") == true, 15);
            Require(true, "paused on the other device: paused here");
            await CaptureAsync(output, "server-group");
            await friend.SendAsync("Unpause");
            await Until("played again by the other device", () => _mpv?.Flag("pause") == false, 20);
            Require(true, "played on the other device: played here");
            // The stream opened again here (another quality, an audio track of a conversion, the connection back): the
            // group waits for this PC, then goes on, and is never sent a seek it did not ask for. Each one sent back paused
            // and moved the whole group, in a loop when a device was slow to seek.
            var seeks = friend.Seeks;
            Require(await ReopenStreamAsync(always: true), "the stream opened again in the group");
            await Until("the stream opened again plays", () => _loaded && _mpv is { } reopened && !reopened.Flag("pause") && !_groupReadyPending, 40);
            await Advancing("the group plays on after the stream opened again");
            await Task.Delay(TimeSpan.FromSeconds(3));
            Require(friend.Seeks == seeks, $"a stream opened again sends the group no seek ({friend.Seeks - seeks} sent)");
            // A title that cannot play here, its screen left open: the group plays on without this PC (A5-O1, 2026-12-25).
            async Task GoesOnWithoutUs(string what)
            {
                // Every jump makes Jellyfin wait for each member again: played again within 15 s, it no longer waits for this PC.
                var plays = friend!.Plays;
                await friend.SendAsync("Seek", new JsonObject { ["PositionTicks"] = TimeSpan.FromSeconds(12).Ticks });
                await Until(what, () => _groupAway && friend.Plays > plays, 15);
                Require(true, what);
            }
            await StopPlaybackAsync(); PlaybackFailed("Check", signs, false, RetryText, () => Task.CompletedTask);
            await GoesOnWithoutUs("« Can’t play this » left open here: the group goes on without this PC");
            HidePlayerError(); ReturnToLibrary();
            // The group's next title given up with Échap while it opens here (A5-4).
            step = "the group's title given up while it opens"; var (closed, opened) = (_playerLeft, false);
            await friend.QueueAsync(cut.Id);
            for (var timer = Stopwatch.StartNew(); _playerLeft == closed && !opened; await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background))
            {
                if (timer.Elapsed.TotalSeconds > 20) throw new TimeoutException("The group's next title did not open here within 20 s.");
                if (_playOpening is null || _groupQueue?.ItemId != cut.Id) continue;
                if (_playOpeningCommitted) opened = true; else GiveUpOpening();
            }
            if (opened) Info("the group's title opened before it could be given up");
            else { await Until("the opening given up", () => !_playBusy, 20); await GoesOnWithoutUs("the group's title given up while it opened here: the group goes on without this PC"); }
            // The mini-player closed here while the group plays: nobody else is paused (it leaves in 200 ms, paused and mute).
            await friend.QueueAsync(signs.Id);
            await Until("the group plays its next title here", () => PlayingForGroup && _loaded && !_groupReadyPending && _session.Item?.Id == signs.Id && _mpv is { } mpv && !mpv.Flag("pause"), 60);
            await Advancing("the group's next title plays");
            SetMiniPlayerSmoothly(true); await Until("the mini-player at rest", () => _miniPlayer && !_morphing, 10);
            var pauses = friend.Pauses;
            await LeavePlayerAsync(); await Task.Delay(TimeSpan.FromSeconds(3));
            Require(_groupAway && !_playing && friend.Pauses == pauses, $"the player closed here: the group plays on, paused for nobody ({friend.Pauses - pauses} pauses sent)");
            await LeaveGroupAsync(); await StopPlaybackAsync(); ReturnToLibrary();
            Require(GroupNav.Visibility == Visibility.Collapsed, "out of the group: its button leaves the rail");
            // The other device is still in it, with this same account: Home offers it as one's own, on the banner, no row moved.
            _catalog.View = "home"; await NavigateLibraryAsync(); Views.SmoothScroll.Jump(LibraryScroll);
            await Until("the group offered on Home", () => HomeGroup.IsVisible && HomeGroup.Opacity > .99, 20);
            Require(HomeGroupText.Text == L("Ton groupe", "Your group") && Equals(HomeGroupJoin.Content, L("Revenir", "Rejoin")) && HomeGroupFaces.Children.Count == 1, $"Home's chip says whose group it is (« {HomeGroupText.Text} », {HomeGroupJoin.Content})");
            Require(ReferenceEquals(HomeGroup.Parent, Hero) && Math.Abs(HomeGroup.ActualHeight - 36) < 1 && HomeGroupJoin.TranslatePoint(new Point(0, 0), this).Y >= 34, "Home's chip sits on the banner, below the window's buttons");
            await CaptureAsync(output, "server-home-group");
            // The group over while the keyboard is on its button: the banner takes it, not the window.
            HomeGroupJoin.Focus(); var offered = _homeGroups; _homeGroups = (client, []); ShowHomeGroup();
            Require(HeroPlay.IsFocused, "Home's chip gone, the keyboard goes to the banner's first button");
            var again = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(HeroPlay)!, Environment.TickCount, System.Windows.Input.Key.Enter) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent };
            HeroPlay.RaiseEvent(again);
            Require(again.Handled, "Enter pressed twice on Home's chip never presses « Lecture »");
            _homeGroups = offered; ShowHomeGroup();

            // Jellyfin's remote control (MainWindow.Remote.cs): the other device plays a film here, as the iPhone's « Lire
            // sur… » and Jellyfin's pages do, then pauses, moves, turns down and stops it; « Arrêter » of « En ce moment ».
            // Two waits, so that a failure names its cause: listed (its capabilities told and kept by Jellyfin), then idle.
            await UntilServer("this PC listed to play on (its remote control declared)", async () => (await friend.Client.RemoteTargetsAsync()).FirstOrDefault(x => x.DeviceId == client.Connection.DeviceId), 30);
            // The group's film just stopped: Jellyfin forgets it a moment after, so idle is waited for, not required at once.
            var here = await UntilServer("this PC idle on Jellyfin (the group's film forgotten)", async () => (await friend.Client.RemoteTargetsAsync()).FirstOrDefault(x => x.DeviceId == client.Connection.DeviceId && x.Playing is null), 30);
            Require(here.Playing is null, $"Jellyfin offers this PC as a device to play on (« {here.Device} », its remote control declared)");
            await friend.Client.RemotePlayAsync(here.SessionId, signs.Id, 0);
            await Until("the film put on from the other device", () => _playing && _loaded && _session.Item?.Id == signs.Id, 60);
            await Advancing("the film put on from the other device plays");
            Require(true, "« Lire sur… » from another device: the film plays here");
            await friend.Client.RemoteStateAsync(here.SessionId, "Pause");
            await Until("paused from the other device", () => _mpv?.Flag("pause") == true, 15);
            await friend.Client.RemoteStateAsync(here.SessionId, "Seek", TimeSpan.FromSeconds(30).Ticks);
            await Until("moved from the other device", () => _mpv is { } m && Math.Abs(m.Number("time-pos") - 30) < 2, 15);
            await friend.Client.RemoteCommandAsync(here.SessionId, "SetVolume", new Dictionary<string, string> { ["Volume"] = "35" });
            await Until("the volume set from the other device", () => Math.Abs(VolumeSlider.Value - 35) < 0.5, 15);
            Require(true, "paused, moved to 0:30 and turned down to 35 % from the other device");
            await friend.Client.RemoteCommandAsync(here.SessionId, "DisplayMessage", new Dictionary<string, string> { ["Header"] = "Mira", ["Text"] = "Check", ["TimeoutMs"] = "5000" });
            await Until("the message from the other device", () => GroupPillText.Text == "Mira · Check", 15);
            await CaptureAsync(output, "server-remote");
            var stoppable = await UntilServer("« Arrêter » offered for this PC", async () => (await friend.Client.ViewersAsync()).FirstOrDefault(x => x.SessionId == here.SessionId && x.CanStop), 30);
            Require(await friend.Client.StopViewerAsync(stoppable.SessionId), "« Arrêter » accepted by Jellyfin");
            await Until("stopped from « En ce moment »", () => !_playing, 20);
            Require(true, "« Arrêter » of « En ce moment sur Jellyfin » stops this PC");
            _settings.Volume = 0;
            await friend.DisposeAsync(); friend = null;

            // « Mettre à la Corbeille » on a film of the library: its folder goes, then Jellyfin forgets it.
            var bin = await FindFilm("Chapitres Web (2024)") ?? throw new InvalidOperationException("The film « Chapitres Web » is not in the library.");
            var binFile = bin.Path!;
            await ShowDetailsAsync(bin);
            await Until("the page's « … » for the Recycle Bin", () => FilesButton.Visibility == Visibility.Visible && _titleMore is { Files: true }, 15);
            step = "Mettre à la Corbeille";
            var asking = AskToRecycleAsync(bin);
            await Until("the card of « Mettre à la Corbeille… »", () => _confirm is not null && ConfirmDetails.Visibility == Visibility.Visible, 30);
            Require(ConfirmPath.Text.Contains("Chapitres Web (2024)", StringComparison.Ordinal) && ConfirmRows.Children.Count >= 3,
                $"« Mettre à la Corbeille… » names the film's folder and what is in it ({ConfirmPath.Text}, {ConfirmRows.Children.Count} lines)");
            // Given once the card is shown (at the Input priority): the window's own focus, active or not on the runner.
            await Until("« Annuler » focused on the card", () => FocusManager.GetFocusedElement(this) == ConfirmNo, 10);
            await CaptureAsync(output, "server-recycle");
            Answer(true); await asking;
            await Until("the film's folder in the Recycle Bin", () => !File.Exists(binFile) && !Directory.Exists(Path.GetDirectoryName(binFile)), 60);
            await UntilServer("Jellyfin forgets the film", async () => (await client.BrowseAsync("Movie", limit: 200)).Items.Any(x => x.Id == bin.Id) ? null : client, 120);
            Require(true, "the film's folder goes to the Recycle Bin and Jellyfin takes it out of the library");

            // An episode, with a subtitle of its own beside it, from its right-click menu; then a whole season from « … »
            // at the end of the Episodes line: its folder goes. The other season stays.
            step = "Mettre un épisode et une saison à la Corbeille";
            MediaItem? twoTimes = null;
            foreach (var show in (await client.BrowseAsync("Series", limit: 200)).Items)
                if (await client.ItemAsync(show.Id) is { Path: { } showPath } full && showPath.Replace('/', '\\').EndsWith("\\Deux Temps", StringComparison.OrdinalIgnoreCase)) { twoTimes = full; break; }
            if (twoTimes is null) throw new InvalidOperationException("The series « Deux Temps » is not in the library.");
            await ShowDetailsAsync(twoTimes);
            await Until("the series' episodes and its files", () => _episodesRead && _titleMore is { Files: true, Admin: true } && _episodes.Count >= 3, 30);
            var second = _episodes.First(x => EpisodePages.Season(x) == 1 && x.IndexNumber == 2);
            var secondFile = (await client.ItemAsync(second.Id)).Path!;
            var firstFile = Path.Combine(Path.GetDirectoryName(secondFile)!, "Deux Temps S01E01.webm");
            var subtitle = Path.ChangeExtension(secondFile, ".en.srt");
            File.WriteAllText(subtitle, "1\n00:00:01,000 --> 00:00:02,000\nCheck\n");
            asking = AskToRecycleAsync(second);
            await Until("the card for the episode", () => _confirm is not null && ConfirmDetails.Visibility == Visibility.Visible, 30);
            Require(ConfirmTitle.Text.Contains("S01 E02", StringComparison.Ordinal) && ConfirmRows.Children.Count >= 3, $"« Mettre à la Corbeille… » of an episode lists its video and its subtitle ({ConfirmTitle.Text})");
            await CaptureAsync(output, "server-recycle-episode");
            Answer(true); await asking;
            await Until("the episode and its subtitle in the Recycle Bin", () => !File.Exists(secondFile) && !File.Exists(subtitle), 60);
            Require(File.Exists(firstFile) && !_episodes.Any(x => x.Id == second.Id), "the episode and its subtitle go, the other episode of its season stays, and the page lets it go at once");
            var seasonTwo = _episodes.First(x => EpisodePages.Season(x) == 2);
            var seasonTwoFolder = Path.GetDirectoryName((await client.ItemAsync(seasonTwo.Id)).Path!)!;
            asking = AskToRecycleSeasonAsync(twoTimes, 2);
            await Until("the card for the season", () => _confirm is not null && ConfirmDetails.Visibility == Visibility.Visible, 30);
            Require(ConfirmPath.Text.StartsWith(seasonTwoFolder, StringComparison.OrdinalIgnoreCase), $"« Mettre la saison 2 à la Corbeille… » names its folder ({ConfirmPath.Text})");
            Answer(true); await asking;
            await Until("the season's folder in the Recycle Bin", () => !Directory.Exists(seasonTwoFolder), 60);
            Require(File.Exists(firstFile) && !_episodes.Any(x => EpisodePages.Season(x) == 2), "the season's folder goes, the other season stays");
            await UntilServer("Jellyfin forgets the episode and the season", async () => (await client.EpisodePathsAsync(twoTimes.Id)).Items.Any(x => x.Id == second.Id || x.Id == seasonTwo.Id) ? null : client, 120);
            Require(true, "an episode and a season go to the Recycle Bin and Jellyfin takes them out of the library");

            // « Ta party » of a friend's Jellyfin, joined as its guest (MainWindow.Party.cs): another Jellyfin of this PC
            // (MIRA_CHECK_PARTY_SERVER, its own account and library, the extension in it), its host a device of its
            // account; without one, this Jellyfin and a second device of this account. Last: Mira's own account is let go
            // meanwhile, then comes back.
            if (Environment.GetEnvironmentVariable("MIRA_CHECK_PARTY") == "1")
            {
                var (partyServer, partyUser, partyPassword) = Environment.GetEnvironmentVariable("MIRA_CHECK_PARTY_SERVER") is { Length: > 0 } other
                    ? (other, Environment.GetEnvironmentVariable("MIRA_CHECK_PARTY_USER") ?? "", Environment.GetEnvironmentVariable("MIRA_CHECK_PARTY_PASSWORD") ?? "")
                    : (server, user, password);
                friend = await UntilServer("the party's host signs in", async () => await Friend.StartAsync(partyServer, partyUser, partyPassword), 60);
                await Until("the host listens", () => friend.Listening, 30);
                if (partyServer != server)
                {
                    // The friend's library is its own: the same film there has another id.
                    var friendClient = friend.Client; var asked = false;
                    signs = await UntilServer("« Signes Test » on the friend's Jellyfin", async () =>
                    {
                        foreach (var film in (await friendClient.BrowseAsync("Movie", limit: 200)).Items)
                            if (await friendClient.ItemAsync(film.Id) is { Path: { } path, RunTimeTicks: > 0 } full && path.Replace('/', '\\').Contains("\\Signes Test (2022)\\", StringComparison.OrdinalIgnoreCase)) return full;
                        if (!asked) asked = await friendClient.ScanLibrariesAsync();
                        return null;
                    }, 180);
                    Info($"a friend's Jellyfin at {partyServer}, its own account {partyUser}");
                }
                var party = await UntilServer("the host's party link", () => friend.PartyAsync(), 30);
                await friend.SendAsync("New", new JsonObject { ["GroupName"] = Together.GroupName(partyUser) });
                await Until("the host's group", () => friend.Joined, 20);
                await AskPartyAsync(partyServer, party.Code);
                await Until("who invites, read on the party's page", () => PartyHeading.Text == Together.PartyAsk(partyUser), 20);
                Require(PartyOverlay.Visibility == Visibility.Visible && PartyNameForm.Visibility == Visibility.Visible, "a friend's party: Mira asks the first name the group will see, naming who invites");
                await CaptureAsync(output, "server-party-name");
                PartyNameBox.Text = "Léa";
                step = "the party's guest";
                await OpenPartyGuestAsync();
                Require(InParty && _client is { } guest && Together.IsGuest(guest.Connection) && guest.Connection.UserName.StartsWith("Léa", StringComparison.Ordinal),
                    "joined as the party's guest, without an account: Mira's session goes through the extension's gateway");
                await Until("in the host's group", () => _group is not null && _partyStage == PartyStage.In, 40);
                Require(PartyMembersText.Text.Contains("Léa", StringComparison.Ordinal) && PartyMembersText.Text.Contains(partyUser, StringComparison.Ordinal), $"the party's page lists who is in the group: {PartyMembersText.Text}");
                await CaptureAsync(output, "server-party");
                await friend.QueueAsync(signs.Id);
                await Until("the host's title loads for the guest", () => PlayingForGroup && _loaded && _session.Item?.Id == signs.Id, 60);
                await Until("the party plays", () => _mpv is { } mpv && !mpv.Flag("pause"), 40);
                await Advancing("the host's title plays for the guest");
                await friend.SendAsync("Pause");
                await Until("paused by the host", () => _mpv?.Flag("pause") == true, 15);
                Require(true, "the host's title plays for the guest through the gateway, and pauses with the host");
                await CaptureAsync(output, "server-party-player");
                await StopPlaybackAsync(); ReturnToLibrary();
                Require(PartyOverlay.Visibility == Visibility.Visible && PartyPrimary.Visibility == Visibility.Visible, "the player closed, the party's page offers to go back to the group's title");
                // The host makes a new link: the guests of the old one go, and Mira says so.
                await friend.PartyAsync(fresh: true);
                await Until("the party over for the old link", () => _partyStage == PartyStage.Ended, 40);
                Require(PartyHeading.Text == Together.PartyOver, "the host's new link ends the old one's guests: « This link's party is over »");
                await LeavePartyAsync();
                await Until("this PC's own account back", () => !InParty && _client?.Connection.UserName == user && !_catalog.Loading, 40);
                Require(PartyOverlay.Visibility == Visibility.Collapsed && LoginOverlay.Visibility == Visibility.Collapsed, "out of the party: this PC's own account and library come back");
                await friend.DisposeAsync(); friend = null;
            }
        }
        catch (Exception ex)
        {
            var state = $"(step: {step}; playing {_playing}, loaded {_loaded}, wake {_wake}, recovering {_recovering}, stream {_stream?.Location ?? "none"}, mpv " +
                (_mpv is { } mpv ? $"time-pos {mpv.Number("time-pos"):0.0}, pause {mpv.Flag("pause")}, paused-for-cache {mpv.Flag("paused-for-cache")}" : "none") + $", failure {_session.Failure ?? "none"}, notice « {NoticeText.Text} »)";
            checks.Add("FAIL " + ex.GetType().Name + ": " + ex.Message + " " + state + "\n" + ex.StackTrace);
            Environment.ExitCode = 1;
        }
        finally
        {
            if (friend is not null) await friend.DisposeAsync();
            await File.WriteAllLinesAsync(Path.Combine(output, "result.txt"), checks);
            Close();
        }
    }

    /// <summary>MIRA_STOP or MIRA_START of the server check, a command line for cmd.exe (/s: its own quotes kept): done when it ends.</summary>
    private static async Task RunServerCommandAsync(string variable)
    {
        var command = Environment.GetEnvironmentVariable(variable) ?? throw new InvalidOperationException(variable + " is not set.");
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /s /c \"{command}\"") { UseShellExecute = false, CreateNoWindow = true })
            ?? throw new InvalidOperationException(variable + " did not start.");
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));
        if (process.ExitCode != 0) throw new InvalidOperationException($"{variable} ended with {process.ExitCode}.");
    }

    /// <summary>
    /// A second device of the account in a SyncPlay group, as Mira web is (player/sync.js): its WebSocket open, one request
    /// at a time, Buffering then Ready for each title the group puts on, Ready again where a seek of the group lands.
    /// </summary>
    private sealed class Friend : IAsyncDisposable
    {
        private readonly JellyfinClient _client;
        private readonly CancellationTokenSource _stop = new();
        private readonly SemaphoreSlim _one = new(1, 1);
        private readonly Task _listening;
        private string? _playlistItem;
        public bool Listening { get; private set; }
        /// <summary>The device's client, as the iPhone's remote uses its own (« Lire sur… »).</summary>
        public JellyfinClient Client => _client;
        public bool Joined { get; private set; }
        public int Readied { get; private set; }
        /// <summary>The group's title, as Jellyfin put it on for this device, and where it starts.</summary>
        public string? QueuedItem { get; private set; }
        public double QueuedAt { get; private set; }
        /// <summary>Seeks the group was asked for (each one comes to every device).</summary>
        public int Seeks { get; private set; }
        /// <summary>The times Jellyfin said to play: once every member it waits for is ready.</summary>
        public int Plays { get; private set; }
        /// <summary>The times the group was told to pause.</summary>
        public int Pauses { get; private set; }
        private Friend(JellyfinClient client)
        {
            _client = client;
            _listening = client.ListenAsync(() => { }, _stop.Token, open => Listening = open, (type, data) => _ = HeardAsync(type, data));
        }
        public static async Task<Friend> StartAsync(string server, string user, string password)
        {
            Connection connection;
            using (var signIn = new JellyfinClient(new(server, "", user, "", "mira-server-check-friend"))) connection = await signIn.LoginAsync(user, password);
            return new Friend(new JellyfinClient(connection));
        }
        public Task JoinAsync(string groupId) => SendAsync("Join", new JsonObject { ["GroupId"] = groupId });
        /// <summary>This account's party (the extension's), or a new link for it (the old one stopped, its guests gone).</summary>
        public Task<PartyLink?> PartyAsync(bool fresh = false) => _client.PartyAsync(fresh, _stop.Token);
        /// <summary>A title put on for the group, from its start.</summary>
        public async Task QueueAsync(string itemId)
        {
            await _one.WaitAsync(_stop.Token);
            try { await _client.SyncQueueAsync(itemId, 0, _stop.Token); }
            finally { _one.Release(); }
        }
        public async Task SendAsync(string what, JsonObject? body = null)
        {
            await _one.WaitAsync(_stop.Token);
            try { await _client.SyncSendAsync(what, body, _stop.Token); }
            finally { _one.Release(); }
        }
        private async Task HeardAsync(string type, JsonElement data)
        {
            try
            {
                var body = data.TryGetProperty("Data", out var d) ? d : default;
                if (type == "SyncPlayGroupUpdate" && data.TryGetProperty("Type", out var kind))
                {
                    if (kind.GetString() == "GroupJoined") Joined = true;
                    else if (kind.GetString() == "PlayQueue" && Together.QueueItem(body) is { } entry && entry.PlaylistItemId != _playlistItem)
                    {
                        _playlistItem = entry.PlaylistItemId; QueuedItem = entry.ItemId; QueuedAt = entry.StartTicks / 1e7;
                        await SendAsync("Buffering", State(entry.StartTicks, entry.PlaylistItemId));
                        await SendAsync("Ready", State(entry.StartTicks, entry.PlaylistItemId)); Readied++;
                    }
                }
                else if (type == "SyncPlayCommand" && data.TryGetProperty("Command", out var said) && said.GetString() is "Unpause" or "Pause") { if (said.GetString() == "Pause") Pauses++; else Plays++; }
                else if (type == "SyncPlayCommand" && data.TryGetProperty("Command", out var command) && command.GetString() == "Seek" && _playlistItem is { } item
                    && data.TryGetProperty("PositionTicks", out var ticks) && ticks.TryGetInt64(out var position))
                { Seeks++; await SendAsync("Ready", State(position, item)); }
            }
            catch (Exception ex) when (ExpectedErrors.Are(ex) || ex is OperationCanceledException) { }
        }
        private static JsonObject State(long ticks, string playlistItem) => new()
        {
            ["When"] = DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture), ["PositionTicks"] = ticks, ["IsPlaying"] = false, ["PlaylistItemId"] = playlistItem,
        };
        public async ValueTask DisposeAsync()
        {
            if (_stop.IsCancellationRequested) return;
            try { await _client.SyncLeaveAsync(); } catch (Exception ex) when (ExpectedErrors.Are(ex)) { }
            _stop.Cancel();
            try { await _listening; } catch (OperationCanceledException) { }
            _client.Dispose(); _stop.Dispose(); _one.Dispose();
        }
    }
}
