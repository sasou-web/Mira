using System.Net;
using System.Net.Http;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

// « Sync the season » in the background, as on Windows (MainWindow.SeasonSync.cs, ogsas 2026-12-20, maquette A « Le
// cercle »): the runs outlive their page (SeasonSyncQueue of Core, one season at a time); a circle turns at the foot of the
// rail on every page while one goes, which brings back to its season and its menu; the end said by a notice with « See »
// when its menu is closed.
public sealed partial class MainWindow
{
    private readonly SeasonSyncQueue _seasonSyncs = new();
    private bool _seasonSyncsWired;
    /// <summary>Runs over while their menu was closed, until « See » or that menu shows their end.</summary>
    private readonly List<SeasonSyncRun> _seasonSyncsDone = [];
    private readonly Button _syncRail = new() { IsVisible = false };
    private readonly Grid _syncRailBody = new() { Children = { new Icon("wave", 22) } };
    /// <summary>The run the open menu follows.</summary>
    internal SeasonSyncRun? SeasonSyncShown { get; set; }

    private void BuildSyncRail()
    {
        _syncRail.Classes.Add("rail"); _syncRail.Content = _syncRailBody;
        _syncRail.Click += (_, _) => { if (MySeasonSyncs().FirstOrDefault() is { } run) _ = SeeSeasonSyncAsync(run); };
    }

    /// <summary>This account's runs, the one going first.</summary>
    internal List<SeasonSyncRun> MySeasonSyncs()
    {
        var mine = _seasonSyncs.Runs.Where(x => ReferenceEquals(x.Client, Session?.Client)).ToList();
        return [.. mine.Where(x => x.Running), .. mine.Where(x => !x.Running)];
    }

    /// <summary>Going, waiting or just over (its end not shown yet).</summary>
    internal SeasonSyncRun? KnownSeasonSync(string seriesId, int season) =>
        _seasonSyncs.Find(seriesId, season) is { } run && ReferenceEquals(run.Client, Session?.Client) ? run
        : _seasonSyncsDone.LastOrDefault(x => x.Is(seriesId, season) && ReferenceEquals(x.Client, Session?.Client));

    /// <summary>An episode as an earlier run left it, null when still to do (<see cref="SeasonSyncQueue.Before"/>).</summary>
    internal EpisodeSyncState? SeasonSyncBefore(string episodeId, IReadOnlyList<KeptSubtitleSync>? kept) => _seasonSyncs.Before(episodeId, kept);

    internal bool SeasonSyncQueued(SeasonSyncRun run) => _seasonSyncs.Runs.Contains(run);
    internal SeasonSyncRun? FirstSeasonSync => _seasonSyncs.Runs.FirstOrDefault();
    internal void SeasonSyncSeen(SeasonSyncRun run) => _seasonSyncsDone.Remove(run);

    internal void StartSeasonSync(SeasonSyncRun run, Session session)
    {
        if (!_seasonSyncsWired)
        {
            _seasonSyncsWired = true;
            _seasonSyncs.Changed += _ => ShowSeasonSyncs();
            _seasonSyncs.Ended += SeasonSyncEnded;
        }
        _seasonSyncsDone.RemoveAll(x => x.Is(run.Series.Id, run.Season));
        _seasonSyncs.Add(run, session.Lifetime);
    }

    private void SeasonSyncEnded(SeasonSyncRun run)
    {
        ShowSeasonSyncs();
        // Its menu open, another account now, or stopped on purpose: nothing more to say.
        if (run.Seen || ReferenceEquals(SeasonSyncShown, run) || !ReferenceEquals(run.Client, Session?.Client) || run.Stopped && run.Error is null) return;
        if (run.Error is { } error) { Notice(SeasonSubtitleSync.Where(run.Series.Name, run.Season) + L(" : ", ": ") + SeasonSyncFailure(error), tone: NoticeTone.Error); return; }
        _seasonSyncsDone.Add(run);
        Notice(SeasonSubtitleSync.Finished(run), SeasonSubtitleSync.See, () => _ = SeeSeasonSyncAsync(run), sticky: false, tone: SeasonSubtitleSync.WentWell(run.Outcome) ? NoticeTone.Done : NoticeTone.Info);
    }

    internal static string SeasonSyncFailure(Exception error) => error is HttpRequestException { StatusCode: HttpStatusCode.Forbidden } ? SubtitleSyncText.Refused : Errors.Friendly(error);

    /// <summary>The rail's circle while a run of this account goes or waits, and the season's button on the page shown.</summary>
    private void ShowSeasonSyncs()
    {
        var mine = MySeasonSyncs();
        if (mine.FirstOrDefault() is not { } going) { _syncRail.IsVisible = false; Turning(_syncRailBody, null); }
        else
        {
            var text = SeasonSubtitleSync.Running(going);
            ToolTip.SetTip(_syncRail, text); Avalonia.Automation.AutomationProperties.SetName(_syncRail, text);
            _syncRail.IsVisible = true; Turning(_syncRailBody, 40);
        }
        if (Current is DetailPage detail) detail.ShowSeasonSyncProgress();
    }

    /// <summary>A turning circle (or a still one) around an icon's grid, without making it bigger; null takes it away.</summary>
    internal static void Turning(Grid grid, double? size, bool still = false)
    {
        var current = grid.Children.Count > 1 ? grid.Children[1] : null;
        var wanted = size is null ? null : (still ? "still" : "turning") + size;
        if ((string?)current?.Tag == wanted) return;
        if (current is not null) grid.Children.Remove(current);
        if (size is not { } diameter) return;
        Control circle = still ? new Ellipse { Width = diameter, Height = diameter, Stroke = Brushes.White, StrokeThickness = 2, StrokeDashArray = [1.5, 2], Opacity = .45, IsHitTestVisible = false } : PlayerPage.Spinner(diameter, 2);
        var icon = grid.Children[0] is Control first && first.Width > 0 ? first.Width : 18;
        circle.Tag = wanted; circle.Margin = new Thickness(-(diameter - icon) / 2);
        circle.HorizontalAlignment = HorizontalAlignment.Center; circle.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(circle);
    }

    /// <summary>The run's series, its season, then its menu (the rail's circle, the notice's « See »).</summary>
    private async Task SeeSeasonSyncAsync(SeasonSyncRun run)
    {
        if (!ReferenceEquals(run.Client, Session?.Client)) return;
        if (Player is { IsMini: false }) return;
        if (Current is not DetailPage { ItemId: var id } || id != run.Series.Id) await NavigateAsync(new DetailPage(this, run.Series, run.Episodes.FirstOrDefault()));
        for (var waited = 0; waited < 100; waited++)
        {
            if (Current is not DetailPage page || page.ItemId != run.Series.Id) return;
            if (page.ShowSeasonSyncOf(run)) return;
            await Task.Delay(50);
        }
    }
}
