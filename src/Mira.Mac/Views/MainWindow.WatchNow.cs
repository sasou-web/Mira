using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// « Watch now » on the Mac, as on Windows (MainWindow.WatchNow.cs there): a title the library lacks, searched on the PC
/// of Jellyfin (where Mira for Windows and its qBittorrent download it in order), the curtain while its start arrives
/// (maquette A, 2026-12-04), then the player on the file as it arrives, the part already here on its bar. Closed on the
/// way, it downloads on into the library; « Stop and delete » is the only thing that deletes.
/// </summary>
public sealed partial class MainWindow
{
    private sealed class LiveWatch(WatchNowTarget target, Session session) : ILiveWatch
    {
        public WatchNowTarget Target { get; } = target;
        public Session Session { get; } = session;
        public CancellationTokenSource Lifetime { get; } = new();
        public WatchNowFound? Found { get; set; }
        /// <summary>A download still coming, played from its card or its row: the PC of Jellyfin hands it to qBittorrent in order.</summary>
        public bool Download { get; init; }
        /// <summary>The download it is an episode of, in words (« Frieren · Season 1 »): what « Stop and delete » deletes; null: this very title.</summary>
        public string? Whole { get; init; }
        public string Name => Whole ?? (Target.Series ? $"{Target.Title} · {MissingDownloads.EpisodeLabel(Target.Episode ?? 0)}" : Target.Title);
        public string? Id { get; set; }
        public LiveState? State { get; set; }
        public (string Title, string Detail)? Failure { get; set; }
        public MediaItem? Item { get; set; }
        public PlayerPage? Player { get; set; }
        public bool Playing => Player is not null;
        public bool Switching { get; set; }
        public double ResumeAt { get; set; }
        /// <summary>The player closed on the way: it downloads on into the library, never reopened on its own.</summary>
        public bool Ended { get; set; }
        public bool Over => Failure is not null || Lifetime.IsCancellationRequested;
        /// <summary>Each close, so that the « keep » of an earlier one doesn't end a watch taken up again.</summary>
        public int Closes { get; set; }
        /// <summary>The stall said on screen, withdrawn once it moves again.</summary>
        public string? StalledNotice { get; set; }
    }

    /// <summary>The one under way, and the one still playing in the mini-player while another is asked.</summary>
    private readonly LiveWatches<LiveWatch> _lives = new();
    /// <summary>The account whose places it keeps: another one starts nothing where this one left it.</summary>
    private string? _livesOf;
    private Grid? _curtain;
    private StackPanel? _curtainPanel, _curtainButtons;
    /// <summary>What had the focus when the curtain came: it goes back there once it is gone, as with a sheet.</summary>
    private Control? _curtainOrigin;
    /// <summary>What the relay last said of Mira on the PC of Jellyfin, whichever screen asked it (<see cref="JellyfinClient.ServerAgent"/>), for the account open: whether it takes « Watch now ».</summary>
    private RelayAgent? LiveAgent => Session?.Client.ServerAgent;

    /// <summary>« Watch now » can be offered: Mira with qBittorrent on the PC of Jellyfin takes it.</summary>
    public bool WatchNowAvailable => LiveAgent is { Online: true, Live: true };

    /// <summary>The releases of a title on the PC of Jellyfin (one search, as « Get »), those that are this very title, best first. Opens nothing.</summary>
    public async Task<WatchNowFound> FindReleasesAsync(WatchNowTarget target, CancellationToken ct)
    {
        var session = Session ?? throw new IOException(L("Pas de serveur Jellyfin.", "No Jellyfin server."));
        var category = target.Anime ? "anime" : target.Series ? "tv" : "movies";
        var query = RemoteDownloads.CleanQuery(WatchNow.Query(target)) ?? throw new IOException(L("Ce titre n’a pas de nom à chercher.", "This title has no name to search for."));
        var searchId = await session.Client.TorLinkSearchAsync(query, category, ct);
        var started = DateTime.UtcNow;
        while (true)
        {
            await Task.Delay(1000, ct);
            if (DateTime.UtcNow - started > TimeSpan.FromSeconds(90)) throw new IOException(L("Le PC de Jellyfin n’a pas répondu à temps.", "Your Jellyfin PC didn’t answer in time."));
            RelaySearch? state;
            try { state = await session.Client.TorLinkSearchStateAsync(searchId, ct); }
            catch (Exception ex) when (Errors.Expected(ex) && !ct.IsCancellationRequested && ex is not RelayRefusedException) { continue; }
            if (state is null) throw new IOException(L("Cette recherche a été perdue.", "This search was lost."));
            if (state.State == "failed") throw new IOException(string.IsNullOrEmpty(state.Error) ? L("La recherche n’a pas abouti.", "The search didn’t go through.") : state.Error);
            if (state.State == "done") return new(searchId, WatchNow.Choose(target, state.Results ?? [], Settings.PrefersFrench, Settings.SpokenLanguages));
        }
    }

