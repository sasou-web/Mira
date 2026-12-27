using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// « Regarder ensemble »: Jellyfin's SyncPlay, as in Mira web (together.js). A group plays one title at the same moment
/// on each of its devices: Lecture puts a title on for the group, and pause, play, seeks and the next episode go to
/// Jellyfin, which tells each device what to do and when, on its clock (<see cref="Together"/>). One group at a time,
/// joined or left from the title page, joined from Home too (<see cref="ShowHomeGroup"/>), left from the player's ⋮.
/// Its messages come through Jellyfin's WebSocket.
/// Jellyfin lets a device go with its socket (Wi-Fi lost, the PC asleep): back, this PC joins the group again, or makes
/// it again under the same name when it made it and the group ended empty, so that the invitation sent still finds it.
/// In the player, a pill says what the group is doing (<see cref="UpdateGroupPill"/>).
/// </summary>
public partial class MainWindow
{
    private static string NoSyncPlay => L("Jellyfin ne permet pas à ce compte de regarder ensemble (tableau de bord → Utilisateurs → SyncPlay).", "Jellyfin doesn’t let this account watch together (Dashboard → Users → SyncPlay).");
    private Together.Group? _group;
    /// <summary>The group's title, as Jellyfin's last PlayQueue put it on.</summary>
    private Together.Entry? _groupQueue;
    /// <summary>Jellyfin's clock minus this PC's, in milliseconds.</summary>
    private long _groupOffset;
    private TaskCompletionSource? _groupJoined;
    private readonly DispatcherTimer _groupClock = new() { Interval = TimeSpan.FromMinutes(1) };
    // Arrow keys pressed in a row are one seek for the group.
    private readonly DispatcherTimer _groupSeekSoon = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _groupPlaySoon = new();
    private double _groupPlayAt;
    /// <summary>Loaded or moved for the group: Jellyfin hears « ready » once the picture is there.</summary>
    private bool _groupReadyPending;
    private DateTimeOffset? _groupStallSince;
    private bool _groupStalled;
    /// <summary>The player closed here: Jellyfin is told not to wait for this PC, or every seek would hold the others.</summary>
    private bool _groupAway;
    /// <summary>The title asked of the group when the episode before it counts as watched (credits skipped).</summary>
    private string? _groupCompletes;
    // In order: a Ready sent after its Buffering must arrive after it.
    private Task _groupSends = Task.CompletedTask;
    /// <summary>The group was made on this PC: made again if Jellyfin ends it (<see cref="Together.RejoinPlan"/>).</summary>
    private bool _groupMade;
    /// <summary>Back in the group: Jellyfin sends its title again, and holds the others until this PC is ready.</summary>
    private bool _groupRejoined;
    /// <summary>Going back to the group after Jellyfin let this PC go, once at a time.</summary>
    private Task? _groupRecovering;
    /// <summary>An invitation waited for (« Attendre »): its group joined once its host opens it.</summary>
    private CancellationTokenSource? _inviteWait;
    /// <summary>« Marc a rejoint le groupe », said by the player's pill until <see cref="_groupMemberUntil"/>.</summary>
    private string? _groupMember;
    private DateTimeOffset _groupMemberUntil;
    private bool _groupPillShown;
    /// <summary>What this PC sent the group and the commands it heard, by kind, while it runs (the together check reads them).</summary>
    private readonly Dictionary<string, int> _groupSent = [], _groupHeard = [];

    private bool InGroup => _group is not null && !_demo && _client is not null;
    private bool PlayingForGroup => InGroup && _playing && _groupQueue is { } queue && _session.Item?.Id == queue.ItemId;

    private void InitializeTogether()
    {
        _groupClock.Tick += async (_, _) => await SyncGroupClockAsync();
        _groupSeekSoon.Tick += (_, _) => { _groupSeekSoon.Stop(); if (PlayingForGroup) SendGroup("Seek", new JsonObject { ["PositionTicks"] = Ticks(_session.Position) }); };
        _groupPlaySoon.Tick += (_, _) => { _groupPlaySoon.Stop(); if (PlayingForGroup) { MoveForGroup(_groupPlayAt); QuietPause(false); AnchorGroupPlay(_groupPlayAt); } };
    }

