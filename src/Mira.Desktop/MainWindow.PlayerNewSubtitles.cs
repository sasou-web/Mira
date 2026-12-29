using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Mira.Core;

namespace Mira.Desktop;

// A subtitle file added to the title playing, or deleted, by someone else of the group or another device (ogsas,
// 2026-12-28; NewSubtitles in Core): Jellyfin says the title changed, its tracks are read again and the new file is in
// the list at once, for everyone, without leaving the film. It shows by itself only where Mira would have started with it
// and the person chose nothing; otherwise the video says so for a moment, with « Show ». And subtitle files dropped on
// the player, the same as « Load a file… ».
public partial class MainWindow
{
    /// <summary>Jellyfin said the title changed since its tracks were last read; and whether they are being read.</summary>
    private bool _newSubtitlesDue, _readingNewSubtitles;
    /// <summary>This device is itself sending a subtitle file, or deleting one: its own steps list it, never a second time.</summary>
    private int _subtitlesInHand;
    /// <summary>The tracks a file starts with are chosen (<see cref="ChooseStartTracks"/>): what comes from now on is new.</summary>
    private bool _startChosen;
    /// <summary>The person chose a track themselves during this playback: a new file never takes its place.</summary>
    private bool _tracksTouched;
    private static readonly TimeSpan NewSubtitlesRetry = TimeSpan.FromMilliseconds(500);

    /// <summary>The titles Jellyfin read again: the one playing, or the version of it that plays, among them.</summary>
    private void TitlesChanged(JellyfinClient client, IReadOnlyList<string> titles)
    {
        if (ReferenceEquals(client, _client) && _session.Item is { } item && titles.Any(id => Same(id, item.Id) || Same(id, _session.Source?.Id))) LookForNewSubtitles();
        static bool Same(string id, string? other) => string.Equals(id, other, StringComparison.OrdinalIgnoreCase);
    }
    /// <summary>The tracks of the title playing asked again, once: what is said meanwhile is read in the next turn.</summary>
    private void LookForNewSubtitles()
    {
        if (!_playing || _demo || LivePlaying is not null || _stream is null) return;
        _newSubtitlesDue = true;
        if (!_readingNewSubtitles) _ = ReadNewSubtitlesAsync();
    }
    /// <summary>Not while the stream opens or is opened again (it comes with the tracks of that moment), nor while this device's own file is on its way.</summary>
    private bool CanTakeNewSubtitles => _loaded && _startChosen && !_recovering && !_tracksDue && _subtitlesInHand == 0 && _mpv is { Opening: false };
    private async Task ReadNewSubtitlesAsync()
    {
        _readingNewSubtitles = true;
        try
        {
            while (_newSubtitlesDue && _playing && !_closing)
            {
                if (!CanTakeNewSubtitles) { await Task.Delay(NewSubtitlesRetry); continue; }
                _newSubtitlesDue = false;
                await TakeNewSubtitlesAsync();
            }
        }
        // Jellyfin out of reach for a moment: its socket opening again asks once more.
        catch (Exception e) when (IsExpected(e) || e is ObjectDisposedException) { }
        finally { _readingNewSubtitles = _newSubtitlesDue = false; }
    }

