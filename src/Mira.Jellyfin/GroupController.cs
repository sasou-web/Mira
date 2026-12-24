using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Mira.Jellyfin;

/// <summary>
/// « Regarder ensemble »: the app and its version of each one in the group of the session that asks, so that Mira can
/// say who runs an older one. Jellyfin already has them (every app says them in its requests) but shows the others' to
/// an administrator only. Given to the members of that group, a party's guests included (through the gateway,
/// <see cref="GuestRoutes"/>), and to nobody else: name, app, version, never the device, its address or what it plays.
/// Nothing is kept. In no group: an empty list.
/// </summary>
[ApiController]
[Route("Mira/group")]
public sealed class GroupController : ControllerBase
{
    // Jellyfin's own claims for the account and the device of a request (its InternalClaimTypes).
    private const string UserClaim = "Jellyfin-UserId", DeviceClaim = "Jellyfin-DeviceId";

    private readonly SyncPlayGroups _groups;

    public GroupController(SyncPlayGroups groups) => _groups = groups;

    [HttpGet("")]
    [Authorize]
    public IActionResult Apps()
    {
        if (!Guid.TryParse(User.FindFirst(UserClaim)?.Value, out var user) || User.FindFirst(DeviceClaim)?.Value is not { Length: > 0 } device)
        {
            return Unauthorized();
        }

        var group = _groups.Of(user, device).FirstOrDefault();
        Response.Headers.CacheControl = "no-store";
        return new JsonResult(new
        {
            apps = group is null ? [] : _groups.Sessions(group).Where(x => !string.IsNullOrEmpty(x.UserName))
                .Select(x => new { name = x.UserName, client = x.Client ?? "", version = x.ApplicationVersion ?? "" }).ToArray(),
        });
    }
}
