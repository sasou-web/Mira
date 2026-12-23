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
    /// A title's page opened from its card and closed back into it (MainWindow.TitleOpening.cs), as Windows' check: its
    /// clock moved by hand (the first frame is the library as it was, the last one the page at rest, the last of « Back »
    /// the library again; drawn at each instant, <c>25-title-opening-*</c>), then played for real, « Back » in full
    /// movement included. The window is left on Films.
    /// </summary>
    private static async Task TitleOpeningAsync(MainWindow window, string output, Action<bool, string, string> check)
    {
        const string what = "fiche ouverte depuis son affiche : ";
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
            // Its picture in memory, as a page seen a moment ago.
            await window.Session!.Images.BackdropAsync(Views.Cards.FaceOf(card)!.Item, Services.Images.PageBackdropWidth, ownPage: true);
            window.FocusManager?.ClearFocus(); await Task.Delay(300);
            var library = WindowPixels(window);

            window.TitleHeld = true; Tap(card);
            var started = await Until(() => window.TitleShown is not null, 10);
            check(started && window.TitleShown is { Card: true, Grown: 0 } && films.IsVisible, what + "part de l’affiche, sur la bibliothèque", $"commencée {started}");
            var first = Different(library, WindowPixels(window));
            check(first < 1500, what + "la première image est la bibliothèque", $"{first} px différents");
            var at = 0;
            foreach (var next in new[] { 40, 85, 110, 160, 240, 340 }) { window.StepTitle(next - at); at = next; Take($"{next:000}"); }
            check(!films.IsVisible, what + "la bibliothèque cachée n’est plus dessinée", "");
            window.StepTitle(1000); await Task.Delay(1500);
            var page = window.Current as DetailPage;
            check(window.TitleShown is null && page is { DetailsRead: true, Opacity: 1 } && page.GetVisualDescendants().OfType<Control>().Where(x => x is StackPanel).All(x => x.Opacity == 1), what + "la fiche est au repos à la fin", "");
            Take("rest"); var rest = WindowPixels(window);

            var back = window.Back(); var closing = await Until(() => window.TitleShown is { Closing: true, Card: true }, 5);
            check(back && closing && window.Current == films && films.IsVisible, what + "Retour va vers l’affiche", $"{window.TitleShown?.Closing}");
            var last = Different(rest, WindowPixels(window));
            check(last < 6000, what + "Retour part de la fiche au repos", $"{last} px différents");
            at = 0;
            foreach (var next in new[] { 60, 140, 200, 260, 340 }) { window.StepTitle(next - at); at = next; Take($"back-{next:000}"); }
            window.StepTitle(419 - at); var end = Different(library, WindowPixels(window));
            window.StepTitle(100); await Task.Delay(400); var ended = WindowPixels(window); var after = Different(library, ended);
            check(end < 1500 && after < 400 && window.TitleShown is null && page is { IsVisible: false }, what + "Retour finit sur la bibliothèque", $"{end} puis {after} px différents, {Where(library, ended, (int)window.Bounds.Width)}");

            // For real: opened to its end and closed; then « Back » in full movement.
            window.TitleHeld = false; var clock = Stopwatch.StartNew(); Tap(card);
            await Until(() => window.TitleShown is not null, 5); var opened = await Until(() => window.TitleShown is null, 10); long inMs = clock.ElapsedMilliseconds; var frames = window.TitleFrames;
            clock.Restart(); window.Back(); await Until(() => window.TitleShown is not null, 5); var closed = await Until(() => window.TitleShown is null, 10); long outMs = clock.ElapsedMilliseconds;
            check(opened && closed && window.Current == films && Different(library, WindowPixels(window)) < 400, what + "jouée pour de vrai", $"{inMs} ms, {frames} images, retour {outMs} ms");
            Tap(card); clock.Restart();
            while (window.TitleShown is not { Grown: > .3 } && clock.ElapsedMilliseconds < 5000) await Task.Delay(4);
            var middle = window.TitleShown is { Closing: false }; window.Back(); var turned = window.TitleShown is { Closing: true };
            await Until(() => window.TitleShown is null, 10); await Task.Delay(500);
            check(middle && turned && window.Current == films && films.IsVisible && Different(library, WindowPixels(window)) < 400, what + "Retour en plein mouvement rend la bibliothèque", $"{middle}, {turned}");
            // « Reduce motion »: there and gone at once.
            MacMotion.Override(reduced: true); Tap(card);
            var atOnce = window.TitleShown is null && window.Current is DetailPage { Opacity: 1 } && !films.IsVisible; await Task.Delay(300); window.Back();
            check(atOnce && window.TitleShown is null && window.Current == films && films.IsVisible, what + "« Réduire les animations » : aussitôt", "");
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
