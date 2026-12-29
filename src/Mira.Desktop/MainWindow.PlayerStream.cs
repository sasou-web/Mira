using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// The stream of a title from Jellyfin (<see cref="ServerStreams"/>): the file as it is, or Jellyfin's conversion under the
/// quality chosen (Réglages → Lecture & sous-titres, and ⋮ in the player), with its own tracks when converted; a stream that stops
/// before the end of its title (the connection, never the end) waited for and opened again; the spinner while mpv waits
/// for data. As Mira web (player/stream.js).
/// </summary>
public partial class MainWindow
{
    /// <summary>The connection's speed to Jellyfin, for « Automatique » away from home: measured once an hour.</summary>
    private readonly ConnectionSpeed _speed = new();
    /// <summary>The stream playing from Jellyfin; null for a copy kept on this PC and for the demo.</summary>
    private ServerStream? _stream;
    /// <summary>Its audio and subtitles when Jellyfin converts it.</summary>
    private ConvertedTracks? _converted;
    private readonly StreamRecovery _recovery = new();
    /// <summary>
    /// What a stream opened again starts with: the tracks playing before (by language and name), the text subtitles of a
    /// conversion chosen in the menu (-1: none), and whether the person chose them (then kept for the series).
    /// </summary>
    private TrackMemory? _reopenTracks; private int? _reopenText; private bool _reopenChosen;
    /// <summary>The subtitles showing as a stream is opened again: a file beside the video is found again by itself (<see cref="ShowFileAgain"/>), any other track by language and name.</summary>
    private ShownSubtitles? _reopenShown;
    /// <summary>The stream opened again, its tracks not chosen again yet (<see cref="ChooseStartTracks"/>).</summary>
    private bool _tracksDue;
    /// <summary>The tracks playing, kept while the file plays: mpv forgets them with a file that stops.</summary>
    private (string? Audio, string? Subtitle) _trackIds; private TrackMemory? _playingTracks;
    /// <summary>The series' tracks read when this playback was asked for (PlayAsync): its conversion, mpv's audio order, its start tracks.</summary>
    private TrackMemory? _startTracks;
    /// <summary>The stream opened again after a cut is loading: its failure is the cut going on.</summary>
    private bool _recovering, _recoveryLoad;
    /// <summary>Since when mpv waits for data (paused-for-cache), and whether the spinner says so.</summary>
    private DateTimeOffset? _starvedSince; private bool _buffering;
    /// <summary>Where the stream was opened or moved to: played past it, a wait for data is judged sooner (<see cref="StreamRecovery.Stuck"/>).</summary>
    private double _stallFrom;
    private static readonly TimeSpan BufferingShown = TimeSpan.FromSeconds(1);
    /// <summary>How often Jellyfin is asked again while it does not answer.</summary>
    private static readonly TimeSpan LostRetry = TimeSpan.FromSeconds(3);
    private DispatcherTimer? _statusHide;

    /// <summary>A title from Jellyfin: PlaybackInfo with mpv's profile at the quality chosen, the series' tracks for a conversion.</summary>
    private Task<ServerStream> OpenStreamAsync(JellyfinClient client, MediaItem item, double start, TrackMemory? memory, CancellationToken ct = default) =>
        ServerStreams.OpenAsync(client, _speed, _settings.Quality, item, new StreamWish(start, Memory: memory), _settings.AudioLanguage, ReachableFileAsync, ct);
    private async Task<TrackMemory?> SeriesMemoryAsync(MediaItem item) =>
        _store is { } store && item.SeriesId is { Length: > 0 } series ? await Task.Run(() => TryCache(() => store.TracksOf(series))) : null;

