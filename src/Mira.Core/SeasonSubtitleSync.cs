using System.Net;
using Mira.Core.Subtitles;

namespace Mira.Core;

/// <summary>What « Sync the season » made of an episode (shown on its line).</summary>
public enum EpisodeSyncState { Waiting, Listening, Synced, AlreadyRight, Failed, NoSubtitles, Busy }

/// <summary>
/// « Sync the season » (ogsas, 2026-12-18: « so I don't have to press Sync on every episode »): the button beside the
/// season's subtitles on the series page (Windows and Mac) asks Mira's extension to sync each subtitle track of each
/// episode, as « Sync automatically » of the player does, and to keep the answer on Jellyfin
/// (<see cref="SubtitleSyncKept"/>): every player, on every device and account, then applies it when that track shows.
/// One episode after the other, one track after the other (the server reads one stretch at a time).
/// </summary>
public static class SeasonSubtitleSync
{
    /// <summary>Where the stretch read is centred: a third into the episode, past its opening.</summary>
    public static TimeSpan At(MediaItem episode) => episode.RunTimeTicks is > 0 ? TimeSpan.FromTicks(episode.RunTimeTicks.Value / 3) : TimeSpan.FromMinutes(5);

    /// <summary>The tracks synced: the text subtitles Jellyfin lists (pictures have no lines to read), the files beside the video first.</summary>
    public static IReadOnlyList<MediaStream> Tracks(MediaSource source) =>
        [.. source.MediaStreams.Where(s => s.Type == "Subtitle" && !SubtitleSyncText.IsPicture(s.Codec)).OrderBy(s => s.IsExternal ? 0 : 1).ThenBy(s => s.Index)];

    /// <summary>An episode as an earlier run left it on Jellyfin: null when nothing was kept for it.</summary>
    public static EpisodeSyncState? FromKept(IReadOnlyList<KeptSubtitleSync>? kept) =>
        kept is not { Count: > 0 } ? null : kept.Any(x => SubtitleSyncText.Moves(x.Answer)) ? EpisodeSyncState.Synced : EpisodeSyncState.AlreadyRight;

