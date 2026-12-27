using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Core.Updates;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    // Render real views with the built-in fictional catalogue; no connection is used.
    private async Task RunPublicGalleryAsync()
    {
        var index = Array.IndexOf(_args, "--public-gallery");
        var output = Path.GetFullPath(_args[index + 1]); Directory.CreateDirectory(output);
        try
        {
            if (!_demo || _client is not null) throw new InvalidOperationException("Public captures require an offline demo.");
            _fallbackRefresh.Stop(); _searchTimer.Stop(); Width = 1440; Height = 960;
            BrandAssets.Export(output);
            async Task Page(string view, string name, bool favorites = false)
            {
                SettingsOverlay.Visibility = DetailOverlay.Visibility = LoginOverlay.Visibility = Visibility.Collapsed;
                ResetFilters(); _catalog.View = view; _catalog.Favorites = favorites; ShowFavoritesFilter(); RenderDemo(); SmoothScroll.Jump(LibraryScroll);
                await _heroReady; await CaptureAsync(output, name);
            }
            await Page("home", "01-home");
            var home = await CheckHomeFrontAsync(output);
            await Page("library", "02-library");
            // « Filtrer » unfolds the genre, year, progress and library choices; a filter chosen is counted on it.
            // They open over the grid: nothing below them moves.
            UpdateLayout(); var gridAt = LibraryRows.TranslatePoint(new Point(), LibraryScroll).Y;
            FiltersToggle_Click(this, new()); _filterBusy = true; GenreFilter.SelectedIndex = Math.Min(1, GenreFilter.Items.Count - 1); _filterBusy = false; RenderDemo();
            await CaptureAsync(output, "02-library-filters");
            UpdateLayout();
            if (Math.Abs(LibraryRows.TranslatePoint(new Point(), LibraryScroll).Y - gridAt) > 0.5) throw new InvalidOperationException("« Filtrer » pushed the grid down instead of opening over it");
            if (GenreFilter.SelectedIndex > 0 && GenreChipsScroll.Visibility != Visibility.Visible && ActiveFilters.Children.OfType<Button>().Count(x => x.IsVisible) != 1) throw new InvalidOperationException("The genre chosen has no chip beside « Trier par »");
            if (CatalogFilters.Visibility != Visibility.Visible || GenreFilter.SelectedIndex > 0 != FiltersText.Text.Contains('1')) throw new InvalidOperationException("« Filtrer » does not show or count its filters: " + FiltersText.Text);
            _filtersOpen = false;
            // Three filters: every chip whole, its ✕ with it, never under the page's buttons, down to Mira's smallest window.
            _filterBusy = true; foreach (var box in new[] { YearFilter, WatchedFilter }) box.SelectedIndex = Math.Min(1, box.Items.Count - 1); _filterBusy = false; RenderDemo();
            // The same on a person's page, the chip of the name beside them (Dell, 2026-12-27: at 960 it hid the others).
            foreach (var (width, height, person) in new[] { (1440, 960, false), (1180, 800, false), (960, 600, false), (960, 600, true) })
            {
                PersonFilterText.Text = "Maximilienne de La Rochefoucauld-Montmorency"; PersonFilter.Visibility = person ? Visibility.Visible : Visibility.Collapsed;
                Width = width; Height = height; await CaptureAsync(output, person ? "02-library-filters-person" : width == 960 ? "02-library-filters-minimum" : "02-library-filters-" + width); UpdateLayout();
                var chips = ActiveFilters.Children.OfType<Button>().Where(x => x.IsVisible).ToList(); var edge = RandomButton.TranslatePoint(new Point(), CatalogTools).X;
                if (chips.Count < (person ? 3 : 2)) throw new InvalidOperationException($"{chips.Count} chips for three filters{(person ? " and a person" : "")}.");
                foreach (var chip in chips)
                    if (chip.TranslatePoint(new Point(chip.ActualWidth, chip.ActualHeight), CatalogTools) is var end && (end.X > edge + 0.5 || end.Y > CatalogTools.ActualHeight + 0.5)
                        || Descendants<FrameworkElement>(chip).Append(chip).Any(x => LayoutInformation.GetLayoutClip(x) is not null))
                        throw new InvalidOperationException($"The chip « {Accessible.ContentText(chip.Content)} » is cut off in a window {width} wide.");
                if (RefreshButton.TranslatePoint(new Point(RefreshButton.ActualWidth, 0), CatalogTools).X > CatalogTools.ActualWidth + 0.5) throw new InvalidOperationException($"« Actualiser » is cut off in a window {width} wide.");
                if (new[] { RandomButton, FavoritesFilter, RefreshButton }.Any(x => Math.Abs(x.ActualHeight - FiltersToggle.ActualHeight) > 0.5)) throw new InvalidOperationException($"The page's buttons are not as tall as « Filtrer » in a window {width} wide.");
            }
            // The name taken off, the others take its place at once.
            var rows = CatalogTools.ActualHeight; ShowPersonFilter(); UpdateLayout();
            if (PersonFilter.IsVisible || CatalogTools.ActualHeight >= rows - 0.5) throw new InvalidOperationException($"The person's chip taken off, the row keeps its {CatalogTools.ActualHeight:0} px of {rows:0}.");
            Width = 1440; Height = 960;
            await Page("Movie", "03-films");
            await Page("Series", "04-series");
            await Page("library", "05-favorites", favorites: true);
            await ShowDetailsAsync(_demoItems!.First(x => x.Type == "Movie"));
            await CaptureAsync(output, "06-film-details");
            // No picture of its name: a long one goes on two lines, whole (Dell, 2026-12-27: one line, cut).
            var named = DetailTitle.Text; DetailTitle.Text = "Cedar Harbor Signal Station by Night"; await CaptureAsync(output, "06-film-long-name"); UpdateLayout();
            if (DetailTitle.IsVisible && DetailTitle.ActualHeight < 2 * DetailTitle.LineHeight - 1) throw new InvalidOperationException($"A film's long name holds on {DetailTitle.ActualHeight:0} px, lines of {DetailTitle.LineHeight:0}.");
            // Longer still, in a window that is not wide: smaller, never without its end (48 letters at 1280 × 800: Dell, 2026-12-27).
            await AtAnySizeAsync(async () =>
            {
                foreach (var (width, height) in new[] { (1440, 960), (1280, 800), (1024, 768), (960, 600) })
                {
                    Width = width; Height = height;
                    foreach (var title in new[] { "Cedar Harbor and the Last Signal Station by Night", "A Quiet Winter Among the Lighthouse Keepers of Cedar Harbor and the Northern Coast" })
                    {
                        DetailTitle.Text = title; PlaceFilmFront(); await CaptureAsync(output, $"06-film-name-{title.Length}-{width}"); UpdateLayout();
                        var whole = Copy(DetailTitle, title); whole.Measure(new Size(Math.Min(DetailTitle.MaxWidth, DetailHeroText.ActualWidth), double.PositiveInfinity));
                        if (DetailTitle.IsVisible && whole.DesiredSize.Height > DetailTitle.ActualHeight + 1) throw new InvalidOperationException($"A film's name of {title.Length} letters at {width} × {height}: {whole.DesiredSize.Height:0} px at {DetailTitle.FontSize:0} px a letter, {DetailTitle.ActualHeight:0} shown.");
                    }
                }
            });
            DetailTitle.Text = named; PlaceFilmFront(); Width = 1440; Height = 960; UpdateLayout();
            // Every button a title's page can have, at Mira's smallest window: one line that never cuts a button off;
            // Lecture and « Regarder ensemble » keep their words, the others are round icons named for the Narrator and in their tooltip (or their word when on).
            // (A runner's screen is too small for a wide window: Windows keeps a window within it.)
            ShowEveryDetailAction();
            Width = 960; Height = 600; await CaptureAsync(output, "06-film-actions-minimum");
            void AssertActions(string when)
            {
                var actions = DetailActions.Children.OfType<Button>().Where(x => x.IsVisible).ToList();
                foreach (var action in actions)
                    if (action.TranslatePoint(new Point(action.ActualWidth, 0), DetailActions).X > DetailActions.ActualWidth + 1)
                        throw new InvalidOperationException($"« {Accessible.ContentText(action.Content)} » is cut off on the title page {when}.");
                if (!ActionRow.ShowsLabel(DetailPlay)) throw new InvalidOperationException($"Lecture lost its label {when}.");
                if (actions.Skip(1).FirstOrDefault(x => ActionRow.ShowsLabel(x) && x.Content is Panel && !ActionRow.GetKeep(x) || Accessible.ContentText(x.Content).Length == 0 && x.ToolTip is null) is { } odd)
                    throw new InvalidOperationException($"A button of the title page is not a named round icon {when}: « {Accessible.ContentText(odd.Content)} ».");
                // A state button is the same rounded square on or off: its glyph alone says which.
                if (actions.FirstOrDefault(x => x.Content is StateIcon && (Math.Abs(x.ActualWidth - 46) > .5 || Math.Abs(x.ActualHeight - 46) > .5)) is { } grown)
                    throw new InvalidOperationException($"« {AutomationProperties.GetName(grown)} » is not a 46 px square {when}: {grown.ActualWidth:0} × {grown.ActualHeight:0}.");
            }
            AssertActions("at 960 px");
            TogetherButton.Visibility = OfflineButton.Visibility = Visibility.Collapsed;
            await CaptureAsync(output, "06-film-actions-fewer"); AssertActions("with four buttons at 960 px");
            Width = 1440; Height = 960;
            // Every state button on, then off with a copy a little under half way: the same squares, their glyphs alone changed.
            ShowEveryDetailAction(); var shown = _detail!;
            ShowFavorite(true); ShowWatched(shown, true);
            await CaptureAsync(output, "06-film-states-on"); AssertActions("all on");
            ShowFavorite(false); ShowWatched(shown, false);
            ShowState(OfflineButton, "offline", false, L("Arrive sur ce PC · 42 %", "Coming to this PC · 42%"), L("Arrive sur ce PC · 42 %", "Coming to this PC · 42%"), .42);
            await CaptureAsync(output, "06-film-states-off"); AssertActions("all off, a copy coming");
            // Réglages opens on « Général »: Mira's version and its updates, then Mira as a whole.
            Settings_Click(this, new());
            if (!GeneralSettings.IsVisible || !UpdateLine.IsVisible || _settingsTab != SettingsList.First) throw new InvalidOperationException("Réglages did not open on « Général ».");
            await CaptureAsync(output, "07a-general-settings");
            // A switch applies on its own, with no button to press: in the settings a moment later, and back the same way.
            var autoNext = _settings.AutoNext;
            for (var turn = 0; turn < 2; turn++)
            {
                AutoNextCheck.IsChecked = !(AutoNextCheck.IsChecked == true); await Task.Delay(800);
                if (_settings.AutoNext != (AutoNextCheck.IsChecked == true)) throw new InvalidOperationException("A switch of the settings was not applied on its own.");
            }
            if (_settings.AutoNext != autoNext) throw new InvalidOperationException("The settings did not come back as they were.");
            SelectSettingsTab("playback"); await CaptureAsync(output, "07-playback-settings");
            SelectSettingsTab("subtitles"); await CaptureAsync(output, "08-subtitles-settings");
            SelectSettingsTab("library"); await CaptureAsync(output, "09b-library-settings");
            SelectSettingsTab("server"); await CaptureAsync(output, "10-server-settings");
            SelectSettingsTab("privacy"); await CaptureAsync(output, "10d-privacy-settings");
            // A group opens inside the list on its pages and closes once another page shows; a page alone in its group takes its
            // place. « Discord & animes »: the demo has no home, so « Famille et amis » keeps one page there.
            SelectSettingsTab("playback");
            if (!AppsGroupNav.IsVisible || DiscordSettingsNav.IsVisible) throw new InvalidOperationException("The list shows a closed group's pages.");
            AppsGroupNav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, AppsGroupNav)); await SettleVisualAsync();
            if (_settingsTab != "discord" || !DiscordSettingsNav.IsVisible || !DiscordPage.IsVisible) throw new InvalidOperationException("A group did not open on its first page: " + _settingsTab);
            await CaptureAsync(output, "10g-settings-group");
            // Pressed again it closes on the page shown, lit in its place, and opens again on it.
            AppsGroupNav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, AppsGroupNav)); await SettleVisualAsync();
            if (_settingsTab != "discord" || DiscordSettingsNav.IsVisible || !ReferenceEquals(AppsGroupNav.Background, Palette.Get("Text"))) throw new InvalidOperationException("A group pressed again did not close on its page.");
            AppsGroupNav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, AppsGroupNav)); await SettleVisualAsync();
            if (_settingsTab != "discord" || !DiscordSettingsNav.IsVisible || !ReferenceEquals(DiscordSettingsNav.Background, Palette.Get("Text"))) throw new InvalidOperationException("A closed group did not open again on its page.");
            SelectSettingsTab("updates");
            if (_settingsTab != SettingsList.First || DiscordSettingsNav.IsVisible) throw new InvalidOperationException("« updates » did not open « Général », the group left open: " + _settingsTab);
            AnimeSettingsNav.Visibility = Visibility.Collapsed; await SettleVisualAsync();
            if (AppsGroupNav.IsVisible || !DiscordSettingsNav.IsVisible) throw new InvalidOperationException("A group with one page does not show that page in its place.");
            AnimeSettingsNav.Visibility = Visibility.Visible; await SettleVisualAsync();
            if (!AppsGroupNav.IsVisible || DiscordSettingsNav.IsVisible) throw new InvalidOperationException("« Discord & animes » does not hold its two pages.");
            // What a beginner needs first, the rest under « Image et son »: opened, it shows the picture and the decoding.
            SelectSettingsTab("playback"); PictureSoundFold.IsExpanded = true; await CaptureAsync(output, "10c-playback-advanced"); PictureSoundFold.IsExpanded = false;
            // Down a long page and back up as Tab goes (WPF brings each control into view): the control reached keeps its whole focus ring, 3 px outside it (Dell, 2026-12-22).
            Height = 640; await SettleVisualAsync();
            foreach (var way in new[] { FocusNavigationDirection.Next, FocusNavigationDirection.Previous })
            {
                var stops = Descendants<Control>(PlaybackSettings).Where(x => x.IsVisible && x.IsEnabled && x.Focusable && x.IsTabStop && x.ActualHeight is > 0 and < 200).ToList();
                if (way == FocusNavigationDirection.Previous) stops.Reverse();
                var moved = false;
                foreach (var stop in stops)
                {
                    var from = SettingsScroll.VerticalOffset;
                    stop.BringIntoView(); UpdateLayout(); moved |= Math.Abs(SettingsScroll.VerticalOffset - from) > .5;
                    var top = stop.TranslatePoint(new Point(), SettingsScroll).Y; var bottom = top + stop.ActualHeight;
                    if (top < 3 && SettingsScroll.VerticalOffset > .5 || bottom > SettingsScroll.ViewportHeight - 3 && SettingsScroll.VerticalOffset < SettingsScroll.ScrollableHeight - .5)
                        throw new InvalidOperationException($"The edge of « Lecture » cuts the focus ring of {AutomationProperties.GetName(stop)} ({stop.GetType().Name}): {top:0.#} to {bottom:0.#} of {SettingsScroll.ViewportHeight:0.#}.");
                }
                if (!moved) throw new InvalidOperationException($"The keyboard did not scroll « Lecture » ({way}, {stops.Count} controls).");
            }
            Height = 960; SettingsScroll.ScrollToTop(); await SettleVisualAsync();
            // The search: every section's settings at once, changed right there; Échap gives the section back as it was.
            SettingsSearchBox.Text = L("sous-titres", "subtitles"); await CaptureAsync(output, "10e-settings-search");
            if (!LanguagesCard.IsVisible || SettingsSectionTitle.Text == L("Aucun résultat", "No results"))
                throw new InvalidOperationException("The settings' search did not find the subtitles in their sections: " + SettingsSectionTitle.Text);
            // The person's own words: « mettre à jour » finds the updates in English as in French; a word nothing answers says so.
            SettingsSearchBox.Text = "mettre à jour"; await CaptureAsync(output, "10f-settings-search-update");
            if (!UpdateLine.IsVisible)
                throw new InvalidOperationException("The settings' search did not find the updates by another word for them: " + SettingsSectionTitle.Text);
            // A word of a line inside a fold opens the fold on it, though the fold's own words have it too (Dell, 2026-12-22).
            SettingsSearchBox.Text = "ampli"; await CaptureAsync(output, "10g-settings-search-inside");
            if (!PictureSoundFold.IsExpanded) throw new InvalidOperationException("The settings' search did not open « Image et son » on the line found inside it.");
            // The page's own button, not only the lines that speak of it (Dell, 2026-12-22).
            SettingsSearchBox.Text = L("se déconnecter", "sign out"); await SettleVisualAsync();
            if (!SignOutButton.IsVisible || SignOutButton.ActualHeight == 0) throw new InvalidOperationException("The settings' search did not find « Se déconnecter… ».");
            SettingsSearchBox.Text = "zzzz"; await CaptureAsync(output, "10h-settings-search-nothing");
            if (!SettingsNothing.IsVisible || SettingsTabs.Any(x => x.Panel.IsVisible)) throw new InvalidOperationException("A search that finds nothing does not say so.");
            if (!ClearSheetSearch() || !PlaybackSettings.IsVisible || SettingsNothing.IsVisible || PictureSoundFold.IsExpanded)
                throw new InvalidOperationException("Clearing the settings' search did not give « Lecture » back as it was.");
            // Aide, the other side of the same window: turned over at once, on the same picture of the app.
            SheetToHelp_Click(this, new());
            if (!Shown(GuideOverlay) || SettingsOverlay.Visibility == Visibility.Visible || GuideBackdrop.Source is null && !SystemParameters.HighContrast)
                throw new InvalidOperationException("« Aide » did not turn the window over.");
            // Its Réglages | Aide: the pill slides over from Réglages (Segmented, 200 ms), seen between the two on its way.
            var between = false;
            for (var end = Environment.TickCount64 + 2000; Environment.TickCount64 < end && GuideSwitch.Position < .999; await Task.Delay(10))
                between |= GuideSwitch.Position is > .02 and < .98;
            if (GuideSwitch.Position < .999 || !between && !Motion.Reduced)
                throw new InvalidOperationException($"Réglages | Aide's pill did not slide over to Aide: at {GuideSwitch.Position:0.##}, seen between: {between}.");
            await CaptureAsync(output, "10f-help"); SheetToSettings_Click(this, new());
            await Page("library", "11-hover");
            CardHoverEntered((MediaCard)PosterCards.Children[0]);
            await CaptureAsync(output, "11-hover"); ClosePreview();
            // Recherche: its field alone, an invitation before the first letter, then what was found.
            ResetFilters(); _catalog.View = "search"; RenderDemo(); await CaptureAsync(output, "12-search-start");
            if (EmptyState.Visibility != Visibility.Visible || PosterCards.Visibility == Visibility.Visible || CatalogTools.Visibility == Visibility.Visible || SearchField.Visibility != Visibility.Visible)
                throw new InvalidOperationException("The search page does not wait for a first letter.");
            _filterBusy = true; SearchBox.Text = L("étoiles", "stars"); _filterBusy = false; RenderDemo();
            await CaptureAsync(output, "12-search");
            // Tab from the field: « Effacer », then the first result, never the window's buttons and the rail first (B3 on the Dell).
            Activate(); SearchBox.Focus(); await Task.Delay(100);
            if (!SearchBox.IsKeyboardFocused) throw new InvalidOperationException("The search field did not take the keyboard focus.");
            var tabbed = new List<string>();
            for (var tab = 0; tab < 2 && Keyboard.FocusedElement is UIElement here && !ReferenceEquals(here, FirstResult(LibraryRows)); tab++)
            {
                here.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                tabbed.Add(Keyboard.FocusedElement is FrameworkElement now ? AutomationProperties.GetName(now) is { Length: > 0 } name ? name : now.GetType().Name : "nothing");
            }
            if (FirstResult(LibraryRows) is not { } firstResult || !ReferenceEquals(Keyboard.FocusedElement, firstResult))
                throw new InvalidOperationException("Tab from the search field does not reach the first result: " + string.Join(" → ", tabbed));
            Keyboard.ClearFocus();
            await Page("home", "01-home");
            Width = 1024; Height = 720; await CaptureAsync(output, "13-compact-window");
            Width = 1440; Height = 960;
            _loginPicture = null; ComposeLoginBackdrop(); UsernameBox.Text = ""; PasswordBox.Clear(); LoginError.Text = "";
            // The server the login screen found on the home network (fictional, like the rest).
            _loginServers = []; UseServer(new("http://192.168.1.20:8096/", "MEDIA-PC", "demo", ServerSearch.Place.Home));
            BackToLibrary.Visibility = LogoutButton.Visibility = Visibility.Collapsed;
            LoginOverlay.Visibility = Visibility.Visible; LoginOverlay.Opacity = 1;
            await CaptureAsync(output, "14-login");
            // Help for someone new, at the sizes of a 1080p screen (100, 125 and 150 % scaling) and of Mira's smallest
            // window: the welcome, sign-in, Jellyfin setup and "what's new" must fit whole, with nothing to scroll to.
            var sizes = new (int Width, int Height, string Name)[] { (1920, 1032, "1080p-100"), (1536, 826, "1080p-125"), (1280, 688, "1080p-150"), (960, 600, "minimum") };
            var drawn = new List<string>(home);
            async Task At((int Width, int Height, string Name) size, string name, FrameworkElement? fit, FrameworkElement? across = null)
            {
                Width = size.Width; Height = size.Height; await CaptureAsync(output, $"{name}-{size.Name}");
                var root = (FrameworkElement)Content; drawn.Add($"{name}-{size.Name}: {root.ActualWidth:0} × {root.ActualHeight:0}");
                if (fit is not null) AssertFits(fit, $"{name} at {size.Name}");
                if (across is not null) AssertContained(across, $"{name} at {size.Name}");
            }
            foreach (var size in sizes)
            {
                LoginOverlay.Visibility = Visibility.Visible; LoginOverlay.Opacity = 1; ShowWelcome(); await At(size, "15-welcome", WelcomeContent);
                WelcomeOverlay.Visibility = Visibility.Collapsed; ShowSignInForm(); LoginError.Text = L("Nom d’utilisateur ou mot de passe incorrect.", "Wrong username or password."); await At(size, "16-sign-in", LoginPanel);
                LoginError.Text = ""; ShowServerSetup(true); SetupFolderBox.Text = $@"C:\Users\{You}\Videos\Jellyfin"; SetupUserBox.Text = You;
                SetupStatus.Text = L("Accepte l’autorisation de Windows. Si l’installateur affiche « Could not start the Jellyfin Server service », choisis Ignorer.", "Accept Windows’ permission prompt. If the installer shows “Could not start the Jellyfin Server service”, choose Ignore.");
                await At(size, "17-jellyfin-setup", ServerSetupPanel);
                ShowSignInForm(); LoginOverlay.Visibility = Visibility.Collapsed;
                ShowWhatsNew(WhatsNew.Recent(ReleaseFeed.ParseVersion(JellyfinClient.AppVersion) ?? new Version(0, 0, 0))); await At(size, "18-whats-new", WhatsNewCard);
                WhatsNewOverlay.Visibility = Visibility.Collapsed;
            }
            OpenGuide(L($@"Jellyfin est prêt. Range tes vidéos dans C:\Users\{You}\Videos\Jellyfin.", $@"Jellyfin is ready. Put your videos in C:\Users\{You}\Videos\Jellyfin."));
            // Fictional folders and address: the demo has no server to read them from.
            await Task.Delay(50); GuideFolders.Children.Clear(); GuideFoldersHint.Visibility = Visibility.Collapsed;
            foreach (var library in new[] { L("Animes", "Anime"), L("Films", "Movies"), L("Séries", "Shows") }) GuideFolders.Children.Add(FolderRow(library, $@"C:\Users\{You}\Videos\Jellyfin\{library}", true));
            GuideJellyfinActions.Visibility = GuideRemote.Visibility = Visibility.Visible; GuideServerAddress.Text = "http://127.0.0.1:8096";
            GuideRemoteAddress.Text = "http://192.168.1.20:8096";
            // The phone, half ready: Mira web there, the firewall still in the way, Tailscale not installed yet.
            ++_phoneVersion; _phone = null; _phoneReadAt = DateTime.MaxValue;
            ShowPhone(new PhoneSetup.Facts("http://127.0.0.1:8096", true, Web: true, Home: "http://192.168.1.20:8096", Admin: true, TailnetAllowed: false,
                Firewall: new(JellyfinFirewall.Verdict.Blocked, JellyfinFirewall.Private), Boot: new(true, true, false, true)));
            // « Bien démarrer », then « Mira sur ton iPhone » whole, with « Tout préparer » and the address to type.
            foreach (var size in new[] { sizes[0], sizes[2], sizes[3] }) { SelectGuideTopic("start", animate: false); await At(size, "19-guide", null, GuideSheet); }
            foreach (var size in new[] { sizes[0], sizes[2] }) { SelectGuideTopic("phone", animate: false); await At(size, "19-guide-phone", null, GuideSheet); }
            GuideOverlay.Visibility = Visibility.Collapsed;
            // The downloads page before TorLink is turned on: the list of downloaders.
            TorLinkOverlay.Visibility = Visibility.Visible; TorLinkOverlay.Opacity = 1; ShowDownloaders(true);
            foreach (var size in new[] { sizes[0], sizes[2] }) await At(size, "20-downloads", null, DownloadersPanel);
            // Away from the PC of Jellyfin, the same page sends to it: what it has under way, and a search with the best
            // release of each episode first (fictional names; no relay is asked).
            // « En images »: at rest (the series followed as wide pictures, one row of the titles placed), with something
            // coming, Mira closed there, never opened; then during a search.
            drawn.AddRange(await CheckDownloadsAtRestAsync(output, At));
            ShowServerDownloadsSample();
            // « Coller un lien magnet »: the window under « + », each state, still inside the window.
            drawn.AddRange(await CheckLinkWindowAsync(output, sizes));
            // « Which episode? » of a season still downloading: every number whole in its tile.
            drawn.AddRange(await CheckEpisodePickerAsync(output, sizes[0]));
            // Nothing coming: the results over the whole page. What is sent meanwhile shows over them; a press brings the queue.
            ServerQueryBox.Clear(); ShowServerDownloadsSample(queue: false); ShowServerSearchSample();
            await At((1347, 851, "175"), "20b-downloads-search-alone", null, ServerDownloadsPanel);
            if (ServerQueueScroll.IsVisible || ServerSearchQueue.IsVisible || ServerResultsScroll.ActualWidth < ServerDownloadsPanel.ActualWidth - 1)
                throw new InvalidOperationException($"A search with nothing coming: results {ServerResultsScroll.ActualWidth:0} of {ServerDownloadsPanel.ActualWidth:0} px, queue {(ServerQueueScroll.IsVisible ? "shown" : "hidden")}.");
            ShowServerDownloadsSample(); await At((1347, 851, "175"), "20b-downloads-search-sent", null, ServerDownloadsPanel);
            if (ServerQueueScroll.IsVisible || !ServerSearchQueue.IsVisible) throw new InvalidOperationException("A download sent during a search: the results moved, or nothing says what is coming.");
            ServerSearchQueue_Click(this, new RoutedEventArgs()); UpdateLayout();
            if (!ServerQueueScroll.IsVisible || ServerSearchQueue.IsVisible) throw new InvalidOperationException("The queue does not come beside the results when asked.");
            ServerQueryBox.Clear(); ShowServerSearchSample();
            // With « Play » on what is coming and « Watch now » on a result, as beside a server PC that plays: the most a line holds.
            _playsForCheck = true; ShowServerDownloadsSample(); ShowServerSearchSample();
            // Two columns down to the smallest window (maquette C, 2026-11-14): the results keep most of the height, the
            // queue a thin column beside them. 1152 × 676 = a 1080p laptop's screen at 150 % less the taskbar.
            foreach (var size in new[] { sizes[0], (Width: 1152, Height: 676, Name: "small"), sizes[2], sizes[3] })
            {
                await At(size, "20b-downloads-search", null, ServerDownloadsPanel);
                // The page's own width decides (the runner's screen, 1024 × 768, holds the window smaller than asked).
                var page = ServerDownloadsPanel.ActualWidth;
                if (Grid.GetColumn(ServerQueueScroll) != 2 || ServerResultsScroll.ActualHeight < 300 || !ServerAddButton.IsVisible || !ServerSearchButton.IsVisible || ServerQueueScroll.ActualWidth > (page < ServerWideFrom ? 296 : 428) + 1)
                    throw new InvalidOperationException($"The search at {size.Name} ({page:0} px of page): results {ServerResultsScroll.ActualHeight:0} px high, queue in column {Grid.GetColumn(ServerQueueScroll)}, {ServerQueueScroll.ActualWidth:0} px wide, « + » {(ServerAddButton.IsVisible ? "shown" : "hidden")}, « Search » {(ServerSearchButton.IsVisible ? "shown" : "hidden")}.");
                foreach (var words in Descendants<TextBlock>(ServerResults).Where(x => x.IsVisible && x.FontSize == 14))
                {
                    var whole = new TextBlock { Text = words.Text, FontSize = 14, FontWeight = words.FontWeight, FontFamily = words.FontFamily }; whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    if (words.ActualWidth < whole.DesiredSize.Width - 1) throw new InvalidOperationException($"The search at {size.Name} ({page:0} px of page): « {words.Text} » is cut at {words.ActualWidth:0} of {whole.DesiredSize.Width:0} px.");
                }
                // In the queue beside them, a name gives way before its episode, and what each line does is said whole (Dell, 2026-12-27).
                foreach (var words in Descendants<TextBlock>(ServerQueueCompact).Where(x => x.IsVisible && (x.FontSize == 12 && x.TextWrapping == TextWrapping.NoWrap || x.Text.StartsWith(" · ", StringComparison.Ordinal))))
                {
                    var whole = new TextBlock { Text = words.Text, FontSize = words.FontSize, FontWeight = words.FontWeight, FontFamily = words.FontFamily }; whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    if (words.ActualWidth < whole.DesiredSize.Width - 1) throw new InvalidOperationException($"The queue beside a search at {size.Name} ({page:0} px of page): « {words.Text} » is cut at {words.ActualWidth:0} of {whole.DesiredSize.Width:0} px.");
                }
                if (Descendants<Button>(ServerQueueCompact).FirstOrDefault(x => x.IsVisible && x.Content is FrameworkElement inside && inside.ActualWidth > x.ActualWidth) is { } cut)
                    throw new InvalidOperationException($"The search at {size.Name}: the button « {System.Windows.Automation.AutomationProperties.GetName(cut)} » of the queue is cut.");
                // The title gives way, never the count (« 15 » read « 1 » on the Dell in French, 2026-12-24).
                var (title, count) = (ServerPlacedFoldTitle.Text, ServerPlacedFoldCount.Text); ServerPlacedFoldCount.Text = "115"; UpdateLayout();
                var meant = new TextBlock { Text = title, FontSize = 14, FontWeight = ServerPlacedFoldTitle.FontWeight, FontFamily = ServerPlacedFoldTitle.FontFamily }; meant.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                if (ServerPlacedFold.IsVisible && ServerPlacedFoldTitle.ActualWidth < meant.DesiredSize.Width - .6) throw new InvalidOperationException($"The search at {size.Name}: « {title} » is cut at {ServerPlacedFoldTitle.ActualWidth:0.#} of {meant.DesiredSize.Width:0.#} px.");
                ServerPlacedFoldTitle.Text = "Rangés dans ta bibliothèque, sur le PC serveur"; ServerPlacedFoldCount.Text = "15"; UpdateLayout();
                var number = new TextBlock { Text = "15", FontSize = 14, FontWeight = ServerPlacedFoldCount.FontWeight, FontFamily = ServerPlacedFoldCount.FontFamily }; number.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                if (ServerPlacedFold.IsVisible && (ServerPlacedFoldCount.ActualWidth < number.DesiredSize.Width - .6 || ServerPlacedFoldCount.TransformToAncestor(ServerPlacedFold).Transform(new Point(ServerPlacedFoldCount.ActualWidth, 0)).X > ServerPlacedChevron.TransformToAncestor(ServerPlacedFold).Transform(new Point()).X))
                    throw new InvalidOperationException($"The search at {size.Name}: the count of « {ServerPlacedFoldTitle.Text} » is cut at {ServerPlacedFoldCount.ActualWidth:0.#} of {number.DesiredSize.Width:0.#} px.");
                ServerPlacedFoldTitle.Text = title; ServerPlacedFoldCount.Text = count; UpdateLayout();
                // A whole season says at least its number, and why a download stopped reads to its end (Dell, 2026-12-27).
                ShowServerDownloadsSample(seasons: true); AssertQueueWhole(ServerQueueCompact, $"beside a search at {size.Name}"); ShowServerDownloadsSample();
                drawn.Add($"20b-downloads-search-{size.Name}: page {page:0} px, results {ServerResultsScroll.ActualHeight:0} × {ServerResultsScroll.ActualWidth:0} px, queue {ServerQueueScroll.ActualWidth:0} px wide");
            }
            _playsForCheck = false; ServerQueryBox.Clear();
            HideServerDownloads(); ShowDownloaders(false);
            TorLinkOverlay.Visibility = Visibility.Collapsed;
            _demo = false; _catalog.Items = []; _catalog.Resume = []; _catalog.NextUp = []; _catalog.TotalCount = 0; _catalog.Loading = false; _catalog.View = "home"; RenderLibrary();
            await At(sizes[2], "21-empty-library", null, EmptyState);
            if (EmptyGuide.Visibility != Visibility.Visible) throw new InvalidOperationException("The empty library does not lead to the guide.");
            _demo = true;
            // Maximized, as Mira opens on a screen smaller than its default size: everything on the screen, to its edges.
            ResetFilters(); _catalog.View = "home"; RenderDemo(); SmoothScroll.Jump(LibraryScroll); WindowState = WindowState.Maximized; await CaptureAsync(output, "22-maximized");
            drawn.Add($"22-maximized (Windows {Environment.OSVersion.Version.Build}): {AssertMaximizedOnScreen()}");
            WindowState = WindowState.Normal;
            // A title that cannot play: the player's own screen, then « Retour » back to the library.
            PlaybackFailed(L("mpv n’a pas pu lire ce média. Vérifie l’accès au fichier et la connexion Jellyfin.", "mpv couldn’t play this media. Check access to the file and the connection to Jellyfin."), _demoItems!.First(x => x.Type == "Movie"), mini: false, RetryText, () => Task.CompletedTask);
            foreach (var size in new[] { sizes[0], sizes[3] }) await At(size, "23-player-error", null, PlayerError);
            GoBack();
            if (PlayerErrorShown || PlayerShell.IsVisible || !LibraryShell.IsVisible) throw new InvalidOperationException("« Retour » does not leave the player's error screen.");
            // « Discover » as « La une », from fictional titles (no server, no TMDB).
            drawn.Add(await CheckDiscoverGalleryAsync(output));
            // « Anime lists »: Réglages, « My list », a title's line and its menus, from fictional lists.
            drawn.Add(await CheckAnimeGalleryAsync(output));
            drawn.Add(await CheckArrivingGalleryAsync(output));
            // A click on Favori or Vu moves nothing on the title page, during the change and after it.
            drawn.AddRange(await CheckTitleRowStillAsync(output));
            // The keyboard's place (genres, « Watch now », an invitation) and the reminders', outside couch mode.
            drawn.Add(await CheckKeyboardPlacesAsync(output));
            // What Mira says, at the window's top: in the middle, small, never over « Offline ».
            drawn.Add(await CheckNoticesAsync(output));
            // « Mode canapé »: full screen, zoomed, the arrows and a controller anywhere on the screen.
            drawn.Add(await CheckCouchAsync(output));
            // Every component in every state (30-components), each read against its tokens.
            drawn.Add(await CheckComponentGalleryAsync(output));
            // The menu of the notification area (« Carte »): its three states, above a taskbar at the bottom of the screen.
            drawn.Add(await CheckTrayMenuAsync(output));
            // Mira's opening (« Le m prend sa place »): moment by moment, the mark to the rail, the tile onto Accueil.
            drawn.Add(await CheckOpeningAsync(output));
            await File.WriteAllLinesAsync(Path.Combine(output, "sizes.txt"), drawn);
            await File.WriteAllTextAsync(Path.Combine(output, "gallery-result.txt"), $"PASS: {16 + drawn.Count} application views; built-in fictional catalogue; no account, server or personal media used.");
        }
        catch (Exception ex)
        {
            // The message names the view and the sizes; the gallery only ever shows the fictional catalogue.
            await File.WriteAllTextAsync(Path.Combine(output, "gallery-result.txt"), $"FAIL: {ex.GetType().Name}: {ex.Message}");
            Environment.ExitCode = 1;
        }
        finally { Close(); }
    }

    /// <summary>The page's buttons that the demo leaves out (a group, this PC, Jellyfin's files, TorLink), as they read.</summary>
    private void ShowEveryDetailAction()
    {
        DetailPlay.Content = ActionLabel("play", L("Reprendre", "Resume")); DetailRestart.Visibility = Visibility.Visible;
        TogetherButton.Content = ActionLabel("users", L("Regarder ensemble", "Watch together"));
        ShowState(OfflineButton, "offline", true, L("Sur ce PC", "On this PC"), L("Sur ce PC · 4,2 Go. Clique pour le retirer", "On this PC · 4.2 GB. Click to remove it"));
        TogetherButton.Visibility = OfflineButton.Visibility = FilesButton.Visibility = Visibility.Visible;
    }

    /// <summary>The Windows account of the captures' sample paths.</summary>
    private static string You => L("Toi", "You");

    /// <summary>
    /// The Downloads page at rest, each state at each size: the pictures and the posters fit their one row, the queue only
    /// with a line, « Search » only with words, the server PC's line at its right place; and the window of « Search name… ».
    /// </summary>
    private async Task<List<string>> CheckDownloadsAtRestAsync(string output, Func<(int Width, int Height, string Name), string, FrameworkElement?, FrameworkElement?, Task> at)
    {
        // Every state looked at, then all that is wrong said at once.
        List<string> drawn = [], wrong = [];
        (int, int, string)[] sizes = [(1920, 1032, "1080p-100"), (1347, 851, "175"), (960, 600, "minimum")];
        async Task Rest(string name, (int, int, string) size, bool queue, bool searches)
        {
            await at(size, name, null, ServerDownloadsPanel);
            var page = ServerDownloadsPanel.ActualWidth;
            var cards = ServerFollows.Children.OfType<FollowCard>().ToList(); var posters = ServerPlaced.Children.OfType<Button>().ToList();
            double Right(FrameworkElement x) => x.TransformToAncestor(ServerDownloadsPanel).TransformBounds(new Rect(x.RenderSize)).Right;
            double Top(FrameworkElement x) => x.TransformToAncestor(ServerPlaced).Transform(default).Y;
            var (columns, _) = RemoteBoard.FollowRow(page);
            if (cards.Count != 3 || Right(cards[Math.Min(columns, 3) - 1]) > page + 1 || posters.Count == 0 || posters.Any(x => Right(x) > page + 1 || Math.Abs(Top(x) - Top(posters[0])) > 1))
                wrong.Add($"{name} at {size.Item3} ({page:0} px of page): {cards.Count} series, {posters.Count} posters on {posters.Select(Top).Distinct().Count()} row(s), the last ending at {posters.Select(Right).DefaultIfEmpty().Max():0}.");
            if (ServerQueueSection.IsVisible != queue || ServerSearchButton.IsVisible || !ServerAddButton.IsVisible || TorLinkStatusPill.IsVisible || !ServerPlaceState.IsVisible || TorLinkSubtitle.IsVisible || ServerFollowsNext.Text.Length > 0 != searches)
                wrong.Add($"{name} at {size.Item3}: queue {ServerQueueSection.IsVisible}, « Search » {ServerSearchButton.IsVisible}, « + » {ServerAddButton.IsVisible}, pill {TorLinkStatusPill.IsVisible}, head « {ServerPlaceState.Text} », line under the title {TorLinkSubtitle.IsVisible}, next search « {ServerFollowsNext.Text} ».");
            // Each download under way says how long is left, at every width (Dell, 2026-12-25: never on its small screen).
            if (queue && _serverStatus!.Downloads.Where(x => x.Status == "downloading").Select(RemoteLines.Left).Where(x => !Descendants<TextBlock>(ServerQueueSection).Any(t => t.IsVisible && t.Text == x)).ToList() is { Count: > 0 } unsaid)
                wrong.Add($"{name} at {size.Item3}: the queue doesn't say « {string.Join(" », « ", unsaid)} ».");
            if (cards.Count > 0 && posters.Count > 0) drawn.Add($"{name}-{size.Item3}: page {page:0} px, {columns} columns of {cards[0].ActualWidth:0}, posters {posters.Count} of {posters[0].ActualWidth:0}, rest {ServerRestScroll.ExtentHeight:0}/{ServerRestScroll.ViewportHeight:0} px high; « {cards[0].Line} »");
        }
        await AtAnySizeAsync(async () =>
        {
            foreach (var size in sizes)
            {
                ShowServerDownloadsSample(queue: false); await Rest("20-downloads-rest", size, queue: false, searches: true);
                ShowServerDownloadsSample(); await Rest("20-downloads-server", size, queue: true, searches: true);
                ShowServerDownloadsSample(seasons: true); AssertQueueWhole(ServerQueue, $"at {size.Item3}");
            }
            // The arrows never stop on a series' « ⋮ »: → the next series, ↓ and ↑ leave the row, from « ⋮ » too (Dell, 2026-12-24).
            ShowServerDownloadsSample(queue: false); await at(sizes[1], "20-downloads-keys", null, null);
            var row = ServerFollows.Children.OfType<FollowCard>().ToList();
            void Press(Key key) => (Keyboard.FocusedElement as UIElement)?.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this)!, 0, key) { RoutedEvent = PreviewKeyDownEvent });
            Activate(); row[0].Card.Focus(); await Task.Delay(100);
            if (row[0].Card.IsFocused)
            {
                Press(Key.Right); if (!row[1].Card.IsFocused) wrong.Add("→ from a series followed does not go to the next one.");
                foreach (var from in new[] { row[1].Card, row[1].More })
                {
                    from.Focus(); Press(Key.Up);
                    if (Keyboard.FocusedElement is not UIElement above || above.IsDescendantOf(ServerFollows)) wrong.Add($"↑ from {(from == row[1].Card ? "a series followed" : "its « ⋮ »")} stays in the row.");
                }
            }
            else drawn.Add("INFO: no keyboard focus on this screen, the arrows of the series followed not tried");
            ShowServerDownloadsSample(queue: false, closed: true); await Rest("20-downloads-closed", sizes[1], queue: false, searches: false);
            ShowServerBoardForCheck(new RelayStatus(null, [], [], [], [], []), DateTimeOffset.UtcNow); await at(sizes[2], "20-downloads-never", null, ServerDownloadsPanel);
            if (!ServerResultsEmpty.IsVisible || ServerFollowsSection.IsVisible || ServerPlacedSection.IsVisible) wrong.Add("A page with nothing: its help is not the only thing under the field.");
            // « Search name… », its small window under the series, inside Mira's.
            ShowServerDownloadsSample(queue: false); Width = sizes[2].Item1; Height = sizes[2].Item2;
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle); UpdateLayout();
            var card = ServerFollows.Children.OfType<FollowCard>().Last(); card.MenuOpen = true;
            var popup = EditFollowQuery(card.Card, card.Follow); var body = (FrameworkElement)popup.Child;
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle); UpdateLayout();
            var root = (FrameworkElement)Content; var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(root);
            var corner = card.Card.TransformToAncestor(root).Transform(default); var offset = MissingMenuPlace(card.Card, new Size(body.ActualWidth * dpi.DpiScaleX, body.ActualHeight * dpi.DpiScaleY));
            var place = new Rect(corner.X + offset.X / dpi.DpiScaleX, corner.Y + offset.Y / dpi.DpiScaleY, body.ActualWidth, body.ActualHeight);
            await CaptureAsync(output, "20c-downloads-name-minimum", popup: (body, place.TopLeft));
            if (place.Left < -1 || place.Top < TitleHeight - 1 || place.Right > root.ActualWidth + 1 || place.Bottom > root.ActualHeight + 1) wrong.Add($"« Search name… » leaves Mira's window: {place} in {root.ActualWidth:0} × {root.ActualHeight:0}.");
            popup.IsOpen = false; card.MenuOpen = false;
        });
        if (wrong.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, wrong));
        return drawn;
    }

    /// <summary>The Downloads page as the captures fill it, no relay asked (<paramref name="status"/>: what it shows).</summary>
    private void ShowServerBoardForCheck(RelayStatus status, DateTimeOffset now)
    {
        _serverScreen = true; TorLinkStatusPill.Visibility = Visibility.Collapsed;
        DownloadersPanel.Visibility = TorLinkTerminalHost.Visibility = Visibility.Collapsed;
        DownloadersButton.Visibility = TorLinkFolderButton.Visibility = TorLinkSettingsButton.Visibility = TorLinkKeysHint.Visibility = TorLinkViewButton.Visibility = Visibility.Collapsed;
        ServerDownloadsPanel.Visibility = Visibility.Visible; ServerDownloadsPanel.Opacity = 1;
        RenderServerStatus(status, now);
    }

    /// <param name="queue">Something coming, or the page at rest.</param>
    /// <param name="closed">Mira closed on the server PC.</param>
    /// <summary>Of each row, what tells it apart (« S03 ») and why it stopped, read to their end.</summary>
    private void AssertQueueWhole(Panel rows, string when)
    {
        UpdateLayout();
        var names = Descendants<NameRow>(rows).Where(x => x.IsVisible).ToList();
        if (names.Count < 2) throw new InvalidOperationException($"The queue {when}: {names.Count} rows with an episode or a season.");
        if (names.FirstOrDefault(x => x.PartCut) is { } lost) throw new InvalidOperationException($"The queue {when}: the season of « {lost.ToolTip} » is cut.");
        foreach (var said in Descendants<TextBlock>(rows).Where(x => x.IsVisible && x.TextWrapping == TextWrapping.Wrap && x.Text.Length > 0))
        {
            var whole = Copy(said, said.Text); whole.Measure(new Size(said.ActualWidth, double.PositiveInfinity));
            if (whole.DesiredSize.Height > said.ActualHeight + 1) throw new InvalidOperationException($"The queue {when}: « {said.Text} » is cut, {said.ActualHeight:0} of {whole.DesiredSize.Height:0} px.");
        }
    }
    private void ShowServerDownloadsSample(bool queue = true, bool closed = false, bool seasons = false)
    {
        const long GiB = 1L << 30, MiB = 1L << 20, TiB = 1L << 40;
        var now = DateTimeOffset.UtcNow;
        static string Hash(char c) => new(c, 40);
        // Fictional names only; no picture (Jellyfin is not asked in the demo): each line its plain tile.
        const string next = "Les.Etoiles.du.Nord.S01E04.MULTI.1080p.WEB-DL.H264-NOTAG";
        List<RelayFollow> follows =
        [
            new("f1", "s1", "Les Étoiles du Nord", null, now.AddDays(-40), now.AddHours(-2), now.AddHours(4), false, new FollowNote("found", "S01E04"), "S01E03",
                [new("S01E04", next, now.AddHours(-1))], [], new RelayAiring("S01E05", now.AddDays(1))),
            new("f2", "s2", "Brume", "Brume (2024)", now.AddDays(-90), now.AddHours(-3), now.AddHours(3), false, new FollowNote("nothing", "S02E08"), "S02E08",
                [new("S02E08", "Brume.2024.S02E08.1080p.WEB-DL-NOTAG", now.AddDays(-6))], [], new RelayAiring("S02E09", now.AddDays(5))),
            new("f3", "s3", "Ville Haute", null, now.AddDays(-12), now.AddMinutes(-20), now.AddHours(6), false, new FollowNote("found", "S01E07"), "S01E06",
                [], [new("p1", "S01E07", "Ville.Haute.S01E07.1080p.WEB.H264-NOTAG", 14 * GiB / 10, "waiting", now.AddMinutes(8), null)], null),
        ];
        if (!queue) follows = [.. follows.Select(x => x with { Picks = [], Note = new FollowNote("nothing", x.Latest) })];
        var status = new RelayStatus(new("SALON-PC", !closed, closed ? now.AddHours(-3) : now, !closed, null, Free: 5 * TiB + 4 * TiB / 10),
            [new("r1", "La.Riviere.Lente.2021.1080p.BluRay.x264-NOTAG", 9 * GiB / 2, Hash('b'), "waiting", null, now)], [],
            [new(Hash('a'), next, "downloading", 41, 9 * MiB, 34, 29 * GiB / 10, 12 * GiB / 10, 190),
             new(Hash('e'), "Les.Jardins.Suspendus.2019.2160p.UHD.BluRay.x265.10bit.HDR-NOTAG", "downloading", 12, 5 * MiB, 18, 22 * GiB, 26 * GiB / 10, 3900),
             new(Hash('c'), "La.Maison.du.Lac.2023.1080p.BluRay.x265.10bit-NOTAG", "paused", 63, 0, 0, 4 * GiB, 5 * GiB / 2)],
            [new(Hash('d'), "Le Dernier Phare", L("disponible dans Jellyfin", "available in Jellyfin"), null, true),
             new(Hash('f'), "Les Étoiles du Nord · S01E03", L("disponible dans Jellyfin", "available in Jellyfin"), null, true),
             new(Hash('g'), "Papier Lune", L("disponible dans Jellyfin", "available in Jellyfin"), null, true),
             new(Hash('h'), "Brume · S02E08", L("disponible dans Jellyfin", "available in Jellyfin"), null, true),
             new(Hash('i'), "Le Col", L("disponible dans Jellyfin", "available in Jellyfin"), null, true),
             .. "jklmnop".Select((x, i) => new RelayPlaced(Hash(x), L($"Film rangé {i + 1}", $"Sorted movie {i + 1}"), L("disponible dans Jellyfin", "available in Jellyfin"), null, true))], follows);
        if (seasons) status = status with
        {
            Downloads =
            [
                new(Hash('a'), "The.Cartographer.of.the.Northern.Sea.S03.COMPLETE.1080p.WEB.h264-NOTAG", "downloading", 41, 9 * MiB, 34, 29 * GiB, 12 * GiB, 190),
                new(Hash('e'), "[NoTag] Cartographer of the Northern Sea - 1071 (1080p) [ABCD1234].mkv", "paused", 63, 0, 0, 2 * GiB, GiB),
                new(Hash('c'), "The.Cartographer.of.the.Northern.Sea.S04.COMPLETE.1080p.WEB.h264-NOTAG", "failed", 12, 0, 0, 29 * GiB, 3 * GiB, null, "ENOSPC: no space left on device"),
            ]
        };
        ShowServerBoardForCheck(queue ? status : status with { Requests = [], Downloads = [] }, now);
    }

    private void ShowServerSearchSample()
    {
        const long GiB = 1L << 30;
        ServerQueryBox.Text = "Les Étoiles du Nord";
        ShowServerHits("sample", "Les Étoiles du Nord",
        [
            new("1", "Les.Etoiles.du.Nord.S01E05.MULTI.1080p.WEB-DL.H264-NOTAG", 3 * GiB / 2, 85, 4, "1337x", null, "tv"),
            new("2", "Les Etoiles du Nord S01E05 1080p WEBRip x265-PLUME", 9 * GiB / 10, 240, 9, "tpb", null, "tv"),
            new("3", "Les.Etoiles.du.Nord.S01E05.2160p.WEB-DL.DV.HEVC-NOTAG", 6 * GiB, 30, 2, "1337x", null, "tv"),
            new("4", "Les.Etoiles.du.Nord.S01E04.MULTI.1080p.WEB-DL.H264-NOTAG", 3 * GiB / 2, 60, 3, "1337x", null, "tv"),
            new("5", "Les.Etoiles.du.Nord.S01E04.VOSTFR.720p.HDTV.x264-NOTAG", 7 * GiB / 10, 12, 1, "tpb", null, "tv"),
            new("6", "Les.Etoiles.du.Nord.S01.COMPLETE.MULTI.1080p.WEB-DL.x264-NOTAG", 9 * GiB, 20, 5, "1337x", null, "tv"),
        ]);
    }
}
