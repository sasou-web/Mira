namespace Mira.Core.TorLink;

/// <summary>
/// How far the qBittorrent of Jellyfin's PC is in checking a download that came whole (<see cref="RemoteLines.Checking"/>).
/// It counts a block as received before it reads its piece back and hashes it: a fast line and a slow USB disk leave an
/// hour of it at 100 % (Dell, 2026-12-24: 136 GB received at 61 MB/s, read back at 25). The share comes from the pieces it
/// says it has, the time left from how fast they came to be since the first looks.
/// </summary>
public sealed class PieceCheck
{
    /// <summary>The pace is taken over the last five minutes: pieces are done in bursts, two downloads checked at once.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    /// <summary>No time left said before this long: a first burst says nothing of the pace.</summary>
    public static readonly TimeSpan Least = TimeSpan.FromSeconds(45);

    private readonly Dictionary<string, List<(DateTimeOffset At, int Left)>> _seen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The pieces checked among those of the files wanted (priority above 0: the others never come). qBittorrent gives no
    /// state at all until its first piece is done: none, then, when the files say how many there are. Null when nothing does.
    /// </summary>
    public static (int Done, int Wanted)? Count(IReadOnlyList<int> states, IReadOnlyList<TorrentLayout> files)
    {
        var known = files.Where(x => x.FirstPiece >= 0 && x.LastPiece >= x.FirstPiece).ToList();
        if (known.Count == 0) return states.Count == 0 ? null : (states.Count(x => x == 2), states.Count);
        // Two files share the piece one ends and the other starts in: counted once.
        var (done, wanted, next) = (0, 0, 0);
        foreach (var file in known.Where(x => x.Priority > 0).OrderBy(x => x.FirstPiece))
            for (var piece = Math.Max(next, file.FirstPiece); piece <= file.LastPiece; piece++)
            {
                next = piece + 1; wanted++;
                if (piece < states.Count && states[piece] == 2) done++;
            }
        return wanted == 0 ? null : (done, wanted);
    }

    /// <summary>What a look at <paramref name="now"/> adds to the ones before: the percent checked, and the seconds left once the pace is known.</summary>
    public (int Percent, long? Eta) Note(string id, int done, int wanted, DateTimeOffset now)
    {
        var left = Math.Max(0, wanted - done);
        if (!_seen.TryGetValue(id, out var looks)) _seen[id] = looks = [];
        // Checked again from the start, or a piece refused and asked for again: the pace of before says nothing. Nor do the
        // hours the PC slept: counted as work, they made « 30 days left » of an hour and a half (looks come within a minute).
        if (looks.Count > 0 && (left > looks[^1].Left || now - looks[^1].At >= Window)) looks.Clear();
        looks.Add((now, left));
        while (looks.Count > 2 && now - looks[1].At >= Window) looks.RemoveAt(0);
        var (since, before) = (now - looks[0].At, looks[0].Left - left);
        long? eta = since >= Least && before > 0 && left > 0 ? (long)Math.Clamp(Math.Ceiling(left * since.TotalSeconds / before), 1, RemoteDownloads.MaxEta) : null;
        return (wanted <= 0 ? 0 : (int)Math.Clamp(100L * done / wanted, 0, 100), eta);
    }

    /// <summary>
    /// <paramref name="downloads"/>, those being checked with how far it is; the others, and one qBittorrent says nothing of,
    /// as they were (« Checking… » alone).
    /// </summary>
    public async Task<List<RelayDownload>> AddAsync(QBittorrentClient client, List<RelayDownload> downloads, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var id in _seen.Keys.Where(id => !downloads.Any(x => RemoteLines.Checking(x) && string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase))).ToList()) _seen.Remove(id);
        var shown = new List<RelayDownload>(downloads.Count);
        foreach (var download in downloads)
        {
            var said = download;
            if (RemoteLines.Checking(download))
            {
                try
                {
                    if (Count(await client.PieceStatesAsync(download.Id, ct), await client.LayoutAsync(download.Id, ct)) is var (done, wanted))
                    {
                        var (percent, eta) = Note(download.Id, done, wanted, now);
                        said = download with { Checked = percent, Eta = eta };
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or QBittorrentException || ex is OperationCanceledException && !ct.IsCancellationRequested) { }
            }
            shown.Add(said);
        }
        return shown;
    }
}
