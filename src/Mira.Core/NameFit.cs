namespace Mira.Core;

/// <summary>
/// A name and what tells it apart from the next (« Blue Eye Samurai » and « S01E04 », « Season 3, complete ») on one line too
/// short for both: the name gives way first, down to two fifths of the line; only then is the end of the other cut, which says
/// its number first. A queue of episodes whose names were cut from the end read « Blue Eye Sam… » on every row (Dell, 2026-12-27).
/// </summary>
public static class NameFit
{
    /// <summary>What the name keeps of a line too short, however long the rest is; less beside what is already said as short as can be (« S01E01-02 »).</summary>
    private const double Least = 0.4, LeastBesideShortest = 0.25;

    /// <summary>The width of each in <paramref name="room"/>, from the ones they would take whole.</summary>
    public static (double Name, double Part) Widths(double room, double name, double part, bool shortest = false)
    {
        if (name + part <= room) return (name, part);
        part = Math.Min(part, room - Math.Min(name, room * (shortest ? LeastBesideShortest : Least)));
        return (room - part, part);
    }
}
