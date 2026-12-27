using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.Sqlite;
using Mira.Core;
using Mira.Core.TorLink;

namespace Mira.Desktop;

/// <summary>
/// Throwaway (never on main): the same file is compiled into the published version's source and into the trial's. MIRA_TRIAL=make
/// signs in to a real Jellyfin and leaves what a person has; =look says what a Mira finds of it, one line per thing, so that the
/// lines of two versions can be compared; =column draws the queue beside a search in Mira's smallest window.
/// </summary>
public partial class MainWindow
{
    private async Task RunTrialAsync(string output)
    {
        var mode = Environment.GetEnvironmentVariable("MIRA_TRIAL"); var said = new List<string>(); var step = "start";
        var file = Path.Combine(output, $"{Environment.GetEnvironmentVariable("MIRA_TRIAL_NAME") ?? mode}.txt");
        async Task Until(string what, Func<bool> test, double seconds)
        {
            step = what;
            for (var timer = Stopwatch.StartNew(); !test(); await Task.Delay(100)) if (timer.Elapsed.TotalSeconds > seconds) throw new TimeoutException($"{what}: not within {seconds} s.");
        }
        async Task<Connection> Enter(string server, string user, string password)
        {
            Connection connection;
            using (var signIn = new JellyfinClient(new(server, "", user, "", _profile.DeviceId))) connection = await signIn.LoginAsync(user, password);
            _profile.SaveConnection(connection); await ActivateConnectionAsync(connection);
            WhatsNewOverlay.Visibility = WelcomeOverlay.Visibility = GuideOverlay.Visibility = LoginOverlay.Visibility = Visibility.Collapsed;
            await Until($"the first page of {user}", () => !_catalog.Loading && _catalog.Items.Count > 0, 90);
            return connection;
        }
        try
        {
            if (mode == "column") { await RunColumnAsync(output, said); return; }
            var server = Environment.GetEnvironmentVariable("MIRA_CHECK_SERVER") ?? throw new InvalidOperationException("MIRA_CHECK_SERVER");
            if (_demo || !_args.Contains("--data")) throw new InvalidOperationException("An isolated --data profile and no demo.");
            _fallbackRefresh.Stop(); _searchTimer.Stop(); Width = 1280; Height = 800;
            if (mode == "make")
            {
                // Two accounts opened on this PC: Sam signed out, then the administrator.
                await Enter(server, "Sam", "sam-check"); _profile.ClearConnection();
                await Enter(server, Environment.GetEnvironmentVariable("MIRA_CHECK_USER")!, Environment.GetEnvironmentVariable("MIRA_CHECK_PASSWORD")!);
                var client = _client!;
                _settings.Volume = 0; _settings.AutoNext = false; _settings.AutoSkip = false; _settings.HideSpoilers = true; _settings.ResumeBack = 10; _settings.SubtitleSize = 62;
                _settings.SubtitleBold = true; _settings.SubtitleHeight = 92; _settings.StillWatching = false; _settings.ShowProgress = false; _settings.PosterDensity = "Compact"; _settings.PartyName = "Alex";
                _profile.SaveSettings(_settings);
                step = "the titles";
                var films = (await client.BrowseAsync("Movie", limit: 50)).Items; var series = (await client.BrowseAsync("Series", limit: 50)).Items;
                if (films.Count < 2 || series.Count == 0) throw new InvalidOperationException($"{films.Count} films, {series.Count} series");
                var kept = films.OrderBy(x => x.RunTimeTicks ?? 0).First(); await KeepOfflineAsync([kept]);
                await Until("a film kept on this PC", () => CopyOf(kept.Id) is { Complete: true }, 180);
                // Played for a moment, then left: its place is in Mira's own store as on Jellyfin.
                var film = films.OrderByDescending(x => x.RunTimeTicks ?? 0).First();
                await PlayAsync(film, chosen: true); await Until("the film plays", () => _playing && _loaded && (_mpv?.Number("time-pos") ?? 0) > 6, 90);
                await StopPlaybackAsync(); ReturnToLibrary(); await Until("the player closed", () => !_playing && !_loaded, 30); await Task.Delay(3000);
                said.Add($"made: {kept.Name} kept, {film.Name} left on the way");
            }
            else
            {
                var saved = _profile.LoadConnection() ?? throw new InvalidOperationException("No session: a sign-in would be asked.");
                await ActivateConnectionAsync(saved);
                WhatsNewOverlay.Visibility = WelcomeOverlay.Visibility = GuideOverlay.Visibility = Visibility.Collapsed;
                if (LoginOverlay.Visibility == Visibility.Visible) throw new InvalidOperationException("The sign-in screen is shown: " + LoginError.Text);
                await Until("Home", () => !_catalog.Loading && _catalog.Items.Count > 0, 90);
            }
            await Until("the kept titles listed", () => _offline.Count > 0, 30); step = "what is there";
            var here = _client!.Connection;
            said.Add($"account: {here.UserName} ({here.UserId}) at {here.Server}, device {_profile.DeviceId}");
            said.Add("known accounts: " + string.Join(", ", _profile.LoadAccounts().Select(x => x.UserName).Order(StringComparer.Ordinal)));
            foreach (var choice in typeof(PlayerSettings).GetProperties().Where(x => x is { CanRead: true, CanWrite: true } && (x.PropertyType.IsPrimitive || x.PropertyType == typeof(string))).OrderBy(x => x.Name, StringComparer.Ordinal))
                said.Add($"setting {choice.Name}: {Convert.ToString(choice.GetValue(_settings), CultureInfo.InvariantCulture)}");
            foreach (var copy in _offline.OrderBy(x => x.Item.Id, StringComparer.Ordinal))
                said.Add($"kept: {copy.Item.Name}, {copy.Size} bytes, complete {copy.Complete}, its file there {File.Exists(copy.VideoPath) && new FileInfo(copy.VideoPath).Length == copy.Size}, subtitles {copy.Subtitles.Count(x => File.Exists(Path.Combine(copy.Folder, x.File)))}");
            foreach (var entry in _torlinkImporter?.Entries ?? []) said.Add($"download: {entry.Name}, {entry.State}, {entry.Title}, {entry.Files.Count} files, moved out {entry.MovedOut}");
            foreach (var played in _store!.RecentPlayback()) said.Add($"played: {played.Name}");
            foreach (var library in Directory.EnumerateFiles(_profile.DirectoryPath, "library-*.db").Order(StringComparer.Ordinal))
            {
                using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = library, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()); db.Open();
                using var read = db.CreateCommand(); read.CommandText = "SELECT item, ticks FROM progress ORDER BY item"; using var rows = read.ExecuteReader();
                while (rows.Read()) said.Add($"place: {rows.GetString(0)} at {rows.GetInt64(1)}");
            }
            foreach (var bad in Directory.EnumerateFiles(_profile.DirectoryPath, "*.bad*", SearchOption.AllDirectories)) said.Add("SET ASIDE AS DAMAGED: " + Path.GetFileName(bad));
            await ArtworkAsync(); await CaptureAsync(output, Path.GetFileNameWithoutExtension(file) + "-home");
            if (Environment.GetEnvironmentVariable("MIRA_TRIAL_PLAY") == "1")
            {
                var copy = _offline.First(x => x.Complete); await PlayAsync(copy.Item, chosen: true);
                await Until("the kept film plays", () => _playing && _loaded && (_mpv?.Number("time-pos") ?? 0) > 1, 60);
                said.Add($"PLAYED from this PC: {_playingCopy is not null}"); await StopPlaybackAsync(); ReturnToLibrary(); await Task.Delay(1500);
            }
            said.Add("DONE");
        }
        catch (Exception ex) { said.Add($"FAIL {step}: {ex}"); Environment.ExitCode = 1; }
        finally { File.WriteAllLines(file, said); Close(); }
    }

    /// <summary>The queue beside a search at 960 × 600: two episodes of an anime numbered since its start, a film, a season.</summary>
    private async Task RunColumnAsync(string output, List<string> said)
    {
        const long GiB = 1L << 30, MiB = 1L << 20; static string Hash(char c) => new(c, 40); var now = DateTimeOffset.UtcNow;
        _fallbackRefresh.Stop(); _searchTimer.Stop(); _client = null;
        WhatsNewOverlay.Visibility = WelcomeOverlay.Visibility = GuideOverlay.Visibility = LoginOverlay.Visibility = Visibility.Collapsed;
        TorLinkOverlay.Visibility = Visibility.Visible; TorLinkOverlay.Opacity = 1; ShowDownloaders(true);
        foreach (var plays in new[] { false, true })
        foreach (var (name, title) in new[] { ("long", "Cartographer of the Northern Sea"), ("short", "Lantern Coast") })
        {
            _playsForCheck = plays; Width = 960; Height = 600;
            ShowServerDownloadsSample(); ShowServerSearchSample();
            ShowServerBoardForCheck(new RelayStatus(new("SALON-PC", true, now, true, null, Free: 5L << 40), [], [],
            [
                new(Hash('a'), $"[NoTag] {title} - 1071 (1080p) [ABCD1234].mkv", "downloading", 41, 114 * MiB, 128, 2 * GiB, GiB, 290),
                new(Hash('e'), $"[NoTag] {title} - 1072 (1080p) [ABCD1235].mkv", "downloading", 7, 9 * MiB, 34, 2 * GiB, GiB / 8, 3900),
                new(Hash('b'), $"[NoTag] {title} - 1073 (1080p) [ABCD1236].mkv", "queued", 0, 0, 0, 2 * GiB, 0),
                new(Hash('c'), "La.Maison.du.Lac.2023.1080p.BluRay.x265.10bit-NOTAG", "paused", 63, 0, 0, 4 * GiB, 5 * GiB / 2),
            ], [], []), now);
            UpdateLayout(); await Task.Delay(400); UpdateLayout();
            var shot = $"column-{name}{(plays ? "-play" : "")}"; await CaptureAsync(output, shot);
            said.Add($"== {shot}: window {ActualWidth:0} x {ActualHeight:0}, page {ServerDownloadsPanel.ActualWidth:0}, queue {ServerQueueScroll.ActualWidth:0} wide in column {Grid.GetColumn(ServerQueueScroll)}, shown {ServerQueueScroll.IsVisible}");
            foreach (var words in Descendants<TextBlock>(ServerQueueCompact).Where(x => x.IsVisible && x.ActualWidth > 0 && x.Text.Length > 0))
            {
                var whole = new TextBlock { Text = words.Text, FontSize = words.FontSize, FontWeight = words.FontWeight, FontFamily = words.FontFamily }; whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                said.Add($"{(words.TextWrapping == TextWrapping.NoWrap && words.ActualWidth < whole.DesiredSize.Width - 1 ? "CUT  " : "whole")} {words.ActualWidth,4:0} of {whole.DesiredSize.Width,4:0}  {words.Text}");
            }
        }
        _playsForCheck = false; said.Add("DONE");
    }
}
