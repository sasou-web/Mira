namespace Mira.Core;

/// <summary>What Mira says on its own, with a button and no hurry: a firewall rule to update, an update ready, Jellyfin to restart.</summary>
public sealed record Reminder(string Text, string Action, Action Act);

/// <summary>
/// Which reminder is on screen, and which ones wait (Windows and Mac). A reminder never sits over a screen that covers the
/// library nor over a film: it covered « Let's go » of « What's new » after an update, then stayed (the Dell, 2026-12-23).
/// It steps back while one is there, and comes again once the library is in sight and no other notice is, one at a time.
/// </summary>
public sealed class Reminders
{
    private readonly List<Reminder> _waiting = [];

    /// <summary>The one on screen.</summary>
    public Reminder? Shown { get; private set; }

    /// <summary>Said again (the same words): once, as last said.</summary>
    public void Add(Reminder reminder)
    {
        if (Shown?.Text == reminder.Text) return;
        _waiting.RemoveAll(x => x.Text == reminder.Text);
        _waiting.Add(reminder);
    }

    /// <summary>The one to put on screen now, if any. <paramref name="free"/>: the library is in sight and no other notice is.</summary>
    public Reminder? Next(bool free)
    {
        if (!free || Shown is not null || _waiting.Count == 0) return null;
        Shown = _waiting[0]; _waiting.RemoveAt(0);
        return Shown;
    }

    /// <summary>The one on screen makes room (a screen opens over it, another notice takes its place) and comes back first. False: none was.</summary>
    public bool StepBack()
    {
        if (Shown is not { } shown) return false;
        _waiting.Insert(0, shown); Shown = null;
        return true;
    }

    /// <summary>The one on screen was used or closed: not said again.</summary>
    public void Close() => Shown = null;

    /// <summary>What it offered no longer holds: one still waiting is never said (the notice on screen is closed by the window).</summary>
    public void Withdraw(string text) => _waiting.RemoveAll(x => x.Text == text);
}