    /// <summary>The stream of the playback starting, once the previous one stopped: nothing opened again yet.</summary>
    private void UseStream(ServerStream? stream)
    {
        _stream = stream; _converted = stream is { Converted: true } ? new(stream) : null;
        _recovery.Reset(); _reopenTracks = null; _reopenShown = null; _reopenText = null; _reopenChosen = false; _tracksDue = false; _recoveryLoad = false; ResetQualityCeiling();
        _trackIds = default; _playingTracks = null; _startTracks = null; _startChosen = _tracksTouched = false;
        // « C » turns back on this title's subtitles, never those of the one before.
        _subtitlesBeforeOff = null; _convertedBeforeOff = null;
    }
    /// <summary>The playback stops: Jellyfin's conversion with it (Jellyfin ends it on « stop » too, but later).</summary>
    private void ForgetStream()
    {
        if (_stream is { Converted: true } converted && _client is { } client) _ = StopEncodingAsync(client, converted.PlaySessionId);
        _stream = null; _converted = null; _recoveryLoad = false; _starvedSince = null; _buffering = _waitSaid = false; ShowPlayerStatus(null);
    }
    private static async Task StopEncodingAsync(JellyfinClient client, string playSessionId)
    {
        try { await client.StopEncodingAsync(playSessionId); }
        catch (Exception ex) when (IsExpected(ex) || ex is ObjectDisposedException) { }
    }

    /// <summary>
    /// The same title on a new stream from Jellyfin, where it is: another quality, another audio track or picture subtitles
    /// of a conversion (<paramref name="audio"/>, <paramref name="burn"/>: Jellyfin's index, -1 for none), the connection
    /// back. Jellyfin is asked again, its conversion may have ended. False when nothing was opened: the same file as it is
    /// (unless <paramref name="always"/>), or the playback gone meanwhile. Throws when Jellyfin cannot be asked.
    /// </summary>
    private async Task<bool> ReopenStreamAsync(int? audio = null, int? burn = null, int? text = null, bool chosen = false, bool always = false, bool? paused = null)
    {
        if (_client is not { } client || _mpv is null || _session.Item is not { } item || _stream is not { } before) return false;
        var generation = _playGeneration; var request = ++_reopenRequest;
        // Opened again before the tracks of the last time were chosen again (cut twice): those, not what mpv took meanwhile.
        var (aid, sid) = _loaded ? (_mpv.Get("aid"), _mpv.Get("sid")) : _trackIds;
        var memory = _tracksDue ? _reopenTracks : _loaded ? PlayingTracks() : _playingTracks;
        var tracks = _tracksDue ? _reloadTracks : (aid, _besideSubtitles.Shown(sid), _besideSubtitles.Shown(_subtitlesBeforeOff));
        var showing = _tracksDue ? _reopenShown : _besideSubtitles.Shown(sid, _converted);
        // A file of text that shows (loaded from this PC, or beside the video): no pictures of the same language drawn in its place.
        var file = showing?.File is not null || showing?.Path is { } shownPath && before.Source.MediaStreams.Any(s => s.IsExternal && s.Path == shownPath && !ServerStreams.Picture(s));
        if (file) burn ??= -1;
        SetPlayerLoading(true);
        var stream = await ServerStreams.OpenAsync(client, _speed, _settings.Quality, item, new StreamWish(_session.Position, audio, burn, memory, _qualityCeiling), _settings.AudioLanguage, ReachableFileAsync);
        // A newer choice asked meanwhile (two qualities in a row on a slow connection): the last one wins, whichever answers
        // first; the first to answer won, and the menu said the other (analysis of 2026-12-17, W2-4).
        if (generation != _playGeneration || !_playing || _mpv is null || request != _reopenRequest || _stream?.PlaySessionId != before.PlaySessionId) return false;
        // Paused or played on while Jellyfin answered: as it is now, not as it was when asked (GPT-L05).
        var keepPaused = paused ?? _mpv.Flag("pause");
        if (!always && !stream.Converted && !before.Converted && stream.Location == before.Location) { EndReopenLoading(); return false; }
        // The way to it closed meanwhile (Mira's Tailscale node signed out, its device gone): thrown before anything here changes.
        if (Uri.TryCreate(stream.Location, UriKind.Absolute, out var url)) _mpv.Network.ForPlayer(url);
        // Where it is now: it played on while Jellyfin answered.
        var position = _loaded ? ReportedPosition(_mpv.Number("time-pos", _session.Position)) : _session.Position;
        // The tracks themselves on the same file; by language and name on another stream (FileLoaded).
        _reloadTracks = !stream.Converted && stream.Location == before.Location ? tracks : null;
        if (_reloadTracks is null) _subtitlesBeforeOff = null;
        _reopenTracks = memory; _reopenText = text; _reopenChosen = chosen; _reopenShown = showing; _tracksDue = true;
        if (before.Converted && before.PlaySessionId != stream.PlaySessionId) _ = StopEncodingAsync(client, before.PlaySessionId);
        _stream = stream; _converted = stream.Converted ? new(stream) : null;
        // One that Jellyfin has, on a conversion: itself, not the first of its language.
        if (text is null && file && showing?.Path is { } beside && _converted is { } fetched && stream.Source.MediaStreams.FirstOrDefault(s => s.IsExternal && s.Path == beside) is { } again && fetched.Path(again.Index) is not null) _reopenText = again.Index;
        _session.Reopened(stream.Source, stream.PlaySessionId, stream.PlayMethod); _session.Position = position;
        if (_fileOpen) _skipEnds++;
        _fileOpen = true; _loaded = false; SeekBar.IsEnabled = false; _wake = WakeState.Reloading;
        _playLocation = stream.Location; _playAuthorization = stream.Authorization;
        // In a group, the others wait for this PC on its new stream, then all go on together (GroupRestarted).
        if (PlayingForGroup) { _groupReadyPending = true; GroupReport("Buffering", position, !keepPaused); }
        _mpv.Load(stream.Location, position, stream.Authorization, keepPaused);
        return true;
    }
    /// <summary>The last <see cref="ReopenStreamAsync"/> asked: only its answer opens the stream.</summary>
    private int _reopenRequest;
    /// <summary>Nothing opened again: the spinner goes, unless the video waits for data.</summary>
    private void EndReopenLoading() { if (_loaded && !_buffering) SetPlayerLoading(false); }
    /// <summary>The tracks playing, as a series keeps them.</summary>
    private TrackMemory? CurrentTracks()
    {
        if (_mpv is null) return null;
        var sid = _mpv.Get("sid");
        return _converted is { } converted ? converted.Remember(sid) : SeriesTracks.Remember(_mpv.Get("track-list"), _mpv.Get("aid"), sid);
    }
    /// <summary>The same for this title opened again (<see cref="ConvertedTracks.Playing"/>).</summary>
    private TrackMemory? PlayingTracks() => _mpv is { } mpv && _converted is { } converted ? converted.Playing(mpv.Get("sid")) : CurrentTracks();
    /// <summary>Each tick: the tracks playing, read again only when mpv's choice changes.</summary>
    private void KeepTracks()
    {
        if (_mpv is null) return;
        var ids = (_mpv.Get("aid"), _mpv.Get("sid"));
        if (ids == _trackIds) { if (_keptDue) ApplyKeptSync(); return; }
        _trackIds = ids; _playingTracks = PlayingTracks();
        // The subtitles timed as « Sync the season » kept them (MainWindow.PlayerSubtitleSync.cs).
        ApplyKeptSync();
    }

