using System.Windows;
using System.Windows.Controls;
using Mira.Core;
using Mira.Core.Discover;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// « Discover » as « La une » (24-discover…) in the public gallery: a page made here from fictional titles (no server,
    /// no TMDB: the pictures stay the cards' plain fill), every block of it, a tab, and a title opened. Checks that each block
    /// shows, that a tab keeps only its titles and that the Top 10 has its ranks.
    /// </summary>
    private async Task<string> CheckDiscoverGalleryAsync(string output)
    {
        var today = DiscoverToday;
        var key = 0;
        DiscoverTitle T(string name, int year, double rating = 7.8, bool show = false, bool anime = false, int days = 0) =>
            new(++key, name, null, days > 0 ? today.AddDays(days) : new DateOnly(year, 6, 1), $"{name}: a fictional summary written for the gallery, two lines long at most, as TMDB’s are.",
                "/p.jpg", "/b.jpg", rating, 4000 + key, 100 - key, anime ? [16] : [18], anime ? "ja" : "en", show);
        var pick = T("The Lighthouse Keeper", 2022, 8.1);
        var focusPerson = new DiscoverPerson("Alex Martin", null, 1, 6, true);
        var focus = new[] { T("Northern Lights", 2001, 8.5), T("The Paper Boat", 2023, 7.4), T("Summer Rain", 2013, 7.7), T("A Quiet Harbour", 1995, 7.9), T("The Last Ferry", 2019, 7.2) };
        var top = new[] { T("Wild Machine", 2024, 8.3), T("Flow of Cats", 2024, 8.2), T("Arrival Hall", 2016, 7.6), T("Boots and Wishes", 2022, 8.2), T("Night Drive", 2014, 7.7),
            T("Moon Garden", 2023, 7.8), T("Glass City", 2021, 7.1, show: true), T("Iron Valley", 2020, 7.3), T("The Kite", 2018, 7.0), T("Ember Road", 2022, 7.5) };
        var because = new[] { T("Paper Moon", 2015), T("Old Town", 2012), T("Riverbank", 2019), T("Cloud Atlas Bay", 2010), T("Small Hours", 2021) };
        var anime = new[] { T("Frost Mage", 2023, 8.8, show: true, anime: true), T("Blue Orchestra", 2022, 8.1, show: true, anime: true), T("Spirit Rail", 2021, 8.0, show: true, anime: true), T("Tidal Hearts", 2020, 7.9, show: true, anime: true) };
        var sagaNext = T("Across the Lines", 2023, 8.4);
        var coming = new[] { new DiscoverPick(T("Northern Lights II", 0, days: 8), Magazine.By(focusPerson)), new DiscoverPick(T("Beyond the Lines", 0, days: 30), Magazine.NextIn("Lines")),
            new DiscoverPick(T("Harbour Nights", 0, days: 44), Magazine.InCinemas), new DiscoverPick(T("Wolf Song", 0, days: 64), Magazine.InCinemas) };
        var moods = Magazine.Moods.Select(m => new DiscoverMood(m.Key, m.Name, Enumerable.Range(0, 12).Select(i => T($"{m.Name} {i + 1}", 2010 + i)).ToList())).ToList();
        var rows = new List<DiscoverRow>
        {
            new(DiscoverReason.Person, "person:Alex Martin", Discovery.PersonRow(focusPerson.Name), Discovery.PersonWhy(6, true), focus) { Person = focusPerson },
            new(DiscoverReason.Because, "because:1", Magazine.Because("Night Train"), "", because),
            new(DiscoverReason.Genre, "anime", Magazine.AnimeRow, Magazine.AnimeWhy, anime),
            new(DiscoverReason.Coming, "coming", Magazine.ComingRow, Magazine.ComingWhy, [.. coming.Select(x => x.Title)]),
        };
        var page = new DiscoverPage(pick, Magazine.By(focusPerson), rows, new HashSet<int>())
        {
            Picks = [new(pick, Magazine.By(focusPerson))], Sagas = [new DiscoverSagaCard(1, "The Lines Collection", 2, 3, sagaNext, "/b.jpg")], Trending = top,
            Coming = coming, Moods = moods, Films = 142, Shows = 38, Genre = ("Drama", 18),
        };
        var was = _demo;
        using var stand = new JellyfinClient(new Connection("http://127.0.0.1:9/", "gallery", "Alex", "", "gallery"));
        try
        {
            _demo = false;
            _discover = (stand, page, DateTimeOffset.UtcNow); _discoverTitle = null; _discoverKind = DiscoverKind.All;
            foreach (var choice in DiscoverKinds.Children.OfType<RadioButton>()) choice.IsChecked = Equals(choice.Tag, DiscoverKind.All);
            DiscoverOverlay.Visibility = Visibility.Visible; DiscoverOverlay.Opacity = 1;
            Width = 1440; Height = 900;
            RenderDiscover(); SmoothScroll.Jump(DiscoverScroll); UpdateLayout();
            await CaptureAsync(output, "24-discover");
            var blocks = DiscoverRows.Children.Count;
            var ranks = Descendants<OutlinedNumber>(DiscoverRows).Count();
            if (blocks < 6 || ranks != 10 || DiscoverHead.Visibility != Visibility.Visible)
                throw new InvalidOperationException($"Discover shows {blocks} blocks and {ranks} ranks (6 and 10 expected), heading {DiscoverHead.Visibility}.");
            DiscoverScroll.UpdateLayout(); SmoothScroll.Jump(DiscoverScroll, 860); UpdateLayout();
            await CaptureAsync(output, "24-discover-more");
            SmoothScroll.Jump(DiscoverScroll, 1720); UpdateLayout();
            await CaptureAsync(output, "24-discover-end");
            // Anime: only its titles (the Top 10 and the moods leave, too thin or films).
            DiscoverKinds.Children.OfType<RadioButton>().First(x => Equals(x.Tag, DiscoverKind.Anime)).IsChecked = true; UpdateLayout();
            await CaptureAsync(output, "24-discover-anime");
            var animeBlocks = DiscoverRows.Children.Count;
            DiscoverKinds.Children.OfType<RadioButton>().First(x => Equals(x.Tag, DiscoverKind.All)).IsChecked = true; UpdateLayout();
            await OpenDiscoveredAsync(top[0], Magazine.TopRow, Magazine.TopWhy, top); UpdateLayout();
            await CaptureAsync(output, "24-discover-title");
            if (DiscoverHead.Visibility == Visibility.Visible || DiscoverHero.Visibility != Visibility.Visible) throw new InvalidOperationException("A title opened from Discover keeps the page's heading.");
            await BackToDiscoverAsync();
            // « Surprise me »: the draw while it lasts, the title drawn, another one (the earlier draws appear), back to the page.
            _surpriseRefused = [];
            var drawing = OpenSurpriseAsync();
            await Task.Delay(450); UpdateLayout();
            await CaptureAsync(output, "24-discover-surprise-draw");
            await drawing; UpdateLayout();
            await Task.Delay(300);
            await CaptureAsync(output, "24-discover-surprise");
            if (_surpriseShown is not { } first || _surpriseResult?.Visibility != Visibility.Visible) throw new InvalidOperationException("Surprise me drew nothing.");
            await DrawSurpriseAsync(); UpdateLayout();
            await Task.Delay(300);
            await CaptureAsync(output, "24-discover-surprise-again");
            if (_surpriseShown?.Title.Key == first.Title.Key || _surpriseEarlier.Count != 2) throw new InvalidOperationException($"Another one drew {_surpriseShown?.Title.Name} after {first.Title.Name}, {_surpriseEarlier.Count} earlier draws.");
            await CloseSurpriseAsync();
            if (SurpriseOpen) throw new InvalidOperationException("Surprise me stays open.");
            return $"24-discover: {blocks} blocks, {ranks} ranks; Anime tab {animeBlocks} blocks; a title opened and back; surprise {first.Title.Name} then {_surpriseEarlier[^1].Title.Name}";
        }
        finally
        {
            DiscoverOverlay.Visibility = Visibility.Collapsed; SurpriseLayer.Visibility = Visibility.Collapsed; _discover = null; _discoverTitle = null; _surpriseRefused = null; _demo = was;
        }
    }
}
