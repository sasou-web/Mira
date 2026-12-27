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
    /// (Dell, 2026-12-19: 8 episodes of 25 late while another device synced its own season, all fine when run again). Busy
    /// too when a track got no answer (<see cref="Unanswered"/>) beside a sure one: said « Synced », it was never tried
    /// again (2026-12-21). An error of Jellyfin's own on a track changes nothing beside a sure one: it would come back. An
    /// account refused stops everything (<see cref="HttpRequestException"/> with 401 or 403), as does <paramref name="ct"/>.
    /// </summary>
    public static async Task<EpisodeSyncState> SyncAsync(JellyfinClient client, MediaItem episode, CancellationToken ct = default)
    {
        var item = await client.ItemAsync(episode.Id, ct);
        if (item.OwnSource is not { } source || Tracks(source) is not { Count: > 0 } tracks) return EpisodeSyncState.NoSubtitles;
        bool moved = false, sure = false, failed = false, late = false;
        foreach (var track in tracks)
        {
            SubtitleSyncAnswer? answer;
            try { answer = await client.SyncSubtitlesAsync(item.Id, source.Id, At(item), new SubtitleSyncSource(null, null, track.Index), track.Language, ct, keep: true); }
            catch (HttpRequestException ex) when (ex.StatusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) && !ct.IsCancellationRequested) { failed = true; late |= Unanswered(ex.StatusCode); continue; }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { late = true; continue; }
            if (answer is not { Confident: true }) continue;
            sure = true; moved |= SubtitleSyncText.Moves(answer);
        }
        return late || failed && !sure ? EpisodeSyncState.Busy : moved ? EpisodeSyncState.Synced : sure ? EpisodeSyncState.AlreadyRight : EpisodeSyncState.Failed;
    }

    /// <summary>No answer at all: Jellyfin out of reach, overloaded, or a proxy tired of waiting for it.</summary>
    private static bool Unanswered(HttpStatusCode? status) =>
        status is null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;

    /// <summary>
    /// The run of the window (Windows and Mac): each episode of <paramref name="todo"/> in turn, then once more those
    /// Jellyfin left unanswered, after the others (another device's run has moved on by then). <paramref name="starting"/>
    /// gets the episode read, its place in the turn, the turn's length and whether it is the second try; <paramref name="done"/> its state.
    /// Stopped by <paramref name="ct"/> or a refusal, as <see cref="SyncAsync"/>.
    /// </summary>
    public static Task RunAsync(JellyfinClient client, IReadOnlyList<MediaItem> todo,
        Action<MediaItem, int, int, bool> starting, Action<MediaItem, EpisodeSyncState> done, CancellationToken ct = default) =>
        RunAsync(todo, (episode, token) => SyncAsync(client, episode, token), starting, done, ct);

    /// <summary>The same with the sync of one episode given (<see cref="SeasonSyncQueue"/>, its tests).</summary>
    public static async Task RunAsync(IReadOnlyList<MediaItem> todo, Func<MediaItem, CancellationToken, Task<EpisodeSyncState>> sync,
        Action<MediaItem, int, int, bool> starting, Action<MediaItem, EpisodeSyncState> done, CancellationToken ct = default)
    {
        var again = new List<MediaItem>();
        for (var i = 0; i < todo.Count; i++)
        {
            starting(todo[i], i + 1, todo.Count, false);
            ct.ThrowIfCancellationRequested();
            var state = await sync(todo[i], ct);
            done(todo[i], state);
            if (state == EpisodeSyncState.Busy) again.Add(todo[i]);
        }
        for (var i = 0; i < again.Count; i++)
        {
            starting(again[i], i + 1, again.Count, true);
            ct.ThrowIfCancellationRequested();
            done(again[i], await sync(again[i], ct));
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
    public static string Close => L("Fermer", "Close");
    public static string See => L("Voir", "See");
    /// <summary>Under the window's progress: nothing stops it but « Stop » (ogsas, 2026-12-20).</summary>
    public static string Background => L("Ça continue si tu fermes cette fenêtre ou changes de page.", "Keeps going if you close this or leave the page.");
    /// <summary>A series and one of its seasons, named: « Invincible · Season 2 ».</summary>
    public static string Where(string series, int season) => series + " · " + (season == 0 ? L("épisodes spéciaux", "Specials") : L($"saison {season}", $"Season {season}"));
    /// <summary>The rail's circle, its bubble and its name: « Syncing Invincible · Season 2 · 5 of 8 ».</summary>
    public static string Running(SeasonSyncRun run) => run.Running && run.Of > 0
        ? L($"Synchro {Elision.De(Where(run.Series.Name, run.Season))} · {run.Place} sur {run.Of}", $"Syncing {Where(run.Series.Name, run.Season)} · {run.Place} of {run.Of}")
        : L($"Synchro {Elision.De(Where(run.Series.Name, run.Season))}", $"Syncing {Where(run.Series.Name, run.Season)}");
    /// <summary>A season asked while another syncs: it waits its turn.</summary>
    public static string Waiting(SeasonSyncRun first) => L($"En attente : {Where(first.Series.Name, first.Season)} passe avant.", $"Waiting: {Where(first.Series.Name, first.Season)} goes first.");
    /// <summary>The notice once a run is over and its window closed: « Invincible · Season 2: 5 episodes synced, 2 already right. »</summary>
    public static string Finished(SeasonSyncRun run) => Where(run.Series.Name, run.Season) + L(" : ", ": ") + Result(run.Outcome);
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

    /// <summary>Every episode read came out right: the end notice under a check, otherwise a plain one (Dell, 2026-12-20: a
    /// check over « 7 couldn't be matched » misled).</summary>
    public static bool WentWell(IEnumerable<EpisodeSyncState> states) => states.All(x => x is EpisodeSyncState.Synced or EpisodeSyncState.AlreadyRight);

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

/// <summary>
/// One season's « Sync the season », outliving its window (ogsas, 2026-12-20: « that it keeps running in the background,
/// with a little circle while it syncs »): what an earlier run kept, each episode's state as it comes, where the run is.
/// Made by the window, run by <see cref="SeasonSyncQueue"/>; <see cref="Changed"/> on the thread that started the queue.
/// </summary>
public sealed class SeasonSyncRun(JellyfinClient client, MediaItem series, int season, IReadOnlyList<MediaItem> episodes,
    IReadOnlyDictionary<string, EpisodeSyncState?> states, IReadOnlyList<MediaItem> todo)
{
    private readonly CancellationTokenSource _stop = new();
    private readonly IReadOnlyDictionary<string, EpisodeSyncState?> _before = states;
    private readonly Dictionary<string, EpisodeSyncState?> _states = new(states);
    private readonly Dictionary<string, EpisodeSyncState> _outcome = [];

    public JellyfinClient Client { get; } = client;
    public MediaItem Series { get; } = series;
    public int Season { get; } = season;
    public IReadOnlyList<MediaItem> Episodes { get; } = episodes;
    public IReadOnlyList<MediaItem> Todo { get; } = todo;
    /// <summary>Each episode as kept before or made by this run (« Listening… » for the one read now).</summary>
    public IReadOnlyDictionary<string, EpisodeSyncState?> States => _states;
    /// <summary>What this run made of the episodes it read.</summary>
    public IReadOnlyCollection<EpisodeSyncState> Outcome => _outcome.Values;
    /// <summary>The same, by episode.</summary>
    internal IReadOnlyDictionary<string, EpisodeSyncState> Made => _outcome;
    public bool Running { get; private set; }
    public bool Finished { get; private set; }
    public bool Stopped { get; private set; }
    /// <summary>What ended it early (an account refused, Jellyfin gone), said by the window.</summary>
    public Exception? Error { get; private set; }
    /// <summary>The episode read now.</summary>
    public MediaItem? Current { get; private set; }
    public int Place { get; private set; }
    public int Of { get; private set; }
    public bool Again { get; private set; }
    /// <summary>The end was shown: by its window open then, or by the notice's « See ».</summary>
    public bool Seen { get; set; }
    public event Action<SeasonSyncRun>? Changed;
    /// <summary>The account's lifetime when it was asked (<see cref="SeasonSyncQueue.Add"/>).</summary>
    internal CancellationToken Lifetime { get; set; }

    public bool Is(string seriesId, int season) => Series.Id == seriesId && Season == season;

    /// <summary>Ends it after the track being read; a run still waiting its turn ends at once.</summary>
    public void Stop()
    {
        if (Finished) return;
        _stop.Cancel();
        if (!Running) End(stopped: true, null);
    }

    internal async Task RunAsync(Func<MediaItem, CancellationToken, Task<EpisodeSyncState>> sync)
    {
        if (Finished) return;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, Lifetime);
        var ct = linked.Token;
        Running = true; Changed?.Invoke(this);
        try
        {
            await SeasonSubtitleSync.RunAsync(Todo, sync, (episode, place, of, again) =>
            {
                (Current, Place, Of, Again) = (episode, place, of, again);
                _states[episode.Id] = EpisodeSyncState.Listening;
                Changed?.Invoke(this);
            }, (episode, state) =>
            {
                _states[episode.Id] = _outcome[episode.Id] = state; Current = null;
                Changed?.Invoke(this);
            }, ct);
            End(stopped: false, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { End(stopped: true, null); }
        catch (Exception ex) { End(stopped: false, ex); }
    }

    private void End(bool stopped, Exception? error)
    {
        if (Finished) return;
        // The episode read when it stopped shows what it showed before, or what this run made of it.
        foreach (var episode in Todo)
            if (_states[episode.Id] == EpisodeSyncState.Listening) _states[episode.Id] = _outcome.TryGetValue(episode.Id, out var made) ? made : _before.GetValueOrDefault(episode.Id);
        Running = false; Finished = true; Stopped = stopped; Error = error; Current = null;
        Changed?.Invoke(this);
    }
}

/// <summary>
/// The seasons being synced in this Mira, one at a time (Jellyfin reads one stretch at a time): a season asked while
/// another runs waits its turn. Ends with Mira, or with the account (<see cref="StopAll"/>); what is done stays kept on Jellyfin.
/// </summary>
public sealed class SeasonSyncQueue(Func<SeasonSyncRun, MediaItem, CancellationToken, Task<EpisodeSyncState>>? sync = null)
{
    private readonly List<SeasonSyncRun> _runs = [];
    private readonly Func<SeasonSyncRun, MediaItem, CancellationToken, Task<EpisodeSyncState>> _sync = sync ?? ((run, episode, ct) => SeasonSubtitleSync.SyncAsync(run.Client, episode, ct));
    private readonly HashSet<string> _unanswered = [];
    private bool _draining;

    /// <summary>
    /// An episode as an earlier run left it: what Jellyfin kept (<see cref="SeasonSubtitleSync.FromKept"/>), but null (still
    /// to do) when this Mira's last run of it left a track unanswered, whatever was kept of the others.
    /// </summary>
    public EpisodeSyncState? Before(string episodeId, IReadOnlyList<KeptSubtitleSync>? kept)
    {
        lock (_runs) return _unanswered.Contains(episodeId) ? null : SeasonSubtitleSync.FromKept(kept);
    }

    /// <summary>The run going now, then those waiting, in order.</summary>
    public IReadOnlyList<SeasonSyncRun> Runs { get { lock (_runs) return [.. _runs]; } }
    public SeasonSyncRun? Going => Runs.FirstOrDefault(x => x.Running);
    /// <summary>A run of this season still going or waiting.</summary>
    public SeasonSyncRun? Find(string seriesId, int season) => Runs.FirstOrDefault(x => x.Is(seriesId, season));
    /// <summary>A run started or ended, or one's place changed (each episode read).</summary>
    public event Action<SeasonSyncRun>? Changed;
    /// <summary>A run is over: done, stopped or refused.</summary>
    public event Action<SeasonSyncRun>? Ended;

    /// <summary>Its turn comes once those before it are over; <paramref name="lifetime"/>: the account's.</summary>
    public void Add(SeasonSyncRun run, CancellationToken lifetime)
    {
        bool start;
        lock (_runs)
        {
            if (_runs.Any(x => x.Is(run.Series.Id, run.Season))) return;
            run.Lifetime = lifetime;
            _runs.Add(run);
            start = !_draining; _draining = true;
        }
        run.Changed += Relay;
        Changed?.Invoke(run);
        if (start) _ = DrainAsync();
    }

    /// <summary>Every run stopped (another account, signed out).</summary>
    public void StopAll() { foreach (var run in Runs) run.Stop(); }

    private void Relay(SeasonSyncRun run)
    {
        Changed?.Invoke(run);
        // A run stopped while it waited its turn leaves at once; the one going leaves once it has returned.
        if (run.Finished && !ReferenceEquals(run, Runs.FirstOrDefault())) Leave(run);
    }

    private void Leave(SeasonSyncRun run)
    {
        lock (_runs)
        {
            if (!_runs.Remove(run)) return;
            foreach (var (episode, state) in run.Made)
                if (state == EpisodeSyncState.Busy) _unanswered.Add(episode); else _unanswered.Remove(episode);
        }
        run.Changed -= Relay;
        Ended?.Invoke(run);
    }

    private async Task DrainAsync()
    {
        while (true)
        {
            SeasonSyncRun? run;
            lock (_runs) { run = _runs.FirstOrDefault(); if (run is null) { _draining = false; return; } }
            await run.RunAsync((episode, ct) => _sync(run, episode, ct));
            Leave(run);
        }
    }
}
