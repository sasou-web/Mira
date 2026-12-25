using Mira.Core;
using Mira.Core.Family;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>« Loin de chez toi » with the Tailscale app connected on this Mac.</summary>
    private static async Task ElsewhereAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        // —— The Tailscale app connected on this Mac, never signed in to Mira's own ——
        // Without a home on its Jellyfin, whose own Tailscale would decide.
        var extension = mock.NoExtension; mock.NoExtension = true; await window.ReadAwayAsync(again: true);
        var (tailnet, app) = (window.Settings.Tailnet, window.Tailnet.AppHere);
        window.Settings.Tailnet = false; window.Tailnet.AppHere = false; var without = window.AwayNow.Level;
        window.Tailnet.AppHere = true; var with = window.AwayNow.Level;
        (window.Settings.Tailnet, window.Tailnet.AppHere) = (tailnet, app);
        mock.NoExtension = extension; await window.ReadAwayAsync(again: true);
        check(without != AwayLevel.Ready && with == AwayLevel.Ready, "Loin de chez toi : prêt avec l’app Tailscale connectée sur ce Mac", $"sans elle {without}, avec elle {with}");
    }
}
