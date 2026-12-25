namespace Mira.Core.Family;

/// <summary>What Mira opens at its start on a device of a home (<see cref="HomeStart.At"/>).</summary>
public enum HomeOpening
{
    /// <summary>« Who's watching? »: the first time, the last profile no longer here, or asked at every opening.</summary>
    Hall,
    /// <summary>The profile open on this device last time, with its saved session: straight to its Home.</summary>
    LastProfile,
    /// <summary>Signed in last time with an account of its own (« I have my own account »): that account, as without a home.</summary>
    OwnAccount,
}

/// <summary>
/// « Straight to the last profile » (ogsas, 2026-12-10, « Tout droit sur le dernier profil »): « Who's watching? » no
/// longer stands between a device of the home and its library at every opening. The profile open last time opens
/// again, with its session as it was kept (no PIN asked again, as a click on its own tile never asked one). The hall
/// stays for the first time, for switching (the rail's picture, Ctrl+P / ⌘P, a long press on Settings on the iPhone),
/// when the session or the home says no, and at every opening once « Ask every time Mira opens » is on (a shared
/// device). The same rule on the iPhone (Family/HomeStart.swift), cases tests/fixtures/home-start.json.
/// </summary>
public static class HomeStart
{
    /// <summary>The device id the extension gives the sessions of a home's profiles (HomeController of Mira.Jellyfin).</summary>
    public const string DevicePrefix = AccountSecurity.HomePrefix;

    /// <summary>Whether a saved session is one of the home's profiles (its device id is the home's), not an account of its own.</summary>
    public static bool IsProfileSession(Connection? saved) => saved is not null && saved.DeviceId.StartsWith(DevicePrefix, StringComparison.Ordinal);

    /// <summary>
    /// Whether <paramref name="profile"/> goes on with the session saved on this device (no new session, no PIN): it is
    /// the profile the home says this device has open, and the saved session is that account's, on the home's Jellyfin,
    /// also when it followed it to another address or goes through Tailscale for now (<see cref="HomeMove.SameJellyfin"/>).
    /// </summary>
    public static bool Resumes(HomeMembership home, Connection? saved, string profile) =>
        saved is not null && profile == home.Current && saved.UserId == profile && (SameServer(saved.Server, home.Server) || HomeMove.SameJellyfin(home, saved));

    public static HomeOpening At(HomeMembership home, Connection? saved)
    {
        if (saved is not null && !IsProfileSession(saved)) return HomeOpening.OwnAccount;
        if (home.AskEveryOpening || home.Current is not { Length: > 0 } current) return HomeOpening.Hall;
        // A profile the home no longer offers (as last read): its session is likely gone with it; the hall says what is left.
        if (!home.Profiles.Any(x => x.Id == current)) return HomeOpening.Hall;
        return Resumes(home, saved, current) ? HomeOpening.LastProfile : HomeOpening.Hall;
    }

    /// <summary>The same Jellyfin address, give or take a final slash and the case of its name.</summary>
    public static bool SameServer(string a, string b) => string.Equals(a.TrimEnd('/'), b.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
}
