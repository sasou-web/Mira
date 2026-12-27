using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Markup;
using Mira.Core;
using Mira.Core.Updates;
using Mira.Desktop.Services;

namespace Mira.Desktop;

public partial class App : Application
{
    private Mutex? _instance;
    private InstanceActivation? _activation;
    private MainWindow? _window;
    private InterfaceWatchdog? _watchdog;
    // Also read by the activation pipe's thread.
    private volatile bool _shown, _activationPending, _leaving;
    /// <summary>A mira:// link given to a launch while this one was starting: opened once the window is there.</summary>
    private volatile string? _pendingLink;
    internal static string ShellAppId { get; private set; } = WindowsIdentity.AppId;
    internal static bool ShellValidation { get; private set; }
    /// <summary>Options of the validation harnesses: refused by a package, never handed over to an unelevated start.</summary>
    private static readonly string[] ValidationOptions = ["--visual-check", "--player-check", "--windows-check", "--torlink-check", "--public-gallery",
        "--readme-gallery", "--server-check", "--together-check", "--together-member", "--tailnet-check", "--smooth-check", "--start-check", "--ui-audit",
        "--qa-window", "--perf-probe", "--test-media", "--colour-media", "--loop-test-media", "--tailnet-control"];
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Views.ClearText.Register(); Views.WindowRoom.Register();
        // A mira:// link (« Ouvrir dans Mira » of Mira web, registered by WindowsIdentity): a web page wrote it, so nothing
        // else of that command line is read, and the link itself only ever offers to join a group or a home, the person
        // deciding (MainWindow.OpenLink; a home asks its password).
        // Started again without administrator rights (Unelevated): the marker comes off before anything reads the arguments.
        var original = Unelevated.WithoutMarker(e.Args, out var handedOver);
        var args = original; string? link = null;
        if (args.FirstOrDefault() == "--open") { link = args.Length == 2 ? args[1] : null; args = []; }
#if !MIRA_VALIDATION
        // A package: the validation harnesses are not in it (Mira.Desktop.csproj), and their options open nothing.
        if (args.Any(ValidationOptions.Contains)) { Shutdown(2); return; }
#endif
        // The downloaded version replacing the old files: no window, no profile, no single-instance lock.
        if (args.FirstOrDefault() == "--apply-update") { Shutdown(UpdateApplier.Run(args)); return; }
        // Run by the uninstaller, before it removes this file.
        if (args.FirstOrDefault() == Leaving.Argument) { Shutdown(BeforeUninstall.Run()); return; }
        if (args.Contains("--register-windows"))
        {
            WindowsIdentity.SetProcessIdentity(WindowsIdentity.AppId);
            // Run by the installer, after it wrote its language: the Start menu shortcut's description is in it.
            Lang.Use(Lang.Resolve(ChosenLanguage(Path.Combine(AppContext.BaseDirectory, "data")), InstalledLanguage(), CultureInfo.CurrentUICulture));
            WindowsIdentity.Register();
            var shortcutArg = Array.IndexOf(args, "--shortcut");
            if (shortcutArg >= 0 && shortcutArg + 1 < args.Length) WindowsIdentity.WriteShortcut(args[shortcutArg + 1], Environment.ProcessPath!);
            Shutdown(WindowsIdentity.RegistrationError is null ? 0 : 1); return;
        }
        // Reopened by a closing Mira ("Redémarrer" when no installation could start): let that process end first.
        var afterArg = Array.IndexOf(args, "--after");
        if (afterArg >= 0 && afterArg + 1 < args.Length && int.TryParse(args[afterArg + 1], out var previous) && previous != Environment.ProcessId)
            try { using var closing = System.Diagnostics.Process.GetProcessById(previous); closing.WaitForExit(30_000); } catch (ArgumentException) { } catch (InvalidOperationException) { }
        var dataArg = Array.IndexOf(args, "--data");
        if (args.Contains("--public-gallery") &&
            (!args.Contains("--demo") || dataArg < 0 || dataArg + 1 >= args.Length || Array.IndexOf(args, "--public-gallery") + 1 >= args.Length))
        { Shutdown(2); return; }
        var directory = dataArg >= 0 && dataArg + 1 < args.Length ? args[dataArg + 1] : Path.Combine(AppContext.BaseDirectory, "data");
        if (args.Contains("--public-gallery") && Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
        { Shutdown(2); return; }
        AppFiles.ProfileDirectory = Path.GetFullPath(directory);
        // Setup's "Télécharger le moteur vidéo mpv" task: no window, and an engine already on this PC is kept.
        if (args.Contains("--install-engine")) { Shutdown(InstallEngine(directory)); return; }
        // Elevated (« Run as administrator », or opened by an elevated window or Setup): Mira hands over to a start with the
        // person's own rights, so that nothing it opens, updates or reopens by the clock stays elevated (Unelevated).
        var harness = args.Any(ValidationOptions.Contains) || args.Contains("--demo") || (dataArg >= 0 && args.Contains("--offscreen"));
        if (Unelevated.ShouldRestart(UnelevatedStart.Elevation(), handedOver, harness, AppContext.BaseDirectory,
            [Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.Windows)]))
        {
            if (UnelevatedStart.Start(Environment.ProcessPath!, Unelevated.WithProfile(original, AppFiles.ProfileDirectory), AppContext.BaseDirectory) is not { } why) { Shutdown(); return; }
            ErrorLog.Note(AppFiles.ProfileDirectory, "Started as an administrator, could not start again without: " + why);
        }
        var installed = Updater.Detect(AppContext.BaseDirectory, !File.Exists(Path.Combine(AppContext.BaseDirectory, "Mira.dll"))) == InstallKind.Installer;
        UseLanguage(args, dataArg >= 0, installed);
        // Same key as the update lock of this profile.
        var key = UpdateLock.Key(directory); var instance = "Local\\Mira-" + key;
        ShellValidation = dataArg >= 0 || args.Any(x => x is "--demo" or "--visual-check" or "--player-check" or "--windows-check" or "--qa-window");
        ShellAppId = ShellValidation ? WindowsIdentity.AppId + ".Validation." + key : WindowsIdentity.AppId;
        WindowsIdentity.SetProcessIdentity(ShellAppId);
        // Started by Windows at sign-in (SignInStart): never a window or a message box. An update or another Mira of this
        // profile at that moment: this start just ends.
        var atSignIn = args.Contains(SignInStart.Flag);
        if (atSignIn && UpdateLock.Busy(directory, installed)) { Shutdown(); return; }
        // Opened again by its own update while it was by the clock (ClockInstall): hidden too, but Setup may still be ending.
        var byTheClock = args.Contains(ClockInstall.Argument);
        // A second round only after a Mira of this profile that was closing has ended: this launch then opens as usual.
        for (var attempt = 0; ; attempt++)
        {
            // The files of this copy are being replaced by an update, or its installer runs: wait rather than start half-replaced.
            if (!WaitForUpdate(directory, installed, TimeSpan.FromSeconds(byTheClock ? 120 : 30), out var ending))
            {
                if (byTheClock || ending) { Shutdown(); return; }
                MessageBox.Show(L("Mira est en cours de mise à jour. Relance-le dans un instant.", "Mira is being updated. Open it again in a moment."), "Mira"); Shutdown(); return;
            }
            // An update of this folder cut short (power loss): its previous files come back and Mira starts again on them.
            if (UpdateApplier.RecoverAtStartup(directory, args, instance)) { Shutdown(); return; }
            _instance = new Mutex(true, instance, out var created);
            if (created) break;
            if (atSignIn || byTheClock) { _instance.Dispose(); _instance = null; Shutdown(); return; }
            var answer = InstanceActivation.ShowExisting(key, link);
            // Its window comes forward, or shows by itself once it has started.
            if (answer is ActivationAnswer.Shown or ActivationAnswer.Starting) { _instance.Dispose(); _instance = null; Shutdown(); return; }
            // Closing (its last progress being sent, an update starting), or past its window and about to end: it releases
            // the lock as it ends. A Mira that does not answer at all is open but busy.
            var released = attempt == 0 && WaitReleased(_instance, TimeSpan.FromSeconds(answer == ActivationAnswer.Closing ? 30 : 3));
            _instance.Dispose(); _instance = null;
            if (released) continue;
            MessageBox.Show(answer == ActivationAnswer.Closing ? L("Mira est encore en train de se fermer. Relance-le dans un instant.", "Mira is still closing. Open it again in a moment.")
                : L("Mira est déjà ouvert. Retrouve-le dans la barre des tâches ou près de l’horloge.", "Mira is already open. Find it in the taskbar or by the clock."), "Mira");
            Shutdown(); return;
        }
        // Listening from now on: a launch while this one starts is answered « starting » instead of « déjà ouvert ».
        _activation = new InstanceActivation(key, Activate, Leave);
        // --windows-check: the whole failure, stack included, for the harness that reads its output folder.
        bool CheckFailed(Exception exception)
        {
            if (!args.Contains("--windows-check") || !args.Contains("--demo") || dataArg < 0) return false;
            var output = args[Array.IndexOf(args, "--windows-check") + 1]; Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, "failure.txt"), exception.ToString());
            return true;
        }
        // The only Mira of this profile, before any engine is loaded: a newer engine prepared last time replaces Mira's own.
        MpvInstaller.ActivatePrepared(AppFiles.ProfileDirectory);
        // Another thread's error ends the process whatever is done here (a TorLink pipe, a timer, the video's pace): written
        // first, otherwise Mira just disappears and nothing on the PC says why. An exception of a task nobody awaited ends
        // nothing: written too (not a cancel or the network failing), it is a fault all the same.
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        { if (args.ExceptionObject is Exception ex && !CheckFailed(ex)) ErrorLog.AppendFatal(AppFiles.ProfileDirectory, ex); };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            if (args.Exception.InnerExceptions.All(x => x is OperationCanceledException or System.Net.Http.HttpRequestException)) return;
            ErrorLog.Append(AppFiles.ProfileDirectory, args.Exception); args.SetObserved();
        };
        DispatcherUnhandledException += (_, args) =>
        {
            if (CheckFailed(args.Exception)) { args.Handled = true; Shutdown(1); return; }
            ErrorLog.Append(AppFiles.ProfileDirectory, args.Exception);
            args.Handled = true;
            // Closing, or before the window showed: nothing is left to retry from, only a process without a window that
            // keeps the single-instance lock (every relaunch would say "déjà ouvert"). Mira ends instead.
            if (!_shown || _window is not { IsClosing: false } window) { Shutdown(1); return; }
            // In Mira's own message, at most once a minute, with the log at hand (a system box, the same each time, was).
            try { window.ReportUnexpected(); } catch (Exception ex) { ErrorLog.Append(AppFiles.ProfileDirectory, ex); }
        };
        // What went wrong last time (a freeze, an end on an error), said once the window is there: taken before the watchdog
        // starts, which could otherwise say this start's own freeze as last time's. A start at sign-in shows nothing: kept.
        var trouble = ShellValidation || atSignIn || byTheClock ? ErrorLog.Trouble.None : ErrorLog.TakeTrouble(AppFiles.ProfileDirectory);
        try
        {
            var window = _window = new MainWindow(args) { LastTrouble = trouble };
            // --ui-audit: on screen (WPF keeps a menu on the screen, not in the window: only there is it placed for real), never
            // activated, out of the taskbar, under every other window once shown.
            if (args.Contains("--ui-audit")) { window.ShowActivated = false; window.WindowStartupLocation = WindowStartupLocation.Manual; window.Left = 0; window.Top = 0; window.ShowInTaskbar = false; }
            else if (args.Contains("--visual-check") || args.Contains("--player-check") || args.Contains("--public-gallery") || args.Contains("--readme-gallery") || args.Contains("--server-check") || args.Contains("--together-check") || args.Contains("--together-member") || args.Contains("--tailnet-check") || args.Contains("--smooth-check") || args.Contains("--start-check")) { window.ShowActivated = false; window.WindowStartupLocation = WindowStartupLocation.Manual; window.Left = -30000; window.Top = -30000; window.ShowInTaskbar = false; }
            // --offscreen: validation runs with an isolated profile (update checks) stay off the user's screen, closable as usual.
            else if (args.Contains("--offscreen") && dataArg >= 0) { window.ShowActivated = false; window.WindowStartupLocation = WindowStartupLocation.Manual; window.Left = -30000; window.Top = -30000; }
            if (args.Contains("--qa-window")) window.Title = L("Mira · Validation du lecteur", "Mira · Player validation");
#if MIRA_VALIDATION
            // --ui-audit: cloaked before it is ever shown, with every menu and dialog it opens (Checks/AuditCloak.cs).
            if (args.Contains("--ui-audit")) window.KeepUnderEverything();
#endif
            window.Show(); _shown = true;
            // « Ne répond pas »: written with what held the window (errors.log, InterfaceWatchdog). Not under a debugger, which
            // stops the window at each breakpoint.
            if (!System.Diagnostics.Debugger.IsAttached)
                _watchdog = new InterfaceWatchdog(AppFiles.ProfileDirectory, action => Dispatcher.BeginInvoke(action, System.Windows.Threading.DispatcherPriority.Send),
                    () => MpvClient.NativeCall, () => window.WatchdogDoing);
            // Started at sign-in: put away by the clock once shown (MainWindow.SignIn.cs).
            window.PutAwayAtSignIn();
#if MIRA_VALIDATION
            if (args.Contains("--ui-audit")) window.KeepUnderEverything();
#endif
            // Uninstalled while it was starting.
            if (_leaving) { window.LeaveForGood(); return; }
            // Launched again while this one was starting: brought forward now that it is there.
            if (_activationPending) window.RestoreFromWindows();
            if ((link ?? _pendingLink) is { } opened) window.OpenLink(opened);
        }
        // No window to retry from (the data folder read-only on a first start, a full disk): say why and end.
        catch (Exception ex)
        {
            if (CheckFailed(ex)) { Shutdown(1); return; }
            ErrorLog.Append(AppFiles.ProfileDirectory, ex);
            if (!ShellValidation && !atSignIn && !byTheClock) MessageBox.Show(ex is IOException or UnauthorizedAccessException
                ? L($"Mira ne peut pas écrire dans son dossier de données :\n{AppFiles.ProfileDirectory}\n\nVérifie qu’il reste de la place sur le disque et que ce dossier n’est pas en lecture seule, ou place Mira dans un dossier à toi (Documents, par exemple), puis relance-le.",
                    $"Mira can’t write to its data folder:\n{AppFiles.ProfileDirectory}\n\nCheck that the drive has free space and that this folder isn’t read-only, or put Mira in a folder of your own (Documents, for example), then open it again.")
                : L("Mira n’a pas pu démarrer. Relance-le dans un instant.", "Mira couldn’t start. Open it again in a moment."), "Mira", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1); return;
        }
        // The installed copy keeps the Start menu's shortcut; another copy only fills in a missing or broken one.
        if (!ShellValidation) Dispatcher.BeginInvoke(() => { if (WindowsIdentity.ShouldRegister(installed)) WindowsIdentity.Register(); }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }
    /// <summary>
    /// What a second launch of this profile is told, from the pipe's thread (with the mira:// link it was given, if any): « starting » before the window shows (it
    /// is brought forward once shown), « closing » once closing has begun, else the window comes forward.
    /// </summary>
    private ActivationAnswer Activate(string? link)
    {
        if (!_shown) { _activationPending = true; if (link is not null) _pendingLink = link; return ActivationAnswer.Starting; }
        if (_window is not { IsClosing: false } window) return ActivationAnswer.Closing;
        Dispatcher.BeginInvoke(() => { window.RestoreFromWindows(); if (link is not null) window.OpenLink(link); });
        return ActivationAnswer.Shown;
    }
    /// <summary>Mira's uninstaller is running (the pipe's thread): Mira ends, now or once its window is there.</summary>
    private void Leave()
    {
        _leaving = true;
        if (_shown && _window is { } window) Dispatcher.BeginInvoke(window.LeaveForGood);
    }
    /// <summary>
    /// Waits while this copy is being updated, or its installer runs, with a small window that says so (instead of a
    /// launch that seems to do nothing for up to 30 s) and without blocking the UI thread. False when it still runs
    /// after <paramref name="timeout"/>, or when the window is closed. <paramref name="ending"/>: Windows closed the
    /// session, or Setup closed Mira, while it waited: nothing opens nor is said any more.
    /// </summary>
    private bool WaitForUpdate(string directory, bool installed, TimeSpan timeout, out bool ending)
    {
        ending = false;
        if (!UpdateLock.Busy(directory, installed)) return true;
        // Closing the waiting window must not end Mira as its last window.
        var mode = ShutdownMode;
        if (!TrySetShutdownMode(ShutdownMode.OnExplicitShutdown)) { ending = true; return false; }
        var frame = new System.Windows.Threading.DispatcherFrame(); var idle = false; var waiting = true;
        var window = new Window
        {
            Title = "Mira", Width = 380, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 0, 0)),
            Content = new System.Windows.Controls.TextBlock { Text = L("Mira termine une mise à jour : il s’ouvre dès qu’elle est finie.", "Mira is finishing an update: it opens as soon as it’s done."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24), FontSize = 14, Foreground = System.Windows.Media.Brushes.WhiteSmoke }
        };
        window.Closed += (_, _) => { waiting = false; frame.Continue = false; };
        _ = UpdateLock.WaitIdleAsync(directory, installed, timeout).ContinueWith(done => Dispatcher.BeginInvoke(() =>
        { idle = done.IsCompletedSuccessfully && done.Result; waiting = false; frame.Continue = false; }), TaskScheduler.Default);
        try
        {
            window.Show();
            if (waiting) System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
        finally { if (window.IsVisible) window.Close(); ending = !TrySetShutdownMode(mode); }
        return idle && !ending;
    }
    /// <summary>
    /// False once the application is shutting down, where WPF refuses the change with an exception: thrown while Mira waited
    /// for an update as the session closed, it ended Mira on an error (Dell, 2026-12-01).
    /// </summary>
    private bool TrySetShutdownMode(ShutdownMode mode)
    {
        try { ShutdownMode = mode; return true; }
        catch (InvalidOperationException) { return false; }
    }
    /// <summary>
    /// Mira's language, before any window: the one chosen in its settings, else the one chosen when installing it (Inno
    /// Setup writes "english" or "french" for the installed copy), else French on a French Windows, else English.
    /// Validation runs are in French, the language of what they check, unless <c>--language en</c> says otherwise; the
    /// public captures follow the system, as a first start does.
    /// </summary>
    private static void UseLanguage(string[] args, bool isolated, bool installed)
    {
        var forced = Array.IndexOf(args, "--language") is var at and >= 0 && at + 1 < args.Length && isolated ? args[at + 1] : null;
        if (forced is null && args.Any(x => x is "--visual-check" or "--player-check" or "--windows-check" or "--torlink-check" or "--server-check" or "--together-check" or "--together-member" or "--tailnet-check" or "--smooth-check" or "--start-check" or "--qa-window" or "--perf-probe")) forced = Lang.French;
        // Windows' own language, for the tracks' order of a device that never chose: read before Mira's takes its place.
        TrackLanguages.UseDevice(CultureInfo.CurrentUICulture);
        Lang.Use(Lang.Resolve(forced ?? ChosenLanguage(AppFiles.ProfileDirectory), installed ? InstalledLanguage() : null, CultureInfo.CurrentUICulture), unbroken: true);
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = Lang.Culture;
        // Dates, numbers and hyphenation that WPF formats itself (bindings, StringFormat).
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(Lang.Culture.IetfLanguageTag)));
    }
    /// <summary>The settings' "Language", read alone: an unreadable file is LocalProfile's to report.</summary>
    private static string? ChosenLanguage(string profile)
    {
        try
        {
            using var settings = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(profile, "settings.json")));
            if (settings.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var property in settings.RootElement.EnumerateObject())
                if (property.NameEquals("Language") || property.Name.Equals("language", StringComparison.OrdinalIgnoreCase)) return property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
    /// <summary>What the installer wrote (HKCU\Software\Mira, Language): the language chosen in its first screen.</summary>
    private static string? InstalledLanguage()
    {
        try { using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Mira"); return key?.GetValue("Language") as string; }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }
    /// <summary>Whether the Mira holding the lock released it (or ended without releasing it) within <paramref name="timeout"/>.</summary>
    private static bool WaitReleased(Mutex mutex, TimeSpan timeout)
    {
        try { if (!mutex.WaitOne(timeout)) return false; }
        catch (AbandonedMutexException) { }
        mutex.ReleaseMutex(); return true;
    }
    private static int InstallEngine(string directory)
    {
        // An engine chosen by hand stays; another program's found on this PC does not stop Mira's own (Daft, 2026-12-05).
        if (Playback.MpvEngine.Chosen(new LocalProfile(directory).LoadSettings().MpvPath) is { } chosen && File.Exists(chosen)) return 0;
        try { Task.Run(() => Mira.Core.MpvInstaller.InstallAsync(AppFiles.ProfileDirectory)).GetAwaiter().GetResult(); return 0; }
        // Setup goes on: Mira offers the engine again before the first playback.
        catch (Exception ex) when (ex is IOException or HttpRequestException or UnauthorizedAccessException) { return 1; }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        _watchdog?.Dispose(); _activation?.Dispose(); _instance?.ReleaseMutex(); _instance?.Dispose(); base.OnExit(e);
    }
}
