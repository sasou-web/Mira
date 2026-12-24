using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// A title still downloading to the server PC, played while it comes, as on Windows (MainWindow.DownloadPlay.cs there;
/// maquette D, ogsas, 2026-12-19): its card first in Films, a « Play » on its row in Downloads. One press plays it as « Watch
/// now » does: the PC of Jellyfin hands it from TorLink to qBittorrent in order. Seasons and episodes go into their series
/// (« Dans les pastilles », ogsas, 2026-12-24: <see cref="ArrivingShows"/>, DetailPage.Arriving.cs).
/// </summary>
public sealed partial class MainWindow
{
    private Flyout? _episodeFlyout;
    /// <summary>« Which episode? » as it stands, for the self-check; null once closed.</summary>
    internal Control? EpisodePickerForCheck => _episodeFlyout?.Content as Control;
    private readonly ArrivingReader _arrivals = new();
    private JellyfinClient? _arrivalsOf;
    /// <summary>The series still coming, for Séries and for each one's page; none of another account's or server's.</summary>
    internal ArrivingReader Arrivals
    {
        get
        {
            if (!ReferenceEquals(_arrivalsOf, Session?.Client)) { _arrivalsOf = Session?.Client; _arrivals.Clear(); }
            return _arrivals;
        }
    }

    /// <summary>« Play » on a download still coming: Mira on the PC of Jellyfin hands one over (said by the relay).</summary>
    internal bool CanPlayDownloads => Session is not null && LiveAgent is { Online: true, Live: true, Handover: true };

    /// <summary>A card still coming: play it, or see it in Downloads. Nothing of Jellyfin's (it has no title for it yet).</summary>
    internal ContextMenu ArrivingMenu(RelayDownload download, Control anchor)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Ui.Entry(DownloadPlays.Play, "play", () => _ = PlayDownloadAsync(download, anchor)));
        menu.Items.Add(ShowInDownloads());
        return menu;
    }
    /// <summary>« Show in Downloads », in the menu of what still comes.</summary>
    internal MenuItem ShowInDownloads() => Ui.Entry(L("Voir dans Téléchargements", "Show in Downloads"), "download", () => Go("downloads"));

    /// <summary>« Play » for a download: a film or an episode at once; a pack asks which episode, under <paramref name="anchor"/>.</summary>
    internal async Task PlayDownloadAsync(RelayDownload download, Control anchor)
    {
        if (DownloadPlays.Of(download) is not { } play) return;
        if (play.Pack) { OpenEpisodePicker(anchor, download, play); return; }
        await WatchDownloadAsync(download, play, play.Episode);
    }

    internal void CloseEpisodePicker() => _episodeFlyout?.Hide();

    /// <summary>A pack: its episodes as tiles (« Which episode? »), the one chosen plays.</summary>
    private void OpenEpisodePicker(Control anchor, RelayDownload download, DownloadPlay play)
    {
        CloseEpisodePicker();
        var panel = new StackPanel { Width = 294, Margin = new Thickness(8) };
        panel.Children.Add(new TextBlock { Text = DownloadPlays.ChooseEpisode, FontSize = 14, FontWeight = FontWeight.Bold, Foreground = Ui.Ink });
        panel.Children.Add(new TextBlock { Text = DownloadPlays.Whole(play), FontSize = 12, Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 12) });
        // Six tiles of 44 a row; the 3 px around them and the 3 px of the grid leave the focus ring whole inside the scroll.
        var tiles = new UniformGrid { Columns = 6, Margin = new Thickness(3) };
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft, ShowMode = FlyoutShowMode.Standard, Content = panel };
        foreach (var episode in play.Episodes)
        {
            var tile = new Button { Height = 38, Margin = new Thickness(3), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, Content = episode.ToString(Lang.Culture), FontWeight = FontWeight.SemiBold, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(tile, DownloadPlays.PlayEpisode(episode));
            tile.Click += (_, _) => { flyout.Hide(); _ = WatchDownloadAsync(download, play, episode); };
            tiles.Children.Add(tile);
        }
        panel.Children.Add(new ScrollViewer { Content = tiles, Margin = new Thickness(-6), MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        panel.KeyDown += (_, e) => { if (e.Key == Key.Escape) { flyout.Hide(); e.Handled = true; anchor.Focus(); } };
        flyout.Closed += (_, _) => { if (ReferenceEquals(_episodeFlyout, flyout)) _episodeFlyout = null; };
        _episodeFlyout = flyout;
        flyout.ShowAt(anchor);
        Dispatcher.UIThread.Post(() => tiles.Children.OfType<Button>().FirstOrDefault()?.Focus(), DispatcherPriority.Input);
    }

    /// <summary>
    /// Plays a download while it comes: the curtain while the PC of Jellyfin hands it to qBittorrent in order and its start
    /// arrives, then the player, as « Watch now ».
    /// </summary>
    internal async Task WatchDownloadAsync(RelayDownload download, DownloadPlay play, int? episode)
    {
        if (Session is not { } session) return;
        var target = new WatchNowTarget(play.Title, play.Year, play.Series, play.Series ? play.Season ?? 1 : null, episode, Anime: play.Anime);
        if (Running(target) is { } running) { ShowAgain(running); return; }
        var live = _lives.Start(new LiveWatch(target, session) { Found = new(null, []), Download = true, Whole = play.Pack ? DownloadPlays.Whole(play) : null });
        ShowCurtain(live);
        try
        {
            live.Id = await session.Client.LiveStartDownloadAsync(download.Id, target.Season, episode, null, live.Lifetime.Token);
            RenderCurtain(live);
            await FollowLiveAsync(live);
        }
        catch (OperationCanceledException) when (live.Lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (Errors.Expected(ex)) { live.Failure = (L("Impossible de le lancer", "Couldn’t start it"), ex is IOException ? ex.Message : Errors.Friendly(ex)); RenderCurtain(live); }
    }
}
