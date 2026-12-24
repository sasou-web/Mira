using MediaBrowser.Common.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Mira.Core;

namespace Mira.Jellyfin;

/// <summary>
/// « Inviter par lien », the belt behind Tailscale Funnel: a request Funnel brought in from the Internet (its header,
/// <see cref="GuestRoutes.FunnelHeader"/>) reaches Mira's pages and the guests' gateway, and Jellyfin's WebSocket
/// only with a guest's session (<see cref="GuestRoutes.ThroughTunnel"/>); anything else is a 404 before Jellyfin sees
/// it. Funnel, opened for /Mira only, already refuses the rest, « /Mira/%2e%2e/… » included: this holds if it ever
/// let more through, or was opened for all of Jellyfin. Requests from the house carry no such header and go on as
/// they are. And wherever a request comes from, a guest's session reaches Jellyfin only through the gateway: anywhere
/// else, unless the plugin itself passes it on (<see cref="JellyfinLoopback.Header"/>), a 404. Its account sees every
/// library for SyncPlay's sake (<see cref="GuestRoutes.Policy"/>): this keeps a guest at home, on the same network as
/// Jellyfin, from using its session straight on Jellyfin's API. Put first among Jellyfin's middleware as an <see cref="IStartupFilter"/> (<see cref="PluginServiceRegistrator"/>);
/// behind it, <see cref="TunnelLock"/> holds the same rule if it was not put there.
/// </summary>
internal sealed class TunnelGuard : IStartupFilter
{
    // Left on each request the guard saw: what tells TunnelLock that it has nothing to do.
    private static readonly object Seen = new();

    private readonly ILogger<TunnelGuard> _logger;

    public TunnelGuard(ILogger<TunnelGuard> logger)
    {
        _logger = logger;
    }

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        // Whatever happens here, Jellyfin starts: without the belt rather than not at all (TunnelLock holds then).
        try
        {
            Add(app);
        }
        catch (Exception error) when (error is TypeLoadException or MissingMethodException or InvalidOperationException)
        {
            _logger.LogError(error, "Mira: the guard of « Inviter par lien » could not be put before Jellyfin");
        }

        next(app);
    };

    private static void Add(IApplicationBuilder app)
    {
        var config = app.ApplicationServices.GetService<IConfigurationManager>();
        app.Use(rest => context =>
        {
            context.Items[Seen] = true;
            return Refuses(context, config) ? NotFound(context) : rest(context);
        });
    }

    /// <summary>Whether the guard saw this request, first among Jellyfin's middleware.</summary>
    internal static bool Saw(HttpContext context) => context.Items.ContainsKey(Seen);

    /// <summary>Whether this request is not to reach Jellyfin: the one rule of the guard and of <see cref="TunnelLock"/>.</summary>
    internal static bool Refuses(HttpContext context, IConfigurationManager? config)
    {
        var request = context.Request;
        var path = (request.PathBase + request.Path).Value ?? "";
        var baseUrl = JellyfinLoopback.BaseUrl(config);
        if (!request.Headers.ContainsKey(GuestRoutes.FunnelHeader))
        {
            return GuestOutsideGateway(request, path, baseUrl);
        }

        var upgrade = request.Headers.Upgrade.Count > 0 || context.Features.Get<IHttpExtendedConnectFeature>()?.IsExtendedConnect == true;
        var pass = GuestRoutes.ThroughTunnel(request.Method, path, baseUrl, upgrade);
        if (pass == GuestRoutes.Tunnel.Socket && !IsGuest(request))
        {
            pass = GuestRoutes.Tunnel.None;
        }

        return pass == GuestRoutes.Tunnel.None;
    }

    private static Task NotFound(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        context.Response.Headers.CacheControl = "no-store";
        return Task.CompletedTask;
    }

    /// <summary>
    /// A guest's session (any token the request carries that is one) outside the gateway's path, not passed on by the
    /// plugin. Before the plugin's file of links is known, or while another program holds it, nothing is: Jellyfin itself
    /// never stops for it.
    /// </summary>
    private static bool GuestOutsideGateway(HttpRequest request, string path, string baseUrl)
    {
        if (!Plugin.InvitesReady || path.StartsWith(baseUrl + GuestRoutes.Prefix + "/", StringComparison.OrdinalIgnoreCase)
            || (request.Headers.TryGetValue(JellyfinLoopback.Header, out var gate) && JellyfinLoopback.FromPlugin(gate.ToString())))
        {
            return false;
        }

        foreach (var token in GuestController.Tokens(request).Distinct(StringComparer.Ordinal))
        {
            try
            {
                if (Plugin.Invites.IsGuestToken(token))
                {
                    return true;
                }
            }
            catch (FileHeldException)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>The session of a link's device, and no other, as the only one the request carries.</summary>
    private static bool IsGuest(HttpRequest request)
    {
        var tokens = GuestController.Tokens(request).Distinct(StringComparer.Ordinal).ToList();
        try
        {
            return tokens.Count == 1 && Plugin.Invites.ByToken(tokens[0])?.Device is not null;
        }
        catch (FileHeldException)
        {
            return false;
        }
    }
}

/// <summary>
/// The second lock of the party link: the rule of <see cref="TunnelGuard"/> again, before any controller of Jellyfin or
/// of the extension runs, for a request the guard did not see (it could not be put first, or a Jellyfin to come no
/// longer calls startup filters). It rests on nothing the guard rests on. A request the guard saw goes by at once.
/// Having had to act once is enough for no public link to be given any more (<see cref="Needed"/>,
/// <see cref="TunnelCheck.Guarded"/>): it does not see Jellyfin's WebSocket, which is no controller's.
/// </summary>
internal sealed class TunnelLock : IResourceFilter
{
    private static volatile bool _needed;
    private readonly IConfigurationManager _config;
    private readonly ILogger<TunnelLock> _logger;

    public TunnelLock(IConfigurationManager config, ILogger<TunnelLock> logger)
    {
        _config = config;
        _logger = logger;
    }

    /// <summary>Whether a request came by without the guard having seen it, since Jellyfin started.</summary>
    public static bool Needed => _needed;

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        if (TunnelGuard.Saw(context.HttpContext))
        {
            return;
        }

        if (!_needed)
        {
            _needed = true;
            _logger.LogError("Mira: the guard of the party link is not in front of Jellyfin; its second lock holds, and no public link is given");
        }

        if (TunnelGuard.Refuses(context.HttpContext, _config))
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            // Empty, as the guard's own: not the problem details an API controller makes of a bare 404.
            context.Result = new ContentResult { StatusCode = StatusCodes.Status404NotFound };
        }
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
        // Nothing after: what passed is Jellyfin's.
    }
}
