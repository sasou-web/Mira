using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mira.Core;

/// <summary>
/// « Regarder ensemble » (Jellyfin's SyncPlay), what needs no window: the server's clock, where and when a command of
/// the group puts the player, the group's words. The same as Mira web's sync.js: tests/fixtures/syncplay.json.
/// </summary>
public static class Together
{
    /// <summary>A group as Jellyfin describes it; Participants names each account once, whatever its devices.</summary>
    public sealed record Group(string GroupId, string GroupName, List<string> Participants, string State)
    {
        /// <summary>Its name as it is shown: in this Mira's language, whichever Mira made it (« Groupe d’Alex », "Alex’s group"); one that Mira does not give, as it is.</summary>
        public string Label => GroupHost(GroupName) is { } host ? L("Groupe " + Elision.De(host), host + "’s group") : GroupName;
    }
    /// <summary>An answer of GetUtcTime: sent and received here, received and sent there, in milliseconds since 1970.</summary>
    public sealed record ClockSample(long Sent, long Received, long ServerIn, long ServerOut);
    /// <summary>What a command asks: Action play (in Wait ms), pause, seek or stop, at Position seconds.</summary>
    public sealed record Plan(string Action, long Wait, double Position);
    /// <summary>The group's title and where it starts.</summary>
    public sealed record Entry(string ItemId, string PlaylistItemId, long StartTicks);

