using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Mira.Checks;
using Mira.Core;
using Mira.Core.Family;
using Mira.Desktop.Playback;
using Mira.Desktop.Services;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Mira opening an account whose Jellyfin is in trouble (--start-check &lt;folder&gt;, with --data): slow, its Mira
    /// extension silent, refusing, out of reach (no network), or taking the connection and never answering. For each, the
    /// account opened as at the start (<see cref="ShownWithinAsync"/>, then the rest behind the window), and the window's
    /// thread watched every 50 ms from a thread of its own: it must never be held longer than <see cref="StartHoldLimit"/>, the window
    /// must show within <see cref="StartupWait"/> and a little, and nothing may end on an error (errors.log). Two more
    /// open under the start's black, its cache opened ahead as at a start (<see cref="OpenStoreAhead"/>): the account whose
    /// Home the slow case kept, on the same slow Jellyfin, must lift the black on that Home before Jellyfin answers; another
    /// account must draw nothing of it meanwhile. report.txt (with each step of this run's own start, <see
    /// cref="StartupTimeline"/>) and summary.md in the folder. Nothing goes on the network but the WebSocket's name, which
    /// does not exist. Last, a new install whose sign-in finds a home (<see cref="CheckHomeOnNewInstallAsync"/>), then a
    /// profile of that home whose session ends (<see cref="CheckHomeSessionOverAsync"/>).
    /// </summary>
    private async Task RunStartCheckAsync()
    {
        var output = Path.GetFullPath(_args[Array.IndexOf(_args, "--start-check") + 1]); Directory.CreateDirectory(output);
        var lines = new List<string>(); var failures = new List<string>();
        var c = CultureInfo.InvariantCulture;
        // This run's own start (no account: the sign-in), before the cases below time theirs.
        var ownStart = StartTimes.ToString();
        try
        {
            // Never the user's own profile: its cache would take in a made-up library.
            if (Array.IndexOf(_args, "--data") < 0) throw new InvalidOperationException("--start-check needs --data <folder>, a profile of its own.");
            var log = Path.Combine(AppFiles.ProfileDirectory, "errors.log");
            static StandInJellyfin Slow() => new() { ListDelay = TimeSpan.FromSeconds(4), ImageDelay = TimeSpan.FromSeconds(1) };
            // Slow first: it fills the cache, so that the others start as a person's Mira does, with a library already seen.
            (string Name, Func<HttpMessageHandler> Handler, TimeSpan Watched, StartKind Kind)[] cases =
            [
                ("Jellyfin slow (4 s per list)", Slow, TimeSpan.FromSeconds(20), StartKind.Plain),
                ("Home kept, Jellyfin slow", Slow, TimeSpan.FromSeconds(20), StartKind.KeptHome),
                ("Another account, Jellyfin slow", Slow, TimeSpan.FromSeconds(20), StartKind.OtherAccount),
                ("Mira extension silent", () => new SilentJellyfin(new StandInJellyfin(), x => x.StartsWith("/Mira", StringComparison.OrdinalIgnoreCase)), TimeSpan.FromSeconds(20), StartKind.Plain),
                ("Jellyfin refusing (stopped)", () => new UnreachableJellyfin(SocketError.ConnectionRefused), TimeSpan.FromSeconds(10), StartKind.Plain),
                ("No network", () => new UnreachableJellyfin(SocketError.HostNotFound), TimeSpan.FromSeconds(10), StartKind.Plain),
                ("Jellyfin never answering", () => new SilentJellyfin(null, _ => true), TimeSpan.FromSeconds(20), StartKind.Plain),
            ];
            var account = new Connection(StandInJellyfin.Server, StandInJellyfin.UserId, StandInJellyfin.UserName, StandInJellyfin.Token, _profile.DeviceId);
            foreach (var (name, handler, watched, kind) in cases)
            {
                var before = File.Exists(log) ? File.ReadAllLines(log).Length : 0;
                ServerHandler = handler();
                // An account never opened on this profile: no cache of its own, whatever ran here before.
                var connection = kind == StartKind.OtherAccount ? account with { UserId = "stand-in-other-" + Guid.NewGuid().ToString("N")[..8], UserName = "Autre" } : account;
                if (kind != StartKind.Plain)
                {
                    // As at a start: the black over the window, the saved account's cache opened beside the node's check.
                    StartTimes = new StartupTimeline(DateTimeOffset.Now);
                    _startupComplete = false; _startupRevealTask = null;
                    StartupVeil.Visibility = Visibility.Visible; StartupVeil.IsHitTestVisible = true; StartupVeil.Opacity = 1;
                    OpenStoreAhead(account);
                }
                using var meter = new HoldMeter(Dispatcher);
                var clock = Stopwatch.StartNew();
                var opening = ActivateConnectionAsync(connection);
                var inTime = await ShownWithinAsync(opening);
                var shown = clock.Elapsed;
                if (kind == StartKind.OtherAccount)
                {
                    // Before its slow Jellyfin's first list (4 s): nothing of the account opened ahead, nor of the one before.
                    if (_catalog.Items.Count + _catalog.Resume.Count + _catalog.NextUp.Count > 0 || StartTimes.At(StartupTimeline.KeptHome) is not null)
                        failures.Add($"{name}: {_catalog.Items.Count} titles and {_catalog.Resume.Count} in « Continue watching » drawn before its Jellyfin answered, none of them its own.");
                }
                // As the start does once it waited: the black lifts on what is there.
                if (kind != StartKind.Plain) _ = RevealStartupAsync();
                // The rest of the opening, watched as the person would use the window meanwhile.
                await Task.WhenAny(opening, Task.Delay(watched));
                var done = opening.IsCompleted ? clock.Elapsed.TotalSeconds.ToString("0.0 s", c) : "still going";
                await Task.Delay(TimeSpan.FromSeconds(2));
                var held = meter.Longest;
                var errors = File.Exists(log) ? File.ReadAllLines(log).Skip(before).ToList() : [];
                lines.Add(string.Create(c, $"{name}: window shown after {shown.TotalSeconds:0.0} s ({(inTime ? "opening done" : "opening went on behind it")}), opening ended: {done}, window's thread held at most {held.TotalMilliseconds:0} ms ({meter.Samples} samples{(held > StartHoldTold ? "; " + meter.LongestSaid : "")}), library {(_catalog.Loading ? "loading" : $"{_catalog.Items.Count} titles")}, notice « {NoticeText.Text} »"));
                if (kind != StartKind.Plain)
                {
                    lines.Add("  " + StartTimes);
                    if (_startupRevealTask is { } reveal) await reveal;
                }
                if (kind == StartKind.KeptHome)
                {
                    // The black lifts on the Home the slow case kept, before its Jellyfin's first list (4 s), as the Mac's.
                    var lifting = StartTimes.At(StartupTimeline.Lifting); var jellyfin = StartTimes.At(StartupTimeline.JellyfinHome);
                    if (StartTimes.At(StartupTimeline.KeptHome) is null) failures.Add($"{name}: the Home kept by the slow case was not drawn.");
                    else if (lifting is not { } lift || lift > StartupWait || jellyfin is { } answered && answered <= lift)
                        failures.Add(string.Create(c, $"{name}: the black lifted {(lifting is { } at ? $"after {at.TotalSeconds:0.0} s" : "never")}, Jellyfin's Home {(jellyfin is { } j ? $"drawn after {j.TotalSeconds:0.0} s" : "not drawn")}: not on the Home kept."));
                }
                foreach (var line in errors) lines.Add("  errors.log: " + line);
                if (shown > StartupWait + TimeSpan.FromSeconds(1)) failures.Add(string.Create(c, $"{name}: the window waited {shown.TotalSeconds:0.0} s for the account."));
                if (held > StartHoldLimit) failures.Add(string.Create(c, $"{name}: the window's thread was held {held.TotalMilliseconds:0} ms (at most {StartHoldLimit.TotalMilliseconds:0}): {meter.LongestSaid}."));
                if (errors.Any(x => x.Contains("Fatal", StringComparison.Ordinal) || !x.StartsWith("Slow start", StringComparison.Ordinal) && !x.StartsWith("Freeze", StringComparison.Ordinal)))
                    failures.Add($"{name}: errors.log took {errors.Count} line(s).");
            }
            await DisconnectServicesAsync();
            await CheckHomeOnNewInstallAsync(lines, failures);
        }
        catch (Exception ex) { failures.Add("FAIL " + ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace); }
        finally
        {
            var header = $"Mira {JellyfinClient.AppVersion}, {Environment.OSVersion.VersionString}, {Environment.ProcessorCount} logical processors\nThis run's {ownStart}";
            var text = new StringBuilder().AppendLine(header).AppendLine().AppendJoin('\n', lines).AppendLine().AppendLine()
                .AppendLine(failures.Count == 0 ? "Every start held." : "Failed:").AppendJoin('\n', failures).AppendLine();
            await File.WriteAllTextAsync(Path.Combine(output, "report.txt"), text.ToString());
            await File.WriteAllTextAsync(Path.Combine(output, "summary.md"), "- " + string.Join("\n- ", lines.Where(x => !x.StartsWith(' '))) + "\n\n" + (failures.Count == 0 ? "Every start held.\n" : "**Failed:** " + string.Join("; ", failures) + "\n"));
            if (failures.Count > 0) Environment.ExitCode = 1;
            Close();
        }
    }

    /// <summary>
    /// A new install, its welcome up, whose sign-in finds a Jellyfin with a home on this network: the home's page takes
    /// the welcome's place, for good. The welcome stayed under it and was back once the profile was open, over its Home
    /// (seen on 0.9.32, 2026-12-22).
    /// </summary>
    private async Task CheckHomeOnNewInstallAsync(List<string> lines, List<string> failures)
    {
        const string name = "New install, home found";
        async Task<bool> Until(Func<bool> done)
        {
            for (var i = 0; i < 200 && !done(); i++) await Task.Delay(50);
            return done();
        }
        void Expect(bool held, string otherwise) { if (!held) failures.Add($"{name}: {otherwise}"); }
        var jellyfin = new StandInJellyfin { Home = true };
        ServerHandler = jellyfin;
        var found = new ServerSearch.Found(StandInJellyfin.Server, "Jellyfin de mesure", "stand-in-server", ServerSearch.Place.Home);
        LoginOverlay.Visibility = Visibility.Visible; LoginOverlay.Opacity = 1; ShowSignInForm();
        _settings.SeenVersion = ""; ShowStartupScreen();
        Expect(WelcomeOverlay.Visibility == Visibility.Visible, "the welcome did not show.");
        try
        {
            // « Use an address or my own account »: the sign-in form, not the welcome again.
            UseServer(found); await OfferHomeAsync(found);
            Expect(FamilyOverlay.Visibility == Visibility.Visible && FamilyJoin.Visibility == Visibility.Visible, "the home found was not offered.");
            FamilyOwnAccount_Click(this, new());
            Expect(LoginOverlay.Visibility == Visibility.Visible && WelcomeOverlay.Visibility != Visibility.Visible, "« Use an address or my own account » went back to the welcome, not to the sign-in form.");
            // Its password, the profile, its PIN: the Home, nothing over it.
            _homeDeclined = false; ShowWelcome();
            UseServer(found); await OfferHomeAsync(found);
            FamilyPassword.Password = StandInJellyfin.HomePassword; FamilyJoin_Click(FamilyJoinButton, new());
            Expect(await Until(() => FamilyHall.Visibility == Visibility.Visible && !_familyBusy), "the home was not joined: " + FamilyJoinError.Text);
            if (_home is not { Profiles: [var profile, ..] }) return;
            await ChooseProfileAsync(profile);
            FamilyPinBox.Text = StandInJellyfin.HomePin;
            Expect(await Until(() => _client is not null && !_familyBusy && FamilyOverlay.Visibility != Visibility.Visible && _catalog.Items.Count > 0), "the profile did not open: " + FamilyPinError.Text);
            string[] over = [.. new FrameworkElement[] { WelcomeOverlay, LoginOverlay, FamilyOverlay }.Where(x => x.Visibility == Visibility.Visible).Select(x => x.Name)];
            Expect(over.Length == 0, $"the profile open, {string.Join(" and ", over)} still over its Home.");
            lines.Add($"{name}: password, PIN, {_catalog.Items.Count} titles, over the Home: {(over.Length == 0 ? "nothing" : string.Join(", ", over))}");
            if (over.Length == 0) await CheckPagesAsync(jellyfin, Until, lines, failures);
            if (over.Length == 0) await CheckHomeSessionOverAsync(jellyfin, Until, lines, failures);
        }
        finally
        {
            _home = null; _profile.ClearHome(); _profile.ClearConnection();
            await DisconnectServicesAsync();
        }
    }

    /// <summary>
    /// With a home's profile open, what the trial on a real PC showed (2026-12-25): its session over on Jellyfin, « Who's
    /// watching? » says so, or the home's card asks for its new password when this PC is out of it, never the Jellyfin
    /// sign-in form; « Ask every time Mira opens » stays on; « Offline » leaves within seconds once Jellyfin, which said
    /// it was starting (503), answers again; signed out, the form no longer says who was signed in. Around them: the same
    /// found out as Mira opens, an account refused for now (403), « I have my own account », and the home turned off.
    /// </summary>
    private async Task CheckHomeSessionOverAsync(StandInJellyfin jellyfin, Func<Func<bool>, Task<bool>> until, List<string> lines, List<string> failures)
    {
        const string name = "Home, session over";
        void Expect(bool held, string otherwise) { if (!held) failures.Add($"{name}: {otherwise}"); }
        string Shown() => LoginOverlay.Visibility == Visibility.Visible ? "the Jellyfin sign-in form, « " + LoginError.Text + " »" : FamilyOverlay.Visibility != Visibility.Visible ? "the library"
            : FamilyJoin.Visibility == Visibility.Visible ? "the home's card, « " + FamilyJoinError.Text + " »" : "« Who's watching? », « " + FamilyHallStatus.Text + " »";
        async Task<bool> OpenAsync()
        {
            if (_home is not { Profiles: [var profile, ..] }) return false;
            await ChooseProfileAsync(profile); FamilyPinBox.Text = StandInJellyfin.HomePin;
            return await until(() => _client is not null && !_familyBusy && FamilyOverlay.Visibility != Visibility.Visible && _catalog.Items.Count > 0);
        }
        bool Library() => _client is not null && LoginOverlay.Visibility != Visibility.Visible && FamilyOverlay.Visibility != Visibility.Visible;
        // Refused for now (the account's hours), its session kept: said over the page, the rail and its profiles in reach.
        jellyfin.Refusing = true;
        await RefreshAsync(quiet: true);
        Expect(Library() && !_catalog.Loading && NoticeText.Text == JellyfinClient.AccountRefused, $"an account refused for now (403), Mira shows {Shown()}, « {NoticeText.Text} », not the library with why.");
        // « Refresh » clicked then: the same, never « List reloaded ».
        Refresh_Click(this, new());
        await until(() => !_scanning);
        Expect(NoticeText.Text == JellyfinClient.AccountRefused, $"« Refresh » clicked by an account refused for now says « {NoticeText.Text} ».");
        // The profile opened again meanwhile: said at once, not a page that goes on loading.
        ShowHall(); SetNotice("-");
        if (_home is { Profiles: [var child, ..] }) { _profile.ClearConnection(); await ChooseProfileAsync(child); FamilyPinBox.Text = StandInJellyfin.HomePin; }
        Expect(await until(() => Library() && !_familyBusy && !_catalog.Loading && NoticeText.Text == JellyfinClient.AccountRefused), $"a profile opened while refused (403), Mira shows {Shown()}, « {NoticeText.Text} », {(_catalog.Loading ? "still loading" : "loaded")}.");
        jellyfin.Refusing = false;
        await RefreshAsync(quiet: true);
        // Its account page opened then closed: what it says must not be found again on the sign-in form below.
        Account_Click(this, new()); LoginOverlay.Visibility = Visibility.Collapsed;

        // Still in the home (signed out from Jellyfin's dashboard). A question open over the page goes with the session.
        var question = ConfirmAsync("?", "", "Yes", "No");
        jellyfin.SessionOver = true;
        await RefreshAsync(quiet: true);
        var hall = await until(() => _client is null && FamilyOverlay.Visibility == Visibility.Visible && FamilyHall.Visibility == Visibility.Visible && FamilyHallStatus.Text == HomeText.ProfileEnded);
        Expect(hall && LoginOverlay.Visibility != Visibility.Visible && _profile.LoadConnection() is null, "still in the home, Mira shows " + Shown() + ", not « Who's watching? » with why.");
        Expect(question.IsCompletedSuccessfully && !question.Result && await until(() => ConfirmOverlay.Visibility != Visibility.Visible), "the question open over the page stayed over « Who's watching? ».");
        FamilyOwnAccount_Click(this, new());
        Expect(LoginOverlay.Visibility == Visibility.Visible && LoginHeading.Text == L("Se connecter", "Sign in") && LoginSignedIn.Visibility != Visibility.Visible && BackToLibrary.Visibility != Visibility.Visible,
            $"« I have my own account » from there, the form says « {LoginHeading.Text} », « {LoginSignedIn.Text} ».");
        LoginOverlay.Visibility = Visibility.Collapsed; ShowHall();
        jellyfin.SessionOver = false;
        Expect(await OpenAsync(), "a profile did not open again from there: " + Shown());
        // The same found out as Mira opens: said, and still said once the home has answered.
        jellyfin.SessionOver = true;
        await OpenHomeAtStartAsync();
        var atStart = await until(() => _client is null && FamilyHall.Visibility == Visibility.Visible && FamilyHallStatus.Text == HomeText.ProfileEnded);
        await Task.Delay(TimeSpan.FromSeconds(1));
        Expect(atStart && FamilyHallStatus.Text == HomeText.ProfileEnded && LoginOverlay.Visibility != Visibility.Visible, "found out as Mira opens, it shows " + Shown() + ", not « Who's watching? » with why.");
        jellyfin.SessionOver = false;
        Expect(await OpenAsync(), "a profile did not open again after that start: " + Shown());
        // « Sign out » of that profile, from Settings: « Who's watching? », which says it and goes on saying it once the home has answered.
        Settings_Click(this, new());
        await CheckExtensionRowAsync(jellyfin, until, Expect);
        Account_Click(this, new());
        Logout_Click(LogoutButton, new());
        var closing = AccountData.SignedOut(L("ce PC", "this PC"), true, null);
        var hallAgain = await until(() => !_signingOut && FamilyOverlay.Visibility == Visibility.Visible && FamilyHall.Visibility == Visibility.Visible);
        await Task.Delay(TimeSpan.FromSeconds(1));
        Expect(hallAgain && _client is null && LoginOverlay.Visibility != Visibility.Visible && FamilyHallStatus.Text == closing && _profile.LoadConnection() is null && _home is not null,
            "signed out of a home's profile, Mira shows " + Shown() + ", not « Who's watching? » with « " + closing + " ».");
        // The home read again under the person's hand: the keyboard stays on the profile it was on.
        var other = FamilyTiles.Children.OfType<System.Windows.Controls.Button>().LastOrDefault();
        other?.Focus();
        await RefreshHallAsync();
        await Task.Delay(300);
        Expect(FamilyTiles.Children.OfType<System.Windows.Controls.Button>().FirstOrDefault(x => x.IsFocused)?.Tag is HomeProfile { Name: "Alex" }, "« Who's watching? » read again, the keyboard left the profile it was on.");
        Expect(await OpenAsync(), "a profile did not open again after « Sign out »: " + Shown());
        Expect(SettingsOverlay.Visibility != Visibility.Visible, "signed out from Settings, they are still open over the Home of the profile opened next.");

        // Found out by what is clicked, not a minute later by the page's own refresh: a title opened, then its « Watch » (only
        // with mpv there: without it, Mira offers to install it before it asks Jellyfin anything).
        var clicks = new List<string>();
        foreach (var watch in MpvEngine.FindLibrary(_settings.MpvPath) is null ? new[] { false } : [false, true])
        {
            var what = watch ? "« Watch » clicked" : "a title opened";
            if (_catalog.Items.FirstOrDefault(x => x.Type == "Movie") is not { } title) { Expect(false, "no film to click."); break; }
            jellyfin.SessionOver = true;
            var since = Stopwatch.StartNew();
            _ = watch ? PlayAsync(title) : ShowDetailsAsync(title);
            var there = await until(() => _client is null && FamilyOverlay.Visibility == Visibility.Visible && FamilyHall.Visibility == Visibility.Visible && FamilyHallStatus.Text == HomeText.ProfileEnded);
            clicks.Add(string.Create(CultureInfo.InvariantCulture, $"{what} {(there ? $"{since.Elapsed.TotalSeconds:0.0} s" : "never")}"));
            await Task.Delay(TimeSpan.FromSeconds(1));
            Expect(there && !PlayerErrorShown && PlayerShell.Visibility != Visibility.Visible && !(NoticeShown && NoticeText.Text == HomeText.ProfileEnded), $"{what}, Mira shows {Shown()}, {(PlayerErrorShown ? "« Can't play this »" : NoticeShown ? "« " + NoticeText.Text + " »" : "nothing more")}, not « Who's watching? » alone.");
            jellyfin.SessionOver = false;
            Expect(await OpenAsync(), $"a profile did not open again after {what}: " + Shown());
        }

        // Out of the home (its password changed elsewhere), « Ask every time Mira opens » on.
        if (_home is not { } home) return;
        _home = home with { AskEveryOpening = true }; SaveHome();
        jellyfin.SessionOver = jellyfin.OutOfHome = true;
        await RefreshAsync(quiet: true);
        var card = await until(() => _client is null && FamilyOverlay.Visibility == Visibility.Visible && FamilyJoin.Visibility == Visibility.Visible);
        Expect(card && LoginOverlay.Visibility != Visibility.Visible, "out of the home, Mira shows " + Shown() + ", not the home's card.");
        jellyfin.SessionOver = false;
        if (!card) return;
        FamilyPassword.Password = StandInJellyfin.HomePassword; FamilyJoin_Click(FamilyJoinButton, new());
        Expect(await until(() => FamilyHall.Visibility == Visibility.Visible && !_familyBusy), "the home was not joined again: " + Shown());
        Expect(_home?.AskEveryOpening == true && _profile.LoadHome()?.AskEveryOpening == true, "back in the home, « Ask every time Mira opens » turned itself off.");
        if (!await OpenAsync()) { Expect(false, "back in the home, its profile did not open: " + Shown()); return; }

        // Jellyfin restarting: « Offline », then gone soon after it answers, not at the next usual pace (45 s, or 5 min).
        jellyfin.Starting = true;
        await RefreshAsync(quiet: true);
        Expect(_offlineSince is not null, "Jellyfin starting (503), Mira is not « Offline ».");
        await Task.Delay(TimeSpan.FromSeconds(4));
        jellyfin.Starting = false;
        var clock = Stopwatch.StartNew();
        var lifted = await until(() => _offlineSince is null);
        Expect(lifted, "« Offline » still there 10 s after Jellyfin answers again.");
        var after = clock.Elapsed;
        // The same found by its socket, open before its pages answer: the page is asked again too, not only « Offline » taken away.
        jellyfin.Starting = true;
        await RefreshAsync(quiet: true);
        var before = _lastRefresh;
        _startingRefresh.Stop(); _externalRefresh.Stop();
        var lifting = LiftOfflineAsync(_client!, _connectionLifetime.Token);
        await Task.Delay(TimeSpan.FromSeconds(1));
        _startingRefresh.Stop(); jellyfin.Starting = false;
        await lifting;
        Expect(_offlineSince is null && await until(() => _lastRefresh > before), "« Offline » gone by Jellyfin's socket, the page is not asked again.");

        // An account of one's own, opened from the rail then signed out: the form names nobody any more.
        var own = new Connection(StandInJellyfin.Server, StandInJellyfin.UserId, StandInJellyfin.UserName, StandInJellyfin.Token, _profile.DeviceId);
        _profile.SaveConnection(own); await ActivateConnectionAsync(own);
        Account_Click(this, new());
        Expect(LoginSignedIn.Visibility == Visibility.Visible && LoginSignedIn.Text.Contains(StandInJellyfin.UserName, StringComparison.Ordinal), "the account page does not say who is signed in.");
        // Its session over: the sign-in form at once, after a title opened as from « Can't play this », which leaves.
        LoginOverlay.Visibility = Visibility.Collapsed;
        await RefreshAsync(quiet: true);
        foreach (var failed in new[] { false, true })
        {
            if (_catalog.Items.FirstOrDefault(x => x.Type == "Movie") is not { } title) { Expect(false, "no film to click for an account of one's own."); break; }
            jellyfin.SessionOver = true;
            var since = Stopwatch.StartNew();
            if (failed) PlaybackFailed("?", title, false, RetryText, () => Task.CompletedTask); else _ = ShowDetailsAsync(title);
            var form = await until(() => LoginOverlay.Visibility == Visibility.Visible);
            clicks.Add(string.Create(CultureInfo.InvariantCulture, $"{(failed ? "« Can't play this »" : "a title opened")} with an account of one's own {(form ? $"{since.Elapsed.TotalSeconds:0.0} s" : "never")}"));
            Expect(form && since.Elapsed < TimeSpan.FromSeconds(5) && !PlayerErrorShown && PlayerShell.Visibility != Visibility.Visible && UsernameBox.Text == StandInJellyfin.UserName && FamilyOverlay.Visibility != Visibility.Visible,
                $"an account of one's own over, {(failed ? "« Can't play this » shown" : "a title opened")}, Mira shows {Shown()}{(PlayerErrorShown ? " under « Can't play this »" : "")}.");
            jellyfin.SessionOver = false;
            _profile.SaveConnection(own); await ActivateConnectionAsync(own); LoginOverlay.Visibility = Visibility.Collapsed;
        }
        Settings_Click(this, new());
        Account_Click(this, new());
        Logout_Click(LogoutButton, new());
        var signedOut = await until(() => !_signingOut);
        Expect(SettingsOverlay.Visibility != Visibility.Visible, "an account of one's own signed out from Settings, they stay open under the form, for whoever signs in next.");
        var done = AccountData.SignedOut(L("ce PC", "this PC"), true, null);
        Expect(signedOut && LoginHeading.Text == L("Se connecter", "Sign in") && LoginSignedIn.Visibility == Visibility.Visible && LoginSignedIn.Text == done && LoginError.Text.Length == 0, $"signed out, the form says « {LoginHeading.Text} », « {LoginSignedIn.Text} », and as an error « {LoginError.Text} ».");

        // The home turned off by its administrator: forgotten on this PC, no card for a password that no longer exists.
        LoginOverlay.Visibility = Visibility.Collapsed; ShowHall();
        if (!await OpenAsync()) { Expect(false, "its profile did not open again after the account of one's own: " + Shown()); return; }
        jellyfin.HomeOff = jellyfin.SessionOver = true;
        await RefreshAsync(quiet: true);
        var off = await until(() => _client is null && LoginOverlay.Visibility == Visibility.Visible && FamilyOverlay.Visibility != Visibility.Visible);
        Expect(off && _home is null && _profile.LoadHome() is null && LoginSignedIn.Visibility == Visibility.Visible && ServerBox.Text == StandInJellyfin.Server && UsernameBox.Text == StandInJellyfin.UserName,
            $"the home turned off, Mira shows {Shown()}, « {LoginSignedIn.Text} », server « {ServerBox.Text} », name « {UsernameBox.Text} ».");
        jellyfin.HomeOff = jellyfin.SessionOver = false;
        lines.Add(string.Create(CultureInfo.InvariantCulture, $"{name}: « Who's watching? » {(hall ? "with why" : "missing")}, found out by {string.Join(", ", clicks)}, out of the home its card {(card ? "asked" : "missing")}, « Offline » {(lifted ? $"gone {after.TotalSeconds:0.0} s after Jellyfin answered" : "still there")}, signed out: « {done} », the home turned off: « {LoginSignedIn.Text} »"));
    }

    /// <summary>
    /// « Turn on » of « Skip intro and credits » (and of the missing episodes, the same code): what it says once Jellyfin is
    /// back stays under the button, while Settings reads its rows again. Said while the row was being read, it never showed;
    /// said just before, it went two seconds later (Dell, 2026-12-26).
    /// </summary>
    private async Task CheckExtensionRowAsync(StandInJellyfin jellyfin, Func<Func<bool>, Task<bool>> until, Action<bool, string> expect)
    {
        const string said = "Jellyfin is listening";
        var before = _adminOf; _adminOf = (_client!, true); jellyfin.IntroSkipper = true;
        try
        {
            await until(() => !_introBusy);
            foreach (var reading in new[] { false, true })
            {
                Settings_Click(this, new());
                await until(() => !_introBusy && IntroRow.Visibility == Visibility.Visible);
                expect(IntroStatus.Text.Length == 0, $"Settings opened again, « Skip intro and credits » still says « {IntroStatus.Text} ».");
                if (reading) _ = ShowIntroSkipperAsync();
                await ShowIntroSkipperAsync(said);
                await until(() => !_introBusy);
                ReadMissingSettings(); SelectSettingsTab("care");
                await until(() => !_introBusy);
                expect(IntroStatus.Text == said && IntroRow.Visibility == Visibility.Visible, $"« Turn on » of « Skip intro and credits » done{(reading ? " while its row was being read" : "")}, the row says « {IntroStatus.Text} », not « {said} ».");
            }
        }
        finally { _adminOf = before; jellyfin.IntroSkipper = false; }
    }

    /// <summary>How a case of <see cref="RunStartCheckAsync"/> opens: as the others, or under the start's black (the Home kept, another account).</summary>
    private enum StartKind { Plain, KeptHome, OtherAccount }

    /// <summary>
    /// The longest the window's thread may be held while an account opens. A real hold (a call waiting on the network,
    /// a process) lasts seconds; the runner's slow drawing (WARP) and first compilations stay well under this.
    /// </summary>
    private static readonly TimeSpan StartHoldLimit = TimeSpan.FromMilliseconds(1500);
    /// <summary>A hold from here on is said with what the process did meanwhile (<see cref="HoldMeter.LongestSaid"/>), even under the limit.</summary>
    private static readonly TimeSpan StartHoldTold = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// A call posted to the window's thread every 50 ms, ahead of everything: how long the longest waited, when, and what
    /// the process did meanwhile, so that a rare long one (2.5 s once in CI, 2026-12-20) says whether the thread computed,
    /// waited for something, or whether the whole machine stood still.
    /// </summary>
    private sealed class HoldMeter : IDisposable
    {
        private readonly Dispatcher _dispatcher;
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _stop = new();
        private readonly long _began = Stopwatch.GetTimestamp();
        private readonly System.Diagnostics.ProcessThread? _watched;
        private long _longest, _samples;
        private volatile string _said = "";
        /// <summary>Made on the window's thread, the one it watches.</summary>
        public HoldMeter(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher;
            var id = GetCurrentThreadId();
            _watched = Process.GetCurrentProcess().Threads.Cast<System.Diagnostics.ProcessThread>().FirstOrDefault(x => x.Id == id);
            _thread = new Thread(Run) { IsBackground = true, Name = "Mira start check", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }
        public TimeSpan Longest => TimeSpan.FromTicks(Interlocked.Read(ref _longest));
        public long Samples => Interlocked.Read(ref _samples);
        /// <summary>The longest hold: when it began, then the time its thread computed, the process compiled and the collector paused it.</summary>
        public string LongestSaid => _said;
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern int GetCurrentThreadId();
        /// <summary>What the process has done so far, read before each call and again when it ran.</summary>
        private (TimeSpan Computed, TimeSpan Compiled, long Methods, TimeSpan Paused) Done() =>
            (_watched?.TotalProcessorTime ?? default, System.Runtime.JitInfo.GetCompilationTime(), System.Runtime.JitInfo.GetCompiledMethodCount(), GC.GetTotalPauseDuration());
        private void Run()
        {
            using var answered = new ManualResetEventSlim();
            while (!_stop.Wait(50))
            {
                answered.Reset();
                var before = Done(); var known = Longest;
                var posted = Stopwatch.GetTimestamp();
                try { _dispatcher.InvokeAsync(() => answered.Set(), DispatcherPriority.Send); }
                catch (InvalidOperationException) { return; }
                // Waited for here, so that a long hold is measured as it goes, not only once it ends.
                while (!answered.Wait(50) && !_stop.IsSet) Note(Stopwatch.GetElapsedTime(posted));
                if (_stop.IsSet) return;
                var waited = Stopwatch.GetElapsedTime(posted);
                Note(waited); Interlocked.Increment(ref _samples);
                if (waited <= known) continue;
                var after = Done();
                _said = string.Create(CultureInfo.InvariantCulture, $"{Stopwatch.GetElapsedTime(_began, posted).TotalSeconds:0.0} s after the opening began, its thread computing {(after.Computed - before.Computed).TotalMilliseconds:0} ms of it, {after.Methods - before.Methods} methods compiled in {(after.Compiled - before.Compiled).TotalMilliseconds:0} ms, collector {(after.Paused - before.Paused).TotalMilliseconds:0} ms");
            }
        }
        private void Note(TimeSpan waited)
        {
            for (var known = Interlocked.Read(ref _longest); waited.Ticks > known; known = Interlocked.Read(ref _longest))
                if (Interlocked.CompareExchange(ref _longest, waited.Ticks, known) == known) return;
        }
        public void Dispose() { _stop.Set(); _thread.Join(TimeSpan.FromSeconds(2)); }
    }
}
