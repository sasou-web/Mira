using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Mira.Core;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

// The picture kept and the frame steps, as on Windows (PictureCapture; ogsas, 2026-12-04: nothing in the bar, the keys
// and the right click on the picture): ⌘S, the comma and the full stop (the semicolon too: the AZERTY's key there).
public sealed partial class PlayerPage
{
    private bool _capturing;
    /// <summary>Where the right click on the picture was: over the bars, no menu.</summary>
    private Point? _rightAt;

    /// <summary>The picture as the file has it, subtitles included when they show, into Pictures › Mira and onto the clipboard.</summary>
    private async Task CapturePictureAsync()
    {
        if (_mpv is null || !_loaded || _capturing) return;
        _capturing = true;
        try
        {
            var folder = PictureCapture.DefaultFolder;
            Directory.CreateDirectory(folder);
            var path = PictureCapture.Unique(folder, PictureCapture.Name(_session.Item, _session.Position), File.Exists);
            if (!await _mpv.CommandAsync(PictureCapture.Command(path)) || !File.Exists(path)) { _shell.Notice(PictureCapture.Failed, tone: NoticeTone.Error); return; }
            _shell.Notice(MacPasteboard.CopyPng(path) ? PictureCapture.Captured : PictureCapture.SavedOnly, PictureCapture.Show, () => Reveal(path), sticky: false, tone: NoticeTone.Done);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _shell.Notice(PictureCapture.Failed, tone: NoticeTone.Error); }
        finally { _capturing = false; }
    }
    /// <summary>One frame forward or back; playing, Mira's own pause first (a group pauses with it), then the step.</summary>
    private void StepFrame(bool forward)
    {
        if (_mpv is null || !_loaded) return;
        if (!_mpv.Flag("pause")) TogglePause();
        if (_mpv.TryCommand(PictureCapture.Step(forward))) _steppingUntil = Environment.TickCount64 + PictureCapture.StepHoldMs;
    }
    /// <summary>Until when mpv's pause, lifted by a frame step, is still a pause (<see cref="PictureCapture.PausedThrough"/>).</summary>
    private long _steppingUntil;
    /// <summary>⌘S and the frame keys, read before the player's other keys (PlayerPage.Keys). True when taken.</summary>
    private bool CaptureKey(KeyEventArgs e, bool again)
    {
        if (_mini || e.Source is TextBox) return false;
        if (e.Key == Key.S && e.KeyModifiers == KeyModifiers.Meta) { if (!again) _ = CapturePictureAsync(); return true; }
        if (e.KeyModifiers != KeyModifiers.None || e.KeySymbol is not ("," or "." or ";") || !_loaded) return false;
        StepFrame(e.KeySymbol != ","); ShowControls();
        return true;
    }
    /// <summary>The right click on the picture: capture, its folder, a frame back or forward. Not in the mini-player nor over the bars.</summary>
    private void AttachCaptureMenu()
    {
        _videoHost.PointerPressed += (_, e) => { if (e.GetCurrentPoint(_videoHost).Properties.IsRightButtonPressed) _rightAt = e.GetPosition(_chrome); };
        Ui.MenuOn(_videoHost, () =>
        {
            if (!_loaded || _mini || FailureShown || _rightAt is { } at && InBarBand(at)) return null;
            ShowControls();
            var menu = new ContextMenu();
            menu.Items.Add(Ui.Entry(PictureCapture.CaptureLabel + " · ⌘S", "camera", () => _ = CapturePictureAsync()));
            if (Directory.Exists(PictureCapture.DefaultFolder)) menu.Items.Add(Ui.Entry(PictureCapture.FolderLabel, "folder", () => Open(PictureCapture.DefaultFolder)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.Entry(PictureCapture.PreviousFrame + " · ,", "back", () => StepFrame(false)));
            menu.Items.Add(Ui.Entry(PictureCapture.NextFrame + " · .", "next", () => StepFrame(true)));
            return menu;
        });
    }
    private static void Reveal(string path) => Run("-R", path);
    private static void Open(string folder) => Run(folder);
    private static void Run(params string[] arguments)
    {
        try { var start = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false }; foreach (var a in arguments) start.ArgumentList.Add(a); using var _ = Process.Start(start); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
