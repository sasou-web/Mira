using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.Family;
using Mira.Core.TorLink;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// The README's captures (--readme-gallery): the real window signed in to a real Jellyfin, the one of
    /// tools/gallery/setup.mjs (the demonstration library of tools/banner/media.sh and its TMDb artwork), named by MIRA_GALLERY_SERVER, _USER and _PASSWORD.
    /// Drawn at twice the window's size, artwork decoded for it, for screens of any density.
    /// </summary>
    private async Task RunReadmeGalleryAsync()
    {
        var output = Path.GetFullPath(_args[Array.IndexOf(_args, "--readme-gallery") + 1]); Directory.CreateDirectory(output);
        try
        {
            var server = Environment.GetEnvironmentVariable("MIRA_GALLERY_SERVER"); var user = Environment.GetEnvironmentVariable("MIRA_GALLERY_USER");
            var password = Environment.GetEnvironmentVariable("MIRA_GALLERY_PASSWORD");
            if (_demo || string.IsNullOrEmpty(server) || string.IsNullOrEmpty(user) || password is null || !_args.Contains("--data"))
                throw new InvalidOperationException("The README's captures need MIRA_GALLERY_SERVER, _USER and _PASSWORD, an isolated --data profile and no demo.");
            _fallbackRefresh.Stop(); _searchTimer.Stop(); Width = 1440; Height = 900; _artworkScale = 2;
            // The library's placeholder videos weigh a few megabytes: no size on the pages.
            TitleStorage.Shown = false;
            Connection connection;
            using (var client = new JellyfinClient(new(server, "", user, "", _profile.DeviceId))) connection = await client.LoginAsync(user, password);
            _profile.SaveConnection(connection);
            await ActivateConnectionAsync(connection);
            WhatsNewOverlay.Visibility = WelcomeOverlay.Visibility = GuideOverlay.Visibility = LoginOverlay.Visibility = Visibility.Collapsed;
            async Task Shot(string name) { Keyboard.ClearFocus(); await ArtworkAsync(); await CaptureAsync(output, name, 2); }

            await Shot("windows-home");
            // A release banner's own title (MIRA_GALLERY_PAGE, its name: tools/banner/plan.mjs's PAGES), else the film resumed.
            var film = Environment.GetEnvironmentVariable("MIRA_GALLERY_PAGE") is { Length: > 0 } page ? await GalleryTitleAsync(page)
                : _catalog.Resume.FirstOrDefault(x => x.Type == "Movie") ?? throw new InvalidOperationException("No film in « Continuer à regarder ».");
            // Its logo read first: on a slow runner it came after DetailLogoWait and the page kept its bare name (0.9.34's banner).
            if (_images is { } pictures) await Task.WhenAll(pictures.GetAsync(film, true), pictures.LogoAsync(film));
            await ShowDetailsAsync(film); await Shot("windows-film");
            DetailOverlay.Visibility = Visibility.Collapsed;
            ResetFilters(); _catalog.View = "Series"; await NavigateLibraryAsync();
            var series = _catalog.Items.FirstOrDefault(x => x.Type == "Series" && x.Name == "Arcane") ?? _catalog.Items.FirstOrDefault(x => x.Type == "Series") ?? throw new InvalidOperationException("No series in the library.");
            await ShowDetailsAsync(series);
            // Scrolled to its episodes, which the README's caption shows.
            DetailScroll.UpdateLayout(); SmoothScroll.Jump(DetailScroll, Math.Max(0, EpisodesHead.TranslatePoint(new Point(0, 0), DetailScroll).Y + DetailScroll.VerticalOffset - 90));
            await Shot("windows-series");
            // A season's subtitles (0.9.17, banner only): its pack's window open over the page, as a .zip of its subtitles fills it.
            if (Environment.GetEnvironmentVariable("MIRA_GALLERY_BANNER") == "1") await SeasonSubtitlesShotAsync(output, series);
            DetailOverlay.Visibility = Visibility.Collapsed;
            ResetFilters(); _catalog.View = "Movie"; await NavigateLibraryAsync(); SmoothScroll.Jump(LibraryScroll);
            await Shot("windows-films");
            // Before the banner's screens: its player would cover the window.
            Settings_Click(this, new()); SelectSettingsTab("subtitles"); await Shot("windows-subtitles");
            AutoSaveSettings(); SettingsOverlay.Visibility = Visibility.Collapsed;
            // The release banners' own screens (gallery.yml for banner.yml), never the README's.
            if (Environment.GetEnvironmentVariable("MIRA_GALLERY_BANNER") == "1")
            {
                // The films further down, a wall of posters without the page's head.
                LibraryScroll.UpdateLayout(); SmoothScroll.Jump(LibraryScroll, 560); await Task.Delay(600);
                await Shot("windows-films-more");
                SmoothScroll.Jump(LibraryScroll);
                await BannerShotsAsync(output, Shot);
            }
            await File.WriteAllTextAsync(Path.Combine(output, "gallery-result.txt"), $"PASS: Mira signed in to {server} as {user}.");
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(Path.Combine(output, "gallery-result.txt"), $"FAIL: {ex.GetType().Name}: {ex.Message}");
            Environment.ExitCode = 1;
        }
        finally { Close(); }
    }
    /// <summary>
    /// « Sous-titres d'une saison » (windows-season-subtitles, 0.9.17): the window of a pack of French subtitles for the season
    /// shown, every episode but the last found from its file's name, the last file (« Finale ») in orange with its list.
    /// Opened as AddSeasonSubtitlesAsync opens it, without the file picker; nothing is sent.
    /// </summary>
    private async Task SeasonSubtitlesShotAsync(string output, MediaItem series)
    {
        if ((SeasonSelector.SelectedItem as ComboBoxItem)?.Tag is not EpisodePage { Absent: false } page || _client is not { } client)
            throw new InvalidOperationException($"No season of {series.Name} to add subtitles to.");
        var episodes = SeasonEpisodes(page.Season).ToList();
        if (episodes.Count < 4) throw new InvalidOperationException($"{series.Name}'s season {page.Season} has {episodes.Count} episodes: too few for the pack's window.");
        var dotted = string.Concat(series.Name.Where(c => char.IsLetterOrDigit(c) || c == ' ')).Replace(' ', '.');
        var cue = System.Text.Encoding.UTF8.GetBytes("1\n00:00:01,000 --> 00:00:03,000\nBonsoir.\n");
        List<PackFile> files = [.. episodes.SkipLast(1).Select(x => new PackFile($"{dotted}.S{page.Season:00}E{x.IndexNumber:00}.1080p.WEB.fr.srt", cue)), new($"{dotted} - Finale.fr.srt", cue)];
        var matches = SeasonSubtitles.Match(files, episodes, page.Season, SeasonSubtitles.Before(_episodes, page.Season), "fre");
        SeasonMoreButton.Visibility = Visibility.Visible; UpdateLayout();
        OpenPackPopup(client, series, page.Season, episodes, matches);
        try
        {
            var popup = _packPopup ?? throw new InvalidOperationException("The pack's window did not open.");
            var body = (FrameworkElement)popup.Child;
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); UpdateLayout();
            FitMissingMenu(SeasonMoreButton, (Squircle)body); NudgeMissingMenu(popup);
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); UpdateLayout();
            Keyboard.ClearFocus(); await ArtworkAsync();
            // Where Mira asks WPF to put it, from its button (as the magnet link's gallery): WPF keeps a popup on the screen.
            var root = (FrameworkElement)Content; var dpi = VisualTreeHelper.GetDpi(root);
            var anchor = SeasonMoreButton.TransformToAncestor(root).Transform(new Point(0, 0));
            var offset = MissingMenuPlace(SeasonMoreButton, new Size(body.ActualWidth * dpi.DpiScaleX, body.ActualHeight * dpi.DpiScaleY));
            await CaptureAsync(output, "windows-season-subtitles", 2, (body, new Point(anchor.X + offset.X / dpi.DpiScaleX, anchor.Y + offset.Y / dpi.DpiScaleY)));
        }
        finally { if (_packPopup is { } open) open.IsOpen = false; }
    }
    /// <summary>
    /// « Who's watching? » (windows-family, 0.9.15): the home turned on by the gallery's administrator through Mira's
    /// extension (gallery.yml puts it in Jellyfin's plugins), the four accounts setup.mjs made offered, one with a PIN,
    /// joined by its password as a device of the home would, then the hall shown. Nothing saved in the profile.
    /// </summary>
    private async Task FamilyShotAsync(Func<string, Task> shot)
    {
        if (_client is not { } admin) throw new InvalidOperationException("Not signed in.");
        const string password = "mira-gallery-home";
        await admin.HomeSetPasswordAsync(password);
        var settings = await admin.HomeSettingsAsync() ?? throw new InvalidOperationException("No home: is Mira's extension in Jellyfin's plugins?");
        var accounts = settings.Profiles.Where(x => !x.Admin && !x.Disabled).OrderBy(x => x.Name, StringComparer.Ordinal).ToList();
        if (accounts.Count < 4) throw new InvalidOperationException($"{accounts.Count} accounts for the home: did setup.mjs make them (MIRA_GALLERY_FAMILY)?");
        foreach (var account in accounts) await admin.HomeOfferAsync(account.Id, true);
        await admin.HomeSetPinAsync(accounts[^1].Id, "2468");
        using var client = HomeClient(admin.Connection.Server);
        var joined = await client.HomeJoinAsync(password, _profile.DeviceId, HomeText.DeviceName("Mira", Environment.MachineName));
        var order = new[] { "Alex", "Sam", "Lou", "Noa" };
        var profiles = joined.Profiles.OrderBy(x => Array.IndexOf(order, x.Name) is var i and >= 0 ? i : order.Length).ToList();
        _home = new HomeMembership { Server = admin.Connection.Server, Name = admin.Connection.UserName, Token = joined.Token, DeviceId = joined.DeviceId, Profiles = profiles };
        try
        {
            ShowHall(); await Task.Delay(2500);
            Keyboard.ClearFocus(); await Task.Delay(300);
            await shot("windows-family");
        }
        finally { FamilyOverlay.Visibility = Visibility.Collapsed; _home = null; _familyFaces.Clear(); }
    }

    /// <summary>
    /// The screens only a release's banner shows (tools/banner/plan.mjs): the films' filters open, a series' missing
    /// episodes at their place (Invincible's, from tools/web/fake-tvdb), a saga's page (windows-shelf), the mini-player out against the right edge over
    /// Home, its controls shown, playing a film whose video gallery.yml made of its backdrop (libmpv as Mira installs it),
    /// then the player whole (windows-player). Settings too: The essentials, Security, Privacy and Discord.
    /// </summary>
    private async Task BannerShotsAsync(string output, Func<string, Task> shot)
    {
        FiltersToggle_Click(this, new()); await shot("windows-filters"); CloseFilters();

        ResetFilters(); _catalog.View = "Series"; await NavigateLibraryAsync();
        var series = _catalog.Items.FirstOrDefault(x => x.Type == "Series" && string.Equals(x.Name, "Invincible", StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException("No series named Invincible in the library.");
        await ShowDetailsAsync(series);
        for (var i = 0; i < 100 && _seriesVirtuals.Count == 0; i++) await Task.Delay(200);
        if (_seriesVirtuals.Count == 0) throw new InvalidOperationException("No missing episode of Invincible: is tools/web/fake-tvdb in Jellyfin's plugins?");
        await Task.Delay(300);
        DetailScroll.UpdateLayout(); SmoothScroll.Jump(DetailScroll, Math.Max(0, EpisodesHead.TranslatePoint(new Point(0, 0), DetailScroll).Y + DetailScroll.VerticalOffset - 90));
        await shot("windows-missing");
        DetailOverlay.Visibility = Visibility.Collapsed;

        // « L'étagère » (0.9.13): the page of the saga with the most titles Jellyfin made of the library's films (Mad Max's
        // five, tools/banner/media.sh), from Movies, which the rail then shows as the page left.
        ResetFilters(); _catalog.View = "Movie"; await NavigateLibraryAsync();
        IReadOnlyList<CollectionShelf.Shelf> shelves = _client is { } client ? (await GroupingAsync(client)).Shelves : [];
        var shelf = shelves.FirstOrDefault() ?? throw new InvalidOperationException("No saga grouped: did Jellyfin gather the library's films into sagas?");
        await ShowShelfAsync(CollectionShelf.Card(shelf)); await Task.Delay(1500);
        await shot("windows-shelf");
        ShelfOverlay.Visibility = Visibility.Collapsed;

        await DownloadsShotAsync(shot);
        await FamilyShotAsync(shot);

        // Settings: General, Security, Privacy, then Discord and its live preview of the card: before the player, which
        // would cover the window.
        Settings_Click(this, new()); SelectSettingsTab("general"); await Task.Delay(1500);
        await shot("windows-settings");
        // Settings → Server → Security (0.9.16), read for the gallery's administrator through Mira's extension: the home's
        // profiles offered just before, the devices the gallery signed in.
        await ReadSecurityAsync(again: true); SelectSettingsTab("security"); await Task.Delay(2000);
        await shot("windows-security");
        SelectSettingsTab("privacy"); await Task.Delay(1500);
        await shot("windows-privacy");
        SelectSettingsTab("discord"); await Task.Delay(1500);
        await shot("windows-discord");
        AutoSaveSettings(); SettingsOverlay.Visibility = Visibility.Collapsed;

        // The film whose video gallery.yml made of its backdrop (MIRA_GALLERY_PLAYING, its name), resumed or not.
        var film = await GalleryTitleAsync(Environment.GetEnvironmentVariable("MIRA_GALLERY_PLAYING") is { Length: > 0 } named ? named : "Across the Spider-Verse", "Movie");
        _catalog.View = "home"; _catalog.ParentId = null; await NavigateLibraryAsync(); SmoothScroll.Jump(LibraryScroll);
        _settings.Volume = 0; VolumeSlider.Value = 0;
        // The pointer resting on it, as far as the mini-player knows: it stays out, its controls with it.
        _miniPointerForCheck = () => true;
        try
        {
            await PlayAsync(film);
            for (var i = 0; i < 300 && (!_loaded || _videoWaits || _lights is not null); i++) await Task.Delay(100);
            if (!_loaded || _mpv is null || _videoWaits) throw new InvalidOperationException("The film did not start: is libmpv in the profile (tools/mpv-engine.ps1)?");
            _mpv.Set("pause", "yes"); await Task.Delay(400);
            SetMiniPlayer(true); UpdateLayout(); await Task.Delay(600);
            if (!_miniPlayer || _miniTucked) throw new InvalidOperationException("The mini-player is not out against the edge.");
            ShowPlayerControls(); _lastPlayerInteraction = DateTimeOffset.UtcNow.AddMinutes(5);
            Keyboard.ClearFocus(); await ArtworkAsync();
            await CaptureWithVideoAsync(output, "windows-mini");
            // The player whole, paused, its controls shown: the line above the time says when the film ends (« Ends at »).
            SetMiniPlayer(false); UpdateLayout(); await Task.Delay(1200);
            if (_miniPlayer) throw new InvalidOperationException("The player did not come back from the mini-player.");
            ShowPlayerControls(); _lastPlayerInteraction = DateTimeOffset.UtcNow.AddMinutes(5);
            Keyboard.ClearFocus(); await ArtworkAsync();
            await CaptureWithVideoAsync(output, "windows-player");
        }
        finally { _miniPointerForCheck = null; }
    }
    /// <summary>
    /// The Downloads page « Régie » (windows-downloads) as the server PC of a real home would fill it, on the README's
    /// library: the posters are this Jellyfin's, the releases' names, sizes, speeds and dates those of real downloads of
    /// such titles (no relay is asked; the banner's videos are tiny black files, never their sizes).
    /// </summary>
    private async Task DownloadsShotAsync(Func<string, Task> shot)
    {
        ResetFilters(); _catalog.View = "Series"; await NavigateLibraryAsync();
        var series = _catalog.Items.Where(x => x.Type == "Series").ToList();
        ResetFilters(); _catalog.View = "Movie"; await NavigateLibraryAsync();
        var films = _catalog.Items.Where(x => x.Type == "Movie").ToList();
        static MediaItem Named(List<MediaItem> items, string name) =>
            items.FirstOrDefault(x => x.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException($"No title named {name} in the library.");
        var (invincible, samurai, robots) = (Named(series, "Invincible"), Named(series, "Blue Eye Samurai"), Named(series, "Love, Death"));
        var spirited = Named(films, "Spirited Away");
        const long GiB = 1L << 30, MiB = 1L << 20, TiB = 1L << 40;
        var now = DateTimeOffset.UtcNow;
        static string Hash(char c) => new(c, 40);
        const string taken = "Invincible.S01E04.1080p.AMZN.WEB-DL.DDP5.1.H.264-FLUX";
        const string pack = "Love.Death.and.Robots.S01.1080p.NF.WEB-DL.DDP5.1.x264-NTb";
        List<RelayFollow> follows =
        [
            new("f1", invincible.Id, "Invincible", null, now.AddDays(-21), now.AddMinutes(-25), now.AddHours(2), false, new FollowNote("found", "S01E05"), "S01E03",
                [new("S01E04", taken, now.AddMinutes(-25))], [new("p1", "S01E05", "Invincible.S01E05.1080p.AMZN.WEB-DL.DDP5.1.H.264-FLUX", 1652 * MiB, "waiting", now.AddMinutes(7), null)], null),
            new("f2", samurai.Id, "Blue Eye Samurai", null, now.AddDays(-48), now.AddHours(-3), now.AddHours(3), false, new FollowNote("nothing", "S01E03"), "S01E03",
                [new("S01E03", "Blue.Eye.Samurai.S01E03.1080p.NF.WEB-DL.DDP5.1.Atmos.H.264-FLUX", now.AddDays(-9))], [], new RelayAiring("S02E01", now.AddDays(4))),
        ];
        var status = new RelayStatus(new("LIVING-ROOM-PC", true, now, true, null, Follows: true, Replaces: true, Seasons: true, Free: 4 * TiB + 6 * TiB / 10),
            [new("r1", "Spirited.Away.2001.2160p.UHD.BluRay.x265.10bit.HDR.DTS-HD.MA.5.1-SWTYBLZ", 31 * GiB + 4 * GiB / 10, Hash('b'), "waiting", null, now.AddMinutes(-2), spirited.Id)], [],
            [new(Hash('a'), taken, "downloading", 64, 4 * MiB + MiB / 10, 37, 1618 * MiB, 1036 * MiB, 142),
             new(Hash('e'), pack, "downloading", 23, 8 * MiB + 4 * MiB / 10, 21, 9 * GiB + 8 * GiB / 10, 2 * GiB + 3 * GiB / 10, 940),
             new(Hash('c'), "Ponyo.2008.1080p.BluRay.x264.DTS-HD.MA.5.1-SbR", "paused", 63, 0, 0, 10 * GiB + 2 * GiB / 10, 6 * GiB + 4 * GiB / 10)],
            [.. films.Where(x => x.Name is "Flow" or "The Wild Robot" or "Suzume" or "Klaus").Select((x, i) => new RelayPlaced($"pl{i}", x.Name, L("disponible dans Jellyfin", "available in Jellyfin"), x.Id, true)),
             new("pl-inv", "Invincible · S01E03", L("disponible dans Jellyfin", "available in Jellyfin"), invincible.Id, true)],
            follows, [new("m1", robots.Id, 1, [], pack, 9 * GiB + 8 * GiB / 10, Hash('e'), "sent", null, now.AddMinutes(-40))]);
        TorLinkOverlay.Visibility = Visibility.Visible; TorLinkOverlay.Opacity = 1;
        ShowServerBoardForCheck(status, now);
        // Every poster asked of Jellyfin, then drawn.
        var ids = new[] { invincible.Id, samurai.Id, robots.Id, spirited.Id }.Concat(status.Placed.Select(x => x.ItemId!)).ToList();
        for (var i = 0; i < 100 && ids.Any(x => !_serverPosters.ContainsKey(x)); i++) await Task.Delay(100);
        await Task.Delay(1500);
        await shot("windows-downloads");
        HideServerDownloads(); TorLinkOverlay.Visibility = Visibility.Collapsed;
    }
    /// <summary>
    /// The window at twice its size with the mini-player's video in it: WPF does not draw mpv's own window, so mpv writes
    /// its frame, drawn where the video shows, under the player's surface and its buttons' row (a window of their own).
    /// </summary>
    private async Task CaptureWithVideoAsync(string directory, string name)
    {
        await CaptureAsync(directory, name, 2);
        var file = Path.Combine(directory, name + ".png"); var frameFile = Path.Combine(directory, name + "-frame.png");
        _mpv!.Command("screenshot-to-file", frameFile, "video");
        for (var i = 0; i < 100 && !File.Exists(frameFile); i++) await Task.Delay(100);
        await Task.Delay(300);
        static BitmapSource Read(string path)
        {
            var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.UriSource = new Uri(path); image.EndInit(); image.Freeze();
            return image;
        }
        var window = Read(file); var frame = Read(frameFile); File.Delete(frameFile);
        var root = Root; var size = new Size(root.ActualWidth, root.ActualHeight);
        var shell = new Rect(PlayerShell.TranslatePoint(new Point(), root), new Size(PlayerShell.ActualWidth, PlayerShell.ActualHeight));
        var surface = new Rect(PlayerSurface.TranslatePoint(new Point(), root), new Size(PlayerSurface.ActualWidth, PlayerSurface.ActualHeight));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(window, new Rect(size));
            var radius = _miniPlayer ? MiniRadius : 0;
            dc.PushClip(new RectangleGeometry(shell, radius, radius));
            dc.DrawRectangle(Brushes.Black, null, shell);
            var scale = Math.Min(shell.Width / frame.PixelWidth, shell.Height / frame.PixelHeight);
            var shown = new Size(frame.PixelWidth * scale, frame.PixelHeight * scale);
            dc.DrawImage(frame, new Rect(new Point(shell.X + (shell.Width - shown.Width) / 2, shell.Y + (shell.Height - shown.Height) / 2), shown));
            dc.DrawRectangle(new VisualBrush(PlayerSurface), null, surface);
            if (PlayerTransport.IsVisible)
            {
                var at = InSurface(PlayerTransport, new Point());
                dc.DrawRectangle(new VisualBrush(PlayerTransport), null, new Rect(new Point(surface.X + at.X, surface.Y + at.Y), PlayerTransport.RenderSize));
            }
            dc.Pop();
        }
        var dpi = VisualTreeHelper.GetDpi(root);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width * dpi.DpiScaleX * 2), (int)Math.Ceiling(size.Height * dpi.DpiScaleY * 2), dpi.PixelsPerInchX * 2, dpi.PixelsPerInchY * 2, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(file); encoder.Save(output);
    }
    /// <summary>
    /// No notice in the README's or a banner's pictures (<see cref="CaptureAsync"/>): the gallery's account is new, so Mira says
    /// what it does on its own, « Grouped 9 titles into 3 collections. [Undo] » the first time Movies groups its sagas
    /// (TellGroupedOnce), which stays 6 s or more over the page's bottom right (0.9.27's banner: over Kill Bill's buttons).
    /// Gone at once, its button unused, none left waiting under it.
    /// </summary>
    private void CloseNoticeForGallery()
    {
        _parkedNotices.Clear(); _noticeTimer.Stop(); _noticeSticky = false; _noticeAction = null;
        if (Notice.Visibility == Visibility.Visible) Motion.Hide(Notice);
    }
    /// <summary>A title of the gallery's library by its name (punctuation aside): in « Continue watching », else on its library's page.</summary>
    private async Task<MediaItem> GalleryTitleAsync(string name, string? type = null)
    {
        static string Letters(string text) => string.Concat(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant));
        var wanted = Letters(name);
        bool Kind(MediaItem x) => type is null || x.Type == type;
        // The same name first (« Blade Runner », never « Blade Runner 2049 »), then a name that holds it.
        if (_catalog.Resume.FirstOrDefault(x => Kind(x) && Letters(x.Name) == wanted) is { } resumed) return resumed;
        foreach (var view in type is null ? new[] { "Movie", "Series" } : new[] { type })
        {
            ResetFilters(); _catalog.View = view; await NavigateLibraryAsync();
            if (_catalog.Items.FirstOrDefault(x => Kind(x) && Letters(x.Name) == wanted) is { } item) return item;
        }
        if (_catalog.Resume.FirstOrDefault(x => Kind(x) && Letters(x.Name).Contains(wanted, StringComparison.Ordinal)) is { } near) return near;
        throw new InvalidOperationException($"No title named « {name} » in the library (tools/banner/media.sh).");
    }
    /// <summary>Every card on screen and the banner drawn, 20 s at most (a missing poster leaves its card as it is).</summary>
    private async Task ArtworkAsync()
    {
        await Dispatcher.InvokeAsync(LoadVisibleArtwork, DispatcherPriority.Loaded);
        await Task.Delay(300);
        var cards = new List<MediaCard>();
        void Walk(DependencyObject node)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is MediaCard card) cards.Add(card); else Walk(child);
            }
        }
        Walk(this);
        try { await Task.WhenAll(cards.Select(x => x.ImageReady).Append(_heroReady)).WaitAsync(TimeSpan.FromSeconds(20)); }
        catch (TimeoutException) { }
        await Task.Delay(1200);
    }
}
