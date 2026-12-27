using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// The right place, whichever page a film starts from (2026-12-25): the iPhone's over the one a page still shows, on a
    /// title's page and on « Sur ce Mac »; a film playing as the profile changes left in its own profile; « Séries »' card at
    /// the series watched last, not at an episode forgotten for months; an episode found by a search in view on its page.
    /// </summary>
    private static async Task LastPlaceAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        const string what = "la bonne place : ";
        var runtime = MockJellyfin.FilmSeconds * TimeSpan.TicksPerSecond;
        double Share(long ticks) => Math.Round(ticks / (double)runtime, 2);
        // As the settings say: a few seconds before where it was left.
        bool From(double at, double share) => Math.Abs(at - PlaybackSession.ResumeBack(share * MockJellyfin.FilmSeconds, window.Settings.ResumeBack)) < 1.5;
        // What a profile's own cache says of the film.
        double Left(LibraryStore? store) { var film = new MediaItem { Id = "movie-1", RunTimeTicks = runtime }; store?.ApplyLocalProgress([film], kept: true); return film.UserData.PlaybackPositionTicks / (double)TimeSpan.TicksPerSecond; }
        async Task<double> StartedAtAsync(MediaItem film)
        {
            _ = window.PlayAsync(film);
            await Until(() => window.Player is { IsFileLoaded: true }, 20);
            var at = window.Player?.Position ?? -1;
            await window.StopPlaybackAsync();
            return at;
        }
        var wasPlaces = mock.Places.ToDictionary(); var (wide, high) = (window.Width, window.Height);
        try
        {
            // —— Left at 40 % on this Mac's page; at 60 % on the iPhone since, nothing said to Mira ——
            mock.Places["movie-2"] = ((long)(.4 * runtime), false, DateTimeOffset.UtcNow.AddDays(-2));
            window.Session!.Forget();
            var film = await window.Session.Client.ItemAsync("movie-2");
            await window.NavigateAsync(new DetailPage(window, film)); await Task.Delay(500);
            mock.Places["movie-2"] = ((long)(.6 * runtime), false, DateTimeOffset.UtcNow.AddMinutes(-20));
            var at = await StartedAtAsync(film);
            check(From(at, .6), what + "la fiche ouverte depuis hier part de la place de l’iPhone", $"{at:0.0} s sur {MockJellyfin.FilmSeconds}");

            // —— The same from « Sur ce Mac », whose cards are made of the copies ——
            mock.Places["movie-3"] = ((long)(.2 * runtime), false, DateTimeOffset.UtcNow.AddDays(-2));
            await window.KeepOfflineAsync([await window.Session.Client.ItemAsync("movie-3")]);
            if (await Until(() => window.KeptCopy("movie-3") is not null, 30) && window.KeptCopy("movie-3") is { } copy)
            {
                mock.Places["movie-3"] = ((long)(.7 * runtime), false, DateTimeOffset.UtcNow.AddMinutes(-20));
                window.Go("offline");
                MediaItem? Card() => (window.Current as OfflinePage)?.ShownForCheck.FirstOrDefault(x => x.Id == "movie-3");
                var shown = await Until(() => Card() is { } card && Share(card.UserData.PlaybackPositionTicks) == .7, 5);
                check(shown, what + "« Sur ce Mac » montre la place de l’iPhone", $"{Share(Card()?.UserData.PlaybackPositionTicks ?? -1)}");
                at = await StartedAtAsync(copy.Item with { UserData = new() { PlaybackPositionTicks = (long)(.2 * runtime), LastPlayedDate = DateTimeOffset.UtcNow.AddDays(-2) } });
                check(From(at, .7), what + "la copie gardée sur ce Mac part de la place de l’iPhone", $"{at:0.0} s sur {MockJellyfin.FilmSeconds}");
                // Its file gone (a disk unplugged) and Jellyfin out of reach: the file is what the player speaks of.
                File.Move(copy.VideoPath, copy.VideoPath + ".away"); mock.Unreachable = true;
                await window.PlayAsync(copy.Item); await Until(() => window.Player is { FailureShown: true }, 20);
                var told = window.Player?.FailureText ?? "rien";
                check(told.Contains(Lang.L("gardé sur ce Mac", "kept on this Mac")), "« Sur ce Mac » : le fichier parti et Jellyfin muet, le lecteur parle du fichier", told);
                mock.Unreachable = false; await window.StopPlaybackAsync(); File.Move(copy.VideoPath + ".away", copy.VideoPath); await window.RetryForCheck();
                // « Watched » from its menu there: the mark stays, in the copy too, which draws the page without Jellyfin.
                window.Go("offline"); await Until(() => Card() is not null, 5);
                mock.Places["movie-3"] = (0, true, DateTimeOffset.UtcNow);
                if (Card() is { } seen) await window.SetPlayedAsync(seen, true);
                var marked = await Until(() => Card() is { UserData.Played: true }, 5); var kept = OfflineCopies.Read(copy.Folder);
                check(marked && kept is { Item.UserData: { Played: true, PlaybackPositionTicks: 0 } }, what + "« Vu » choisi depuis « Sur ce Mac » y reste", $"affiché {marked}, copie {kept?.Item.UserData.Played}");
                await window.ForgetOfflineAsync([copy]);
            }
            else check(false, what + "un film gardé sur ce Mac", window.NoticeText ?? "");

            // —— « Séries »: « Petite série » finished last night at its first episode; « Longue série » left three months ago ——
            mock.Places["series-2-e2"] = (2 * TimeSpan.TicksPerSecond, false, DateTimeOffset.UtcNow.AddDays(-90));
            mock.Places["series-1-e1"] = (0, true, DateTimeOffset.UtcNow.AddHours(-10));
            mock.Row = (["series-2-e2"], ["series-1-e2"], ["series-1-e1", "series-2-e2"]);
            window.Session.Forget(); window.Go("home"); await Task.Delay(300); window.Go("Series");
            await Until(() => (window.Current as BrowsePage)?.PickUpForCheck is not null, 8); await Task.Delay(300);
            var picked = (window.Current as BrowsePage)?.PickUpForCheck;
            check(picked?.Id == "series-1-e2", what + "la grande carte de Séries suit la série vue hier soir", picked?.Id ?? "aucune");
            mock.Row = null;

            // —— An episode found by a search, far down its season ——
            foreach (var (width, height) in new[] { (960d, 600d), (1347d, 851d) })
            {
                window.Width = width; window.Height = height; await Task.Delay(300);
                window.Go("home"); await Task.Delay(300);
                window.Open((await window.Session.Client.EpisodesAsync("series-2")).Items.First(x => x.IndexNumber == 24), searched: true);
                Button? Tile() => (window.Current as DetailPage)?.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => AutomationProperties.GetName(x)?.Contains(EpisodeTiles.FoundSaid) == true);
                await Until(() => Tile() is { Bounds.Height: > 1 }, 10); await Task.Delay(900);
                var top = Tile()?.TranslatePoint(default, window)?.Y ?? double.NaN; var bottom = top + (Tile()?.Bounds.Height ?? 0);
                check(top >= 0 && bottom <= window.ClientSize.Height, what + "l’épisode trouvé par une recherche est à l’écran", $"{top:0} à {bottom:0} px sur {window.ClientSize.Height:0} ({width:0} × {height:0})");
            }
            window.Width = wide; window.Height = high;

            // —— The same episode from a menu (« Go to the series ») or a big card: no search, the page at its top, as on Windows ——
            window.Go("home"); await Task.Delay(300);
            window.Open((await window.Session.Client.EpisodesAsync("series-2")).Items.First(x => x.IndexNumber == 24));
            await Until(() => window.Current is DetailPage { TilesShown: > 0 }, 10); await Task.Delay(900);
            var series = window.Current as DetailPage; var tagged = series?.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == EpisodeTiles.Found) == true;
            check(series is { TilesShown: > 0 } && series.Scroll.Offset.Y < 1 && !tagged, "fiche ouverte depuis un épisode, sans recherche : en haut, sans « TA RECHERCHE »", $"défilement {series?.Scroll.Offset.Y:0}, étiquette {tagged}");

            // —— Another profile chosen while a film plays ——
            mock.Places.Remove("movie-1"); window.Session.Forget();
            var mine = window.Session.Connection; var device = window.Profile.DeviceId;
            await window.PlayAsync(await window.Session.Client.ItemAsync("movie-1"), fromStart: true);
            await Until(() => window.Player is { IsFileLoaded: true, Position: > 1.5 }, 20);
            await window.ActivateAsync(new Connection(mine.Server, "autre-profil", "Autre", "other-token", device), mock);
            var closed = window.Player is null; await window.StopPlaybackAsync();
            var theirs = Left(window.Session?.Store);
            check(closed && theirs == 0, what + "changer de profil arrête le film, rien n’est écrit chez l’autre", $"lecteur fermé {closed}, chez l’autre : {theirs:0.0} s");
            await window.ActivateAsync(mine, mock);
            var own = Left(window.Session?.Store);
            check(own is > 1 and < 30 && window.Session?.Store.RecentPlayback().Any(x => x.Id == "movie-1") == true, what + "la place du film reste dans son profil", $"{own:0.0} s");
        }
        finally
        {
            mock.Row = null; mock.Places.Clear(); foreach (var (id, place) in wasPlaces) mock.Places[id] = place;
            window.Width = wide; window.Height = high; await window.StopPlaybackAsync(); window.Session?.Forget();
        }
    }
}