    /// <summary>
    /// A stream from Jellyfin that stopped while it played, before the end of its title (mpv calls a broken connection the
    /// end of the file), or the stream opened again after it that could not load: never the end of the title.
    /// </summary>
    private bool StreamCut() => _stream is not null && IsStream(_playLocation)
        && (_loaded && StreamRecovery.CutShort(_session.Position, _session.Duration) || _recoveryLoad);
    /// <summary>
    /// A cut stream (<see cref="StreamRecovery"/>): Jellyfin silent, waited for, as said under the spinner; answering, the
    /// stream is opened again where it was; stopped again before it played on, « Lecture impossible » with « Réessayer ».
    /// </summary>
    private async Task RecoverStreamAsync(int generation)
    {
        if (_recovering) return;
        _recovering = true;
        try
        {
            _loaded = false; _recoveryLoad = false; _session.Failure = null; SeekBar.IsEnabled = false; SetPlayerLoading(true);
            // Back after Jellyfin was silent: a new start, not a stream that failed again.
            var waited = false; var refused = 0;
            while (generation == _playGeneration && _playing && !_closing)
            {
                var up = _client is { } client && await AnswersAsync(client);
                if (generation != _playGeneration || !_playing || _closing) return;
                var step = up && waited ? RecoveryStep.Reopen : _recovery.Step(up);
                if (step == RecoveryStep.Fail) { await GiveUpStreamAsync(); return; }
                if (step == RecoveryStep.Wait) { waited = true; refused = 0; _wake = WakeState.Waiting; ShowPlayerStatus(StreamRecovery.LostText); await Task.Delay(LostRetry); continue; }
                if (!waited) _recovery.Reopening(_session.Position);
                try
                {
                    if (await ReopenStreamAsync(always: true)) _recoveryLoad = true;
                    return;
                }
                catch (Exception ex) when (IsExpected(ex))
                {
                    // Jellyfin answers but will not give the stream: after a few tries, the title cannot play from here. Starting
                    // (its ping answers first), it is waited for.
                    if ((refused = StreamRecovery.Refusals(refused, up, ex)) >= StreamRecovery.RefusedLimit) { await GiveUpStreamAsync(); return; }
                    waited = true; _wake = WakeState.Waiting; ShowPlayerStatus(StreamRecovery.LostText); await Task.Delay(LostRetry);
                }
            }
        }
        finally { _recovering = false; }
    }
    private async Task<bool> AnswersAsync(JellyfinClient client)
    {
        try { return await client.PingAsync(); }
        catch (Exception ex) when (IsExpected(ex) || ex is ObjectDisposedException) { return false; }
    }
    /// <summary>Opened again and stopped again at once: the title cannot play from here; « Réessayer » picks it up where it was.</summary>
    private async Task GiveUpStreamAsync()
    {
        var item = _session.Item; var mini = _miniPlayer;
        await RememberCurrentPlaybackAsync();
        await StopPlaybackAsync();
        PlaybackFailed(StreamRecovery.StuckText, item, mini, RetryText, item is null ? null : () => PlayAsync(item, mini));
    }

