using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Mira.Core;
using static Mira.Core.Lang;

namespace Mira.Desktop;

/// <summary>
/// The picture kept and the frame steps (PictureCapture): Ctrl+S, the two keys beside M (comma and full stop on a QWERTY,
/// comma and semicolon on an AZERTY: Windows names them by their virtual key), and the right click on the picture.
/// Nothing in the player's bar: ogsas's choice of 2026-12-04, the keys are how it is done.
/// </summary>
public partial class MainWindow
{
    private bool _capturing;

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
            // mpv writes it on its own thread: a 4K PNG takes a moment, the window keeps answering.
            if (!await _mpv.CommandAsync(PictureCapture.Command(path)) || !File.Exists(path)) { SetError(PictureCapture.Failed); return; }
            var copied = CopyPicture(path);
            SetNotice(copied ? PictureCapture.Captured : PictureCapture.SavedOnly, PictureCapture.Show, () => ShowInExplorer(path), sticky: false, tone: NoticeTone.Done);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SetError(PictureCapture.Failed); }
        finally { _capturing = false; }
    }
    /// <summary>
    /// The picture on the clipboard three ways: the image (Paint, Word), the PNG itself (the browsers, which keep its
    /// quality) and the file (Explorer, Discord). False when another app holds the clipboard.
    /// </summary>
    private static bool CopyPicture(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            var image = new BitmapImage();
            image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = new MemoryStream(bytes); image.EndInit(); image.Freeze();
            var data = new DataObject();
            data.SetImage(image);
            data.SetData("PNG", new MemoryStream(bytes));
            data.SetFileDropList([path]);
            Clipboard.SetDataObject(data, true);
            return true;
        }
        catch (Exception ex) when (ex is COMException or ExternalException or IOException or NotSupportedException or ArgumentException) { return false; }
    }

    /// <summary>
    /// One frame forward or back. Playing, the film pauses first through Mira's own pause (a group pauses with it), then
    /// steps: mpv's own step would pause this device alone.
    /// </summary>
    private void StepFrame(bool forward)
    {
        if (_mpv is null || !_loaded) return;
        if (!_mpv.Flag("pause")) Pause_Click(this, new());
        if (_mpv.TryCommand(PictureCapture.Step(forward))) _steppingUntil = Environment.TickCount64 + PictureCapture.StepHoldMs;
    }
    /// <summary>Until when mpv's pause, lifted by a frame step, is still a pause (<see cref="PictureCapture.PausedThrough"/>).</summary>
    private long _steppingUntil;
    /// <summary>The comma's and full stop's keys, as the keyboard writes them (« ; » for the second on an AZERTY).</summary>
    private static string FrameKey(bool forward)
    {
        var key = KeyInterop.VirtualKeyFromKey(forward ? Key.OemPeriod : Key.OemComma);
        var written = MapVirtualKey((uint)key, 2) & 0xFFFF;
        return written is > 32 and < 0xD800 ? ((char)written).ToString() : forward ? "." : ",";
    }
    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")] private static extern uint MapVirtualKey(uint code, uint mapType);

    /// <summary>The right click on the picture: capture, its folder, a frame back or forward. Not in the mini-player nor over the bars.</summary>
    private void PlayerSurface_RightUp(object sender, MouseButtonEventArgs e)
    {
        if (!_playing || !_loaded || _miniPlayer || e.OriginalSource != PlayerSurface || InBarBand(e.GetPosition(PlayerSurface))) return;
        var menu = new ContextMenu { PlacementTarget = PlayerSurface, Placement = PlacementMode.MousePoint };
        menu.Items.Add(MenuAction(PictureCapture.CaptureLabel + " · Ctrl+S", "camera", CapturePictureAsync));
        if (Directory.Exists(PictureCapture.DefaultFolder))
            menu.Items.Add(MenuAction(PictureCapture.FolderLabel, "folder", () => { OpenCaptures(); return Task.CompletedTask; }));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuAction(PictureCapture.PreviousFrame + " · " + FrameKey(false), "back", () => { StepFrame(false); return Task.CompletedTask; }));
        menu.Items.Add(MenuAction(PictureCapture.NextFrame + " · " + FrameKey(true), "next", () => { StepFrame(true); return Task.CompletedTask; }));
        menu.Closed += (_, _) => PlayerSurface.Focus();
        ShowPlayerControls(); menu.IsOpen = true; e.Handled = true;
    }
    private static void OpenCaptures()
    {
        try { using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(PictureCapture.DefaultFolder) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
