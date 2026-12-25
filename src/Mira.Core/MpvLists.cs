using System.Text.Json;

namespace Mira.Core;

/// <summary>An audio or subtitle track: mpv id, "audio" or "sub", its menu name and details (codec, channels…).</summary>
public sealed record MpvTrack(string Id, string Type, string Label, string Details)
{
    /// <summary>The same line with the track's number, for one that nothing else tells from another.</summary>
    public MpvTrack Numbered() => this with { Details = string.Join(" · ", new[] { PlayerText.Number(Id), Details }.Where(x => x.Length > 0)) };
}

/// <summary>mpv's track-list and chapter-list properties (JSON), read the same way by the Windows and Mac players.</summary>
public static class MpvLists
{
    /// <summary>
    /// Audio and subtitle tracks, named for the menu: title or language first, then codec and channels. Two that would show
    /// the same line show their whole titles (« DTS-HD MA 5.1 », « DTS 5.1 »), then the region of their languages (« BR »,
    /// « PT »), when these tell them apart; otherwise their numbers (a DTS-HD MA track and its DTS core, both « English »).
    /// </summary>
    public static List<MpvTrack> Tracks(string? trackList)
    {
        try
        {
            using var doc = JsonDocument.Parse(trackList ?? "[]");
            var tracks = doc.RootElement.EnumerateArray().Where(t => t.GetProperty("type").GetString() is "audio" or "sub").Select(t =>
            {
                string Read(string name) => t.TryGetProperty(name, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? v.ToString() : "";
                bool Flag(string name) => t.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
                var channels = t.TryGetProperty("demux-channel-count", out var count) && count.TryGetInt32(out var value) ? value : 0;
                return new Facts(Read("id"), Read("type"), Read("title"), Read("lang"), Read("codec"), channels, Flag("forced"), Flag("external"));
            }).ToList();
            var named = tracks.Select(t => t.Named()).ToList();
            Tell(t => t.Title.Trim(), t => t.Named(whole: true));
            Tell(t => PlayerText.Region(t.Language) ?? "", t => t.Named(whole: true, PlayerText.Region(t.Language)));
            Tell(t => t.Id, t => t.Named(whole: true, PlayerText.Region(t.Language)).Numbered());
            return named;

            // The lines still the same named otherwise, where that tells them apart.
            void Tell(Func<Facts, string> apart, Func<Facts, MpvTrack> otherwise)
            {
                foreach (var twins in Enumerable.Range(0, tracks.Count).GroupBy(i => (named[i].Type, named[i].Label, named[i].Details)).ToList())
                    if (twins.Select(i => apart(tracks[i])).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1) foreach (var i in twins) named[i] = otherwise(tracks[i]);
            }
        }
        catch (JsonException) { return []; }
    }
    private sealed record Facts(string Id, string Type, string Title, string Language, string Codec, int Channels, bool Forced, bool External)
    {
        public MpvTrack Named(bool whole = false, string? region = null)
        {
            var (label, details) = PlayerText.Track(Id, Title, Language, Codec, Type == "audio" ? Channels : 0, Forced, External, whole, region);
            return new(Id, Type, label, details);
        }
    }
    /// <summary>Chapters stored in the media file itself (Matroska/MP4 chapter titles and times).</summary>
    public static List<ChapterMark> Chapters(string? chapterList)
    {
        try
        {
            using var doc = JsonDocument.Parse(chapterList ?? "[]");
            return doc.RootElement.EnumerateArray()
                .Where(c => c.TryGetProperty("time", out var time) && time.ValueKind == JsonValueKind.Number)
                .Select(c => new ChapterMark(c.GetProperty("time").GetDouble(), c.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String ? title.GetString() : null))
                .OrderBy(c => c.Start).ToList();
        }
        catch (JsonException) { return []; }
    }
}
