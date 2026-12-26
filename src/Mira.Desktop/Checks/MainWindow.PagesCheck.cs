using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Mira.Checks;
using Mira.Core;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Pages left and come back to (the bug hunt of 2026-12-24): the filters on a title's file only where Jellyfin can
    /// answer them, a series' page that comes late never opened over the page gone to meanwhile, back from a studio's
    /// titles to the title it was chosen on, the keyboard kept by an episode whose tile is made again, the friends' lines
    /// kept when one answer does not come.
    /// </summary>
    private async Task CheckPagesAsync(StandInJellyfin jellyfin, Func<Func<bool>, Task<bool>> until, List<string> lines, List<string> failures)
    {
        const string name = "Pages";
        var held = 0;
        void Expect(bool holds, string otherwise) { if (holds) held++; else failures.Add($"{name}: {otherwise}"); }
        var from = _catalog.View;
        async Task<bool> GoAsync(string view) { await GoToPageAsync(view); return await until(() => _catalog.View == view && !_catalog.Loading && _catalog.Items.Count > 0); }
        async Task LeaveTitleAsync() { if (Shown(DetailOverlay)) GoBack(); await until(() => !Shown(DetailOverlay)); }

        // Before Jellyfin 12, a series' picture and subtitles cannot be asked: Films alone has the two fields.
        bool Fields() => QualityField.Visibility == Visibility.Visible && SubtitleField.Visibility == Visibility.Visible;
        bool NoField() => QualityField.Visibility != Visibility.Visible && SubtitleField.Visibility != Visibility.Visible;
        await until(() => _choicesLoaded);
        var choices = _choicesKept;
        Expect(await GoAsync("Series") && Fields(), $"Jellyfin {choices?.ServerVersion}, Series does not offer Picture and Subtitles.");
        if (choices is not null)
        {
            _choicesKept = choices with { ServerVersion = "10.11.11" };
            Expect(await GoAsync("Movie") && Fields(), "Jellyfin 10.11, Films does not offer Picture and Subtitles.");
            QualityFilter.SelectedIndex = 1; await until(() => !_catalog.Loading);
            Expect(await GoAsync("Series") && NoField() && QualityFilter.SelectedIndex == 0, "Jellyfin 10.11, Series offers Picture or Subtitles, which find nothing there.");
            _choicesKept = choices;
        }

        // « View show » of an episode, whose series takes its time to come.
        if (_catalog.Items.FirstOrDefault(x => x.Type == "Series") is not { } series) { Expect(false, "no series to open."); return; }
        var part = new MediaItem { Id = series.Id + "-part", Type = "Episode", SeriesId = series.Id, SeriesName = series.Name, Name = "?" };
        _metadata?.Clear(); _heroSeries.Clear(); jellyfin.ItemDelay = TimeSpan.FromSeconds(1.5);
        var late = ShowPageOfAsync(part);
        await GoAsync("Movie"); await late; await Task.Delay(300);
        Expect(!Shown(DetailOverlay) && _catalog.View == "Movie", "a series asked, then Films opened, the series' page came over it.");
        await LeaveTitleAsync();
        _metadata?.Clear(); _heroSeries.Clear(); jellyfin.ItemDelay = TimeSpan.FromMilliseconds(300);
        await ShowPageOfAsync(part);
        Expect(await until(() => Shown(DetailOverlay) && _detail?.Id == series.Id && _episodesRead && _tiles.Count > 1), "a series asked and waited for did not open.");
        jellyfin.ItemDelay = TimeSpan.Zero;

        // One of its episodes watched while its tile has the keyboard: the tile is made again.
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        if (_tiles.Select(x => x.Tile).OfType<Button>().FirstOrDefault(x => x.Tag is MediaItem) is { Tag: MediaItem episode } tile)
        {
            tile.Focus(); FocusManager.SetFocusedElement(this, tile);
            var (played, place) = (episode.UserData.Played, DetailScroll.VerticalOffset);
            episode.UserData.Played = !played; RenderEpisodes(); UpdateLayout();
            var now = FocusManager.GetFocusedElement(this) as Button;
            Expect(!ReferenceEquals(now, tile) && now?.Tag is MediaItem on && on.Id == episode.Id && now.IsDescendantOf(EpisodesPanel), $"an episode watched, the keyboard left its tile for {(now is null ? "nothing" : now.Name + " " + (now.Tag as MediaItem)?.Name)}.");
            Expect(Math.Abs(DetailScroll.VerticalOffset - place) < 1, "an episode watched, its page moved.");
            episode.UserData.Played = played; RenderEpisodes();
        }
        else Expect(false, "no episode's tile on the series' page.");
        await LeaveTitleAsync();

        // « On this PC »: a series' episodes under the same poster, each with its number and its name.
        var copy = new Views.MediaCard(part with { Name = "Part three", ParentIndexNumber = 2, IndexNumber = 3 }, false, 0, _settings, false);
        copy.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); copy.Arrange(new Rect(copy.DesiredSize));
        Expect(Descendants<TextBlock>(copy).Any(x => x.Text == "S02 E03  ·  Part three"), "an episode's poster says neither its number nor its name: " + string.Join(" / ", Descendants<TextBlock>(copy).Select(x => x.Text)));

        // A studio's titles, from a film: one step back is that film.
        if (await GoAsync("Movie") && _catalog.Items.FirstOrDefault(x => x.Type == "Movie") is { } film)
        {
            await ShowDetailsAsync(film);
            await until(() => _detail is { } open && open.Id == film.Id && open.Studios.Any(x => x.Id is not null));
            if (_detail?.Studios.FirstOrDefault(x => x.Id is not null) is { Id: { } id } studio)
            {
                await ShowStudioAsync(id, studio.Name);
                Expect(await until(() => _catalog.Studio?.Id == id && !_catalog.Loading && !Shown(DetailOverlay)), "a studio clicked on a film, its titles did not come.");
                Expect(GoBack() && await until(() => Shown(DetailOverlay) && _detail?.Id == film.Id) && _catalog.Studio is null, "back from a studio's titles does not go to the film it was chosen on.");
            }
            else Expect(false, "no studio on the film's page.");
            await LeaveTitleAsync();
        }
        else Expect(false, "no film to open.");

        // The friends' lines in Settings: one answer that does not come changes nothing, and they go on being read.
        jellyfin.Friends = true; await ShowFriendLinesAsync();
        var waiting = FriendLinesRow.Visibility == Visibility.Visible && _friendsWatch?.IsEnabled == true;
        jellyfin.FriendsDown = true; await ShowFriendLinesAsync();
        Expect(waiting && FriendLinesRow.Visibility == Visibility.Visible && _friendsWatch?.IsEnabled == true, $"a friend waits ({waiting}), Jellyfin misses one answer, their line is {FriendLinesRow.Visibility}, read again: {_friendsWatch?.IsEnabled}.");
        jellyfin.FriendsDown = jellyfin.Friends = false; await ShowFriendLinesAsync(); _friendsWatch?.Stop();

        await GoAsync(from);
        lines.Add($"{name}: {held} of the bug hunt's checks held");
    }
}