    /// <summary>SyncPlayGroupUpdate and SyncPlayCommand of Jellyfin's WebSocket, on the UI thread.</summary>
    private void GroupMessage(JellyfinClient client, string type, JsonElement data)
    {
        if (!ReferenceEquals(client, _client) || _demo) return;
        if (type == "SyncPlayCommand") { GroupCommand(data); return; }
        var body = data.TryGetProperty("Data", out var d) ? d : default;
        var kind = data.TryGetProperty("Type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        GroupJournal.Add(GroupJournal.Update(kind, body, kind == "GroupJoined" && Together.ParseGroup(body) is { } joining ? joining.Participants.Count : null));
        switch (kind)
        {
            case "GroupJoined":
                if (Together.ParseGroup(body) is not { } group) return;
                // The same group again (back after a break): its title stays until Jellyfin sends it again. Jellyfin
                // takes this PC as a newcomer, which it does not tell to wait or not: said again with the title.
                var again = _group is { } was && Together.SameGroup(was.GroupId, group.GroupId);
                if (!again) { _groupQueue = null; _groupApps = []; }
                _groupRejoined = again && _groupQueue is not null; _groupAway = false;
                _group = group; _groupJoined?.TrySetResult(); _groupJoined = null;
                _groupClock.Start(); _ = SyncGroupClockAsync(); _ = ReadGroupAppsAsync(client); GroupChanged();
                if (!again && _groupMade) _ = ShareTitleAsync(client);
                break;
            case "UserJoined" or "UserLeft" when _group is not null:
                if (body.ValueKind == JsonValueKind.String && body.GetString() is { Length: > 0 } name) GroupMember(name, kind == "UserJoined");
                _ = RefreshGroupAsync(client); _ = ReadGroupAppsAsync(client);
                break;
            // Idle, Waiting (for a device to load), Paused or Playing: never who caused it (Together.GroupStatus).
            case "StateUpdate" when _group is not null:
                if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("State", out var state) && state.ValueKind == JsonValueKind.String)
                { _group = _group with { State = state.GetString()! }; GroupChanged(); }
                break;
            // Let go while this PC did not leave (a party's new link, the group closed): said in the player 6 s.
            case "GroupLeft":
                if (!_groupLeaving && _playing) _groupEndedUntil = DateTimeOffset.UtcNow + GroupChips.EndedFor;
                GroupGone();
                break;
            // Jellyfin let this PC go (its session ended): back in the group, or out of it when there is none to go back to.
            case "NotInGroup" or "GroupDoesNotExist":
                if (_group is null) GroupGone(); else RecoverGroup(client);
                break;
            case "LibraryAccessDenied": SetNotice(L("Un membre du groupe n’a pas accès à ce titre dans Jellyfin.", "Someone in the group can’t access this title in Jellyfin.")); break;
            case "PlayQueue": _ = GroupQueueAsync(client, body); break;
        }
    }
    /// <summary>Jellyfin names each account once, whatever its devices: its own list, rather than a count kept here.</summary>
    private async Task RefreshGroupAsync(JellyfinClient client)
    {
        if (_group is not { } group) return;
        try
        {
            if (await client.SyncGroupAsync(group.GroupId, _connectionLifetime.Token) is { } info && _group?.GroupId == info.GroupId)
            { _group = _group with { Participants = info.Participants }; GroupChanged(); }
        }
        catch (Exception ex) when (IsExpected(ex)) { }
    }
    /// <summary>Out of the group here (left, ended, signed out): the player plays on, alone.</summary>
    private void GroupGone(string? notice = null)
    {
        var was = _group is not null;
        if (was) GroupJournal.Add("out of the group");
        _group = null; _groupQueue = null; _groupApps = []; _groupOffset = 0; _groupAway = false; _groupReadyPending = false; _groupStallSince = null; _groupStalled = false; _groupCompletes = null;
        _groupMade = false; _groupRejoined = false;
        _groupClock.Stop(); _groupSeekSoon.Stop(); _groupPlaySoon.Stop(); EndGroupCatchup();
        _groupJoined?.TrySetResult(); _groupJoined = null;
        if (was) GroupChanged();
        if (notice is not null) SetNotice(notice);
    }
    private void GroupChanged()
    {
        ShowTogetherButton(); UpdateGroupPill(); ShowHomeGroup(); ShowGroupNav();
        // A party's guest whose group ended (its host closed it): waiting for the next one, as on arriving.
        if (InParty) { if (_group is null && _client is { } guest) _ = JoinPartyGroupAsync(guest); else ShowPartyState(); }
        // Out of a group: Home's line comes back with the groups as they are now (the one left may be over).
        if (_group?.GroupId != _homeGroupFor) { _homeGroupFor = _group?.GroupId; if (_group is null && _client is { } client) _ = LoadHomeGroupsAsync(client); }
        if (DetailOverlay.Visibility == Visibility.Visible && _detail is { } detail) ShowDetailPlayLabel(detail);
        if (PlayerOptionsPopup.IsOpen && MoreMenu.Visibility == Visibility.Visible) ShowGroupSection();
    }
    /// <summary>
    /// Someone came or went: said by the player's pill while a title plays (a message of the window would sit under the
    /// video), by a message otherwise. Mira minimized or behind another window, a Windows notification says who came;
    /// clicked, it brings Mira back where it was (the title page, ready for Lecture).
    /// </summary>
    private void GroupMember(string name, bool joined)
    {
        var said = Together.MemberText(name, joined);
        if (joined && _group is { } group && (WindowState == WindowState.Minimized || !IsActive))
            Toasts.Show(group.Label, said + ".", null, () => Dispatcher.BeginInvoke(RestoreFromWindows), "together", TimeSpan.FromHours(1));
        if (!_playing) { SetNotice(said + "."); return; }
        _groupMember = said; _groupMemberUntil = DateTimeOffset.UtcNow.AddSeconds(4);
        UpdateGroupPill();
    }
    /// <summary>
    /// The player's pill, top center: someone who came or went, a pause for the group, a message from another device, in
    /// sight whatever the controls do. Who is there and the group's wait are the chips', top right (<see cref="UpdateGroupChips"/>).
    /// </summary>
    private void UpdateGroupPill()
    {
        UpdateGroupChips();
        var paused = InGroup && _playing && !_miniPlayer && _group!.State == "Paused" ? Together.GroupStatus(_group, _client!.Connection.UserName).Text : null;
        // A message from another device (Jellyfin's remote control) goes in the same pill, in or out of a group.
        var said = _playing && !_miniPlayer && DateTimeOffset.UtcNow < _remoteSaidUntil ? _remoteSaid : InGroup && _playing && !_miniPlayer && DateTimeOffset.UtcNow < _groupMemberUntil ? _groupMember : null;
        var text = said ?? paused;
        if (text is not null && GroupPillText.Text != text) GroupPillText.Text = text;
        var show = text is not null;
        if (show != _groupPillShown)
        {
            _groupPillShown = show;
            if (show) Motion.Reveal(GroupPill, Motion.Normal, 6); else _ = Motion.HideAsync(GroupPill, Motion.Quick);
        }
        PlaceGroupPill();
    }
    /// <summary>Opened again after a break: Jellyfin may have let the session go, with its place in the group.</summary>
    private void RejoinGroup(JellyfinClient client) => RecoverGroup(client);
    /// <summary>
    /// Back in the group after Jellyfin let this PC go (its session ended with the WebSocket): joined again where it is,
    /// or made again under its name when this PC made it and it ended empty (<see cref="Together.RejoinPlan"/>). Out of
    /// it when there is none to go back to, or when Jellyfin twice says nothing; still in it while Jellyfin cannot be
    /// reached (the socket's next opening tries again).
    /// </summary>
    private void RecoverGroup(JellyfinClient client)
    {
        if (_group is not { } lost || !ReferenceEquals(client, _client) || _groupRecovering is { IsCompleted: false }) return;
        _groupRecovering = RecoverAsync();
        async Task RecoverAsync()
        {
            var ct = _connectionLifetime.Token;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var joined = _groupJoined = new(TaskCreationOptions.RunContinuationsAsynchronously);
                try
                {
                    var plan = Together.RejoinPlan(await client.SyncGroupsAsync(ct), lost, _groupMade);
                    if (!ReferenceEquals(client, _client) || !ReferenceEquals(_group, lost)) return;
                    if (plan is null) { GroupGone(L("Le groupe n’existe plus.", "The group no longer exists.")); return; }
                    await (plan.Join is { } id ? client.SyncJoinAsync(id, ct) : client.SyncNewAsync(plan.Create!, ct));
                    await Task.WhenAny(joined.Task, Task.Delay(TimeSpan.FromSeconds(6), ct));
                }
                catch (Exception ex) when (IsExpected(ex)) { return; }
                finally { if (ReferenceEquals(_groupJoined, joined)) _groupJoined = null; }
                if (!ReferenceEquals(_group, lost)) return;
            }
            GroupGone(L("Le groupe n’existe plus.", "The group no longer exists."));
        }
    }

    private async Task SyncGroupClockAsync()
    {
        if (_client is not { } client || _group is null) return;
        var samples = new List<Together.ClockSample>();
        for (var i = 0; i < 3; i++)
        {
            try { if (await client.UtcTimeAsync(_connectionLifetime.Token) is { } s) samples.Add(new(s.Sent, s.Received, s.ServerIn, s.ServerOut)); }
            catch (Exception ex) when (IsExpected(ex)) { break; }
        }
        if (Together.ClockOffset(samples) is not { } best || _group is null || !ReferenceEquals(client, _client)) return;
        _groupOffset = best.Offset;
        // Jellyfin waits for the slowest device of the group before it says when to play.
        SendGroup("Ping", new JsonObject { ["Ping"] = Math.Max(1, best.Trip) });
    }
    private void SendGroup(string what, JsonObject? body = null) => SendGroup(what, () => body);
    /// <summary>A request to the group, after the ones before it; its body made as it leaves (<see cref="Together.Report"/>).</summary>
    private void SendGroup(string what, Func<JsonObject?> body)
    {
        if (_group is null || _client is not { } client) return;
        _groupSent[what] = _groupSent.GetValueOrDefault(what) + 1;
        var ct = _connectionLifetime.Token;
        _groupSends = SendAfterAsync(_groupSends);
        async Task SendAfterAsync(Task previous)
        {
            await previous;
            var json = body();
            GroupJournal.Add(GroupJournal.Sent(what, json?["PositionTicks"]?.GetValue<long>(), json?["IsPlaying"]?.GetValue<bool>()));
            try { await client.SyncSendAsync(what, json, ct); }
            catch (Exception ex) when (IsExpected(ex)) { }
        }
    }
    /// <summary>This PC's state for the group's title: Buffering holds the others, Ready lets them go.</summary>
    private void GroupReport(string what, double seconds, bool playing)
    {
        if (_groupQueue is not { } queue) return;
        // Playing, it is where it is as the request leaves, not where it was when asked.
        SendGroup(what, () => Together.Report(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + _groupOffset,
            playing && _loaded && _mpv is { } mpv && !mpv.Flag("pause") && !mpv.Flag("paused-for-cache") && _session.Item?.Id == queue.ItemId ? mpv.Number("time-pos", seconds) : seconds, playing, queue.PlaylistItemId));
    }
    private void SetGroupAway(bool away)
    {
        if (_group is null || _groupAway == away) return;
        _groupAway = away;
        SendGroup("SetIgnoreWait", new JsonObject { ["IgnoreWait"] = away });
    }
    private static long Ticks(double seconds) => (long)Math.Round(Math.Max(0, seconds) * 1e7);

    /// <summary>The group's title: put on here too, paused where it starts until Jellyfin says when to play.</summary>
    private async Task GroupQueueAsync(JellyfinClient client, JsonElement data)
    {
        // A member's « Annuler » (Together.StayModes): the same title, which stays on.
        if (Together.StaysOn(data) is { } stays) { GroupStays(stays); return; }
        if (Together.QueueItem(data) is not { } next) { if (_groupQueue is not null) { _groupQueue = null; GroupChanged(); } return; }
        var same = _groupQueue?.PlaylistItemId == next.PlaylistItemId;
        // Shuffle, repeat or the list changed around the same title: nothing to load again. Unless this PC is back in the
        // group: Jellyfin holds the others until it is ready there, or told that its player is closed.
        if (same && !_groupRejoined) return;
        _groupRejoined = false;
        _groupQueue = next;
        // Lecture's label on the title page says whether it joins the group's title or replaces it.
        if (!same) GroupChanged();
        if (same && !(_playing && _session.Item?.Id == next.ItemId)) { SetGroupAway(true); return; }
        SetGroupAway(false);
        var start = next.StartTicks / 1e7;
        GroupReport("Buffering", start, false);
        if (_playing && _loaded && _session.Item?.Id == next.ItemId)
        {
            // The same title put on again by another device: it waits there with the others.
            QuietPause(true);
            if (!MoveForGroup(start, ready: true, paused: true)) GroupReport("Ready", start, false);
            return;
        }
        try
        {
            var item = await client.ItemAsync(next.ItemId, _connectionLifetime.Token);
            for (var i = 0; _playBusy && i < 50; i++) await Task.Delay(100);
            // Another title asked meanwhile, or another account.
            if (!ReferenceEquals(client, _client) || _groupQueue?.PlaylistItemId != next.PlaylistItemId) return;
            // The episode that ended here already opened it, for the group (AskGroupAsync).
            if (_playing && _session.Item?.Id == item.Id) return;
            var completes = _groupCompletes == item.Id; _groupCompletes = null;
            await PlayAsync(item, keepMini: _playing && _miniPlayer, completePrevious: completes, groupStart: next.StartTicks);
        }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); }
    }
    /// <summary>
    /// A group made while a title plays here (from its page, the mini-player under it): that title becomes the group's,
    /// from where it is, paused if it was. Otherwise the group stays empty, and whoever joins gets nothing until the title
    /// is started again (Jellyfin sends a newcomer the group's title only). Jellyfin answers with a PlayQueue of this
    /// title, which waits here a moment for the group (GroupQueueAsync), then goes on.
    /// </summary>
    private async Task ShareTitleAsync(JellyfinClient client)
    {
        if (!InGroup || _groupQueue is not null || !_playing || !_loaded || _mpv is null || _session.Item is not { } item) return;
        var paused = _mpv.Flag("pause");
        try
        {
            await client.SyncQueueAsync(item.Id, Ticks(_mpv.Number("time-pos", _session.Position)), _connectionLifetime.Token);
            // Jellyfin plays a new title for the group once everyone is ready: asked to wait paused instead.
            if (paused) SendGroup("Pause");
        }
        catch (UnauthorizedAccessException) { SetNotice(NoSyncPlay); }
        catch (Exception ex) when (IsExpected(ex)) { }
    }
    /// <summary>
    /// Lecture in a group: Jellyfin puts the title on for every device, this one included (GroupQueueAsync). True when
    /// the group took it, or when it asks first (<paramref name="chosen"/> on a page while the group has another title
    /// on); false when it plays here, at the group's title the player had left.
    /// </summary>
    private async Task<bool> AskGroupAsync(MediaItem item, bool fromStart, bool completePrevious, bool chosen)
    {
        // The same title chosen again while « Remplacer » is offered for it: that is the answer.
        if (chosen && _replaceOffered is { } offered && offered.Id == item.Id && DateTimeOffset.UtcNow <= offered.Until) { _replaceOffered = null; HideNotice(); }
        else if (chosen && Together.AsksToReplace(_group, _groupQueue, item.Id)) { _ = OfferReplaceAsync(item, fromStart); return true; }
        if (_groupQueue?.ItemId == item.Id)
        {
            // Every device reaches the end of an episode: the next one is put on once. The player closed on the
            // group's title opens again where the group is (Jellyfin moves it there once it is ready).
            if (_session.Item?.Id == item.Id && _playing) return true;
            return false;
        }
        var start = PlaybackSession.StartAt(item, remember: _settings.RememberPosition && !fromStart, back: _settings.ResumeBack);
        if (completePrevious) _groupCompletes = item.Id;
        try { await _client!.SyncQueueAsync(item.Id, Ticks(start), _connectionLifetime.Token); }
        catch (UnauthorizedAccessException) { SetNotice(NoSyncPlay); }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); }
        // An episode that ended waits in the player for the next one, unless Jellyfin never sends it.
        if (PlayerShell.Visibility == Visibility.Visible && !_playing) { SetPlayerLoading(true); _ = LeaveEmptyPlayerAsync(); }
        return true;
    }
    /// <summary>
    /// « Remplacer « Dune » pour tout le groupe ? », with « Remplacer »: the title the group has on (named by one request)
    /// is replaced for everyone only once asked.
    /// </summary>
    private (string Id, DateTimeOffset Until)? _replaceOffered;
    private async Task OfferReplaceAsync(MediaItem item, bool fromStart)
    {
        if (_client is not { } client || _groupQueue is not { } queue) return;
        MediaItem? current = null;
        try { current = await client.ItemAsync(queue.ItemId, _connectionLifetime.Token); }
        catch (Exception ex) when (IsExpected(ex)) { }
        if (!ReferenceEquals(client, _client) || !ReferenceEquals(queue, _groupQueue) || _group is null) return;
        _replaceOffered = (item.Id, DateTimeOffset.UtcNow.AddMinutes(2));
        // The next episode of the group's (« Annuler » at the end of one, then Lecture on the next): put on at once.
        if (Together.Continues(current, item)) { _ = PlayAsync(item, fromStart: fromStart); return; }
        var name = current is null ? null : Together.TitleName(current);
        SetNotice(Together.ReplaceQuestion(name) + L(" Le groupe le regarde en ce moment.", " The group is watching it right now."), L("Remplacer", "Replace"), () => _ = PlayAsync(item, fromStart: fromStart));
    }
    private async Task LeaveEmptyPlayerAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(8));
        if (!_playing && !_playBusy && PlayerShell.Visibility == Visibility.Visible && !PlayerErrorShown) { SetPlayerLoading(false); ReturnToLibrary(); }
    }

    /// <summary>A command of the group, for the title playing here only: the Stop sent on joining names none.</summary>
    private void GroupCommand(JsonElement data)
    {
        if (!PlayingForGroup || _groupQueue is not { } queue || _mpv is null) return;
        if (!data.TryGetProperty("PlaylistItemId", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() != queue.PlaylistItemId) return;
        if (Together.CommandPlan(data, _groupOffset, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) is not { } plan) return;
        _groupHeard[plan.Action] = _groupHeard.GetValueOrDefault(plan.Action) + 1;
        GroupJournal.Add(GroupJournal.Heard(plan));
        _groupPlaySoon.Stop();
        switch (plan.Action)
        {
            case "play":
                _groupPlayAt = plan.Position;
                if (plan.Wait > 0) { _groupPlaySoon.Interval = TimeSpan.FromMilliseconds(plan.Wait); _groupPlaySoon.Start(); }
                else { MoveForGroup(plan.Position); QuietPause(false); AnchorGroupPlay(plan.Position); }
                break;
            case "pause": EndGroupCatchup(); QuietPause(true); MoveForGroup(plan.Position, paused: true); break;
            case "seek":
                EndGroupCatchup(); QuietPause(true);
                if (!MoveForGroup(plan.Position, ready: true, paused: true)) GroupReport("Ready", plan.Position, false);
                break;
            case "stop": _ = StopForGroupAsync(); break;
        }
    }
    private async Task StopForGroupAsync()
    {
        if (!_playing) return;
        await StopPlaybackAsync(); ReturnToLibrary();
        if (!_demo) await RefreshAsync(quiet: true);
    }
    /// <summary>Paused or played for the group: not a press of this PC's to send it back.</summary>
    private void QuietPause(bool pause)
    {
        if (_mpv is null) return;
        _mpv.Set("pause", pause ? "yes" : "no"); _session.Paused = pause; ShowPauseState(pause);
        SeekBar.SetPlayback(_session.Position, _session.Duration, !pause, _mpv.Number("speed", 1)); UpdateWindowsPlayback();
    }
    /// <summary>To where the group is, when it is far enough to be seen; true when it moves.</summary>
    private bool MoveForGroup(double seconds, bool ready = false, bool paused = false)
    {
        if (_mpv is null || !_loaded || !Together.NeedsSeek(_mpv.Number("time-pos", _session.Position), seconds, paused)) return false;
        if (!TryCommand("seek", seconds.ToString(CultureInfo.InvariantCulture), "absolute+exact")) return false;
        _groupReadyPending |= ready; HoldPosition(seconds);
        return true;
    }

    /// <summary>
    /// mpv played again after a load or a seek: ready for the group when it waits for this PC. Never a seek to send: mpv
    /// restarts too after a seek the group asked for (late on a slow stream), an audio track changed or the stream opened
    /// again, and each one sent back would pause the whole group, move it, and start it again, in a loop when a device is
    /// slow to seek. The group follows the seeks of this PC's own controls only (<see cref="SeekedForGroup"/>).
    /// </summary>
    private void GroupRestarted()
    {
        if (!PlayingForGroup || _mpv is null || !_groupReadyPending) return;
        _groupReadyPending = false;
        var (position, playing) = (_mpv.Number("time-pos", _session.Position), !_mpv.Flag("pause"));
        GroupReport("Ready", position, playing);
        if (playing) GroupRecovered(position);
    }
    /// <summary>
    /// Ready again while it plays (its stream opened again, a stall over): Jellyfin starts the others where this PC is
    /// and tells it nothing (Unpause to all the others only, WaitingGroupState), so the group plays from here, now. Without
    /// it, no catching up until the next pause or seek: a later stall under 1.5 s, or a player a little slow, left this PC
    /// behind for good (together lab, 2026-12-20: 4.2 s behind, never caught up).
    /// </summary>
    private void GroupRecovered(double position) => AnchorGroupPlay(position);
    /// <summary>Moved here (the bar released, the keys, « Passer l’intro », a tenth, Windows' media controls): the group follows, once the keys stop.</summary>
    private void SeekedForGroup()
    {
        if (!PlayingForGroup || !_loaded) return;
        EndGroupCatchup(); _groupSeekSoon.Stop(); _groupSeekSoon.Start();
    }
    /// <summary>Paused or played here (button, Espace, media keys, the timer): the group does it, at the same moment.</summary>
    private void GroupPauseChanged(bool paused)
    {
        if (!PlayingForGroup || !_loaded) return;
        if (paused) { SendGroup("Pause"); return; }
        QuietPause(true); SendGroup("Unpause");
    }
    /// <summary>
    /// Waiting for data more than a moment while it plays: the others wait too, then all go on together. Not while the
    /// group already waits for this PC (loaded or moved for it: its Ready comes with the picture), nor paused.
    /// </summary>
    private void WatchGroupStall()
    {
        if (!PlayingForGroup || !_loaded || _mpv is null) return;
        // A seek that does not end (a jump to catch up, on a slow stream) waits for data too: mpv says « seeking » then, not
        // « paused-for-cache » (together lab, 2026-12-20: 9 s stuck after a jump, the group never told, then 8 s behind).
        if ((_mpv.Flag("paused-for-cache") || _mpv.Flag("seeking")) && (_groupStalled || !_groupReadyPending && !_mpv.Flag("pause")))
        {
            _groupStallSince ??= DateTimeOffset.UtcNow;
            if (!_groupStalled && DateTimeOffset.UtcNow - _groupStallSince > TimeSpan.FromSeconds(1.5)) { _groupStalled = true; EndGroupCatchup(); GroupReport("Buffering", _session.Position, true); }
            return;
        }
        _groupStallSince = null;
        if (_groupStalled)
        {
            _groupStalled = false;
            var playing = !_mpv.Flag("pause");
            GroupReport("Ready", _session.Position, playing);
            if (playing) GroupRecovered(_session.Position);
        }
    }

    /// <summary>The title page's button: « Regarder ensemble », or the group this PC is in.</summary>
    private void ShowTogetherButton()
    {
        TogetherButton.Visibility = _demo || Unseen(_detail) ? Visibility.Collapsed : Visibility.Visible;
        if (_group is not { } group)
        {
            SetActionLabel(TogetherButton, "users", L("Regarder ensemble", "Watch together"));
            TogetherButton.ToolTip = L("Regarder ce titre au même moment que d’autres comptes de ce Jellyfin, chacun chez soi", "Watch this title at the same moment as other accounts on this Jellyfin, each at home");
            TogetherButton.ClearValue(AutomationProperties.NameProperty);
            return;
        }
        // In a group: its count and a live dot; the Narrator says the group and what a click does.
        var label = ActionLabel("users", L("En groupe · ", "In a group · ") + Together.People(Math.Max(1, group.Participants.Count))); label.Children.Add(LiveDot());
        TogetherButton.Content = label;
        var tip = L($"En groupe · {Together.GroupText(group)}. Clique pour inviter ou quitter le groupe", $"In a group · {Together.GroupText(group)}. Click to invite or leave the group");
        TogetherButton.ToolTip = tip; AutomationProperties.SetName(TogetherButton, tip);
    }
    private async void Together_Click(object sender, RoutedEventArgs e)
    {
        if (_client is not { } client || _demo) return;
        var menu = new ContextMenu { PlacementTarget = TogetherButton, Placement = PlacementMode.Bottom };
        if (_group is { } group)
        {
            menu.Items.Add(new MenuItem { Header = Together.GroupText(group) + (group.Participants.Count > 0 ? L(" : ", ": ") + string.Join(", ", group.Participants) : ""), Tag = "users", IsEnabled = false });
            menu.Items.Add(MenuAction(L("Inviter quelqu’un…", "Invite someone…"), "link", () => { ShowInvite(); return Task.CompletedTask; }));
            menu.Items.Add(MenuAction(L("Quitter le groupe", "Leave the group"), "close", LeaveGroupAsync));
        }
        else
        {
            List<Together.Group> groups;
            // A few seconds at most: with Jellyfin silent (away from home, Tailscale off) the click said nothing until the
            // request ran out of time, and the menu then opened over whatever app was in front by then.
            var lifetime = _connectionLifetime.Token;
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            wait.CancelAfter(TimeSpan.FromSeconds(5));
            try { groups = await client.SyncGroupsAsync(wait.Token); }
            catch (UnauthorizedAccessException) { SetNotice(NoSyncPlay); return; }
            catch (Exception ex) when (IsExpected(ex)) { if (!lifetime.IsCancellationRequested) SetError(Friendly(ex)); return; }
            if (!ReferenceEquals(client, _client) || DetailOverlay.Visibility != Visibility.Visible || !IsActive) return;
            foreach (var g in groups)
                menu.Items.Add(MenuAction(L($"Rejoindre « {g.Label} » · {Together.People(Math.Max(1, g.Participants.Count))}", $"Join “{g.Label}” · {Together.People(Math.Max(1, g.Participants.Count))}"), "users", () => EnterGroupAsync(c => c.SyncJoinAsync(g.GroupId), invite: false)));
            if (groups.Count > 0) menu.Items.Add(new Separator());
            menu.Items.Add(MenuAction(L("Créer un groupe et inviter…", "Create a group and invite…"), "plus", () => EnterGroupAsync(c => c.SyncNewAsync(Together.GroupName(c.Connection.UserName)), invite: true, made: true)));
        }
        menu.IsOpen = true;
    }
    /// <summary>
    /// « Créer un groupe » (<paramref name="made"/>, then its invitation: a new group is empty) or « Rejoindre … »: done
    /// once Jellyfin says GroupJoined.
    /// </summary>
    /// <param name="quiet">Nothing said once in it (the player's « Inviter » says what it did itself).</param>
    private async Task EnterGroupAsync(Func<JellyfinClient, Task> start, bool invite, bool made = false, bool quiet = false)
    {
        if (_client is not { } client) return;
        _inviteWait?.Cancel(); _inviteWait = null;
        _groupMade = made;
        var joined = _groupJoined = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await start(client);
            await Task.WhenAny(joined.Task, Task.Delay(TimeSpan.FromSeconds(6)));
            if (_group is null && ReferenceEquals(client, _client)) SetNotice(L("Jellyfin n’a pas répondu. Réessaie dans un instant.", "Jellyfin didn’t answer. Try again in a moment."));
            else if (_group is { } group && invite) ShowInvite();
            else if (_group is { } joinedGroup && !InParty && !quiet) SetNotice(L($"Tu es dans « {joinedGroup.Label} » : Regarder lance le titre pour tout le groupe, au même moment chez chacun.", $"You’re in “{joinedGroup.Label}”: Watch starts the title for the whole group, at the same moment for everyone."));
        }
        catch (UnauthorizedAccessException) { SetNotice(NoSyncPlay); }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); }
        finally { if (ReferenceEquals(_groupJoined, joined)) _groupJoined = null; }
    }
    private async Task LeaveGroupAsync()
    {
        // A party's guest is there for its group only: out of it is out of the party.
        if (InParty) { await LeavePartyAsync(); return; }
        if (_client is { } client)
        {
            _groupLeaving = true;
            try { await client.SyncLeaveAsync(_connectionLifetime.Token); }
            catch (Exception ex) when (IsExpected(ex)) { }
            finally { _groupLeaving = false; }
        }
        GroupGone();
    }
    /// <summary>
    /// « Inviter quelqu'un »: until the extension gives the party link (<see cref="ShowPartyAsync"/>), and on a Jellyfin
    /// without it, the group's mira:// link and how a friend joins from Mira with an account of this Jellyfin. A Jellyfin
    /// on this PC is given at its Tailscale address when there is one: a friend reaches it at home and away.
    /// </summary>
    private void ShowInvite()
    {
        // A friend's party guest invites nobody: the party's link is its host's.
        if (InParty || _group is not { } group || _client is not { } client) return;
        var server = ReachableServer(client);
        InviteLead.Text = L($"Ton ami rejoint « {group.Label} » depuis Mira, avec son compte de ce Jellyfin.", $"Your friend joins “{group.Label}” from Mira, with their account on this Jellyfin.");
        InviteLink.Text = Together.AppLink(server, group.GroupId, Together.GroupHost(group.GroupName));
        InviteSteps.Children.Clear();
        var steps = Together.InviteSteps(server);
        for (var i = 0; i < steps.Count; i++)
            InviteSteps.Children.Add(new TextBlock { Text = $"{i + 1}. {steps[i]}", FontSize = 13, LineHeight = 19, Foreground = Palette.Get("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        InviteCopy.Content = ActionLabel("link", L("Copier le lien", "Copy link"));
        RememberFocus(ref _inviteOrigin, InviteOverlay);
        Motion.Reveal(InviteOverlay, Motion.Slow, 0); Motion.Reveal(InviteCard, Motion.Slow, 16);
        InviteAddFriend.Visibility = Visibility.Collapsed; InviteGuestLink.Visibility = Visibility.Collapsed;
        _ = ShowPartyAsync(client);
        _ = Dispatcher.BeginInvoke(() => InviteCopy.Focus(), DispatcherPriority.Input);
    }
    /// <summary>
    /// The invitation as your party link once the extension gives it (one link, anyone who opens it joins you); an older
    /// extension, or none for this account, keeps the group's link and « Ajouter un ami ».
    /// </summary>
    private async Task ShowPartyAsync(JellyfinClient client, bool opened = false)
    {
        PartyLink? party = null;
        try { party = await client.PartyAsync(ct: _connectionLifetime.Token); }
        catch (Exception ex) when (IsExpected(ex)) { }
        if (!ReferenceEquals(client, _client) || InviteOverlay.Visibility != Visibility.Visible) return;
        if (party is null) { await ShowInviteAddFriendAsync(client); return; }
        InviteLead.Text = L("Envoie ce lien : qui l’ouvre te rejoint dans Mira, sur Windows, Mac ou iPhone.", "Send this link: whoever opens it joins you in Mira, on Windows, Mac or iPhone.");
        InviteLink.Text = party.Link;
        InviteSteps.Children.Clear();
        var steps = Together.PartySteps(party.Said);
        for (var i = 0; i < steps.Count; i++)
            InviteSteps.Children.Add(new TextBlock { Text = $"{i + 1}. {steps[i]}", FontSize = 13, LineHeight = 19, Foreground = Palette.Get(!party.Everywhere && i == steps.Count - 1 ? "Warning" : "Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        if (party.Everywhere) return;
        // On the PC of Jellyfin, Funnel opens by itself (again, when it went off), and the link that works everywhere replaces this one.
        if (!opened && await KeepFunnelOpenAsync(client, _connectionLifetime.Token))
        {
            await ShowPartyAsync(client, opened: true);
            return;
        }
        InviteGuestLink.Content = L("Faire marcher le lien partout", "Make the link work everywhere");
        InviteGuestLink.ToolTip = L("Tailscale Funnel, dans les réglages de Mira", "Tailscale Funnel, in Mira’s settings");
        InviteGuestLink.Visibility = Visibility.Visible;
    }
    /// <summary>
    /// Where a friend reaches this Jellyfin: on this PC, its Tailscale address when there is one (at home and away),
    /// else its address at home; another server, the account's own address.
    /// </summary>
    private static string ReachableServer(JellyfinClient client)
    {
        var server = client.Connection.Server;
        var here = Uri.TryCreate(server, UriKind.Absolute, out var uri) && LocalNetwork.IsThisPc(uri.Host);
        return Together.InviteServer(server, here, here ? LocalNetwork.ThisPcOnTailnet() : null, here ? LocalNetwork.ThisPc() : null).TrimEnd('/');
    }
    private void InviteCopy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(InviteLink.Text); SetDone(L("Lien copié : envoie-le à ton ami.", "Link copied: send it to your friend.")); }
        catch (System.Runtime.InteropServices.ExternalException) { SetNotice(L("Le presse-papiers est occupé : réessaie.", "The clipboard is busy: try again.")); }
    }
    private async void InviteClose_Click(object sender, RoutedEventArgs e) => await CloseInviteAsync();
    /// <summary>Opened from a title page or from the rail's group, on any page: the keyboard back on that button.</summary>
    private async Task CloseInviteAsync() { await Motion.HideAsync(InviteOverlay); GiveFocusBack(ref _inviteOrigin); }
    /// <summary>An invitation opened in Mira (a mira:// link), kept until an account of a Jellyfin is open to answer it.</summary>
    private Together.Invitation? _invite;
    /// <summary>
    /// « Ouvrir dans Mira » of Mira web (a mira:// link, App): once signed in, Mira asks before joining the group
    /// (« Rejoindre »); not signed in yet, the sign-in form gets the invitation's Jellyfin.
    /// </summary>
    internal void OpenLink(string text)
    {
        _shownForLink = true;
        // Back from AniList or MyAnimeList: what it carries goes straight to the server, never written anywhere.
        if (Mira.Core.AnimeLists.AnimeReturn.Read(text) is { } signedIn) { _ = FinishAnimeSignInAsync(signedIn); return; }
        if (Mira.Core.Family.HomeLink.IsHomeLink(text)) { OpenHomeLink(text); return; }
        if (Together.ParseAppLink(text) is not { } invite) { SetNotice(L("Mira ne sait pas ouvrir ce lien.", "Mira can’t open this link.")); return; }
        _inviteWait?.Cancel(); _inviteWait = null;
        _invite = invite;
        _ = OfferInviteAsync();
    }
    private async Task OfferInviteAsync()
    {
        if (_invite is not { } invite) return;
        if (invite.Party is { } code)
        {
            await OfferPartyAsync(invite, code);
            return;
        }
        if (_client is not { } client || _demo)
        {
            if (LoginOverlay.Visibility != Visibility.Visible) return;
            ServerBox.Text = invite.Server; ShowSignInForm();
            SetNotice(Together.SignInToJoin);
            return;
        }
        // Jellyfin says GroupJoined through the WebSocket: open first, or the answer would go unheard.
        for (var i = 0; !_listening && i < 40 && ReferenceEquals(client, _client); i++) await Task.Delay(250);
        if (!ReferenceEquals(client, _client) || !ReferenceEquals(_invite, invite)) return;
        _invite = null;
        List<Together.Group> groups;
        try { groups = await client.SyncGroupsAsync(_connectionLifetime.Token); }
        catch (UnauthorizedAccessException) { SetNotice(NoSyncPlay); return; }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); return; }
        if (!ReferenceEquals(client, _client)) return;
        var answer = Together.Answer(invite, groups, client.Connection.Server, _group?.GroupId);
        RestoreFromWindows();
        if (answer is { Kind: Together.InviteKind.Join, Group: { } group })
            SetNotice(answer.Text, L("Rejoindre", "Join"), () => _ = EnterGroupAsync(c => c.SyncJoinAsync(group.GroupId), invite: false));
        else if (answer.Kind == Together.InviteKind.Waiting)
            SetNotice(answer.Text, L("Attendre", "Wait"), () => WaitForInvite(client, invite));
        else SetNotice(answer.Text);
    }
    /// <summary>
    /// A party link (mira://party/…, from its page): on the Jellyfin this app is signed in to, straight into the host's
    /// group, or waiting for it to open; anywhere else (another Jellyfin, no account here), Mira as its guest
    /// (MainWindow.Party.cs).
    /// </summary>
    private async Task OfferPartyAsync(Together.Invitation invite, string code)
    {
        if (OwnClient is not { } client || _demo)
        {
            if (LoginOverlay.Visibility != Visibility.Visible && _client is null) return;
            _invite = null;
            await AskPartyAsync(invite.Server, code);
            return;
        }
        for (var i = 0; !_listening && i < 40 && ReferenceEquals(client, _client); i++) await Task.Delay(250);
        if (!ReferenceEquals(client, _client) || !ReferenceEquals(_invite, invite)) return;
        _invite = null;
        string? host;
        // Not answered by this app's own Jellyfin: the party is on its own server anyway.
        try { host = await client.PartyHostAsync(code, _connectionLifetime.Token); }
        catch (Exception ex) when (IsExpected(ex)) { host = null; }
        if (!ReferenceEquals(client, _client)) return;
        RestoreFromWindows();
        if (host is null) { await AskPartyAsync(invite.Server, code); return; }
        if (host == client.Connection.UserName) { SetNotice(L("C’est ton propre lien de party : envoie-le à ceux qui veulent te rejoindre.", "This is your own party link: send it to whoever wants to join you.")); return; }
        var party = Together.PartyInvitation(client.Connection.Server, host);
        List<Together.Group> groups;
        try { groups = await client.SyncGroupsAsync(_connectionLifetime.Token); }
        catch (UnauthorizedAccessException) { SetNotice(NoSyncPlay); return; }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); return; }
        if (!ReferenceEquals(client, _client)) return;
        var answer = Together.Answer(party, groups, client.Connection.Server, _group?.GroupId);
        if (answer is { Kind: Together.InviteKind.Join, Group: { } group }) await EnterGroupAsync(c => c.SyncJoinAsync(group.GroupId), invite: false);
        else if (answer.Kind == Together.InviteKind.Waiting) WaitForInvite(client, party);
        else SetNotice(answer.Text);
    }
    /// <summary>
    /// « Attendre »: the group of an invitation joined as soon as its host opens it (Jellyfin's groups read every few
    /// seconds, three hours at most), unless another group, another invitation or another account comes first.
    /// </summary>
    private void WaitForInvite(JellyfinClient client, Together.Invitation invite)
    {
        if (!ReferenceEquals(client, _client)) return;
        _inviteWait?.Cancel();
        var wait = _inviteWait = CancellationTokenSource.CreateLinkedTokenSource(_connectionLifetime.Token);
        wait.CancelAfter(TimeSpan.FromHours(3));
        SetNotice(Together.WaitingLead, L("Annuler", "Cancel"), () => wait.Cancel(), sticky: false);
        _ = WaitAsync();
        async Task WaitAsync()
        {
            Together.Group group;
            try { group = await Together.WaitForGroupAsync(ReadAsync, invite, TimeSpan.FromSeconds(4), wait.Token); }
            catch (OperationCanceledException) { return; }
            if (!ReferenceEquals(_inviteWait, wait) || !ReferenceEquals(client, _client)) return;
            _inviteWait = null; WithdrawNotice(Together.WaitingLead);
            if (_group is not null) return;
            RestoreFromWindows();
            await EnterGroupAsync(c => c.SyncJoinAsync(group.GroupId), invite: false);
        }
        async Task<IReadOnlyList<Together.Group>?> ReadAsync(CancellationToken ct)
        {
            try { return await client.SyncGroupsAsync(ct); }
            catch (UnauthorizedAccessException) { SetNotice(NoSyncPlay); wait.Cancel(); return null; }
            catch (Exception ex) when (IsExpected(ex) && !ct.IsCancellationRequested) { return null; }
        }
    }
    /// <summary>Jellyfin's groups as Home last read them, for the account that read them.</summary>
    private (JellyfinClient? Client, List<Together.Group> Groups) _homeGroups = (null, []);
    /// <summary>The account Jellyfin does not let watch together (403 on its groups): Home asks no more.</summary>
    private JellyfinClient? _homeGroupsRefused;
    /// <summary>The group this PC was in when Home last showed its line.</summary>
    private string? _homeGroupFor;
    /// <summary>
    /// Home's line, as in Mira web: Jellyfin's groups read at each refresh of Home (<see cref="RefreshAsync"/>) and when
    /// this PC leaves a group; none for an account Jellyfin refuses, asked again only once signed in again.
    /// </summary>
    private async Task LoadHomeGroupsAsync(JellyfinClient client)
    {
        if (_demo || ReferenceEquals(client, _homeGroupsRefused)) return;
        List<Together.Group> groups;
        try { groups = await client.SyncGroupsAsync(_connectionLifetime.Token); }
        catch (UnauthorizedAccessException) { _homeGroupsRefused = client; groups = []; }
        catch (Exception ex) when (IsExpected(ex)) { return; }
        if (!ReferenceEquals(client, _client)) return;
        _homeGroups = (client, groups); ShowHomeGroup();
    }
    /// <summary>The group joined, and its title put on here once it plays one (GroupQueueAsync).</summary>
    private async void HomeGroupJoin_Click(object sender, RoutedEventArgs e)
    {
        if (_homeGroupBusy || _client is not { } client || HomeGroupJoin.Tag is not string id) return;
        // Busy, not disabled: a disabled button would lose the keyboard's focus.
        _homeGroupBusy = true;
        try
        {
            // It may have ended since Home read it: Jellyfin would answer a join with nothing to say.
            List<Together.Group> groups;
            try { groups = await client.SyncGroupsAsync(_connectionLifetime.Token); }
            catch (UnauthorizedAccessException) { SetNotice(NoSyncPlay); return; }
            catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); return; }
            if (!ReferenceEquals(client, _client)) return;
            _homeGroups = (client, groups); ShowHomeGroup();
            if (groups.FirstOrDefault(g => Together.SameGroup(g.GroupId, id)) is not { } group) { SetNotice(L("Ce groupe n’existe plus.", "This group no longer exists.")); return; }
            await EnterGroupAsync(c => c.SyncJoinAsync(group.GroupId), invite: false);
        }
        finally { _homeGroupBusy = false; }
    }

    /// <summary>
    /// The rail's group button, above the Guide: in sight on every page while this PC is in a group, with how many are in
    /// it (Jellyfin names each account once). Clicked: who is in it, each with their Mira, its title, « Inviter » and « Quitter ».
    /// </summary>
    private void ShowGroupNav()
    {
        if (!InGroup || _group is not { } group) { GroupNav.Visibility = Visibility.Collapsed; return; }
        GroupNavCountText.Text = Together.CountText(group);
        var said = Together.IndicatorText(group, _client!.Connection.UserName);
        GroupNav.ToolTip = said; System.Windows.Automation.AutomationProperties.SetName(GroupNav, said);
        GroupNav.Visibility = Visibility.Visible;
    }
    private async void GroupNav_Click(object sender, RoutedEventArgs e)
    {
        if (!InGroup || _group is not { } group || _client is not { } client) return;
        // Each one's Mira not known (the request as this PC entered did not go through): asked again, for a moment.
        var apps = _groupApps.Count == 0 ? ReadGroupAppsAsync(client) : Task.CompletedTask;
        // The group's title, named: one request, skipped when Jellyfin is slow to answer.
        MediaItem? title = null; var waited = false;
        if (_groupQueue is { } queue && !(_playing && _session.Item?.Id == queue.ItemId))
        {
            waited = true;
            try { title = await client.ItemAsync(queue.ItemId, _connectionLifetime.Token).WaitAsync(TimeSpan.FromSeconds(3)); }
            catch (Exception ex) when (ex is TimeoutException || IsExpected(ex)) { }
        }
        if (!apps.IsCompleted) { waited = true; await Task.WhenAny(apps, Task.Delay(1000)); }
        // Left meanwhile, or another account: nothing to show. Mira left for another app meanwhile: no menu over it
        // (as « Watch together »'s list of groups).
        if (!ReferenceEquals(client, _client) || _group is null || waited && !IsActive) return;
        group = _group;
        var menu = new ContextMenu { PlacementTarget = GroupNav, Placement = PlacementMode.Right, HorizontalOffset = 8 };
        AddGroupPeople(menu, group);
        if (Together.GroupStatus(group, client.Connection.UserName) is { Alert: true } status) menu.Items.Add(new MenuItem { Header = status.Text, Tag = group.State == "Paused" ? "pause" : "clock", IsEnabled = false });
        menu.Items.Add(new Separator());
        if (_playing && _miniPlayer && _groupQueue is { } playing && _session.Item?.Id == playing.ItemId)
            menu.Items.Add(MenuAction(L("Revenir au lecteur", "Back to the player"), "play", () => { SetMiniPlayerSmoothly(false); return Task.CompletedTask; }));
        else if (title is not null)
            menu.Items.Add(MenuAction(L($"Voir « {Together.TitleName(title)} »", $"View “{Together.TitleName(title)}”"), "film", () => OpenGroupTitleAsync(title)));
        if (!InParty) menu.Items.Add(MenuAction(L("Inviter quelqu’un…", "Invite someone…"), "link", () => { ShowInvite(); return Task.CompletedTask; }));
        menu.Items.Add(MenuAction(L("Quitter le groupe", "Leave the group"), "close", LeaveGroupAsync));
        menu.IsOpen = true;
    }
    /// <summary>The page of the group's title: its series' for an episode, opened at it.</summary>
    private async Task OpenGroupTitleAsync(MediaItem title)
    {
        try { await ShowPageOfAsync(title, title.Type == "Episode" ? title : null); }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); }
    }

    /// <summary>
    /// The player's ⋮: in a group, the group, « Copier le lien » and « Quitter »; out of one, « Inviter », which makes a
    /// group of this title from where it is and copies its link, without leaving the film (point 10 of the player review).
    /// A party's guest invites nobody: the party's link is its host's.
    /// </summary>
    private void ShowGroupSection()
    {
        var offered = _group is not null || !_demo && _client is not null && !InParty && _playingCopy is null;
        TogetherSection.Visibility = offered ? Visibility.Visible : Visibility.Collapsed;
        if (!offered) return;
        TogetherLeave.Visibility = _group is null ? Visibility.Collapsed : Visibility.Visible;
        TogetherInvite.Visibility = InParty ? Visibility.Collapsed : Visibility.Visible;
        TogetherInvite.Content = _group is null ? L("Inviter", "Invite") : L("Copier le lien", "Copy link");
        AutomationProperties.SetName(TogetherInvite, _group is null ? L("Créer un groupe pour ce titre et copier son lien", "Make a group for this title and copy its link") : L("Copier le lien d’invitation", "Copy the invite link"));
        if (_group is not { } group)
        {
            TogetherStatus.Text = L("Avec un ami, chacun chez soi", "With a friend, each at home");
            TogetherStatus.ToolTip = null; TogetherCount.Text = "";
            return;
        }
        // How many beside the heading, as the units of the lists above: after the name, between two buttons, it was cut.
        TogetherStatus.Text = group.Label; TogetherCount.Text = Together.People(Math.Max(1, group.Participants.Count));
        TogetherStatus.ToolTip = group.Participants.Count > 0 ? string.Join(", ", group.Participants) : null;
    }
    private async void TogetherLeave_Click(object sender, RoutedEventArgs e) { await LeaveGroupAsync(); ShowGroupSection(); }
    private async void TogetherInvite_Click(object sender, RoutedEventArgs e)
    {
        if (_client is not { } client || _demo || InParty) return;
        TogetherInvite.IsEnabled = false;
        try
        {
            // Made here, this title becomes the group's from where it is (ShareTitleAsync, once Jellyfin says GroupJoined).
            if (_group is null) await EnterGroupAsync(c => c.SyncNewAsync(Together.GroupName(c.Connection.UserName)), invite: false, made: true, quiet: true);
            if (_group is not { } group || !ReferenceEquals(client, _client)) return;
            // The party link when the extension gives one (whoever opens it joins), else the group's mira:// link.
            PartyLink? party = null;
            try { party = await client.PartyAsync(ct: _connectionLifetime.Token); }
            catch (Exception ex) when (IsExpected(ex)) { }
            var link = party?.Link ?? Together.AppLink(ReachableServer(client), group.GroupId, Together.GroupHost(group.GroupName));
            // Said on the player's line: the window's notice is under the video.
            try { Clipboard.SetText(link); ShowPlayerStatus(L("Lien copié : envoie-le à ton ami.", "Link copied: send it to your friend."), 5); }
            catch (System.Runtime.InteropServices.ExternalException) { ShowPlayerStatus(L("Le presse-papiers est occupé : réessaie.", "The clipboard is busy: try again."), 5); }
        }
        finally { TogetherInvite.IsEnabled = true; ShowGroupSection(); }
    }
}
