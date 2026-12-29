using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

// A subtitle file added to the title playing, or deleted, by someone else of the group or another device, as on Windows
// (MainWindow.PlayerNewSubtitles.cs; NewSubtitles in Core): Jellyfin says the title changed, its tracks are read again and
// the new file is in the list at once, without leaving the film. It shows by itself only where Mira would have started
// with it and the person chose nothing; otherwise the video says so for a moment, with « Show ». And subtitle files dropped
// on the player, the same as « Load a file… ».
public sealed partial class PlayerPage
{
    /// <summary>Jellyfin said the title changed since its tracks were last read; and whether they are being read.</summary>
    private bool _newSubtitlesDue, _readingNewSubtitles;
    /// <summary>This Mac is itself sending a subtitle file, or deleting one: its own steps list it, never a second time.</summary>
    private int _subtitlesInHand;
    /// <summary>The tracks a file starts with are chosen (<see cref="ChooseStartTracksAsync"/>): what comes from now on is new.</summary>
    private bool _startChosen;
    /// <summary>The person chose a track themselves during this playback: a new file never takes its place.</summary>
    private bool _tracksTouched;
    private static readonly TimeSpan NewSubtitlesRetry = TimeSpan.FromMilliseconds(500);

    /// <summary>The titles Jellyfin read again: the one playing, or the version of it that plays, among them.</summary>
    public void TitlesChanged(IReadOnlyList<string> titles)
    {
        if (_session.Item is { } item && titles.Any(id => Same(id, item.Id) || Same(id, _session.Source?.Id))) LookForNewSubtitles();
        static bool Same(string id, string? other) => string.Equals(id, other, StringComparison.OrdinalIgnoreCase);
    }
    /// <summary>The tracks of the title playing asked again, once: what is said meanwhile is read in the next turn. A copy on this Mac keeps the files copied with it.</summary>
    public void LookForNewSubtitles()
    {
        if (_stopped || Live is not null || _stream is null || _playingCopy is not null) return;
        _newSubtitlesDue = true;
        if (!_readingNewSubtitles) _ = ReadNewSubtitlesAsync();
    }
    /// <summary>Not while the stream opens or is opened again (it comes with the tracks of that moment), nor while this Mac's own file is on its way.</summary>
    private bool CanTakeNewSubtitles => _loaded && _startChosen && !_recovering && !_tracksDue && _subtitlesInHand == 0 && _mpv is { Opening: false };
    private async Task ReadNewSubtitlesAsync()
    {
        _readingNewSubtitles = true;
        try
        {
            while (_newSubtitlesDue && !_stopped)
            {
                if (!CanTakeNewSubtitles) { await Task.Delay(NewSubtitlesRetry); continue; }
                _newSubtitlesDue = false;
                await TakeNewSubtitlesAsync();
            }
        }
        // Jellyfin out of reach for a moment: its socket opening again asks once more.
        catch (Exception ex) when (Errors.Expected(ex) || ex is ObjectDisposedException) { }
        finally { _readingNewSubtitles = _newSubtitlesDue = false; }
    }

