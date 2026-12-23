using System.Globalization;
using System.Text;

namespace Mira.Jellyfin.LivePlay;

public readonly record struct LiveCue(TimeSpan Start, TimeSpan End, string Text);

/// <summary>
/// The text subtitles of a video still arriving: ffmpeg writes each track to a WebVTT file line by line as it converts;
/// read again as it grows (<see cref="Add"/>), kept across the conversions of a same stream (a seek starts another), and
/// cut to the segments of the video (<see cref="Segment"/>).
/// </summary>
public sealed class LiveCues
{
    private readonly SortedSet<LiveCue> _cues = new(Comparer<LiveCue>.Create((a, b) =>
        a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.End != b.End ? a.End.CompareTo(b.End) : string.CompareOrdinal(a.Text, b.Text)));

    public int Count { get { lock (_cues) return _cues.Count; } }

    /// <summary>
    /// What a WebVTT file holds so far. Its last line may be cut: taken once it ends (ffmpeg writes the empty line only
    /// before the next one, so the last of a film has none), and replaced should more of it come.
    /// </summary>
    public void Add(string vtt)
    {
        ArgumentNullException.ThrowIfNull(vtt);
        var blocks = vtt.Replace("\r\n", "\n", StringComparison.Ordinal).Split("\n\n");
        lock (_cues)
        {
            for (var i = 0; i < (vtt.EndsWith('\n') ? blocks.Length : blocks.Length - 1); i++)
            {
                var lines = blocks[i].Trim('\n').Split('\n');
                var arrow = Array.FindIndex(lines, x => x.Contains("-->", StringComparison.Ordinal));
                if (arrow < 0 || arrow == lines.Length - 1) continue;
                var times = lines[arrow].Split("-->", 2);
                if (Time(times[0]) is not { } start || Time(times[1].TrimStart().Split(' ')[0]) is not { } end || end <= start) continue;
                var text = string.Join('\n', lines[(arrow + 1)..].Where(x => x.Length > 0));
                if (text.Length == 0) continue;
                _cues.RemoveWhere(x => x.Start == start && x.End == end && text.StartsWith(x.Text + "\n", StringComparison.Ordinal));
                _cues.Add(new(start, end, text));
            }
        }
    }

    /// <summary>The lines shown between two times, as a WebVTT segment; one across two segments is in both, as HLS asks.</summary>
    public string Segment(double from, double to)
    {
        var text = new StringBuilder("WEBVTT\n\n");
        lock (_cues)
        {
            foreach (var cue in _cues)
            {
                if (cue.Start.TotalSeconds >= to) break;
                if (cue.End.TotalSeconds <= from) continue;
                text.Append(Write(cue.Start)).Append(" --> ").Append(Write(cue.End)).Append('\n').Append(cue.Text).Append("\n\n");
            }
        }

        return text.ToString();
    }

    /// <summary>« 01:02:03.456 », or « 02:03.456 » under an hour.</summary>
    private static TimeSpan? Time(string text)
    {
        var parts = text.Trim().Split(':');
        if (parts.Length is < 2 or > 3 || !double.TryParse(parts[^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds)
            || !int.TryParse(parts[^2], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)) return null;
        var hours = 0;
        return parts.Length == 3 && !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out hours) ? null
            : TimeSpan.FromHours(hours) + TimeSpan.FromMinutes(minutes) + TimeSpan.FromMilliseconds(Math.Round(seconds * 1000));
    }

    private static string Write(TimeSpan time) => string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds:000}");
}
