using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// « Regarder ensemble »: Jellyfin's SyncPlay, as in the Windows app (MainWindow.Together.cs) and Mira web (together.js).
/// A group plays one title at the same moment on each of its devices: Lecture puts a title on for the group, and pause,
/// play, seeks and the next episode go to Jellyfin, which tells each device what to do and when, on its clock
/// (<see cref="Together"/>). One group at a time, joined or left from the title page, left from the player's ⋮ too. The
/// group outlives the player (each playback has its own <see cref="PlayerPage"/>): it lives with the window. Jellyfin
/// lets a device go with its socket (Wi-Fi lost, the Mac asleep): back, this Mac joins the group again, or makes it again
/// under the same name when it made it and the group ended empty, so that the invitation sent still finds it. In the
/// player, a pill says what the group is doing (<see cref="PlayerPage.ShowGroup"/>).
/// </summary>
public sealed class WatchGroup
{
    public static string NoSyncPlay => L("Jellyfin ne permet pas à ce compte de regarder ensemble (tableau de bord → Utilisateurs → SyncPlay).", "Jellyfin doesn’t let this account watch together (dashboard → Users → SyncPlay).");
    private readonly MainWindow _shell;
    /// <summary>The account the group belongs to: messages of an account signed out since are ignored.</summary>
    private Session? _session;
    /// <summary>The group's title, as Jellyfin's last PlayQueue put it on.</summary>
    public Together.Entry? Queue { get; private set; }
    public Together.Group? Group { get; private set; }
    /// <summary>The apps of the group and their versions, as Mira's extension says them (<see cref="GroupVersions"/>): asked as this Mac enters and as someone comes or goes.</summary>
    private List<GroupVersions.App> _apps = [];
    private int _appsAsked;
    /// <summary>Everyone in the group with their Mira, this account first.</summary>
    public List<GroupVersions.Line> Lines => Group is { } group ? GroupVersions.Lines(group.Participants, _session?.Connection.UserName, JellyfinClient.AppVersion, _apps) : [];
    public bool AppsKnown => _apps.Count > 0;
    /// <summary>Jellyfin's clock minus this Mac's, in milliseconds.</summary>
    public long Offset { get; private set; }
    private TaskCompletionSource? _joined;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMinutes(1) };
    /// <summary>The player closed here: Jellyfin is told not to wait for this Mac, or every seek would hold the others.</summary>
    private bool _away;
    private bool _listening;
    // In order: a Ready sent after its Buffering must arrive after it.
    private Task _sends = Task.CompletedTask;
    private bool _leaving;
    /// <summary>The group was made on this Mac: made again if Jellyfin ends it (<see cref="Together.RejoinPlan"/>).</summary>
    private bool _made;
    /// <summary>Back in the group: Jellyfin sends its title again, and holds the others until this Mac is ready.</summary>
    private bool _rejoined;
    /// <summary>Going back to the group after Jellyfin let this Mac go, once at a time.</summary>
    private Task? _recovering;
    /// <summary>The group changed (joined, left, someone came): the title page and the player's ⋮ show it again.</summary>
    public event Action? Changed;
    /// <summary>Someone came or went (« Marc a rejoint le groupe »): the player's pill says it, a notice otherwise (and a notification of the Mac for one who joined, Mira away).</summary>
    public event Action<string, bool>? Member;

    public WatchGroup(MainWindow shell)
    {
        _shell = shell;
        _clock.Tick += async (_, _) => await SyncClockAsync();
    }
    public bool Active => Group is not null && _session is { } session && ReferenceEquals(session, _shell.Session);
    /// <summary>The player plays the group's title: its commands apply to it.</summary>
    public bool PlaysFor(PlayerPage player) => Active && Queue is { } queue && ReferenceEquals(_shell.Player, player) && player.Item?.Id == queue.ItemId;

    /// <summary>SyncPlayGroupUpdate and SyncPlayCommand of Jellyfin's WebSocket, on the UI thread.</summary>
    public void Message(Session session, string type, JsonElement data)
    {
        if (!ReferenceEquals(session, _shell.Session)) return;
        if (type == "SyncPlayCommand") { if (_shell.Player is { } player && PlaysFor(player)) player.GroupCommand(data); return; }
        var body = data.TryGetProperty("Data", out var d) ? d : default;
        var kind = data.TryGetProperty("Type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        GroupJournal.Add(GroupJournal.Update(kind, body, kind == "GroupJoined" && Together.ParseGroup(body) is { } joining ? joining.Participants.Count : null));
        switch (kind)
        {
            case "GroupJoined":
                if (Together.ParseGroup(body) is not { } group) return;
                // The same group again (back after a break): its title stays until Jellyfin sends it again. Jellyfin
                // takes this Mac as a newcomer, which it does not tell to wait or not: said again with the title.
                var again = Active && Group is { } was && Together.SameGroup(was.GroupId, group.GroupId);
                if (!again) { Queue = null; _apps = []; }
                _rejoined = again && Queue is not null; _away = false;
                _session = session; Group = group; _joined?.TrySetResult(); _joined = null;
                _clock.Start(); _ = SyncClockAsync(); _ = ReadAppsAsync(); Changed?.Invoke();
                if (!again && _made) _ = ShareAsync(session);
                break;
            case "UserJoined" or "UserLeft" when Group is not null:
                if (body.ValueKind == JsonValueKind.String && body.GetString() is { Length: > 0 } name) Member?.Invoke(Together.MemberText(name, kind == "UserJoined"), kind == "UserJoined");
                _ = RefreshAsync(session); _ = ReadAppsAsync();
                break;
            // Idle, Waiting (for a device to load), Paused or Playing: never who caused it (Together.GroupStatus).
            case "StateUpdate" when Group is not null:
                if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("State", out var state) && state.ValueKind == JsonValueKind.String)
                { Group = Group with { State = state.GetString()! }; Changed?.Invoke(); }
                break;
            // Let go while this Mac did not leave (a party's new link, the group closed): said in the player 6 s.
            case "GroupLeft":
                if (!_leaving && _shell.Player is { } player) player.GroupEndedUntil = DateTimeOffset.UtcNow + GroupChips.EndedFor;
                Gone();
                break;
            // Jellyfin let this Mac go (its session ended): back in the group, or out of it when there is none to go back to.
            case "NotInGroup" or "GroupDoesNotExist":
                if (Group is null) Gone(); else Recover(session);
                break;
            case "LibraryAccessDenied": _shell.Notice(L("Un membre du groupe n’a pas accès à ce titre dans Jellyfin.", "Someone in the group can’t access this title in Jellyfin.")); break;
            case "PlayQueue": _ = QueueAsync(session, body); break;
        }
    }
    /// <summary>The WebSocket opened again after a break: Jellyfin may have let the session go, with its place in the group.</summary>
    public void Listening(Session session, bool open)
    {
        if (!ReferenceEquals(session, _shell.Session)) return;
        var reopened = open && !_listening; _listening = open;
        if (reopened) Recover(session);
    }
    /// <summary>
    /// Back in the group after Jellyfin let this Mac go (its session ended with the WebSocket): joined again where it is,
    /// or made again under its name when this Mac made it and it ended empty (<see cref="Together.RejoinPlan"/>). Out of
    /// it when there is none to go back to, or when Jellyfin twice says nothing; still in it while Jellyfin cannot be
    /// reached (the socket's next opening tries again).
    /// </summary>
    private void Recover(Session session)
    {
        if (!Active || Group is not { } lost || !ReferenceEquals(session, _session) || _recovering is { IsCompleted: false }) return;
        _recovering = RecoverAsync();
        async Task RecoverAsync()
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var joined = _joined = new(TaskCreationOptions.RunContinuationsAsynchronously);
                try
                {
                    var plan = Together.RejoinPlan(await session.Client.SyncGroupsAsync(session.Lifetime), lost, _made);
                    if (!ReferenceEquals(session, _shell.Session) || !ReferenceEquals(Group, lost)) return;
                    if (plan is null) { Gone(L("Le groupe n’existe plus.", "The group no longer exists.")); return; }
                    await (plan.Join is { } id ? session.Client.SyncJoinAsync(id, session.Lifetime) : session.Client.SyncNewAsync(plan.Create!, session.Lifetime));
                    await Task.WhenAny(joined.Task, Task.Delay(TimeSpan.FromSeconds(6), session.Lifetime));
                }
                catch (Exception ex) when (Errors.Expected(ex)) { return; }
                finally { if (ReferenceEquals(_joined, joined)) _joined = null; }
                if (!ReferenceEquals(Group, lost)) return;
            }
            Gone(L("Le groupe n’existe plus.", "The group no longer exists."));
        }
    }
    /// <summary>Jellyfin names each account once, whatever its devices: its own list, rather than a count kept here.</summary>
    private async Task RefreshAsync(Session session)
    {
        if (Group is not { } group) return;
        try
        {
            if (await session.Client.SyncGroupAsync(group.GroupId, session.Lifetime) is { } info && Group?.GroupId == info.GroupId)
            { Group = Group with { Participants = info.Participants }; Changed?.Invoke(); }
        }
        catch (Exception ex) when (Errors.Expected(ex)) { }
    }
    public async Task ReadAppsAsync()
    {
        if (!Active || Group is not { } group || _session is not { } session) return;
        var asked = ++_appsAsked;
        try
        {
            var apps = await session.Client.GroupAppsAsync(session.Lifetime);
            // Someone came or went meanwhile: the answer asked last is the one kept.
            if (asked == _appsAsked && ReferenceEquals(session, _session) && Group is { } now && Together.SameGroup(now.GroupId, group.GroupId)) _apps = apps;
        }
        catch (Exception ex) when (Errors.Expected(ex)) { }
    }
    /// <summary>Out of the group here (left, ended, signed out): the player plays on, alone.</summary>
    public void Gone(string? notice = null)
    {
        var was = Group is not null;
        if (was) GroupJournal.Add("out of the group");
        Group = null; Queue = null; _apps = []; Offset = 0; _away = false; _session = null; _listening = false; _made = false; _rejoined = false;
        _clock.Stop(); _joined?.TrySetResult(); _joined = null;
        if (was) Changed?.Invoke();
        if (notice is not null) _shell.Notice(notice);
    }

    private async Task SyncClockAsync()
    {
        if (!Active || _session is not { } session) return;
        var samples = new List<Together.ClockSample>();
        for (var i = 0; i < 3; i++)
        {
            try { if (await session.Client.UtcTimeAsync(session.Lifetime) is { } s) samples.Add(new(s.Sent, s.Received, s.ServerIn, s.ServerOut)); }
            catch (Exception ex) when (Errors.Expected(ex)) { break; }
        }
        if (Together.ClockOffset(samples) is not { } best || !Active || !ReferenceEquals(session, _session)) return;
        Offset = best.Offset;
        // Jellyfin waits for the slowest device of the group before it says when to play.
        Send("Ping", new JsonObject { ["Ping"] = Math.Max(1, best.Trip) });
    }
    public void Send(string what, JsonObject? body = null) => Send(what, () => body);
    /// <summary>A request to the group, after the ones before it; its body made as it leaves (<see cref="Together.Report"/>).</summary>
    public void Send(string what, Func<JsonObject?> body)
    {
        if (!Active || _session is not { } session) return;
        var ct = session.Lifetime;
        _sends = SendAfterAsync(_sends);
        async Task SendAfterAsync(Task previous)
        {
            await previous;
            var json = body();
            GroupJournal.Add(GroupJournal.Sent(what, json?["PositionTicks"]?.GetValue<long>(), json?["IsPlaying"]?.GetValue<bool>()));
            try { await session.Client.SyncSendAsync(what, json, ct); }
            catch (Exception ex) when (Errors.Expected(ex)) { }
        }
    }
    /// <summary>This Mac's state for the group's title: Buffering holds the others, Ready lets them go.</summary>
    public void Report(string what, double seconds, bool playing)
    {
        if (Queue is not { } queue) return;
        // Playing, it is where it is as the request leaves, not where it was when asked.
        Send(what, () => Together.Report(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + Offset,
            playing && _shell.Player is { } player && PlaysFor(player) && player.PlayingAt is { } now ? now : seconds, playing, queue.PlaylistItemId));
    }
    public void SetAway(bool away)
    {
        if (!Active || _away == away) return;
        _away = away;
        Send("SetIgnoreWait", new JsonObject { ["IgnoreWait"] = away });
    }
    public static long Ticks(double seconds) => (long)Math.Round(Math.Max(0, seconds) * 1e7);

    /// <summary>The group's title: put on here too, paused where it starts until Jellyfin says when to play.</summary>
    private async Task QueueAsync(Session session, JsonElement data)
    {
        // A member's « Annuler » (Together.StayModes): the same title, which stays on.
        if (Together.StaysOn(data) is { } stays)
        {
            if (Queue?.PlaylistItemId == stays && _shell.Player is { } playing && PlaysFor(playing)) playing.GroupStays();
            return;
        }
        if (Together.QueueItem(data) is not { } next) { if (Queue is not null) { Queue = null; Changed?.Invoke(); } return; }
        var same = Queue?.PlaylistItemId == next.PlaylistItemId;
        // Shuffle, repeat or the list changed around the same title: nothing to load again. Unless this Mac is back in the
        // group: Jellyfin holds the others until it is ready there, or told that its player is closed.
        if (same && !_rejoined) return;
        _rejoined = false;
        Queue = next;
        // Lecture's label on the title page says whether it joins the group's title or replaces it.
        if (!same) Changed?.Invoke();
        if (same && !(_shell.Player is { } shown && shown.Item?.Id == next.ItemId && !shown.IsStopped)) { SetAway(true); return; }
        SetAway(false);
        var start = next.StartTicks / 1e7;
        Report("Buffering", start, false);
        // The same title put on again by another device: it waits there with the others.
        if (_shell.Player is { IsFileLoaded: true } player && player.Item?.Id == next.ItemId) { player.WaitForGroup(start); return; }
        try
        {
            var item = await session.Client.ItemAsync(next.ItemId, session.Lifetime);
            // Another title asked meanwhile, or another account.
            if (!ReferenceEquals(session, _shell.Session) || Queue?.PlaylistItemId != next.PlaylistItemId) return;
            // The episode that ended here already opened it, for the group.
            if (_shell.Player is { } playing && playing.Item?.Id == item.Id && !playing.IsStopped) return;
            // The next episode in the open player, as when one ends alone; otherwise the player opens for it.
            if (_shell.Player is { } open) await open.PlayForGroupAsync(item, next.StartTicks);
            else await _shell.PlayAsync(item, groupStart: next.StartTicks);
        }
        catch (Exception ex) when (Errors.Expected(ex)) { _shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
    }
    /// <summary>
    /// A group made while a title plays here (from its page, the mini-player under it): that title becomes the group's,
    /// from where it is, paused if it was. Otherwise the group stays empty, and whoever joins gets nothing until the title
    /// is started again (Jellyfin sends a newcomer the group's title only). Jellyfin answers with a PlayQueue of this
    /// title, which waits here a moment for the group (QueueAsync), then goes on.
    /// </summary>
    private async Task ShareAsync(Session session)
    {
        if (!Active || Queue is not null || _shell.Player is not { Item: { } item } player || player.Now is not { } now) return;
        try
        {
            await session.Client.SyncQueueAsync(item.Id, Ticks(now.Position), session.Lifetime);
            // Jellyfin plays a new title for the group once everyone is ready: asked to wait paused instead.
            if (now.Paused) Send("Pause");
        }
        catch (UnauthorizedAccessException) { _shell.Notice(NoSyncPlay); }
        catch (Exception ex) when (Errors.Expected(ex)) { }
    }
    /// <summary>
    /// Lecture in a group: Jellyfin puts the title on for every device, this one included (QueueAsync). True when the
    /// group took it; false when it plays here, at the group's title the player had left.
    /// </summary>
    public async Task<bool> AskAsync(MediaItem item, bool fromStart)
    {
        if (!Active || _session is not { } session) return false;
        if (Queue?.ItemId == item.Id)
        {
            // Every device reaches the end of an episode: the next one is put on once. The player closed on the
            // group's title opens again where the group is (Jellyfin moves it there once it is ready).
            return _shell.Player is { } player && player.Item?.Id == item.Id && !player.IsStopped;
        }
        var start = PlaybackSession.StartAt(item, remember: _shell.Settings.RememberPosition && !fromStart, back: _shell.Settings.ResumeBack);
        try { await session.Client.SyncQueueAsync(item.Id, Ticks(start), session.Lifetime); }
        catch (UnauthorizedAccessException) { _shell.Notice(NoSyncPlay); }
        catch (Exception ex) when (Errors.Expected(ex)) { _shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
        return true;
    }

    /// <summary>
    /// « Remplacer « Dune » pour tout le groupe ? », with « Remplacer »: the title the group has on (named by one request)
    /// is replaced for everyone only once asked.
    /// </summary>
    public async Task OfferReplaceAsync(MediaItem item, bool fromStart)
    {
        if (!Active || _session is not { } session || Queue is not { } queue) return;
        MediaItem? current = null;
        try { current = await session.Client.ItemAsync(queue.ItemId, session.Lifetime); }
        catch (Exception ex) when (Errors.Expected(ex)) { }
        if (!Active || !ReferenceEquals(queue, Queue)) return;
        // The next episode of the group's (« Annuler » at the end of one, then Lecture on the next): put on at once.
        if (Together.Continues(current, item)) { _ = AskAsync(item, fromStart); return; }
        var name = current is null ? null : Together.TitleName(current);
        _offered = (item.Id, DateTimeOffset.UtcNow.AddSeconds(30));
        _shell.Notice(Together.ReplaceQuestion(name) + L(" Le groupe le regarde en ce moment.", " The group is watching it right now."), L("Remplacer", "Replace"), () => _ = AskAsync(item, fromStart), sticky: true);
    }
    private (string Id, DateTimeOffset Until)? _offered;
    /// <summary>
    /// The same title chosen again while « Remplacer » is offered for it (half a minute, the time the notice stays):
    /// that is the answer, as on Windows.
    /// </summary>
    public bool ConfirmReplace(MediaItem item, bool fromStart)
    {
        if (_offered is not { } offered || offered.Id != item.Id || DateTimeOffset.UtcNow > offered.Until) return false;
        _offered = null; _shell.HideNotice();
        _ = AskAsync(item, fromStart);
        return true;
    }
    /// <summary>« Créer un groupe » (<paramref name="made"/>) or « Rejoindre … »: done once Jellyfin says GroupJoined.</summary>
    /// <param name="quiet">Nothing said once in it (the player's « Invite » says what it did itself).</param>
    public async Task EnterAsync(Func<JellyfinClient, CancellationToken, Task> start, bool invite = false, bool made = false, bool quiet = false)
    {
        if (_shell.Session is not { } session) return;
        _made = made;
        var joined = _joined = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await start(session.Client, session.Lifetime);
            await Task.WhenAny(joined.Task, Task.Delay(TimeSpan.FromSeconds(6)));
            if (Group is null && ReferenceEquals(session, _shell.Session)) _shell.Notice(L("Jellyfin n’a pas répondu. Réessaie dans un instant.", "Jellyfin didn’t answer. Try again in a moment."));
            // A new group is empty: its invitation comes at once, the way to bring someone in.
            else if (Group is not null && invite) await InviteAsync();
            else if (Group is { } group && !_shell.InParty && !quiet) _shell.Notice(L($"Tu es dans « {group.GroupName} » : Lecture lance le titre pour tout le groupe, au même moment chez chacun.", $"You’re in “{group.GroupName}”: Play starts the title for the whole group, at the same moment for everyone."));
        }
        catch (UnauthorizedAccessException) { _shell.Notice(NoSyncPlay); }
        catch (Exception ex) when (Errors.Expected(ex)) { _shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
        finally { if (ReferenceEquals(_joined, joined)) _joined = null; }
    }
    /// <summary>
    /// « Inviter quelqu'un »: your party link (one link, anyone who opens it joins you), or without Mira's extension the
    /// group's mira:// link, opened by Mira. A Jellyfin on this Mac is given at its
    /// Tailscale address when there is one; another keeps the address this Mac reaches it at.
    /// </summary>
    public async Task InviteAsync()
    {
        // A friend's party guest invites nobody: the party's link is its host's.
        if (_shell.InParty) return;
        if (!Active || Group is not { } group || _session is not { } session) return;
        var server = session.Connection.Server;
        var here = Uri.TryCreate(server, UriKind.Absolute, out var uri) && LocalNetwork.IsThisPc(uri.Host);
        PartyLink? party = null;
        try { party = await session.Client.PartyAsync(ct: session.Lifetime); }
        catch (Exception ex) when (Errors.Expected(ex)) { }
        if (!ReferenceEquals(session, _shell.Session)) return;
        if (party is not null)
        {
            var lead = L("Envoie ce lien : qui l’ouvre te rejoint dans Mira, sur Windows, Mac ou iPhone.", "Send this link: whoever opens it joins you in Mira, on Windows, Mac or iPhone.");
            await InviteSheet.ShowAsync(_shell, lead, party.Link, Together.PartySteps(party.Said), warnLast: !party.Everywhere);
            return;
        }
        // No party link (a Jellyfin without Mira's extension): the group's mira:// link, and how to join it from Mira.
        var reached = Together.InviteServer(server, here, here ? LocalNetwork.ThisPcOnTailnet() : null, here ? LocalNetwork.ThisPc() : null);
        await InviteSheet.ShowAsync(_shell, L($"Ton ami rejoint « {group.GroupName} » depuis Mira, avec son compte de ce Jellyfin.", $"Your friend joins “{group.GroupName}” from Mira, with their account on this Jellyfin."),
            Together.AppLink(reached, group.GroupId, Together.GroupHost(group.GroupName)), Together.InviteSteps(reached));
    }
    /// <summary>The link « Invite » gives (<see cref="InviteAsync"/>): your party link, else the group's mira:// link; null out of a group.</summary>
    public async Task<string?> InviteLinkAsync()
    {
        if (_shell.InParty || !Active || Group is not { } group || _session is not { } session) return null;
        PartyLink? party = null;
        try { party = await session.Client.PartyAsync(ct: session.Lifetime); }
        catch (Exception ex) when (Errors.Expected(ex)) { }
        if (party is not null) return party.Link;
        var server = session.Connection.Server;
        var here = Uri.TryCreate(server, UriKind.Absolute, out var uri) && LocalNetwork.IsThisPc(uri.Host);
        return Together.AppLink(Together.InviteServer(server, here, here ? LocalNetwork.ThisPcOnTailnet() : null, here ? LocalNetwork.ThisPc() : null), group.GroupId, Together.GroupHost(group.GroupName));
    }
    /// <summary>The account Jellyfin does not let watch together (403 on its groups): Home asks no more.</summary>
    private Session? _refused;
    /// <summary>Jellyfin's groups for Home's line: none for an account Jellyfin refuses; null when it does not answer.</summary>
    public async Task<List<Together.Group>?> OpenGroupsAsync(Session session)
    {
        if (ReferenceEquals(session, _refused)) return [];
        try { return await session.Client.SyncGroupsAsync(session.Lifetime); }
        catch (UnauthorizedAccessException) { _refused = session; return []; }
        catch (Exception ex) when (Errors.Expected(ex)) { return null; }
    }
    public async Task LeaveAsync()
    {
        // A friend's party guest is there for the group only: leaving it is leaving the party.
        if (_shell.InParty) { await _shell.LeavePartyAsync(); return; }
        if (_session is { } session && ReferenceEquals(session, _shell.Session))
        {
            _leaving = true;
            try { await session.Client.SyncLeaveAsync(session.Lifetime); }
            catch (Exception ex) when (Errors.Expected(ex)) { }
            finally { _leaving = false; }
        }
        Gone();
    }
}
