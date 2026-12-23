using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Services;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// A playback opening on the title's picture (PlayerPage.HouseLights.cs), as Windows' check: its clock moved by hand from
    /// the title's page (the first frame is the page as it was) and from the library, drawn at each instant
    /// (<c>26-lights-*</c>); then for real with mpv: from the page, the next title, reduced and closed meanwhile, « Reduce
    /// motion ». Nothing of it stays over the video, the page or the library. The window is left on Films.
    /// </summary>
    private static async Task HouseLightsAsync(MainWindow window, string output, Action<bool, string, string> check)
    {
        const string what = "lecture ouverte sur l’image du titre : ";
        MacMotion.Override(reduced: false);
        try
        {
            window.Go("Movie");
            var shown = await Until(() => window.Current is BrowsePage { IsShowing: true, Items.Count: > 2 }, 15); await Task.Delay(1200);
            if (!shown || window.Current is not BrowsePage films) { check(false, what + "des films", ""); return; }
            MediaItem film = films.Items.First(x => x.Id == "movie-1"), other = films.Items.First(x => x.Id != "movie-1");
            window.Open(film);
            await Until(() => window.TitleShown is null && window.Current is DetailPage { DetailsRead: true, HasPicture: true }, 10); await Task.Delay(1500);
            window.FocusManager?.ClearFocus(); await Task.Delay(300);
            var page = (DetailPage)window.Current!; var before = WindowPixels(window);
            bool PageAtRest() => page.GetVisualDescendants().OfType<Control>().Where(x => x is StackPanel or Grid && x.IsEffectivelyVisible).All(x => x.Opacity == 1 || x.Name is not null) && page.IsEffectivelyVisible;
            bool NothingLeft() => window.Player is not { LightsShown: not null } and not { RisesFromBlack: true };

            // From the title's page, by hand.
            PlayerPage.LightsHeld = true; var playing = window.PlayAsync(film, fromStart: true); var player = window.Player!;
            check(player.LightsShown is { Start: HouseLights.From.Page } && !window.UnderPlayer, what + "part de la fiche", $"{player.LightsShown?.Start}");
            var first = Different(before, WindowPixels(window)); check(first < 4000, what + "la première image est la fiche", $"{first} px différents");
            var at = 0;
            foreach (var next in new[] { 60, 120, 170, 190, 300, 420, 1100 }) { player.StepLights(next - at); at = next; Take($"page-{next:0000}"); }
            check(window.UnderPlayer && player.Surface is not null || await Until(() => player.Surface is not null, 10), what + "la fiche rangée, la vidéo vient dessous", $"{window.UnderPlayer}");
            await playing; var there = await Until(() => player is { IsFileLoaded: true, LightsShown: null, RisesFromBlack: false }, 20);
            check(there && player.LightsText.StartsWith(film.DisplayTitle, StringComparison.Ordinal), what + "la vidéo prend la place", player.LightsText);
            PlayerPage.LightsHeld = false; await window.StopPlaybackAsync(); await Task.Delay(600);
            var after = Different(before, WindowPixels(window)); check(PageAtRest() && NothingLeft() && after < 20000, what + "la fiche est rendue", $"{after} px différents");

            // From the library, by hand.
            window.Back(); await Until(() => window.TitleShown is null && window.Current == films, 10); await Task.Delay(700);
            // After keys, « Back » gives the card its ring again, which a picture of the window draws in its corner.
            window.FocusManager?.ClearFocus(); await Task.Delay(100);
            before = WindowPixels(window); PlayerPage.LightsHeld = true; playing = window.PlayAsync(film, fromStart: true); player = window.Player!;
            var now = WindowPixels(window); first = Different(before, now);
            check(player.LightsShown is { Start: HouseLights.From.Library } && first < 400, what + "part de la bibliothèque", $"{first} px différents, {Where(before, now, (int)Math.Ceiling(window.Bounds.Width))}");
            at = 0; foreach (var next in new[] { 90, 170, 300, 1100 }) { player.StepLights(next - at); at = next; Take($"library-{next:0000}"); }
            // Reduced while its picture is waited for: the library, and the video in the mini-player.
            player.SetMini(true); PlayerPage.LightsHeld = false; await playing; await Until(() => player.IsFileLoaded, 20); await Task.Delay(300);
            check(player.IsMini && NothingLeft() && films.IsEffectivelyVisible && !window.UnderPlayer, what + "réduite avant l’image : la bibliothèque", "");
            await window.StopPlaybackAsync(); await Task.Delay(300);

            // For real, from the page of a similar title: the picture is the film's own, not the page's.
            window.Open(other); await Until(() => window.TitleShown is null && window.Current is DetailPage { DetailsRead: true, HasPicture: true }, 10); await Task.Delay(500);
            var clock = Stopwatch.StartNew(); playing = window.PlayAsync(film, fromStart: true); player = window.Player!; var start = player.LightsShown?.Start;
            await playing; there = await Until(() => player is { IsFileLoaded: true, LightsShown: null, RisesFromBlack: false }, 20);
            check(start == HouseLights.From.Library && there && NothingLeft() && window.UnderPlayer, what + "jouée pour de vrai", $"{start}, vidéo entière en {clock.ElapsedMilliseconds} ms");
            Take("video");
            // The next title, in the same player.
            clock.Restart(); var following = player.PlayAgainForCheck(other); await Until(() => player.LightsShown is not null, 10); start = player.LightsShown?.Start;
            await following; there = await Until(() => player is { IsFileLoaded: true, LightsShown: null, RisesFromBlack: false } && player.Item?.Id == other.Id, 20);
            check(start == HouseLights.From.Player && there && NothingLeft(), what + "le titre suivant, depuis le noir", $"{start}, {clock.ElapsedMilliseconds} ms");
            // Another one asked for at once: the last asked plays, nothing stays over it.
            _ = player.PlayAgainForCheck(film); await Task.Delay(60); following = player.PlayAgainForCheck(other); await following;
            there = await Until(() => player is { IsFileLoaded: true, LightsShown: null, RisesFromBlack: false } && player.Item?.Id == other.Id, 20); await Task.Delay(500);
            check(there && NothingLeft(), what + "deux titres demandés d’affilée", "");
            await window.StopPlaybackAsync(); await Task.Delay(300);
            // Closed while its picture is waited for.
            page = (DetailPage)window.Current!; playing = window.PlayAsync(other, fromStart: true); await Task.Delay(40); await window.StopPlaybackAsync(); await playing; await Task.Delay(300);
            check(window.Player is null && PageAtRest() && !window.UnderPlayer, what + "fermée avant l’image : la fiche", "");
            // « Reduce motion »: as before, the spinner until the video.
            MacMotion.Override(reduced: true); playing = window.PlayAsync(other, fromStart: true); var plain = window.Player is { LightsShown: null } && window.UnderPlayer; await playing;
            check(plain && await Until(() => window.Player is { IsFileLoaded: true }, 20), what + "« Réduire les animations » : aussitôt", "");
            await window.StopPlaybackAsync(); window.Go("Movie"); await Task.Delay(600);
        }
        finally { PlayerPage.LightsHeld = false; MacMotion.Override(null); }

        void Take(string name) => CaptureWindow(window, output, "26-lights-" + name);
    }
}
