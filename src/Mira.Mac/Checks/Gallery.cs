using Avalonia.Controls.ApplicationLifetimes;
using Mira.Core;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

/// <summary>
/// Mira --gallery &lt;folder&gt;: the window signed in to a real Jellyfin (the README's library of tools/gallery/setup.mjs,
/// MIRA_GALLERY_SERVER, _USER and _PASSWORD), each screen captured as Avalonia draws it (mac-home, mac-film,
/// mac-series, mac-films, mac-filters, mac-missing, mac-settings). For the release banners (tools/banner); on Linux
/// under a virtual display too, where AVALONIA_GLOBAL_SCALE_FACTOR=2 gives a Retina window. gallery-result.txt says PASS or FAIL.
/// </summary>
public static class Gallery
{
    public static async Task RunAsync(MainWindow window)
    {
        var args = window.Args;
        var output = Path.GetFullPath(args[Array.IndexOf(args, "--gallery") + 1]); Directory.CreateDirectory(output);
        var exit = 1;
        try
        {
            var server = Environment.GetEnvironmentVariable("MIRA_GALLERY_SERVER"); var user = Environment.GetEnvironmentVariable("MIRA_GALLERY_USER");
            var password = Environment.GetEnvironmentVariable("MIRA_GALLERY_PASSWORD");
            if (string.IsNullOrEmpty(server) || string.IsNullOrEmpty(user) || password is null || !args.Contains("--data"))
                throw new InvalidOperationException("The gallery needs MIRA_GALLERY_SERVER, _USER and _PASSWORD and an isolated --data profile.");
            window.Width = 1440; window.Height = 900;
            // The library's placeholder videos weigh a few megabytes: no size on the pages.
            TitleStorage.Shown = false;
            window.ShowLogin();
            await Until(() => window.Login is not null, 10);
            await window.Login!.SignInAsync(server, user, password);
            if (window.Session is null) throw new InvalidOperationException("Not signed in: " + window.Login?.Error);
            async Task Shot(string name) { await Task.Delay(2500); SelfCheck.CaptureWindow(window, output, name); }

            if (!await Until(() => window.Current is HomePage { Latest.Count: > 0 }, 30)) throw new InvalidOperationException("Home stayed empty.");
            var home = (HomePage)window.Current!;
            await Shot("mac-home");
            // TEMPORARY (the presentation video, never merged): its own screens, each one on its own.
            var failed = new List<string>();
            async Task Part(string name, Func<Task> part) { try { await part().WaitAsync(TimeSpan.FromSeconds(120)); } catch (Exception ex) { failed.Add($"{name}: {ex.Message}"); } }
            await Part("home", async () => { home.ScrollForCheck(560); await Shot("mac-home-more"); home.ScrollForCheck(0); });
            await Part("film", async () => { window.Open(home.Continue.First(x => x.Type == "Movie")); await Until(() => window.Current is DetailPage, 15); await Shot("mac-film"); });
            await Part("films", async () => { window.Go("Movie"); await Until(() => window.Current is BrowsePage { Items.Count: > 0 }, 15); await Shot("mac-films"); });
            foreach (var (key, name) in new[] { ("verse", "Across the Spider-Verse"), ("blade", "Blade Runner 2049"), ("killbill", "Kill Bill") })
                await Part(key, async () => { window.Go("Movie"); await Until(() => window.Current is BrowsePage { Items.Count: > 0 }, 15); window.Open(((BrowsePage)window.Current!).Items.First(x => x.Name.Contains(name, StringComparison.OrdinalIgnoreCase))); await Until(() => window.Current is DetailPage, 15); await Shot("mac-" + key); });
            await Part("series", async () => { window.Go("Series"); await Until(() => window.Current is BrowsePage { Items.Count: > 0 }, 15); window.Open(((BrowsePage)window.Current!).Items.First(x => x.Name.Contains("Edgerunners", StringComparison.OrdinalIgnoreCase))); await Until(() => window.Current is DetailPage { Episodes.Count: > 0 }, 20); await Shot("mac-series"); ((DetailPage)window.Current!).ShowEpisodesForCheck(below: 640); await Shot("mac-episodes"); });
            await Part("discover", async () => { window.Go("discover"); await Until(() => window.Current is DiscoverPage, 15); await Task.Delay(12000); await Shot("mac-discover"); await ((DiscoverPage)window.Current!).SurpriseForCheckAsync().WaitAsync(TimeSpan.FromSeconds(40)); await Shot("mac-surprise"); });
            await Part("settings", async () => { window.Go("settings"); await Shot("mac-settings"); });
            await File.WriteAllLinesAsync(Path.Combine(output, "gallery-failed.txt"), failed);
            await File.WriteAllTextAsync(Path.Combine(output, "gallery-result.txt"), $"PASS: Mira signed in to {server} as {user}.");
            exit = 0;
        }
        catch (Exception ex) { await File.WriteAllTextAsync(Path.Combine(output, "gallery-result.txt"), $"FAIL: {ex.GetType().Name}: {ex.Message}"); }
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown(exit);
    }

    private static async Task<bool> Until(Func<bool> condition, double seconds)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < end) { if (condition()) return true; await Task.Delay(100); }
        return condition();
    }
}
