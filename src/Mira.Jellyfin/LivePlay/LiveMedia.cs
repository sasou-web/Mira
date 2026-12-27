using System.Globalization;
using System.Text.Json;

namespace Mira.Jellyfin.LivePlay;

/// <summary>
/// A track of a video still arriving, as ffprobe says it; <paramref name="Index"/> is ffmpeg's own (« 0:n »); <paramref name="Fps"/>: its
/// pictures a second on average, <paramref name="Base"/>: the rate all their times fit; <paramref name="End"/>: where it stops in the film, 0 when the
/// file doesn't say.
/// </summary>
public sealed record LiveTrack(int Index, string Type, string Codec, string? Profile = null, int Level = 0, string? Pixels = null, int Width = 0, int Height = 0,
    double Fps = 0, bool Interlaced = false, string? Transfer = null, int DolbyVision = 0, int Channels = 0, string? Language = null, string? Title = null,
    bool Default = false, bool Forced = false, double Base = 0, double End = 0)
{
    private static readonly HashSet<string> TextCodecs = new(StringComparer.Ordinal) { "subrip", "srt", "ass", "ssa", "webvtt", "mov_text", "text" };
    private static readonly HashSet<string> PictureCodecs = new(StringComparer.Ordinal) { "hdmv_pgs_subtitle", "dvd_subtitle", "dvb_subtitle" };

    /// <summary>A subtitle sent as text beside the video; the others are pictures, drawn into it.</summary>
    public bool Text => Type == "Subtitle" && TextCodecs.Contains(Codec);
    public bool Picture => Type == "Subtitle" && PictureCodecs.Contains(Codec);
    /// <summary>The rate of a conversion at a fixed one: a hole in the picture lowers the average, never the base, which other files put in the thousands.</summary>
    public double Steady => Base is >= 10 and <= 61 ? Base : Math.Clamp(Fps > 0 ? Fps : 25, 10, 60);
    /// <summary>« SDR », « PQ » (HDR10 and Dolby Vision) or « HLG », as HLS writes them.</summary>
    public string Range => DolbyVision == 5 || Transfer == "smpte2084" ? "PQ" : Transfer == "arib-std-b67" ? "HLG" : "SDR";
}

public sealed record LiveChapter(double Start, string? Name);

/// <summary>
/// What a video still arriving is made of: Jellyfin doesn't know it yet (it isn't in the library), so Mira's extension
/// asks Jellyfin's own ffprobe (<see cref="Parse"/> of its answer).
/// </summary>
public sealed record LiveMedia(string Container, double Duration, double Start, long Size, IReadOnlyList<LiveTrack> Tracks, IReadOnlyList<LiveChapter> Chapters)
{
    public LiveTrack? Video => Tracks.FirstOrDefault(x => x.Type == "Video");
    public IEnumerable<LiveTrack> Audio => Tracks.Where(x => x.Type == "Audio");
    public IEnumerable<LiveTrack> Subtitles => Tracks.Where(x => x.Type == "Subtitle");
    /// <summary>Bits per second of the whole file; 0 when its size or length isn't known.</summary>
    public long Bitrate => Size > 0 && Duration > 0 ? (long)(Size * 8 / Duration) : 0;