    /// <summary>Jellyfin's date (seven decimals) in milliseconds since 1970; null when it is not one.</summary>
    public static long? ServerTime(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at.ToUnixTimeMilliseconds() : null;
    /// <summary>Jellyfin's clock minus this PC's, from the answer with the shortest round trip; null without one.</summary>
    public static (long Offset, long Trip)? ClockOffset(IEnumerable<ClockSample> samples)
    {
        (long Offset, long Trip)? best = null;
        foreach (var s in samples)
        {
            var trip = (s.Received - s.Sent) - (s.ServerOut - s.ServerIn);
            if (trip < 0) continue;
            if (best is null || trip < best.Value.Trip)
                best = ((long)Math.Round(((s.ServerIn - s.Sent) + (s.ServerOut - s.Received)) / 2.0, MidpointRounding.AwayFromZero), trip);
        }
        return best;
    }
    /// <summary>
    /// What a SyncPlayCommand asks of this player, on its clock (<paramref name="now"/> in ms since 1970): a play that
    /// arrives late starts further on, where the others are. Null for a command Mira does not know.
    /// </summary>
    public static Plan? CommandPlan(JsonElement data, long offset, long now)
    {
        if (data.ValueKind != JsonValueKind.Object) return null;
        var position = (data.TryGetProperty("PositionTicks", out var p) && p.TryGetInt64(out var ticks) ? ticks : 0) / 1e7;
        switch (Text(data, "Command"))
        {
            case "Unpause":
                if (ServerTime(Text(data, "When")) is not { } when) return new("play", 0, position);
                var wait = when - offset - now;
                return new("play", Math.Max(0, wait), wait < 0 ? position - wait / 1000.0 : position);
            case "Pause": return new("pause", 0, position);
            case "Seek": return new("seek", 0, position);
            case "Stop": return new("stop", 0, position);
            default: return null;
        }
    }
    /// <summary>
    /// Where the group is now while it plays: <paramref name="position"/> seconds at <paramref name="since"/> (the
    /// server's clock, ms since 1970) plus the time gone since on that clock.
    /// </summary>
    /// <summary>
    /// What a device tells the group of its state for the title (Buffering, Ready), stamped as it leaves rather than when
    /// it was asked (<paramref name="serverNow"/>: Jellyfin's clock, ms since 1970). Requests go one at a time, and
    /// Jellyfin ignores a stamp more than 2 s old (TimeSyncOffset): a Ready queued behind a slow Buffering was read as a
    /// device 3 s behind, and the others waited 3 s while it played on, then it jumped back (together check, 2026-12-04).
    /// </summary>
    public static JsonObject Report(long serverNow, double seconds, bool playing, string playlistItemId) => new()
    {
        ["When"] = DateTimeOffset.FromUnixTimeMilliseconds(serverNow).UtcDateTime.ToString("o", CultureInfo.InvariantCulture),
        ["PositionTicks"] = (long)Math.Round(Math.Max(0, seconds) * 1e7), ["IsPlaying"] = playing, ["PlaylistItemId"] = playlistItemId,
    };
    public static double GroupPosition(double position, long since, long now) => position + Math.Max(0, now - since) / 1000.0;
    /// <summary>How fast this device plays to catch up with the group, and whether it jumps to where the group is.</summary>
    public sealed record Catchup(double Speed, bool Jump, int Strikes);
    /// <summary>Behind or ahead by this much or more: a jump, which a slower or faster play would take too long to make up.</summary>
    public const double CatchupJump = 3;
    /// <summary>The drift that starts a catch-up when seen twice in a row (two checks a second apart), and the one that ends it.</summary>
    public const double CatchupStart = 0.25, CatchupDone = 0.05;
    /// <summary>The speed of a catch-up: 5 % faster or slower, which nobody hears (mpv and AVPlayer keep the pitch).</summary>
    public const double CatchupRate = 0.05;
    /// <summary>
    /// One check of a device playing for the group, a second after the last one: <paramref name="drift"/> = its position
    /// minus the group's (<see cref="GroupPosition"/>), positive when ahead. A device only catches up while the group plays:
    /// its commands put it back in place, but a stall shorter than the group's wait (1.5 s), or a player that runs a little
    /// fast (mpv's display-resample, about 0.1 % on a 60 Hz or faster screen), left it behind or ahead until the next pause.
    /// Twice past <see cref="CatchupStart"/>: 5 % slower or faster until within <see cref="CatchupDone"/>; past
    /// <see cref="CatchupJump"/>: a jump, unless one was just made (<paramref name="canJump"/> false: a stream slow to
    /// seek would jump again and again), then faster or slower at once. Nothing is said to the group. As Jellyfin's web
    /// client (PlaybackCore.js).
    /// </summary>
    public static Catchup CatchupPlan(double drift, double speed, int strikes, bool canJump = true)
    {
        if (Math.Abs(drift) >= CatchupJump)
            return canJump ? new(1, true, 0) : new(drift > 0 ? 1 - CatchupRate : 1 + CatchupRate, false, 0);
        if (speed != 1)
        {
            // Ahead and slower, or behind and faster, until caught up (or past it).
            var done = speed < 1 ? drift <= CatchupDone : drift >= -CatchupDone;
            return done ? new(1, false, 0) : new(speed, false, 0);
        }
        if (Math.Abs(drift) < CatchupStart) return new(1, false, 0);
        return strikes + 1 >= 2 ? new(drift > 0 ? 1 - CatchupRate : 1 + CatchupRate, false, 0) : new(1, false, strikes + 1);
    }
    /// <summary>
    /// Under half a second apart, a jump would be seen more than the gap. Paused, nothing jumps: each device goes to the
    /// group's image, otherwise a pause showed another picture on each screen, up to half a second apart (seen in CI's
    /// together check, 0,42 s, 2026-12-05).
    /// </summary>
    public static bool NeedsSeek(double current, double target, bool paused = false) => Math.Abs(current - target) >= (paused ? PausedGap : 0.5);
    /// <summary>Paused, about a frame or two: under it, the same image already.</summary>
    public const double PausedGap = 0.05;
    /// <summary>The title a PlayQueue update puts on; null when it plays nothing.</summary>
    public static Entry? QueueItem(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("Playlist", out var list) || list.ValueKind != JsonValueKind.Array) return null;
        var index = data.TryGetProperty("PlayingItemIndex", out var i) && i.TryGetInt32(out var n) ? n : -1;
        if (index < 0 || index >= list.GetArrayLength()) return null;
        var entry = list[index];
        if (Text(entry, "ItemId") is not { } item) return null;
        return new(item, Text(entry, "PlaylistItemId") ?? "", data.TryGetProperty("StartPositionTicks", out var s) && s.TryGetInt64(out var start) ? start : 0);
    }
    public static Group? ParseGroup(JsonElement data) =>
        data.ValueKind == JsonValueKind.Object && Text(data, "GroupId") is { } id
            ? new(id, Text(data, "GroupName") ?? L("Groupe", "Group"), data.TryGetProperty("Participants", out var p) && p.ValueKind == JsonValueKind.Array ? p.EnumerateArray().Select(x => x.GetString()).OfType<string>().ToList() : [], Text(data, "State") ?? "")
            : null;
    /// <summary>
    /// « Groupe de mira », "mira’s group": the name Jellyfin keeps, which every published Mira reads (<see cref="GroupHost"/>),
    /// « de » before a vowel too; shown as <see cref="Group.Label"/>.
    /// </summary>
    public static string GroupName(string user) => L("Groupe de " + user, user + "’s group");
    /// <summary>
    /// Who made a group of Mira, from its name in either language (« Groupe de mira », "mira's group" → mira): devices
    /// of both languages share one Jellyfin. Null for a name Mira does not give.
    /// </summary>
    public static string? GroupHost(string? name)
    {
        if (name is null) return null;
        if (name.StartsWith("Groupe de ", StringComparison.Ordinal)) return name.Length > "Groupe de ".Length ? name["Groupe de ".Length..] : null;
        foreach (var end in (string[])["'s group", "’s group"])
            if (name.EndsWith(end, StringComparison.Ordinal) && name.Length > end.Length) return name[..^end.Length];
        return null;
    }
    /// <summary>
    /// The group an invitation means among Jellyfin's: the one of its id, else the one its host made again since under
    /// the same name (Jellyfin ends an empty group with its last device; Mira makes it again, <see cref="RejoinPlan"/>),
    /// with the host in it first, then the fullest. Null when none is open.
    /// </summary>
    public static Group? FindGroup(IReadOnlyList<Group> groups, string groupId, string? host)
    {
        if (groups.FirstOrDefault(g => SameGroup(g.GroupId, groupId)) is { } same) return same;
        if (string.IsNullOrEmpty(host)) return null;
        return groups.Where(g => GroupHost(g.GroupName) == host).OrderByDescending(g => g.Participants.Contains(host)).ThenByDescending(g => g.Participants.Count).FirstOrDefault();
    }
    /// <summary>How to go back to a group: join the one of <see cref="Join"/>, or make it again under the name <see cref="Create"/>.</summary>
    public sealed record Rejoin(string? Join, string? Create);
    /// <summary>
    /// Back in a group Jellyfin let this device go from (its session ended with its WebSocket: Wi-Fi lost, the PC asleep):
    /// joined where it still is; made again under the same name when this device made it and it ended (empty), so that
    /// the invitations sent still find it (<see cref="FindGroup"/>); null when there is nothing to go back to.
    /// </summary>
    public static Rejoin? RejoinPlan(IReadOnlyList<Group> groups, Group lost, bool made)
    {
        if (FindGroup(groups, lost.GroupId, GroupHost(lost.GroupName)) is { } found) return new(found.GroupId, null);
        return made && lost.GroupName.Length > 0 ? new(null, lost.GroupName) : null;
    }
    /// <summary>What a friend reads when the host has no group open yet: « mira n’a pas encore lancé la soirée ».</summary>
    public static string WaitingText(string host) => L(host + " n’a pas encore lancé la soirée", host + " hasn’t started movie night yet");
    /// <summary>What it says under it, while Mira waits for the group.</summary>
    public static string WaitingLead => L("Garde Mira ouvert : tu entres dans le groupe dès qu’il est ouvert.", "Keep Mira open: you’ll join the group as soon as it opens.");
    /// <summary>« 1 personne », « 2 personnes ».</summary>
    public static string People(int count) => count <= 1 ? L("1 personne", "1 person") : L($"{count} personnes", $"{count} people");
    /// <summary>« Groupe de mira · 2 personnes ».</summary>
    public static string GroupText(Group group) => $"{group.Label} · {People(Math.Max(1, group.Participants.Count))}";
    /// <summary>The count beside the group's button of the rail: « 2 », « 99+ » (Jellyfin names each account once).</summary>
    public static string CountText(Group group)
    {
        var count = Math.Max(1, group.Participants.Count);
        return count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture);
    }
    /// <summary>
    /// What the rail's group button says, in its tooltip and to a screen reader: « En groupe · Groupe de mira · mira et
    /// Marc », and what the group is doing when it holds the picture (« · En pause pour le groupe »).
    /// </summary>
    public static string IndicatorText(Group group, string? me)
    {
        var who = group.Participants.Count > 0 ? NamesText(group.Participants) : People(1);
        var status = GroupStatus(group, me);
        return L("En groupe · ", "In a group · ") + group.Label + " · " + who + (status.Alert ? " · " + status.Text : "");
    }
    /// <summary>
    /// The group Home offers to join (<see cref="GroupChips.Home"/>): the first Jellyfin has open, none while this device
    /// is in one (<paramref name="current"/>); one with someone else in it before this account's own, left open elsewhere.
    /// </summary>
    public static Group? HomeGroup(IReadOnlyList<Group> groups, string? current, string? me = null) => current is not null ? null : groups.FirstOrDefault(x => !IsOwn(x, me)) ?? groups.FirstOrDefault();
    /// <summary>A group with this account alone in it (<paramref name="me"/>, on another device), or empty and made by it.</summary>
    public static bool IsOwn(Group group, string? me) => !string.IsNullOrEmpty(me) && (group.Participants.Count > 0
        ? group.Participants.All(x => string.Equals(x, me, StringComparison.OrdinalIgnoreCase)) : string.Equals(GroupHost(group.GroupName), me, StringComparison.OrdinalIgnoreCase));
    /// <summary>Who is in a group, as a line says it: « mira et Marc », « mira, Marc et Léa », « mira, Marc et 3 autres ».</summary>
    public static string NamesText(IReadOnlyList<string> names) => names.Count switch
    {
        <= 1 => string.Concat(names),
        > 3 => L($"{string.Join(", ", names.Take(2))} et {names.Count - 2} autres", $"{string.Join(", ", names.Take(2))} and {names.Count - 2} others"),
        _ => L($"{string.Join(", ", names.Take(names.Count - 1))} et {names[^1]}", $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}"),
    };
    /// <summary>What the group is doing, in a line, and whether it holds the picture (Alert).</summary>
    public sealed record Status(string Text, bool Alert);
    /// <summary>
    /// What the group is doing, for the player's pill and the title page. Jellyfin says only its state (Idle, Waiting,
    /// Paused, Playing), never who caused it: a wait while this device is ready (not <paramref name="loading"/>) is for
    /// the others, named when there is one. <paramref name="me"/>: this account's name, as Participants names each
    /// account once. The same as Mira web's groupStatus.
    /// </summary>
    public static Status GroupStatus(Group group, string? me, bool loading = false)
    {
        var others = group.Participants.Where(x => !string.Equals(x, me, StringComparison.OrdinalIgnoreCase)).ToList();
        return group.State switch
        {
            "Waiting" when loading || others.Count == 0 => new(L("Chargement pour le groupe…", "Loading for the group…"), true),
            "Waiting" => new(others.Count == 1 ? L($"On attend {others[0]}…", $"Waiting for {others[0]}…") : L("On attend quelqu’un du groupe…", "Waiting for someone in the group…"), true),
            "Paused" => new(L("En pause pour le groupe", "Paused for the group"), true),
            _ => new(others.Count > 0 ? L("Ensemble · ", "Together · ") + NamesText(group.Participants) : L("Ensemble · personne d’autre pour l’instant", "Together · no one else yet"), false),
        };
    }
    /// <summary>« Marc a rejoint le groupe », « Marc a quitté le groupe ».</summary>
    /// <summary>
    /// « Annuler » the countdown to the next episode in a group: the whole group stays on its episode. SyncPlay has no
    /// message of its own for it, so Mira says it through the group's repeat mode, which any member may set and which
    /// Jellyfin sends to every device each time it is set (checked on 12.1): <see cref="StayModes"/>, RepeatOne then
    /// RepeatNone straight after, so that the group is left as it was (another client would play the episode again).
    /// </summary>
    public static readonly string[] StayModes = ["RepeatOne", "RepeatNone"];
    /// <summary>
    /// The PlayQueue update of a member's « Annuler » (<see cref="StayModes"/>): the group stays on the title it names,
    /// with its PlaylistItemId (a late one for the episode before is not this one). Null for any other update.
    /// </summary>
    public static string? StaysOn(JsonElement data) =>
        Text(data, "Reason") == "RepeatMode" && Text(data, "RepeatMode") == StayModes[0] && QueueItem(data) is { PlaylistItemId.Length: > 0 } entry ? entry.PlaylistItemId : null;
    /// <summary>What the player's pill says on the other devices.</summary>
    public static string StayText => L("Le groupe reste sur cet épisode", "The group stays on this episode");
    public static string MemberText(string name, bool joined) => joined ? L($"{name} a rejoint le groupe", $"{name} joined the group") : L($"{name} a quitté le groupe", $"{name} left the group");
    /// <summary>
    /// Lecture of <paramref name="itemId"/> while the group has another title on, not over (Idle): asked first, rather
    /// than changed for everyone unannounced. The same as Mira web's asksToReplace.
    /// </summary>
    public static bool AsksToReplace(Group? group, Entry? queue, string itemId) =>
        group is not null && queue is { ItemId.Length: > 0 } && queue.ItemId != itemId && group.State != "Idle";
    /// <summary>
    /// The title chosen is the rest of the group's one: an episode of the same series after it (the next one, or one
    /// further on), as after « Annuler » at the end of an episode. Put on for the group without asking first: only
    /// another title, or an earlier episode, asks (<see cref="AsksToReplace"/>). False when an episode's number is not
    /// known.
    /// </summary>
    public static bool Continues(MediaItem? current, MediaItem chosen) =>
        current is { Type: "Episode", SeriesId.Length: > 0, IndexNumber: { } index } && chosen is { Type: "Episode", IndexNumber: { } next }
        && chosen.SeriesId == current.SeriesId && chosen.Id != current.Id
        && ((chosen.ParentIndexNumber ?? 1) > (current.ParentIndexNumber ?? 1) || (chosen.ParentIndexNumber ?? 1) == (current.ParentIndexNumber ?? 1) && next > index);
    /// <summary>A title as a question names it: a film by its name, an episode with its series (« Dark · S1 · É3 »).</summary>
    public static string TitleName(MediaItem item)
    {
        if (item.Type != "Episode" || string.IsNullOrEmpty(item.SeriesName)) return item.Name;
        var code = string.Join(" · ", new[] { item.ParentIndexNumber is { } s ? $"S{s}" : "", item.IndexNumber is { } e ? L($"É{e}", $"E{e}") : "" }.Where(x => x.Length > 0));
        return code.Length > 0 ? $"{item.SeriesName} · {code}" : item.SeriesName;
    }
    /// <summary>« Remplacer « Dune » pour tout le groupe ? », or « Remplacer le titre du groupe ? » when its name is not known.</summary>
    public static string ReplaceQuestion(string? current) => string.IsNullOrEmpty(current)
        ? L("Remplacer le titre du groupe ?", "Replace the group’s title?") : L($"Remplacer « {current} » pour tout le groupe ?", $"Replace “{current}” for the whole group?");
    /// <summary>« à 42 min », « à 1 h 05 », « à 30 s » ("at 42 min", "at 1 hr 5 min"): where the group starts a title Lecture resumes.</summary>
    public static string AtText(double seconds)
    {
        var s = (long)Math.Floor(Math.Max(0, seconds)); var m = s / 60;
        return m < 1 ? L($"à {s} s", $"at {s} s") : m < 60 ? L($"à {m} min", $"at {m} min") : L($"à {m / 60} h {m % 60:00}", m % 60 == 0 ? $"at {m / 60} hr" : $"at {m / 60} hr {m % 60} min");
    }
    /// <summary>
    /// Lecture's label in a group, which starts the title for everyone: « Lancer pour le groupe », « Reprendre pour le
    /// groupe à 42 min » (from this account's progress), « Lancer S01 E03 pour le groupe » (<paramref name="code"/>: the
    /// episode, as the page writes it), « Regarder avec le groupe » on the group's own title. Mira web's groupPlayLabel.
    /// </summary>
    public static string GroupPlayLabel(string code, double resumeAt, bool groupTitle)
    {
        if (groupTitle) return L("Regarder avec le groupe", "Watch with the group");
        return string.Join(" ", new[] { resumeAt > 0 ? L("Reprendre", "Resume") : L("Lancer", "Start"), code, L("pour le groupe", "for the group"), resumeAt > 0 && code.Length == 0 ? AtText(resumeAt) : "" }.Where(x => x.Length > 0));
    }
    /// <summary>
    /// The address of Jellyfin to put in an invitation: a Jellyfin on this computer at its Tailscale address when
    /// Tailscale is connected here (a friend reaches it at home and away), else at its home network's address; another
    /// server keeps the one this app reaches it at.
    /// </summary>
    public static string InviteServer(string server, bool onThisComputer, string? tailnet, string? home)
    {
        if (!Uri.TryCreate(server, UriKind.Absolute, out var uri)) return server.TrimEnd('/');
        var host = onThisComputer ? tailnet ?? (uri.IsLoopback ? home : null) : null;
        return (host is null ? uri : new UriBuilder(uri) { Host = host }.Uri).GetLeftPart(UriPartial.Authority) + uri.AbsolutePath.TrimEnd('/');
    }
    /// <summary>
    /// The invitation to a group without a party link (a Jellyfin without Mira's extension, or one older than 0.8.9):
    /// mira://ensemble/&lt;group&gt;?server=…, opened by Mira for Windows, Mac or iPhone, which offers to join the group
    /// with the friend's own account on that Jellyfin (<see cref="Answer"/>). Its host (who made the group) keeps it
    /// valid when the group is made again, or not open yet (<see cref="FindGroup"/>).
    /// </summary>
    public static string AppLink(string server, string groupId, string? host = null) =>
        "mira://ensemble/" + Uri.EscapeDataString(groupId) + "?server=" + Uri.EscapeDataString(server.TrimEnd('/')) + (string.IsNullOrEmpty(host) ? "" : "&hote=" + Uri.EscapeDataString(host));
    /// <summary>A group of a Jellyfin, at the address the invitation gives for it, and who made it when the link says.</summary>
    public sealed record Invitation(string GroupId, string Server, string? Host = null, string? Party = null);
    /// <summary>
    /// An <see cref="AppLink"/>, from a web page: a group id (a GUID) and a Jellyfin at an http(s) address, nothing else
    /// (no other scheme, no user name in the address), and maybe its host (a name, without control characters). Null for
    /// anything else.
    /// </summary>
    public static Invitation? ParseAppLink(string? text)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != "mira") return null;
        var party = uri.Host.Equals("party", StringComparison.OrdinalIgnoreCase);
        if (!party && !uri.Host.Equals("ensemble", StringComparison.OrdinalIgnoreCase)) return null;
        var group = Uri.UnescapeDataString(uri.AbsolutePath.Trim('/'));
        if (party ? !IsPartyCode(group) : !Guid.TryParse(group, out _) || group.Length is not (32 or 36)) return null;
        string? server = null, host = null;
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            if (pair.StartsWith("server=", StringComparison.Ordinal)) server = Uri.UnescapeDataString(pair["server=".Length..]);
            else if (pair.StartsWith("hote=", StringComparison.Ordinal)) host = Uri.UnescapeDataString(pair["hote=".Length..]);
        }
        if (!Uri.TryCreate(server, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https") || address.UserInfo.Length > 0 || address.Query.Length > 0 || address.Fragment.Length > 0) return null;
        if (host is not null && (host.Length is 0 or > 128 || host.Any(char.IsControl))) return null;
        var at = address.GetLeftPart(UriPartial.Authority) + address.AbsolutePath.TrimEnd('/');
        // A party page of an older Mira behind Tailscale Serve or Funnel named itself http on port 80, where nothing
        // listens: a *.ts.net name answers in https there.
        if (party && address.Scheme == "http" && address.IsDefaultPort && address.Host.EndsWith(".ts.net", StringComparison.OrdinalIgnoreCase))
            at = "https://" + address.Host + address.AbsolutePath.TrimEnd('/');
        return party ? new("", at, null, group) : new(group, at, host);
    }
    /// <summary>The code of a party link (Mira.Jellyfin PartyController): 22 characters of base64url.</summary>
    public static bool IsPartyCode(string? code) => code is { Length: 22 } && code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    /// <summary>
    /// The extension's gateway for guests of a Jellyfin (<paramref name="server"/>, its address): the server of a guest's
    /// connection (<see cref="JellyfinClient.OpenPartyAsync"/>), where the paths of Jellyfin a guest may use answer.
    /// </summary>
    public static string GuestServer(string server) => JellyfinClient.NormalizeServer(server) + GuestPath;
    private const string GuestPath = "Mira/guest/";
    /// <summary>A guest's connection (<see cref="GuestServer"/>): no account of that Jellyfin, only its host's party.</summary>
    public static bool IsGuest(Connection connection) => connection.Server.EndsWith("/" + GuestPath, StringComparison.OrdinalIgnoreCase);
    /// <summary>The Jellyfin a guest's connection belongs to (its address without the gateway).</summary>
    public static string GuestOrigin(Connection connection) =>
        IsGuest(connection) ? connection.Server[..^GuestPath.Length].TrimEnd('/') : connection.Server.TrimEnd('/');
    /// <summary>
    /// The device id a guest of another Jellyfin gives it (<see cref="JellyfinClient.OpenPartyAsync"/>): drawn from this
    /// device's own, always the same for it, in the form the extension takes (32 hexadecimal characters), and never the
    /// one this device gives its own Jellyfin.
    /// </summary>
    public static string GuestDevice(string deviceId) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("mira-party|" + deviceId)))[..32].ToLowerInvariant();
    /// <summary>The guest's name in a party, as it joins: what they typed, trimmed and at most 30 characters (the extension's limit).</summary>
    public static string PartyName(string? typed) => new string((typed ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim() is var name && name.Length > 30 ? name[..30].TrimEnd() : name;
    // A friend's party joined as its guest (Mira for Windows and Mac; the iPhone says the same in its catalogue).
    public static string PartyAsk(string? host) => host is { Length: > 0 } ? L($"Rejoins la party {Elision.De(host)}", $"Join {host}’s party") : L("Rejoins la party", "Join the party");
    public static string PartyAskLead => L("Ton prénom, pour que le groupe sache qui est là. Pas de compte à créer.", "Your first name, so the group knows who’s here. No account to create.");
    public static string PartyIn(string host) => L($"Tu es dans la party {Elision.De(host)}", $"You’re in {host}’s party");
    public static string PartyInLead(string host) => L($"Garde Mira ouvert : le titre démarre ici dès {Elision.Que(host)} le lance, au même moment chez chacun.", $"Keep Mira open: the title starts here as soon as {host} starts it, at the same moment for everyone.");
    public static string PartyOver => L("La soirée est finie pour ce lien", "This link’s party is over");
    public static string PartyEnded => L("Ce lien ne marche plus : demande-en un nouveau à la personne qui t’a invité.", "This link no longer works: ask whoever invited you for a new one.");
    /// <summary>Who is in the group, as the party's page lists them: « Sasha, Léa ».</summary>
    public static string Members(Group group) => group.Participants.Count == 0 ? People(1) : string.Join(", ", group.Participants);
    /// <summary>
    /// The party of a host, once its Jellyfin said who (<paramref name="host"/>): their group, found by its name
    /// (<see cref="FindGroup"/>), on the Jellyfin this app is signed in to.
    /// </summary>
    public static Invitation PartyInvitation(string server, string host) => new("", server.TrimEnd('/'), host);
    /// <summary>What a party link does, said where it is shared; the extension's note on who it reaches after it.</summary>
    public static List<string> PartySteps(string? note)
    {
        var steps = new List<string>
        {
            L("Qui l’ouvre te rejoint dans Mira : pas de compte, rien à régler. Sans Mira, la page du lien dit où le prendre (Windows, Mac, iPhone).",
                "Whoever opens it joins you in Mira: no account, nothing to set up. Without Mira, the link’s page says where to get it (Windows, Mac, iPhone)."),
            L("C’est toujours le même lien : garde-le dans ta conversation. « Faire un nouveau lien » (Réglages de Mira → Famille & amis → Amis → Ton lien de party) arrête l’ancien.",
                "It’s always the same link: keep it in your chat. “Make a new link” (Mira’s settings → Family & friends → Friends → Your party link) stops the old one."),
        };
        if (!string.IsNullOrWhiteSpace(note)) steps.Add(note);
        return steps;
    }
    /// <summary>Jellyfin writes a group's id with or without dashes.</summary>
    public static bool SameGroup(string a, string b) => string.Equals(a.Replace("-", ""), b.Replace("-", ""), StringComparison.OrdinalIgnoreCase);
    public enum InviteKind { Join, Already, OtherServer, Gone, Waiting }
    /// <summary>What Mira says of an invitation opened in it: the group to join (« Rejoindre »), or why not.</summary>
    public sealed record InviteAnswer(InviteKind Kind, string Text, Group? Group = null);
    public static string SignInToJoin => L("Connecte-toi avec ton compte Jellyfin : Mira te proposera ensuite de rejoindre le groupe.", "Sign in with your Jellyfin account: Mira will then offer to join the group.");
    /// <summary>
    /// An invitation, against the groups of the Jellyfin this app is signed in to (<paramref name="server"/>): a group id
    /// is unique, so finding it there is enough, whatever address each one reaches that Jellyfin at; its host's group
    /// made again since will do too. With a host and no group yet, Mira can wait for it (<see cref="WaitForGroupAsync"/>).
    /// </summary>
    public static InviteAnswer Answer(Invitation invite, IReadOnlyList<Group> groups, string server, string? currentGroup)
    {
        if (FindGroup(groups, invite.GroupId, invite.Host) is { } group)
        {
            if (currentGroup is not null && SameGroup(currentGroup, group.GroupId)) return new(InviteKind.Already, L($"Tu es déjà dans « {group.Label} ».", $"You’re already in “{group.Label}”."), group);
            var people = People(Math.Max(1, group.Participants.Count)) + (group.Participants.Count > 0 ? L(" : ", ": ") + string.Join(", ", group.Participants) : "");
            return new(InviteKind.Join, L($"On t’invite à regarder ensemble dans « {group.Label} » ({people}).", $"You’re invited to watch together in “{group.Label}” ({people})."), group);
        }
        var host = Uri.TryCreate(invite.Server, UriKind.Absolute, out var a) ? a.Host : invite.Server;
        if (!Uri.TryCreate(server, UriKind.Absolute, out var b) || !b.Host.Equals(host, StringComparison.OrdinalIgnoreCase))
            return new(InviteKind.OtherServer, L($"Ce groupe est sur un autre serveur Jellyfin ({host}) que celui de Mira : pour le rejoindre, connecte Mira à ce serveur, ou demande le lien de sa party.", $"This group is on another Jellyfin server ({host}) than Mira’s: to join it, sign Mira in to that server, or ask for their party link."));
        if (invite.Host is { Length: > 0 } who) return new(InviteKind.Waiting, WaitingText(who) + L(" : Mira peut t’y faire entrer dès que le groupe est ouvert.", ": Mira can bring you in as soon as the group opens."));
        return new(InviteKind.Gone, L("Ce groupe n’existe plus : demande un nouveau lien à la personne qui t’a invité.", "This group no longer exists: ask the person who invited you for a new link."));
    }
    /// <summary>
    /// The group of an invitation, once its host opens it: Jellyfin's groups read every <paramref name="every"/> until
    /// one is the invitation's (<see cref="FindGroup"/>). <paramref name="groups"/> gives null when Jellyfin did not
    /// answer this time. Ends by an <see cref="OperationCanceledException"/> when <paramref name="ct"/> is canceled.
    /// </summary>
    public static async Task<Group> WaitForGroupAsync(Func<CancellationToken, Task<IReadOnlyList<Group>?>> groups, Invitation invite, TimeSpan every, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (await groups(ct) is { } list && FindGroup(list, invite.GroupId, invite.Host) is { } found) return found;
            await Task.Delay(every, ct);
        }
    }
    /// <summary>
    /// What the invitation says under its link (<see cref="AppLink"/>), for a group of <paramref name="server"/>: the
    /// friend joins from Mira with an account of this Jellyfin, from where (Tailscale, the home network), and how to get
    /// a link anyone can open (Mira's extension, which makes the party link).
    /// </summary>
    public static List<string> InviteSteps(string server)
    {
        var host = Uri.TryCreate(server, UriKind.Absolute, out var uri) ? uri.Host : "";
        var steps = new List<string>
        {
            L("Ton ami ouvre Mira (Windows, Mac ou iPhone), connecté à ce Jellyfin avec son propre compte : le groupe est sur son accueil, « Rejoindre ». Ce lien l’y amène aussi, ouvert là où il a Mira.",
                "Your friend opens Mira (Windows, Mac or iPhone), signed in to this Jellyfin with their own account: the group is on their Home, under “Join”. This link takes them there too, opened where they have Mira."),
            L("Pas encore de compte ? Crée-le-lui dans Mira pour Windows ou Mac : Réglages → Famille & amis → Amis → Inviter un ami (ou dans Jellyfin : tableau de bord → Utilisateurs → +).",
                "No account yet? Create one for them in Mira for Windows or Mac: Settings → Family & friends → Friends → Invite a friend (or in Jellyfin: Dashboard → Users → +)."),
        };
        var reach = Reach(host);
        if (reach == "tailnet") steps.Add(L("Hors de chez toi, il lui faut Tailscale : partage-lui l’ordinateur de Jellyfin (login.tailscale.com → Machines → … → Share), il accepte avec son compte Tailscale gratuit.",
            "Outside your home, they need Tailscale: share Jellyfin’s computer with them (login.tailscale.com → Machines → … → Share), and they accept with their free Tailscale account."));
        else if (reach == "home") steps.Add(L("Ce Jellyfin n’est joignable que chez toi. Pour un ami ailleurs, installe Tailscale sur l’ordinateur de Jellyfin (Mira pour Windows : Guide → Mira sur ton iPhone).",
            "This Jellyfin can only be reached at your home. For a friend elsewhere, install Tailscale on Jellyfin’s computer (Mira for Windows: Guide → Mira on your iPhone)."));
        steps.Add(L("Un lien que n’importe qui ouvre, même sans compte : ajoute l’extension de Mira à Jellyfin (wiki.miracinema.app/fr/jellyfin/#preparer-le-serveur), Inviter donne alors le lien de ta party.",
            "A link anyone can open, even without an account: add Mira’s extension to Jellyfin (wiki.miracinema.app/jellyfin/#get-the-server-ready), and Invite then gives your party link."));
        return steps;
    }
    /// <summary>Where a host is reached from: Tailscale, the home network only, or the Internet.</summary>
    private static string Reach(string host)
    {
        if (System.Net.IPAddress.TryParse(host, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && ip.GetAddressBytes() is [var a, var b, _, _])
            return a == 100 && b is >= 64 and < 128 ? "tailnet" : a == 10 || a == 192 && b == 168 || a == 172 && b is >= 16 and < 32 || a == 127 ? "home" : "internet";
        if (host.EndsWith(".ts.net", StringComparison.OrdinalIgnoreCase)) return "tailnet";
        return !host.Contains('.') || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase) ? "home" : "internet";
    }
    private static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } text ? text : null;
}
