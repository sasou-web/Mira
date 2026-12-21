namespace Mira.Core.TorLink;

/// <summary>
/// « Watch now » on the PC of Jellyfin (<see cref="WatchNow"/>): Mira's side, beside its qBittorrent. Each step it reports
/// to the extension (/Mira/live/agent) what each « Watch now » has, takes the new ones and the orders, then reads
/// qBittorrent again: the file to play in the torrent, which of its pieces have arrived, how fast, whether the film can
/// start. A release that never connects (<see cref="WatchNow.Connect"/>) or stops sending before the film started
/// (<see cref="WatchNow.Stall"/>) gives way to the next on its own, removed with its files; once playing, a stall is said
/// (<see cref="LivePhase.Stalled"/>) and the app offers the next one. Finished, the download is a plain one of Mira's
/// category: sorted into the library like any other. Never touches a download it didn't add, except putting it in order.
/// <paramref name="adding"/>: told of each release before it is added (its work and its hash), so that it is sorted as
/// « Get » sorts it (an episode into its series' folder, the rest by where it was found).
/// <paramref name="handover"/>: a download already under way that someone wants to watch (<see cref="LiveWork.Download"/>):
/// the PC's other downloader (TorLink, which can't say which pieces it has) pauses it and gives its magnet link; null when
/// it doesn't have it. <paramref name="handedBack"/>: once qBittorrent's copy plays, is let go after playing, or is all
/// there, true (the other downloader's copy is deleted, qBittorrent's goes on to the library); when it fails or is
/// cancelled before, false (the other downloader takes it up again, as if nothing happened).
/// </summary>
public sealed class LiveAgent(Func<CancellationToken, Task<QBittorrentClient?>> qbittorrent, Func<LiveAgentReport, CancellationToken, Task<LiveAgentWork?>> exchange,
    Func<string?> savePath, Func<DateTimeOffset>? clock = null, Func<string, long?>? freeSpace = null, Func<LiveWork, string, CancellationToken, Task>? adding = null,
    Func<string, CancellationToken, Task<LiveHandover?>>? handover = null, Func<string, bool, CancellationToken, Task>? handedBack = null)
{
    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly Func<string, long?> _free = freeSpace ?? Free;
    private readonly List<Session> _sessions = [];
    /// <summary>Let go while TorLink didn't answer about it: asked again at each step until it does.</summary>
    private readonly List<Session> _unsettled = [];
    private readonly object _gate = new();

    /// <summary>A « Watch now » still coming: the PC's other downloads make way for it (no slowing of qBittorrent for playback).</summary>
    public bool Busy { get { lock (_gate) return _sessions.Any(x => x.Phase is not (LivePhase.Done or LivePhase.Failed)); } }

    /// <summary>The downloads of a « Watch now » still coming.</summary>
    public IReadOnlyList<string> Hashes { get { lock (_gate) return _sessions.Where(x => x.Phase is not (LivePhase.Done or LivePhase.Failed) && x.Hash is not null).Select(x => x.Hash!).ToList(); } }

    /// <summary>A download handed over from TorLink whose fate isn't known yet: TorLink keeps it paused meanwhile.</summary>
    public bool Handing { get { lock (_gate) return _sessions.Concat(_unsettled).Any(x => x.Paused && !x.Settled); } }

    /// <summary>What each « Watch now » has now, as the next step reports it.</summary>
    public IReadOnlyList<LiveReport> Reports { get { lock (_gate) return _sessions.Where(x => x.State is not null).Select(x => x.Report()).ToList(); } }

    /// <summary>One exchange and one reading of qBittorrent: the seconds until the next step.</summary>
    public async Task<int> StepAsync(CancellationToken ct)
    {
        List<Session> unsettled;
        lock (_gate) unsettled = [.. _unsettled];
        foreach (var session in unsettled)
        {
            await SettleAsync(session, ct);
            if (session.Settled) lock (_gate) _unsettled.Remove(session);
        }
        var reports = Reports.ToList();
        LiveAgentWork? work;
        try { work = await exchange(new LiveAgentReport(reports, handover is not null), ct); }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested) { return 5; }
        if (work is null) return 30;

        var now = _now();
        bool any;
        lock (_gate) any = _sessions.Count > 0;
        if (!any && work.Starts is not { Count: > 0 }) return Math.Clamp(work.Next, 1, 30);
        // qBittorrent only when there is something to do with it (started by the app when needed).
        QBittorrentClient? qb;
        try { qb = await qbittorrent(ct); }
        catch (Exception e) when (e is HttpRequestException or QBittorrentException or IOException or TaskCanceledException && !ct.IsCancellationRequested) { qb = null; }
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
            await SettleAsync(session, ct);
        }
        foreach (var control in work.Controls ?? [])
            if (Find(control.Id) is { } session) { await OrderAsync(qb, session, control.Action, now, ct); await SettleAsync(session, ct); }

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
            catch (Exception e) when (e is HttpRequestException or QBittorrentException or IOException or TaskCanceledException && !ct.IsCancellationRequested) { }
            await SettleAsync(session, ct);
        }
        return Math.Clamp(work.Next, 1, 30);
    }

    private Session? Find(string id) { lock (_gate) return _sessions.FirstOrDefault(x => x.Work.Id == id); }

    private async Task StartAsync(QBittorrentClient qb, Session session, int source, DateTimeOffset now, CancellationToken ct)
    {
        session.Reset(source, now);
        if (source >= session.Work.Releases.Count) { session.Fail(LiveFailure.Nobody, null); return; }
        var release = session.Work.Releases[source];
        if (RemoteDownloads.InfoHash(release.Magnet) is not { } hash) { await StartAsync(qb, session, source + 1, now, ct); return; }
        var magnet = release.Magnet;
        if (session.Work.Download == hash && handover is not null && !session.Handed)
        {
            // Watched while TorLink downloads it: TorLink waits, qBittorrent takes it in order (TorLink's copy goes once it plays).
            session.Handed = true;
            LiveHandover? handed = null;
            try { handed = await handover(hash, ct); }
            catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested) { }
            session.Paused = handed?.Paused == true;
            if (handed?.Magnet is { } known && RemoteDownloads.InfoHash(known) == hash && !magnet.Contains("&tr=", StringComparison.OrdinalIgnoreCase)) magnet = known;
        }
        session.Hash = hash;
        session.Phase = LivePhase.Connecting;
        if (await qb.TorrentAsync(hash, ct) is { } there)
        {
            // Already on this PC (downloading, or there before): watched from there, never removed by « Watch now ».
            (session.Ours, session.Seen) = (false, true);
            // Paused (by hand, or a pasted link read and stopped): started, or nobody would ever send it. Paused again if
            // given up before it played.
            if (QBittorrentDownloads.Status(there.State) == "paused" && there.Progress < 1) { await qb.ControlAsync(hash, "resume", ct); session.Resumed = true; }
            await qb.OrderAsync(hash, on: true, ct);
            return;
        }
        if (savePath() is not { Length: > 0 } folder) { session.Fail(LiveFailure.Refused, L("Le dossier de téléchargement de qBittorrent est introuvable.", "qBittorrent’s download folder can’t be found.")); return; }
        if (adding is not null) await adding(session.Work, hash, ct);
        session.Ours = await qb.AddAsync(magnet, null, folder, ct, live: true);
        if (!session.Ours) await StartAsync(qb, session, source + 1, now, ct);
        else await qb.OrderAsync(hash, on: true, ct);
    }

    /// <summary>
    /// The current release given up: removed with its files when « Watch now » added it; otherwise back to a plain
    /// download, paused again when it was paused before and never played.
    /// </summary>
    private static async Task DropAsync(QBittorrentClient qb, Session session, CancellationToken ct)
    {
        if (session.Hash is not { } hash) return;
        if (session.Ours) await qb.ControlAsync(hash, "delete", ct);
        else
        {
            await qb.OrderAsync(hash, on: false, ct);
            if (session.Resumed && !session.Played) await qb.ControlAsync(hash, "pause", ct);
        }
        session.Hash = null;
    }

    private async Task OrderAsync(QBittorrentClient qb, Session session, string action, DateTimeOffset now, CancellationToken ct)
    {
        switch (action)
        {
            case "next" when session.Phase is not (LivePhase.Done or LivePhase.Failed):
                await DropAsync(qb, session, ct);
                await StartAsync(qb, session, session.Source + 1, now, ct);
                break;
            case "stop" when session.Phase is not LivePhase.Failed:
                await DropAsync(qb, session, ct);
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
        // A download TorLink had, let go before it ever played: TorLink takes it up again, qBittorrent's copy goes.
        if (session.Paused && !session.Settled && !session.Played && session.Phase is not LivePhase.Done)
        {
            try { await DropAsync(qb, session, ct); }
            catch (Exception e) when (e is HttpRequestException or QBittorrentException or IOException or TaskCanceledException && !ct.IsCancellationRequested) { }
            session.Fail(LiveFailure.Cancelled, null);
            await SettleAsync(session, ct);
            return;
        }
        await SettleAsync(session, ct);
        if (session.Hash is not { } hash || session.Phase is LivePhase.Done or LivePhase.Failed) return;
        try { await qb.OrderAsync(hash, on: false, ct); }
        catch (Exception e) when (e is HttpRequestException or QBittorrentException or IOException or TaskCanceledException && !ct.IsCancellationRequested) { }
    }

    /// <summary>
    /// A download handed over from TorLink, once its fate is known: qBittorrent's copy played or is all there (TorLink's is
    /// deleted), or it failed or was cancelled first (TorLink takes it up again). Once, and tried again at the next step when
    /// TorLink didn't answer.
    /// </summary>
    private async Task SettleAsync(Session session, CancellationToken ct)
    {
        if (!session.Paused || session.Settled || handedBack is null || session.Work.Download is not { } download) return;
        bool keep;
        if (session.Played || session.Phase is LivePhase.Done) keep = true;
        else if (session.Phase is LivePhase.Failed) keep = false;
        else
        {
            bool gone;
            lock (_gate) gone = !_sessions.Contains(session);
            // Let go while it still arrives (closed after playing): qBittorrent's copy goes on to the library.
            if (!gone) return;
            keep = true;
        }
        try { await handedBack(download, keep, ct); session.Settled = true; }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            lock (_gate) if (!_sessions.Contains(session) && !_unsettled.Contains(session)) _unsettled.Add(session);
        }
    }

    private async Task UpdateAsync(QBittorrentClient qb, Session session, DateTimeOffset now, CancellationToken ct)
    {
        if (session.Phase is LivePhase.Failed || session.Hash is not { } hash) { session.Refresh(); return; }
        if (await qb.TorrentAsync(hash, ct) is not { } torrent)
        {
            // Just added: qBittorrent lists a link a moment after taking it. Taken for a cancel, TorLink took its copy up
            // again and both downloaded the film (2026-12-21): waited for, then the next release when it never comes.
            if (!session.Seen && now - session.Started < WatchNow.Connect) session.Refresh();
            else if (!session.Seen) await NextOrFailAsync(qb, session, now, ct);
            else session.Fail(LiveFailure.Refused, L("Le téléchargement a été retiré de qBittorrent.", "The download was removed from qBittorrent."));
            return;
        }
        session.Seen = true;
        session.Peers = torrent.Peers;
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
            var chosen = WatchNow.FileOf(layout.Select(x => new LinkFile(x.Index, x.Path, x.Size)).ToList(), session.Work.Season, session.Work.Episode);
            if (chosen is not { } index || layout.FirstOrDefault(x => x.Index == index) is not { } file)
            {
                await DropAsync(qb, session, ct);
                if (session.Source + 1 < session.Work.Releases.Count) await StartAsync(qb, session, session.Source + 1, now, ct);
                else session.Fail(LiveFailure.NoVideo, null);
                return;
            }
            // The other videos of a pack are never downloaded; subtitles and small files stay.
            if (session.Ours)
            {
                var others = layout.Where(x => x.Index != index && x.Priority != 0 && x.Size > 50L << 20).Select(x => x.Index).ToList();
                if (others.Count > 0) await qb.SkipAsync(hash, others, ct);
            }
            // Where the file starts: the files before it, or its first piece when the torrent pads files to pieces (v2, hybrid).
            var offset = layout.Where(x => x.Index < index).Sum(x => x.Size);
            if (file.FirstPiece >= 0 && offset / pieceSize != file.FirstPiece) offset = file.FirstPiece * pieceSize;
            session.File = file;
            session.Offset = offset;
            session.PieceSize = pieceSize;
            session.Path = System.IO.Path.GetFullPath(System.IO.Path.Combine(torrent.SavePath, file.Path.Replace('/', System.IO.Path.DirectorySeparatorChar)));
            // What is still to come: a torrent already on this PC may have most of the file (GPT-L07).
            var missing = file.Size;
            if (!session.Ours) missing = Math.Max(0, file.Size - LivePieces.Of(await qb.PieceStatesAsync(hash, ct), pieceSize, offset, file.Size).Bytes);
            if (_free(torrent.SavePath) is { } free && free < missing)
            {
                await DropAsync(qb, session, ct);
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
        if (pieces.Whole) { session.Phase = LivePhase.Done; session.Refresh(); return; }

        var release = session.Work.Releases[session.Source];
        var runtime = WatchNow.Runtime(ReleaseRanking.Parse(release.Name), null, session.Work.Runtime);
        var verdict = WatchNow.Judge(pieces, session.Speed, runtime);
        var silent = now - session.LastGrowth >= WatchNow.Stall && now - session.Started >= WatchNow.Connect;
        if (silent && !session.Played)
        {
            // Never started and nobody sends: the next release, on its own.
            await NextOrFailAsync(qb, session, now, ct);
            return;
        }
        if (verdict.Phase == LivePhase.Ready) session.Played = true;
        session.Phase = silent ? LivePhase.Stalled : session.Played ? LivePhase.Ready : verdict.Phase;
        session.Percent = session.Played ? 100 : verdict.Percent;
        session.Eta = verdict.Eta;
        session.Refresh();
    }

    private async Task NextOrFailAsync(QBittorrentClient qb, Session session, DateTimeOffset now, CancellationToken ct)
    {
        await DropAsync(qb, session, ct);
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
        public string? Hash { get; set; }
        public bool Ours { get; set; }
        /// <summary>qBittorrent listed it once: gone after that = removed, not just not listed yet.</summary>
        public bool Seen { get; set; }
        /// <summary>Already on this PC and paused: started for watching (<see cref="DropAsync"/> pauses it again).</summary>
        public bool Resumed { get; set; }
        /// <summary>Handed over: asked of the other downloader once; <see cref="Paused"/> when it had it and waits; <see cref="Settled"/> once told what became of it.</summary>
        public bool Handed { get; set; }
        public bool Paused { get; set; }
        public bool Settled { get; set; }
        public LivePhase Phase { get; set; } = LivePhase.Connecting;
        public DateTimeOffset Started { get; private set; }
        public DateTimeOffset LastGrowth { get; set; }
        public long LastBytes { get; set; }
        public bool Played { get; set; }
        public TorrentLayout? File { get; set; }
        public long Offset { get; set; }
        public long PieceSize { get; set; }
        public string? Path { get; set; }
        public LivePieces? Pieces { get; set; }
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
            (Source, Started, LastGrowth, LastBytes, Played, Seen, Resumed) = (source, now, now, 0, false, false, false);
            (File, Offset, PieceSize, Path, Pieces, Percent, Eta, Speed, Peers) = (null, 0, 0, null, null, 0, null, 0, 0);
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

        public void Fail(LiveFailure failure, string? error) { (Phase, Failure, Error, Hash) = (LivePhase.Failed, failure, error, null); Refresh(); }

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
