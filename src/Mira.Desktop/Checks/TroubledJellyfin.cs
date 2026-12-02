using System.Net.Http;
using System.Net.Sockets;

namespace Mira.Checks;

/// <summary>
/// A Jellyfin out of reach, for --start-check (Windows and Mac: the Mac's links this file): every request fails as the
/// network says (refused, name not found).
/// </summary>
internal sealed class UnreachableJellyfin(SocketError error) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await Task.Delay(20, cancellationToken);
        throw new HttpRequestException(HttpRequestError.ConnectionError, error.ToString(), new SocketException((int)error));
    }
}

/// <summary>The requests <paramref name="silent"/> picks are taken and never answered (until given up); the others go to <paramref name="inner"/>.</summary>
internal sealed class SilentJellyfin(HttpMessageHandler? inner, Func<string, bool> silent) : DelegatingHandler(inner ?? new UnreachableJellyfin(SocketError.ConnectionRefused))
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (silent(request.RequestUri!.AbsolutePath)) { await Task.Delay(Timeout.Infinite, cancellationToken); throw new OperationCanceledException(cancellationToken); }
        return await base.SendAsync(request, cancellationToken);
    }
}
