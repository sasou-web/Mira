using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// Player fixture additions for 0.5.2: the bottom bar (title, chapter and time, chapter segments, button rows),
// the volume slider beside the speaker and the menus opened above their buttons.
public partial class MainWindow
{
    private async Task RunPlayerBarChecksAsync(string output, List<string> checks, Action<bool, string> require)
    {
        var mpv = _mpv!;
        // Keeps the controls on screen for the whole sequence: idling would fade them out between steps.
        void Hold() { ShowPlayerControls(); _lastPlayerInteraction = DateTimeOffset.UtcNow.AddSeconds(30); }
        Point At(FrameworkElement element, double x = 0, double y = 0) => InSurface(element, new Point(x, y));
        Hold(); UpdateLayout(); await Task.Delay(260);

        var titleTop = At(PlayingTitle).Y; var barTop = At(SeekBar).Y; var rowTop = At(PauseButton).Y;
        require(PlayingTitle.Content is string { Length: > 0 } && PlayingSubtitle.Content is string { Length: > 0 } && titleTop < barTop && barTop < rowTop && At(PositionText).Y < barTop,
            "the title, its second line and the time sit above the timeline, the buttons below it");
        var textLeft = At(PlayingTitle).X; var timeRight = At(DurationText, DurationText.ActualWidth).X;
        var playGlyph = FindVisual<Icon>(PauseButton)!; var lastGlyph = FindVisual<Icon>(FullscreenButton)!;
        require(Math.Abs(At(playGlyph).X - textLeft) < 2 && Math.Abs(At(lastGlyph, lastGlyph.ActualWidth).X - timeRight) < 2,
            $"the first and last buttons line up with the title and the time ({At(playGlyph).X - textLeft:0.0} / {At(lastGlyph, lastGlyph.ActualWidth).X - timeRight:0.0} px)");
        require(Regex.IsMatch(PositionText.Text, @"^\d+:\d{2}$") && DurationText.Text == TimeLabel(_session.Duration), $"the time reads « {PositionText.Text} / {DurationText.Text} »");
        // Maquette B (2026-11-14): the end above the time, after the chapter; a click on the time shows what is left, kept, then back.
        var kept = _settings.TimeLeft;
        require(ChapterLine.IsVisible && ChapterLineText.Contains(L("Fin à ", "Ends at "), StringComparison.Ordinal), $"the line above the time says when the title ends (« {ChapterLineText} »)");
        PlayerTimeButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); UpdateLayout();
        var left = PositionText.Text;
        PlayerTimeButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); UpdateLayout();
        require(left.StartsWith('\u2212') && Regex.IsMatch(PositionText.Text, @"^\d+:\d{2}$") && _settings.TimeLeft == kept && Math.Abs(At(DurationText, DurationText.ActualWidth).X - timeRight) < 1,
            $"a click on the time shows what is left (« {left} »), another what is played (« {PositionText.Text} »), the time kept on the right");

        if (SeekBar.Chapters.Count > 0)
        {
            var inner = SeekBar.Chapters.Count(c => c.Start > .5 && c.Start < _session.Duration - .5);
            var segments = SeekBar.Segments();
            require(segments.Count == inner + 1 && segments.Zip(segments.Skip(1)).All(p => Math.Abs(p.Second.From - p.First.To - Timeline.Gap) < .01),
                $"chapters split the timeline into {segments.Count} segments separated by {Timeline.Gap} px");
            foreach (var chapter in SeekBar.Chapters.Where(c => !string.IsNullOrWhiteSpace(c.Title)).Take(3))
            {
                var target = Math.Min(chapter.Start + 1, _session.Duration - 1);
                TryCommand("seek", target.ToString(System.Globalization.CultureInfo.InvariantCulture), "absolute+exact"); HoldPosition(target);
                // The chapter, then when the title ends (maquette B). An exact seek on a loaded runner can take longer than a few polls of the player: waited for, up to 3 s.
                var named = false; var waited = System.Diagnostics.Stopwatch.StartNew();
                while (!named && waited.ElapsedMilliseconds < 3000) { await Task.Delay(100); Hold(); named = ChapterLine.IsVisible && ChapterLineText.StartsWith(chapter.Title!.Trim() + " · ", StringComparison.Ordinal); }
                require(named, $"the chapter being played is named above the time: « {ChapterLineText} » at {target:0} s (mpv at {mpv.Number("time-pos"):0.0} s, {waited.ElapsedMilliseconds} ms)");
            }
            if (HasNamedChapters)
            {
                // The chapter's name opens their list (maquette 3 D): every chapter, the one playing raised; a row goes there.
                Chapters_Click(this, new()); UpdateLayout(); await Task.Delay(180);
                var chapterRows = ChapterList.Children.OfType<Button>().ToList();
                require(PlayerOptionsPopup.IsOpen && ChaptersMenu.IsVisible && !MoreMenu.IsVisible && chapterRows.Count == SeekBar.Chapters.Count && CurrentChapterRow() is not null,
                    $"the chapter's name opens the list of the {SeekBar.Chapters.Count} chapters ({chapterRows.Count} rows)");
                CaptureElement(output, "player-chapters", PlayerMenu);
                var to = SeekBar.Chapters[^1].Start;
                chapterRows[^1].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); await Task.Delay(400); Hold();
                require(!PlayerOptionsPopup.IsOpen && Math.Abs(mpv.Number("time-pos") - to) < 2, $"a chapter's row goes to its start ({mpv.Number("time-pos"):0.0} s for {to:0.0} s) and closes the list");
            }
            // The capture shows the bar in the second chapter, as in the reference.
            var second = SeekBar.Chapters.Where(c => c.Start > .5).Select(c => c.Start).DefaultIfEmpty(0).First();
            TryCommand("seek", (second + 2).ToString(System.Globalization.CultureInfo.InvariantCulture), "absolute+exact"); HoldPosition(second + 2);
            await Task.Delay(380); Hold();
        }
        else checks.Add("INFO test clip has no chapters: one segment, no chapter name");
        mpv.Set("pause", "yes"); await Task.Delay(150); mpv.Poll(); Hold(); await Task.Delay(120);
        CaptureOverVideo(output, "player-bar", PlayerSurface);

        VolumeGroup_MouseEnter(this, null!); await Task.Delay(320);
        // The movement takes the frames it gets: a PC drawing few of them is waited for.
        for (var i = 0; i < 40 && VolumeReveal.ActualWidth <= VolumeRevealWidth - .5; i++) await Task.Delay(50);
        require(Math.Abs(VolumeReveal.ActualWidth - VolumeRevealWidth) < .5 && VolumeSlider.IsVisible, "pointing at the speaker slides the volume slider out");
        CaptureOverVideo(output, "player-volume", PlayerSurface);
        VolumeGroup_MouseLeave(this, null!); await Task.Delay(1300); Hold();
        require(VolumeReveal.ActualWidth < .5, "the volume slider tucks back once the pointer has left");
        ChangeVolume(5); await Task.Delay(320);
        require(VolumeReveal.ActualWidth > VolumeRevealWidth - .5, "a keyboard volume change shows the level for a moment");
        ChangeVolume(-5); await Task.Delay(1300); Hold();

        // mpv's window covers the main window's notice: said on the player's line instead (point 3 of the player review).
        HideNotice(); SetNotice("Notice over the video");
        require(PlayerStatus.Visibility == Visibility.Visible && PlayerStatusText.Text == "Notice over the video" && NoticeText.Text != "Notice over the video",
            "a notice during playback is said on the player's line, not behind the video");
        ShowPlayerStatus(null);
        // A subtitle file gives the menu a real track to switch from and to.
        var subtitles = Path.Combine(output, "sous-titres.srt");
        File.WriteAllText(subtitles, "1\n00:00:00,000 --> 00:01:00,000\nSous-titre de test\n");
        TryCommand("sub-add", subtitles, "select", "Essai", "fre"); await Task.Delay(250);
        Tracks_Click(this, new()); UpdateLayout(); await Task.Delay(180);
        var rows = SubtitleTrackList.Children.OfType<RadioButton>().ToList();
        require(PlayerOptionsPopup.IsOpen && TracksMenu.IsVisible && !MoreMenu.IsVisible && rows.Count == 2 && rows.Count(IsChosen) == 1 && rows[1].IsChecked == true
            && System.Windows.Automation.AutomationProperties.GetName(rows[1]).Contains("Français"),
            $"the subtitles button opens audio and subtitles, the loaded track checked (« {System.Windows.Automation.AutomationProperties.GetName(rows[1])} »)");
        var dpi = VisualTreeHelper.GetDpi(PlayerShell);
        var panel = (FrameworkElement)PlayerOptionsPopup.Child;
        var panelPixels = new Size(panel.ActualWidth * dpi.DpiScaleX, panel.ActualHeight * dpi.DpiScaleY);
        var shellPixels = new Size(PlayerShell.ActualWidth * dpi.DpiScaleX, PlayerShell.ActualHeight * dpi.DpiScaleY);
        var place = MenuPlacement(panelPixels, shellPixels);
        var anchorRight = At(PlayerTracksButton, PlayerTracksButton.ActualWidth).X * dpi.DpiScaleX;
        // Maquette A (2026-11-14): above the title and time line, which sits above the seek bar.
        var anchorTop = Math.Min(At(PlayerTracksButton).Y, PlayerInfo.IsVisible ? At(PlayerInfo).Y : double.MaxValue) * dpi.DpiScaleY;
        require(Math.Abs(place.X + panelPixels.Width - anchorRight) < 1 && Math.Abs(place.Y + panelPixels.Height + 10 * dpi.DpiScaleY - anchorTop) < 1 && place.X >= 0,
            "the menu opens 10 px above the title and time, aligned on the right edge of its button, at the current DPI");
        CaptureElement(output, "player-menu-tracks", panel);
        rows[0].IsChecked = true; await Task.Delay(150);
        require((mpv.Get("sid") ?? "no") is "no" or "false" && IsChosen(rows[0]) && !IsChosen(rows[1]) && PlayerOptionsPopup.IsOpen, "choosing « Désactivés » reaches mpv, unchecks the track and keeps the menu open");
        rows[1].IsChecked = true; await Task.Delay(150);
        require((mpv.Get("sid") ?? "no") is not ("no" or "false") && IsChosen(rows[1]), "choosing the track again turns the subtitles back on");
        // The same track as a file kept on Jellyfin, for an administrator: its bin asks under the row, « Keep » focused, and Escape takes the question back before the menu.
        _besideSubtitles.Added(mpv.Get("sid"), "/media/Essai.fr.srt");
        Tracks_Click(this, new()); await Task.Delay(120); Tracks_Click(this, new()); UpdateLayout(); await Task.Delay(180);
        rows = SubtitleTrackList.Children.OfType<RadioButton>().ToList(); var height = rows[1].ActualHeight;
        require(_subtitleBins.Count == 1 && rows[0].Tag is null && !_subtitleBins[0].IsVisible, "a bin on Jellyfin's file only, hidden while the account may not delete");
        _subtitleBins[0].Visibility = Visibility.Visible; UpdateLayout();
        require(Math.Abs(rows[1].ActualHeight - height) < .5, "the bin doesn't make its row taller");
        _subtitleBins[0].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Task.Delay(260);
        // A runner's window without the keyboard gives the focus to nothing: checked when there is one (the Dell).
        var keep = _subtitleAsk is { Panel: Squircle { Child: StackPanel { Children: [.., UniformGrid answers] } } } ? answers.Children[0] as Button : null;
        require(_subtitleAsk is { } ask && SubtitleTrackList.Children.IndexOf(ask.Panel) == 2 && IsChosen(rows[1]) && keep?.Content as string == JellyfinSubtitles.DeleteKeep && (Keyboard.FocusedElement is null || keep.IsFocused),
            $"the bin asks under its row and leaves the choice of tracks alone, « Keep » focused (row {(_subtitleAsk is { } asked ? SubtitleTrackList.Children.IndexOf(asked.Panel) : -1)}, chosen {IsChosen(rows[1])}, « {keep?.Content} » {keep?.IsFocused}, keyboard on {Keyboard.FocusedElement})");
        CaptureElement(output, "player-menu-delete", (FrameworkElement)PlayerOptionsPopup.Child);
        require(CloseSubtitleAsk() && !CloseSubtitleAsk() && SubtitleTrackList.Children.Count == 2 && (Keyboard.FocusedElement is null || rows[1].IsFocused), "« Keep » takes the question back, the row focused again");
        await CheckSubtitleLookAsync(output, require);
        Tracks_Click(this, new());
        require(!PlayerOptionsPopup.IsOpen, "the same button closes its menu");

        More_Click(this, new()); UpdateLayout(); await Task.Delay(180);
        var sleep = SleepList.Children.OfType<RadioButton>().ToList();
        require(PlayerOptionsPopup.IsOpen && MoreMenu.IsVisible && !TracksMenu.IsVisible && sleep.Count(IsChosen) == 1 && PlaybackInfoText.Contains("Vidéo") && Math.Abs(mpv.Number("speed", 1) - 1) < .001,
            "⋮ opens the sleep timer, the subtitle timing and the playback information, without any speed: mpv plays at 1×");
        require(sleep.All(x => x.ActualWidth + .5 >= x.DesiredSize.Width), "every sleep timer choice fits in its row: " + string.Join(", ", sleep.Select(x => $"{x.Content} {x.ActualWidth:0}/{x.DesiredSize.Width:0}")));
        CaptureElement(output, "player-menu-more", panel);
        PlayerOptionsPopup.IsOpen = false;
    }

    /// <summary>« Look »: each look in a click, given to mpv and kept; « Customize » a page further, Mira's own font read from its files; the settings as they were afterwards.</summary>
    private async Task CheckSubtitleLookAsync(string output, Action<bool, string> require)
    {
        var mpv = _mpv!; var before = (_settings.SubtitleFont, _settings.SubtitleColor, _settings.SubtitleOutline, Back: SubtitleStyle.Background(_settings), _settings.SubtitleBold, _settings.SubtitleSize);
        SubtitleLookButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); UpdateLayout(); await Task.Delay(180);
        var looks = _playerLooks!.Children.OfType<RadioButton>().ToList();
        require(SubtitleLookMenu.IsVisible && !TracksMenu.IsVisible && looks.Count == 6 && SubtitleLooksPart.IsVisible && !SubtitleCustomPart.IsVisible, "« Look » opens on its six looks");
        async Task<bool> Press(int index) { looks[index].IsChecked = true; await Task.Delay(200); return looks.Count(x => x.IsChecked == true) == 1 && SubtitleLook.Of(_settings) == SubtitleLook.All[index]; }
        require(await Press(1) && mpv.Get("sub-bold") == "yes" && Math.Abs(mpv.Number("sub-outline-size", 0) - 3.0 * _settings.SubtitleSize / SubtitleStyle.DefaultSize) < .02, $"Outline: bold, its edge grown with the size ({mpv.Get("sub-outline-size")})");
        CaptureElement(output, "player-menu-look", (FrameworkElement)PlayerOptionsPopup.Child);
        require(await Press(3) && mpv.Get("sub-back-color") == SubtitleStyle.BlackBox && mpv.Get("sub-border-style") == "background-box" && mpv.Get("sub-bold") == "no", $"Black box: plain black behind the line ({mpv.Get("sub-back-color")})");
        SubtitleCustomButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); UpdateLayout(); await Task.Delay(180);
        var outlines = (UIElement)SubtitleOutlinesHost.Child; var fonts = ((UniformGrid)SubtitleFontsHost.Child).Children.OfType<RadioButton>().ToList();
        require(SubtitleCustomPart.IsVisible && !SubtitleLooksPart.IsVisible && fonts.Count == SubtitleFont.All.Count && !outlines.IsEnabled, "« Customize » a page further, the outline greyed out on a background");
        fonts[3].IsChecked = true; await Task.Delay(200); var folder = mpv.Get("options/sub-fonts-dir") ?? "";
        require(mpv.Get("sub-font") == "PT Serif" && SubtitleFont.All.SelectMany(x => x.Files).All(x => File.Exists(Path.Combine(folder, x))) && SubtitleLook.Of(_settings) is null, $"the font reaches mpv, its files in « {folder} »");
        CaptureElement(output, "player-menu-customize", (FrameworkElement)PlayerOptionsPopup.Child);
        SubtitleLookBack.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Task.Delay(100); var one = SubtitleLooksPart.IsVisible && looks.All(x => x.IsChecked != true);
        SubtitleLookBack.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Task.Delay(100);
        require(one && TracksMenu.IsVisible && !SubtitleLookMenu.IsVisible, "back goes one page at a time, no look lit for a mix of one's own");
        (_settings.SubtitleFont, _settings.SubtitleColor, _settings.SubtitleOutline, _, _settings.SubtitleBold, _settings.SubtitleSize) = before; SubtitleStyle.SetBackground(_settings, before.Back);
        SubtitleLookChanged();
    }

    /// <summary>The overlay over the current video frame: mpv writes the frame, WPF draws the controls on it.</summary>
    private void CaptureOverVideo(string directory, string name, FrameworkElement element)
    {
        var frame = Path.Combine(directory, name + "-frame.png");
        try { _mpv?.Command("screenshot-to-file", frame, "video"); } catch (IOException) { }
        for (var i = 0; i < 20 && !File.Exists(frame); i++) Thread.Sleep(50);
        BitmapSource? background = null;
        if (File.Exists(frame))
        {
            var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.UriSource = new Uri(frame); image.EndInit(); image.Freeze();
            background = image; File.Delete(frame);
        }
        CaptureElement(directory, name, element, background);
    }
}
