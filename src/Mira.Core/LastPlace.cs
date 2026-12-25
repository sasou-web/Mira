using System.Globalization;

namespace Mira.Core;

/// <summary>
/// Where titles were left, asked of Jellyfin again before one starts: a page drawn earlier (a title page left open all
/// evening, « Sur ce PC » made of the copies' own details) still said the minute this device knew, played from there, then
/// sent it to Jellyfin over the place reached on the iPhone meanwhile (B1-5, B1-6, 2026-12-25).
/// </summary>
public static class LastPlace
{
    /// <summary>How long a start waits for the answer; past it, the place already known serves.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(1.5);
    /// <summary>How long a page already drawn from this device's places waits for it: nobody waits behind it, and a Jellyfin just started answers its first question late.</summary>
    public static readonly TimeSpan PagePatience = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Puts Jellyfin's place on these titles, or this device's when it is the more recent
    /// (<see cref="LibraryStore.ApplyLocalProgress"/>); true when what they show changed. Never throws for the network: a
    /// title Jellyfin did not answer for keeps the place known here. An answer after <paramref name="patience"/> is dropped.
    /// </summary>
    /// <param name="client">Null where Jellyfin is known not to answer: this device's places alone.</param>
    /// <param name="kept">Titles kept on this device, whose details date from when they were kept: every place this device
    /// still has counts for those Jellyfin did not answer for.</param>
    public static async Task<bool> AskAsync(JellyfinClient? client, LibraryStore? store, IReadOnlyList<MediaItem> items, bool kept, TimeSpan? patience = null, CancellationToken ct = default)
    {
        if (items.Count == 0) return false;
        Dictionary<string, UserData> said = [];
        if (client is not null)
        {
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct); wait.CancelAfter(patience ?? Patience);
            // Waited apart too: a request that does not hear its cancellation must not hold the start.
            try { said = await client.PlacesAsync(items.Select(x => x.Id), wait.Token).WaitAsync(wait.Token); }
            catch (Exception ex) when (ExpectedErrors.Are(ex) || ex is ObjectDisposedException) { }
        }
        // Made aside, then put on the titles in one go: a page may be reading them meanwhile.
        var read = items.Select(x => x with { UserData = (said.GetValueOrDefault(x.Id) ?? x.UserData) with { } }).ToList();
        if (store is not null)
            await Task.Run(() =>
            {
                try { store.ApplyLocalProgress(read.Where(x => said.ContainsKey(x.Id))); store.ApplyLocalProgress(read.Where(x => !said.ContainsKey(x.Id)), kept); }
                catch (Exception ex) when (ExpectedErrors.Are(ex)) { }
            }, CancellationToken.None);
        var changed = Marks(read) != Marks(items);
        for (var i = 0; i < items.Count; i++) items[i].UserData = read[i].UserData;
        return changed;
    }

    /// <summary>
    /// What a page shows of these titles: which ones, their names, where they were left, watched, favourite. The same after
    /// Jellyfin says something changed: the open page is left as it is.
    /// </summary>
    public static string Marks(IEnumerable<MediaItem> items) => string.Join('\n', items.Select(x => string.Create(CultureInfo.InvariantCulture,
        $"{x.Id}|{x.Name}|{x.ParentIndexNumber}|{x.IndexNumber}|{x.UserData.PlaybackPositionTicks}|{x.UserData.Played}|{x.UserData.IsFavorite}|{x.UserData.UnplayedItemCount}")));
}
