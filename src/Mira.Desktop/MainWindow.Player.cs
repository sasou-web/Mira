using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Mira.Core;
using Mira.Desktop.Playback;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    private readonly DispatcherTimer _playerTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private MpvEngine? _mpv;
    private VideoHost? _videoHost;
    /// <summary>
    /// The engine last released: mpv takes a few hundred milliseconds to end (its threads, its video window), off the UI
    /// thread so the library moves meanwhile; the next engine, and closing, wait for it.
    /// </summary>
    private Task _engineReleased = Task.CompletedTask;
    /// <summary>What the release waits for: the end of the player's closing movement, which mpv's ending would hold up.</summary>
    private Task _releaseWhen = Task.CompletedTask;
    private IntPtr _videoHandle;
    /// <summary>What plays, where it is and what Jellyfin was told (Mira.Core, tested without the window).</summary>
    private readonly PlaybackSession _session = new();
    /// <summary>The title in several files playing (« cd1 », « cd2 »), its parts one after the other; null otherwise.</summary>
    private MovieParts? _parts;
    private bool _playing, _loaded, _seeking, _fullscreen, _closing, _playBusy;
    /// <summary>mpv began playing this title (its first playback-restart): an end of file before it is a failure.</summary>
    private bool _started;
    /// <summary>From the first close request: the window is hidden and its services are being stopped.</summary>
    internal bool IsClosing => _closing;
    private int _playGeneration;
    /// <summary>Each time the person closes the player (its ✕, Échap, Stop of Windows' media keys): a title still opening then never starts.</summary>
    private int _playerLeft;
    private bool _tickBusy;

    /// <param name="groupStart">Put on by « Regarder ensemble » (MainWindow.Together.cs): opened paused there, until the group plays.</param>
    /// <param name="chosen">Picked on a page (a title, a card, a menu), not by the player: in a group that has another title on, asked first.</param>
    /// <param name="trailerDone">The film after its trailer (« Bande-annonce avant le film »): never its trailer again.</param>
    /// <param name="since">The player's closings counted when this playback was decided (<see cref="_playerLeft"/>): the
    /// next episode or part, looked for after the end of one. Closed since, nothing opens.</param>
    private async Task PlayAsync(MediaItem item, bool keepMini = false, bool completePrevious = false, bool fromStart = false, long? groupStart = null, bool chosen = false, bool trailerDone = false, int? since = null)
    {
        ClosePreview(); var asked = item; Task? darkening = null; HouseLights? lights = null; CancellationTokenSource? opening = null; MpvEngine? keep = null;
        // The countdown or the end of the previous episode: started by itself (« Tu regardes toujours ? »).
        var byItself = _nextByItself; _nextByItself = false;
        if (_playBusy) return; _playBusy = true;
        var left = since ?? _playerLeft;
        // Back from the player, the title's page is laid out afresh (« Depuis le début », the progress line).
        _detailSettled = null;
        // Opening a stream can take a moment: say so right away instead of looking frozen.
        if (!_playing) Mouse.OverrideCursor = Cursors.AppStarting;
        if (DetailOverlay.Visibility == Visibility.Visible && _detail is not null) _returnToDetail = _detail;
        if (ShelfOverlay.Visibility == Visibility.Visible && _shelfBox is not null) _returnToShelf = true;
        try
        {
            // The player closed while the next episode was looked for: it stays closed.
            if (left != _playerLeft) return;
            // Without an engine nothing can play: say so before any request, with the one click that fixes it.
            if (MpvEngine.FindLibrary(_settings.MpvPath) is not { } engine)
            {
                SetNotice(L("Pour lire tes vidéos, Mira a besoin du moteur mpv (31 Mo).", "To play your videos, Mira needs the mpv video engine (31 MB)."), L("Installer", "Install"), () => _ = InstallEngineThenPlayAsync(item, keepMini, fromStart));
                return;
            }
            // Mira's own engine loads in the background while Jellyfin answers, once for Mira's life (MpvEngine.Preload).
            var engineLoaded = MpvEngine.Preload(engine); var placed = false;
            if (item.Type == "Series" && !_demo && _client is not null)
            {
                // Jellyfin's own "next up" for the series: the episode in progress, else the one after the last watched.
                var next = await NextEpisodeAsync(_client, item.Id); placed = next is not null;
                if (next is null)
                {
                    var episodes = _metadata is { } metadata ? await metadata.EpisodesAsync(item.Id) : await _client.EpisodesAsync(item.Id);
                    if (_store is { } store) await Task.Run(() => store.ApplyLocalProgress(episodes.Items));
                    next = EpisodePages.Start(episodes.Items);
                }
                item = next ?? throw new IOException(L("Aucun épisode disponible.", "No episodes available."));
            }
            // Where it was left, asked again: the page it starts from may be hours old, and the title further on since, on
            // the iPhone (LastPlace). Waited for where the place decides something; the lights go down meanwhile.
            var place = placed || _demo || fromStart || groupStart is not null || !_settings.RememberPosition || LiveLocation(item) is not null ? Task.CompletedTask : PlaceAgainAsync(item);
            if (InGroup && groupStart is null && LiveLocation(item) is null)
            {
                await place;
                if (await AskGroupAsync(item, fromStart, completePrevious, chosen)) return;
                groupStart = _groupQueue?.StartTicks ?? 0;
            }
            // A title in several files: its parts one after the other, each under its own id; « Lecture » resumes in the
            // part left halfway (MovieParts). Not for a group, whose queue Jellyfin keeps.
            if (groupStart is not null || _demo || _client is null) _parts = null;
            else if (MovieParts.Has(item)) { await place; _parts = await PartsAsync(_client, item); if (_parts is not null) item = _parts.Start(fromStart); }
            else if (_parts?.Holds(item.Id) != true) _parts = null;
            // The next part after the end of one: the same title goes on, not a new start for « Tu regardes toujours ? ».
            var nextPart = _parts is { } playingParts && playingParts.Holds(asked.Id) && asked.Id != playingParts.Title.Id;
            // « Bande-annonce avant le film »: its trailer kept on the server first, the film waiting behind the pill (MainWindow.Trailers.cs).
            MediaItem? film = null; if (_settings.TrailerFirst) await place;
            if (!trailerDone && !_demo && groupStart is null && LiveLocation(item) is null && await TrailerBeforeAsync(item, fromStart) is { } trailer) { film = item; item = trailer; }
            // The page leaves while the stream opens: the title's picture stays and its lights go down (MainWindow.HouseLights.cs),
            // or, where it cannot, the page darkens. The player comes up behind it, not in one cut.
            if (!keepMini && CanDimLights) (darkening, lights) = DimLights(film ?? _parts?.Title ?? item, film is not null ? Trailers.Playing : _parts?.Title.Type == "Movie" ? _parts.Label(item.Id) : null);
            else if (!_playing && !keepMini && !(_demo && _testMedia is null) && Shade is { } shade) darkening = shade.DarkenAsync(DarkenMs);
            if (darkening is not null && (!_playing || lights is not null))
            {
                // Until the player is up, Échap gives the opening up (never the page hidden under the sheet, nor the title
                // before, still playing unseen), and a slow stream shows the spinner instead of a black window (ShowOpeningAsync).
                opening = _playOpening = new CancellationTokenSource(); _playOpeningCommitted = false; _ = ShowOpeningAsync(opening, left);
            }
            // Given up with Échap meanwhile: a copy kept on this PC has no stream to cancel.
            await place; opening?.Token.ThrowIfCancellationRequested();
            string location; string? authorization = null; MediaSource? source = null; string session = ""; OfflineCopy? kept = null; ServerStream? stream = null;
            // The series' tracks, read once: Jellyfin's conversion, mpv's audio order before the file opens, then the tracks.
            var memory = _demo ? null : await SeriesMemoryAsync(item);
            // A finished title starts over instead of resuming on its last seconds; « Depuis le début » too.
            double StartAt() => groupStart is { } ticks ? ticks / 1e7 : film is not null ? 0 : _lives.Find(x => x.Item?.Id == item.Id) is { } watched ? watched.ResumeAt : PlaybackSession.StartAt(item, remember: !_demo && _settings.RememberPosition && !fromStart, back: _settings.ResumeBack);
            if (_demo)
            {
                if (_testMedia is null)
                {
                    var dialog = new OpenFileDialog { Title = L("Choisir une vidéo locale pour essayer le lecteur", "Choose a local video to try the player"), Filter = L("Vidéos|*.mkv;*.mp4;*.avi;*.webm;*.mov;*.m4v;*.ts|Tous les fichiers|*.*", "Videos|*.mkv;*.mp4;*.avi;*.webm;*.mov;*.m4v;*.ts|All files|*.*") };
                    if (dialog.ShowDialog(this) != true) return;
                    location = dialog.FileName;
                }
                else location = _testMedia;
            }
            // Kept on this PC (« Garder sur ce PC »): its file, with or without Jellyfin; the progress goes as usual.
            // « Watch now »: the file as it arrives, through the extension (MainWindow.WatchNow.cs).
            else if (LiveLocation(item) is { } live) { (location, authorization) = live; session = Guid.NewGuid().ToString("N"); }
            else if (KeptCopy(item.Id) is { } copy) { kept = copy; location = copy.VideoPath; source = copy.Source; session = Guid.NewGuid().ToString("N"); }
            else
            {
                if (_client is null) return;
                // The file as it is, or Jellyfin's conversion under the quality chosen (MainWindow.PlayerStream.cs).
                stream = await OpenStreamAsync(_client, item, StartAt(), memory, opening?.Token ?? default);
                source = stream.Source; session = stream.PlaySessionId; location = stream.Location; authorization = stream.Authorization;
            }
            // The player closed while the stream opened (the next episode, started by itself or by « Suivant »): it stays closed.
            if (left != _playerLeft)
            {
                if (stream is { Converted: true } && _client is { } client) _ = StopEncodingAsync(client, stream.PlaySessionId);
                return;
            }
            // From here the player comes up whatever happens: Échap waits for it.
            _playOpeningCommitted = true;
            // The engine playing, kept for this title when it is the one a new engine would be (smoothness lot 7).
            keep = EngineToKeep(item, engine, groupStart, keepMini);
            await StopPlaybackAsync(completePrevious, nextFollows: true, keep);
            // Its title stops here, sound included: playing on until the next one is loaded, it was heard over that one's picture.
            keep?.Set("pause", "yes");
            if (darkening is not null) await darkening;
            FrameProbe.Mark("the page left gone");
            _playingCopy = kept; UseStream(stream); _startTracks = memory;
            // After the previous playback stopped: it may have been this title, now further on or watched.
            _session.Begin(item, source, session, StartAt(), stream?.PlayMethod ?? "DirectPlay"); _loaded = false; _started = false; LiveOpened(item);
            if (!nextPart) _stillWatching.Started(DateTimeOffset.Now, byItself);
            // "Épisode 3" at once; the total of the season follows with the episode list (LoadServerMarkersAsync).
            var shown = film ?? _parts?.Title ?? item;
            PlayingTitle.Content = MiniTitle.Text = shown.DisplayTitle;
            // The bar and the time with the title: the one before's 9:44 stayed under « Episode 5 » until its first picture (Dell, 2026-12-09).
            SeekBar.Reset(); SeekBar.SetPlayback(_session.Position, _session.Duration, false, 1);
            PositionText.Text = PlayerTime.Position(_session.Position, _session.Duration, _settings.TimeLeft); DurationText.Text = _session.Duration > 0 ? TimeLabel(_session.Duration) : "";
            PlayingSubtitle.Content = _demo ? L("Vidéo locale · mode démonstration", "Local video · demo mode") : film is not null ? Trailers.Playing : _parts is { } parts ? parts.Subtitle(item.Id) : PlayerText.Subtitle(item);
            ShowPlayingLinks(shown); FrameProbe.Mark("title written");
            // The next episode can start while the settings page is open over the mini-player: it leaves it.
            AutoSaveSettings(); DetailOverlay.Visibility = ShelfOverlay.Visibility = Visibility.Collapsed; Motion.Hide(SettingsOverlay);
            if (_lights is not null) { ReleaseLitPage(); _videoHost?.Conceal(true); }
            HidePlayerError();
            // Another title chosen in the library while one plays in « Image dans l’image »: it opens in the player.
            if (!keepMini) EndPip(show: false);
            if (_pip is null) { LibraryShell.Visibility = Visibility.Collapsed; PlayerShell.Visibility = Visibility.Visible; NavigationRail.Visibility = Visibility.Collapsed; }
            // The player's keys must reach Mira, not the TorLink terminal left open underneath.
            if (TorLinkOverlay.IsKeyboardFocusWithin) Focus();
            NextButton.IsEnabled = !_demo && (_parts?.Title ?? item).Type == "Episode" && LiveLocation(item) is null;
            // The episodes around this one follow with the series (LoadServerMarkersAsync).
            _playerEpisodes = []; PreviousButton.IsEnabled = PlayerEpisodesButton.IsEnabled = false;
            if (_videoHost is null)
            {
                var ready = new TaskCompletionSource<IntPtr>(TaskCreationOptions.RunContinuationsAsynchronously);
                _videoHost = new VideoHost { StartsConcealed = _lights is not null, Corners = Layers is { } layers ? new VideoCorners(layers) : null }; _videoHost.Ready += hwnd => { _videoHandle = hwnd; ready.TrySetResult(hwnd); };
                VideoContainer.Children.Add(_videoHost); _videoHandle = await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            FrameProbe.Mark("player in place");
            ResetMarkers(); _skips.Film = film; SeekBar.SetPlayback(_session.Position, _session.Duration, false, 1);
            var picture = PictureForPlayback();
            // Now owned by _mpv, or released when mpv refused to set an option back.
            bool engineKept; using (FrameProbe.Time("keep engine")) engineKept = keep is not null && KeepEngine(keep); keep = null;
            if (!engineKept) { await _engineReleased; await engineLoaded; using (FrameProbe.Time("new engine")) _mpv = new MpvEngine(_videoHandle, _settings, picture: picture); }
            PrepareEngine(_mpv!, engineKept);
            // Kept to reopen the stream at its position after the PC slept (MainWindow.Power.cs) or a cut (MainWindow.PlayerStream.cs).
            // Someone starting a playback has the PC awake: no earlier sleep is left to handle.
            _playLocation = location; _playAuthorization = authorization; _fileOpen = false; _asleep = false; _lastTick = DateTime.UtcNow;
            PublishWindowsTrack(item);
            var generation = ++_playGeneration;
            HookEngine(_mpv!, generation, engineKept);
            if (LiveLocation(item) is null) _ = LoadServerMarkersAsync(item, generation);
            _playing = true; UpdateHeroClock(); _session.LastReport = DateTimeOffset.Now; SetPlayerLoading(true); _fileOpen = true;
            // In a group: loaded paused, « ready » once there (GroupRestarted), played when Jellyfin says.
            _groupReadyPending = groupStart is not null; _groupStallSince = null; _groupStalled = false;
            if (groupStart is not null) { SetGroupAway(false); GroupReport("Buffering", _session.Position, false); }
            // Not in the mini-player, which shows over the page: there the picture simply arrives.
            if (!keepMini && Shade is not null) { _videoWaits = true; _videoHost.Conceal(true); }
            // The title before is still open in the kept engine: its end comes first, never this title's.
            if (engineKept) _skipEnds = 1;
            bool refused; using (FrameProbe.Time("load")) refused = !LoadTitle(location, authorization, paused: groupStart is not null, engineKept);
            using (FrameProbe.Time("player layout")) SetMiniPlayer(keepMini, preserveFullscreen: true);
            _playerTimer.Start();
            // The sheet stays until the first picture rises from it; a slow start shows its spinner. The title's picture waits with its name.
            if (darkening is not null) { darkening = null; if (lights is null) _ = LiftForSpinnerAsync(generation); }
            if (refused) await NewEngineForTitleAsync(generation);
        }
        // Given up with Échap while Jellyfin prepared the stream (GiveUpOpening): the page is back already.
        catch (OperationCanceledException) when (opening?.IsCancellationRequested == true) { }
        catch (Exception ex) when (IsExpected(ex) || ex is TimeoutException)
        {
            await StopPlaybackAsync();
            // The session over: « Who's watching? » says it, or the sign-in form, not « Can't play this » (Dell, 2026-12-25).
            // Not waited for: the page's lights, or the sheet over it, must lift from it.
            if (ex is UnauthorizedAccessException && !InParty && _client is { } refusing && await SessionOverAsync(refusing))
            {
                LeavePlayer();
                _ = SessionRefusedAsync(refusing);
                return;
            }
            var reason = ex is IOException && FromMira(ex) ? ex.Message : ex is TimeoutException ? L("Le lecteur vidéo n’a pas pu s’ouvrir à temps.", "The video player couldn’t open in time.") : Friendly(ex);
            // Kept on this PC, its file or its drive gone, and no Jellyfin to stream it: that is what to put back.
            if (ex is HttpRequestException { StatusCode: null } or OperationCanceledException && OfflineCopies.Find(_offline, asked.Id) is { } lost && OfflineCopies.Missing(lost) is { } missing) reason = missing;
            PlaybackFailed(L("La lecture n’a pas pu démarrer. ", "Playback couldn’t start. ") + reason, asked, keepMini, RetryText, () => PlayAsync(asked, keepMini));
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or BadImageFormatException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // An incompatible engine DLL must not leave a black screen with no way back.
            await StopPlaybackAsync();
            PlaybackFailed(L("Le moteur mpv choisi semble incompatible. Vérifie son emplacement dans Réglages → Lecture & sous-titres → Image et son.", "The chosen mpv engine seems incompatible. Check its location in Settings → Playback & subtitles → Picture and sound."), asked, keepMini, L("Ouvrir les réglages", "Open settings"), () => { OpenSettingsAt("playback"); PictureSoundFold.IsExpanded = true; return Task.CompletedTask; });
        }
        finally
        {
            // Kept for this title, which stopped before it went into it: let go, as any engine.
            if (keep is not null) _engineReleased = ReleaseEngineAsync(keep, _releaseWhen);
            _playBusy = false; Mouse.OverrideCursor = null;
            if (opening is not null)
            {
                if (_playOpening == opening) _playOpening = null;
                opening.Dispose();
                // Hidden for the spinner (ShowOpeningAsync), and no picture to reveal it: shown again with the next one.
                // The lights still over the title before: they show it again as they end (EndLights).
                if (!_videoWaits && _lights is null) _videoHost?.Conceal(false);
            }
            // Stopped before the player came up (a stream that cannot open): the page is back, or the error's screen is.
            if (darkening is not null) { if (lights is null) _ = Shade?.LiftAsync(LiftMs); else if (_lights == lights) GiveLightsBack(); }
        }
    }
    /// <summary>
    /// The file Jellyfin plays, read directly when this PC sees it: checked off the UI thread, since it may be on a
    /// network share that takes seconds to answer, or never does. Then Jellyfin streams it instead.
    /// </summary>
    private static async Task<bool> ReachableFileAsync(string path)
    {
        try { return await Task.Run(() => File.Exists(path)).WaitAsync(TimeSpan.FromSeconds(2)); }
        catch (TimeoutException) { return false; }
    }
    /// <summary>
    /// mpv opened the file (MPV_EVENT_FILE_LOADED), read by the player's tick: its first picture is still to come, and until
    /// then each synchronous call into mpv waits for its core (<see cref="MpvClient.Opening"/>). The ten made here held the
    /// window 0.4 to 0.9 s in the black between two episodes on the Dell (2026-12-07): what the start needs from mpv is
    /// read without waiting (<see cref="MpvClient.ReadAsync"/>), set the same way, and the subtitles are chosen once the
    /// first picture is there. mpv itself does each of them at the same moment as before: a synchronous call ran at its
    /// core's next pause, where these now wait in its queue.
    /// </summary>
    private async void FileLoaded()
    {
        if (_mpv is not { } mpv || _session.Item is null) return;
        var generation = _playGeneration; var load = mpv.Loads;
        var reopened = _wake == WakeState.Reloading; _wake = WakeState.None; _recoveryLoad = false; EndGroupCatchup();
        _starvedSince = null; _buffering = _waitSaid = false; ShowPlayerStatus(_qualityLowered, 6); _qualityLowered = null;
        _loaded = true; _startChosen = false; SeekBar.IsEnabled = true; SetPlayerLoading(false); if (!_videoWaits) ShowPlayerControls();
        // The pause at once, as Mira asked it (mpv's own until the file loaded: MpvClient.PauseAsked), where it was read
        // before; never from a late answer, which the tick would take for a press, sent to the group (GroupPauseChanged).
        // Taken from mpv's answer (2026-12-07), it was lost when the answer and the first picture came in one poll: a
        // group's member, loaded paused, paused the group 50 ms after it started playing (the together check in CI).
        _session.Paused = mpv.PauseAsked;
        _stallFrom = _session.Position;
        // Asked now, answered at mpv's next pause (the player's tick brings the answers); where it was, to see it moved since.
        var reading = mpv.ReadAsync("duration", "time-pos", "speed", "chapter-list", "track-list", "aid"); var askedAt = _session.Position;
        // Reopened (after sleep, another quality, the connection back): the same playback goes on for Jellyfin, told at
        // the next tick under its new session.
        _session.LastReport = reopened ? DateTimeOffset.MinValue : DateTimeOffset.Now;
        // The tracks before the reports (2026-12-06): Jellyfin's subtitle files asked for first, so they come while the
        // start is written; the series' audio at once, the subtitles once those files are in (ChooseStartTracks).
        _forcedFiles.Clear(); if (!reopened) _besideSubtitles.NewTitle(); _besideSubtitles.Opened(null, []);
        var fetched = new List<Task>(); var asked = new List<(string Address, MediaStream Stream)>();
        if (!_demo && _client is not null && _stream is { } stream)
        {
            // Subtitles fetched from Jellyfin take the token in their header too (its file on this PC opens without it):
            // set before the subtitles are asked for, in mpv's queue.
            _ = mpv.SetAuthorizationAsync(_client.AuthorizationHeader);
            // External subtitles supplied by Jellyfin may not share the video's filename; a conversion's come when chosen.
            // Sent without waiting: each is a request to Jellyfin, which mpv answers once the file is open (MpvClient.CommandAsync).
            if (!stream.Converted)
                foreach (var (track, path) in ServerStreams.Beside(stream.Source, converted: false))
                {
                    var url = _client.ServerUri(path).AbsoluteUri;
                    if (track.IsForced) _forcedFiles.Add(url);
                    asked.Add((url, track));
                    fetched.Add(mpv.CommandAsync("sub-add", url, "auto", track.AddedTitle, track.Language ?? ""));
                }
        }
        // Those loaded from this PC, which the same title opened again has no more (after sleep, another quality).
        foreach (var file in _besideSubtitles.Files) fetched.Add(mpv.CommandAsync("sub-add", file, "auto"));
        // The subtitle files kept beside a copy, the same way (one that cannot be read is simply not added).
        if (_playingCopy is { } kept && kept.Item.Id == _session.Item.Id)
            foreach (var subtitle in kept.Subtitles)
            {
                var file = Path.Combine(kept.Folder, subtitle.File);
                fetched.Add(mpv.CommandAsync("sub-add", file, "auto", subtitle.Title ?? "", subtitle.Language ?? ""));
                if (kept.Forced(subtitle)) _forcedFiles.Add(file);
            }
        var read = await reading;
        if (generation != _playGeneration || !ReferenceEquals(_mpv, mpv)) return;
        // Another file loaded meanwhile (the stream opened again) has its own FileLoaded: these answers are this one's.
        var current = mpv.Loads == load;
        if (current)
        {
            // Once the first picture is there, the player's tick has read these afresh: an older answer would undo them.
            if (mpv.Opening)
            {
                _session.Duration = Number(read[0], _session.Duration);
                // Moved meanwhile (a seek of the keys, the group or « Passer l’intro »): where it goes is newer than this answer.
                if (_session.Position == askedAt) _session.Position = _stallFrom = Number(read[1], askedAt);
                SeekBar.SetPlayback(_session.Position, _session.Duration, !mpv.PauseAsked, Number(read[2], 1));
            }
            UseFileChapters(read[3]);
        }
        UpdateWindowsPlayback();
        // The series' audio at once (mpv opened it in its language already, alang): read back only once mpv set it.
        if (current && !reopened && _converted is null && _startTracks is { } memory && SeriesTracks.Choose(read[4], memory).Audio is { } audio && audio != read[5])
        {
            await mpv.SetAsync("aid", audio);
            if (generation != _playGeneration || !ReferenceEquals(_mpv, mpv)) return;
        }
        if (!_demo && _sync is not null && !reopened && LivePlaying is null) { _session.Reported = true; await _sync.RecordAsync("start", Report()); }
        if (generation != _playGeneration || _mpv is null) return;
        await RememberCurrentPlaybackAsync();
        if (generation != _playGeneration || _mpv is null) return;
        // Whether « Chercher des sous-titres… » and the bins show, known before the menu opens.
        if (LivePlaying is null) { _ = ShowSubtitleSearchAsync(); _ = ShowSubtitleBinsAsync(); }
        // What « Sync the season » kept for this title: its subtitles timed by themselves.
        if (LivePlaying is null) _ = LoadKeptSyncAsync();
        // The start tracks are chosen among all of them: mpv never picks one added later.
        if (fetched.Count > 0) { await Task.WhenAll(fetched); if (generation != _playGeneration || _mpv is null) return; }
        // Read and set as they always were, once the first picture is there: they no longer wait for mpv's core.
        while (ReferenceEquals(_mpv, mpv) && mpv.Opening) { await mpv.Opened; if (generation != _playGeneration) return; }
        if (!ReferenceEquals(_mpv, mpv) || mpv.Loads != load) return;
        // Each file asked, by the number mpv gave its track (« Delete this file? »).
        if (fetched.Count > 0) _besideSubtitles.Opened(mpv.Get("track-list"), asked);
        ChooseStartTracks(reopened);
        static double Number(string? text, double fallback) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }
    /// <summary>
    /// The tracks a file starts with: the series' or the settings' languages; opened again, those playing before (the same
    /// on the same file, by language and name on another stream), or those chosen in a conversion's menu, then kept.
    /// </summary>
    private void ChooseStartTracks(bool reopened)
    {
        if (_converted is { } converted)
        {
            // A file loaded from this PC that showed, given to mpv again: it shows again, beside any stream.
            if (!reopened || _reopenText is not null || !ShowFileAgain()) ShowConvertedText(reopened && _reopenText is { } chosen ? chosen >= 0 ? chosen : null : converted.StartText(reopened ? _reopenTracks : _startTracks, _settings.SubtitleLanguage));
        }
        else if (reopened && _reloadTracks is not null) RestoreTracks();
        else
        {
            if (reopened && _reopenTracks is { } tracks) ChooseTracks(tracks); else ChooseSeriesTracks();
            if (reopened) ShowFileAgain();
        }
        if (reopened && _reopenChosen) RememberTracks();
        _reopenText = null; _reopenChosen = false; _reloadTracks = null; _tracksDue = false; _startChosen = true;
    }
    private async void PlayerTick(object? sender, EventArgs e)
    {
        if (_mpv is null || !_playing) return;
        // Before polling mpv, and even while the previous tick still awaits its report: only a PC asleep stops the ticks.
        NoticeSleep();
        if (_tickBusy) return; _tickBusy = true;
        try
        {
            UpdatePlayerControls(); UpdateGroupPill(); KeepPlayerKeys(); _mpv.Poll(); if (_mpv is null || !_loaded || !_playing) return;
            // mpv still opens the file (until its first picture): each read below would wait for its core, a tenth of a
            // second or more each (2026-12-07). Nothing they say moves yet (mpv waits for data only once it played), and the
            // tick after the first picture reads them all; only « Passer les intros » goes on, with what Mira knows.
            if (_mpv.Opening) { UpdateSkip(); return; }
            ShowBuffering(); WatchStall(); WatchSlowConnection(); KeepTracks();
            _session.Position = ReportedPosition(_mpv.Number("time-pos", _session.Position)); _session.Duration = _mpv.Number("duration", _session.Duration);
            var paused = PictureCapture.PausedThrough(_mpv.Flag("pause"), _session.Paused, Environment.TickCount64, _steppingUntil); ShowPauseState(paused);
            // The timeline interpolates between these polls on every frame.
            if (!_seeking) { SeekBar.SetPlayback(_session.Position, _session.Duration, !paused, _mpv.Number("speed", 1)); PositionText.Text = PlayerTime.Position(_session.Position, _session.Duration, _settings.TimeLeft); UpdateChapterText(_session.Position); }
            SeekBar.SetBuffered(_mpv.Number("demuxer-cache-time", 0)); DurationText.Text = TimeLabel(_session.Duration);
            var changed = paused != _session.Paused; _session.Paused = paused; if (changed && paused) ShowPlayerControls(); UpdateMuteIcon();
            if (changed) GroupPauseChanged(paused);
            WatchGroupStall(); WatchGroupDrift(); WatchPicture(paused); WatchLongPause(paused);
            UpdateSkip(); CheckSleepTimer();
            UpdateWindowsPlayback(); UpdatePip();
            var vol = _mpv.Level; if (Math.Abs(VolumeSlider.Value - vol) > 1) VolumeSlider.Value = vol;
            if (_session.Item is not null) _session.Item.UserData.PlaybackPositionTicks = TimeSpan.FromSeconds(Math.Max(0, _session.Position)).Ticks;
            _recovery.Played(_session.Position);
            // Every 10 s while it plays, once when it pauses or resumes, never while it stays paused.
            if (!_demo && _sync is not null && _session.Reported && Cadence.ProgressDue(changed, paused, _session.LastReport, DateTimeOffset.Now))
            { _session.LastReport = DateTimeOffset.Now; await _sync.RecordAsync("progress", Report()); }
        }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); }
        finally { _tickBusy = false; }
    }
    /// <summary>What Jellyfin is told; while mpv opens the file, the sound cut as Mira last set it (only Mira sets it), without waiting for mpv's core.</summary>
    private PlaybackReport Report() => _session.Report(_mpv?.Level ?? _settings.Volume, _mpv is { Opening: true } ? _muted : _mpv?.Flag("mute") ?? false);
    /// <param name="interrupted">Ended while the PC slept or before Jellyfin answered again: a broken connection, which
    /// the stream's reopening after sleep replaces, never the end of the title.</param>
    private void PlaybackEnded(bool eof, int generation, bool interrupted = false)
    {
        // mpv invalidates the native event buffer on the next poll. Defer disposal until Poll has returned.
        Dispatcher.BeginInvoke(async () =>
        {
            if (!_playing || generation != _playGeneration) return;
            // Closed from here on (the report of the end, the next episode looked for): the player stays closed.
            var left = _playerLeft;
            if (interrupted) { _loaded = false; _session.Failure = null; SeekBar.IsEnabled = false; SetPlayerLoading(true); return; }
            // « Watch now » cut before its end (a piece waited for too long): opened again at the same minute (FollowLiveAsync).
            if (LiveCut(eof)) { SetPlayerLoading(true); return; }
            var wasLive = LivePlaying is not null;
            // A stream from Jellyfin that stopped before the end of its title: the connection, as on Mira web.
            if (StreamCut()) { _ = RecoverStreamAsync(generation); return; }
            // An end of file before mpv ever played it (black, at 0:00): the file could not play, never its end. Taken for
            // one, it was marked watched and the next episode started, which ended the same way: five in a row on the Dell.
            if (eof && !_started) { eof = false; _session.Failure ??= L("La vidéo s’est arrêtée avant sa première image.", "The video stopped before its first frame."); }
            // A file read here that ends long before its length (incomplete, its drive gone): never its end either.
            var steady = !_session.Paused && !_seeking && DateTimeOffset.UtcNow - _lastSeek > StreamRecovery.SeekSettled;
            if (StreamRecovery.FileCut(eof, IsStream(_playLocation), LivePlaying is not null, steady, _session.Position, _session.Duration)) { eof = false; _session.Failure ??= StreamRecovery.FileCutText; }
            var previous = _session.Item; var error = _session.Failure; var keepMini = _miniPlayer; var stay = _skips.Stay; var following = _skips.Next; var film = _skips.Film;
            if (eof && _session.Duration > 0) _session.Position = _session.Duration;
            // Its last writes go on while the next title is looked for and opened; waited for below when none opens.
            await StopPlaybackAsync(eof, nextFollows: true);
            // Watched to the end: shown as seen right away, and the next play starts from the beginning.
            if (eof && previous is not null) { previous.UserData.Played = true; previous.UserData.PlaybackPositionTicks = 0; }
            if (left != _playerLeft) return;
            var stoppedGeneration = _playGeneration;
            // A title in several files: its next part right away, in the same player (« Arrêter à la fin » waits for its last part).
            if (eof && previous is not null && _parts?.After(previous.Id) is { } part) { await PlayAsync(part, keepMini, since: left); return; }
            // « Arrêter à la fin de l’épisode »: this one was the last.
            var last = eof && _sleep.AtEnd;
            if (last) _sleep.Clear();
            // The trailer over (or unreadable): its film, as at the cinema, from its first second (FilmAfterTrailerAsync).
            if (film is not null && (eof || error is not null) && !last) { await FilmAfterTrailerAsync(film, keepMini); return; }
            // The last part of an episode in several files: the episode after its title.
            var title = previous is not null && _parts is { } parts && parts.Holds(previous.Id) ? parts.Title : previous;
            if (eof && _settings.AutoNext && !last && !_demo && !stay && !wasLive && title?.Type == "Episode")
            {
                var next = following ?? await GetNextAsync(title);
                var asks = next is not null && AsksStillWatching();
                if (next is null || asks) await _stopWrites;
                if (stoppedGeneration != _playGeneration || _playing || left != _playerLeft) return;
                // « Tu regardes toujours ? »: three episodes in a row with nothing touched, the next one waits for an answer.
                if (next is not null && asks) { ShowStillWatching(next, keepMini); return; }
                if (next is not null) { _nextByItself = true; await PlayAsync(next, keepMini, since: left); return; }
            }
            // Nothing opens after it: its last writes are done before the library reads them back, as before 2026-12-07.
            await _stopWrites;
            if (error is not null) { PlaybackFailed(error, previous, keepMini, RetryText, previous is null || wasLive ? null : () => PlayAsync(previous, keepMini)); return; }
            ReturnToLibrary();
            if (!_demo) await RefreshAsync(quiet: true);
            else RenderAfterUserDataChange();
        });
    }
    /// <summary>
    /// A title that could not play. In the player, its own screen says so, with « Retour » and another try (as Mira
    /// web); in the mini-player, the person is browsing: the library stays, with a message that waits to be closed.
    /// </summary>
    private void PlaybackFailed(string message, MediaItem? item, bool mini, string action, Func<Task>? onAction)
    {
        ShowPlayerScreen(L("Lecture impossible", "Can’t play this"), "warning", message, item, mini, action, onAction);
        // mpv does not say that Jellyfin refused it: the session, perhaps over, is looked into.
        if (_client is { } client) _ = SessionRefusedAsync(client);
    }
    /// <summary>
    /// The player's own screen once the video has stopped: a title that could not play, or « Tu regardes toujours ? »
    /// (<paramref name="heading"/>, <paramref name="icon"/>), with « Retour » and one action.
    /// </summary>
    private void ShowPlayerScreen(string heading, string icon, string message, MediaItem? item, bool mini, string action, Func<Task>? onAction)
    {
        EndPip(show: false);
        if (mini) { ReturnToLibrary(); SetNotice(message, onAction is null ? null : action, onAction is null ? null : () => _ = onAction(), sticky: true); return; }
        // The group plays on without this PC, as when its player closes; « Try again » brings it back (A5-O1).
        SetGroupAway(true);
        // Its picture never came: the title's own, still waited under its dimmed lights, would cover this screen and its buttons.
        _videoWaits = false; EndLights();
        PlayerErrorHeading.Text = heading; PlayerErrorIcon.Kind = icon;
        if (_fullscreen) ToggleFullscreen();
        ClosePlayerPopups(); _miniPlayer = false; ResetMiniPlacement(); ClosePreview();
        DetailOverlay.Visibility = ShelfOverlay.Visibility = Visibility.Collapsed; Motion.Hide(SettingsOverlay);
        LibraryShell.Visibility = NavigationRail.Visibility = Visibility.Collapsed;
        // The window's own buttons stay reachable: the player's are in its overlay, closed with the playback.
        PlayerShell.Visibility = TitleBar.Visibility = Visibility.Visible;
        // The native video surface would cover the message (airspace): hidden until the next playback.
        VideoContainer.Visibility = Visibility.Collapsed;
        PlayerErrorTitle.Text = item?.DisplayTitle ?? "";
        PlayerErrorTitle.Visibility = PlayerErrorTitle.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PlayerErrorText.Text = _playerErrorMessage = message;
        _playerErrorAction = onAction; PlayerErrorAction.Content = action; PlayerErrorAction.IsEnabled = true;
        PlayerErrorAction.Visibility = onAction is null ? Visibility.Collapsed : Visibility.Visible;
        if (PlayerError.Visibility != Visibility.Visible) Motion.Reveal(PlayerError, 220, 8);
        Dispatcher.BeginInvoke(() => (onAction is null ? PlayerErrorBack : PlayerErrorAction).Focus(), DispatcherPriority.Input);
        Accessible.Say(PlayerErrorText);
    }
    private Func<Task>? _playerErrorAction;
    private string _playerErrorMessage = "";
    private static string RetryText => L("Réessayer", "Try again");
    private bool PlayerErrorShown => PlayerError.Visibility == Visibility.Visible;
    private void HidePlayerError()
    {
        if (!PlayerErrorShown) return;
        PlayerError.Visibility = Visibility.Collapsed; VideoContainer.Visibility = Visibility.Visible; _playerErrorAction = null;
    }
    /// <summary>The session over, with nothing to go back to under the player's screen: closed with it.</summary>
    private void LeavePlayerError() { if (PlayerErrorShown) LeavePlayer(); }
    private void LeavePlayer()
    {
        _returnToDetail = null; _returnToShelf = _returnToSettings = false;
        HidePlayerError(); ReturnToLibrary(reveal: false);
    }
    private async void PlayerErrorBack_Click(object sender, RoutedEventArgs e)
    {
        HidePlayerError(); ReturnToLibrary();
        if (!_demo) await RefreshAsync(quiet: true); else RenderAfterUserDataChange();
    }
    private async void PlayerErrorAction_Click(object sender, RoutedEventArgs e)
    {
        if (_playerErrorAction is not { } action) return;
        // « Continuer » after « Tu regardes toujours ? »: the next episode opens in the player, which stays.
        if (Equals(PlayerErrorAction.Content, StillWatching.Continue)) { HidePlayerError(); await action(); return; }
        // Another try keeps the screen until the player opens or fails again (which says why once more); settings leave it.
        if (!Equals(PlayerErrorAction.Content, RetryText)) { HidePlayerError(); ReturnToLibrary(); await action(); return; }
        PlayerErrorAction.IsEnabled = false; PlayerErrorText.Text = L("Nouvel essai…", "Trying again…"); Accessible.Say(PlayerErrorText);
        await action();
        // Neither (no account any more, a file choice cancelled in the demo): the screen comes back as it was.
        if (PlayerErrorShown && !PlayerErrorAction.IsEnabled) { PlayerErrorAction.IsEnabled = true; PlayerErrorText.Text = _playerErrorMessage; }
    }
    private void SetPlayerLoading(bool loading)
    {
        if (loading)
        {
            // The title's picture and its name say it.
            if (_lights is not null) return;
            PlayerLoading.Visibility = Visibility.Visible; Motion.Fade(PlayerLoading, 1, 200, 0);
            LoadingSpin.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(Motion.Reduced ? 2400 : 850)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
            return;
        }
        if (PlayerLoading.Visibility != Visibility.Visible) return;
        LoadingSpin.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, null);
        PlayerLoading.Visibility = Visibility.Collapsed;
    }
    /// <param name="nextFollows">Another title opens next in the player (smoothness lot 7): this one's last writes go on
    /// beside its opening (<see cref="Written"/>), and the library behind the player is drawn when it shows again.</param>
    /// <param name="keep">The engine kept for the next title (<see cref="EngineToKeep"/>): never released here.</param>
    private async Task StopPlaybackAsync(bool completed = false, bool nextFollows = false, MpvEngine? keep = null)
    {
        var hadPlayback = _loaded; var live = LivePlaying;
        // From the end of this title to the next one's first picture (NextTitleShown); leaving, no next title is timed.
        if (nextFollows && hadPlayback && _nextTitleFrom == 0) { _nextTitleFrom = System.Diagnostics.Stopwatch.GetTimestamp(); FrameProbe.Begin("next title", 8000); }
        else if (!nextFollows) _nextTitleFrom = 0;
        // Stopped before its first picture: no picture will lift the sheet.
        if (_videoWaits && _lights is null) { _videoWaits = false; _videoHost?.Conceal(false); _ = Shade?.LiftAsync(LiftMs); }
        // The next title's picture is over the player already, or this one's still waited: it goes to black, what follows comes from it.
        else if (_lights is not null && !nextFollows) await PutLightsOutAsync();
        ++_playGeneration; ClosePlayerPopups(keep: nextFollows || _lights is not null); _playerTimer.Stop(); SeekBar.IsEnabled = false; SetPlayerLoading(false);
        // Still opening (no first picture): where it starts, as Mira asked; a read would wait for mpv's core.
        if (_playing && _loaded && _mpv is { Opening: false } && !completed) _session.Position = ReportedPosition(_mpv.Number("time-pos", _session.Position));
        completed = _session.Completes(_loaded, completed);
        _playing = false; _wake = WakeState.None; _skipEnds = 0; _reloadTracks = null; UpdateGroupPill(); ForgetStream();
        try
        {
            _windows?.Clear(); UpdateDiscord(force: true);
            if (_session.Reported && _sync is not null) { _session.Reported = false; await Written(_sync.RecordAsync(completed ? "complete" : "stop", Report()), nextFollows); }
            if (completed && _session.Item is { } finished)
            {
                PlaybackSession.MarkWatched(finished, _catalog.Items.Concat(_catalog.Resume).Concat(_catalog.NextUp).Concat(_episodes), _catalog.Resume, _catalog.NextUp);
                _metadata?.Clear(); _heroSeries.Clear();
            }
            if (_loaded && _session.Item is { } stopped)
            {
                if (!completed) stopped.UserData.PlaybackPositionTicks = TimeSpan.FromSeconds(Math.Max(0, _session.Position)).Ticks;
                if (live is not null) _lives.Left(live.Target, completed ? 0 : _session.Position, _session.Duration);
                await Written(RememberCurrentPlaybackAsync(), nextFollows);
            }
            // Leaving: the writes of the titles before are done too, before the library reads them back.
            if (!nextFollows) await _stopWrites;
        }
        // Whatever failed above, the engine is released: it would otherwise play on behind the library.
        finally
        {
            _loaded = false;
            if (_mpv is { } engine)
            {
                _settings.Volume = engine.Level; _mpv = null;
                if (!ReferenceEquals(engine, keep)) { _engineHooks = null; _engineReleased = ReleaseEngineAsync(engine, _releaseWhen); }
            }
        }
        if (live is not null) LiveClosed(live, completed);
        if (hadPlayback && !_closing) RenderAfterPlayback(nextFollows);
    }
    /// <summary>
    /// The last writes of the titles stopped for the next one (smoothness lot 7): its stop or complete report and its place
    /// in « Continue watching », done beside the next title's opening instead of before it. Their order holds: the
    /// reports are written in the order they are asked for (SyncService), the places one after the other
    /// (<see cref="RememberCurrentPlaybackAsync"/>). Waited for by whatever reads them back: the player left
    /// (<see cref="StopPlaybackAsync"/>), the end of a title with nothing after it, the library's refresh, the account
    /// closed. Never fails: a failure is written in the error log.
    /// </summary>
    private Task _stopWrites = Task.CompletedTask;
    private Task Written(Task write, bool beside)
    {
        if (!beside) return write;
        _stopWrites = AfterAsync(_stopWrites, write);
        return Task.CompletedTask;
        static async Task AfterAsync(Task before, Task write)
        {
            await before;
            try { await write; } catch (Exception ex) { ErrorLog.Append(AppFiles.ProfileDirectory, ex); }
        }
    }
    /// <summary>
    /// The library after a playback (progress, « watched »), drawn at once; for the next title in the full player, once
    /// the library shows again (<see cref="RenderIfStale"/>: the player left, shrunk or in a picture in picture). Drawn
    /// behind the player, it held the interface's thread in the black between two episodes (smoothness lot 7).
    /// </summary>
    private void RenderAfterPlayback(bool nextFollows)
    {
        if (nextFollows && LibraryShell.Visibility != Visibility.Visible) { _libraryStale = true; FrameProbe.Mark("library drawn later"); return; }
        using (FrameProbe.Time("RenderAfterUserDataChange")) RenderAfterUserDataChange();
    }
    private bool _libraryStale;
    private void RenderIfStale()
    {
        if (!_libraryStale || _closing) return;
        using (FrameProbe.Time("RenderAfterUserDataChange")) RenderAfterUserDataChange();
    }
    private static async Task ReleaseEngineAsync(MpvEngine engine, Task when)
    {
        await when;
        await Task.Run(() => { var released = System.Diagnostics.Stopwatch.StartNew(); engine.Dispose(); FrameProbe.Finished("mpv released", released.Elapsed.TotalMilliseconds); });
    }
    /// <summary>The handlers of the engine playing, taken off when the next title goes into it (<see cref="HookEngine"/>).</summary>
    private (MpvEngine Engine, Action Off)? _engineHooks;
    /// <summary>Why the last title asked for while another played got a new engine; null when it was kept (read by the checks).</summary>
    private string? _engineRefusal;
    /// <summary>
    /// The engine playing, kept for the title asked for (smoothness lot 7, <see cref="EngineReuse"/>): its title shown and
    /// settled, outside a group and « Watch now », the player staying where it is, the engine made as a new one would be
    /// now. Null: a new engine, as for every title before 2026-12-07. Read before the title playing stops.
    /// </summary>
    private MpvEngine? EngineToKeep(MediaItem item, string library, long? groupStart, bool keepMini)
    {
        if (!_playing) return null;
        var moment = new EngineReuse.Moment(
            Playing: _loaded && _fileOpen && _mpv is not null,
            Started: _started,
            Settled: _wake == WakeState.None && !_asleep && !_recovering && !_recoveryLoad && !_morphing && !PlayerErrorShown && keepMini == _miniPlayer && _videoHost is not null,
            KnowsFiles: _mpv?.KnowsFiles == true,
            Group: InGroup || groupStart is not null || PlayingForGroup,
            Live: LivePlaying is not null || LiveLocation(item) is not null,
            Made: _mpv?.Made,
            Wanted: MpvEngine.Signature(library, _videoHandle, PictureLevel(), _settings));
        _engineRefusal = EngineReuse.Refusal(moment);
        FrameProbe.Note(_engineRefusal is null ? "next title: engine kept" : "next title: a new engine, " + _engineRefusal);
        return _engineRefusal is null ? _mpv : null;
    }
    /// <summary>
    /// The engine kept ready for the next title: the last title's handlers off, what it left on mpv put back
    /// (<see cref="MpvClient.ResetForNextTitle"/>), « Sortie audio » checked again. False: released, a new engine after all.
    /// </summary>
    private bool KeepEngine(MpvEngine engine)
    {
        var hooked = _engineHooks is { } hooks && ReferenceEquals(hooks.Engine, engine);
        if (hooked) _engineHooks!.Value.Off();
        _engineHooks = null;
        if (hooked && engine.ResetForNextTitle())
        {
            engine.CheckAudio(_settings); _mpv = engine;
            // The small window reads this title's subtitles at once; its size stays the engine's.
            _pipTracksAt = 0;
            FrameProbe.Mark("engine kept");
            return true;
        }
        _engineRefusal = "the kept engine could not be made ready";
        FrameProbe.Note("next title: " + _engineRefusal);
        _engineReleased = ReleaseEngineAsync(engine, _releaseWhen);
        return false;
    }
    /// <summary>
    /// What an engine gets before each title: the sound delay of Réglages, the sound cut, an output gone said.
    /// A kept engine gets them set again; a new one starts without them.
    /// </summary>
    private void PrepareEngine(MpvEngine mpv, bool kept)
    {
        if (AudioDelaySeconds != 0 || kept) mpv.Set("audio-delay", AudioDelaySeconds.ToString(CultureInfo.InvariantCulture));
        if (_muted || kept) mpv.Set("mute", _muted ? "yes" : "no");
        KnowBarEngine(mpv);
        SayAudioMissing();
    }
    /// <summary>
    /// The playback's handlers on <paramref name="mpv"/> for this title (<paramref name="generation"/>). In an engine kept
    /// from the title before (<paramref name="kept"/>), what mpv still says of that one never acts on this one
    /// (<see cref="MpvClient.OfLastLoad"/>): its end is counted in <see cref="_skipEnds"/>, as a stream opened again; its
    /// late playback-restart or error is left out.
    /// </summary>
    private void HookEngine(MpvEngine mpv, int generation, bool kept)
    {
        void Loaded() { if (!kept || mpv.OfLastLoad) FileLoaded(); }
        void Restarted()
        {
            if (kept && !mpv.OfLastLoad) return;
            if (generation == _playGeneration && !_started) NextTitleShown(kept);
            if (generation == _playGeneration) _started = true; _session.LastReport = DateTimeOffset.MinValue; _pictureUnsteady = true; GroupRestarted(); RevealVideo();
        }
        void Ended(bool eof)
        {
            // The stream replaced by its reopening (after sleep, another quality or track), or the title before in a kept engine: not an end.
            if (_skipEnds > 0) { _skipEnds--; return; }
            if (kept && !mpv.OfLastLoad) return;
            // Kept for this title, which it could not open: a new engine tries it, as every title opened before (once).
            if (kept && !eof && !_started && _session.Failure is not null && ReferenceEquals(mpv, _mpv)) { Dispatcher.BeginInvoke(() => _ = NewEngineForTitleAsync(generation)); return; }
            _fileOpen = false;
            // The stream reopened after sleep could not load: an end, never that of the title.
            PlaybackEnded(eof && _wake != WakeState.Reloading, generation, interrupted: _asleep || _wake == WakeState.Waiting);
        }
        void Failed(string message) { if (!kept || mpv.OfLastLoad) _session.Failure = message; }
        void Said(string message) => Dispatcher.BeginInvoke(() => { if (generation == _playGeneration) HandlePlayerMessage(message); });
        mpv.FileLoaded += Loaded; mpv.PlaybackRestarted += Restarted; mpv.Ended += Ended; mpv.Error += Failed; mpv.Message += Said;
        _engineHooks = (mpv, () => { mpv.FileLoaded -= Loaded; mpv.PlaybackRestarted -= Restarted; mpv.Ended -= Ended; mpv.Error -= Failed; mpv.Message -= Said; });
    }
    /// <summary>The title's file into the engine, at the session's position.</summary>
    /// <returns>False when mpv refused it in an engine kept for it: a new engine opens it (<see cref="NewEngineForTitleAsync"/>).</returns>
    private bool LoadTitle(string location, string? authorization, bool paused, bool kept)
    {
        if (_mpv is not { } mpv) return true;
        // The audio last chosen in the series first: mpv opens the file in it instead of switching once it plays.
        if (_stream is not { Converted: true } && _startTracks?.Audio is { } language) mpv.Set("alang", TrackLanguages.Leading(language, _settings.AudioLanguage));
        // Before the load, as every option: once loaded, mpv opens the file and a set waits for its core (MpvClient.Opening).
        if (_demo && _testMedia is not null && _args.Contains("--loop-test-media")) mpv.Set("loop-file", "inf");
        try { mpv.Load(location, _session.Position, authorization, paused); }
        catch (IOException ex) when (kept) { FrameProbe.Note("next title: the kept engine refused it, " + ex.Message); return false; }
        return true;
    }
    /// <summary>
    /// The engine kept for this title could not open it (mpv refused the file, or ended it in error before its first
    /// picture): a new engine opens it at the same place, the way every title opened before 2026-12-07. Its own failure is
    /// the title's, said as before.
    /// </summary>
    private async Task NewEngineForTitleAsync(int generation)
    {
        if (generation != _playGeneration || !_playing || _mpv is not { } failed || _session.Item is not { } item || _playLocation is not { } location) return;
        _engineRefusal = "the kept engine could not open it";
        FrameProbe.Note("next title: " + _engineRefusal + ", a new engine");
        if (_engineHooks is { } hooks && ReferenceEquals(hooks.Engine, failed)) hooks.Off();
        _engineHooks = null; _settings.Volume = failed.Level; _mpv = null;
        _engineReleased = ReleaseEngineAsync(failed, _releaseWhen);
        var mini = _miniPlayer;
        try
        {
            await _engineReleased;
            if (generation != _playGeneration || !_playing || _mpv is not null) return;
            _mpv = new MpvEngine(_videoHandle, _settings, picture: _picture);
            PrepareEngine(_mpv, kept: false);
            _session.Failure = null; _skipEnds = 0; _loaded = false; _started = false;
            HookEngine(_mpv, generation, kept: false);
            _fileOpen = true;
            LoadTitle(location, _playAuthorization, paused: false, kept: false);
        }
        catch (Exception ex) when (IsExpected(ex) || ex is EntryPointNotFoundException or DllNotFoundException or BadImageFormatException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            await StopPlaybackAsync();
            PlaybackFailed(L("La lecture n’a pas pu démarrer. ", "Playback couldn’t start. ") + (ex is IOException && FromMira(ex) ? ex.Message : Friendly(ex)), item, mini, RetryText, () => PlayAsync(item, mini));
        }
    }
    /// <summary>
    /// When the title before stopped for the next one (Stopwatch), until the next one's first picture: the black between two
    /// titles, said by the checks (<see cref="_nextTitleShown"/>) and in the frame probe's log (MIRA_FRAME_PROBE).
    /// </summary>
    private long _nextTitleFrom;
    private (double Ms, bool Kept)? _nextTitleShown;
    private void NextTitleShown(bool kept)
    {
        if (_nextTitleFrom == 0) return;
        _nextTitleShown = (System.Diagnostics.Stopwatch.GetElapsedTime(_nextTitleFrom).TotalMilliseconds, kept); _nextTitleFrom = 0;
        FrameProbe.Mark(kept ? "playback-restart (engine kept)" : "playback-restart (new engine)");
        // The calls that waited for mpv's core while it opened the file (none expected since 2026-12-07: MpvClient.Opening).
        var waited = _mpv?.CalledWhileOpening is { Count: > 0 } calls ? ", waited for mpv while it opened: " + string.Join(", ", calls) : "";
        FrameProbe.Note(string.Create(CultureInfo.InvariantCulture, $"next title shown {_nextTitleShown.Value.Ms:0} ms after the one before stopped, engine {(kept ? "kept" : "new")}{waited}"));
    }
    /// <summary>Where a title about to start was left, from Jellyfin, or from this PC where it does not answer (<see cref="LastPlace"/>).</summary>
    private Task PlaceAgainAsync(MediaItem item) =>
        LastPlace.AskAsync(_offlineSince is null ? _client : null, _store, [item], kept: KeptCopy(item.Id) is not null, ct: _connectionLifetime.Token);
    private async Task<MediaItem?> GetNextAsync(MediaItem current, bool quiet = false) => (await EpisodeContextAsync(current, quiet)).Next;
    /// <summary>
    /// The parts of a title in several files; out of reach of Jellyfin, those kept on this PC with it (« Garder sur ce PC »),
    /// with the progress made here meanwhile; none otherwise (its first part plays alone).
    /// </summary>
    private async Task<MovieParts?> PartsAsync(JellyfinClient client, MediaItem title)
    {
        try { return new MovieParts(title, await client.AdditionalPartsAsync(title.Id)); }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (KeptCopy(title.Id) is not { Parts.Count: > 0 } kept) return null;
            var parts = kept.Parts.Select(x => x.Item with { UserData = x.Item.UserData with { } }).ToList();
            if (_store is { } store) await Task.Run(() => TryCache(() => store.ApplyLocalProgress(parts, kept: true)));
            return new MovieParts(title, parts);
        }
    }
    /// <summary>The episode after <paramref name="current"/> and every episode of its series (for "Épisode 3 / 12").</summary>
    private async Task<(MediaItem? Next, List<MediaItem> Episodes)> EpisodeContextAsync(MediaItem current, bool quiet = false)
    {
        // A part of an episode in several files: the episodes around its title.
        if (_parts is { } parts && parts.Holds(current.Id)) current = parts.Title;
        if (_client is null || current.SeriesId is null) return (null, []);
        try
        {
            var episodes = await _client.EpisodesAsync(current.SeriesId);
            return (EpisodePages.After(episodes.Items, current.Id), episodes.Items);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            // Without Jellyfin, the next episode kept on this PC.
            if (OfflineCopies.NextEpisode(_offline, current) is { } kept) return (kept.Item, []);
            if (!quiet) SetError(Friendly(ex));
            return (null, []);
        }
    }
    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_session.Item is null) return; var left = _playerLeft; var next = _skips.Next ?? await GetNextAsync(_session.Item);
        if (next is not null) await PlayAsync(next, _miniPlayer, completePrevious: _skips.ToNext && _skips.Active is not null, since: left); else PlayingSubtitle.Content = L("Aucun épisode suivant disponible.", "No next episode available.");
    }
    private void BackFromPlayer_Click(object sender, RoutedEventArgs e)
    { if (_fullscreen) ToggleFullscreen(); else if (!_miniPlayer) SetMiniPlayerSmoothly(true); }
    /// <summary>Leaving the player for the library: the picture shrinks and fades over the page (<see cref="ClosePlayerSmoothlyAsync"/>).</summary>
    private async Task LeavePlayerAsync()
    {
        // Back twice in a row (couch mode, the gamepad's B): the first departure is already darkening the player and ends
        // it; a second one stopped it under the sheet, which then stayed black over the library (W2-2).
        if (_leavingPlayer) return;
        _leavingPlayer = true;
        try { await LeaveNowAsync(); }
        finally { _leavingPlayer = false; }
    }
    private bool _leavingPlayer;
    private async Task LeaveNowAsync()
    {
        _playerLeft++;
        FrameProbe.Begin("stop");
        if (await ClosePlayerSmoothlyAsync()) return;
        if (_morphing) { ++_morphVersion; EndMorph(); }
        await StopPlaybackAsync(); ReturnToLibrary();
    }
    private void ReturnToLibrary(bool reveal = true)
    {
        EndPip(show: false); EndLights();
        if (_fullscreen) ToggleFullscreen(); ClosePlayerPopups(); _miniPlayer = false; ResetMiniPlacement(); _sleep.Clear();
        // The group plays on without this PC.
        SetGroupAway(true);
        RenderIfStale();
        PlayerShell.Visibility = Visibility.Collapsed; LibraryShell.Visibility = NavigationRail.Visibility = Visibility.Visible;
        TitleBar.Visibility = Visibility.Visible;
        if (reveal) Motion.Reveal(LibraryScroll); RestoreDetailPage(); UpdateHeroClock(); OfferDiscord(); FollowAnimeAfterPlayback();
        ShowPartyState();
    }
    private MediaItem? _returnToDetail;
    private bool _returnToSettings;
    /// <summary>Playback started from a title page comes back to that page, with progress and watched marks refreshed; Réglages too, left for the player.</summary>
    /// <param name="at">There at once, without its entrance.</param>
    private void RestoreDetailPage(bool refresh = true, bool at = false)
    {
        var settings = _returnToSettings; _returnToSettings = false;
        // A title played: the collections' cards read their progress again at the next refresh.
        ForgetGrouping();
        // The collection's page first, under the title's page when both were open.
        if (_returnToShelf && _shelfBox is not null)
        {
            if (ShelfOverlay.Visibility != Visibility.Visible) Show(ShelfOverlay, at || settings || _returnToDetail is not null);
            if (refresh) _ = RefreshShelfAsync();
        }
        _returnToShelf = false;
        if (_returnToDetail is { } page && _detail?.Id == page.Id)
        {
            // Under Réglages, the page is there at once: the window's picture is taken of it.
            if (DetailOverlay.Visibility != Visibility.Visible) Show(DetailOverlay, at || settings);
            if (refresh) _ = RefreshDetailAsync();
        }
        else _returnToDetail = null;
        if (settings && SettingsOverlay.Visibility != Visibility.Visible)
            _ = Dispatcher.BeginInvoke(() =>
            {
                if (SettingsOverlay.Visibility == Visibility.Visible || _playing && !_miniPlayer) return;
                // What the player's panel changed meanwhile (languages, subtitles): shown as it is now. Réglages kept what it
                // showed before, and wrote it back as it closed.
                _settingsBusy = true; ShowSettingsValues(); _settingsBusy = false; LanguageChoice_Changed(this, null!);
                ShowSheet(SettingsOverlay, at);
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        static void Show(FrameworkElement overlay, bool at)
        {
            if (!at) { Motion.Reveal(overlay, 260, 10); return; }
            overlay.BeginAnimation(OpacityProperty, null); overlay.Opacity = 1; overlay.IsHitTestVisible = true; overlay.Visibility = Visibility.Visible;
        }
    }
    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (_mpv is null) return;
        _steppingUntil = 0;
        var pause = !_mpv.Flag("pause");
        if (_loaded) ShowPlayState(pause);
        // In a group, play waits for Jellyfin, which starts every device at the same moment.
        if (PlayingForGroup && _loaded) { if (pause) QuietPause(true); SendGroup(pause ? "Pause" : "Unpause"); ShowPlayerControls(); return; }
        _mpv.Set("pause", pause ? "yes" : "no");
        // Swap the glyph now rather than at the next poll, so the press and the new icon are one movement.
        ShowPauseState(pause);
        SeekBar.SetPlayback(_session.Position, _session.Duration, !pause, _mpv.Number("speed", 1));
        UpdateWindowsPlayback();
        ShowPlayerControls();
    }
    /// <summary>The button shows what a press does: play while paused, pause while playing.</summary>
    private void ShowPauseState(bool paused)
    {
        Motion.Swap(PauseIcon, paused ? "play" : "pause");
        var label = paused ? L("Lecture · Espace", "Play · Space") : L("Pause · Espace", "Pause · Space");
        if (!Equals(PauseButton.ToolTip, label)) { PauseButton.ToolTip = label; System.Windows.Automation.AutomationProperties.SetName(PauseButton, paused ? L("Lecture", "Play") : "Pause"); }
    }
    /// <param name="held">The key's repeats, held down (2026-12-06): an exact seek each, mpv decoding from the keyframe to the
    /// frame thirty times a second, froze the picture until the key was let go. Held: to the keyframe, and the exact seek
    /// once the repeats stop (<see cref="SeekSettle"/>); in a group, exact as before.</param>
    private void SeekRelative(double seconds, bool held = false)
    {
        if (_mpv is null || !_loaded) return;
        // Absolute target from the last requested position: repeated presses add up, and the bar moves at once.
        var target = Math.Clamp(_session.Position + seconds, 0, _session.Duration > 0 ? Math.Max(0, _session.Duration - .5) : double.MaxValue);
        var quick = held && !PlayingForGroup;
        if (!TryCommand("seek", target.ToString(CultureInfo.InvariantCulture), quick ? "absolute+keyframes" : "absolute+exact")) return;
        HoldPosition(target); ShowSeekPill(seconds); SeekedForGroup();
        if (quick) SettleSeekLater(target);
    }
    /// <summary>How long after a held key's last repeat the exact seek comes (a repeat comes every 30 to 50 ms).</summary>
    private static readonly TimeSpan SeekSettle = TimeSpan.FromMilliseconds(150);
    private DispatcherTimer? _seekSettle;
    private (double Target, int Generation) _settleTo;
    private void SettleSeekLater(double target)
    {
        _settleTo = (target, _playGeneration);
        if (_seekSettle is null) { _seekSettle = new DispatcherTimer { Interval = SeekSettle }; _seekSettle.Tick += (_, _) => SettleSeek(); }
        _seekSettle.Stop(); _seekSettle.Start();
    }
    /// <summary>The held key let go: the frame aimed at, exactly. Any other seek meanwhile stopped it (<see cref="TryCommand"/>).</summary>
    private void SettleSeek()
    {
        _seekSettle?.Stop();
        if (_mpv is null || !_loaded || _settleTo.Generation != _playGeneration) return;
        if (TryCommand("seek", _settleTo.Target.ToString(CultureInfo.InvariantCulture), "absolute+exact")) HoldPosition(_settleTo.Target);
    }
    /// <summary>mpv may report the pre-seek time for a poll or two; keep the requested time meanwhile.</summary>
    private void HoldPosition(double target)
    {
        _session.Hold(target, DateTimeOffset.UtcNow); SeekBar.Hold(target); PositionText.Text = PlayerTime.Position(target, _session.Duration, _settings.TimeLeft); _stallFrom = target;
        // During the next episode's countdown, it starts over from the new place (SkipPlanner.Seeked).
        _skips.Seeked(target); _lastSeek = DateTimeOffset.UtcNow;
    }
    /// <summary>The last seek asked: the time mpv reports is the old one for a moment (StreamRecovery.FileCut).</summary>
    private DateTimeOffset _lastSeek;
    private double ReportedPosition(double reported) => _session.Settled(reported, DateTimeOffset.UtcNow);
    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) { ShowVolumeLevel(); if (_initializing) return; _settings.Volume = e.NewValue; _mpv?.SetLevel(e.NewValue); if (e.NewValue > 0) { _lastAudibleVolume = e.NewValue; _mpv?.Set("mute", "no"); _muted = false; } }
    private void Fullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();
    private void ToggleFullscreen()
    {
        if (!_playing && !_fullscreen) return;
        // Couch mode keeps the window full screen: F and a double click only bring the controls back.
        if (_couchScreen) { if (_miniPlayer) SetMiniPlayer(false); ShowPlayerControls(); return; }
        if (_miniPlayer) SetMiniPlayer(false);
        PlayerOptionsPopup.IsOpen = false;
        _changingPlayerLayout = true;
        if (!_fullscreen)
        {
            _windowFrame!.SetFullscreen(true);
            _fullscreenWindow!.Enter(_args.Contains("--player-check") ? CheckScreen() : null); _fullscreen = true;
        }
        else
        {
            _fullscreen = false; _fullscreenWindow!.Exit();
            _windowFrame!.SetFullscreen(false);
        }
        PlayerWindowChrome.Visibility = _fullscreen ? Visibility.Collapsed : Visibility.Visible;
        PlayerHeaderBody.Margin = new Thickness(24, _fullscreen ? 22 : 42, 24, 22);
        Motion.Swap(FullscreenIcon, _fullscreen ? "collapse" : "fullscreen");
        FullscreenButton.ToolTip = _fullscreen ? L("Quitter le plein écran · Échap", "Exit full screen · Esc") : L("Plein écran · F ou F11", "Full screen · F or F11");
        _changingPlayerLayout = false; PositionPlayerControls(); ShowPlayerControls();
    }
    /// <summary>The player check's screen, off view: 1600 × 900, or the monitor when smaller (Windows caps a window to it).</summary>
    private Rect CheckScreen()
    {
        var monitor = FullscreenWindow.ScreenBounds(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        return new Rect(-30000, -30000, Math.Min(1600, monitor.Width), Math.Min(900, monitor.Height));
    }
    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        // Keys typed in TorLink belong to TorLink (Escape, arrows, shortcuts); Alt+← and the "back" key still leave its page.
        if (FromTorLinkTerminal(e) && !IsBackKey(e)) return;
        if (e.Key == Key.Escape)
        {
            foreach (var combo in new[] { GenreFilter, YearFilter, WatchedFilter, SortFilter, LibraryFilter, QualityFilter, RatingFilter, AudioFilter, SubtitleFilter, SeasonSelector, AudioLanguageChoice, SubtitleLanguageChoice, DensityChoice })
                if (combo.IsDropDownOpen) { combo.IsDropDownOpen = false; combo.Focus(); e.Handled = true; return; }
            GoBack(); e.Handled = true; return;
        }
        // Alt+← and the browser "back" key behave like Escape and the mouse's back button.
        if (IsBackKey(e)) { if (GoBack()) e.Handled = true; return; }
        // The library's shortcuts wait for « Retour »: the error screen covers the library.
        if (PlayerErrorShown) return;
        // Ctrl+F in Réglages or Aide: their own search; Ctrl+, opens Réglages, as in most apps.
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F && FocusSheetSearch()) { e.Handled = true; return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.OemComma && (!_playing || _miniPlayer)) { SettingsNav_Click(this, new()); e.Handled = true; return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.K or Key.F && (!_playing || _miniPlayer)) { SearchNav_Click(this, new()); e.Handled = true; return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && (!_playing || _miniPlayer) && RailShortcut(e.Key)) { e.Handled = true; return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.P && (!_playing || _miniPlayer) && FamilyShortcut()) { e.Handled = true; return; }
        if (e.Key == Key.F1 && (!_playing || _miniPlayer)) { Guide_Click(this, new()); e.Handled = true; return; }
        if (IsTyping(e) || !_playing) return;
        // Space, arrows, M, F and S are handled earlier by Player_PreviewKeyDown, before any focused control.
        if (e.Key == Key.I && !e.IsRepeat) { if (_pip is not null) ReturnFromPip(); else SetMiniPlayerSmoothly(!_miniPlayer); e.Handled = true; return; }
        // X: the mini player closed, whose buttons only the mouse shows. A key of its own: one Escape too many on the way back would stop the film.
        if (e.Key == Key.X && Keyboard.Modifiers == ModifierKeys.None && _miniPlayer && _pip is null) { if (!e.IsRepeat) StopPlayer_Click(this, new()); e.Handled = true; }
    }
    /// <summary>Alt+← or the "back" key. WPF reports Alt+← as Key.System; keys forwarded by WebView2 carry the arrow itself.</summary>
    private static bool IsBackKey(KeyEventArgs e) => e.Key == Key.BrowserBack || Keyboard.Modifiers == ModifierKeys.Alt && (e.SystemKey == Key.Left || e.Key == Key.Left);
    /// <summary>One step back: menu, account screen, settings, title page, then the player.</summary>
    private bool GoBack()
    {
        // A playback opening under the black sheet: given up, before anything hidden under it.
        if (_playOpening is { IsCancellationRequested: false }) { GiveUpOpening(); return true; }
        if (PlayerOptionsPopup.IsOpen) { PlayerOptionsPopup.IsOpen = false; return true; }
        if (PlayerErrorShown) { PlayerErrorBack_Click(this, new()); return true; }
        if (ConfirmOverlay.Visibility == Visibility.Visible && ConfirmOverlay.IsHitTestVisible) { Answer(false); return true; }
        if (WhatsNewOverlay.Visibility == Visibility.Visible && WhatsNewOverlay.IsHitTestVisible) { _ = CloseWhatsNewAsync(); return true; }
        if (InviteOverlay.Visibility == Visibility.Visible && InviteOverlay.IsHitTestVisible) { _ = CloseInviteAsync(); return true; }
        if (IdentifyOverlay.Visibility == Visibility.Visible && IdentifyOverlay.IsHitTestVisible) { if (!_identifyApplying) _ = CloseIdentifyAsync(); return true; }
        if (CollectionOverlay.Visibility == Visibility.Visible && CollectionOverlay.IsHitTestVisible) { _ = CloseCollectionsAsync(); return true; }
        // « Watch now » preparing, over everything but those; the home's pages, under the player: never what they hide.
        if (Shown(WatchNowOverlay)) return WatchNowBack();
        if (Shown(FamilyOverlay) && (!_playing || _miniPlayer)) return FamilyBack();
        // From the welcome, one step back is the sign-in form it leads to.
        if (WelcomeOverlay.Visibility == Visibility.Visible && WelcomeOverlay.IsHitTestVisible) { WelcomeConnect_Click(this, new()); return true; }
        // Réglages and Aide: what was typed in their search first, then the window.
        if (ClearSheetSearch()) return true;
        if (GuideOverlay.Visibility == Visibility.Visible && GuideOverlay.IsHitTestVisible) { _ = CloseGuideAsync(); return true; }
        if (LoginOverlay.Visibility == Visibility.Visible)
        {
            // From the Jellyfin setup, one step back is the sign-in form (nothing while an installation runs).
            if (ServerSetupPanel.Visibility == Visibility.Visible) { ShowServerSetup(false); return true; }
            if (BackToLibrary.Visibility != Visibility.Visible) return false; CloseAccount_Click(this, new()); return true;
        }
        if (SettingsOverlay.Visibility == Visibility.Visible) { _ = CloseSettingsAnimatedAsync(); return true; }
        if (DetailOverlay.Visibility == Visibility.Visible && (!_playing || _miniPlayer)) { if (SummaryOpen) CloseSummary(); else _ = BackFromDetailsAsync(); return true; }
        if (ShelfOverlay.Visibility == Visibility.Visible && ShelfOverlay.IsHitTestVisible && (!_playing || _miniPlayer)) { _ = CloseShelfAsync(); return true; }
        if (TorLinkOverlay.Visibility == Visibility.Visible && TorLinkOverlay.IsHitTestVisible && (!_playing || _miniPlayer)) { _ = CloseTorLinkAsync(); return true; }
        if (DiscoverOpen && (!_playing || _miniPlayer)) { _ = BackFromDiscoverAsync(); return true; }
        if (_filtersOpen && CatalogFilters.IsVisible && (!_playing || _miniPlayer)) { CloseFilters(focusToggle: true); return true; }
        if (_playing && !_miniPlayer) { BackFromPlayer_Click(this, new()); return true; }
        // A person's or a studio's titles, opened from a title page or a search: back to it.
        if ((_catalog.Person is not null || _catalog.Studio is not null) && (_personFrom is not null || _personSearch is not null)) { _ = BackFromPersonAsync(); return true; }
        // A row's « See all »: back to Home, where it was.
        if (_seeAllFromHome && _catalog.View == "library") { _ = BackFromPersonAsync(); return true; }
        return false;
    }
    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_closing) return;
        var cross = _closeFromCross; _closeFromCross = false;
        if (cross && !_sessionEnding && KeptByTheClock()) { e.Cancel = true; PutByTheClock(); return; }
        e.Cancel = true; _closing = true;
        // Each step on its own and the close guaranteed: a full disk or a failing service must not leave a hidden
        // process that keeps the single-instance lock (every relaunch would say "déjà ouvert"). Failures are logged.
        try
        {
            Attempt(RememberWindow);
            // Feels instant: the last progress report is still delivered while the window is already gone.
            Hide();
            // Before the first await: when Windows shuts down or Setup closes Mira, WPF closes the window without
            // waiting for the rest (see SessionEnding).
            KeepForNextStart();
            // The video back in this window before anything closes: closing the small one would destroy it under mpv.
            Attempt(() => EndPip(show: false));
            Attempt(() => SystemEvents.PowerModeChanged -= PowerModeChanged);
            Attempt(() => { _windows?.Dispose(); _windows = null; });
            Attempt(() => { UpdateHeroClock(); ClosePreview(); SmoothScroll.Cancel(LibraryScroll); SmoothScroll.Cancel(DetailScroll); SmoothScroll.Cancel(SettingsScroll); SmoothScroll.Cancel(ResumeScroll); });
            _fallbackRefresh.Stop(); _searchTimer.Stop(); _externalRefresh.Stop(); FrameProbe.Flush();
            await AttemptAsync(() => StopPlaybackAsync()); await AttemptAsync(ResumeMadeWayAsync); await AttemptAsync(CloseDiscordAsync); await AttemptAsync(() => _engineReleased); await AttemptAsync(StopTorLinkAsync); await AttemptAsync(() => EndGuestSessionAsync().WaitAsync(TimeSpan.FromSeconds(3))); Attempt(() => _profile.SaveSettings(_settings)); await AttemptAsync(() => DisconnectServicesAsync(keepSheets: true));
            // After the last reports to Jellyfin, which may go through it; before an update replaces its file.
            await AttemptAsync(StopTailnetAsync);
            Attempt(() => _videoHost?.Dispose()); await AttemptAsync(ApplyUpdateAtCloseAsync);
        }
        finally { _ = Dispatcher.BeginInvoke(Close); }
    }
    /// <summary>One step of closing: its failure is logged and the next step runs.</summary>
    private static void Attempt(Action step) { try { step(); } catch (Exception ex) { ErrorLog.Append(AppFiles.ProfileDirectory, ex); } }
    private static async Task AttemptAsync(Func<Task> step) { try { await step(); } catch (Exception ex) { ErrorLog.Append(AppFiles.ProfileDirectory, ex); } }
    private static string TimeLabel(double seconds) { var time = TimeSpan.FromSeconds(Math.Max(0, double.IsFinite(seconds) ? seconds : 0)); return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{(int)time.TotalMinutes}:{time.Seconds:00}"; }
}
