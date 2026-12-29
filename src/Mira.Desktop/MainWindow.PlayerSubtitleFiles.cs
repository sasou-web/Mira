using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// « Delete this file? » (ogsas, 2026-12-24: « c'est chiant d'avoir 2 pistes, une qu'on a voulu tester et qu'elle reste »): a
// bin on the subtitles that are a file on Jellyfin (loaded here and kept, found by the search, or beside the video), never on a
// track of the video itself. The file goes for everyone, so a click only asks, under the row; Jellyfin only lets its
// administrators do it, the only ones who see the bin.
public partial class MainWindow
{
    private readonly BesideSubtitles _besideSubtitles = new();
    private (JellyfinClient Client, Task<bool> Allowed)? _subtitleDeletion;
    /// <summary>The bins of the menu open, hidden until Jellyfin says this account may delete.</summary>
    private readonly List<Button> _subtitleBins = [];
    /// <summary>« Delete this file? » under a row, and the file it is about; null without one.</summary>
    private (string Path, FrameworkElement Panel, Control Row)? _subtitleAsk;

    /// <summary>Whether this account may delete a subtitle file, asked once per account (again after a failure).</summary>
    private Task<bool> MayDeleteSubtitlesAsync()
    {
        if (_demo || _client is not { } client) return Task.FromResult(false);
        if (_subtitleDeletion is { } known && known.Client == client && !known.Allowed.IsFaulted && !known.Allowed.IsCanceled) return known.Allowed;
        var allowed = client.CanDeleteSubtitlesAsync(_connectionLifetime.Token);
        _subtitleDeletion = (client, allowed);
        return allowed;
    }
    private async Task ShowSubtitleBinsAsync()
    {
        try { if (!await MayDeleteSubtitlesAsync()) return; }
        catch (Exception e) when (IsExpected(e)) { return; }
        foreach (var bin in _subtitleBins) bin.Visibility = Visibility.Visible;
    }

