namespace Mira.Core;

/// <summary>
/// The keyboard handed by Mira to another button because the one pressed went (Home's « Rejoindre », once in the group,
/// to « Lecture »): Enter pressed twice, or held, would press that one too, and start the film for the whole group. Enter
/// and Space are ignored there until they have been quiet for a second; any other key, chosen while seeing where the
/// keyboard is, ends it at once. The game controller's A is Enter (<see cref="Couch"/>).
/// </summary>
public sealed class KeyHandover
{
    /// <summary>Longer than the wait before a key held repeats.</summary>
    public const long Quiet = 1000;
    private long _until;
    public void Begin(long now) => _until = now + Quiet;
    /// <param name="presses">Enter or Space: the keys that press a button.</param>
    public bool Ignores(bool presses, long now)
    {
        if (now >= _until) return false;
        _until = presses ? now + Quiet : 0;
        return presses;
    }
}
