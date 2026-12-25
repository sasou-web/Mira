namespace Mira.Core;

/// <summary>
/// Whether a Jellyfin that let a page asked in the background time out is out of reach, or only slow. At home a library
/// scan makes it slower than a request waits (12 s): the page stays and nothing is said, neither « Hors connexion » nor a
/// way through Tailscale. The time-out counts as no answer, and Jellyfin is looked for elsewhere (<see cref="ServerMove"/>),
/// while Mira already says it is offline, or when Jellyfin did not answer a ping either since the network changed (a laptop
/// opened away from home): two failures in a row. One per window, on its thread.
/// </summary>
/// <param name="wait">How long the ping waits: <see cref="PingWait"/> when not said.</param>
public sealed class JellyfinSilence(TimeSpan? wait = null)
{
    /// <summary>As long as a device of the tailnet has: the first answer through one of Tailscale's relays is slow.</summary>
    public static readonly TimeSpan PingWait = ServerSearch.TailnetWait;
    private int _turn;
    private bool _missed;

    /// <summary>
    /// The network changed: Jellyfin asked whether it is there (<paramref name="ping"/>, JellyfinClient.PingAsync), however
    /// good the page looks. True when it is not: the page is worth asking again now, and its time-out counts. A ping refused
    /// at once (no Wi-Fi yet, as the laptop wakes at home) is asked again until the wait is over, a few times at most. False
    /// as well when it no longer matters: Jellyfin answered meanwhile, another network, the account closed.
    /// </summary>
    public async Task<bool> NetworkChangedAsync(Func<CancellationToken, Task<bool>> ping, CancellationToken ct = default)
    {
        var turn = ++_turn;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(wait ?? PingWait);
        var answers = false;
        try { while (!(answers = await ping(limit.Token)) && turn == _turn) await Task.Delay((wait ?? PingWait) / 4, limit.Token); }
        catch (OperationCanceledException) { }
        if (turn != _turn || ct.IsCancellationRequested) return false;
        return _missed = !answers;
    }
    /// <summary>Jellyfin answered, or another account opened: the next time-out says nothing on its own.</summary>
    public void Answered() { _turn++; _missed = false; }
    /// <summary>Whether a background request that timed out means Jellyfin does not answer.</summary>
    /// <param name="offline">Mira already says « Hors connexion ».</param>
    public bool Counts(bool offline) => offline || _missed;
}
