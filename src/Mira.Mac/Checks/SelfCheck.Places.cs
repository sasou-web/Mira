using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Mac.Services;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// The keyboard's place and the reminders', as Windows' check (MainWindow.PlacesCheck.cs there; lost on the Dell,
    /// 2026-12-23): the chip of a genre reached clear of the fade, a reminder never over a sheet, Settings nor a film,
    /// the mini player closed by the keyboard, « Watch now » written again each second without losing its button, the menu of the
    /// rail's group saying each one's Mira, an invitation giving the focus back to the button its menu hangs from. The window is left on Films.
    /// </summary>
    private static async Task PlacesAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check)
    {
        Control? Focused() => window.FocusManager?.GetFocusedElement() as Control;
        string On() => Focused() is { } control ? $"{control.GetType().Name} {(control as ContentControl)?.Content as string ?? control.Name}" : "rien";
        void Escape() => Press(window, Avalonia.Input.Key.Escape);
        var width = window.Width; window.HideNotice();
        try
        {
            // —— The genres of Films, more than the window holds ——
            mock.MoreGenres = 9; window.Width = 960; window.Go("Movie");
            var films = new BrowsePage(window, BrowseKind.Movies); await window.NavigateAsync(films);
            List<Button> Chips() => [.. films.GetVisualDescendants().OfType<Button>().Where(x => x.Classes.Contains("genre"))];
            await Until(() => Chips().Count > 8, 10); await Task.Delay(300);
            var cut = new List<string>(); var row = Chips().FirstOrDefault()?.FindAncestorOfType<ScrollViewer>();
            foreach (var chip in Chips())
            {
                chip.Focus(NavigationMethod.Tab); await Task.Delay(120);
                if (row is null || chip.TranslatePoint(default, row) is not { } at) { cut.Add($"{chip.Content}"); continue; }
                double before = row.Offset.X > 1 ? EdgeFade.Width - 1 : 0, after = row.Offset.X < row.Extent.Width - row.Viewport.Width - 1 ? EdgeFade.Width - 1 : 0;
                if (at.X < before || at.X + chip.Bounds.Width > row.Bounds.Width - after) cut.Add($"{chip.Content} ({at.X:0} à {at.X + chip.Bounds.Width:0} sur {row.Bounds.Width:0}, à {row.Offset.X:0})");
            }
            check(row is not null && row.Extent.Width > row.Viewport.Width + 60 && cut.Count == 0, "films : au clavier, chaque genre entier, hors du fondu", cut.Count > 0 ? string.Join(", ", cut) : $"{Chips().Count} genres, {row?.Extent.Width:0} sur {row?.Viewport.Width:0}");
            CaptureWindow(window, output, "26-genre-focused");
            mock.MoreGenres = 0; window.Width = width; window.Go("Movie"); await Task.Delay(300);

            // —— A reminder: gone while a sheet, Settings or a film is there, said again after, and not once it is closed ——
            const string reminder = "Mira 9.9.9 is ready.";
            bool Said() => window.NoticeText == reminder;
            window.Remind(reminder, "Restart", () => { }); var first = Said();
            window.ShowWhatsNew(WhatsNew.Recent(Updates.Current)); var overNews = window.NoticeText is not null;
            window.Notice("Copied."); var asked = window.NoticeText == "Copied."; window.HideNotice(); var again = window.NoticeText is not null;
            await Task.Delay(500); CaptureWindow(window, output, "26-whats-new-alone");
            Escape(); var afterNews = await Until(Said, 3);
            check(first && !overNews && asked && !again && afterNews, "rappel : jamais par-dessus « What’s new », il revient après", $"montré {first}, par-dessus {overNews}, avis demandé {asked}, revenu trop tôt {again}, après {afterNews}");
            window.OpenSheet(); var settings = await Until(() => window.Current is SettingsPage, 5); var overSettings = window.NoticeText is not null;
            window.Back(); var afterSettings = await Until(Said, 3);
            check(settings && !overSettings && afterSettings, "rappel : jamais par-dessus Réglages", $"ouverts {settings}, par-dessus {overSettings}, après {afterSettings}");
            // Picked up where it is: started again, the checks after this one would find a film no longer halfway.
            var movie = ((BrowsePage)window.Current!).Items.First(x => x.Id == "movie-1");
            await window.PlayAsync(movie); var playing = await Until(() => window.Player is { IsFileLoaded: true }, 40); var overFilm = window.NoticeText is not null;
            window.Player?.SetMini(true); var withMini = Said(); window.Player?.SetMini(false); var expanded = window.NoticeText is not null;
            window.Player?.SetMini(true); await Task.Delay(300);
            // From the library, the keyboard alone: Escape never stops the film in the mini-player, X closes it and keeps the keyboard's place.
            var held = ((Control)window.Current!).GetVisualDescendants().OfType<Button>().First(x => x.Classes.Contains("genre")); held.Focus(NavigationMethod.Tab);
            Escape(); await Task.Delay(300); var plays = window.Player is { IsMini: true };
            Press(window, Avalonia.Input.Key.X); var closed = await Until(() => window.Player is null, 5); await Task.Delay(300);
            check(plays && closed && Focused() == held, "mini-lecteur : X le ferme depuis la bibliothèque, le focus reste où il était", $"après Échap {plays}, fermé {closed}, ensuite {On()}");
            await window.StopPlaybackAsync(); var afterFilm = await Until(Said, 3);
            check(playing && !overFilm && withMini && !expanded && afterFilm, "rappel : jamais par-dessus un film", $"lu {playing}, par-dessus {overFilm}, avec le mini-lecteur {withMini}, agrandi {expanded}, après {afterFilm}");
            window.HideNotice(); window.OpenSheet(); await Until(() => window.Current is SettingsPage, 5); window.Back(); await Until(() => window.Current is BrowsePage, 5); await Task.Delay(300);
            check(window.NoticeText is null, "rappel : fermé, il n’est pas redit", window.NoticeText ?? "");

            // —— « Watch now »: the keyboard on its buttons while the text above is written again each second ——
            Button? Named(string text) => window.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.Content as string == text && x.IsEffectivelyVisible);
            var origin = films.IsAttachedToVisualTree() ? Chips().FirstOrDefault() : ((Control)window.Current!).GetVisualDescendants().OfType<Button>().First(x => x.Classes.Contains("genre"));
            origin!.Focus(NavigationMethod.Tab);
            LiveState State(int percent) => new("live-1", LivePhase.Loading, percent, 20, 4_000_000, 12, 9_000_000_000, 1_000_000, null, "1080p", 1, 1, null);
            mock.Live = State(10); _ = window.WatchNowAsync(new WatchNowTarget("Brume basse", 2024, false));
            string cancelText = Lang.L("Annuler", "Cancel");
            var started = await Until(() => Focused() is Button { Content: string text } && text == cancelText, 5);
            await Until(() => Named(WatchNow.JustDownload) is not null, 10); var cancel = Named(cancelText);
            mock.Live = State(30); await Until(() => Shows(Lang.L("30 %", "30%")), 5); var kept = Focused() == cancel && Named(cancelText) == cancel;
            check(started && cancel is not null && kept, "« Watch now » : le focus reste sur « Annuler » quand le texte change", $"au départ {started}, ensuite {On()}");
            Press(window, Avalonia.Input.Key.Tab); await Task.Delay(100); var download = Named(WatchNow.JustDownload);
            if (Focused() != download) download?.Focus(NavigationMethod.Tab);
            mock.Live = State(60); await Until(() => Shows(Lang.L("60 %", "60%")), 5);
            check(download is not null && Focused() == download, "« Watch now » : et sur « Juste télécharger »", On());
            CaptureWindow(window, output, "26-watch-now-focused");
            mock.Live = null; var back = Lang.L("Retour", "Back");
            var failed = await Until(() => Named(cancelText) is null && Focused() is Button { Content: string text } && text == back, 5);
            Escape(); var returned = await Until(() => Focused() == origin, 3);
            check(failed && returned, "« Watch now » perdu : le focus sur « Retour », puis là où il était", $"« Retour » {failed}, ensuite {On()}");

            // Played, closed, then asked again while its source is silent: « Cancel » lets it download on, only « Stop and delete » deletes.
            mock.LiveOrders.Clear(); mock.Live = State(100) with { Phase = LivePhase.Stalled };
            _ = window.WatchNowAsync(new WatchNowTarget("Brume basse", 2024, false));
            await Until(() => Shows(WatchNow.Words(mock.Live).Title), 10); await Until(() => Named(cancelText) is not null, 3); Escape();
            var goesOn = await Until(() => window.NoticeAction == WatchNow.StopAndDelete, 3) && Named(cancelText) is null; await Task.Delay(300);
            var untouched = mock.LiveOrders.IsEmpty; CaptureWindow(window, output, "26-watch-now-goes-on");
            Named(WatchNow.StopAndDelete)?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var deleted = await Until(() => !mock.LiveOrders.IsEmpty, 3);
            check(goesOn && untouched && deleted && mock.LiveOrders.SequenceEqual(["delete"]), "« Watch now » déjà lu : « Annuler » le laisse se télécharger, « Arrêter et supprimer » le supprime", $"continue {goesOn}, rien demandé {untouched}, ensuite {string.Join(", ", mock.LiveOrders)}");
            bool Shows(string text) => window.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == text && x.IsEffectivelyVisible);

            await GroupVersionsAsync(window, mock, output, check);

            // —— « Invite someone… » from the menu of the rail's group ——
            using (var joined = JsonDocument.Parse("""{"Type":"GroupJoined","Data":{"GroupId":"places-group","GroupName":"Alex","Participants":["Alex","Sam"],"State":"Idle"}}"""))
                window.Group.Message(window.Session!, "SyncPlayGroupUpdate", joined.RootElement.Clone());
            var grouped = await Until(() => window.GroupRail.IsEffectivelyVisible, 5); window.GroupRail.Focus(NavigationMethod.Tab);
            var item = new MenuItem { Header = "Invite someone…" }; item.Click += (_, _) => _ = InviteSheet.ShowAsync(window, "…", "http://jellyfin.local:8096/Mira/party/AbCdEfGhIjKlMnOpQrStUv", Together.PartySteps(null), warnLast: true);
            var menu = new ContextMenu { ItemsSource = new[] { item }, PlacementTarget = window.GroupRail }; menu.Open(window.GroupRail);
            await Until(() => item.IsEffectivelyVisible, 3); item.Focus(); await Task.Delay(100); var inMenu = Focused() == item;
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); menu.Close();
            var invited = await Until(() => window.CurrentSheet is { IsVisible: true } sheet && Focused() is { } inside && sheet.IsVisualAncestorOf(inside), 5);
            Escape(); var home = await Until(() => Focused() == window.GroupRail, 3);
            check(grouped && invited && home, "inviter depuis le menu du groupe : le focus revient sur le bouton du groupe", $"groupe {grouped}, dans le menu {inMenu}, feuille {invited}, ensuite {On()}");
            using (var left = JsonDocument.Parse("""{"Type":"GroupLeft","Data":"places-group"}""")) window.Group.Message(window.Session!, "SyncPlayGroupUpdate", left.RootElement.Clone());
            await Until(() => !window.GroupRail.IsVisible, 3);
        }
        finally { mock.MoreGenres = 0; mock.Live = null; window.Width = width; window.HideNotice(); }
    }
}
