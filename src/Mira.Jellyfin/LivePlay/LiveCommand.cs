using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Mira.Jellyfin.LivePlay;

/// <summary>What the server's ffmpeg can do, and the encoder its owner chose in Jellyfin (Playback → Transcoding).</summary>
/// <param name="Encoder">« h264_qsv », « h264_nvenc », « h264_amf », « h264_videotoolbox », or « libx264 ».</param>
/// <param name="ToneMap">The filter that brings HDR down to SDR: « tonemapx » (Jellyfin's, quick), else « zscale »; null: neither.</param>
/// <param name="Steady">The picture has a hole longer than a segment (<see cref="LiveStream"/> met it): converted at a fixed rate, which fills it.</param>
public sealed record LiveTools(string Encoder = "libx264", string? ToneMap = null, bool Steady = false)
{
    /// <summary>
    /// The processor in place of a graphics card's encoder that gave nothing; null when there is no other way. Never once the
    /// first part of the video is given: it says how the picture is coded, another encoder's segments show broken after it.
    /// </summary>
    public LiveTools? Instead(bool copied, bool given) => copied || given || Encoder == "libx264" ? null : this with { Encoder = "libx264" };
}

/// <summary>The command lines of Jellyfin's ffprobe and ffmpeg for a video still arriving, as lists of arguments (never through a shell).</summary>
public static class LiveCommand
{
    /// <summary>The length asked of a segment, in seconds; a copied one goes to the first keyframe after it.</summary>
    public const double Target = 6;

    /// <summary>
    /// Little is read: Jellyfin's own settings (1 GB, 200 s) would wait for all that to arrive when a picture subtitle
    /// has nothing to show for a while.
    /// </summary>
    private static readonly string[] Look = ["-probesize", "20M", "-analyzeduration", "10M"];

