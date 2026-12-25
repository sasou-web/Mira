using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Mira.Core;

namespace Mira.Desktop.Views;

/// <summary>
/// TRIAL BUILD ONLY, taken out before the merge: two wheels to compare by hand on the same screen (F8 goes from one to the
/// other), and what each really gave on it (F9 copies it as text): nothing is written nor sent.
/// </summary>
internal static class WheelTrial
{
    private sealed class Tally
    {
        public int Turns, Frames, Late, Gestures; public double Moving, Longest, First; public readonly List<double> Between = [], Waited = [];
        public readonly SortedDictionary<int, int> Deltas = [];
    }
    private static readonly Tally[] Tallies = [new(), new()];
    private static Tally Now => Tallies[SmoothScroll.AsBrowsers ? 1 : 0];
    private static long _turned; private static bool _waiting; private static TimeSpan _last; private static double _refresh = double.NaN;
    private static double Ms(long ticks) => ticks * 1000d / Stopwatch.Frequency;

    public static void Start(Window window, Action<string> say)
    {
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F8) { SmoothScroll.AsBrowsers = !SmoothScroll.AsBrowsers; say(SmoothScroll.AsBrowsers ? Lang.L("Molette 2", "Wheel 2") : Lang.L("Molette 1", "Wheel 1")); e.Handled = true; }
            if (e.Key == Key.F9) { try { Clipboard.SetText(Report(window)); say(Lang.L("Mesures copiées", "Numbers copied")); } catch (System.Runtime.InteropServices.COMException) { } e.Handled = true; }
        };
    }
    /// <summary>A real turn of the wheel: its size, the time since the one before, how long its message waited for Mira.</summary>
    public static void Turned(MouseWheelEventArgs e)
    {
        var at = Stopwatch.GetTimestamp(); var now = Now; now.Turns++;
        now.Deltas[Math.Abs(e.Delta)] = now.Deltas.GetValueOrDefault(Math.Abs(e.Delta)) + 1;
        if (_turned != 0 && Ms(at - _turned) is var gap && gap < 400) now.Between.Add(gap);
        now.Waited.Add(Math.Max(0, unchecked(Environment.TickCount - e.Timestamp)));
        _turned = at; _waiting = true;
    }
    /// <summary>A frame of the glide: a refresh late, or the first after the wheel.</summary>
    public static void Frame(TimeSpan at)
    {
        var now = Now; var gap = (at - _last).TotalMilliseconds; _last = at;
        if (_waiting) { _waiting = false; now.First += Ms(Stopwatch.GetTimestamp() - _turned); now.Gestures++; }
        if (gap is <= 0 or > 250) return;
        now.Frames++; now.Moving += gap; now.Longest = Math.Max(now.Longest, gap);
        if (gap > 2) _refresh = double.IsNaN(_refresh) ? gap : Math.Min(_refresh, gap);
        if (gap > 1.5 * _refresh) now.Late++;
    }
    private static string Report(Window window)
    {
        var said = new StringBuilder(); var dpi = VisualTreeHelper.GetDpi(window);
        static double Middle(List<double> all) { if (all.Count == 0) return 0; var sorted = all.Order().ToList(); return sorted[sorted.Count / 2]; }
        said.AppendLine(CultureInfo.InvariantCulture, $"scale {dpi.DpiScaleY:0.##}, lines {SystemParameters.WheelScrollLines}, refresh {_refresh:0.0} ms, tier {RenderCapability.Tier >> 16}, pace {Services.FramePace.Current?.Running}, window {window.ActualWidth:0}x{window.ActualHeight:0}");
        for (var i = 0; i < 2; i++)
        {
            var t = Tallies[i]; if (t.Turns == 0) continue;
            said.AppendLine(CultureInfo.InvariantCulture, $"wheel {i + 1}: {t.Turns} turns, sizes {string.Join(" ", t.Deltas.OrderByDescending(x => x.Value).Take(5).Select(x => $"{x.Key}x{x.Value}"))}, every {Middle(t.Between):0} ms, waited {Middle(t.Waited):0} ms (most {(t.Waited.Count > 0 ? t.Waited.Max() : 0):0}), first frame {(t.Gestures > 0 ? t.First / t.Gestures : 0):0.0} ms, {t.Frames} frames in {t.Moving / 1000:0.0} s ({(t.Moving > 0 ? t.Frames * 1000 / t.Moving : 0):0}/s), {t.Late} late, longest {t.Longest:0.0} ms");
        }
        return said.ToString();
    }
}
