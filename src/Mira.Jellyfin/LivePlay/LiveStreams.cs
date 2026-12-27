using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mira.Core.TorLink;

namespace Mira.Jellyfin.LivePlay;

/// <summary>What an app gets when it asks a stream: null with the reason (a status, and words for the person).</summary>
internal sealed record LiveOpened(string? Id, LiveMedia? Media, LivePlan? Plan, int Status = 200, string? Error = null);

/// <summary>
/// The streams of videos still arriving for Apple's player (<see cref="LiveStream"/>): it reads neither an MKV nor half of
/// what is in one, and Jellyfin only converts what its library has. Jellyfin's own ffmpeg does it, reading the file through
/// this server (<see cref="Feed"/>), where a read past what has arrived waits. In the folder of Jellyfin's conversions,
/// emptied at each start.
/// </summary>
public sealed class LiveStreams(IMediaEncoder encoder, IServerConfigurationManager config, IServerApplicationHost host, IHttpClientFactory clients, ILogger<LiveStreams> log) : BackgroundService
{
    /// <summary>Nothing asked for this long: ffmpeg stops; for that long: what it made goes; for that long: the stream itself.</summary>
    private static readonly TimeSpan Resting = TimeSpan.FromMinutes(3), Forgotten = TimeSpan.FromMinutes(15), Gone = TimeSpan.FromHours(6);
    /// <summary>The agent of the PC of Jellyfin silent for this long: ffmpeg's read ends.</summary>
    public static readonly TimeSpan Silence = TimeSpan.FromMinutes(2);
    /// <summary>As many streams at once; the one asked least lately makes room.</summary>
    private const int Most = 4;
    /// <summary>What a conversion needs on the disk, with some left.</summary>
    private const long Room = 2L << 30;

    private readonly object _gate = new();
    private readonly List<Opened> _streams = [];
    private readonly Dictionary<string, Looked> _looked = [];
    private readonly SemaphoreSlim _looking = new(1, 1);
    private LiveTools? _tools;
    private bool _swept;

    private sealed class Opened(string id, string live, string? user, LiveStream stream)
    {
        public string Id { get; } = id; public string Live { get; } = live; public string? User { get; } = user; public LiveStream Stream { get; } = stream;
        public DateTimeOffset Asked { get; set; } = DateTimeOffset.UtcNow;
    }

    /// <summary>A file read once: what it is made of, where it can be cut, and the address ffmpeg reads it at (its secret drawn for it).</summary>
    private sealed record Looked(string Live, string Path, string Token, string Address, LiveMedia Media, List<LiveKeyframe>? Keyframes);

    private static (string Path, LivePieces Pieces)? File(string live) => TorLinkRelay.Shared.LiveFile(live, null, true);

