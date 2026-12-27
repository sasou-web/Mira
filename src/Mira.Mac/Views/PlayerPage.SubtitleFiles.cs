using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

// « Delete this file? », as on Windows (MainWindow.PlayerSubtitleFiles.cs): a bin on the subtitles that are a file on
// Jellyfin, never on a track of the video itself, for its administrators only; a click asks under the row.
public sealed partial class PlayerPage
{
    private static (JellyfinClient Client, Task<bool> Allowed)? _subtitleDeletion;
    private readonly BesideSubtitles _besideSubtitles = new();
    /// <summary>
    /// The files loaded from this Mac for this playback (« Load a file… »): a stream opened again (after sleep, a cut,
    /// another quality) knows nothing of them, and the subtitles went without a word. The one showing, and the one « C »
    /// turns back on, read as the stream is opened again.
    /// </summary>
    private readonly List<string> _ownSubtitles = [];
    private string? _ownShown, _ownBeforeOff;
    /// <summary>The file of this Mac a track of the player shows; null for any other track.</summary>
    private string? OwnSubtitle(MpvClient mpv, string? track)
    {
        if (_ownSubtitles.Count == 0 || track is null || ConvertedTracks.Off(track)) return null;
        try
        {
            using var doc = JsonDocument.Parse(mpv.Get("track-list") ?? "[]");
            foreach (var line in doc.RootElement.EnumerateArray())
                if (line.GetProperty("type").GetString() == "sub" && line.GetProperty("id").ToString() == track)
                    return line.TryGetProperty("external-filename", out var file) && file.GetString() is { } path && _ownSubtitles.Contains(path) ? path : null;
        }
        catch (JsonException) { }
        return null;
    }
    /// <summary>
    /// Those files given to the player again on the stream just opened, the one that showed shown. Kept on Jellyfin since
    /// (« Keep on Jellyfin ») and listed with this stream, Jellyfin's is taken: never the same file twice in the menu.
    /// </summary>
    private void AddOwnSubtitles(MediaItem item)
    {
        if (_mpv is not { } mpv) return;
        foreach (var file in _ownSubtitles)
        {
            var kept = _subtitlesSent.GetValueOrDefault((item.Id, Path.GetFullPath(file)));
            if (kept is not null && _converted is { } converted && converted.Stream.Source.MediaStreams.FirstOrDefault(s => s.IsExternal && s.Path == kept) is { } text && converted.Path(text.Index) is not null)
            {
                if (file == _ownShown) ShowConvertedText(text.Index);
                if (file == _ownBeforeOff) _convertedBeforeOff = text.Index;
                continue;
            }
            var track = kept is null || _converted is not null ? null : _besideSubtitles.Again(null, new ShownSubtitles("file", kept), null);
            if (track is not null) { if (file == _ownShown) mpv.Set("sid", track); }
            else
            {
                if (!mpv.TryCommand("sub-add", file, file == _ownShown ? "select" : "auto")) continue;
                track = mpv.Get("track-list/count") is { } count && int.TryParse(count, out var tracks) ? mpv.Get($"track-list/{tracks - 1}/id") : null;
                _besideSubtitles.Added(track, kept);
            }
            if (file == _ownBeforeOff) _subtitlesBeforeOff = track;
        }
        _ownShown = _ownBeforeOff = null;
    }
    private bool _canDeleteSubtitles, _deletingSubtitle;
    /// <summary>The file « Delete this file? » is about, and why the last try failed; null without a question.</summary>
    private (string Path, string? Failed)? _subtitleAsk;
    /// <summary>For the self-check: a track taken for a file of Jellyfin this account may delete, then its question.</summary>
    /// <summary>For the self-check: the file on the server of the subtitles showing, or of a track.</summary>
    public string? SubtitleFileForCheck => SubtitleFileOfForCheck(_mpv?.Get("sid"));
    public string? SubtitleFileOfForCheck(string? track) => _besideSubtitles.Of(track);
    public void ChooseSubtitlesForCheck(string track) => ChooseTrack("sid", track);
    /// <summary>For the self-check, during a conversion: the file on the server of the subtitles showing, one chosen by Jellyfin's index, one deleted.</summary>
    public string? ConvertedFileForCheck => _converted?.Shown(_mpv?.Get("sid")) is { } index ? _stream?.Source.MediaStreams.FirstOrDefault(x => x.Index == index)?.Path : null;
    public Task ChooseConvertedForCheck(int index) => ChooseConvertedAsync(text: index);
    public Task DeleteSubtitleForCheck(string path) => DeleteSubtitleAsync(path);
    public void ToggleSubtitlesForCheck() => ToggleSubtitles();
    /// <summary>For the self-check: a stream opened again whose tracks are not chosen again yet.</summary>
    public bool TracksDueForCheck => _tracksDue;
    public void AskDeleteForCheck(string? track, string path) { _canDeleteSubtitles = true; _besideSubtitles.Added(track, path); _subtitleAsk = (path, null); RefreshMenus(); }

