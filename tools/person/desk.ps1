# A person's hands and eyes on a Windows desktop: real mouse and keyboard, captures, and what the screen reads.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices; using System.Text; using System.Collections.Generic;
public static class Desk {
  [StructLayout(LayoutKind.Sequential)] struct MI { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Sequential)] struct KI { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Explicit)] struct U { [FieldOffset(0)] public MI m; [FieldOffset(0)] public KI k; }
  [StructLayout(LayoutKind.Sequential)] struct IN { public uint type; public U u; }
  [DllImport("user32.dll")] static extern uint SendInput(uint n, IN[] i, int size);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  static void Mouse(uint f, uint d) { var i = new IN[1]; i[0].type = 0; i[0].u.m.flags = f; i[0].u.m.data = d; SendInput(1, i, Marshal.SizeOf(typeof(IN))); }
  public static void Click(int x, int y, bool right, bool twice) {
    SetCursorPos(x - 3, y - 2); System.Threading.Thread.Sleep(60); SetCursorPos(x, y); System.Threading.Thread.Sleep(120);
    for (int n = 0; n < (twice ? 2 : 1); n++) { Mouse(right ? 8u : 2u, 0); System.Threading.Thread.Sleep(50); Mouse(right ? 16u : 4u, 0); System.Threading.Thread.Sleep(60); }
  }
  public static void Wheel(int notches) { for (int n = 0; n < Math.Abs(notches); n++) { Mouse(0x800, unchecked((uint)(notches > 0 ? 120 : -120))); System.Threading.Thread.Sleep(60); } }
  public static void Text(string s) { foreach (char c in s) { var i = new IN[2]; i[0].type = i[1].type = 1; i[0].u.k.scan = i[1].u.k.scan = c; i[0].u.k.flags = 4; i[1].u.k.flags = 6; SendInput(2, i, Marshal.SizeOf(typeof(IN))); System.Threading.Thread.Sleep(15); } }
}
'@
[Desk]::SetProcessDPIAware() | Out-Null
$Auto = [System.Windows.Automation.AutomationElement]
function Shot([string]$name = 'shot', [int]$width = 1280, [int]$x = 0, [int]$y = 0, [int]$w = 0, [int]$h = 0) {
    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    if (-not $w) { $w = $screen.Width - $x }; if (-not $h) { $h = $screen.Height - $y }
    $picture = New-Object System.Drawing.Bitmap $w, $h; $g = [System.Drawing.Graphics]::FromImage($picture)
    $g.CopyFromScreen($x, $y, 0, 0, $picture.Size); $g.Dispose()
    if ($w -gt $width) {
        $small = New-Object System.Drawing.Bitmap $width, ([int]($h * $width / $w)); $g = [System.Drawing.Graphics]::FromImage($small); $g.InterpolationMode = 'HighQualityBicubic'
        $g.DrawImage($picture, 0, 0, $small.Width, $small.Height); $g.Dispose(); $picture.Dispose(); $picture = $small
    }
    $codec = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
    $quality = New-Object System.Drawing.Imaging.EncoderParameters 1; $quality.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality), 72L
    $picture.Save((Join-Path $global:Shots "$global:Step-$name.jpg"), $codec, $quality); $picture.Dispose()
}
function Tops { $Auto::RootElement.FindAll('Children', [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { -not $_.Current.IsOffscreen } }
function Elements([string]$window = '') {
    foreach ($top in Tops) {
        if ($window -and $top.Current.Name -notlike "*$window*") { continue }
        if (-not $window -and $top.Current.ClassName -in 'Shell_TrayWnd', 'Progman', 'WorkerW') { continue }
        $top; try { $top.FindAll('Descendants', [System.Windows.Automation.Automation]::ControlViewCondition) } catch { }
    }
}
# What the screen reads: every named control and text on it, with its middle.
function Read-Screen([string]$window = '') {
    foreach ($e in Elements $window) {
        try {
            $c = $e.Current; if ($c.IsOffscreen -or -not $c.Name) { continue }; $r = $c.BoundingRectangle; if ($r.IsEmpty) { continue }
            '{0,-9} {1,4},{2,-4} {3}{4}' -f ($c.ControlType.ProgrammaticName -replace 'ControlType\.', ''), [int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2), ($c.Name -replace '\s+', ' '), $(if (-not $c.IsEnabled) { '  (off)' })
        } catch { }
    }
}
function Find-On([string]$name, [string]$type = '', [string]$window = '') {
    $found = foreach ($e in Elements $window) { try { $c = $e.Current; if ($c.IsOffscreen -or $c.BoundingRectangle.IsEmpty) { continue }; if ($type -and $c.ControlType.ProgrammaticName -ne "ControlType.$type") { continue }; if ($c.Name -eq $name -or $c.AutomationId -eq $name -or $c.Name -like "*$name*") { $e } } catch { } }
    $exact = $found | Where-Object { $_.Current.Name -eq $name -or $_.Current.AutomationId -eq $name }
    if ($exact) { $found = $exact }
    $button = $found | Where-Object { $_.Current.ControlType.ProgrammaticName -match 'Button|Edit|ListItem|MenuItem|CheckBox|RadioButton|TabItem|ComboBox|Hyperlink' }
    if ($button) { $button | Select-Object -First 1 } else { $found | Select-Object -First 1 }
}
function Click([string]$name, [string]$type = '', [string]$window = '', [int]$wait = 10, [switch]$Right, [switch]$Twice) {
    $until = (Get-Date).AddSeconds($wait)
    do { $e = Find-On $name $type $window; if ($e) { break }; Start-Sleep -Milliseconds 400 } while ((Get-Date) -lt $until)
    if (-not $e) { "NOT ON SCREEN: $name"; return }
    $r = $e.Current.BoundingRectangle; [Desk]::Click([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2), [bool]$Right, [bool]$Twice); Start-Sleep -Milliseconds 700; "clicked: $($e.Current.Name)"
}
function ClickAt([int]$x, [int]$y, [switch]$Right, [switch]$Twice) { [Desk]::Click($x, $y, [bool]$Right, [bool]$Twice); Start-Sleep -Milliseconds 700 }
function Say([string]$text) { [Desk]::Text($text); Start-Sleep -Milliseconds 200 }
function Press([string]$keys) { [System.Windows.Forms.SendKeys]::SendWait($keys); Start-Sleep -Milliseconds 400 }
function Wait-Screen([string]$text, [int]$seconds = 30) { $t = Get-Date; do { if (Find-On $text) { return "seen after $([int]((Get-Date) - $t).TotalSeconds) s: $text" }; Start-Sleep -Milliseconds 700 } while (((Get-Date) - $t).TotalSeconds -lt $seconds); "NOT SEEN in $seconds s: $text" }
function Front([string]$window) { foreach ($t in Tops) { if ($t.Current.Name -like "*$window*") { $h = [IntPtr]$t.Current.NativeWindowHandle; [Desk]::ShowWindow($h, 9) | Out-Null; [Desk]::SetForegroundWindow($h) | Out-Null; Start-Sleep -Milliseconds 400; return } } }
$Packages = "$env:RUNNER_TEMP\packages"; $Videos = "$env:RUNNER_TEMP\videos"
