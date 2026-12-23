namespace Mira.Jellyfin.LivePlay;

/// <summary>What the device asking decodes: an iPhone says it (PlaybackProfile.Device). <paramref name="HevcLevel"/> as ffprobe writes it (level × 30).</summary>
public sealed record LiveDevice(bool Hevc = true, bool Av1 = false, bool Hdr = false, int HevcLevel = 153);

/// <summary>
/// What an app asks to play: the most bits per second its connection takes (0: the file as it is), the tracks chosen
/// (<see cref="LiveTrack.Index"/>; none: the file's own audio, no subtitles), and how much may be sent as it is, as for a
/// title of the library (PlaybackPlan of the iPhone): 0 everything it decodes, 1 the video converted, 2 everything converted.
/// </summary>
public sealed record LiveAskedStream(LiveDevice? Device = null, long Bitrate = 0, int? Audio = null, int? Subtitle = null, int Stage = 0);

/// <summary>
/// How a video still arriving is sent to Apple's player, which reads neither an MKV nor its DTS or picture subtitles: HLS
/// in fMP4, the video copied when the device decodes it and it can be cut on its own keyframes, converted to H.264
/// otherwise; the audio copied (AAC, Dolby Digital, Dolby Digital Plus) or converted to AAC; text subtitles beside it.
/// </summary>
public sealed record LivePlan(LiveTrack Video, bool CopiesVideo, LiveTrack? Audio, bool CopiesAudio, int Channels, IReadOnlyList<LiveTrack> Subtitles, LiveTrack? Burned,
    int Width, int Height, long VideoBitrate, string Range, string Codecs, long Bandwidth)
{
    /// <summary>The largest picture a conversion makes, and what it is allowed at that size.</summary>
    private static readonly (long Bitrate, int Height)[] Sizes = [(1_200_000, 480), (3_500_000, 720), (long.MaxValue, 1080)];
    private const long FullConversion = 10_000_000;

    public static LivePlan? Make(LiveMedia media, LiveAskedStream asked, bool cuts)
    {
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(asked);
        if (media.Video is not { } video) return null;
        var device = asked.Device ?? new();
        var burned = media.Subtitles.FirstOrDefault(x => x.Index == asked.Subtitle && x.Picture);
        var fits = asked.Bitrate <= 0 || media.Bitrate <= asked.Bitrate;
        var copies = asked.Stage < 1 && cuts && fits && burned is null && Decodes(video, device);
        var audio = media.Audio.FirstOrDefault(x => x.Index == asked.Audio) ?? media.Audio.FirstOrDefault(x => x.Default) ?? media.Audio.FirstOrDefault();
        var copiesAudio = asked.Stage < 2 && audio is { Codec: "aac" or "ac3" or "eac3", Channels: > 0 and <= 8 } && (audio.Codec != "aac" || audio.Channels <= 6);
        var channels = audio is null ? 0 : asked.Stage >= 2 ? Math.Clamp(audio.Channels, 1, 2) : Math.Clamp(audio.Channels, 1, 6);
        var (width, height, bits) = (video.Width, video.Height, 0L);
        if (!copies)
        {
            // Never more than the file itself, room left for the audio.
            var allowed = Math.Min(asked.Bitrate > 0 ? asked.Bitrate : FullConversion, FullConversion);
            if (media.Bitrate > 0) allowed = Math.Min(allowed, Math.Max(2_000_000, media.Bitrate * (video.Codec == "h264" ? 1 : 2)));
            bits = Math.Max(400_000, allowed - AudioBitrate(channels, asked.Bitrate));
            (width, height) = Fit(video.Width, video.Height, Sizes.First(x => bits < x.Bitrate).Height);
        }

        var codecs = new List<string> { copies ? CodecOf(video) : "avc1.640029" };
        if (audio is not null) codecs.Add(copiesAudio ? audio.Codec switch { "ac3" => "ac-3", "eac3" => "ec-3", _ => "mp4a.40.2" } : "mp4a.40.2");
        return new(video, copies, audio, copiesAudio, channels, media.Subtitles.Where(x => x.Text).ToList(), burned, width, height, bits, copies ? video.Range : "SDR",
            string.Join(',', codecs), Math.Max(500_000, copies ? media.Bitrate * 3 / 2 : bits * 3 / 2));
    }

    /// <summary>The AAC of a conversion: 192 kb/s in stereo, 384 in 5.1; less under a tight cap.</summary>
    public static int AudioBitrate(int channels, long cap) => channels == 0 ? 0 : cap is > 0 and < 2_500_000 ? 128_000 : channels > 2 ? 384_000 : 192_000;

    private static bool Decodes(LiveTrack video, LiveDevice device)
    {
        if (video.Interlaced || video.Fps > 61 || video.Range != "SDR" && !device.Hdr) return false;
        var profile = (video.Profile ?? "").ToLowerInvariant();
        return video.Codec switch
        {
            "h264" => video.Pixels is "yuv420p" or "yuvj420p" && profile is "high" or "main" or "baseline" or "constrained baseline" && video.Level is > 0 and <= 52 && video.Range == "SDR",
            "hevc" => device.Hevc && video.Pixels is "yuv420p" or "yuv420p10le" && profile is "main" or "main 10" && video.Level > 0 && video.Level <= device.HevcLevel,
            "av1" => device.Av1 && video.Pixels is "yuv420p" or "yuv420p10le" && profile is "main" && video.Level is >= 0 and <= 15,
            _ => false,
        };
    }

    /// <summary>The codec as HLS says it (RFC 6381).</summary>
    private static string CodecOf(LiveTrack video) => video.Codec switch
    {
        "h264" => "avc1." + ((video.Profile ?? "").ToLowerInvariant() switch { "high" => "6400", "main" => "4D40", _ => "42E0" }) + video.Level.ToString("X2", System.Globalization.CultureInfo.InvariantCulture),
        "hevc" when video.DolbyVision == 5 => $"dvh1.05.{DolbyLevel(video):00}",
        "hevc" => (video.Pixels == "yuv420p10le" ? "hvc1.2.4.L" : "hvc1.1.6.L") + video.Level.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".B0",
        _ => $"av01.0.{video.Level:00}M.{(video.Pixels == "yuv420p10le" ? "10" : "08")}",
    };

    private static int DolbyLevel(LiveTrack video) => video.Width > 1920 ? video.Fps > 31 ? 9 : 6 : video.Fps > 31 ? 5 : 3;

    /// <summary>The picture inside that height (its width as for 16:9), never larger than it is, both even.</summary>
    private static (int Width, int Height) Fit(int width, int height, int most)
    {
        var scale = Math.Min(1, Math.Min(most / (double)height, most * 16 / 9.0 / width));
        return (Math.Max(2, (int)Math.Round(width * scale / 2) * 2), Math.Max(2, (int)Math.Round(height * scale / 2) * 2));
    }
}
