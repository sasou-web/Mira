using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// « Read more » on the page open (« Le carton », 2026-12-25), as Windows' <c>CheckSummaryCardAsync</c>: its words go, its
    /// picture and everything's place stay; the logo and the whole summary on the page's own margin, in the middle, never on
    /// the back arrow nor past the page's end; a text too long scrolls alone, its end within reach. Escape closes the card, not
    /// its page, and the keyboard is on « Read more » again; a click on the summary opens it too, a click anywhere closes it.
    /// </summary>
    /// <param name="scrolls">Too long for its place even at the least size.</param>
    /// <param name="draw">Draws it once open; null: not drawn.</param>
    private static async Task SummaryCardAsync(MainWindow window, DetailPage page, string what, bool scrolls, List<string> wrong, Action? draw)
    {
        void Wrong(bool bad, string said) { if (bad) wrong.Add($"résumé entier ({what}, {window.Width:0} × {window.Height:0}) : {said}"); }
        Rect At(Control control) => control.TranslatePoint(default, page) is { } from ? new Rect(from, control.Bounds.Size) : default;
        Rect[] Places() => [.. page.PageWordsForCheck.Select(At), new(0, page.Scroll.Offset.Y, 1, 1)];
        bool Same(Rect[] before) => Places().Zip(before).All(x => Math.Abs(x.First.X - x.Second.X) + Math.Abs(x.First.Y - x.Second.Y) + Math.Abs(x.First.Width - x.Second.Width) + Math.Abs(x.First.Height - x.Second.Height) < .6);
        // Shown, its fade over: the words of the page gone, or back and held by nothing.
        Task<bool> Opened() => Until(() => page.SummaryForCheck.Layer is { IsVisible: true, Opacity: >= 1 } && page.PageWordsForCheck.Take(3).All(x => x.Opacity <= 0), 3);
        Task<bool> Closed() => Until(() => page.SummaryForCheck.Layer is null or { IsVisible: false } && page.PageWordsForCheck.All(x => x.Opacity >= 1 && !x.IsSet(Visual.OpacityProperty)) && page.PageWordsForCheck.Take(3).All(x => x.Transitions is null), 3);

        page.UpdateLayout();
        if (page.SummaryForCheck.More is not { IsVisible: true } more) { Wrong(true, "pas de « Read more »"); return; }
        var words = page.SummaryForCheck.Words; Wrong(words?.Cursor is null, "le résumé coupé n’a pas l’air cliquable");
        var before = Places(); more.Focus(NavigationMethod.Tab); more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!await Opened()) { Wrong(true, "« Read more » ne l’ouvre pas"); return; }
        page.UpdateLayout(); Wrong(!Same(before), "la page a bougé en l’ouvrant");
        var card = page.SummaryForCheck; var height = page.Bounds.Height;
        Wrong(card.Veil.Opacity != SummaryCard.Veil || (card.Veil.Background as ISolidColorBrush)?.Color != Colors.Black, "le noir n’est pas uni, à 80 %");
        Wrong(card.Back is not { IsFocused: true } || AutomationProperties.GetHelpText(card.Back) != page.SummaryTextForCheck, $"le clavier est sur {window.FocusManager?.GetFocusedElement()}");
        // A name's letters start under the font's own room over them, taken back above (DetailPage.SizeName).
        Rect name = At(card.Head!).Translate(new Vector(0, -card.Head!.Margin.Top)), place = At(card.Scroll); double left = page.PageWordsForCheck[0].Margin.Left, top = SummaryCard.Top + window.TitleBarInset, more2 = card.Scroll.Extent.Height - card.Scroll.Viewport.Height;
        Wrong(!card.Lines.Select(x => x.Text).SequenceEqual(SummaryCard.Paragraphs(page.SummaryTextForCheck)) || card.Lines.Any(x => x.Bounds.Width > SummaryCard.TextWidth(page.Bounds.Width) + .5), "ses paragraphes ne sont pas ceux du résumé");
        Wrong(Math.Abs(name.Left - left) > 1 || Math.Abs(place.Left - left) > 1, $"le titre est à {name.Left:0.#}, le texte à {place.Left:0.#}, pour {left:0.#}");
        Wrong(name.Top < top - .6 || place.Top < name.Bottom + 20 || place.Bottom > height - SummaryCard.Bottom + 1.6, $"le titre va de {name.Top:0.#} à {name.Bottom:0.#}, le texte de {place.Top:0.#} à {place.Bottom:0.#}, sur {height:0}");
        Wrong(!scrolls && name.Top > top + 1 && Math.Abs(name.Top + place.Bottom - height) > 2, $"il n’est pas au milieu : {name.Top:0.#} au-dessus, {height - place.Bottom:0.#} en dessous");
        Wrong(!scrolls && Math.Abs(card.Lines[^1].Bounds.Bottom - place.Height) > 1.5 || more2 > 1 != scrolls || card.Bar.IsVisible != scrolls || card.Scroll.OpacityMask is null == scrolls || scrolls && card.Lines[0].FontSize != SummaryCard.Scrolled.Font, $"un texte de {card.Scroll.Extent.Height:0} dans {place.Height:0} défile de {more2:0}, en {card.Lines[0].FontSize:0}, sa barre visible : {card.Bar.IsVisible}");
        draw?.Invoke();
        if (scrolls)
        {
            Press(window, Avalonia.Input.Key.Down); Wrong(!await Until(() => card.Scroll.Offset.Y > 30, 2), "↓ ne le fait pas défiler");
            Press(window, Avalonia.Input.Key.End); await Until(() => card.Scroll.Offset.Y > more2 - 1, 3); await Task.Delay(200); page.UpdateLayout();
            var last = At(card.Lines[^1]);
            Wrong(Math.Abs(last.Bottom - place.Bottom) > 1.6 || Math.Abs(At(card.Thumb).Bottom - At(card.Bar).Bottom) > 1 || card.Scroll.OpacityMask is not LinearGradientBrush { GradientStops: [{ Color.A: 0 }, .., { Color.A: 255 }] }, $"à la fin, sa dernière ligne est à {last.Bottom:0.#} pour {place.Bottom:0.#}, sa barre à {At(card.Thumb).Bottom:0.#} pour {At(card.Bar).Bottom:0.#}");
        }
        Press(window, Avalonia.Input.Key.Escape); Wrong(!await Closed() || window.Current != page, "Échap ne le ferme pas, ou ferme la fiche avec"); page.UpdateLayout();
        Wrong(!Same(before), "la fiche n’est pas comme avant une fois refermé");
        Wrong(page.SummaryForCheck.More is not { IsFocused: true }, $"une fois refermé, le clavier est sur {window.FocusManager?.GetFocusedElement()}");
        // The mouse: a click on the summary, then one anywhere.
        page.UpdateLayout(); if (words?.TranslatePoint(new Point(40, 34), window) is { } line) Click(window, line); Wrong(!await Opened(), "un clic sur le résumé ne l’ouvre pas");
        // What is under a point is known once drawn: without motion the card is there before that.
        var beside = new Point(window.Bounds.Width - 60, window.Bounds.Height / 2); await Until(() => window.InputHitTest(beside) is Visual on && page.SummaryForCheck.Layer?.IsVisualAncestorOf(on) == true, 3);
        Click(window, beside, clicks: 2); Wrong(!page.SummaryOpen, "un double-clic qui l’ouvre le referme");
        Click(window, beside); Wrong(!await Closed(), "un clic sur le carton ne le ferme pas");
        Wrong(page.SummaryForCheck.More is not { IsFocused: true }, $"ouvert par un clic sur le texte puis refermé, le clavier est sur {window.FocusManager?.GetFocusedElement()}");
        // Closed by its arrow, a double click's second press does not reach the page's own, at the same place.
        if (page.SummaryForCheck.Back?.TranslatePoint(new Point(23, 23), window) is { } arrow && await Until(() => window.InputHitTest(arrow) is Visual on && page.IsVisualAncestorOf(on), 3)) Click(window, arrow, clicks: 2);
        await Task.Delay(120); Wrong(window.Current != page, "un double-clic sur sa flèche ferme aussi la fiche");
        window.FocusManager?.ClearFocus();
    }
}
