using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Home's first screen (« The picture down to the bottom », 2026-12-24) at Mira's smallest window, at ogsas's, at a usual one
    /// and at a very wide one: « Continue watching » whole on the picture, a whole number of cards, everything where
    /// <see cref="HomeFront"/> puts it; the banner at its usual height when that row is not the first one; a long name without a
    /// logo; the facts readable over a white picture; the keyboard's way from « Watch » to the first card, the page still.
    /// </summary>
    private async Task<List<string>> CheckHomeFrontAsync(string output)
    {
        var wrong = new List<string>(); var drawn = new List<string>(); var rows = _settings.HomeRows; var kept = _demoItems; var when = "";
        void Wrong(bool bad, string what) { if (bad) wrong.Add($"Home {when} at {ActualWidth:0} × {ActualHeight:0}: {what}"); }
        Rect At(FrameworkElement element) => element.TransformToAncestor(LibraryScroll).TransformBounds(new Rect(element.RenderSize));
        static IEnumerable<T> Within<T>(DependencyObject root) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T found) yield return found;
                foreach (var below in Within<T>(child)) yield return below;
            }
        }
        // An animation's value only changes when WPF draws: on a busy machine nothing may be drawn for more than 100 ms, and what
        // is still on its way looks still (CI, 2026-12-24: the shade asked at .6 read at .3, the buttons 5 units too low).
        static async Task Drawn(int frames)
        {
            var drawn = new TaskCompletionSource(); var last = TimeSpan.MinValue; var seen = 0;
            void Frame(object? sender, EventArgs e) { if (e is RenderingEventArgs { RenderingTime: var at } && at != last) { last = at; if (++seen >= frames) drawn.TrySetResult(); } }
            CompositionTarget.Rendering += Frame;
            try { await Task.WhenAny(drawn.Task, Task.Delay(3000)); } finally { CompositionTarget.Rendering -= Frame; }
        }
        // Until nothing moves or fades any more: a new title's texts rise, its picture and its shade come in, longer than usual on a busy machine.
        async Task Settled()
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); UpdateLayout(); await Task.Delay(150); await Drawn(2);
            for (int still = 0, turn = 0; still < 2 && turn < 40; turn++)
            {
                UpdateLayout(); var before = Look(); await Task.Delay(60); await Drawn(2); UpdateLayout(); var now = Look();
                still = (now.Place - before.Place).Length < .1 && Math.Abs(now.Light - before.Light) < .002 ? still + 1 : 0;
            }
        }
        (Point Place, double Light) Look() => (At(HeroPlay).TopLeft, HeroCopy.Opacity + HeroImage.Opacity + (_heroShade?.Opacity ?? 0));
        async Task Home(string name, int width, int height)
        {
            when = name; Width = width; Height = height;
            SettingsOverlay.Visibility = DetailOverlay.Visibility = LoginOverlay.Visibility = Visibility.Collapsed;
            ResetFilters(); _catalog.View = "home"; _catalog.Favorites = false; ShowFavoritesFilter(); RenderDemo(); SmoothScroll.Jump(LibraryScroll);
            // A page drawn again while its banner loads draws it once more: until the last of them.
            Task ready; do { ready = _heroReady; await ready; } while (!ReferenceEquals(ready, _heroReady));
            await Settled();
        }
        async Task Capture(string name) { await CaptureAsync(output, name); drawn.Add(name); }
        // The texts, the buttons and the bars, whatever lies under the banner.
        void Placed(bool row)
        {
            var place = _homePlace; double width = LibraryScroll.ActualWidth, height = LibraryScroll.ActualHeight;
            Wrong(place.Row != row, $"the row is {(place.Row ? "" : "not ")}on the picture");
            Wrong(Math.Abs(At(Hero).Height - (row ? height : Math.Clamp(height * .7, HeroLeast, HeroMost))) > 1, $"the banner is {At(Hero).Height:0.#} high");
            Rect play = At(HeroPlay), facts = At(HeroFacts), name = At(HeroTitle.IsVisible ? HeroTitle : HeroLogo);
            var bottom = place.Height - place.Foot;
            Wrong(Math.Abs(play.Bottom - bottom) > 1 || Math.Abs(play.Height - HomeFront.Buttons) > .6, $"the buttons go from {play.Top:0.#} to {play.Bottom:0.#}, not down to {bottom:0.#}");
            Wrong(Math.Abs(facts.Top - place.FactsTop) > 1, $"the facts start at {facts.Top:0.#}, not at {place.FactsTop:0.#}");
            Wrong(name.Top < HomeFront.Top - 1, $"the name starts at {name.Top:0.#}, under the window's buttons");
            Wrong(name.Bottom > facts.Top - HomeFront.UnderName + 2, $"the name ends at {name.Bottom:0.#}, over the facts at {facts.Top:0.#}");
            Wrong(HeroFacts.DesiredSize.Width > HeroCopy.Width + 1, "the facts are cut off");
            foreach (var button in new[] { HeroPlay, HeroFavorite }) Wrong(At(button).Right > width - 40, "a button is cut off");
            var bars = HeroDots.Children.OfType<Button>().ToList(); if (bars.Count == 0) { Wrong(true, "no bars"); return; }
            var last = At((FrameworkElement)bars[^1].Content); var first = At(bars[0]);
            Wrong(Math.Abs(last.Right - (width - HomeFront.BarsEdge)) > 1, $"the bars end at {last.Right:0.#}, not at {width - HomeFront.BarsEdge:0.#}");
            Wrong(Math.Abs((first.Top + first.Bottom) / 2 - (play.Top + play.Bottom) / 2) > 1, "the bars are not at the buttons' height");
            Wrong(first.Left < At(HeroFavorite).Right, "the bars lie over the buttons");
        }
        void WholeRow()
        {
            double width = LibraryScroll.ActualWidth, height = LibraryScroll.ActualHeight;
            var cards = ResumeCards.Children.OfType<MediaCard>().ToList(); if (cards.Count == 0) { Wrong(true, "no card to go on with"); return; }
            var words = Within<TextBlock>(cards[0]).Where(x => x.IsVisible && x.Text.Length > 0).Max(x => At(x).Bottom);
            Wrong(words > height - 6 || At(cards[0]).Bottom > height, $"the first row's last line ends at {words:0.#}, its cards at {At(cards[0]).Bottom:0.#}, in a page {height:0.#} high");
            Wrong(At(cards[0]).Bottom < height - HomeFront.RowFoot - 1.5, $"the first row ends {height - At(cards[0]).Bottom:0.#} above the edge");
            var (columns, card) = HomeFront.Cards(width - HomeFront.Sides);
            Wrong(Math.Abs(cards[0].ActualWidth - card) > .6, $"a card is {cards[0].ActualWidth:0.#} wide, not {card}");
            if (cards.Count >= columns) Wrong(At(cards[columns - 1]).Right is var right && (right > width - 40 + 1 || right < width - 40 - columns), $"{columns} cards end at {right:0.#}, not at {width - 40:0.#}");
            Wrong(cards.Count <= columns && ResumeScroll.ScrollableWidth > 1, $"{cards.Count} cards all shown, still {ResumeScroll.ScrollableWidth:0.#} to scroll");
        }
        // The least contrast (all but one point in a hundred) of the facts' grey over what is drawn under them, the words taken away.
        double Contrast()
        {
            var under = At(HeroFacts); HeroCopy.Visibility = Visibility.Hidden; UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(Hero.ActualWidth), (int)Math.Ceiling(Hero.ActualHeight), 96, 96, PixelFormats.Pbgra32); bitmap.Render(Hero);
            HeroCopy.Visibility = Visibility.Visible; UpdateLayout();
            int across = (int)Math.Min(HeroFacts.DesiredSize.Width, HeroCopy.Width), down = (int)under.Height; var pixels = new byte[across * down * 4]; bitmap.CopyPixels(new Int32Rect((int)under.X, (int)under.Y, across, down), pixels, across * 4, 0);
            static double Light(double r, double g, double b) { static double Line(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); return .2126 * Line(r) + .7152 * Line(g) + .0722 * Line(b); }
            var lights = Enumerable.Range(0, across * down).Select(i => Light(pixels[4 * i + 2] / 255d, pixels[4 * i + 1] / 255d, pixels[4 * i] / 255d)).Order().ToList(); var grey = ((SolidColorBrush)HeroFacts.Foreground).Color;
            return (Light(grey.R / 255d, grey.G / 255d, grey.B / 255d) + .05) / (lights[(int)(.99 * (lights.Count - 1))] + .05);
        }

        var titles = (_demoItems ?? DemoLibrary.Items()).ToList();
        // Enough titles under way for the row to scroll, and additions besides.
        List<MediaItem> Items(int underway) => [.. Enumerable.Range(0, 14).Select(i => titles[i % titles.Count] with
        {
            Id = $"front-{i}", Type = i % 3 == 2 ? "Series" : "Movie", ChildCount = 2,
            UserData = new() { PlaybackPositionTicks = i < underway ? TimeSpan.FromMinutes(30).Ticks : 0, IsFavorite = i % 5 == 0 }
        })];
        await AtAnySizeAsync(async () =>
        {
            foreach (var (width, height, name) in new[] { (960, 600, "minimum"), (1347, 851, "ogsas"), (1440, 960, "usual"), (2194, 1234, "wide") })
            {
                _settings.HomeRows = ""; _demoItems = Items(8); await Home("with its row", width, height);
                Placed(true); if (_homePlace.Row) WholeRow(); await Capture("01b-home-" + name);
                // Its next row's title stands as far under it as any two rows of posters do.
                _demoItems = Items(0); await Home("with nothing under way", width, height); Placed(false); if (width is 960 or 1347) await Capture("01b-home-fresh-" + name);
            }
            foreach (var (width, height) in new[] { (960, 600), (1347, 851) })
            {
                // The demo fills no row of its own: its favourites are given here.
                _demoItems = Items(8); _catalog.Shelves[HomeLayout.Favorites] = [.. _demoItems.Where(x => x.UserData.IsFavorite)];
                _settings.HomeRows = "favorites,continue"; await Home("with « Continue watching » second", width, height); Placed(false);
                if (width == 1347)
                {
                    await Capture("01b-home-second");
                    var shelves = _shelves.Values.Select(x => x.Cards.Children.OfType<MediaCard>().FirstOrDefault()).Append(Within<MediaCard>(PosterCards).FirstOrDefault()).OfType<MediaCard>().Where(x => x.IsVisible).Select(x => x.ActualWidth).ToList();
                    Wrong(shelves.Count > 1 && shelves.Max() - shelves.Min() > .6, "the posters of two rows are not as wide: " + string.Join(", ", shelves.Select(x => $"{x:0.#}")));
                }
                _catalog.Shelves.Remove(HomeLayout.Favorites);
                _settings.HomeRows = "-continue"; await Home("with « Continue watching » put away", width, height); Placed(false);
                _settings.HomeRows = ""; await Home("with a disk in trouble", width, height); HomeDisk.Visibility = Visibility.Visible; PlaceHomeFront(); await Settled(); Placed(false);
                HomeDisk.Visibility = Visibility.Collapsed; PlaceHomeFront(); await Settled(); Placed(true);
                // A long name without a logo, on two lines; an episode's facts; no picture at all.
                _demoItems = [.. Items(8).Select(x => x with { Name = "The Extraordinary and Entirely True Adventures of the Last Lighthouse Keeper", Genres = ["Science Fiction & Fantasy", "Action & Adventure", "Documentary"] })];
                await Home("with a long name", width, height); Placed(true);
                Wrong(HeroTitle.ActualHeight > 2 * HeroTitle.LineHeight + 1.5, $"the name is {HeroTitle.ActualHeight:0.#} high");
                if (width == 960) await Capture("01b-home-long-name");
                HeroImage.Source = null; UpdateLayout(); Placed(true);
                // The worst picture there is: white everywhere.
                var white = new WriteableBitmap(1920, 1080, 96, 96, PixelFormats.Bgra32, null); var paper = new byte[1920 * 1080 * 4]; Array.Fill(paper, (byte)255); white.WritePixels(new Int32Rect(0, 0, 1920, 1080), paper, 1920 * 4, 0); white.Freeze();
                HeroPreviousImage.Source = null; HeroImage.BeginAnimation(OpacityProperty, null); HeroImage.Opacity = 1; HeroImage.Source = white; ShadeHero(await HeroStrengthAsync(white, _heroFactsWidth), 0); await Settled();
                var contrast = Contrast(); Wrong(contrast < 4.5, $"over a white picture, the facts have a contrast of {contrast:0.00} (a line {_heroFactsWidth:0} wide, drawn {HeroFacts.DesiredSize.Width:0}, shade {_heroShade?.Tag} drawn {_heroShade?.Opacity:0.000})");
                if (width == 1347) await Capture("01b-home-white");
                HeroImage.Source = null;
            }
            // ↓ from « Watch »: the first card, the page where it was.
            _demoItems = Items(8); await Home("by the keyboard", 1347, 851);
            Activate(); HeroPlay.Focus(); await Task.Delay(100);
            if (HeroPlay.IsFocused)
            {
                HeroPlay.MoveFocus(new TraversalRequest(FocusNavigationDirection.Down)); await Settled();
                Wrong(Keyboard.FocusedElement is not MediaCard card || !card.IsDescendantOf(ResumeCards), $"↓ from Watch goes to {(Keyboard.FocusedElement as FrameworkElement)?.Name} {Keyboard.FocusedElement?.GetType().Name}");
                Wrong(LibraryScroll.VerticalOffset > .5, $"the page scrolled by {LibraryScroll.VerticalOffset:0.#}");
                // ↑ from that card: back to the texts over the row, though the row keeps ↑ and ↓ for itself.
                (Keyboard.FocusedElement as UIElement)?.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this)!, 0, Key.Up) { RoutedEvent = PreviewKeyDownEvent });
                Wrong(Keyboard.FocusedElement is not UIElement above || !above.IsDescendantOf(Hero), $"↑ from the first card goes to {(Keyboard.FocusedElement as FrameworkElement)?.Name} {Keyboard.FocusedElement?.GetType().Name}");
                // Tab: the buttons, the bars, then the row.
                HeroPlay.Focus(); var order = new List<int>();
                for (var i = 0; i < 20 && Keyboard.FocusedElement is UIElement at; i++)
                {
                    var rank = at.IsDescendantOf(HeroCopy) ? 0 : at.IsDescendantOf(HeroDots) ? 1 : at.IsDescendantOf(ResumeSection) ? 2 : 3;
                    if (order.Count == 0 || order[^1] != rank) order.Add(rank);
                    if (rank >= 2) break;
                    at.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                }
                Wrong(!order.SequenceEqual([0, 1, 2]), "Tab goes through " + string.Join(" → ", order.Select(x => new[] { "the buttons", "the bars", "the row", "elsewhere" }[x])));
            }
            else drawn.Add("INFO: no keyboard focus on this screen, ↓ and Tab not tried");
        });
        _settings.HomeRows = rows; _demoItems = kept; Width = 1440; Height = 960; when = "again"; await Home("again", 1440, 960);
        if (wrong.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, wrong));
        return drawn;
    }
}
