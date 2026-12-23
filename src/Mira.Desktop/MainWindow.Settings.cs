using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Mira.Core;
using Mira.Desktop.Playback;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    private async Task CloseSettingsAnimatedAsync() { AutoSaveSettings(); await HideSheetAsync(SettingsOverlay, SettingsSheet); ForgetBackdrop(); UpdateNavigation(); UpdateHeroClock(); GiveFocusBack(ref _settingsOrigin); }
    /// <summary>What had the keyboard focus when a page opened (settings, guide, collections, « What's new », an invitation, « Identify… », « Watch now »): it gets it back on closing.</summary>
    private IInputElement? _settingsOrigin, _guideOrigin, _collectionOrigin, _whatsNewOrigin, _inviteOrigin, _identifyOrigin, _watchNowOrigin;
    private static void RememberFocus(ref IInputElement? origin, UIElement page)
    {
        if (page.Visibility == Visibility.Visible) return;
        origin = Keyboard.FocusedElement;
        // Opened from a menu that still has the keyboard as it closes: the button the menu hangs from.
        for (var at = origin as DependencyObject; at is not null; at = LogicalTreeHelper.GetParent(at))
            if (at is ContextMenu { PlacementTarget: IInputElement button }) { origin = button; return; }
    }
    private static void GiveFocusBack(ref IInputElement? origin)
    {
        if (origin is UIElement { IsVisible: true } element) element.Focus();
        origin = null;
    }
    /// <summary>
    /// Leaving the settings keeps what was still waiting: a field left with the text being typed, a change of the last
    /// moments (each change is applied on its own, <see cref="WatchSettingChanges"/>).
    /// </summary>
    private void AutoSaveSettings()
    {
        _settingsApply.Stop();
        if (SettingsOverlay.Visibility != Visibility.Visible || _settingsBusy || !SettingsChanged()) return;
        ApplySettings();
    }
    /// <summary>A switch, a choice or a slider changed, or a field was left: applied a moment later (a slider moves in steps).</summary>
    private readonly DispatcherTimer _settingsApply = new() { Interval = TimeSpan.FromMilliseconds(350) };
    /// <summary>
    /// Each setting applies and is saved as soon as it changes, as on Mac and in Mira web: no button to remember. The
    /// language alone waits for Mira to open again, and says so with « Relancer maintenant ».
    /// </summary>
    private void WatchSettingChanges()
    {
        _settingsApply.Tick += (_, _) =>
        {
            _settingsApply.Stop();
            if (SettingsOverlay.Visibility == Visibility.Visible && !_settingsBusy && SettingsChanged()) ApplySettings();
        };
        void Changed() { if (_initializing || _settingsBusy) return; _settingsApply.Stop(); _settingsApply.Start(); }
        SettingsContent.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) => Changed()));
        SettingsContent.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler((_, _) => Changed()));
        SettingsContent.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, _) => Changed()));
        SettingsContent.AddHandler(RangeBase.ValueChangedEvent, new RoutedPropertyChangedEventHandler<double>((_, _) => Changed()));
        // A field applies when left, not at each letter (half a folder's path would be a folder for TorLink).
        SettingsContent.AddHandler(LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => { if (e.OriginalSource is not TextBox box) return; Changed(); if (ReferenceEquals(box, TorLinkPathBox)) DescribeTorLinkSettings(); }));
    }
    /// <summary>Mira's language as the settings show it: the one chosen, else the one Mira speaks (Windows' or the installer's).</summary>
    private string ShownLanguage => Lang.Known(_settings.Language) ?? Lang.Code;
    /// <summary>
    /// Said in the language chosen, which Mira reads only when it starts (App.UseLanguage). Back to the language Mira
    /// speaks now: no restart to offer, and the one offered for the other goes (W3-2).
    /// </summary>
    private void SayLanguage(string language)
    {
        const string french = "Mira sera en français à sa prochaine ouverture.", english = "Mira will be in English the next time it opens.";
        if (language == Lang.Code) { WithdrawNotice(french); WithdrawNotice(english); return; }
        SetNotice(language == Lang.French ? french : english, language == Lang.French ? "Relancer maintenant" : "Restart now", RestartMira, sticky: false);
    }
    private bool _restartAtClose;
    private void RestartMira() { _restartAtClose = true; Close(); }
    /// <summary>
    /// Writes the settings. A file that cannot be written (full disk, held by another program) is no reason to stop what
    /// Mira was doing: the settings stay applied for this session, and closing Mira writes them again.
    /// </summary>
    /// <summary>Saved, or said once it could not be (a full disk, a file held by another program): never an unexpected error.</summary>
    private void SaveSettingsOrSay() { if (!TrySaveSettings()) SetNotice(SettingsNotSaved); }
    private bool TrySaveSettings()
    {
        try { _profile.SaveSettings(_settings); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Append(_profile.DirectoryPath, ex); return false; }
    }
    private static string SettingsNotSaved => L("Réglages appliqués, mais pas enregistrés : le disque est plein ou le fichier des réglages est utilisé par un autre programme. Mira réessaiera en se fermant.",
        "Settings applied but not saved: the disk is full or the settings file is in use by another program. Mira will try again when it closes.");
    private bool SettingsChanged() =>
        _settings.HardwareDecoding != (HardwareCheck.IsChecked == true) || PictureChoice.Items.Count > 0 && PictureQuality.Known(_settings.Picture) != Choice(PictureChoice) || _settings.AutoNext != (AutoNextCheck.IsChecked == true) || _settings.StillWatching != (StillWatchingCheck.IsChecked == true) || _settings.TrailerFirst != (TrailerFirstCheck.IsChecked == true) || _settings.HideSpoilers != (HideSpoilersCheck.IsChecked == true) || _settings.ShowMissingEpisodes != (ShowMissingCheck.IsChecked == true) || _settings.AutoSkip != (AutoSkipCheck.IsChecked == true) || ResumeShown() != Choice(ResumeBackChoice)
        || QualityChoice.Items.Count > 0 && StreamQuality.Known(_settings.Quality) != Choice(QualityChoice)
        || _settings.ReduceMotion != (ReduceMotionCheck.IsChecked == true) || _settings.HeroAutoPlay != (HeroAutoPlayCheck.IsChecked == true)
        || _settings.PosterDensity != Choice(DensityChoice) || _settings.AudioLanguage != AudioLanguageBox.Text.Trim() || _settings.SubtitleLanguage != SubtitleLanguageBox.Text.Trim()
        || _settings.SubtitleSize != (int)SubtitleSizeSlider.Value || _settings.SubtitleBackground != (SubtitleBackgroundCheck.IsChecked == true) || _settings.SubtitleBold != (SubtitleBoldCheck.IsChecked == true)
        || _settings.SubtitleColor != Choice(SubtitleColorChoice) || SubtitleStyle.Height(_settings.SubtitleHeight) != SubtitleHeight() || MpvEngine.Chosen(_settings.MpvPath) != MpvEngine.Chosen(MpvPathBox.Text)
        || _settings.TorLinkAutoImport != (TorLinkAutoImportCheck.IsChecked == true) || _settings.TorLinkKeepShared != (TorLinkKeepSharedCheck.IsChecked == true)
        || _settings.TorLinkRemote != (TorLinkRemoteCheck.IsChecked == true) || _settings.TorLinkMoreSources != (TorLinkMoreSourcesCheck.IsChecked == true)
        || _settings.TorLinkPath != TorLinkPathBox.Text.Trim() || _settings.TorLinkMoviesFolder != TorLinkMoviesBox.Text.Trim()
        || _settings.TorLinkSeriesFolder != TorLinkSeriesBox.Text.Trim() || _settings.TorLinkAnimeFolder != TorLinkAnimeBox.Text.Trim()
        || _settings.KeepLoadedSubtitles != (KeepSubtitleCheck.IsChecked == true) || _settings.AutoUpdate != (AutoUpdateCheck.IsChecked == true) || _settings.EpisodeNotices != (EpisodeNoticesCheck.IsChecked == true)
        || AudioSettingsChanged() || Choice(MiraLanguageChoice) is { Length: > 0 } language && language != ShownLanguage;
    private bool _settingsBusy;
    /// <summary>The gear of the rail: Réglages, or, already shown, its tab back to the top, nothing filled or animated again.</summary>
    private void SettingsNav_Click(object sender, RoutedEventArgs e)
    {
        if (SettingsOverlay.Visibility == Visibility.Visible && SettingsOverlay.IsHitTestVisible) SmoothScroll.ToTop(SettingsScroll);
        else Settings_Click(sender, e);
    }
    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        // Opened again from a notice while the page is open, it refills from the saved settings: what was changed is kept first.
        AutoSaveSettings();
        // From Aide, the same window turned over: what had the keyboard before it gets it back.
        if (Shown(GuideOverlay)) { _settingsOrigin = _guideOrigin; _guideOrigin = null; } else RememberFocus(ref _settingsOrigin, SettingsOverlay);
        // A title's page stays under the window, as it was.
        ClosePreview();
        // What opening costs, step by step, in the frame probe's line (MIRA_FRAME_PROBE): « settings » on its own, or the
        // steps of the measure under way.
        if (!FrameProbe.Measuring) FrameProbe.Begin("settings");
        _settingsBusy = true;
        using (FrameProbe.Time("settings: values"))
        {
            HardwareCheck.IsChecked = _settings.HardwareDecoding; AutoNextCheck.IsChecked = _settings.AutoNext; StillWatchingCheck.IsChecked = _settings.StillWatching; TrailerFirstCheck.IsChecked = _settings.TrailerFirst; HideSpoilersCheck.IsChecked = _settings.HideSpoilers; ShowMissingCheck.IsChecked = _settings.ShowMissingEpisodes; AutoSkipCheck.IsChecked = _settings.AutoSkip;
            SelectChoice(ResumeBackChoice, ResumeShown());
            if (PictureChoice.Items.Count == 0) foreach (var (key, label, details) in PictureQuality.Choices) PictureChoice.Items.Add(new ComboBoxItem { Content = label, Tag = key, ToolTip = details });
            SelectChoice(PictureChoice, PictureQuality.Known(_settings.Picture));
            if (QualityChoice.Items.Count == 0) foreach (var (key, label, _, details) in StreamQuality.Choices) QualityChoice.Items.Add(new ComboBoxItem { Content = label, Tag = key, ToolTip = details });
            SelectChoice(QualityChoice, StreamQuality.Known(_settings.Quality));
            ReduceMotionCheck.IsChecked = _settings.ReduceMotion; CouchModeCheck.IsChecked = _settings.CouchMode;
            HeroAutoPlayCheck.IsChecked = _settings.HeroAutoPlay; EpisodeNoticesCheck.IsChecked = _settings.EpisodeNotices; ShowHomeRowsSetting(); SelectChoice(MiraLanguageChoice, ShownLanguage);
            AudioLanguageBox.Text = _settings.AudioLanguage; SubtitleLanguageBox.Text = _settings.SubtitleLanguage;
            ShowLanguageChoices(); SelectChoice(DensityChoice, _settings.PosterDensity);
            SubtitleSizeSlider.Value = _settings.SubtitleSize; ShowSubtitleStyle(); KeepSubtitleCheck.IsChecked = _settings.KeepLoadedSubtitles;
        }
        using (FrameProbe.Time("settings: engine")) { MpvPathBox.Text = MpvEngine.Found(_settings.MpvPath) ?? _settings.MpvPath; ShowEngineState(); }
        using (FrameProbe.Time("settings: torlink"))
        {
            SubtitlePreviewImage.Source = HeroImage.Source;
            TorLinkAutoImportCheck.IsChecked = _settings.TorLinkAutoImport; TorLinkKeepSharedCheck.IsChecked = _settings.TorLinkKeepShared;
            TorLinkRemoteCheck.IsChecked = _settings.TorLinkRemote; DescribeTorLinkRemote(); TorLinkMoreSourcesCheck.IsChecked = _settings.TorLinkMoreSources;
            TorLinkPathBox.Text = _settings.TorLinkPath; TorLinkMoviesBox.Text = _settings.TorLinkMoviesFolder;
            TorLinkSeriesBox.Text = _settings.TorLinkSeriesFolder; TorLinkAnimeBox.Text = _settings.TorLinkAnimeFolder;
            TorLinkSettingsNav.Visibility = _torlinkEnabled ? Visibility.Visible : Visibility.Collapsed;
        }
        using (FrameProbe.Time("settings: groups")) { WatchSettingsGroups(); ShowSettingsGroups(); }
        // What « Soin de la bibliothèque » holds, read now: its tab is listed only once one of them shows.
        using (FrameProbe.Time("settings: care")) { _ = ShowFailuresAsync(); _ = ShowFixAsync(); _ = ShowAutoSubtitlesAsync(); _ = ShowTvdbAsync(); _ = ShowIntroSkipperAsync(); ShowFileChecksSetting(); }
        using (FrameProbe.Time("settings: sections"))
        {
            DescribeTorLinkSettings(); _friendShowing = ShowFriendAsync(); _ = ShowFriendLinesAsync(); _ = ShowPhotoAsync(); _guestShowing = ShowGuestLinksAsync(); _approveShowing = ShowApproveDeviceAsync(); _ = ShowSagasAsync(); _ = ShowTrickplaySettingAsync(); _ = ShowGpuAsync(); _ = ShowAudioSettingsAsync(); _jellyfinHereShowing = ShowJellyfinHereAsync(); ShowSignInStart(); ShowDiskHealth(); ShowOfflineSettings();
        }
        using (FrameProbe.Time("settings: updates, Jellyfin, away, security")) { AutoUpdateCheck.IsChecked = _settings.AutoUpdate; ShowUpdateState(); _ = ShowJellyfinServerAsync(); _ = ReadAwayAsync(again: true); _ = ReadSecurityAsync(again: true); }
        using (FrameProbe.Time("settings: account")) { _settingsSilent = NotAnswering; ShowAccount(); ShowPlaybackStates(); }
        using (FrameProbe.Time("settings: sheet")) { SettingsSearchBox.Clear(); ShowSheet(SettingsOverlay); UpdateHeroClock(); }
        using (FrameProbe.Time("settings: languages")) { _settingsBusy = false; LanguageChoice_Changed(this, null!); }
        using (FrameProbe.Time("settings: section")) { SelectSettingsTab(SettingsList.First, animate: false); UpdateNavigation(); }
        _ = Dispatcher.BeginInvoke(() => GeneralSettingsNav.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }
    private const string ResumeOff = "off";
    /// <summary>The resume choice the saved settings make: off, else a distance the list has (5 s otherwise).</summary>
    private string ResumeShown() => !_settings.RememberPosition ? ResumeOff
        : (PlaybackSession.ResumeBackChoices.Contains(_settings.ResumeBack) ? _settings.ResumeBack : 5).ToString(CultureInfo.InvariantCulture);
    private static void SelectChoice(ComboBox box, string value) => box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(x => x.Tag?.ToString() == value) ?? box.Items.OfType<ComboBoxItem>().Last();
    private void SettingsTab_Click(object sender, RoutedEventArgs e)
    {
        // During a search, a section of the list ends it there.
        if (_settingsSearching) { _settingsTab = (string)((Button)sender).Tag; SettingsSearchBox.Clear(); return; }
        // The section already shown, as the rail's page already shown: back to its top, nothing drawn again (ogsas, 2026-11-13).
        if ((string)((Button)sender).Tag == _settingsTab) { SmoothScroll.ToTop(SettingsScroll); return; }
        SelectSettingsTab((string)((Button)sender).Tag);
    }
    /// <summary>
    /// « Amis & invités », « Soin de la bibliothèque » and « Serveur Jellyfin » hold only what an administrator sees: listed while one of their rows shows,
    /// and said empty otherwise. Each row's visibility, set as Jellyfin answers, draws them again.
    /// </summary>
    private void ShowSettingsGroups()
    {
        foreach (var (panel, nav, empty) in new[] { (SharingSettings, SharingSettingsNav, SharingEmpty), (CareSettings, CareSettingsNav, CareEmpty), (JellyfinSettings, JellyfinSettingsNav, JellyfinEmpty) })
        {
            // « Serveur Jellyfin » for any administrator: « En ce moment sur Jellyfin » is read only while it shows.
            var any = PageRows(panel).Any(x => x.Row.Visibility == Visibility.Visible && x.Group?.Visibility != Visibility.Collapsed) || panel == JellyfinSettings && _jellyfinAdmin;
            // A server that stopped answering takes nothing out of the list: its pages say so (ShowSettingsPage).
            if (any || !NotAnswering) nav.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            SayEmpty(empty, !any);
        }
    }
    /// <summary>
    /// A page with nothing to show: the administrator's to set, or, while Jellyfin does not answer, only that these settings
    /// are kept there: who the account is cannot be told then (an administrator was told the page wasn't theirs: Dell, 2026-12-22).
    /// </summary>
    private void SayEmpty(TextBlock empty, bool shown)
    {
        empty.Text = NotAnswering || _settingsSilent ? SettingsList.UnansweredAbout : L("Rien ici pour ce compte : c’est l’administrateur de Jellyfin qui s’en occupe.", "Nothing here for this account: the Jellyfin administrator takes care of it.");
        empty.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
    }
    /// <summary>A page's settings with the card each one is in (none: a card of its own).</summary>
    // A status line joined to its row is no row of its own: alone, its page has nothing to show.
    private static IEnumerable<(FrameworkElement Row, SettingGroup? Group)> PageRows(StackPanel page) =>
        page.Children.OfType<FrameworkElement>().SelectMany(x => x is SettingGroup group ? group.Rows.Where(row => !SettingGroup.GetJoined(row)).Select(row => (row, (SettingGroup?)group)) : SettingRow(x) ? [(x, null)] : []);
    private bool _settingsGroupsWatched;
    private void WatchSettingsGroups()
    {
        if (_settingsGroupsWatched) return;
        _settingsGroupsWatched = true;
        var visibility = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(VisibilityProperty, typeof(UIElement));
        foreach (var row in new[] { SharingSettings, CareSettings, JellyfinSettings }.SelectMany(PageRows).SelectMany(x => x.Group is { } group ? new[] { x.Row, group } : [x.Row]).Distinct()) visibility.AddValueChanged(row, (_, _) => ShowSettingsGroups());
        // « Loin de chez toi » follows its three ways in: built-in Tailscale, the home's card, the party's Funnel.
        foreach (var way in new FrameworkElement[] { TailnetRow, GuestFunnelPanel, GuestAddressPanel, GuestAddressLine, SharingSettingsNav, FamilySettingsNav }) visibility.AddValueChanged(way, (_, _) => ShowAway());
    }
    /// <summary>A section's lines at most 940 wide, beside its list: a description across a whole screen is hard to follow.</summary>
    /// <summary>
    /// The page as wide as the list leaves it, its own margins included: 8 px less than the list was 6 px more than it holds
    /// with them, and the cards' right edge was cut flat, at every size (Dell, 2026-11-14).
    /// </summary>
    private void SettingsScroll_SizeChanged(object sender, SizeChangedEventArgs e) =>
        SettingsPage.Width = Math.Max(0, Math.Min(940, e.NewSize.Width - SettingsPage.Margin.Left - SettingsPage.Margin.Right));
    /// <param name="tab">A page, or a section of before (<see cref="SettingsList.Page"/>): its page, where its settings went.</param>
    /// <param name="animate">False as Réglages opens: the page comes as one, its section with it.</param>
    private void SelectSettingsTab(string tab, bool animate = true)
    {
        DrawSettingsNavigation();
        _groupFolded = false;
        var page = SettingsList.Page(tab);
        // Asked for a section while a search shows: the search ends there.
        if (_settingsSearching) { _settingsTab = page; SettingsSearchBox.Clear(); return; }
        _settingsTab = page;
        ShowSettingsPage(); ShowSettingsList();
        SettingsSectionTitle.Text = SettingsList.Place(page).Name;
        // Its name says it all, but for what Mira promises about privacy.
        DescribeSettings(page == "privacy" ? Privacy.Summary : "");
        SettingsScroll.ScrollToTop();
        SmoothScroll.Jump(SettingsScroll); if (animate && SettingsUnanswered.Visibility != Visibility.Visible) Motion.Reveal(SettingsTabs.First(x => x.Tag == page).Panel, Motion.Normal, 7);
        BringNavIntoView();
        WatchViewers(page == "jellyfin");
        if (page == SettingsList.Account) ShowAccount();
        if (page == "playback") ShowPlaybackStates();
        if (page == "away") { _ = ReadTailscaleAppAsync(); _ = ReadAwayAsync(again: true); if (FamilySettingsNav.Visibility == Visibility.Visible) _ = ShowFamilySettingsAsync(); }
        if (page == SettingsList.First) { _ = ReadAwayAsync(); _ = ReadSecurityAsync(); }
        if (page == "security") _ = ReadSecurityAsync(again: true);
        if (page == "care") { _ = ShowFailuresAsync(); _ = ShowFixAsync(); _ = ShowAutoSubtitlesAsync(); _ = ShowTvdbAsync(); _ = ShowIntroSkipperAsync(); ShowFileChecksSetting(); }
        if (page == "jellyfin") { _ = ShowJellyfinServerAsync(); ShowDiskHealth(); }
        ShowSettingsGroups();
        if (page == "privacy") ShowPrivacy();
        if (page == "discord") ShowDiscordSettings();
        if (page == "anime") ShowAnimePage(again: true);
        if (page == "family") _ = ShowFamilySettingsAsync();
        _ = ProbeFamilySettingsAsync();
        // A section that became a part of a page: that part in view.
        if (tab == "report" && RecapFold.Visibility == Visibility.Visible) { RecapFold.IsExpanded = true; ShowPart(RecapFold); }
        if (tab is "subtitles" or "audio") ShowPart(LanguagesCard);
        void ShowPart(FrameworkElement part) => _ = Dispatcher.BeginInvoke(() => { if (part.IsVisible) part.BringIntoView(new Rect(0, 0, part.ActualWidth, Math.Max(part.ActualHeight, SettingsScroll.ViewportHeight))); }, DispatcherPriority.Loaded);
    }
    private void DescribeSettings(string text)
    {
        SettingsSectionDescription.Text = text;
        SettingsSectionDescription.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private const string CustomOrder = "custom";
    private bool _showingLanguages;
    /// <summary>
    /// The languages' lists (<see cref="TrackLanguages"/>), filled once, then the orders of the boxes shown in them: an
    /// order no choice writes stays « Ordre personnalisé », its codes in the boxes.
    /// </summary>
    private void ShowLanguageChoices()
    {
        if (AudioLanguageChoice.Items.Count == 0)
            foreach (var box in new[] { AudioLanguageChoice, SubtitleLanguageChoice })
            {
                foreach (var (two, name) in TrackLanguages.Choices()) box.Items.Add(new ComboBoxItem { Content = name, Tag = two });
                box.Items.Add(new ComboBoxItem { Content = L("Ordre personnalisé", "Custom order"), Tag = CustomOrder });
            }
        string audio = AudioLanguageBox.Text, subtitles = SubtitleLanguageBox.Text;
        _showingLanguages = true;
        try
        {
            JapaneseFirstCheck.IsChecked = TrackLanguages.JapaneseFirst(audio);
            SelectChoice(AudioLanguageChoice, TrackLanguages.IsAudioChoice(audio) ? TrackLanguages.FirstOf(audio)! : CustomOrder);
            SelectChoice(SubtitleLanguageChoice, TrackLanguages.IsSubtitleChoice(subtitles) ? TrackLanguages.FirstOf(subtitles)! : CustomOrder);
        }
        finally { _showingLanguages = false; }
    }
    /// <summary>A language chosen, or « Le japonais d’abord »: its order written in the box; « Ordre personnalisé » shows the boxes.</summary>
    private void LanguageChoice_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing || _settingsBusy || _showingLanguages || CustomLanguages is null) return;
        var audio = Choice(AudioLanguageChoice); var subtitles = Choice(SubtitleLanguageChoice);
        if (audio is { Length: > 0 } && audio != CustomOrder) AudioLanguageBox.Text = TrackLanguages.Audio(audio, JapaneseFirstCheck.IsChecked == true);
        if (subtitles is { Length: > 0 } && subtitles != CustomOrder) SubtitleLanguageBox.Text = TrackLanguages.Subtitles(subtitles);
        JapaneseFirstCheck.IsEnabled = audio != CustomOrder;
        CustomLanguages.Visibility = audio == CustomOrder || subtitles == CustomOrder ? Visibility.Visible : Visibility.Collapsed;
    }
    private void SubtitleSize_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    { if (SubtitleSizeLabel is null) return; SubtitleSizeLabel.Text = $"{e.NewValue:0}"; PreviewSubtitles(); }
    private void SubtitleStyle_Changed(object sender, RoutedEventArgs e) => PreviewSubtitles();
    /// <summary>The saved style in the page: the heights come from Core, with the Mac's.</summary>
    private void ShowSubtitleStyle()
    {
        if (SubtitleHeightChoice.Items.Count == 0)
            foreach (var (position, label) in SubtitleStyle.Heights) SubtitleHeightChoice.Items.Add(new ComboBoxItem { Content = label, Tag = position.ToString(CultureInfo.InvariantCulture) });
        SubtitleBackgroundCheck.IsChecked = _settings.SubtitleBackground; SubtitleBoldCheck.IsChecked = _settings.SubtitleBold;
        SelectChoice(SubtitleColorChoice, _settings.SubtitleColor == SubtitleStyle.Yellow ? SubtitleStyle.Yellow : SubtitleStyle.White);
        SubtitleHeightChoice.SelectedItem = SubtitleHeightChoice.Items.OfType<ComboBoxItem>().First(x => (string)x.Tag == SubtitleStyle.Height(_settings.SubtitleHeight).ToString(CultureInfo.InvariantCulture));
        PreviewSubtitles();
    }
    private int SubtitleHeight() => int.TryParse(Choice(SubtitleHeightChoice), NumberStyles.Integer, CultureInfo.InvariantCulture, out var height) ? height : 100;
    private System.Windows.Media.Effects.Effect? _subtitleOutline;
    /// <summary>
    /// The preview as mpv draws a plain text subtitle: its colour, bold or not, an outline or the dark box (mpv's margin,
    /// at the preview's scale), and its height (mpv's sub-pos, a share of the picture's height).
    /// </summary>
    private void PreviewSubtitles()
    {
        if (SubtitlePreview is null || SubtitlePreviewBox is null || SubtitleBackgroundCheck is null || SubtitleBoldCheck is null || SubtitleColorChoice is null || SubtitleHeightChoice is null) return;
        _subtitleOutline ??= SubtitlePreview.Effect;
        var size = SubtitleSizeSlider.Value * .65; var box = SubtitleBackgroundCheck.IsChecked == true;
        SubtitlePreview.FontSize = size;
        SubtitlePreview.Foreground = Brush(SubtitleStyle.Color(Choice(SubtitleColorChoice)));
        SubtitlePreview.FontWeight = SubtitleBoldCheck.IsChecked == true ? FontWeights.Bold : FontWeights.SemiBold;
        SubtitlePreview.Effect = box ? null : _subtitleOutline;
        SubtitlePreviewBox.Background = box ? Brush(SubtitleStyle.Box) : Brushes.Transparent;
        SubtitlePreviewBox.Padding = box ? new Thickness(size * .3, size * .08, size * .3, size * .12) : new Thickness(0);
        SubtitlePreviewBox.Margin = new Thickness(20, 0, 20, 27 + (100 - SubtitleHeight()) / 100.0 * 165);
    }
    private void BrowseMpv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = L("Sélectionner le moteur mpv 64 bits", "Select the 64-bit mpv engine"), Filter = L("Bibliothèque mpv|mpv-2.dll;libmpv-2.dll;mpv-1.dll|Bibliothèques DLL|*.dll", "mpv library|mpv-2.dll;libmpv-2.dll;mpv-1.dll|DLL libraries|*.dll") };
        if (dialog.ShowDialog(this) != true) return;
        MpvPathBox.Text = dialog.FileName;
        EngineStatus.Text = L("Moteur sélectionné · il sera utilisé à la prochaine lecture.", "Engine selected · it will be used from the next playback.");
        ApplySettings();
    }
    /// <summary>What the page shows becomes Mira's settings; false when they could not be written.</summary>
    private bool ApplySettings()
    {
        _settings.HardwareDecoding = HardwareCheck.IsChecked == true; _settings.AutoNext = AutoNextCheck.IsChecked == true; _settings.StillWatching = StillWatchingCheck.IsChecked == true; _settings.TrailerFirst = TrailerFirstCheck.IsChecked == true; _settings.AutoSkip = AutoSkipCheck.IsChecked == true;
        // Applied at once: the series' page and Home's cards drawn again without (or with) the episodes' own pictures.
        _settings.KeepLoadedSubtitles = KeepSubtitleCheck.IsChecked == true;
        var spoilers = _settings.HideSpoilers != (HideSpoilersCheck.IsChecked == true);
        _settings.HideSpoilers = Spoilers.On = HideSpoilersCheck.IsChecked == true;
        // « Montrer les épisodes manquants »: the season list and the episodes drawn again.
        var missing = _settings.ShowMissingEpisodes != (ShowMissingCheck.IsChecked == true);
        _settings.ShowMissingEpisodes = ShowMissingCheck.IsChecked == true;
        if (missing && _detail?.Type == "Series" && _episodesRead) FillSeasons();
        if ((spoilers || missing) && _detail?.Type == "Series" && _episodesRead) RenderEpisodes();
        // « Reprendre là où tu t’es arrêté » holds both: off, or how far before. Off keeps the distance for when it comes back.
        _settings.RememberPosition = Choice(ResumeBackChoice) != ResumeOff;
        if (int.TryParse(Choice(ResumeBackChoice), NumberStyles.Integer, CultureInfo.InvariantCulture, out var back)) _settings.ResumeBack = back;
        // From the next playback (mpv sizes the decoder's frames for it when it opens). Chosen again: tried again, even
        // after this PC was put on a lighter level.
        if (PictureChoice.Items.Count > 0 && PictureQuality.Known(Choice(PictureChoice)) is var picture && picture != PictureQuality.Known(_settings.Picture)) { _settings.Picture = picture; _pictureCap = null; }
        // Played from now on; the title playing keeps its stream (the player's ⋮ changes it at once).
        if (QualityChoice.Items.Count > 0) _settings.Quality = StreamQuality.Known(Choice(QualityChoice));
        // « Progression sur les affiches » left the settings (2026-11-14): always shown again.
        _settings.ShowProgress = true; _settings.ReduceMotion = ReduceMotionCheck.IsChecked == true; _settings.PosterDensity = Choice(DensityChoice);
        _settings.HeroAutoPlay = HeroAutoPlayCheck.IsChecked == true; Motion.Reduced = _settings.ReduceMotion;
        // Turned on again: from what Jellyfin has now, not every episode that came while it was off.
        if (!_settings.EpisodeNotices && EpisodeNoticesCheck.IsChecked == true) _settings.EpisodesSeenFor = "";
        _settings.EpisodeNotices = EpisodeNoticesCheck.IsChecked == true; if (_settings.EpisodeNotices) EpisodesMayHaveArrived();
        _settings.AudioLanguage = AudioLanguageBox.Text.Trim(); _settings.SubtitleLanguage = SubtitleLanguageBox.Text.Trim();
        _settings.SubtitleSize = (int)SubtitleSizeSlider.Value; _settings.SubtitleBackground = SubtitleBackgroundCheck.IsChecked == true; _settings.SubtitleBold = SubtitleBoldCheck.IsChecked == true;
        _settings.SubtitleColor = Choice(SubtitleColorChoice) is { Length: > 0 } colour ? colour : SubtitleStyle.White; _settings.SubtitleHeight = SubtitleHeight(); _settings.MpvPath = MpvEngine.Chosen(MpvPathBox.Text) ?? "";
        ApplyAudioSettings();
        // Switching automatic placement back on starts from now: downloads finished meanwhile stay listed, to import by hand.
        var automaticAgain = !_settings.TorLinkAutoImport && TorLinkAutoImportCheck.IsChecked == true;
        _settings.TorLinkAutoImport = TorLinkAutoImportCheck.IsChecked == true; _settings.TorLinkKeepShared = TorLinkKeepSharedCheck.IsChecked == true;
        // Changed: said in Réglages and to the relay at once, not at the next visit.
        var remoteChanged = _settings.TorLinkRemote != (TorLinkRemoteCheck.IsChecked == true);
        _settings.TorLinkRemote = TorLinkRemoteCheck.IsChecked == true; _settings.TorLinkMoreSources = TorLinkMoreSourcesCheck.IsChecked == true;
        _settings.TorLinkPath = TorLinkPathBox.Text.Trim(); _settings.TorLinkMoviesFolder = TorLinkMoviesBox.Text.Trim();
        _settings.TorLinkSeriesFolder = TorLinkSeriesBox.Text.Trim(); _settings.TorLinkAnimeFolder = TorLinkAnimeBox.Text.Trim();
        // Switched back on: look for a new version now rather than at the next scheduled check.
        var updatesAgain = !_settings.AutoUpdate && AutoUpdateCheck.IsChecked == true;
        _settings.AutoUpdate = AutoUpdateCheck.IsChecked == true;
        var language = Choice(MiraLanguageChoice) is { Length: > 0 } picked && picked != ShownLanguage ? picked : null;
        if (language is not null) _settings.Language = language;
        var saved = TrySaveSettings();
        if (language is not null && saved) SayLanguage(language);
        ChoicesChanged();
        if (updatesAgain) _ = _updater?.CheckAsync();
        if (automaticAgain) _torlinkImporter?.RestartBaseline();
        if (_torlinkEnabled) ApplyTorLinkLibraries();
        if (remoteChanged) VisitRelaySoon();
        _mpv?.Set("hwdec", _settings.HardwareDecoding ? "auto" : "no"); RestyleSubtitles();
        RenderLibrary(); UpdateHeroClock(); ShowPlaybackStates();
        if (!saved) SetNotice(SettingsNotSaved);
        return saved;
    }
    /// <summary>What Mira found: the TorLink installation and the library folders read from Jellyfin.</summary>
    private void DescribeTorLinkSettings()
    {
        var installation = TorLink.TorLinkInstallation.Locate(TorLinkPathBox.Text, _profile.DirectoryPath);
        TorLinkPathStatus.Text = installation is null
            ? L("Pas installé : active TorLink dans la page Téléchargements.", "Not installed: turn TorLink on in the Downloads page.")
            : installation.Managed ? L($"TorLink trouvé : version {installation.Version}, installée par Mira.", $"TorLink found: version {installation.Version}, installed by Mira.")
            : L($"TorLink trouvé : {installation.Root}", $"TorLink found: {installation.Root}") + (installation.HasRuntime ? "." : L(" · Node.js 22 ou plus récent est nécessaire.", " · Node.js 22 or later is required."))
              + (installation.Detected ? L(" Mira te demandera de confirmer que c’est le tien avant de le lancer.", " Mira will ask you to confirm it’s yours before starting it.") : "")
              + (TorLinkPathBox.Text.Trim().Length == 0 ? L(" Laisse vide pour le retrouver automatiquement.", " Leave it empty to find it automatically.") : "");
        string Folder(string? path) => path ?? L("non disponible", "not available");
        var detected = _torlink?.Detected ?? new MediaLibraries(null, null, null);
        TorLinkFoldersStatus.Text = _demo
            ? L("En démonstration, Jellyfin n’est pas consulté : seuls les dossiers choisis ici reçoivent les téléchargements.", "In the demo, Jellyfin isn’t asked: only the folders chosen here receive downloads.")
            : detected.IsEmpty
            ? L("Laisse vide pour utiliser les dossiers de tes bibliothèques Jellyfin. Ils n’ont pas pu être lus : il faut un compte administrateur et un serveur sur ce PC. Choisis-les ici sinon.", "Leave them empty to use the folders of your Jellyfin libraries. They couldn’t be read: that takes an administrator account and a server on this PC. Otherwise, choose them here.")
            : L($"Laisse vide pour utiliser les dossiers de Jellyfin : Films → {Folder(detected.Movies)} · Séries → {Folder(detected.Series)} · Animes → {Folder(detected.Anime ?? detected.Series)}.",
                $"Leave them empty to use Jellyfin’s folders: Movies → {Folder(detected.Movies)} · Shows → {Folder(detected.Series)} · Anime → {Folder(detected.Anime ?? detected.Series)}.");
    }
    private void BrowseTorLink_Click(object sender, RoutedEventArgs e)
    {
        if (ChooseTorLinkFolder() is not { } root) return;
        TorLinkPathBox.Text = root; DescribeTorLinkSettings(); ApplySettings();
    }
    private void BrowseTorLinkFolder_Click(object sender, RoutedEventArgs e)
    {
        var target = ((Button)sender).Tag?.ToString() switch { "movies" => TorLinkMoviesBox, "series" => TorLinkSeriesBox, _ => TorLinkAnimeBox };
        var dialog = new OpenFolderDialog { Title = L("Dossier de la bibliothèque Jellyfin", "Jellyfin library folder") };
        if (Directory.Exists(target.Text.Trim())) dialog.InitialDirectory = target.Text.Trim();
        if (dialog.ShowDialog(this) == true) { target.Text = dialog.FolderName; ApplySettings(); }
    }
    private void SyncNow_Click(object sender, RoutedEventArgs e) => _ = RefreshAsync(quiet: true);
    /// <summary>
    /// « Autoriser un appareil »: shown once Jellyfin says it lets devices in by a code (Quick Connect). An
    /// administrator with other accounts on Jellyfin chooses which one the device joins (<paramref name="select"/>).
    /// </summary>
    private async Task ShowApproveDeviceAsync(string? select = null)
    {
        ApproveDeviceRow.Visibility = Visibility.Collapsed; ApproveCodeBox.Clear(); ApproveDeviceStatus.Text = "";
        if (_demo || _client is not { } client) return;
        bool enabled;
        try { enabled = await client.QuickConnectEnabledAsync(); }
        // Asked of any account as Réglages opens: no answer to it, none to the others either (ReadMissingSettings).
        catch (Exception ex) when (IsExpected(ex)) { _settingsSilent = true; ShowSettingsGroups(); ShowAway(); return; }
        if (!enabled || client != _client) return;
        List<AuthUser>? users = null;
        try { if (await client.IsAdministratorAsync() == true) users = await client.UsersAsync(); }
        catch (Exception ex) when (IsExpected(ex)) { }
        if (client != _client) return;
        ShowApproveAccounts(client, users ?? [], select);
        ApproveDeviceRow.Visibility = Visibility.Visible;
    }
    private static string ApproveOwn => L("Sur ton téléphone, « Se connecter avec un code » affiche 6 chiffres : saisis-les ici pour le connecter à ton compte, sans y taper ton mot de passe. N’autorise qu’un appareil que tu as sous les yeux.",
        "On your phone, “Sign in with a code” shows 6 digits: enter them here to sign it in to your account, without typing your password on it. Only allow a device you can see in front of you.");
    private static string ApproveAny => L("Sur un téléphone, « Se connecter avec un code » affiche 6 chiffres : choisis le compte à y ouvrir, le tien ou celui d’un ami, puis saisis-les ici. Aucun mot de passe à taper. N’autorise que les chiffres d’un appareil que tu connais.",
        "On a phone, “Sign in with a code” shows 6 digits: choose the account to open on it, yours or a friend’s, then enter them here. No password to type. Only allow the digits of a device you know.");
    private void ShowApproveAccounts(JellyfinClient client, IReadOnlyList<AuthUser> users, string? select)
    {
        var others = users.Where(x => !string.Equals(x.Id, client.Connection.UserId, StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        ApproveAccount.Items.Clear();
        ApproveAccount.Visibility = others.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ApproveDeviceText.Text = others.Count > 0 ? ApproveAny : ApproveOwn;
        if (others.Count == 0) return;
        ApproveAccount.Items.Add(new ComboBoxItem { Content = L("Ton compte", "Your account"), Tag = client.Connection.UserId });
        foreach (var user in others) ApproveAccount.Items.Add(new ComboBoxItem { Content = user.Name, Tag = user.Id });
        SelectApproveAccount(select);
    }
    private void SelectApproveAccount(string? id) => ApproveAccount.SelectedItem =
        ApproveAccount.Items.OfType<ComboBoxItem>().FirstOrDefault(x => string.Equals(x.Tag as string, id, StringComparison.OrdinalIgnoreCase)) ?? ApproveAccount.Items.OfType<ComboBoxItem>().FirstOrDefault();
    private bool _sagasBusy;
    /// <summary>
    /// « Sagas de films »: for an administrator, whether Jellyfin gathers films into sagas (the saga row of a film page),
    /// with a button while it does not. Hidden when Mira can neither tell nor change it.
    /// </summary>
    private async Task ShowSagasAsync()
    {
        if (_sagasBusy) return;
        SagasRow.Visibility = Visibility.Collapsed; SagasStatus.Text = "";
        if (_demo || _client is not { } client) return;
        bool? sagas;
        try { sagas = await client.SagasAsync(); }
        catch (Exception ex) when (IsExpected(ex)) { return; }
        if (client != _client || sagas is null || _sagasBusy) return;
        ShowSagasState(sagas == true);
        SagasRow.Visibility = Visibility.Visible;
    }
    /// <summary>On, Jellyfin goes on by itself; « Group again » only has it scan now.</summary>
    private void ShowSagasState(bool on)
    {
        SagasRow.State = on ? SettingOn : "";
        SagasButton.Content = on ? L("Ranger à nouveau", "Group again") : L("Ranger mes films", "Group my movies");
    }
    /// <summary>Turns the option on in every film library, then has Jellyfin scan: the sagas exist at the end of the scan.</summary>
    private async void Sagas_Click(object sender, RoutedEventArgs e)
    {
        if (_client is not { } client || _sagasBusy) return;
        _sagasBusy = true; SagasButton.IsEnabled = false; SagasStatus.Text = L("Réglage de Jellyfin…", "Changing Jellyfin’s settings…");
        var ct = _connectionLifetime.Token;
        try
        {
            if (!await client.EnableSagasAsync(ct)) { SagasStatus.Text = L("Seul un administrateur de Jellyfin peut changer ce réglage.", "Only a Jellyfin administrator can change this setting."); return; }
            var progress = new Progress<double?>(p => SagasStatus.Text = p is { } share ? L($"Jellyfin range tes films… {share * 100:0} %", $"Jellyfin is grouping your movies… {share * 100:0}%") : L("Jellyfin range tes films…", "Jellyfin is grouping your movies…"));
            await client.ScanAndWaitAsync(progress, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(20), ct);
            var count = await client.SagaCountAsync(ct);
            ShowSagasState(true);
            SagasStatus.Text = count > 0 ? L($"{Lang.Count(count, "saga", "sagas", "", "")} dans ta bibliothèque.", $"{Lang.Count(count, "", "", "collection", "collections")} in your library.")
                : L("Aucune saga pour l’instant : il faut deux films de la même.", "No collections yet: it takes two movies of the same one.");
        }
        // Only Mira's own cancellation (another account, closing): HttpClient's 12 s limit is one too, and must be said.
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex)) { SagasStatus.Text = Friendly(ex); }
        finally { _sagasBusy = false; SagasButton.IsEnabled = true; }
    }
    private bool _trickplayBusy;
    /// <summary>
    /// « Aperçus de la barre de lecture »: for an administrator, whether Jellyfin makes the trickplay pictures, how far its
    /// task is, and a button while it does not. Hidden when Mira can neither tell nor change it.
    /// </summary>
    private async Task ShowTrickplaySettingAsync()
    {
        if (_trickplayBusy) return;
        TrickplayRow.Visibility = Visibility.Collapsed; TrickplayStatus.Text = "";
        if (_demo || _client is not { } client) return;
        bool? enabled; double? progress = null;
        try { enabled = await client.TrickplayEnabledAsync(); if (enabled == true) progress = await client.TrickplayProgressAsync(); }
        catch (Exception ex) when (IsExpected(ex)) { return; }
        if (client != _client || enabled is null || _trickplayBusy) return;
        ShowTrickplayState(enabled == true, progress);
        TrickplayRow.Visibility = Visibility.Visible;
    }
    private void ShowTrickplayState(bool on, double? progress)
    {
        TrickplayButton.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        TrickplayRow.State = !on ? "" : progress is { } share ? L($"En préparation · {share * 100:0} %", $"Preparing · {share * 100:0}%") : SettingOn;
    }
    /// <summary>Turns the option on in the film and series libraries and starts Jellyfin's task, which goes on alone.</summary>
    private async void Trickplay_Click(object sender, RoutedEventArgs e)
    {
        if (_client is not { } client || _trickplayBusy) return;
        if (!await ConfirmAsync(L("Préparer les aperçus ?", "Prepare the previews?"),
                L("Jellyfin prend une image toutes les quelques secondes de chaque film et épisode, en fond. La première fois, son processeur est occupé un long moment (des heures pour une grande bibliothèque), puis chaque nuit pour les nouveaux titres. Elles prennent un peu de place à côté de ses fichiers.",
                    "Jellyfin takes a picture every few seconds of every movie and episode, in the background. The first time, its processor is busy for a long while (hours for a big library), then each night for new titles. They take a little room next to its files."),
                L("Préparer", "Prepare"), L("Annuler", "Cancel")) || client != _client || _trickplayBusy) return;
        _trickplayBusy = true; TrickplayButton.IsEnabled = false; TrickplayStatus.Text = L("Réglage de Jellyfin…", "Changing Jellyfin’s settings…");
        var ct = _connectionLifetime.Token;
        try
        {
            if (!await client.EnableTrickplayAsync(ct: ct)) { TrickplayStatus.Text = L("Seul un administrateur de Jellyfin peut changer ce réglage.", "Only a Jellyfin administrator can change this setting."); return; }
            TrickplayStatus.Text = ""; ShowTrickplayState(true, await client.TrickplayProgressAsync(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex)) { TrickplayStatus.Text = Friendly(ex); }
        finally { _trickplayBusy = false; TrickplayButton.IsEnabled = true; }
    }
    private bool _gpuBusy;
    private IReadOnlyList<GpuEncoding.Card> _gpuCards = [];
    /// <summary>
    /// « Conversions par la carte graphique »: for an administrator of a Jellyfin on this PC (Mira reads this PC's cards,
    /// not the server's), what Jellyfin converts with, and a button for a card it could use. Hidden otherwise.
    /// </summary>
    private async Task ShowGpuAsync()
    {
        if (_gpuBusy) return;
        GpuRow.Visibility = Visibility.Collapsed; GpuStatus.Text = "";
        if (_demo || _client is not { } client) return;
        string? kind;
        try
        {
            var server = new Uri(client.Connection.Server);
            if (!server.IsLoopback && !await Task.Run(() => LocalNetwork.IsThisPc(server.Host))) return;
            _gpuCards = GpuEncoding.Candidates(await Task.Run(GraphicsCards.Names));
            kind = await client.HardwareAccelerationAsync();
        }
        catch (Exception ex) when (IsExpected(ex)) { return; }
        if (client != _client || kind is null || _gpuBusy) return;
        var on = kind != GpuEncoding.None;
        if (!on && _gpuCards.Count == 0) return;
        ShowGpuState("", on); GpuRow.State = on ? GpuEncoding.Maker(kind) : "";
        GpuRow.Visibility = Visibility.Visible;
    }
    private void ShowGpuState(string status, bool on)
    {
        GpuStatus.Text = status;
        GpuCheck.IsChecked = on; GpuCheck.IsEnabled = on || _gpuCards.Count > 0;
        if (!on) GpuRow.State = "";
    }
    private async void Gpu_Click(object sender, RoutedEventArgs e)
    {
        if (GpuCheck.IsChecked == true) await UseGpuAsync(); else await LeaveGpuAsync();
    }
    /// <summary>Tries each card of this PC on a title, keeps the first that converts it, or puts Jellyfin and the switch back as they were.</summary>
    private async Task UseGpuAsync()
    {
        if (_client is not { } client || _gpuBusy || _gpuCards.Count == 0) { GpuCheck.IsChecked = false; return; }
        _settings.GpuKeptOff = false; TrySaveSettings();
        _gpuBusy = true; GpuCheck.IsEnabled = false; GpuStatus.Text = L("Essai de conversion sur la carte graphique… Si elle n’y arrive pas, rien ne change.", "Trying a conversion on the graphics card… If it can’t do it, nothing changes.");
        var ct = _connectionLifetime.Token; var kept = false;
        try
        {
            var (outcome, card) = await GpuEncoding.EnableAsync(client, _gpuCards, TimeSpan.FromSeconds(30), ct);
            switch (outcome)
            {
                case GpuOutcome.Done: kept = true; ShowGpuState(L($"Activé : ta {card!.Name} convertit les vidéos pour ton téléphone.", $"On: your {card!.Name} converts videos for your phone."), true); _ = RememberGpuCheckedAsync(client); break;
                case GpuOutcome.Refused: GpuStatus.Text = L("Seul un administrateur de Jellyfin peut changer ce réglage.", "Only a Jellyfin administrator can change this setting."); break;
                case GpuOutcome.NothingToTry: GpuStatus.Text = L("Ajoute d’abord un film ou un épisode à ta bibliothèque : Mira essaie la carte sur l’un d’eux.", "Add a movie or an episode to your library first: Mira tries the card on one of them."); break;
                default: GpuStatus.Text = L("La carte graphique n’a pas réussi l’essai : Jellyfin continue avec le processeur. Mettre à jour son pilote peut suffire, puis réessaie.", "The graphics card failed the test: Jellyfin keeps converting with the processor. Updating its driver may be enough; then try again."); break;
            }
        }
        // Only Mira's own cancellation (another account, closing): HttpClient's 12 s limit is one too, and must be said.
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex)) { GpuStatus.Text = Friendly(ex); }
        finally { _gpuBusy = false; GpuCheck.IsChecked = kept; GpuCheck.IsEnabled = true; }
    }
    private async Task LeaveGpuAsync()
    {
        if (_client is not { } client || _gpuBusy) return;
        _gpuBusy = true; GpuCheck.IsEnabled = false;
        var ct = _connectionLifetime.Token; var on = true;
        try
        {
            // The person's choice: Mira never tries the card by itself again (the switch turned on again still does).
            if (await client.SetHardwareAccelerationAsync(GpuEncoding.None, ct)) { _settings.GpuKeptOff = true; TrySaveSettings(); on = false; ShowGpuState(L("Jellyfin convertit de nouveau avec le processeur.", "Jellyfin converts with the processor again."), false); }
            else GpuStatus.Text = L("Seul un administrateur de Jellyfin peut changer ce réglage.", "Only a Jellyfin administrator can change this setting.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex)) { GpuStatus.Text = Friendly(ex); }
        finally { _gpuBusy = false; GpuCheck.IsChecked = on; GpuCheck.IsEnabled = on || _gpuCards.Count > 0; }
    }
    private void ApproveCode_TextChanged(object sender, TextChangedEventArgs e) => ApproveCodePlaceholder.Visibility = ApproveCodeBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    private void ApproveCode_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; ApproveDevice_Click(sender, e); } }
    /// <summary>The code another device shows (Mira web on a phone), approved for this account or the one chosen.</summary>
    private async void ApproveDevice_Click(object sender, RoutedEventArgs e)
    {
        if (_client is not { } client || !ApproveDeviceButton.IsEnabled) return;
        if (JellyfinClient.QuickConnectCode(ApproveCodeBox.Text) is not { } code) { ApproveDeviceStatus.Text = L("Le code a 6 chiffres.", "The code has 6 digits."); ApproveCodeBox.Focus(); ApproveCodeBox.SelectAll(); return; }
        (string? Id, string? Name) account = ApproveAccount.Visibility == Visibility.Visible && ApproveAccount.SelectedItem is ComboBoxItem { Tag: string id } chosen
            && !string.Equals(id, client.Connection.UserId, StringComparison.OrdinalIgnoreCase) ? (id, chosen.Content as string) : (null, null);
        ApproveDeviceButton.IsEnabled = false; ApproveDeviceStatus.Text = L("Autorisation…", "Allowing…");
        try
        {
            var approval = await client.ApproveCodeAsync(code, account.Id);
            ApproveDeviceStatus.Text = approval switch
            {
                CodeApproval.Approved => account.Id is null ? L("Appareil autorisé : il se connecte à ton compte.", "Device allowed: it’s signing in to your account.")
                    : L($"Appareil autorisé : il se connecte au compte de {account.Name}.", $"Device allowed: it’s signing in to {account.Name}’s account."),
                CodeApproval.Unknown => L("Code inconnu ou expiré. Vérifie-le, ou demandes-en un nouveau sur l’appareil.", "Unknown or expired code. Check it, or ask for a new one on the device."),
                _ => L("Quick Connect est désactivé sur ce serveur : active-le dans le tableau de bord de Jellyfin (Général).", "Quick Connect is off on this server: turn it on in Jellyfin’s Dashboard (General)."),
            };
            if (approval == CodeApproval.Approved) ApproveCodeBox.Clear(); else { ApproveCodeBox.Focus(); ApproveCodeBox.SelectAll(); }
        }
        catch (Exception ex) when (IsExpected(ex)) { ApproveDeviceStatus.Text = Friendly(ex); }
        finally { ApproveDeviceButton.IsEnabled = true; }
    }
}