    private async Task TakeNewSubtitlesAsync()
    {
        if (_client is not { } client || _stream is null || _session is not { Item: { } item, Source: { } source }) return;
        var generation = _playGeneration;
        var now = await client.StreamsAsync(item.Id, source.Id, _connectionLifetime.Token);
        if (generation != _playGeneration || _mpv is not { } mpv) return;
        // Opened again, or a file of this device sent, while Jellyfin answered: read again after it.
        if (!CanTakeNewSubtitles) { _newSubtitlesDue = true; return; }
        if (NewSubtitles.Between(_session.SubtitleFiles, _session.Source?.MediaStreams ?? [], now) is not { } change) return;
        var load = mpv.Loads;
        var goneSaid = _besideSubtitles.Shown(mpv.Get("sid"), _converted).Path is { } showed && change.Gone.Contains(showed);
        foreach (var path in change.Gone)
        {
            await SubtitleGoneAsync(path, now, elsewhere: true);
            if (generation != _playGeneration || _mpv is null) return;
        }
        if (goneSaid) SaySubtitle(NewSubtitles.GoneText, 8);
        // Opened again (its pictures were drawn into the conversion), it has every file of now.
        if (change.Added.Count == 0 || !CanTakeNewSubtitles || mpv.Loads != load) return;
        RenumberTracks(now);
        var (showing, shown) = ShowingSubtitles(mpv);
        var listed = new List<MediaStream>();
        // The files of this device already in the player, sent and listed since: never a second row for them.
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
                if (generation != _playGeneration || _mpv is null || mpv.Loads != load) return;
                _besideSubtitles.Added(ConvertedTracks.IdOf(mpv.Get("track-list"), address), file.Path);
            }
            _session.Took(file.Path); listed.Add(file);
        }
        RefreshTrackMenu();
        if (listed.Count == 0) return;
        var tracks = source with { MediaStreams = [.. now] };
        var text = NewSubtitles.Said(tracks, listed);
        if (!_tracksTouched && NewSubtitles.ByItself(tracks, listed, mpv.Get("current-tracks/audio/lang") ?? AudioLanguage(), showing, shown, _startTracks, _settings.SubtitleLanguage) is { } start && ShowNewSubtitles(start.Path!, chosen: false))
        {
            RefreshTrackMenu(); SaySubtitle(text, 6); return;
        }
        var offered = listed[0].Path!;
        void Show() { if (generation == _playGeneration) ShowNewSubtitles(offered, chosen: true); }
        if (!_miniPlayer) ShowStatusWithAction(text, 10, (NewSubtitles.Show, Show));
        else SetNotice(text, NewSubtitles.Show, Show);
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
        if (_converted is not { } converted || !converted.LostAfter(pause) || paused && PlayerOptionsPopup.IsOpen || _recovering || _subtitlesInHand > 0) return;
        // Not answered: once more after as long a pause.
        if (paused) _pausedAt = Environment.TickCount64;
        _ = OpenAgainAsync(converted);
    }
    /// <summary>The conversion opened again as it is, under the numbers its tracks have now.</summary>
    private async Task OpenAgainAsync(ConvertedTracks converted)
    {
        var sid = _mpv?.Get("sid");
        int? text = converted.Shown(sid) is { } shown && !converted.IsPicture(shown) ? shown : _besideSubtitles.Shown(sid).File is null ? -1 : null;
        try { await ReopenStreamAsync(audio: converted.Stream.Audio, burn: converted.Stream.Burned ?? -1, text: text, always: true); }
        catch (Exception ex) when (IsExpected(ex)) { EndReopenLoading(); }
    }
    /// <summary>A file this device sent that Jellyfin had not listed in time (<see cref="KeepLoadedSubtitleAsync"/>): the one arriving is it, in its language and format; another one is someone else's.</summary>
    private bool Adopted(string itemId, MediaStream arrived)
    {
        var path = arrived.Path!;
        if (_subtitlesSent.FirstOrDefault(x => x.Key.Item == itemId && x.Value is null && Sent(x.Key.File)).Key is not { File: { } file } mine) return false;
        bool Sent(string name) => JellyfinSubtitles.Guess(Path.GetFileName(name), _settings.SubtitleLanguage) is { } guess && JellyfinSubtitles.CanBe(arrived, guess.Language, guess.Format);
        _subtitlesSent[mine] = path; _besideSubtitles.OnServer(file, path);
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
    /// <summary>The audio and subtitles menu, when it is open: its rows again, the keyboard back on the one chosen.</summary>
    private void RefreshTrackMenu()
    {
        if (!PlayerOptionsPopup.IsOpen || TracksMenu.Visibility != Visibility.Visible && SubtitleLookMenu.Visibility != Visibility.Visible && SubtitleSearchMenu.Visibility != Visibility.Visible) return;
        // « Delete this file? » being asked: not taken away under the pointer; a conversion's rows go by the numbers that just moved.
        if (_subtitleAsk is not null && _converted is null) return;
        var focused = SubtitleTrackList.IsKeyboardFocusWithin;
        _menuBuilding = true;
        try { BuildTrackMenu(); } finally { _menuBuilding = false; }
        if (focused && TracksMenu.Visibility == Visibility.Visible) SubtitleTrackList.Children.OfType<RadioButton>().FirstOrDefault(IsChosen)?.Focus();
    }

    // ---- A subtitle file dropped on the player ----------------------------------------------------------

    private bool _dropSaid;
    private void Player_DragOver(object sender, DragEventArgs e)
    {
        var subtitles = CanDropSubtitles && NewSubtitles.Dropped(DroppedFiles(e)).Count > 0;
        e.Effects = subtitles ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true;
        if (!subtitles || _dropSaid || PlayerStatus.Visibility == Visibility.Visible) return;
        _dropSaid = true; ShowPlayerStatus(NewSubtitles.DropText);
    }
    /// <summary>Left the player, or only one of its elements for another: said again by the next move over it.</summary>
    private void Player_DragLeave(object sender, DragEventArgs e) => EndDropSaid();
    private void EndDropSaid() { if (!_dropSaid) return; _dropSaid = false; if (PlayerStatusText.Text == NewSubtitles.DropText) ShowPlayerStatus(null); }
    private async void Player_Drop(object sender, DragEventArgs e)
    {
        EndDropSaid(); e.Handled = true;
        if (!CanDropSubtitles || NewSubtitles.Dropped(DroppedFiles(e)) is not { Count: > 0 } files) return;
        PlayerOptionsPopup.IsOpen = false; ShowPlayerControls();
        var generation = _playGeneration;
        // Several, one after the other: each is sent to Jellyfin before the next, the last one shows.
        foreach (var file in files) { if (generation != _playGeneration) return; await LoadSubtitleFileAsync(file); }
    }
    private bool CanDropSubtitles => _playing && _loaded && !_recovering && _mpv is { Opening: false };
    private static string[]? DroppedFiles(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;
    /// <summary>A subtitle file of this PC (« Load a file… », or dropped on the player): shown at once, then kept on Jellyfin for everyone.</summary>
    private async Task LoadSubtitleFileAsync(string file)
    {
        if (!TryCommand("sub-add", file, "select")) { SetNotice(L("Ce fichier de sous-titres n’a pas pu être chargé.", "This subtitle file couldn’t be loaded.")); return; }
        _textChosen = null; _tracksTouched = true; _besideSubtitles.Loaded(_mpv?.Get("sid"), file);
        await KeepLoadedSubtitleAsync(file);
    }
}
