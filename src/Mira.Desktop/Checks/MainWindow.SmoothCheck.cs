using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mira.Checks;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// How smooth Mira's pages are (--smooth-check &lt;folder&gt;, with --data): Mira signed in to a Jellyfin answered inside it
    /// (<see cref="StandInJellyfin"/>: 240 films, 36 series, their pictures as JPEG, a home network's delay), its window at
    /// the size of the primary screen's work area (as maximized), then the wheel down and up the pages, the rail's pages one
    /// after the other (first visit, then again), a title's page opened, scrolled and closed, Réglages. Each phase's frames
    /// (<see cref="FrameMeter"/>) in report.txt, report.json and summary.md, captures beside them. The window stays out of
    /// sight: off screen (default), or with --smooth-placement edge its first pixel on the screen's last one, under
    /// everything (Windows draws a window wholly off screen? that is what the edge measures against), never activated.
    /// --smooth-navigation: the rail and the wheel in a hurry instead (<see cref="MeasureNavigationAsync"/>).
    /// </summary>
    private async Task RunSmoothCheckAsync()
    {
        var output = Path.GetFullPath(_args[Array.IndexOf(_args, "--smooth-check") + 1]); Directory.CreateDirectory(output);
        if (Environment.GetEnvironmentVariable("MIRA_CHAOS") == "1") { await RunChaosCheckAsync(output); return; }
        if (Environment.GetEnvironmentVariable("MIRA_TRIAL") is { Length: > 0 }) { await RunTrialAsync(output); return; }
        var placement = _args.SkipWhile(x => x != "--smooth-placement").Skip(1).FirstOrDefault() ?? "offscreen";
        var lines = new List<string>(); var step = "start";
        var standIn = new StandInJellyfin { Discover = true };
        using var meter = new FrameMeter(Dispatcher);
        var system = SystemTimes(); var cpu = Process.GetCurrentProcess().TotalProcessorTime; var clock = Stopwatch.StartNew();
        string where = "";
        async Task Until(string what, Func<bool> test, double seconds)
        {
            step = what;
            for (var timer = Stopwatch.StartNew(); !test(); await Task.Delay(50))
                if (timer.Elapsed.TotalSeconds > seconds) throw new TimeoutException($"{what}: not within {seconds} s.");
        }
        string? note = null;
        // afterward: once the phase's frames are counted, what would hold the window's thread and is not the phase's own
        // (the memory read after two full collections: up to 290 ms on a runner, 2026-12-11).
        async Task Measure(string name, Func<Task> action, ScrollViewer? viewer = null, Action? afterward = null)
        {
            step = name; note = null;
            // A moment of rest between phases: what one left moving is not counted in the next.
            await Task.Delay(400);
            meter.Begin(name, viewer);
            await action();
            var phase = meter.End();
            afterward?.Invoke();
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"{name}: {phase.Frames} images en {phase.Seconds:0.00} s ({phase.Shown:P0} des rafraîchissements), {phase.MissedRefreshes} manqués, écart max {phase.GapMax:0.0} ms, travail max {phase.WorkMax:0.0} ms, présentations : {(phase.Results.Length > 0 ? phase.Results : "?")}{note}"));
            if (viewer is not null)
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"  mouvement : {phase.Moved:0} px d’écran, une place nouvelle à {phase.Fresh:P0} des rafraîchissements, arrêt le plus long {phase.Still:0.0} ms, {phase.Repeated} rafraîchissements répétés (présentations restées {(phase.PresentGaps.Length > 0 ? phase.PresentGaps : "?")}), {phase.Jerks} à-coups de vitesse (le plus fort {phase.JerkMax:P0}), dernier pixel en {phase.TailMs:0} ms ; images en retard avec : {(phase.LateCauses.Length > 0 ? phase.LateCauses : "aucune")}"));
        }
        // The wheel, and how far the list moved: a list that did not move measured nothing.
        async Task Wheel(ScrollViewer viewer, int notches, int spacing, bool down)
        {
            var from = viewer.VerticalOffset;
            await WheelAsync(viewer, notches, spacing, down);
            note = string.Create(CultureInfo.InvariantCulture, $" ; défilé de {from:0} à {viewer.VerticalOffset:0} px (sur {viewer.ScrollableHeight:0})");
        }
        async Task Shot(string name)
        {
            await Task.Delay(300);
            var visual = (FrameworkElement)Content;
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth * .5), (int)Math.Ceiling(visual.ActualHeight * .5), 48, 48, PixelFormats.Pbgra32);
            var backdrop = new DrawingVisual();
            using (var context = backdrop.RenderOpen()) context.DrawRectangle(Background, null, new Rect(0, 0, visual.ActualWidth, visual.ActualHeight));
            bitmap.Render(backdrop); bitmap.Render(visual);
            var encoder = new JpegBitmapEncoder { QualityLevel = 80 }; encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(output, name + ".jpg")); encoder.Save(file);
        }
        try
        {
            // Never the user's own profile: its cache and its pages would take in a made-up library.
            if (Array.IndexOf(_args, "--data") < 0) throw new InvalidOperationException("--smooth-check needs --data <folder>, a profile of its own.");
            KeepFullSpeed();
            where = PlaceForMeasure(placement);
            step = "sign in";
            ServerHandler = standIn;
            await RevealStartupAsync(); await (_detailRehearsed ?? Task.CompletedTask);
            await ActivateConnectionAsync(new Connection(StandInJellyfin.Server, StandInJellyfin.UserId, StandInJellyfin.UserName, StandInJellyfin.Token, _profile.DeviceId));
            await Until("Accueil loaded", () => !_catalog.Loading && PosterCards.Children.Count > 0 && ResumeCards.Children.Count > 0, 40);
            await ArtworkAsync(); await Shot("accueil");
            lines.Add($"Ouverture du compte : {standIn.Asked.Values.Sum()} demandes hors images ; plusieurs fois la même : "
                + (standIn.Asked.Where(x => x.Value > 1).OrderByDescending(x => x.Value).Select(x => $"{x.Key} ×{x.Value}").ToList() is { Count: > 0 } twice ? string.Join(" | ", twice) : "aucune"));
            if (standIn.Asked.FirstOrDefault(x => x.Value > 1 && x.Key.Contains("/Items/Filters2", StringComparison.Ordinal)) is { Key: { } again } many)
                throw new InvalidOperationException($"The genres and years are asked once as an account opens (LoadLibraryChoicesAsync): {again} ×{many.Value}.");
            // Frames that wait for WPF's own timer again (another .NET): nothing else says it, it only shows on a fast screen.
            if (Environment.GetEnvironmentVariable("MIRA_FRAME_PACE") != "off" && FramePace.Current is not { Running: true }) throw new InvalidOperationException("WPF's wait for a vsync not found (Services/FramePace.cs).");
            if (_args.Contains("--smooth-navigation")) { await MeasureNavigationAsync(Measure, text => note += text); return; }

            await Measure("Accueil : au repos", () => Task.Delay(1500));
            await MeasureBannerMenuAsync(Measure, text => note += text);
            await Measure("Accueil : molette vers le bas", () => Wheel(LibraryScroll, 10, 75, down: true), LibraryScroll);
            await Measure("Accueil : molette vers le haut", () => Wheel(LibraryScroll, 10, 75, down: false), LibraryScroll);
            await Measure("Films : ouverture (1re fois)", async () => { await GoToPageAsync("Movie"); await Task.Delay(1200); });
            await Shot("films");
            await Measure("Films : molette rapide vers le bas", () => Wheel(LibraryScroll, 30, 45, down: true), LibraryScroll);
            await Measure("Films : molette lente vers le haut", () => Wheel(LibraryScroll, 14, 110, down: false), LibraryScroll);
            await Measure("Films : retour en haut", async () => { SmoothScroll.ToTop(LibraryScroll); await SettleAsync(LibraryScroll); }, LibraryScroll);
            // The pointer resting on the grid as the wheel turns, as a hand leaves it: the cards go by under it.
            _hoverPointerForCheck = new Point(LibraryShell.ActualWidth / 2, LibraryShell.ActualHeight / 2);
            await Measure("Films : molette, pointeur sur la grille", () => Wheel(LibraryScroll, 30, 45, down: true), LibraryScroll);
            await Measure("Films : molette lente, pointeur sur la grille", () => Wheel(LibraryScroll, 14, 110, down: false), LibraryScroll);
            _hoverPointerForCheck = null; ClosePreview();
            // A wheel that turns freely (high resolution): a twentieth of a notch every 8 ms.
            await Measure("Films : molette fine", () => FineWheel(LibraryScroll, 90, 8, down: true), LibraryScroll);
            SmoothScroll.Jump(LibraryScroll);
            await Measure("Séries : ouverture (1re fois)", async () => { await GoToPageAsync("Series"); await Task.Delay(1200); });
            await Measure("Séries : molette vers le bas", () => Wheel(LibraryScroll, 14, 60, down: true), LibraryScroll);
            await Measure("Films : ouverture (2e fois)", async () => { await GoToPageAsync("Movie"); await Task.Delay(1000); });
            await Until("a film on Films", () => PosterCards.Children.OfType<MediaCard>().Any(), 10);
            var filmCard = PosterCards.Children.OfType<MediaCard>().First();
            // A title's page step by step, as Réglages below: what holds the thread between the click and the first frame.
            void Steps() { Services.FrameProbe.Flush(); note += " ; pas à pas : " + Services.FrameProbe.LastSteps; Services.FrameProbe.Forced = false; }
            Services.FrameProbe.Forced = true;
            await Measure("Fiche : ouverture", async () => { await ShowDetailsAsync(filmCard.Item); await Task.Delay(1200); Steps(); });
            await Shot("fiche");
            await Measure("Fiche : molette", () => Wheel(DetailScroll, 12, 70, down: true), DetailScroll);
            await Measure("Fiche : fermeture", async () => { await CloseDetailsAsync(); await Task.Delay(500); });
            // Its styles, templates and code met once: what every page after the first costs.
            Services.FrameProbe.Forced = true;
            await Measure("Fiche : ouverture, la deuxième", async () => { await ShowDetailsAsync(filmCard.Item); await Task.Delay(1200); Steps(); });
            await CloseDetailsAsync();
            // Settings_Click's own steps as the frame probe times them on a PC (« settings: values »…, the backdrop and the
            // way it was made), in the report: what held the thread there is chosen from them (2026-12-07).
            Services.FrameProbe.Forced = true;
            try
            {
                await Measure("Réglages : ouverture", async () =>
                {
                    Settings_Click(SettingsNav, new RoutedEventArgs()); await Task.Delay(900);
                    Services.FrameProbe.Flush(); note += " ; pas à pas : " + Services.FrameProbe.LastSteps;
                });
            }
            finally { Services.FrameProbe.Forced = false; }
            await Shot("reglages");
            // The section with the most to scroll at this size (Lecture fits on a large screen: nothing would move).
            var longest = "playback"; var most = -1d;
            foreach (var tab in new[] { "playback", "library", "general", "server", "privacy" })
            { SelectSettingsTab(tab, animate: false); SettingsScroll.UpdateLayout(); if (SettingsScroll.ScrollableHeight > most) (longest, most) = (tab, SettingsScroll.ScrollableHeight); }
            SelectSettingsTab(longest, animate: false); await Task.Delay(400);
            await Measure("Réglages : molette", async () => { await Wheel(SettingsScroll, 10, 70, down: true); note += $" ; section {longest}"; }, SettingsScroll);
            await Measure("Réglages : fermeture", async () => { await CloseSettingsAnimatedAsync(); await Task.Delay(500); });
            await Measure("Accueil : retour", async () => { await GoToPageAsync("home"); await Task.Delay(1000); });

            await MeasureDiscoverAsync(Measure, text => note += text);

            // The whole of Films, every page of it, then back to its top: the posters two windows behind let go of their
            // image (CardReach.Releases), those that come back near the screen have theirs again (LoadVisibleArtwork).
            // After the phases above, so that none of them measures a Films page made longer by it.
            await GoToPageAsync("Movie"); SmoothScroll.Jump(LibraryScroll); await Task.Delay(800);
            var released = ReleasedPosters;
            await Measure("Films : long défilement vers le bas", async () =>
            {
                await LongWheelAsync(LibraryScroll, down: true);
                // The pictures' turn (every 60 ms once the page has moved) has come since it stopped.
                await Task.Delay(300);
                var (held, near, cards) = HeldPosters();
                note += $" ; affiches décodées : {held} sur {cards} cartes, {near} à moins de deux fenêtres, {ReleasedPosters - released} lâchées";
                if (held > near) throw new InvalidOperationException($"{held} posters of {cards} keep their image after a long scroll, {near} lie within two windows of the screen.");
            }, LibraryScroll);
            await Measure("Films : long défilement vers le haut", async () =>
            {
                await LongWheelAsync(LibraryScroll, down: false);
                var (shown, missing) = await ShownPostersAsync();
                note += $" ; affiches à l’écran : {shown}, sans leur image : {missing}";
                if (missing > 0) throw new InvalidOperationException($"{missing} of the {shown} posters on screen came back without their image.");
            }, LibraryScroll);

            // The whole of Films left a screen and a half down, Séries, then Films found again: the grid as tall as all of its
            // titles at once, the cards of the rows near that place only (GridWindow, ShowGridItems); then the list where it
            // was left, each card at its title's place, as tall as before.
            SmoothScroll.Jump(LibraryScroll, Math.Min(LibraryScroll.ScrollableHeight, LibraryScroll.ActualHeight * 1.5)); await SettleAsync(LibraryScroll);
            var (left, extent) = (LibraryScroll.VerticalOffset, LibraryScroll.ScrollableHeight);
            await GoToPageAsync("Series"); await Task.Delay(800);
            await Measure("Films : retour sur une longue page", async () =>
            {
                await GoToPageAsync("Movie");
                var recall = LastRecall;
                await Task.Delay(600);
                var (at, height) = (LibraryScroll.VerticalOffset, LibraryScroll.ScrollableHeight);
                note = string.Create(CultureInfo.InvariantCulture, $" ; {recall.Cards} cartes sur {recall.Total} titres ; revenue à {at:0} px (laissée à {left:0}), hauteur {height:0} (avant {extent:0})");
                if (Math.Abs(at - left) > 1) throw new InvalidOperationException($"Films found again at {at:0} px, left at {left:0}.");
                CheckGridCards("Films found again");
                // As long as it was left at once, and still so after (unless Jellyfin's answer changed its count meanwhile).
                if (Math.Abs(recall.Extent - extent) > 1) throw new InvalidOperationException($"Films found again {recall.Extent:0} px long, {extent:0} as it was left.");
                if (_catalog.Items.Count == recall.Total && Math.Abs(height - recall.Extent) > 1) throw new InvalidOperationException($"Films {height:0} px long a moment later, {recall.Extent:0} as it came back.");
                // A page five screens long or more: not every card.
                if (extent > 4 * LibraryScroll.ActualHeight && recall.Cards >= recall.Total)
                    throw new InvalidOperationException($"Films found again with {recall.Cards} cards for its {recall.Total} titles.");
            });

            // A refresh behind the page while it scrolls (the wheel's steps told as they come, NoteScroll): Jellyfin's answer
            // waits for the page to rest, then is drawn.
            step = "Films : actualisation pendant le défilement";
            NoteScroll(); var refreshing = RefreshAsync(quiet: true);
            // Told more often than the page's rest (100 ms) takes to come: the scroll never pauses meanwhile.
            for (var asked = Stopwatch.StartNew(); RefreshesHeld == 0 && !refreshing.IsCompleted; await Task.Delay(20))
            {
                NoteScroll();
                if (asked.Elapsed.TotalSeconds > 10) throw new TimeoutException("A refresh behind Films: no answer within 10 s.");
            }
            for (var scrolling = Stopwatch.StartNew(); scrolling.ElapsedMilliseconds < 400 && RefreshesHeld > 0; await Task.Delay(20)) NoteScroll();
            var held = RefreshesHeld > 0;
            await Until("the refresh drawn once Films rests", () => refreshing.IsCompleted, 10);
            var unanswered = await refreshing;
            lines.Add($"Films : actualisation pendant le défilement : {(held ? "tenue tant que la page défilait, dessinée à son arrêt" : "dessinée pendant le défilement")}{(unanswered ? " ; Jellyfin n’a pas répondu" : "")}");
            if (!held || unanswered) throw new InvalidOperationException(unanswered ? "Jellyfin did not answer the refresh behind Films." : "A refresh behind Films was drawn while the page scrolled.");

            // A series' page: its grid of episodes made once as it opens; drawn again with nothing changed (its episodes read
            // again from Jellyfin, as after a playback), not a tile made and the grid left as it was; then another season.
            await GoToPageAsync("Series"); await Task.Delay(800);
            await Until("a series on Séries", () => PosterCards.Children.OfType<MediaCard>().Any(), 10);
            var shows = PosterCards.Children.OfType<MediaCard>().Select(x => x.Item).ToList();
            var series = shows.FirstOrDefault(x => x.ChildCount >= 2) ?? shows[0];
            var (made, drawn, stills) = (EpisodeTilesMade, EpisodeGridsDrawn, EpisodeStillsAsked);
            await Measure("Fiche série : ouverture", async () =>
            {
                await ShowDetailsAsync(series);
                await Until("the series' episodes", () => _episodesRead && _episodeGrid is { Children.Count: > 0 }, 15);
                await Task.Delay(1200);
                note = $" ; grille dessinée {EpisodeGridsDrawn - drawn} fois, {EpisodeTilesMade - made} tuiles faites pour {_episodeGrid?.Children.Count ?? 0}, {EpisodeStillsAsked - stills} vignettes demandées";
            });
            await Shot("fiche-serie");
            step = "Fiche série : relue sans changement";
            var (grid, tiles, kept) = (_episodeGrid, _episodeGrid?.Children.Cast<UIElement>().ToList() ?? [], EpisodeGridsKept);
            made = EpisodeTilesMade;
            await RefreshDetailAsync();
            var same = ReferenceEquals(grid, _episodeGrid) && tiles.SequenceEqual(_episodeGrid?.Children.Cast<UIElement>() ?? []);
            lines.Add($"Fiche série : relue sans changement : {EpisodeTilesMade - made} tuiles faites, grille {(same ? "gardée telle quelle" : "refaite")} ({EpisodeGridsKept - kept} dessins sans rien à changer)");
            if (EpisodeTilesMade != made || !same || EpisodeGridsKept == kept)
                throw new InvalidOperationException($"A series' page read again with nothing changed made {EpisodeTilesMade - made} tiles again, its grid {(same ? "kept" : "changed")}.");
            var other = SeasonSelector.Items.OfType<ComboBoxItem>().FirstOrDefault(x => x.Tag is EpisodePage { Absent: false } && !ReferenceEquals(x, SeasonSelector.SelectedItem));
            await Measure("Fiche série : autre saison", async () =>
            {
                (made, stills) = (EpisodeTilesMade, EpisodeStillsAsked);
                if (other is not null) SeasonSelector.SelectedItem = other;
                await Task.Delay(900);
                note = other is null ? " ; une seule saison" : $" ; {EpisodeTilesMade - made} tuiles faites pour {_episodeGrid?.Children.Count ?? 0}, {EpisodeStillsAsked - stills} vignettes demandées";
            });
            await CloseDetailsAsync();

            // A library of 5,000 films and 500 series (the Dell's « W4 », 2026-12-11: every card of Films a control, 1.6 GB at
            // its end and 1.5 GB back at its top, inputs held up to a second). The same account on a larger stand-in Jellyfin,
            // Films opened, scrolled to its last title as fast as a finger flings it (two screens every 50 ms, its pages asked
            // for as they come), then back to its top: the grid holds the cards near the screen only (GridWindow), the memory
            // goes back down once they are gone.
            step = "a library of 5,000 films";
            var big = new StandInJellyfin(BigMovies, BigSeries) { KeepPictures = false };
            ServerHandler = big;
            await ActivateConnectionAsync(new Connection(StandInJellyfin.Server, StandInJellyfin.UserId, StandInJellyfin.UserName, StandInJellyfin.Token, _profile.DeviceId));
            await Until("Accueil loaded on the large library", () => !_catalog.Loading && PosterCards.Children.Count > 0, 40);
            var opened = (Private: 0L, Managed: 0L, Images: 0L); var back = opened;
            await Measure("Grande bibliothèque : ouverture de Films", async () =>
            {
                await GoToPageAsync("Movie"); await Task.Delay(1200);
            }, afterward: () =>
            {
                opened = (MemoryAtRest(), GC.GetGCMemoryInfo().HeapSizeBytes, _images?.MemoryBytes ?? 0);
                note = string.Create(CultureInfo.InvariantCulture, $" ; {PosterCards.Children.Count} cartes pour {_catalog.Items.Count} titres chargés sur {_catalog.TotalCount}, mémoire {MemoryText(opened)}");
            });
            var madeBefore = GridCardsMade; GridCardsMost = 0;
            await Measure("Grande bibliothèque : jusqu’au bout de Films", async () =>
            {
                var clock = Stopwatch.StartNew();
                await FlingToGridEndAsync(LibraryScroll, TimeSpan.FromSeconds(120));
                var memory = Process.GetCurrentProcess().PrivateMemorySize64;
                note = string.Create(CultureInfo.InvariantCulture, $" ; {_catalog.Items.Count} titres sur {_catalog.TotalCount} en {clock.Elapsed.TotalSeconds:0.0} s, {GridCardsMade - madeBefore} cartes faites, {GridCardsMost} au plus à la fois, {PosterCards.Children.Count} à la fin, mémoire privée {memory / 1e6:0} Mo");
                if (_catalog.Items.Count < Math.Min(BigMovies, _catalog.TotalCount) || LibraryScroll.VerticalOffset < LibraryScroll.ScrollableHeight - 1)
                    throw new InvalidOperationException($"Films' end not reached: {_catalog.Items.Count} of {_catalog.TotalCount} titles, at {LibraryScroll.VerticalOffset:0} of {LibraryScroll.ScrollableHeight:0} px.");
                CheckGridCards("Films at its end");
                // Three screens of rows and a row more, the one with the focus aside: never the library.
                var bound = ((int)Math.Ceiling(3 * LibraryScroll.ActualHeight / PosterCards.Pitch) + 2) * PosterCards.Columns + 1;
                if (GridCardsMost > bound) throw new InvalidOperationException($"The grid held {GridCardsMost} cards at once, its rows near the screen {bound} at most.");
            }, LibraryScroll);
            await Measure("Grande bibliothèque : retour en haut", async () =>
            {
                SmoothScroll.ToTop(LibraryScroll); await SettleAsync(LibraryScroll); await Task.Delay(300);
                CheckGridCards("Films back at its top");
            }, LibraryScroll, afterward: () =>
            {
                back = (MemoryAtRest(), GC.GetGCMemoryInfo().HeapSizeBytes, _images?.MemoryBytes ?? 0);
                note = $" ; {PosterCards.Children.Count} cartes, mémoire {MemoryText(back)} (à l’ouverture de Films : {MemoryText(opened)})";
            });
            // 5,000 titles take some memory of their own (their names, summaries, casts): not the cards that showed them.
            if (BigMemoryGrowth(opened, back) is { } growth) throw new InvalidOperationException($"Back at Films' top, {growth / 1e6:0} MB more private memory than as it opened, its images kept aside (a cache {(_images?.Memory.Limit ?? 0) >> 20} MB at most): {MemoryText(back)}, then {MemoryText(opened)}.");
        }
        catch (Exception ex)
        {
            lines.Add("FAIL " + ex.GetType().Name + ": " + ex.Message + $" (step: {step})\n" + ex.StackTrace);
            Environment.ExitCode = 1;
        }
        finally
        {
            var busy = SystemTimes() is { } after && system is { } before && after.Total - before.Total > 0 ? 1 - (after.Idle - before.Idle) / (double)(after.Total - before.Total) : -1;
            var processor = (Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalSeconds / Math.Max(1e-9, clock.Elapsed.TotalSeconds);
            var c = CultureInfo.InvariantCulture;
            var header = new List<string>
            {
                $"Mira {JellyfinClient.AppVersion}, {Environment.OSVersion.VersionString}, {Environment.ProcessorCount} processeurs logiques, rendu de niveau {RenderCapability.Tier >> 16}",
                where,
                string.Create(c, $"Taux de l’écran lu par WPF : {(meter.Phases.Count > 0 ? meter.Phases.Max(x => x.RefreshHz) : meter.RefreshRate):0} Hz ; {meter.Sources} ; attentes vsync de WPF : {(FramePace.Current is { } pace ? pace.Running ? "finies à l’heure" : "laissées à WPF" : "introuvables")}"),
                string.Create(c, $"Processeur de tout le PC pendant la mesure : {(busy < 0 ? "?" : busy.ToString("P0", c))} ; Mira : {processor:0.00} cœur"),
                $"Jellyfin de mesure : {standIn.Requests} requêtes (Users/Me ×{standIn.Me}, UserViews ×{standIn.Views}), {standIn.Pictures} images" + (standIn.Unknown.IsEmpty ? "" : " ; inconnues : " + string.Join(", ", standIn.Unknown.Select(x => $"{x.Key} ×{x.Value}")))
            };
            var table = FrameMeter.Table(meter.Phases);
            var text = new StringBuilder().AppendJoin('\n', header).Append("\n\n").Append(table).Append('\n').AppendJoin('\n', lines).Append("\n\n");
            foreach (var phase in meter.Phases.Where(x => x.Slow.Length > 0)) text.Append(phase.Name).Append(" — lents : ").AppendJoin("; ", phase.Slow).Append('\n');
            foreach (var phase in meter.Phases.Where(x => x.Collections.Length > 0)) text.Append(phase.Name).Append(" — GC : ").AppendJoin("; ", phase.Collections).Append('\n');
            await File.WriteAllTextAsync(Path.Combine(output, "report.txt"), text.ToString());
            await File.WriteAllTextAsync(Path.Combine(output, "summary.md"), string.Join("  \n", header) + "\n\n" + table + (Environment.ExitCode != 0 ? "\n" + lines.Last() + "\n" : ""));
            await File.WriteAllTextAsync(Path.Combine(output, "report.json"), JsonSerializer.Serialize(new { header, phases = meter.Phases, failure = Environment.ExitCode != 0 ? lines.Last() : null }, new JsonSerializerOptions { WriteIndented = true }));
            meter.WriteTraces(output);
            Close();
        }
    }

    /// <summary>
    /// The wheel as a hand spins it: <paramref name="notches"/> notches <paramref name="spacing"/> ms apart, on the page's
    /// content (the wheel handler finds which list it moves), then until the list stands still.
    /// </summary>
    private async Task WheelAsync(ScrollViewer viewer, int notches, int spacing, bool down)
    {
        var target = viewer.Content as UIElement ?? viewer;
        for (var i = 0; i < notches; i++)
        {
            target.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, down ? -120 : 120) { RoutedEvent = Mouse.PreviewMouseWheelEvent });
            await Task.Delay(spacing);
        }
        await SettleAsync(viewer);
    }
    /// <summary>
    /// A wheel without notches (high resolution, as some mice give): <paramref name="events"/> wheel messages of a
    /// twentieth of a notch each, <paramref name="spacing"/> ms apart, then until the list stands still.
    /// </summary>
    private async Task FineWheel(ScrollViewer viewer, int events, int spacing, bool down)
    {
        var target = viewer.Content as UIElement ?? viewer;
        for (var i = 0; i < events; i++)
        {
            target.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, down ? -6 : 6) { RoutedEvent = Mouse.PreviewMouseWheelEvent });
            await Task.Delay(spacing);
        }
        await SettleAsync(viewer);
    }
    /// <summary>
    /// The wheel turned on, a notch every 40 ms, down to the grid's end once every page of it has come (or up to the
    /// list's top), 600 notches at most; then until the list stands still.
    /// </summary>
    private async Task LongWheelAsync(ScrollViewer viewer, bool down)
    {
        var target = viewer.Content as UIElement ?? viewer;
        bool End() => down ? viewer.VerticalOffset >= viewer.ScrollableHeight - 1 && !_loadingMore && !GridHasMore : viewer.VerticalOffset <= .5;
        for (var i = 0; i < 600 && !End(); i++)
        {
            target.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, down ? -120 : 120) { RoutedEvent = Mouse.PreviewMouseWheelEvent });
            await Task.Delay(40);
        }
        await SettleAsync(viewer);
    }
    /// <summary>The large library's films and series (<see cref="StandInJellyfin"/>), and how much more memory its whole Films may leave behind
    /// (runners: +194 to +425 MB, the Dell +202, on 2026-12-11; before the grid kept only its cards near the screen, the Dell +860).</summary>
    private const int BigMovies = 5000, BigSeries = 500, BigMemoryMB = 600;
    /// <summary>
    /// The private memory gained from Films' opening to its top again, the decoded images kept for reuse aside (their cache
    /// has a budget of its own, full after a long scroll): null within <see cref="BigMemoryMB"/>.
    /// </summary>
    private static long? BigMemoryGrowth((long Private, long Managed, long Images) opened, (long Private, long Managed, long Images) back) =>
        back.Private - back.Images - (opened.Private - opened.Images) is var growth && growth > BigMemoryMB * 1_000_000L ? growth : null;
    private static string MemoryText((long Private, long Managed, long Images) memory) => string.Create(CultureInfo.InvariantCulture, $"privée {memory.Private / 1e6:0} Mo, dont {memory.Managed / 1e6:0} gérés et {memory.Images / 1e6:0} d’images gardées");
    /// <summary>Mira's private memory once the garbage collector has run through it (twice: what a finalizer let go too).</summary>
    private static long MemoryAtRest()
    {
        for (var i = 0; i < 2; i++) { System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce; GC.Collect(); GC.WaitForPendingFinalizers(); }
        using var process = Process.GetCurrentProcess();
        return process.PrivateMemorySize64;
    }
    /// <summary>
    /// The list flung down two screens every 50 ms to the grid's last title, its next pages asked for as they come near
    /// (LoadMoreIfNear); then until it stands still. <paramref name="limit"/> at most.
    /// </summary>
    private async Task FlingToGridEndAsync(ScrollViewer viewer, TimeSpan limit)
    {
        for (var timer = Stopwatch.StartNew(); timer.Elapsed < limit; await Task.Delay(50))
        {
            var atEnd = viewer.VerticalOffset >= viewer.ScrollableHeight - 1;
            if (atEnd && !_loadingMore && !GridHasMore) break;
            if (!atEnd) SmoothScroll.By(viewer, 2 * viewer.ActualHeight);
        }
        await SettleAsync(viewer);
    }
    /// <summary>
    /// The grid's cards each at its title's place, in the titles' order, a card for every title of the rows near the
    /// screen (<see cref="GridRange"/>) and none for the others (the one holding the focus aside).
    /// </summary>
    private void CheckGridCards(string where)
    {
        LibraryScroll.UpdateLayout();
        var cards = PosterCards.Children.OfType<MediaCard>().ToList();
        var indices = cards.Select(PosterGrid.GetIndex).ToList();
        for (var k = 0; k < cards.Count; k++)
        {
            var index = indices[k];
            if (index < 0 || index >= _catalog.Items.Count || cards[k].Item.Id != _catalog.Items[index].Id) throw new InvalidOperationException($"{where}: the card of “{cards[k].Item.DisplayTitle}” stands for title {index} of {_catalog.Items.Count}.");
            if (k > 0 && index <= indices[k - 1]) throw new InvalidOperationException($"{where}: cards out of the titles' order ({indices[k - 1]}, then {index}).");
        }
        var (first, end) = GridRange(_catalog.Items.Count, null);
        var wanted = Enumerable.Range(first, end - first).ToList();
        var shown = indices.Where((x, k) => !(cards[k].IsKeyboardFocusWithin && (x < first || x >= end))).ToList();
        if (!shown.SequenceEqual(wanted)) throw new InvalidOperationException($"{where}: cards for titles {(shown.Count > 0 ? $"{shown[0]} to {shown[^1]}" : "none")} ({shown.Count}), the rows near the screen hold {first} to {end - 1}.");
    }
    /// <summary>
    /// The grid's posters holding a decoded image, those within two windows of the screen (<see cref="CardReach.Releases"/>
    /// false), and all of them.
    /// </summary>
    private (int Held, int Near, int Cards) HeldPosters()
    {
        var cards = PosterCards.Children.OfType<MediaCard>().ToList();
        if (cards.Count == 0 || !PosterCards.IsDescendantOf(this)) return (0, 0, 0);
        var grid = PosterCards.TransformToAncestor(this);
        var near = cards.Count(card =>
        {
            var bounds = grid.TransformBounds(new Rect((Point)VisualTreeHelper.GetOffset(card), card.RenderSize));
            return !CardReach.Releases(new CardReach.Box(bounds.X, bounds.Y, bounds.Width, bounds.Height), ActualWidth, ActualHeight);
        });
        return (cards.Count(x => x.ImageSource is not null), near, cards.Count);
    }
    /// <summary>The grid's posters on screen once their images are asked for and come (10 s at most), and how many of them have none.</summary>
    private async Task<(int Shown, int Missing)> ShownPostersAsync()
    {
        List<MediaCard> OnScreen()
        {
            if (!PosterCards.IsDescendantOf(LibraryScroll)) return [];
            var grid = PosterCards.TransformToAncestor(LibraryScroll);
            return [.. PosterCards.Children.OfType<MediaCard>().Where(card =>
            {
                var top = grid.Transform((Point)VisualTreeHelper.GetOffset(card)).Y;
                return top < LibraryScroll.ActualHeight && top + card.ActualHeight > 0;
            })];
        }
        // Asked for as the grid does after a scroll, until each has come: a card asked for in the next turn (a turn takes
        // a few milliseconds of them at a time) would otherwise count as ready without its image.
        for (var timer = Stopwatch.StartNew(); timer.Elapsed.TotalSeconds < 10; await Task.Delay(50))
        {
            await Dispatcher.InvokeAsync(LoadVisibleArtwork, DispatcherPriority.Loaded);
            if (OnScreen().All(x => x.ImageSource is not null)) break;
        }
        var shown = OnScreen();
        return (shown.Count, shown.Count(x => x.ImageSource is null));
    }
    /// <summary>Until the list has not moved for 300 ms (6 s at most).</summary>
    private static async Task SettleAsync(ScrollViewer viewer)
    {
        var last = viewer.VerticalOffset; var still = Stopwatch.StartNew();
        for (var total = Stopwatch.StartNew(); still.ElapsedMilliseconds < 300 && total.ElapsedMilliseconds < 6000; await Task.Delay(30))
            if (Math.Abs(viewer.VerticalOffset - last) > .01) { last = viewer.VerticalOffset; still.Restart(); }
    }

    /// <summary>
    /// The window at the size the primary screen's work area gives a maximized one (3840 × 2112 on a 4K screen with the
    /// taskbar), never activated, never in the taskbar: off screen, or « edge », its top-left pixel on the screen's
    /// bottom-right one, under every other window (and the taskbar).
    /// </summary>
    private string PlaceForMeasure(string placement)
    {
        var handle = new WindowInteropHelper(this).Handle;
        var monitor = MonitorFromPoint(new Point32(), 1);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) throw new InvalidOperationException("The primary screen cannot be read.");
        var (width, height) = (info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
        var (x, y) = placement == "edge" ? (info.Monitor.Right - 1, info.Monitor.Bottom - 1) : (-30000, -30000);
        if (placement is not ("edge" or "offscreen")) throw new InvalidOperationException($"--smooth-placement: edge or offscreen, not {placement}.");
        // Moved first, under every window, then sized: reaching a screen of another scale, WPF resizes it for that scale.
        if (!SetWindowPos(handle, new IntPtr(1), x, y, 0, 0, 0x0001 | 0x0010 | 0x0200) || !SetWindowPos(handle, IntPtr.Zero, x, y, width, height, 0x0004 | 0x0010 | 0x0200))
            throw new InvalidOperationException($"SetWindowPos failed ({Marshal.GetLastWin32Error()}).");
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        var screen = $"{info.Monitor.Right - info.Monitor.Left} × {info.Monitor.Bottom - info.Monitor.Top}";
        return string.Create(CultureInfo.InvariantCulture, $"Écran principal {screen} px, fenêtre {width} × {height} px à {dpi.DpiScaleX:P0} ({ActualWidth:0} × {ActualHeight:0}), placée « {placement} »");
    }
    /// <summary>Out of sight, Windows would slow this process down (EcoQoS, coarser timers): not while it measures.</summary>
    private static void KeepFullSpeed()
    {
        var state = new PowerThrottling { Version = 1, ControlMask = 0x1 | 0x4, StateMask = 0 };
        SetProcessInformation(Process.GetCurrentProcess().Handle, 4, ref state, Marshal.SizeOf<PowerThrottling>());
    }
    private static (long Idle, long Total)? SystemTimes() =>
        GetSystemTimes(out var idle, out var kernel, out var user) ? (idle, kernel + user) : null;

    [StructLayout(LayoutKind.Sequential)] private struct PowerThrottling { public uint Version, ControlMask, StateMask; }
    [StructLayout(LayoutKind.Sequential)] private struct Point32 { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect32 { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect32 Monitor, Work; public uint Flags; }
    [DllImport("kernel32", SetLastError = true)] private static extern bool SetProcessInformation(IntPtr process, int informationClass, ref PowerThrottling information, int size);
    [DllImport("kernel32")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("user32")] private static extern IntPtr MonitorFromPoint(Point32 point, uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
}
