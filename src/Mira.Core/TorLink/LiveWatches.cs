namespace Mira.Core.TorLink;

/// <summary>A « Watch now » as an app follows it: its title, whether it plays, whether it was closed on the way (it downloads on, followed a minute more).</summary>
public interface ILiveWatch
{
    WatchNowTarget Target { get; }
    bool Playing { get; }
    bool Ended { get; set; }
    /// <summary>Failed, or no longer followed: asked again, it starts anew.</summary>
    bool Over { get; }
}

/// <summary>
/// The « Watch now » of an app, on Windows and the Mac: the one under way and, while another title is on its way, the one
/// that still plays in the mini-player. Another « Play » never touches it: cancelling the second one left on the curtain used
/// to be cancelling the first, and deleted it.
/// </summary>
public sealed class LiveWatches<T> where T : class, ILiveWatch
{
    /// <summary>The one the curtain says, or that plays.</summary>
    public T? Current { get; private set; }
    /// <summary>Still playing while <see cref="Current"/>, another title, is on its way: closed when that one opens.</summary>
    public T? Aside { get; private set; }

    public bool Has(T live) => ReferenceEquals(live, Current) || ReferenceEquals(live, Aside);
    public T? Find(Func<T, bool> which) => new[] { Current, Aside }.OfType<T>().FirstOrDefault(which);

    /// <summary>
    /// A title asked while others are under way. Again: this very title, taken up again even closed on the way; null, a new
    /// one starts (<see cref="Start"/>). LetGo: another title that was still on its way, without a player: it downloads on
    /// into the library.
    /// </summary>
    public (T? Again, T? LetGo) Ask(WatchNowTarget target)
    {
        var again = Find(x => !x.Over && WatchNow.Same(x.Target, target));
        var letGo = Find(x => !ReferenceEquals(x, again) && x is { Playing: false, Ended: false, Over: false });
        (Current, Aside) = (again, Find(x => !ReferenceEquals(x, again) && x.Playing));
        if (again is not null) again.Ended = false;
        return (again, letGo);
    }

    public T Start(T live) => Current = live;

    /// <summary>Where each title closed on the way was left, in seconds, with its length: Jellyfin doesn't have it yet, so nothing else keeps it.</summary>
    private readonly List<(WatchNowTarget Target, double Seconds, double Length)> _places = [];

    /// <summary>The player closed on a title still downloading (0: deleted, or watched).</summary>
    public void Left(WatchNowTarget target, double seconds, double length)
    {
        _places.RemoveAll(x => WatchNow.Same(x.Target, target));
        if (seconds > 0 && length > 0) _places.Add((target, seconds, length));
    }
    /// <summary>
    /// Where a title asked again starts: where it was left, by the rules of any title (<see cref="PlaybackSession.StartAt"/>),
    /// unless that part of the file isn't here (another release of it): from the start, rather than a wait on a black picture.
    /// </summary>
    public double PlaceOf(WatchNowTarget target, LiveState? state, bool remember, int back)
    {
        if (_places.Find(x => WatchNow.Same(x.Target, target)) is not { Target: not null } place || state is null) return 0;
        var here = state.Phase == LivePhase.Done || state.Size <= 0 ? place.Length : place.Length * state.Edge / state.Size;
        var item = new MediaItem { RunTimeTicks = TimeSpan.FromSeconds(place.Length).Ticks, UserData = new() { PlaybackPositionTicks = TimeSpan.FromSeconds(place.Seconds).Ticks } };
        return place.Seconds <= here ? PlaybackSession.StartAt(item, remember, back) : 0;
    }
    /// <summary>Another account opened: it starts nothing where this one left it.</summary>
    public void ForgetPlaces() => _places.Clear();

    /// <summary>No longer followed: the one that played beside it is the one under way again.</summary>
    public void Forget(T live)
    {
        if (ReferenceEquals(live, Aside)) Aside = null;
        if (ReferenceEquals(live, Current)) (Current, Aside) = (Aside, null);
    }
}
