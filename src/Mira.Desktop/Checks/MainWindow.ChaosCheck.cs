using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Mira.Checks;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>Throwaway: a Jellyfin that answers wrong at random, and pages opened at random: nothing may end Mira.</summary>
internal sealed class ChaosJellyfin(HttpMessageHandler inner, int seed) : DelegatingHandler(inner)
{
    public double Rate; public readonly Dictionary<string, int> Faults = []; private readonly Random _random = new(seed); public string Last = "";
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        int pick; bool fault; lock (_random) { fault = _random.NextDouble() < Rate; pick = _random.Next(12); }
        if (!fault) return await base.SendAsync(request, ct);
        lock (Faults) { Last = pick + " " + request.RequestUri!.PathAndQuery; Faults[pick.ToString()] = Faults.GetValueOrDefault(pick.ToString()) + 1; }
        HttpResponseMessage Say(HttpStatusCode code, string body, string type = "application/json") => new(code) { RequestMessage = request, Content = new StringContent(body, Encoding.UTF8, type) };
        switch (pick)
        {
            case 0: throw new HttpRequestException(HttpRequestError.ConnectionError, "refused", new SocketException((int)SocketError.ConnectionRefused));
            case 1: await Task.Delay(300, ct); throw new TaskCanceledException("timeout", new TimeoutException());
            case 2: return Say(HttpStatusCode.InternalServerError, "Error processing request.", "text/plain");
            case 3: return Say(HttpStatusCode.ServiceUnavailable, "<html><body>Jellyfin is starting</body></html>", "text/html");
            case 4: return Say(HttpStatusCode.NotFound, "");
            case 5: return Say(HttpStatusCode.OK, "");
            case 6: return Say(HttpStatusCode.OK, "<!DOCTYPE html><html><title>Box login</title></html>", "text/html");
            case 7: return Say(HttpStatusCode.OK, "null");
            case 8: return Say(HttpStatusCode.OK, "{}");
            case 9: return Say(HttpStatusCode.OK, "[]");
            case 10:
                var good = await base.SendAsync(request, ct); var bytes = await good.Content.ReadAsByteArrayAsync(ct);
                var cut = new HttpResponseMessage(good.StatusCode) { RequestMessage = request, Content = new ByteArrayContent(bytes[..(bytes.Length / 2)]) }; cut.Content.Headers.ContentType = good.Content.Headers.ContentType; return cut;
            default: await Task.Delay(1500, ct); return await base.SendAsync(request, ct);
        }
    }
}

