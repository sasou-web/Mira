using System.Globalization;
using Mira.Core;
using Mira.Mac.Playback;

namespace Mira.Mac.Views;

/// <summary>
/// « Regarder ensemble »: keeping up with the group while it plays, as on Windows. Its commands put this Mac in place,
/// but a stall under the group's wait (1.5 s), or a Windows PC playing a little fast beside it, left it behind or ahead
/// until the next pause: once a second, its position is held against the group's (<see cref="Together.CatchupPlan"/>),
/// caught up 5 % faster or slower, or by a jump past 3 s. Nothing is said to the group.
/// </summary>
public sealed partial class PlayerPage
{
    /// <summary>Where the group started playing, on Jellyfin's clock; null while it does not play.</summary>
    private (double Position, long Since)? _groupAnchor;
    private double _catchupSpeed = 1;
    private int _catchupStrikes;
    private DateTime _catchupNext, _catchupJumped;
    private long GroupNow => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + Group.Offset;

    /// <summary>The group plays from <paramref name="position"/>, now: checked from 2 s on, once its seek is done.</summary>
    private void AnchorGroupPlay(double position)
    {
        _groupAnchor = (position, GroupNow); _catchupStrikes = 0; _catchupNext = DateTime.UtcNow.AddSeconds(2);
    }
    private void EndGroupCatchup()
    {
        _groupAnchor = null; _catchupStrikes = 0; SetCatchupSpeed(1);
    }
    private void SetCatchupSpeed(double speed)
    {
        if (speed == _catchupSpeed) return;
        _catchupSpeed = speed; _mpv?.Set("speed", speed.ToString(CultureInfo.InvariantCulture));
    }
    /// <summary>Each tick of the player; paused (here or by the group), moved or out of the group: no more catching up.</summary>
    private void WatchGroupDrift(MpvPlayer mpv)
    {
        if (_groupAnchor is not { } anchor) return;
        if (!Group.PlaysFor(this) || !_loaded || mpv.Flag("pause")) { EndGroupCatchup(); return; }
        if (DateTime.UtcNow < _catchupNext || mpv.Flag("paused-for-cache") || mpv.Flag("seeking")) return;
        _catchupNext = DateTime.UtcNow.AddSeconds(1);
        var group = Together.GroupPosition(anchor.Position, anchor.Since, GroupNow);
        var plan = Together.CatchupPlan(mpv.Number("time-pos", _session.Position) - group, _catchupSpeed, _catchupStrikes, DateTime.UtcNow - _catchupJumped > TimeSpan.FromMinutes(1));
        _catchupStrikes = plan.Strikes;
        if (plan.Jump || plan.Speed != _catchupSpeed) GroupJournal.Add(GroupJournal.Catchup(mpv.Number("time-pos", _session.Position) - group, plan));
        SetCatchupSpeed(plan.Speed);
        if (!plan.Jump) return;
        _catchupJumped = DateTime.UtcNow; _catchupNext = DateTime.UtcNow.AddSeconds(3); _groupBackUntil = DateTimeOffset.UtcNow + GroupChips.BackFor;
        MoveForGroup(group);
    }
}