    /// <summary>
    /// mpv waiting for data (a slow connection, a seek far ahead): the spinner after a second, as at the opening; a title still
    /// arriving whose next minutes aren't here yet, and why it waits.
    /// </summary>
    private void ShowBuffering()
    {
        if (_mpv is null) return;
        _starvedSince = _mpv.Flag("paused-for-cache") ? _starvedSince ?? DateTimeOffset.UtcNow : null;
        var buffering = _starvedSince is { } since && DateTimeOffset.UtcNow - since > BufferingShown;
        if (buffering == _buffering) return;
        _buffering = buffering; SetPlayerLoading(buffering);
        if (buffering && LivePlaying is { } live && Core.TorLink.WatchNow.Waiting(live.State, _session.Position, _session.Duration) is { } why) { ShowPlayerStatus(why); _waitSaid = true; }
        else if (_waitSaid) { _waitSaid = false; ShowPlayerStatus(null); }
    }
    private bool _waitSaid;
    /// <summary>
    /// mpv waiting for data too long on a stream from Jellyfin: it may never end the file (Jellyfin gone with its PC, a
    /// connection that hangs), so the cut is handled as one: Jellyfin silent, waited for; answering, opened again once.
    /// Its old file's end, if it comes, is then not the end of the title (waiting).
    /// </summary>
    private void WatchStall()
    {
        if (_starvedSince is not { } since || _recovering || _wake != WakeState.None || _asleep || _stream is null || !IsStream(_playLocation)) return;
        if (!StreamRecovery.Stuck(DateTimeOffset.UtcNow - since, moved: _session.Position > _stallFrom + 1)) return;
        _starvedSince = null; _wake = WakeState.Waiting;
        _ = RecoverStreamAsync(_playGeneration);
    }
    /// <summary>A line under the spinner, why the video waits; null hides it, and <paramref name="seconds"/> after that long.</summary>
    private void ShowPlayerStatus(string? text, double seconds = 0)
    {
        _statusHide?.Stop(); ClearStatusAction();
        if (text is null) { PlayerStatus.Visibility = Visibility.Collapsed; return; }
        PlayerStatusText.Text = text;
        if (PlayerStatus.Visibility != Visibility.Visible) Motion.Reveal(PlayerStatus, 200, 6);
        if (seconds <= 0) return;
        if (_statusHide is null) { _statusHide = new DispatcherTimer(); _statusHide.Tick += (_, _) => ShowPlayerStatus(null); }
        _statusHide.Interval = TimeSpan.FromSeconds(seconds); _statusHide.Start();
    }

