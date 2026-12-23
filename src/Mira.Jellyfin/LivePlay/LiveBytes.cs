using System.IO;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core.Features;
using Mira.Core.TorLink;

namespace Mira.Jellyfin.LivePlay;

/// <summary>
/// The bytes of a file still arriving, over HTTP: those that have arrived only, a read past them waiting for them, never
/// the zeros of a sparse file. For the players of Windows and Mac (<see cref="LiveController"/>) and for the ffmpeg of an
/// iPhone's stream (<see cref="LiveStreams"/>).
/// </summary>
internal static class LiveBytes
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(250);
    private const int Chunk = 256 * 1024;

    /// <summary>
    /// Answers a request with <paramref name="file"/>, asked again as it goes (the agent reports what has arrived every
    /// second). A piece that doesn't come within <paramref name="patience"/> (null: however long it takes) ends the answer
    /// short, as does the agent gone for <paramref name="silence"/>.
    /// </summary>
    public static async Task SendAsync(HttpContext context, Func<(string Path, LivePieces Pieces)?> file, TimeSpan? patience, TimeSpan silence, CancellationToken cancellationToken)
    {
        var response = context.Response;
        if (file() is not { } found)
        {
            response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var size = found.Pieces.FileSize;
        if (LiveRange.Parse(context.Request.Headers.Range.ToString(), size) is not { } range)
        {
            response.StatusCode = StatusCodes.Status416RangeNotSatisfiable;
            response.Headers.ContentRange = $"bytes */{size}";
            return;
        }

        FileStream stream;
        try
        {
            // qBittorrent still writes it: shared for writing and deleting (a « Stop and delete » never waits for a reader).
            stream = new FileStream(found.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, Chunk, FileOptions.Asynchronous);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            response.StatusCode = StatusCodes.Status409Conflict;
            return;
        }

        await using (stream.ConfigureAwait(false))
        {
            // ffmpeg stops reading while the device is far enough behind: Kestrel would take that for a dead connection.
            if (patience is null && context.Features.Get<IHttpMinResponseDataRateFeature>() is { } rate) rate.MinDataRate = null;
            response.StatusCode = range.Partial ? StatusCodes.Status206PartialContent : StatusCodes.Status200OK;
            response.Headers.AcceptRanges = "bytes";
            response.Headers.CacheControl = "no-store";
            if (range.Partial) response.Headers.ContentRange = $"bytes {range.From}-{range.To}/{size}";
            response.ContentLength = range.To - range.From + 1;
            response.ContentType = LiveRange.ContentType(found.Path);
            if (HttpMethods.IsHead(context.Request.Method)) return;

            var buffer = new byte[Chunk];
            var position = range.From;
            var waited = TimeSpan.Zero;
            try
            {
                while (position <= range.To && !cancellationToken.IsCancellationRequested)
                {
                    var pieces = file()?.Pieces;
                    var ready = pieces?.Available(position) ?? 0;
                    if (ready <= 0)
                    {
                        if (pieces is null ? waited >= silence : waited >= patience)
                        {
                            // Nothing more within the wait: the response ends short, the player asks again from there.
                            context.Abort();
                            return;
                        }

                        await Task.Delay(Step, cancellationToken).ConfigureAwait(false);
                        waited += Step;
                        continue;
                    }

                    waited = TimeSpan.Zero;
                    var count = (int)Math.Min(Math.Min(ready, buffer.Length), range.To - position + 1);
                    stream.Position = position;
                    var read = await stream.ReadAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        context.Abort();
                        return;
                    }

                    await response.Body.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    position += read;
                }
            }
            catch (Exception e) when (e is OperationCanceledException or IOException && cancellationToken.IsCancellationRequested)
            {
                // The player went elsewhere in the film: it asks again from there.
            }
        }
    }

    /// <summary>What of a file has arrived, for <see cref="LiveKeyframes.Read"/>.</summary>
    public static LiveKeyframes.Reader Reader(FileStream stream, LivePieces pieces) => (offset, count) =>
    {
        var most = (int)Math.Min(count, pieces.FileSize - offset);
        if (offset < 0 || most <= 0 || pieces.Available(offset) < most) return null;
        var bytes = new byte[most];
        stream.Position = offset;
        return stream.ReadAtLeast(bytes, most, false) == most ? bytes : null;
    };
}