    /// <summary>A row of the subtitles; with a bin at its end when it is a file on Jellyfin (<paramref name="path"/>).</summary>
    private RadioButton SubtitleChoice(MpvTrack track, string details, bool chosen, string? path, Action choose)
    {
        var row = MenuChoice("subtitles", track.Label, details, chosen, choose);
        if (!BesideSubtitles.Deletable(_session.Source?.MediaStreams ?? [], path)) return row;
        var bin = new Button { Style = (Style)FindResource("PlayerMenuBin"), Content = new Icon { Kind = "trash", Width = 15, Height = 15 }, ToolTip = JellyfinSubtitles.DeleteName, Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(bin, $"{JellyfinSubtitles.DeleteName} ({track.Label}{(details.Length > 0 ? ", " + details : "")})");
        bin.Click += (_, _) => AskDeleteSubtitle(row, path!);
        // From the keyboard, on the row itself.
        row.KeyDown += (_, e) => { if (e.Key == Key.Delete && bin.IsVisible) { e.Handled = true; AskDeleteSubtitle(row, path!); } };
        row.Tag = bin; _subtitleBins.Add(bin);
        return row;
    }
    /// <summary>The question, under the row it is about; the same bin again takes it back.</summary>
    private void AskDeleteSubtitle(Control row, string path)
    {
        var same = _subtitleAsk?.Path == path;
        CloseSubtitleAsk();
        if (same) return;
        var details = new TextBlock { Text = JellyfinSubtitles.DeleteDetails, FontSize = 12, Foreground = Palette.Get("Faint"), Margin = new Thickness(0, 2, 0, 10), TextWrapping = TextWrapping.Wrap };
        var keep = new Button { Style = (Style)FindResource("PlayerMenuPair"), Content = JellyfinSubtitles.DeleteKeep, Background = Palette.Get("Raised2"), Margin = new Thickness(0, 0, 4, 0) };
        var delete = new Button { Style = (Style)FindResource("PlayerMenuPair"), Content = JellyfinSubtitles.Delete, Background = Palette.Get("Accent"), Foreground = Palette.Get("OnAccent"), FontWeight = FontWeights.Bold, Margin = new Thickness(4, 0, 0, 0) };
        keep.Click += (_, _) => CloseSubtitleAsk();
        delete.Click += (_, _) => _ = DeleteSubtitleAsync(path, details, keep, delete);
        var buttons = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 }; buttons.Children.Add(keep); buttons.Children.Add(delete);
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = JellyfinSubtitles.DeleteAsk, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Palette.Get("Text") });
        words.Children.Add(details); words.Children.Add(buttons);
        var panel = new Squircle { Background = Palette.Get("Raised"), CornerRadius = (CornerRadius)FindResource("RadiusControl"), Padding = new Thickness(12, 10, 12, 12), Margin = new Thickness(0, 2, 0, 2), Child = words };
        SubtitleTrackList.Children.Insert(SubtitleTrackList.Children.IndexOf(row) + 1, panel);
        _subtitleAsk = (path, panel, row);
        Motion.Reveal(panel, 160, 4);
        // « Keep » takes the focus, not « Delete »: Enter twice in a row deletes nothing. The whole question into view after
        // it: the list only follows the last asked, and the focus asks for the button alone.
        Dispatcher.BeginInvoke(() => { keep.Focus(); panel.BringIntoView(); Accessible.Say(details); }, System.Windows.Threading.DispatcherPriority.Input);
    }
    /// <summary>The question goes, its row focused again; false without one.</summary>
    private bool CloseSubtitleAsk()
    {
        if (_subtitleAsk is not { } ask) return false;
        _subtitleAsk = null; SubtitleTrackList.Children.Remove(ask.Panel); ask.Row.Focus();
        return true;
    }

    private async Task DeleteSubtitleAsync(string path, TextBlock details, Button keep, Button delete)
    {
        if (_client is not { } client || _session.Item is not { } item) return;
        var generation = _playGeneration; string? failed;
        keep.IsEnabled = delete.IsEnabled = false; details.Text = JellyfinSubtitles.Deleting; details.Foreground = Palette.Get("Faint");
        _subtitlesInHand++;
        try
        {
            var (result, now) = await client.DeleteSubtitleAsync(item.Id, _session.Source?.Id, path, _connectionLifetime.Token);
            failed = JellyfinSubtitles.DeletedText(result);
            if (failed is null)
            {
                // The same file loaded again would be sent again.
                foreach (var sent in _subtitlesSent.Where(x => x.Value == path).Select(x => x.Key).ToList()) _subtitlesSent.Remove(sent);
                if (generation == _playGeneration && _mpv is not null) await SubtitleGoneAsync(path, now);
                return;
            }
        }
        catch (Exception e) when (IsExpected(e)) { failed = Friendly(e); }
        finally { _subtitlesInHand--; }
        // Its buttons back whatever shows now: another page of the menu gone to meanwhile, the question is there on the way back.
        keep.IsEnabled = delete.IsEnabled = true; details.Text = failed; details.Foreground = Palette.Get("Danger");
        // The menu closed, or on another page: said on the video.
        if (details.IsVisible) Accessible.Say(details); else SaySubtitle(failed, 8, true, generation);
    }
    /// <summary>
    /// The title's tracks as Jellyfin numbers them <paramref name="now"/>, a subtitle file added or deleted beside it: each
    /// one known here by its number takes the new one (the menu, « C », the timings kept), else another language's comes.
    /// </summary>
    private void RenumberTracks(IReadOnlyList<MediaStream> now)
    {
        var before = _session.Source?.MediaStreams ?? [];
        int? Now(int? index) => index is { } known ? BesideSubtitles.IndexNow(before, now, known) : null;
        _convertedBeforeOff = Now(_convertedBeforeOff); RenumberKeptSync(before, now);
        if (_converted is { } converted && _session.Item is { } item)
        {
            _textChosen = Now(_textChosen); _converted = converted.Renumbered(item.Id, now); _stream = _converted.Stream; now = _stream.Source.MediaStreams;
        }
        _session.Renumbered(now);
    }
    /// <summary>
    /// A subtitle file just kept on Jellyfin: listed first, it moved the number of every other track. Read again rather
    /// than worked out; not read (Jellyfin out of reach), the numbers stay those of the stream opened. Only that file
    /// (<paramref name="path"/>) is in the player: another one in the list, someone else's, is still to take.
    /// </summary>
    private async Task ReadTracksAgainAsync(JellyfinClient client, string itemId, string? sourceId, string? path, int generation)
    {
        if (generation == _playGeneration) _session.Took(path);
        IReadOnlyList<MediaStream> now;
        try { now = await client.StreamsAsync(itemId, sourceId, _connectionLifetime.Token); }
        catch (Exception e) when (IsExpected(e)) { return; }
        if (generation == _playGeneration && _mpv is not null && !_recovering && now.Count > 0) RenumberTracks(now);
    }
    /// <summary>
    /// The file is gone from Jellyfin (<paramref name="now"/>: its tracks since, each after it one number lower): its track
    /// goes from the player, the subtitles off when it was the one showing. A conversion is opened again where it is: Jellyfin
    /// reads its audio track by the number in its address, which is another track's now. Not when it was deleted
    /// <paramref name="elsewhere"/>, by someone else of the group or another device: that would stop everyone's film a moment,
    /// and Jellyfin keeps the tracks a conversion started with for as long as it runs (tried on 12.1, a jump included).
    /// </summary>
    private async Task SubtitleGoneAsync(string path, IReadOnlyList<MediaStream> now, bool elsewhere = false)
    {
        if (_mpv is not { } mpv) return;
        var sid = mpv.Get("sid"); var before = _session.Source?.MediaStreams ?? [];
        // On a conversion, a file loaded here that showed is found again as Jellyfin's.
        var converted = _converted; var shown = converted?.Shown(sid); var loaded = shown is null ? _besideSubtitles.Of(sid) : null;
        var gone = _besideSubtitles.Forget(path); _session.Lost(path);
        foreach (var track in gone) mpv.TryCommand("sub-remove", track);
        if (_subtitlesBeforeOff is { } off && gone.Contains(off)) _subtitlesBeforeOff = null;
        int? Now(int? index) => index is { } known ? BesideSubtitles.IndexNow(before, now, known) : null;
        // The timing « Sync the season » gave that file goes with it, before the tracks change number.
        var closed = shown is { } seen && Now(seen) is null; if (closed) mpv.Set("sid", "no");
        if (closed || sid is not null && gone.Contains(sid)) ApplyKeptSync();
        RenumberTracks(now);
        // Pictures of that very file, drawn into the conversion, go only with another one.
        if (elsewhere && converted is not null && (converted.Stream.Burned is not { } burned || Now(burned) is not null))
        {
            foreach (var track in converted.Gone(now)) mpv.TryCommand("sub-remove", track);
            RefreshTrackMenu(); return;
        }
        if (converted is not null)
        {
            _subtitleAsk = null; PlayerOptionsPopup.IsOpen = false;
            if (_recovering || !_loaded) return;
            var text = shown is { } index && !converted.IsPicture(index) ? Now(index) : loaded is null ? null : now.FirstOrDefault(s => s.IsExternal && s.Path == loaded)?.Index;
            try { await ReopenStreamAsync(audio: Now(converted.Stream.Audio), burn: Now(converted.Stream.Burned) ?? -1, text: text ?? (_besideSubtitles.Shown(sid).File is null ? -1 : null), always: true); }
            catch (Exception ex) when (IsExpected(ex)) { EndReopenLoading(); ShowPlayerStatus(Friendly(ex), 6); }
            return;
        }
        if (!PlayerOptionsPopup.IsOpen || TracksMenu.Visibility != Visibility.Visible && SubtitleLookMenu.Visibility != Visibility.Visible && SubtitleSearchMenu.Visibility != Visibility.Visible) return;
        // Under « Look » or the search too, gone to while Jellyfin deleted it: their way back only shows the list again.
        _menuBuilding = true;
        try { BuildTrackMenu(); } finally { _menuBuilding = false; }
        if (TracksMenu.Visibility == Visibility.Visible) SubtitleTrackList.Children.OfType<RadioButton>().FirstOrDefault(IsChosen)?.Focus();
    }
}
