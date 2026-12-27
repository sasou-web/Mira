using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Mira.Core;
using Mira.Mac.Services;
using Mira.Mac.Views;
using static Mira.Core.Lang;

namespace Mira.Mac;

public partial class App : Application
{
    private InterfaceWatchdog? _watchdog;
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    private static MainWindow? Main => (Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow as MainWindow;
    private void About_Click(object? sender, EventArgs e) => Updates.Open(Updates.Project);
    // The window first, when it was closed to the Dock.
    private void Settings_Click(object? sender, EventArgs e) { Main?.Reopen(); Main?.Go("settings"); }
    private void Updates_Click(object? sender, EventArgs e) { if (Main is { } window) { window.Reopen(); _ = Updates.CheckAsync(window, asked: true); } }
    public override void OnFrameworkInitializationCompleted()
    {
        Views.Squircle.ShapeButtons();
        Views.Ui.FollowContrast(Resources);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            if (Array.IndexOf(args, "--video-probe") is var probe and >= 0 && probe + 1 < args.Length)
            { Checks.VideoProbe.Start(desktop, args[probe + 1], args.Contains("--software")); base.OnFrameworkInitializationCompleted(); return; }
            // --data <folder>: another profile (the self-check uses a fresh one).
            var data = Array.IndexOf(args, "--data") is var index and >= 0 && index + 1 < args.Length ? Path.GetFullPath(args[index + 1]) : null;
            // The session's token goes to the login keychain. The checks keep it in their profile's file, so that no keychain
            // question can hold their sign-in on a Mac nobody watches (GitHub's); the self-check checks the keychain apart,
            // with a time limit. The key of « Tailscale intégré » goes the same way (Profile.TailnetKey), in the same item:
            // one question from macOS after an update rather than one per secret.
            var checks = args.Any(x => x is "--self-check" or "--tailnet-check" or "--gallery" or "--smooth-check" or "--start-check");
            var tokens = OperatingSystem.IsMacOS() && !checks ? new KeychainVault(new Keychain(), data ?? Profile.DefaultDirectory()) : null;
            Views.Menus.Watch();
            Profile profile;
            // Mira's folder refused (another account's, a disk that is full or read only): said in a window, never a Mira that
            // does not open without a word.
            try { profile = new Profile(data, tokens); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                SystemLanguage.Apply(null);
                desktop.MainWindow = new Views.StartRefused(data ?? Profile.DefaultDirectory()); base.OnFrameworkInitializationCompleted(); return;
            }
            Playback.MpvPlayer.Fonts = new Core.SubtitleFonts(Path.Combine(profile.DirectoryPath, "subtitle-fonts"), Views.SubtitleSample.Open);
            // What went wrong last time (a freeze, an end on an error), said once the start is done: taken before the
            // watchdog starts, which could otherwise say this start's own freeze as last time's. Never in the checks.
            var trouble = checks ? ErrorLog.Trouble.None : ErrorLog.TakeTrouble(profile.DirectoryPath);
            var window = new MainWindow(args, profile) { LastTrouble = trouble };
            desktop.MainWindow = window;
            // The spinning wheel (« ne répond pas » in Force Quit): written with what held the window (errors.log,
            // InterfaceWatchdog), as on Windows. Once the window is open and its thread turns; not under a debugger, which
            // stops the window at each breakpoint.
            window.Opened += (_, _) =>
            {
                if (_watchdog is not null || System.Diagnostics.Debugger.IsAttached) return;
                _watchdog = new InterfaceWatchdog(profile.DirectoryPath, action => Dispatcher.UIThread.Post(action, DispatcherPriority.Send), () => MpvClient.NativeCall, () => window.WatchdogDoing);
                desktop.Exit += (_, _) => _watchdog.Dispose();
            };
            NameMenu();
            // mira:// links (« Ouvrir dans Mira » of Mira web, CFBundleURLTypes in tools/mac/package.sh), given by macOS
            // to the Mira already open, or to the one it starts for them. A click on the Dock icon (Reopen) brings back
            // the window closed with ⌘W.
            if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activation)
                activation.Activated += (_, e) =>
                {
                    if (e is ProtocolActivatedEventArgs { Kind: ActivationKind.OpenUri } link) Dispatcher.UIThread.Post(() => { window.Reopen(); window.OpenLink(link.Uri.OriginalString); });
                    else if (e.Kind == ActivationKind.Reopen) Dispatcher.UIThread.Post(window.Reopen);
                };
            Dispatcher.UIThread.UnhandledException += (_, e) => Unhandled(desktop, e);
            // As on Windows: another thread's error ends Mira whatever is done here, written first; a task nobody awaited, written.
            AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception ex) ErrorLog.AppendFatal(window.Profile.DirectoryPath, ex); };
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                if (e.Exception.InnerExceptions.All(x => x is OperationCanceledException or System.Net.Http.HttpRequestException)) return;
                ErrorLog.Append(window.Profile.DirectoryPath, e.Exception); e.SetObserved();
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
    /// <summary>The Mira menu of the menu bar (App.axaml), in Mira's language: set by the window as it opens.</summary>
    private void NameMenu()
    {
        // A separator is a NativeMenuItem too (header « - »): left out, or the three headers never match and stay in French.
        if (NativeMenu.GetMenu(this)?.Items.OfType<NativeMenuItem>().Where(x => x is not NativeMenuItemSeparator).ToList() is not [var about, var settings, var updates]) return;
        about.Header = L("À propos de Mira", "About Mira");
        settings.Header = L("Réglages…", "Settings…");
        updates.Header = L("Rechercher une mise à jour…", "Check for updates…");
    }
    /// <summary>As on Windows: an unexpected error is logged (errors.log) and said, rather than closing Mira without a word.</summary>
    private static void Unhandled(IClassicDesktopStyleApplicationLifetime desktop, DispatcherUnhandledExceptionEventArgs e)
    {
        if (desktop.MainWindow is not MainWindow window) return;
        ErrorLog.Append(window.Profile.DirectoryPath, e.Exception);
        // The checks fail on it, with the stack in their log.
        if (window.Args.Contains("--self-check") || window.Args.Contains("--tailnet-check") || window.Args.Contains("--smooth-check") || window.Args.Contains("--start-check")) return;
        e.Handled = true;
        // Closing, or not open yet: nothing is left to retry from, and a hidden window would keep Mira running. It ends.
        if (window.IsClosing || !window.IsVisible && !window.InDock) { desktop.Shutdown(1); return; }
        window.Notice(FailedText);
    }
    /// <summary>What an unexpected error says, once written to errors.log.</summary>
    internal static string FailedText => L("Une opération n’a pas abouti. Tu peux réessayer ; la progression déjà enregistrée reste conservée.", "Something didn’t work. You can try again; the progress already saved is kept.");
}
