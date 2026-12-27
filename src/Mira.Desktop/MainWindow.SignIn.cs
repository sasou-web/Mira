using System.Windows;
using Mira.Core;
using Mira.Desktop.Services;

namespace Mira.Desktop;

/// <summary>
/// Mira back by itself after a restart, on the PC of Jellyfin (<see cref="SignInStart"/>): the Run key kept as the
/// setting and this PC say (read every minute with the PC's sessions, MainWindow.KeepAwake.cs), and a start at sign-in
/// by the clock: the window placed and shown only when asked for (its icon, the Start menu, a mira:// link).
/// </summary>
public partial class MainWindow
{
    /// <summary>Started hidden by the clock, by Windows when the person signed in or by its own update installed there
    /// (ClockInstall): never in front, never in the taskbar until shown.</summary>
    private bool AtSignIn => _args.Contains(SignInStart.Flag) || _args.Contains(Mira.Core.Updates.ClockInstall.Argument);
    /// <summary>Started hidden and never shown yet: placed the first time it shows, on the screens there are then (<see cref="FitToScreen"/>).</summary>
    private bool _placeLater;
    /// <summary>This copy is the one Windows starts at sign-in; null until judged.</summary>
    private bool? _signInWritten;

    private void KeepSignInStart(bool jellyfinHere)
    {
        // Checks, the demo and other profiles (--data, which Windows would start without its profile) never touch the person's registry.
        if (_demo || App.ShellValidation || IsCheckRun || _args.Contains("--data") || Environment.ProcessPath is not { } executable) return;
        var current = SignInLaunch.Current();
        var step = SignInStart.Plan(jellyfinHere, _settings.OpenAtSignIn, current, executable);
        if (step != SignInStart.Step.Keep) current = SignInLaunch.Apply(step, executable);
        var written = current == SignInStart.Command(executable);
        var changed = _signInWritten != written;
        _signInWritten = written;
        // Windows relaunching Mira after a restart (Windows Update, shutdown /g) does so by the clock too (Dell, 2026-11-18:
        // it came back with its window, the Run key's start then ending as the second Mira).
        if (changed) SignInLaunch.RestartByTheClock(written);
        if (changed && SettingsOverlay.Visibility == Visibility.Visible) ShowSignInStart();
    }

    /// <summary>The row of Réglages → Serveur → Jellyfin: only on the PC of the account's Jellyfin.</summary>
    private void ShowSignInStart()
    {
        var here = !_demo && !App.ShellValidation && _client is { } client && _awakeServer is { Local: true } known && known.Server == client.Connection.Server;
        SignInStartRow.Visibility = here ? Visibility.Visible : Visibility.Collapsed;
        if (!here) return;
        SignInStartCheck.IsChecked = _settings.OpenAtSignIn;
        // Said only when it does not work: Windows turned it off, or could not save it.
        var (written, off) = (_signInWritten == true, SignInLaunch.TurnedOffInWindows());
        SignInStartState.Text = _settings.OpenAtSignIn && (off || !written) ? SignInStart.State(true, written, off) : "";
    }

    private void SignInStart_Click(object sender, RoutedEventArgs e)
    {
        _settings.OpenAtSignIn = SignInStartCheck.IsChecked == true; TrySaveSettings();
        KeepSignInStart(jellyfinHere: true); ShowSignInStart();
    }

    /// <summary>
    /// After the first Show of a start at sign-in: the window hidden for real. a Hide in Loaded (raised before Show is over) left
    /// WPF saying « hidden » and the window shown off every screen, still drawn (Dell, 2026-11-19: IsWindowVisible true at
    /// -21845, -21845, out of the taskbar). Windows' own state is checked too.
    /// </summary>
    internal void PutAwayAtSignIn()
    {
        if (!AtSignIn) return;
        Hide();
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero && IsWindowVisible(handle)) ShowWindow(handle, 0); // SW_HIDE
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);

    /// <summary>
    /// Before the first show after a start at sign-in: where the window was last left, in the taskbar again. True when it
    /// is to be maximized once shown (set before, Windows would show it at once, wherever it is). The screens are read
    /// now: Mira may have been by the clock for days, and a second screen unplugged since took the window with it.
    /// </summary>
    private bool PlaceAfterSignIn()
    {
        if (!_placeLater) return false;
        _placeLater = false;
        ShowInTaskbar = true; ShowActivated = true;
        if (TakePlace() is { } placement) Screens.Move(new System.Windows.Interop.WindowInteropHelper(this).Handle, placement.Window);
        else (Left, Top) = (0, 0);
        if (_settings.WindowMaximized) _lastVisibleState = WindowState.Maximized;
        return _settings.WindowMaximized;
    }
}
