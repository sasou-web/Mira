namespace Mira.Core;

/// <summary>
/// Mira's uninstaller asks the installed Mira.exe to prepare the ground before its files go (<see cref="Argument"/>, read
/// by <c>installer/Mira.iss</c>, done by <c>Services/BeforeUninstall.cs</c>): a Mira still open, by the clock most often,
/// leaves as with « Quit Mira », and the public link it opened with Tailscale Funnel closes. Without it, Mira kept
/// running from deleted files, wrote its start at sign-in again, and this PC's Mira page stayed open to the Internet.
/// </summary>
public static class Leaving
{
    public const string Argument = "--before-uninstall";
    /// <summary>Its exit codes. Any other one (it failed, or could not start) never stops the uninstaller.</summary>
    public const int Ready = 0, StillOpen = 10, LinkOpen = 20;

    /// <summary>
    /// Whether /Mira is taken off the Internet with this copy. Not for a copy that never had a session here (a trial install):
    /// it opened nothing. Nor while another Mira is open on this PC: the link is that one's now.
    /// </summary>
    public static bool ClosesLink(bool served, bool ownProfile, bool otherMiraOpen) => served && ownProfile && !otherMiraOpen;
}