    /// <summary>A release found by <see cref="FindReleasesAsync"/>, simply downloaded (as « Download »): null, or why not.</summary>
    public async Task<string?> GetReleaseAsync(WatchNowFound found, RankedRelease release)
    {
        if (Session is not { } session || found.SearchId is not { } id) return L("Ce résultat n’est plus là : cherche de nouveau.", "This result is gone: search again.");
        try { await session.Client.TorLinkRequestAsync(id, release.Hit, session.Lifetime); return null; }
        catch (Exception ex) when (Errors.Expected(ex)) { return Errors.Friendly(ex); }
    }

    /// <summary>« Watch now » of a title: searched on the PC of Jellyfin, then as from a result.</summary>
    public async Task WatchNowAsync(WatchNowTarget target)
    {
        if (Session is not { } session) return;
        if (Running(target) is { } running) { ShowAgain(running); return; }
        var live = _lives.Start(new LiveWatch(target, session));
        ShowCurtain(live);
        try
        {
            var found = live.Found = await FindReleasesAsync(target, live.Lifetime.Token);
            if (found.Releases.Count == 0) { live.Failure = WatchNow.NothingFound; RenderCurtain(live); return; }
            await StartLiveAsync(live, found.SearchId!, found.Releases);
        }
        catch (OperationCanceledException) when (live.Lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (Errors.Expected(ex)) { live.Failure = (L("Impossible de le lancer", "Couldn’t start it"), ex is IOException ? ex.Message : Errors.Friendly(ex)); RenderCurtain(live); }
    }

    /// <summary>« Watch now » of a title found in Downloads: its versions that fit, tried in turn.</summary>
    internal async Task WatchGroupAsync(string searchId, ReleaseGroup group)
    {
        if (Session is not { } session) return;
        var release = group.Release;
        var target = new WatchNowTarget(WatchNow.TitleOf(group.Title, release.Year), release.Year, release.Episode is not null, release.Season, release.Episode, Anime: group.Category == "anime");
        if (Running(target) is { } running) { ShowAgain(running); return; }
        var releases = WatchNow.Candidates(group);
        var live = _lives.Start(new LiveWatch(target, session) { Found = new(searchId, releases) });
        ShowCurtain(live);
        if (releases.Count == 0) { live.Failure = WatchNow.NothingFound; RenderCurtain(live); return; }
        try { await StartLiveAsync(live, searchId, releases); }
        catch (OperationCanceledException) when (live.Lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (Errors.Expected(ex)) { live.Failure = (L("Impossible de le lancer", "Couldn’t start it"), Errors.Friendly(ex)); RenderCurtain(live); }
    }

    /// <summary>
    /// The « Watch now » under way that a new ask meets: this very title, taken up again even closed on the way (still
    /// downloading into the library for a minute). Another title goes on: it plays in the mini-player until the new one opens,
    /// or downloads on into the library (<see cref="LiveWatches{T}"/>).
    /// </summary>
    private LiveWatch? Running(WatchNowTarget target)
    {
        var (again, letGo) = _lives.Ask(target);
        if (letGo is not null) _ = LetGoAsync(letGo);
        return again;
    }

    /// <summary>Asked again: its player back over the window when it plays, otherwise its curtain.</summary>
    private void ShowAgain(LiveWatch live)
    {
        if (live.Player is { } player && ReferenceEquals(Player, player)) player.SetMini(false);
        else ShowCurtain(live);
    }

    private async Task LetGoAsync(LiveWatch live)
    {
        ForgetLive(live);
        if (live.Id is not { } id) return;
        try { await live.Session.Client.LiveOrderAsync(id, "keep", CancellationToken.None); }
        // Nobody reads it any more: the PC of Jellyfin lets it go on its own.
        catch (Exception ex) when (Errors.Expected(ex)) { }
    }

    private async Task StartLiveAsync(LiveWatch live, string searchId, List<RankedRelease> releases)
    {
        var target = live.Target;
        live.Id = await live.Session.Client.LiveStartAsync(searchId, [.. releases.Select(x => x.Hit.Id)], target.Season, target.Episode, target.RuntimeTicks, target.SeriesId, live.Lifetime.Token);
        RenderCurtain(live);
        await FollowLiveAsync(live);
    }

    private async Task FollowLiveAsync(LiveWatch live)
    {
        var ct = live.Lifetime.Token; var misses = 0;
        while (!ct.IsCancellationRequested && live.Id is { } id)
        {
            LiveState? state;
            try { state = await live.Session.Client.LiveStateAsync(id, ct); misses = 0; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) when (Errors.Expected(ex))
            {
                if (++misses < 10) { await Task.Delay(1000, ct); continue; }
                state = null;
            }
            if (!_lives.Has(live)) return;
            if (state is null) { live.Failure = WatchNow.Lost; EndLive(live, show: true); return; }
            live.State = state;
            var playing = live.Player is { } p && ReferenceEquals(Player, p);
            switch (state.Phase)
            {
                case LivePhase.Failed when state.Failure == LiveFailure.Cancelled: EndLive(live, show: false); return;
                case LivePhase.Failed: live.Failure = WatchNow.Words(state); EndLive(live, show: true); return;
                // Closed on the way, it downloads on into the library: never opened again on its own. Cut in the mini-player while
                // another title is on its way: not over that one's curtain.
                case LivePhase.Ready or LivePhase.Done when !live.Ended && (!playing || live.Switching) && _lives.Current == live:
                    await OpenLiveAsync(live);
                    playing = true;
                    break;
                case LivePhase.Stalled when playing && !live.Switching:
                    // Said once each time it stalls (with « Switch and continue » when there is a next release), not every second.
                    var (title, detail) = WatchNow.Words(state);
                    var stalled = $"{title}. {detail}";
                    if (live.StalledNotice != stalled)
                    {
                        live.StalledNotice = stalled;
                        Notice(stalled, state.Next is not null ? WatchNow.SwitchAndContinue : null, state.Next is null ? null : () => _ = SwitchLiveAsync(live), sticky: true, tone: NoticeTone.Error);
                    }
                    break;
            }
            // It came back (or switched): the stall no longer holds.
            if (state.Phase != LivePhase.Stalled && live.StalledNotice is { } said) { WithdrawNotice(said); live.StalledNotice = null; }
            if (playing) live.Player?.ShowLive(state);
            else RenderCurtain(live);
            await Task.Delay(1000, ct);
        }
    }

    private async Task OpenLiveAsync(LiveWatch live)
    {
        if (live.Id is not { } id || _lives.Current != live) return;
        var target = live.Target;
        live.Item ??= new MediaItem
        {
            Id = "live-" + id, Type = target.Series ? "Episode" : "Movie",
            Name = target.Series ? L($"Épisode {target.Episode}", $"Episode {target.Episode}") : target.Title,
            SeriesName = target.Series ? target.Title : null, ParentIndexNumber = target.Series ? target.Season : null, IndexNumber = target.Series ? target.Episode : null, ProductionYear = target.Year,
        };
        // Closed on the way, then asked again: where it was left, as any title (it started over).
        live.ResumeAt = live.Player is { } old && ReferenceEquals(Player, old) ? old.LivePosition : _lives.PlaceOf(target, live.State, Settings.RememberPosition, Settings.ResumeBack);
        live.Switching = false;
        HideCurtain();
        var source = new LiveSource(live.Session.Client.LiveFileUri(id).AbsoluteUri, live.Session.Client.AuthorizationHeader, live.ResumeAt);
        if (live.Player is { } player && ReferenceEquals(Player, player))
        {
            // Opened again in the same player (another source, a cut): at the same minute.
            await player.StopAsync();
            player.Live = source;
            if (!await player.StartAsync(live.Item)) await CloseOverlayPlayerAsync(player);
            return;
        }
        await StopPlaybackAsync();
        var page = new PlayerPage(this) { Live = source };
        page.DimLights(live.Item);
        live.Player = page; Player = page;
        _overlay.Children.Add(page);
        LeavePageFocus(page);
        page.DetachedFromVisualTree += (_, _) => LiveClosed(live, page);
        if (!await page.StartAsync(live.Item)) await CloseOverlayPlayerAsync(page);
    }

    /// <summary>Its player stopped at <paramref name="at"/> seconds (0: watched to its end): kept here, Jellyfin doesn't have the title yet.</summary>
    internal void LiveStopped(PlayerPage player, double at, double length)
    {
        if (_lives.Find(x => ReferenceEquals(x.Player, player)) is { } live) _lives.Left(live.Target, at, length);
    }

    /// <summary>The player ended the file before its end (a piece waited for too long): opened again at the same minute.</summary>
    internal bool LiveCut(PlayerPage player, double position)
    {
        if (_lives.Find(x => ReferenceEquals(x.Player, player)) is not { } live || live.State?.Phase == LivePhase.Done) return false;
        live.ResumeAt = position; live.Switching = true;
        return true;
    }

    private async Task SwitchLiveAsync(LiveWatch live)
    {
        if (live.Id is not { } id) return;
        try
        {
            if (!await live.Session.Client.LiveOrderAsync(id, "next", live.Lifetime.Token)) return;
            live.Switching = true;
        }
        catch (Exception ex) when (Errors.Expected(ex)) { Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
    }

    /// <summary>The player closed on a « Watch now »: it downloads on into the library, said with « Stop and delete »; a minute later nobody follows it.</summary>
    private void LiveClosed(LiveWatch live, PlayerPage page)
    {
        if (!ReferenceEquals(live.Player, page) || ReferenceEquals(Player, page)) return;
        live.Player = null;
        LiveLeft(live);
    }

    private void LiveLeft(LiveWatch live)
    {
        live.Ended = true; live.Switching = false;
        var close = ++live.Closes;
        if (live.StalledNotice is { } said) { WithdrawNotice(said); live.StalledNotice = null; }
        if (live.State?.Phase == LivePhase.Done || live.Failure is not null || live.Id is not { } id) { ForgetLive(live); return; }
        var stopped = false;
        Notice($"{WatchNow.KeepsDownloading(live.Name)}. {WatchNow.IntoLibrary}", WatchNow.StopAndDelete, () =>
        {
            stopped = true; _lives.Left(live.Target, 0, 0);
            _ = live.Session.Client.LiveDeleteAsync(id, CancellationToken.None).ContinueWith(_ => { }, TaskScheduler.Default);
            // Asked once more, it starts anew; asked again already, its curtain hears it was stopped.
            if (live.Ended) ForgetLive(live);
        }, sticky: false);
        DispatcherTimer.RunOnce(() =>
        {
            // Watched again meanwhile (the same title asked once more): still its own, nothing to let go.
            if (live.Closes != close || !live.Ended) return;
            // Nobody follows it any more: its message could stop nothing.
            WithdrawNotice($"{WatchNow.KeepsDownloading(live.Name)}. {WatchNow.IntoLibrary}");
            if (!stopped) _ = live.Session.Client.LiveOrderAsync(id, "keep", CancellationToken.None).ContinueWith(_ => { }, TaskScheduler.Default);
            ForgetLive(live);
        }, TimeSpan.FromMinutes(1));
    }

    private void ForgetLive(LiveWatch live)
    {
        live.Lifetime.Cancel();
        _lives.Forget(live);
    }

    private void EndLive(LiveWatch live, bool show)
    {
        if (live.Player is { } p && ReferenceEquals(Player, p))
        {
            if (show && live.Failure is { } failure) Notice($"{failure.Title}. {failure.Detail}", sticky: true, tone: NoticeTone.Error);
            live.Lifetime.Cancel();
            return;
        }
        if (show) RenderCurtain(live);
        else { HideCurtain(); ForgetLive(live); }
    }

    // —— The curtain (maquette A) ——

    private void ShowCurtain(LiveWatch live)
    {
        if (_curtain is null)
        {
            _curtainPanel = new StackPanel();
            _curtainButtons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 30, 0, 0), Spacing = 12 };
            _curtain = new Grid
            {
                Background = Brushes.Black,
                Children = { new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 640, Margin = new Thickness(24, 40, 24, 24), Children = { _curtainPanel, _curtainButtons } } },
            };
            _curtain.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape || _lives.Current is not { } current) return;
                e.Handled = true;
                if (current.Failure is not null) { HideCurtain(); ForgetLive(current); }
                else _ = CancelLiveAsync(current);
            };
        }
        // Another title still plays in the mini-player: it stays in its corner over the curtain, as on Windows.
        if (!_overlay.Children.Contains(_curtain))
        {
            _curtainOrigin = FocusOrigin();
            _overlay.Children.Insert(Player is { IsMini: true } ? 0 : _overlay.Children.Count, _curtain);
        }
        RenderCurtain(live);
        // As on Windows: the keyboard starts on its first button, or Escape would reach the page behind.
        Dispatcher.UIThread.Post(() => { if (_curtainButtons is { IsKeyboardFocusWithin: false, Children: [Button first, ..] } && _overlay.Children.Contains(_curtain)) first.Focus(); }, DispatcherPriority.Input);
    }

    private void HideCurtain()
    {
        if (_curtain is null || !_overlay.Children.Contains(_curtain)) return;
        var held = _curtain.IsKeyboardFocusWithin;
        _overlay.Children.Remove(_curtain);
        if (held && CurrentSheet is null)
        {
            if (_curtainOrigin is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } origin && origin.GetVisualRoot() == this) origin.Focus(NavigationMethod.Tab);
            else (Current as Control)?.Focus();
        }
        _curtainOrigin = null;
    }

    private void RenderCurtain(LiveWatch live)
    {
        if (_lives.Current != live || _curtainPanel is not { } panel || _curtain is null || !_overlay.Children.Contains(_curtain)) return;
        panel.Children.Clear();
        var target = live.Target;
        panel.Children.Add(new TextBlock { Text = WatchNow.Eyebrow, FontSize = 13, FontWeight = FontWeight.Bold, Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(new TextBlock { Text = target.Title, FontSize = 44, FontWeight = FontWeight.Bold, Foreground = Ui.Ink, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
        var under = target.Series ? $"S{target.Season ?? 1} · E{target.Episode}" : target.Year?.ToString(Lang.Culture) ?? "";
        if (under.Length > 0) panel.Children.Add(new TextBlock { Text = under, FontSize = 18, Foreground = Ui.TextTertiary, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
        if (live.Failure is { } failure)
        {
            var box = new StackPanel { Margin = new Thickness(0, 34, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 520 };
            box.Children.Add(Ui.Row(10, new Icon("warning", 18) { Foreground = Ui.Warning, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = failure.Title, FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink, TextWrapping = TextWrapping.Wrap }));
            ((StackPanel)box.Children[0]).HorizontalAlignment = HorizontalAlignment.Center;
            if (failure.Detail.Length > 0) box.Children.Add(new TextBlock { Text = failure.Detail, FontSize = 14, Foreground = Ui.TextTertiary, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
            panel.Children.Add(box);
            CurtainButtons(live, (L("Retour", "Back"), () => { HideCurtain(); ForgetLive(live); }));
            return;
        }
        var state = live.State;
        var steps = new StackPanel { Margin = new Thickness(0, 34, 0, 0), Width = 520 };
        if (live.Found is null) steps.Children.Add(Step("active", WatchNow.Looking, ""));
        else
        {
            var facts = state?.Quality is { } quality ? string.Join(" · ", new[] { quality, state.Peers > 0 ? L($"{state.Peers} en partage", $"{state.Peers} sharing") : "" }.Where(x => x.Length > 0)) : live.Download ? "" : WatchNow.FoundCount(live.Found.Releases.Count);
            steps.Children.Add(Step("done", live.Download ? DownloadPlays.InOrder : WatchNow.Found, facts));
        }
        var connected = state?.Phase is LivePhase.Loading or LivePhase.Slow or LivePhase.Ready or LivePhase.Done;
        if (connected) steps.Children.Add(Step("done", WatchNow.Connected, state!.Speed > 0 ? WatchNow.Speed(state.Speed) : ""));
        else if (state is { Source: > 1 }) steps.Children.Add(Step("retry", WatchNow.TryingNext, WatchNow.SourceOf(state.Source, state.Sources)));
        else steps.Children.Add(Step(live.Found is null ? "pending" : "active", state is null ? L("Connexion…", "Connecting…") : WatchNow.Words(state).Title, ""));
        steps.Children.Add(Step(connected ? "loading" : "pending", WatchNow.LoadingStart, connected ? L($"{state!.Percent} %", $"{state.Percent}%") : ""));
        if (connected)
        {
            var bar = new Grid { Height = 4, Margin = new Thickness(36, 10, 0, 0) };
            bar.Children.Add(new Border { Background = Ui.Raised, CornerRadius = new CornerRadius(2) });
            bar.Children.Add(new Border { Background = Ui.Ink, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 484 * Math.Clamp(state!.Percent, 0, 100) / 100.0 });
            steps.Children.Add(bar);
        }
        panel.Children.Add(steps);
        var note = state switch
        {
            { Phase: LivePhase.Slow } => WatchNow.Words(state).Detail,
            { Phase: LivePhase.Loading } => WatchNow.StartsIn(state.Eta is { } eta ? TimeSpan.FromSeconds(eta) : null),
            { Source: > 1 } => state.Name ?? "",
            _ => "",
        };
        if (note.Length > 0) panel.Children.Add(new TextBlock { Text = note, FontSize = 14, Foreground = Ui.TextTertiary, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 22, 0, 0) });
        (string, Action) cancel = (L("Annuler", "Cancel"), () => _ = CancelLiveAsync(live));
        if (live.Id is null) CurtainButtons(live, cancel); else CurtainButtons(live, cancel, (WatchNow.JustDownload, () => _ = JustDownloadAsync(live)));
    }

    /// <summary>
    /// The curtain's buttons, kept while they stay the same, as on Windows: the text above is written again every second, and
    /// made again with it they lost the keyboard's place and a click begun just before. A button that leaves gives its place to the first one.
    /// </summary>
    private void CurtainButtons(LiveWatch live, params (string Text, Action Click)[] wanted)
    {
        if (_curtainButtons is not { } row) return;
        var held = row.IsKeyboardFocusWithin;
        if (!ReferenceEquals(row.Tag, live)) { row.Children.Clear(); row.Tag = live; }
        foreach (var gone in row.Children.OfType<Button>().Where(x => !wanted.Any(w => w.Text == x.Content as string)).ToList()) row.Children.Remove(gone);
        for (var i = 0; i < wanted.Length; i++)
            if (i >= row.Children.Count || (row.Children[i] as Button)?.Content as string != wanted[i].Text) row.Children.Insert(i, CurtainButton(wanted[i].Text, raised: i == 0, wanted[i].Click));
        if (held && !row.IsKeyboardFocusWithin) row.Children[0].Focus();
    }

    private static Grid Step(string kind, string text, string detail)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("36,*,Auto"), Margin = new Thickness(0, 8, 0, 8) };
        Control mark = kind == "done"
            ? new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Ui.Ink, Child = new Icon("check", 14) { Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }
            : new Icon(kind == "retry" ? "refresh" : kind == "active" ? "search" : "download", 16) { Foreground = kind == "retry" ? Ui.Warning : kind == "pending" ? Ui.Faint : Ui.Ink, Margin = new Thickness(4, 0, 0, 0) };
        mark.HorizontalAlignment = HorizontalAlignment.Left; mark.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(mark);
        var label = new TextBlock { Text = text, FontSize = 18, FontWeight = kind is "active" or "retry" or "loading" ? FontWeight.SemiBold : FontWeight.Normal, Foreground = kind == "pending" ? Ui.Faint : Ui.Ink, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(label, 1); row.Children.Add(label);
        var said = new TextBlock { Text = detail, FontSize = 14, FontWeight = kind == "loading" ? FontWeight.SemiBold : FontWeight.Normal, Foreground = Ui.TextTertiary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        Grid.SetColumn(said, 2); row.Children.Add(said);
        AutomationProperties.SetName(row, detail.Length > 0 ? $"{text}, {detail}" : text);
        return row;
    }

    private static Button CurtainButton(string text, bool raised, Action click)
    {
        var button = new Button { Content = text, FontSize = 14, FontWeight = FontWeight.SemiBold, Padding = new Thickness(22, 0), Height = 46, VerticalContentAlignment = VerticalAlignment.Center };
        button.Classes.Add("quiet");
        if (raised) button.Background = Ui.Raised;
        button.Click += (_, _) => click();
        return button;
    }

    private async Task CancelLiveAsync(LiveWatch live)
    {
        HideCurtain();
        // Played already, closed then asked again: it downloads on, as when its player closes. Only « Stop and delete » deletes.
        if (WatchNow.HasPlayed(live.Closes, live.State))
        {
            LiveLeft(live);
            if (_lives.Aside is not null) _lives.Forget(live);
            return;
        }
        ForgetLive(live);
        if (live.Id is not { } id) return;
        try { await live.Session.Client.LiveOrderAsync(id, "stop", CancellationToken.None); }
        catch (Exception ex) when (Errors.Expected(ex)) { Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
    }

    private async Task JustDownloadAsync(LiveWatch live)
    {
        HideCurtain(); ForgetLive(live);
        if (live.Id is not { } id) return;
        try
        {
            await live.Session.Client.LiveOrderAsync(id, "keep", CancellationToken.None);
            Notice($"{WatchNow.KeepsDownloading(live.Whole ?? live.Target.Title)}. {WatchNow.IntoLibrary}");
        }
        catch (Exception ex) when (Errors.Expected(ex)) { Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
    }
}
