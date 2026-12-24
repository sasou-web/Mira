using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;

namespace Mira.Jellyfin;

/// <summary>
/// The title a guest's group plays, as SyncPlay holds it on this server: what the gateway lets a guest's session reach
/// (<see cref="GuestRoutes.Access.Title"/>). Jellyfin's API gives no group's queue, so it is read where SyncPlay keeps
/// it: the group of the guest's session (<see cref="SyncPlayGroups"/>), then that group's queue through Jellyfin's own
/// IGroupStateContext, under the group's lock as Jellyfin takes it. Anything not found there is refused: a guest who
/// reaches no title rather than every one.
/// </summary>
public sealed class PartyTitles
{
    private readonly SyncPlayGroups _groups;
    private readonly ILibraryManager _library;

    public PartyTitles(SyncPlayGroups groups, ILibraryManager library)
    {
        _groups = groups;
        _library = library;
    }

    /// <summary>Whether every title a request names belongs to what the group of this guest (account, device) plays.</summary>
    public bool Allows(string userId, string device, IReadOnlyList<Guid> named)
    {
        if (named.Count == 0 || !Guid.TryParse(userId, out var user))
        {
            return false;
        }

        var queue = Queue(user, device);
        if (queue.Count == 0)
        {
            return false;
        }

        var series = queue.Select(SeriesOf).OfType<Guid>().ToHashSet();
        return GuestRoutes.InParty(named, queue, series, SeriesOf);
    }

    /// <summary>The series of an episode or a season; null for anything else (a film, a series itself, nothing).</summary>
    private Guid? SeriesOf(Guid id)
    {
        try
        {
            return _library.GetItemById(id) switch
            {
                Episode episode when !episode.SeriesId.Equals(Guid.Empty) => episode.SeriesId,
                Season season when !season.SeriesId.Equals(Guid.Empty) => season.SeriesId,
                _ => null,
            };
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The titles in the queue of the group this guest's session is in; empty when it is in none.</summary>
    private HashSet<Guid> Queue(Guid user, string device)
    {
        var titles = new HashSet<Guid>();
        foreach (var group in _groups.Of(user, device))
        {
            // Jellyfin changes a group's queue under the group's lock (SyncPlayManager.HandleRequest).
            lock (group)
            {
                foreach (var item in group.PlayQueue.GetPlaylist())
                {
                    titles.Add(item.ItemId);
                }
            }
        }

        return titles;
    }
}
