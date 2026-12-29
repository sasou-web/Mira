using System.Globalization;

namespace Mira.Core;

/// <summary>
/// A subtitle file added to the title playing, or deleted from it, while it plays (ogsas, 2026-12-28: « autant les avoir
/// directement visibles sans rien rafraîchir »): by someone else of the group, another device, the season's search or a
/// file copied beside the video. Jellyfin says the title changed (at once with Mira's extension, about half a minute
/// later without it), the player reads its tracks again and lists the file, nobody leaves the film. Windows and Mac;
/// the iPhone's rule is the same (Player/NewSubtitles.swift), the cases shared in tests/fixtures/subtitle-news.json.
/// </summary>
public static class NewSubtitles
{
    /// <param name="Added">The subtitle files that were not there, by their numbers now.</param>
    /// <param name="Gone">The paths of those no longer there.</param>
    public sealed record Change(IReadOnlyList<MediaStream> Added, IReadOnlyList<string> Gone);

    /// <summary>
    /// What changed beside a title between two lists of Jellyfin, by path: a file added or deleted moves the number of every
    /// other track. Null when nothing did, or when the video itself is another one (its own tracks are not as many): the
    /// player goes on with the file it opened.
    /// </summary>
    public static Change? Between(IReadOnlyList<MediaStream> before, IReadOnlyList<MediaStream> now) => Between(Files(before), before, now);
    /// <param name="known">The files the player has (<see cref="PlaybackSession.SubtitleFiles"/>), whatever <paramref name="before"/> lists.</param>
    public static Change? Between(IReadOnlySet<string> known, IReadOnlyList<MediaStream> before, IReadOnlyList<MediaStream> now)
    {
        if (now.Count == 0 || before.Count(s => !s.IsExternal) != now.Count(s => !s.IsExternal)) return null;
        var listed = Files(now);
        List<MediaStream> added = [.. now.Where(s => s is { Type: "Subtitle", IsExternal: true, Path: { Length: > 0 } path } && !known.Contains(path))];
        List<string> gone = [.. known.Where(path => !listed.Contains(path))];
        return added.Count + gone.Count > 0 ? new(added, gone) : null;
    }
    /// <summary>The subtitle files beside a title, by their path on the server.</summary>
    internal static HashSet<string> Files(IEnumerable<MediaStream> streams) => [.. streams.Where(s => s is { Type: "Subtitle", IsExternal: true, Path.Length: > 0 }).Select(s => s.Path!)];

    /// <summary>
    /// The file just added that shows by itself: the one this title, opened now, would start with (its series' choice, else
    /// the settings' languages), where nothing in that language shows yet. The film nobody had subtitles for gets them
    /// at once; whoever reads others keeps them, and finds the new file in the list. Null for none. Never asked once the
    /// person chose a track themselves during this playback.
    /// </summary>
    /// <param name="source">The title's tracks as Jellyfin numbers them now.</param>
    /// <param name="audio">The language of the audio playing.</param>
    /// <param name="showing">Subtitles show now, in the language <paramref name="shown"/> (null: not said).</param>
    /// <param name="memory">What the series keeps (<see cref="SeriesTracks"/>).</param>
    /// <param name="languages">The settings' subtitle languages.</param>
    public static MediaStream? ByItself(MediaSource source, IReadOnlyList<MediaStream> added, string? audio, bool showing, string? shown, TrackMemory? memory, string? languages)
    {
        // The video's own tracks first, as mpv numbers them; Jellyfin lists the files beside it before them.
        var ordered = source with { MediaStreams = [.. source.MediaStreams.OrderBy(s => s.IsExternal).ThenBy(s => s.Index)] };
        string? start = null;
        if (memory is not null)
        {
            if (!memory.Subtitles) return null;
            start = SeriesTracks.Choose(ServerStreams.TrackList(ordered), memory).Subtitle;
        }
        start ??= StartSubtitles.Choose([.. ordered.MediaStreams.Where(s => s.Type == "Subtitle").Select(s => new StartSubtitles.Track(Id(s), s.Language, s.IsForced, s.IsDefault, s.Title))], audio, languages).Id;
        if (added.FirstOrDefault(s => Id(s) == start) is not { } file) return null;
        if (showing && (SeriesTracks.LanguageKey(shown) is not { } language || language == SeriesTracks.LanguageKey(file.Language))) return null;
        return file;
        static string Id(MediaStream stream) => stream.Index.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>« New subtitles: French · SRT », as the menu names them (« external file » aside: they all are); several by their names alone.</summary>
    public static string Said(MediaSource source, IReadOnlyList<MediaStream> added)
    {
        var tracks = MpvLists.Tracks(ServerStreams.TrackList(source with { MediaStreams = [.. added.Select(s => s with { IsExternal = false })] }));
        var names = tracks is [var only] ? string.Join(" · ", new[] { only.Label, only.Details }.Where(x => x.Length > 0)) : string.Join(", ", tracks.Select(x => x.Label).Distinct());
        return L($"Nouveaux sous-titres : {names}", $"New subtitles: {names}");
    }
    /// <summary>The button beside it: this file, on this device only.</summary>
    public static string Show => L("Afficher", "Show");
    /// <summary>The subtitles showing were deleted from the server, elsewhere: why they are gone.</summary>
    public static string GoneText => L("Ces sous-titres viennent d’être supprimés du serveur.", "These subtitles were just deleted from the server.");

    /// <summary>The subtitle files among what is dropped on the player (<see cref="JellyfinSubtitles.Formats"/>); the rest is left alone, a video never takes the film's place.</summary>
    public static IReadOnlyList<string> Dropped(IEnumerable<string>? paths) =>
        [.. (paths ?? []).Where(path => JellyfinSubtitles.Formats.Contains(Path.GetExtension(path).TrimStart('.').ToLowerInvariant()))];
    /// <summary>On the video while they are held over it.</summary>
    public static string DropText => L("Dépose pour ajouter ces sous-titres", "Drop to add these subtitles");
}
