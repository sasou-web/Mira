using System.Collections.Specialized;
using System.Net;
using System.Text;

namespace Mira.Mac.Checks;

/// <summary>What the check of the small defects changes on Jellyfin (SelfCheck.Finish.cs): any answer refused, cut or written over.</summary>
public sealed partial class MockJellyfin
{
    /// <summary>Asked before anything else: the answer given instead, or null for the usual one; an exception it throws is a silence.</summary>
    public Func<string, NameValueCollection, HttpResponseMessage?>? Instead { get; set; }
    /// <summary>The JSON of a usual answer, written over (path, then the text).</summary>
    public Func<string, string, string>? Rewrite { get; set; }
    /// <summary>How late an answer comes, by its path; null: at once.</summary>
    public Func<string, Task>? Late { get; set; }
    /// <summary>No answer at all, as a refused connection.</summary>
    public static HttpResponseMessage Answer(object value) => Json(value);
    public static HttpResponseMessage Silence() => throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused (check-server:8096)");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath.TrimStart('/');
        if (Instead?.Invoke(path, System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)) is { } instead) return instead;
        if (Late?.Invoke(path) is { } late) await late.WaitAsync(cancellationToken);
        var answer = await RespondAsync(request, cancellationToken);
        if (Rewrite is not { } rewrite || answer.Content?.Headers.ContentType?.MediaType != "application/json") return answer;
        answer.Content = new StringContent(rewrite(path, await answer.Content.ReadAsStringAsync(cancellationToken)), Encoding.UTF8, "application/json");
        return answer;
    }
}
