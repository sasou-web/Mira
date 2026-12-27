using System.Globalization;
using System.Text;

namespace Mira.Jellyfin.LivePlay;

/// <summary>
/// Where a video still arriving is cut, and the playlists that say it. The whole list is given at once, as Jellyfin does
/// for a conversion, though the end of the film isn't here yet: Apple's player then shows its real length, and goes
/// anywhere in it; a segment not made yet is simply waited for (<see cref="LiveStream"/>).
/// </summary>
public static class LivePlaylists
{
    /// <summary>
    /// The start of each segment. Copied, each starts on a keyframe of the file, the first at least
    /// <see cref="LiveCommand.Target"/> after the one before; converted (<paramref name="keyframes"/> null), one every
    /// <see cref="LiveCommand.Target"/>, further apart in a very long video (each is an argument of ffmpeg, whose command line
    /// Windows limits). A last segment too short joins the one before; so does what is left once the picture is over
    /// (<paramref name="picture"/>: where it ends, 0 when unknown), its sound or subtitles longer: nothing would start a segment there.
    /// </summary>
    public static double[] Cut(double duration, IReadOnlyList<LiveKeyframe>? keyframes, double picture = 0)
    {
        var starts = new List<double> { 0 };
        if (keyframes is null)
        {
            var step = Math.Max(LiveCommand.Target, Math.Ceiling(duration / 2000));
            // More than a minute before the end: rather a length left from another file than the truth.
            var last = picture > 0 && picture < duration && picture > duration - 60 ? picture : duration;
            for (var i = 1; i * step < last - 1; i++) starts.Add(i * step);
            return [.. starts];
        }

        foreach (var (time, _) in keyframes)
            if (time - starts[^1] >= LiveCommand.Target - 0.001 && time < duration - 0.5) starts.Add(time);
        return [.. starts];
    }

    /// <summary>The segment a time falls in; <paramref name="slack"/>: a picture shown that little before a cut is the one it starts on.</summary>
    public static int At(double[] starts, double time, double slack = 0.02)
    {
        ArgumentNullException.ThrowIfNull(starts);
        var found = Array.BinarySearch(starts, time + slack);
        return Math.Max(0, found >= 0 ? found : ~found - 1);
    }

    public static double End(double[] starts, double duration, int index)
    {
        ArgumentNullException.ThrowIfNull(starts);
        return index + 1 < starts.Length ? starts[index + 1] : duration;
    }

    /// <summary>
    /// The playlist of the video (<paramref name="subtitle"/> null), or of one of its subtitles; <paramref name="query"/> (« ?ApiKey=… »)
    /// follows each address. <paramref name="from"/>: where the app is about to start, for the player not to ask the start of
    /// the film first (ffmpeg would go there, then back).
    /// </summary>
    public static string Media(double[] starts, double duration, int? subtitle, string query, double from = 0)
    {
        ArgumentNullException.ThrowIfNull(starts);
        var longest = Enumerable.Range(0, starts.Length).Max(i => End(starts, duration, i) - starts[i]);
        var text = new StringBuilder("#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-PLAYLIST-TYPE:VOD\n");
        text.Append(CultureInfo.InvariantCulture, $"#EXT-X-TARGETDURATION:{Math.Max(1, (int)Math.Ceiling(longest))}\n#EXT-X-MEDIA-SEQUENCE:0\n");
        if (from > 0 && from < duration) text.Append(CultureInfo.InvariantCulture, $"#EXT-X-START:TIME-OFFSET={from:0.000},PRECISE=YES\n");
        if (subtitle is null) text.Append(CultureInfo.InvariantCulture, $"#EXT-X-MAP:URI=\"init.mp4{query}\"\n");
        for (var i = 0; i < starts.Length; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"#EXTINF:{End(starts, duration, i) - starts[i]:0.000000},\n");
            text.Append(CultureInfo.InvariantCulture, $"{(subtitle is { } k ? $"sub{k}_{i}.vtt" : $"{i}.m4s")}{query}\n");
        }

        return text.Append("#EXT-X-ENDLIST\n").ToString();
    }

    /// <summary>
    /// The master playlist. <paramref name="names"/>: how the app names each subtitle, by <see cref="LiveTrack.Index"/> (it finds
    /// them again by name in Apple's player, as for a conversion by Jellyfin: <see cref="HlsPlaylists.Names"/>).
    /// </summary>
    public static string Master(LivePlan plan, IReadOnlyDictionary<int, string>? names, string query)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var text = new StringBuilder("#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-INDEPENDENT-SEGMENTS\n");
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var track in plan.Subtitles)
        {
            var name = Quoted(names?.GetValueOrDefault(track.Index) ?? track.Title ?? track.Language ?? "Subtitles");
            // Two of the same name would be one for the player.
            var alone = name;
            for (var i = 2; !taken.Add(name); i++) name = $"{alone} {i}";
            text.Append(CultureInfo.InvariantCulture, $"#EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID=\"subs\",NAME=\"{name}\",DEFAULT=NO,AUTOSELECT={(track.Forced ? "YES" : "NO")},FORCED={(track.Forced ? "YES" : "NO")}");
            if (track.Language is { } language && language.All(x => char.IsAsciiLetterOrDigit(x) || x == '-')) text.Append(CultureInfo.InvariantCulture, $",LANGUAGE=\"{language}\"");
            text.Append(CultureInfo.InvariantCulture, $",URI=\"sub{track.Index}.m3u8{query}\"\n");
        }

        text.Append(CultureInfo.InvariantCulture, $"#EXT-X-STREAM-INF:BANDWIDTH={plan.Bandwidth},CODECS=\"{plan.Codecs}\",RESOLUTION={plan.Width}x{plan.Height}");
        if (plan.Video.Fps is > 0 and < 200) text.Append(CultureInfo.InvariantCulture, $",FRAME-RATE={plan.Video.Fps:0.000}");
        text.Append(CultureInfo.InvariantCulture, $",VIDEO-RANGE={plan.Range}");
        if (plan.Subtitles.Count > 0) text.Append(",SUBTITLES=\"subs\"");
        return text.Append(CultureInfo.InvariantCulture, $"\nmain.m3u8{query}\n").ToString();
    }

    private static string Quoted(string value) => new(value.Where(x => x != '"' && !char.IsControl(x)).ToArray());
}
