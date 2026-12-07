namespace Mira.Core;

/// <summary>
/// The loads of the Home banner's slides (Mira for Windows, MainWindow.Carousel.cs): the newest wins, the banner holds
/// still while one is under way (<see cref="Busy"/>), and a page drawn meanwhile draws the slide again once it is in
/// (<see cref="Ask"/>, <see cref="End"/>): Jellyfin back, its picture and series come then. A load left behind (another
/// account, the same one opened again, the demo, signed out) leaves the banner free (<see cref="Leave"/>). Before
/// 2026-12-06 it kept it busy: the account opened again while a slide loaded from a Jellyfin that was not there (Mira
/// started before it, back home from Tailscale, « Who's watching? ») left the banner empty and still for the session.
/// </summary>
public sealed class HeroLoads
{
    private int _turn;
    private bool _again;
    /// <summary>A slide is loading: the banner holds still, and a page drawn meanwhile waits for it.</summary>
    public bool Busy { get; private set; }
    /// <summary>A slide starts loading, its turn returned; the one under way, if any, is left behind.</summary>
    public int Begin()
    {
        Busy = true;
        return ++_turn;
    }
    /// <summary>Whether <paramref name="turn"/> is still the newest load: one left behind changes nothing on screen.</summary>
    public bool Current(int turn) => turn == _turn;
    /// <summary>A page drawn: true to draw the slide now; false while one loads, the slide then drawn again at its end.</summary>
    public bool Ask()
    {
        if (!Busy) return true;
        _again = true;
        return false;
    }
    /// <summary>
    /// The load of <paramref name="turn"/> is over (shown, failed or given up): the banner is free if it was the newest.
    /// True when a page was drawn meanwhile: the slide is to be drawn again with it.
    /// </summary>
    public bool End(int turn)
    {
        if (turn != _turn) return false;
        Busy = false;
        var again = _again;
        _again = false;
        return again;
    }
    /// <summary>The banner emptied (another account, the same one opened again, the demo, signed out): every load under way left behind, none holds it.</summary>
    public void Leave()
    {
        _turn++;
        Busy = false;
        _again = false;
    }
}
