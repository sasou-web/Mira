using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Mira.Core;
using Mira.Mac.Playback;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// The stream of a title from Jellyfin, as on Windows (MainWindow.PlayerStream.cs): the file as it is, or Jellyfin's
/// conversion under « Qualité » (Réglages, and the player's menu), with its own tracks when converted; a stream that stops
/// before the end of its title (the connection, never the end) waited for and opened again; the spinner while mpv waits
/// for data.
/// </summary>
public sealed partial class PlayerPage
{
    /// <summary>The stream playing from Jellyfin, and its audio and subtitles when Jellyfin converts it.</summary>
    private ServerStream? _stream;
    private ConvertedTracks? _converted;
    private readonly StreamRecovery _recovery = new();
    /// <summary>
    /// What a stream opened again starts with: the tracks playing before (the same on the same file, else by language and
    /// name), the text subtitles of a conversion chosen in the menu (-1: none), and whether the person chose them.
    /// </summary>
    private (string? Audio, ShownSubtitles Subtitles, ShownSubtitles BeforeOff)? _reloadTracks;
    private TrackMemory? _reopenTracks; private int? _reopenText; private bool _reopenChosen;
    /// <summary>The subtitles showing as a stream is opened again: a file beside the video is found again by itself, never another of its language.</summary>
    private ShownSubtitles? _reopenShown;
    /// <summary>The stream opened again, its tracks not chosen again yet (<see cref="ChooseStartTracksAsync"/>).</summary>
    private bool _tracksDue;
    /// <summary>The tracks playing, kept while the file plays: mpv forgets them with a file that stops.</summary>
    private (string? Audio, string? Subtitle) _trackIds; private TrackMemory? _playingTracks;
    /// <summary>The series' tracks read when this playback was asked for (StartAsync): its conversion, mpv's audio order, its start tracks.</summary>
    private TrackMemory? _startTracks;
    /// <summary>A file given to mpv whose end is still to come; the ends of files replaced by their reopening are skipped.</summary>
    private bool _fileOpen;
    private int _skipEnds;
    /// <summary>A stream opened again is loading; after a cut, its failure is the cut going on.</summary>
    private bool _reloading, _recovering, _recoveryLoad;
    /// <summary>Since when mpv waits for data (paused-for-cache), and whether the spinner says so.</summary>
    private DateTimeOffset? _starvedSince; private bool _buffering;
    /// <summary>Where the stream was opened or moved to: played past it, a wait for data is judged sooner (<see cref="StreamRecovery.Stuck"/>).</summary>
    private double _stallFrom;
    private static readonly TimeSpan BufferingShown = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LostRetry = TimeSpan.FromSeconds(3);
    private readonly TextBlock _statusText = new() { FontSize = 13, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 460 };
    private Squircle? _status;
    private DispatcherTimer? _statusHide;