    /// <summary>
    /// How either is started: what it says is UTF-8, which has to be told (on Windows it would be read in the console's own
    /// page, and « Français » come out broken); the PC's web proxy is never asked for this server's own address.
    /// </summary>
    public static ProcessStartInfo Start(string program, IEnumerable<string> arguments, string folder = "")
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var start = new ProcessStartInfo(program)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        foreach (var name in start.Environment.Keys.Where(x => x.Equals("http_proxy", StringComparison.OrdinalIgnoreCase)).ToList()) start.Environment.Remove(name);
        return start;
    }

    public static List<string> Probe(string input) =>
        ["-v", "error", .. Look, "-print_format", "json", "-show_format", "-show_streams", "-show_chapters", input];

    /// <summary>
    /// The conversion from the segment <paramref name="first"/> of <paramref name="starts"/>: fMP4 on its standard output, a
    /// fragment at each keyframe, its clock the film's own wherever it starts; each text subtitle in its own WebVTT file,
    /// written line by line.
    /// </summary>
    public static List<string> Convert(string input, LivePlan plan, LiveTools tools, double[] starts, int first, IReadOnlyDictionary<int, string> subtitles)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(starts);
        ArgumentNullException.ThrowIfNull(subtitles);
        var from = first == 0 ? 0 : starts[first];
        var list = new List<string> { "-nostdin", "-hide_banner", "-v", "error" };
        list.AddRange(Look);
        if (from > 0)
        {
            list.AddRange(["-ss", Seconds(from)]);
            // A copy starts at the keyframe before (its fragments already sent are dropped); a conversion exactly there.
            if (plan.CopiesVideo) list.Add("-noaccurate_seek");
        }

        list.AddRange(["-i", input, "-map_metadata", "-1", "-map_chapters", "-1"]);
        if (plan.Burned is { } burned)
        {
            // The picture subtitle, brought to the video's size (a 1080p disc's over a cropped film), drawn over it.
            var (w, h) = (plan.Width, plan.Height);
            list.AddRange(["-filter_complex", $"[0:{plan.Video.Index}]{Filters(plan, tools, from)}[v];[0:{burned.Index}]scale,scale=-1:{h}:fast_bilinear,crop,"
                + $"pad=max({w}\\,iw):max({h}\\,ih):(ow-iw)/2:(oh-ih)/2:black@0,crop={w}:{h}[s];[v][s]overlay=eof_action=pass:repeatlast=0,format=yuv420p[o]", "-map", "[o]"]);
        }
        else list.AddRange(["-map", $"0:{plan.Video.Index}"]);
        if (plan.Audio is { } audio) list.AddRange(["-map", $"0:{audio.Index}"]);
        if (plan.CopiesVideo)
        {
            list.AddRange(["-c:v", "copy"]);
            if (plan.Video.Codec == "hevc") list.AddRange(plan.Video.DolbyVision == 5 ? ["-tag:v", "dvh1", "-strict", "unofficial"] : ["-tag:v", "hvc1"]);
            // A disc's Dolby Vision (profile 7) carries a second picture Apple's decoder doesn't know: its HDR10 one alone.
            if (plan.Video.DolbyVision == 7) list.AddRange(["-bsf:v", "filter_units=remove_types=62-63"]);
        }
        else
        {
            if (plan.Burned is null) list.AddRange(["-vf", Filters(plan, tools, from)]);
            list.AddRange(Encoder(tools.Encoder));
            var rate = plan.VideoBitrate.ToString(CultureInfo.InvariantCulture);
            list.AddRange(["-maxrate", rate, "-bufsize", (plan.VideoBitrate * 2).ToString(CultureInfo.InvariantCulture)]);
            if (tools.Encoder != "libx264") list.AddRange(["-b:v", rate]);
            // A keyframe where each segment starts, and nowhere else. Each time written out: ffmpeg's « expr: » counts from
            // where the conversion starts, not from the start of the film.
            list.AddRange(["-force_key_frames", string.Join(',', starts[first..].Select(Seconds)), "-g", "100000"]);
            // One clock whatever the rate, which every usual one divides: the player keeps the first part of the video it was
            // given, also once the conversion starts again at a fixed rate.
            list.AddRange(["-video_track_timescale", "120000"]);
        }

        if (plan.Audio is not null)
        {
            list.AddRange(plan.CopiesAudio ? ["-c:a", "copy"] : ["-c:a", "aac", "-ac", plan.Channels.ToString(CultureInfo.InvariantCulture),
                "-b:a", LivePlan.AudioBitrate(plan.Channels, plan.CopiesVideo ? 0 : plan.VideoBitrate).ToString(CultureInfo.InvariantCulture)]);
        }

        list.AddRange([.. Clock, "-max_muxing_queue_size", "2048", "-f", "mp4", "-movflags", "+frag_keyframe+delay_moov+default_base_moof+frag_discont", "pipe:1"]);
        foreach (var (index, path) in subtitles)
            list.AddRange(["-map", $"0:{index}", "-c:s", "webvtt", .. Clock, "-flush_packets", "1", "-f", "webvtt", "-y", path]);
        return list;
    }

    /// <summary>The film's own times kept, from its first picture at 0.</summary>
    private static readonly string[] Clock = ["-copyts", "-start_at_zero", "-avoid_negative_ts", "disabled"];

    private static string Filters(LivePlan plan, LiveTools tools, double from)
    {
        var filters = new List<string>();
        if (plan.Video.Interlaced) filters.Add("yadif");
        if (plan.Width != plan.Video.Width || plan.Height != plan.Video.Height) filters.Add($"scale={plan.Width}:{plan.Height}");
        if (plan.Video.Range != "SDR")
        {
            if (tools.ToneMap == "tonemapx") filters.Add("tonemapx=tonemap=bt2390:desat=0:peak=100:t=bt709:m=bt709:p=bt709:format=yuv420p");
            else if (tools.ToneMap == "zscale") filters.Add("zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,tonemap=hable:desat=0,zscale=t=bt709:m=bt709:r=tv");
        }

        // From where the conversion starts, not from its first picture: that one may only come after the hole.
        if (tools.Steady) filters.Add($"fps={Seconds(plan.Video.Steady)}:start_time={Seconds(from)}");
        filters.Add("format=yuv420p");
        return string.Join(',', filters);
    }

    private static string[] Encoder(string name) => name switch
    {
        // Without it, Intel's chip takes the forced pictures for ordinary ones: a keyframe every 12 s for segments of 6 (Dell, 2026-12-24).
        "h264_qsv" => ["-c:v", name, "-preset", "veryfast", "-profile:v", "high", "-forced_idr", "1"],
        "h264_nvenc" => ["-c:v", name, "-preset", "p2", "-profile:v", "high", "-forced-idr", "1"],
        "h264_amf" => ["-c:v", name, "-quality", "speed", "-profile:v", "high"],
        "h264_videotoolbox" => ["-c:v", name, "-profile:v", "high"],
        _ => ["-c:v", "libx264", "-preset", "veryfast", "-crf", "21", "-profile:v", "high", "-level", "4.1", "-sc_threshold", "0"],
    };

    internal static string Seconds(double value) => Math.Max(0, value).ToString("0.######", CultureInfo.InvariantCulture);
}