    /// <summary>« Qualité » in ⋮: the choices of Réglages, and what Jellyfin sends now.</summary>
    private void BuildQualityChoices()
    {
        QualityList.Children.Clear();
        QualitySection.Visibility = _stream is null ? Visibility.Collapsed : Visibility.Visible;
        if (_stream is not { } stream) return;
        var current = StreamQuality.Known(_settings.Quality);
        foreach (var (key, label, chip, details) in StreamQuality.Choices)
        {
            // Numbers alone in the slider: « Mb/s » is said once, beside its title.
            var choice = new ChoiceButton { Style = (Style)FindResource("PlayerSpeedChoice"), GroupName = "quality", Content = chip.Replace(" Mb/s", "", StringComparison.Ordinal), Tag = key, ToolTip = $"{label} · {details}", IsChecked = key == current };
            System.Windows.Automation.AutomationProperties.SetName(choice, L("Qualité ", "Quality ") + label);
            choice.Checked += (_, _) => { if (!_menuBuilding) _ = ChooseQualityAsync(key); };
            QualityList.Children.Add(choice);
        }
        QualityStatus.Text = StreamQuality.Describe(stream);
    }
    /// <summary>Another quality, kept in the settings: the title goes on from where it is on the stream it gives.</summary>
    private async Task ChooseQualityAsync(string quality)
    {
        if (StreamQuality.Known(_settings.Quality) == quality) return;
        _settings.Quality = quality; TrySaveSettings(); ShowPlayerControls(); ResetQualityCeiling();
        // A stream already being opened again (the connection back) takes the new quality.
        if (_recovering) return;
        try { await ReopenStreamAsync(); }
        catch (Exception ex) when (IsExpected(ex)) { EndReopenLoading(); ShowPlayerStatus(Friendly(ex), 6); }
        if (PlayerOptionsPopup.IsOpen && MoreMenu.Visibility == Visibility.Visible && _stream is { } stream) QualityStatus.Text = StreamQuality.Describe(stream);
    }

