using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// A series' first screen (« Droit aux épisodes », 2026-12-24) at ogsas's window, at Mira's smallest and at a usual one: its
    /// first row of episodes whole, to its date, as the page opens; everything where SeriesFront puts it; nothing moves as its
    /// logo, its list, its rights and its files come late; its summary on two lines, opened and folded again by the keyboard;
    /// its facts and its summary readable over a white picture; a long name without a logo; what its « ⋮ » holds.
    /// </summary>
    private async Task CheckSeriesFrontAsync(AnimeStand stand, MediaItem like, AnimeOnTitle linked, List<string> wrong, Func<string, Task> draw)
    {
        const string summary = "Decades after her party brought peace to the land, the last mage of the old kingdom sets out again on the road they once took together. On the way she meets the people her friends left behind, and learns what the years she never counted meant to them. A quiet journey to the north, one village at a time, with a student who has everything to learn and a promise made long ago to keep.";
        var series = like with
        {
            Name = "The Last Mage",
            Overview = summary,
            ProductionYear = 2023,
            Status = "Ended",
            EndDate = new DateTimeOffset(2024, 3, 22, 0, 0, 0, TimeSpan.Zero),
            CommunityRating = 8.8f,
            OfficialRating = "FR-12",
            ChildCount = 2,
            Taglines = [],
            RemoteTrailers = [new() { Name = "Trailer", Url = "https://www.youtube.com/watch?v=abcdefghijk" }]
        };
        var episodes = Enumerable.Range(1, 24).Select(x => new MediaItem
        {
            Id = $"front-{x}", Type = "Episode", SeriesId = series.Id, SeriesName = series.Name, Name = $"Part {x}", ParentIndexNumber = 2, IndexNumber = x,
            RunTimeTicks = TimeSpan.FromMinutes(24).Ticks, LocationType = "FileSystem", PremiereDate = new DateTimeOffset(2025, 1, x, 0, 0, 0, TimeSpan.Zero), UserData = new() { Played = x < 3 }
        }).ToList();
        async Task Settled() { await AtRestAsync(); }
        async Task Come(Func<bool> there, string what) { for (var i = 0; i < 100 && !there(); i++) await Task.Delay(20); await Settled(); if (!there()) wrong.Add($"a series' first screen: {what}."); }
        void Wrong(bool bad, string what) { if (bad) wrong.Add($"a series' first screen at {Width:0} × {Height:0}: {what}."); }
        async Task Open(MediaItem item)
        {
            _demo = true; await ShowDetailsAsync(item); _demo = false; _subtitleRight = null; _syncExtension = null; _seasonTools = default;
            (_titleMore, _titleMoreKnown) = ((item.Id, false, false, false), item.Id);
            _episodes = [.. episodes]; _detailNext = episodes[2]; _seriesVirtuals = []; _episodesRead = true; _seasonBusy = true; SeasonSelector.Items.Clear(); _seasonBusy = false;
            FillSeasons(); RenderEpisodes(); UpdateDetailPlayLabel(); ShowTitleMore(item);
            for (var i = 0; i < 150 && _titleOpening is not null; i++) await Task.Delay(20);
            await Settled();
        }
        Rect At(FrameworkElement element) => element.TransformToAncestor(DetailScroll).TransformBounds(new Rect(element.RenderSize));
        Hyperlink? More() => DetailOverview.Inlines.OfType<Hyperlink>().FirstOrDefault();
        string Said() => string.Concat(DetailOverview.Inlines.SelectMany(x => x is Hyperlink link ? link.Inlines : Enumerable.Repeat(x, 1)).OfType<Run>().Select(x => x.Text));
        // Where each line is.
        Dictionary<string, double> Places() => new()
        {
            ["the logo's place"] = At(DetailNamePlace).Bottom, ["the facts"] = At(DetailMeta).Top, ["the summary"] = At(DetailOverview).Top, ["Watch"] = At(DetailPlay).Bottom, ["♥"] = At(FavoriteButton).Left, ["the seasons"] = At(EpisodesHead).Top, ["the episodes"] = At(_tiles[0].Picture).Top, ["the picture"] = At(DetailHero).Bottom,
        };
        void Still(Dictionary<string, double> before, string when) { foreach (var (name, now) in Places()) Wrong(Math.Abs(now - before[name]) > .6, $"{name} went from {before[name]:0.#} to {now:0.#} as {when}"); }
        // The row's last line is its date; what follows it (a summary, its copy on this PC) is for whoever scrolls.
        void Placed(string when)
        {
            var place = _seriesPlace!; double height = DetailScroll.ActualHeight, row = At(_episodeMeta[episodes[0].Id].Text).Bottom, text = At(DetailHeroText).Top;
            Wrong(row > height + .5, $"the first row of episodes ends at {row:0.#}, the window at {height:0.#} {when}");
            foreach (var (name, at, wanted) in new[] { ("the buttons end", At(DetailPlay).Bottom, place.Buttons), ("the seasons are", At(EpisodesHead).Top, place.Line), ("the episodes are", At(_tiles[0].Picture).Top, place.Tiles), ("the picture ends", At(DetailHero).Bottom, place.Hero), ("a tile's picture is high", _tiles[0].Picture.ActualHeight, place.Still) })
                Wrong(Math.Abs(at - wanted) > 1, $"{name} at {at:0.#} for {wanted:0.#} {when}");
            Wrong(text < SeriesFront.Top - .6, $"the text starts at {text:0.#}, over the back arrow {when}");
        }

        foreach (var (width, height, name) in new[] { (1347d, 851d, "his"), (960d, 600d, "small"), (1440d, 900d, "usual") })
        {
            Width = width; Height = height; UpdateLayout();
            var rights = new TaskCompletionSource(); var answer = new TaskCompletionSource();
            stand.RightsLater = rights.Task; stand.TitleLater = answer.Task; stand.Title = linked;
            await Open(series); Placed("as the page opens");
            Wrong(DetailMeta.Text != SeriesFront.Facts(series) || DetailMeta.Text.Contains(L("saison", "season"), StringComparison.Ordinal), $"the facts say « {DetailMeta.Text} »");
            Wrong(Math.Abs(DetailOverview.ActualHeight - 52) > 1 || More() is null || !Said().EndsWith("… " + ReadMore.Replace(' ', '\u00A0'), StringComparison.Ordinal), $"the summary is {DetailOverview.ActualHeight:0.#} high and reads « {Said()} »");
            Wrong(AutomationProperties.GetName(DetailOverview) != summary, "a screen reader does not hear the whole summary");
            // The list, the rights, a logo (as wide as they come), the file and the sizes, after the page.
            var before = Places();
            answer.SetResult(); await Come(() => SeasonList.IsVisible, "the list does not come"); rights.SetResult(); await Come(() => SeasonMoreButton.IsVisible, "the season's « ⋮ » does not come"); Still(before, "the list and the rights came");
            _titleMore = (series.Id, true, true, true); _mayFollow = true; ShowTitleMore(series); _detailSize = 42_000_000_000; RenderDetailMeta(); await Settled(); Still(before, "« ⋮ » and the sizes came");
            Wrong(!FilesButton.IsVisible || !DetailFilesBlock.IsVisible || DetailFiles.Text != SeriesFront.Copy(series, null, TitleStorage.Text(_detailSize)), $"« ⋮ » is {FilesButton.Visibility}, the copy reads « {DetailFiles.Text} »");
            var logo = new RenderTargetBitmap(1040, 260, 96, 96, PixelFormats.Pbgra32); var ink = new DrawingVisual();
            using (var context = ink.RenderOpen()) context.DrawRoundedRectangle(Palette.Get("Text"), null, new Rect(0, 0, 1040, 260), 40, 40);
            logo.Render(ink); logo.Freeze(); before.Remove("the logo's place");
            DetailLogo.Source = logo; DetailLogo.Visibility = Visibility.Visible; DetailTitle.Visibility = Visibility.Collapsed; await Settled();
            foreach (var (line, now) in Places()) if (before.TryGetValue(line, out var was)) Wrong(Math.Abs(now - was) > .6, $"{line} went from {was:0.#} to {now:0.#} as the logo came");
            Placed("with a logo"); await Task.Delay(500); await draw("title-front-" + name);

            // « Read more » by the keyboard: the episodes go down by what it adds, all over them stays; « Show less » puts everything back.
            before = Places(); var top = At(DetailHeroText).Top; More()!.Focus(); More()!.DoClick(); await Settled();
            var added = DetailOverview.ActualHeight - 52; var opened = Places();
            Wrong(added < 20 || !Said().StartsWith(summary, StringComparison.Ordinal), $"« Read more » adds {added:0.#} and shows « {Said()} »");
            Wrong(!ReferenceEquals(Keyboard.FocusedElement, More()) && !ReferenceEquals(FocusManager.GetFocusedElement(this), More()), $"after « Read more » the keyboard is on {FocusManager.GetFocusedElement(this)}");
            Wrong(Math.Abs(At(DetailHeroText).Top - top) > .6 || Math.Abs(opened["the episodes"] - before["the episodes"] - added) > 1 || Math.Abs(opened["Watch"] - before["Watch"] - added) > 1, $"« Read more » adds {added:0.#}: the text starts at {At(DetailHeroText).Top:0.#} for {top:0.#}, the episodes went down by {opened["the episodes"] - before["the episodes"]:0.#}");
            if (name == "his") await draw("title-front-open");
            More()!.DoClick(); await Settled(); Still(before, "the summary folded back");

            // A white picture: the shade is dosed for it, and what is drawn under the facts and the summary keeps 4.5:1 with their grey.
            var white = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 255, 255, 255, 255 }, 4); var page = new WriteableBitmap(new FormatConvertedBitmap(new TransformedBitmap(white, new ScaleTransform(640, 360)), PixelFormats.Bgra32, null, 0)); page.Freeze();
            // Worked out away from the window's thread: waited for by what it is for, as the shade of the picture before may already be dark.
            SetDetailBackdrop(page, animate: false); await Settled(); var ratio = Contrast();
            for (var i = 0; i < 60 && ratio < 4.5; i++) { await Task.Delay(50); ratio = Contrast(); }
            Wrong(ratio < 4.5, $"over a white picture the text has {ratio:0.0}:1, its shade at {_seriesShade!.Opacity:0.00}"); if (name != "usual") await draw("title-front-white-" + name);
            Keyboard.ClearFocus();
        }

        // Without a logo: a long name on two lines at most, a tagline only where the row stays whole.
        foreach (var (width, height, name) in new[] { (1347d, 851d, "his"), (960d, 600d, "small") })
        {
            Width = width; Height = height; UpdateLayout(); await Open(series with { Name = "The Last Mage and the Seven Lanterns of the Northern Road", Taglines = ["The journey starts where the story ended."], Overview = "A short one." });
            Placed("with a long name"); Wrong(DetailTitle.ActualHeight > 2 * DetailTitle.LineHeight + 1 || DetailTitle.FontSize < SeriesFront.NameLeast, $"the name is {DetailTitle.ActualHeight:0.#} high in letters of {DetailTitle.FontSize:0}");
            Wrong(DetailTagline.IsVisible != (height > 700), $"the tagline is {DetailTagline.Visibility}"); Wrong(More() is not null, "« Read more » after a summary shown whole");
            await draw("title-front-name-" + name);
        }

        // A very long summary opened brings « Show less » into view, never past its own beginning; folded, the page is back where it was.
        foreach (var (width, height) in new[] { (1347d, 851d), (960d, 600d) })
        {
            Width = width; Height = height; UpdateLayout(); await Open(series with { Overview = string.Join(' ', Enumerable.Repeat(summary, 6)) });
            var before = Places(); More()!.Focus(); More()!.DoClick(); await Settled();
            Wrong(DetailScroll.VerticalOffset < 1 || At(DetailOverview).Top < 0, $"a summary {DetailOverview.ActualHeight:0} high opened, the page is at {DetailScroll.VerticalOffset:0} and the summary starts at {At(DetailOverview).Top:0}");
            More()!.DoClick(); await Settled(); Wrong(DetailScroll.VerticalOffset > .5, $"a long summary folded back leaves the page at {DetailScroll.VerticalOffset:0}"); Still(before, "a long summary folded back");
        }

        // A film opened between two visits: it takes nothing from the series, and the series finds its own summary again.
        Width = 1347; Height = 851; UpdateLayout(); await Open(series); _detailSize = 42_000_000_000; RenderDetailMeta();
        Wrong(DetailFilesBlock.Visibility != Visibility.Visible, "its copy is not said before a film is opened");
        var film = like with { Id = "front-film", Type = "Movie", Name = "The Lantern", Overview = "A keeper of lanterns walks down to the sea.", Taglines = [], ChildCount = null };
        _demo = true; await ShowDetailsAsync(film); _demo = false; for (var i = 0; i < 150 && _titleOpening is not null; i++) await Task.Delay(20);
        await Settled();
        Wrong(DetailFilesBlock.Visibility == Visibility.Visible, $"a film opened after it keeps its copy, « {DetailFiles.Text} »");
        Wrong(DetailAsideOverview.Text != film.Overview || Said() != film.Overview || AutomationProperties.GetName(DetailOverview) == summary, $"a film opened after it says « {Said()} »");
        await Open(series); Placed("opened again after a film");
        Wrong(More() is null || !Said().StartsWith(summary[..40], StringComparison.Ordinal) || AutomationProperties.GetName(DetailOverview) != summary, $"opened again after a film, its summary reads « {Said()} »");

        // Its « ⋮ », in the order of the mock-ups; ticked once followed.
        Width = 1347; Height = 851; UpdateLayout(); await Open(series); _titleMore = (series.Id, false, true, true); _mayFollow = true; _detailFollow = null;
        List<string> Held() => TitleMenu()?.Items.Cast<Control>().Select(x => x is MenuItem item ? (item.IsChecked ? "✓ " : "") + item.Header : "—").ToList() ?? [];
        string[] first = [L("Suivre…", "Follow…"), L("Garder la saison 2 sur ce PC", "Keep season 2 on this PC"), Trailers.Tip(series), "—"];
        if (!Held().Take(4).SequenceEqual(first)) wrong.Add("a series' « ⋮ » holds " + string.Join(" | ", Held()));
        _detailFollow = new("f", series.Id, series.Name, null, DateTimeOffset.UtcNow, null, null, false, null, null, [], []); if (Held().FirstOrDefault() != "✓ " + L("Suivie", "Following")) wrong.Add("a series followed, its « ⋮ » holds " + string.Join(" | ", Held()));
        if (OfflineButton.IsVisible || TrailerButton.IsVisible) wrong.Add("a series' row still has « Keep on this PC » or its trailer");
        if (DetailPlay.ToolTip as string != SeriesFront.PlayTip(episodes[2], DateTime.Now, false) && DetailPlay.ToolTip as string != SeriesFront.PlayTip(episodes[2], DateTime.Now.AddMinutes(-1), false)) wrong.Add($"the bubble of Watch says « {DetailPlay.ToolTip} »");
        _detailFollow = null; _mayFollow = false; Width = 1440; Height = 900;

        // The least contrast (all but one point in a hundred) of the facts' grey over what is drawn under them, their words taken away.
        double Contrast()
        {
            DetailHeroText.Opacity = 0; UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(DetailHero.ActualWidth), (int)Math.Ceiling(DetailHero.ActualHeight), 96, 96, PixelFormats.Pbgra32); bitmap.Render(DetailHero);
            DetailHeroText.Opacity = 1;
            var from = DetailMeta.TransformToAncestor(DetailHero).Transform(new Point()); var to = DetailOverview.TransformToAncestor(DetailHero).Transform(new Point(DetailOverview.ActualWidth, DetailOverview.ActualHeight));
            int left = (int)from.X, top = (int)from.Y, across = (int)(to.X - from.X), down = (int)(to.Y - from.Y); var pixels = new byte[across * down * 4]; bitmap.CopyPixels(new Int32Rect(left, top, across, down), pixels, across * 4, 0);
            static double Light(double r, double g, double b) { static double Line(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); return .2126 * Line(r) + .7152 * Line(g) + .0722 * Line(b); }
            var under = Enumerable.Range(0, across * down).Select(i => Light(pixels[4 * i + 2] / 255d, pixels[4 * i + 1] / 255d, pixels[4 * i] / 255d)).Order().ToList(); var grey = ((SolidColorBrush)DetailMeta.Foreground).Color;
            return (Light(grey.R / 255d, grey.G / 255d, grey.B / 255d) + .05) / (under[(int)(.99 * (under.Count - 1))] + .05);
        }
    }
}