public partial class MainWindow
{
    /// <summary>Throwaway: Mira signed in to a Jellyfin that answers wrong at random, pages, titles and buttons at random: nothing may end Mira, hold it or leave it stuck.</summary>
    private async Task RunChaosCheckAsync(string output)
    {
        Directory.CreateDirectory(output); using var log = new StreamWriter(Path.Combine(output, "chaos.txt")) { AutoFlush = true };
        double Env(string name, double or) => double.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : or;
        var seed = (int)Env("MIRA_SEED", 1); var random = new Random(seed); var step = "start"; var steps = 0; var trail = new List<string>(); var seen = new Dictionary<string, int>();
        void Say(string kind, object what)
        {
            var text = what.ToString()!; var key = kind + string.Join('|', text.Split('\n').Take(3));
            lock (seen)
            {
                seen[key] = seen.GetValueOrDefault(key) + 1; if (seen[key] > 1) return;
                log.WriteLine($"{kind} step {steps} {step}\n{string.Join('\n', text.Split('\n').Take(22))}"); lock (trail) log.WriteLine("  after: " + string.Join(" ; ", trail.TakeLast(6)));
            }
        }
        // Before App's own handler, which says nothing to a check.
        Application.Current.DispatcherUnhandledException += (_, e) => Say("UNHANDLED", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Say("FATAL", e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => Say("UNOBSERVED", e.Exception.Flatten().InnerException!);
        var chaos = new ChaosJellyfin(new StandInJellyfin { KeepPictures = false, Discover = true, ListDelay = TimeSpan.FromMilliseconds(20) }, seed); ServerHandler = chaos;
        async Task<bool> Until(Func<bool> test, double s) { for (var t = Stopwatch.StartNew(); !test(); await Task.Delay(20)) if (t.Elapsed.TotalSeconds > s) return false; return true; }
        var beat = Stopwatch.StartNew(); long last = 0; var worst = 0L; var going = true;
        _ = Task.Run(async () => { while (going) { var now = Volatile.Read(ref last); await Task.Delay(100); if (beat.ElapsedMilliseconds - now > 3000 && now > 0) Say("HELD", step); } });
        var pulse = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(50) }; pulse.Tick += (_, _) => { var now = beat.ElapsedMilliseconds; worst = Math.Max(worst, now - Volatile.Read(ref last)); Volatile.Write(ref last, now); }; pulse.Start();
        static IEnumerable<DependencyObject> Under(DependencyObject from) { for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++) { var child = VisualTreeHelper.GetChild(from, i); yield return child; foreach (var x in Under(child)) yield return x; } }
        // What leaves Mira, closes it, or opens a box of Windows' own, which would wait for a person.
        var not = new Regex("quit|fermer mira|close mira|sign ?out|déconn|dossier|folder|fichier|file|export|parcourir|browse|choisir|choose|installer|install|minimi|réduire|agrandir|maximi|plein|redémarr|restart|supprimer|delete|navigateur|site|copier|copy|discord|github", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        string Called(ButtonBase b) => AutomationProperties.GetName(b) is { Length: > 0 } n ? n : b.Content as string ?? (b.ToolTip as string) ?? b.Name;
        var account = new Connection(StandInJellyfin.Server, StandInJellyfin.UserId, StandInJellyfin.UserName, StandInJellyfin.Token, _profile.DeviceId);
        try
        {
            await RevealStartupAsync(); await (_detailRehearsed ?? Task.CompletedTask);
            await ActivateConnectionAsync(account); if (!await Until(() => PosterCards.Children.Count > 0, 40)) Say("STUCK", "Home never came");
            chaos.Rate = Env("MIRA_RATE", 0.3);
            for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < Env("MIRA_SECONDS", 60); steps++)
            {
                try
                {
                    switch (random.Next(14))
                    {
                        case 0: step = "home"; _ = GoToPageAsync("home"); break;
                        case 1: step = "Movie"; _ = GoToPageAsync("Movie"); break;
                        case 2: step = "Series"; _ = GoToPageAsync("Series"); break;
                        case 3: step = "library"; _ = GoToPageAsync("library"); break;
                        case 4: step = "search"; SearchNav_Click(SearchNav, new()); SearchBox.Text = random.Next(3) == 0 ? "" : ((char)('a' + random.Next(26))).ToString(); break;
                        case 5: step = "downloads"; TorLinkNav_Click(TorLinkNav, new()); break;
                        case 6: step = "discover"; DiscoverNav_Click(DiscoverNav, new()); break;
                        case 7: step = "settings"; if (SettingsOverlay.Visibility == Visibility.Visible) await CloseSettingsAnimatedAsync(); else { Settings_Click(SettingsNav, new()); var tabs = new[] { "playback", "library", "general", "server", "privacy", "away", "sharing", "jellyfin", "care", "anime" }; SelectSettingsTab(tabs[random.Next(tabs.Length)], animate: false); } break;
                        case 8 or 9 or 10: step = "title"; if (PosterCards.Children.OfType<MediaCard>().ToList() is { Count: > 0 } cards) { var item = cards[random.Next(cards.Count)].Item; step += " " + item.Id; _ = ShowDetailsAsync(item); } break;
                        case 11: step = "back"; if (SettingsOverlay.Visibility == Visibility.Visible) await CloseSettingsAnimatedAsync(); else await CloseDetailsAsync(); break;
                        default:
                            step = "click";
                            if (Under((DependencyObject)Content).OfType<ButtonBase>().Where(x => x.IsVisible && x.IsEnabled && !not.IsMatch(Called(x))).ToList() is { Count: > 0 } buttons)
                            { var button = buttons[random.Next(buttons.Count)]; step += " " + Called(button); button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button)); }
                            break;
                    }
                }
                catch (Exception ex) { Say("THROWN", ex); }
                lock (trail) { trail.Add($"{steps} {step} [{chaos.Last}]"); if (trail.Count > 25) trail.RemoveAt(0); }
                await Task.Delay(random.Next(5) switch { 0 => 0, 1 => 30, 2 => 150, 3 => 500, _ => 1100 });
            }
            // Jellyfin well again: Mira comes back at the next page.
            chaos.Rate = 0; step = "well again"; if (SettingsOverlay.Visibility == Visibility.Visible) await CloseSettingsAnimatedAsync(); await CloseDetailsAsync(); await Task.Delay(1500);
            log.WriteLine($"END signed in {_client is not null} sign-in screen {LoginOverlay.Visibility}");
            await GoToPageAsync("Movie"); if (!await Until(() => _catalog.View == "Movie" && _catalog.Items.Count > 0 && PosterCards.Children.Count > 0, 15)) Say("STUCK", $"Films stay empty once Jellyfin answers again: view {_catalog.View}, {_catalog.Items.Count} titles, loading {_catalog.Loading}, sign-in {LoginOverlay.Visibility}");
            // Home: its banner and rows first; its grid lies under them, and its cards are made only once the page is scrolled there.
            await GoToPageAsync("home");
            if (!await Until(() => _catalog.View == "home" && !_catalog.Loading && _catalog.Items.Count > 0 && Hero.Visibility == Visibility.Visible && ResumeCards.Children.Count > 0, 15)) Say("STUCK", $"Home stays empty once Jellyfin answers again: view {_catalog.View}, {_catalog.Items.Count} titles, loading {_catalog.Loading}, banner {Hero.Visibility}, {ResumeCards.Children.Count} to continue, sign-in {LoginOverlay.Visibility}");
            LibraryScroll.ScrollToEnd(); if (!await Until(() => PosterCards.Children.Count > 0, 10)) Say("STUCK", $"Home's grid has no card at its end: {_catalog.Items.Count} titles, grid {PosterCards.Visibility}");
            log.WriteLine($"HOME {_catalog.Items.Count} titles, {ResumeCards.Children.Count} to continue, {PosterCards.Children.Count} cards at the end");
        }
        catch (Exception ex) { Say("FAIL", ex); }
        going = false; GC.Collect(); GC.WaitForPendingFinalizers(); await Task.Delay(300);
        log.WriteLine($"CHAOS END seed {seed} steps {steps} worst hold {worst} ms, {Process.GetCurrentProcess().PrivateMemorySize64 >> 20} MB, faults {string.Join(",", chaos.Faults.OrderBy(x => int.Parse(x.Key)).Select(x => x.Key + ":" + x.Value))}");
        foreach (var (key, count) in seen.Where(x => x.Value > 1)) log.WriteLine($"TIMES {count} {key.Split('\n')[0]}");
        var errors = Path.Combine(Services.AppFiles.ProfileDirectory, "errors.log"); if (File.Exists(errors)) log.WriteLine("errors.log\n" + string.Join('\n', File.ReadLines(errors).TakeLast(80)));
        Application.Current.Shutdown(0);
    }
}
