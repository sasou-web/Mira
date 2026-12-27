namespace Mira.Core.TorLink;

/// <summary>
/// « Watch now » on the PC of Jellyfin (<see cref="WatchNow"/>): Mira's side, beside its qBittorrent. Each step it reports
/// to the extension (/Mira/live/agent) what each « Watch now » has, takes the new ones and the orders, then reads
/// qBittorrent again: the file to play in the torrent, which of its pieces have arrived, how fast, whether the film can
/// start. A release that never connects (<see cref="WatchNow.Connect"/>) or stops sending before the film started
/// (<see cref="WatchNow.Stall"/>) gives way to the next on its own, removed with its files; once playing, a stall is said
/// (<see cref="LivePhase.Stalled"/>) and the app offers the next one. Finished, the download is a plain one of Mira's
/// category: sorted into the library like any other. Never touches a download it didn't add, except putting it in order.
/// One episode of a pack: only that one when « Watch now » added it for the episode; when the whole pack was already
/// downloading, its other episodes wait until this one is there, then download on (<see cref="LiveTorrent.Held"/>).
/// <paramref name="adding"/>: told of each release before it is added (its work and its hash), so that it is sorted as
/// « Get » sorts it (an episode into its series' folder, the rest by where it was found).
/// <paramref name="handover"/>: a download already under way that someone wants to watch (<see cref="LiveWork.Download"/>):
/// the PC's other downloader (TorLink, which can't say which pieces it has) pauses it and gives its magnet link; null when
/// it doesn't have it. <paramref name="handedBack"/>: once qBittorrent's copy plays, is let go after playing, or is all
/// there, true (the other downloader's copy is deleted, qBittorrent's goes on to the library); when it fails or is
/// cancelled before, false (the other downloader takes it up again, as if nothing happened).
/// <paramref name="ledger"/>: what is still to put back, kept through a restart of Mira. <paramref name="again"/>: told of a
/// download placed in the library before that has a new file coming (another episode of its pack): it is sorted again.
/// <paramref name="asked"/>: told of a film qBittorrent has already, watched from there: deleted from the library since, it
/// goes back to it. Not of an episode: its whole pack would come back with it.
/// </summary>
public sealed class LiveAgent(Func<CancellationToken, Task<QBittorrentClient?>> qbittorrent, Func<LiveAgentReport, CancellationToken, Task<LiveAgentWork?>> exchange,
    Func<string?> savePath, Func<DateTimeOffset>? clock = null, Func<string, long?>? freeSpace = null, Func<LiveWork, string, CancellationToken, Task>? adding = null,
    Func<string, CancellationToken, Task<LiveHandover?>>? handover = null, Func<string, bool, CancellationToken, Task>? handedBack = null,
    LiveLedger? ledger = null, Action<string>? again = null, Action<string>? asked = null)
{
    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly Func<string, long?> _free = freeSpace ?? Free;
    private readonly List<Session> _sessions = [];
    /// <summary>The downloads they read, one each however many read it, and those something is still to put back in.</summary>
    private readonly List<LiveTorrent> _torrents = ledger?.Load() ?? [];
    private readonly object _gate = new();

    /// <summary>A « Watch now » still coming: the PC's other downloads make way for it (no slowing of qBittorrent for playback).</summary>
    public bool Busy { get { lock (_gate) return _sessions.Any(x => x.Phase is not (LivePhase.Done or LivePhase.Failed)); } }

    /// <summary>The downloads of a « Watch now » still coming.</summary>
    public IReadOnlyList<string> Hashes { get { lock (_gate) return _sessions.Where(x => x.Phase is not (LivePhase.Done or LivePhase.Failed) && x.Hash is not null).Select(x => x.Hash!).ToList(); } }

    /// <summary>A download handed over from TorLink whose fate isn't known yet: TorLink keeps it paused meanwhile.</summary>
    public bool Handing { get { lock (_gate) return _torrents.Any(x => x.Waiting); } }

    /// <summary>
    /// Files of this download are still to come whatever qBittorrent says (« finished » once the only episode it was left to
    /// download is there): neither stopped nor placed in the library yet.
    /// </summary>
    public bool Unfinished(string hash) { lock (_gate) return _sessions.Any(x => Coming(x) && x.Hash == hash) || _torrents.Any(x => x.Hash == hash && x.Coming); }

    /// <summary>The files of a download set aside while one of its episodes is watched (<see cref="LiveTorrent.Held"/>), by index: still to come.</summary>
    public IReadOnlyCollection<int> Held(string hash) { lock (_gate) return _torrents.FirstOrDefault(x => x.Hash == hash)?.Held.Keys.ToList() ?? []; }

    private static bool Coming(Session session) => session.Phase is not (LivePhase.Done or LivePhase.Failed);

    /// <summary>What each « Watch now » has now, as the next step reports it.</summary>
    public IReadOnlyList<LiveReport> Reports { get { lock (_gate) return _sessions.Where(x => x.State is not null).Select(x => x.Report()).ToList(); } }

    /// <summary>One exchange and one reading of qBittorrent: the seconds until the next step.</summary>
    public async Task<int> StepAsync(CancellationToken ct)
    {
        // What nobody watches any more and still has something to put back (a Mira closed on the way, TorLink that didn't
        // answer, the rest of a season), even when Jellyfin doesn't answer.
        List<LiveTorrent> left;
        lock (_gate)
            foreach (var late in ledger?.Late() ?? [])
            {
                if (_torrents.FirstOrDefault(x => x.Hash == late.Hash) is not { } known) { _torrents.Add(late); continue; }
                foreach (var (file, priority) in late.Held) known.Held.TryAdd(file, priority);
                known.Raised = [.. known.Raised.Union(late.Raised)]; known.More |= late.More;
            }
        lock (_gate) left = _torrents.Where(x => x.Pending && !_sessions.Any(s => s.Torrent == x)).ToList();
        if (left.Count > 0) await SettleAsync(left.Any(x => x.Left || x.Coming) ? await ClientAsync(ct) : null, ct);
        LiveAgentWork? work;
        try { work = await exchange(new LiveAgentReport([.. Reports], handover is not null, Deletes: true), ct); }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested) { return 5; }
        if (work is null) { lock (_gate) return _torrents.Any(x => x.Pending) ? 5 : 30; }

        var now = _now();
        bool any;
        lock (_gate) any = _sessions.Count > 0;
        if (!any && work.Starts is not { Count: > 0 }) return Math.Clamp(work.Next, 1, 30);
        // qBittorrent only when there is something to do with it (started by the app when needed).
        var qb = await ClientAsync(ct);
        if (qb is null)
        {
            foreach (var start in work.Starts ?? [])
            {
                if (start.Releases is not { Count: > 0 }) continue;
                var session = new Session(start, now);
                // A download under way stays where it is: nothing was handed over yet.
                session.Fail(LiveFailure.Refused, L("qBittorrent ne répond pas sur le PC de Jellyfin.", "qBittorrent isn’t answering on your Jellyfin PC."));
                lock (_gate) if (!_sessions.Any(x => x.Work.Id == start.Id)) _sessions.Add(session);
            }
            return 5;
        }
        foreach (var start in work.Starts ?? [])
        {
            if (start.Releases is not { Count: > 0 }) continue;
            Session session;
            lock (_gate)
            {
                if (_sessions.Any(x => x.Work.Id == start.Id)) continue;
                session = new Session(start, now);
                _sessions.Add(session);
            }
            await StartAsync(qb, session, 0, now, ct);
        }
        foreach (var control in work.Controls ?? [])
            if (Find(control.Id) is { } session) await OrderAsync(qb, session, control.Action, now, ct);

        // Nobody reads it any more (the app closed without a word, the PC went to sleep): it downloads on as a plain download.
        var read = (work.Read ?? []).ToHashSet();
        List<Session> gone;
        lock (_gate) gone = _sessions.Where(x => !read.Contains(x.Work.Id) && now - x.Created > TimeSpan.FromSeconds(30)).ToList();
        foreach (var session in gone) await LetGoAsync(qb, session, ct);
        List<Session> current;
        lock (_gate) current = [.. _sessions];
        foreach (var session in current)
        {
            try { await UpdateAsync(qb, session, now, ct); }
            catch (Exception e) when (Unanswered(e, ct)) { }
        }
        await SettleAsync(qb, ct);
        return Math.Clamp(work.Next, 1, 30);
    }

    private Session? Find(string id) { lock (_gate) return _sessions.FirstOrDefault(x => x.Work.Id == id); }

    private static bool Unanswered(Exception e, CancellationToken ct) => e is HttpRequestException or QBittorrentException or IOException or TaskCanceledException && !ct.IsCancellationRequested;

    private async Task<QBittorrentClient?> ClientAsync(CancellationToken ct)
    {
        try { return await qbittorrent(ct); }
        catch (Exception e) when (Unanswered(e, ct)) { return null; }
    }

    private void Save() { lock (_gate) ledger?.Save(_torrents); }

    private async Task StartAsync(QBittorrentClient qb, Session session, int source, DateTimeOffset now, CancellationToken ct)
    {
        session.Reset(source, now);
        if (source >= session.Work.Releases.Count) { session.Fail(LiveFailure.Nobody, null); return; }
        var release = session.Work.Releases[source];
        if (RemoteDownloads.InfoHash(release.Magnet) is not { } hash) { await StartAsync(qb, session, source + 1, now, ct); return; }
        var magnet = release.Magnet;
        LiveTorrent torrent; bool known, shared;
        lock (_gate)
        {
            // Someone else watches it, another of its episodes does, or something is still to put back in it: the same one.
            var kept = _torrents.FirstOrDefault(x => x.Hash == hash);
            known = kept is not null;
            torrent = kept ?? new LiveTorrent { Hash = hash };
            if (!known) _torrents.Add(torrent);
            shared = _sessions.Any(x => x != session && x.Torrent == torrent);
            (session.Torrent, session.Phase) = (torrent, LivePhase.Connecting);
            // TorLink was about to take it up again: not while someone watches it.
            if (torrent.Waiting && torrent.Fate == false) torrent.Fate = null;
            if (torrent.Left && (!torrent.Waiting || torrent.Fate == true)) torrent.Ours = false;
            torrent.Left = false;
        }
        if (session.Work.Download == hash && handover is not null && !torrent.Waiting)
        {
            // Watched while TorLink downloads it: TorLink waits, qBittorrent takes it in order (TorLink's copy goes once it plays).
            LiveHandover? handed = null;
            try { handed = await handover(hash, ct); }
            catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested) { }
            if (handed?.Paused == true) { (torrent.Waiting, torrent.Fate, torrent.Had) = (true, null, handed.Percent); Save(); }
            if (handed?.Magnet is { } full && RemoteDownloads.InfoHash(full) == hash && !magnet.Contains("&tr=", StringComparison.OrdinalIgnoreCase)) magnet = full;
        }
        if (await qb.TorrentAsync(hash, ct) is { } there)
        {
            // Already on this PC (downloading, or there before): watched from there, never removed by « Watch now ».
            session.Seen = true;
            if (!known) (torrent.Ours, torrent.Whole) = (false, true);
            if (session.Work.Episode is null) asked?.Invoke(hash);
            // Paused (by hand, or a pasted link read and stopped): started, or nobody would ever send it. Paused again if
            // given up before it played.
            if (QBittorrentDownloads.Status(there.State) == "paused" && there.Progress < 1) { await qb.ControlAsync(hash, "resume", ct); torrent.Resumed = true; Save(); }
            await qb.OrderAsync(hash, on: true, ct);
            return;
        }
        // Added a moment ago for someone else, and not listed yet: waited for.
        if (shared) return;
        if (savePath() is not { Length: > 0 } folder)
        {
            await LeaveAsync(qb, session, keep: false, ct, gone: true);
            session.Fail(LiveFailure.Refused, L("Le dossier de téléchargement de qBittorrent est introuvable.", "qBittorrent’s download folder can’t be found."));
            return;
        }
        if (adding is not null) await adding(session.Work, hash, ct);
        torrent.Forget();
        (torrent.Ours, torrent.Whole) = (await qb.AddAsync(magnet, null, QBittorrentDownloads.FolderFor(folder, hash), ct, live: true), session.Work.Download == hash);
        if (torrent.Ours) { await qb.OrderAsync(hash, on: true, ct); return; }
        await LeaveAsync(qb, session, keep: false, ct, gone: true);
        await StartAsync(qb, session, source + 1, now, ct);
    }

    /// <summary>
    /// A « Watch now » leaves its download. <paramref name="keep"/>: it downloads on into the library; otherwise it is given
    /// up: removed with its files when « Watch now » added it, back to a plain download when it was there before (paused again
    /// when it was paused and never played). Never while someone else watches it: the last one to leave puts everything back.
    /// A download TorLink had, left before it ever played: TorLink takes it up again, qBittorrent's copy goes, even kept.
    /// <paramref name="gone"/>: qBittorrent doesn't have it. <paramref name="delete"/>: « Stop and delete », removed with its
    /// files whoever added it, in TorLink too; only its episode when the rest of the download was finished before it.
    /// </summary>
    private async Task LeaveAsync(QBittorrentClient qb, Session session, bool keep, CancellationToken ct, bool gone = false, bool delete = false)
    {
        if (session.Torrent is not { } torrent) return;
        bool shared, same;
        lock (_gate) (shared, same) = (_sessions.Any(x => x != session && x.Torrent == torrent), _sessions.Any(x => x != session && x.Torrent == torrent && x.File?.Index == session.File?.Index));
        var back = torrent.Waiting && torrent.Fate is null;
        if (delete && !gone && !shared && !torrent.Ours) torrent.Ours = !await FinishedWithoutAsync(qb, torrent, session.File, ct);
        // Wanted in the library now, with what it left aside: whatever the others do.
        if (keep && !back) (torrent.Ours, torrent.Whole) = (false, true);
        // An episode left out of the download until someone asked for it, given up: left out again.
        if (!keep && !gone && !same && session.File is { } file && torrent.Raised.Contains(file.Index)) { await qb.PrioritizeAsync(torrent.Hash, [file.Index], 0, ct); torrent.Raised.Remove(file.Index); }
        if (shared)
        {
            session.Torrent = null;
            if (!gone) await FocusAsync(qb, torrent, null, ct);
            return;
        }
        if (!gone && torrent.Ours) await qb.ControlAsync(torrent.Hash, "delete", ct);
        else if (!gone)
        {
            await qb.OrderAsync(torrent.Hash, on: false, ct);
            if (torrent.Resumed && (!keep || back)) await qb.ControlAsync(torrent.Hash, "pause", ct);
        }
        if (gone || torrent.Ours) torrent.Forget();
        torrent.Resumed = false;
        if (back) torrent.Fate = delete;
        session.Torrent = null;
    }

    /// <summary>An episode asked of a download that had left it out, and was finished: its others are in the library, or still shared.</summary>
    private static async Task<bool> FinishedWithoutAsync(QBittorrentClient qb, LiveTorrent torrent, TorrentLayout? file, CancellationToken ct) =>
        file is not null && torrent.Raised.Contains(file.Index) && torrent.Held.Count == 0
        && (await qb.LayoutAsync(torrent.Hash, ct)).All(x => x.Index == file.Index || x.Priority == 0 || x.Progress >= 1);

    /// <summary>
    /// A download's files while episodes of it are watched: theirs download, the other videos wait for them (all of it was
    /// asked for) or are never downloaded (added for one episode); subtitles and small files stay. In the torrent's order, the
    /// first episode would come before the third one someone watches.
    /// </summary>
    private async Task FocusAsync(QBittorrentClient qb, LiveTorrent torrent, List<TorrentLayout>? layout, CancellationToken ct)
    {
        HashSet<int> watched;
        lock (_gate) watched = _sessions.Where(x => x.Torrent == torrent && Coming(x)).Select(x => x.File?.Index).OfType<int>().ToHashSet();
        if (watched.Count == 0) return;
        layout ??= await qb.LayoutAsync(torrent.Hash, ct);
        var left = layout.Where(x => watched.Contains(x.Index) && x.Priority == 0).ToList();
        foreach (var file in left)
        {
            var held = torrent.Held.TryGetValue(file.Index, out var priority);
            await qb.WantAgainAsync(torrent.Hash, [file.Index], held ? priority : 1, ct);
            if (held) torrent.Held.Remove(file.Index); else torrent.Raised.Add(file.Index);
            torrent.EndsLost = true;
        }
        // Finished without it, it may have been stopped.
        if (left.Count > 0 && await qb.TorrentAsync(torrent.Hash, ct) is { State: "pausedUP" or "stoppedUP" or "pausedDL" or "stoppedDL" }) await qb.ControlAsync(torrent.Hash, "resume", ct);
        var others = layout.Where(x => !watched.Contains(x.Index) && x.Priority != 0 && x.Progress < 1 && x.Size > 50L << 20).ToList();
        if (torrent.Whole) foreach (var file in others) torrent.Held[file.Index] = file.Priority;
        // Written before they are put aside: never forgotten if Mira closes now.
        Save();
        if (others.Count == 0) return;
        await qb.PrioritizeAsync(torrent.Hash, others.Select(x => x.Index).ToList(), 0, ct);
        torrent.EndsLost = true;
    }

    private async Task OrderAsync(QBittorrentClient qb, Session session, string action, DateTimeOffset now, CancellationToken ct)
    {
        switch (action)
        {
            case "next" when session.Phase is not (LivePhase.Done or LivePhase.Failed):
                await LeaveAsync(qb, session, keep: false, ct);
                await StartAsync(qb, session, session.Source + 1, now, ct);
                break;
            case "stop" when session.Phase is not LivePhase.Failed:
                // Cancelled just as it became ready, before the app could know: TorLink's copy is gone already, so the download
                // it asked for goes on in qBittorrent. Later, « Stop and delete » means it (a Mira up to 0.9.34 says « stop » for both).
                await LeaveAsync(qb, session, keep: session.Torrent?.Whole == true && now - session.ReadyAt < TimeSpan.FromSeconds(5), ct);
                session.Fail(LiveFailure.Cancelled, null);
                break;
            case "delete" when session.Phase is not LivePhase.Failed:
                await LeaveAsync(qb, session, keep: false, ct, delete: true);
                session.Fail(LiveFailure.Cancelled, null);
                break;
            case "keep":
                // Closed on the way: a plain download from now on, sorted once finished.
                await LetGoAsync(qb, session, ct);
                break;
        }
    }

    /// <summary>A « Watch now » nobody watches any more: a plain download (no longer in order), sorted once finished.</summary>
    private async Task LetGoAsync(QBittorrentClient qb, Session session, CancellationToken ct)
    {
        lock (_gate) _sessions.Remove(session);
        var torrent = session.Torrent;
        try { await LeaveAsync(qb, session, keep: true, ct); }
        // Looked at again at the next step, as after a restart.
        catch (Exception e) when (Unanswered(e, ct)) { if (torrent is not null) torrent.Left = true; }
    }

    /// <summary>
    /// The downloads whose episodes are all there, or that nobody watches any more: what they left aside downloads again
    /// (<see cref="PutBackAsync"/>), and TorLink is told what becomes of the one it had: qBittorrent's copy played or is all
    /// there (TorLink's is deleted), or it was given up before (TorLink takes it up again). Tried again at the next step when
    /// one of them doesn't answer.
    /// </summary>
    private async Task SettleAsync(QBittorrentClient? qb, CancellationToken ct)
    {
        List<LiveTorrent> torrents;
        lock (_gate) torrents = [.. _torrents];
        foreach (var torrent in torrents)
        {
            bool watched, coming;
            lock (_gate) (watched, coming) = (_sessions.Any(x => x.Torrent == torrent), _sessions.Any(x => x.Torrent == torrent && Coming(x)));
            if (qb is not null && !coming)
            {
                try
                {
                    if (torrent.Left && !watched) await RecoverAsync(qb, torrent, ct);
                    await PutBackAsync(qb, torrent, ct);
                }
                catch (Exception e) when (Unanswered(e, ct)) { }
            }
            if (!torrent.Waiting || torrent.Fate is not { } keep || handedBack is null) continue;
            try { await handedBack(torrent.Hash, keep, ct); (torrent.Waiting, torrent.Fate) = (false, null); }
            catch (Exception e) when (Unanswered(e, ct)) { }
        }
        lock (_gate) _torrents.RemoveAll(x => !x.Pending && !_sessions.Any(s => s.Torrent == x));
        Save();
    }

    /// <summary>Not in qBittorrent, for long enough: starting, it lists its downloads little by little.</summary>
    private bool Gone(LiveTorrent torrent) => _now() - (torrent.Missing ??= _now()) >= WatchNow.Connect;

    /// <summary>
    /// Left by a Mira that closed or crashed while it was watched. TorLink had it and nothing had played yet: the copy that has
    /// the most goes on, the other one goes (never both, never none).
    /// </summary>
    private async Task RecoverAsync(QBittorrentClient qb, LiveTorrent torrent, CancellationToken ct)
    {
        if (torrent.Waiting && torrent.Fate is null)
        {
            if (await qb.TorrentAsync(torrent.Hash, ct) is not { } there)
            {
                if (!Gone(torrent)) return;
                torrent.Fate = false;
            }
            else
            {
                torrent.Missing = null;
                // Of all its files, as TorLink counts: qBittorrent's own size leaves out the episodes put aside.
                var whole = (await qb.LayoutAsync(torrent.Hash, ct)).Sum(x => x.Size);
                var further = there.Completed > 0 && there.Completed >= torrent.Had / 100.0 * whole;
                if (!further && torrent.Ours) { await qb.ControlAsync(torrent.Hash, "delete", ct); torrent.Forget(); }
                else await qb.OrderAsync(torrent.Hash, on: false, ct);
                torrent.Fate = further;
            }
        }
        if (torrent.Resumed) { await qb.ControlAsync(torrent.Hash, "pause", ct); torrent.Resumed = false; }
        // A plain download from now on: someone who watches another of its episodes and cancels never removes it.
        (torrent.Left, torrent.Ours) = (false, false);
    }

    /// <summary>
    /// The episodes that waited for another one download again, with the priority they had. Forgotten only once qBittorrent
    /// counts them again: until then it still says « finished », and the download would be placed without them.
    /// </summary>
    private async Task PutBackAsync(QBittorrentClient qb, LiveTorrent torrent, CancellationToken ct)
    {
        if (!torrent.Coming) return;
        var there = await qb.TorrentAsync(torrent.Hash, ct);
        var layout = there is null ? [] : await qb.LayoutAsync(torrent.Hash, ct);
        if (there is null || layout.Count == 0)
        {
            if (there is null && Gone(torrent)) torrent.Forget();
            return;
        }
        torrent.Missing = null;
        var waiting = layout.Where(x => x.Priority == 0 && torrent.Held.ContainsKey(x.Index)).ToList();
        if (waiting.Count > 0)
        {
            foreach (var same in waiting.GroupBy(x => torrent.Held[x.Index])) await qb.WantAgainAsync(torrent.Hash, same.Select(x => x.Index).ToList(), same.Key, ct);
            // Stopped on its own meanwhile, « finished » with its one episode: started again. Paused by hand on the way, it stays paused.
            if (there.State is "pausedUP" or "stoppedUP") await qb.ControlAsync(torrent.Hash, "resume", ct);
            await qb.OrderAsync(torrent.Hash, on: false, ct);
            return;
        }
        // Mira closed meanwhile gave them back itself (ReleaseAsync), in order still.
        await qb.OrderAsync(torrent.Hash, on: false, ct);
        if (there.Progress >= 1 && layout.Any(x => x.Priority != 0 && x.Progress < 1)) return;
        if (torrent.Raised.Count > 0 || torrent.More) again?.Invoke(torrent.Hash);
        torrent.Forget();
    }

    /// <summary>
    /// A download qBittorrent has already, asked for again with <paramref name="files"/> (null: all of it), its link pasted a
    /// second time: the ones left out of it download too, beside those chosen before. An episode of it being watched stays
    /// first, they wait for it (<see cref="LiveTorrent.Held"/>); otherwise at once, started again when it was stopped. Placed
    /// in the library already, it is sorted again once they are there.
    /// </summary>
    public async Task WantAsync(QBittorrentClient qb, string hash, IReadOnlyCollection<int>? files, CancellationToken ct)
    {
        var wanted = (await qb.LayoutAsync(hash, ct)).Where(x => files is null || files.Contains(x.Index)).ToList();
        LiveTorrent torrent; bool coming;
        lock (_gate)
        {
            var kept = _torrents.FirstOrDefault(x => x.Hash == hash);
            // TorLink had all of it: whichever copy goes on, nothing of it is left out.
            if (kept?.Waiting == true) return;
            var more = wanted.Where(x => x.Priority == 0 && kept?.Held.ContainsKey(x.Index) != true).Select(x => x.Index).ToList();
            var raised = wanted.Where(x => kept?.Raised.Contains(x.Index) == true).Select(x => x.Index).ToList();
            // Asked for to be kept: whoever watches it and gives up never removes it now, nor pauses it.
            if (kept is not null) (kept.Ours, kept.Whole, kept.Resumed) = (false, true, false);
            if (more.Count == 0 && raised.Count == 0) { ledger?.Save(_torrents); return; }
            torrent = kept ?? new LiveTorrent { Hash = hash, Whole = true };
            if (kept is null) _torrents.Add(torrent);
            foreach (var index in more) torrent.Held[index] = 1;
            torrent.Raised.RemoveAll(raised.Contains);
            torrent.More = true;
            coming = _sessions.Any(x => x.Torrent == torrent && Coming(x));
        }
        // Written before qBittorrent is told: never forgotten if Mira closes now.
        Save();
        if (coming) return;
        var stopped = await qb.TorrentAsync(hash, ct) is { } there && QBittorrentDownloads.Status(there.State) == "paused";
        await PutBackAsync(qb, torrent, ct);
        if (stopped) await qb.ControlAsync(hash, "resume", ct);
    }

    /// <summary>
    /// Mira closes on the PC of Jellyfin: the downloads it paused to make way (<paramref name="paused"/>) go on, and so do the
    /// episodes that waited (<see cref="ReleaseAsync"/>). False when qBittorrent didn't answer for all of it within
    /// <paramref name="limit"/>: done at the next start. Waited for, never blocked on: its answers come back to the window's thread.
    /// </summary>
    public static async Task<bool> CloseAsync(QBittorrentClient qb, IReadOnlyCollection<string> paused, LiveAgent? agent, TimeSpan limit)
    {
        using var over = new CancellationTokenSource(limit);
        try
        {
            await Task.WhenAll([.. paused.Select(hash => qb.ControlAsync(hash, "resume", over.Token)), agent?.ReleaseAsync(qb, over.Token) ?? Task.CompletedTask]);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or QBittorrentException or IOException or OperationCanceledException) { return false; }
    }

    /// <summary>
    /// Mira closes on the PC of Jellyfin: the episodes that waited download again without it (qBittorrent may go on). What is
    /// written stays: checked at the next start.
    /// </summary>
    public async Task ReleaseAsync(QBittorrentClient qb, CancellationToken ct)
    {
        List<(string Hash, List<KeyValuePair<int, int>> Held)> held;
        lock (_gate) held = _torrents.Where(x => x.Held.Count > 0).Select(x => (x.Hash, x.Held.ToList())).ToList();
        foreach (var (hash, files) in held)
            foreach (var same in files.GroupBy(x => x.Value)) await qb.WantAgainAsync(hash, same.Select(x => x.Key).ToList(), same.Key, ct);
    }

    private async Task UpdateAsync(QBittorrentClient qb, Session session, DateTimeOffset now, CancellationToken ct)
    {
        if (session.Phase is LivePhase.Failed || session.Torrent is not { } download) { session.Refresh(); return; }
        var hash = download.Hash;
        if (await qb.TorrentAsync(hash, ct) is not { } torrent)
        {
            // Just added: qBittorrent lists a link a moment after taking it. Taken for a cancel, TorLink took its copy up
            // again and both downloaded the film (2026-12-21): waited for, then the next release when it never comes.
            if (!session.Seen && now - session.Started < WatchNow.Connect) session.Refresh();
            else if (!session.Seen) await NextOrFailAsync(qb, session, now, ct);
            else
            {
                await LeaveAsync(qb, session, keep: false, ct, gone: true);
                session.Fail(LiveFailure.Refused, L("Le téléchargement a été retiré de qBittorrent.", "The download was removed from qBittorrent."));
            }
            return;
        }
        session.Seen = true;
        session.Peers = torrent.Peers;
        var focused = session.PieceSize > 0;
        // Stopped just as it was asked (finished until then, or paused a moment before): qBittorrent says so a moment later,
        // and nobody would ever send it. Paused again if given up before it played, unless it was finished.
        if (!session.Played && QBittorrentDownloads.Status(torrent.State) == "paused" && torrent.Progress < 1)
        {
            await qb.ControlAsync(hash, "resume", ct);
            if (download.Raised.Count == 0) { download.Resumed = true; Save(); }
        }
        if (session.PieceSize <= 0)
        {
            var layout = await qb.LayoutAsync(hash, ct);
            var pieceSize = layout.Count > 0 ? await qb.PieceSizeAsync(hash, ct) : 0;
            if (layout.Count == 0 || pieceSize <= 0)
            {
                // No metadata: nobody answers for this release.
                if (now - session.Started >= WatchNow.Connect) await NextOrFailAsync(qb, session, now, ct);
                else session.Refresh();
                return;
            }
            var chosen = WatchNow.FileOf(layout.Select(x => new LinkFile(x.Index, x.Path, x.Size)).ToList(), session.Work.Season, session.Work.Episode, torrent.Name);
            if (chosen is not { } index || layout.FirstOrDefault(x => x.Index == index) is not { } file)
            {
                await LeaveAsync(qb, session, keep: false, ct);
                if (session.Source + 1 < session.Work.Releases.Count) await StartAsync(qb, session, session.Source + 1, now, ct);
                else session.Fail(LiveFailure.NoVideo, null);
                return;
            }
            // Where the file starts: the files before it, or its first piece when the torrent pads files to pieces (v2, hybrid).
            var offset = layout.Where(x => x.Index < index).Sum(x => x.Size);
            if (file.FirstPiece >= 0 && offset / pieceSize != file.FirstPiece) offset = file.FirstPiece * pieceSize;
            session.File = file;
            await FocusAsync(qb, download, layout, ct);
            session.Offset = offset;
            session.PieceSize = pieceSize;
            session.Path = System.IO.Path.GetFullPath(System.IO.Path.Combine(torrent.SavePath, file.Path.Replace('/', System.IO.Path.DirectorySeparatorChar)));
            // What is still to come: a torrent already on this PC may have most of the file (GPT-L07).
            var missing = Math.Max(0, file.Size - LivePieces.Of(await qb.PieceStatesAsync(hash, ct), pieceSize, offset, file.Size).Bytes);
            if (_free(torrent.SavePath) is { } free && free < missing)
            {
                await LeaveAsync(qb, session, keep: false, ct);
                session.Fail(LiveFailure.NoRoom, L($"Il faut {Size(missing)}, {Size(free)} sont libres.", $"It needs {Size(missing)}, {Size(free)} is free."));
                return;
            }
        }

        var states = await qb.PieceStatesAsync(hash, ct);
        var pieces = LivePieces.Of(states, session.PieceSize, session.Offset, session.File!.Size);
        session.Pieces = pieces;
        var bytes = pieces.Bytes;
        if (bytes > session.LastBytes) (session.LastBytes, session.LastGrowth) = (bytes, now);
        session.Sample(now, bytes, torrent.Speed);
        if (pieces.Whole) { Played(session, download, now); session.Phase = LivePhase.Done; session.Refresh(); return; }

        // Its end first, as its start (a player reads it before anything): lost when the other episodes were put aside, and it
        // stayed at 99 % until all of it was there (seen on a real PC, 2026-12-21). At the next step, once qBittorrent wrote
        // the files' priorities; again while the start goes on without it.
        if (!session.Played && focused && (download.EndsLost || WatchNow.EndForgotten(pieces) && now - download.EndsAsked >= TimeSpan.FromSeconds(10)))
        {
            await qb.OrderAgainAsync(hash, ct);
            (download.EndsLost, download.EndsAsked) = (false, now);
        }

        var release = session.Work.Releases[session.Source];
        // What it lasts, and what a player reads at its end (more than its last piece, sometimes): the file itself knows best.
        if (!session.Played && session.Path is { } path)
        {
            if (pieces.Available(0) > 0) session.Length ??= LiveIndex.LengthOf(path, pieces);
            if (WatchNow.Ended(pieces)) session.Index ??= LiveIndex.StartOf(path, pieces);
        }
        var runtime = session.Length ?? WatchNow.Runtime(ReleaseRanking.Parse(release.Name), null, session.Work.Runtime);
        var verdict = WatchNow.Judge(pieces, session.Speed, runtime, session.Index);
        // Before it plays, what another of its episodes gets counts too: in the torrent's order, this one's turn comes after.
        DateTimeOffset growth;
        lock (_gate) growth = session.Played ? session.LastGrowth : _sessions.Where(x => x.Torrent == download).Max(x => x.LastGrowth);
        var silent = now - growth >= WatchNow.Stall && now - session.Started >= WatchNow.Connect;
        if (silent && !session.Played)
        {
            // Never started and nobody sends: the next release, on its own.
            await NextOrFailAsync(qb, session, now, ct);
            return;
        }
        if (verdict.Phase == LivePhase.Ready) Played(session, download, now);
        session.Phase = silent ? LivePhase.Stalled : session.Played ? LivePhase.Ready : verdict.Phase;
        // Slower, it takes more before it can start: said by the time left, never by going back.
        session.Percent = session.Played ? 100 : Math.Max(session.Percent, verdict.Percent);
        session.Eta = verdict.Eta;
        session.Refresh();
    }

    /// <summary>One of its episodes plays, or is all there: qBittorrent's copy is the one that goes on.</summary>
    private static void Played(Session session, LiveTorrent torrent, DateTimeOffset now)
    {
        session.Played = true;
        session.ReadyAt ??= now;
        torrent.Resumed = false;
        if (torrent.Waiting) torrent.Fate = true;
    }

    private async Task NextOrFailAsync(QBittorrentClient qb, Session session, DateTimeOffset now, CancellationToken ct)
    {
        await LeaveAsync(qb, session, keep: false, ct);
        if (session.Source + 1 < session.Work.Releases.Count) await StartAsync(qb, session, session.Source + 1, now, ct);
        else session.Fail(LiveFailure.Nobody, null);
    }

    private static string Size(long bytes) => bytes >= 1L << 30 ? Number(bytes / (double)(1L << 30), "0.0") + L(" Go", " GB") : Number(bytes / (double)(1L << 20), "0") + L(" Mo", " MB");

    private static long? Free(string folder)
    {
        try { return new DriveInfo(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(folder))!).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    private sealed class Session(LiveWork work, DateTimeOffset created)
    {
        public LiveWork Work { get; } = work;
        public DateTimeOffset Created { get; } = created;
        public int Source { get; private set; }
        /// <summary>The download it reads: null once it left it.</summary>
        public LiveTorrent? Torrent { get; set; }
        public string? Hash => Torrent?.Hash;
        /// <summary>qBittorrent listed it once: gone after that = removed, not just not listed yet.</summary>
        public bool Seen { get; set; }
        public LivePhase Phase { get; set; } = LivePhase.Connecting;
        public DateTimeOffset Started { get; private set; }
        public DateTimeOffset LastGrowth { get; set; }
        public long LastBytes { get; set; }
        public bool Played { get; set; }
        /// <summary>When it could be played for the first time.</summary>
        public DateTimeOffset? ReadyAt { get; set; }
        public TorrentLayout? File { get; set; }
        public long Offset { get; set; }
        public long PieceSize { get; set; }
        public string? Path { get; set; }
        public LivePieces? Pieces { get; set; }
        /// <summary>Where what a player reads at the end of the file starts (<see cref="LiveIndex.Start"/>).</summary>
        public long? Index { get; set; }
        /// <summary>What it lasts, as the file says (<see cref="LiveIndex.Length"/>).</summary>
        public TimeSpan? Length { get; set; }
        public int Peers { get; set; }
        public int Percent { get; set; }
        public TimeSpan? Eta { get; set; }
        public double Speed { get; private set; }
        public LiveFailure? Failure { get; private set; }
        public string? Error { get; private set; }
        public LiveState? State { get; private set; }
        private readonly Queue<(DateTimeOffset At, long Bytes)> _samples = new();

        public void Reset(int source, DateTimeOffset now)
        {
            (Source, Started, LastGrowth, LastBytes, Played, ReadyAt, Seen) = (source, now, now, 0, false, null, false);
            (File, Offset, PieceSize, Path, Pieces, Index, Length, Percent, Eta, Speed, Peers) = (null, 0, 0, null, null, null, null, 0, null, 0, 0);
            _samples.Clear();
            Refresh();
        }

        /// <summary>The speed over the last 10 s of pieces that arrived (qBittorrent's own while there are too few).</summary>
        public void Sample(DateTimeOffset now, long bytes, long reported)
        {
            _samples.Enqueue((now, bytes));
            while (_samples.Count > 1 && now - _samples.Peek().At > TimeSpan.FromSeconds(10)) _samples.Dequeue();
            var first = _samples.Peek();
            var seconds = (now - first.At).TotalSeconds;
            Speed = seconds >= 3 ? Math.Max(0, (bytes - first.Bytes) / seconds) : reported;
        }

        public void Fail(LiveFailure failure, string? error) { (Phase, Failure, Error, Torrent) = (LivePhase.Failed, failure, error, null); Refresh(); }

        public void Refresh()
        {
            var release = Source < Work.Releases.Count ? Work.Releases[Source] : Work.Releases[^1];
            var quality = ReleaseRanking.QualityLine(ReleaseRanking.Parse(release.Name));
            State = new LiveState(Work.Id, Phase, Phase == LivePhase.Done ? 100 : Percent, Eta is { } e ? (long)e.TotalSeconds : null, (long)Speed, Peers,
                File?.Size ?? release.Size, Pieces?.Bytes ?? 0, release.Name, quality.Length > 0 ? quality : null, Math.Min(Source, Work.Releases.Count - 1) + 1,
                Work.Releases.Count, Error, Failure, Next: Source + 1 < Work.Releases.Count ? Source + 2 : null);
        }

        public LiveReport Report() => new(State!, Phase is LivePhase.Failed ? null : Path, PieceSize, Offset, Phase is LivePhase.Failed ? null : Pieces?.Bits());
    }
}