    /// <summary>Under the spinner: why the video waits.</summary>
    private Squircle StatusPill()
    {
        AutomationProperties.SetLiveSetting(_statusText, AutomationLiveSetting.Polite);
        return _status = new Squircle
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(40, 132, 40, 0),
            Padding = new Thickness(16, 9), CornerRadius = new CornerRadius(18), Background = Ui.Brush("#E0161616"), BorderBrush = Ui.Brush("#30FFFFFF"), BorderThickness = new Thickness(1),
            IsHitTestVisible = false, IsVisible = false, Child = Ui.Row(12, _statusText, _statusAction),
            Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(200) }]
        };
    }
    /// <summary>A line under the spinner; null hides it, and <paramref name="seconds"/> after that long.</summary>
    private void ShowStatus(string? text, double seconds = 0)
    {
        _statusHide?.Stop();
        if (_status is null) return;
        // Any line but « Sync automatically »'s: no button, and clicks go through it.
        _statusRun = null; _statusAction.IsVisible = false; _status.IsHitTestVisible = false;
        if (text is null) { _status.IsVisible = false; return; }
        _statusText.Text = text; _status.IsVisible = true;
        if (seconds <= 0) return;
        if (_statusHide is null) { _statusHide = new DispatcherTimer(); _statusHide.Tick += (_, _) => ShowStatus(null); }
        _statusHide.Interval = TimeSpan.FromSeconds(seconds); _statusHide.Start();
    }

    private static Task<bool> FileHere(string path) => Task.FromResult(File.Exists(path));
    private static async Task<TrackMemory?> SeriesMemoryAsync(Session session, MediaItem item) =>
        item.SeriesId is { Length: > 0 } series ? await Task.Run(() => Errors.TryCache(() => session.Store.TracksOf(series))) : null;
    /// <summary>The stream of the playback starting: nothing opened again yet.</summary>
    private void UseStream(ServerStream stream)
    {
        _stream = stream; _converted = stream.Converted ? new(stream) : null;
        _recovery.Reset(); _reloadTracks = null; _reopenTracks = null; _reopenText = null; _reopenChosen = false; _tracksDue = false; ResetQualityCeiling();
        _trackIds = default; _playingTracks = null; _startTracks = null; _fileOpen = false; _skipEnds = 0; _reloading = false; _recoveryLoad = false;
        // « C » turns back on this title's subtitles, never those of the one before.
        _subtitlesBeforeOff = null; _convertedBeforeOff = null; _ownSubtitles.Clear(); _ownShown = _ownBeforeOff = null; _startChosen = _tracksTouched = false;
        Awake();
    }
    /// <summary>The playback stops: Jellyfin's conversion with it (Jellyfin ends it on « stop » too, but later).</summary>
    private void ForgetStream()
    {
        if (_stream is { Converted: true } converted && _shell.Session is { } session) _ = StopEncodingAsync(session.Client, converted.PlaySessionId);
        _stream = null; _converted = null; _skipEnds = 0; _fileOpen = false; _reloading = false; _recoveryLoad = false;
        _starvedSince = null; _buffering = _waitSaid = false; ShowStatus(null);
    }
    private static async Task StopEncodingAsync(JellyfinClient client, string playSessionId)
    {
        try { await client.StopEncodingAsync(playSessionId); }
        catch (Exception ex) when (Errors.Expected(ex) || ex is ObjectDisposedException) { }
    }

    /// <summary>
    /// The same title on a new stream from Jellyfin, where it is: another quality, another audio track or picture subtitles
    /// of a conversion (Jellyfin's index, -1 for none), the connection back. False when nothing was opened: the same file as
    /// it is (unless <paramref name="always"/>), or the playback gone meanwhile; <paramref name="paused"/> after sleeping,
    /// else as it was. Throws when Jellyfin cannot be asked.
    /// </summary>
    private async Task<bool> ReopenStreamAsync(int? audio = null, int? burn = null, int? text = null, bool chosen = false, bool always = false, bool? paused = null)
    {
        if (_shell.Session is not { } session || _mpv is null || _session.Item is not { } item || _stream is not { } before) return false;
        var generation = _generation; var request = ++_reopenRequest;
        // Opened again before the tracks of the last time were chosen again (cut twice): those, not what mpv took meanwhile.
        var (aid, sid) = _loaded ? (_mpv.Get("aid"), _mpv.Get("sid")) : _trackIds;
        var memory = _tracksDue ? _reopenTracks : _loaded ? PlayingTracks() : _playingTracks;
        var tracks = _tracksDue ? _reloadTracks : (aid, _besideSubtitles.Shown(sid), _besideSubtitles.Shown(_subtitlesBeforeOff));
        var showing = _tracksDue ? _reopenShown : _besideSubtitles.Shown(sid, _converted);
        // A file of text that shows (loaded from this Mac, or beside the video): no pictures of the same language drawn in its place, as on Windows.
        if ((_tracksDue ? _ownShown : OwnSubtitle(_mpv, sid)) is not null
            || showing?.Path is { } shownPath && before.Source.MediaStreams.Any(s => s.IsExternal && s.Path == shownPath && !ServerStreams.Picture(s))) burn ??= -1;
        _spinner.IsVisible = true;
        var stream = await ServerStreams.OpenAsync(session.Client, _shell.Speed, _shell.Settings.Quality, item, new StreamWish(_session.Position, audio, burn, memory, _qualityCeiling), _shell.Settings.AudioLanguage, FileHere);
        // A newer choice asked meanwhile (two qualities in a row on a slow connection): the last one wins, whichever answers
        // first; the first to answer won, and the menu said the other (analysis of 2026-12-17, W2-4).
        if (generation != _generation || _stopped || _mpv is null || request != _reopenRequest || _stream?.PlaySessionId != before.PlaySessionId) return false;
        // Paused or played on while Jellyfin answered: as it is now, not as it was when asked (GPT-L05).
        var keepPaused = paused ?? _mpv.Flag("pause");
        if (!always && !stream.Converted && !before.Converted && stream.Location == before.Location) { EndReopenLoading(); return false; }
        // The way to it closed meanwhile (Mira's Tailscale node signed out, its device gone): thrown before anything here changes.
        if (Uri.TryCreate(stream.Location, UriKind.Absolute, out var url)) _mpv.Network.ForPlayer(url);
        // Where it is now: it played on while Jellyfin answered.
        var position = _loaded ? Reported(_mpv.Number("time-pos", _session.Position)) : _session.Position;
        // The tracks themselves on the same file; by language and name on another stream (ChooseStartTracksAsync).
        _reloadTracks = !stream.Converted && stream.Location == before.Location ? tracks : null;
        // A file loaded from this Mac is in neither stream: given to the player again once it is open (AddOwnSubtitles).
        if (!_tracksDue) (_ownShown, _ownBeforeOff) = (OwnSubtitle(_mpv, sid), OwnSubtitle(_mpv, _subtitlesBeforeOff));
        if (chosen && (burn ?? text) is not null) _ownShown = null;
        if (_reloadTracks is null) _subtitlesBeforeOff = null;
        _reopenTracks = memory; _reopenText = text; _reopenChosen = chosen; _reopenShown = showing; _tracksDue = true;
        if (before.Converted && before.PlaySessionId != stream.PlaySessionId) _ = StopEncodingAsync(session.Client, before.PlaySessionId);
        _stream = stream; _converted = stream.Converted ? new(stream) : null;
        _session.Reopened(stream.Source, stream.PlaySessionId, stream.PlayMethod); _session.Position = position;
        if (_fileOpen) _skipEnds++;
        _fileOpen = true; _loaded = false; _reloading = true; _waking = false;
        // In a group, the others wait for this Mac on its new stream, then all go on together (GroupRestarted).
        ReopenedForGroup(position, !keepPaused);
        _mpv.Load(stream.Location, position, stream.Authorization, keepPaused);
        return true;
    }
    /// <summary>The last <see cref="ReopenStreamAsync"/> asked: only its answer opens the stream.</summary>
    private int _reopenRequest;
    /// <summary>Nothing opened again: the spinner goes, unless the video waits for data.</summary>
    private void EndReopenLoading() { if (_loaded && !_buffering) _spinner.IsVisible = false; }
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
    private void KeepTracks(MpvPlayer mpv)
    {
        var ids = (mpv.Get("aid"), mpv.Get("sid"));
        if (ids == _trackIds) { if (_keptDue) ApplyKeptSync(mpv); return; }
        _trackIds = ids; _playingTracks = PlayingTracks();
        // The subtitles timed as « Sync the season » kept them (PlayerPage.SubtitleSync.cs).
        ApplyKeptSync(mpv);
    }
    /// <summary>The external subtitles given to mpv that Jellyfin marks as forced (mpv cannot tell from their address).</summary>
    private readonly List<string> _forcedFiles = [];
    /// <summary>
    /// The tracks a file starts with: the series' or the settings' languages (<see cref="StartSubtitles"/>, Jellyfin's
    /// external subtitles included); opened again, those playing before, or those chosen in a conversion's menu, then kept
    /// for the series.
    /// </summary>
    private async Task ChooseStartTracksAsync(Session session, bool reopened, int generation)
    {
        if (_session.Item is not { } item) return;
        if (_converted is { } converted)
        {
            var memory = reopened ? _reopenTracks : _startTracks ?? await SeriesMemoryAsync(session, item);
            if (generation != _generation || !ReferenceEquals(converted, _converted)) return;
            ShowConvertedText(reopened && _ownShown is not null ? null : reopened && _reopenText is { } chosen ? chosen >= 0 ? chosen : null : converted.StartText(memory, _shell.Settings.SubtitleLanguage));
        }
        else if (reopened && _reloadTracks is var (audioBefore, subtitles, beforeOff) && _mpv is not null)
        {
            // The subtitle files have other numbers in mpv each time (BesideSubtitles.Again), those « C » turns back on too.
            var list = _mpv.Get("track-list");
            if (!string.IsNullOrEmpty(audioBefore)) _mpv.Set("aid", audioBefore);
            if (_besideSubtitles.Again(list, subtitles, _reopenTracks) is { } again) _mpv.Set("sid", again);
            _subtitlesBeforeOff = _besideSubtitles.Again(list, beforeOff, null);
        }
        // « Watch now » reads them here (StartLiveAsync reads none).
        else if ((reopened ? _reopenTracks : _startTracks ?? await SeriesMemoryAsync(session, item)) is { } tracks && generation == _generation && _mpv is not null)
        {
            // The audio and subtitles last chosen in this series, where this episode has them; only a change: mpv opened
            // the file in the series' audio already (alang), and a track set again restarts its decoder.
            var (audio, subtitle) = SeriesTracks.Choose(_mpv.Get("track-list"), tracks);
            if (audio is not null && audio != _mpv.Get("aid")) _mpv.Set("aid", audio);
            if (subtitle is not null && subtitle != _mpv.Get("sid")) _mpv.Set("sid", subtitle);
            // The settings' languages only where none of this file's matches the series' (as on Windows): its choice, « no »
            // included, already set by mpv, was replaced by them (analysis of 2026-12-17, GPT-L05).
            else if (subtitle is null && !reopened) _mpv.ChooseStartSubtitles(_shell.Settings.SubtitleLanguage, _forcedFiles);
        }
        else if (!reopened && generation == _generation) _mpv?.ChooseStartSubtitles(_shell.Settings.SubtitleLanguage, _forcedFiles);
        if (generation != _generation) return;
        if (reopened)
        {
            // On another stream, a file beside the video by its path (the same file again found its own above).
            if (_converted is null && _reloadTracks is null && _mpv is { } mpv && _reopenShown is { Path: not null } shown && _besideSubtitles.Again(mpv.Get("track-list"), shown, null) is { } file) mpv.Set("sid", file);
            AddOwnSubtitles(item);
        }
        if (reopened && _reopenChosen) RememberTracks();
        _reloadTracks = null; _reopenText = null; _reopenChosen = false; _tracksDue = false; _startChosen = true;
    }
    /// <summary>The tracks playing, kept for the next episodes of this series (<see cref="SeriesTracks"/>).</summary>
    private void RememberTracks()
    {
        _tracksTouched = true;
        if (_session.Item?.SeriesId is not { Length: > 0 } series || _shell.Session is not { } session || CurrentTracks() is not { } tracks) return;
        _ = Task.Run(() => Errors.TryCache(() => session.Store.RememberTracks(series, tracks)));
        _shell.ChoicesChanged();
    }

    /// <summary>What plays comes from Jellyfin over the network: not a file of this Mac (a copy kept, Jellyfin on this Mac).</summary>
    /// <summary>A stream from Jellyfin (never a « Watch now », which waits for its pieces and is opened again by the window).</summary>
    private bool Streaming => Live is null && _stream is { } stream && Uri.TryCreate(stream.Location, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
    /// <summary>A stream from Jellyfin that stopped while it played, before the end of its title, or one opened again after it that could not load.</summary>
    private bool StreamCut() => Streaming && (_loaded && StreamRecovery.CutShort(_session.Position, _session.Duration) || _recoveryLoad);
    /// <summary>
    /// A cut stream (<see cref="StreamRecovery"/>): Jellyfin silent, waited for, as said under the spinner; answering, the
    /// stream is opened again where it was; stopped again before it played on, the player closes and says so, with « Réessayer ».
    /// </summary>
    private async Task RecoverStreamAsync(int generation)
    {
        if (_recovering) return;
        _recovering = true;
        try
        {
            _loaded = false; _recoveryLoad = false; _session.Failure = null; _spinner.IsVisible = true;
            // Back after Jellyfin was silent: a new start, not a stream that failed again.
            var waited = false; var refused = 0;
            while (generation == _generation && !_stopped)
            {
                var up = _shell.Session is { } session && await AnswersAsync(session.Client);
                if (generation != _generation || _stopped) return;
                var step = up && waited ? RecoveryStep.Reopen : _recovery.Step(up);
                if (step == RecoveryStep.Fail) { await GiveUpStreamAsync(); return; }
                if (step == RecoveryStep.Wait) { waited = true; refused = 0; ShowStatus(StreamRecovery.LostText); await Task.Delay(LostRetry); continue; }
                if (!waited) _recovery.Reopening(_session.Position);
                try
                {
                    if (await ReopenStreamAsync(always: true)) _recoveryLoad = true;
                    return;
                }
                catch (Exception ex) when (Errors.Expected(ex))
                {
                    // Jellyfin answers but will not give the stream: after a few tries, the title cannot play from here. Starting
                    // (its ping answers first), it is waited for.
                    if ((refused = StreamRecovery.Refusals(refused, up, ex)) >= StreamRecovery.RefusedLimit) { await GiveUpStreamAsync(); return; }
                    waited = true; ShowStatus(StreamRecovery.LostText); await Task.Delay(LostRetry);
                }
            }
        }
        finally { _recovering = false; }
    }
    private long? _missingSince;
    /// <summary>
    /// Jellyfin gone in the middle of a film (its PC switched off, nobody in front of the Mac): the display is macOS's again
    /// after a few minutes of waiting, or it stayed on all night. Not at once: nobody touched the Mac since the film began,
    /// macOS could turn the display off during a cut of a few seconds.
    /// </summary>
    private void LetScreenSleep()
    {
        if (_loaded || _stopped) { _missingSince = null; return; }
        _missingSince ??= Environment.TickCount64;
        if (Environment.TickCount64 - _missingSince > ScreenKeptFor.TotalMilliseconds) SleepGuard.Set(false);
    }
    internal static TimeSpan ScreenKeptFor { get; set; } = TimeSpan.FromMinutes(5);
    internal void CutForCheck() => _ = RecoverStreamAsync(_generation);
    private static async Task<bool> AnswersAsync(JellyfinClient client)
    {
        try { return await client.PingAsync(); }
        catch (Exception ex) when (Errors.Expected(ex) || ex is ObjectDisposedException) { return false; }
    }
    private Task GiveUpStreamAsync() => FailAsync(StreamRecovery.StuckText, _session.Item);

    /// <summary>
    /// mpv waiting for data (a slow connection, a seek far ahead): the spinner after a second, as at the opening; a title still
    /// arriving whose next minutes aren't here yet, and why it waits.
    /// </summary>
    private void ShowBuffering(MpvPlayer mpv)
    {
        _starvedSince = mpv.Flag("paused-for-cache") ? _starvedSince ?? DateTimeOffset.UtcNow : null;
        var buffering = _starvedSince is { } since && DateTimeOffset.UtcNow - since > BufferingShown;
        if (buffering == _buffering) return;
        _buffering = buffering; _spinner.IsVisible = buffering;
        if (buffering && Live is not null && Core.TorLink.WatchNow.Waiting(_liveState, _session.Position, _session.Duration) is { } why) { ShowStatus(why); _waitSaid = true; }
        else if (_waitSaid) { _waitSaid = false; ShowStatus(null); }
    }
    private bool _waitSaid;
    /// <summary>
    /// mpv waiting for data too long on a stream from Jellyfin, as on Windows: it may never end the file (Jellyfin gone
    /// with its PC, a connection that hangs, a Wi-Fi left for another), so the cut is handled as one: Jellyfin silent,
    /// waited for; answering, opened again where it was, once; stuck again at once, « Lecture impossible ». Its old file's
    /// end, if it comes, is then not the end of the title (EndedAsync).
    /// </summary>
    private void WatchStall()
    {
        if (_starvedSince is not { } since || _recovering || _reloading || _waking || _asleep || !Streaming) return;
        if (!StreamRecovery.Stuck(DateTimeOffset.UtcNow - since, moved: _session.Position > _stallFrom + 1)) return;
        _starvedSince = null;
        _ = RecoverStreamAsync(_generation);
    }

    /// <summary>« Qualité » in ⋮: the choices of Réglages as chips, four to a row as on Windows, and what Jellyfin sends now.</summary>
    private IEnumerable<Control> QualityChoices(ServerStream stream)
    {
        var current = StreamQuality.Known(_shell.Settings.Quality);
        // « Mb/s » is said once, beside « Quality »: each cell keeps its number (« 20 », « 1.5 »).
        yield return Chips(StreamQuality.Choices.Select(x => (x.Short.Replace(" Mb/s", "", StringComparison.Ordinal), $"{x.Label} · {x.Details}", x.Key == current, (Action)(() => _ = ChooseQualityAsync(x.Key)))), 0, "quality");
        yield return MenuNote(StreamQuality.Describe(stream));
    }
    /// <summary>Another quality, kept in the settings: the title goes on from where it is on the stream it gives.</summary>
    private async Task ChooseQualityAsync(string quality)
    {
        if (StreamQuality.Known(_shell.Settings.Quality) == quality) return;
        _shell.Settings.Quality = quality; ResetQualityCeiling();
        _shell.Profile.SaveSettings(_shell.Settings);
        ShowControls();
        // A stream already being opened again (the connection back) takes the new quality.
        if (_recovering) return;
        try { await ReopenStreamAsync(); }
        catch (Exception ex) when (Errors.Expected(ex)) { EndReopenLoading(); ShowStatus(Errors.Friendly(ex), 6); }
        RefreshMenus();
    }

    /// <summary>
    /// The audio and subtitles of a conversion, from the source: another audio track or picture subtitles open another
    /// conversion; text subtitles show at once, fetched beside it; files of the person's (« Charger un fichier… ») stay mpv's.
    /// </summary>
    private Control ConvertedTracksMenu(ConvertedTracks converted)
    {
        var stream = converted.Stream; var sid = _mpv?.Get("sid"); var shown = converted.Shown(sid);
        var audio = TrackColumn("Audio");
        foreach (var track in converted.Audio)
        {
            var index = ConvertedTracks.Index(track);
            audio.Children.Add(Entry(track.Label, track.Details, index == stream.Audio, () => _ = ChooseConvertedAsync(audio: index)));
        }
        var subtitles = SubtitleColumn();
        subtitles.Children.Add(Entry(L("Désactivés", "Off"), null, shown is null && !converted.ShowsOther(sid), () => _ = ChooseConvertedAsync(text: -1)));
        foreach (var track in converted.Subtitles)
        {
            var index = ConvertedTracks.Index(track); var picture = converted.IsPicture(index);
            // Text that Jellyfin serves from another address: never fetched with the token.
            if (!picture && converted.Path(index) is null) continue;
            var details = picture ? string.Join(" · ", new[] { track.Details, L("incrustés par Jellyfin", "burned in by Jellyfin") }.Where(x => x.Length > 0)) : track.Details;
            var file = stream.Source.MediaStreams.FirstOrDefault(s => s.Index == index) is { IsExternal: true } beside ? beside.Path : null;
            AddSubtitleEntry(subtitles, track, details, index == shown, file, () => _ = ChooseConvertedAsync(text: picture ? null : index, burn: picture ? index : null));
        }
        foreach (var track in (_mpv?.Tracks() ?? []).Where(t => t.Type == "sub" && !converted.Fetched(t.Id)))
            AddSubtitleEntry(subtitles, track, track.Details, track.Id == sid, _besideSubtitles.Of(track.Id), () => ChooseTrack("sid", track.Id));
        return TwoFloors(audio, subtitles);
    }
    /// <summary>A track of a conversion chosen: text subtitles at once; another audio track or pictures, another conversion from where it is.</summary>
    private async Task ChooseConvertedAsync(int? audio = null, int? text = null, int? burn = null)
    {
        if (_converted is not { } converted || _mpv is null || _recovering || !_loaded) return;
        var stream = converted.Stream; ShowControls();
        if (audio is null && burn is null && stream.Burned is null) { ShowConvertedText(text is >= 0 ? text : null, remember: true); return; }
        var shownText = converted.Shown(_mpv.Get("sid")) is { } shown && !converted.IsPicture(shown) ? shown : -1;
        // The menu would show the tracks of the conversion that ends.
        (_tracks.Flyout as Flyout)?.Hide();
        try { await ReopenStreamAsync(audio: audio ?? stream.Audio, burn: burn ?? (audio is not null ? stream.Burned ?? -1 : -1), text: burn is not null ? -1 : text ?? shownText, chosen: true, always: true); }
        catch (Exception ex) when (Errors.Expected(ex)) { EndReopenLoading(); ShowStatus(Errors.Friendly(ex), 6); }
    }
    /// <summary>Text subtitles of a conversion (Jellyfin's index; null: none), fetched beside it the first time they show.</summary>
    /// <param name="remember">Kept for the next episodes (<see cref="RememberTracks"/>), once shown.</param>
    private void ShowConvertedText(int? index, bool remember = false)
    {
        if (_mpv is null || _converted is not { } converted) return;
        _textChosen = index;
        if (index is not { } chosen) { _mpv.Set("sid", "no"); if (remember) RememberTracks(); return; }
        if (converted.MpvId(chosen) is { } id) { _mpv.Set("sid", id); if (remember) RememberTracks(); return; }
        if (_shell.Session is not { } session || converted.Path(chosen) is not { } path || converted.Stream.Source.MediaStreams.FirstOrDefault(s => s.Index == chosen) is not { } track) return;
        if (_textFetching.Add((converted, chosen))) _ = AddConvertedTextAsync(converted, chosen, session.Client.ServerUri(path).AbsoluteUri, track, remember);
    }
    /// <summary>The conversion's text subtitles last chosen (null: none), and those on their way from Jellyfin.</summary>
    private int? _textChosen;
    private readonly HashSet<(ConvertedTracks, int)> _textFetching = [];
    /// <summary>
    /// A conversion's text subtitles fetched from Jellyfin, which extracts them from the file first (seconds for an episode,
    /// minutes for a large film): the window never waits for them, they show once they arrive.
    /// </summary>
    private async Task AddConvertedTextAsync(ConvertedTracks converted, int chosen, string url, MediaStream track, bool remember)
    {
        if (_mpv is not { } mpv) return;
        var generation = _generation; bool added;
        // « auto »: shown below, and only if they are still the ones chosen (none, other subtitles or a file loaded meanwhile stand).
        try { added = await mpv.CommandAsync("sub-add", url, "auto", track.AddedTitle, track.Language ?? ""); }
        finally { _textFetching.Remove((converted, chosen)); }
        if (!added || generation != _generation || _mpv is null || _converted is not { } now || now.Stream.PlaySessionId != converted.Stream.PlaySessionId) return;
        // Under the number they have now: a file kept beside the title meanwhile moves them all.
        if (BesideSubtitles.IndexNow(converted.Stream.Source.MediaStreams, now.Stream.Source.MediaStreams, chosen) is not { } index || ConvertedTracks.IdOf(_mpv.Get("track-list"), url) is not { } id) return;
        now.Added(index, id);
        if (_textChosen != index) return;
        if (_mpv.Get("sid") != id) _mpv.Set("sid", id);
        if (remember) RememberTracks();
    }
}
