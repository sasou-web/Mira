using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Services;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// A title's page opened from its card (MainWindow.TitleOpening.cs), as Windows' check: its clock moved by hand (the
    /// whole page from its first frame, then its words one after the other, then at rest; « Back », and the library is as it
    /// was; drawn at each instant, <c>25-title-opening-*</c>), then played for real, « Back » before its words are there
    /// included. The window is left on Films.
    /// </summary>
    private static async Task TitleOpeningAsync(MainWindow window, string output, Action<bool, string, string> check)
    {
        const string what = "fiche ouverte : ";
        MacMotion.Override(reduced: false);
        try
        {
            window.Go("Movie");
            var shown = await Until(() => window.Current is BrowsePage { IsShowing: true } page && Cards(page).Count > 2, 15);
            await Task.Delay(1500);
            if (!shown || window.Current is not BrowsePage films || Cards(films).ElementAtOrDefault(2) is not { } card) { check(false, what + "une affiche à cliquer", $"{(window.Current as Page)?.GetType().Name}"); return; }
            // Whole in the window: on the runner's small screen the banner leaves only its top there.
            // The machine's pointer may rest over a card, which would light up before or after the page: none answers it, and
            // the one already lit is drawn again, for the pointer to be seen gone from it.
            if (card.Parent is InputElement cards) cards.IsHitTestVisible = false;
            card.BringIntoView(); foreach (var lit in Cards(films)) lit.InvalidateVisual();
            await Task.Delay(600);
            // Its picture in memory, as after a moment with the pointer on its card.
            await window.Session!.Images.BackdropAsync(Views.Cards.FaceOf(card)!.Item, Services.Images.PageBackdropWidth, ownPage: true);
            window.FocusManager?.ClearFocus(); await Task.Delay(300);
            var library = WindowPixels(window);

            window.TitleHeld = true; Tap(card);
            var started = await Until(() => window.TitleShown is not null, 10); var page = window.Current as DetailPage;
            check(started && page is { IsVisible: true, Opacity: 1, HasPicture: true } && !films.IsVisible && window.TitleShown is { Done: false } && window.TitleShown.Line(0) == 0, what + "la page entière dès la première image", $"commencée {started}");
            Take("000"); var at = 0;
            foreach (var next in new[] { 60, 120, 240, 360 }) { window.StepTitle(next - at); at = next; Take($"{next:000}"); }
            window.StepTitle(1000); await Task.Delay(1500);
            check(window.TitleShown is null && AtRest(page), what + "la fiche est au repos à la fin", "");
            Take("rest"); await BackAsync("Retour rend la bibliothèque");

            // For real: opened to its end and closed; then « Back » before its words are there.
            window.TitleHeld = false; var clock = Stopwatch.StartNew(); Tap(card);
            await Until(() => window.TitleShown is not null, 5); var opened = await Until(() => window.TitleShown is null, 10); var ms = clock.ElapsedMilliseconds;
            check(opened && AtRest(window.Current as DetailPage), what + "jouée pour de vrai", $"{ms} ms, {window.TitleFrames} images");
            await BackAsync("Retour, encore");
            Tap(card); clock.Restart();
            while ((window.TitleShown is not { } moving || moving.Line(0) < .3) && clock.ElapsedMilliseconds < 5000) await Task.Delay(4);
            check(window.TitleShown is not null, what + "Retour pressé pendant que ses textes arrivent", ""); await BackAsync("Retour en plein mouvement rend la bibliothèque");
            // « Reduce motion »: there and gone at once.
            MacMotion.Override(reduced: true); Tap(card);
            check(window.TitleShown is null && window.Current is DetailPage { Opacity: 1 } && !films.IsVisible, what + "« Réduire les animations » : aussitôt", "");
            await Task.Delay(300); await BackAsync("« Réduire les animations » : Retour aussitôt");

            async Task BackAsync(string name)
            {
                var left = window.Current as Page; window.Back(); var gone = window.Current == films && films.IsVisible && window.TitleShown is null && left is { IsVisible: false };
                await Task.Delay(500); var now = WindowPixels(window); var apart = Different(library, now);
                check(gone && apart < 400, what + name, $"{apart} px différents, {Where(library, now, (int)window.Bounds.Width)}");
            }
            static bool AtRest(DetailPage? page) => page is { DetailsRead: true, IsVisible: true, Opacity: 1 } && page.GetVisualDescendants().OfType<StackPanel>().All(x => x.Opacity == 1);
        }
        finally
        {
            window.TitleHeld = false; MacMotion.Override(null);
            foreach (var cards in window.GetVisualDescendants().OfType<Button>().Where(x => Views.Cards.FaceOf(x) is not null).Select(x => x.Parent).OfType<InputElement>().Distinct()) cards.IsHitTestVisible = true;
        }

        void Take(string name) => CaptureWindow(window, output, "25-title-opening-" + name);
        static List<Button> Cards(Page page) => [.. page.GetVisualDescendants().OfType<Button>().Where(x => Views.Cards.FaceOf(x) is { } face && face.Art.IsEffectivelyVisible && face.Image.Source is not null)];
        static void Tap(Button card) => card.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    private static byte[] WindowPixels(MainWindow window)
    {
        window.UpdateLayout();
        int width = (int)window.Bounds.Width, height = (int)window.Bounds.Height;
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96)); bitmap.Render(window);
        var pixels = new byte[width * height * 4];
        unsafe { fixed (byte* start = pixels) bitmap.CopyPixels(new PixelRect(0, 0, width, height), (nint)start, pixels.Length, width * 4); }
        return pixels;
    }
    // Far enough apart for the eye.
    private static int Different(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return int.MaxValue;
        var count = 0;
        for (var i = 0; i < a.Length; i += 4) if (Math.Abs(a[i] - b[i]) > 24 || Math.Abs(a[i + 1] - b[i + 1]) > 24 || Math.Abs(a[i + 2] - b[i + 2]) > 24) count++;
        return count;
    }
    /// <summary>Where those pixels are, for a failure's line.</summary>
    private static string Where(byte[] a, byte[] b, int width)
    {
        if (a.Length != b.Length) return "taille différente";
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (var i = 0; i < a.Length; i += 4)
        {
            if (Math.Abs(a[i] - b[i]) <= 24 && Math.Abs(a[i + 1] - b[i + 1]) <= 24 && Math.Abs(a[i + 2] - b[i + 2]) <= 24) continue;
            int x = i / 4 % width, y = i / 4 / width; left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y);
        }
        return right < 0 ? "nulle part" : $"de {left},{top} à {right},{bottom}";
    }
}