    private async Task TakeNewSubtitlesAsync()
    {
        if (_shell.Session is not { } session || _stream is null || _session is not { Item: { } item, Source: { } source }) return;
        var generation = _generation; var client = session.Client;
        var now = await client.StreamsAsync(item.Id, source.Id, session.Lifetime);
        if (generation != _generation || _mpv is not { } mpv) return;
        // Opened again, or a file of this Mac sent, while Jellyfin answered: read again after it.
        if (!CanTakeNewSubtitles) { _newSubtitlesDue = true; return; }
        if (NewSubtitles.Between(_session.SubtitleFiles, _session.Source?.MediaStreams ?? [], now) is not { } change) return;
        var load = mpv.Loads;
        var goneSaid = _besideSubtitles.Shown(mpv.Get("sid"), _converted).Path is { } showed && change.Gone.Contains(showed);
        foreach (var path in change.Gone)
        {
            await SubtitleGoneAsync(path, now, elsewhere: true);
            if (generation != _generation || _mpv is null) return;
        }
        if (goneSaid) SaySubtitle(NewSubtitles.GoneText, 8);
        // Opened again (its pictures were drawn into the conversion), it has every file of now.
        if (change.Added.Count == 0 || !CanTakeNewSubtitles || mpv.Loads != load) return;
        RenumberTracks(now);
        var (showing, shown) = ShowingSubtitles(mpv);
        var listed = new List<MediaStream>();
        // The files of this Mac already in the player, sent and listed since: never a second row for them.
        var known = change.Added.Where(x => _besideSubtitles.TrackOf(x.Path!) is not null || Adopted(item.Id, x)).Select(x => x.Path).ToHashSet();
        mpv.SetAuthorization(client.AuthorizationHeader);
        foreach (var file in change.Added)
        {
            if (known.Contains(file.Path)) { _session.Took(file.Path); ShownFromServer(file.Path, _besideSubtitles.TrackOf(file.Path!)); continue; }
            // A conversion fetches its text when chosen; mpv has every file of a video played as it is.
            if (_converted is null)
            {
                if (client.AddedSubtitleUri(item.Id, source, file)?.AbsoluteUri is not { } address) continue;
                if (!await mpv.CommandAsync("sub-add", address, "auto", file.AddedTitle, file.Language ?? "")) continue;
                if (generation != _generation || _mpv is null || mpv.Loads != load) return;
                _besideSubtitles.Added(ConvertedTracks.IdOf(mpv.Get("track-list"), address), file.Path);
            }
            _session.Took(file.Path); listed.Add(file);
        }
        RefreshMenus();
        if (listed.Count == 0) return;
        var tracks = source with { MediaStreams = [.. now] };
        var text = NewSubtitles.Said(tracks, listed);
        if (!_tracksTouched && NewSubtitles.ByItself(tracks, listed, mpv.Get("current-tracks/audio/lang") ?? AudioLanguage(), showing, shown, _startTracks, _shell.Settings.SubtitleLanguage) is { } start && ShowNewSubtitles(start.Path!, chosen: false))
        {
            RefreshMenus(); SaySubtitle(text, 6); return;
        }
        var offered = listed[0].Path!;
        void Show() { if (generation == _generation) ShowNewSubtitles(offered, chosen: true); }
        if (_mini) _shell.Notice(text, NewSubtitles.Show, Show);
        else { ShowStatus(text, 10); ShowStatusAction(NewSubtitles.Show, Show); }
    }
    /// <summary>Since when the video is paused (<see cref="Environment.TickCount64"/>); null while it plays.</summary>
    private long? _pausedAt;
    /// <summary>
    /// Each tick: a conversion Jellyfin is about to end for a long pause, its tracks renumbered since, is opened again while
    /// paused (<see cref="ConvertedTracks.LostAfter"/>). Under an open menu, once it closes or the video plays again.
    /// </summary>
    private void WatchLongPause(bool paused)
    {
        var pause = TimeSpan.FromMilliseconds(_pausedAt is { } since ? Environment.TickCount64 - since : 0);
        if (!paused) _pausedAt = null; else _pausedAt ??= Environment.TickCount64;
        if (_converted is not { } converted || !converted.LostAfter(pause) || paused && _tracks.Flyout is { IsOpen: true } || _recovering || _subtitlesInHand > 0) return;
        // Not answered: once more after as long a pause.
        if (paused) _pausedAt = Environment.TickCount64;
        _ = OpenAgainAsync(converted);
    }
    /// <summary>The conversion opened again as it is, under the numbers its tracks have now.</summary>
    private async Task OpenAgainAsync(ConvertedTracks converted)
    {
        var text = converted.Shown(_mpv?.Get("sid")) is { } shown && !converted.IsPicture(shown) ? shown : -1;
        try { await ReopenStreamAsync(audio: converted.Stream.Audio, burn: converted.Stream.Burned ?? -1, text: text, always: true); }
        catch (Exception ex) when (Errors.Expected(ex)) { EndReopenLoading(); }
    }
    /// <summary>The self-check: the video paused for that long already.</summary>
    internal void PausedForCheck(TimeSpan pause) => _pausedAt = Environment.TickCount64 - (long)pause.TotalMilliseconds;
    /// <summary>A file this Mac sent that Jellyfin had not listed in time (<see cref="KeepLoadedSubtitleAsync"/>): the one arriving is it, in its language and format; another one is someone else's.</summary>
    private bool Adopted(string itemId, MediaStream arrived)
    {
        var path = arrived.Path!;
        if (_subtitlesSent.FirstOrDefault(x => x.Key.Item == itemId && x.Value is null && Sent(x.Key.File)).Key is not { File: { } file } mine) return false;
        bool Sent(string name) => JellyfinSubtitles.Guess(Path.GetFileName(name), _shell.Settings.SubtitleLanguage) is { } guess && JellyfinSubtitles.CanBe(arrived, guess.Language, guess.Format);
        _subtitlesSent[mine] = path;
        if (_ownSubtitles.FirstOrDefault(x => Path.GetFullPath(x) == file) is { } own) _besideSubtitles.Added(ConvertedTracks.IdOf(_mpv?.Get("track-list"), own), path);
        return _besideSubtitles.TrackOf(path) is not null;
    }
    /// <summary>Whether subtitles show now, and in what language (null: not said).</summary>
    private (bool Showing, string? Language) ShowingSubtitles(MpvClient mpv)
    {
        var sid = mpv.Get("sid");
        if (_converted is { } converted && converted.Shown(sid) is { } index) return (true, converted.Stream.Source.MediaStreams.FirstOrDefault(s => s.Index == index)?.Language);
        return ConvertedTracks.Off(sid) ? (false, null) : (true, mpv.Get("current-tracks/sub/lang"));
    }
    /// <summary>The audio of a conversion, whose stream does not say its language.</summary>
    private string? AudioLanguage() => _converted is { Stream: { } stream } ? stream.Source.MediaStreams.FirstOrDefault(s => s.Index == stream.Audio)?.Language : null;
    /// <summary>A new file shown: by the person (« Show »), kept for the series as a row of the menu; or by itself.</summary>
    private bool ShowNewSubtitles(string path, bool chosen)
    {
        if (_mpv is null || !_loaded || _recovering) return false;
        if (_converted is { } converted && converted.Stream.Source.MediaStreams.FirstOrDefault(s => s.IsExternal && s.Path == path) is { } stream)
        {
            var picture = converted.IsPicture(stream.Index);
            // Pictures open another conversion: only when asked.
            if (chosen) _ = ChooseConvertedAsync(text: picture ? null : stream.Index, burn: picture ? stream.Index : null);
            else if (picture) return false;
            else ShowConvertedText(stream.Index);
            return true;
        }
        if (_besideSubtitles.TrackOf(path) is not { } track) return false;
        if (chosen) ChooseTrack("sid", track); else { _textChosen = null; _mpv.Set("sid", track); }
        return true;
    }