    /// <summary>The « Watch now » whose file an address of <see cref="Feed"/> reads; null for any other.</summary>
    public (string Path, LivePieces Pieces)? Feed(string token)
    {
        string? live;
        lock (_gate) live = _looked.Values.FirstOrDefault(x => CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(x.Token), System.Text.Encoding.ASCII.GetBytes(token)))?.Live;
        return live is null ? null : File(live);
    }

    /// <summary>Opens a stream of the « Watch now » <paramref name="live"/> of <paramref name="user"/>, converted from <paramref name="from"/> seconds first.</summary>
    internal async Task<LiveOpened> OpenAsync(string live, string? user, LiveAskedStream asked, double from, string pathBase, CancellationToken cancellationToken)
    {
        if (File(live) is null) return new(null, null, null, 409);
        if (FfmpegPath.Resolve(encoder.EncoderPath) is not { } ffmpeg) return new(null, null, null, 500, "Jellyfin n’a pas de ffmpeg : l’iPhone ne peut pas lire ce titre avant qu’il soit dans la bibliothèque.");
        var looked = await LookAsync(live, pathBase, cancellationToken).ConfigureAwait(false);
        if (looked is null) return new(null, null, null, 422, "Jellyfin n’a pas pu lire ce fichier.");
        var media = looked.Media;
        if (LivePlan.Make(media, asked, LiveKeyframes.Cuts(looked.Keyframes, media.Duration)) is not { } plan) return new(null, null, null, 422, "Jellyfin n’a pas pu lire ce fichier.");
        var folder = Folder();
        if (FreeSpace(folder) is { } free && free < Room) return new(null, null, null, 507, "Le PC de Jellyfin n’a presque plus de place pour préparer la vidéo.");
        var tools = await ToolsAsync(ffmpeg, cancellationToken).ConfigureAwait(false);
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var starts = LivePlaylists.Cut(media.Duration, plan.CopiesVideo ? looked.Keyframes : null, plan.Video.End);
        var stream = new LiveStream(new(ffmpeg, Path.Combine(folder, id), plan, media, starts, tools, (use, first, subtitles) => LiveCommand.Convert(looked.Address, plan, use, starts, first, subtitles), log));
        log.LogInformation("Mira: a video still arriving is sent to an iPhone: {Codec} {Width}x{Height} {Range} {Video}, {Audio} {Sound}, {Count} segments",
            plan.Video.Codec, plan.Width, plan.Height, plan.Video.Range, plan.CopiesVideo ? "copied" : "converted by " + tools.Encoder, plan.Audio?.Codec, plan.CopiesAudio ? "copied" : "converted", starts.Length);
        stream.Prepare(from);
        List<Opened> out_;
        lock (_gate)
        {
            _streams.Add(new(id, live, user, stream));
            out_ = _streams.OrderByDescending(x => x.Asked).Skip(Most).ToList();
            _streams.RemoveAll(out_.Contains);
        }

        foreach (var old in out_) old.Stream.Dispose();
        return new(id, media, plan);
    }

    /// <summary>A stream of this « Watch now », asked for just now.</summary>
    public LiveStream? Find(string live, string id)
    {
        lock (_gate)
        {
            if (_streams.Find(x => x.Id == id && x.Live == live) is not { } found || TorLinkRelay.Shared.LiveOver(live)) return null;
            found.Asked = DateTimeOffset.UtcNow;
            return found.Stream;
        }
    }

    public bool Close(string live, string id)
    {
        Opened? found;
        lock (_gate)
        {
            found = _streams.Find(x => x.Id == id && x.Live == live);
            if (found is not null) _streams.Remove(found);
        }

        found?.Stream.Dispose();
        return found is not null;
    }

    /// <summary>How far the film can be played from its start, in seconds; null when nobody opened a stream of it yet.</summary>
    public double? Arrived(string live)
    {
        Looked? looked;
        lock (_gate) looked = _looked.GetValueOrDefault(live);
        return looked is null || File(live) is not { } file ? null : LiveKeyframes.Arrived(looked.Keyframes, looked.Media.Duration, file.Pieces.FileSize, file.Pieces.Available(0));
    }

    // ───────── The file

    private async Task<Looked?> LookAsync(string live, string pathBase, CancellationToken cancellationToken)
    {
        await _looking.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (File(live) is not { } file) return null;
            lock (_gate)
                if (_looked.GetValueOrDefault(live) is { } known && known.Path == file.Path) return known;
            if (FfmpegPath.Resolve(encoder.ProbePath) is not { } ffprobe) return null;
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            // Known to the feed before ffprobe asks for it.
            var looked = new Looked(live, file.Path, token, "", new("", 0, 0, 0, [], []), null);
            lock (_gate) _looked[live] = looked;
            var read = false;
            try
            {
                foreach (var root in JellyfinLoopback.Roots(host, pathBase))
                {
                    var address = $"{root}Mira/live/feed/{token}";
                    if (!await AnswersAsync(address, cancellationToken).ConfigureAwait(false)) continue;
                    var said = await RunAsync(ffprobe, LiveCommand.Probe(address), TimeSpan.FromMinutes(1), cancellationToken).ConfigureAwait(false);
                    if (LiveMedia.Parse(said, file.Pieces.FileSize) is not { } media) break;
                    looked = looked with { Address = address, Media = media, Keyframes = Keyframes(file.Path, live, media.Start) };
                    lock (_gate) _looked[live] = looked;
                    read = true;
                    return looked;
                }

                return null;
            }
            finally
            {
                // The app gone meanwhile too: kept, it would say « no video in it » to everyone who asks next.
                if (!read)
                    lock (_gate) _looked.Remove(live);
            }
        }
        finally
        {
            _looking.Release();
        }
    }

    /// <summary>The keyframes of the file's own index, in the film's time (from its first picture).</summary>
    private List<LiveKeyframe>? Keyframes(string path, string live, double start)
    {
        if (File(live) is not { } file) return null;
        try
        {
            using var stream = LiveRange.Open(path);
            var found = LiveKeyframes.Read(LiveBytes.Reader(stream, file.Pieces), file.Pieces.FileSize);
            if (found is null) log.LogInformation("Mira: the video still arriving has no index Mira reads: its picture is converted");
            return found?.ConvertAll(x => x with { Time = Math.Max(0, x.Time - start) });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private async Task<bool> AnswersAsync(string address, CancellationToken cancellationToken)
    {
        using var client = clients.CreateClient();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Head, address);
            using var answer = await client.SendAsync(message, limit.Token).ConfigureAwait(false);
            return answer.IsSuccessStatusCode;
        }
        catch (HttpRequestException) { return false; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
    }

    // ───────── The server

    /// <summary>The encoder the server's owner chose in Jellyfin, and what this ffmpeg has to bring HDR down to SDR.</summary>
    private async Task<LiveTools> ToolsAsync(string ffmpeg, CancellationToken cancellationToken)
    {
        if (_tools is not { } tools)
        {
            var filters = await RunAsync(ffmpeg, ["-hide_banner", "-filters"], TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false);
            bool Has(string name) => filters.Contains($" {name} ", StringComparison.Ordinal);
            tools = new("libx264", Has("tonemapx") ? "tonemapx" : Has("zscale") && Has("tonemap") ? "zscale" : null);
            if (filters.Length > 0) _tools = tools;
        }

        var hardware = Option("HardwareAccelerationType")?.ToString()?.ToLowerInvariant() switch
        {
            "qsv" => "h264_qsv",
            "nvenc" => "h264_nvenc",
            "amf" => "h264_amf",
            "videotoolbox" => "h264_videotoolbox",
            _ => null,
        };
        return hardware is not null && Option("EnableHardwareEncoding") is not false && encoder.SupportsEncoder(hardware) ? tools with { Encoder = hardware } : tools;
    }

    /// <summary>One of Jellyfin's conversion settings, read by name: their type moved between versions.</summary>
    private object? Option(string name)
    {
        try
        {
            var options = config.GetConfiguration("encoding");
            return options?.GetType().GetProperty(name)?.GetValue(options);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or System.Reflection.TargetInvocationException or System.Reflection.AmbiguousMatchException) { return null; }
    }

    private string Folder()
    {
        var chosen = Option("TranscodingTempPath") as string;
        var folder = Path.Combine(string.IsNullOrWhiteSpace(chosen) ? config.ApplicationPaths.CachePath : chosen, "mira-live");
        lock (_gate)
        {
            // What a Jellyfin stopped short left.
            if (!_swept && Directory.Exists(folder))
            {
                try { Directory.Delete(folder, true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning("Mira: {Folder} could not be emptied: {Error}", folder, e.Message); }
            }

            _swept = true;
        }

        Directory.CreateDirectory(folder);
        return folder;
    }

    private static long? FreeSpace(string folder)
    {
        try { return new DriveInfo(folder).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>What a program says before <paramref name="limit"/>; « » when it failed.</summary>
    private async Task<string> RunAsync(string program, List<string> arguments, TimeSpan limit, CancellationToken cancellationToken)
    {
        using var process = new Process { StartInfo = LiveCommand.Start(program, arguments) };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(limit);
        try
        {
            process.Start();
            using var kill = stop.Token.Register(() => { try { process.Kill(true); } catch (InvalidOperationException) { } });
            var errors = process.StandardError.ReadToEndAsync(stop.Token);
            var said = await process.StandardOutput.ReadToEndAsync(stop.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(stop.Token).ConfigureAwait(false);
            if (process.ExitCode == 0) return said;
            log.LogWarning("Mira: {Program} failed on a video still arriving: {Error}", Path.GetFileName(program),
                System.Text.RegularExpressions.Regex.Replace(await errors.ConfigureAwait(false), @"https?://\S+", "…").Trim());
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { log.LogWarning("Mira: {Program}: {Error}", program, e.Message); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { log.LogWarning("Mira: {Program} took too long on a video still arriving", Path.GetFileName(program)); }
        return "";
    }

    // ───────── Left alone

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken).ConfigureAwait(false);
                try { Tidy(DateTimeOffset.UtcNow); }
                // Never thrown, whatever it is: .NET would stop the whole program, Jellyfin.
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(e, "Mira: the videos still arriving were not tidied"); }
            }
        }
        catch (OperationCanceledException) { /* Jellyfin stops. */ }

        List<Opened> all;
        lock (_gate) { all = [.. _streams]; _streams.Clear(); }
        foreach (var one in all) one.Stream.Dispose();
    }

    private void Tidy(DateTimeOffset now)
    {
        List<Opened> streams, gone;
        lock (_gate)
        {
            gone = _streams.Where(x => now - x.Asked >= Gone || TorLinkRelay.Shared.LiveOver(x.Live)).ToList();
            _streams.RemoveAll(gone.Contains);
            streams = [.. _streams];
            foreach (var live in _looked.Keys.Where(x => TorLinkRelay.Shared.LiveOver(x) && !_streams.Exists(s => s.Live == x)).ToList()) _looked.Remove(live);
        }

        foreach (var one in gone) one.Stream.Dispose();
        foreach (var one in streams)
        {
            if (now - one.Asked >= Forgotten) one.Stream.Forget();
            else if (now - one.Asked >= Resting) one.Stream.Rest();
        }
    }
}