    /// <summary>
    /// The audio and subtitles of a conversion, from the source: another audio track or picture subtitles open another
    /// conversion; text subtitles show at once, fetched beside it; files of the person's (« Charger un fichier… ») stay mpv's.
    /// </summary>
    private void BuildConvertedTrackMenu(ConvertedTracks converted)
    {
        if (_mpv is null) return;
        var stream = converted.Stream; var sid = _mpv.Get("sid"); var shown = converted.Shown(sid);
        foreach (var track in converted.Audio)
        {
            var index = ConvertedTracks.Index(track);
            AudioTrackList.Children.Add(MenuChoice("audio", track.Label, track.Details, index == stream.Audio, () => _ = ChooseConvertedAsync(audio: index)));
        }
        if (AudioTrackList.Children.Count == 0) AudioTrackList.Children.Add(new TextBlock { Text = L("Aucune piste audio", "No audio track"), Foreground = Palette.Get("Faint"), FontSize = 13, Margin = new Thickness(10, 8, 10, 8) });
        SubtitleTrackList.Children.Add(MenuChoice("subtitles", L("Désactivés", "Off"), "", shown is null && !converted.ShowsOther(sid), () => _ = ChooseConvertedAsync(text: -1)));
        foreach (var track in converted.Subtitles)
        {
            var index = ConvertedTracks.Index(track); var picture = converted.IsPicture(index);
            // Text that Jellyfin serves from another address: never fetched with the token.
            if (!picture && converted.Path(index) is null) continue;
            var details = picture ? string.Join(" · ", new[] { track.Details, L("incrustés par Jellyfin", "burned in by Jellyfin") }.Where(x => x.Length > 0)) : track.Details;
            var file = stream.Source.MediaStreams.FirstOrDefault(s => s.Index == index) is { IsExternal: true } beside ? beside.Path : null;
            SubtitleTrackList.Children.Add(SubtitleChoice(track, details, index == shown, file, () => _ = ChooseConvertedAsync(text: picture ? null : index, burn: picture ? index : null)));
        }
        foreach (var track in _mpv.Tracks().Where(t => t.Type == "sub" && !converted.Fetched(t.Id)))
            SubtitleTrackList.Children.Add(SubtitleChoice(track, track.Details, track.Id == sid, _besideSubtitles.Of(track.Id), () => ChooseTrack("sid", track.Id)));
    }
    /// <summary>A track of a conversion chosen: text subtitles at once; another audio track or pictures, another conversion from where it is.</summary>
    private async Task ChooseConvertedAsync(int? audio = null, int? text = null, int? burn = null)
    {
        if (_converted is not { } converted || _mpv is null || _recovering || !_loaded) return;
        var stream = converted.Stream; ShowPlayerControls();
        if (audio is null && burn is null && stream.Burned is null) { ShowConvertedText(text is >= 0 ? text : null, remember: true); return; }
        // None for a file loaded from this PC: it shows again by itself.
        var sid = _mpv.Get("sid"); int? shownText = converted.Shown(sid) is { } shown && !converted.IsPicture(shown) ? shown : _besideSubtitles.Shown(sid).File is null ? -1 : null;
        // The menu would show the tracks of the conversion that ends.
        PlayerOptionsPopup.IsOpen = false;
        try { await ReopenStreamAsync(audio: audio ?? stream.Audio, burn: burn ?? (audio is not null ? stream.Burned ?? -1 : -1), text: burn is not null ? -1 : text ?? shownText, chosen: true, always: true); }
        catch (Exception ex) when (IsExpected(ex)) { EndReopenLoading(); ShowPlayerStatus(Friendly(ex), 6); }
    }
    /// <summary>Text subtitles of a conversion (Jellyfin's index; null: none), fetched beside it the first time they show.</summary>
    /// <param name="remember">Kept for the next episodes (<see cref="RememberTracks"/>), once shown.</param>
    private void ShowConvertedText(int? index, bool remember = false)
    {
        if (_mpv is null || _converted is not { } converted) return;
        _textChosen = index;
        if (index is not { } chosen) { _mpv.Set("sid", "no"); if (remember) RememberTracks(); return; }
        if (converted.MpvId(chosen) is { } id) { _mpv.Set("sid", id); if (remember) RememberTracks(); return; }
        if (_client is null || converted.Path(chosen) is not { } path || converted.Stream.Source.MediaStreams.FirstOrDefault(s => s.Index == chosen) is not { } track) return;
        if (_textFetching.Add((converted, chosen))) _ = AddConvertedTextAsync(converted, chosen, _client.ServerUri(path).AbsoluteUri, track, remember);
    }
    /// <summary>
    /// On a stream opened again, the file beside the video that showed (<see cref="_reopenShown"/>): one loaded from this PC
    /// went without a word after sleep, a cut or another quality. False when none did, or it is no longer there.
    /// </summary>
    private bool ShowFileAgain()
    {
        if (_mpv is null || _reopenShown is not { } shown || (shown.File ?? shown.Path) is null || _besideSubtitles.Again(_mpv.Get("track-list"), shown, null) is not { } id) return false;
        _textChosen = null; _mpv.Set("sid", id);
        return true;
    }
    /// <summary>The conversion's text subtitles last chosen (null: none, or a file of the person's), and those on their way from Jellyfin.</summary>
    private int? _textChosen;
    private readonly HashSet<(ConvertedTracks, int)> _textFetching = [];
    /// <summary>
    /// A conversion's text subtitles fetched from Jellyfin, which extracts them from the file first (seconds for an episode,
    /// minutes for a large film): the window never waits for them, they show once they arrive.
    /// </summary>
    private async Task AddConvertedTextAsync(ConvertedTracks converted, int chosen, string url, MediaStream track, bool remember)
    {
        if (_mpv is not { } mpv) return;
        var generation = _playGeneration; bool added;
        // « auto »: shown below, and only if they are still the ones chosen (none, other subtitles or a file loaded meanwhile stand).
        try { added = await mpv.CommandAsync("sub-add", url, "auto", track.AddedTitle, track.Language ?? ""); }
        finally { _textFetching.Remove((converted, chosen)); }
        if (!added || generation != _playGeneration || _mpv is null || _converted is not { } now || now.Stream.PlaySessionId != converted.Stream.PlaySessionId) return;
        // Under the number they have now: a file kept beside the title meanwhile moves them all (RenumberTracks).
        if (BesideSubtitles.IndexNow(converted.Stream.Source.MediaStreams, now.Stream.Source.MediaStreams, chosen) is not { } index || ConvertedTracks.IdOf(_mpv.Get("track-list"), url) is not { } id) return;
        now.Added(index, id);
        if (_textChosen != index) return;
        if (_mpv.Get("sid") != id) _mpv.Set("sid", id);
        if (remember) RememberTracks();
    }
}