    /// <summary>For the self-check: the line on the video and its button, as they show; the button pressed.</summary>
    public (string? Text, string? Button) StatusForCheck => _status is { IsVisible: true } ? (_statusText.Text, _statusAction.IsVisible ? _statusAction.Content as string : null) : (null, null);
    public void PressStatusForCheck() { var run = _statusRun; ShowStatus(null); run?.Invoke(); }

    // —— A subtitle file dropped on the player ——

    /// <summary>
    /// Files dropped anywhere on the window while the player fills it (a menu open covers the video with a layer of the
    /// window's own), on the mini-player alone, and on the audio and subtitles menu, a window of its own on a Mac.
    /// </summary>
    internal static void TakeDrops(Interactive over, Func<Visual?, PlayerPage?> player)
    {
        DragDrop.SetAllowDrop(over, true);
        void Over(object? sender, DragEventArgs e) { if (player(e.Source as Visual) is { } page) page.DragOver(e); else { e.DragEffects = DragDropEffects.None; e.Handled = true; } }
        over.AddHandler(DragDrop.DragEnterEvent, Over); over.AddHandler(DragDrop.DragOverEvent, Over);
        over.AddHandler(DragDrop.DragLeaveEvent, (_, e) => player(e.Source as Visual)?.EndDropSaid());
        over.AddHandler(DragDrop.DropEvent, (_, e) => { if (player(e.Source as Visual) is { } page) _ = page.DropAsync(e); });
    }
    private bool _dropSaid;
    private void DragOver(DragEventArgs e)
    {
        var subtitles = CanDropSubtitles && DroppedSubtitles(e).Count > 0;
        e.DragEffects = subtitles ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true;
        if (!subtitles || _dropSaid || _status is not { IsVisible: false }) return;
        _dropSaid = true; ShowStatus(NewSubtitles.DropText);
    }
    /// <summary>Left the player, or only one of its elements for another: said again by the next move over it.</summary>
    private void EndDropSaid() { if (!_dropSaid) return; _dropSaid = false; if (_statusText.Text == NewSubtitles.DropText) ShowStatus(null); }
    private async Task DropAsync(DragEventArgs e)
    {
        EndDropSaid(); e.Handled = true;
        if (!CanDropSubtitles || DroppedSubtitles(e) is not { Count: > 0 } files) return;
        CloseMenus(); ShowControls();
        var generation = _generation;
        // Several, one after the other: each is sent to Jellyfin before the next, the last one shows.
        foreach (var file in files) { if (generation != _generation) return; await LoadSubtitleAsync(file); }
    }
    private bool CanDropSubtitles => !_stopped && _loaded && !_recovering && _mpv is { Opening: false };
    private static IReadOnlyList<string> DroppedSubtitles(DragEventArgs e) => NewSubtitles.Dropped((e.DataTransfer.TryGetFiles() ?? []).Select(x => x.TryGetLocalPath()).OfType<string>());
}