    /// <summary>
    /// Each text subtitle track of the episode synced and kept on Jellyfin. A track the server did not answer (late: it
    /// reads one stretch at a time, for every device; an error of its own) is skipped and the next goes on; when no track
    /// got a sure answer and one went unanswered, the episode is <see cref="EpisodeSyncState.Busy"/>, not « Couldn't match »
    /// (Dell, 2026-12-19: 8 episodes of 25 late while another device synced its own season, all fine when run again). An
    /// account refused stops everything (<see cref="HttpRequestException"/> with 401 or 403), as does <paramref name="ct"/>.
    /// </summary>
    public static async Task<EpisodeSyncState> SyncAsync(JellyfinClient client, MediaItem episode, CancellationToken ct = default)
    {
        var item = await client.ItemAsync(episode.Id, ct);
        if (item.OwnSource is not { } source || Tracks(source) is not { Count: > 0 } tracks) return EpisodeSyncState.NoSubtitles;
        bool moved = false, sure = false, late = false;
        foreach (var track in tracks)
        {
            SubtitleSyncAnswer? answer;
            try { answer = await client.SyncSubtitlesAsync(item.Id, source.Id, At(item), new SubtitleSyncSource(null, null, track.Index), track.Language, ct, keep: true); }
            catch (HttpRequestException ex) when (ex.StatusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) && !ct.IsCancellationRequested) { late = true; continue; }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { late = true; continue; }
            if (answer is not { Confident: true }) continue;
            sure = true; moved |= SubtitleSyncText.Moves(answer);
        }
        return moved ? EpisodeSyncState.Synced : sure ? EpisodeSyncState.AlreadyRight : late ? EpisodeSyncState.Busy : EpisodeSyncState.Failed;
    }

    /// <summary>
    /// The run of the window (Windows and Mac): each episode of <paramref name="todo"/> in turn, then once more those
    /// Jellyfin left unanswered, after the others (another device's run has moved on by then). <paramref name="starting"/>
    /// gets the episode read, its place in the turn, the turn's length and whether it is the second try; <paramref name="done"/> its state.
    /// Stopped by <paramref name="ct"/> or a refusal, as <see cref="SyncAsync"/>.
    /// </summary>
    public static async Task RunAsync(JellyfinClient client, IReadOnlyList<MediaItem> todo,
        Action<MediaItem, int, int, bool> starting, Action<MediaItem, EpisodeSyncState> done, CancellationToken ct = default)
    {
        var again = new List<MediaItem>();
        for (var i = 0; i < todo.Count; i++)
        {
            starting(todo[i], i + 1, todo.Count, false);
            var state = await SyncAsync(client, todo[i], ct);
            done(todo[i], state);
            if (state == EpisodeSyncState.Busy) again.Add(todo[i]);
        }
        for (var i = 0; i < again.Count; i++)
        {
            starting(again[i], i + 1, again.Count, true);
            done(again[i], await SyncAsync(client, again[i], ct));
        }
    }

    public static string ButtonName(int season) => season == 0
        ? L("Synchroniser les sous-titres des épisodes spéciaux", "Sync the subtitles of the specials")
        : L($"Synchroniser les sous-titres de la saison {season}", $"Sync the subtitles of Season {season}");
    public static string Heading(int season) => season == 0 ? L("Synchroniser les épisodes spéciaux", "Sync the specials") : L($"Synchroniser la saison {season}", $"Sync Season {season}");

    /// <summary>What the window says before it starts; <paramref name="done"/>: episodes an earlier run synced already.</summary>
    public static string Lead(int done)
    {
        var lead = L("Les sous-titres de chaque épisode sont calés sur ses dialogues. Ensuite, Mira les met à l’heure toute seule à la lecture, sur tous tes appareils.",
            "Each episode’s subtitles are matched to its dialogue. Mira then times them on its own when you play, on all your devices.");
        return done == 0 ? lead : lead + " " + Count(done, "épisode déjà synchronisé.", "épisodes déjà synchronisés.", "episode synced already.", "episodes synced already.");
    }

    public static string Go(int count) => count == 0 ? L("Tout resynchroniser", "Sync all again") : L("Synchroniser ", "Sync ") + Count(count, "épisode", "épisodes", "episode", "episodes");
    public static string Working(int done, int count) => L($"Écoute des dialogues… épisode {done} sur {count}", $"Listening to the dialogue… episode {done} of {count}");
    /// <summary>The second try of the episodes Jellyfin left unanswered.</summary>
    public static string Retrying(int done, int count) => L($"Jellyfin était occupé, nouvel essai… épisode {done} sur {count}", $"Jellyfin was busy, trying again… episode {done} of {count}");
    public static string Stop => L("Arrêter", "Stop");
    public static string Stopped => L("Arrêté. Ce qui est fait reste fait.", "Stopped. What’s done stays done.");
    public static string Note => L("Moins d’une minute par épisode. Le fichier de sous-titres ne change pas.", "Under a minute per episode. The subtitle files don’t change.");

    public static string State(EpisodeSyncState state) => state switch
    {
        EpisodeSyncState.Listening => L("Écoute…", "Listening…"),
        EpisodeSyncState.Synced => L("Recalés", "Synced"),
        EpisodeSyncState.AlreadyRight => L("Déjà bons", "Already right"),
        EpisodeSyncState.Failed => L("Impossible à caler", "Couldn’t match"),
        EpisodeSyncState.NoSubtitles => L("Pas de sous-titres texte", "No text subtitles"),
        EpisodeSyncState.Busy => L("Jellyfin occupé", "Jellyfin busy"),
        _ => "",
    };

    /// <summary>The ink of a state: done well, not done, nothing to do.</summary>
    public static string Tone(EpisodeSyncState state) => state switch
    {
        EpisodeSyncState.Synced or EpisodeSyncState.AlreadyRight => "Success",
        EpisodeSyncState.Failed or EpisodeSyncState.Busy => "Warning",
        EpisodeSyncState.Listening => "Text",
        _ => "Muted",
    };

    /// <summary>The run in one line: « 9 synced, 2 already right, 1 couldn't be matched. »</summary>
    public static string Result(IEnumerable<EpisodeSyncState> states)
    {
        var all = states.ToList();
        var parts = new List<string>();
        void Add(EpisodeSyncState state, string frenchOne, string frenchMany, string englishOne, string englishMany)
        {
            var count = all.Count(x => x == state);
            if (count > 0) parts.Add(Count(count, frenchOne, frenchMany, englishOne, englishMany));
        }
        Add(EpisodeSyncState.Synced, "épisode recalé", "épisodes recalés", "episode synced", "episodes synced");
        Add(EpisodeSyncState.AlreadyRight, "déjà bon", "déjà bons", "already right", "already right");
        Add(EpisodeSyncState.Failed, "impossible à caler", "impossibles à caler", "couldn’t be matched", "couldn’t be matched");
        Add(EpisodeSyncState.NoSubtitles, "sans sous-titres texte", "sans sous-titres texte", "without text subtitles", "without text subtitles");
        Add(EpisodeSyncState.Busy, "sans réponse de Jellyfin", "sans réponse de Jellyfin", "not answered by Jellyfin", "not answered by Jellyfin");
        var said = parts.Count == 0 ? "" : string.Join(", ", parts) + ".";
        // Nothing wrong with those: Jellyfin was busy (another device syncing, a film being converted). Said what to do.
        return all.Contains(EpisodeSyncState.Busy) ? said + " " + L("Relance plus tard : ce qui est fait sera sauté.", "Run it again later: what’s done is skipped.") : said;
    }
}
