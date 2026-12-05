using System.Globalization;
using System.Text.Json;

namespace Mira.Core;

/// <summary>
/// « Regarder ensemble » in the diagnostic report: what this run of Mira said to its group and heard from it, the last
/// <see cref="Kept"/> lines, kept in memory only. A loop (pause, play, pause…), a device that holds the others or a seek
/// nobody asked for read in its times. Never a name: who came or went is « someone », the title is its kind; the group's
/// name (« Alex's group ») is never written either. Lines in English, as the rest of the report.
/// </summary>
public static class GroupJournal
{
    public const int Kept = 200;
    private static readonly LinkedList<string> _lines = new();
    private static readonly object _gate = new();

    public static void Add(DateTimeOffset at, string what)
    {
        lock (_gate)
        {
            _lines.AddLast($"{at:HH:mm:ss.fff} {what}");
            while (_lines.Count > Kept) _lines.RemoveFirst();
        }
    }
    public static void Add(string what) => Add(DateTimeOffset.Now, what);

    public static IReadOnlyList<string> All { get { lock (_gate) return [.. _lines]; } }

    public static void Clear() { lock (_gate) _lines.Clear(); }

    /// <summary>A request sent to the group (Pause, Seek, Ready…), with where and whether it plays when it says so.</summary>
    public static string Sent(string what, long? positionTicks = null, bool? playing = null) =>
        "sent " + what + (positionTicks is { } ticks ? " at " + Seconds(ticks / 1e7) : "") + (playing is { } p ? (p ? " playing" : " paused") : "");

    /// <summary>A command of the group as this device reads it (<see cref="Together.CommandPlan"/>).</summary>
    public static string Heard(Together.Plan plan) =>
        "heard " + plan.Action + " at " + Seconds(plan.Position) + (plan.Wait > 0 ? $" in {plan.Wait} ms" : "");

    /// <summary>
    /// A SyncPlayGroupUpdate: its kind, and what may be said of it (the group's state, how many people, where the queue
    /// starts); never a name nor an id.
    /// </summary>
    public static string Update(string? kind, JsonElement body, int? people = null)
    {
        var line = "group " + (kind ?? "?");
        if (kind == "StateUpdate" && body.ValueKind == JsonValueKind.Object && body.TryGetProperty("State", out var state) && state.ValueKind == JsonValueKind.String)
            line += " " + state.GetString() + (body.TryGetProperty("Reason", out var reason) && reason.ValueKind == JsonValueKind.String ? " (" + reason.GetString() + ")" : "");
        else if (kind == "PlayQueue" && Together.QueueItem(body) is { } entry) line += " starts at " + Seconds(entry.StartTicks / 1e7) + (body.TryGetProperty("Reason", out var why) && why.ValueKind == JsonValueKind.String ? " (" + why.GetString() + ")" : "");
        else if (kind is "UserJoined" or "UserLeft") line += ": someone";
        if (people is { } count) line += $", {count} in it";
        return line;
    }

    /// <summary>Kept up with the group: the speed asked, or a jump, and how far off it was.</summary>
    public static string Catchup(double drift, Together.Catchup plan) =>
        plan.Jump ? $"jumped to the group ({Signed(drift)})" : $"speed {plan.Speed.ToString("0.00", CultureInfo.InvariantCulture)} ({Signed(drift)})";

    public static string Seconds(double seconds) => seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";
    private static string Signed(double seconds) => seconds.ToString("+0.00;-0.00", CultureInfo.InvariantCulture) + " s off";
}