    /// <summary>ffprobe's JSON (<see cref="LiveCommand.Probe"/>); null when there is no video or no length in it.</summary>
    public static LiveMedia? Parse(string json, long size)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("streams", out var streams) || streams.ValueKind != JsonValueKind.Array) return null;
            root.TryGetProperty("format", out var format);
            var begins = format.ValueKind == JsonValueKind.Object ? Number(format, "start_time") : 0;
            var tracks = new List<LiveTrack>();
            foreach (var s in streams.EnumerateArray())
            {
                var type = Text(s, "codec_type") switch { "video" => "Video", "audio" => "Audio", "subtitle" => "Subtitle", _ => null };
                // A cover (« attached_pic ») is a video stream too: never the film.
                if (type is null || Flag(s, "attached_pic") || type == "Video" && Text(s, "codec_name") is "mjpeg" or "png" or "bmp") continue;
                var dolby = 0;
                if (s.TryGetProperty("side_data_list", out var sides) && sides.ValueKind == JsonValueKind.Array)
                    foreach (var side in sides.EnumerateArray())
                        if (side.TryGetProperty("dv_profile", out _)) dolby = (int)Number(side, "dv_profile");
                tracks.Add(new((int)Number(s, "index"), type, (Text(s, "codec_name") ?? "").ToLowerInvariant(), Text(s, "profile"), (int)Math.Max(0, Number(s, "level")),
                    Text(s, "pix_fmt"), (int)Number(s, "width"), (int)Number(s, "height"), Rate(Text(s, "avg_frame_rate")) is > 0 and var fps ? fps : Rate(Text(s, "r_frame_rate")),
                    Text(s, "field_order") is "tt" or "bb" or "tb" or "bt", Text(s, "color_transfer"), dolby, (int)Number(s, "channels"),
                    Tag(s, "language"), Tag(s, "title"), Flag(s, "default"), Flag(s, "forced"), Rate(Text(s, "r_frame_rate")), Math.Max(0, End(s) - begins)));
            }

            var duration = format.ValueKind == JsonValueKind.Object ? Number(format, "duration") : 0;
            if (duration <= 0 || !tracks.Exists(x => x is { Type: "Video", Width: > 0, Height: > 0 })) return null;
            var chapters = new List<LiveChapter>();
            if (root.TryGetProperty("chapters", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var chapter in list.EnumerateArray()) chapters.Add(new(Math.Max(0, Number(chapter, "start_time")), Tag(chapter, "title")));
            return new(Text(format, "format_name") ?? "", duration, begins, size, tracks, chapters);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    private static string? Text(JsonElement of, string name) => of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>A number ffprobe writes as one, or as text (« "duration": "6300.12" »).</summary>
    private static double Number(JsonElement of, string name)
    {
        if (!of.TryGetProperty(name, out var value)) return 0;
        if (value.ValueKind == JsonValueKind.Number) return value.GetDouble();
        return value.ValueKind == JsonValueKind.String && double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : 0;
    }

    private static string? Tag(JsonElement of, string name)
    {
        if (!of.TryGetProperty("tags", out var tags) || tags.ValueKind != JsonValueKind.Object) return null;
        foreach (var tag in tags.EnumerateObject())
            if (string.Equals(tag.Name, name, StringComparison.OrdinalIgnoreCase) && tag.Value.ValueKind == JsonValueKind.String && tag.Value.GetString()?.Trim() is { Length: > 0 } value)
                return value.Length > 200 ? value[..200] : value;
        return null;
    }

    /// <summary>Where a track stops: its own length in an MP4, « DURATION » (« 00:45:00.120000000 », or « DURATION-eng ») in an MKV; 0: not said.</summary>
    private static double End(JsonElement of)
    {
        if (Number(of, "duration") is > 0 and var length) return Number(of, "start_time") + length;
        var parts = (Tag(of, "DURATION") ?? Tag(of, "DURATION-eng") ?? "").Split(':');
        var seconds = 0.0;
        foreach (var part in parts)
            if (double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)) seconds = seconds * 60 + number;
            else return 0;
        return parts.Length == 3 ? seconds : 0;
    }

    private static bool Flag(JsonElement of, string name) => of.TryGetProperty("disposition", out var flags) && flags.ValueKind == JsonValueKind.Object && Number(flags, name) == 1;

    /// <summary>« 24000/1001 ».</summary>
    private static double Rate(string? text)
    {
        var parts = (text ?? "").Split('/');
        return parts.Length == 2 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var top)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var bottom) && bottom > 0 ? top / bottom : 0;
    }
}
