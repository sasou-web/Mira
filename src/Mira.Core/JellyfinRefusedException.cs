using System.Net;

namespace Mira.Core;

/// <summary>
/// Jellyfin refused this account's session: its 401 (the session is over) or its 403 (not now, or not allowed). An
/// UnauthorizedAccessException like a file Windows or the Mac refuses, from which it is told: « the disk is full » was
/// said of a session that had ended while a copy waited (2026-12-25).
/// </summary>
public sealed class JellyfinRefusedException(string message, HttpStatusCode status) : UnauthorizedAccessException(message)
{
    public HttpStatusCode Status { get; } = status;
}