    /// <summary>At each title: whether this account may delete a subtitle file, asked once per account (again after a failure).</summary>
    private async Task LoadSubtitleDeletionAsync(Session session, int generation)
    {
        _canDeleteSubtitles = false; _subtitleAsk = null;
        if (_subtitleDeletion is not { } known || known.Client != session.Client || known.Allowed.IsFaulted || known.Allowed.IsCanceled)
            _subtitleDeletion = known = (session.Client, session.Client.CanDeleteSubtitlesAsync(session.Lifetime));
        try { var may = await known.Allowed; if (generation == _generation) _canDeleteSubtitles = may; }
        catch (Exception ex) when (Errors.Expected(ex)) { }
    }

    /// <summary>A row of the subtitles; with a bin at its end when it is a file on Jellyfin (<paramref name="path"/>), and the question under it once asked.</summary>
    private void AddSubtitleEntry(StackPanel list, MpvTrack track, string? details, bool selected, string? path, Action choose)
    {
        if (!_canDeleteSubtitles || !BesideSubtitles.Deletable(_session.Source?.MediaStreams ?? [], path)) { list.Children.Add(Entry(track.Label, details, selected, choose)); return; }
        void Ask() { if (_deletingSubtitle) return; _subtitleAsk = _subtitleAsk?.Path == path ? null : (path!, null); RefreshMenus(); }
        var bin = new Button { Content = new Icon("trash", 15), Classes = { "menurow", "bin" }, Width = 30, Height = 30, MinHeight = 0, Padding = new Thickness(0), Margin = new Thickness(6, -4, -7, -4), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(bin, $"{JellyfinSubtitles.DeleteName} ({track.Label}{(string.IsNullOrEmpty(details) ? "" : ", " + details)})");
        ToolTip.SetTip(bin, JellyfinSubtitles.DeleteName);
        // The row is a button too: its own click would choose the track.
        bin.Click += (_, e) => { e.Handled = true; Ask(); };
        var row = Entry(track.Label, details, selected, choose);
        if (row.Content is DockPanel line) { DockPanel.SetDock(bin, Dock.Right); line.Children.Insert(0, bin); }
        row.KeyDown += (_, e) => { if (e.Key is Key.Delete or Key.Back) { e.Handled = true; Ask(); } };
        list.Children.Add(row);
        if (_subtitleAsk is { } asked && asked.Path == path) list.Children.Add(SubtitleQuestion(asked.Path, asked.Failed));
    }
    private Squircle SubtitleQuestion(string path, string? failed)
    {
        var details = new TextBlock { Text = _deletingSubtitle ? JellyfinSubtitles.Deleting : failed ?? JellyfinSubtitles.DeleteDetails, FontSize = 12, Foreground = failed is null ? Ui.Faint : Ui.Danger, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 10) };
        Button Answer(string label, bool primary, Action act)
        {
            var button = new Button
            {
                Content = new TextBlock { Text = label, FontSize = 13, FontWeight = primary ? FontWeight.Bold : FontWeight.SemiBold, Foreground = primary ? Ui.Black : Ui.TextBody }, Classes = { primary ? "primary" : "menurow" }, IsEnabled = !_deletingSubtitle,
                Height = 34, MinHeight = 0, Padding = new Thickness(8, 0), Margin = primary ? new Thickness(4, 0, 0, 0) : new Thickness(0, 0, 4, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
            };
            if (!primary) button.Background = Ui.Raised2;
            button.Click += (_, _) => act();
            return button;
        }
        var keep = Answer(JellyfinSubtitles.DeleteKeep, false, () => { _subtitleAsk = null; RefreshMenus(); });
        var buttons = new UniformGrid { Rows = 1, Children = { keep, Answer(JellyfinSubtitles.Delete, true, () => _ = DeleteSubtitleAsync(path)) } };
        var question = new Squircle { Background = Ui.Raised, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 12), Child = Ui.Column(0, new TextBlock { Text = JellyfinSubtitles.DeleteAsk, FontSize = 14, FontWeight = FontWeight.Bold, Foreground = Ui.Ink }, details, buttons) };
        // « Keep » takes the focus, not « Delete »: Enter twice in a row deletes nothing. Then the whole question into view, not the
        // button alone, in a long list.
        question.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => { keep.Focus(); question.BringIntoView(); }, DispatcherPriority.Loaded);
        return question;
    }

    private async Task DeleteSubtitleAsync(string path)
    {
        if (_deletingSubtitle || _shell.Session is not { } session || _session.Item is not { } item) return;
        var generation = _generation; string? failed;
        _deletingSubtitle = true; _subtitleAsk = (path, null); RefreshMenus();
        try
        {
            var (result, now) = await session.Client.DeleteSubtitleAsync(item.Id, _session.Source?.Id, path, session.Lifetime);
            failed = JellyfinSubtitles.DeletedText(result);
            if (failed is null)
            {
                // The same file loaded again would be sent again.
                foreach (var sent in _subtitlesSent.Where(x => x.Value == path).Select(x => x.Key).ToList()) _subtitlesSent.Remove(sent);
                _deletingSubtitle = false;
                if (generation == _generation && _mpv is not null) { _subtitleAsk = null; await SubtitleGoneAsync(path, now); }
                return;
            }
        }
        catch (Exception ex) when (Errors.Expected(ex)) { failed = Errors.Friendly(ex); }
        finally { _deletingSubtitle = false; }
        if (generation == _generation && _tracks.Flyout?.IsOpen == true && _subtitleAsk?.Path == path) { _subtitleAsk = (path, failed); RefreshMenus(); }
        // The menu closed meanwhile: said on the video.
        else SaySubtitle(failed, 8, true, generation);
    }
    /// <summary>
    /// The file is gone from Jellyfin (<paramref name="now"/>: its tracks since, each after it one number lower): its track
    /// goes from the player, the subtitles off when it was the one showing. A conversion is opened again where it is: Jellyfin
    /// reads its audio track by the number in its address, which is another track's now.
    /// </summary>
    private async Task SubtitleGoneAsync(string path, IReadOnlyList<MediaStream> now)
    {
        if (_mpv is not { } mpv) return;
        var sid = mpv.Get("sid"); var before = _session.Source?.MediaStreams ?? [];
        // On a conversion, a file loaded here that showed is found again as Jellyfin's.
        var converted = _converted; var shown = converted?.Shown(sid); var loaded = shown is null ? _besideSubtitles.Of(sid) : null;
        var gone = _besideSubtitles.Forget(path);
        if (_session.Item is { } item) _ownSubtitles.RemoveAll(file => _subtitlesSent.GetValueOrDefault((item.Id, Path.GetFullPath(file))) == path);
        foreach (var track in gone) mpv.TryCommand("sub-remove", track);
        if (_subtitlesBeforeOff is { } off && gone.Contains(off)) _subtitlesBeforeOff = null;
        if (converted is not null)
        {
            (_tracks.Flyout as Flyout)?.Hide();
            int? Now(int? index) => index is { } known ? BesideSubtitles.IndexNow(before, now, known) : null;
            // The timing « Sync the season » gave that file goes with it, before the tracks change number; those « C » turned off too.
            if (shown is not null && Now(shown) is null) { mpv.Set("sid", "no"); ApplyKeptSync(mpv); }
            RenumberKeptSync(before, now); _convertedBeforeOff = Now(_convertedBeforeOff);
            if (_recovering || !_loaded) return;
            var text = shown is { } index && !converted.IsPicture(index) ? Now(index) : loaded is null ? null : now.FirstOrDefault(s => s.IsExternal && s.Path == loaded)?.Index;
            try { await ReopenStreamAsync(audio: Now(converted.Stream.Audio), burn: Now(converted.Stream.Burned) ?? -1, text: text ?? -1, always: true); }
            catch (Exception ex) when (Errors.Expected(ex)) { EndReopenLoading(); ShowStatus(Errors.Friendly(ex), 6); }
            return;
        }
        // The timing « Sync the season » gave that file goes with it, before the tracks change number.
        if (sid is not null && gone.Contains(sid)) ApplyKeptSync(mpv);
        _session.Renumbered(now); RenumberKeptSync(before, now);
        RefreshMenus();
    }
}
