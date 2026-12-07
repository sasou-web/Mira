using Mira.Core;

namespace Mira.Desktop;

/// <summary>
/// « Regarder ensemble »: keeping up with the group while it plays. Its commands put this PC in place, but a stall under
/// the group's wait (1.5 s) or mpv's display-resample (about 0.1 % fast on a 60 Hz or faster screen) left it behind or
/// ahead until the next pause: once a second, its position is held against the group's (<see cref="Together.CatchupPlan"/>),
/// caught up 5 % faster or slower, or by a jump past 3 s. Nothing is said to the group.
/// </summary>
public partial class MainWindow
{
    /// <summary>Where the group started playing, on Jellyfin's clock; null while it does not play.</summary>
    private (double Position, long Since)? _groupAnchor;
    private double _catchupSpeed = 1;
    private int _catchupStrikes;
    private DateTime _catchupNext, _catchupJumped;
    private long GroupNow => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + _groupOffset;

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
        _catchupSpeed = speed;
        // Back to 1 when the next file loads (FileLoaded): mpv still opens it, a set would wait for its core (MpvClient.Opening).
        if (_mpv is { Opening: true } opening) _ = opening.SetAsync("speed", speed.ToString(System.Globalization.CultureInfo.InvariantCulture));
        else _mpv?.Set("speed", speed.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
    /// <summary>Each tick of the player; paused (here or by the group), moved or out of the group: no more catching up.</summary>
    private void WatchGroupDrift()
    {
        if (_groupAnchor is not { } anchor || _mpv is null) return;
        if (!PlayingForGroup || !_loaded || _mpv.Flag("pause")) { EndGroupCatchup(); return; }
        if (DateTime.UtcNow < _catchupNext || _mpv.Flag("paused-for-cache") || _mpv.Flag("seeking")) return;
        _catchupNext = DateTime.UtcNow.AddSeconds(1);
        var group = Together.GroupPosition(anchor.Position, anchor.Since, GroupNow);
        var plan = Together.CatchupPlan(_mpv.Number("time-pos", _session.Position) - group, _catchupSpeed, _catchupStrikes, DateTime.UtcNow - _catchupJumped > TimeSpan.FromMinutes(1));
        _catchupStrikes = plan.Strikes;
        if (plan.Jump || plan.Speed != _catchupSpeed) GroupJournal.Add(GroupJournal.Catchup(_mpv.Number("time-pos", _session.Position) - group, plan));
        SetCatchupSpeed(plan.Speed);
        if (!plan.Jump) return;
        _catchupJumped = DateTime.UtcNow; _catchupNext = DateTime.UtcNow.AddSeconds(3); _groupBackUntil = DateTimeOffset.UtcNow + GroupChips.BackFor;
        MoveForGroup(group);
    }
}
